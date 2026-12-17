using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TinyHand;
using Button = TinyHand.Button;

internal static class Tests
{
    [STAThread]
    private static void Main(string[] args)
    {
        Routing();
        DoubleShift();
        Shortcuts();
        Commands();
        Language();
        LiveLanguage();
        string folder = Path.Combine(Path.GetTempPath(), "TinyHand.Win.Tests." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try { FilesAndArtwork(folder, args is ["--package", var path] ? path : null); }
        finally { Directory.Delete(folder, recursive: true); }
        Pipe();
        if (args is ["--desktop"])
            Desktop();
        Console.WriteLine("TinyHand Windows smoke tests passed.");
    }

    private static void Routing()
    {
        var router = new PressRouter();
        Assert(!router.Route(Button.Left, false, true), "Do not swallow a release for a drag begun before activation.");
        Assert(router.Route(Button.Left, true, true), "Capture a presentation click.");
        Assert(!router.Route(Button.Right, true, false), "Allow an independent toolbar or pass-through click.");
        Assert(!router.Route(Button.Right, false, true), "A passed button must stay passed after the modifier is released.");
        Assert(router.Route(Button.Left, false, false), "Swallow the captured up even if the pointer was just turned off.");
        Assert(router.Captured == Button.None, "All button state should be released.");
        Assert(!router.Route(Button.X1, true, false) && !router.Route(Button.X2, true, false), "Pass extra buttons independently.");
        Assert(!router.Route(Button.X1, false, false) && !router.Route(Button.X2, false, false), "Do not swallow extra button releases.");
    }

    private static void DoubleShift()
    {
        var latch = new ShiftTap();
        latch.Begin(100);
        Assert(!latch.End(150), "One Shift tap should not toggle.");
        latch.Begin(250);
        Assert(latch.End(300), "Two short taps should toggle.");
        latch.Begin(450);
        Assert(!latch.End(900), "Holding Shift should not toggle.");
        latch.Begin(950);
        Assert(!latch.End(1000), "A tap after a hold must start a new pair.");
        latch.Cancel();
        latch.Begin(1050);
        Assert(!latch.End(1100), "Another input between taps cancels the gesture.");
    }

    private static void Shortcuts()
    {
        Assert(Hotkey.TryParse("Ctrl+Alt+H", out var toggle), "The default global shortcut should be valid.");
        Assert(Hotkey.TryParse("Alt+ctrl+h", out var same) && toggle == same, "Modifier order and case should not change a shortcut.");
        Assert(Hotkey.TryParse("Ctrl+F12", out _), "Support a function-key shortcut.");
        Assert(!Hotkey.TryParse("F12", out _) && !Hotkey.TryParse("Ctrl+Ctrl+H", out _)
            && !Hotkey.TryParse("Ctrl+Alt+123", out _), "Reject shortcuts that are ambiguous or would capture ordinary typing.");
    }

    private static void Commands()
    {
        Assert(Command.TryParse("tinyhand://style/laser", out var command) && command == new Command("style", "laser"), "Parse style selection.");
        Assert(Command.TryParse("TINYHAND://sound/off", out command) && command == new Command("sound", "off"), "Parse sound state.");
        foreach (var invalid in new[] { "https://toggle", "tinyhand://style/../../a", "tinyhand://on/extra", "tinyhand://sound/%6Fn", "tinyhand://clear?x=y", "tinyhand://sound/maybe" })
            Assert(!Command.TryParse(invalid, out _), "Reject unrecognized command: " + invalid);
    }

    private static void Language()
    {
        var zh = CultureInfo.GetCultureInfo("zh-CN");
        var en = CultureInfo.GetCultureInfo("en-US");
        Assert(UiText.UsesChinese("system", zh) && !UiText.UsesChinese("system", en)
            && UiText.UsesChinese("zh-CN", en) && !UiText.UsesChinese("en", zh), "Explicit language must override the system default.");
        UiText.SetLanguage("zh-CN");
        Assert(Styles.Laser.ToString() == "激光点" && new Style("custom", "Laser dot", "custom", 0).ToString() == "Laser dot",
            "Translate built-in names but never custom names.");
        Assert(UiText.Format("Unknown TinyHand style: {0}", "example") == "未知的 TinyHand 样式：example",
            "Localized errors must preserve parameter values.");
        UiText.SetLanguage("en");
        Assert(Styles.Laser.ToString() == "Laser dot", "Switching back to English must take effect.");
    }

    private static void LiveLanguage()
    {
        UiText.SetLanguage("en");
        var changes = new List<string>();
        using var window = new SettingsWindow(new Preferences { Language = "en" },
            _ => throw new InvalidOperationException("Switching language must not save other settings."),
            id => { changes.Add(id); UiText.SetLanguage(id); },
            (_, _) => throw new InvalidOperationException("Unexpected hand import."),
            _ => throw new InvalidOperationException("Unexpected hand removal."));

        var controls = Descendants(window).ToArray();
        var language = controls.OfType<ComboBox>().Single(box => ChoiceIndex(box, "English") >= 0);
        var color = controls.OfType<ComboBox>().Single(box => ChoiceIndex(box, "Red") >= 0);
        var shortcut = controls.OfType<TextBox>().Single(box => box.Text == "Ctrl+Alt+H");
        var pins = controls.OfType<CheckedListBox>().Single();
        var extra = Styles.BuiltIn.Single(item => item.Id == "pink");
        pins.SetItemChecked(pins.Items.IndexOf(extra), true);
        color.SelectedIndex = ChoiceIndex(color, "Red");
        shortcut.Text = "Ctrl+Alt+J";

        language.SelectedIndex = ChoiceIndex(language, "简体中文");
        Assert(window.Text == "TinyHand 设置" && controls.OfType<Label>().Any(label => label.Text == "语言")
            && color.Text == "红色", "The open Settings window must update immediately in Chinese.");
        Assert(shortcut.Text == "Ctrl+Alt+J" && pins.CheckedItems.Contains(extra),
            "Switching language must preserve pending settings edits.");

        language.SelectedIndex = ChoiceIndex(language, "English");
        Assert(window.Text == "TinyHand Settings" && color.Text == "Red" && changes.SequenceEqual(["zh-CN", "en"]),
            "Switching back must update the open window and save each language only once.");

        static int ChoiceIndex(ComboBox box, string label) =>
            Array.FindIndex(box.Items.Cast<object>().ToArray(), item => item.ToString() == label);

        static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control child in root.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }
    }

