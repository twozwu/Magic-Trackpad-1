using System.ComponentModel;
using System.Net.Http;
using System.Windows.Forms;

namespace TrackpadMouse;

/// <summary>The menu items and notifications for new versions. Everything here runs on the menu's thread.</summary>
internal sealed class UpdateMenu : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromDays(7);
    private readonly Updater _updater;
    private readonly Settings _settings;
    private readonly NotifyIcon _icon;
    private readonly Action _save;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2 * 60_000 };   // the first time; the network may not be ready at sign-in
    private readonly ToolStripMenuItem _version = new() { Enabled = false };
    private readonly ToolStripMenuItem _check, _automatic;
    private bool _busy, _clickOpens;

    /// <summary>Only there when a new version is.</summary>
    public ToolStripMenuItem Download { get; }
    public ToolStripMenuItem Menu { get; } = new();

    public UpdateMenu(Updater updater, Settings settings, NotifyIcon icon, Action save)
    {
        (_updater, _settings, _icon, _save) = (updater, settings, icon, save);
        Download = new ToolStripMenuItem("", null, (_, _) => OpenPage());
        _check = new ToolStripMenuItem("", null, async (_, _) => await Check(true));
        _automatic = new ToolStripMenuItem("", null, (_, _) => { _settings.CheckForUpdates = !_settings.CheckForUpdates; Save(true); Refresh(); });
        Menu.DropDownItems.AddRange(new ToolStripItem[] { _version, new ToolStripSeparator(), _check, _automatic });
        _icon.BalloonTipClicked += (_, _) => { if (_clickOpens) OpenPage(); };
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = 60 * 60_000;
            if (_settings.CheckForUpdates && IsDue(_settings.LastUpdateCheck, DateTime.UtcNow)) await Check(false);
        };
        _timer.Start();
        Refresh();
    }

    /// <summary>A time in the future comes from a clock that was wrong, and must not stop the checks.</summary>
    public static bool IsDue(DateTime last, DateTime now) => last > now || now - last >= Interval;

    public void Refresh()
    {
        Menu.Text = Tr("menu.updates");
        _version.Text = Tr("update.version", _updater.Current);
        (_check.Text, _check.Enabled) = (Tr("menu.checkUpdates"), !_busy);
        (_automatic.Text, _automatic.Checked) = (Tr("menu.autoUpdates"), _settings.CheckForUpdates);
        var newer = _updater.Newer(_settings.NewestVersion);
        Download.Available = newer != null;
        Download.Text = Tr("menu.updateNow", newer);
    }

    /// <summary>A failure is only shown when the user asked; otherwise the next hour tries again.</summary>
    public async Task Check(bool asked)
    {
        if (_busy) return;
        _busy = true;
        Refresh();
        try
        {
            var newer = await _updater.Check();
            (_settings.LastUpdateCheck, _settings.NewestVersion) = (DateTime.UtcNow, newer?.ToString());
            Save(asked);
            if (newer != null) Show(Tr("update.available", newer), Tr("update.click"), ToolTipIcon.Info, true);
            else if (asked) Show(TrayApp.Title, Tr("update.latest", _updater.Current), ToolTipIcon.Info);
        }
        catch (Exception e) when (e is HttpRequestException or IOException) { if (asked) Show(TrayApp.Title, Tr("update.checkFailed", e.Message), ToolTipIcon.Warning); }
        finally { _busy = false; Refresh(); }
    }

    private void Save(bool asked)
    {
        try { _save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (asked) Show(TrayApp.Title, Tr("menu.cannotSave", e.Message), ToolTipIcon.Warning); }
    }

    private static void OpenPage()
    {
        try { Updater.OpenPage(); } catch (Win32Exception) { }
    }

    private void Show(string title, string text, ToolTipIcon icon, bool clickOpens = false)
    {
        _clickOpens = clickOpens;
        if (_icon.Visible) _icon.ShowBalloonTip(10_000, title, text, icon);
    }

    public void Dispose() => _timer.Dispose();
}
