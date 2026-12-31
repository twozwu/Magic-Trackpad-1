using System.Text.Json.Serialization;
using TrackpadProbe;

namespace TrackpadMouse;

public enum MouseButton { Left, Right, Middle }

/// <summary>What a gesture of three or four fingers can do, in the order of the menu. The names are used in the settings file and as "action.…" texts.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Shortcut
{
    None, MiddleClick, Search, QuickSettings, NotificationCenter, PlayPause, PageBack, PageForward, SwitchApp, TaskView, ShowDesktop, HideOthers,
    PreviousDesktop, NextDesktop, NewDesktop, CloseDesktop, SnapLeft, SnapRight, Maximize, CustomKeys,
}

public abstract record MouseAction
{
    public sealed record Move(int X, int Y) : MouseAction;
    public sealed record Button(MouseButton Which, bool Down) : MouseAction;
    /// <summary>Wheel units (120 = one notch). Positive is up, or right when horizontal.</summary>
    public sealed record Scroll(int Amount, bool Horizontal) : MouseAction;
    public sealed record Press(Shortcut Which) : MouseAction;
    public sealed record PressKeys(KeyCombo Combo) : MouseAction;
    /// <summary>Moves the window under the pointer, in pixels. Start picks the window.</summary>
    public sealed record MoveWindow(int X, int Y, bool Start = false) : MouseAction;
}

/// <summary>Turns touch frames into mouse actions. No Windows calls, so it can be tested with captured data.</summary>
public sealed class Gestures(Settings settings)
{
    // The trackpad reports about 46 units per millimetre.
    private const double PointerGain = 0.25;   // mouse counts per unit; Windows adds its own acceleration
    private const double WindowGain = 0.4;     // pixels per unit; no acceleration is added here
    private const double ScrollGain = 0.6;     // wheel units per unit: one notch per 200 units (about 4 mm)
    private const double ScrollStart = 30;     // travel before a scroll begins and its direction is fixed
    private const double DragStart = 40;       // travel before a press becomes a drag, so clicks do not slip
    private const double WindowStart = 60;     // travel before four fingers pick up a window
    private const int ScrollStep = 12;         // smallest wheel amount sent
    private const int CoastWindow = 66;        // milliseconds before the lift that decide the coasting speed
    private const double CoastTime = 325;      // milliseconds in which the speed falls to about a third
    private const double CoastStart = 0.3, CoastStop = 0.05, CoastMax = 12;   // wheel units per millisecond
    private const int FrameTime = 11;          // milliseconds between reports
    private const int SettleFrames = 3;        // movement ignored after fingers land or lift
    private const double SwipeStart = 350;     // travel for a two- or three-finger swipe, about 8 mm
    private const double SwipeRatio = 1.5;     // how clearly a swipe must favour one direction
    private const int TapTime = 200;           // milliseconds from first touch to last lift
    private const double TapTravel = 45;       // about 1 mm; more is a movement
    private const int ManyTapTime = 300;       // the same for three and four fingers, which never land and lift together
    private const double ManyTapTravel = 120;  // about 2.6 mm, because the hand rolls a little; a swipe is much longer
    private const int TapDragWait = 200;       // milliseconds after a tap in which a new touch can hold the button

    private Dictionary<int, Finger> _last = new();
    private int _settle;
    private MouseButton? _held;                // the physical click
    private bool _dragging;
    private bool? _horizontal;
    private double _travelX, _travelY, _restX, _restY;
    private readonly List<(int Time, double Wheel)> _scrolled = new();   // recent scrolling, for the coasting speed
    private bool _scrolledSideways;
    private double _coast, _coastRest;         // speed in wheel units per millisecond; 0 = not coasting
    private bool _swiped;                      // ignore the rest of this touch after a swipe
    private bool _movingWindow;
    private bool _tapOpen;                     // this touch may still turn out to be a tap
    private int _tapStart, _tapFingers;
    private readonly Dictionary<int, Finger> _tapOrigins = new();
    // After a one-finger tap the left button stays down for a moment. Touching again and holding
    // continues that same press as a drag; otherwise it is released and was a normal click.
    private bool _tapHeld, _tapDragging;
    private int _tapLift;

    /// <summary>Call <see cref="Elapse"/> if no frame arrives within this many milliseconds.</summary>
    public int? ExpiresAfter => _coast != 0 ? 10 : _tapHeld && _last.Count == 0 ? TapDragWait : null;