    private static void FilesAndArtwork(string folder, string? package)
    {
        var files = new LocalFiles(folder);
        var settings = files.Load() with { Style = "laser", Fade = 0, InteractKey = "Ctrl", Language = "zh-CN" };
        files.Save(settings);
        var saved = files.Load();
        Assert(saved.Style == "laser" && saved.Fade == 0 && saved.InteractKey == "Ctrl" && saved.Language == "zh-CN",
            "Preferences, including language selection, must round-trip.");
        string assets = Path.Combine(package ?? AppContext.BaseDirectory, "assets");
        Assert(saved.Catalog().Count(s => s.Type == "hand") == 36, "All 36 upstream hand styles must be available.");
        foreach (var style in saved.Catalog().Where(s => s.Type == "hand"))
        {
            try
            {
                var art = HandArt.Load(Path.Combine(assets, $"hand_{style.Id}.png"), custom: false);
                Assert(art.Rod is not null && art.TipX is > 0 and < 1 && art.RodX is > 0 and < 1, "Invalid hand geometry: " + style.Id);
                if (package is not null)
                {
                    var original = HandArt.Load(files.ArtPath(style), custom: false);
                    Assert(Math.Abs(art.TipX - original.TipX) < 0.03 && Math.Abs(art.RodX - original.RodX) < 0.03,
                        "Downscaling moved the tip or rod: " + style.Id);
                }
            }
            catch (InvalidDataException ex) { throw new InvalidOperationException("Could not load built-in style " + style.Id, ex); }
        }
        Assert(Styles.Sounds.Length == 15 && Styles.Sounds.All(name => File.Exists(Path.Combine(assets, "sounds", $"tap_{name}.wav"))),
            "Ship every available tap sound.");
        if (package is not null)
        {
            var entries = new DirectoryInfo(package).EnumerateFiles("*", SearchOption.AllDirectories).ToArray();
            long total = entries.Sum(file => file.Length);
            long app = entries.Where(file => !file.Name.StartsWith("unins", StringComparison.OrdinalIgnoreCase)).Sum(file => file.Length);
            Assert(File.Exists(Path.Combine(package, "TinyHand.Win.exe")) && File.Exists(Path.Combine(package, "LICENSE")),
                "The package must include the executable and upstream license.");
            Assert(!File.Exists(Path.Combine(package, "coreclr.dll")), "The framework-dependent build must not bundle the runtime.");
            Assert(app <= 12 * 1024 * 1024 && total <= 20 * 1024 * 1024,
                $"Size budget exceeded: {app:N0} app bytes, {total:N0} total bytes including the uninstaller.");
            Console.WriteLine($"App payload: {app:N0} bytes; installed directory: {total:N0} bytes.");
        }

        string custom = Path.Combine(folder, "custom.png");
        var pixels = new byte[64 * 64 * 4];
        for (int y = 5; y < 58; y++)
            for (int x = 20; x < (y < 27 ? 27 : 45); x++)
            {
                int i = (y * 64 + x) * 4;
                pixels[i + 2] = 220; pixels[i + 3] = 255;
            }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, pixels, 64 * 4)));
        using (var stream = File.Create(custom))
            encoder.Save(stream);
        var imported = HandArt.Load(custom, custom: true);
        Assert(imported.Rod is null && imported.Hand.PixelWidth < 64 && imported.TipX < imported.RodX && imported.Ink == 0xDC0000,
            "Import must crop transparent padding, place the tip, and derive the ink color.");

        UiText.SetLanguage("zh-CN");
        files.State(true, Styles.Laser, false, saved.Catalog());
        UiText.SetLanguage("en");
        using var state = JsonDocument.Parse(File.ReadAllText(files.StatePath));
        Assert(state.RootElement.GetProperty("active").GetBoolean() && state.RootElement.GetProperty("style").GetString() == "laser"
            && state.RootElement.GetProperty("styles").EnumerateArray().Any(s => s.GetProperty("type").GetString() == "laser"
                && s.GetProperty("name").GetString() == "Laser dot"),
            "State must expose the correct automation fields.");
    }

    private static void Pipe()
    {
        string name = "TinyHand.Win.Test." + Guid.NewGuid().ToString("N");
        var result = new TaskCompletionSource<Command>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pipe = new CommandPipe(name, command => result.TrySetResult(command),
            error => result.TrySetException(new InvalidOperationException(error)));
        CommandPipe.Send(name, "tinyhand://clear");
        Assert(result.Task.WaitAsync(TimeSpan.FromSeconds(4)).GetAwaiter().GetResult() == new Command("clear"),
            "The same-user command pipe must deliver a real client request.");
    }

    private static void Desktop()
    {
        using var source = new Overlay(new Rectangle(-30000, -30000, 640, 480));
        var art = HandArt.Load(new LocalFiles(Path.GetTempPath()).ArtPath(Styles.BuiltIn[0]), custom: false);
        var start = new Point(-29800, -29800);
        source.Press(start, left: true, 0);
        source.Drag(new(start.X + 2, start.Y + 1), arrow: false, Styles.Purple);
        Assert(!source.Drawing, "A click must not start a stroke.");
        source.Drag(new(start.X + 60, start.Y + 20), arrow: true, Styles.Purple);
        Assert(source.Drawing, "A held drag should start a stroke.");
        source.Release(new(start.X + 80, start.Y + 28), arrow: true, Styles.Purple, 0.2, 1);
        source.Frame(start, art, visible: true, 13, shadow: true, 0.3);
        source.Frame(start, null, visible: true, 13, shadow: false, 1.4);
        source.Frame(start, art, visible: false, 13, shadow: true, 2);
        using var input = new InputCapture();
        input.Configure(new(System.Windows.Forms.Keys.None, false, true, Rectangle.Empty, []));
        input.Start();
        input.Stop(sessionEnded: true);
        Console.WriteLine("Native overlay, drawing and pass-only hooks verified.");
    }

    private static void Assert(bool value, string error)
    {
        if (!value)
            throw new InvalidOperationException(error);
    }
}
