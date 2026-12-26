using System.Drawing;
using System.Windows.Forms;
using TrackpadMouse;
using static TrackpadMouse.MouseAction;

/// <summary>Moves a real window far outside the screen, with a pretend pointer, so the user's own pointer stays put.</summary>
internal static class WindowTests
{
    private sealed class TestForm : Form
    {
        public TestForm(FormBorderStyle border)
        {
            (FormBorderStyle, ShowInTaskbar, StartPosition) = (border, false, FormStartPosition.Manual);
            Bounds = new Rectangle(-20000, -20000, 400, 300);
        }
        protected override bool ShowWithoutActivation => true;
    }

    public static void Run(Action<string, bool> check)
    {
        check("window: restored under the pointer", WindowMover.RestoredCorner(new(960, 20), new(0, 0, 1920, 1080), new(800, 540)) == new Point(560, 10)
            && WindowMover.RestoredCorner(new(-1920, 0), new(-1920, 0, 1920, 1080), new(800, 600)) == new Point(-1920, 0));
        Exception? error = null;
        var thread = new Thread(() => { try { Move(check); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        check($"window: no errors {error?.Message}".TrimEnd(), error == null);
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
