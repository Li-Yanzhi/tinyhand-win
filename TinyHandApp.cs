using System.ComponentModel;
using System.Drawing;
using System.Media;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace TinyHand;

internal sealed class TinyHandApp : ApplicationContext
{
    private readonly LocalFiles files = new(LocalFiles.DefaultFolder);
    private readonly Stopwatch time = Stopwatch.StartNew();
    private readonly InputCapture capture = new();
    private readonly HotkeyWindow hotkeys = new();
    private readonly Timer timer = new() { Interval = 15 };
    private readonly Toolbar toolbar = new();
    private readonly NotifyIcon tray = new() { Icon = SystemIcons.Information, Text = "TinyHand (off)" };
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem toggleItem = new("Turn on"), soundItem = new("Tap sound");
    private Preferences settings = new();
    private Overlay? overlay;
    private Screen? screen;
    private Rectangle[] workAreas = [];
    private Style style = Styles.BuiltIn[0];
    private HandArt? art;
    private SoundPlayer? player;
    private SettingsWindow? settingsWindow;
    private InputOptions? inputOptions;
    private double revealUntil;
    private bool menuOpen, exiting, stateError;
    private volatile bool screensChanged;
    private bool Active => overlay is not null;
    private bool SoundOn => style == Styles.Laser ? settings.LaserSound : settings.HandSound;
    private uint Ink => Styles.Colors[settings.Ink] ?? style.Ink;

