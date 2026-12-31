using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.Core.Utils;

namespace Mids_Reborn.UI.Controls.Test;

public class MidsToolTip : ToolTip
{
    #region Constants

    private const int DefaultCornerRadius = 8;
    private const int DefaultPadding = 8;
    private const int DefaultMaxWidth = 360;
    private const int BodyDescentAllowance = 4;
    private const int PositionedDisplayDuration = short.MaxValue;
    private const int TitleGap = 6;
    private const int OutlineThickness = 1;

    #endregion

    #region Instance Fields

    private int _cornerRadius = DefaultCornerRadius;
    private int _padding = DefaultPadding;
    private int _maxWidth = DefaultMaxWidth;

    private Color _backColorTop = Color.FromArgb(16,18,21);
    private Color _backColorBottom = Color.FromArgb(11,13,16);
    private Color _borderColor = Color.FromArgb(58,65,75);
    private Color _titleColor = Color.FromArgb(241,244,249);
    private Color _textColor = Color.FromArgb(227,232,238);

    private Font _contentFont = new Font("Segoe UI", 9f);
    private Font? _titleFont;

    private string? _activeText;                 // last text passed to Show(...)
    private IWin32Window? _activeWindow;         // last window passed to Show(...)
    private bool _inPopup;                       // guard re-entrancy
    private readonly List<Control> _positionedHosts = [];
    private Rectangle _positionedTarget;
    private Rectangle _positionedScreenBounds;
    private Point _positionedPointer;
    private string? _positionedTitle;
    private IntPtr _paintWindow;
    private readonly WinApi.WindowSubclassCallback _windowCallback;
    private bool _movingPopup;

    #endregion

    #region Public Properties

    [Category("Appearance")]
    [DefaultValue(DefaultCornerRadius)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set => _cornerRadius = Math.Max(0, value);
    }

    [Category("Layout")]
    [DefaultValue(DefaultPadding)]
    public int PaddingLogical
    {
        get => _padding;
        set => _padding = Math.Max(0, value);
    }

    [Category("Layout")]
    [DefaultValue(DefaultMaxWidth)]
    public int MaxWidth
    {
        get => _maxWidth;
        set => _maxWidth = Math.Max(120, value);
    }

    [Category("Appearance")]
    public Color BackColorTop
    {
        get => _backColorTop;
        set => _backColorTop = value;
    }

    [Category("Appearance")]
    public Color BackColorBottom
    {
        get => _backColorBottom;
        set => _backColorBottom = value;
    }

    [Category("Appearance")]
    public Color BorderColor
    {
        get => _borderColor;
        set => _borderColor = value;
    }

    [Category("Appearance")]
    public Color TitleColor
    {
        get => _titleColor;
        set => _titleColor = value;
    }

    [Category("Appearance")]
    public Color TextColor
    {
        get => _textColor;
        set => _textColor = value;
    }

    /// <summary>
    /// Font used for the body text.
    /// </summary>
    [Category("Appearance")]
    public Font ContentFont
    {
        get => _contentFont;
        set => _contentFont = value;
    }

    /// <summary>
    /// Optional override for the title font. If null, uses bold of <see cref="ContentFont"/>.
    /// </summary>
    [Category("Appearance")]
    public Font? TitleFont
    {
        get => _titleFont;
        set => _titleFont = value;
    }

    #endregion

    #region Constructor

    public MidsToolTip()
    {
        _windowCallback = TooltipWindowMessage;
        OwnerDraw = true;
        IsBalloon = false;
        UseAnimation = false;
        UseFading = false;

        // Delay only controls when an associated tooltip first appears. Data
        // View hover targets use ShowAvoiding, which remains visible until the
        // owning control explicitly hides or replaces it.
        AutomaticDelay = 200;
        AutoPopDelay = 6000;
        InitialDelay = 600;
        ReshowDelay = 150;

        Draw += OnDraw;
        Popup += OnPopupMeasure;
    }

    [Browsable(false), EditorBrowsable(EditorBrowsableState.Never)]
    public new bool OwnerDraw
    {
        get => true;
        set { base.OwnerDraw = true; } // ignore attempts to disable
    }

    #endregion

    #region Show/Hide (cache dynamic text)

    // Cache the text for every Show(...) overload so Popup can size properly.

    public new void Show(string text, IWin32Window window)
        {
            _activeText = text;
            _activeWindow = window;
            base.Show(text, window);
        }

