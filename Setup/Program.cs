using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text;
using DescriptorPatch;
using Microsoft.Win32;
using Setup;

Console.OutputEncoding = Encoding.UTF8;
Console.Title = "ReTrack – Driver for Magic Trackpad";
// Only from beside Setup.exe: this runs as administrator, and programs without those rights can change the user's own folders.
string languages = Path.Combine(AppContext.BaseDirectory, Folder);
int option = Array.IndexOf(args, "--language");
string? language = option >= 0 && option + 1 < args.Length ? args[option + 1] : null;   // null = that of Windows
if (language != null) args = args.Where((_, i) => i != option && i != option + 1).ToArray();
Use(language, languages);
string command = args.FirstOrDefault() ?? "";
bool pause = command == "" || args.Contains("--pause");
while (command == "")
{
    Console.WriteLine(Tr("setup.menu"));
    Console.Write(Tr("setup.choose"));
    command = Console.ReadLine()?.Trim() switch { "1" => "install", "2" => "remove", "3" => "check", "4" => "drivers", "5" => "language", _ => "" };
    if (command == "") return 0;
    if (command == "language") { ChooseLanguage(); command = ""; }
}

int result;
try
{
    if (command is "install" or "remove" or "drivers" && !Machine.IsAdministrator)
    {
        var elevated = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        foreach (var argument in new[] { command, "--pause", "--language", CurrentCode }) elevated.ArgumentList.Add(argument);
        Process.Start(elevated);
        return 0;
    }
    // Two at once would replace each other's files.
    using var single = new Mutex(false, @"Global\TrackpadMouseSetup", out bool first);
    if (!first && command != "check") throw new IOException(Tr("setup.alreadyRunning"));
    result = command switch { "install" => Install(), "remove" => Remove(), "check" => Check(), "drivers" => DeleteOtherDrivers(), _ => Usage() };
}
catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or SecurityException or Win32Exception)
{
    Console.WriteLine("\n" + Tr("setup.notDone", e.Message));
    result = 1;
}
if (pause) { Console.Write("\n" + Tr("setup.close")); Console.ReadLine(); }
return result;

void ChooseLanguage()
{
    var choices = Available(out var problems, languages);
    Console.WriteLine();
    for (int i = 0; i < choices.Count; i++) Console.WriteLine($"  {i + 1}  {choices[i].Name}");
    foreach (var problem in problems) Console.WriteLine($"  -  {problem}");
    Console.Write("\n" + Tr("setup.choose"));
    if (int.TryParse(Console.ReadLine(), out int number) && number >= 1 && number <= choices.Count) Use(choices[number - 1].Code, languages);
    Console.WriteLine();
}

int Usage() { Console.WriteLine(Tr("setup.usage")); return 2; }

int Install()
{
    if (!Machine.IsSupportedWindows) throw new InvalidDataException(Tr("setup.onlyWindows11"));
    if (Machine.SecureBoot) throw new InvalidDataException(Tr("setup.secureBootOn"));
    string payload = Path.Combine(AppContext.BaseDirectory, "files");
    foreach (var file in new[] { @"app\TrackpadMouse.exe", @"service\TrackpadService.exe", @"driver\TrackpadPad.sys", @"driver\TrackpadPad.inf", @"driver\TrackpadBase.inf", @"driver\TrackpadPad.cat", "sign.ps1" })
        if (!File.Exists(Path.Combine(payload, file))) throw new InvalidDataException(Tr("setup.missingFile", file));

    using var device = DescriptorStore.OpenDevice();
    var current = DescriptorStore.Read(device);
    bool patched = IsPatched(current);
    return patched && Machine.TestMode ? InstallPrograms(payload) : Prepare(device, current, patched);
}

// True when applying again would change nothing.
bool IsPatched(Dictionary<string, byte[]> records) =>
    records.Count > 0 && PatchPlan.Apply(records, HidDescriptor.MaxFingers) is var wanted && records.All(r => wanted[r.Key].AsSpan().SequenceEqual(r.Value));

int Prepare(RegistryKey device, Dictionary<string, byte[]> current, bool patched)
{
    Console.WriteLine(Tr("setup.stage1"));
    if (!Confirm(Tr("setup.accept"))) return 1;

    if (!patched)
    {
        DescriptorStore.Apply(device, current, PatchPlan.Apply(current, HidDescriptor.MaxFingers));
        Console.WriteLine(Tr("setup.patched"));
    }
    if (!Machine.TestMode)
    {
        Machine.Run("bcdedit.exe", new[] { 0 }, "/set", "testsigning", "on");
        Machine.TurnedOnTestMode = true;
        Console.WriteLine(Tr("setup.testModeOn"));
    }
    Console.WriteLine(Tr("setup.stage1Done"));
    return 0;
}

