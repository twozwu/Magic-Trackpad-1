using DescriptorPatch;

internal static class DescriptorTests
{
    // The record Windows cached for a real first-generation Magic Trackpad.
    private static readonly byte[] Record = Convert.FromHexString(
        "36016C0900000A000100000900013503191124090004350D35061901000900113503190011090005350319100209000635" +
        "0909656E09006A0901000900093508350619112409010009000D350F350D3506190100090013350319001109010025174170706C" +
        "6520576972656C65737320547261636B70616409010125174170706C6520576972656C65737320547261636B706164090102250A" +
        "4170706C6520496E632E0902000900020902010901110902020894090203080009020428000902052801090206357A3578082225" +
        "7405010902A10185020509190129021500250195027501810295017506810305010901A1001581257F0930093175089502810" +
        "6C00506092085471500256475089501B1A20602FF09558555150026FF0075089540B1A2851315002501750195010601FF090A8102" +
        "0601FF090C8122750195068101C009020735083506090409090100090208280009020A280109020B09010009020C092580" +
        "09020D280109020E2801");

    private static bool Rejects(Action action)
    {
        try { action(); return false; }
        catch (InvalidDataException) { return true; }
    }

    private static byte[] Text(byte[] body) => new byte[] { 0x25, (byte)body.Length }.Concat(body).ToArray();
    private static byte[] Seq(params byte[][] parts) { var b = parts.SelectMany(p => p).ToArray(); return new byte[] { 0x35, (byte)b.Length }.Concat(b).ToArray(); }

