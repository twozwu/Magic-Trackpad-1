using System.Net;
using System.Net.Http;
using System.Windows.Forms;
using Setup;
using TrackpadMouse;

/// <summary>Uses a temporary folder and a made-up server, never the network.</summary>
internal static class UpdateTests
{
    private const string Releases = "https://github.com/twozwu/Magic-Trackpad-1/releases";

    /// <summary>Answers with a redirection, or with an error when there is no target.</summary>
    private sealed class Server(Func<string?> target) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            var response = new HttpResponseMessage(target() == null ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Found);
            if (target() is { } url) response.Headers.Location = new Uri(url);
            return Task.FromResult(response);
        }
    }

    public static void Run(Action<string, bool> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), "TrackpadMouseTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Checking(check);
            Swapping(check, Path.Combine(folder, "program"));
            Exception? error = null;
            var thread = new Thread(() => { try { Menu(check, Path.Combine(folder, "settings.json")); } catch (Exception e) { error = e; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            check($"update menu: no errors {error?.Message}".TrimEnd(), error == null);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void Checking(Action<string, bool> check)
    {
        string? target = null;
        var updater = new Updater(new HttpClient(new Server(() => target)), new Version(1, 2, 0));
        Version? Check(string? url) { target = url; return updater.Check().GetAwaiter().GetResult(); }
        bool failed = false;
        try { Check(null); } catch (IOException) { failed = true; }
        check("update: an error is not taken for the latest version", failed);
        check("update: a newer release is found", Check($"{Releases}/tag/v1.2.1") == new Version(1, 2, 1) && Check($"{Releases}/tag/v1.10") == new Version(1, 10, 0));
        check("update: the same and older ones are not", Check($"{Releases}/tag/v1.2.0") == null && Check($"{Releases}/tag/v1.2") == null && Check($"{Releases}/tag/v1.1.9") == null);
        check("update: no release and other tags are harmless", Check(Releases) == null && Check($"{Releases}/tag/v2-beta") == null && Check($"{Releases}/tag/test") == null);
        check("update: this version has three numbers", new Updater().Current is { Build: >= 0, Revision: -1 } v && v > new Version(0, 1, 0));
        var now = new DateTime(2027, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        check("update: once a week", UpdateMenu.IsDue(default, now) && !UpdateMenu.IsDue(now.AddDays(-6), now) && UpdateMenu.IsDue(now.AddDays(-7), now) && UpdateMenu.IsDue(now.AddDays(1), now));
    }

    private static void Swapping(Action<string, bool> check, string target)
    {
        string file = Path.Combine(target, "version.txt");
        void Fill(FolderSwap swap, string text) => File.WriteAllText(Path.Combine(swap.Fresh, "version.txt"), text);
        bool Alone() => Directory.GetDirectories(Path.GetDirectoryName(target)!, "program*").Length == 1;

        var swap = new FolderSwap(target);
        Fill(swap, "1");
        swap.Swap();
        swap.Finish();
        check("swap: first installation", !swap.Replaces && File.ReadAllText(file) == "1" && Alone());

        swap = new FolderSwap(target);
        Fill(swap, "2");
        bool untouched = File.ReadAllText(file) == "1";
        swap.Undo();
        check("swap: undone before it began", untouched && File.ReadAllText(file) == "1" && Alone());

        swap = new FolderSwap(target);
        Fill(swap, "2");
        swap.Swap();
        bool replaced = swap.Replaces && File.ReadAllText(file) == "2";
        swap.Undo();
        check("swap: undone afterwards", replaced && File.ReadAllText(file) == "1" && Alone());

        swap = new FolderSwap(target);
        Fill(swap, "2");
        swap.Swap();
        swap.Finish();
        check("swap: finished", File.ReadAllText(file) == "2" && Alone());

        Directory.Move(target, target + "-Old");
        Directory.CreateDirectory(target + "-New");
        swap = new FolderSwap(target);
        check("swap: continues after a power failure", swap.Replaces && File.ReadAllText(file) == "2" && Directory.GetFiles(swap.Fresh).Length == 0);
        swap.Undo();
    }

    private static void Menu(Action<string, bool> check, string path)
    {
        Languages.Language.Use("zh-TW");
        string target = Releases;
        TrayApp Start(Settings settings, string version) => new(settings, path, new AutoStart(@"C:\none.exe", @"Software\TrackpadMouseTest-none"), new Updater(new HttpClient(new Server(() => target)), Version.Parse(version)));
        ToolStripMenuItem Item(TrayApp tray, string text) => tray.Menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "更新").DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == text);

        using var tray = Start(new Settings(), "1.0.0");
        void CheckNow()
        {
            Item(tray, "立即檢查").PerformClick();
            for (int i = 0; i < 200 && !Item(tray, "立即檢查").Enabled; i++) { Application.DoEvents(); Thread.Sleep(10); }
        }
        CheckNow();
        check("update menu: nothing to download at first", Item(tray, "版本 1.0.0") is { Enabled: false } && !tray.Menu.Items[0].Available && Settings.Load(path).LastUpdateCheck > DateTime.UtcNow.AddMinutes(-5));
        target = $"{Releases}/tag/v1.1.0";
        CheckNow();
        check("update menu: a new version appears at the top", tray.Menu.Items[0] is { Available: true, Enabled: true, Text: "下載 1.1.0 版…" });
        using (var again = Start(Settings.Load(path), "1.0.0"))
        using (var updated = Start(Settings.Load(path), "1.1.0"))
            check("update menu: it is still there after a restart, until it is installed", again.Menu.Items[0].Available && !updated.Menu.Items[0].Available);
        bool on = Item(tray, "每週自動檢查").Checked;
        Item(tray, "每週自動檢查").PerformClick();
        check("update menu: checking by itself can be turned off and is saved", on && !Item(tray, "每週自動檢查").Checked && !Settings.Load(path).CheckForUpdates);
    }
}
