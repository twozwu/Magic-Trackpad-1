namespace DescriptorPatch;

/// <summary>Adds the undeclared multi-touch reports to the trackpad's HID report descriptor.</summary>
public static class HidDescriptor
{
    public const int MaxFingers = 11;

    // Feature 0x47, battery strength 0..100, exactly as the trackpad declares it in its mouse collection.
    // Windows keeps programs out of mouse collections, so the item is moved to ours; an id may appear only once.
    private static readonly byte[] Battery = { 0x05, 0x06, 0x09, 0x20, 0x85, 0x47, 0x15, 0x00, 0x25, 0x64, 0x75, 0x08, 0x95, 0x01, 0xB1, 0xA2 };
    // What follows it there. These items set every value they use, so nothing depends on the moved ones.
    private static readonly byte[] AfterBattery = { 0x06, 0x02, 0xFF, 0x09, 0x55, 0x85, 0x55, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x40 };

    /// <summary>
    /// A separate vendor-defined collection, so Windows exposes it apart from the mouse.
    /// HID declares one fixed length per report, but the trackpad sends 4 + 9 * fingers bytes.
    /// </summary>
    public static byte[] Extension(int fingers, bool battery = false)
    {
        if (fingers is < 1 or > MaxFingers) throw new ArgumentOutOfRangeException(nameof(fingers));
        byte touch = (byte)(3 + 9 * fingers);          // report 0x28 without its id
        byte twoFrames = (byte)(1 + 2 * (1 + touch));  // report 0xF7: length byte and two 0x28 reports
        var items = new byte[]
        {
            0x06, 0x00, 0xFF,              // Usage Page (vendor 0xFF00)
            0x09, 0x01,                    // Usage 1
            0xA1, 0x01,                    // Collection (Application)
            0x15, 0x00, 0x26, 0xFF, 0x00,  //   Logical 0..255
            0x75, 0x08,                    //   Report Size 8
            0x85, 0x28, 0x09, 0x01, 0x95, touch, 0x81, 0x02,      // Input 0x28
            0x85, 0xF7, 0x09, 0x01, 0x95, twoFrames, 0x81, 0x02,  // Input 0xF7
            0x85, 0xD7, 0x09, 0x01, 0x95, 0x01, 0xB1, 0x02,       // Feature 0xD7
        };
        return items.Concat(battery ? Battery : Array.Empty<byte>()).Append((byte)0xC0).ToArray();
    }

    /// <summary>The finger count our extension was made for (0 when not extended) and whether it holds the battery report.</summary>
    public static (int Fingers, bool Battery) Describe(ReadOnlySpan<byte> descriptor)
    {
        for (int fingers = 1; fingers <= MaxFingers; fingers++)
        {
            if (descriptor.EndsWith(Extension(fingers, true))) return (fingers, true);
            if (descriptor.EndsWith(Extension(fingers))) return (fingers, false);
        }
        return (0, false);
    }

    public static bool IsExtended(ReadOnlySpan<byte> descriptor) => Describe(descriptor).Fingers > 0;

    /// <summary>True when the battery report is where a first-generation trackpad has it.</summary>
    public static bool CanMoveBattery(byte[] descriptor) => Find(descriptor, Battery.Concat(AfterBattery).ToArray()) >= 0;

    /// <summary>Undoes our change, if there is one.</summary>
    public static byte[] Strip(byte[] descriptor)
    {
        var (fingers, battery) = Describe(descriptor);
        if (fingers == 0) return descriptor;
        var original = descriptor[..^Extension(fingers, battery).Length];
        if (!battery) return original;
        int at = Find(original, AfterBattery);
        if (at < 0) throw new InvalidDataException(Tr("descriptor.noBatteryPlace"));
        return original[..at].Concat(Battery).Concat(original[at..]).ToArray();
    }

    public static byte[] Extend(byte[] descriptor, int fingers, bool battery = false)
    {
        if (IsExtended(descriptor)) throw new InvalidDataException(Tr("descriptor.alreadyChanged"));
        var clash = ReportIds(descriptor).Intersect(new byte[] { 0x28, 0xF7, 0xD7 }).ToList();
        if (clash.Count > 0) throw new InvalidDataException(Tr("descriptor.alreadyDeclared", clash[0].ToString("X2")));
        if (battery)
        {
            int at = Find(descriptor, Battery.Concat(AfterBattery).ToArray());
            if (at < 0) throw new InvalidDataException(Tr("descriptor.noBattery"));
            descriptor = descriptor[..at].Concat(descriptor[(at + Battery.Length)..]).ToArray();
        }
        return descriptor.Concat(Extension(fingers, battery)).ToArray();
    }

    /// <summary>Position of the only occurrence, or -1 when there is none or more than one.</summary>
    private static int Find(ReadOnlySpan<byte> data, ReadOnlySpan<byte> part)
    {
        int at = data.IndexOf(part);
        return at >= 0 && data[(at + 1)..].IndexOf(part) < 0 ? at : -1;
    }

    /// <summary>Walks every item, so a damaged or unbalanced descriptor is rejected.</summary>
    public static List<byte> ReportIds(ReadOnlySpan<byte> descriptor)
    {
        var ids = new List<byte>();
        int depth = 0, collections = 0;
        for (int at = 0; at < descriptor.Length;)
        {
            byte prefix = descriptor[at];
            if (prefix == 0xFE) throw new InvalidDataException(Tr("descriptor.longItem"));
            int size = (prefix & 3) == 3 ? 4 : prefix & 3;
            if (at + 1 + size > descriptor.Length) throw new InvalidDataException(Tr("descriptor.incomplete"));
            switch (prefix & 0xFC)
            {
                case 0x84 when size == 1: ids.Add(descriptor[at + 1]); break;
                case 0xA0: depth++; collections++; break;
                case 0xC0 when --depth < 0: throw new InvalidDataException(Tr("descriptor.collections"));
            }
            at += 1 + size;
        }
        if (depth != 0 || collections == 0) throw new InvalidDataException(Tr("descriptor.collections"));
        return ids;
    }
}
