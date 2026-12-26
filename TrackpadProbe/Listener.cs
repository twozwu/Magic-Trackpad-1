using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TrackpadProbe;

/// <summary>Counts what arrives from the first-generation trackpad only; other devices are ignored.</summary>
internal sealed class Listener
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _reports = new();
    private readonly List<string> _samples = new();
    public int MaxFingers { get; private set; }
    public int TouchFrames { get; private set; }
    public int MouseEvents { get; private set; }

    public void Run(IReadOnlyList<HidCollection> trackpad, TimeSpan duration, Action<string> log)
    {
        using var stop = new CancellationTokenSource();
        var readers = trackpad.Select(c => ReadDirectly(c, stop.Token, log)).ToArray();
        ReadRawInput(trackpad, duration, log);
        stop.Cancel();
        Task.WaitAll(readers, 2000);

        lock (_gate)
        {
            foreach (var (key, count) in _reports.OrderBy(p => p.Key)) log($"  {key}: {count} 筆");
            foreach (var sample in _samples) log($"  範例 {sample}");
        }
    }

    internal void Record(string source, ReadOnlySpan<byte> report)
    {
        if (report.IsEmpty) return;
        var frames = TouchReport.Parse(report);
        lock (_gate)
        {
            string key = $"{source} 報告 0x{report[0]:X2}";
            int count = _reports[key] = _reports.GetValueOrDefault(key) + 1;
            if (count <= 3) _samples.Add($"{key}: {Convert.ToHexString(report[..Math.Min(report.Length, 64)])}");
            foreach (var frame in frames)
            {
                if (frame.Count > 0) TouchFrames++;
                MaxFingers = Math.Max(MaxFingers, frame.Count);
            }
        }
    }

    private async Task ReadDirectly(HidCollection collection, CancellationToken stop, Action<string> log)
    {
        string name = $"直接讀取 {collection.Caps.UsagePage:X4}:{collection.Caps.Usage:X4}";
        using var handle = HidDevices.Open(collection.Path, Native.GenericRead, Native.FlagOverlapped);
        if (handle.IsInvalid)
        {
            log($"  {name}: 無法開啟，錯誤 {Marshal.GetLastWin32Error()}");
            return;
        }
        if (collection.Caps.InputLength == 0) return;
        try
        {
            using var stream = new FileStream(handle, FileAccess.Read, 0, true);
            var buffer = new byte[collection.Caps.InputLength];
            while (true)
            {
                int read = await stream.ReadAsync(buffer, stop).ConfigureAwait(false);
                if (read == 0) return;
                Record(name, buffer.AsSpan(0, read));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { log($"  {name}: 讀取中斷，{e.Message}"); }
    }

    private void ReadRawInput(IReadOnlyList<HidCollection> trackpad, TimeSpan duration, Action<string> log)
    {
        var window = Native.CreateWindowExW(0, "STATIC", "TrackpadProbe", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (window == IntPtr.Zero) log($"  無法建立接收視窗，錯誤 {Marshal.GetLastWin32Error()}");

        foreach (var (page, usage) in trackpad.Select(c => (c.Caps.UsagePage, c.Caps.Usage)).Distinct())
        {
            if (page == 0) continue;
            var request = new[] { new Native.RawInputDevice { UsagePage = page, Usage = usage, Flags = Native.RidevInputSink, Target = window } };
            bool ok = Native.RegisterRawInputDevices(request, 1, (uint)Marshal.SizeOf<Native.RawInputDevice>());
            log($"  Raw Input {page:X4}:{usage:X4}: {(ok ? "已註冊" : $"註冊失敗，錯誤 {Marshal.GetLastWin32Error()}")}");
        }

        var paths = trackpad.Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var isTrackpad = new Dictionary<IntPtr, bool>();
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < duration)
        {
            while (Native.PeekMessageW(out var message, IntPtr.Zero, 0, 0, 1))
            {
                if (message.Message == Native.WmInput) HandleRawInput(message.LParam, paths, isTrackpad);
                Native.DispatchMessageW(ref message);
            }
            Thread.Sleep(2);
        }
        if (window != IntPtr.Zero) Native.DestroyWindow(window);
    }

    private void HandleRawInput(IntPtr input, HashSet<string> paths, Dictionary<IntPtr, bool> isTrackpad)
    {
        uint headerSize = (uint)Marshal.SizeOf<Native.RawInputHeader>();
        uint size = 0;
        if (Native.GetRawInputData(input, Native.RidInput, null, ref size, headerSize) != 0 || size < headerSize) return;
        var data = new byte[size];
        if (Native.GetRawInputData(input, Native.RidInput, data, ref size, headerSize) == uint.MaxValue) return;

        var header = MemoryMarshal.Read<Native.RawInputHeader>(data);
        if (!isTrackpad.TryGetValue(header.Device, out bool ours))
            ours = isTrackpad[header.Device] = paths.Contains(DeviceName(header.Device));
        if (!ours) return;

        if (header.Type == 0) { MouseEvents++; return; }
        if (header.Type != 2) return;

        int body = (int)headerSize;
        int reportSize = BitConverter.ToInt32(data, body), reportCount = BitConverter.ToInt32(data, body + 4);
        for (int i = 0; i < reportCount && body + 8 + (i + 1) * reportSize <= data.Length; i++)
            Record("Raw Input", data.AsSpan(body + 8 + i * reportSize, reportSize));
    }

    private static string DeviceName(IntPtr device)
    {
        uint length = 0;
        Native.GetRawInputDeviceInfoW(device, Native.RidiDeviceName, null, ref length);
        if (length == 0) return "";
        var name = new char[length];
        uint got = Native.GetRawInputDeviceInfoW(device, Native.RidiDeviceName, name, ref length);
        return got == uint.MaxValue ? "" : new string(name).TrimEnd('\0');
    }
}
