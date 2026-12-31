using System.Diagnostics;
using TrackpadMouse;

namespace TrackpadService;

/// <summary>Moves the pointer while the secure desktop is shown, and does nothing at other times.</summary>
internal static class Helper
{
    public static int Run(int serviceId)
    {
        var log = new Log("helper.log");
        log.Write(Tr("helper.started"));
        using var stop = new CancellationTokenSource();
        try
        {
            using var service = Process.GetProcessById(serviceId);
            _ = service.WaitForExitAsync().ContinueWith(_ => stop.Cancel());
            var pointer = new SecurePointer(() => InputDesktop.IsSecure, MouseOutput.Send, log.Write);
            // Leaving: the tray program takes over. Without it the trackpad must be a plain mouse, or it would be dead.
            new TrackpadReader(SecurePointer.Settings, pointer.Send, (message, _) => log.Write(message.ToString()), null,
                pointer.CanMove, () => pointer.Failed || !TrayProgramRunning()).Run(stop.Token).Wait();
            return 0;
        }
        catch (Exception e) { log.Write(Tr("helper.error", e.Message)); return 1; }
    }

    private static bool TrayProgramRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting("TrackpadMouse", out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }   // it exists
    }
}