    public List<MouseAction> Process(TouchFrame frame)
    {
        var actions = new List<MouseAction>();
        var now = new Dictionary<int, Finger>();
        foreach (var finger in frame.Fingers) now[finger.Id] = finger;

        bool caught = _coast != 0 && (now.Count > 0 || frame.Pressed);
        if (caught) _coast = 0;
        UpdateButton(frame.Pressed, now.Count, actions);
        UpdateTap(frame, now, actions);
        if (caught) _tapOpen = false;              // this touch stopped the page; it is not a click
        // Drags continue when another finger lands or lifts.
        bool dragging = _held != null || _tapDragging || _movingWindow;
        bool changed = now.Count != _last.Count || now.Keys.Any(id => !_last.ContainsKey(id));
        if (changed && !dragging) { _settle = SettleFrames; ResetTravel(); }

        // Settling frames still update positions, so no jump follows.
        if (_settle > 0 && !dragging) _settle--;
        else if (_held != null) Drag(now, actions);
        else if (_movingWindow) MoveWindow(now, actions);
        else if (_swiped) { }
        else if (_tapDragging) MovePointer(Fastest(now), actions);
        else if (now.Count == 1 && _tapOpen) { }   // hold the pointer still, so a tap lands where it was aimed
        else if (now.Count == 1) MovePointer(Delta(now.Values.First()), actions);
        else if (now.Count == 2 && _tapOpen && _tapFingers > 2) { }   // the last fingers of a tap; not a scroll
        else if (now.Count == 2) Scroll(frame, now.Values, actions);
        else if (now.Count == 3) Swipe(settings.ThreeFingers, now.Values, actions);
        else if (now.Count == 4 && settings.FourFingerWindow) PickUpWindow(now, actions);
        else if (now.Count == 4) Swipe(settings.FourFingers, now.Values, actions);
        if (now.Count == 0) _swiped = false;
        if (actions.Any(a => a is MouseAction.Scroll)) _tapOpen = false;
        UpdateCoast(frame, now.Count);

        _last = now;
        return actions;
    }

    /// <summary>Time passed without a frame: coasts on, or ends a tap that no other touch followed.</summary>
    public List<MouseAction> Elapse(int milliseconds)
    {
        var actions = new List<MouseAction>();
        if (_coast != 0) Coast(Math.Clamp(milliseconds, 0, 100), actions);
        else if (_last.Count == 0) ReleaseTap(actions);
        return actions;
    }

    public void StopCoasting() => _coast = 0;

    /// <summary>Call when the trackpad disconnects or the program ends, so no button stays down.</summary>
    public List<MouseAction> Reset()
    {
        var actions = new List<MouseAction>();
        UpdateButton(false, 0, actions);
        ReleaseTap(actions);
        _last.Clear();
        _scrolled.Clear();
        _coast = 0;
        _settle = 0;
        _tapOpen = _swiped = _movingWindow = false;
        ResetTravel();
        return actions;
    }

    private void UpdateButton(bool pressed, int fingers, List<MouseAction> actions)
    {
        if (pressed == (_held != null)) return;
        if (pressed)
        {
            ReleaseTap(actions);
            _movingWindow = false;
            _held = fingers == 2 ? MouseButton.Right : MouseButton.Left;
        }
        actions.Add(new MouseAction.Button(_held!.Value, pressed));
        if (!pressed) { _held = null; _settle = SettleFrames; }
        _dragging = false;
        ResetTravel();
    }

    /// <summary>A short, still touch is a click: one finger left, two right, more as chosen.</summary>
    private void UpdateTap(TouchFrame frame, Dictionary<int, Finger> now, List<MouseAction> actions)
    {
        if (now.Count == 0)
        {
            bool tapped = _tapOpen && !frame.Pressed && frame.Since(_tapStart) <= TapLimit;
            _tapOpen = false;
            if (_last.Count == 0 && _tapHeld && frame.Since(_tapLift) <= TapDragWait) return;   // still waiting
            ReleaseTap(actions);
            if (tapped) Tap(frame, actions);
            return;
        }
        if (_last.Count == 0)
        {
            if (_tapHeld && frame.Since(_tapLift) > TapDragWait) ReleaseTap(actions);
            _tapOpen = settings.TapToClick;
            _tapStart = frame.Time;
            _tapFingers = 0;
            _tapOrigins.Clear();
        }
        if (_tapOpen)
        {
            _tapFingers = Math.Max(_tapFingers, now.Count);
            double limit = _tapFingers > 2 ? ManyTapTravel : TapTravel;
            bool still = true;
            foreach (var finger in now.Values)
            {
                _tapOrigins.TryAdd(finger.Id, finger);
                double x = finger.X - _tapOrigins[finger.Id].X, y = finger.Y - _tapOrigins[finger.Id].Y;
                still &= Math.Sqrt(x * x + y * y) <= limit;
            }
            _tapOpen = still && !frame.Pressed && _tapFingers <= 4 && frame.Since(_tapStart) <= TapLimit;
        }
        if (!_tapHeld || _tapDragging) return;
        if (now.Count > 1) ReleaseTap(actions);      // a new gesture, not a drag
        else if (!_tapOpen) _tapDragging = true;     // held or moved: no longer a second tap
    }

