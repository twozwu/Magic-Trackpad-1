using System.Buffers.Binary;

namespace DescriptorPatch;

/// <summary>Finds and replaces the HID report descriptor inside a Bluetooth SDP record.</summary>
public static class SdpRecord
{
    private const int UnsignedInt = 1, Text = 4, Sequence = 6;
    private const int HidDescriptorList = 0x0206;
    private const byte ReportDescriptor = 0x22;

    private readonly record struct Element(int Type, int SizeIndex, byte[] Body, byte[] Raw);

    /// <summary>The report descriptor, or null when the record is for another service.</summary>
    public static byte[]? FindDescriptor(byte[] record)
    {
        byte[]? found = null;
        Rewrite(record, d => found = d);
        return found;
    }

    public static byte[] ReplaceDescriptor(byte[] record, Func<byte[], byte[]> change)
    {
        int count = 0;
        var result = Rewrite(record, d => { count++; return change(d); });
        if (count != 1) throw new InvalidDataException(Tr("sdp.count", count));
        return result;
    }

    private static byte[] Rewrite(byte[] record, Func<byte[], byte[]> change)
    {
        var top = Read(record);
        if (top.Count != 1 || top[0].Type != Sequence) throw new InvalidDataException(Tr("sdp.format"));
        var attributes = Read(top[0].Body);
        if (attributes.Count % 2 != 0) throw new InvalidDataException(Tr("sdp.pairs"));

        for (int i = 0; i < attributes.Count; i += 2)
        {
            var id = attributes[i];
            if (id.Type != UnsignedInt || id.Body.Length != 2) throw new InvalidDataException(Tr("sdp.attribute"));
            if (BinaryPrimitives.ReadUInt16BigEndian(id.Body) != HidDescriptorList) continue;
            attributes[i + 1] = RewriteChildren(attributes[i + 1], entry => RewriteEntry(entry, change));
        }
        return Pack(top[0], attributes).Raw;
    }

    private static Element RewriteEntry(Element entry, Func<byte[], byte[]> change)
    {
        if (entry.Type != Sequence) throw new InvalidDataException(Tr("descriptor.list"));
        var parts = Read(entry.Body);
        if (parts.Count != 2 || parts[0].Type != UnsignedInt || parts[0].Body.Length != 1 || parts[1].Type != Text)
            throw new InvalidDataException(Tr("descriptor.list"));
        if (parts[0].Body[0] != ReportDescriptor) return entry;
        parts[1] = Pack(parts[1], change(parts[1].Body));
        return Pack(entry, parts);
    }

    private static Element RewriteChildren(Element parent, Func<Element, Element> change)
    {
        if (parent.Type != Sequence) throw new InvalidDataException(Tr("descriptor.list"));
        return Pack(parent, Read(parent.Body).Select(change).ToList());
    }

    private static List<Element> Read(ReadOnlySpan<byte> data)
    {
        var elements = new List<Element>();
        while (!data.IsEmpty)
        {
            int type = data[0] >> 3, index = data[0] & 7;
            int prefix = index switch { 5 => 1, 6 => 2, 7 => 4, _ => 0 };
            if (data.Length < 1 + prefix) throw new InvalidDataException(Tr("sdp.incomplete"));
            long length = index switch
            {
                5 => data[1],
                6 => BinaryPrimitives.ReadUInt16BigEndian(data[1..]),
                7 => BinaryPrimitives.ReadUInt32BigEndian(data[1..]),
                _ => type == 0 ? 0 : 1 << index,
            };
            if (length > data.Length - 1 - prefix) throw new InvalidDataException(Tr("sdp.incomplete"));
            int total = 1 + prefix + (int)length;
            elements.Add(new Element(type, index, data[(1 + prefix)..total].ToArray(), data[..total].ToArray()));
            data = data[total..];
        }
        return elements;
    }

    private static Element Pack(Element original, List<Element> children) =>
        Pack(original, children.SelectMany(c => c.Raw).ToArray());

    /// <summary>Keeps the original width of the length field unless the new body needs a wider one.</summary>
    private static Element Pack(Element original, byte[] body)
    {
        if (original.SizeIndex < 5) throw new InvalidDataException(Tr("sdp.noLength"));
        int index = Math.Max(original.SizeIndex, body.Length <= 0xFF ? 5 : body.Length <= 0xFFFF ? 6 : 7);
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, body.Length);
        var header = new[] { (byte)(original.Type << 3 | index) };
        var raw = header.Concat(length[(4 - (1 << (index - 5)))..]).Concat(body).ToArray();
        return new Element(original.Type, index, body, raw);
    }
}
