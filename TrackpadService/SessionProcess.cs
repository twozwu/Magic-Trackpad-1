using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TrackpadService;

/// <summary>Starts a program on the secure desktop of a session, as SYSTEM but without its special privileges.</summary>
internal static class SessionProcess
{
    public const uint NoSession = 0xFFFFFFFF;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size; public string? Reserved; public string? Desktop; public string? Title;
        public int X, Y, Width, Height, CharsX, CharsY, Fill, Flags; public short Show, Reserved2Size;
        public IntPtr Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)] private struct ProcessInformation { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("kernel32.dll")] private static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CreateRestrictedToken(IntPtr token, uint flags, uint disableCount, IntPtr disable, uint deleteCount, IntPtr delete, uint restrictCount, IntPtr restrict, out IntPtr result);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool SetTokenInformation(IntPtr token, int kind, ref uint value, int size);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessAsUserW(IntPtr token, string program, char[] commandLine, IntPtr processSecurity, IntPtr threadSecurity, bool inherit,
        uint flags, IntPtr environment, string folder, ref StartupInfo startup, out ProcessInformation created);

    public static uint ActiveSession => WTSGetActiveConsoleSessionId();

    public static Process Start(uint session, string program, string arguments)
    {
        IntPtr own = IntPtr.Zero, token = IntPtr.Zero;
        try
        {
            // assign primary, duplicate, query, adjust default, adjust session
            Check(OpenProcessToken(GetCurrentProcess(), 0x0001 | 0x0002 | 0x0008 | 0x0080 | 0x0100, out own));
            Check(CreateRestrictedToken(own, 0x1, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out token));   // DISABLE_MAX_PRIVILEGE
            Check(SetTokenInformation(token, 12, ref session, sizeof(uint)));   // TokenSessionId
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = @"winsta0\Winlogon" };
            Check(CreateProcessAsUserW(token, program, $"\"{program}\" {arguments}\0".ToCharArray(), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero,
                Path.GetDirectoryName(program)!, ref startup, out var created));
            try { return Attach(created.ProcessId); }
            finally { CloseHandle(created.Thread); CloseHandle(created.Process); }
        }
        finally
        {
            if (token != IntPtr.Zero) CloseHandle(token);
            if (own != IntPtr.Zero) CloseHandle(own);
        }
    }

    /// <summary>Call while another handle is open, so the id cannot be reused; opens our own handle at once.</summary>
    private static Process Attach(int id)
    {
        var process = Process.GetProcessById(id);
        _ = process.SafeHandle;
        return process;
    }

    private static void Check(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }
}
