using TrackpadMouse;

namespace TrackpadService;

/// <summary>Passes on only what the secure desktop needs, and gives up in favour of the plain mouse if Windows refuses it.</summary>
internal sealed class SecurePointer(Func<bool> secureShown, Func<List<MouseAction>, bool> output, Action<string> log)
{
    private const int MaxFailures = 3;
    private bool _shown;
    private int _sent, _refused, _refusedInRow;

    /// <summary>Moving, clicking and scrolling with the default speed. The user's own settings file is not read.</summary>
    public static Settings Settings => new()
    {
        FourFingerWindow = false, ScrollCoasting = false,
        TwoFingerSwipe = TwoFingerSwipe.None,
        ThreeFingers = { Tap = Shortcut.None, Up = Shortcut.None, Down = Shortcut.None, Left = Shortcut.None, Right = Shortcut.None },
        FourFingers = { Tap = Shortcut.None, Up = Shortcut.None, Down = Shortcut.None, Left = Shortcut.None, Right = Shortcut.None },
    };

    /// <summary>Windows refuses our input; until the secure desktop closes the trackpad is a plain mouse.</summary>
    public bool Failed => _refusedInRow >= MaxFailures;

    public bool CanMove()
    {
        bool shown = secureShown();
        if (shown != _shown)
        {
            log(shown ? Tr("helper.shown") : Tr("helper.hidden", _sent, _refused));
            _shown = shown;
            _sent = _refused = _refusedInRow = 0;
        }
        return shown && !Failed;
    }

    public void Send(List<MouseAction> actions)
    {
        if (!_shown) return;
        var allowed = actions.Where(a => a is MouseAction.Move or MouseAction.Scroll or MouseAction.Button { Which: MouseButton.Left or MouseButton.Right }).ToList();
        if (allowed.Count == 0) return;
        if (output(allowed)) { _sent++; _refusedInRow = 0; return; }
        _refused++;
        if (++_refusedInRow == MaxFailures) log(Tr("helper.refused"));
    }
}
