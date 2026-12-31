using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TrackpadMouse;

/// <summary>Sends mouse actions and shortcuts to Windows.</summary>
internal static class MouseOutput
{
    private static readonly WindowMover Mover = new();
    private static readonly WindowHider Hider = new();
    private const ushort Win = 0x5B, Ctrl = 0x11, Tab = 0x09, Left = 0x25, Right = 0x27, D = 0x44, Alt = 0x12, Up = 0x26, F4 = 0x73, A = 0x41, S = 0x53, PlayPause = 0xB3;

    // Win+Home and Win+N do nothing on some Windows 11 computers, so these two do not use keys.
    private static readonly MouseAction HideOthers = new MouseAction.Press(Shortcut.HideOthers), Notifications = new MouseAction.Press(Shortcut.NotificationCenter);

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseInput { public int X, Y, Data; public uint Flags, Time; public IntPtr ExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public IntPtr ExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputData { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Input { public uint Type; public InputData Data; }   // type 0 = mouse, 1 = keyboard

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    public static bool ControlDown => GetAsyncKeyState(Ctrl) < 0;

    public static Input[] Translate(MouseAction action) => action switch
    {
        MouseAction.Move m => Mouse(new MouseInput { X = m.X, Y = m.Y, Flags = 0x0001 }),
        MouseAction.Button { Which: MouseButton.Left } b => Mouse(new MouseInput { Flags = b.Down ? 0x0002u : 0x0004u }),
        MouseAction.Button { Which: MouseButton.Middle } b => Mouse(new MouseInput { Flags = b.Down ? 0x0020u : 0x0040u }),
        MouseAction.Button b => Mouse(new MouseInput { Flags = b.Down ? 0x0008u : 0x0010u }),
        MouseAction.Scroll s => Mouse(new MouseInput { Data = s.Amount, Flags = s.Horizontal ? 0x1000u : 0x0800u }),
        MouseAction.PressKeys k => Keys(k.Combo.Keys),
        MouseAction.Press p => p.Which switch
        {
            Shortcut.NextDesktop => Keys(Win, Ctrl, Right),
            Shortcut.PreviousDesktop => Keys(Win, Ctrl, Left),
            Shortcut.TaskView => Keys(Win, Tab),
            Shortcut.ShowDesktop => Keys(Win, D),
            Shortcut.Search => Keys(Win, S),
            Shortcut.QuickSettings => Keys(Win, A),
            Shortcut.PlayPause => Keys(PlayPause),
            Shortcut.SwitchApp => Keys(Alt, Tab),
            Shortcut.NewDesktop => Keys(Win, Ctrl, D),
            Shortcut.CloseDesktop => Keys(Win, Ctrl, F4),
            Shortcut.SnapLeft => Keys(Win, Left),
            Shortcut.SnapRight => Keys(Win, Right),
            Shortcut.Maximize => Keys(Win, Up),
            // The side buttons of a mouse: they act on the window under the pointer, like scrolling.
            Shortcut.PageBack => SideButton(1),
            Shortcut.PageForward => SideButton(2),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        },
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>False when Windows refused, which is harmless.</summary>
    public static bool Send(List<MouseAction> actions)
    {
        foreach (var move in actions.OfType<MouseAction.MoveWindow>()) Mover.Handle(move);
        if (actions.Contains(HideOthers)) Hider.Toggle();
        if (actions.Contains(Notifications)) Task.Run(OpenNotifications);   // starting a program must not hold up the pointer
        var inputs = actions.Where(a => a is not MouseAction.MoveWindow && a != HideOthers && a != Notifications).SelectMany(Translate).ToArray();
        return inputs.Length == 0 || SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }

    private static void OpenNotifications()
    {
        try { Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "ms-actioncenter:")?.Dispose(); }
        catch (Win32Exception) { }   // harmless, like a refused key
    }

    private static Input[] Mouse(MouseInput mouse) => new[] { new Input { Data = new InputData { Mouse = mouse } } };

    private static Input[] SideButton(int button) =>
        Mouse(new MouseInput { Data = button, Flags = 0x0080 }).Concat(Mouse(new MouseInput { Data = button, Flags = 0x0100 })).ToArray();

    /// <summary>Presses the keys in order and releases them in reverse, in one batch so none can stay down.</summary>
    private static Input[] Keys(params ushort[] keys) =>
        keys.Select(k => Key(k, false)).Concat(keys.Reverse().Select(k => Key(k, true))).ToArray();

    private static Input Key(ushort key, bool up) => new()
    {
        Type = 1,
        Data = new InputData { Key = new KeyInput { Key = key, Flags = (KeyCombo.IsExtended(key) ? 1u : 0u) | (up ? 2u : 0u) } },   // 1 = extended key, 2 = key up
    };
}
