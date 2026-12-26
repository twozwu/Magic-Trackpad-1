namespace TrackpadService;

/// <summary>A short log beside the program, where only administrators can write.</summary>
internal sealed class Log(string name)
{
    private readonly string _path = Path.Combine(AppContext.BaseDirectory, name);

    public void Write(string text)
    {
        try
        {
            if (new FileInfo(_path) is { Exists: true, Length: > 200_000 }) File.Delete(_path);
            File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the log must never stop the trackpad
    }
}
