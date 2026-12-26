using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TrackpadMouse;

/// <summary>The notification-area icon and its menu.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private static readonly double[] Speeds = { 0.5, 0.75, 1, 1.25, 1.5, 2, 3 };
    private readonly Settings _settings;
    private readonly string _settingsPath;
    private readonly AutoStart _autoStart;
    private readonly NotifyIcon _icon = new();
    private readonly Icon _connectedIcon = DrawIcon(Color.FromArgb(0, 120, 215)), _waitingIcon = DrawIcon(Color.Gray);
    private readonly ToolStripMenuItem _status = new("正在尋找觸控板…") { Enabled = false };
    private readonly ToolStripMenuItem _reverse = new("反轉捲動方向");
    private readonly ToolStripMenuItem _tap = new("輕觸點擊");
    private readonly ToolStripMenuItem _swipes = new("三指手勢");
    private readonly ToolStripMenuItem _start = new("登入時自動啟動");

    public ContextMenuStrip Menu { get; } = new();

    public TrayApp(Settings settings, string settingsPath, AutoStart autoStart)
    {
        (_settings, _settingsPath, _autoStart) = (settings, settingsPath, autoStart);

        var speed = new ToolStripMenuItem("游標速度");
        foreach (double value in Speeds)
            speed.DropDownItems.Add(new ToolStripMenuItem($"{value:0.##}×", null, (_, _) => Try(() => { _settings.Speed = value; Save(); })) { Tag = value });
        _reverse.Click += (_, _) => Try(() => { _settings.ReverseScroll = !_settings.ReverseScroll; Save(); });
        _tap.Click += (_, _) => Try(() => { _settings.TapToClick = !_settings.TapToClick; Save(); });
        _swipes.Click += (_, _) => Try(() => { _settings.ThreeFingerSwipes = !_settings.ThreeFingerSwipes; Save(); });
        _start.Click += (_, _) => Try(() => _autoStart.Enabled = !_autoStart.Enabled);
        var exit = new ToolStripMenuItem("結束", null, (_, _) => ConfirmExit());
        Menu.Items.AddRange(new ToolStripItem[] { _status, new ToolStripSeparator(), speed, _tap, _swipes, _reverse, _start, new ToolStripSeparator(), exit });
        Menu.Opening += (_, _) => RefreshChecks();
        RefreshChecks();

        _icon.ContextMenuStrip = Menu;
        SetStatus("正在尋找觸控板…", false);

        void RefreshChecks()
        {
            foreach (ToolStripMenuItem item in speed.DropDownItems) item.Checked = Math.Abs((double)item.Tag! - _settings.Speed) < 0.001;
            _reverse.Checked = _settings.ReverseScroll;
            _tap.Checked = _settings.TapToClick;
            _swipes.Checked = _settings.ThreeFingerSwipes;
            _start.Checked = _autoStart.Enabled;
        }

        void Try(Action change)
        {
            try { change(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                MessageBox.Show($"無法儲存設定：{e.Message}", "TrackpadMouse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            RefreshChecks();
        }
    }

    public void Show() => _icon.Visible = true;

    /// <summary>Must be called on the menu's thread.</summary>
    public void SetStatus(string message, bool connected)
    {
        _status.Text = message;
        string tip = $"TrackpadMouse：{message}";
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
        _icon.Icon = connected ? _connectedIcon : _waitingIcon;
    }

    private void Save() => _settings.Save(_settingsPath);

    private void ConfirmExit()
    {
        var answer = MessageBox.Show("結束後，觸控板要關機再開機，才會恢復成一般滑鼠。\n\n確定要結束嗎？", "TrackpadMouse",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.OK) ExitThread();
    }

    private static Icon DrawIcon(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        using (var fill = new SolidBrush(color))
        using (var line = new Pen(Color.White, 2))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillRectangle(fill, 2, 4, 28, 24);
            g.DrawRectangle(line, 2, 4, 28, 24);
            g.FillEllipse(Brushes.White, 9, 11, 5, 8);
            g.FillEllipse(Brushes.White, 18, 11, 5, 8);
        }
        return Icon.FromHandle(bitmap.GetHicon());   // two icons for the life of the program
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _icon.Visible = false; _icon.Dispose(); Menu.Dispose(); }
        base.Dispose(disposing);
    }
}
