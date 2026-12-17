using System.Drawing;
using System.Media;
using System.Security;
using System.Windows.Forms;
using FormsButton = System.Windows.Forms.Button;

namespace TinyHand;

internal sealed class SettingsWindow : Form
{
    private readonly Preferences initial;
    private readonly Action<Preferences> apply;
    private readonly ComboBox style = Choice(), ink = Choice(), sound = Choice(), interact = Choice(), language = Choice();
    private readonly NumericUpDown size = new() { Minimum = 8, Maximum = 20 };
    private readonly NumericUpDown fade = new() { Minimum = 0, Maximum = 60 };
    private readonly CheckBox handSound = Check("Hands"), laserSound = Check("Laser"), shadow = Check("Stick shadow"),
        toolbar = Check("Show toolbar"), keepHand = Check("Keep pointer visible"), doubleShift = Check("Double Shift toggles click-through"),
        startup = Check("Start at sign-in"), protocol = Check("Register tinyhand:// links");
    private readonly TextBox toggle = new(), clear = new();
    private readonly CheckedListBox pins = new() { CheckOnClick = true, Height = 96, Dock = DockStyle.Fill };
    private readonly FormsButton remove = new() { Text = UiText.Get("Remove custom hand"), AutoSize = true };

    private sealed record ChoiceItem(string Id, string Label)
    {
        public override string ToString() => Label;
    }
    private SoundPlayer? preview;

    internal SettingsWindow(Preferences settings, Action<Preferences> apply, Func<string, string, Style> import, Action<Style> delete)
    {
        this.apply = apply;
        initial = settings;
        Text = UiText.Get("TinyHand Settings");
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new(570, 650);
        MinimumSize = new(490, 400);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoScroll = true, Padding = new(16), ColumnCount = 2,
        };
        layout.ColumnStyles.Add(new(SizeType.Absolute, 170));
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        Controls.Add(layout);