    internal TinyHandApp()
    {
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Toggle(); };
        menu.Opening += (_, _) =>
        {
            menuOpen = true;
            UpdateInput();
            BuildMenu();
        };
        menu.Closed += (_, _) => { menuOpen = false; UpdateInput(); };
        BuildMenu();
        hotkeys.Toggle += Toggle;
        hotkeys.Clear += Clear;
        hotkeys.SessionEnded += () => Deactivate(sessionEnded: true);
        timer.Tick += (_, _) => Tick();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        try { settings = files.Load(); }
        catch (Exception ex) when (FileError(ex) || ex is JsonException)
        {
            Warn("Could not read preferences; using defaults. " + ex.Message);
        }
        style = settings.Catalog().FirstOrDefault(candidate => candidate.Id == settings.Style) ?? Styles.BuiltIn[0];
        RegisterShortcuts(settings, warn: true);
        RefreshToolbar();
        SyncState();
    }

    internal static bool FileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or NotSupportedException;

    internal void Warn(string message)
    {
        if (exiting)
            return;
        Trace.TraceWarning(message);
        tray.ShowBalloonTip(4000, "TinyHand", message, ToolTipIcon.Warning);
    }

    private void BuildMenu()
    {
        if (toggleItem.Owner is null)
            toggleItem.Click += (_, _) => Toggle();
        if (soundItem.Owner is null)
            soundItem.Click += (_, _) => SetSound(!SoundOn);
        foreach (ToolStripItem old in menu.Items.Cast<ToolStripItem>().ToArray())
            if (old != toggleItem && old != soundItem)
                old.Dispose();
        menu.Items.Clear();
        var pointers = new ToolStripMenuItem("Pointer");
        foreach (var choice in settings.Catalog())
            pointers.DropDownItems.Add(new ToolStripMenuItem(choice.Name, null, (_, _) =>
            {
                if (Pick(choice)) Activate();
            }) { Checked = choice == style });
        menu.Items.AddRange([toggleItem, new ToolStripMenuItem("Clear drawing", null, (_, _) => Clear()),
            pointers, soundItem, new ToolStripSeparator(), new ToolStripMenuItem("Settings...", null, (_, _) => ShowSettings()),
            new ToolStripMenuItem("Quit TinyHand", null, (_, _) => ExitThread())]);
        UpdateMenu();
    }

    private void UpdateMenu()
    {
        toggleItem.Text = Active ? "Turn off" : "Turn on";
        soundItem.Checked = SoundOn;
        tray.Text = Active ? "TinyHand (on)" : "TinyHand (off)";
    }

    private void Toggle()
    {
        if (Active) Deactivate();
        else Activate();
    }

    private void Activate()
    {
        if (Active || settingsWindow is not null || exiting)
            return;
        try
        {
            art = ReadArt(style);
            RefreshSound();
            workAreas = Screen.AllScreens.Select(s => s.WorkingArea).ToArray();
            ShowOn(Screen.FromPoint(Cursor.Position));
            UpdateInput();
            capture.Start();
            revealUntil = time.Elapsed.TotalSeconds + 3;
            Tick();
            if (Active)
                timer.Start();
        }
        catch (Exception ex) when (FileError(ex) || ex is Win32Exception)
        {
            Deactivate();
            Warn("Could not turn on the pointer: " + ex.Message);
            return;
        }
        UpdateMenu();
        SyncState();
    }

    private void Deactivate(bool sessionEnded = false)
    {
        if (!Active && !sessionEnded)
            return;
        capture.Stop(sessionEnded);
        timer.Stop();
        toolbar.Hide();
        overlay?.Dispose();
        overlay = null;
        screen = null;
        UpdateMenu();
        if (!exiting)
            SyncState();
    }

    private void ShowOn(Screen target)
    {
        var next = new Overlay(target.Bounds);
        overlay?.Dispose();
        overlay = next;
        screen = target;
        toolbar.Place(target.WorkingArea);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => screensChanged = true;

    private void Tick()
    {
        if (overlay is null)
            return;
        var point = Cursor.Position;
        double now = time.Elapsed.TotalSeconds;
        var target = Screen.FromPoint(point);
        if (screensChanged || screen?.Bounds != target.Bounds)
        {
            screensChanged = false;
            workAreas = Screen.AllScreens.Select(s => s.WorkingArea).ToArray();
            try { ShowOn(target); }
            catch (Win32Exception ex)
            {
                Deactivate();
                Warn(ex.Message);
                return;
            }
            revealUntil = now + 1.5;
        }
        while (capture.Next(out var input))
        {
            if (input.Kind == InputKind.Escape)
            {
                Deactivate();
                return;
            }
            if (input.Kind == InputKind.ToggleThrough)
            {
                revealUntil = now + 2;
                RefreshToolbar();
                continue;
            }
            if (!target.Bounds.Contains(input.Point))
            {
                if (input.Kind == InputKind.Release && input.Button == Button.Left)
                    overlay.EndStroke(now, settings.Fade);
                continue;
            }
            switch (input.Kind)
            {
                case InputKind.Press:
                    overlay.Press(input.Point, input.Button == Button.Left, now);
                    PlaySound();
                    revealUntil = 0;
                    break;
                case InputKind.Move:
                    overlay.Drag(input.Point, input.Arrow, Ink);
                    break;
                case InputKind.Release when input.Button == Button.Left:
                    overlay.Release(input.Point, input.Arrow, Ink, now, settings.Fade);
                    break;
            }
        }
        var bar = toolbar.Bounds;
        bool nearToolbar = point.X >= bar.Left - 16 && point.X <= bar.Right + 16
            && point.Y >= bar.Top - 16 && point.Y < target.WorkingArea.Bottom;
        if (settings.Toolbar && !overlay.Drawing && (now < revealUntil || nearToolbar))
        {
            if (!toolbar.Visible) toolbar.Show();
        }
        else if (toolbar.Visible)
            toolbar.Hide();
        UpdateInput();
        bool visible = !menuOpen && target.WorkingArea.Contains(point) && (!toolbar.Visible || !bar.Contains(point))
            && (settings.KeepHand || !capture.IsPassing() || overlay.Drawing);
        overlay.Frame(point, art, visible, settings.Size, settings.Shadow, now);
    }

    private void UpdateInput()
    {
        var next = new InputOptions(Preferences.InteractKeys[settings.InteractKey], settings.DoubleShift, menuOpen,
            toolbar.Visible ? toolbar.Bounds : Rectangle.Empty, workAreas);
        if (next != inputOptions)
        {
            inputOptions = next;
            capture.Configure(next);
        }
    }

    private void Clear() => overlay?.Clear();

    private HandArt? ReadArt(Style value) => value == Styles.Laser ? null : HandArt.Load(files.ArtPath(value), value.Type == "custom");

    private bool Pick(Style choice)
    {
        if (choice == style)
            return true;
        try
        {
            var next = ReadArt(choice);
            var updated = settings with { Style = choice.Id };
            files.Save(updated);
            (settings, style, art) = (updated, choice, next);
            UpdateMenu();
            RefreshToolbar();
            SyncState();
            return true;
        }
        catch (Exception ex) when (FileError(ex))
        {
            Warn("Could not switch pointers: " + ex.Message);
            return false;
        }
    }

    private void RefreshSound()
    {
        player?.Dispose();
        player = new SoundPlayer(Styles.SoundPath(settings.Sound));
        try { player.Load(); }
        catch (Exception ex) when (FileError(ex) || ex is TimeoutException or InvalidOperationException)
        {
            Warn("Could not load tap sound: " + ex.Message);
            player.Dispose();
            player = null;
        }
    }

    private void PlaySound()
    {
        if (!SoundOn || player is null)
            return;
        try { player.Play(); }
        catch (Exception ex) when (FileError(ex) || ex is TimeoutException or InvalidOperationException)
        {
            Warn("Could not play tap sound: " + ex.Message);
            player.Dispose();
            player = null;
        }
    }

    private void SetSound(bool enabled)
    {
        var next = style == Styles.Laser ? settings with { LaserSound = enabled } : settings with { HandSound = enabled };
        try
        {
            files.Save(next);
            settings = next;
            UpdateMenu();
            RefreshToolbar();
            SyncState();
        }
        catch (Exception ex) when (FileError(ex)) { Warn("Could not save tap sound: " + ex.Message); }
    }

    private void RefreshToolbar() => toolbar.UpdateButtons(settings.Catalog()
        .Where(candidate => settings.Pins.Contains(candidate.Id))
        .OrderBy(candidate => Array.IndexOf(settings.Pins, candidate.Id)), style, SoundOn, capture.Through,
        pick: choice => Pick(choice), sound: () => SetSound(!SoundOn), clear: Clear, exit: () => Deactivate());

    private void SyncState()
    {
        try
        {
            files.State(Active, style, SoundOn, settings.Catalog());
            stateError = false;
        }
        catch (Exception ex) when (FileError(ex))
        {
            if (!stateError)
                Warn("Could not write automation state: " + ex.Message);
            stateError = true;
        }
    }

    internal void Handle(Command command)
    {
        if (exiting)
            return;
        switch (command.Action)
        {
            case "on": Activate(); break;
            case "off": Deactivate(); break;
            case "toggle": Toggle(); break;
            case "clear": Clear(); break;
            case "settings": ShowSettings(); break;
            case "style":
                var match = settings.Catalog().FirstOrDefault(candidate => candidate.Id == command.Argument);
                if (match is null) Warn("Unknown TinyHand style: " + command.Argument);
                else if (Pick(match)) Activate();
                break;
            case "sound":
                SetSound(command.Argument switch { "on" => true, "off" => false, _ => !SoundOn });
                break;
        }
    }

    private bool RegisterShortcuts(Preferences value, bool warn = false)
    {
        if (!Hotkey.TryParse(value.ToggleShortcut, out var toggle) || !Hotkey.TryParse(value.ClearShortcut, out var clear)
            || toggle == clear)
            throw new InvalidDataException("Use two different shortcuts with Ctrl or Alt and a letter, digit, or function key.");
        if (hotkeys.TrySet(toggle, clear, out string error))
            return true;
        if (!warn)
            throw new InvalidOperationException(error);
        Warn(error + " Use the tray or change the shortcuts in Settings.");
        return false;
    }

    private void ShowSettings()
    {
        if (settingsWindow is not null)
        {
            settingsWindow.Activate();
            return;
        }
        Deactivate();
        using var window = new SettingsWindow(settings, ApplySettings, Import, Remove);
        settingsWindow = window;
        try { window.ShowDialog(); }
        finally { settingsWindow = null; }
    }

    private void ApplySettings(Preferences candidate)
    {
        candidate = candidate with { Hands = settings.Hands };
        candidate.Validate();
        RegisterShortcuts(candidate);
        try { files.Save(candidate); }
        catch (Exception ex) when (FileError(ex))
        {
            RegisterShortcuts(settings, warn: true);
            throw;
        }
        settings = candidate;
        style = settings.Catalog().First(s => s.Id == settings.Style);
        RefreshToolbar();
        UpdateMenu();
        SyncState();
    }

    private Style Import(string path, string name)
    {
        var artwork = HandArt.Load(path, custom: true);
        var item = new CustomHand(Guid.NewGuid().ToString("N"), name, artwork.Ink);
        var choice = new Style(item.Id, item.Name, "custom", item.Ink);
        var next = settings with { Hands = [.. settings.Hands, item] };
        Directory.CreateDirectory(files.CustomFolder);
        string target = files.ArtPath(choice);
        File.Copy(path, target);
        try { files.Save(next); }
        catch (Exception ex) when (FileError(ex))
        {
            File.Delete(target);
            throw;
        }
        settings = next;
        SyncState();
        return choice;
    }

    private void Remove(Style choice)
    {
        var next = settings with
        {
            Hands = settings.Hands.Where(h => h.Id != choice.Id).ToArray(),
            Style = settings.Style == choice.Id ? "lavender" : settings.Style,
            Pins = settings.Pins.Where(id => id != choice.Id).ToArray(),
        };
        files.Save(next);
        settings = next;
        if (style.Id == choice.Id)
            style = Styles.BuiltIn[0];
        try { File.Delete(files.ArtPath(choice)); }
        catch (Exception ex) when (FileError(ex)) { Warn("Removed the style, but could not delete its PNG: " + ex.Message); }
        RefreshToolbar();
        SyncState();
    }

    protected override void ExitThreadCore()
    {
        exiting = true;
        settingsWindow?.Close();
        Deactivate();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            timer.Dispose();
            capture.Dispose();
            hotkeys.Dispose();
            overlay?.Dispose();
            player?.Dispose();
            toolbar.Dispose();
            try { File.Delete(files.StatePath); }
            catch (Exception ex) when (FileError(ex)) { Trace.TraceError("Could not remove automation state: {0}", ex.Message); }
            tray.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
