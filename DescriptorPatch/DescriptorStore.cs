using Microsoft.Win32;

namespace DescriptorPatch;

/// <summary>The trackpad's descriptors in the Bluetooth cache of this computer, and their backup.</summary>
public static class DescriptorStore
{
    private const string DevicesKey = @"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices";

    public static string BackupFile { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TrackpadProbe", "descriptor-backup.txt");

    public static RegistryKey OpenDevice() => FindDevice() ?? throw new InvalidDataException(Tr("descriptor.notPaired"));

    /// <summary>Null when no first-generation trackpad is paired.</summary>
    public static RegistryKey? FindDevice()
    {
        using var devices = Registry.LocalMachine.OpenSubKey(DevicesKey) ?? throw new InvalidDataException(Tr("descriptor.noBluetooth"));
        var matches = devices.GetSubKeyNames().Where(name =>
        {
            using var key = devices.OpenSubKey(name);
            return key?.GetValue("VID") is 0x05AC or 0x004C && key.GetValue("PID") is 0x030E;
        }).ToList();
        if (matches.Count == 0) return null;
        if (matches.Count > 1) throw new InvalidDataException(Tr("descriptor.several", matches.Count));
        return devices.OpenSubKey(matches[0]);
    }

    public static Dictionary<string, byte[]> Read(RegistryKey device)
    {
        var records = new Dictionary<string, byte[]>();
        foreach (var cache in new[] { "CachedServices", "DynamicCachedServices" })
        {
            using var key = device.OpenSubKey(cache);
            if (key == null) continue;
            foreach (var name in key.GetValueNames())
                if (key.GetValue(name) is byte[] record && SdpRecord.FindDescriptor(record) != null) records.Add($@"{cache}\{name}", record);
        }
        return records;
    }

    /// <summary>Backs up the originals, then writes. A failed write is undone.</summary>
    public static void Apply(RegistryKey device, Dictionary<string, byte[]> current, Dictionary<string, byte[]> changes)
    {
        SaveBackup(PatchPlan.Originals(current));
        try { Write(device, changes); }
        catch { Write(device, current); throw; }
    }

    /// <summary>What a restore would write; empty when nothing was changed.</summary>
    public static Dictionary<string, byte[]> PlanRestore(Dictionary<string, byte[]> current)
    {
        if (PatchPlan.GetState(current) == PatchPlan.State.Original) return new();
        if (!File.Exists(BackupFile)) throw new InvalidDataException(Tr("descriptor.noBackup", BackupFile));
        return PatchPlan.Restore(current, PatchPlan.ReadBackup(File.ReadAllText(BackupFile)));
    }

    public static void Write(RegistryKey device, Dictionary<string, byte[]> records)
    {
        foreach (var (path, record) in records)
        {
            var parts = path.Split('\\');
            using var key = device.OpenSubKey(parts[0], true) ?? throw new InvalidDataException(Tr("descriptor.missing", parts[0]));
            key.SetValue(parts[1], record, RegistryValueKind.Binary);
            if (key.GetValue(parts[1]) is not byte[] written || !written.AsSpan().SequenceEqual(record)) throw new IOException(Tr("descriptor.notWritten", path));
        }
    }

    private static void SaveBackup(Dictionary<string, byte[]> records)
    {
        string text = PatchPlan.WriteBackup(records);
        Directory.CreateDirectory(Path.GetDirectoryName(BackupFile)!);
        if (File.Exists(BackupFile))
        {
            if (File.ReadAllText(BackupFile) == text) return;
            File.Move(BackupFile, $"{BackupFile}.{DateTime.Now:yyyyMMdd-HHmmss}.old");
        }
        File.WriteAllText(BackupFile, text);
        if (File.ReadAllText(BackupFile) != text) throw new IOException(Tr("descriptor.backupNotWritten"));
    }
}
