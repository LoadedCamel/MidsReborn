using System.ComponentModel;
using System.Drawing.Drawing2D;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls
{
    public sealed partial class MidsPopupDisplay : UserControl
    {
        #region Nested types

        public enum PlacementBias
        {
            Auto,
            PreferBelow,
            PreferAbove,
            PreferLeft,
            PreferRight,
            Point // anchor.X, anchor.Y treated as a point (no size)
        }

        #endregion

        #region Fields

        // Rendering flags to emulate: Top/Left, no clipping to rect (like StringFormatFlags.NoClip)
        private const TextFormatFlags BaseFlags =
            TextFormatFlags.Top |
            TextFormatFlags.Left |
            TextFormatFlags.NoClipping;

        private const TextFormatFlags ColumnBaseFlags =
            TextFormatFlags.Top |
            TextFormatFlags.Left;

        private const TextFormatFlags MeasureTight =
            TextFormatFlags.Top | TextFormatFlags.Left | TextFormatFlags.NoClipping |
            TextFormatFlags.TextBoxControl;

        private const int ColumnGap = 8;
        private const int MinimumReadableWidth = 300;
        private const int MaximumReadableWidth = 560;
        private const float MaxClientWidthFraction = 0.65f;
        private const int ChromePadding = 5;
        private const int BorderWidth = 2;
        private const int CornerRadius = 7;
        private const float MinimumContentScale = 0.95f;
        private const float MaximumContentScale = 1.18f;

        private PopUp.PopupData _popupData;
        private PickerControl.EnhUniqueStatus? _enhUniqueStatus;

        private bool _wrapColumnsThisLayout;
        private float _columnPosition = 0.5f; // 0..1; relative to content width
        private bool _columnRight;
        private int _internalPadding = 3;
        private int _sectionPadding = 8;
        private int _scrollY;
        private float _contentScale = 1f;
        private Font? _baseFont;
        private Font? _scaledFont;
        private bool _applyingScaledFont;
        private PopupLayoutDiagnostics _layoutDiagnostics = PopupLayoutDiagnostics.Empty;
        private int _compactColumns = 1;
        private int _compactHeightLimit = int.MaxValue;

        private readonly record struct MeasuredPopupLine(
            PopUp.StringValue Source,
            Rectangle TextBounds,
            Rectangle ColumnBounds,
            TextFormatFlags TextFlags,
            TextFormatFlags ColumnFlags,
            int Height,
            int VisualLineCount);

        #endregion

        #region Public state

        public int EIdx = -1;
        public int HIdx = -1;
        public int PIdx = -1;
        public int PsIdx = -1;

        #endregion

        #region Events

        public event EventHandler? Opened;
        public event EventHandler? Closed;

        #endregion

        #region Constructor

        public MidsPopupDisplay()
        {
            InitializeComponent();
            SetStyle(ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw
                   | ControlStyles.UserPaint
                   | ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.SupportsTransparentBackColor, true);

            BackColor = Color.LightYellow;
            ForeColor = Color.Black;
            BackColorChanged += (_, _) => Invalidate();
            ForeColorChanged += (_, _) => Invalidate();
            FontChanged += (_, _) =>
            {
                CaptureBaseFont();
                Invalidate();
            };
            SizeChanged += (_, _) => UpdateRoundedRegion();

            if (!DesignMode)
            {
                ThemeManager.ThemeChanged += ThemeManagerOnThemeChanged;
                ApplyTheme();
            }
        }

        #endregion

        #region Properties

        public bool HasContent { get; private set; }
        public bool IsOpen => Visible && HasContent;
        internal PopupLayoutDiagnostics LayoutDiagnostics => _layoutDiagnostics;

        private DataViewTheme CurrentTheme =>
            DesignMode
                ? ThemeManager.DesignTime.DataView
                : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

        private float DpiScale => DeviceDpi / 96f;
        private float EffectiveScale => DpiScale * _contentScale;
        private int ColumnGapPx => ScalePx(ColumnGap);
        private int MinimumReadableWidthPx => ScalePx(MinimumReadableWidth);
        private int MaximumReadableWidthPx => ScalePx(MaximumReadableWidth);
        private int ChromePaddingPx => ScalePx(ChromePadding);
        private int BorderWidthPx => Math.Max(1, ScalePx(BorderWidth));
        private int CornerRadiusPx => Math.Max(1, ScalePx(CornerRadius));
        private int InternalPaddingPx => ScalePx(_internalPadding);
        private int SectionPaddingPx => ScalePx(_sectionPadding);
        private int ContentInset => Math.Max(0, ChromePaddingPx + BorderWidthPx);

        [Browsable(true)]
        [DefaultValue(0)]
        public int ScrollY
        {
            get => _scrollY;
            set
            {
                if (_scrollY == value) return;
                _scrollY = value;
                Invalidate();
            }
        }

        [Browsable(true)]
        [DefaultValue(0.5f)]
        public float ColumnPosition
        {
            get => _columnPosition;
            set
            {
                var v = Math.Max(0f, Math.Min(1f, value));
                if (Math.Abs(v - _columnPosition) < float.Epsilon) return;
                _columnPosition = v;
                Invalidate();
            }
        }

        [Browsable(true)]
        [DefaultValue(1f)]
        public float ContentScale
        {
            get => _contentScale;
            set
            {
                var clamped = Math.Clamp(value, MinimumContentScale, MaximumContentScale);
                if (Math.Abs(clamped - _contentScale) < 0.001f) return;

                _contentScale = clamped;
                ApplyScaledFont();
                UpdateRoundedRegion();
                Invalidate();
            }
        }

        [Browsable(true)]
        [DefaultValue(false)]
        public bool ColumnRight
        {
            get => _columnRight;
            set
            {
                if (_columnRight == value) return;
                _columnRight = value;
                Invalidate();
            }
        }

        [Browsable(true)]
        [DefaultValue(8)]
        public int SectionPadding
        {
            get => _sectionPadding;
            set
            {
                if (_sectionPadding == value) return;
                _sectionPadding = Math.Max(0, value);
                Invalidate();
            }
        }

        [Browsable(true)]
        [DefaultValue(3)]
        public int InternalPadding
        {
            get => _internalPadding;
            set
            {
                if (_internalPadding == value) return;
                _internalPadding = Math.Max(0, value);
                Invalidate();
            }
        }

        #endregion

        #region Public API

        public void SetPopup(PopUp.PopupData data, PickerControl.EnhUniqueStatus? status = null)
        {
            _popupData = data;
            _enhUniqueStatus = status;
            _layoutDiagnostics = PopupLayoutDiagnostics.Empty;
            _compactColumns = 1;
            _compactHeightLimit = int.MaxValue;
            HasContent = data.Sections is { Length: > 0 } &&
                         Array.Exists(data.Sections, s => s.Content is { Length: > 0 });
            Invalidate();
        }

        internal Size MeasureForDiagnostics(int? maximumWidth = null)
        {
            using var graphics = CreateGraphics();
            return MeasureContent(graphics, maximumWidth);
        }

        /// <summary>
        /// Convenience wrapper that only shows when there is content, and reports success.
        /// </summary>
        public bool TryShowAt(Rectangle anchor, PlacementBias bias = PlacementBias.Auto, int margin = 8)
        {
            if (!HasContent)
            {
                HidePopup();
                return false;
            }
            ShowAt(anchor, bias, margin);
            return Visible; // ShowAt clamps/sets Visible = true when it can place.
        }

        public void HidePopup()
        {
            var previousBounds = Visible ? Bounds : Rectangle.Empty;
            Visible = false;
            EIdx = HIdx = PIdx = PsIdx = -1;
            InvalidateHostBounds(previousBounds, forceUpdate: true);
        }

        #endregion

        #region Private API

        private void ShowAt(Rectangle anchor, PlacementBias bias = PlacementBias.Auto, int margin = 8)
        {
            var previousBounds = Visible ? Bounds : Rectangle.Empty;
            if (_popupData.Compact && FindForm() is { } compactHost)
            {
                ShowCompactAt(compactHost, anchor, bias, margin, previousBounds);
                return;
            }

            // 1) Initial natural measurement (no column wrapping)
            using (var g = CreateGraphics())
            {
                var desired = MeasureContent(g, maxWidth: null);
                Width = desired.Width;
                Height = desired.Height;
            }

            var host = FindForm();
            if (host == null)
            {
                Bounds = new Rectangle(new Point(anchor.Right + margin, anchor.Top), Size);
                Visible = true;
                BringToFront();
                return;
            }

            var client = host.ClientRectangle;

            if (bias == PlacementBias.Point)
                anchor = new Rectangle(anchor.X, anchor.Y, 1, 1);

            var popupWidthCap = GetPopupWidthCap(client, margin);
            if (Width > popupWidthCap)
            {
                EnsureMeasuredToFit(popupWidthCap);
            }

            // 2) Auto-pick side with most space
            if (bias == PlacementBias.Auto)
            {
                int below = client.Bottom - (anchor.Bottom + margin);
                int above = (anchor.Top - margin) - client.Top;
                int right = client.Right - (anchor.Right + margin);
                int left = (anchor.Left - margin) - client.Left;

                int best = Math.Max(Math.Max(below, above), Math.Max(right, left));
                bias = best == below ? PlacementBias.PreferBelow
                     : best == above ? PlacementBias.PreferAbove
                     : best == right ? PlacementBias.PreferRight
                     : PlacementBias.PreferLeft;
            }

            // 3) If too wide for the chosen side, re-measure with a width cap
            var avail = GetAvailableWidth(client, anchor, bias, margin);
            if (Width > avail) EnsureMeasuredToFit(GetWidthCap(client, Math.Min(avail, popupWidthCap), margin));

            // 4) Compute preferred location using SAFE clamping (never throws)
            Point Preferred(Rectangle c, Rectangle a, PlacementBias b, int m, int w, int h)
            {
                return b switch
                {
                    PlacementBias.PreferBelow => new Point(
                        ClampSafe(a.Left, c.Left + m, c.Right - w - m),
                        a.Bottom + m),
                    PlacementBias.PreferAbove => new Point(
                        ClampSafe(a.Left, c.Left + m, c.Right - w - m),
                        a.Top - h - m),
                    PlacementBias.PreferRight => new Point(
                        a.Right + m,
                        ClampSafe(a.Top, c.Top + m, c.Bottom - h - m)),
                    PlacementBias.PreferLeft => new Point(
                        a.Left - w - m,
                        ClampSafe(a.Top, c.Top + m, c.Bottom - h - m)),
                    _ => new Point(
                        ClampSafe(a.Left, c.Left + m, c.Right - w - m),
                        a.Bottom + m)
                };
            }

            var loc = Preferred(client, anchor, bias, margin, Width, Height);

            // 5) Auto-flip if off-screen, and re-measure for the flipped side as needed
            bool OffscreenX(Point p) => p.X < client.Left + margin || p.X + Width > client.Right - margin;
            bool OffscreenY(Point p) => p.Y < client.Top + margin || p.Y + Height > client.Bottom - margin;

            var flipped = bias;
            if ((bias is PlacementBias.PreferRight or PlacementBias.PreferLeft) && OffscreenX(loc))
                flipped = (bias == PlacementBias.PreferRight) ? PlacementBias.PreferLeft : PlacementBias.PreferRight;
            else if ((bias is PlacementBias.PreferBelow or PlacementBias.PreferAbove) && OffscreenY(loc))
                flipped = (bias == PlacementBias.PreferBelow) ? PlacementBias.PreferAbove : PlacementBias.PreferBelow;

            if (flipped != bias)
            {
                var availFlip = GetAvailableWidth(client, anchor, flipped, margin);
                if (Width > availFlip) EnsureMeasuredToFit(GetWidthCap(client, Math.Min(availFlip, popupWidthCap), margin));
                loc = Preferred(client, anchor, flipped, margin, Width, Height);
                bias = flipped;
            }

            // 6) Final SAFE clamp (handles extreme small windows/margins)
            loc.X = ClampSafe(loc.X, client.Left + margin, client.Right - Width - margin);
            loc.Y = ClampSafe(loc.Y, client.Top + margin, client.Bottom - Height - margin);

            var targetBounds = new Rectangle(loc, Size);

            SuspendLayout();
            Bounds = targetBounds;
            Visible = true;
            BringToFront();
            ResumeLayout(false);

            InvalidateHostBounds(previousBounds, forceUpdate: true);
            Invalidate();
            Update();
        }

        private void InvalidateHostBounds(Rectangle bounds, bool forceUpdate)
        {
            if (bounds.IsEmpty)
            {
                return;
            }

            var host = Parent ?? FindForm();
            if (host == null)
            {
                return;
            }

            host.Invalidate(bounds, true);

            foreach (Control child in host.Controls)
            {
                if (child == this || !child.Visible)
                {
                    continue;
                }

                var intersection = Rectangle.Intersect(bounds, child.Bounds);
                if (intersection.IsEmpty)
                {
                    continue;
                }

                child.Invalidate(new Rectangle(
                    intersection.X - child.Left,
                    intersection.Y - child.Top,
                    intersection.Width,
                    intersection.Height));

                if (forceUpdate)
                {
                    child.Update();
                }
            }

            if (forceUpdate)
            {
                host.Update();
            }
        }

        #endregion

        #region Overrides

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ApplyTheme();
            UpdateRoundedRegion();
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) Opened?.Invoke(this, EventArgs.Empty);
            else Closed?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            var theme = CurrentTheme;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Parent?.BackColor ?? theme.Background);

            var shellBounds = ClientRectangle;
            shellBounds.Width -= 1;
            shellBounds.Height -= 1;
            if (shellBounds.Width <= 0 || shellBounds.Height <= 0)
            {
                return;
            }

            using var shellPath = RoundedRect(shellBounds, CornerRadiusPx);
            using var fill = new SolidBrush(theme.Background);
            using var border = new Pen(_popupData.Compact ? Blend(theme.HeaderTop, PopUp.Colors.Invention, .7f) : Blend(theme.Border, theme.Accent, 0.35f), BorderWidthPx);
            using var innerBorder = new Pen(Color.FromArgb(120, theme.GridHeaderBorder));

            g.FillPath(fill, shellPath);
            g.DrawPath(border, shellPath);

            var innerBounds = Rectangle.Inflate(shellBounds, -BorderWidthPx, -BorderWidthPx);
            if (innerBounds.Width > 0 && innerBounds.Height > 0)
            {
                using var innerPath = RoundedRect(innerBounds, Math.Max(1, CornerRadiusPx - BorderWidthPx));
                g.DrawPath(innerBorder, innerPath);
            }

            DrawContent(g);
        }

        #endregion

        #region Core drawing

        private void ThemeManagerOnThemeChanged()
        {
            ApplyTheme();
            Invalidate();
        }

        private void ApplyTheme()
        {
            var theme = CurrentTheme;
            BackColor = theme.Background;
            ForeColor = Blend(theme.Border, theme.Accent, 0.35f);
        }

        private int ScalePx(int logicalPixels)
        {
            if (logicalPixels <= 0)
            {
                return 0;
            }

            return Math.Max(1, (int)Math.Round(logicalPixels * EffectiveScale));
        }

        private int CalculateRightColumnStart(Graphics g, int totalWidth, int leftX, int innerRight, string? leftText, string? rightText)
        {
            int contentLeft = ContentInset + InternalPaddingPx;
            int defaultColumnX = contentLeft +
                                 (int)Math.Round((totalWidth - 2 * contentLeft) * Math.Clamp(_columnPosition, 0f, 1f));
            int leftTextWidth = TextRenderer.MeasureText(g, string.IsNullOrWhiteSpace(leftText) ? " " : leftText, Font, Size.Empty, MeasureTight).Width;
            int rightTextWidth = TextRenderer.MeasureText(g, string.IsNullOrWhiteSpace(rightText) ? " " : rightText, Font, Size.Empty, MeasureTight).Width;
            int preferredColumnX = Math.Max(defaultColumnX, leftX + leftTextWidth + ColumnGapPx);
            int maxColumnX = Math.Max(defaultColumnX, innerRight - rightTextWidth);
            return Math.Min(preferredColumnX, maxColumnX);
        }

        private TextFormatFlags GetMainTextFlags(bool hasColumn)
        {
            return hasColumn
                ? ColumnBaseFlags | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                : BaseFlags | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
        }

        private TextFormatFlags GetColumnTextFlags(bool singleLine)
        {
            var alignment = ColumnRight ? TextFormatFlags.Right : TextFormatFlags.Left;
            return ColumnBaseFlags | TextFormatFlags.NoPrefix | alignment |
                   (singleLine ? TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis : TextFormatFlags.WordBreak);
        }

        private void CaptureBaseFont()
        {
            if (_applyingScaledFont)
            {
                return;
            }

            _baseFont?.Dispose();
            _baseFont = (Font)Font.Clone();
        }

        private void ApplyScaledFont()
        {
            var baseFont = _baseFont ?? Font;
            var scaledSize = Math.Max(6f, baseFont.Size * _contentScale);
            var nextFont = new Font(baseFont.FontFamily, scaledSize, baseFont.Style, baseFont.Unit,
                baseFont.GdiCharSet, baseFont.GdiVerticalFont);
            var previousScaledFont = _scaledFont;

            _applyingScaledFont = true;
            try
            {
                _scaledFont = nextFont;
                Font = nextFont;
            }
            finally
            {
                _applyingScaledFont = false;
            }

            previousScaledFont?.Dispose();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            UpdateRoundedRegion();
            Invalidate();
        }

        private void UpdateRoundedRegion()
        {
            if (Width <= 0 || Height <= 0)
            {
                return;
            }

            using var path = RoundedRect(new Rectangle(0, 0, Width, Height), CornerRadiusPx);
            var oldRegion = Region;
            Region = new Region(path);
            oldRegion?.Dispose();
        }

        private void DrawContent(Graphics g)
        {
            if (_popupData.Sections is null) return;
            if (_popupData.Compact)
            {
                LayoutCompact(g, Width, true);
                return;
            }

            var y = 0;
            var originalColPos = _columnPosition;
            var originalColRight = _columnRight;

            if (_popupData.CustomSet)
            {
                _columnPosition = _popupData.ColPos;
                _columnRight = _popupData.ColRight;
            }

            foreach (var section in _popupData.Sections)
            {
                if (section.Content is null)
                    continue;

                foreach (var line in section.Content)
                {
                    var measuredLine = MeasurePopupLine(
                        g,
                        line,
                        Width,
                        y + ContentInset + InternalPaddingPx - _scrollY);
                    TextRenderer.DrawText(
                        g,
                        line.Text,
                        Font,
                        measuredLine.TextBounds,
                        line.Color,
                        measuredLine.TextFlags);

                    if (!measuredLine.ColumnBounds.IsEmpty)
                    {
                        TextRenderer.DrawText(
                            g,
                            line.TextColumn,
                            Font,
                            measuredLine.ColumnBounds,
                            line.ColorColumn,
                            measuredLine.ColumnFlags);
                    }

                    y += measuredLine.Height + 1;
                }

                y += SectionPaddingPx;
            }

            _columnPosition = originalColPos;
            _columnRight = originalColRight;

            // Trailing status tag (top-right), like original
            if (_enhUniqueStatus is { } status && (status.InMain || status.InAlternate))
            {
                string msg = status.InMain ? "[Used]" : "[In Alternate]";
                Color color = status.InMain ? Color.Cyan : Color.MediumPurple;

                var tag = TextRenderer.MeasureText(g, msg, Font);
                var p = ContentInset + InternalPaddingPx;
                var rect = new Rectangle(Width - p - tag.Width, p, tag.Width, tag.Height);

                TextRenderer.DrawText(g, msg, Font, rect, color,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoClipping | TextFormatFlags.SingleLine);
            }
        }

        private static int ClampSafe(int value, int min, int max) => (min <= max) ? Math.Clamp(value, min, max) : min;

        private static int GetAvailableWidth(Rectangle client, Rectangle anchor, PlacementBias bias, int margin)
        {
            return bias switch
            {
                PlacementBias.PreferRight => Math.Max(0, (client.Right - margin) - (anchor.Right + margin)),
                PlacementBias.PreferLeft => Math.Max(0, (anchor.Left - margin) - (client.Left + margin)),
                _ => Math.Max(0, client.Width - 2 * margin),
            };
        }

        private int GetPopupWidthCap(Rectangle client, int margin)
        {
            var clientCap = Math.Max(1, client.Width - 2 * margin);
            var fractionCap = Math.Max(1, (int)Math.Round(client.Width * MaxClientWidthFraction));
            var cap = Math.Min(clientCap, Math.Min(MaximumReadableWidthPx, fractionCap));

            return Math.Max(Math.Min(MinimumReadableWidthPx, clientCap), cap);
        }

        private int GetWidthCap(Rectangle client, int availableWidth, int margin)
        {
            var clientCap = Math.Max(1, client.Width - 2 * margin);
            if (availableWidth >= MinimumReadableWidthPx || clientCap < MinimumReadableWidthPx)
            {
                return Math.Max(1, Math.Min(availableWidth, clientCap));
            }

            return Math.Min(MinimumReadableWidthPx, clientCap);
        }

        private void EnsureMeasuredToFit(int availableWidth)
        {
            // Cap cannot be negative; also don’t let it be 0 (TextRenderer needs some width).
            int cap = Math.Max(1, availableWidth);
            using var g = CreateGraphics();
            var desired = MeasureContent(g, maxWidth: cap);   // this enables constrained reflow/wrapping
            Width = desired.Width;
            Height = desired.Height;
        }

        private MeasuredPopupLine MeasurePopupLine(
            Graphics graphics,
            PopUp.StringValue line,
            int totalWidth,
            int top)
        {
            var indentPx = (int)Math.Round(line.Indent * Font.Size);
            var padding = ContentInset + InternalPaddingPx;
            var left = padding + indentPx;
            var innerRight = totalWidth - padding;
            var mainWidth = Math.Max(1, totalWidth - (2 * padding + indentPx));
            var textFlags = GetMainTextFlags(line.HasColumn);
            var text = string.IsNullOrWhiteSpace(line.Text) ? "Null String" : line.Text;
            Rectangle columnBounds = Rectangle.Empty;
            var columnFlags = GetColumnTextFlags(singleLine: true);

            if (line.HasColumn)
            {
                var columnX = CalculateRightColumnStart(
                    graphics,
                    totalWidth,
                    left,
                    innerRight,
                    line.Text,
                    line.TextColumn);
                mainWidth = Math.Max(1, columnX - left - ColumnGapPx);
                var columnWidth = Math.Max(1, innerRight - columnX);
                var columnSingleWidth = TextRenderer.MeasureText(
                    graphics,
                    line.TextColumn ?? string.Empty,
                    Font,
                    Size.Empty,
                    MeasureTight).Width;
                columnFlags = GetColumnTextFlags(
                    !_wrapColumnsThisLayout || columnSingleWidth <= columnWidth);
                columnBounds = new Rectangle(columnX, top, columnWidth, 1);
            }

            var mainMeasured = TextRenderer.MeasureText(
                graphics,
                text,
                Font,
                new Size(mainWidth, int.MaxValue),
                textFlags);
            var height = mainMeasured.Height;

            if (!columnBounds.IsEmpty)
            {
                var columnMeasured = TextRenderer.MeasureText(
                    graphics,
                    line.TextColumn ?? string.Empty,
                    Font,
                    new Size(columnBounds.Width, int.MaxValue),
                    columnFlags);
                height = Math.Max(height, columnMeasured.Height);
            }

            var singleLineHeight = Math.Max(
                1,
                TextRenderer.MeasureText(
                    graphics,
                    "Ag",
                    Font,
                    Size.Empty,
                    MeasureTight | TextFormatFlags.SingleLine).Height);
            var visualLineCount = Math.Max(1, (int)Math.Ceiling(height / (double)singleLineHeight));
            var textBounds = new Rectangle(left, top, mainWidth, height + 1);
            if (!columnBounds.IsEmpty)
            {
                columnBounds.Height = height + 1;
            }

            return new MeasuredPopupLine(
                line,
                textBounds,
                columnBounds,
                textFlags,
                columnFlags,
                height,
                visualLineCount);
        }

        private Size MeasureContent(Graphics g, int? maxWidth = null)
        {
            if (_popupData.Sections is null) return Size;
            if (_popupData.Compact) return LayoutCompact(g, maxWidth ?? ScalePx(420), false);

            var savedPos = _columnPosition;
            var savedRight = _columnRight;
            if (_popupData.CustomSet)
            {
                _columnPosition = _popupData.ColPos;
                _columnRight = _popupData.ColRight;
            }

            int p = ContentInset + InternalPaddingPx;
            float cp = Math.Clamp(_columnPosition, 0f, 0.99f); // avoid singularity at 1.0

            // ---------- PASS 1: natural width (no column wrapping) ----------
            int requiredWidth = 2 * p;

            foreach (var section in _popupData.Sections)
            {
                if (section.Content is null) continue;

                foreach (var line in section.Content)
                {
                    int indentPx = (int)Math.Round(line.Indent * Font.Size);

                    string main = string.IsNullOrWhiteSpace(line.Text) ? "Null String" : line.Text;
                    int mainW = TextRenderer.MeasureText(g, main, Font, Size.Empty, MeasureTight).Width;
                    requiredWidth = Math.Max(requiredWidth, 2 * p + indentPx + mainW);

                    if (line.HasColumn)
                    {
                        string col = line.TextColumn ?? string.Empty;
                        int colW = TextRenderer.MeasureText(g, col, Font, Size.Empty, MeasureTight).Width;

                        int needMainBeforeColumn = 2 * p + (int)Math.Ceiling((indentPx + mainW + ColumnGapPx) / cp);
                        // width needed so that single-line column fits at ColumnPosition
                        int needCol = (int)Math.Ceiling((colW + 2 * p - 2 * p * cp) / (1f - cp));
                        requiredWidth = Math.Max(requiredWidth, Math.Max(needMainBeforeColumn, needCol));
                    }
                }
            }

            // Status tag
            if (_enhUniqueStatus is { } st && (st.InMain || st.InAlternate))
            {
                string msg = st.InMain ? "[Used]" : "[In Alternate]";
                int tagW = TextRenderer.MeasureText(g, msg, Font, Size.Empty, MeasureTight).Width;
                requiredWidth = Math.Max(requiredWidth, 2 * p + tagW);
            }

            // If no cap or we already fit, compute height with this width
            int finalWidth = requiredWidth;

            _wrapColumnsThisLayout = false;

            if (maxWidth.HasValue && requiredWidth > maxWidth.Value)
            {
                // We must constrain to available width and allow column wrapping when needed
                finalWidth = Math.Max(maxWidth.Value, 2 * p + 1);
                _wrapColumnsThisLayout = true;
            }

            // ---------- PASS 2: height at finalWidth ----------
            var y = 0;
            var diagnostics = new List<PopupLineLayoutDiagnostics>();

            foreach (var section in _popupData.Sections)
            {
                if (section.Content is null) continue;

                foreach (var line in section.Content)
                {
                    var measuredLine = MeasurePopupLine(g, line, finalWidth, y + p);
                    diagnostics.Add(new PopupLineLayoutDiagnostics(
                        line.Text ?? string.Empty,
                        line.TextColumn ?? string.Empty,
                        measuredLine.TextBounds,
                        measuredLine.ColumnBounds,
                        measuredLine.VisualLineCount));
                    y += measuredLine.Height + 1;
                }

                y += SectionPaddingPx;
            }

            // restore
            _columnPosition = savedPos;
            _columnRight = savedRight;
            _layoutDiagnostics = new PopupLayoutDiagnostics(finalWidth, diagnostics);

            return new Size(finalWidth, y + p);
        }

        // Measurement and painting share one layout. No ellipsizing, scrolling, font shrinking,
        // or hidden metadata: tall cards flow into a second column only when required to fit.
        private Size LayoutCompact(Graphics g, int width, bool draw)
        {
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            var theme = CurrentTheme;
            var padding = ScalePx(9);
            var gap = ScalePx(8);
            var columnWidth = Math.Max(1, (width - padding * 2 - gap * (_compactColumns - 1)) / _compactColumns);
            using var titleFont = new Font(Font.FontFamily, Font.Size * 1.12f, FontStyle.Bold);
            using var bold = new Font(Font, FontStyle.Bold);
            using var border = new Pen(Blend(theme.HeaderTop, PopUp.Colors.Invention, .45f));
            using var rule = new Pen(theme.GridRowLine);
            var diagnostics = new List<PopupLineLayoutDiagnostics>();
            var x = padding;
            var y = padding;
            var bottom = padding;
            var column = 0;
            var sections = _popupData.Sections ?? [];

            foreach (var section in sections)
            {
                if (section.Content is not { Length: > 0 }) continue;
                var isTitle = ReferenceEquals(section, sections[0]);
                var caption = section.PiecesSlotted.HasValue ? $"{section.PiecesSlotted} / {section.PieceCount}" : section.Caption;
                var captionWidth = string.IsNullOrEmpty(caption) ? 0 : TextRenderer.MeasureText(g, caption, Font).Width + ScalePx(10);
                var headerHeight = string.IsNullOrWhiteSpace(section.Heading) ? 0 : Math.Max(Font.Height,
                    TextRenderer.MeasureText(g, section.Heading, bold, new Size(Math.Max(1, columnWidth - captionWidth - ScalePx(12)), int.MaxValue), flags).Height) + ScalePx(8);
                var iconWidth = isTitle && (_popupData.PowerIcon.HasValue || _popupData.EnhancementIcon.HasValue || _popupData.SetIcon.HasValue) ? ScalePx(42) : 0;
                var measured = new List<(PopUp.StringValue Line, int Height, int LeftWidth, int RightWidth, Font Font)>();
                var sectionHeight = headerHeight + ScalePx(4);
                for (var i = 0; i < section.Content.Length; i++)
                {
                    var line = section.Content[i];
                    if (string.IsNullOrWhiteSpace(line.Text) && !line.HasColumn) continue;
                    var font = isTitle && i == 0 ? titleFont : Font;
                    var innerWidth = Math.Max(1, columnWidth - ScalePx(12) - iconWidth);
                    var rightWidth = line.BonusSources.HasValue ? ScalePx(47) : line.HasColumn
                        ? Math.Min(innerWidth * 2 / 3, TextRenderer.MeasureText(g, line.TextColumn, font).Width) : 0;
                    var leftWidth = Math.Max(1, innerWidth - (rightWidth > 0 ? rightWidth + ScalePx(6) : 0));
                    var height = TextRenderer.MeasureText(g, line.Text ?? "", font, new Size(leftWidth, int.MaxValue), flags).Height;
                    if (line.HasColumn)
                        height = Math.Max(height, TextRenderer.MeasureText(g, line.TextColumn, font, new Size(Math.Max(1, rightWidth), int.MaxValue), flags).Height);
                    if (line.BonusSources.HasValue) height = Math.Max(height, Font.Height + ScalePx(2));
                    if (line.BonusSources > line.BonusLimit)
                    {
                        var note = $"{line.BonusSources} sources • {line.BonusLimit} allowed • {line.BonusSources - line.BonusLimit} over limit";
                        height += TextRenderer.MeasureText(g, note, Font, new Size(innerWidth, int.MaxValue), flags).Height;
                    }
                    height += ScalePx(isTitle ? 1 : 4);
                    measured.Add((line, height, leftWidth, rightWidth, font));
                    sectionHeight += height;
                }
                if (isTitle) sectionHeight = Math.Max(sectionHeight, ScalePx(44));
                if (_enhUniqueStatus is { } status && isTitle && (status.InMain || status.InAlternate))
                    sectionHeight += Font.Height;

                if (y > padding && y + sectionHeight + padding > _compactHeightLimit && column + 1 < _compactColumns)
                {
                    column++;
                    x = padding + column * (columnWidth + gap);
                    y = padding;
                }
                if (draw && headerHeight > 0)
                {
                    var header = new Rectangle(x, y, columnWidth, headerHeight);
                    using var gradient = new LinearGradientBrush(header, theme.HeaderTop, theme.HeaderBottom, LinearGradientMode.Vertical);
                    g.FillRectangle(gradient, header);
                    using var cardPath = RoundedRect(new Rectangle(x, y, columnWidth, sectionHeight), ScalePx(3));
                    g.DrawPath(border, cardPath);
                    TextRenderer.DrawText(g, section.Heading, bold, new Rectangle(x + ScalePx(6), y + ScalePx(3), Math.Max(1, columnWidth - captionWidth - ScalePx(12)), headerHeight), theme.Text, flags);
                    if (captionWidth > 0)
                        TextRenderer.DrawText(g, caption, Font, new Rectangle(x + columnWidth - captionWidth, y + ScalePx(3), captionWidth - ScalePx(5), headerHeight), theme.Text, TextFormatFlags.NoPrefix | TextFormatFlags.Right);
                    if (section.PiecesSlotted is { } slotted && section.PieceCount > 0)
                    {
                        var headingWidth = TextRenderer.MeasureText(g, section.Heading, bold).Width;
                        var dotsWidth = section.PieceCount * ScalePx(11);
                        if (headingWidth + dotsWidth + captionWidth + ScalePx(22) < columnWidth)
                            for (var i = 0; i < section.PieceCount; i++)
                            {
                                using var dot = new SolidBrush(i < slotted ? Blend(theme.HeaderTop, PopUp.Colors.Invention, .7f) : theme.Border);
                                g.FillEllipse(dot, x + headingWidth + ScalePx(14) + i * ScalePx(11), y + (headerHeight - ScalePx(6)) / 2, ScalePx(6), ScalePx(6));
                            }
                    }
                }
                var lineY = y + headerHeight + ScalePx(3);
                if (draw && iconWidth > 0)
                {
                    var icon = new Rectangle(x, lineY, ScalePx(36), ScalePx(36));
                    if (_popupData.PowerIcon is { } powerId && powerId >= 0 && powerId < DatabaseAPI.Database.Power.Length)
                    {
                        var bitmap = AssetManager.GetPowerImage(DatabaseAPI.Database.Power[powerId])?.Bitmap;
                        if (bitmap != null) g.DrawImage(bitmap, icon);
                    }
                    else if (_popupData.EnhancementIcon is { } enhancementId && enhancementId >= 0 && enhancementId < DatabaseAPI.Database.Enhancements.Length)
                        AssetManager.TryDrawNamedEnhancementAt(g, icon, DatabaseAPI.Database.Enhancements[enhancementId]);
                    else if (_popupData.SetIcon is { } setId) AssetManager.DrawEnhancementSet(g, icon, setId);
                }
                foreach (var item in measured)
                {
                    var line = item.Line;
                    var textBounds = new Rectangle(x + ScalePx(6) + iconWidth, lineY, item.LeftWidth, item.Height);
                    var rightBounds = item.RightWidth == 0 ? Rectangle.Empty : new Rectangle(textBounds.Right + ScalePx(6), lineY, item.RightWidth, textBounds.Height);
                    diagnostics.Add(new PopupLineLayoutDiagnostics(line.Text ?? "", line.TextColumn ?? "", textBounds, rightBounds, Math.Max(1, (item.Height - ScalePx(4)) / Font.Height)));
                    if (draw)
                    {
                        TextRenderer.DrawText(g, line.Text, item.Font, textBounds, line.Color, flags);
                        if (line.HasColumn) TextRenderer.DrawText(g, line.TextColumn, item.Font, rightBounds, line.ColorColumn, flags);
                        if (line.BonusSources is { } sources)
                        {
                            var color = sources > line.BonusLimit ? Color.Gold : line.Color;
                            var badge = new Rectangle(rightBounds.X, lineY, rightBounds.Width, Font.Height + ScalePx(2));
                            using var path = RoundedRect(badge, ScalePx(8));
                            using var pen = new Pen(color);
                            g.DrawPath(pen, path);
                            TextRenderer.DrawText(g, $"{Math.Min(sources, line.BonusLimit)} / {line.BonusLimit}", bold, badge, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                            if (sources > line.BonusLimit)
                            {
                                var note = $"{sources} sources • {line.BonusLimit} allowed • {sources - line.BonusLimit} over limit";
                                var noteWidth = columnWidth - ScalePx(12) - iconWidth;
                                var noteHeight = TextRenderer.MeasureText(g, note, Font, new Size(noteWidth, int.MaxValue), flags).Height;
                                TextRenderer.DrawText(g, note, Font, new Rectangle(textBounds.X, lineY + item.Height - noteHeight - ScalePx(3), noteWidth, noteHeight), color, flags);
                            }
                        }
                        if (headerHeight > 0) g.DrawLine(rule, x + ScalePx(5), lineY + item.Height - 1, x + columnWidth - ScalePx(5), lineY + item.Height - 1);
                    }
                    lineY += item.Height;
                }
                if (draw && isTitle && _enhUniqueStatus is { } unique && (unique.InMain || unique.InAlternate))
                    TextRenderer.DrawText(g, unique.InMain ? "Used in this build" : "Used in alternate build", Font, new Point(x + iconWidth, lineY), unique.InMain ? PopUp.Colors.Invention : PopUp.Colors.UltraRare);
                y += sectionHeight + gap;
                bottom = Math.Max(bottom, y);
            }
            _layoutDiagnostics = new PopupLayoutDiagnostics(width, diagnostics);
            return new Size(width, bottom + padding - gap);
        }

        private void ShowCompactAt(Form host, Rectangle anchor, PlacementBias bias, int margin, Rectangle previousBounds)
        {
            var client = Rectangle.Intersect(host.ClientRectangle, host.RectangleToClient(Screen.FromControl(host).WorkingArea));
            // Offscreen host layouts (including minimized windows) still have a valid client coordinate space.
            if (client.IsEmpty) client = host.ClientRectangle;
            client.Inflate(-margin, -margin);
            var right = Rectangle.FromLTRB(Math.Max(client.Left, anchor.Right + margin), client.Top, client.Right, client.Bottom);
            var left = Rectangle.FromLTRB(client.Left, client.Top, Math.Min(client.Right, anchor.Left - margin), client.Bottom);
            var above = Rectangle.FromLTRB(client.Left, client.Top, client.Right, Math.Min(client.Bottom, anchor.Top - margin));
            var below = Rectangle.FromLTRB(client.Left, Math.Max(client.Top, anchor.Bottom + margin), client.Right, client.Bottom);
            var regions = bias == PlacementBias.PreferAbove ? new[] { above, below, right, left } : new[] { right, left, below, above };
            using var g = CreateGraphics();
            // Try the compact width in every placement region before widening. An edge
            // changes placement, not the popup's width or its available vertical space.
            foreach (var columns in new[] { 1, 2 })
            foreach (var logicalWidth in new[] { 380, 420, 460, 520 })
            foreach (var region in regions.Where(r => r.Width > ScalePx(260) && r.Height > ScalePx(100)))
            {
                var width = Math.Min(columns == 1 ? client.Width : region.Width, ScalePx(logicalWidth) * columns);
                if (region.Width < width || width / columns < ScalePx(260)) continue;
                _compactColumns = columns;
                _compactHeightLimit = region.Height;
                var size = LayoutCompact(g, width, false);
                if (size.Height > _compactHeightLimit) continue;
                if (columns == 2)
                {
                    // A single column cannot fit anywhere. Find the shortest complete
                    // two-column flow, keeping each card intact and in reading order.
                    // Reuse the exact measure/paint layout rather than estimating text
                    // heights or leaving only the last small card in column two.
                    var minimumHeight = 1;
                    var maximumHeight = region.Height;
                    while (minimumHeight < maximumHeight)
                    {
                        _compactHeightLimit = minimumHeight + (maximumHeight - minimumHeight) / 2;
                        var measured = LayoutCompact(g, width, false);
                        if (measured.Height <= _compactHeightLimit)
                            maximumHeight = _compactHeightLimit;
                        else
                            minimumHeight = _compactHeightLimit + 1;
                    }
                    _compactHeightLimit = maximumHeight;
                    size = LayoutCompact(g, width, false);
                }
                var x = region == left ? region.Right - size.Width : Math.Clamp(anchor.Left, region.Left, region.Right - size.Width);
                var y = region == above ? region.Bottom - size.Height : Math.Clamp(anchor.Top, region.Top, region.Bottom - size.Height);
                Bounds = new Rectangle(new Point(x, y), size);
                Visible = true;
                BringToFront();
                InvalidateHostBounds(previousBounds, true);
                Invalidate();
                Update();
                return;
            }
            // Never show a clipped, unscrollable popup. The selected item's full data remains in Data View.
            HidePopup();
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return path;
            }

            radius = Math.Max(1, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2));
            var diameter = radius * 2;
            var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));

            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Color Blend(Color first, Color second, float amountSecond)
        {
            amountSecond = Math.Clamp(amountSecond, 0f, 1f);
            var amountFirst = 1f - amountSecond;

            return Color.FromArgb(
                255,
                (int)Math.Round(first.R * amountFirst + second.R * amountSecond),
                (int)Math.Round(first.G * amountFirst + second.G * amountSecond),
                (int)Math.Round(first.B * amountFirst + second.B * amountSecond));
        }

        #endregion
    }
}
