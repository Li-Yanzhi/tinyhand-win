using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Bounds = System.Drawing.Rectangle;
using Pixel = System.Drawing.Point;

namespace TinyHand;

internal sealed class Stroke(Point start, uint rgb, double width)
{
    internal readonly List<Point> Points = [start];
    internal readonly Pen Pen = new(new SolidColorBrush(Styles.ColorOf(rgb)), width)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
    internal bool Arrow;
    internal double? FadeAt;
    private StreamGeometry? path;

    internal bool Extend(Point next, bool arrow)
    {
        bool changed = (next - Points[^1]).Length >= 1.5;
        if (changed)
            Points.Add(next);
        if (changed || arrow != Arrow)
        {
            Arrow = arrow;
            path = null;
            return true;
        }
        return false;
    }

    internal Geometry Path()
    {
        if (path is not null)
            return path;
        var result = new StreamGeometry();
        using (var ctx = result.Open())
        {
            ctx.BeginFigure(Points[0], false, false);
            for (int i = 1; i < Points.Count; i++)
            {
                var previous = Points[i - 1];
                ctx.QuadraticBezierTo(previous, previous + (Points[i] - previous) / 2, true, false);
            }
            ctx.LineTo(Points[^1], true, false);
            if (Arrow)
                DrawArrow(ctx);
        }
        result.Freeze();
        return path = result;
    }

    private void DrawArrow(StreamGeometryContext ctx)
    {
        double size = Math.Max(14, Pen.Thickness * 3.2);
        var end = Points[^1];
        int index = Points.Count - 1;
        while (index > 0 && (end - Points[index]).Length < size * 1.2)
            index--;
        var delta = end - Points[index];
        if (delta.Length < 1)
            return;
        double angle = Math.Atan2(delta.Y, delta.X) + Math.PI;
        double length = Math.Min(size, delta.Length * 0.8);
        foreach (double a in new[] { angle - Math.PI / 7, angle + Math.PI / 7 })
        {
            ctx.BeginFigure(end, false, false);
            ctx.LineTo(end + new Vector(Math.Cos(a), Math.Sin(a)) * length, true, false);
        }
    }
}

internal sealed class InkHistory
{
    internal const double FadeDuration = 0.6;
    internal readonly List<Stroke> Strokes = [];
    private List<Stroke>? cleared;
    private double restoreUntil;

    internal void Clear(double now)
    {
        Prune(now);
        if (Strokes.Count == 0)
            return;
        cleared = [.. Strokes];
        restoreUntil = now + 8;
        Strokes.Clear();
    }

    internal bool Undo(double now)
    {
        Prune(now);
        if (Strokes.Count > 0)
            Strokes.RemoveAt(Strokes.Count - 1);
        else if (cleared is not null)
        {
            Strokes.AddRange(cleared);
            cleared = null;
        }
        else
            return false;
        return true;
    }

    internal void Prune(double now)
    {
        Strokes.RemoveAll(stroke => stroke.FadeAt <= now - FadeDuration);
        if (now >= restoreUntil)
            cleared = null;
        else
            cleared?.RemoveAll(stroke => stroke.FadeAt <= now - FadeDuration);
        if (cleared?.Count == 0)
            cleared = null;
    }
}

internal sealed class Overlay : IDisposable
{
    private static readonly Brush LaserGlow = new RadialGradientBrush(
        new GradientStopCollection([new(Color.FromArgb(230, 255, 40, 30), 0), new(Color.FromArgb(0, 255, 40, 30), 1)]));
    private static readonly Brush LaserRed = new SolidColorBrush(Styles.ColorOf(Styles.Red));
    private static readonly Brush LaserCore = Brushes.MistyRose;
    private static readonly Brush Wood = new LinearGradientBrush(Color.FromRgb(140, 94, 55), Color.FromRgb(232, 174, 109), 0);
    private static readonly Brush Shadow = new SolidColorBrush(Color.FromArgb(66, 0, 0, 0));
    private readonly HwndSource source;
    private readonly DrawingVisual ink = new(), pointer = new();
    private readonly Bounds bounds;
    private readonly InkHistory history;
    private Stroke? writing;
    private Point? start;
    private bool inkDirty = true;
    private double? gripX;
    private double press, pressUntil;
    private Point? previous;
    private HandArt? previousStyle;
    private bool previousVisible;
    private int previousSize;
    private bool previousShadow;

    internal Overlay(Bounds bounds, InkHistory? history = null)
    {
        this.bounds = bounds;
        this.history = history ?? new();
        var options = new HwndSourceParameters("TinyHand overlay", bounds.Width, bounds.Height)
        {
            PositionX = bounds.X, PositionY = bounds.Y, WindowStyle = Native.Popup,
            ExtendedWindowStyle = Native.Transparent | Native.ToolWindow | Native.NoActivate,
            UsesPerPixelOpacity = true,
        };
        source = new HwndSource(options);
        source.RootVisual = new ContainerVisual { Children = { ink, pointer } };
        if (!Native.SetWindowPos(source.Handle, Native.Topmost, bounds.X, bounds.Y, bounds.Width, bounds.Height, Native.ShowNoFocus))
        {
            int error = Marshal.GetLastWin32Error();
            source.Dispose();
            throw new Win32Exception(error, UiText.Get("Could not display the overlay."));
        }
    }

