using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TinyHand;

internal sealed record Style(string Id, string Name, string Type, uint Ink)
{
    public override string ToString() => Type == "custom" ? Name : UiText.Get(Name);
}

internal sealed record CustomHand(string Id, string Name, uint Ink);

internal static class Styles
{
    internal const uint Purple = 0x8754F2, Red = 0xFF2920;
    internal static readonly Style Laser = new("laser", "Laser dot", "laser", Red);
    internal static readonly string[] DefaultPins = ["lavender", "glove", "coral", "plush", "robot", "laser"];
    internal static readonly string[] Sounds = ["blip", "boop", "chirp", "clack", "click", "coin", "pew", "pop", "quack", "snap", "squeak", "thock", "tock", "typewriter", "wood"];
    internal static readonly Style[] BuiltIn =
    [
        Hand("lavender", "Lavender toy", Purple), Hand("glove", "Cursor glove", Purple), Hand("coral", "Coral vinyl", Red),
        Hand("plush", "Plush", 0x2F86F0), Hand("robot", "Robot", 0x16A87A), Hand("pink", "Bubblegum", 0xEE4F98),
        Hand("blue", "Sky", 0x2F86F0), Hand("mint", "Mint", 0x16A87A), Hand("lemon", "Lemon", 0xF2B705),
        Hand("black", "Midnight", 0x1D1D21), Hand("chrome", "Chrome", 0x6B7380), Hand("holo", "Holo", Purple),
        Hand("fuzzy", "Fuzzy", Purple), Hand("wood", "Wood", 0x9A5E2C), Hand("marble", "Marble", 0x6B7380),
        Hand("terrazzo", "Terrazzo", 0xF0561D), Hand("glass", "Glass", 0x1597E5), Hand("jelly", "Jelly", 0xA33FE6),
        Hand("pastel", "Pastel", 0xEE4F98), Hand("pixel", "Pixel", 0x1D1D21), Hand("lowpoly", "Low poly", Purple),
        Hand("knit", "Knit", Purple), Hand("skeleton", "Skeleton", 0x9A5E2C), Hand("astro", "Astronaut", 0x2F86F0),
        Hand("space", "Space", Red), Hand("monster", "Monster", 0x3E9E2E), Hand("water", "Water", 0x1597E5),
        Hand("lava", "Lava", 0xF0561D), Hand("grass", "Grass", 0x3E9E2E), Hand("cactus", "Cactus", 0x3E9E2E),
        Hand("choco", "Chocolate", 0x9A5E2C), Hand("cloud", "Cloud", Purple), Hand("mech", "Mech", 0xF0561D),
        Hand("neon", "Neon", 0xE0309A), Hand("leaf", "Leaf", 0x3E9E2E), Hand("cookie", "Gingerbread", 0x9A5E2C),
    ];

    internal static readonly IReadOnlyDictionary<string, uint?> Colors = new Dictionary<string, uint?>
    {
        ["Match pointer"] = null, ["Red"] = Red, ["Orange"] = 0xFF8A00, ["Yellow"] = 0xFFCC00, ["Green"] = 0x30C25A,
        ["Blue"] = 0x0A84FF, ["Purple"] = Purple, ["White"] = 0xFFFFFF, ["Black"] = 0x1D1D21,
    };

