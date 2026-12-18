using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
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
        Updates().GetAwaiter().GetResult();
        Routing();
        DoubleShift();
        DrawingHistory();
        Shortcuts();
        Commands();
        Language();
        LiveLanguage();
        ToolbarFit();
        string folder = Path.Combine(Path.GetTempPath(), "TinyHand.Win.Tests." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            QuickStartStorage(Path.Combine(folder, "guide"));
            FilesAndArtwork(folder, args is ["--package", var path] ? path : null);
            if (args is ["--desktop"])
                AppShutdown(Path.Combine(folder, "shutdown"));
        }
        finally { Directory.Delete(folder, recursive: true); }
        Pipe();
        if (args is ["--desktop"])
            Desktop();
        Console.WriteLine("TinyHand Windows smoke tests passed.");
    }

    private static async Task Updates()
    {
        byte[] installer = [0x4D, 0x5A, 1, 2, 3];
        string digest = "sha256:" + Convert.ToHexString(SHA256.HashData(installer)).ToLowerInvariant();
        string Metadata(string tag = "v0.3.0", bool prerelease = false, string? hash = null, string? url = null) =>
            JsonSerializer.Serialize(new
            {
                tag_name = tag, draft = false, prerelease,
                assets = new[] { new
                {
                    name = "TinyHand.Win-Setup-x64.exe", size = installer.Length, digest = hash ?? digest,
                    browser_download_url = url ?? $"https://github.com/Li-Yanzhi/tinyhand-win/releases/download/{tag}/TinyHand.Win-Setup-x64.exe",
                } },
            });
        var current = new Version(0, 2, 0, 0);
        Assert(UpdateRelease.Parse(Metadata(), current)?.Version == new Version(0, 3, 0), "Select a newer stable release.");
        Assert(UpdateRelease.Parse(Metadata("v2026.1218.7"), current)?.Version == new Version(2026, 1218, 7)
            && UpdateRelease.Parse(Metadata("v2026.1218.7"), new Version(2026, 1218, 8, 0)) is null,
            "Date-based releases must upgrade old clients without downgrading a newer build from the same day.");
        Assert(UpdateRelease.Parse(Metadata("v0.2.0"), current) is null
            && UpdateRelease.Parse(Metadata("v0.1.0"), current) is null
            && UpdateRelease.Parse(Metadata(prerelease: true), current) is null, "Do not downgrade or install a prerelease.");
        foreach (string invalid in new[]
        {
            Metadata(hash: "sha256:invalid"),
            Metadata(url: "https://example.com/TinyHand.Win-Setup-x64.exe"),
            Metadata("latest"),
        })
        {
            try { UpdateRelease.Parse(invalid, current); throw new Exception("Unsafe release metadata was accepted."); }
            catch (InvalidDataException) { }
        }

        string folder = Path.Combine(Path.GetTempPath(), "TinyHand.Win.UpdateTests." + Guid.NewGuid().ToString("N"));
        int downloads = 0;
        bool corrupt = false, cancelDownload = false;
        var stages = new List<UpdateStatus>();
        var progress = new UpdateProgress(stages.Add);
        using var cancellation = new CancellationTokenSource();
        using var handler = new UpdateHandler(request =>
        {
            if (request.RequestUri?.Host == "api.github.com")
            {
                Assert(request.Headers.UserAgent.Count > 0, "GitHub update requests must include a User-Agent.");
                return new(HttpStatusCode.OK) { Content = new StringContent(Metadata()) };
            }
            downloads++;
            if (cancelDownload)
            {
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
            }
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(corrupt ? [0x4D, 0x5A, 9, 9, 9] : installer) };
        });
        using var client = new HttpClient(handler);
        var service = new UpdateService(client, folder);
        try
        {
            var ready = await service.CheckAsync(current, CancellationToken.None, progress).ConfigureAwait(false)
                ?? throw new Exception("A newer installer should be downloaded.");
            Assert(File.ReadAllBytes(ready.Path).SequenceEqual(installer) && downloads == 1
                && stages.SequenceEqual([UpdateStatus.Downloading]), "Report a real download and save the verified installer.");
            await service.CheckAsync(current, CancellationToken.None, progress).ConfigureAwait(false);
            Assert(downloads == 1 && stages.Count == 1, "Reuse a verified cached installer without showing a download.");

            File.WriteAllBytes(ready.Path, [9]);
            await service.CheckAsync(current, CancellationToken.None).ConfigureAwait(false);
            Assert(downloads == 2, "Replace a corrupt cached installer.");
            File.WriteAllBytes(ready.Path, [0x4D, 0x5A, 9, 9, 9]);
            try { await ready.VerifyAsync(CancellationToken.None).ConfigureAwait(false); throw new Exception("A tampered installer was accepted."); }
            catch (InvalidDataException) { }
            File.Delete(ready.Path);
            corrupt = true;
            try { await service.CheckAsync(current, CancellationToken.None).ConfigureAwait(false); throw new Exception("A corrupt download was accepted."); }
            catch (InvalidDataException) { }
            Assert(!Directory.EnumerateFiles(folder).Any(), "Discard failed downloads and partial files.");

            cancelDownload = true;
            try { await service.CheckAsync(current, cancellation.Token).ConfigureAwait(false); throw new Exception("Cancellation was ignored."); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            Assert(!Directory.EnumerateFiles(folder).Any(), "Exiting must cancel updates without leaving partial files.");

            using var missingClient = new HttpClient(new UpdateHandler(_ => new(HttpStatusCode.NotFound)));
            Assert(await new UpdateService(missingClient, folder).CheckAsync(current, CancellationToken.None).ConfigureAwait(false) is null,
                "A repository without published releases should not report an update.");
            using var failedClient = new HttpClient(new UpdateHandler(_ => new(HttpStatusCode.Forbidden)));
            try
            {
                await new UpdateService(failedClient, folder).CheckAsync(current, CancellationToken.None).ConfigureAwait(false);
                throw new Exception("A GitHub API failure was ignored.");
            }
            catch (HttpRequestException) { }
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    private sealed class UpdateHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class UpdateProgress(Action<UpdateStatus> report) : IProgress<UpdateStatus>
    {
        public void Report(UpdateStatus value) => report(value);
    }

    private static void DrawingHistory()
    {
        var firstMonitor = new InkHistory();
        var secondMonitor = new InkHistory();
        Stroke first = new(new System.Windows.Point(20, 20), Styles.Purple, 4);
        Stroke last = new(new System.Windows.Point(25, 30), Styles.Purple, 4);
        Stroke other = new(new System.Windows.Point(40, 35), Styles.Purple, 4);
        firstMonitor.Strokes.AddRange([first, last]);
        secondMonitor.Strokes.Add(other);
        Assert(firstMonitor.Undo(1) && firstMonitor.Strokes.SequenceEqual([first]) && secondMonitor.Strokes.SequenceEqual([other]),
            "Undo the latest stroke on this monitor only.");

        firstMonitor.Clear(2);
        firstMonitor.Clear(3);
        Assert(firstMonitor.Strokes.Count == 0 && firstMonitor.Undo(4) && firstMonitor.Strokes.SequenceEqual([first]),
            "Undo a recent clear even if Clear was pressed again on the empty monitor.");
        firstMonitor.Clear(5);
        Assert(!firstMonitor.Undo(14) && firstMonitor.Strokes.Count == 0, "Expired clear history must not reappear.");

        other.FadeAt = 15;
        secondMonitor.Clear(14);
        Assert(!secondMonitor.Undo(16), "Undo must not restore ink whose fade elapsed on another monitor.");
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
        Assert(Hotkey.TryCapture(Keys.Control | Keys.Alt | Keys.D3, out var recorded) && recorded == "Ctrl+Alt+3"
            && Hotkey.TryParse(recorded, out _), "Record number keys using the configured shortcut format.");
        Assert(Hotkey.TryCapture(Keys.Alt | Keys.F12, out recorded) && recorded == "Alt+F12"
            && !Hotkey.TryCapture(Keys.Shift | Keys.A, out _), "Capture a valid function key without accepting ordinary typing.");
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
            _ => throw new InvalidOperationException("Unexpected hand removal."),
            new LocalFiles(Path.GetTempPath()).ArtPath,
            _ => true);

        var controls = Descendants(window).ToArray();
        var language = controls.OfType<ComboBox>().Single(box => ChoiceIndex(box, "English") >= 0);
        var color = controls.OfType<ComboBox>().Single(box => ChoiceIndex(box, "Red") >= 0);
        var shortcut = controls.OfType<TextBox>().Single(box => box.Text == "Ctrl+Alt+H");
        var pins = controls.OfType<CheckedListBox>().Single();
        var extra = Styles.BuiltIn.Single(item => item.Id == "pink");
        pins.SetItemChecked(pins.Items.IndexOf(extra), true);
        var preview = controls.OfType<PictureBox>().Single();
        var pointer = controls.OfType<ComboBox>().Single(box => box.Items.OfType<Style>().Any());
        var original = preview.Image ?? throw new Exception("Settings must display the current pointer preview.");
        pointer.SelectedItem = Styles.Laser;
        Assert(preview.Image is not null && !ReferenceEquals(preview.Image, original) && preview.AccessibleName?.Contains("Laser dot") == true,
            "The live preview should follow pointer selection.");
        color.SelectedIndex = ChoiceIndex(color, "Red");
        shortcut.Text = "Ctrl+Alt+J";

        language.SelectedIndex = ChoiceIndex(language, "简体中文");
        Assert(window.Text == "TinyHand 设置" && controls.OfType<Label>().Any(label => label.Text == "语言")
            && color.Text == "红色", "The open Settings window must update immediately in Chinese.");
        Assert(shortcut.Text == "Ctrl+Alt+J" && pins.CheckedItems.Contains(extra) && preview.AccessibleName?.Contains("激光点") == true,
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

    private static void ToolbarFit()
    {
        UiText.SetLanguage("en");
        using var toolbar = new Toolbar();
        var actions = Enumerable.Range(0, 8)
            .Select(i => new Style($"test-{i}", $"Long custom pointer name {i}", "custom", 0)).ToArray();
        var panel = toolbar.Controls.OfType<FlowLayoutPanel>().Single();
        void NoOp() { }
        toolbar.UpdateButtons(actions, actions[0], true, PointerMode.Through, _ => { }, NoOp, NoOp, NoOp, NoOp);
        toolbar.Place(new Rectangle(0, 0, 320, 480));
        var visible = panel.Controls.OfType<System.Windows.Forms.Button>().ToArray();
        var more = visible.Single(button => button.Text == "More...");
        Assert(panel.GetPreferredSize(Size.Empty).Width <= 320 && visible.Any(button => button.Text == "Undo"),
            "A narrow toolbar must fit with an overflow entry and keep Undo directly available.");
        var available = visible.Select(button => button.Text)
            .Concat(more.ContextMenuStrip?.Items.Cast<ToolStripItem>().Select(item => item.Text) ?? []);
        Assert(actions.All(action => available.Contains(action.Name)), "Every pointer must remain reachable through toolbar overflow.");
        toolbar.Place(new Rectangle(0, 0, 2800, 480));
        Assert(panel.Controls.OfType<System.Windows.Forms.Button>().Count() == 12,
            "Moving to a wider monitor restores all buttons without an overflow entry.");
    }

    private static void QuickStartStorage(string folder)
    {
        var files = new LocalFiles(folder);
        Assert(!files.HasSeenQuickStart(), "A missing guide marker must leave the guide available.");
        Directory.CreateDirectory(folder);
        string preferences = Path.Combine(folder, "preferences.json");
        const string invalid = """{"style":"space","fade":120}""";
        File.WriteAllText(preferences, invalid);

        files.MarkQuickStartSeen();
        Assert(new LocalFiles(folder).HasSeenQuickStart() && File.ReadAllText(preferences) == invalid,
            "Acknowledging the guide must survive a restart and leave invalid preferences untouched.");
    }

    private static void FilesAndArtwork(string folder, string? package)
    {
        var files = new LocalFiles(folder);
        var settings = files.Load() with { Style = "laser", Fade = 0, InteractKey = "Ctrl", Language = "zh-CN", QuickStartSeen = true };
        files.Save(settings);
        var saved = files.Load();
        Assert(saved.Style == "laser" && saved.Fade == 0 && saved.InteractKey == "Ctrl" && saved.Language == "zh-CN" && saved.QuickStartSeen,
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
        ShortcutSuspension();
        Console.WriteLine("Native overlay, drawing and pass-only hooks verified.");
    }

    private static void AppShutdown(string folder)
    {
        var files = new LocalFiles(folder);
        files.Save(new Preferences { ToggleShortcut = "Ctrl+Alt+Shift+F8", ClearShortcut = "Ctrl+Alt+Shift+F11" });
        using (var app = new TinyHandApp(files))
        using (var timer = new System.Windows.Forms.Timer { Interval = 20 })
        {
            timer.Tick += (_, _) => { timer.Stop(); app.ExitThread(); };
            timer.Start();
            Application.Run(app);
        }
        Assert(!File.Exists(files.StatePath), "WinForms and the caller can both dispose the application after a clean exit.");
    }

    private static void ShortcutSuspension()
    {
        bool validToggle = Hotkey.TryParse("Ctrl+Alt+Shift+F8", out var toggle);
        bool validClear = Hotkey.TryParse("Ctrl+Alt+Shift+F11", out var clear);
        Assert(validToggle && validClear, "The native test chords must parse.");
        using var app = new HotkeyWindow();
        using var probe = new HotkeyWindow();
        Assert(app.TrySet(toggle, clear, out _, out _) && app.Suspend(),
            "The application must release its registered shortcuts while recording.");
        Assert(probe.TrySet(toggle, clear, out _, out _) && probe.Suspend(),
            "Both previously registered combinations must become available.");
        Assert(app.Resume() && !probe.Resume(), "Ending capture must restore the application's shortcut registrations.");
    }

    private static void Assert(bool value, string error)
    {
        if (!value)
            throw new InvalidOperationException(error);
    }
}