    private Matrix FromDevice => source.CompositionTarget.TransformFromDevice;
    private Point Local(Pixel point) => FromDevice.Transform(new Point(point.X - bounds.X, point.Y - bounds.Y));
    private Size Size => new(bounds.Width * FromDevice.M11, bounds.Height * FromDevice.M22);
    internal bool Drawing => writing is not null;

    internal void Press(Pixel point, bool left, double now)
    {
        press = 1;
        pressUntil = now + 0.13;
        if (left)
            start = Local(point);
    }

    internal void Drag(Pixel pixel, bool arrow, uint rgb)
    {
        if (start is not Point origin)
            return;
        var point = Local(pixel);
        if (writing is null)
        {
            if ((point - origin).Length < 4)
                return;
            writing = new(origin, rgb, Math.Max(3, Size.Height * 0.0055));
        }
        inkDirty |= writing.Extend(point, arrow);
    }

    internal void Release(Pixel point, bool arrow, uint rgb, double now, int fadeSeconds)
    {
        Drag(point, arrow, rgb);
        EndStroke(now, fadeSeconds);
    }

    internal void EndStroke(double now, int fadeSeconds)
    {
        start = null;
        if (writing is null)
            return;
        writing.FadeAt = fadeSeconds == 0 ? null : now + fadeSeconds;
        history.Strokes.Add(writing);
        writing = null;
        inkDirty = true;
    }

    internal void Clear(double now)
    {
        start = null;
        writing = null;
        history.Clear(now);
        inkDirty = true;
    }

    internal void Undo(double now)
    {
        if (writing is not null)
        {
            start = null;
            writing = null;
            inkDirty = true;
        }
        else
        {
            history.Undo(now);
            inkDirty = true;
        }
    }

    internal void Frame(Pixel cursor, HandArt? art, bool visible, int size, bool shadow, double now)
    {
        PaintInk(now);
        var point = Local(cursor);
        var screen = Size;
        double target = Math.Clamp(point.X + 0.30 * screen.Width, 0.15 * screen.Width, 1.05 * screen.Width);
        double grip = gripX ?? target;
        bool moving = art is not null && Math.Abs(target - grip) >= 0.5;
        gripX = moving ? grip + (target - grip) * 0.16 : target;
        bool animating = press > 0;
        if (now > pressUntil)
            press = press > 0.01 ? press * 0.74 : 0;
        if (point == previous && art == previousStyle && visible == previousVisible && size == previousSize
            && shadow == previousShadow && !moving && !animating)
            return;
        (previous, previousStyle, previousVisible, previousSize, previousShadow) = (point, art, visible, size, shadow);
        using var ctx = pointer.RenderOpen();
        if (!visible)
            return;
        if (art is null)
        {
            double radius = Math.Max(4, screen.Height * 0.0038 * size / 13) * (1 + 0.25 * press);
            ctx.DrawEllipse(LaserGlow, null, point, radius * 3, radius * 3);
            ctx.DrawEllipse(LaserRed, null, point, radius, radius);
            ctx.DrawEllipse(LaserCore, null, point, radius * 0.45, radius * 0.45);
            return;
        }
        double handHeight = screen.Height * size / 100 * (1 - 0.06 * press);
        double width = handHeight * art.Hand.PixelWidth / art.Hand.PixelHeight;
        Vector reach = point - new Point(gripX.Value, screen.Height * 1.12);
        double off = (art.TipX - art.RodX) * width;
        double along = Math.Sqrt(Math.Max(0, reach.LengthSquared - off * off));
        double angle = (Math.Atan2(reach.Y, reach.X) - Math.Atan2(-along, off)) * 180 / Math.PI;
        double rod = Math.Max(screen.Height * 0.05, along - handHeight);
        double handX = -width * art.TipX;
        ctx.PushTransform(new TranslateTransform(point.X, point.Y));
        ctx.PushTransform(new RotateTransform(angle));
        if (shadow)
            ctx.DrawRoundedRectangle(Shadow, null, new Rect(handX + art.RodX * width, handHeight + 2,
                Math.Max(2, art.RodWidth * width), rod), 3, 3);
        if (art.Rod is not null)
            ctx.DrawImage(art.Rod, new Rect(handX, handHeight - 0.5, width, rod));
        else
        {
            double rodWidth = Math.Max(2, art.RodWidth * width);
            ctx.DrawRoundedRectangle(Wood, null, new Rect(handX + art.RodX * width - rodWidth / 2,
                handHeight - 2, rodWidth, rod), 3, 3);
        }
        ctx.DrawImage(art.Hand, new Rect(handX, 0, width, handHeight));
        ctx.Pop();
        ctx.Pop();
    }

    private void PaintInk(double now)
    {
        const double duration = InkHistory.FadeDuration;
        bool fading = history.Strokes.Any(stroke => stroke.FadeAt <= now);
        history.Prune(now);
        if (!inkDirty && !fading)
            return;
        using var ctx = ink.RenderOpen();
        foreach (var stroke in history.Strokes)
        {
            if (stroke.FadeAt is double at && at < now)
            {
                ctx.PushOpacity(1 - (now - at) / duration);
                ctx.DrawGeometry(null, stroke.Pen, stroke.Path());
                ctx.Pop();
            }
            else
                ctx.DrawGeometry(null, stroke.Pen, stroke.Path());
        }
        if (writing is not null)
            ctx.DrawGeometry(null, writing.Pen, writing.Path());
        inkDirty = false;
    }

    public void Dispose() => source.Dispose();
}
