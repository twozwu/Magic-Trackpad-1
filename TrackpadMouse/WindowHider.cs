using System.Runtime.InteropServices;

namespace TrackpadMouse;

/// <summary>
/// Minimizes all windows except the active one, and brings them back the next time. Win+Home should do this,
/// but on some Windows 11 computers it does nothing.
/// </summary>
internal sealed class WindowHider(Func<IntPtr>? getActive = null, Func<IntPtr, bool>? mayHide = null)
{
    private delegate bool Visit(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit, IntPtr parameter);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    private readonly Func<IntPtr> _getActive = getActive ?? GetForegroundWindow;
    private readonly Func<IntPtr, bool> _mayHide = mayHide ?? (_ => true);
    private List<IntPtr> _hidden = new();   // from top to bottom

    public void Toggle()
    {
        IntPtr active = _getActive();
        while (active != IntPtr.Zero && GetWindow(active, 4) is var owner && owner != IntPtr.Zero) active = owner;   // from a dialog to its main window
        if (!IsNormal(active)) return;                  // the desktop or the taskbar: nothing to keep
        var others = new List<IntPtr>();
        EnumWindows((window, _) => { if (window != active && IsNormal(window) && !IsIconic(window) && _mayHide(window)) others.Add(window); return true; }, IntPtr.Zero);

        var back = _hidden.Where(IsIconic).ToList();
        if (others.Count > 0)
        {
            foreach (var window in others) ShowWindowAsync(window, 7);   // minimize without activating another
            _hidden = others.Concat(back).ToList();
            return;
        }
        foreach (var window in Enumerable.Reverse(back)) ShowWindowAsync(window, 4);   // restore without activating
        _hidden.Clear();
        if (back.Count > 0) SetWindowPos(active, IntPtr.Zero, 0, 0, 0, 0, 0x4003);     // to the top, keeping size and place, without waiting
    }

    /// <summary>A program's main window that can be minimized, on the desktop that is shown.</summary>
    private static bool IsNormal(IntPtr window) =>
        window != IntPtr.Zero && IsWindowVisible(window) && GetWindow(window, 4) == IntPtr.Zero   // 4 = owner
        && (GetWindowLongW(window, -16) & 0x00020000) != 0                                       // has a minimize button
        && (GetWindowLongW(window, -20) & 0x00000080) == 0                                       // not a tool window
        && (DwmGetWindowAttribute(window, 14, out int cloaked, 4) != 0 || cloaked == 0);         // cloaked = on another desktop
}
