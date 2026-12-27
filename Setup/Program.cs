using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text;
using DescriptorPatch;
using Microsoft.Win32;
using Setup;

Console.OutputEncoding = Encoding.UTF8;
string command = args.FirstOrDefault() ?? "";
bool fromMenu = command == "" || args.Contains("--pause");
if (command == "")
{
    Console.WriteLine("Magic Trackpad 1 手勢驅動\n\n  1  安裝，或重新開機後繼續安裝\n  2  移除\n  3  檢查狀態\n  4  刪除其他廠商的觸控板驅動\n");
    Console.Write("請輸入數字再按 Enter：");
    command = Console.ReadLine()?.Trim() switch { "1" => "install", "2" => "remove", "3" => "check", "4" => "drivers", _ => "" };
    if (command == "") return 0;
}

int result;
try
{
    if (command is "install" or "remove" or "drivers" && !Machine.IsAdministrator)
    {
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{command} --pause") { UseShellExecute = true, Verb = "runas" });
        return 0;
    }
    result = command switch { "install" => Install(), "remove" => Remove(), "check" => Check(), "drivers" => DeleteOtherDrivers(), _ => Usage() };
}
catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or SecurityException or Win32Exception)
{
    Console.WriteLine($"\n沒有完成：{e.Message}");
    result = 1;
}
if (fromMenu) { Console.Write("\n按 Enter 關閉。"); Console.ReadLine(); }
return result;

int Usage() { Console.WriteLine("用法：Setup [install | remove | check | drivers]"); return 2; }

int Install()
{
    if (!Machine.IsSupportedWindows) throw new InvalidDataException("只支援 Windows 11 x64。");
    if (Machine.SecureBoot) throw new InvalidDataException("安全開機是開啟的，驅動無法載入。請先在 BIOS/UEFI 關閉安全開機。\n如果有用 BitLocker，關閉前務必先備份修復金鑰，否則可能無法進入 Windows。");
    string payload = Path.Combine(AppContext.BaseDirectory, "files");
    foreach (var file in new[] { @"app\TrackpadMouse.exe", @"service\TrackpadService.exe", @"driver\TrackpadPad.sys", @"driver\TrackpadPad.inf", @"driver\TrackpadBase.inf", @"driver\TrackpadPad.cat", "sign.ps1" })
        if (!File.Exists(Path.Combine(payload, file))) throw new InvalidDataException($"缺少 {file}，請把整個壓縮檔解壓縮後再執行。");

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
    Console.WriteLine("""

        === 第 1 階段，共 2 階段 ===

        這會對這台電腦做以下變更：
          - 開啟 Windows 測試模式。驅動沒有微軟簽章，沒有測試模式就不能載入
          - 修改觸控板在 Windows 藍牙快取裡的裝置描述（會先備份）
          - 重新開機後，安裝核心驅動、手勢程式和一個以系統最高權限執行的服務（用於 UAC 確認畫面和登入畫面），並信任一張只在這台電腦產生的憑證

        請先了解風險：
          - 測試模式會降低系統安全性，部分遊戲的反作弊程式會拒絕執行
          - 核心驅動有可能造成藍畫面。請先存檔並建立系統還原點
          - 請準備另一支滑鼠，安裝途中觸控板可能暫時不能用
          - 有用 BitLocker 的話，請先備份修復金鑰

        """);
    if (!Confirm("我了解以上風險，要繼續")) return 1;

    if (!patched)
    {
        DescriptorStore.Apply(device, current, PatchPlan.Apply(current, HidDescriptor.MaxFingers));
        Console.WriteLine("已修改裝置描述。");
    }
    if (!Machine.TestMode)
    {
        Machine.Run("bcdedit.exe", new[] { 0 }, "/set", "testsigning", "on");
        Machine.TurnedOnTestMode = true;
        Console.WriteLine("已開啟測試模式。");
    }
    Console.WriteLine("\n第 1 階段完成。請重新開機，然後再執行一次 Setup.exe 選 1，繼續第 2 階段。");
    return 0;
}

