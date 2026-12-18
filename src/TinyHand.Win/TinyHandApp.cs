using System.ComponentModel;
using System.Drawing;
using System.Media;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace TinyHand;

internal sealed class TinyHandApp : ApplicationContext
{
    private readonly LocalFiles files;
    private readonly Stopwatch time = Stopwatch.StartNew();
    private readonly InputCapture capture = new();
    private readonly HotkeyWindow hotkeys = new();
    private readonly Timer timer = new() { Interval = 15 };
    private readonly Toolbar toolbar = new();
    private readonly TrayMenu tray;
    private readonly CancellationTokenSource updateCancellation = new();
    private static Version CurrentVersion => typeof(TinyHandApp).Assembly.GetName().Version
        ?? throw new InvalidOperationException("The application version is unavailable.");
    private static bool IsLocalBuild => CurrentVersion == new Version(0, 0, 0, 0);
    private DownloadedUpdate? pendingUpdate;
    private bool installingUpdate, checkingUpdates, announceUpdate;
    private Preferences settings = new();
    private readonly Dictionary<(string Device, Size Size), InkHistory> inkByScreen = [];
    private Overlay? overlay;
    private Screen? screen;
    private Rectangle[] workAreas = [];
    private Style style = Styles.BuiltIn[0];
    private HandArt? art;
    private SoundPlayer? player;
    private SettingsWindow? settingsWindow;
    private InputOptions? inputOptions;
    private double revealUntil;
    private bool menuOpen, guideOpen, guideSeen, exiting, disposed, stateError;
    private PointerMode mode;
    private volatile bool screensChanged;
    private bool Active => overlay is not null;
    private bool InputPaused => menuOpen || toolbar.IsMenuOpen || guideOpen || installingUpdate;
    private bool SoundOn => style == Styles.Laser ? settings.LaserSound : settings.HandSound;
    private uint Ink => Styles.Colors[settings.Ink] ?? style.Ink;

    internal TinyHandApp(LocalFiles files)
    {
        this.files = files;
        tray = new(() => (settings.Catalog(), style, settings.Pins), open =>
            {
                menuOpen = open;
                UpdateInput();
                if (!open)
                    AnnounceUpdateIfIdle();
            },
            Toggle, Clear, Undo, capture.ToggleThrough, choice => { if (Pick(choice)) Activate(); },
            () => SetSound(!SoundOn), ChangeLanguageFromTray, ShowSettings, ShowQuickStart,
            CurrentVersion, CheckUpdatesFromTray, InstallUpdateFromTray, ExitThread);
        hotkeys.Toggle += Toggle;
        toolbar.MenuChanged += UpdateInput;
        hotkeys.Clear += Clear;
        hotkeys.SessionEnded += () => Deactivate(sessionEnded: true);
        timer.Tick += (_, _) => Tick();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        try { settings = files.Load(); }
        catch (Exception ex) when (FileError(ex) || ex is JsonException)
        {
            Warn(UiText.Format("Could not read preferences; using defaults. {0}", ex.Message));
        }
        UiText.SetLanguage(settings.Language);
        try { guideSeen = settings.QuickStartSeen || files.HasSeenQuickStart(); }
        catch (Exception ex) when (FileError(ex))
        {
            Warn(UiText.Format("Could not read the quick start preference: {0}", ex.Message));
        }
        style = settings.Catalog().FirstOrDefault(candidate => candidate.Id == settings.Style) ?? Styles.BuiltIn[0];
        RegisterShortcuts(settings, warn: true);
        if (IsLocalBuild)
            tray.SetUpdateStatus(UpdateStatus.LocalBuild, null);
        UpdateMenu();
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
        tray.Warn(message);
    }

    private void UpdateMenu() => tray.Update(mode, SoundOn, settings.Language);

    private void UpdateMode()
    {
        var next = !Active ? PointerMode.Off : capture.IsPassing() ? PointerMode.Through : PointerMode.Drawing;
        if (mode == next)
            return;
        mode = next;
        UpdateMenu();
        RefreshToolbar();
    }

