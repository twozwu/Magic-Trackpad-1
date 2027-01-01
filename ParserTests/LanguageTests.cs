using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Languages;
using TrackpadMouse;
using Shortcut = TrackpadMouse.Shortcut;

/// <summary>Uses a temporary folder, never the user's real language files.</summary>
internal static class LanguageTests
{
    public static void Run(Action<string, bool> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), "TrackpadMouseTest-" + Guid.NewGuid().ToString("N"));
        try { Files(check, folder); }
        finally
        {
            Use("zh-TW");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    private static void Files(Action<string, bool> check, string folder)
    {
        void Write(string name, string text) => File.WriteAllText(Path.Combine(folder, name), text);
        string Holes(string text) => string.Join(' ', Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Distinct().Order());

        var builtIn = Available(out _);
        var english = builtIn.Single(c => c.Code == "en").Texts;
        check("language: all planned ones are built in", new[] { "de", "en", "es", "fr", "ja", "ko", "zh-CN", "zh-TW" }.All(code => builtIn.Any(c => c.Code == code)));
        foreach (var language in builtIn)
        {
            string wrong = string.Join(' ', english.Keys.Union(language.Texts.Keys).Where(key => !english.ContainsKey(key) || !language.Texts.ContainsKey(key) || Holes(english[key]) != Holes(language.Texts[key])));
            check($"language: {language.Code} has all texts and placeholders {wrong}".TrimEnd(), wrong == "");
        }
        var used = UsedKeys();
        string missing = string.Join(' ', used.Where(k => !english.ContainsKey(k)));
        check($"language: every text in the programs exists {missing}".TrimEnd(), used.Count > 50 && missing == "");

        check("language: every gesture action has a name", Enum.GetNames<Shortcut>().All(name => english.ContainsKey($"action.{name}")));

        string Picks(string system, params string[] codes) => Pick(codes.Select(c => new Choice(c, c, english)).ToList(), null, system).Code;
        check("language: that of Windows, or English", Picks("zh-TW", "en", "zh-TW") == "zh-TW" && Picks("fr-FR", "en", "zh-TW") == "en" && Picks("", "en", "zh-TW") == "en");
        check("language: regions", Picks("de-AT", "de", "en") == "de" && Picks("pt-PT", "en", "pt-BR") == "pt-BR" && Picks("DE-de", "de-CH", "de-DE", "en") == "de-DE");
        check("language: the right Chinese", Picks("zh-HK", "en", "zh-CN", "zh-TW") == "zh-TW" && Picks("zh-SG", "en", "zh-TW", "zh-CN") == "zh-CN");
        check("language: Windows names one", Regex.IsMatch(SystemLanguage, "^[A-Za-z]{2,3}(-|$)"));

        Use("nothing-like-this", folder);
        check("language: a missing folder and an unknown choice are harmless", CurrentCode == Pick(builtIn, null, SystemLanguage).Code);

        WriteSample(folder);
        check("language: the sample is complete and not a language itself", Available(out var none, folder).Count == builtIn.Count && none.Count == 0
            && File.ReadAllText(Path.Combine(folder, SampleFile)).Contains("\"menu.exit\""));

        Write("eo.json", """{ /* a comment */ "language.name": "Esperanto", "menu.exit": "Fino", "menu.speed": "", "menu.coasting": null, "battery.percent": "Baterio {0", "status.wrongLength": "{0} {7}", }""");
        Write("en.json", """{ "menu.exit": "Quit" }""");
        Write("bad.json", "{\n\"a\": \"b\",\nx");
        Write("list.json", "[1]");
        var choices = Available(out var problems, folder);
        check("language: files are listed by name, damaged ones as problems", new[] { "English", "Esperanto", "繁體中文" }.All(name => choices.Count(c => c.Name == name) == 1)
            && problems.Count == 2 && problems.Any(p => p.Contains("bad.json") && p.Contains('3')));
        Use("EO", folder);
        check("language: added file is used", CurrentCode == "eo" && Tr("menu.exit") == "Fino");
        check("language: missing and empty texts are English", Tr("menu.speed") == english["menu.speed"] && Tr("menu.coasting") == english["menu.coasting"] && Tr("menu.tapDrag") == english["menu.tapDrag"]);
        check("language: wrong placeholders give English", Tr("battery.percent", 5) == "Battery: 5%" && Tr("status.wrongLength", 5).Contains("length is 5"));
        check("language: unknown key is shown as it is", Tr("1.5×") == "1.5×");
        Use("en", folder);
        check("language: a file changes single texts of a built-in language", Tr("menu.exit") == "Quit" && Tr("menu.speed") == english["menu.speed"]);

        Exception? error = null;
        var thread = new Thread(() => { try { Menu(check, folder); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        check($"language: no errors in the menu {error?.Message}".TrimEnd(), error == null);
    }

    private static void Menu(Action<string, bool> check, string folder)
    {
        string path = Path.Combine(folder, "sub", "settings.json");
        var settings = new Settings { Language = "zh-TW" };
        Use(settings.Language, folder);
        using var tray = new TrayApp(settings, path, new AutoStart(@"C:\none.exe", @"Software\TrackpadMouseTest-none"), null, folder);
        tray.SetStatus(new Notice("status.connected"), true);
        bool Has(string text) => tray.Menu.Items.Cast<ToolStripItem>().Any(i => i.Text == text);
        ToolStripMenuItem Languages() => tray.Menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text!.Contains("Language"));
        ToolStripMenuItem Item(string text) => Languages().DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == text);

        check("language menu: starts with the saved one, damaged files cannot be chosen", Has("結束") && Item("繁體中文").Checked && !Item("English").Checked
            && Languages().DropDownItems.Cast<ToolStripItem>().Count(i => i.Text!.Contains(".json") && !i.Enabled) == 2);
        Item("English").PerformClick();
        check("language menu: all texts change at once and the choice is saved", Has("Quit") && Has("Pointer speed") && Has("Trackpad connected") && Has("Battery: cannot be read") && !Has("結束")
            && Settings.Load(path).Language == "en");
        Item("Esperanto").PerformClick();
        check("language menu: added language", Has("Fino") && Settings.Load(path).Language == "eo");
        Languages().DropDownItems[0].PerformClick();
        check("language menu: back to that of Windows", settings.Language == null && Settings.Load(path).Language == null);
    }

    /// <summary>Keys written in the source files, so that a typing mistake is found here and not by a user.</summary>
    private static HashSet<string> UsedKeys([CallerFilePath] string here = "")
    {
        string root = Path.GetDirectoryName(Path.GetDirectoryName(here))!;
        return new[] { "DescriptorPatch", "Setup", "TrackpadMouse", "TrackpadService" }
            .SelectMany(project => Directory.GetFiles(Path.Combine(root, project), "*.cs"))
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), "\"((?:language|menu|gesture|keys|battery|status|app|service|helper|setup|update|remove|check|stack|drivers|descriptor|sdp)\\.[A-Za-z0-9]+)\"").Select(m => m.Groups[1].Value)).Where(key => !key.EndsWith(".log"))
            .ToHashSet();
    }
}
