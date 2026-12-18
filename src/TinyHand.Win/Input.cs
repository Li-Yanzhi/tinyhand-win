using System.Collections.Concurrent;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Threading;

namespace TinyHand;

[Flags]
internal enum Button { None = 0, Left = 1, Right = 2, Middle = 4, X1 = 8, X2 = 16 }
internal enum InputKind { Press, Move, Release, Escape, ToggleThrough }
internal readonly record struct InputEvent(InputKind Kind, Point Point, Button Button = Button.None, bool Arrow = false);

internal sealed class PressRouter
{
    internal Button Captured { get; private set; }
    private Button passed;

    internal bool Route(Button button, bool down, bool intercept)
    {
        if (!down)
        {
            bool swallow = (Captured & button) != 0;
            Captured &= ~button;
            passed &= ~button;
            return swallow;
        }
        if ((Captured & button) != 0)
            return true;
        if (!intercept || (passed & button) != 0)
        {
            passed |= button;
            return false;
        }
        Captured |= button;
        return true;
    }

    internal void ForgetPasses() => passed = Button.None;
}

internal sealed class ShiftTap
{
    private uint? down, lastTap;
    internal void Begin(uint time) => down ??= time;
    internal void Cancel() => (down, lastTap) = (null, null);

    internal bool End(uint time)
    {
        if (down is not uint start)
            return false;
        down = null;
        if (unchecked(time - start) > 300)
        {
            lastTap = null;
            return false;
        }
        if (lastTap is uint last && unchecked(start - last) <= 350)
        {
            lastTap = null;
            return true;
        }
        lastTap = time;
        return false;
    }
}

internal sealed record InputOptions(Keys PassKey, bool DoubleShift, bool Paused, Rectangle Toolbar, Rectangle[] WorkAreas);

internal sealed class InputCapture : IDisposable
{
    private readonly ConcurrentQueue<InputEvent> events = new();
    private readonly PressRouter router = new();
    private readonly ShiftTap shift = new();
    private readonly Thread thread;
    private readonly Dispatcher worker;
    private readonly Native.Hook mouseProc, keyboardProc;
    private nint mouse, keyboard;
    private bool enabled, escCaptured;
    private volatile bool through;
    private volatile InputOptions options = new(Keys.Menu, true, false, Rectangle.Empty, []);
    private uint lastMove;

    internal InputCapture()
    {
        mouseProc = Mouse;
        keyboardProc = Keyboard;
        using var ready = new ManualResetEventSlim();
        Dispatcher? dispatcher = null;
        thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "TinyHand input" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        worker = dispatcher ?? throw new InvalidOperationException("The input dispatcher did not start.");
    }

    internal void ToggleThrough() => worker.Invoke(() =>
    {
        if (enabled)
            SwitchThrough();
    });

    private void SwitchThrough()
    {
        through = !through;
        events.Enqueue(new(InputKind.ToggleThrough, default));
    }

    internal void Configure(InputOptions value) => options = value;
    internal bool Next(out InputEvent input) => events.TryDequeue(out input);

    internal void Start() => worker.Invoke(() =>
    {
        if (enabled)
            return;
        var module = Native.GetModuleHandle(null);
        if (mouse == 0)
            mouse = Native.SetWindowsHookEx(14, mouseProc, module, 0);
        if (mouse == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error(), UiText.Get("Could not install the mouse hook."));
        if (keyboard == 0)
            keyboard = Native.SetWindowsHookEx(13, keyboardProc, module, 0);
        if (keyboard == 0)
        {
            int error = Marshal.GetLastWin32Error();
            if (router.Captured == Button.None)
                Remove(ref mouse);
            throw new Win32Exception(error, UiText.Get("Could not install the keyboard hook."));
        }
        events.Clear();
        through = false;
        shift.Cancel();
        enabled = true;
    });

    internal void Stop(bool sessionEnded = false) => worker.Invoke(() =>
    {
        enabled = false;
        through = false;
        shift.Cancel();
        events.Clear();
        if (!escCaptured || sessionEnded)
        {
            escCaptured = false;
            Remove(ref keyboard);
        }
        if (router.Captured == Button.None || sessionEnded)
            RemoveMouse();
    });

