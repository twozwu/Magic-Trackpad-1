using System.ComponentModel;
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

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Id; public uint Number; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, [Out] byte[] buffer, ref uint size, uint flags);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupGetInfDriverStoreLocationW(string inf, IntPtr platform, string? locale, [Out] char[] buffer, int length, out int needed);

    public static bool IsAdministrator => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    public static bool IsSupportedWindows => Environment.OSVersion.Version.Build >= 22000 && RuntimeInformation.OSArchitecture == Architecture.X64;
    public static bool SecureBoot => Read(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") is 1;
    public static bool TestMode => (Read(@"SYSTEM\CurrentControlSet\Control", "SystemStartOptions") as string ?? "").Contains("TESTSIGNING", StringComparison.OrdinalIgnoreCase);

    public static string ProgramFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TrackpadMouse");

    /// <summary>An installed driver package. Name is the published one (oemXX.inf), OriginalName the vendor's. Folder is in the driver store, or empty.</summary>
    public sealed record DriverPackage(string Name, string OriginalName, string Folder, DriverInf Inf);

    /// <summary>All added driver packages. Their INF files are read, because pnputil's text is translated.</summary>
    public static List<DriverPackage> DriverPackages()
    {
        var packages = new List<DriverPackage>();
        foreach (var file in Directory.GetFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF"), "oem*.inf"))
        {
            string text;
            try { text = File.ReadAllText(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var buffer = new char[1024];
            string stored = SetupGetInfDriverStoreLocationW(file, IntPtr.Zero, null, buffer, buffer.Length, out _) ? new string(buffer).Split('\0')[0] : "";
            packages.Add(new DriverPackage(Path.GetFileName(file), stored == "" ? "?" : Path.GetFileName(stored), Path.GetDirectoryName(stored) ?? "", DriverInf.Parse(text)));
        }
        return packages;
    }

    /// <summary>Drivers of other vendors that name this trackpad, and the one it uses now if that is not Microsoft's or ours.</summary>
    public static List<DriverPackage> OtherTrackpadDrivers()
    {
        string current = TrackpadProperty("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 5).FirstOrDefault() ?? "";   // DEVPKEY_Device_DriverInfPath
        return DriverPackages().Where(p => !p.Inf.IsOurs && (p.Inf.NamesTrackpad || p.Name.Equals(current, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>Saves a copy that "pnputil /add-driver" can install again, then deletes the package. Returns the copy's folder.</summary>
    public static string DeleteDriver(DriverPackage package)
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TrackpadProbe", "driver-backup",
            $"{DateTime.Now:yyyyMMdd-HHmmss}-{Path.GetFileNameWithoutExtension(package.Name)}");
        Directory.CreateDirectory(folder);
        Run("pnputil.exe", new[] { 0 }, "/export-driver", package.Name, folder);
        if (Directory.GetFiles(folder, "*.inf", SearchOption.AllDirectories).Length == 0) throw new IOException(Tr("drivers.backupEmpty"));
        Run("pnputil.exe", new[] { 0, 3010 }, "/delete-driver", package.Name, "/uninstall");   // 3010 = needs a restart
        return folder;
    }

    /// <summary>Driver names from top to bottom, such as HidBth, TrackpadPad, BthEnum. Empty when not connected.</summary>
    public static string[] DriverStack() =>
        TrackpadProperty("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 14).Select(n => n[(n.LastIndexOf('\\') + 1)..]).ToArray();   // DEVPKEY_Device_Stack

    /// <summary>A text property of the connected trackpad; empty when it is not connected.</summary>
    private static string[] TrackpadProperty(string id, uint number)
    {
        using var devices = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + DeviceKey);
        foreach (var instance in devices?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            if (Native.CM_Locate_DevNodeW(out uint node, $@"{DeviceKey}\{instance}", 0) != 0) continue;
            var key = new PropertyKey { Id = new Guid(id), Number = number };
            var buffer = new byte[2048];
            uint size = (uint)buffer.Length;
            if (CM_Get_DevNode_PropertyW(node, ref key, out _, buffer, ref size, 0) != 0) continue;
            return Encoding.Unicode.GetString(buffer, 0, (int)size).Split('\0', StringSplitOptions.RemoveEmptyEntries);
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

    public static void RemoveCertificates(string[] thumbprints)
    {
        foreach (var name in new[] { StoreName.Root, StoreName.TrustedPublisher })
        {
            using var store = new X509Store(name, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);
            foreach (var thumbprint in thumbprints)
                store.RemoveRange(store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, false));
        }
        Certificates = Certificates.Except(thumbprints).ToArray();
    }

    /// <summary>Every installation makes a certificate. Only the present one and those of installed drivers are still needed.</summary>
    public static void RemoveUnusedCertificates(string present)
    {
        try
        {
            var needed = new List<string> { present };
            foreach (var package in DriverPackages().Where(p => p.Inf.IsOurs))
            {
                string[] catalogs = Directory.GetFiles(package.Folder, "*.cat");
                if (catalogs.Length == 0) return;
                foreach (var catalog in catalogs) { using var signer = new X509Certificate2(catalog); needed.Add(signer.Thumbprint); }
            }
            RemoveCertificates(Certificates.Except(needed, StringComparer.OrdinalIgnoreCase).ToArray());
        }
        // When in doubt they all stay; removing the programs removes them too.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.Cryptography.CryptographicException) { }
    }

    /// <summary>Asks the gesture program to end, and ends it if it does not, for example because it is of an earlier version.</summary>
    public static void CloseApp()
    {
        if (EventWaitHandleOrNull() is { } close) using (close) close.Set();
        // Other signed-in users may run it too, and a different administrator may have confirmed the prompt.
        try { Process.EnterDebugMode(); } catch (Win32Exception) { }
        foreach (var process in Process.GetProcessesByName("TrackpadMouse"))
        {
            using (process)
            {
                try
                {
                    if (process.WaitForExit(5000)) continue;
                    process.Kill();
                    if (process.WaitForExit(5000)) continue;
                }
                catch (InvalidOperationException) { continue; }   // ended meanwhile
                throw new IOException(Tr("setup.stillRunning"));
            }
        }

        static EventWaitHandle? EventWaitHandleOrNull()
        {
            try { return EventWaitHandle.TryOpenExisting("TrackpadMouseClose", out var found) ? found : null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Through Explorer, so it does not inherit administrator rights.</summary>
    public static void StartApp()
    {
        // The second place is that of Install-TrackpadMouse.ps1.
        var app = new[] { @"app\TrackpadMouse.exe", "TrackpadMouse.exe" }.Select(f => Path.Combine(ProgramFolder, f)).FirstOrDefault(File.Exists);
        if (app != null) Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{app}\"")?.Dispose();
    }

    private const string ServiceName = "TrackpadMouseSecureDesktop";

    public static bool ServiceRunning => Process.GetProcessesByName("TrackpadService").Length >= 2;   // the service and its helper

    /// <summary>The quotes in the path matter: without them Windows would also try C:\Program.exe.</summary>
    public static void InstallService()
    {
        // 1073 = already there, with the same path
        Run("sc.exe", new[] { 0, 1073 }, "create", ServiceName, "binPath=", $"\"{Path.Combine(ProgramFolder, "service", "TrackpadService.exe")}\"", "start=", "auto", "DisplayName=", "ReTrack secure desktop");
        Run("sc.exe", new[] { 0 }, "start", ServiceName);
    }

    public static void StopService()
    {
        Run("sc.exe", new[] { 0, 1060, 1062 }, "stop", ServiceName);   // 1060 = no such service, 1062 = not running
        for (int i = 0; Process.GetProcessesByName("TrackpadService").Length > 0; i++)
        {
            if (i == 20) throw new IOException(Tr("setup.serviceNotStopped"));
            Thread.Sleep(500);
        }
    }

    public static void RemoveService()
    {
        StopService();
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
            throw new IOException(Tr("setup.toolFailed", Path.GetFileName(tool), process.ExitCode, $"{output.Trim()} {errors.Result.Trim()}"));
        return output;
    }

    private static object? Read(string path, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key?.GetValue(name);
    }
}
