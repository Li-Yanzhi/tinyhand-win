using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TinyHand;

internal sealed record Preferences
{
    public string Style { get; init; } = "lavender";
    public string Language { get; init; } = "system";
    public bool QuickStartSeen { get; init; }
    public int Size { get; init; } = 13;
    public bool Shadow { get; init; } = true;
    public string Ink { get; init; } = "Match pointer";
    public int Fade { get; init; } = 3;
    public string Sound { get; init; } = "thock";
    public bool HandSound { get; init; } = true;
    public bool LaserSound { get; init; }
    public string InteractKey { get; init; } = "Alt";
    public bool KeepHand { get; init; }
    public bool DoubleShift { get; init; } = true;
    public bool Toolbar { get; init; } = true;
    public string ToggleShortcut { get; init; } = "Ctrl+Alt+H";
    public string ClearShortcut { get; init; } = "Ctrl+Alt+X";
    public string[] Pins { get; init; } = Styles.DefaultPins;
    public CustomHand[] Hands { get; init; } = [];

    internal static readonly Dictionary<string, Keys> InteractKeys = new()
    {
        ["Alt"] = Keys.Menu, ["Ctrl"] = Keys.ControlKey, ["Off"] = Keys.None,
    };

    internal Style[] Catalog() => [.. Styles.BuiltIn, .. Hands.Select(h => new Style(h.Id, h.Name, "custom", h.Ink)), Styles.Laser];

    internal void Validate()
    {
        if (Style is null || Ink is null || Sound is null || InteractKey is null || Pins is null || Hands is null
            || !UiText.Supports(Language)
            || Size is < 8 or > 20 || Fade is < 0 or > 60 || !Styles.Colors.ContainsKey(Ink)
            || !Styles.Sounds.Contains(Sound) || !InteractKeys.ContainsKey(InteractKey)
            || !Hotkey.TryParse(ToggleShortcut, out var toggle) || !Hotkey.TryParse(ClearShortcut, out var clear) || toggle == clear
            || Pins.Any(string.IsNullOrEmpty) || Hands.Any(h => h is null || !Guid.TryParseExact(h.Id, "N", out _) || string.IsNullOrWhiteSpace(h.Name))
            || Hands.Select(h => h.Id).Distinct().Count() != Hands.Length)
            throw new InvalidDataException(UiText.Get("Preferences contain an invalid setting."));
    }
}

internal sealed class LocalFiles(string folder)
{
    internal static readonly string DefaultFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TinyHand.Win");
    private readonly string preferences = Path.Combine(folder, "preferences.json");
    private readonly string quickStart = Path.Combine(folder, "quick-start-seen");
    internal string StatePath { get; } = Path.Combine(folder, "state.json");
    internal string CustomFolder { get; } = Path.Combine(folder, "hands");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal string ArtPath(Style style) => style.Type == "custom"
        ? Path.Combine(CustomFolder, style.Id + ".png")
        : Path.Combine(AppContext.BaseDirectory, "assets", $"hand_{style.Id}.png");

    internal Preferences Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(preferences), Json)
                ?? throw new InvalidDataException(UiText.Get("Preferences are empty."));
            settings.Validate();
            return settings;
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
    }

    internal void Save(Preferences settings) => Write(preferences, settings);

    internal bool HasSeenQuickStart()
    {
        try
        {
            using var marker = File.OpenRead(quickStart);
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    internal void MarkQuickStartSeen()
    {
        Directory.CreateDirectory(folder);
        using var marker = File.Open(quickStart, FileMode.OpenOrCreate, FileAccess.Write);
    }

    internal void State(bool active, Style style, bool soundOn, Style[] catalog) => Write(StatePath, new
    {
        pid = Environment.ProcessId, active, style = style.Id, soundOn,
        styles = catalog.Select(s => new { s.Id, s.Name, s.Type }),
    });

    private void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(folder);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}

internal static class WindowsOptions
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UrlKey = @"Software\Classes\tinyhand";
    private const string Owner = "TinyHand.Win.Owner";
    private const string Name = "TinyHand.Win";
    private static string Executable => Environment.ProcessPath ?? throw new InvalidOperationException("The app path is unavailable.");

    internal static bool StartsWithWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) is string;
    }

    internal static void SetStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(Name, $"\"{Executable}\" --background");
        else
            key.DeleteValue(Name, throwOnMissingValue: false);
    }

    internal static bool OwnsProtocol()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UrlKey);
        return key?.GetValue(Owner) is string;
    }

    internal static void SetProtocol(bool enabled)
    {
        if (!enabled)
        {
            if (OwnsProtocol())
                Registry.CurrentUser.DeleteSubKeyTree(UrlKey, throwOnMissingSubKey: false);
            return;
        }
        using var existing = Registry.ClassesRoot.OpenSubKey("tinyhand");
        if (existing is not null && !OwnsProtocol())
            throw new InvalidOperationException(UiText.Get("Another application already owns tinyhand://."));
        using var key = Registry.CurrentUser.CreateSubKey(UrlKey);
        key.SetValue(null, "URL:TinyHand");
        key.SetValue("URL Protocol", "");
        key.SetValue(Owner, Name);
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue(null, $"\"{Executable}\" \"%1\"");
    }
}
