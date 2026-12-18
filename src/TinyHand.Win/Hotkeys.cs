using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TinyHand;

internal readonly record struct Hotkey(uint Modifiers, Keys Key)
{
    internal static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        string[] parts = text.Split('+', StringSplitOptions.TrimEntries);
        uint flags = 0;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            uint flag = parts[i].ToLowerInvariant() switch { "alt" => 1u, "ctrl" => 2u, "shift" => 4u, _ => 0u };
            if (flag == 0 || (flags & flag) != 0)
                return false;
            flags |= flag;
        }
        string name = parts[^1].ToUpperInvariant();
        Keys key;
        if (name.Length == 1 && name[0] is >= 'A' and <= 'Z' or >= '0' and <= '9')
            key = (Keys)name[0];
        else if (name.Length is 2 or 3 && name[0] == 'F' && int.TryParse(name.AsSpan(1), out int number) && number is >= 1 and <= 12)
            key = Keys.F1 + (number - 1);
        else
            return false;
        if ((flags & 3) == 0)
            return false;
        hotkey = new(flags | 0x4000, key);
        return true;
    }

    internal static bool TryCapture(Keys keys, out string shortcut)
    {
        Keys key = keys & Keys.KeyCode;
        if ((keys & (Keys.Control | Keys.Alt)) == 0
            || key is not (>= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9 or >= Keys.F1 and <= Keys.F12))
        {
            shortcut = "";
            return false;
        }
        string name = key is >= Keys.F1 and <= Keys.F12 ? key.ToString() : ((char)key).ToString();
        shortcut = ((keys & Keys.Control) != 0 ? "Ctrl+" : "")
            + ((keys & Keys.Alt) != 0 ? "Alt+" : "")
            + ((keys & Keys.Shift) != 0 ? "Shift+" : "") + name;
        return true;
    }
}

internal sealed class ShortcutRegistrationException(bool clear, string message) : InvalidOperationException(message)
{
    internal bool Clear { get; } = clear;
}

internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private Hotkey? toggle, clear;
    private (Hotkey? Toggle, Hotkey? Clear)? suspended;
    private readonly bool hasSessionNotifications;
    internal event Action? Toggle, Clear, SessionEnded;

    internal HotkeyWindow()
    {
        CreateHandle(new CreateParams { Caption = "TinyHand commands", ExStyle = Native.ToolWindow | Native.NoActivate });
        hasSessionNotifications = Native.WTSRegisterSessionNotification(Handle, 0);
        if (!hasSessionNotifications)
            Trace.TraceWarning("Could not register session notifications: {0}", Marshal.GetLastWin32Error());
    }

    internal bool TrySet(Hotkey newToggle, Hotkey newClear, out string error, out bool clearFailed)
    {
        if (suspended.HasValue)
            throw new InvalidOperationException("Finish recording before registering shortcuts.");
        var old = (toggle, clear);
        error = "";
        clearFailed = false;
        if (old == (newToggle, newClear))
            return true;
        var released = Release();
        if (!released.Toggle || !released.Clear)
        {
            clearFailed = released.Toggle;
            error = UiText.Get("Could not release the registered shortcuts.");
            if (!Restore(old))
                error += " " + UiText.Get("One or more previous shortcuts could not be restored.");
            return false;
        }
        bool first = Native.RegisterHotKey(Handle, 1, newToggle.Modifiers, (uint)newToggle.Key);
        bool second = first && Native.RegisterHotKey(Handle, 2, newClear.Modifiers, (uint)newClear.Key);
        int code = Marshal.GetLastWin32Error();
        if (second)
        {
            (toggle, clear) = (newToggle, newClear);
            return true;
        }
        if (first)
        {
            toggle = newToggle;
            Unregister(1, ref toggle);
        }
        clearFailed = first;
        error = UiText.Format(first ? "Clear shortcut could not be registered (Windows error {0})."
            : "Toggle shortcut could not be registered (Windows error {0}).", code);
        if (!Restore(old))
            error += " " + UiText.Get("One or more previous shortcuts could not be restored.");
        return false;
    }

    internal bool Suspend()
    {
        if (suspended.HasValue)
            return true;
        var old = (toggle, clear);
        var released = Release();
        if (released.Toggle && released.Clear)
        {
            suspended = old;
            return true;
        }
        Restore(old);
        return false;
    }

    internal bool Resume()
    {
        if (suspended is not { } old)
            return true;
        suspended = null;
        return Restore(old);
    }

    private (bool Toggle, bool Clear) Release() => (Unregister(1, ref toggle), Unregister(2, ref clear));

    private bool Unregister(int id, ref Hotkey? key)
    {
        if (key is null)
            return true;
        if (!Native.UnregisterHotKey(Handle, id))
        {
            Trace.TraceWarning("Could not unregister TinyHand shortcut {0} (Windows error {1}).", id, Marshal.GetLastWin32Error());
            return false;
        }
        key = null;
        return true;
    }

    private bool Restore((Hotkey? Toggle, Hotkey? Clear) previous)
    {
        bool first = Restore(1, previous.Toggle, ref toggle);
        bool second = Restore(2, previous.Clear, ref clear);
        return first && second;
    }

    private bool Restore(int id, Hotkey? previous, ref Hotkey? current)
    {
        if (previous == current)
            return true;
        if (!Unregister(id, ref current))
            return false;
        if (previous is not Hotkey key)
            return true;
        if (!Native.RegisterHotKey(Handle, id, key.Modifiers, (uint)key.Key))
        {
            Trace.TraceWarning("Could not restore TinyHand shortcut {0} (Windows error {1}).", id, Marshal.GetLastWin32Error());
            return false;
        }
        current = key;
        return true;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0312 && !suspended.HasValue)
        {
            if (message.WParam == 1) Toggle?.Invoke();
            if (message.WParam == 2) Clear?.Invoke();
        }
        else if (message.Msg == 0x02B1 && (int)message.WParam is 2 or 4 or 6 or 7
            || message.Msg == 0x0218 && (int)message.WParam == 4)
            SessionEnded?.Invoke();
        base.WndProc(ref message);
    }

    public void Dispose()
    {
        Release();
        if (hasSessionNotifications)
            Native.WTSUnRegisterSessionNotification(Handle);
        DestroyHandle();
    }
}