        public new void Show(string text, IWin32Window window, int duration)
        {
            _activeText = text;
            _activeWindow = window;
            base.Show(text, window, duration);
        }

        public new void Show(string text, IWin32Window window, Point point)
        {
            _activeText = text;
            _activeWindow = window;
            base.Show(text, window, point);
        }

        public new void Show(string text, IWin32Window window, Point point, int duration)
        {
            _activeText = text;
            _activeWindow = window;
            base.Show(text, window, point, duration);
        }

        public new void Show(string text, IWin32Window window, int x, int y)
        {
            _activeText = text;
            _activeWindow = window;
            base.Show(text, window, x, y);
        }

        public new void Show(string text, IWin32Window window, int x, int y, int duration)
        {
            _activeText = text;
            _activeWindow = window;
            base.Show(text, window, x, y, duration);
        }

    public new void Hide(IWin32Window window)
    {
        if (ReferenceEquals(window, _activeWindow))
        {
            UntrackPositionedHosts();
            _activeText = null;
            _activeWindow = null;
            DetachPaintWindow();
        }
        base.Hide(window);
    }

    /// <summary>Convenience for client-point shows.</summary>
    public void ShowAt(Control relativeTo, string text, Point clientLocation, int durationMs = 4000)
        => Show(text, relativeTo, clientLocation, durationMs);

    public void ShowClamped(Control relativeTo, string text, Point preferredClientLocation, int durationMs = 4000)
    {
        if (relativeTo == null)
        {
            return;
        }

        var tooltipSize = MeasureTooltip(relativeTo, text);
        var preferredScreenPoint = relativeTo.PointToScreen(preferredClientLocation);
        var workingArea = Screen.FromControl(relativeTo).WorkingArea;
        var dpi = relativeTo.DeviceDpi / 96f;
        var margin = Math.Max(8, (int)Math.Round(8 * dpi));

        var clampedScreenX = Math.Max(
            workingArea.Left + margin,
            Math.Min(preferredScreenPoint.X, workingArea.Right - tooltipSize.Width - margin));

        var clampedScreenY = Math.Max(
            workingArea.Top + margin,
            Math.Min(preferredScreenPoint.Y, workingArea.Bottom - tooltipSize.Height - margin));

        var clampedClientPoint = relativeTo.PointToClient(new Point(clampedScreenX, clampedScreenY));
        Show(text, relativeTo, clampedClientPoint.X, clampedClientPoint.Y, durationMs);
    }