int InstallPrograms(string payload)
{
    Console.WriteLine(Tr("setup.stage2"));
    string folder = Machine.ProgramFolder;
    var swap = new FolderSwap(folder);
    CopyFolder(payload, swap.Fresh);
    // Languages that were added to the earlier version stay.
    foreach (var from in new[] { Path.Combine(folder, "app", Folder), languages })
        if (Directory.Exists(from)) CopyFolder(from, Path.Combine(swap.Fresh, "app", Folder));

    // Signed in Program Files, where only administrators can change the files.
    string files = string.Join('|', new[] { @"app\TrackpadMouse.exe", @"driver\TrackpadPad.sys", @"driver\TrackpadPad.cat" }.Select(f => Path.Combine(swap.Fresh, f)));
    string thumbprint = Machine.Run(@"WindowsPowerShell\v1.0\powershell.exe", new[] { 0 }, "-NoProfile", "-ExecutionPolicy", "Bypass",
        "-File", Path.Combine(swap.Fresh, "sign.ps1"), "-Files", files).Trim().Split('\n')[^1].Trim();
    Machine.Certificates = Machine.Certificates.Append(thumbprint).ToArray();
    Console.WriteLine(Tr("setup.signed"));

    bool driverTouched = false;
    try
    {
        Machine.CloseApp();
        Machine.StopService();
        swap.Swap();
        // The base goes first, so the filter is added to the driver that stays.
        var installed = Machine.DriverPackages();
        AddDriver("TrackpadBase.inf", Tr("setup.baseDriver"), installed.Where(p => p.Inf.IsOurBase));
        AddDriver("TrackpadPad.inf", Tr("setup.filterDriver"), installed.Where(p => p.Inf.IsOurFilter));
        Machine.InstallService();
        Console.WriteLine(Tr("setup.serviceInstalled"));
    }
    catch when (swap.Replaces)
    {
        try
        {
            Machine.StopService();
            swap.Undo();
            Machine.InstallService();
            Machine.StartApp();
            if (!driverTouched) Machine.RemoveCertificates(new[] { thumbprint });
            Console.WriteLine("\n" + Tr("setup.restored"));
        }
        catch (Exception e) { Console.WriteLine("\n" + Tr("setup.notRestored", e.Message)); }
        throw;
    }
    swap.Finish();
    Machine.RemoveUnusedCertificates(thumbprint);
    Machine.StartApp();

    Console.WriteLine(Tr("setup.appStarted"));
    var stack = Machine.DriverStack();
    if (Machine.IsStackRight(stack)) Console.WriteLine(Tr("setup.installed"));
    else ExplainStack(stack);
    return 0;

    void AddDriver(string inf, string name, IEnumerable<Machine.DriverPackage> present)
    {
        string file = Path.Combine(folder, "driver", inf);
        int revision = DriverInf.Parse(File.ReadAllText(file)).Revision;
        if (present.Any(p => p.Inf.Revision >= revision)) { Console.WriteLine(Tr("setup.driverKept", name)); return; }
        driverTouched = true;
        Machine.Run("pnputil.exe", new[] { 0, 259, 3010 }, "/add-driver", file, "/install");   // 259 = nothing to update, 3010 = needs a restart
        Console.WriteLine(Tr("setup.driverInstalled", name));
    }
}

int Remove()
{
    Console.WriteLine(Tr(Machine.TurnedOnTestMode ? "remove.what" : "remove.whatKeepTestMode"));
    if (!Confirm(Tr("remove.confirm"))) return 1;
    Machine.CloseApp();

    // Each step is tried even if another fails, so as much as possible is undone.
    var problems = new List<string>();
    Step(Tr("remove.autoStart"), () => { using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true); run?.DeleteValue("TrackpadMouse", false); });
    Step(Tr("remove.service"), Machine.RemoveService);
    Step(Tr("remove.drivers"), () => { foreach (var package in Machine.DriverPackages().Where(p => p.Inf.IsOurs)) Machine.Run("pnputil.exe", new[] { 0, 3010 }, "/delete-driver", package.Name, "/uninstall"); });
    Step(Tr("remove.descriptor"), () =>
    {
        using var device = DescriptorStore.FindDevice();
        if (device == null) return;   // unpairing already deleted it
        DescriptorStore.Write(device, DescriptorStore.PlanRestore(DescriptorStore.Read(device)));
    });
    Step(Tr("remove.certificates"), () => Machine.RemoveCertificates(Machine.Certificates));
    if (Machine.TurnedOnTestMode) Step(Tr("remove.testMode"), () => Machine.Run("bcdedit.exe", new[] { 0 }, "/set", "testsigning", "off"));
    Step(Tr("remove.programs"), () => { if (Directory.Exists(Machine.ProgramFolder)) Directory.Delete(Machine.ProgramFolder, true); });
    if (problems.Count == 0) Machine.ForgetState();

    Console.WriteLine(problems.Count == 0 ? Tr("remove.done") : Tr("remove.incomplete"));
    return problems.Count == 0 ? 0 : 1;

    void Step(string name, Action action)
    {
        try { action(); Console.WriteLine(Tr("remove.stepDone", name)); }
        catch (Exception e) { problems.Add(name); Console.WriteLine(Tr("remove.stepFailed", name, e.Message)); }
    }
}