int InstallPrograms(string payload)
{
    Console.WriteLine("\n=== 第 2 階段，共 2 階段 ===\n");
    WaitForExit();
    Machine.RemoveService();
    if (Directory.Exists(Machine.ProgramFolder)) Directory.Delete(Machine.ProgramFolder, true);
    CopyFolder(payload, Machine.ProgramFolder);
    string app = Path.Combine(Machine.ProgramFolder, @"app\TrackpadMouse.exe"), driver = Path.Combine(Machine.ProgramFolder, "driver");

    // Signed in Program Files, where only administrators can change the files.
    string files = string.Join('|', app, Path.Combine(driver, "TrackpadPad.sys"), Path.Combine(driver, "TrackpadPad.cat"));
    string thumbprint = Machine.Run(@"WindowsPowerShell\v1.0\powershell.exe", new[] { 0 }, "-NoProfile", "-ExecutionPolicy", "Bypass",
        "-File", Path.Combine(Machine.ProgramFolder, "sign.ps1"), "-Files", files).Trim().Split('\n')[^1].Trim();
    Machine.Certificates = Machine.Certificates.Append(thumbprint).ToArray();
    Console.WriteLine("已用這台電腦專用的憑證簽署，私鑰已刪除。");

    // The base goes first, so the filter is added to the driver that stays.
    var installed = Machine.DriverPackages();
    AddDriver("TrackpadBase.inf", "主要驅動", installed.Any(p => p.Inf.IsOurBase));
    AddDriver("TrackpadPad.inf", "過濾驅動", installed.Any(p => p.Inf.IsOurFilter));
    void AddDriver(string inf, string name, bool present)
    {
        // 259 = nothing to update, 3010 = needs a restart
        if (!present) Machine.Run("pnputil.exe", new[] { 0, 259, 3010 }, "/add-driver", Path.Combine(driver, inf), "/install");
        Console.WriteLine(present ? $"{name}已經安裝過，沿用現有的版本。" : $"已安裝{name}。");
    }
    Machine.InstallService();
    Console.WriteLine("已安裝系統服務。");
    // Started through Explorer, so it does not inherit administrator rights.
    Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{app}\"");
    Console.WriteLine("已安裝並啟動手勢程式，請看右下角的系統匣。在圖示上按右鍵可以調整設定和登入時自動啟動。\n");

    var stack = Machine.DriverStack();
    if (Machine.IsStackRight(stack)) Console.WriteLine("安裝完成。請把觸控板關機再開機，就可以使用。");
    else ExplainStack(stack);
    return 0;
}

int Remove()
{
    Console.WriteLine("\n會移除手勢程式、系統服務、驅動和憑證，並還原觸控板的裝置描述" + (Machine.TurnedOnTestMode ? "，以及關閉測試模式。" : "。\n測試模式不是由這個安裝程式開啟的，會維持現狀。"));
    if (!Confirm("確定要移除")) return 1;
    WaitForExit();

    // Each step is tried even if another fails, so as much as possible is undone.
    var problems = new List<string>();
    Step("取消登入時自動啟動", () => { using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true); run?.DeleteValue("TrackpadMouse", false); });
    Step("移除系統服務", Machine.RemoveService);
    Step("移除驅動", () => { foreach (var package in Machine.DriverPackages().Where(p => p.Inf.IsOurs)) Machine.Run("pnputil.exe", new[] { 0, 3010 }, "/delete-driver", package.Name, "/uninstall"); });
    Step("還原裝置描述", () =>
    {
        using var device = DescriptorStore.FindDevice();
        if (device == null) return;   // unpairing already deleted it
        DescriptorStore.Write(device, DescriptorStore.PlanRestore(DescriptorStore.Read(device)));
    });
    Step("移除憑證", Machine.RemoveCertificates);
    if (Machine.TurnedOnTestMode) Step("關閉測試模式", () => Machine.Run("bcdedit.exe", new[] { 0 }, "/set", "testsigning", "off"));
    Step("刪除程式", () => { if (Directory.Exists(Machine.ProgramFolder)) Directory.Delete(Machine.ProgramFolder, true); });
    if (problems.Count == 0) Machine.ForgetState();

    Console.WriteLine(problems.Count == 0 ? "\n移除完成，請重新開機。" : "\n有步驟沒有完成，請重新開機後再執行一次移除。");
    return problems.Count == 0 ? 0 : 1;

    void Step(string name, Action action)
    {
        try { action(); Console.WriteLine($"  完成  {name}"); }
        catch (Exception e) { problems.Add(name); Console.WriteLine($"  失敗  {name}：{e.Message}"); }
    }
}