    internal bool IsPassing()
    {
        var current = options;
        return through || current.PassKey != Keys.None && Native.Down(current.PassKey);
    }

    private nint Mouse(int code, nint message, nint data)
    {
        if (code < 0)
            return Native.CallNextHookEx(0, code, message, data);
        int msg = (int)message;
        if (msg == 0x0200)
        {
            if (enabled && (router.Captured & Button.Left) != 0)
            {
                var move = Marshal.PtrToStructure<Native.MouseData>(data);
                if (unchecked(move.Time - lastMove) >= 8)
                {
                    lastMove = move.Time;
                    events.Enqueue(new(InputKind.Move, move.Position, Button.Left, Native.Down(Keys.ControlKey)));
                }
            }
            return Native.CallNextHookEx(0, code, message, data);
        }
        if (msg is not (>= 0x0201 and <= 0x0209 or 0x020B or 0x020C) || msg is 0x0203 or 0x0206 or 0x0209)
            return Native.CallNextHookEx(0, code, message, data);
        var mouseData = Marshal.PtrToStructure<Native.MouseData>(data);
        Button button = msg switch
        {
            0x0201 or 0x0202 => Button.Left,
            0x0204 or 0x0205 => Button.Right,
            0x0207 or 0x0208 => Button.Middle,
            _ => (mouseData.Buttons >> 16) == 1 ? Button.X1 : Button.X2,
        };
        bool down = msg is 0x0201 or 0x0204 or 0x0207 or 0x020B;
        if (down)
            shift.Cancel();
        var current = options;
        bool intercept = down && enabled && !current.Paused && !IsPassing()
            && !current.Toolbar.Contains(mouseData.Position) && InWorkArea(current.WorkAreas, mouseData.Position);
        if (!router.Route(button, down, intercept))
            return Native.CallNextHookEx(0, code, message, data);
        if (enabled)
            events.Enqueue(new(down ? InputKind.Press : InputKind.Release, mouseData.Position, button, Native.Down(Keys.ControlKey)));
        else if (router.Captured == Button.None)
            RemoveMouse();
        return 1;
    }

    private static bool InWorkArea(Rectangle[] areas, Point point)
    {
        foreach (var area in areas)
            if (area.Contains(point))
                return true;
        return false;
    }

    private nint Keyboard(int code, nint message, nint data)
    {
        if (code < 0)
            return Native.CallNextHookEx(0, code, message, data);
        var key = (Keys)Marshal.ReadInt32(data);
        bool down = (int)message is 0x0100 or 0x0104;
        if (key == Keys.Escape && (escCaptured || enabled && !options.Paused && down))
        {
            if (down && !escCaptured)
                events.Enqueue(new(InputKind.Escape, default));
            escCaptured = down;
            if (!enabled && !escCaptured)
                Remove(ref keyboard);
            return 1;
        }
        if (enabled && options.DoubleShift && !options.Paused)
        {
            if (key is Keys.LShiftKey or Keys.RShiftKey or Keys.ShiftKey)
            {
                uint time = unchecked((uint)Marshal.ReadInt32(data, 12));
                if (down && !Native.Down(Keys.ControlKey) && !Native.Down(Keys.Menu)
                    && !Native.Down(Keys.LWin) && !Native.Down(Keys.RWin))
                    shift.Begin(time);
                if (!down && shift.End(time))
                    SwitchThrough();
            }
            else if (down)
                shift.Cancel();
        }
        return Native.CallNextHookEx(0, code, message, data);
    }

    private void RemoveMouse()
    {
        Remove(ref mouse);
        foreach (Button button in new[] { Button.Left, Button.Right, Button.Middle, Button.X1, Button.X2 })
            router.Route(button, false, false);
        router.ForgetPasses();
    }

    private static void Remove(ref nint handle)
    {
        if (handle != 0 && !Native.UnhookWindowsHookEx(handle))
            Trace.TraceError("Could not remove TinyHand input hook: {0}", Marshal.GetLastWin32Error());
        handle = 0;
    }

    public void Dispose()
    {
        Stop(sessionEnded: true);
        worker.InvokeShutdown();
        thread.Join();
    }
}
