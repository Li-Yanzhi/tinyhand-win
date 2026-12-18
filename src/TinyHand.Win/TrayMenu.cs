using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TinyHand;

internal enum PointerMode { Off, Drawing, Through }

internal sealed class TrayMenu : IDisposable
{
    private readonly NotifyIcon icon = new();
    private readonly Icon offIcon = CreateIcon(PointerMode.Off), drawingIcon = CreateIcon(PointerMode.Drawing),
        throughIcon = CreateIcon(PointerMode.Through);
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem toggleItem = new(), soundItem = new(), clearItem, settingsItem, quitItem,
        undoItem, throughItem, quickStartItem;
    private readonly ToolStripMenuItem choices = new(), languages = new(), updates = new();
    private readonly ToolStripMenuItem updateItem, checkItem, currentVersionItem = new() { Enabled = false },
        updateStatusItem = new() { Enabled = false };
    private readonly (string Id, string Label, ToolStripMenuItem Item)[] languageItems;
    private readonly Version currentVersion;
    private UpdateStatus updateStatus;
    private Version? readyVersion;
    private bool updateBalloon;

    internal TrayMenu(Func<(Style[] Catalog, Style Current, string[] Pins)> pointers, Action<bool> openingChanged,
        Action toggle, Action clear, Action undo, Action toggleThrough, Action<Style> select, Action toggleSound,
        Action<string> changeLanguage, Action settings, Action quickStart, Version currentVersion,
        Action checkUpdates, Action installUpdate, Action quit)
    {
        this.currentVersion = currentVersion;
        clearItem = new ToolStripMenuItem("", null, (_, _) => clear());
        undoItem = new ToolStripMenuItem("", null, (_, _) => undo());
        throughItem = new ToolStripMenuItem("", null, (_, _) => toggleThrough());
        settingsItem = new ToolStripMenuItem("", null, (_, _) => settings());
        quickStartItem = new ToolStripMenuItem("", null, (_, _) => quickStart());
        quitItem = new ToolStripMenuItem("", null, (_, _) => quit());
        updateItem = new ToolStripMenuItem("", null, (_, _) => installUpdate()) { Visible = false };
        checkItem = new ToolStripMenuItem("", null, (_, _) => checkUpdates());
        updates.DropDownItems.AddRange([currentVersionItem, updateStatusItem, new ToolStripSeparator(), checkItem, updateItem]);
        languageItems = UiText.Languages.Select(option =>
            (option.Id, option.Label, new ToolStripMenuItem("", null, (_, _) => changeLanguage(option.Id)))).ToArray();
        languages.DropDownItems.AddRange(languageItems.Select(option => option.Item).ToArray());
        toggleItem.Click += (_, _) => toggle();
        soundItem.Click += (_, _) => toggleSound();
        menu.Items.AddRange([toggleItem, throughItem, undoItem, clearItem, choices, soundItem, new ToolStripSeparator(),
            languages, settingsItem, quickStartItem, updates, quitItem]);
        menu.Opening += (_, _) =>
        {
            openingChanged(true);
            foreach (ToolStripItem old in choices.DropDownItems.Cast<ToolStripItem>().ToArray())
                old.Dispose();
            var (catalog, current, pins) = pointers();
            ToolStripMenuItem PointerItem(Style choice) =>
                new(choice.ToString(), null, (_, _) => select(choice)) { Checked = choice == current };
            foreach (var id in pins)
                if (catalog.FirstOrDefault(choice => choice.Id == id) is Style pinned)
                    choices.DropDownItems.Add(PointerItem(pinned));
            var all = new ToolStripMenuItem(UiText.Get("All pointers"));
            foreach (var choice in catalog)
                all.DropDownItems.Add(PointerItem(choice));
            choices.DropDownItems.Add(all);
        };
        menu.Closed += (_, _) => openingChanged(false);
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) toggle(); };
        icon.BalloonTipClicked += (_, _) =>
        {
            if (updateBalloon)
                installUpdate();
        };
        icon.Icon = offIcon;
        icon.Visible = true;
    }

    internal void Update(PointerMode mode, bool soundOn, string language)
    {
        toggleItem.Text = UiText.Get(mode == PointerMode.Off ? "Turn on" : "Turn off");
        choices.Text = UiText.Get("Pointer");
        clearItem.Text = UiText.Get("Clear drawing");
        undoItem.Text = UiText.Get("Undo drawing");
        throughItem.Text = UiText.Get("Click-through");
        throughItem.Checked = mode == PointerMode.Through;
        throughItem.Enabled = undoItem.Enabled = clearItem.Enabled = mode != PointerMode.Off;
        settingsItem.Text = UiText.Get("Settings...");
        quickStartItem.Text = UiText.Get("Quick start");
        SetUpdateStatus(updateStatus, readyVersion);
        quitItem.Text = UiText.Get("Quit TinyHand");
        soundItem.Text = UiText.Get("Tap sound");
        soundItem.Checked = soundOn;
        languages.Text = UiText.Get("Language");
        foreach (var (id, label, item) in languageItems)
        {
            item.Text = UiText.Get(label);
            item.Checked = id == language;
        }
        icon.Text = UiText.Format("TinyHand — {0}", ModeLabel(mode));
        icon.Icon = mode switch { PointerMode.Through => throughIcon, PointerMode.Drawing => drawingIcon, _ => offIcon };
    }

    internal static string ModeLabel(PointerMode mode) => UiText.Get(mode switch
    {
        PointerMode.Through => "Click-through",
        PointerMode.Drawing => "Drawing mode",
        _ => "Pointer off",
    });

    internal void ShowModeHint(PointerMode mode) => Notify(ModeLabel(mode), ToolTipIcon.Info, 2000);

    internal void Warn(string message) => Notify(message, ToolTipIcon.Warning, 4000);

    internal void SetUpdateStatus(UpdateStatus status, Version? downloaded)
    {
        (updateStatus, readyVersion) = (status, downloaded);
        updates.Text = UiText.Get("Updates");
        currentVersionItem.Text = UiText.Format("Installed version: {0}", currentVersion.ToString(3));
        updateStatusItem.Text = status switch
        {
            UpdateStatus.Ready => UiText.Format("Version {0} is ready to install.", downloaded),
            UpdateStatus.Checking => UiText.Get("Checking for updates..."),
            UpdateStatus.Downloading => UiText.Get("Downloading update..."),
            UpdateStatus.Current => UiText.Get("TinyHand is up to date."),
            UpdateStatus.Failed => UiText.Get("Update check failed. Try again."),
            UpdateStatus.LocalBuild => UiText.Get("Updates are disabled for local builds."),
            _ => UiText.Get("Not checked yet."),
        };
        checkItem.Text = UiText.Get("Check for updates");
        checkItem.Enabled = status is not (UpdateStatus.LocalBuild or UpdateStatus.Checking or UpdateStatus.Downloading);
        updateItem.Text = UiText.Get("Restart to update...");
        updateItem.Visible = downloaded is not null;
        updateItem.Enabled = checkItem.Enabled;
    }

    internal void UpdateReady(Version version) => Notify(
        UiText.Format("TinyHand {0} has been downloaded. Click to restart and update, or use Updates in the tray menu.", version),
        ToolTipIcon.Info, 10000, offersUpdate: true);

    private void Notify(string message, ToolTipIcon kind, int duration, bool offersUpdate = false)
    {
        updateBalloon = offersUpdate;
        icon.ShowBalloonTip(duration, "TinyHand", message, kind);
    }

    public void Dispose()
    {
        icon.Dispose();
        menu.Dispose();
        offIcon.Dispose();
        drawingIcon.Dispose();
        throughIcon.Dispose();
    }

    private static Icon CreateIcon(PointerMode mode)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Color background = SystemInformation.HighContrast ? SystemColors.Highlight : mode switch
        {
            PointerMode.Through => Color.Teal, PointerMode.Drawing => Color.Indigo, _ => Color.DimGray,
        };
        using var fill = new SolidBrush(background);
        using var pen = new Pen(SystemInformation.HighContrast ? SystemColors.HighlightText : Color.White, 3)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphics.FillEllipse(fill, 1, 1, 30, 30);
        switch (mode)
        {
            case PointerMode.Drawing: graphics.DrawLines(pen, [new Point(9, 23), new(13, 22), new(23, 12), new(20, 9), new(10, 19), new(9, 23)]); break;
            case PointerMode.Through: graphics.DrawLines(pen, [new Point(8, 16), new(23, 16), new(17, 10)]); graphics.DrawLine(pen, 23, 16, 17, 22); break;
            default: graphics.DrawLine(pen, 10, 16, 22, 16); break;
        }
        nint handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            if (!Native.DestroyIcon(handle))
                Trace.TraceWarning("Could not release the TinyHand tray icon.");
        }
    }
}