    private static Style Hand(string id, string name, uint color) => new(id, name, "hand", color);
    internal static Color ColorOf(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    internal static string SoundPath(string name) => Path.Combine(AppContext.BaseDirectory, "assets", "sounds", $"tap_{name}.wav");
}

internal sealed record HandArt(BitmapSource Hand, BitmapSource? Rod, double TipX, double RodX, double RodWidth, uint Ink)
{
    internal static HandArt Load(string path, bool custom)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 30 * 1024 * 1024)
            throw new InvalidDataException(UiText.Get("The PNG must be smaller than 30 MB."));
        var image = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        int width = image.PixelWidth, height = image.PixelHeight;
        if (width is < 32 or > 4096 || height is < 32 or > 4096)
            throw new InvalidDataException(UiText.Get("The PNG must be between 32 and 4096 pixels on both sides."));
        var source = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var data = new byte[width * height * 4];
        source.CopyPixels(data, width * 4, 0);
        var rows = new int[height];
        var left = new int[height];
        var right = new int[height];
        Array.Fill(left, width);
        long inkR = 0, inkG = 0, inkB = 0, inkN = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                if (data[i + 3] <= 128)
                    continue;
                rows[y]++;
                left[y] = Math.Min(left[y], x);
                right[y] = x + 1;
                if (custom)
                {
                    inkB += data[i]; inkG += data[i + 1]; inkR += data[i + 2]; inkN++;
                }
            }
        }
        int top = Array.FindIndex(rows, n => n > 0), bottom = Array.FindLastIndex(rows, n => n > 0);
        if (top < 0 || bottom - top < 15)
            throw new InvalidDataException(UiText.Get("The PNG has no usable hand silhouette."));
        double Center(int y) => (left[y] + right[y]) / 2.0;
        double TipAt(int limit)
        {
            int band = Math.Min(limit - top, Math.Max(1, height / 200));
            int row = top + band;
            return rows[row] > 0 ? Center(row) : Center(top);
        }

        if (custom)
        {
            if (rows[0] + rows[^1] > width / 10 || left.Min() == 0 || right.Max() == width)
                throw new InvalidDataException(UiText.Get("Leave transparent padding around the hand."));
            int minX = left.Min(), handWidth = right.Max() - minX;
            if (bottom - top < handWidth || rows[top] > handWidth / 2)
                throw new InvalidDataException(UiText.Get("Use one upright hand with a raised finger and no stick."));
            int cuff = bottom;
            for (int y = bottom; y >= Math.Max(top, bottom - (bottom - top) / 12); y--)
                if (rows[y] > rows[cuff])
                    cuff = y;
            if (rows[cuff] < handWidth / 8)
                throw new InvalidDataException(UiText.Get("Use an image with a flat wrist or cuff."));
            uint ink = (uint)((inkR / inkN << 16) | (inkG / inkN << 8) | inkB / inkN);
            return new(Crop(source, minX, top, handWidth, bottom - top + 1), null,
                (TipAt(bottom) - minX) / handWidth, (Center(cuff) - minX) / handWidth, rows[cuff] * 0.6 / handWidth, ink);
        }

        int widest = rows.Skip(top).Take(Math.Max(1, Math.Min(height - top, (int)(height * 0.45)))).Max();
        int fist = Array.FindIndex(rows, top, n => n > 0.60 * widest);
        int wrist = Array.FindIndex(rows, fist, n => n < 0.35 * widest);
        if (wrist <= top)
            throw new InvalidDataException(UiText.Get("The built-in hand is missing its wrist."));
        int rodRow = Math.Min(bottom, wrist + height / 50);
        int rodWidth = rows[rodRow];
        int end = Array.FindIndex(rows, Math.Min(bottom, wrist + height / 33), n => n > 1.8 * rodWidth);
        if (end < 0)
            end = bottom + 1;
        int centerRow = Math.Min(bottom, (wrist + end) / 2);
        if (rodWidth == 0 || rows[centerRow] == 0 || end <= wrist)
            throw new InvalidDataException(UiText.Get("The built-in hand is missing its rod."));
        return new(Crop(source, 0, top, width, wrist - top), Crop(source, 0, wrist, width, end - wrist),
            TipAt(wrist) / width, Center(centerRow) / width, (double)rodWidth / width, Styles.Purple);
    }

    private static BitmapSource Crop(BitmapSource source, int x, int y, int width, int height)
    {
        var rectangle = new Int32Rect(x, y, width, height);
        int stride = width * 4;
        var pixels = new byte[height * stride];
        source.CopyPixels(rectangle, pixels, stride, 0);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        image.Freeze();
        return image;
    }
}