    /// <summary>
    /// Shows a tooltip near the hovered area without covering its pointer.
    /// Compact rows are kept clear; tall cards use a local hover band rather
    /// than pushing the popup past the entire card. Native tooltips otherwise reposition over
    /// the owner near a screen edge, which can generate a MouseLeave/MouseEnter
    /// loop and make an owner-drawn tooltip appear to blink.
    /// </summary>
    public void ShowAvoiding(
        Control relativeTo,
        string text,
        Rectangle avoidClientBounds,
        Point pointerClientLocation)
    {
        if (relativeTo == null || relativeTo.IsDisposed || !relativeTo.Visible || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var avoidScreenBounds = relativeTo.RectangleToScreen(avoidClientBounds);
        var pointerScreenLocation = relativeTo.PointToScreen(pointerClientLocation);
        var workingArea = Screen.FromPoint(pointerScreenLocation).WorkingArea;
        var dpi = relativeTo.DeviceDpi / 96f;
        var margin = Math.Max(8, (int)Math.Round(8 * dpi));
        var gap = Math.Max(10, (int)Math.Round(10 * dpi));
        // Callers can report every move, including after a refresh or scroll.
        // Do not reopen a stable popup for tiny pointer movements.
        if (_positionedHosts.Count > 0 && ReferenceEquals(relativeTo, _activeWindow) &&
            text == _activeText && ToolTipTitle == _positionedTitle &&
            avoidScreenBounds == _positionedTarget &&
            Math.Abs(pointerScreenLocation.X - _positionedPointer.X) < gap &&
            Math.Abs(pointerScreenLocation.Y - _positionedPointer.Y) < gap &&
            !_positionedScreenBounds.Contains(pointerScreenLocation)) return;

        var tooltipSize = MeasureTooltip(relativeTo, text);
        var screenLocation = CalculateAvoidingScreenLocation(
            tooltipSize,
            avoidScreenBounds,
            pointerScreenLocation,
            workingArea,
            margin,
            gap);
        var clientLocation = relativeTo.PointToClient(screenLocation);
        var moved = false;
        if (ReferenceEquals(relativeTo, _activeWindow) && text == _activeText && ToolTipTitle == _positionedTitle &&
            tooltipSize == _positionedScreenBounds.Size && _paintWindow != IntPtr.Zero && WinApi.IsWindowVisible(_paintWindow))
        {
            // Show() temporarily bypasses owner drawing during native tracking updates.
            // Move the already-painted popup instead of reactivating its native tooltip.
            _movingPopup = true;
            try
            {
                moved = WinApi.SetWindowPos(_paintWindow, IntPtr.Zero, screenLocation.X, screenLocation.Y, 0, 0,
                    WinApi.SetWindowPositionOptions.IgnoreResize | WinApi.SetWindowPositionOptions.IgnoreZOrder |
                    WinApi.SetWindowPositionOptions.DoNotActivate);
            }
            finally { _movingPopup = false; }
        }
        if (!moved)
        {
            if (_activeWindow != null) Hide(_activeWindow);
            Show(text, relativeTo, clientLocation.X, clientLocation.Y, PositionedDisplayDuration);
        }
        _positionedTarget = avoidScreenBounds;
        _positionedPointer = pointerScreenLocation;
        _positionedTitle = ToolTipTitle;
        _positionedScreenBounds = new Rectangle(screenLocation, tooltipSize);
        if (_positionedHosts.Count == 0)
        {
            for (Control? host = relativeTo; host != null; host = host.Parent)
            {
                _positionedHosts.Add(host);
                host.LocationChanged += PositionedHostChanged;
                host.SizeChanged += PositionedHostChanged;
                host.VisibleChanged += PositionedHostChanged;
                host.ParentChanged += PositionedHostChanged;
                host.Disposed += PositionedHostChanged;
                if (host is Form form) form.Deactivate += PositionedHostChanged;
            }
        }

        // The duration overload creates a managed dismissal timer. A Data View
        // tooltip is instead governed by its row/card hit target, so stop that
        // timer and let MouseLeave or a target change call Hide.
        StopTimer();
    }

    private void PositionedHostChanged(object? sender, EventArgs e)
    {
        if (_activeWindow != null) Hide(_activeWindow);
    }

    private void UntrackPositionedHosts()
    {
        foreach (var host in _positionedHosts)
        {
            host.LocationChanged -= PositionedHostChanged;
            host.SizeChanged -= PositionedHostChanged;
            host.VisibleChanged -= PositionedHostChanged;
            host.ParentChanged -= PositionedHostChanged;
            host.Disposed -= PositionedHostChanged;
            if (host is Form form) form.Deactivate -= PositionedHostChanged;
        }
        _positionedHosts.Clear();
        _positionedScreenBounds = Rectangle.Empty;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DetachPaintWindow();
            UntrackPositionedHosts();
        }
        base.Dispose(disposing);
    }

    private IntPtr TooltipWindowMessage(IntPtr window, uint message, UIntPtr wParam,
        IntPtr lParam, UIntPtr subclassId, UIntPtr referenceData)
    {
        // WinForms otherwise snaps WM_MOVE back to the position stored by the last Show().
        // Only our explicit moves bypass that handler; all normal tooltip behavior is retained.
        if (_movingPopup && message == 0x0003 /* WM_MOVE */) return IntPtr.Zero;
        if (message == 0x0082 /* WM_NCDESTROY */) DetachPaintWindow();
        return WinApi.DefSubclassProc(window, message, wParam, lParam);
    }

    private void DetachPaintWindow()
    {
        if (_paintWindow == IntPtr.Zero) return;
        WinApi.RemoveWindowSubclass(_paintWindow, _windowCallback, new UIntPtr(1));
        _paintWindow = IntPtr.Zero;
    }

