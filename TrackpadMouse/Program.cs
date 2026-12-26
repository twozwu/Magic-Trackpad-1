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
        using var single = new Mutex(true, "TrackpadMouse", out bool first);
        if (!first)
        {
            MessageBox.Show("TrackpadMouse 已經在執行，請看右下角的系統匣。", "TrackpadMouse", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        var settings = Settings.Load(Settings.DefaultPath);
        using var tray = new TrayApp(settings, Settings.DefaultPath, new AutoStart(Environment.ProcessPath!));
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        // Post, never Send: the menu thread waits for the reader when the program ends.
        var reader = new TrackpadReader(settings, actions => MouseOutput.Send(actions), (message, connected) => ui.Post(_ => tray.SetStatus(message, connected), null),
            percent => ui.Post(_ => tray.SetBattery(percent), null),
            () => InputDesktop.IsOurs, () => !SecureDesktopHelper.IsRunning);
        using var stop = new CancellationTokenSource();
        var reading = Task.Run(() => reader.Run(stop.Token));
        tray.Show();
        Application.Run(tray);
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
        switch (option)
        {
            case "--check":
                var trackpad = TrackpadReader.Find(out string problem);
                Console.WriteLine(trackpad != null ? "觸控板已就緒。" : problem);
                if (trackpad == null) return 1;
                int? battery = TrackpadReader.ReadBattery(trackpad);
                Console.WriteLine(battery != null ? $"剩餘電量：{battery}%" : "剩餘電量：無法讀取，請重新執行 DescriptorPatch apply 11，再重新開機。");
                return 0;
            case "--dry-run":
                using (var stop = new CancellationTokenSource())
                {
                    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
                    Console.WriteLine("只顯示動作，不控制滑鼠。按 Ctrl+C 結束。");
                    var reader = new TrackpadReader(Settings.Load(Settings.DefaultPath),
                        actions => actions.ForEach(a => Console.WriteLine(a)), (message, _) => Console.WriteLine(message),
                        percent => { if (percent != null) Console.WriteLine($"剩餘電量：{percent}%"); },
                        () => true, () => false);
                    reader.Run(stop.Token).Wait();
                }
                return 0;
            default:
                Console.WriteLine("用法：TrackpadMouse [--check | --dry-run]\n  不加參數   在系統匣執行，速度和捲動方向從選單調整\n  --check    只檢查裝置，不切換模式\n  --dry-run  只顯示動作，不控制滑鼠");
                return 2;
        }
    }
}
