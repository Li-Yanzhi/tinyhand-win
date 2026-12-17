using System.Drawing;
using System.Windows.Forms;

namespace TinyHand;

internal sealed class TrayMenu : IDisposable
{
    private readonly NotifyIcon icon = new() { Icon = SystemIcons.Information, Text = "TinyHand (off)" };
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem toggleItem = new("Turn on"), soundItem = new("Tap sound");

    internal TrayMenu(Func<(Style[] Catalog, Style Current)> pointers, Action<bool> openingChanged,
        Action toggle, Action clear, Action<Style> select, Action toggleSound, Action settings, Action quit)
    {
        var choices = new ToolStripMenuItem("Pointer");
        toggleItem.Click += (_, _) => toggle();
        soundItem.Click += (_, _) => toggleSound();
        menu.Items.AddRange([toggleItem, new ToolStripMenuItem("Clear drawing", null, (_, _) => clear()),
            choices, soundItem, new ToolStripSeparator(), new ToolStripMenuItem("Settings...", null, (_, _) => settings()),
            new ToolStripMenuItem("Quit TinyHand", null, (_, _) => quit())]);
        menu.Opening += (_, _) =>
        {
            openingChanged(true);
            foreach (ToolStripItem old in choices.DropDownItems.Cast<ToolStripItem>().ToArray())
                old.Dispose();
            var (catalog, current) = pointers();
            foreach (var choice in catalog)
                choices.DropDownItems.Add(new ToolStripMenuItem(choice.Name, null, (_, _) => select(choice))
                    { Checked = choice == current });
        };
        menu.Closed += (_, _) => openingChanged(false);
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) toggle(); };
        icon.Visible = true;
    }

    internal void Update(bool active, bool soundOn)
    {
        toggleItem.Text = active ? "Turn off" : "Turn on";
        soundItem.Checked = soundOn;
        icon.Text = active ? "TinyHand (on)" : "TinyHand (off)";
    }

    internal void Warn(string message) => icon.ShowBalloonTip(4000, "TinyHand", message, ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Dispose();
        menu.Dispose();
    }
}
