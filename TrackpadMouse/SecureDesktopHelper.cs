using System.Diagnostics;

namespace TrackpadMouse;

internal static class SecureDesktopHelper
{
    /// <summary>True when the TrackpadService project's helper runs in this session and handles the secure desktop.</summary>
    public static bool IsRunning
    {
        get
        {
            using var me = Process.GetCurrentProcess();
            var found = Process.GetProcessesByName("TrackpadService");
            try { return found.Any(p => { try { return p.SessionId == me.SessionId; } catch (InvalidOperationException) { return false; } }); }
            finally { foreach (var p in found) p.Dispose(); }
        }
    }
}
