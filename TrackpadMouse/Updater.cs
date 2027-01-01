using System.Diagnostics;
using System.Net.Http;

namespace TrackpadMouse;

/// <summary>Looks for a newer release on GitHub. It only reads the version number; the user downloads and installs it.</summary>
public sealed class Updater(HttpClient client, Version current)
{
    private const string Latest = "https://github.com/twozwu/Magic-Trackpad-1/releases/latest";

    public Updater() : this(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) }, Short(typeof(Updater).Assembly.GetName().Version!)) { }

    public Version Current => current;

    /// <summary>
    /// The newest release if it is newer than this program, otherwise null. GitHub answers with a redirection to
    /// ".../releases/tag/v1.2.3", or to the list when there are only pre-releases.
    /// </summary>
    public async Task<Version?> Check()
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, Latest);
        request.Headers.UserAgent.ParseAdd("ReTrack");
        try
        {
            using var response = await client.SendAsync(request);
            if (response.Headers.Location is not { } target) throw new IOException($"HTTP {(int)response.StatusCode}");
            return Newer(target.OriginalString.Split("/releases/tag/v") is [_, var version] ? version : null);
        }
        catch (TaskCanceledException) { throw new IOException(Tr("update.timeout")); }
    }

    /// <summary>The version in the text, if it is one and newer than this program.</summary>
    public Version? Newer(string? text) => Version.TryParse(text, out var version) && Short(version) > current ? Short(version) : null;

    /// <summary>Through Explorer, so the browser does not get this program's special rights.</summary>
    public static void OpenPage() =>
        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), Latest)?.Dispose();

    /// <summary>Always three numbers, because 0.2 and 0.2.0 would not be equal.</summary>
    private static Version Short(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));
}
