namespace DescriptorPatch;

/// <summary>Decides what to write, without touching the registry. Keys look like "CachedServices\00010000".</summary>
public static class PatchPlan
{
    public enum State { Original, Extended, Mixed }

    public static State GetState(IReadOnlyDictionary<string, byte[]> current)
    {
        if (current.Count == 0) throw new InvalidDataException(Tr("descriptor.none"));
        int extended = current.Values.Count(r => HidDescriptor.IsExtended(SdpRecord.FindDescriptor(r)));
        return extended == 0 ? State.Original : extended == current.Count ? State.Extended : State.Mixed;
    }

    /// <summary>The records without our change; this is what gets backed up.</summary>
    public static Dictionary<string, byte[]> Originals(IReadOnlyDictionary<string, byte[]> current) =>
        current.ToDictionary(p => p.Key, p => SdpRecord.ReplaceDescriptor(p.Value, HidDescriptor.Strip));

    /// <summary>Also switches an already extended record to another finger count or an older one to the battery version.</summary>
    public static Dictionary<string, byte[]> Apply(IReadOnlyDictionary<string, byte[]> current, int fingers)
    {
        if (GetState(current) == State.Mixed) throw new InvalidDataException(Tr("descriptor.partly"));
        return Originals(current).ToDictionary(p => p.Key, p => SdpRecord.ReplaceDescriptor(p.Value, d => HidDescriptor.Extend(d, fingers, HidDescriptor.CanMoveBattery(d))));
    }

    /// <summary>Only undoes our own change; anything else means Windows has a newer record.</summary>
    public static Dictionary<string, byte[]> Restore(IReadOnlyDictionary<string, byte[]> current, IReadOnlyDictionary<string, byte[]> backup)
    {
        var changes = new Dictionary<string, byte[]>();
        foreach (var (name, now) in current)
        {
            var (fingers, battery) = HidDescriptor.Describe(SdpRecord.FindDescriptor(now));
            if (fingers == 0) continue;
            if (!backup.TryGetValue(name, out var original)) throw new InvalidDataException(Tr("descriptor.notInBackup", name));
            if (!SdpRecord.ReplaceDescriptor(original, d => HidDescriptor.Extend(d, fingers, battery)).AsSpan().SequenceEqual(now))
                throw new InvalidDataException(Tr("descriptor.backupDiffers", name));
            changes[name] = original;
        }
        return changes;
    }

    public static string WriteBackup(IReadOnlyDictionary<string, byte[]> records) =>
        string.Concat(records.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={Convert.ToHexString(p.Value)}\n"));

    public static Dictionary<string, byte[]> ReadBackup(string text)
    {
        var records = new Dictionary<string, byte[]>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int split = line.IndexOf('=');
            if (split <= 0) throw new InvalidDataException(Tr("descriptor.backupDamaged"));
            try { records.Add(line[..split], Convert.FromHexString(line[(split + 1)..])); }
            catch (Exception e) when (e is FormatException or ArgumentException) { throw new InvalidDataException(Tr("descriptor.backupDamaged"), e); }
        }
        return records;
    }
}