    internal static Point CalculateAvoidingScreenLocation(
        Size tooltipSize,
        Rectangle avoidScreenBounds,
        Point pointerScreenLocation,
        Rectangle workingArea,
        int margin,
        int gap)
    {
        margin = Math.Max(0, margin);
        gap = Math.Max(1, gap);
        var width = Math.Max(1, tooltipSize.Width);
        var height = Math.Max(1, tooltipSize.Height);
        var minX = workingArea.Left + margin;
        var maxX = workingArea.Right - margin - width;
        var minY = workingArea.Top + margin;
        var maxY = workingArea.Bottom - margin - height;

        // A whole outcome/enhancement card can be hundreds of pixels tall.
        // Avoid only the local hovered band in that case, not its remote edges.
        if (avoidScreenBounds.Height > gap * 4)
        {
            avoidScreenBounds = Rectangle.FromLTRB(avoidScreenBounds.Left,
                Math.Max(avoidScreenBounds.Top, pointerScreenLocation.Y - gap),
                avoidScreenBounds.Right,
                Math.Min(avoidScreenBounds.Bottom, pointerScreenLocation.Y + gap));
        }

        var rightOfPointer = pointerScreenLocation.X + gap;
        var leftOfPointer = pointerScreenLocation.X - width - gap;
        var x = rightOfPointer <= maxX
            ? rightOfPointer
            : leftOfPointer >= minX
                ? leftOfPointer
                : ClampToRange(avoidScreenBounds.Left, minX, maxX);

        var below = avoidScreenBounds.Bottom + gap;
        var above = avoidScreenBounds.Top - height - gap;
        var fitsBelow = below <= maxY;
        var fitsAbove = above >= minY;
        var y = fitsBelow
            ? below
            : fitsAbove
                ? above
                : pointerScreenLocation.Y >= workingArea.Top + workingArea.Height / 2
                    ? minY
                    : maxY;

        var candidate = new Rectangle(x, y, width, height);
        if (candidate.Contains(pointerScreenLocation))
        {
            if (leftOfPointer >= minX)
            {
                x = leftOfPointer;
            }
            else if (rightOfPointer <= maxX)
            {
                x = rightOfPointer;
            }
        }

        return new Point(ClampToRange(x, minX, maxX), ClampToRange(y, minY, maxY));
    }

    private static int ClampToRange(int value, int minimum, int maximum)
        => maximum < minimum ? minimum : Math.Clamp(value, minimum, maximum);

    #endregion

    #region Popup (measure)

        private void OnPopupMeasure(object? sender, PopupEventArgs e)
        {
            if (_inPopup) return; // guard (defensive)
            _inPopup = true;

            try
            {
            e.ToolTipSize = MeasureTooltip(e.AssociatedControl);
        }
        finally
        {
            _inPopup = false;
        }
        }

        #endregion

        #region Draw (render)

        private void OnDraw(object? sender, DrawToolTipEventArgs e)
        {
            var dc = e.Graphics.GetHdc();
            try
            {
                var window = WinApi.WindowFromDC(dc);
                if (window != IntPtr.Zero && window != _paintWindow)
                {
                    DetachPaintWindow();
                    if (WinApi.SetWindowSubclass(window, _windowCallback, new UIntPtr(1), UIntPtr.Zero))
                        _paintWindow = window;
                }
            }
            finally { e.Graphics.ReleaseHdc(dc); }

            var bounds = e.Bounds;
            if (_paintWindow != IntPtr.Zero && WinApi.GetClientRect(_paintWindow, out var client))
                bounds = Rectangle.FromLTRB(client.Left, client.Top, client.Right, client.Bottom);
            using var buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, bounds);
            var g = buffer.Graphics;
            // Rounded paths alone leave native background pixels around their corners.
            g.Clear(BackColorTop);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            float dpi = e.AssociatedControl.DeviceDpi / 96f;
            int pad = (int)Math.Round(_padding * dpi);
            int corner = (int)Math.Round(_cornerRadius * dpi);
            int outline = Math.Max(1, (int)Math.Round(OutlineThickness * dpi));
            int titleGapPx = (int)Math.Round(TitleGap * dpi);

