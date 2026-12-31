using System.Drawing;
using System.Windows.Forms;
using TrackpadMouse;
using static TrackpadMouse.MouseAction;

/// <summary>Moves a real window far outside the screen, with a pretend pointer, so the user's own pointer stays put.</summary>
internal static class WindowTests
{
    private sealed class TestForm : Form
    {
        public TestForm(FormBorderStyle border, bool inTaskbar = false)
        {
            (FormBorderStyle, ShowInTaskbar, StartPosition) = (border, inTaskbar, FormStartPosition.Manual);
            Bounds = new Rectangle(-20000, -20000, 400, 300);
        }
        protected override bool ShowWithoutActivation => true;
    }

    public static void Run(Action<string, bool> check)
    {
        check("window: restored under the pointer", WindowMover.RestoredCorner(new(960, 20), new(0, 0, 1920, 1080), new(800, 540)) == new Point(560, 10)
            && WindowMover.RestoredCorner(new(-1920, 0), new(-1920, 0, 1920, 1080), new(800, 600)) == new Point(-1920, 0));
        Exception? error = null;
        var thread = new Thread(() => { try { Move(check); Hide(check); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        check($"window: no errors {error?.Message}".TrimEnd(), error == null);
    }

    /// <summary>Only windows made here may be minimized, never those of the user.</summary>
    private static void Hide(Action<string, bool> check)
    {
        using TestForm kept = new(FormBorderStyle.Sizable, true), other = new(FormBorderStyle.Sizable, true), large = new(FormBorderStyle.Sizable, true),
            already = new(FormBorderStyle.Sizable, true), fixedSize = new(FormBorderStyle.Sizable, true) { MinimizeBox = false }, dialog = new(FormBorderStyle.Sizable);
        var all = new[] { kept, other, large, already, fixedSize };
        foreach (var form in all) form.Show();
        dialog.Show(kept);
        large.WindowState = FormWindowState.Maximized;
        already.WindowState = FormWindowState.Minimized;
        var active = kept.Handle;
        var hider = new WindowHider(() => active, window => all.Any(f => f.Handle == window));
        string States() { for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(10); } return string.Concat(all.Select(f => f.WindowState.ToString()[..2])); }
        string start = States();
        hider.Toggle();
        string hidden = States();
        check($"hide: other windows are minimized {hidden}", start == "NoNoMaMiNo" && hidden == "NoMiMiMiNo");
        hider.Toggle();
        string back = States();
        check($"hide: the second time they come back as they were {back}", back == start);
        active = dialog.Handle;
        hider.Toggle();
        check("hide: the window of an active dialog is kept", States() == hidden);
        hider.Toggle();
        States();
        active = IntPtr.Zero;
        hider.Toggle();
        check("hide: nothing happens without an active window", States() == start);
    }

    private static void Move(Action<string, bool> check)
    {
        Point Try(FormBorderStyle border, bool start)
        {
            using var form = new TestForm(border);
            form.Show();
            var before = form.Location;
            var pointer = new Point(before.X + 50, before.Y + 10);
            var mover = new WindowMover(() => pointer, p => pointer = p, _ => form.Handle);
            if (start) mover.Handle(new MoveWindow(0, 0, true));
            mover.Handle(new MoveWindow(30, -20));
            mover.Handle(new MoveWindow(5, 5));
            Application.DoEvents();
            return new Point(form.Left - before.X, form.Top - before.Y);
        }
        check("window: a normal window follows the fingers", Try(FormBorderStyle.Sizable, true) == new Point(35, -15));
        check("window: nothing moves before it is picked up", Try(FormBorderStyle.Sizable, false) == Point.Empty);
        check("window: a frameless window stays", Try(FormBorderStyle.None, true) == Point.Empty);
    }
}
