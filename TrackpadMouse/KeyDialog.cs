using System.Drawing;
using System.Windows.Forms;

namespace TrackpadMouse;

/// <summary>Asks for a key combination by pressing it. The Windows key is a tick, because Windows acts on it before a program sees it.</summary>
internal sealed class KeyDialog : Form
{
    /// <summary>Takes every key, also Tab, Enter, Esc and Alt+F4.</summary>
    private sealed class KeyBox : TextBox
    {
        public required Action<Keys> Pressed { get; init; }

        protected override bool ProcessCmdKey(ref Message message, Keys keys) { Pressed(keys); return true; }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.PrintScreen) Pressed(e.KeyData);   // Windows reports only its release
            base.OnKeyUp(e);
        }
    }

    private readonly CheckBox _win = NewTick("Win"), _ctrl = NewTick("Ctrl"), _alt = NewTick("Alt"), _shift = NewTick("Shift");
    private readonly KeyBox _box;
    private readonly Button _ok = new() { Text = Tr("keys.ok"), DialogResult = DialogResult.OK, AutoSize = true };
    private ushort _key;
    private bool _ticked;   // the user ticked modifiers by hand

    public KeyCombo Combo => new(_ctrl.Checked, _alt.Checked, _shift.Checked, _win.Checked, _key);

    public KeyDialog(string title, KeyCombo? present)
    {
        (Text, FormBorderStyle, StartPosition, TopMost) = (title, FormBorderStyle.FixedDialog, FormStartPosition.CenterScreen, true);
        (MinimizeBox, MaximizeBox, ShowInTaskbar, AutoSize, AutoSizeMode) = (false, false, false, true, AutoSizeMode.GrowAndShrink);
        (AutoScaleDimensions, AutoScaleMode) = (new SizeF(96, 96), AutoScaleMode.Dpi);
        Font = SystemFonts.MessageBoxFont!;

        _box = new KeyBox { Pressed = Press, ReadOnly = true, ImeMode = ImeMode.Disable, TextAlign = HorizontalAlignment.Center, Anchor = AnchorStyles.Left | AnchorStyles.Right, BackColor = SystemColors.Window };
        var ticks = Row(FlowDirection.LeftToRight, _win, _ctrl, _alt, _shift);
        var cancel = new Button { Text = Tr("keys.cancel"), DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = Row(FlowDirection.RightToLeft, cancel, _ok);
        buttons.Anchor = AnchorStyles.Right;
        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Padding = new Padding(12) };
        layout.Controls.Add(new Label { Text = Tr("keys.hint"), AutoSize = true, MaximumSize = new Size(360, 0), Margin = new Padding(3, 3, 3, 9) });
        layout.Controls.Add(_box);
        layout.Controls.Add(ticks);
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        if (present != null) (_win.Checked, _ctrl.Checked, _alt.Checked, _shift.Checked, _key) = (present.Win, present.Ctrl, present.Alt, present.Shift, present.Key);
        foreach (var tick in new[] { _win, _ctrl, _alt, _shift }) tick.Click += (_, _) => { _ticked = true; ShowCombo(); };
        ShowCombo();
        ActiveControl = _box;
        Shown += (_, _) => Activate();
    }

    /// <summary>Replaces what was pressed before. Only modifiers ticked by hand stay when a key is pressed without any.</summary>
    public void Press(Keys keys)
    {
        int key = (int)(keys & Keys.KeyCode);
        if (!KeyCombo.IsUsable(key)) return;   // a modifier alone: the real key follows
        _key = (ushort)key;
        if ((keys & Keys.Modifiers) != 0 || !_ticked)
        {
            (_ctrl.Checked, _alt.Checked, _shift.Checked) = (keys.HasFlag(Keys.Control), keys.HasFlag(Keys.Alt), keys.HasFlag(Keys.Shift));
            if (!_ticked) _win.Checked = false;
            _ticked = _win.Checked;
        }
        ShowCombo();
    }

    private void ShowCombo()
    {
        _box.Text = Combo.IsEmpty ? Tr("keys.none") : Combo.ToString();
        _ok.Enabled = !Combo.IsEmpty;
    }

    /// <summary>As if the user clicked the box with this name; for tests.</summary>
    public void Tick(string name)
    {
        var tick = new[] { _win, _ctrl, _alt, _shift }.Single(t => t.Text == name);
        tick.Checked = !tick.Checked;
        _ticked = true;
        ShowCombo();
    }

    private static CheckBox NewTick(string text) => new() { Text = text, AutoSize = true };

    private static FlowLayoutPanel Row(FlowDirection direction, params Control[] controls)
    {
        var row = new FlowLayoutPanel { FlowDirection = direction, AutoSize = true, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }
}