        foreach (var candidate in settings.Catalog())
            AddStyle(candidate, settings.Pins.Contains(candidate.Id));
        style.SelectedItem = style.Items.Cast<Style>().FirstOrDefault(candidate => candidate.Id == settings.Style) ?? Styles.BuiltIn[0];
        style.SelectedIndexChanged += (_, _) => remove.Enabled = style.SelectedItem is Style { Type: "custom" };
        remove.Enabled = style.SelectedItem is Style { Type: "custom" };
        remove.Click += (_, _) => Run(() =>
        {
            if (style.SelectedItem is not Style { Type: "custom" } selection)
                return;
            if (MessageBox.Show(this, UiText.Format("Remove {0} from TinyHand?", selection.Name), Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            delete(selection);
            style.Items.Remove(selection);
            pins.Items.Remove(selection);
            style.SelectedIndex = 0;
        });
        var importButton = ActionButton("Import transparent PNG...", () => Run(() =>
        {
            using var dialog = new OpenFileDialog { Filter = UiText.Get("PNG images (*.png)") + "|*.png", CheckFileExists = true };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            string name = Path.GetFileNameWithoutExtension(dialog.FileName).Trim();
            if (name.Length == 0)
                throw new InvalidDataException(UiText.Get("Give the PNG a name before importing it."));
            var candidate = import(dialog.FileName, name.Length > 50 ? name[..50] : name);
            AddStyle(candidate, pins.CheckedItems.Count < 8);
            style.SelectedItem = candidate;
        }));
        sound.Items.AddRange(Styles.Sounds);
        sound.SelectedItem = settings.Sound;
        Bind(ink, Styles.Colors.Keys.Select(key => new ChoiceItem(key, UiText.Get(key))), settings.Ink);
        Bind(interact, Preferences.InteractKeys.Keys.Select(key => new ChoiceItem(key, UiText.Get(key))), settings.InteractKey);
        Bind(language, [new("system", UiText.Get("System default")), new("en", "English"), new("zh-CN", "简体中文")],
            settings.Language);
        (size.Value, fade.Value) = (settings.Size, settings.Fade);
        (shadow.Checked, toolbar.Checked, keepHand.Checked, doubleShift.Checked, handSound.Checked, laserSound.Checked)
            = (settings.Shadow, settings.Toolbar, settings.KeepHand, settings.DoubleShift, settings.HandSound, settings.LaserSound);
        (toggle.Text, clear.Text) = (settings.ToggleShortcut, settings.ClearShortcut);
        Run(() => (startup.Checked, protocol.Checked) = (WindowsOptions.StartsWithWindows(), WindowsOptions.OwnsProtocol()));
        startup.Tag = startup.Checked;
        protocol.Tag = protocol.Checked;

        Add("Language", language);
        Add("Pointer", style);
        Add("Custom hands", Row(importButton, remove));
        Add("Toolbar pins (up to 8)", pins);
        Add("Pointer size (% of screen)", Row(size, shadow));
        Add("Appearance", toolbar);
        Add("Ink color", ink);
        Add("Fade seconds (0 = keep)", fade);
        Add("Tap sound", Row(sound, ActionButton("Preview", () => Run(Preview))));
        Add("Play tap sound for", Row(handSound, laserSound));
        Add("Hold to click through", Row(interact, keepHand));
        Add("Click-through gesture", doubleShift);
        Add("Toggle shortcut", toggle);
        Add("Clear shortcut", clear);
        Add("Windows integration", Row(startup, protocol));
        var save = ActionButton("Save", () => Run(Save));
        var cancel = new FormsButton { Text = UiText.Get("Cancel"), DialogResult = DialogResult.Cancel, AutoSize = true };
        Add("", Row(save, cancel));
        AcceptButton = save;
        CancelButton = cancel;

        void Add(string caption, Control control)
        {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = UiText.Get(caption), AutoSize = true, Margin = new(0, 8, 4, 5) }, 0, row);
            control.Margin = new(0, 3, 5, 3);
            layout.Controls.Add(control, 1, row);
        }
    }

    private void AddStyle(Style candidate, bool pinned)
    {
        style.Items.Add(candidate);
        pins.Items.Add(candidate, pinned);
    }

    private void Preview()
    {
        if (sound.SelectedItem is not string choice)
            return;
        preview?.Dispose();
        preview = new SoundPlayer(Styles.SoundPath(choice));
        preview.Play();
    }

    private void Save()
    {
        if (pins.CheckedItems.Count > 8)
            throw new InvalidDataException(UiText.Get("Pin at most eight styles in the toolbar."));
        if (style.SelectedItem is not Style pointer || ink.SelectedItem is not ChoiceItem color
            || sound.SelectedItem is not string tap || interact.SelectedItem is not ChoiceItem pass
            || language.SelectedItem is not ChoiceItem locale)
            throw new InvalidDataException(UiText.Get("Choose a pointer, ink, sound and interaction key."));
        apply(initial with
        {
            Style = pointer.Id, Language = locale.Id, Size = (int)size.Value, Fade = (int)fade.Value, Ink = color.Id, Sound = tap,
            HandSound = handSound.Checked, LaserSound = laserSound.Checked, Shadow = shadow.Checked,
            Toolbar = toolbar.Checked, KeepHand = keepHand.Checked, DoubleShift = doubleShift.Checked, InteractKey = pass.Id,
            ToggleShortcut = toggle.Text.Trim(), ClearShortcut = clear.Text.Trim(),
            Pins = pins.CheckedItems.Cast<Style>().Select(item => item.Id).ToArray(),
        });
        if (!Equals(startup.Tag, startup.Checked))
        {
            WindowsOptions.SetStartWithWindows(startup.Checked);
            startup.Tag = startup.Checked;
        }
        if (!Equals(protocol.Tag, protocol.Checked))
        {
            WindowsOptions.SetProtocol(protocol.Checked);
            protocol.Tag = protocol.Checked;
        }
        DialogResult = DialogResult.OK;
    }

    private void Run(Action operation)
    {
        try { operation(); }
        catch (Exception ex) when (TinyHandApp.FileError(ex) || ex is InvalidOperationException or SecurityException or TimeoutException)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static CheckBox Check(string text) => new() { Text = UiText.Get(text), AutoSize = true };
    private static ComboBox Choice() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private static void Bind(ComboBox box, IEnumerable<ChoiceItem> choices, string selected)
    {
        var items = choices.ToArray();
        box.Items.AddRange(items);
        box.SelectedItem = items.First(item => item.Id == selected);
    }

    private static FormsButton ActionButton(string text, Action action)
    {
        var button = new FormsButton { Text = UiText.Get(text), AutoSize = true };
        button.Click += (_, _) => action();
        return button;
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        row.Controls.AddRange(controls);
        return row;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            preview?.Dispose();
        base.Dispose(disposing);
    }
}