int Check()
{
    bool all = true;
    void Line(bool ok, string good, string bad) { all &= ok; Console.WriteLine(ok ? Tr("check.good", good) : Tr("check.bad", bad)); }

    Console.WriteLine();
    Line(Machine.IsSupportedWindows, "Windows 11 x64", Tr("check.windowsBad"));
    Line(!Machine.SecureBoot, Tr("check.secureBootGood"), Tr("check.secureBootBad"));
    Line(Machine.TestMode, Tr("check.testModeGood"), Tr("check.testModeBad"));
    try
    {
        using var device = DescriptorStore.OpenDevice();
        var records = DescriptorStore.Read(device);
        Line(IsPatched(records), Tr("check.descriptorGood"), Tr("check.descriptorBad"));
    }
    catch (InvalidDataException e) { Line(false, "", e.Message); }
    var packages = Machine.DriverPackages();
    Line(packages.Any(p => p.Inf.IsOurFilter), Tr("check.filterGood"), Tr("check.filterBad"));
    Line(packages.Any(p => p.Inf.IsOurBase), Tr("check.baseGood"), Tr("check.baseBad"));
    var stack = Machine.DriverStack();
    Line(Machine.IsStackRight(stack), Tr("check.stackGood"), Tr("check.stackBad", (stack.Length == 0 ? Tr("check.notConnected") : string.Join(" > ", stack))));
    Line(Machine.TouchReady, Tr("check.touchGood"), Tr("check.touchBad"));
    Line(Process.GetProcessesByName("TrackpadMouse").Length > 0, Tr("check.appGood"), Tr("check.appBad"));
    Line(Machine.ServiceRunning, Tr("check.serviceGood"), Tr("check.serviceBad"));
    // Harmless while ours is in use, so this does not count as a problem.
    foreach (var other in Machine.OtherTrackpadDrivers()) Console.WriteLine(Tr("check.otherDriver", Describe(other)));
    if (stack.Length > 0 && !Machine.IsStackRight(stack)) ExplainStack(stack);
    return all ? 0 : 1;
}

void ExplainStack(string[] stack)
{
    if (stack.Length == 0) { Console.WriteLine(Tr("stack.notConnected")); return; }
    if (stack.Contains("HidBth", StringComparer.OrdinalIgnoreCase) && stack.Length == 2) { Console.WriteLine(Tr("stack.notAttached")); return; }
    Console.WriteLine(Tr("stack.wrong", string.Join(" > ", stack)));
}

int DeleteOtherDrivers()
{
    var others = Machine.OtherTrackpadDrivers();
    if (others.Count == 0) { Console.WriteLine(Tr("drivers.none")); return 0; }

    Console.WriteLine(Tr("drivers.list"));
    foreach (var other in others)
    {
        Console.WriteLine($"  {Describe(other)}");
        if (other.Inf.OtherDevices > 0) Console.WriteLine(Tr("drivers.otherDevices", other.Inf.OtherDevices));
    }
    Console.WriteLine(Tr("drivers.explain"));
    int failed = 0, deleted = 0;
    foreach (var other in others)
    {
        if (!Confirm(Tr("drivers.confirm", Describe(other)))) continue;
        try { Console.WriteLine(Tr("drivers.deleted", Machine.DeleteDriver(other))); deleted++; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { failed++; Console.WriteLine(Tr("drivers.notDeleted", e.Message)); }
    }
    if (deleted > 0)
        Console.WriteLine(Tr("drivers.after"));
    return failed == 0 ? 0 : 1;
}

string Describe(Machine.DriverPackage package) => Tr("drivers.describe", package.Inf.Provider, package.OriginalName, package.Name, package.Inf.Version);


bool Confirm(string what)
{
    Console.Write(Tr("setup.confirm", what));
    if (string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase)) return true;
    Console.WriteLine(Tr("setup.cancelled"));
    return false;
}

static void CopyFolder(string from, string to)
{
    foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
    {
        string target = Path.Combine(to, Path.GetRelativePath(from, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, true);
    }
}
