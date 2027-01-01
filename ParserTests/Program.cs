using System.Runtime.InteropServices;
using TrackpadProbe;
int failed = 0;
void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}"); if (!ok) failed++; }
byte[] F(int id, int x, int y, byte state)
{
    uint p = (uint)(x & 0x1FFF) | (uint)(-y & 0x1FFF) << 13;
    return new byte[] { (byte)p, (byte)(p >> 8), (byte)(p >> 16), (byte)(p >> 24), 10, 9, (byte)((id & 3) << 6 | 5), (byte)(id >> 2), state };
}
byte[] R(params byte[][] f) => new byte[] { 0x28, 0, 0, 0 }.Concat(f.SelectMany(b => b)).ToArray();
var a = F(1, -2909, 2456, 0x40); var b = F(14, 3167, -2565, 0x30);
var two = TouchReport.Parse(R(a, b));
Check("two fingers", two.Count == 1 && two[0].SequenceEqual(new[] { new Finger(1, -2909, 2456, true), new Finger(14, 3167, -2565, true) }));
Check("lifted finger ignored", TouchReport.Parse(R(a, F(2, 5, 5, 0)))[0].Count == 1);
Check("zero padding ignored", TouchReport.Parse(R(a).Concat(new byte[30]).ToArray())[0].Count == 1);
Check("empty frame", TouchReport.Parse(R())[0].Count == 0);
var r1 = R(a); var r2 = R(a, b);
var dbl = TouchReport.Parse(new byte[] { 0xF7, (byte)r1.Length }.Concat(r1).Concat(r2).ToArray());
Check("double report", dbl.Count == 2 && dbl[0].Count == 1 && dbl[1].Count == 2);
Check("bad double length", TouchReport.Parse(new byte[] { 0xF7, 200, 0x28 }).Count == 0);
Check("other report", TouchReport.Parse(new byte[] { 0x10, 0, 1, 2, 3 }).Count == 0);
Check("short input", TouchReport.Parse(new byte[] { 0x28 }).Count == 0);
// Independent check against the shift expressions documented by the public Linux driver.
var rng = new Random(1); bool same = true;
for (int n = 0; n < 20000; n++)
{
    var t = new byte[9]; rng.NextBytes(t); t[8] |= 0x10;
    var g = TouchReport.Parse(R(t))[0][0];
    same &= g.X == (t[1] << 27 | t[0] << 19) >> 19 && g.Y == -((t[3] << 30 | t[2] << 22 | t[1] << 14) >> 19) && g.Id == ((t[7] << 2 | t[6] >> 6) & 0xF);
}
Check("20000 random fingers match reference math", same);

// Hand-computed bytes, so a mistake shared by F() and the decoder cannot hide.
var golden = TouchReport.Parse(new byte[]
{
    0x28, 0, 0, 0,
    0x01, 0xE0, 0xFF, 0x03, 10, 9, 0x40, 0x00, 0x40,  // id 1, x 1, raw y -1
    0x00, 0xF0, 0xFF, 0x01, 10, 9, 0x80, 0x03, 0x30,  // id 14, x -4096, raw y 4095
});
Check("golden bytes", golden.Count == 1 && golden[0].SequenceEqual(new[] { new Finger(1, 1, 1, true), new Finger(14, -4096, -4095, true) }));

// Consecutive reports captured from a real trackpad: one slowly moving finger, zero padded by Windows.
// Expected values were decoded by hand from the bytes.
var captured = new[]
{
    ("284C12012083D8132026C58032000000000000000000000000000000", new Finger(3, 800, 316, true)),
    ("287812011FA3D8172124C58042000000000000000000000000000000", new Finger(3, 799, 315, true)),
    ("28A412011FC3D81B2123C58042000000000000000000000000000000", new Finger(3, 799, 314, true)),
};
Check("captured one-finger reports", captured.All(c => TouchReport.Parse(Convert.FromHexString(c.Item1)) is [[var f]] && f == c.Item2));
// Double reports captured from three moving fingers through the padding filter, without the padding.
var capturedDouble = new[]
{
    "F71F28141C012BDF8DBB220F048144D9E1713F040E438145FA1B6FE3171D83814328401C01D6FE8FFF1A0E048144862175A72414438145C73B6EC71520848143",
    "F71F286C1C01AEDE913B1E110481446241780B2117438145837B6ECF172184814328981C0175DE949B1F140481441D817ED319184481454C9B6FF31922848143",
    "F71F28C41C013DBE98171E1C048144FC208367121543814528FB701F172184814328F01C01059E9DB33E28040144CE008A430C12438145E07A736F141D848143",
}.SelectMany(h => TouchReport.Parse(Convert.FromHexString(h).Concat(new byte[144]).ToArray())).ToList();
Check("captured double reports: same three fingers in all six frames", capturedDouble.Count == 6 && capturedDouble.All(f => f.Select(x => x.Id).SequenceEqual(new[] { 4, 5, 6 })));
Check("captured double reports: every finger moves smoothly", capturedDouble.Zip(capturedDouble.Skip(1)).All(p =>
    p.First.Zip(p.Second).All(f => Math.Abs(f.First.X - f.Second.X) < 200 && Math.Abs(f.First.Y - f.Second.Y) < 200)));
foreach (var frame in capturedDouble) Console.WriteLine("  " + string.Join("  ", frame.Select(f => $"{f.Id}:({f.X},{f.Y})")));

