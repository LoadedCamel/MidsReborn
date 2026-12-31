using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
[DefaultEvent(nameof(CheckedChanged))]
public sealed class MidsSettingsCheckBox : Control
{
    private bool _checked;

    public event EventHandler? CheckedChanged;

    [DefaultValue(false)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public MidsSettingsCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = new Font("Segoe UI", 9.25f);
        Size = new Size(66, 26);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
        ThemeManager.ThemeChanged += HandleThemeChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= HandleThemeChanged;
        base.Dispose(disposing);
    }

    protected override void OnClick(EventArgs e)
    {
        Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space)
        {
            Checked = !Checked;
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var boxSize = (int)Math.Round(16 * DeviceDpi / 96f);
        var box = new Rectangle(1, (Height - boxSize) / 2, boxSize, boxSize);
        using var fill = new SolidBrush(Checked ? palette.AccentStrong : palette.Input);
        using var border = new Pen(Focused ? palette.Focus : palette.Border);
        e.Graphics.FillRectangle(fill, box);
        e.Graphics.DrawRectangle(border, box);
        if (Checked)
        {
            using var check = new Pen(palette.Text, Math.Max(1.5f, DeviceDpi / 64f))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            e.Graphics.DrawLines(check,
            new Point[]
            {
                new Point(box.Left + box.Width / 4, box.Top + box.Height / 2),
                new Point(box.Left + box.Width * 2 / 5, box.Bottom - box.Height / 4),
                new Point(box.Right - box.Width / 5, box.Top + box.Height / 4)
            });
        }
        TextRenderer.DrawText(e.Graphics, Text, Font,
            new Rectangle(box.Right + 7, 0, Math.Max(1, Width - box.Right - 7), Height),
            Enabled ? palette.Text : palette.DisabledText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
        {
            ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(box.Right + 5, 2, Math.Max(1, Width - box.Right - 7), Height - 4));
        }
    }

    private void HandleThemeChanged() => Invalidate();
}
