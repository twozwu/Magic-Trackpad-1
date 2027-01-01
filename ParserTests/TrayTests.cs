using System.Windows.Forms;
using Languages;
using Microsoft.Win32;
using TrackpadMouse;
using Shortcut = TrackpadMouse.Shortcut;
using TrackpadProbe;

/// <summary>Uses a temporary folder and its own registry key, never the user's real settings.</summary>
internal static class TrayTests
{
    public static void Run(Action<string, bool> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), "TrackpadMouseTest-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "sub", "settings.json");
        string key = @"Software\TrackpadMouseTest-" + Guid.NewGuid().ToString("N");
        try
        {
            check("settings: missing file gives defaults", Settings.Load(path) is { Speed: 1, ReverseScroll: false });
            new Settings { Speed = 1.5, ReverseScroll = true }.Save(path);
            check("settings: round trip", Settings.Load(path) is { Speed: 1.5, ReverseScroll: true });
            File.WriteAllText(path, "{\"Speed\":1.25,\"ReverseScroll\":true}");
            check("settings: file from the previous version still loads", Settings.Load(path) is { Speed: 1.25, ReverseScroll: true, TapToClick: true, TwoFingerSwipe: TwoFingerSwipe.Scroll });
            File.WriteAllText(path, "{\"TwoFingerSwipe\":99}");
            check("settings: unknown sideways choice gives the default", Settings.Load(path).TwoFingerSwipe == TwoFingerSwipe.Scroll);
            bool Loads(string text, double speed) { File.WriteAllText(path, text); return Settings.Load(path).Speed == speed; }
            check("settings: damaged files give defaults", Loads("", 1) && Loads("{", 1) && Loads("null", 1) && Loads("{\"Speed\":\"x\"}", 1));
            check("settings: out-of-range speed is limited", Loads("{\"Speed\":500}", 10) && Loads("{\"Speed\":-3}", 0.1));

            Settings From(string text) { File.WriteAllText(path, text); return Settings.Load(path); }
            check("settings: three-finger choices of the previous version are kept", From("{\"ThreeFingerSwipes\":true,\"ThreeFingerSwipe\":\"Desktops\"}").ThreeFingers is { Tap: Shortcut.MiddleClick, Up: Shortcut.TaskView, Down: Shortcut.ShowDesktop, Left: Shortcut.NextDesktop, Right: Shortcut.PreviousDesktop }
                && From("{\"ThreeFingerSwipes\":false,\"ThreeFingerSwipe\":\"PagesReversed\"}").ThreeFingers is { Up: Shortcut.None, Down: Shortcut.None, Left: Shortcut.PageBack, Right: Shortcut.PageForward });
            check("settings: missing and unknown gestures", From("{\"Speed\":2,\"ThreeFingers\":{\"Left\":\"Maximize\",\"Up\":99}}") is { Speed: 2, ThreeFingers: { Left: Shortcut.Maximize, Up: Shortcut.None, Tap: Shortcut.MiddleClick, Right: Shortcut.PageBack } });
            check("settings: damaged gestures do no harm", From("{\"ThreeFingers\":null}").ThreeFingers != null && From("{\"FourFingers\":5}").FourFingers != null);
            From("{\"ThreeFingerSwipe\":\"None\"}").Save(path);
            check("settings: only the new form is written", !File.ReadAllText(path).Contains("ThreeFingerSwipe") && Settings.Load(path).ThreeFingers is { Left: Shortcut.None, Right: Shortcut.None, Up: Shortcut.TaskView });

            var settings = new Settings();
            var gestures = new Gestures(settings);
            int Travel(int from) => Enumerable.Range(from, 10).SelectMany(i => gestures.Process(new TouchFrame(false, new() { new Finger(1, i * 40, 0, true) }))).OfType<MouseAction.Move>().Sum(m => m.X);
            Travel(0);
            int before = Travel(10);
            settings.Speed = 2;
            check("settings: speed changes while in use", Travel(20) == 2 * before);

            var start = new AutoStart(@"C:\Some Folder\TrackpadMouse.exe", key);
            check("autostart: off by default", !start.Enabled);
            start.Enabled = true;
            using (var saved = Registry.CurrentUser.OpenSubKey(key))
                check("autostart: path is quoted", start.Enabled && (string?)saved!.GetValue("TrackpadMouse") == "\"C:\\Some Folder\\TrackpadMouse.exe\"");
            check("autostart: another copy is not enabled", !new AutoStart(@"D:\TrackpadMouse.exe", key).Enabled);
            start.Enabled = false;
            start.Enabled = false;
            check("autostart: can be turned off twice", !start.Enabled);

            Exception? error = null;
            var thread = new Thread(() => { try { Menu(check, path, start); } catch (Exception e) { error = e; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            check($"menu: no errors {error?.Message}".TrimEnd(), error == null);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }
    }

    private static void Menu(Action<string, bool> check, string path, AutoStart start)
    {
        Languages.Language.Use("zh-TW");
        var settings = new Settings();
        KeyCombo? answer = null, shown = null;
        using var tray = new TrayApp(settings, path, start, null) { AskKeys = (_, present) => { shown = present; return answer; } };
        ToolStripMenuItem Item(string text) => tray.Menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == text);
        var speeds = Item("游標速度").DropDownItems.Cast<ToolStripMenuItem>().ToList();
        check("menu: starts with speed 1 and autostart off", speeds.Single(i => i.Checked).Text == "1×" && !Item("登入時自動啟動").Checked);
        (double Alpha, double Light) Look(bool connected, bool light, int size)
        {
            using var b = TrayIcon.Draw(connected, light, size);
            var seen = Enumerable.Range(0, size * size).Select(i => b.GetPixel(i % size, i / size)).Where(p => p.A > 40).ToList();
            return seen.Count == 0 ? (0, 0) : (seen.Average(p => p.A), seen.Average(p => p.GetBrightness()));
        }
        check("icon: visible at every size, white on dark and dark on light", new[] { 16, 20, 24, 32, 48, 64 }.All(s => Look(true, false, s) is { Alpha: > 100, Light: > 0.9 } && Look(true, true, s) is { Alpha: > 100, Light: < 0.2 }));
        check("icon: faint when not connected", new[] { false, true }.All(l => Look(false, l, 16).Alpha is > 40 and var faint && faint < 0.7 * Look(true, l, 16).Alpha));
        speeds.Single(i => i.Text == "1.5×").PerformClick();
        check("menu: speed is applied, saved and ticked", settings.Speed == 1.5 && Settings.Load(path).Speed == 1.5 && speeds.Single(i => i.Checked).Text == "1.5×");
        Item("反轉捲動方向").PerformClick();
        check("menu: reverse scrolling is applied, saved and ticked", settings.ReverseScroll && Settings.Load(path).ReverseScroll && Item("反轉捲動方向").Checked);
        Item("輕觸點擊").PerformClick();
        check("menu: tapping is on by default, can be turned off and is saved", !settings.TapToClick && !Settings.Load(path).TapToClick && !Item("輕觸點擊").Checked);
        var sideways = Item("雙指左右滑").DropDownItems.Cast<ToolStripMenuItem>().ToList();
        check("menu: two fingers sideways starts with scrolling", sideways.Single(i => i.Checked).Text == "水平捲動");
        bool Chooses(string text, TwoFingerSwipe value) { sideways.Single(i => i.Text == text).PerformClick(); return settings.TwoFingerSwipe == value && Settings.Load(path).TwoFingerSwipe == value && sideways.Single(i => i.Checked).Text == text; }
        check("menu: every sideways choice is applied, saved and ticked", Chooses("左滑上一頁、右滑下一頁", TwoFingerSwipe.PagesReversed) && Chooses("水平捲動", TwoFingerSwipe.Scroll) && Chooses("沒有作用", TwoFingerSwipe.None) && Chooses("右滑上一頁、左滑下一頁", TwoFingerSwipe.Pages));
        ToolStripMenuItem Under(ToolStripMenuItem menu, string start) => menu.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text!.StartsWith(start));
        var three = Item("三指手勢");
        var four = Item("四指手勢");
        check("menu: present actions are shown beside the gestures", new[] { "輕觸：滑鼠中鍵", "向上滑：工作檢視", "向下滑：顯示桌面", "向左滑：下一頁", "向右滑：上一頁" }.All(t => Under(three, t) != null)
            && Under(Under(three, "向上滑"), "工作檢視").Checked && Under(four, "輕觸：通知中心").Enabled);
        Under(Under(three, "向左滑"), "下一個桌面").PerformClick();
        Under(Under(three, "輕觸"), "工作檢視").PerformClick();
        check("menu: one gesture is changed, saved and shown", Settings.Load(path).ThreeFingers is { Tap: Shortcut.TaskView, Left: Shortcut.NextDesktop, Right: Shortcut.PageBack, Up: Shortcut.TaskView } && Under(three, "向左滑：下一個桌面") != null);
        bool offAtFirst = Under(four, "向上滑：工作檢視").Enabled && !Under(four, "四指移動視窗").Checked;
        Under(four, "四指移動視窗").PerformClick();
        check("menu: four directions are grey while four fingers move windows", offAtFirst && !Under(four, "向上滑").Enabled && Under(four, "四指移動視窗").Checked);
        bool on = Item("輕觸後按住可拖曳").Checked && Under(four, "四指移動視窗").Checked && Item("捲動慣性").Checked;
        Item("捲動慣性").PerformClick();
        Item("輕觸後按住可拖曳").PerformClick();
        Under(four, "四指移動視窗").PerformClick();
        check("menu: coasting, tap drag and others are ticked and can be turned off", on && Settings.Load(path) is { TapDrag: false, FourFingerWindow: false, ScrollCoasting: false });
        Under(Under(four, "向上滑"), "最大化視窗").PerformClick();
        check("menu: then four directions can be chosen", Under(four, "向上滑：最大化視窗").Enabled && Settings.Load(path).FourFingers is { Up: Shortcut.Maximize, Down: Shortcut.ShowDesktop });
        Under(Under(three, "向上滑"), "自訂按鍵…").PerformClick();
        bool cancelled = settings.ThreeFingers.Up == Shortcut.TaskView;
        answer = KeyCombo.Parse("Ctrl+Shift+T");
        Under(Under(three, "向上滑"), "自訂按鍵…").PerformClick();
        check("menu: own keys are saved, shown and ticked; cancelling changes nothing", cancelled && Settings.Load(path).ThreeFingers is { Up: Shortcut.CustomKeys, UpKeys: "Ctrl+Shift+T" } && Under(Under(three, "向上滑：Ctrl+Shift+T"), "自訂按鍵…").Checked);
        Under(Under(three, "向上滑"), "自訂按鍵…").PerformClick();
        check("menu: the dialog starts with the present keys", shown == answer);
        using (var dialog = new KeyDialog("", null))
        {
            bool empty = dialog.Combo.IsEmpty;
            dialog.Press(Keys.ControlKey | Keys.Control);
            bool waits = dialog.Combo.IsEmpty;
            dialog.Press(Keys.Control | Keys.Shift | Keys.T);
            string first = dialog.Combo.ToString();
            dialog.Press(Keys.Alt | Keys.F4);
            check("keys: the dialog takes what is pressed", empty && waits && first == "Ctrl+Shift+T" && dialog.Combo.ToString() == "Alt+F4");
            dialog.Press(Keys.Tab);
            check("keys: another key replaces the combination", dialog.Combo.ToString() == "Tab");
            dialog.Tick("Win");
            dialog.Press(Keys.Up);
            string withWin = dialog.Combo.ToString();
            dialog.Press(Keys.Shift | Keys.Left);
            check("keys: ticked modifiers stay", withWin == "Win+Up" && dialog.Combo.ToString() == "Win+Shift+Left");
        }
        Item("登入時自動啟動").PerformClick();
        check("menu: autostart on", start.Enabled && Item("登入時自動啟動").Checked);
        Item("登入時自動啟動").PerformClick();
        check("menu: autostart off", !start.Enabled && !Item("登入時自動啟動").Checked);
        tray.SetStatus(new Notice(new string('長', 300)), true);
        tray.SetStatus(new Notice("status.connected"), true);
        check("menu: status is shown, long text is accepted", Item("觸控板已連線") is { Enabled: false });
        check("menu: battery is unknown until it is read", Item("剩餘電量：無法讀取") is { Enabled: false });
        tray.SetBattery(85);
        check("menu: battery is shown", Item("剩餘電量：85%") is { Enabled: false });
        tray.SetBattery(null);
        tray.SetStatus(new Notice("status.searching"), false);
        check("menu: battery is cleared when disconnected", Item("剩餘電量：未連線") is { Enabled: false });
        bool exited = false;
        tray.ThreadExit += (_, _) => exited = true;
        Item("結束").PerformClick();
        check("menu: exit ends at once, without a question", exited);
        // Administrator prompt: the trackpad becomes a plain mouse and comes back afterwards
        var sent = new List<bool>();
        bool works = true;
        var mode = new TouchMode(touch => { sent.Add(touch); return works; });
        check("mode: touch is turned on at the start", !mode.Active && mode.Update(true, 0) && mode.Active && sent.SequenceEqual(new[] { true }));
        check("mode: nothing is sent while nothing changes", !mode.Update(true, 200) && !mode.Update(true, 9_999) && sent.Count == 1);
        check("mode: refreshed when quiet, not while in use", mode.Update(true, 10_000) && sent.Count == 2 && !Heard(mode, 19_000).Update(true, 20_000) && sent.Count == 2);
        check("mode: plain mouse on the secure desktop, sent once", !mode.Update(false, 20_200) && !mode.Active && !mode.Update(false, 60_000) && sent.Count == 3 && !sent[^1]);
        works = false;
        check("mode: a failure is tried again after a second", !mode.Update(true, 60_100) && !mode.Active && !mode.Update(true, 60_300) && sent.Count == 4);
        works = true;
        check("mode: back to touch, gestures start afresh", mode.Update(true, 61_100) && mode.Active && sent.Count == 5 && sent[^1]);
        check("mode: starting on the secure desktop makes it a plain mouse", new TouchMode(t => { sent.Add(t); return true; }) is var locked && !locked.Update(false, 0) && !locked.Active && !sent[^1]);
        check("mode: the normal desktop is recognised", InputDesktop.IsOurs);
        check("mode: the normal desktop is not taken for the secure one", !InputDesktop.IsSecure);

        // The service's helper on the secure desktop
        bool secure = false, accepted = true;
        var passed = new List<MouseAction>();
        var notes = new List<string>();
        var pointer = new TrackpadService.SecurePointer(() => secure, a => { passed.AddRange(a); return accepted; }, notes.Add);
        var move = new List<MouseAction> { new MouseAction.Move(1, 1) };
        pointer.Send(move);
        check("secure: silent on the normal desktop", !pointer.CanMove() && passed.Count == 0 && notes.Count == 0);
        secure = true;
        check("secure: active on the secure desktop", pointer.CanMove() && notes.Count == 1);
        pointer.Send(new List<MouseAction> { new MouseAction.Move(1, 1), new MouseAction.Button(MouseButton.Left, true), new MouseAction.Button(MouseButton.Middle, true),
            new MouseAction.Scroll(120, false), new MouseAction.Press(TrackpadMouse.Shortcut.ShowDesktop), new MouseAction.MoveWindow(1, 1, true) });
        check("secure: only moving, clicking and scrolling pass", passed.Count == 3 && passed[0] is MouseAction.Move && passed[1] is MouseAction.Button { Which: MouseButton.Left } && passed[2] is MouseAction.Scroll);
        accepted = false;
        pointer.Send(move); pointer.Send(move);
        bool stillTrying = pointer.CanMove();
        pointer.Send(move);
        check("secure: plain mouse after three refusals", stillTrying && !pointer.CanMove() && pointer.Failed);
        secure = false; pointer.CanMove(); secure = true;
        check("secure: tries again next time", pointer.CanMove() && !pointer.Failed);
        check("secure: no shortcuts or window moving", TrackpadService.SecurePointer.Settings is { FourFingerWindow: false, TwoFingerSwipe: TwoFingerSwipe.None, ThreeFingers: { Tap: Shortcut.None, Up: Shortcut.None, Down: Shortcut.None, Left: Shortcut.None, Right: Shortcut.None }, FourFingers: { Tap: Shortcut.None, Up: Shortcut.None, Down: Shortcut.None, Left: Shortcut.None, Right: Shortcut.None } });
        static TouchMode Heard(TouchMode m, long now) { m.Heard(now); return m; }

        check("battery: report is checked", TrackpadReader.ParseBattery(new byte[] { 0x47, 0x55 }) == 85 && TrackpadReader.ParseBattery(new byte[] { 0x47, 0 }) == 0 && TrackpadReader.ParseBattery(new byte[] { 0x47, 100 }) == 100
            && TrackpadReader.ParseBattery(new byte[] { 0x47, 101 }) == null && TrackpadReader.ParseBattery(new byte[] { 0xD7, 1 }) == null && TrackpadReader.ParseBattery(new byte[] { 0x47 }) == null);
    }
}
