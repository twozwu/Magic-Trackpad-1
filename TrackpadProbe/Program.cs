using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using TrackpadProbe;

Console.OutputEncoding = Encoding.UTF8;
var report = new StringBuilder();
void Log(string line)
{
    // Bluetooth addresses are 12 hex digits; keep them out of the saved result.
    line = Regex.Replace(line, "(?<![0-9A-Fa-f])[0-9A-Fa-f]{12}(?![0-9A-Fa-f])", "<藍牙位址>");
    lock (report) { report.AppendLine(line); Console.WriteLine(line); }
}

if (!OperatingSystem.IsWindows()) { Console.WriteLine("這個工具只能在 Windows 上執行。"); return 1; }

try { Probe(); }
catch (Exception e) { Log($"未預期的錯誤：{e}"); }

string file = Path.Combine(AppContext.BaseDirectory, "trackpad-result.txt");
try { File.WriteAllText(file, report.ToString(), Encoding.UTF8); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    file = Path.Combine(Path.GetTempPath(), "trackpad-result.txt");
    File.WriteAllText(file, report.ToString(), Encoding.UTF8);
}
Console.WriteLine($"\n結果已存到：{file}\n按 Enter 關閉。");
Console.ReadLine();
return 0;

void Probe()
{
    Log($"Magic Trackpad 1 多指資料測試  {Environment.OSVersion.VersionString}  {RuntimeInformation.OSArchitecture}");
    Log("\n[1] Apple 的 HID 裝置（只讀取資訊）");
    var apple = HidDevices.List(Log).Where(d => d.IsApple).ToList();
    foreach (var d in apple)
    {
        Log($"  {d.VendorId:X4}:{d.ProductId:X4} 用途 {d.Caps.UsagePage:X4}:{d.Caps.Usage:X4} 長度 輸入 {d.Caps.InputLength} 輸出 {d.Caps.OutputLength} 功能 {d.Caps.FeatureLength}");
        Log($"    路徑 {d.Path}");
        Log($"    驅動 {d.Drivers}");
    }

    var trackpad = apple.Where(d => d.IsFirstGenTrackpad).ToList();
    if (trackpad.Count == 0)
    {
        Log("  找不到第一代 Magic Trackpad (030E)。請先用藍牙連線並確認電源已開。");
        return;
    }

    bool otherDriver = trackpad.Any(d => d.Drivers.Contains("MagicTrackpad", StringComparison.OrdinalIgnoreCase));
    Log(otherDriver ? "  注意：MagicUtilities 的驅動仍在作用，結果不能代表 Windows 內建驅動。" : "  沒有看到 MagicUtilities 的驅動。");

    Console.WriteLine("\n下一步會送出切換指令，請觸控板改送多指資料。");
    Console.WriteLine("這不會安裝任何東西。測試後如果游標不正常，把觸控板關機再開機即可。");
    Console.Write("輸入 Y 再按 Enter 繼續，其他鍵取消：");
    if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase)) { Log("使用者取消。"); return; }

    Log("\n[2] 送出切換指令 D7 01");
    bool accepted = false;
    foreach (var d in trackpad) accepted |= EnableTouch(d);

    Log("\n[3] 接收 20 秒");
    Console.WriteLine("  >>> 請現在用 1 指、2 指、3 指、4 指輪流在觸控板上滑動 <<<");
    var listener = new Listener();
    listener.Run(trackpad, TimeSpan.FromSeconds(20), Log);

    Log("\n[4] 結論");
    Log($"  指令被接受：{(accepted ? "是" : "否")}；多指資料：{listener.TouchFrames} 筆；同時最多 {listener.MaxFingers} 指；一般滑鼠事件：{listener.MouseEvents} 筆");
    Log(listener.MaxFingers >= 2 ? "  成功：一般程式讀得到多指資料。"
        : listener.TouchFrames > 0 ? "  部分成功：只看到單指，請重跑並用多指滑動。"
        : "  沒讀到多指資料。");
}

bool EnableTouch(HidCollection d)
{
    bool any = false;
    foreach (uint access in new[] { 0u, Native.GenericRead | Native.GenericWrite })
    {
        using var handle = HidDevices.Open(d.Path, access);
        string name = $"{d.Caps.UsagePage:X4}:{d.Caps.Usage:X4} 權限 {(access == 0 ? "無" : "讀寫")}";
        if (handle.IsInvalid) { Log($"  {name}: 無法開啟，錯誤 {Marshal.GetLastWin32Error()}"); continue; }
        foreach (int length in new[] { 2, (int)d.Caps.FeatureLength }.Where(n => n >= 2).Distinct())
        {
            var buffer = new byte[length];
            buffer[0] = 0xD7;
            buffer[1] = 0x01;
            bool ok = Native.HidD_SetFeature(handle, buffer, length);
            Log($"  {name} 長度 {length}: {(ok ? "成功" : $"失敗，錯誤 {Marshal.GetLastWin32Error()}")}");
            any |= ok;
        }
    }
    return any;
}
