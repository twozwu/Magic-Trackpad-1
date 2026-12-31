using System.Runtime.InteropServices;
using System.Text.Json;

namespace Languages;

/// <summary>
/// The texts of the programs in several languages. Those in this folder are built in; a file such as "it.json" adds one or changes a built-in one.
/// Texts that a file lacks are shown in English.
/// </summary>
public static class Language
{
    public const string Folder = "Languages", SampleFile = "en.json.sample";
    private const string Prefix = "language/";

    /// <summary>Code is the file name, such as "ja" or "pt-BR". Texts holds only what is translated.</summary>
    public sealed record Choice(string Code, string Name, IReadOnlyDictionary<string, string> Texts);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserPreferredUILanguages(uint flags, out uint count, [Out] char[] buffer, ref uint length);

    private static readonly Dictionary<string, Choice> BuiltIn = ReadBuiltIn();
    private static readonly Choice English = BuiltIn["en"];
    private static volatile Choice _current = Pick(BuiltIn.Values, null, SystemLanguage);

    public static string CurrentCode => _current.Code;

    /// <summary>Asked from Windows, because .NET does not know it in programs with InvariantGlobalization.</summary>
    public static string SystemLanguage
    {
        get
        {
            var buffer = new char[1024];
            uint length = (uint)buffer.Length;
            // 8 = names such as "zh-TW", most wanted first, each ended by a zero
            return GetUserPreferredUILanguages(8, out _, buffer, ref length) ? new string(buffer).Split('\0')[0] : "en";
        }
    }

    /// <summary>The text in the current language. An unknown key is returned unchanged, so a mistake never stops a program.</summary>
    public static string Tr(string key, params object?[] values)
    {
        if (_current.Texts.TryGetValue(key, out var text) && Fill(text, values) is string translated) return translated;
        return English.Texts.TryGetValue(key, out text) ? Fill(text, values) ?? text : key;
    }

    /// <summary>Uses the wanted language, or that of Windows when it is null or no longer there, or else English.</summary>
    public static void Use(string? wanted, params string[] folders) => _current = Pick(Available(out _, folders), wanted, SystemLanguage);

    /// <summary>The built-in languages and those in the folders, later folders winning. Unusable files are described in problems.</summary>
    public static List<Choice> Available(out List<string> problems, params string[] folders)
    {
        problems = new();
        var found = new Dictionary<string, Choice>(BuiltIn, StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            string[] files;
            try { files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : Array.Empty<string>(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problems.Add(e.Message); continue; }
            foreach (var file in files)
            {
                string code = Path.GetFileNameWithoutExtension(file);
                try { found[code] = Parse(code, File.ReadAllText(file), found.GetValueOrDefault(code)); }
                catch (JsonException e) { problems.Add(Tr("language.damaged", Path.GetFileName(file), e.LineNumber + 1)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problems.Add($"{Path.GetFileName(file)}: {e.Message}"); }
            }
        }
        return found.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static Choice Pick(IReadOnlyCollection<Choice> choices, string? wanted, string system)
    {
        Choice? Named(string code) => choices.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (wanted != null && Named(wanted) is { } chosen) return chosen;

        // "de-AT" also accepts "de", and then any other German.
        for (string code = system; code != ""; code = code[..Math.Max(0, code.LastIndexOf('-'))])
            if (Named(code) is { } match) return match;
        return choices.Where(c => Main(c.Code) == Main(system))
            .OrderByDescending(c => IsTraditional(c.Code) == IsTraditional(system)).ThenBy(c => c.Code, StringComparer.Ordinal).FirstOrDefault() ?? Named("en") ?? English;

        static string Main(string code) => code.Split('-')[0].ToLowerInvariant();
        static bool IsTraditional(string code) => code.ToUpperInvariant().Split('-').Any(part => part is "HANT" or "TW" or "HK" or "MO");   // only matters for Chinese
    }

    /// <summary>Creates the folder with an up-to-date list of the English texts, to be copied and translated.</summary>
    public static void WriteSample(string folder)
    {
        Directory.CreateDirectory(folder);
        using var from = Open("en.json");
        using var to = File.Create(Path.Combine(folder, SampleFile));
        from.CopyTo(to);
    }

    private static Choice Parse(string code, string json, Choice? replaced = null)
    {
        var options = new JsonSerializerOptions { AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip };
        var texts = new Dictionary<string, string>(replaced?.Texts ?? new Dictionary<string, string>());
        foreach (var (key, text) in JsonSerializer.Deserialize<Dictionary<string, string?>>(json, options) ?? new())
            if (!string.IsNullOrWhiteSpace(text)) texts[key] = text;
        return new Choice(code, texts.GetValueOrDefault("language.name", code), texts);
    }

    /// <summary>Null when a translator's placeholders are wrong.</summary>
    private static string? Fill(string text, object?[] values)
    {
        if (values.Length == 0) return text;
        try { return string.Format(text, values); } catch (FormatException) { return null; }
    }

    private static Dictionary<string, Choice> ReadBuiltIn()
    {
        var found = new Dictionary<string, Choice>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in typeof(Language).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            string file = name[Prefix.Length..], code = Path.GetFileNameWithoutExtension(file);
            using var reader = new StreamReader(Open(file));
            found[code] = Parse(code, reader.ReadToEnd());
        }
        return found;
    }

    private static Stream Open(string file) => typeof(Language).Assembly.GetManifestResourceStream(Prefix + file)!;
}

/// <summary>A text that is translated when it is shown, so it follows a change of language.</summary>
public sealed record Notice(string Key, object? Value = null)
{
    public override string ToString() => Value == null ? Language.Tr(Key) : Language.Tr(Key, Value);
}
