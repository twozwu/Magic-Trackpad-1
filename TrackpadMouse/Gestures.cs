using TrackpadProbe;

namespace TrackpadMouse;

public enum MouseButton { Left, Right }
public enum Shortcut { NextDesktop, PreviousDesktop, TaskView, ShowDesktop }

public abstract record MouseAction
{
    public sealed record Move(int X, int Y) : MouseAction;
    public sealed record Button(MouseButton Which, bool Down) : MouseAction;
    /// <summary>Wheel units (120 = one notch). Positive is up, or right when horizontal.</summary>
    public sealed record Scroll(int Amount, bool Horizontal) : MouseAction;
    public sealed record Press(Shortcut Which) : MouseAction;
}

/// <summary>Turns touch frames into mouse actions. No Windows calls, so it can be tested with captured data.</summary>
public sealed class Gestures(Settings settings)
{
    // The trackpad reports about 46 units per millimetre.
    private const double PointerGain = 0.25;   // mouse counts per unit; Windows adds its own acceleration
    private const double ScrollGain = 0.6;     // wheel units per unit: one notch per 200 units (about 4 mm)
    private const double ScrollStart = 30;     // travel before a scroll begins and its direction is fixed
    private const double DragStart = 40;       // travel before a press becomes a drag, so clicks do not slip
    private const int ScrollStep = 12;         // smallest wheel amount sent
    private const int SettleFrames = 3;        // movement ignored after fingers land or lift
    private const double SwipeStart = 350;     // travel for a three-finger swipe, about 8 mm
    private const double SwipeRatio = 1.5;     // how clearly a swipe must favour one direction
    private const int TapTime = 200;           // milliseconds from first touch to last lift
    private const double TapTravel = 45;       // about 1 mm; more is a movement

    private Dictionary<int, Finger> _last = new();
    private int _settle;
    private MouseButton? _held;
    private bool _dragging;
    private bool? _horizontal;
    private double _travelX, _travelY, _restX, _restY;
    private bool _swiped;                      // ignore the rest of this touch after a swipe
    private bool _tapOpen;                     // this touch may still turn out to be a tap
    private int _tapStart, _tapFingers;
    private readonly Dictionary<int, Finger> _tapOrigins = new();

    public List<MouseAction> Process(TouchFrame frame)
    {
        var actions = new List<MouseAction>();
        var now = new Dictionary<int, Finger>();
        foreach (var finger in frame.Fingers) now[finger.Id] = finger;

        UpdateButton(frame.Pressed, now.Count, actions);
        UpdateTap(frame, now, actions);
        bool changed = now.Count != _last.Count || now.Keys.Any(id => !_last.ContainsKey(id));
        if (changed)
        {
            // A drag continues when another finger lands or lifts.
            if (_held == null) { _settle = SettleFrames; ResetTravel(); }
        }
        // Settling frames still update positions, so no jump follows.
        if (_settle > 0 && _held == null) _settle--;
        else if (_held != null) Drag(now, actions);
        else if (_swiped) { }
        else if (now.Count == 1 && _tapOpen) { }   // hold the pointer still, so a tap lands where it was aimed
        else if (now.Count == 1) MovePointer(Delta(now.Values.First()), actions);
        else if (now.Count == 2) Scroll(now.Values, actions);
        else if (now.Count == 3 && settings.ThreeFingerSwipes) Swipe(now.Values, actions);
        if (now.Count == 0) _swiped = false;
        if (actions.Any(a => a is MouseAction.Scroll)) _tapOpen = false;

        _last = now;
        return actions;
    }

    /// <summary>Call when the trackpad disconnects or the program ends, so no button stays down.</summary>
    public List<MouseAction> Reset()
    {
        var actions = new List<MouseAction>();
        UpdateButton(false, 0, actions);
        _last.Clear();
        _settle = 0;
        _tapOpen = false;
        _swiped = false;
        ResetTravel();
        return actions;
    }

    private void UpdateButton(bool pressed, int fingers, List<MouseAction> actions)
    {
        if (pressed == (_held != null)) return;
        if (pressed) _held = fingers == 2 ? MouseButton.Right : MouseButton.Left;
        actions.Add(new MouseAction.Button(_held!.Value, pressed));
        if (!pressed) { _held = null; _settle = SettleFrames; }
        _dragging = false;
        ResetTravel();
    }

