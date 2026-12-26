using System.Diagnostics;
using System.Runtime.InteropServices;
using TrackpadProbe;

namespace TrackpadMouse;

/// <summary>Keeps the trackpad in multi-touch mode and passes its gestures on, reconnecting when needed.</summary>
internal sealed class TrackpadReader(Settings settings, Action<List<MouseAction>> send, Action<string, bool> report, Action<int?> showBattery)
{
    private (string, bool) _lastReport;

    public static HidCollection? Find(out string problem)
    {
        var touch = HidDevices.List(_ => { }).FirstOrDefault(d => d.IsFirstGenTrackpad && d.Caps.UsagePage == 0xFF00);
        problem = touch == null ? "找不到觸控板，或尚未套用 DescriptorPatch"
            : touch.Drivers.Contains("MagicTrackpad", StringComparison.OrdinalIgnoreCase) ? "MagicUtilities 的驅動仍在作用，請換成 Bluetooth HID Device"
            : touch.Caps.InputLength != 208 ? $"輸入長度是 {touch.Caps.InputLength}，請執行 DescriptorPatch apply 11"
            : "";
        return problem == "" ? touch : null;
    }

    public async Task Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var trackpad = Find(out string problem);
                if (trackpad == null) Report(problem, false);
                else await Read(trackpad, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            // Nobody watches a background program, so any failure is shown and tried again.
            catch (Exception e) { Report($"觸控板中斷：{e.Message}", false); }
            try { await Task.Delay(1000, stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task Read(HidCollection trackpad, CancellationToken stop)
    {
        var gestures = new Gestures(settings);
        using var handle = HidDevices.Open(trackpad.Path, Native.GenericRead, Native.FlagOverlapped);
        if (handle.IsInvalid) throw new IOException($"無法開啟，錯誤 {Marshal.GetLastWin32Error()}");
        using var stream = new FileStream(handle, FileAccess.Read, 0, true);
        if (!EnableTouch(trackpad)) throw new IOException("無法切換到多指模式");
        Report("觸控板已連線", true);
        var buffer = new byte[trackpad.Caps.InputLength];
        using var connected = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _ = WatchBattery(trackpad, connected.Token);
        var clock = Stopwatch.StartNew();   // since the gestures last heard anything
        try
        {
            while (true)
            {
                var read = stream.ReadAsync(buffer, stop).AsTask();
                while (true)
                {
                    int? expires = gestures.ExpiresAfter;
                    if (await Task.WhenAny(read, Task.Delay(expires ?? 10_000, stop)).ConfigureAwait(false) == read) break;
                    stop.ThrowIfCancellationRequested();
                    if (expires != null)
                    {
                        if (MouseOutput.ControlDown) gestures.StopCoasting();   // Ctrl would turn scrolling into zooming
                        int elapsed = (int)clock.ElapsedMilliseconds;
                        clock.Restart();
                        send(gestures.Elapse(elapsed));
                        continue;
                    }
                    // After a power cycle the trackpad is a plain mouse again, and no error tells us so.
                    send(gestures.Reset());
                    EnableTouch(trackpad);
                }
                int length = await read.ConfigureAwait(false);
                if (length == 0) throw new IOException("沒有資料");
                foreach (var frame in TouchReport.ParseFrames(buffer.AsSpan(0, length))) send(gestures.Process(frame));
                clock.Restart();
            }
        }
        finally
        {
            connected.Cancel();
            send(gestures.Reset());
            showBattery(null);
        }
    }

    /// <summary>Asks on another thread, because a slow answer must not hold up the pointer.</summary>
    private Task WatchBattery(HidCollection trackpad, CancellationToken connected) => Task.Run(async () =>
    {
        try
        {
            while (true)
            {
                int? percent = ReadBattery(trackpad);
                connected.ThrowIfCancellationRequested();
                showBattery(percent);
                await Task.Delay(TimeSpan.FromMinutes(percent == null ? 1 : 10), connected).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }, CancellationToken.None);

    /// <summary>Remaining battery in percent, or null when the trackpad or the descriptor does not provide it.</summary>
    public static int? ReadBattery(HidCollection trackpad)
    {
        using var handle = HidDevices.Open(trackpad.Path, 0);
        var buffer = new byte[Math.Max(2, (int)trackpad.Caps.FeatureLength)];
        buffer[0] = 0x47;
        return !handle.IsInvalid && Native.HidD_GetFeature(handle, buffer, buffer.Length) ? ParseBattery(buffer) : null;
    }

    public static int? ParseBattery(ReadOnlySpan<byte> report) =>
        report.Length >= 2 && report[0] == 0x47 && report[1] <= 100 ? report[1] : null;

    private static bool EnableTouch(HidCollection trackpad)
    {
        using var handle = HidDevices.Open(trackpad.Path, 0);
        return !handle.IsInvalid && Native.HidD_SetFeature(handle, new byte[] { 0xD7, 0x01 }, 2);
    }

    private void Report(string message, bool connected)
    {
        if (_lastReport == (message, connected)) return;
        _lastReport = (message, connected);
        report(message, connected);
    }
}
