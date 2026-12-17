using System.Drawing;
using System.Windows.Forms;

namespace TinyHand;

internal sealed class Toolbar : Form
{
    private readonly FlowLayoutPanel buttons = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Padding = new(6),
        BackColor = Color.FromArgb(34, 30, 43), ForeColor = Color.White,
    };
    private Rectangle workArea;

    internal Toolbar()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        ShowInTaskbar = false;
        TopMost = true;
        Controls.Add(buttons);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.NoActivate | Native.ToolWindow;
            return cp;
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0021)
            message.Result = 3;
        else
            base.WndProc(ref message);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Place(workArea);
    }

    internal void Place(Rectangle available)
    {
        if (available.IsEmpty)
            return;
        workArea = available;
        var size = buttons.GetPreferredSize(Size.Empty);
        Location = new(available.Left + Math.Max(0, (available.Width - size.Width) / 2),
            available.Bottom - size.Height - Math.Max(6, DeviceDpi / 8));
    }

    internal void UpdateButtons(IEnumerable<Style> items, Style current, bool soundOn, bool through,
        Action<Style> pick, Action sound, Action clear, Action exit)
    {
        buttons.SuspendLayout();
        foreach (Control old in buttons.Controls.Cast<Control>().ToArray())
            old.Dispose();
        foreach (var item in items)
            Add(item.ToString(), () => pick(item), item == current);
        if (through)
            buttons.Controls.Add(new Label { Text = UiText.Get("Click-through"), AutoSize = true, Margin = new(4, 9, 4, 0) });
        Add(UiText.Get(soundOn ? "Mute" : "Unmute"), sound);
        Add(UiText.Get("Clear"), clear);
        Add(UiText.Get("Exit"), exit);
        buttons.ResumeLayout(performLayout: true);
        Place(workArea);
    }

    private void Add(string text, Action clicked, bool active = false)
    {
        var button = new System.Windows.Forms.Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, TabStop = false,
            Padding = new(3, 0, 3, 0), ForeColor = Color.White,
            BackColor = active ? Color.FromArgb(100, 60, 170) : Color.FromArgb(57, 48, 71),
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => clicked();
        buttons.Controls.Add(button);
    }
}
