using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrackpadMouse;

/// <summary>What moving two fingers sideways does.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TwoFingerSwipe { Scroll, Pages, PagesReversed, None }

/// <summary>What moving three fingers sideways does.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThreeFingerSwipe { Pages, PagesReversed, Desktops, None }

/// <summary>User preferences. The menu changes them while the reader thread uses them.</summary>
public sealed class Settings
{
    public const double MinSpeed = 0.1, MaxSpeed = 10;
    private double _speed = 1;
    private volatile bool _reverseScroll, _tapToClick = true, _threeFingerSwipes = true, _tapDrag = true, _fourFingerWindow = true, _scrollCoasting = true;
    private volatile string? _language;
    private volatile TwoFingerSwipe _twoFingerSwipe = TwoFingerSwipe.Scroll;
    private volatile ThreeFingerSwipe _threeFingerSwipe = ThreeFingerSwipe.Pages;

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
    public bool FourFingerWindow { get => _fourFingerWindow; set => _fourFingerWindow = value; }
    /// <summary>Three fingers up and down: task view and show desktop.</summary>
    public bool ThreeFingerSwipes { get => _threeFingerSwipes; set => _threeFingerSwipes = value; }
    public TwoFingerSwipe TwoFingerSwipe { get => _twoFingerSwipe; set => _twoFingerSwipe = Enum.IsDefined(value) ? value : TwoFingerSwipe.Scroll; }
    public ThreeFingerSwipe ThreeFingerSwipe { get => _threeFingerSwipe; set => _threeFingerSwipe = Enum.IsDefined(value) ? value : ThreeFingerSwipe.Pages; }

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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new Settings(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, path, true);
    }
}
