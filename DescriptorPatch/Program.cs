using System.Security;
using System.Text;
using DescriptorPatch;

Console.OutputEncoding = Encoding.UTF8;
Use("zh-TW");   // this developer tool itself is not translated

try
{
    switch (args.FirstOrDefault() ?? "show")
    {
        case "show": Show(); return 0;
        case "apply" when Fingers() is int fingers: return Apply(fingers);
        case "restore": return Restore();
        default:
            Console.WriteLine("用法：DescriptorPatch [show | apply [手指數 1-11] | restore]\n  show     只顯示目前與修改後的描述（預設）\n  apply    備份後套用；手指數決定宣告的報告長度，預設 11\n  restore  從備份還原");
            return 2;
    }
}
catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
{
    Console.WriteLine("權限不足，請用系統管理員身分執行。");
    return 1;
}
catch (Exception e) when (e is InvalidDataException or IOException)
{
    Console.WriteLine($"沒有完成：{e.Message}");
    return 1;
}

void Show()
{
    using var device = DescriptorStore.OpenDevice();
    var current = DescriptorStore.Read(device);
    var state = PatchPlan.GetState(current);
    Console.WriteLine($"狀態：{state switch { PatchPlan.State.Original => "未修改", PatchPlan.State.Extended => "已修改", _ => "只修改了一部分，請執行 restore" }}");
    var after = state == PatchPlan.State.Original ? PatchPlan.Apply(current, HidDescriptor.MaxFingers) : null;
    foreach (var (name, record) in current)
    {
        Print($"{name} 目前", record);
        if (after != null) Print($"{name} 修改後", after[name]);
    }
    Console.WriteLine("沒有寫入任何東西。");
}

int? Fingers() => args.Length < 2 ? HidDescriptor.MaxFingers
    : int.TryParse(args[1], out int n) && n is >= 1 and <= HidDescriptor.MaxFingers ? n : null;

int Apply(int fingers)
{
    using var device = DescriptorStore.OpenDevice();
    var current = DescriptorStore.Read(device);
    var changes = PatchPlan.Apply(current, fingers);
    foreach (var (name, record) in changes) Print($"{name} 修改後", record);
    if (!Confirm($"將備份到 {DescriptorStore.BackupFile}，並修改上列 {changes.Count} 筆登錄檔資料。")) return 1;

    DescriptorStore.Apply(device, current, changes);
    Console.WriteLine("已套用。請把觸控板關機再開機；如果沒有變化，請重新啟動電腦，再執行 TrackpadProbe。\n要復原請執行 restore，或移除觸控板後重新配對。");
    return 0;
}

int Restore()
{
    using var device = DescriptorStore.OpenDevice();
    var current = DescriptorStore.Read(device);
    var changes = DescriptorStore.PlanRestore(current);
    if (changes.Count == 0) { Console.WriteLine("目前沒有修改，不需要還原。"); return 0; }
    if (!Confirm($"將從備份還原 {changes.Count} 筆登錄檔資料。")) return 1;
    DescriptorStore.Write(device, changes);
    Console.WriteLine("已還原。請把觸控板關機再開機，或重新啟動電腦。");
    return 0;
}

void Print(string title, byte[] record)
{
    var descriptor = SdpRecord.FindDescriptor(record)!;
    var (fingers, battery) = HidDescriptor.Describe(descriptor);
    Console.WriteLine($"\n{title}：記錄 {record.Length} 位元組，描述 {descriptor.Length} 位元組");
    Console.WriteLine($"  宣告手指數：{fingers}（0 = 未修改）；可讀電量：{(battery ? "是" : "否")}；報告 ID：{string.Join(" ", HidDescriptor.ReportIds(descriptor).Select(id => id.ToString("X2")))}");
    Console.WriteLine($"  {Convert.ToHexString(descriptor)}");
}

bool Confirm(string what)
{
    Console.Write($"\n{what}\n輸入 Y 再按 Enter 繼續，其他鍵取消：");
    if (string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase)) return true;
    Console.WriteLine("已取消，沒有修改。");
    return false;
}
