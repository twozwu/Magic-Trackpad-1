using System.Runtime.InteropServices;
using TrackpadMouse;
using TrackpadProbe;
using static TrackpadMouse.MouseAction;

internal static class GestureTests
{
    private static TouchFrame Frame(bool pressed, params (int Id, int X, int Y)[] fingers) =>
        new(pressed, fingers.Select(f => new Finger(f.Id, f.X, f.Y, true)).ToList());

    private static List<MouseAction> Play(Gestures g, IEnumerable<TouchFrame> frames) => frames.SelectMany(g.Process).ToList();

    /// <summary>Fingers moving by (dx, dy) per frame for a number of frames.</summary>
    private static IEnumerable<TouchFrame> Slide(int frames, int dx, int dy, bool pressed, params (int Id, int X, int Y)[] start) =>
        Enumerable.Range(0, frames).Select(i => Frame(pressed, start.Select(f => (f.Id, f.X + i * dx, f.Y + i * dy)).ToArray()));

    private static (int X, int Y) Moved(IEnumerable<MouseAction> a) => (a.OfType<Move>().Sum(m => m.X), a.OfType<Move>().Sum(m => m.Y));

    public static void Run(Action<string, bool> check)
    {
        // Reports: the physical click is bit 0 of the second byte, as in the public Linux driver.
        check("frame: click bit", TouchReport.ParseFrames(new byte[] { 0x28, 0x01, 0, 0 })[0].Pressed && !TouchReport.ParseFrames(new byte[] { 0x28, 0xFE, 0, 0 })[0].Pressed);
        var both = TouchReport.ParseFrames(new byte[] { 0xF7, 4, 0x28, 0x01, 0, 0, 0x28, 0x00, 0, 0 });
        check("frame: each half of a double report has its own click", both.Count == 2 && both[0].Pressed && !both[1].Pressed);

        // One finger
        var right = Play(new Gestures(new Settings { TapToClick = false }), Slide(20, 40, 0, false, (1, 0, 0)));
        check("move: right", Moved(right) is { X: > 100, Y: 0 } && right.All(a => a is Move));
        check("move: away from the user goes up", Moved(Play(new Gestures(new Settings { TapToClick = false }), Slide(20, 0, -40, false, (1, 0, 0)))) is { X: 0, Y: < -100 });
        var slow = Moved(Play(new Gestures(new Settings { TapToClick = false }), Slide(103, 1, 0, false, (1, 0, 0)))).X;
        check("move: slow movement is not lost", slow is >= 24 and <= 25);
        check("move: speed option", Moved(Play(new Gestures(new Settings { TapToClick = false, Speed = 2 }), Slide(20, 40, 0, false, (1, 0, 0)))).X == 2 * Moved(right).X);
        var g = new Gestures(new Settings { TapToClick = false });
        Play(g, Slide(10, 0, 0, false, (1, 0, 0)));
        Play(g, new[] { Frame(false) });
        check("move: lifting and landing elsewhere does not jump", Play(g, Slide(10, 0, 0, false, (1, 2000, 2000))).Count == 0);
        check("move: a new id elsewhere does not jump", Play(g, Slide(10, 0, 0, false, (2, -2000, 0))).Count == 0);
        check("three fingers: a diagonal movement does nothing", Play(new Gestures(new Settings { TapToClick = false }), Slide(20, 50, 50, false, (1, 0, 0), (2, 500, 0), (3, 900, 0))).Count == 0);

        // Clicks
        var click = Play(new Gestures(new Settings { TapToClick = false }), Slide(5, 0, 0, false, (1, 0, 0)).Concat(Slide(5, 3, 0, true, (1, 0, 0))).Append(Frame(false, (1, 15, 0))).Append(Frame(false)));
        check("click: one finger is left and does not slip", click.SequenceEqual(new MouseAction[] { new Button(MouseButton.Left, true), new Button(MouseButton.Left, false) }));
        var rightClick = Play(new Gestures(new Settings { TapToClick = false }), Slide(5, 0, 0, true, (1, 0, 0), (2, 800, 0)).Append(Frame(false, (1, 0, 0))));
        check("click: two fingers is right, released even after one lifts", rightClick.SequenceEqual(new MouseAction[] { new Button(MouseButton.Right, true), new Button(MouseButton.Right, false) }));
        var drag = Play(new Gestures(new Settings { TapToClick = false }), Slide(20, 40, 0, true, (1, 0, 0)).Append(Frame(false)));
        check("drag: button, movement, release", drag[0] == new Button(MouseButton.Left, true) && drag[^1] == new Button(MouseButton.Left, false) && Moved(drag).X > 100);
        var thumb = Play(new Gestures(new Settings { TapToClick = false }), new[] { Frame(true, (1, 0, -2000)) }.Concat(Enumerable.Range(0, 20).Select(i => Frame(true, (1, 0, -2000), (2, i * 40, 0)))));
        check("drag: thumb presses, another finger moves", Moved(thumb).X > 100 && thumb.OfType<Button>().Count() == 1);
        g = new Gestures(new Settings { TapToClick = false });
        Play(g, new[] { Frame(true, (1, 0, 0)) });
        check("reset releases a held button once", g.Reset().SequenceEqual(new[] { new Button(MouseButton.Left, false) }) && g.Reset().Count == 0);

        // Two-finger scroll
        List<MouseAction> Scrolled(int dx, int dy, bool reverse = false) => Play(new Gestures(new Settings { TapToClick = false, ReverseScroll = reverse }), Slide(20, dx, dy, false, (1, 0, 0), (2, 800, 0)));
        int Sum(List<MouseAction> a) => a.Cast<Scroll>().Sum(s => s.Amount);
        check("scroll: fingers up shows lower content", Sum(Scrolled(0, -40)) < -240 && Scrolled(0, -40).Cast<Scroll>().All(s => !s.Horizontal));
        check("scroll: fingers left shows content on the right", Sum(Scrolled(-40, 0)) > 240 && Scrolled(-40, 0).Cast<Scroll>().All(s => s.Horizontal));
        check("scroll: mostly vertical stays vertical", Scrolled(10, 40).Cast<Scroll>().All(s => !s.Horizontal));
        check("scroll: reverse option", Sum(Scrolled(0, 40, true)) == -Sum(Scrolled(0, 40)));
        check("scroll: resting fingers do not scroll", Play(new Gestures(new Settings { TapToClick = false }), Enumerable.Range(0, 100).Select(i => Frame(false, (1, i % 2 * 8, 0), (2, 800, i % 2 * 8)))).Count == 0);
        check("scroll: lifting one finger does not move the pointer", Play(new Gestures(new Settings { TapToClick = false }), Slide(5, 0, 0, false, (1, 0, 0), (2, 800, 0)).Concat(Slide(3, 20, 20, false, (1, 0, 0)))).Count == 0);

        // The trackpad's clock, checked against captured reports: one frame every 11 ms.
        var clock = new[] { "284C1201", "28781201", "28A41201", "28141C01", "28401C01", "286C1C01", "28981C01", "28C41C01", "28F01C01" }.Select(h => TouchReport.ParseFrames(Convert.FromHexString(h))[0]).ToList();
        check("time: captured reports are 11 ms apart", new[] { 1, 2, 4, 5, 6, 7, 8 }.All(i => clock[i].Since(clock[i - 1].Time) == 11));
        check("time: wraps around", new TouchFrame(false, new(), 5).Since(0x3FFFFF) == 6);

        // Taps: frames 11 ms apart, ending with all fingers up
        List<TouchFrame> Touch(int frames, int dx, bool pressed, int startTime, params (int Id, int X, int Y)[] fingers) =>
            Slide(frames, dx, 0, pressed, fingers).Append(Frame(false)).Select((f, i) => f with { Time = (startTime + i * 11) & 0x3FFFFF }).ToList();
        var leftTap = new MouseAction[] { new Button(MouseButton.Left, true), new Button(MouseButton.Left, false) };
        var rightTap = new MouseAction[] { new Button(MouseButton.Right, true), new Button(MouseButton.Right, false) };
        Gestures Tapping() => new(new Settings());
        check("tap: one finger is a left click", Play(Tapping(), Touch(8, 0, false, 0, (1, 0, 0))).SequenceEqual(leftTap));
        check("tap: two fingers is a right click", Play(Tapping(), Touch(8, 0, false, 0, (1, 0, 0), (2, 800, 0))).SequenceEqual(rightTap));
        check("tap: a wobbling finger does not move the pointer", Play(Tapping(), Touch(10, 4, false, 0, (1, 0, 0))).SequenceEqual(leftTap));
        check("tap: works while the clock wraps", Play(Tapping(), Touch(8, 0, false, 0x3FFFE0, (1, 0, 0))).SequenceEqual(leftTap));
        var staggered = new[] { Frame(false, (1, 0, 0)), Frame(false, (1, 0, 0), (2, 800, 0)), Frame(false, (1, 0, 0), (2, 800, 0)), Frame(false, (2, 800, 0)), Frame(false) }.Select((f, i) => f with { Time = i * 11 });
        check("tap: two fingers landing and lifting unevenly", Play(Tapping(), staggered).SequenceEqual(rightTap));
        g = Tapping();
        check("tap: twice is a double click", Play(g, Touch(6, 0, false, 0, (1, 0, 0))).Concat(Play(g, Touch(6, 0, false, 150, (2, 5, 0)))).SequenceEqual(leftTap.Concat(leftTap)));
        check("tap: resting too long is not a tap", Play(Tapping(), Touch(30, 0, false, 0, (1, 0, 0))).Count == 0);
        check("tap: three fingers is not a tap", Play(Tapping(), Touch(6, 0, false, 0, (1, 0, 0), (2, 500, 0), (3, 900, 0))).Count == 0);
        check("tap: a quick swipe moves and does not click", Play(Tapping(), Touch(10, 40, false, 0, (1, 0, 0))) is { Count: > 0 } swipe && swipe.All(a => a is Move));
        check("tap: a quick scroll does not click", Play(Tapping(), Touch(10, 40, false, 0, (1, 0, 0), (2, 800, 0))) is { Count: > 0 } flick && flick.All(a => a is Scroll));
        check("tap: a physical click is not doubled", Play(Tapping(), Touch(6, 0, true, 0, (1, 0, 0))).SequenceEqual(leftTap));
        check("tap: slow movement starts once it cannot be a tap", Moved(Play(Tapping(), Touch(120, 1, false, 0, (1, 0, 0)))).X >= 20);
        g = Tapping();
        Play(g, Touch(3, 0, false, 0, (1, 0, 0)).Take(3));
        check("tap: a lost connection does not click", g.Reset().Count == 0 && Play(g, new[] { Frame(false) with { Time = 40 } }).Count == 0);
        check("tap: can be turned off", Play(new Gestures(new Settings { TapToClick = false }), Touch(8, 0, false, 0, (1, 0, 0))).Count == 0);

        // Real captured data: one slow finger must not click, scroll or jump.
        var real = new[] { "284C12012083D8132026C58032", "287812011FA3D8172124C58042", "28A412011FC3D81B2123C58042" }.SelectMany(h => TouchReport.ParseFrames(Convert.FromHexString(h)));
        check("captured finger: no click or jump", Play(new Gestures(new Settings { TapToClick = false }), real).All(a => a is Move { X: >= -2 and <= 2, Y: >= -2 and <= 2 }));

        // Output
        check("output: INPUT size", IntPtr.Size != 8 || Marshal.SizeOf<MouseOutput.Input>() == 40);
        MouseOutput.MouseInput Out(MouseAction a) => MouseOutput.Translate(a) is [{ Type: 0 } only] ? only.Data.Mouse : throw new InvalidOperationException();
        check("output: mouse flags", Out(new Move(3, -4)) is { X: 3, Y: -4, Flags: 1 }
            && Out(new Button(MouseButton.Left, true)).Flags == 2 && Out(new Button(MouseButton.Left, false)).Flags == 4
            && Out(new Button(MouseButton.Right, true)).Flags == 8 && Out(new Button(MouseButton.Right, false)).Flags == 16
            && Out(new Scroll(-120, false)) is { Data: -120, Flags: 0x800 } && Out(new Scroll(120, true)) is { Data: 120, Flags: 0x1000 });
        (ushort, uint)[] KeysOf(Shortcut s) => MouseOutput.Translate(new Press(s)).Select(i => i.Type == 1 ? (i.Data.Key.Key, i.Data.Key.Flags) : default).ToArray();
        check("output: next desktop is Win+Ctrl+Right", KeysOf(Shortcut.NextDesktop).SequenceEqual(new (ushort, uint)[] { (0x5B, 1), (0x11, 0), (0x27, 1), (0x27, 3), (0x11, 2), (0x5B, 3) }));
        check("output: the other shortcuts", KeysOf(Shortcut.PreviousDesktop)[2].Item1 == 0x25 && KeysOf(Shortcut.TaskView)[1].Item1 == 0x09 && KeysOf(Shortcut.ShowDesktop)[1].Item1 == 0x44);
        check("output: every pressed key is released", Enum.GetValues<Shortcut>().All(s => KeysOf(s).GroupBy(k => k.Item1).All(k => k.Count() == 2 && (k.First().Item2 & 2) == 0 && (k.Last().Item2 & 2) == 2)));

        // Three-finger swipes
        var three = new[] { (1, 0, 0), (2, 500, 0), (3, 900, 0) };
        List<MouseAction> Swiped(int dx, int dy, int frames = 20) => Play(new Gestures(new Settings()), Slide(frames, dx, dy, false, three).Append(Frame(false)).Select((f, i) => f with { Time = i * 11 }));
        bool Only(List<MouseAction> a, Shortcut s) => a.SequenceEqual(new[] { new Press(s) });
        check("swipe: left is the next desktop, right the previous", Only(Swiped(-50, 5), Shortcut.NextDesktop) && Only(Swiped(50, 5), Shortcut.PreviousDesktop));
        check("swipe: up is task view, down shows the desktop", Only(Swiped(5, -50), Shortcut.TaskView) && Only(Swiped(5, 50), Shortcut.ShowDesktop));
        check("swipe: a long swipe counts once", Only(Swiped(-50, 0, 100), Shortcut.NextDesktop));
        check("swipe: a short movement does nothing", Swiped(-10, 0).Count == 0);
        g = new Gestures(new Settings());
        var after = Play(g, Slide(20, -50, 0, false, three).Concat(Slide(20, -50, 0, false, (1, -1000, 0), (2, -500, 0))).Concat(Slide(20, -50, 0, false, (1, -2000, 0))).Append(Frame(false)).Select((f, i) => f with { Time = i * 11 }));
        check("swipe: lifting unevenly does not scroll, move or click", Only(after, Shortcut.NextDesktop));
        check("swipe: the next touch works normally", Moved(Play(g, Slide(20, 40, 0, false, (1, 0, 0)))).X > 100 && Play(g, new[] { Frame(false) }).Count == 0
            && Only(Play(g, Slide(20, 50, 0, false, three)), Shortcut.PreviousDesktop));
        check("swipe: pressing with three fingers drags instead", Play(new Gestures(new Settings()), Slide(20, 50, 0, true, three)).All(a => a is Button or Move));
        check("swipe: can be turned off", Play(new Gestures(new Settings { ThreeFingerSwipes = false }), Slide(20, 50, 0, false, three)).Count == 0);
    }
}
