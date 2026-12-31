namespace TrackpadMouse;

/// <summary>Keys pressed together, written like "Ctrl+Shift+T". No Windows calls, so it can be tested. Key 0 means only the modifiers.</summary>
public sealed record KeyCombo(bool Ctrl, bool Alt, bool Shift, bool Win, ushort Key)
{
    private static readonly Dictionary<ushort, string> Names = MakeNames();
    private static readonly Dictionary<string, ushort> Codes = Names.ToDictionary(n => n.Value, n => n.Key, StringComparer.OrdinalIgnoreCase);

    public bool IsEmpty => !Ctrl && !Alt && !Shift && !Win && Key == 0;

    /// <summary>Virtual key codes in the order of pressing.</summary>
    public ushort[] Keys => new (bool Used, ushort Code)[] { (Win, 0x5B), (Ctrl, 0x11), (Alt, 0x12), (Shift, 0x10), (Key != 0, Key) }.Where(k => k.Used).Select(k => k.Code).ToArray();

    public override string ToString() => string.Join('+', new[]
    {
        Win ? "Win" : "", Ctrl ? "Ctrl" : "", Alt ? "Alt" : "", Shift ? "Shift" : "", Key == 0 ? "" : Names.GetValueOrDefault(Key, $"0x{Key:X2}"),
    }.Where(name => name != ""));

    /// <summary>Null when the text does not name any keys, as in a damaged settings file.</summary>
    public static KeyCombo? Parse(string? text)
    {
        var combo = new KeyCombo(false, false, false, false, 0);
        foreach (var part in (text ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": combo = combo with { Ctrl = true }; continue;
                case "alt": combo = combo with { Alt = true }; continue;
                case "shift": combo = combo with { Shift = true }; continue;
                case "win": combo = combo with { Win = true }; continue;
            }
            if (combo.Key != 0 || !Codes.TryGetValue(part, out ushort key) && !IsCode(part, out key)) return null;
            combo = combo with { Key = key };
        }
        return combo.IsEmpty ? null : combo;
    }

    /// <summary>Keys that a keyboard sends with the "extended" mark; without it some programs take them for the number pad.</summary>
    public static bool IsExtended(ushort key) => key is >= 0x21 and <= 0x28 or 0x2C or 0x2D or 0x2E or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or >= 0xA6 and <= 0xB7;

    /// <summary>Not a mouse button, a modifier or a code with a special meaning.</summary>
    public static bool IsUsable(int key) => key is >= 0x08 and < 0xFF and not (>= 0x10 and <= 0x12) and not (0x5B or 0x5C) and not (>= 0xA0 and <= 0xA5) and not (0xE5 or 0xE7);

    private static bool IsCode(string text, out ushort key)
    {
        key = 0;
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && ushort.TryParse(text.AsSpan(2), System.Globalization.NumberStyles.AllowHexSpecifier, null, out key) && IsUsable(key);
    }

    private static Dictionary<ushort, string> MakeNames()
    {
        var names = new Dictionary<ushort, string>
        {
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause", [0x14] = "CapsLock", [0x1B] = "Esc", [0x20] = "Space",
            [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home", [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
            [0x2C] = "PrintScreen", [0x2D] = "Insert", [0x2E] = "Delete", [0x5D] = "Menu", [0x90] = "NumLock", [0x91] = "ScrollLock",
            [0x6A] = "Num*", [0x6B] = "NumPlus", [0x6D] = "Num-", [0x6E] = "Num.", [0x6F] = "Num/",
            [0xA6] = "BrowserBack", [0xA7] = "BrowserForward", [0xA8] = "BrowserRefresh", [0xAC] = "BrowserHome",
            [0xAD] = "Mute", [0xAE] = "VolumeDown", [0xAF] = "VolumeUp", [0xB0] = "NextTrack", [0xB1] = "PreviousTrack", [0xB2] = "StopMedia", [0xB3] = "PlayPause",
            [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/", [0xC0] = "`", [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
        };
        for (int i = 0; i < 10; i++) { names[(ushort)(0x30 + i)] = $"{i}"; names[(ushort)(0x60 + i)] = $"Num{i}"; }
        for (int i = 0; i < 26; i++) names[(ushort)(0x41 + i)] = $"{(char)('A' + i)}";
        for (int i = 1; i <= 24; i++) names[(ushort)(0x6F + i)] = $"F{i}";
        return names;
    }
}