    private int TapLimit => _tapFingers > 2 ? ManyTapTime : TapTime;

    private void Tap(TouchFrame frame, List<MouseAction> actions)
    {
        if (_tapFingers > 2)
        {
            var chosen = _tapFingers == 3 ? settings.ThreeFingers : settings.FourFingers;
            Perform(chosen.Tap, chosen.TapKeys, actions);
            return;
        }
        var button = _tapFingers == 1 ? MouseButton.Left : MouseButton.Right;
        actions.Add(new MouseAction.Button(button, true));
        if (button == MouseButton.Left && settings.TapDrag) { _tapHeld = true; _tapLift = frame.Time; }
        else actions.Add(new MouseAction.Button(button, false));
    }

    private void ReleaseTap(List<MouseAction> actions)
    {
        if (_tapHeld) actions.Add(new MouseAction.Button(MouseButton.Left, false));
        _tapHeld = _tapDragging = false;
    }

    /// <summary>Follows the finger that moves most, so one finger can press while another drags.</summary>
    private void Drag(Dictionary<int, Finger> now, List<MouseAction> actions)
    {
        var delta = Fastest(now);
        if (!_dragging)
        {
            _travelX += delta.X;
            _travelY += delta.Y;
            if (Math.Sqrt(_travelX * _travelX + _travelY * _travelY) < DragStart) return;
            _dragging = true;
            return;
        }
        MovePointer(delta, actions);
    }

    private void MovePointer((double X, double Y) delta, List<MouseAction> actions)
    {
        var (x, y) = WholeSteps(delta, PointerGain);
        if (x != 0 || y != 0) actions.Add(new MouseAction.Move(x, y));
    }

    private void PickUpWindow(Dictionary<int, Finger> now, List<MouseAction> actions)
    {
        AddTravel(now.Values);
        if (Math.Sqrt(_travelX * _travelX + _travelY * _travelY) < WindowStart) return;
        if (_tapOpen && settings.FourFingers.Tap != Shortcut.None) return;   // may still be a tap
        _movingWindow = true;
        actions.Add(new MouseAction.MoveWindow(0, 0, true));
    }

    private void MoveWindow(Dictionary<int, Finger> now, List<MouseAction> actions)
    {
        // One finger may lift briefly; with fewer than three the window is let go.
        if (now.Count < 3) { _movingWindow = false; _swiped = now.Count > 0; ResetTravel(); return; }
        var (x, y) = WholeSteps(Average(now.Values), WindowGain);
        if (x != 0 || y != 0) actions.Add(new MouseAction.MoveWindow(x, y));
    }

    /// <summary>The content follows the fingers, as on a Mac; ReverseScroll turns that around.</summary>
    private void Scroll(TouchFrame frame, IEnumerable<Finger> fingers, List<MouseAction> actions)
    {
        var (x, y) = Average(fingers);
        if (_horizontal == null)
        {
            _travelX += x;
            _travelY += y;
            if (Math.Max(Math.Abs(_travelX), Math.Abs(_travelY)) < ScrollStart) return;
            // Changing pages by mistake is worse than scrolling sideways, so it needs a clearer direction.
            double ratio = settings.TwoFingerSwipe == TwoFingerSwipe.Scroll ? 1 : SwipeRatio;
            _horizontal = Math.Abs(_travelX) > ratio * Math.Abs(_travelY);
            _restX = 0;
            return;
        }
        if (_horizontal.Value && settings.TwoFingerSwipe != TwoFingerSwipe.Scroll)
        {
            _travelX += x;
            _travelY += y;
            if (settings.TwoFingerSwipe == TwoFingerSwipe.None || !SwipeDone(out bool sideways) || !sideways) return;
            ChangePage(settings.TwoFingerSwipe == TwoFingerSwipe.PagesReversed, actions);
            return;
        }
        double wheel = _horizontal.Value ? -x : y;   // fingers away from the user: y falls, wheel down
        wheel *= settings.ReverseScroll ? -ScrollGain : ScrollGain;
        _scrolled.Add((frame.Time, wheel));
        _scrolledSideways = _horizontal.Value;
        _restX += wheel;
        int amount = (int)_restX;
        if (Math.Abs(amount) < ScrollStep) return;
        _restX -= amount;
        actions.Add(new MouseAction.Scroll(amount, _horizontal.Value));
    }

