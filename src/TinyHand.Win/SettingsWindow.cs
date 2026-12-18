using System.Drawing;
using System.Media;
using System.Security;
using System.Windows.Media.Imaging;
using System.Windows.Forms;
using FormsButton = System.Windows.Forms.Button;

namespace TinyHand;

internal sealed class SettingsWindow : Form
{
    private readonly Preferences initial;
    private readonly Action<Preferences> apply;
    private readonly Func<Style, string> artPath;
    private readonly ComboBox style = Choice(), ink = Choice(), sound = Choice(), interact = Choice(), language = Choice();
    private readonly NumericUpDown size = new() { Minimum = 8, Maximum = 20 };
    private readonly NumericUpDown fade = new() { Minimum = 0, Maximum = 60 };
    private readonly CheckBox handSound, laserSound, shadow, toolbar, keepHand, doubleShift, startup, protocol;
    private readonly ShortcutBox toggle, clear;
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    private readonly TabPage controlsPage;
    private readonly ErrorProvider errors = new() { BlinkStyle = ErrorBlinkStyle.NeverBlink };
    private readonly PictureBox pointerPreview = new()
        { Width = 60, Height = 60, SizeMode = PictureBoxSizeMode.Zoom, TabStop = false };
    private readonly CheckedListBox pins = new() { CheckOnClick = true, Height = 96, Dock = DockStyle.Fill };
    private readonly FormsButton remove;
    private readonly List<(Control Control, string Label)> captions = [];
    private string currentLanguage;
    private bool translating;

    private sealed record ChoiceItem(string Id, string Label)
    {
        public override string ToString() => Label;
    }
    private SoundPlayer? preview;

    internal SettingsWindow(Preferences settings, Action<Preferences> apply, Action<string> changeLanguage,
        Func<string, string, Style> import, Action<Style> delete, Func<Style, string> artPath, Func<bool, bool> setShortcutRecording)
    {
        this.apply = apply;
        this.artPath = artPath;
        toggle = new ShortcutBox(setShortcutRecording);
        clear = new ShortcutBox(setShortcutRecording);
        initial = settings;
        currentLanguage = settings.Language;
        Translate(this, "TinyHand Settings");
        handSound = Check("Hands");
        laserSound = Check("Laser");
        shadow = Check("Stick shadow");
        toolbar = Check("Show toolbar");
        keepHand = Check("Keep pointer visible");
        doubleShift = Check("Double Shift toggles click-through");
        startup = Check("Start at sign-in");
        protocol = Check("Register tinyhand:// links");
        remove = Translate(new FormsButton { AutoSize = true }, "Remove custom hand");
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new(610, 540);
        MinimumSize = new(490, 400);
        errors.ContainerControl = this;
        var (appearancePage, appearance) = Section("Appearance");
        var (inputPage, inputs) = Section("Controls");
        controlsPage = inputPage;
        var (generalPage, general) = Section("General");
        tabs.TabPages.AddRange([appearancePage, inputPage, generalPage]);
        var shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new(12), ColumnCount = 1, RowCount = 2,
        };
        shell.RowStyles.Add(new(SizeType.Percent, 100));
        shell.RowStyles.Add(new(SizeType.AutoSize));
        shell.Controls.Add(tabs, 0, 0);
        Controls.Add(shell);