            var rect = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);

            using var path = CreateRoundedRectPath(rect, corner);
            using var bg = new LinearGradientBrush(rect, BackColorTop, BackColorBottom, LinearGradientMode.Vertical);
            using var pen = new Pen(BorderColor, outline);

            g.FillPath(bg, path);
            g.DrawPath(pen, path);

            // Content area
            var content = Rectangle.Inflate(rect, -pad, -pad);
            int x = content.Left;
            int y = content.Top;

            string? title = string.IsNullOrWhiteSpace(ToolTipTitle) ? null : ToolTipTitle;
            using var titleFont = title is null ? null : (TitleFont ?? new Font(ContentFont, FontStyle.Bold));

            if (title is not null && titleFont is not null)
            {
                var titleFlags = TextFormatFlags.NoPrefix
                               | TextFormatFlags.EndEllipsis
                               | TextFormatFlags.TextBoxControl
                               | TextFormatFlags.PreserveGraphicsClipping
                               | TextFormatFlags.PreserveGraphicsTranslateTransform;

                var titleRect = new Rectangle(x, y, content.Right - x, titleFont.Height + 2);
                TextRenderer.DrawText(g, title, titleFont, titleRect, TitleColor, titleFlags);
                y += titleRect.Height + titleGapPx;
            }

            var bodyFlags = TextFormatFlags.NoPadding
                          | TextFormatFlags.NoPrefix
                          | TextFormatFlags.WordBreak
                          | TextFormatFlags.PreserveGraphicsClipping
                          | TextFormatFlags.PreserveGraphicsTranslateTransform;

            var bodyRect = Rectangle.FromLTRB(x, y, content.Right, content.Bottom);
            TextRenderer.DrawText(g, e.ToolTipText, ContentFont, bodyRect, TextColor, bodyFlags);
            buffer.Render();
        }

        #endregion

    #region Helpers

    private Size MeasureTooltip(Control associatedControl, string? overrideBody = null)
    {
        string body = !string.IsNullOrEmpty(overrideBody)
            ? overrideBody
            : !string.IsNullOrEmpty(_activeText)
                ? _activeText!
                : (GetToolTip(associatedControl) ?? string.Empty);

        string? title = string.IsNullOrWhiteSpace(ToolTipTitle) ? null : ToolTipTitle;
        using var titleFont = title is null ? null : (TitleFont ?? new Font(ContentFont, FontStyle.Bold));
        using var g = associatedControl.CreateGraphics();

        float dpi = associatedControl.DeviceDpi / 96f;
        int pad = (int)Math.Round(_padding * dpi);
        int corner = (int)Math.Round(_cornerRadius * dpi);
        int outline = Math.Max(1, (int)Math.Round(OutlineThickness * dpi));
        int maxW = (int)Math.Round(_maxWidth * dpi);
        int titleGapPx = (int)Math.Round(TitleGap * dpi);
        int bodyDescentAllowancePx = Math.Max(1, (int)Math.Round(BodyDescentAllowance * dpi));
        int screenLimitedWidth = Math.Max(120, Screen.FromControl(associatedControl).WorkingArea.Width - pad * 4);
        maxW = Math.Min(maxW, screenLimitedWidth);

        var flags = TextFormatFlags.NoPadding
                  | TextFormatFlags.NoPrefix
                  | TextFormatFlags.PreserveGraphicsClipping
                  | TextFormatFlags.PreserveGraphicsTranslateTransform;

        Size bodySize = TextRenderer.MeasureText(g, body, ContentFont, new Size(maxW, int.MaxValue),
            flags | TextFormatFlags.WordBreak);

        Size titleSize = Size.Empty;
        if (title is not null && titleFont is not null)
        {
            titleSize = TextRenderer.MeasureText(g, title, titleFont, new Size(maxW, int.MaxValue),
                (flags & ~TextFormatFlags.WordBreak) | TextFormatFlags.EndEllipsis);
        }

        int textBlockWidth = Math.Min(maxW, Math.Max(bodySize.Width, titleSize.Width));
        int width = pad + textBlockWidth + pad + outline;
        // GDI word-wrap can paint descenders a few pixels below MeasureText's
        // reported body height; leave room inside the owner-drawn popup.
        int height = pad
                   + (titleSize.Height > 0 ? titleSize.Height + titleGapPx : 0)
                   + bodySize.Height
                   + bodyDescentAllowancePx
                   + pad + outline;

        width = Math.Max(width, corner * 2 + pad * 2);
        height = Math.Max(height, corner * 2 + pad * 2);
        return new Size(width, height);
    }

    private static GraphicsPath CreateRoundedRectPath(Rectangle bounds, int radius)
    {
            int r = Math.Max(0, radius);
            var path = new GraphicsPath();
            if (r == 0)
            {
                path.AddRectangle(bounds);
                path.CloseFigure();
                return path;
            }

            int d = r * 2;
            var arc = new Rectangle(bounds.Left, bounds.Top, d, d);

            path.AddArc(arc, 180, 90);              // TL
            arc.X = bounds.Right - d;
            path.AddArc(arc, 270, 90);              // TR
            arc.Y = bounds.Bottom - d;
            path.AddArc(arc, 0, 90);                // BR
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);               // BL
            path.CloseFigure();
            return path;
        }

        #endregion
}
