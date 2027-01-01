using System.Diagnostics;
using System.Windows.Forms;
using Languages;
using Microsoft.Win32;

namespace TrackpadMouse;

/// <summary>The notification-area icon and its menu.</summary>
internal sealed class TrayApp : ApplicationContext
{
    /// <summary>What users see. Files, folders and the service keep the name TrackpadMouse, so that updates find them.</summary>
    public const string Title = "ReTrack";
    private static readonly double[] Speeds = { 0.5, 0.75, 1, 1.25, 1.5, 2, 3 };
    private readonly Settings _settings;
    private readonly string _settingsPath;
    private readonly AutoStart _autoStart;
    private readonly NotifyIcon _icon = new();
    private readonly ToolStripMenuItem _status = new() { Enabled = false };
    private readonly ToolStripMenuItem _batteryItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _languages = new();
    private readonly string[] _languageFolders;
    private readonly UpdateMenu? _updates;
    private Notice _message = new("status.searching");
    private bool _connected;
    private int? _battery;
    private readonly List<Action> _refresh = new();   // each updates the text and tick of one menu item

    /// <summary>Asks the user for keys: title and present keys in, null when cancelled. Tests put their own here.</summary>
    public Func<string, KeyCombo?, KeyCombo?> AskKeys { get; init; } = ShowKeyDialog;

    public ContextMenuStrip Menu { get; } = new();

    public TrayApp(Settings settings, string settingsPath, AutoStart autoStart, Updater? updater, params string[] languageFolders)
    {
        (_settings, _settingsPath, _autoStart, _languageFolders) = (settings, settingsPath, autoStart, languageFolders);
        Menu.Items.AddRange(new ToolStripItem[]
        {
            _status,
            _batteryItem,
            new ToolStripSeparator(),
            Choices("menu.speed", () => _settings.Speed, v => _settings.Speed = v, Speeds.Select(s => (s, $"{s:0.##}×")).ToArray()),
            Toggle("menu.reverseScroll", () => _settings.ReverseScroll, v => _settings.ReverseScroll = v),
            Toggle("menu.coasting", () => _settings.ScrollCoasting, v => _settings.ScrollCoasting = v),
            new ToolStripSeparator(),
            Toggle("menu.tapToClick", () => _settings.TapToClick, v => _settings.TapToClick = v),
            Toggle("menu.tapDrag", () => _settings.TapDrag, v => _settings.TapDrag = v),
            Choices("menu.twoFingers", () => _settings.TwoFingerSwipe, v => _settings.TwoFingerSwipe = v,
                (TwoFingerSwipe.Scroll, "menu.scrollSideways"), (TwoFingerSwipe.Pages, "menu.backRight"), (TwoFingerSwipe.PagesReversed, "menu.backLeft"), (TwoFingerSwipe.None, "action.None")),
            Fingers("menu.threeFingerGestures", _settings.ThreeFingers),
            Fingers("menu.fourFingerGestures", _settings.FourFingers, Toggle("menu.fourFingers", () => _settings.FourFingerWindow, v => _settings.FourFingerWindow = v)),
            new ToolStripSeparator(),
            Item("menu.autoStart", () => _autoStart.Enabled, () => _autoStart.Enabled = !_autoStart.Enabled),
            _languages,
            Item("menu.exit", () => false, ExitThread),
        });
        if (updater != null)
        {
            _updates = new UpdateMenu(updater, settings, _icon, () => _settings.Save(_settingsPath));
            Menu.Items.Insert(0, _updates.Download);
            Menu.Items.Insert(Menu.Items.IndexOf(_languages) + 1, _updates.Menu);
            _refresh.Add(_updates.Refresh);
        }
        Menu.Opening += (_, _) => { ListLanguages(); RefreshItems(); };
        ListLanguages();
        RefreshItems();

        _icon.ContextMenuStrip = Menu;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        SetStatus(_message, false);
    }

    private void RefreshItems() => _refresh.ForEach(refresh => refresh());

    private ToolStripMenuItem Toggle(string key, Func<bool> get, Action<bool> set) =>
        Item(key, get, () => { set(!get()); _settings.Save(_settingsPath); });

    private ToolStripMenuItem Choices<T>(string key, Func<T> get, Action<T> set, params (T Value, string Key)[] choices)
    {
        var menu = new ToolStripMenuItem();
        _refresh.Add(() => menu.Text = Tr(key));
        foreach (var (value, name) in choices)
            menu.DropDownItems.Add(Item(name, () => EqualityComparer<T>.Default.Equals(get(), value), () => { set(value); _settings.Save(_settingsPath); }));
        return menu;
    }

    /// <summary>A submenu for the tap and the four directions. The directions are grey while the fingers move windows instead.</summary>
    private ToolStripMenuItem Fingers(string key, FingerGestures chosen, ToolStripMenuItem? window = null)
    {
        var menu = new ToolStripMenuItem();
        _refresh.Add(() => menu.Text = Tr(key));
        menu.DropDownItems.Add(Gesture("gesture.tap", () => chosen.Tap, v => chosen.Tap = v, () => chosen.TapKeys, k => chosen.TapKeys = k));
        menu.DropDownItems.Add(new ToolStripSeparator());
        if (window != null) menu.DropDownItems.Add(window);
        foreach (var direction in new[]
        {
            Gesture("gesture.up", () => chosen.Up, v => chosen.Up = v, () => chosen.UpKeys, k => chosen.UpKeys = k), Gesture("gesture.down", () => chosen.Down, v => chosen.Down = v, () => chosen.DownKeys, k => chosen.DownKeys = k),
            Gesture("gesture.left", () => chosen.Left, v => chosen.Left = v, () => chosen.LeftKeys, k => chosen.LeftKeys = k), Gesture("gesture.right", () => chosen.Right, v => chosen.Right = v, () => chosen.RightKeys, k => chosen.RightKeys = k),
        })
        {
            menu.DropDownItems.Add(direction);
            if (window != null) _refresh.Add(() => direction.Enabled = !_settings.FourFingerWindow);
        }
        menu.DropDownOpening += (_, _) => menu.DropDownDirection = RoomOnTheRight(menu) ? ToolStripDropDownDirection.Right : ToolStripDropDownDirection.Left;
        return menu;
    }

