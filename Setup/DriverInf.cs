using System.Text.RegularExpressions;

namespace Setup;

/// <summary>What an installed driver's INF says about the devices it is for. No Windows calls, so it can be tested.</summary>
internal sealed record DriverInf(string Provider, string Version, bool IsOurFilter, bool IsOurBase, bool NamesTrackpad, int OtherDevices, int Revision)
{
    private const string FilterId = "{5b0c6f0e-3a6d-4c86-9d0b-6a1f7e2c9b14}";   // ExtensionId in TrackpadPad.inf
    private const string BaseId = "{c1f0a7d2-54be-4b0e-8f37-2d9c60e1b835}";     // PackageId in TrackpadBase.inf
    private static readonly Regex Trackpad = new(@"VID[&_](000[12])?(05AC|004C)[&_]PID[&_]030E(?![0-9A-F])", RegexOptions.IgnoreCase);

    public bool IsOurs => IsOurFilter || IsOurBase;

    public static DriverInf Parse(string text)
    {
        var lines = new List<(string Section, string Name, string Value)>();
        string section = "";
        foreach (var raw in text.Split('\n'))
        {
            string line = WithoutComment(raw).Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].Trim(); continue; }
            int split = line.IndexOf('=');
            if (split > 0) lines.Add((section, line[..split].Trim(), line[(split + 1)..].Trim()));
        }

        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, name, value) in In("Strings")) strings.TryAdd(name, value.Trim('"'));
        string Resolve(string value) => Regex.Replace(value, "%([^%]+)%", m => strings.GetValueOrDefault(m.Groups[1].Value.Trim(), m.Value));
        string Version(string name) => Resolve(In("Version").FirstOrDefault(l => Same(l.Name, name)).Value ?? "").Trim('"');

        // [Manufacturer] names the sections with devices: "maker = Models,NTamd64" means [Models] and [Models.NTamd64].
        var models = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, _, value) in In("Manufacturer"))
        {
            var parts = Resolve(value).Split(',', StringSplitOptions.TrimEntries);
            models.Add(parts[0]);
            foreach (var target in parts[1..]) models.Add($"{parts[0]}.{target}");
        }
        // "description = install section, hardware id, compatible ids..."
        var ids = lines.Where(l => models.Contains(l.Section))
            .SelectMany(l => Resolve(l.Value).Split(',', StringSplitOptions.TrimEntries).Skip(1))
            .Select(id => id.Trim('"')).Where(id => id != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        return new DriverInf(Version("Provider"), Version("DriverVer"), Same(Version("ExtensionId"), FilterId),
            strings.TryGetValue("PackageId", out var package) && Same(package, BaseId), ids.Any(id => Trackpad.IsMatch(id)), ids.Count(id => !Trackpad.IsMatch(id)),
            int.TryParse(strings.GetValueOrDefault("DriverRevision"), out int revision) ? revision : 1);   // 1 = from before there were numbers

        IEnumerable<(string Section, string Name, string Value)> In(string wanted) => lines.Where(l => Same(l.Section, wanted));
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A semicolon inside quotes does not start a comment.</summary>
    private static string WithoutComment(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ';' && !quoted) return line[..i];
        }
        return line;
    }
}
