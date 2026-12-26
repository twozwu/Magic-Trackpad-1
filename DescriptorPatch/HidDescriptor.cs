namespace DescriptorPatch;

/// <summary>Adds the undeclared multi-touch reports to the trackpad's HID report descriptor.</summary>
public static class HidDescriptor
{
    public const int MaxFingers = 11;

    /// <summary>
    /// A separate vendor-defined collection, so Windows exposes it apart from the mouse.
    /// HID declares one fixed length per report, but the trackpad sends 4 + 9 * fingers bytes.
    /// </summary>
    public static byte[] Extension(int fingers)
    {
        if (fingers is < 1 or > MaxFingers) throw new ArgumentOutOfRangeException(nameof(fingers));
        byte touch = (byte)(3 + 9 * fingers);          // report 0x28 without its id
        byte twoFrames = (byte)(1 + 2 * (1 + touch));  // report 0xF7: length byte and two 0x28 reports
        return new byte[]
        {
            0x06, 0x00, 0xFF,              // Usage Page (vendor 0xFF00)
            0x09, 0x01,                    // Usage 1
            0xA1, 0x01,                    // Collection (Application)
            0x15, 0x00, 0x26, 0xFF, 0x00,  //   Logical 0..255
            0x75, 0x08,                    //   Report Size 8
            0x85, 0x28, 0x09, 0x01, 0x95, touch, 0x81, 0x02,      // Input 0x28
            0x85, 0xF7, 0x09, 0x01, 0x95, twoFrames, 0x81, 0x02,  // Input 0xF7
            0x85, 0xD7, 0x09, 0x01, 0x95, 0x01, 0xB1, 0x02,       // Feature 0xD7
            0xC0,
        };
    }

    /// <summary>The finger count our extension was made for, or 0 when the descriptor is not extended.</summary>
    public static int ExtendedFingers(ReadOnlySpan<byte> descriptor)
    {
        for (int fingers = 1; fingers <= MaxFingers; fingers++)
            if (descriptor.EndsWith(Extension(fingers))) return fingers;
        return 0;
    }

    public static bool IsExtended(ReadOnlySpan<byte> descriptor) => ExtendedFingers(descriptor) > 0;

    /// <summary>Removes our extension, if there is one.</summary>
    public static byte[] Strip(byte[] descriptor) =>
        IsExtended(descriptor) ? descriptor[..^Extension(1).Length] : descriptor;

    public static byte[] Extend(byte[] descriptor, int fingers)
    {
        if (IsExtended(descriptor)) throw new InvalidDataException("描述已經修改過。");
        var clash = ReportIds(descriptor).Intersect(new byte[] { 0x28, 0xF7, 0xD7 }).ToList();
        if (clash.Count > 0) throw new InvalidDataException($"描述已宣告報告 0x{clash[0]:X2}，不需要或不適合修改。");
        return descriptor.Concat(Extension(fingers)).ToArray();
    }

    /// <summary>Walks every item, so a damaged or unbalanced descriptor is rejected.</summary>
    public static List<byte> ReportIds(ReadOnlySpan<byte> descriptor)
    {
        var ids = new List<byte>();
        int depth = 0, collections = 0;
        for (int at = 0; at < descriptor.Length;)
        {
            byte prefix = descriptor[at];
            if (prefix == 0xFE) throw new InvalidDataException("不支援 HID long item。");
            int size = (prefix & 3) == 3 ? 4 : prefix & 3;
            if (at + 1 + size > descriptor.Length) throw new InvalidDataException("HID 描述不完整。");
            switch (prefix & 0xFC)
            {
                case 0x84 when size == 1: ids.Add(descriptor[at + 1]); break;
                case 0xA0: depth++; collections++; break;
                case 0xC0 when --depth < 0: throw new InvalidDataException("HID 描述的 Collection 不成對。");
            }
            at += 1 + size;
        }
        if (depth != 0 || collections == 0) throw new InvalidDataException("HID 描述的 Collection 不成對。");
        return ids;
    }
}
