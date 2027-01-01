using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrackpadMouse;

/// <summary>What moving two fingers sideways does.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TwoFingerSwipe { Scroll, Pages, PagesReversed, None }

/// <summary>What moving three fingers sideways did in earlier versions.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThreeFingerSwipe { Pages, PagesReversed, Desktops, None }

/// <summary>What three or four fingers do.</summary>
public sealed class FingerGestures
{
    private volatile Shortcut _tap, _up, _down, _left, _right;
    public Shortcut Tap { get => _tap; set => _tap = Known(value); }
    public Shortcut Up { get => _up; set => _up = Known(value); }
    public Shortcut Down { get => _down; set => _down = Known(value); }
    public Shortcut Left { get => _left; set => _left = Known(value); }
    public Shortcut Right { get => _right; set => _right = Known(value); }

    // The keys for Shortcut.CustomKeys, such as "Ctrl+Shift+T"
    private volatile string? _tapKeys, _upKeys, _downKeys, _leftKeys, _rightKeys;
    public string? TapKeys { get => _tapKeys; set => _tapKeys = value; }
    public string? UpKeys { get => _upKeys; set => _upKeys = value; }
    public string? DownKeys { get => _downKeys; set => _downKeys = value; }
    public string? LeftKeys { get => _leftKeys; set => _leftKeys = value; }
    public string? RightKeys { get => _rightKeys; set => _rightKeys = value; }

    private static Shortcut Known(Shortcut value) => Enum.IsDefined(value) ? value : Shortcut.None;
}

/// <summary>User preferences. The menu changes them while the reader thread uses them.</summary>
public sealed class Settings
{
    public const double MinSpeed = 0.1, MaxSpeed = 10;
    private double _speed = 1;
    private volatile bool _reverseScroll, _tapToClick = true, _tapDrag = true, _fourFingerWindow, _scrollCoasting = true, _checkForUpdates = true;
    private volatile string? _language;
    private volatile TwoFingerSwipe _twoFingerSwipe = TwoFingerSwipe.Scroll;

    public double Speed
    {
        get => Volatile.Read(ref _speed);
        set => Volatile.Write(ref _speed, double.IsFinite(value) ? Math.Clamp(value, MinSpeed, MaxSpeed) : 1);
    }

    public bool ReverseScroll { get => _reverseScroll; set => _reverseScroll = value; }
    public bool ScrollCoasting { get => _scrollCoasting; set => _scrollCoasting = value; }
    public bool TapToClick { get => _tapToClick; set => _tapToClick = value; }
    /// <summary>Tap, then touch again and hold to keep the left button down.</summary>
    public bool TapDrag { get => _tapDrag; set => _tapDrag = value; }
    /// <summary>Four fingers move the window under the pointer; the directions in FourFingers then do nothing.</summary>
    public bool FourFingerWindow { get => _fourFingerWindow; set => _fourFingerWindow = value; }

    public bool CheckForUpdates { get => _checkForUpdates; set => _checkForUpdates = value; }
    // Kept here because the program often does not run for a whole week. Only the menu uses them.
    public DateTime LastUpdateCheck { get; set; }
    public string? NewestVersion { get; set; }

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]   // what the file lacks keeps its default
    public FingerGestures ThreeFingers { get; } = new()
    {
        Tap = Shortcut.MiddleClick, Up = Shortcut.TaskView, Down = Shortcut.ShowDesktop, Left = Shortcut.PageForward, Right = Shortcut.PageBack,
    };
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public FingerGestures FourFingers { get; } = new()
    {
        Tap = Shortcut.NotificationCenter, Up = Shortcut.TaskView, Down = Shortcut.ShowDesktop, Left = Shortcut.NextDesktop, Right = Shortcut.PreviousDesktop,
    };

    // Without a getter these are read from files of earlier versions, but not written.
    public bool ThreeFingerSwipes { set { if (!value) ThreeFingers.Up = ThreeFingers.Down = Shortcut.None; } }
    public ThreeFingerSwipe ThreeFingerSwipe
    {
        set => (ThreeFingers.Left, ThreeFingers.Right) = value switch
        {
            ThreeFingerSwipe.PagesReversed => (Shortcut.PageBack, Shortcut.PageForward),
            ThreeFingerSwipe.Desktops => (Shortcut.NextDesktop, Shortcut.PreviousDesktop),   // the desktops follow the fingers
            ThreeFingerSwipe.None => (Shortcut.None, Shortcut.None),
            _ => (Shortcut.PageForward, Shortcut.PageBack),
        };
    }

    public TwoFingerSwipe TwoFingerSwipe { get => _twoFingerSwipe; set => _twoFingerSwipe = Enum.IsDefined(value) ? value : TwoFingerSwipe.Scroll; }

    /// <summary>A language code such as "ja"; null follows Windows.</summary>
    public string? Language { get => _language; set => _language = value; }

    private static string UserFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TrackpadMouse");
    public static string DefaultPath => Path.Combine(UserFolder, "settings.json");

    /// <summary>Where languages are added: beside the program for everybody, and the last one by the user.</summary>
    public static string[] LanguageFolders => new[] { Path.Combine(AppContext.BaseDirectory, Languages.Language.Folder), Path.Combine(UserFolder, Languages.Language.Folder) };

    /// <summary>A missing or damaged file gives the defaults, so the trackpad always starts.</summary>
    public static Settings Load(string path)
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return new Settings(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, path, true);
    }
}