    /// <summary>A short, still touch is a click: one finger left, two fingers right.</summary>
    private void UpdateTap(TouchFrame frame, Dictionary<int, Finger> now, List<MouseAction> actions)
    {
        if (now.Count == 0)
        {
            if (_tapOpen && !frame.Pressed && frame.Since(_tapStart) <= TapTime)
            {
                var button = _tapFingers == 2 ? MouseButton.Right : MouseButton.Left;
                actions.Add(new MouseAction.Button(button, true));
                actions.Add(new MouseAction.Button(button, false));
            }
            _tapOpen = false;
            return;
        }
        if (_last.Count == 0)
        {
            _tapOpen = settings.TapToClick;
            _tapStart = frame.Time;
            _tapFingers = 0;
            _tapOrigins.Clear();
        }
        if (!_tapOpen) return;
        _tapFingers = Math.Max(_tapFingers, now.Count);
        bool still = true;
        foreach (var finger in now.Values)
        {
            _tapOrigins.TryAdd(finger.Id, finger);
            double x = finger.X - _tapOrigins[finger.Id].X, y = finger.Y - _tapOrigins[finger.Id].Y;
            still &= Math.Sqrt(x * x + y * y) <= TapTravel;
        }
        _tapOpen = still && !frame.Pressed && _tapFingers <= 2 && frame.Since(_tapStart) <= TapTime;
    }

    /// <summary>Follows the finger that moves most, so one finger can press while another drags.</summary>
    private void Drag(Dictionary<int, Finger> now, List<MouseAction> actions)
    {
        if (now.Count == 0) return;
        var delta = now.Values.Select(Delta).MaxBy(d => d.X * d.X + d.Y * d.Y);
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
        _restX += delta.X * PointerGain * settings.Speed;
        _restY += delta.Y * PointerGain * settings.Speed;   // both trackpad and screen Y grow toward the user
        int x = (int)_restX, y = (int)_restY;
        if (x == 0 && y == 0) return;
        _restX -= x;
        _restY -= y;
        actions.Add(new MouseAction.Move(x, y));
    }

    /// <summary>The content follows the fingers, as on a Mac; ReverseScroll turns that around.</summary>
    private void Scroll(IEnumerable<Finger> fingers, List<MouseAction> actions)
    {
        var deltas = fingers.Select(Delta).ToList();
        double x = deltas.Average(d => d.X), y = deltas.Average(d => d.Y);
        if (_horizontal == null)
        {
            _travelX += x;
            _travelY += y;
            if (Math.Max(Math.Abs(_travelX), Math.Abs(_travelY)) < ScrollStart) return;
            _horizontal = Math.Abs(_travelX) > Math.Abs(_travelY);
            _restX = 0;
            return;
        }
        double wheel = _horizontal.Value ? -x : y;   // fingers away from the user: y falls, wheel down
        _restX += (settings.ReverseScroll ? -wheel : wheel) * ScrollGain;
        int amount = (int)_restX;
        if (Math.Abs(amount) < ScrollStep) return;
        _restX -= amount;
        actions.Add(new MouseAction.Scroll(amount, _horizontal.Value));
    }

    /// <summary>One shortcut per touch. As when scrolling, the desktops follow the fingers.</summary>
    private void Swipe(IEnumerable<Finger> fingers, List<MouseAction> actions)
    {
        var deltas = fingers.Select(Delta).ToList();
        _travelX += deltas.Average(d => d.X);
        _travelY += deltas.Average(d => d.Y);
        double x = Math.Abs(_travelX), y = Math.Abs(_travelY);
        if (Math.Max(x, y) < SwipeStart || Math.Max(x, y) < SwipeRatio * Math.Min(x, y)) return;
        _swiped = true;
        actions.Add(new MouseAction.Press(x > y
            ? _travelX < 0 ? Shortcut.NextDesktop : Shortcut.PreviousDesktop
            : _travelY < 0 ? Shortcut.TaskView : Shortcut.ShowDesktop));
    }

    private (double X, double Y) Delta(Finger finger) =>
        _last.TryGetValue(finger.Id, out var before) ? (finger.X - before.X, finger.Y - before.Y) : (0, 0);

    private void ResetTravel()
    {
        _travelX = _travelY = _restX = _restY = 0;
        _horizontal = null;
    }
}