int Check()
{
    bool all = true;
    void Line(bool ok, string good, string bad) { all &= ok; Console.WriteLine(ok ? $"  正常  {good}" : $"  注意  {bad}"); }

    Console.WriteLine();
    Line(Machine.IsSupportedWindows, "Windows 11 x64", "只支援 Windows 11 x64");
    Line(!Machine.SecureBoot, "安全開機已關閉", "安全開機是開啟的，驅動無法載入");
    Line(Machine.TestMode, "測試模式已開啟", "測試模式沒有開啟，驅動無法載入");
    try
    {
        using var device = DescriptorStore.OpenDevice();
        var records = DescriptorStore.Read(device);
        Line(IsPatched(records), "裝置描述已修改", "裝置描述還沒修改，或觸控板重新配對過");
    }
    catch (InvalidDataException e) { Line(false, "", e.Message); }
    var packages = Machine.DriverPackages();
    Line(packages.Any(p => p.Inf.IsOurFilter), "過濾驅動已安裝", "過濾驅動還沒安裝");
    Line(packages.Any(p => p.Inf.IsOurBase), "主要驅動已安裝", "主要驅動還沒安裝，Windows 可能會改用其他廠商的驅動。請重新執行安裝");
    var stack = Machine.DriverStack();
    Line(Machine.IsStackRight(stack), "驅動已掛在觸控板上", $"驅動堆疊不正確：{(stack.Length == 0 ? "觸控板沒有連線" : string.Join(" > ", stack))}");
    Line(Machine.TouchReady, "可以讀取多指資料", "讀不到多指裝置，請確認觸控板已開機並連線");
    Line(Process.GetProcessesByName("TrackpadMouse").Length > 0, "手勢程式執行中", "手勢程式沒有執行");
    Line(Machine.ServiceRunning, "系統服務執行中", "系統服務沒有執行，UAC 確認畫面上會改用一般滑鼠模式");
    // Harmless while ours is in use, so this does not count as a problem.
    foreach (var other in Machine.OtherTrackpadDrivers()) Console.WriteLine($"  提示  有其他廠商的觸控板驅動：{Describe(other)}");
    if (stack.Length > 0 && !Machine.IsStackRight(stack)) ExplainStack(stack);
    return all ? 0 : 1;
}

void ExplainStack(string[] stack)
{
    if (stack.Length == 0) { Console.WriteLine("觸控板目前沒有連線。請開機並連線，再用 Setup.exe 選 3 檢查。"); return; }
    if (stack.Contains("HidBth", StringComparer.OrdinalIgnoreCase) && stack.Length == 2) { Console.WriteLine("驅動還沒掛上。請把觸控板關機再開機，或重新開機，再用 Setup.exe 選 3 檢查。"); return; }
    Console.WriteLine($"""
        觸控板的驅動堆疊不正確（{string.Join(" > ", stack)}），通常是用了其他廠商的驅動，例如 Apple Boot Camp 或 MagicUtilities。
          1. 執行 Setup.exe 選 4，刪除其他廠商的觸控板驅動
          2. 把觸控板關機再開機，再用 Setup.exe 選 3 檢查
        """);
}

int DeleteOtherDrivers()
{
    var others = Machine.OtherTrackpadDrivers();
    if (others.Count == 0) { Console.WriteLine("\n沒有其他廠商的觸控板驅動，不用刪除。"); return 0; }

    Console.WriteLine("\n以下驅動會和這個觸控板的驅動競爭：\n");
    foreach (var other in others)
    {
        Console.WriteLine($"  {Describe(other)}");
        if (other.Inf.OtherDevices > 0) Console.WriteLine($"    注意：它也列出 {other.Inf.OtherDevices} 個其他裝置編號，刪除後那些裝置可能會失去功能");
    }
    Console.WriteLine("""

        會先備份再刪除，刪除時觸控板會短暫斷線。請先接好另一支滑鼠。
        只刪除驅動，不會移除廠商的程式；那些程式更新或重新安裝時，可能會再裝回驅動。

        """);
    int failed = 0, deleted = 0;
    foreach (var other in others)
    {
        if (!Confirm($"要刪除 {Describe(other)}")) continue;
        try { Console.WriteLine($"  已刪除，備份在 {Machine.DeleteDriver(other)}"); deleted++; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { failed++; Console.WriteLine($"  沒有刪除：{e.Message}"); }
    }
    if (deleted > 0)
        Console.WriteLine("""

            請把觸控板關機再開機，然後用 Setup.exe 選 3 檢查。還是不正確的話，請重新開機再檢查一次。
            要還原驅動，請用系統管理員身分執行：pnputil /add-driver "備份資料夾\*.inf" /subdirs /install
            """);
    return failed == 0 ? 0 : 1;
}

string Describe(Machine.DriverPackage package) => $"{package.Inf.Provider} {package.OriginalName}（{package.Name}，{package.Inf.Version}）";

void WaitForExit()
{
    while (Process.GetProcessesByName("TrackpadMouse").Length > 0)
    {
        Console.Write("TrackpadMouse 正在執行。請在系統匣圖示上按右鍵 >「結束」，再按 Enter 繼續：");
        if (Console.ReadLine() == null) throw new IOException("TrackpadMouse 仍在執行。");
    }
}

bool Confirm(string what)
{
    Console.Write($"{what}，請輸入 Y 再按 Enter，其他鍵取消：");
    if (string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase)) return true;
    Console.WriteLine("已取消，沒有變更。");
    return false;
}

static void CopyFolder(string from, string to)
{
    foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
    {
        string target = Path.Combine(to, Path.GetRelativePath(from, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
    }
}
