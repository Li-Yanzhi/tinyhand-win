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
}

internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private Hotkey? toggle, clear;
    private readonly bool hasSessionNotifications;
    internal event Action? Toggle, Clear, SessionEnded;

    internal HotkeyWindow()
    {
        CreateHandle(new CreateParams { Caption = "TinyHand commands", ExStyle = Native.ToolWindow | Native.NoActivate });
        hasSessionNotifications = Native.WTSRegisterSessionNotification(Handle, 0);
        if (!hasSessionNotifications)
            Trace.TraceWarning("Could not register session notifications: {0}", Marshal.GetLastWin32Error());
    }

    internal bool TrySet(Hotkey newToggle, Hotkey newClear, out string error)
    {
        var old = (toggle, clear);
        error = "";
        if (old == (newToggle, newClear))
            return true;
        Unregister();
        bool first = Native.RegisterHotKey(Handle, 1, newToggle.Modifiers, (uint)newToggle.Key);
        bool second = first && Native.RegisterHotKey(Handle, 2, newClear.Modifiers, (uint)newClear.Key);
        int code = Marshal.GetLastWin32Error();
        if (second)
        {
            (toggle, clear) = (newToggle, newClear);
            return true;
        }
        if (first)
            Native.UnregisterHotKey(Handle, 1);
        error = UiText.Format(first ? "Clear shortcut could not be registered (Windows error {0})."
            : "Toggle shortcut could not be registered (Windows error {0}).", code);
        if (old.toggle is Hotkey t && old.clear is Hotkey c)
        {
            bool restoredToggle = Native.RegisterHotKey(Handle, 1, t.Modifiers, (uint)t.Key);
            bool restoredClear = Native.RegisterHotKey(Handle, 2, c.Modifiers, (uint)c.Key);
            if (restoredToggle) toggle = t;
            if (restoredClear) clear = c;
            if (!restoredToggle || !restoredClear)
                error += " " + UiText.Get("One or more previous shortcuts could not be restored.");
        }
        return false;
    }

    private void Unregister()
    {
        if (toggle is not null)
            Native.UnregisterHotKey(Handle, 1);
        if (clear is not null)
            Native.UnregisterHotKey(Handle, 2);
        (toggle, clear) = (null, null);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0312)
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
        Unregister();
        if (hasSessionNotifications)
            Native.WTSUnRegisterSessionNotification(Handle);
        DestroyHandle();
    }
}
