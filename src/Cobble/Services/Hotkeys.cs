using System.Runtime.InteropServices;

namespace Cobble.Services;

public sealed record HotkeyChoice(string Id, string Label, uint Modifiers, uint VirtualKey);

/// <summary>The global shortcut that shows or hides the box. Only one shortcut is active at a time.</summary>
public static class Hotkeys
{
    public const string DefaultHotkey = "ctrl+alt+space";

    private const int HotkeyId = 1;
    private const uint VK_SPACE = 0x20;
    private const uint VK_A = 0x41;

    /// <summary>Shortcuts the user can pick. Ctrl+Win (hold to talk) arrives with dictation.</summary>
    public static IReadOnlyList<HotkeyChoice> Choices { get; } = new[]
    {
        new HotkeyChoice("ctrl+alt+space", "Ctrl+Alt+Space", NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, VK_SPACE),
        new HotkeyChoice("ctrl+shift+space", "Ctrl+Shift+Space", NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, VK_SPACE),
        new HotkeyChoice("win+alt+a", "Win+Alt+A", NativeMethods.MOD_WIN | NativeMethods.MOD_ALT, VK_A),
    };

    private static IntPtr _hwnd;
    private static NativeMethods.SubclassProc? _callback; // Kept alive so native code never calls a collected delegate.
    private static Action? _onPressed;
    private static string _active = string.Empty;

    public static string LabelOf(string id) => Choices.FirstOrDefault(c => c.Id == id)?.Label ?? id;

    /// <summary>Attaches to the window and registers the shortcut. Returns false if it could not be registered.</summary>
    public static bool Attach(IntPtr hwnd, Action onPressed, string id)
    {
        _hwnd = hwnd;
        _onPressed = onPressed;
        _callback = Callback;
        NativeMethods.SetWindowSubclass(hwnd, _callback, (UIntPtr)1, IntPtr.Zero);
        return TryUse(id, out _);
    }

    /// <summary>Switches to another shortcut. On failure the previous shortcut stays active.</summary>
    public static bool TryUse(string id, out string error)
    {
        var choice = Choices.FirstOrDefault(c => c.Id == id);
        if (choice is null || _hwnd == IntPtr.Zero)
        {
            error = "That shortcut is not available.";
            return false;
        }

        NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
        if (NativeMethods.RegisterHotKey(_hwnd, HotkeyId, choice.Modifiers | NativeMethods.MOD_NOREPEAT, choice.VirtualKey))
        {
            _active = id;
            error = string.Empty;
            return true;
        }

        var code = Marshal.GetLastWin32Error();
        Diagnostics.Log($"Could not register {choice.Label} (Win32 error {code}).");

        var previous = Choices.FirstOrDefault(c => c.Id == _active);
        if (previous is not null)
        {
            NativeMethods.RegisterHotKey(_hwnd, HotkeyId, previous.Modifiers | NativeMethods.MOD_NOREPEAT, previous.VirtualKey);
        }

        error = $"{choice.Label} is already used by Windows or another app. Pick a different shortcut.";
        return false;
    }

    public static void Detach()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }
        NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
        if (_callback is not null)
        {
            NativeMethods.RemoveWindowSubclass(_hwnd, _callback, (UIntPtr)1);
        }
        _hwnd = IntPtr.Zero;
        _callback = null;
        _onPressed = null;
        _active = string.Empty;
    }

    private static IntPtr Callback(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, IntPtr data)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam == (IntPtr)HotkeyId)
        {
            _onPressed?.Invoke();
            return IntPtr.Zero;
        }
        return NativeMethods.DefSubclassProc(hWnd, msg, wParam, lParam);
    }
}
