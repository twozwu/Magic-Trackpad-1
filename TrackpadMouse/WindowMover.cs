using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace TrackpadMouse;

/// <summary>Moves the window under the pointer, and the pointer with it.</summary>
internal sealed class WindowMover(Func<Point>? getCursor = null, Action<Point>? setCursor = null, Func<Point, IntPtr>? windowAt = null)
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int length);

    private readonly Func<Point> _getCursor = getCursor ?? (() => GetCursorPos(out var p) ? p : default);
    private readonly Action<Point> _setCursor = setCursor ?? (p => SetCursorPos(p.X, p.Y));
    private readonly Func<Point, IntPtr> _windowAt = windowAt ?? (p => GetAncestor(WindowFromPoint(p), 2));   // 2 = top-level window
    private IntPtr _window;
    private Size _offset;   // window corner relative to the pointer

    public void Handle(MouseAction.MoveWindow action)
    {
        var cursor = _getCursor();
        if (action.Start) { Start(cursor); return; }
        if (_window == IntPtr.Zero) return;
        // Windows keeps the pointer on the screen; following it keeps the window reachable too.
        _setCursor(new Point(cursor.X + action.X, cursor.Y + action.Y));
        Place(_getCursor());
    }

    private void Start(Point cursor)
    {
        _window = _windowAt(cursor);
        if (!CanMove(_window) || !GetWindowRect(_window, out var rect)) { _window = IntPtr.Zero; return; }
        var corner = new Point(rect.Left, rect.Top);
        if (IsZoomed(_window))
        {
            var full = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            ShowWindow(_window, 9);   // restore
            if (!GetWindowRect(_window, out rect)) { _window = IntPtr.Zero; return; }
            corner = RestoredCorner(cursor, full, new Size(rect.Right - rect.Left, rect.Bottom - rect.Top));
        }
        _offset = new Size(corner.X - cursor.X, corner.Y - cursor.Y);
        Place(cursor);
    }

    /// <summary>Keeps the pointer at the same relative place when a maximized window shrinks.</summary>
    public static Point RestoredCorner(Point cursor, Rectangle full, Size restored) => new(
        cursor.X - (int)((long)(cursor.X - full.X) * restored.Width / Math.Max(1, full.Width)),
        cursor.Y - (int)((long)(cursor.Y - full.Y) * restored.Height / Math.Max(1, full.Height)));

    // 0x4015 = keep size, order and focus, and do not wait for the other program.
    private void Place(Point cursor) => SetWindowPos(_window, IntPtr.Zero, cursor.X + _offset.Width, cursor.Y + _offset.Height, 0, 0, 0x4015);

    /// <summary>Normal windows only: not the desktop, the taskbar, or full-screen programs without a frame.</summary>
    private static bool CanMove(IntPtr window)
    {
        if (window == IntPtr.Zero || IsHungAppWindow(window)) return false;
        int style = GetWindowLongW(window, -16);
        if ((style & 0x00C00000) != 0x00C00000 && (style & 0x00040000) == 0) return false;   // caption or sizing frame
        var name = new StringBuilder(64);
        GetClassNameW(window, name, name.Capacity);
        return name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }
}
