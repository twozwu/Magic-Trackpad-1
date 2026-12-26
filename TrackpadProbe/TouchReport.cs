namespace TrackpadProbe;

/// <summary>One finger. Coordinates are signed 13-bit device units; Y grows toward the user, like on a screen.</summary>
public readonly record struct Finger(int Id, int X, int Y, bool Down);

/// <summary>One touch report: the physical click, the fingers that are down, and the trackpad's own clock.</summary>
/// <param name="Time">Milliseconds; wraps around after 22 bits, so compare with <see cref="Since"/>.</param>
public sealed record TouchFrame(bool Pressed, List<Finger> Fingers, int Time = 0)
{
    public int Since(int earlier) => (Time - earlier) & 0x3FFFFF;
}

/// <summary>Decoder for the first-generation Magic Trackpad multi-touch reports.</summary>
public static class TouchReport
{
    public const byte SingleId = 0x28;
    public const byte DoubleId = 0xF7;
    private const int Header = 4;
    private const int FingerSize = 9;

    /// <summary>Returns the fingers of each touch report found (a double report holds two).</summary>
    public static List<List<Finger>> Parse(ReadOnlySpan<byte> report) => ParseFrames(report).ConvertAll(f => f.Fingers);

    public static List<TouchFrame> ParseFrames(ReadOnlySpan<byte> report)
    {
        var frames = new List<TouchFrame>();
        if (report.Length < 2) return frames;

        if (report[0] == DoubleId)
        {
            int firstLength = report[1];
            var rest = report[2..];
            if (firstLength > rest.Length) return frames;
            AddSingle(rest[..firstLength], frames);
            AddSingle(rest[firstLength..], frames);
        }
        else
        {
            AddSingle(report, frames);
        }
        return frames;
    }

    private static void AddSingle(ReadOnlySpan<byte> report, List<TouchFrame> frames)
    {
        if (report.Length < Header || report[0] != SingleId) return;

        // Windows can pad a report to a fixed length, so padding shows up as fingers that are not down.
        var fingers = new List<Finger>();
        for (int at = Header; at + FingerSize <= report.Length; at += FingerSize)
        {
            var finger = ReadFinger(report.Slice(at, FingerSize));
            if (finger.Down) fingers.Add(finger);
        }
        frames.Add(new TouchFrame((report[1] & 1) != 0, fingers, report[1] >> 2 | report[2] << 6 | report[3] << 14));
    }

    private static Finger ReadFinger(ReadOnlySpan<byte> f)
    {
        uint position = (uint)(f[0] | f[1] << 8 | f[2] << 16 | f[3] << 24);
        int x = Signed13(position);
        int y = -Signed13(position >> 13);
        int id = (f[6] >> 6 | f[7] << 2) & 0xF;
        return new Finger(id, x, y, (f[8] & 0xF0) != 0);
    }

    private static int Signed13(uint value)
    {
        int v = (int)(value & 0x1FFF);
        return (v & 0x1000) != 0 ? v - 0x2000 : v;
    }
}
