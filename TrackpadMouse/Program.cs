using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace TrackpadMouse;

internal static class Program
{
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int process);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0) return RunInConsole(args[0]);

        ApplicationConfiguration.Initialize();
        var settings = Settings.Load(Settings.DefaultPath);
        Use(settings.Language, Settings.LanguageFolders);
        using var single = new Mutex(true, "TrackpadMouse", out bool first);
        if (!first)
        {
            MessageBox.Show(Tr("app.alreadyRunning"), TrayApp.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        using var tray = new TrayApp(settings, Settings.DefaultPath, new AutoStart(Environment.ProcessPath!), new Updater(), Settings.LanguageFolders);
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        // Post, never Send: the menu thread waits for the reader when the program ends.
        var reader = new TrackpadReader(settings, actions => MouseOutput.Send(actions), (message, connected) => ui.Post(_ => tray.SetStatus(message, connected), null),
            percent => ui.Post(_ => tray.SetBattery(percent), null),
            () => InputDesktop.IsOurs, () => !SecureDesktopHelper.IsRunning);
        using var stop = new CancellationTokenSource();
        var reading = Task.Run(() => reader.Run(stop.Token));
        // Setup sets this before it replaces the files. Ending this way lets the reader release a held button.
        using var close = new EventWaitHandle(false, EventResetMode.AutoReset, "TrackpadMouseClose");
        var closing = ThreadPool.RegisterWaitForSingleObject(close, (_, _) => ui.Post(_ => tray.ExitThread(), null), null, Timeout.Infinite, true);
        tray.Show();
        Application.Run(tray);
        closing.Unregister(null);
        stop.Cancel();
        reading.Wait(2000);   // lets the reader release a held button
        return 0;
    }

    private static int RunInConsole(string option)
    {
        if (!Console.IsOutputRedirected) AttachConsole(-1);
        try { Console.OutputEncoding = Encoding.UTF8; } catch (IOException) { }
        // Without a console of its own, a redirected program would otherwise print question marks.
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        var settings = Settings.Load(Settings.DefaultPath);
        Use(settings.Language, Settings.LanguageFolders);
        switch (option)
        {
            case "--check":
                var trackpad = TrackpadReader.Find(out var problem);
                Console.WriteLine(trackpad != null ? Tr("status.ready") : problem);
                if (trackpad == null) return 1;
                int? battery = TrackpadReader.ReadBattery(trackpad);
                Console.WriteLine(battery != null ? Tr("battery.percent", battery) : Tr("battery.fix"));
                return 0;
            case "--dry-run":
                using (var stop = new CancellationTokenSource())
                {
                    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
                    Console.WriteLine(Tr("app.dryRun"));
                    var reader = new TrackpadReader(settings,
                        actions => actions.ForEach(a => Console.WriteLine(a)), (message, _) => Console.WriteLine(message),
                        percent => { if (percent != null) Console.WriteLine(Tr("battery.percent", percent)); },
                        () => true, () => false);
                    reader.Run(stop.Token).Wait();
                }
                return 0;
            default:
                Console.WriteLine(Tr("app.usage"));
                return 2;
        }
    }
}