    public static void Run(Action<string, bool> check)
    {
        var descriptor = SdpRecord.FindDescriptor(Record)!;
        check("sdp: record is complete", Record.Length == 367);
        check("sdp: finds the descriptor", descriptor.Length == 116 && descriptor[0] == 0x05 && descriptor[^1] == 0xC0);
        check("sdp: declared report ids", HidDescriptor.ReportIds(descriptor).SequenceEqual(new byte[] { 0x02, 0x47, 0x55, 0x13 }));
        check("sdp: unchanged descriptor gives identical bytes", SdpRecord.ReplaceDescriptor(Record, d => d).SequenceEqual(Record));

        var patched = SdpRecord.ReplaceDescriptor(Record, d => HidDescriptor.Extend(d, 11));
        int extra = HidDescriptor.Extension(11).Length;
        // Expected bytes built by hand: outer length, list, entry and text lengths grow; nothing else moves.
        int at = Convert.ToHexString(Record).IndexOf("090206357A3578082225") / 2;
        var expected = Record[..(at + 11 + 116)].Concat(HidDescriptor.Extension(11)).Concat(Record[(at + 11 + 116)..]).ToArray();
        int outer = 0x016C + extra;
        expected[1] = (byte)(outer >> 8); expected[2] = (byte)outer;
        expected[at + 4] += (byte)extra; expected[at + 6] += (byte)extra; expected[at + 10] += (byte)extra;
        check("patch: exact bytes", patched.SequenceEqual(expected));
        var after = SdpRecord.FindDescriptor(patched)!;
        check("patch: adds 28, F7 and D7", HidDescriptor.ReportIds(after).SequenceEqual(new byte[] { 0x02, 0x47, 0x55, 0x13, 0x28, 0xF7, 0xD7 }));
        check("patch: original descriptor is kept in front", after.AsSpan(0, 116).SequenceEqual(descriptor));
        check("patch: refuses to run twice", Rejects(() => HidDescriptor.Extend(after, 11)));
        check("patch: refuses an id already in use", Rejects(() => HidDescriptor.Extend(new byte[] { 0xA1, 0x01, 0x85, 0x28, 0xC0 }, 11)));

        var big = new byte[300];
        var wide = SdpRecord.ReplaceDescriptor(Record, _ => big);
        check("sdp: length fields widen past 255", SdpRecord.FindDescriptor(wide)!.SequenceEqual(big));

        var other = Seq(new byte[] { 0x09, 0x00, 0x00, 0x0A, 0, 1, 0, 1 });
        check("sdp: other service has no descriptor", SdpRecord.FindDescriptor(other) == null && Rejects(() => SdpRecord.ReplaceDescriptor(other, d => d)));
        var entry = Seq(new byte[] { 0x08, 0x22 }, Text(new byte[] { 0xA1, 0x01, 0xC0 }));
        check("sdp: two descriptors are refused", Rejects(() => SdpRecord.ReplaceDescriptor(Seq(new byte[] { 0x09, 0x02, 0x06 }, Seq(entry, entry)), d => d)));
        check("sdp: every truncation is refused", Enumerable.Range(0, Record.Length).All(n => Rejects(() => SdpRecord.FindDescriptor(Record[..n]))));
        check("hid: damaged descriptors are refused", new[] { "", "A101", "C0", "A10185", "A101C0C0", "FE0000" }.All(h => Rejects(() => HidDescriptor.ReportIds(Convert.FromHexString(h)))));

        const string a = @"CachedServices\00010000", b = @"DynamicCachedServices\00010000";
        var original = new Dictionary<string, byte[]> { [a] = Record, [b] = Record };
        var applied = PatchPlan.Apply(original, 11);
        var mixed = new Dictionary<string, byte[]> { [a] = patched, [b] = Record };
        bool Same(Dictionary<string, byte[]> x, Dictionary<string, byte[]> y) => x.Count == y.Count && x.All(p => y.TryGetValue(p.Key, out var v) && v.SequenceEqual(p.Value));
        check("plan: states", PatchPlan.GetState(original) == PatchPlan.State.Original && PatchPlan.GetState(applied) == PatchPlan.State.Extended && PatchPlan.GetState(mixed) == PatchPlan.State.Mixed);
        var backup = PatchPlan.ReadBackup(PatchPlan.WriteBackup(original));
        check("plan: backup round trip", Same(backup, original));
        check("plan: restore gives the original", Same(PatchPlan.Restore(applied, backup), original));
        check("plan: half-applied change only restores the changed value", PatchPlan.Restore(mixed, backup).Keys.SequenceEqual(new[] { a }));
        check("plan: apply refuses mixed", Rejects(() => PatchPlan.Apply(mixed, 11)));
        var foreign = Record.ToArray(); foreign[^1] ^= 1;
        check("plan: restore refuses a backup of another record", Rejects(() => PatchPlan.Restore(applied, new Dictionary<string, byte[]> { [a] = foreign, [b] = foreign })));
        check("plan: restore refuses a missing backup entry", Rejects(() => PatchPlan.Restore(applied, new Dictionary<string, byte[]>())));
        check("plan: damaged backup is refused", Rejects(() => PatchPlan.ReadBackup("x")) && Rejects(() => PatchPlan.ReadBackup("a=0G")) && Rejects(() => PatchPlan.ReadBackup("a=00\na=00")));
        check("plan: nothing found is refused", Rejects(() => PatchPlan.Apply(new Dictionary<string, byte[]>(), 11)));

        var one = PatchPlan.Apply(applied, 1);
        check("fingers: changing the count equals a fresh apply", Same(one, PatchPlan.Apply(original, 1)) && !Same(one, applied));
        check("fingers: backup of an extended record is the original", Same(PatchPlan.Originals(one), original) && Same(PatchPlan.Originals(original), original));
        check("fingers: restore works for every count", Enumerable.Range(1, 11).All(f => Same(PatchPlan.Restore(PatchPlan.Apply(original, f), backup), original)));
        check("fingers: count is recognised", Enumerable.Range(1, 11).All(f => HidDescriptor.Describe(HidDescriptor.Extend(descriptor, f)) == (f, false) && HidDescriptor.Describe(HidDescriptor.Extend(descriptor, f, true)) == (f, true)) && HidDescriptor.Describe(descriptor) == (0, false));
        // One finger: 0x28 is 13 bytes and 0xF7 is 28 bytes, ids included.
        var ext = HidDescriptor.Extension(1);
        check("fingers: declared lengths", ext[19] == 12 && ext[27] == 27 && HidDescriptor.Extension(11)[19] == 102 && HidDescriptor.Extension(11)[27] == 207);

        // Battery: report 0x47 moves from the mouse collection to ours, and everything can be undone.
        var withBattery = HidDescriptor.Extend(descriptor, 11, true);
        check("battery: every report id appears once, 47 now in our collection", HidDescriptor.ReportIds(withBattery).SequenceEqual(new byte[] { 0x02, 0x55, 0x13, 0x28, 0xF7, 0xD7, 0x47 }));
        check("battery: only its own items move", withBattery.Length == descriptor.Length + HidDescriptor.Extension(11).Length
            && Convert.ToHexString(withBattery) == Convert.ToHexString(descriptor).Replace("05060920854715002564750895" + "01B1A2", "") + Convert.ToHexString(HidDescriptor.Extension(11))[..^2] + "0506092085471500256475089501B1A2C0");
        check("battery: strip gives the original for every count", Enumerable.Range(1, 11).All(f => HidDescriptor.Strip(HidDescriptor.Extend(descriptor, f, true)).SequenceEqual(descriptor)));
        var older = original.ToDictionary(p => p.Key, p => SdpRecord.ReplaceDescriptor(p.Value, d => HidDescriptor.Extend(d, 11)));
        check("battery: apply upgrades the older version", !Same(older, applied) && Same(PatchPlan.Apply(older, 11), applied) && HidDescriptor.Describe(SdpRecord.FindDescriptor(applied[a])).Battery);
        check("battery: restore works from the older version too", Same(PatchPlan.Restore(older, backup), original) && Same(PatchPlan.Originals(older), original));
        var noBattery = new byte[] { 0xA1, 0x01, 0x85, 0x02, 0xC0 };
        check("battery: a descriptor without it is still extended", !HidDescriptor.CanMoveBattery(noBattery) && Rejects(() => HidDescriptor.Extend(noBattery, 11, true)) && HidDescriptor.Describe(HidDescriptor.Extend(noBattery, 11)) == (11, false));
        // The filter driver pads to these lengths: HIDP header + id + declared payload.
        string pad = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pad.h"));
        int Define(string name) => int.Parse(System.Text.RegularExpressions.Regex.Match(pad, $@"#define {name}\s+(\d+)").Groups[1].Value);
        check("filter: pads to the declared lengths", Define("PAD_TOUCH_PACKET") == 2 + HidDescriptor.Extension(11)[19] && Define("PAD_DOUBLE_PACKET") == 2 + HidDescriptor.Extension(11)[27]);
    }
}