    /// <summary>Whether this submenu and the widest one after it fit beside the menu, which is usually near the right edge of the screen.</summary>
    private bool RoomOnTheRight(ToolStripMenuItem menu)
    {
        int next = menu.DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.HasDropDownItems).Max(i => i.DropDown.GetPreferredSize(default).Width);
        return Menu.Right + menu.DropDown.GetPreferredSize(default).Width + next <= Screen.FromControl(Menu).WorkingArea.Right;
    }

    /// <summary>All actions for one gesture. The present one is named beside the gesture.</summary>
    private ToolStripMenuItem Gesture(string key, Func<Shortcut> get, Action<Shortcut> set, Func<string?> getKeys, Action<string?> setKeys)
    {
        var menu = Choices(key, get, set, Enum.GetValues<Shortcut>().Where(s => s != Shortcut.CustomKeys).Select(s => (s, $"action.{s}")).ToArray());
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(Item("action.CustomKeys", () => get() == Shortcut.CustomKeys, () =>
        {
            if (AskKeys(Tr(key), KeyCombo.Parse(getKeys())) is not { } combo) return;
            setKeys(combo.ToString());   // before the action, because the reader may use both at any time
            set(Shortcut.CustomKeys);
            _settings.Save(_settingsPath);
        }));
        _refresh.Add(() => menu.Text = Tr("menu.choice", Tr(key), get() == Shortcut.CustomKeys ? KeyCombo.Parse(getKeys())?.ToString() ?? "?" : Tr($"action.{get()}")));
        // Goes on in the direction of the menu before it, or it would cover the first menu.
        menu.DropDownOpening += (_, _) => menu.DropDownDirection = menu.Owner!.Left < Menu.Left ? ToolStripDropDownDirection.Left : ToolStripDropDownDirection.Right;
        return menu;
    }

    private static KeyCombo? ShowKeyDialog(string title, KeyCombo? present)
    {
        if (Application.OpenForms.OfType<KeyDialog>().FirstOrDefault() is { } open) { open.Activate(); return null; }   // one at a time
        using var dialog = new KeyDialog(title, present);
        return dialog.ShowDialog() == DialogResult.OK ? dialog.Combo : null;
    }

    /// <summary>Done each time the menu opens, so new language files appear without a restart.</summary>
    private void ListLanguages()
    {
        foreach (var old in _languages.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose();   // also takes it out of the menu
        var items = _languages.DropDownItems;
        Add(Tr("language.system"), null);
        var choices = Available(out var problems, _languageFolders);
        foreach (var choice in choices) Add(choice.Name, choice.Code);
        foreach (var problem in problems) items.Add(new ToolStripMenuItem(problem) { Enabled = false });
        if (_languageFolders.Length == 0) return;
        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem(Tr("language.folder"), null, (_, _) => OpenLanguageFolder()));

        void Add(string name, string? code) => items.Add(new ToolStripMenuItem(name, null, (_, _) => Try(() =>
        {
            _settings.Language = code;
            Use(code, _languageFolders);   // reads the file again, so a translator sees changes at once
            ShowState();
            _settings.Save(_settingsPath);
        })) { Checked = string.Equals(_settings.Language, code, StringComparison.OrdinalIgnoreCase) });
    }

    private void OpenLanguageFolder()
    {
        string folder = _languageFolders[^1];
        try
        {
            WriteSample(folder);
            // Through Explorer, so the window does not get this program's special rights.
            Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{folder}\"")?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(Tr("menu.cannotOpenFolder", e.Message), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>A key without a translation, such as "1.5×", is shown as it is.</summary>
    private ToolStripMenuItem Item(string key, Func<bool> ticked, Action click)
    {
        var item = new ToolStripMenuItem();
        item.Click += (_, _) => Try(click);
        _refresh.Add(() => (item.Text, item.Checked) = (Tr(key), ticked()));
        return item;
    }

    private void Try(Action change)
    {
        try { change(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            MessageBox.Show(Tr("menu.cannotSave", e.Message), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        RefreshItems();
    }

    public void Show() => _icon.Visible = true;

    /// <summary>Must be called on the menu's thread.</summary>
    public void SetStatus(Notice message, bool connected)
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
        _status.Text = _message.ToString();
        _languages.Text = Tr("language.menu");
        _batteryItem.Text = _battery != null ? Tr("battery.percent", _battery) : Tr(_connected ? "battery.unreadable" : "battery.disconnected");
        string tip = $"{Title}: {_message}" + (_battery != null ? $" ({Tr("battery.tip", _battery)})" : "");
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
        _icon.Icon = TrayIcon.Get(_connected, TrayIcon.LightTaskbar, SystemInformation.SmallIconSize.Width);
    }

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => ShowState();   // the taskbar may have changed colour

    protected override void Dispose(bool disposing)
    {
        if (disposing) { SystemEvents.UserPreferenceChanged -= OnPreferenceChanged; _updates?.Dispose(); _icon.Visible = false; _icon.Dispose(); Menu.Dispose(); }
        base.Dispose(disposing);
    }
}
