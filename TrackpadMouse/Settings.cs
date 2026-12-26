using System.Text.Json;

namespace TrackpadMouse;

/// <summary>User preferences. The menu changes them while the reader thread uses them.</summary>
public sealed class Settings
{
    public const double MinSpeed = 0.1, MaxSpeed = 10;
    private double _speed = 1;
    private volatile bool _reverseScroll, _tapToClick = true, _threeFingerSwipes = true;

    public double Speed
    {
        get => Volatile.Read(ref _speed);
        set => Volatile.Write(ref _speed, double.IsFinite(value) ? Math.Clamp(value, MinSpeed, MaxSpeed) : 1);
    }

    public bool ReverseScroll { get => _reverseScroll; set => _reverseScroll = value; }
    public bool TapToClick { get => _tapToClick; set => _tapToClick = value; }
    public bool ThreeFingerSwipes { get => _threeFingerSwipes; set => _threeFingerSwipes = value; }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TrackpadMouse", "settings.json");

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
