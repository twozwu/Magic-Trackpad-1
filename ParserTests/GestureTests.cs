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
        List<MouseAction> Scrolled(int dx, int dy, bool reverse = false) => Play(new Gestures(new Settings { TapToClick = false, ReverseScroll = reverse, TwoFingerSwipe = TwoFingerSwipe.Scroll }), Slide(20, dx, dy, false, (1, 0, 0), (2, 800, 0)));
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
        Gestures Tapping() => new(new Settings { TapDrag = false });
        check("tap: one finger is a left click", Play(Tapping(), Touch(8, 0, false, 0, (1, 0, 0))).SequenceEqual(leftTap));
        check("tap: two fingers is a right click", Play(Tapping(), Touch(8, 0, false, 0, (1, 0, 0), (2, 800, 0))).SequenceEqual(rightTap));
        check("tap: a wobbling finger does not move the pointer", Play(Tapping(), Touch(10, 4, false, 0, (1, 0, 0))).SequenceEqual(leftTap));
        check("tap: works while the clock wraps", Play(Tapping(), Touch(8, 0, false, 0x3FFFE0, (1, 0, 0))).SequenceEqual(leftTap));
        var staggered = new[] { Frame(false, (1, 0, 0)), Frame(false, (1, 0, 0), (2, 800, 0)), Frame(false, (1, 0, 0), (2, 800, 0)), Frame(false, (2, 800, 0)), Frame(false) }.Select((f, i) => f with { Time = i * 11 });
        check("tap: two fingers landing and lifting unevenly", Play(Tapping(), staggered).SequenceEqual(rightTap));
        g = Tapping();
        check("tap: twice is a double click", Play(g, Touch(6, 0, false, 0, (1, 0, 0))).Concat(Play(g, Touch(6, 0, false, 150, (2, 5, 0)))).SequenceEqual(leftTap.Concat(leftTap)));
        check("tap: resting too long is not a tap", Play(Tapping(), Touch(30, 0, false, 0, (1, 0, 0))).Count == 0);
        check("tap: three fingers is a middle click", Play(Tapping(), Touch(6, 0, false, 0, (1, 0, 0), (2, 500, 0), (3, 900, 0))).SequenceEqual(new[] { new Button(MouseButton.Middle, true), new Button(MouseButton.Middle, false) }));
        check("tap: four fingers is not a tap", Play(Tapping(), Touch(6, 0, false, 0, (1, 0, 0), (2, 500, 0), (3, 900, 0), (4, 1300, 0))).Count == 0);
        check("tap: a quick swipe moves and does not click", Play(Tapping(), Touch(10, 40, false, 0, (1, 0, 0))) is { Count: > 0 } swipe && swipe.All(a => a is Move));
        check("tap: a quick scroll does not click", Play(new Gestures(new Settings { TwoFingerSwipe = TwoFingerSwipe.Scroll }), Touch(10, 40, false, 0, (1, 0, 0), (2, 800, 0))) is { Count: > 0 } flick && flick.All(a => a is Scroll));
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
            && Out(new Button(MouseButton.Middle, true)).Flags == 0x20 && Out(new Button(MouseButton.Middle, false)).Flags == 0x40
            && Out(new Scroll(-120, false)) is { Data: -120, Flags: 0x800 } && Out(new Scroll(120, true)) is { Data: 120, Flags: 0x1000 });
        (ushort, uint)[] KeysOf(Shortcut s) => MouseOutput.Translate(new Press(s)).Select(i => i.Type == 1 ? (i.Data.Key.Key, i.Data.Key.Flags) : default).ToArray();
        check("output: next desktop is Win+Ctrl+Right", KeysOf(Shortcut.NextDesktop).SequenceEqual(new (ushort, uint)[] { (0x5B, 1), (0x11, 0), (0x27, 1), (0x27, 3), (0x11, 2), (0x5B, 3) }));
        check("output: the other shortcuts", KeysOf(Shortcut.PreviousDesktop)[2].Item1 == 0x25 && KeysOf(Shortcut.TaskView)[1].Item1 == 0x09 && KeysOf(Shortcut.ShowDesktop)[1].Item1 == 0x44);
        check("output: pages use the mouse side buttons", new[] { (Shortcut.PageBack, 1), (Shortcut.PageForward, 2) }.All(p => MouseOutput.Translate(new Press(p.Item1)) is [{ Type: 0 } down, { Type: 0 } up]
            && down.Data.Mouse.Data == p.Item2 && down.Data.Mouse.Flags == 0x80 && up.Data.Mouse.Data == p.Item2 && up.Data.Mouse.Flags == 0x100));
        check("output: every pressed key is released", Enum.GetValues<Shortcut>().Where(s => s is not (Shortcut.PageBack or Shortcut.PageForward)).All(s => KeysOf(s).GroupBy(k => k.Item1).All(k => k.Count() == 2 && (k.First().Item2 & 2) == 0 && (k.Last().Item2 & 2) == 2)));


        // Two fingers sideways
        List<MouseAction> Sideways(TwoFingerSwipe mode, int dx, int dy, int frames = 20) =>
            Play(new Gestures(new Settings { TwoFingerSwipe = mode }), Slide(frames, dx, dy, false, (1, 0, 0), (2, 800, 0)).Append(Frame(false)).Select((f, i) => f with { Time = i * 11 }));
        bool Page(List<MouseAction> a, Shortcut s) => a.SequenceEqual(new[] { new Press(s) });
        check("pages: right goes back, left goes forward", Page(Sideways(TwoFingerSwipe.Pages, 40, 0), Shortcut.PageBack) && Page(Sideways(TwoFingerSwipe.Pages, -40, 0), Shortcut.PageForward));
        check("pages: reversed", Page(Sideways(TwoFingerSwipe.PagesReversed, -40, 0), Shortcut.PageBack) && Page(Sideways(TwoFingerSwipe.PagesReversed, 40, 0), Shortcut.PageForward));
        check("pages: a long swipe changes one page", Page(Sideways(TwoFingerSwipe.Pages, 40, 5, 100), Shortcut.PageBack));
        check("pages: a short swipe does nothing", Sideways(TwoFingerSwipe.Pages, 10, 0).Count == 0);
        check("pages: vertical and diagonal movement still scrolls", new[] { (0, 40), (10, 40), (40, 40), (-45, -40) }.All(d => Sideways(TwoFingerSwipe.Pages, d.Item1, d.Item2) is { Count: > 0 } a && a.All(s => s is Scroll { Horizontal: false })));
        check("pages: drifting sideways while scrolling does not change page", Play(new Gestures(new Settings { TwoFingerSwipe = TwoFingerSwipe.Pages }), Slide(10, 0, 40, false, (1, 0, 0), (2, 800, 0)).Concat(Slide(30, 40, 0, false, (1, 0, 360), (2, 800, 360)))).All(s => s is Scroll { Horizontal: false }));
        check("pages: no effect when set to none", Sideways(TwoFingerSwipe.None, 40, 0).Count == 0 && Sideways(TwoFingerSwipe.None, 0, 40).Count > 0);
        g = new Gestures(new Settings { TwoFingerSwipe = TwoFingerSwipe.Pages });
        var paged = Play(g, Slide(20, 40, 0, false, (1, 0, 0), (2, 800, 0)).Concat(Slide(20, 40, 0, false, (1, 760, 0))).Append(Frame(false)).Select((f, i) => f with { Time = i * 11 }));
        check("pages: lifting one finger first does not move or click", Page(paged, Shortcut.PageBack));
        check("pages: two-finger tap is still a right click", Play(g, Touch(8, 0, false, 0, (1, 0, 0), (2, 800, 0))).SequenceEqual(rightTap));

        // Three-finger swipes
        var three = new[] { (1, 0, 0), (2, 500, 0), (3, 900, 0) };
        List<MouseAction> Swiped(int dx, int dy, int frames = 20) => Play(new Gestures(new Settings { ThreeFingerSwipe = ThreeFingerSwipe.Desktops }), Slide(frames, dx, dy, false, three).Append(Frame(false)).Select((f, i) => f with { Time = i * 11 }));
        bool Only(List<MouseAction> a, Shortcut s) => a.SequenceEqual(new[] { new Press(s) });
        check("swipe: left is the next desktop, right the previous", Only(Swiped(-50, 5), Shortcut.NextDesktop) && Only(Swiped(50, 5), Shortcut.PreviousDesktop));
        check("swipe: up is task view, down shows the desktop", Only(Swiped(5, -50), Shortcut.TaskView) && Only(Swiped(5, 50), Shortcut.ShowDesktop));
        check("swipe: a long swipe counts once", Only(Swiped(-50, 0, 100), Shortcut.NextDesktop));
        check("swipe: a short movement does nothing", Swiped(-10, 0).Count == 0);
        g = new Gestures(new Settings { ThreeFingerSwipe = ThreeFingerSwipe.Desktops });
        var after = Play(g, Slide(20, -50, 0, false, three).Concat(Slide(20, -50, 0, false, (1, -1000, 0), (2, -500, 0))).Concat(Slide(20, -50, 0, false, (1, -2000, 0))).Append(Frame(false)).Select((f, i) => f with { Time = i * 11 }));
        check("swipe: lifting unevenly does not scroll, move or click", Only(after, Shortcut.NextDesktop));
        check("swipe: the next touch works normally", Moved(Play(g, Slide(20, 40, 0, false, (1, 0, 0)))).X > 100 && Play(g, new[] { Frame(false) }).Count == 0
            && Only(Play(g, Slide(20, 50, 0, false, three)), Shortcut.PreviousDesktop));
        check("swipe: pressing with three fingers drags instead", Play(new Gestures(new Settings { ThreeFingerSwipe = ThreeFingerSwipe.Desktops }), Slide(20, 50, 0, true, three)).All(a => a is Button or Move));
        check("swipe: can be turned off", new[] { (50, 0), (0, 50) }.All(d => Play(new Gestures(new Settings { ThreeFingerSwipes = false, ThreeFingerSwipe = ThreeFingerSwipe.None }), Slide(20, d.Item1, d.Item2, false, three)).Count == 0));
        List<MouseAction> ThreeSideways(ThreeFingerSwipe mode, int dx) => Play(new Gestures(new Settings { ThreeFingerSwipe = mode }), Slide(20, dx, 0, false, three));
        check("swipe: sideways changes pages by default", new Settings().ThreeFingerSwipe == ThreeFingerSwipe.Pages
            && Only(ThreeSideways(ThreeFingerSwipe.Pages, 50), Shortcut.PageBack) && Only(ThreeSideways(ThreeFingerSwipe.Pages, -50), Shortcut.PageForward)
            && Only(ThreeSideways(ThreeFingerSwipe.PagesReversed, 50), Shortcut.PageForward));

        // Tap, then touch again and hold
        IEnumerable<TouchFrame> At(int start, IEnumerable<TouchFrame> frames) => frames.Select((f, i) => f with { Time = start + i * 11 });
        MouseAction down = new Button(MouseButton.Left, true), up = new Button(MouseButton.Left, false);
        var firstTap = Touch(5, 0, false, 0, (1, 0, 0));   // lifted at 55 ms
        Gestures Tapped() { var t = new Gestures(new Settings()); check("tap drag: the tap presses at once", Play(t, firstTap).SequenceEqual(new[] { down }) && t.ExpiresAfter == 200); return t; }
        g = Tapped();
        check("tap drag: a single tap is released when nothing follows", g.Elapse(200).SequenceEqual(new[] { up }) && g.ExpiresAfter == null && g.Elapse(200).Count == 0);
        g = Tapped();
        var tapDrag = Play(g, At(150, Slide(30, 40, 0, false, (2, 0, 0)).Append(Frame(false))));
        check("tap drag: moving drags with the same press and releases on lift", tapDrag[^1] == up && tapDrag.OfType<Button>().Count() == 1 && Moved(tapDrag).X > 200 && g.ExpiresAfter == null);
        g = Tapped();
        check("tap drag: holding still keeps the button down", Play(g, At(150, Slide(100, 0, 0, false, (2, 0, 0)))).Count == 0 && g.ExpiresAfter == null
            && Moved(Play(g, At(1250, Slide(10, 40, 0, false, (2, 0, 0))))).X > 50 && Play(g, new[] { Frame(false) with { Time = 1400 } }).SequenceEqual(new[] { up }));
        g = Tapped();
        check("tap drag: two quick taps are a double click", Play(g, Touch(5, 0, false, 150, (2, 0, 0))).SequenceEqual(new[] { up, down }) && g.Elapse(200).SequenceEqual(new[] { up }));
        g = Tapped();
        var late = Play(g, At(400, Slide(20, 40, 0, false, (2, 0, 0))));
        check("tap drag: a later touch only moves", late[0] == up && late.Skip(1).All(a => a is Move));
        g = Tapped();
        check("tap drag: two fingers next is a right click", Play(g, Touch(5, 0, false, 150, (2, 0, 0), (3, 800, 0))).SequenceEqual(new[] { up }.Concat(rightTap)));
        g = Tapped();
        check("tap drag: a physical click next is separate", Play(g, At(150, Slide(3, 0, 0, true, (2, 0, 0)).Append(Frame(false)))).SequenceEqual(new[] { up, down, up }));
        g = Tapped();
        check("tap drag: disconnecting releases the button", g.Reset().SequenceEqual(new[] { up }) && g.Reset().Count == 0);
        g = Tapped();
        Play(g, At(150, Slide(30, 40, 0, false, (2, 0, 0))));
        check("tap drag: disconnecting while dragging releases the button", g.Reset().SequenceEqual(new[] { up }));

        // Coasting: two fingers scroll, lift, and the page runs on
        (int, int, int)[] pair = { (1, 0, 0), (2, 800, 0) };
        (Gestures G, List<MouseAction> Fingers) Flick(int dy, Settings? s = null, int frames = 20, int rest = 0, int dx = 0)
        {
            var t = new Gestures(s ?? new Settings());
            var slide = Slide(frames, dx, dy, false, pair).ToList();
            slide.AddRange(Enumerable.Repeat(slide[^1], rest));
            return (t, Play(t, At(0, slide.Append(Frame(false)))));
        }
        List<MouseAction> Run(Gestures t, int step = 10) { var a = new List<MouseAction>(); for (int i = 0; i < 1000 && t.ExpiresAfter != null; i++) a.AddRange(t.Elapse(step)); return a; }
        var (flicked, touched) = Flick(-60);
        var coasted = Run(flicked);
        check("coast: continues in the same direction and stops by itself", Sum(touched) < 0 && coasted.Count > 5 && coasted.Cast<Scroll>().All(s => s.Amount < 0 && !s.Horizontal) && flicked.ExpiresAfter == null);
        // 60 units per 11 ms * 0.6 = 3.27 wheel units per ms; times 325 ms, less the slow end that is cut off
        check("coast: distance follows the speed", Sum(coasted) is < -1000 and > -1070);
        var perStep = coasted.Cast<Scroll>().Select(s => Math.Abs(s.Amount)).ToList();
        check("coast: slows down", perStep.Take(5).Sum() > 2 * perStep.Skip(perStep.Count / 2).Take(5).Sum());
        check("coast: same distance whatever the timer does", Math.Abs(Sum(Run(Flick(-60).G, 16)) - Sum(coasted)) < 30 && Math.Abs(Sum(Run(Flick(-60).G, 35)) - Sum(coasted)) < 30);
        check("coast: faster flicks go further", Math.Abs(Sum(Run(Flick(-120).G))) > 1.8 * Math.Abs(Sum(coasted)));
        check("coast: a short flick works", Run(Flick(-60, frames: 9).G).Count > 0);
        check("coast: slow scrolling or stopping first does not coast", Flick(-4, frames: 60).G.ExpiresAfter == null && Flick(-60, rest: 8).G.ExpiresAfter == null);
        check("coast: sideways, and with the direction reversed", Run(Flick(0, dx: -60).G).Cast<Scroll>().All(s => s is { Horizontal: true, Amount: > 0 }) && Sum(Run(Flick(-60, new Settings { ReverseScroll = true }).G)) > 1000);
        check("coast: can be turned off", Flick(-60, new Settings { ScrollCoasting = false }).G.ExpiresAfter == null);
        var uneven = new Gestures(new Settings());
        Play(uneven, At(0, Slide(20, 0, -60, false, pair).Append(Frame(false, (1, 0, -1200))).Append(Frame(false))));
        check("coast: fingers may lift one after the other", Run(uneven).Count > 5);
        var stays = new Gestures(new Settings());
        Play(stays, At(0, Slide(20, 0, -60, false, pair).Concat(Slide(15, 0, 0, false, (1, 0, -1200))).Append(Frame(false))));
        check("coast: not when one finger stays", stays.ExpiresAfter == null);
        g = Flick(-60).G;
        g.Elapse(50);
        check("coast: touching stops it without a click", Play(g, At(400, Slide(5, 0, 0, false, (3, 0, 0)).Append(Frame(false)))).Count == 0 && g.ExpiresAfter == null);
        check("coast: the next tap clicks again", Play(g, At(900, Slide(5, 0, 0, false, (3, 0, 0)).Append(Frame(false)))).SequenceEqual(new[] { down }));
        g = Flick(-60).G;
        g.StopCoasting();
        check("coast: Ctrl or disconnecting stops it", g.ExpiresAfter == null && Flick(-60).G is var lost && lost.Reset().Count == 0 && lost.ExpiresAfter == null);
        check("coast: page swipes do not coast", Flick(0, new Settings { TwoFingerSwipe = TwoFingerSwipe.Pages }, dx: 60).G.ExpiresAfter == null);

        // Random touches: buttons must always alternate and end released.
        var random = new Random(7);
        bool balanced = true;
        for (int run = 0; run < 300; run++)
        {
            g = new Gestures(new Settings { TwoFingerSwipe = (TwoFingerSwipe)(run % 4), ThreeFingerSwipe = (ThreeFingerSwipe)(run % 3) });
            var all = new List<MouseAction>();
            int time = 0;
            for (int step = 0; step < 80; step++)
            {
                int fingers = random.Next(3) == 0 ? 0 : random.Next(1, 6), length = random.Next(1, 25), dx = random.Next(-60, 61), dy = random.Next(-60, 61);
                if (random.Next(2) == 0) dx = dy = 0;
                var start = Enumerable.Range(0, fingers).Select(i => (i, i * 500, 0)).ToArray();
                foreach (var f in Slide(length, dx, dy, fingers > 0 && random.Next(5) == 0, start)) all.AddRange(g.Process(f with { Time = time += 11 }));
                if (g.ExpiresAfter != null && random.Next(2) == 0) all.AddRange(g.Elapse(200));
            }
            all.AddRange(g.Reset());
            var held = new HashSet<MouseButton>();
            foreach (var b in all.OfType<Button>()) balanced &= b.Down ? held.Count == 0 && held.Add(b.Which) : held.Remove(b.Which);
            balanced &= held.Count == 0;
        }
        check("random touches: one button at a time, always released", balanced);

        // Four fingers move a window
        var four = new[] { (1, 0, 0), (2, 500, 0), (3, 900, 0), (4, 1300, 0) };
        var window = Play(new Gestures(new Settings()), Slide(20, 40, -20, false, four).Append(Frame(false)));
        check("window: four fingers pick it up and move it", window[0] == new MoveWindow(0, 0, true) && window.Skip(1).All(a => a is MoveWindow { Start: false })
            && window.Skip(1).Cast<MoveWindow>().Sum(w => w.X) > 150 && window.Skip(1).Cast<MoveWindow>().Sum(w => w.Y) < -70);
        check("window: resting four fingers does nothing", Play(new Gestures(new Settings()), Slide(50, 0, 0, false, four)).Count == 0);
        var release = Play(new Gestures(new Settings()), Slide(20, 40, 0, false, four).Concat(Slide(20, 40, 0, false, (1, 800, 0), (2, 1300, 0))).Concat(Slide(20, 40, 0, false, (1, 1600, 0))));
        check("window: lifting unevenly does not scroll or move the pointer", release.All(a => a is MoveWindow) && release.Count(a => a is MoveWindow { Start: true }) == 1);
        check("window: can be turned off", Play(new Gestures(new Settings { FourFingerWindow = false }), Slide(20, 40, 0, false, four)).Count == 0);
    }
}
