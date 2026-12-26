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
        ThreeFingerSwipes = false, FourFingerWindow = false, ScrollCoasting = false,
        TwoFingerSwipe = TwoFingerSwipe.None, ThreeFingerSwipe = ThreeFingerSwipe.None,
    };

    /// <summary>Windows refuses our input; until the secure desktop closes the trackpad is a plain mouse.</summary>
    public bool Failed => _refusedInRow >= MaxFailures;

    public bool CanMove()
    {
        bool shown = secureShown();
        if (shown != _shown)
        {
            log(shown ? "安全桌面出現" : $"安全桌面結束，送出 {_sent} 次，被拒絕 {_refused} 次");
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
        if (++_refusedInRow == MaxFailures) log("Windows 拒絕輸入，改用一般滑鼠模式");
    }
}
