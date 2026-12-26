using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using TrackpadProbe;

namespace Setup;

/// <summary>Reads and changes the state of this computer.</summary>
internal static class Machine
{
    private const string StateKey = @"SOFTWARE\TrackpadMouse";   // only administrators can write here
    private const string DeviceKey = @"BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&000205ac_PID&030e";
    private const string DriverId = "{5b0c6f0e-3a6d-4c86-9d0b-6a1f7e2c9b14}";   // ExtensionId in TrackpadPad.inf

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Id; public uint Number; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, [Out] byte[] buffer, ref uint size, uint flags);

    public static bool IsAdministrator => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    public static bool IsSupportedWindows => Environment.OSVersion.Version.Build >= 22000 && RuntimeInformation.OSArchitecture == Architecture.X64;
    public static bool SecureBoot => Read(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") is 1;
    public static bool TestMode => (Read(@"SYSTEM\CurrentControlSet\Control", "SystemStartOptions") as string ?? "").Contains("TESTSIGNING", StringComparison.OrdinalIgnoreCase);

    public static string ProgramFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TrackpadMouse");

    /// <summary>Published names (oemXX.inf) of our driver. Found by content, because pnputil's text is translated.</summary>
    public static List<string> DriverPackages() =>
        Directory.GetFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF"), "oem*.inf")
            .Where(f => { try { return File.ReadAllText(f).Contains(DriverId, StringComparison.OrdinalIgnoreCase); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } })
            .Select(f => Path.GetFileName(f)!).ToList();

    /// <summary>Driver names from top to bottom, such as HidBth, TrackpadPad, BthEnum. Empty when not connected.</summary>
    public static string[] DriverStack()
    {
        using var devices = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + DeviceKey);
        foreach (var instance in devices?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            if (Native.CM_Locate_DevNodeW(out uint node, $@"{DeviceKey}\{instance}", 0) != 0) continue;
            var key = new PropertyKey { Id = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), Number = 14 };   // DEVPKEY_Device_Stack
            var buffer = new byte[2048];
            uint size = (uint)buffer.Length;
            if (CM_Get_DevNode_PropertyW(node, ref key, out _, buffer, ref size, 0) != 0) continue;
            return Encoding.Unicode.GetString(buffer, 0, (int)size).Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(n => n[(n.LastIndexOf('\\') + 1)..]).ToArray();
        }
        return Array.Empty<string>();
    }

    public static bool IsStackRight(string[] stack) => stack.SequenceEqual(new[] { "HidBth", "TrackpadPad", "BthEnum" }, StringComparer.OrdinalIgnoreCase);

    public static bool TouchReady => HidDevices.List(_ => { }).Any(d => d.IsFirstGenTrackpad && d.Caps.UsagePage == 0xFF00 && d.Caps.InputLength == 208);

    // What Setup changed, so that removing undoes only that.
    public static string[] Certificates
    {
        get => Read(StateKey, "Certificates") as string[] ?? Array.Empty<string>();
        set { using var key = Registry.LocalMachine.CreateSubKey(StateKey); key.SetValue("Certificates", value, RegistryValueKind.MultiString); }
    }

    public static bool TurnedOnTestMode
    {
        get => Read(StateKey, "TurnedOnTestMode") is 1;
        set { using var key = Registry.LocalMachine.CreateSubKey(StateKey); key.SetValue("TurnedOnTestMode", value ? 1 : 0); }
    }

    public static void ForgetState() => Registry.LocalMachine.DeleteSubKeyTree(StateKey, false);

    public static void RemoveCertificates()
    {
        foreach (var name in new[] { StoreName.Root, StoreName.TrustedPublisher })
        {
            using var store = new X509Store(name, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);
            foreach (var thumbprint in Certificates)
                store.RemoveRange(store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, false));
        }
    }

    private const string ServiceName = "TrackpadMouseSecureDesktop";

    public static bool ServiceRunning => Process.GetProcessesByName("TrackpadService").Length >= 2;   // the service and its helper

    /// <summary>The quotes in the path matter: without them Windows would also try C:\Program.exe.</summary>
    public static void InstallService()
    {
        Run("sc.exe", new[] { 0 }, "create", ServiceName, "binPath=", $"\"{Path.Combine(ProgramFolder, "service", "TrackpadService.exe")}\"", "start=", "auto", "DisplayName=", "TrackpadMouse secure desktop");
        Run("sc.exe", new[] { 0 }, "start", ServiceName);
    }

    public static void RemoveService()
    {
        Run("sc.exe", new[] { 0, 1060, 1062 }, "stop", ServiceName);   // 1060 = no such service, 1062 = not running
        for (int i = 0; Process.GetProcessesByName("TrackpadService").Length > 0; i++)
        {
            if (i == 20) throw new IOException("TrackpadService 沒有停止。");
            Thread.Sleep(500);
        }
        Run("sc.exe", new[] { 0, 1060 }, "delete", ServiceName);
    }

    /// <summary>Runs a Windows tool by full path and returns its output. Other exit codes than the accepted ones are errors.</summary>
    public static string Run(string tool, int[] accepted, params string[] arguments)
    {
        string path = Path.Combine(Environment.SystemDirectory, tool);
        var start = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (!accepted.Contains(process.ExitCode))
            throw new IOException($"{Path.GetFileName(tool)} 失敗（代碼 {process.ExitCode}）：{output.Trim()} {errors.Result.Trim()}");
        return output;
    }

    private static object? Read(string path, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key?.GetValue(name);
    }
}