    internal void Open(bool firstLaunch = false)
    {
        if (!guideSeen)
            ShowQuickStart();
        else if (!firstLaunch)
            ShowSettings();
    }

    private void ShowQuickStart()
    {
        if (guideOpen || exiting)
            return;
        guideOpen = true;
        UpdateInput();
        try
        {
            string clickThrough = settings.InteractKey == "Off"
                ? UiText.Get("Use Click-through from the tray menu to click the app underneath.")
                : UiText.Format("Hold {0} to click the app underneath, or use Click-through from the tray menu.", settings.InteractKey);
            MessageBox.Show(settingsWindow,
                UiText.Format("TinyHand is running in the Windows notification area. Click its tray icon to turn on the pointer.\n\n{0}: Turn the pointer on or off.\n{1}: Clear annotations.\nEsc: Turn the pointer off.\n\n{2}\n\nOpen Quick start from the tray menu to see this guide again.",
                    settings.ToggleShortcut, settings.ClearShortcut, clickThrough),
                UiText.Get("TinyHand quick start"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (!guideSeen && !exiting)
            {
                guideSeen = true;
                files.MarkQuickStartSeen();
            }
        }
        catch (Exception ex) when (FileError(ex))
        {
            Warn(UiText.Format("Could not save the quick start preference: {0}", ex.Message));
        }
        finally
        {
            guideOpen = false;
            if (!exiting)
                UpdateInput();
            AnnounceUpdateIfIdle();
        }
    }

    private async void CheckUpdatesFromTray() => await CheckForUpdatesAsync(manual: true);

    private async void InstallUpdateFromTray() => await InstallUpdateAsync();

    internal async Task CheckForUpdatesAsync(bool manual = false)
    {
        if (IsLocalBuild || exiting || checkingUpdates || installingUpdate)
            return;
        checkingUpdates = true;
        tray.SetUpdateStatus(UpdateStatus.Checking, pendingUpdate?.Release.Version);
        try
        {
            using var updateClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var service = new UpdateService(updateClient, Path.Combine(LocalFiles.DefaultFolder, "updates"));
            var progress = new Progress<UpdateStatus>(status =>
            {
                if (!exiting && checkingUpdates)
                    tray.SetUpdateStatus(status, pendingUpdate?.Release.Version);
            });
            var downloaded = await service.CheckAsync(CurrentVersion, updateCancellation.Token, progress);
            if (exiting)
                return;
            announceUpdate = downloaded is not null && (announceUpdate || manual || pendingUpdate?.Release != downloaded.Release);
            pendingUpdate = downloaded;
            tray.SetUpdateStatus(downloaded is null ? UpdateStatus.Current : UpdateStatus.Ready, downloaded?.Release.Version);
            AnnounceUpdateIfIdle();
        }
        catch (OperationCanceledException) when (updateCancellation.IsCancellationRequested) { }
        catch (Exception ex) when (FileError(ex) || ex is HttpRequestException or JsonException or TimeoutException)
        {
            if (!exiting)
            {
                tray.SetUpdateStatus(UpdateStatus.Failed, pendingUpdate?.Release.Version);
                var message = UiText.Format("Could not check or download updates: {0}", ex.Message);
                if (manual && !Active)
                    Warn(message);
                else
                    Trace.TraceWarning(message);
            }
        }
        finally { checkingUpdates = false; }
    }

    private void AnnounceUpdateIfIdle()
    {
        if (!announceUpdate || pendingUpdate is null || exiting || Active || guideOpen || settingsWindow is not null
            || installingUpdate || menuOpen)
            return;
        announceUpdate = false;
        tray.UpdateReady(pendingUpdate.Release.Version);
    }

    private async Task InstallUpdateAsync()
    {
        if (exiting || installingUpdate || checkingUpdates || pendingUpdate is not DownloadedUpdate update)
            return;
        installingUpdate = true;
        UpdateInput();
        try
        {
            if (MessageBox.Show(settingsWindow,
                UiText.Format("TinyHand {0} is ready. Restart now to install the update?", update.Release.Version),
                "TinyHand", MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            if (exiting)
                return;
            Deactivate();
            await update.VerifyAsync(updateCancellation.Token);
            if (exiting)
                return;
            string destination = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            using var installer = Process.Start(new ProcessStartInfo(update.Path)
            {
                UseShellExecute = true,
                Arguments = $"/SILENT /NORESTART /UPDATE=1 /UPDATEPID={Environment.ProcessId} /DIR=\"{destination}\"",
            }) ?? throw new InvalidOperationException("The update installer did not start.");
            ExitThread();
        }
        catch (OperationCanceledException) when (updateCancellation.IsCancellationRequested) { }
        catch (Exception ex) when (FileError(ex) || ex is Win32Exception or InvalidOperationException)
        {
            Warn(UiText.Format("Could not install the update: {0}", ex.Message));
        }
        finally
        {
            installingUpdate = false;
            if (!exiting)
                UpdateInput();
        }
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
            Warn(UiText.Format("Could not turn on the pointer: {0}", ex.Message));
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
        toolbar.HideActions();
        overlay?.Dispose();
        overlay = null;
        inkByScreen.Clear();
        screen = null;
        UpdateMode();
        if (!exiting)
        {
            SyncState();
            AnnounceUpdateIfIdle();
        }
    }

    private void ShowOn(Screen target)
    {
        var key = (target.DeviceName, target.Bounds.Size);
        if (!inkByScreen.TryGetValue(key, out var history))
            inkByScreen.Add(key, history = new InkHistory());
        var next = new Overlay(target.Bounds, history);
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
        double now = time.Elapsed.TotalSeconds;
        bool displaysChanged = screensChanged;
        if (displaysChanged)
        {
            screensChanged = false;
            workAreas = Screen.AllScreens.Select(s => s.WorkingArea).ToArray();
            UpdateInput();
        }
        bool modeToggled = false;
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
                modeToggled = true;
                continue;
            }
            if (screen?.Bounds.Contains(input.Point) != true)
            {
                var inputScreen = Screen.FromPoint(input.Point);
                if (!inputScreen.Bounds.Contains(input.Point))
                {
                    if (input.Kind == InputKind.Release && input.Button == Button.Left)
                        overlay.EndStroke(now, settings.Fade);
                    continue;
                }
                if (!MoveOverlay(inputScreen, now))
                    return;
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
        // Follow the live cursor only after dispatching queued events at their recorded positions.
        var point = Cursor.Position;
        var target = Screen.FromPoint(point);
        if (!MoveOverlay(target, now, displaysChanged))
            return;
        UpdateMode();
        if (modeToggled && (!settings.Toolbar || !toolbar.ShowsMode))
            tray.ShowModeHint(mode);
        var bar = toolbar.Bounds;
        bool nearToolbar = point.X >= bar.Left - 16 && point.X <= bar.Right + 16
            && point.Y >= bar.Top - 16 && point.Y < target.WorkingArea.Bottom;
        if (settings.Toolbar && !overlay.Drawing && (toolbar.IsMenuOpen || now < revealUntil || nearToolbar))
        {
            if (!toolbar.Visible) toolbar.Show();
        }
        else if (toolbar.Visible)
            toolbar.HideActions();
        UpdateInput();
        bool visible = !InputPaused && target.WorkingArea.Contains(point) && (!toolbar.Visible || !bar.Contains(point))
            && (settings.KeepHand || !capture.IsPassing() || overlay.Drawing);
        overlay.Frame(point, art, visible, settings.Size, settings.Shadow, now);
    }

    private bool MoveOverlay(Screen target, double now, bool refresh = false)
    {
        if (!refresh && screen?.Bounds == target.Bounds)
            return true;
        try
        {
            overlay?.EndStroke(now, settings.Fade);
            ShowOn(target);
            revealUntil = now + 1.5;
            return true;
        }
        catch (Win32Exception ex)
        {
            Deactivate();
            Warn(ex.Message);
            return false;
        }
    }

    private void UpdateInput()
    {
        var next = new InputOptions(Preferences.InteractKeys[settings.InteractKey], settings.DoubleShift, InputPaused,
            toolbar.Visible ? toolbar.Bounds : Rectangle.Empty, workAreas);
        if (next != inputOptions)
        {
            inputOptions = next;
            capture.Configure(next);
        }
    }

    private void Clear() => overlay?.Clear(time.Elapsed.TotalSeconds);

    private void Undo() => overlay?.Undo(time.Elapsed.TotalSeconds);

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
            Warn(UiText.Format("Could not switch pointers: {0}", ex.Message));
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
            Warn(UiText.Format("Could not load tap sound: {0}", ex.Message));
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
            Warn(UiText.Format("Could not play tap sound: {0}", ex.Message));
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
        catch (Exception ex) when (FileError(ex)) { Warn(UiText.Format("Could not save tap sound: {0}", ex.Message)); }
    }

    private void RefreshToolbar() => toolbar.UpdateButtons(settings.Catalog()
        .Where(candidate => settings.Pins.Contains(candidate.Id))
        .OrderBy(candidate => Array.IndexOf(settings.Pins, candidate.Id)), style, SoundOn, mode,
        pick: choice => Pick(choice), sound: () => SetSound(!SoundOn), clear: Clear, undo: Undo, exit: () => Deactivate());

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
                Warn(UiText.Format("Could not write automation state: {0}", ex.Message));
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
            case "open": Open(); break;
            case "settings": ShowSettings(); break;
            case "style":
                var match = settings.Catalog().FirstOrDefault(candidate => candidate.Id == command.Argument);
                if (match is null) Warn(UiText.Format("Unknown TinyHand style: {0}", command.Argument));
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
            throw new InvalidDataException(UiText.Get("Use two different shortcuts with Ctrl or Alt and a letter, digit, or function key."));
        if (hotkeys.TrySet(toggle, clear, out string error, out bool clearFailed))
            return true;
        if (!warn)
            throw new ShortcutRegistrationException(clearFailed, error);
        Warn(error + " " + UiText.Get("Use the tray or change the shortcuts in Settings."));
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
        using var window = new SettingsWindow(settings, ApplySettings, ChangeLanguage, Import, Remove, files.ArtPath,
            SetShortcutRecording);
        settingsWindow = window;
        try { window.ShowDialog(); }
        finally
        {
            settingsWindow = null;
            AnnounceUpdateIfIdle();
        }
    }

    private bool SetShortcutRecording(bool recording)
    {
        if (exiting)
            return false;
        bool success = recording ? hotkeys.Suspend() : hotkeys.Resume();
        if (!success)
            Warn(UiText.Get(recording ? "Could not release the registered shortcuts."
                : "One or more previous shortcuts could not be restored."));
        return success;
    }

    private void ChangeLanguageFromTray(string language)
    {
        try
        {
            ChangeLanguage(language);
            settingsWindow?.RefreshLanguage(language);
        }
        catch (Exception ex) when (FileError(ex)) { Warn(ex.Message); }
    }

    private void ChangeLanguage(string language)
    {
        if (settings.Language == language)
            return;
        var next = settings with { Language = language };
        try { files.Save(next); }
        catch (Exception ex) when (FileError(ex))
        {
            throw new IOException(UiText.Format("Could not save the language preference: {0}", ex.Message), ex);
        }
        settings = next;
        UiText.SetLanguage(language);
        UpdateMenu();
        RefreshToolbar();
    }

    private void ApplySettings(Preferences candidate)
    {
        candidate = candidate with { Hands = settings.Hands, Language = settings.Language, QuickStartSeen = settings.QuickStartSeen };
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
        catch (Exception ex) when (FileError(ex)) { Warn(UiText.Format("Removed the style, but could not delete its PNG: {0}", ex.Message)); }
        RefreshToolbar();
        SyncState();
    }

    protected override void ExitThreadCore()
    {
        if (exiting)
            return;
        exiting = true;
        updateCancellation.Cancel();
        settingsWindow?.Close();
        Deactivate();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            exiting = true;
            updateCancellation.Cancel();
            updateCancellation.Dispose();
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
        }
        base.Dispose(disposing);
    }
}
