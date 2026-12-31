using System.Diagnostics;
using System.Runtime.InteropServices;
using Languages;
using TrackpadProbe;

namespace TrackpadMouse;

/// <summary>Keeps the trackpad in multi-touch mode and passes its gestures on, reconnecting when needed.</summary>
/// <param name="canMovePointer">Whether the desktop that this program serves is shown.</param>
/// <param name="leaveAsMouse">Whether to make the trackpad a plain mouse when it is not; false when another program takes over.</param>
/// <param name="showBattery">Null when nobody wants to know.</param>
internal sealed class TrackpadReader(Settings settings, Action<List<MouseAction>> send, Action<Notice, bool> report, Action<int?>? showBattery,
    Func<bool> canMovePointer, Func<bool> leaveAsMouse)
{
    private const int DesktopCheck = 200;   // milliseconds between looks for the secure desktop
    private (Notice, bool)? _lastReport;

    public static HidCollection? Find(out Notice? problem)
    {
        var touch = HidDevices.List(_ => { }).FirstOrDefault(d => d.IsFirstGenTrackpad && d.Caps.UsagePage == 0xFF00);
        problem = touch == null ? new Notice("status.notFound")
            : touch.Drivers.Contains("MagicTrackpad", StringComparison.OrdinalIgnoreCase) ? new Notice("status.magicUtilities")
            : touch.Caps.InputLength != 208 ? new Notice("status.wrongLength", touch.Caps.InputLength)
            : null;
        return problem == null ? touch : null;
    }

    public async Task Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var trackpad = Find(out var problem);
                if (trackpad == null) Report(problem!, false);
                else await Read(trackpad, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            // Nobody watches a background program, so any failure is shown and tried again.
            catch (Exception e) { Report(new Notice("status.interrupted", e.Message), false); }
            try { await Task.Delay(1000, stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task Read(HidCollection trackpad, CancellationToken stop)
    {
        var gestures = new Gestures(settings);
        using var handle = HidDevices.Open(trackpad.Path, Native.GenericRead, Native.FlagOverlapped);
        if (handle.IsInvalid) throw new IOException(Tr("status.cannotOpen", Marshal.GetLastWin32Error()));
        using var stream = new FileStream(handle, FileAccess.Read, 0, true);
        var mode = new TouchMode(touch => !touch && !leaveAsMouse() || SetTouch(trackpad, touch));
        bool ours = canMovePointer();
        mode.Update(ours, Environment.TickCount64);
        if (ours && !mode.Active) throw new IOException(Tr("status.cannotSwitch"));
        Report(new Notice("status.connected"), true);
        var buffer = new byte[trackpad.Caps.InputLength];
        using var connected = CancellationTokenSource.CreateLinkedTokenSource(stop);
        if (showBattery != null) _ = WatchBattery(trackpad, showBattery, connected.Token);
        var clock = Stopwatch.StartNew();   // since the gestures last heard anything
        try
        {
            while (true)
            {
                var read = stream.ReadAsync(buffer, stop).AsTask();
                while (true)
                {
                    if (mode.Update(canMovePointer(), Environment.TickCount64)) send(gestures.Reset());
                    int? expires = mode.Active ? gestures.ExpiresAfter : null;
                    if (await Task.WhenAny(read, Task.Delay(expires ?? DesktopCheck, stop)).ConfigureAwait(false) == read) break;
                    stop.ThrowIfCancellationRequested();
                    if (expires == null || !canMovePointer()) continue;
                    if (MouseOutput.ControlDown) gestures.StopCoasting();   // Ctrl would turn scrolling into zooming
                    int elapsed = (int)clock.ElapsedMilliseconds;
                    clock.Restart();
                    send(gestures.Elapse(elapsed));
                }
                int length = await read.ConfigureAwait(false);
                if (length == 0) throw new IOException(Tr("status.noData"));
                mode.Heard(Environment.TickCount64);
                // Nothing we send reaches the secure desktop, not even the release of a button. Update() starts afresh later.
                if (!mode.Active || !canMovePointer()) continue;
                foreach (var frame in TouchReport.ParseFrames(buffer.AsSpan(0, length))) send(gestures.Process(frame));
                clock.Restart();
            }
        }
        finally
        {
            connected.Cancel();
            send(gestures.Reset());
            showBattery?.Invoke(null);
        }
    }

    /// <summary>Asks on another thread, because a slow answer must not hold up the pointer.</summary>
    private Task WatchBattery(HidCollection trackpad, Action<int?> showBattery, CancellationToken connected) => Task.Run(async () =>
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

    private static bool SetTouch(HidCollection trackpad, bool touch)
    {
        using var handle = HidDevices.Open(trackpad.Path, 0);
        return !handle.IsInvalid && Native.HidD_SetFeature(handle, new byte[] { 0xD7, touch ? (byte)1 : (byte)0 }, 2);
    }

    private void Report(Notice message, bool connected)
    {
        if (_lastReport == (message, connected)) return;
        _lastReport = (message, connected);
        report(message, connected);
    }
}