        foreach (var candidate in settings.Catalog())
            AddStyle(candidate, settings.Pins.Contains(candidate.Id));
        style.SelectedItem = style.Items.Cast<Style>().FirstOrDefault(candidate => candidate.Id == settings.Style) ?? Styles.BuiltIn[0];
        style.SelectedIndexChanged += (_, _) =>
        {
            remove.Enabled = style.SelectedItem is Style { Type: "custom" };
            if (!translating)
                RefreshPointerPreview();
        };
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
        Bind(ink, Styles.Colors.Keys.Select(key => (key, key)), settings.Ink);
        Bind(interact, Preferences.InteractKeys.Keys.Select(key => (key, key)), settings.InteractKey);
        Bind(language, UiText.Languages, currentLanguage);
        language.SelectedIndexChanged += (_, _) =>
        {
            if (translating || language.SelectedItem is not ChoiceItem option || option.Id == currentLanguage)
                return;
            if (Run(() => changeLanguage(option.Id)))
                RefreshLanguage(option.Id);
            else
                Bind(language, UiText.Languages, currentLanguage);
        };
        (size.Value, fade.Value) = (settings.Size, settings.Fade);
        (shadow.Checked, toolbar.Checked, keepHand.Checked, doubleShift.Checked, handSound.Checked, laserSound.Checked)
            = (settings.Shadow, settings.Toolbar, settings.KeepHand, settings.DoubleShift, settings.HandSound, settings.LaserSound);
        (toggle.Text, clear.Text) = (settings.ToggleShortcut, settings.ClearShortcut);
        Run(() => (startup.Checked, protocol.Checked) = (WindowsOptions.StartsWithWindows(), WindowsOptions.OwnsProtocol()));
        startup.Tag = startup.Checked;
        protocol.Tag = protocol.Checked;

        Add(appearance, "Pointer", Row(style, pointerPreview));
        Add(appearance, "Custom hands", Row(importButton, remove));
        Add(appearance, "", Note("Imported and removed hands are saved immediately."));
        Add(appearance, "Toolbar pins (up to 8)", pins);
        Add(appearance, "Pointer size (% of screen)", Row(size, shadow));
        Add(appearance, "", toolbar);
        Add(appearance, "Ink color", ink);
        Add(appearance, "Fade seconds (0 = keep)", fade);
        Add(appearance, "Tap sound", Row(sound, ActionButton("Preview", () => Run(Preview))));
        Add(appearance, "Play tap sound for", Row(handSound, laserSound));
        Add(inputs, "Hold to click through", Row(interact, keepHand));
        Add(inputs, "", doubleShift);
        Add(inputs, "Toggle shortcut", ShortcutRow(toggle, "Toggle shortcut"));
        Add(inputs, "Clear shortcut", ShortcutRow(clear, "Clear shortcut"));
        Add(inputs, "", Note("Use Ctrl or Alt with a letter, digit, or function key."));
        Add(inputs, "", shortcutError);
        Add(general, "Language", language);
        Add(general, "", Note("Language changes are saved immediately."));
        Add(general, "Windows integration", Row(startup, protocol));
        var save = ActionButton("Save", () => Run(Save));
        var cancel = Translate(new FormsButton { DialogResult = DialogResult.Cancel, AutoSize = true }, "Cancel");
        var actions = Row(save, cancel);
        actions.FlowDirection = FlowDirection.RightToLeft;
        actions.Controls.SetChildIndex(cancel, 0);
        shell.Controls.Add(actions, 0, 1);
        AcceptButton = save;
        CancelButton = cancel;
        toggle.TextChanged += (_, _) => ClearShortcutError(toggle);
        clear.TextChanged += (_, _) => ClearShortcutError(clear);
        RefreshPointerPreview();

