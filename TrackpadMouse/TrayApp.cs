using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TrackpadMouse;

/// <summary>The notification-area icon and its menu.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private static readonly double[] Speeds = { 0.5, 0.75, 1, 1.25, 1.5, 2, 3 };
    private const string BackRight = "右滑上一頁、左滑下一頁", BackLeft = "左滑上一頁、右滑下一頁";
    private readonly Settings _settings;
    private readonly string _settingsPath;
    private readonly AutoStart _autoStart;
    private readonly NotifyIcon _icon = new();
    private readonly Icon _connectedIcon = DrawIcon(Color.FromArgb(0, 120, 215)), _waitingIcon = DrawIcon(Color.Gray);
    private readonly ToolStripMenuItem _status = new("正在尋找觸控板…") { Enabled = false };
    private readonly ToolStripMenuItem _batteryItem = new() { Enabled = false };
    private string _message = "";
    private bool _connected;
    private int? _battery;
    private readonly List<Action> _refresh = new();   // each updates the ticks of one menu item

    public ContextMenuStrip Menu { get; } = new();

    public TrayApp(Settings settings, string settingsPath, AutoStart autoStart)
    {
        (_settings, _settingsPath, _autoStart) = (settings, settingsPath, autoStart);

        var exit = new ToolStripMenuItem("結束", null, (_, _) => ConfirmExit());
        Menu.Items.AddRange(new ToolStripItem[]
        {
            _status,
            _batteryItem,
            new ToolStripSeparator(),
            Choices("游標速度", () => _settings.Speed, v => _settings.Speed = v, Speeds.Select(s => (s, $"{s:0.##}×")).ToArray()),
            Toggle("反轉捲動方向", () => _settings.ReverseScroll, v => _settings.ReverseScroll = v),
            Toggle("捲動慣性", () => _settings.ScrollCoasting, v => _settings.ScrollCoasting = v),
            new ToolStripSeparator(),
            Toggle("輕觸點擊", () => _settings.TapToClick, v => _settings.TapToClick = v),
            Toggle("輕觸後按住可拖曳", () => _settings.TapDrag, v => _settings.TapDrag = v),
            Choices("雙指左右滑", () => _settings.TwoFingerSwipe, v => _settings.TwoFingerSwipe = v,
                (TwoFingerSwipe.Scroll, "水平捲動"), (TwoFingerSwipe.Pages, BackRight), (TwoFingerSwipe.PagesReversed, BackLeft), (TwoFingerSwipe.None, "沒有作用")),
            Choices("三指左右滑", () => _settings.ThreeFingerSwipe, v => _settings.ThreeFingerSwipe = v,
                (ThreeFingerSwipe.Pages, BackRight), (ThreeFingerSwipe.PagesReversed, BackLeft), (ThreeFingerSwipe.Desktops, "切換桌面"), (ThreeFingerSwipe.None, "沒有作用")),
            Toggle("三指上下滑：工作檢視、顯示桌面", () => _settings.ThreeFingerSwipes, v => _settings.ThreeFingerSwipes = v),
            Toggle("四指移動視窗", () => _settings.FourFingerWindow, v => _settings.FourFingerWindow = v),
            new ToolStripSeparator(),
            Item("登入時自動啟動", () => _autoStart.Enabled, () => _autoStart.Enabled = !_autoStart.Enabled),
            exit,
        });
        Menu.Opening += (_, _) => RefreshChecks();
        RefreshChecks();

        _icon.ContextMenuStrip = Menu;
        SetStatus("正在尋找觸控板…", false);

    }

    private void RefreshChecks() => _refresh.ForEach(refresh => refresh());

    private ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set) =>
        Item(text, get, () => { set(!get()); _settings.Save(_settingsPath); });

    private ToolStripMenuItem Choices<T>(string text, Func<T> get, Action<T> set, params (T Value, string Text)[] choices)
    {
        var menu = new ToolStripMenuItem(text);
        foreach (var (value, name) in choices)
            menu.DropDownItems.Add(Item(name, () => EqualityComparer<T>.Default.Equals(get(), value), () => { set(value); _settings.Save(_settingsPath); }));
        return menu;
    }

    private ToolStripMenuItem Item(string text, Func<bool> ticked, Action click)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => Try(click);
        _refresh.Add(() => item.Checked = ticked());
        return item;
    }

    private void Try(Action change)
    {
        try { change(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            MessageBox.Show($"無法儲存設定：{e.Message}", "TrackpadMouse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        RefreshChecks();
    }

    public void Show() => _icon.Visible = true;

    /// <summary>Must be called on the menu's thread.</summary>
    public void SetStatus(string message, bool connected)
    {
        (_message, _connected) = (message, connected);
        ShowState();
    }

    /// <summary>Null means unknown. Must be called on the menu's thread.</summary>
    public void SetBattery(int? percent)
    {
        _battery = percent;
        ShowState();
    }

    private void ShowState()
    {
        _status.Text = _message;
        _batteryItem.Text = _battery != null ? $"剩餘電量：{_battery}%" : _connected ? "剩餘電量：無法讀取" : "剩餘電量：未連線";
        string tip = $"TrackpadMouse：{_message}" + (_battery != null ? $"，電量 {_battery}%" : "");
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
        _icon.Icon = _connected ? _connectedIcon : _waitingIcon;
    }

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
