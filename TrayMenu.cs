using System.Drawing;
using System.Windows.Forms;

namespace TinyHand;

internal sealed class TrayMenu : IDisposable
{
    private readonly NotifyIcon icon = new() { Icon = SystemIcons.Information, Text = "TinyHand (off)" };
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem toggleItem = new(), soundItem = new(), clearItem, settingsItem, quitItem;
    private readonly ToolStripMenuItem choices = new(), languages = new();
    private readonly (string Id, string Label, ToolStripMenuItem Item)[] languageItems;

    internal TrayMenu(Func<(Style[] Catalog, Style Current)> pointers, Action<bool> openingChanged,
        Action toggle, Action clear, Action<Style> select, Action toggleSound, Action<string> changeLanguage, Action settings, Action quit)
    {
        clearItem = new ToolStripMenuItem("", null, (_, _) => clear());
        settingsItem = new ToolStripMenuItem("", null, (_, _) => settings());
        quitItem = new ToolStripMenuItem("", null, (_, _) => quit());
        languageItems = UiText.Languages.Select(option =>
            (option.Id, option.Label, new ToolStripMenuItem("", null, (_, _) => changeLanguage(option.Id)))).ToArray();
        languages.DropDownItems.AddRange(languageItems.Select(option => option.Item).ToArray());
        toggleItem.Click += (_, _) => toggle();
        soundItem.Click += (_, _) => toggleSound();
        menu.Items.AddRange([toggleItem, clearItem, choices, soundItem, new ToolStripSeparator(), languages, settingsItem, quitItem]);
        menu.Opening += (_, _) =>
        {
            openingChanged(true);
            foreach (ToolStripItem old in choices.DropDownItems.Cast<ToolStripItem>().ToArray())
                old.Dispose();
            var (catalog, current) = pointers();
            foreach (var choice in catalog)
                choices.DropDownItems.Add(new ToolStripMenuItem(choice.ToString(), null, (_, _) => select(choice))
                    { Checked = choice == current });
        };
        menu.Closed += (_, _) => openingChanged(false);
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) toggle(); };
        icon.Visible = true;
    }

    internal void Update(bool active, bool soundOn, string language)
    {
        toggleItem.Text = UiText.Get(active ? "Turn off" : "Turn on");
        choices.Text = UiText.Get("Pointer");
        clearItem.Text = UiText.Get("Clear drawing");
        settingsItem.Text = UiText.Get("Settings...");
        quitItem.Text = UiText.Get("Quit TinyHand");
        soundItem.Text = UiText.Get("Tap sound");
        soundItem.Checked = soundOn;
        languages.Text = UiText.Get("Language");
        foreach (var (id, label, item) in languageItems)
        {
            item.Text = UiText.Get(label);
            item.Checked = id == language;
        }
        icon.Text = UiText.Get(active ? "TinyHand (on)" : "TinyHand (off)");
    }

    internal void Warn(string message) => icon.ShowBalloonTip(4000, "TinyHand", message, ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Dispose();
        menu.Dispose();
    }
}