        (TabPage, TableLayoutPanel) Section(string caption)
        {
            var tab = Translate(new TabPage(), caption);
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, AutoScroll = true, Padding = new(12), ColumnCount = 2,
            };
            layout.ColumnStyles.Add(new(SizeType.Percent, 33));
            layout.ColumnStyles.Add(new(SizeType.Percent, 67));
            tab.Controls.Add(layout);
            return (tab, layout);
        }

        void Add(TableLayoutPanel layout, string caption, Control control)
        {
            bool labeled = caption.Length != 0;
            int row = layout.RowCount++;
            layout.RowStyles.Add(new(SizeType.AutoSize));
            if (labeled)
            {
                var label = Translate(new Label { AutoSize = true, Margin = new(0, 8, 4, 5) }, caption);
                layout.Controls.Add(label, 0, row);
                var field = control is FlowLayoutPanel && control.Controls.Count > 0 ? control.Controls[0] : control;
                if (field is ComboBox or TextBox or NumericUpDown or CheckedListBox)
                {
                    field.AccessibleName = label.Text;
                    label.TextChanged += (_, _) => field.AccessibleName = label.Text;
                    label.Click += (_, _) => field.Focus();
                }
            }
            control.Margin = new(0, 3, 12, 3);
            layout.Controls.Add(control, labeled ? 1 : 0, row);
            if (!labeled)
                layout.SetColumnSpan(control, 2);
        }
    }

    internal void RefreshLanguage(string preference)
    {
        currentLanguage = preference;
        translating = true;
        SuspendLayout();
        try
        {
            foreach (var (control, label) in captions)
                control.Text = UiText.Get(label);
            Bind(language, UiText.Languages, preference);
            if (ink.SelectedItem is ChoiceItem color)
                Bind(ink, Styles.Colors.Keys.Select(key => (key, key)), color.Id);
            if (interact.SelectedItem is ChoiceItem key)
                Bind(interact, Preferences.InteractKeys.Keys.Select(value => (value, value)), key.Id);

            var selected = style.SelectedItem;
            var styles = style.Items.Cast<Style>().ToArray();
            var pinned = pins.CheckedItems.Cast<Style>().ToHashSet();
            style.Items.Clear();
            pins.Items.Clear();
            foreach (var candidate in styles)
                AddStyle(candidate, pinned.Contains(candidate));
            style.SelectedItem = selected;
        }
        finally
        {
            translating = false;
            ResumeLayout(performLayout: true);
        }
        errors.Clear();
        shortcutError.Visible = false;
        if (style.SelectedItem is Style selectedStyle)
            pointerPreview.AccessibleName = UiText.Format("Preview of {0}", selectedStyle);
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

    private void RefreshPointerPreview()
    {
        var old = pointerPreview.Image;
        pointerPreview.Image = null;
        old?.Dispose();
        if (style.SelectedItem is not Style candidate)
            return;
        pointerPreview.AccessibleName = UiText.Format("Preview of {0}", candidate);
        Run(() =>
        {
            if (candidate == Styles.Laser)
            {
                var dot = new Bitmap(60, 60);
                using var graphics = Graphics.FromImage(dot);
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                graphics.FillEllipse(Brushes.Firebrick, 22, 22, 16, 16);
                graphics.FillEllipse(Brushes.MistyRose, 27, 27, 6, 6);
                pointerPreview.Image = dot;
                return;
            }
            using var source = File.OpenRead(artPath(candidate));
            var preview = new BitmapImage();
            preview.BeginInit();
            preview.DecodePixelWidth = 120;
            preview.CacheOption = BitmapCacheOption.OnLoad;
            preview.StreamSource = source;
            preview.EndInit();
            using var thumbnail = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(preview));
            encoder.Save(thumbnail);
            thumbnail.Position = 0;
            using var image = Image.FromStream(thumbnail);
            pointerPreview.Image = new Bitmap(image);
        });
    }

    private void Save()
    {
        toggle.EndRecording();
        clear.EndRecording();
        const string invalidShortcut = "Use Ctrl or Alt with a letter, digit, or function key.";
        if (!Hotkey.TryParse(toggle.Text, out var toggleKey))
        {
            ShortcutError(toggle, UiText.Get(invalidShortcut));
            return;
        }
        if (!Hotkey.TryParse(clear.Text, out var clearKey))
        {
            ShortcutError(clear, UiText.Get(invalidShortcut));
            return;
        }
        if (toggleKey == clearKey)
        {
            ShortcutError(clear, UiText.Get("Use a different shortcut for clearing annotations."));
            return;
        }
        if (pins.CheckedItems.Count > 8)
            throw new InvalidDataException(UiText.Get("Pin at most eight styles in the toolbar."));
        if (style.SelectedItem is not Style pointer || ink.SelectedItem is not ChoiceItem color
            || sound.SelectedItem is not string tap || interact.SelectedItem is not ChoiceItem pass)
            throw new InvalidDataException(UiText.Get("Choose a pointer, ink, sound and interaction key."));
        try
        {
            apply(initial with
            {
                Style = pointer.Id, Size = (int)size.Value, Fade = (int)fade.Value, Ink = color.Id, Sound = tap,
                HandSound = handSound.Checked, LaserSound = laserSound.Checked, Shadow = shadow.Checked,
                Toolbar = toolbar.Checked, KeepHand = keepHand.Checked, DoubleShift = doubleShift.Checked, InteractKey = pass.Id,
                ToggleShortcut = toggle.Text.Trim(), ClearShortcut = clear.Text.Trim(),
                Pins = pins.CheckedItems.Cast<Style>().Select(item => item.Id).ToArray(),
            });
        }
        catch (ShortcutRegistrationException ex)
        {
            ShortcutError(ex.Clear ? clear : toggle, ex.Message);
            return;
        }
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

    private void ShortcutError(ShortcutBox field, string message)
    {
        errors.Clear();
        tabs.SelectedTab = controlsPage;
        field.Focus();
        errors.SetError(field, message);
        shortcutError.Text = message;
        shortcutError.Visible = true;
    }

    private void ClearShortcutError(ShortcutBox field)
    {
        if (errors.GetError(field).Length == 0)
            return;
        errors.SetError(field, "");
        shortcutError.Visible = false;
    }

    private readonly Label shortcutError = new() { AutoSize = true, Visible = false, AccessibleRole = AccessibleRole.Alert };

    private FlowLayoutPanel ShortcutRow(ShortcutBox field, string caption)
    {
        var record = ActionButton("Record", field.BeginRecording);
        var hint = Note("Press a shortcut or Esc to cancel.");
        hint.Visible = false;
        field.RecordingChanged += () => hint.Visible = field.Recording;
        void Rename() => record.AccessibleName = UiText.Format("Record: {0}", UiText.Get(caption));
        Rename();
        record.TextChanged += (_, _) => Rename();
        return Row(field, record, hint);
    }

    private Label Note(string text) => Translate(new Label { AutoSize = true, MaximumSize = new(420, 0) }, text);

    private sealed class ShortcutBox(Func<bool, bool> setShortcutRecording) : TextBox
    {
        internal bool Recording { get; private set; }
        internal event Action? RecordingChanged;

        internal void BeginRecording()
        {
            if (Recording || !Focus() || !setShortcutRecording(true))
                return;
            Recording = true;
            RecordingChanged?.Invoke();
        }

        internal void EndRecording()
        {
            if (!Recording)
                return;
            Recording = false;
            setShortcutRecording(false);
            RecordingChanged?.Invoke();
        }

        protected override void OnLeave(EventArgs e)
        {
            EndRecording();
            base.OnLeave(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!Recording || keyData is Keys.Tab or (Keys.Shift | Keys.Tab))
                return base.ProcessCmdKey(ref msg, keyData);
            if (keyData == Keys.Escape)
                EndRecording();
            else if (Hotkey.TryCapture(keyData, out string shortcut))
            {
                Text = shortcut;
                EndRecording();
            }
            return true;
        }
    }

    private bool Run(Action operation)
    {
        try { operation(); return true; }
        catch (Exception ex) when (TinyHandApp.FileError(ex) || ex is InvalidOperationException or SecurityException or TimeoutException)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private T Translate<T>(T control, string label) where T : Control
    {
        captions.Add((control, label));
        control.Text = UiText.Get(label);
        return control;
    }

    private CheckBox Check(string text) => Translate(new CheckBox { AutoSize = true }, text);
    private static ComboBox Choice() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private static void Bind(ComboBox box, IEnumerable<(string Id, string Label)> choices, string selected)
    {
        var items = choices.Select(option => new ChoiceItem(option.Id, UiText.Get(option.Label))).ToArray();
        box.Items.Clear();
        box.Items.AddRange(items);
        box.SelectedItem = items.First(item => item.Id == selected);
    }

    private FormsButton ActionButton(string text, Action action)
    {
        var button = Translate(new FormsButton { AutoSize = true }, text);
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
        {
            toggle.EndRecording();
            clear.EndRecording();
            preview?.Dispose();
            pointerPreview.Image?.Dispose();
            errors.Dispose();
        }
        base.Dispose(disposing);
    }
}