// Finger state, id and count
Check("only the high nibble of state means down", Enumerable.Range(0, 256).All(s => TouchReport.Parse(R(F(1, 0, 0, (byte)s)))[0].Count == (s >= 0x10 ? 1 : 0)));
Check("all 16 ids", Enumerable.Range(0, 16).All(id => TouchReport.Parse(R(F(id, 0, 0, 0x40)))[0][0].Id == id));
Check("coordinate limits", TouchReport.Parse(R(F(1, 4095, 4096, 0x40), F(2, -4096, -4095, 0x40)))[0]
    .SequenceEqual(new[] { new Finger(1, 4095, 4096, true), new Finger(2, -4096, -4095, true) }));
var ten = TouchReport.Parse(R(Enumerable.Range(0, 10).Select(i => F(i, i * 100, -i * 100, 0x40)).ToArray()));
Check("ten fingers keep order", ten[0].Select(f => (f.Id, f.X, f.Y)).SequenceEqual(Enumerable.Range(0, 10).Select(i => (i, i * 100, -i * 100))));
Check("lifted finger between two others", TouchReport.Parse(R(a, F(2, 5, 5, 0), b))[0].Select(f => f.Id).SequenceEqual(new[] { 1, 14 }));

// Truncated and malformed reports
Check("empty input", TouchReport.Parse(ReadOnlySpan<byte>.Empty).Count == 0);
Check("header cut short", TouchReport.Parse(new byte[] { 0x28, 0, 0 }).Count == 0);
Check("finger cut short is dropped", Enumerable.Range(0, 9).All(n => TouchReport.Parse(R(a, b[..n]))[0].Count == 1));

// Double reports
byte[] D(int length, params byte[][] parts) => new byte[] { 0xF7, (byte)length }.Concat(parts.SelectMany(p => p)).ToArray();
int[] Counts(byte[] report) => TouchReport.Parse(report).Select(f => f.Count).ToArray();
Check("double: padded second half", Counts(D(r1.Length, r1, r2, new byte[40])).SequenceEqual(new[] { 1, 2 }));
Check("double: first half empty", Counts(D(0, r2)).SequenceEqual(new[] { 2 }));
Check("double: second half missing", Counts(D(r1.Length, r1)).SequenceEqual(new[] { 1 }));
Check("double: first half is another report", Counts(D(4, new byte[] { 0x10, 0, 0, 0 }, r2)).SequenceEqual(new[] { 2 }));
Check("double: length one too long", Counts(D(r1.Length + 1, r1)).Length == 0);

// Arbitrary input must never throw or produce out-of-range values.
string? fuzzError = null;
for (int n = 0; n < 50000 && fuzzError == null; n++)
{
    var t = new byte[rng.Next(0, 100)]; rng.NextBytes(t);
    if (t.Length > 0) t[0] = n % 2 == 0 ? TouchReport.SingleId : TouchReport.DoubleId;
    if (t.Length > 2 && n % 2 == 1) { t[1] = (byte)rng.Next(0, t.Length); t[2] = TouchReport.SingleId; }
    try
    {
        var frames = TouchReport.Parse(t);
        if (frames.Count > 2 || frames.SelectMany(f => f).Any(f => !f.Down || f.Id is < 0 or > 15 || f.X is < -4096 or > 4095 || f.Y is < -4095 or > 4096))
            fuzzError = Convert.ToHexString(t);
    }
    catch (Exception e) { fuzzError = $"{e.GetType().Name} {Convert.ToHexString(t)}"; }
}
Check($"50000 fuzzed reports {fuzzError}".TrimEnd(), fuzzError == null);

// Listener totals
var listener = new Listener();
listener.Record("test", ReadOnlySpan<byte>.Empty);
listener.Record("test", new byte[] { 0x10, 0, 1, 2, 3 });
listener.Record("test", R());
Check("listener: no touch yet", listener.TouchFrames == 0 && listener.MaxFingers == 0);
listener.Record("test", D(r1.Length, r1, r2));
Check("listener: double report is two frames", listener.TouchFrames == 2 && listener.MaxFingers == 2);
listener.Record("test", r1);
Check("listener: maximum is kept", listener.TouchFrames == 3 && listener.MaxFingers == 2);

// Device matching
HidCollection Device(int vendor, int product) => new("", (ushort)vendor, (ushort)product, default, "");
Check("first-generation trackpad, both Apple vendor ids", Device(0x05AC, 0x030E).IsFirstGenTrackpad && Device(0x004C, 0x030E).IsFirstGenTrackpad);
Check("other Apple product", Device(0x05AC, 0x0265) is { IsApple: true, IsFirstGenTrackpad: false });
Check("same product id, other vendor", Device(0x046D, 0x030E) is { IsApple: false, IsFirstGenTrackpad: false });

// Native layouts: a wrong size makes Windows calls fail or return shifted data.
Check("HIDD_ATTRIBUTES size", Marshal.SizeOf<Native.HidAttributes>() == 12);
Check("HIDP_CAPS size", Marshal.SizeOf<Native.HidCaps>() == 64);
if (IntPtr.Size == 8)
{
    Check("RAWINPUTDEVICE size", Marshal.SizeOf<Native.RawInputDevice>() == 16);
    Check("RAWINPUTHEADER size", Marshal.SizeOf<Native.RawInputHeader>() == 24);
    Check("MSG size", Marshal.SizeOf<Native.Msg>() == 48);
}

// Descriptor patch
DescriptorTests.Run(Check);
GestureTests.Run(Check);
TrayTests.Run(Check);
WindowTests.Run(Check);
DriverInfTests.Run(Check);
LanguageTests.Run(Check);
UpdateTests.Run(Check);

Console.WriteLine(failed == 0 ? "All passed." : $"{failed} failed.");
return failed;
