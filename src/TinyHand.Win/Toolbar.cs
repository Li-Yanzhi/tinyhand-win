using System.Drawing;
using System.Windows.Forms;

namespace TinyHand;

internal sealed class Toolbar : Form
{
    private readonly FlowLayoutPanel buttons = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Padding = new(6),
        BackColor = SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(34, 30, 43),
        ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Color.White,
    };
    private readonly ContextMenuStrip overflow = new();
    private ToolAction[] pinned = [], essential = [];
    private string? modeLabel;
    private Rectangle workArea;
    private int layoutDpi;
    private bool layoutPending;

    private sealed record ToolAction(string Label, Action Click, bool Selected = false);

    internal bool IsMenuOpen => overflow.Visible;
    internal bool ShowsMode { get; private set; }
    internal event Action? MenuChanged;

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
        overflow.Opened += (_, _) => MenuChanged?.Invoke();
        overflow.Closed += (_, _) =>
        {
            MenuChanged?.Invoke();
            if (layoutPending && IsHandleCreated && !Disposing && !IsDisposed)
                BeginInvoke(ApplyLayout);
        };
    }

    internal void HideActions()
    {
        overflow.Close();
        Hide();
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
        bool reflow = workArea.Width != available.Width || layoutDpi != DeviceDpi;
        workArea = available;
        layoutPending |= reflow;
        ApplyLayout();
    }

    private void Position()
    {
        if (workArea.IsEmpty)
            return;
        var size = buttons.GetPreferredSize(Size.Empty);
        Location = new(workArea.Left + Math.Max(0, (workArea.Width - size.Width) / 2),
            workArea.Bottom - size.Height - Math.Max(6, DeviceDpi / 8));
    }

    internal void UpdateButtons(IEnumerable<Style> items, Style current, bool soundOn, PointerMode mode,
        Action<Style> pick, Action sound, Action clear, Action undo, Action exit)
    {
        pinned = items.Select(item => new ToolAction(item.ToString(), () => pick(item), item == current)).ToArray();
        essential =
        [
            new(UiText.Get("Undo"), undo), new(UiText.Get("Clear"), clear), new(UiText.Get("Exit"), exit),
            new(UiText.Get(soundOn ? "Mute" : "Unmute"), sound),
        ];
        modeLabel = mode == PointerMode.Off ? null : TrayMenu.ModeLabel(mode);
        layoutPending = true;
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        if (IsDisposed || Disposing || IsMenuOpen)
            return;
        if (layoutPending)
        {
            layoutPending = false;
            Rebuild();
        }
        Position();
    }

    private void Rebuild()
    {
        layoutDpi = DeviceDpi;
        foreach (ToolStripItem old in overflow.Items.Cast<ToolStripItem>().ToArray())
            old.Dispose();
        buttons.SuspendLayout();
        try
        {
            ShowsMode = false;
            foreach (Control old in buttons.Controls.Cast<Control>().ToArray())
                old.Dispose();
            var actions = essential.Concat(pinned).Select(action => (Action: action, Button: CreateButton(action))).ToArray();
            var status = modeLabel is null ? null : new Label { Text = modeLabel, AutoSize = true, Margin = new(4, 9, 4, 0) };
            static int WidthOf(Control control) => control.GetPreferredSize(Size.Empty).Width + control.Margin.Horizontal;
            int space = workArea.IsEmpty ? int.MaxValue : workArea.Width - buttons.Padding.Horizontal;
            if (actions.Sum(item => WidthOf(item.Button)) + (status is null ? 0 : WidthOf(status)) <= space)
            {
                if (status is not null)
                {
                    buttons.Controls.Add(status);
                    ShowsMode = true;
                }
                buttons.Controls.AddRange(actions.Select(item => item.Button).ToArray());
                return;
            }

            var more = CreateButton(UiText.Get("More..."));
            more.ContextMenuStrip = overflow;
            more.Click += (_, _) => overflow.Show(more, Point.Empty, ToolStripDropDownDirection.AboveRight);
            space -= WidthOf(more);
            if (status is not null)
            {
                int width = WidthOf(status);
                if (width <= space)
                {
                    buttons.Controls.Add(status);
                    space -= width;
                    ShowsMode = true;
                }
                else
                {
                    overflow.Items.Add(new ToolStripMenuItem(status.Text) { Enabled = false });
                    status.Dispose();
                }
            }
            foreach (var (action, button) in actions)
            {
                int width = WidthOf(button);
                if (width <= space)
                {
                    buttons.Controls.Add(button);
                    space -= width;
                }
                else
                {
                    button.Dispose();
                    overflow.Items.Add(new ToolStripMenuItem(action.Label, null, (_, _) => action.Click()) { Checked = action.Selected });
                }
            }
            buttons.Controls.Add(more);
        }
        finally { buttons.ResumeLayout(performLayout: true); }
    }

    private static System.Windows.Forms.Button CreateButton(ToolAction action)
    {
        var button = CreateButton(action.Label, action.Selected);
        button.Click += (_, _) => action.Click();
        return button;
    }

    private static System.Windows.Forms.Button CreateButton(string label, bool selected = false)
    {
        bool contrast = SystemInformation.HighContrast;
        var button = new System.Windows.Forms.Button
        {
            Text = label, AutoSize = true, FlatStyle = FlatStyle.Flat, TabStop = false,
            Padding = new(3, 0, 3, 0), ForeColor = contrast ? SystemColors.HighlightText : Color.White,
            BackColor = contrast ? SystemColors.Highlight : selected ? Color.FromArgb(100, 60, 170) : Color.FromArgb(57, 48, 71),
        };
        button.FlatAppearance.BorderSize = selected ? 1 : 0;
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            overflow.Dispose();
        base.Dispose(disposing);
    }
}