    /// <summary>Starts coasting when the last finger lifts soon after a scroll that was still moving.</summary>
    private void UpdateCoast(TouchFrame frame, int fingers)
    {
        _scrolled.RemoveAll(s => frame.Since(s.Time) > CoastWindow);
        if (fingers > 2 || frame.Pressed || _swiped) _scrolled.Clear();
        if (fingers > 0 || _scrolled.Count == 0) return;
        // Resting fingers add zeros, so stopping before the lift gives no speed.
        int span = new TouchFrame(false, frame.Fingers, _scrolled[^1].Time).Since(_scrolled[0].Time) + FrameTime;
        double speed = _scrolled.Sum(s => s.Wheel) / span;
        if (settings.ScrollCoasting && _scrolled.Count > 1 && Math.Abs(speed) >= CoastStart)
        {
            _coast = Math.Clamp(speed, -CoastMax, CoastMax);
            _coastRest = 0;
        }
        _scrolled.Clear();
    }

    private void Coast(int milliseconds, List<MouseAction> actions)
    {
        double left = Math.Exp(-milliseconds / CoastTime);
        _coastRest += _coast * CoastTime * (1 - left);
        _coast *= left;
        if (Math.Abs(_coast) < CoastStop) _coast = 0;
        int amount = (int)_coastRest;
        if (Math.Abs(amount) < ScrollStep) return;
        _coastRest -= amount;
        actions.Add(new MouseAction.Scroll(amount, _scrolledSideways));
    }

    /// <summary>One action per touch.</summary>
    private void Swipe(FingerGestures chosen, IEnumerable<Finger> fingers, List<MouseAction> actions)
    {
        AddTravel(fingers);
        if (!SwipeDone(out bool sideways)) return;
        var (action, keys) = sideways ? _travelX < 0 ? (chosen.Left, chosen.LeftKeys) : (chosen.Right, chosen.RightKeys)
            : _travelY < 0 ? (chosen.Up, chosen.UpKeys) : (chosen.Down, chosen.DownKeys);
        _swiped = true;
        Perform(action, keys, actions);
    }

    /// <summary>Fingers moving right go back, as on a Mac and in browsers.</summary>
    private void ChangePage(bool reversed, List<MouseAction> actions)
    {
        _swiped = true;
        Perform(_travelX > 0 != reversed ? Shortcut.PageBack : Shortcut.PageForward, null, actions);
    }

    private static void Perform(Shortcut shortcut, string? keys, List<MouseAction> actions)
    {
        if (shortcut == Shortcut.MiddleClick) actions.AddRange(new[] { new MouseAction.Button(MouseButton.Middle, true), new MouseAction.Button(MouseButton.Middle, false) });
        else if (shortcut == Shortcut.CustomKeys) { if (KeyCombo.Parse(keys) is { } combo) actions.Add(new MouseAction.PressKeys(combo)); }
        else if (shortcut != Shortcut.None) actions.Add(new MouseAction.Press(shortcut));
    }

    private bool SwipeDone(out bool sideways)
    {
        double x = Math.Abs(_travelX), y = Math.Abs(_travelY);
        sideways = x > y;
        return Math.Max(x, y) >= SwipeStart && Math.Max(x, y) >= SwipeRatio * Math.Min(x, y);
    }

    /// <summary>Whole pixels to move now; the remainder is kept so slow movement is not lost.</summary>
    private (int X, int Y) WholeSteps((double X, double Y) delta, double gain)
    {
        _restX += delta.X * gain * settings.Speed;
        _restY += delta.Y * gain * settings.Speed;   // both trackpad and screen Y grow toward the user
        int x = (int)_restX, y = (int)_restY;
        _restX -= x;
        _restY -= y;
        return (x, y);
    }

    private void AddTravel(IEnumerable<Finger> fingers)
    {
        var (x, y) = Average(fingers);
        _travelX += x;
        _travelY += y;
    }

    private (double X, double Y) Average(IEnumerable<Finger> fingers)
    {
        var deltas = fingers.Select(Delta).ToList();
        return (deltas.Average(d => d.X), deltas.Average(d => d.Y));
    }

    private (double X, double Y) Fastest(Dictionary<int, Finger> now) =>
        now.Values.Select(Delta).DefaultIfEmpty().MaxBy(d => d.X * d.X + d.Y * d.Y);

    private (double X, double Y) Delta(Finger finger) =>
        _last.TryGetValue(finger.Id, out var before) ? (finger.X - before.X, finger.Y - before.Y) : (0, 0);

    private void ResetTravel()
    {
        _travelX = _travelY = _restX = _restY = 0;
        _horizontal = null;
    }
}
