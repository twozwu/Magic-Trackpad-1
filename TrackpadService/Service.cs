using System.ComponentModel;
using System.Diagnostics;
using System.ServiceProcess;

namespace TrackpadService;

/// <summary>Keeps one helper running in the session that is shown on the screen.</summary>
internal sealed class Service : ServiceBase
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Log _log = new("service.log");
    private Task _watching = Task.CompletedTask;

    public Service() => ServiceName = "TrackpadMouseSecureDesktop";

    protected override void OnStart(string[] args)
    {
        _log.Write("服務啟動");
        _watching = Task.Run(Watch);
    }

    protected override void OnStop()
    {
        _stop.Cancel();
        _watching.Wait(5000);
        _log.Write("服務停止");
    }

    private async Task Watch()
    {
        Process? helper = null;
        uint helperSession = 0;
        try
        {
            while (true)
            {
                int wait = 1000;
                uint session = SessionProcess.ActiveSession;
                if (helper != null && (helper.HasExited || session != helperSession))
                {
                    _log.Write(helper.HasExited ? $"助手結束，代碼 {helper.ExitCode}" : "切換使用者");
                    if (helper.HasExited) wait = 5000;   // do not restart a failing helper in a tight loop
                    End(ref helper);
                }
                else if (helper == null && session != SessionProcess.NoSession)
                {
                    try
                    {
                        helper = SessionProcess.Start(session, Environment.ProcessPath!, $"--helper {Environment.ProcessId}");
                        helperSession = session;
                        _log.Write($"助手已啟動，工作階段 {session}");
                    }
                    catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException)
                    {
                        _log.Write($"助手無法啟動：{e.Message}");
                        wait = 5000;
                    }
                }
                await Task.Delay(wait, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        finally { End(ref helper); }
    }

    private static void End(ref Process? helper)
    {
        if (helper == null) return;
        try { helper.Kill(); helper.WaitForExit(2000); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        helper.Dispose();
        helper = null;
    }
}
