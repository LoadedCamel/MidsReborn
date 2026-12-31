using System.Drawing.Drawing2D;

namespace Mids_Reborn.UI.Controls;

/// <summary>
/// A compact, two-state toolbar button whose label and position indicator share
/// the standard themed vector-button surface.
/// </summary>
public sealed class MidsVectorModeButton : MidsVectorButton
{
    private bool _switchIsRight;

    public bool SwitchIsRight
    {
        get => _switchIsRight;
        set
        {
            if (_switchIsRight == value)
            {
                return;
            }

            _switchIsRight = value;
            Invalidate();
        }
    }

    protected override Rectangle GetLabelBounds(Rectangle bounds)
    {
        var indicatorHeight = Math.Max(7, (int)Math.Ceiling(bounds.Height * 0.3));
        return new Rectangle(bounds.X, bounds.Y, bounds.Width, Math.Max(1, bounds.Height - indicatorHeight));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var track = IndicatorTrackBounds;
        var thumb = IndicatorThumbBounds;
        if (track.IsEmpty || thumb.IsEmpty)
        {
            return;
        }

        var theme = CurrentTheme;
        using var trackPath = RoundedRect(track, track.Height / 2f);
        using var trackBrush = new SolidBrush(ControlPaint.Dark(theme.GradientBottom));
        using var trackOutline = new Pen(Color.FromArgb(170, theme.ForeColor));
        e.Graphics.FillPath(trackBrush, trackPath);
        e.Graphics.DrawPath(trackOutline, trackPath);

        using var thumbPath = RoundedRect(thumb, thumb.Height / 2f);
        using var thumbBrush = new SolidBrush(SwitchIsRight ? theme.ToggledBorderColor : theme.ForeColor);
        e.Graphics.FillPath(thumbBrush, thumbPath);
    }

    internal Rectangle IndicatorTrackBounds
    {
        get
        {
            if (Width < 20 || Height < 16)
            {
                return Rectangle.Empty;
            }

            var width = Math.Min(30, Math.Max(18, Width / 3));
            var height = Math.Max(3, Math.Min(5, Height / 6));
            return new Rectangle((Width - width) / 2, Height - height - 3, width, height);
        }
    }

    internal Rectangle IndicatorThumbBounds
    {
        get
        {
            var track = IndicatorTrackBounds;
            if (track.IsEmpty)
            {
                return Rectangle.Empty;
            }

            var width = Math.Max(7, track.Width / 3);
            var height = track.Height + 2;
            var x = SwitchIsRight ? track.Right - width : track.Left;
            return new Rectangle(x, track.Top - 1, width, height);
        }
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(Math.Min(bounds.Width, bounds.Height), radius * 2);
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
