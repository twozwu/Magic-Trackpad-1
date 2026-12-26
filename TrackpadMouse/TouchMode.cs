using System.Runtime.InteropServices;

namespace TrackpadMouse;

/// <summary>
/// Decides when the trackpad reports fingers and when it is a plain mouse. Windows lets no ordinary program move the
/// pointer on the secure desktop (administrator prompt, sign-in), but its own mouse driver works there.
/// </summary>
internal sealed class TouchMode(Func<bool, bool> set)
{
    private const int Retry = 1000, Refresh = 10_000;   // milliseconds
    private bool? _touch;                               // null = not known yet
    private long _nextTry = long.MinValue, _lastHeard;

    /// <summary>True while fingers are reported and we may move the pointer.</summary>
    public bool Active => _touch == true;

    /// <summary>A report arrived.</summary>
    public void Heard(long now) => _lastHeard = now;

    /// <summary>Call often. Returns true when the gestures must start afresh.</summary>
    public bool Update(bool canMovePointer, long now)
    {
        if (_touch != canMovePointer)
        {
            if (now < _nextTry) return false;
            _nextTry = now + Retry;
            if (!set(canMovePointer)) return false;
            _touch = canMovePointer;
            _nextTry = long.MinValue;
            _lastHeard = now;
            return canMovePointer;
        }
        // After a power cycle the trackpad is a plain mouse again, and no error tells us so.
        if (!canMovePointer || now - _lastHeard < Refresh) return false;
        _lastHeard = now;
        set(true);
        return true;
    }
}

internal static class InputDesktop
{
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformationW(IntPtr handle, int index, [Out] char[] buffer, int bytes, out int needed);

    /// <summary>The user's desktop is shown, not the secure one.</summary>
    public static bool IsOurs => "Default".Equals(Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The secure desktop is shown and this program may use it; only true for the service's helper.</summary>
    public static bool IsSecure => "Winlogon".Equals(Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Null when the desktop may not be opened, as with the secure desktop for ordinary programs.</summary>
    private static string? Name
    {
        get
        {
            IntPtr desktop = OpenInputDesktop(0, false, 0x0001);   // DESKTOP_READOBJECTS
            if (desktop == IntPtr.Zero) return null;
            try
            {
                var name = new char[64];
                return GetUserObjectInformationW(desktop, 2, name, name.Length * 2, out _) ? new string(name).TrimEnd('\0') : null;   // UOI_NAME
            }
            finally { CloseDesktop(desktop); }
        }
    }
}
