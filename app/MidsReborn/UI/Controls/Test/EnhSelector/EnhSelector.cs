using System.ComponentModel;
using System.Drawing.Imaging;
using System.Text;
using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Extensions;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.UI.Renderer;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls.Test.EnhSelector;

[ToolboxItem(true)]
[DesignerCategory("Code")]
[DefaultEvent(nameof(EnhancementPicked))]
public sealed class EnhSelector : Control
{
    public struct EnhUniqueStatus
    {
        public bool InMain;
        public bool InAlternate;
    }

    public enum SetPickerStage
    {
        SetFamilyGrid,
        SetEnhancementGrid
    }

    public delegate void EnhancementPickedEventHandler(I9Slot e);
    public delegate void EnhancementSelectionCancelledEventHandler();
    public delegate void HoverEnhancementEventHandler(int e, EnhUniqueStatus? enhUniqueStatus);
    public delegate void HoverSetEventHandler(int e);
    public delegate void MovedEventHandler(Rectangle oldBounds, Rectangle newBounds);

    private enum ScrollArea
    {
        None,
        Main,
        Rail,
        Inspector
    }

    private const int DefaultIconSize = 48;
    private const int MinIconSize = 32;
    private const int MaxIconSize = 64;
    private const int MainGridColumns = 4;
    private const float MinReadablePaintScale = 0.86f;

    private readonly EnhSelectorLayoutOptions _layoutOptions = new() { IconSize = DefaultIconSize, FooterHeight = 54 };

    private EnhSelectorLayout _layout = EnhSelectorLayout.Empty;
    private EnhSelectorModel _model = new();

    private readonly List<(Rectangle Bounds, int Index)> _headerRects = [];
    private readonly List<(Rectangle Bounds, int Index)> _mainItemRects = [];
    private readonly List<(Rectangle Bounds, int Index)> _railItemRects = [];

    private string? _hoverTitle;
    private int _hoverMainIndex = -1;
    private int _hoverRailIndex = -1;
    private int _hoverHeaderIndex = -1;

    private int _powerId = -1;
    private int[] _normalEnhs = [];
    private int[] _inventionEnhs = [];
    private int[] _slotted = [];
    private int _initialEnhancementId = -1;
    private PowerEntry? _owner;
    private int _slotIndex = -1;
    private int _clearAction = -1;
    private bool _confirmClearAll;
    private bool _revealRailSelection;
    private bool _detailsExpanded;
    private readonly TextBox _levelInput = new()
    {
        BorderStyle = BorderStyle.FixedSingle,
        TextAlign = HorizontalAlignment.Center,
        MaxLength = 2,
        Visible = false
    };
    private bool _syncingLevelInput;
    private string? _levelError;
    private int _setFamilyCount;

    private Enums.eType _lastTab = Enums.eType.Normal;
    private Enums.eEnhGrade _lastGrade = Enums.eEnhGrade.SingleO;
    private Enums.eEnhRelative _lastRelativeLevel = Enums.eEnhRelative.Even;
    private int _lastLevel;
    private bool _configuredDefaultsPending = true;
    private int _lastSpecial = 1;
    private int _lastSet;

    private int _mainScrollOffset;
    private int _railScrollOffset;
    private int _inspectorScrollOffset;
    private ScrollBarVisualState _mainScrollbar = ScrollBarVisualState.Empty;
    private ScrollBarVisualState _railScrollbar = ScrollBarVisualState.Empty;
    private ScrollBarVisualState _inspectorScrollbar = ScrollBarVisualState.Empty;
    private ScrollArea _dragScrollArea = ScrollArea.None;
    private int _dragThumbGrabOffsetY;

    private bool _minusHovered;
    private bool _plusHovered;
    private bool _minusPressed;
    private bool _plusPressed;
    private bool _closeHovered;
    private bool _backHovered;

    private Rectangle _oldBounds;
    private Size _autoPreferredSize;
    private float _uiScale = 1f;
    private EnhSelectorVisualPalette _palette = EnhSelectorVisualPalette.Default;

    private bool InDesigner => DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime;
    private EnhSelectorVisualPalette Palette => _palette;

    public EnhSelector()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable |
            ControlStyles.SupportsTransparentBackColor,
            true);

        BackColor = Color.Transparent;
        _palette = EnhSelectorVisualPalette.FromTheme(ThemeManager.CurrentTheme);
        ForeColor = Palette.Text;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular);
        _levelInput.BackColor = Palette.PanelBottom;
        _levelInput.ForeColor = Palette.Text;
        _levelInput.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
        _levelInput.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                e.Handled = true;
        };
        _levelInput.KeyDown += OnLevelInputKeyDown;
        _levelInput.TextChanged += OnLevelInputTextChanged;
        Controls.Add(_levelInput);

        var preferredSize = EnhSelectorLayout.CalculatePreferredSize(CreateResolvedLayoutOptions());
        _autoPreferredSize = preferredSize;
        Size = preferredSize;
        MinimumSize = preferredSize;
        TabStop = true;
        _oldBounds = Bounds;
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    public event EnhancementPickedEventHandler? EnhancementPicked;
    public event Action? ClearAllEnhancementsRequested;
    public event EnhancementSelectionCancelledEventHandler? EnhancementSelectionCancelled;
    public event HoverEnhancementEventHandler? HoverEnhancement;
    public event HoverSetEventHandler? HoverSet;
    public event Action? HoverCleared;
    public event MovedEventHandler? Moved;

    [Browsable(false)]
    public EnhSelectorState View => _model.View;

    [Browsable(false)]
    public int LastLevel
    {
        get => _lastLevel;
        internal set
        {
            _lastLevel = value;
            _configuredDefaultsPending = false;
        }
    }

    internal void ResetSessionDefaults()
    {
        _configuredDefaultsPending = true;
        _lastTab = Enums.eType.Normal;
        _lastGrade = MidsContext.Config.CalcEnhOrigin;
        _lastRelativeLevel = MidsContext.Config.CalcEnhLevel;
        _lastLevel = MidsContext.Config.I9.DefaultIOLevel + 1;
        _lastSpecial = 1;
        _lastSet = 0;
    }

    internal (Enums.eType Tab, Enums.eEnhGrade Grade, Enums.eEnhRelative Relative, int IoLevel, bool Pending)
        GetRememberedDefaultsForTests() =>
        (_lastTab, _lastGrade, _lastRelativeLevel, _lastLevel, _configuredDefaultsPending);

    internal Color GetThemeAccentForTests() => Palette.AccentText;

    [Browsable(false)]
    public Size BasePreferredSize => EnhSelectorLayout.CalculatePreferredSize(CreateResolvedLayoutOptions());

    [Category("Mids Layout")]
    [DefaultValue(1f)]
    public float UiScale
    {
        get => _uiScale;
        set
        {
            var next = Math.Clamp(value, 0.5f, 1f);
            if (Math.Abs(_uiScale - next) < 0.001f)
                return;

            _uiScale = next;
            RefreshScaledSize();
        }
    }

    [Category("Mids Layout")]
    [DefaultValue(DefaultIconSize)]
    public int PickerIconSize
    {
        get => _layoutOptions.IconSize;
        set
        {
            var next = Math.Clamp(value, MinIconSize, MaxIconSize);
            if (_layoutOptions.IconSize == next)
                return;

            _layoutOptions.IconSize = next;
            RefreshScaledSize();
        }
    }

    [Category("Mids Layout")]
    [DefaultValue(100)]
    public int RailWidth
    {
        get => _layoutOptions.RailWidth;
        set
        {
            var next = Math.Clamp(value, 86, 220);
            if (_layoutOptions.RailWidth == next)
                return;

            _layoutOptions.RailWidth = next;
            RefreshScaledSize();
        }
    }

    [Category("Mids Layout")]
    [DefaultValue(54)]
    public int FooterHeight
    {
        get => _layoutOptions.FooterHeight;
        set
        {
            var next = Math.Clamp(value, 54, 200);
            if (_layoutOptions.FooterHeight == next)
                return;

            _layoutOptions.FooterHeight = next;
            RefreshScaledSize();
        }
    }

    public void SetData(int iPower, I9Slot iSlot, int[] slotted, PowerEntry? owner = null, int slotIndex = -1)
    {
        if (InDesigner)
            return;

        var validPowerId = IsValidPowerId(iPower) ? iPower : -1;
        var initialEnhancementId = IsValidEnhancementId(iSlot.Enh) ? iSlot.Enh : -1;

        _powerId = validPowerId;
        _hoverTitle = validPowerId > -1
            ? DatabaseAPI.Database.Power[validPowerId]?.DisplayName
            : "Choose Enhancement";

        _slotted = slotted?.Where(IsValidEnhancementId).ToArray() ?? [];
        _initialEnhancementId = initialEnhancementId;
        _owner = owner;
        _slotIndex = slotIndex;
        _clearAction = -1;
        _confirmClearAll = false;
        _revealRailSelection = true;
        _levelError = null;

        _model = new EnhSelectorModel();

        _normalEnhs = GetValidEnhancements(validPowerId, Enums.eType.Normal).ToArray();
        _inventionEnhs = GetValidEnhancements(validPowerId, Enums.eType.InventO).ToArray();
        _model.SetTypes = GetValidSetTypes(validPowerId);
        _setFamilyCount = _model.SetTypes.Sum(setType => GetSets(setType).Length);
        _model.NoGrades =
        [
            (int)Enums.eEnhGrade.TrainingO,
            (int)Enums.eEnhGrade.DualO,
            (int)Enums.eEnhGrade.SingleO
        ];
        _model.SpecialTypes = GetOrderedSpecialTypes();

        _model.Initial.GradeId = _lastGrade;
        _model.Initial.RelLevel = _lastRelativeLevel;
        _model.Initial.SpecialId = _lastSpecial > 0 ? _lastSpecial : 1;

        if (initialEnhancementId > -1)
        {
            var enh = DatabaseAPI.Database.Enhancements[initialEnhancementId];
            _model.Initial.TabId = enh.TypeID;
            _model.Initial.GradeId = iSlot.Grade;
            _model.Initial.RelLevel = iSlot.RelativeLevel;
            _model.Initial.IoLevel = iSlot.IOLevel + 1;
            _model.Initial.SpecialId = enh.SubTypeID;
            _model.Initial.RelLevel = ValidateRelativeLevel(_model.Initial.RelLevel, _model.Initial.TabId, initialEnhancementId);

            if (enh.TypeID == Enums.eType.SetO &&
                enh.nIDSet >= 0 &&
                enh.nIDSet < DatabaseAPI.Database.EnhancementSets.Count)
            {
                var setType = DatabaseAPI.Database.EnhancementSets[enh.nIDSet].SetType;
                _model.Initial.SetTypeId = SetTypeToId(setType);
                _model.SetIds = GetSets(setType);
                _model.Initial.SetId = enh.nIDSet;
                _model.Initial.SetVariant = DatabaseAPI.GetSetVariantKind(initialEnhancementId);
                _model.Initial.SetStage = SetPickerStage.SetEnhancementGrid;
            }

        }
        else
        {
            if (_configuredDefaultsPending)
            {
                ResetSessionDefaults();
                _configuredDefaultsPending = false;
            }

            ApplyLastUsedStateForEmptySlot();
        }

        _model.View = new EnhSelectorState(_model.Initial);
        if (_model.View.TabId == Enums.eType.None)
            _model.View.TabId = _lastTab;

        SetActiveEnhancements(validPowerId, initialEnhancementId, _normalEnhs, _inventionEnhs);

        _mainScrollOffset = 0;
        _railScrollOffset = 0;
        _inspectorScrollOffset = 0;
        _hoverMainIndex = -1;
        _hoverRailIndex = -1;
        _hoverHeaderIndex = -1;
        _dragScrollArea = ScrollArea.None;
        Invalidate();
    }

    public int CheckAndReturnIoLevel(int enhancementId = -1)
    {
        var ioMax = 50;
        var ioMin = 10;
        var fixedLevel = _model.View.IoLevel;
        var resolvedEnhancementId = enhancementId;

        if (!IsValidEnhancementId(resolvedEnhancementId) &&
            _model.View.PickerId > -1 &&
            _model.View.PickerId < _model.EnhancementIds.Length)
        {
            resolvedEnhancementId = _model.EnhancementIds[_model.View.PickerId];
        }

        switch (_model.View.TabId)
        {
            case Enums.eType.InventO:
                if (TryGetEnhancementDisplayLevelRange(resolvedEnhancementId, out var enhIoMin, out var enhIoMax))
                {
                    ioMax = enhIoMax;
                    ioMin = enhIoMin;
                }

                break;

            case Enums.eType.SetO:
                if (TryGetEnhancementDisplayLevelRange(resolvedEnhancementId, out var setIoMin, out var setIoMax))
                {
                    ioMax = setIoMax;
                    ioMin = setIoMin;
                }
                else if (_model.View.SetId > -1 && _model.View.SetTypeId > -1)
                {
                    var set = DatabaseAPI.Database.EnhancementSets.ElementAtOrDefault(_model.View.SetId);
                    if (set is not null)
                    {
                        ioMax = set.LevelMax + 1;
                        ioMin = set.LevelMin + 1;
                    }
                }

                break;
        }

        fixedLevel = Math.Clamp(fixedLevel, ioMin, ioMax);
        if (_model.View.TabId == Enums.eType.InventO)
        {
            if (ioMax > 50)
                ioMax = 50;

            fixedLevel = Enhancement.GranularLevelZb(fixedLevel - 1, ioMin - 1, ioMax - 1) + 1;
        }

        return fixedLevel;
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        if (BackColor.A == 255)
        {
            using var brush = new SolidBrush(BackColor);
            pevent.Graphics.FillRectangle(brush, ClientRectangle);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        _layout = EnhSelectorLayout.Calculate(ClientSize, CreateResolvedLayoutOptions(),
            _model.View.TabId is not (Enums.eType.None or Enums.eType.InventO), _model.View.TabId == Enums.eType.None);
        SyncLevelInput();
        _headerRects.Clear();
        _mainItemRects.Clear();
        _railItemRects.Clear();

        var g = e.Graphics;
        EnhSelectorFrameRenderer.ApplyDefaultQuality(g);

        DrawOuterFrame(g);
        DrawTitleBar(g);
        DrawTabs(g);
        DrawContent(g);
        DrawFooter(g);
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        if (_oldBounds != Bounds)
        {
            var old = _oldBounds;
            _oldBounds = Bounds;
            Moved?.Invoke(old, Bounds);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (ClientRectangle.Width <= 0 || ClientRectangle.Height <= 0)
            return;

        using var path = EnhSelectorFrameRenderer.CreateRoundedRectanglePath(ClientRectangle, 10);
        Region?.Dispose();
        Region = new Region(path);
    }

    protected override void OnCreateControl()
    {
        base.OnCreateControl();
        RefreshScaledSize();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Add or Keys.Subtract or Keys.Oemplus or Keys.OemMinus
               || base.IsInputKey(keyData);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);

        var target = ResolveScrollArea(e.Location);
        if (target == ScrollArea.None)
            return;

        var delta = -Math.Sign(e.Delta) * GetScrollStep(target);
        AdjustScroll(target, delta);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_dragScrollArea != ScrollArea.None)
        {
            HoverCleared?.Invoke();
            DragScrollbar(e.Y);
            return;
        }

        var pt = e.Location;
        UpdateButtonHoverStates(pt);

        if (UpdateScrollbarHover(pt))
        {
            HoverCleared?.Invoke();
            return;
        }

        foreach (var (rect, index) in _headerRects)
        {
            if (!rect.Contains(pt))
                continue;

            Cursor = Cursors.Hand;
            if (_hoverHeaderIndex != index)
            {
                _hoverHeaderIndex = index;
                _hoverMainIndex = -1;
                _hoverRailIndex = -1;
                HoverCleared?.Invoke();
                Invalidate();
            }

            return;
        }

        foreach (var (rect, index) in _mainItemRects)
        {
            if (!rect.Contains(pt))
                continue;

            Cursor = Cursors.Hand;
            if (_hoverMainIndex != index)
            {
                _hoverMainIndex = index;
                _hoverRailIndex = -1;
                _hoverHeaderIndex = -1;
                if (_model.View.TabId == Enums.eType.SetO && _model.View.SetStage == SetPickerStage.SetFamilyGrid)
                {
                    if (index >= 0 && index < _model.SetIds.Length)
                        HoverSet?.Invoke(_model.SetIds[index]);
                }
                else if (index >= 0 && index < _model.EnhancementIds.Length)
                {
                    HoverEnhancement?.Invoke(_model.EnhancementIds[index], null);
                }
                Invalidate();
            }

            return;
        }

        foreach (var (rect, index) in _railItemRects)
        {
            if (!rect.Contains(pt))
                continue;

            Cursor = Cursors.Hand;
            if (_hoverRailIndex != index)
            {
                _hoverRailIndex = index;
                _hoverMainIndex = -1;
                _hoverHeaderIndex = -1;
                HoverCleared?.Invoke();
                Invalidate();
            }

            return;
        }

        if (_layout.InspectorHeader.Contains(pt) || _closeHovered || _backHovered || _minusHovered || _plusHovered ||
            (_model.View.TabId == Enums.eType.None && _layout.FooterActionButton.Contains(pt)) ||
            (CanAdjustIoLevel() && (_layout.FooterIoMinusButton.Contains(pt) || _layout.FooterIoPlusButton.Contains(pt))))
        {
            Cursor = Cursors.Hand;
            HoverCleared?.Invoke();
            Invalidate();
            return;
        }

        Cursor = Cursors.Default;
        if (_hoverHeaderIndex != -1 || _hoverMainIndex != -1 || _hoverRailIndex != -1)
        {
            _hoverHeaderIndex = -1;
            _hoverMainIndex = -1;
            _hoverRailIndex = -1;
            HoverCleared?.Invoke();
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        HoverCleared?.Invoke();

        if (e.Button == MouseButtons.Right)
        {
            EnhancementSelectionCancelled?.Invoke();
            return;
        }

        if (TryHandleScrollbarMouseDown(e))
            return;

        if (e.Button != MouseButtons.Left)
            return;

        if (_layout.CloseButton.Contains(e.Location))
        {
            EnhancementSelectionCancelled?.Invoke();
            return;
        }

        if (_layout.InspectorHeader.Contains(e.Location))
        {
            _detailsExpanded = !_detailsExpanded;
            _inspectorScrollOffset = 0;
            RefreshScaledSize();
            Invalidate();
            return;
        }

        if (_model.View.TabId == Enums.eType.None && _layout.FooterActionButton.Contains(e.Location))
        {
            CommitEmptySelection();
            Invalidate();
            return;
        }

        if (CanAdjustIoLevel() && (_layout.FooterIoMinusButton.Contains(e.Location) || _layout.FooterIoPlusButton.Contains(e.Location)))
        {
            AdjustIoLevel(_layout.FooterIoMinusButton.Contains(e.Location) ? -1 : 1);
            return;
        }

        if (_layout.BackButton.Contains(e.Location) && ShouldShowBackButton())
        {
            if (StepBackSetSelection())
                Invalidate();
            return;
        }

        foreach (var (rect, index) in _headerRects)
        {
            if (rect.Contains(e.Location))
            {
                HandleHeaderClick(index);
                return;
            }
        }

        foreach (var (rect, index) in _railItemRects)
        {
            if (rect.Contains(e.Location))
            {
                HandleRailClick(index);
                return;
            }
        }

        foreach (var (rect, index) in _mainItemRects)
        {
            if (rect.Contains(e.Location))
            {
                HandleMainItemClick(index);
                return;
            }
        }

        if (_layout.FooterMinusButton.Contains(e.Location) && CanDecreaseBoost())
        {
            _minusPressed = true;
            Invalidate(_layout.FooterMinusButton);
            return;
        }

        if (_layout.FooterPlusButton.Contains(e.Location) && CanIncreaseBoost())
        {
            _plusPressed = true;
            Invalidate(_layout.FooterPlusButton);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (_dragScrollArea != ScrollArea.None)
        {
            _dragScrollArea = ScrollArea.None;
            Capture = false;
            Invalidate();
            return;
        }

        var wasMinus = _minusPressed;
        var wasPlus = _plusPressed;
        _minusPressed = false;
        _plusPressed = false;

        if (wasMinus && _layout.FooterMinusButton.Contains(e.Location) && CanDecreaseBoost())
        {
            AdjustRelativeLevel(-1);
        }

        if (wasPlus && _layout.FooterPlusButton.Contains(e.Location) && CanIncreaseBoost())
        {
            AdjustRelativeLevel(+1);
        }

        if (wasMinus || wasPlus)
            Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);

        if (e.Button != MouseButtons.Left || _model.View.TabId != Enums.eType.None)
            return;

        foreach (var (rect, index) in _mainItemRects)
        {
            if (!rect.Contains(e.Location))
                continue;

            _clearAction = index;
            _confirmClearAll = index == 1;
            CommitEmptySelection();
            return;
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverMainIndex = _hoverRailIndex = _hoverHeaderIndex = -1;
        HoverCleared?.Invoke();
        _closeHovered = false;
        _backHovered = false;
        _minusHovered = false;
        _plusHovered = false;
        _minusPressed = false;
        _plusPressed = false;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        switch (e.KeyCode)
        {
            case Keys.Add:
            case Keys.Oemplus:
                if (CanIncreaseBoost())
                {
                    AdjustRelativeLevel(+1);
                    e.Handled = true;
                }

                break;

            case Keys.Subtract:
            case Keys.OemMinus:
                if (CanDecreaseBoost())
                {
                    AdjustRelativeLevel(-1);
                    e.Handled = true;
                }

                break;

            case Keys.Enter:
                if (_model.View.TabId == Enums.eType.None)
                {
                    CommitEmptySelection();
                    e.Handled = true;
                }
                else if (_hoverMainIndex >= 0)
                {
                    e.Handled = HandleMainItemEnter(_hoverMainIndex, commitFinalSelection: true);
                }
                else if (_model.View.PickerId >= 0)
                {
                    e.Handled = HandleMainItemEnter(_model.View.PickerId, commitFinalSelection: true);
                }
                else if (_model.View.TabId == Enums.eType.SetO && _model.View.SetStage == SetPickerStage.SetFamilyGrid && _model.View.SetId >= 0)
                {
                    var familyIndex = Array.IndexOf(_model.SetIds, _model.View.SetId);
                    e.Handled = HandleMainItemEnter(familyIndex, commitFinalSelection: true);
                }

                if (e.Handled)
                {
                    e.Handled = true;
                }

                break;

            case Keys.Up:
            case Keys.Down:
                if (_model.View.TabId == Enums.eType.None)
                {
                    _clearAction = e.KeyCode == Keys.Up ? 0 : 1;
                    _confirmClearAll = false;
                    e.Handled = true;
                }
                else
                {
                    e.Handled = MoveMainSelection(e.KeyCode);
                }
                break;

            case Keys.Left:
            case Keys.Right:
                e.Handled = MoveMainSelection(e.KeyCode);
                break;

            case Keys.Escape:
                EnhancementSelectionCancelled?.Invoke();
                e.Handled = true;
                break;
        }

        if (e.Handled)
            Invalidate();
    }

    private bool MoveMainSelection(Keys key)
    {
        var count = BuildMainItems().Count;
        if (count == 0) return false;

        var current = _hoverMainIndex >= 0 ? _hoverMainIndex : _model.View.PickerId;
        if (current < 0) current = 0;
        var delta = key switch
        {
            Keys.Left => -1,
            Keys.Right => 1,
            Keys.Up => -MainGridColumns,
            Keys.Down => MainGridColumns,
            _ => 0
        };
        _hoverMainIndex = Math.Clamp(current + delta, 0, count - 1);
        _hoverRailIndex = _hoverHeaderIndex = -1;

        var layouts = BuildMainItemLayouts(out var contentHeight);
        var item = layouts[_hoverMainIndex].Bounds;
        var viewport = _layout.MainViewport;
        if (item.Top - _mainScrollOffset < viewport.Top)
            _mainScrollOffset = item.Top - viewport.Top;
        else if (item.Bottom - _mainScrollOffset > viewport.Bottom)
            _mainScrollOffset = item.Bottom - viewport.Bottom;
        _mainScrollOffset = ClampScrollOffset(_mainScrollOffset, contentHeight, viewport.Height);
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            Region?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void OnThemeChanged()
    {
        _palette = EnhSelectorVisualPalette.FromTheme(ThemeManager.CurrentTheme);
        ForeColor = Palette.Text;
        _levelInput.BackColor = Palette.PanelBottom;
        _levelInput.ForeColor = string.IsNullOrEmpty(_levelError) ? Palette.Text : Palette.WarningText;
        Invalidate();
    }

    private void DrawOuterFrame(Graphics g)
    {
        EnhSelectorFrameRenderer.DrawOuterFrame(g, _layout.OuterBounds, Palette, 10);
    }

    private void DrawTitleBar(Graphics g)
    {
        using var titleFont = CreateScaledFont("Segoe UI", 12.5f, FontStyle.Bold, 10.5f);
        var title = InDesigner ? "Aimed Shot" : _hoverTitle ?? "Choose Enhancement";
        var titleRect = Rectangle.FromLTRB(_layout.TitleBar.Left + 16, _layout.TitleBar.Top, _layout.CloseButton.Left - 12, _layout.TitleBar.Bottom);
        if (_owner != null && _slotIndex >= 0)
        {
            using var slotFont = CreateScaledFont("Segoe UI", 10f, FontStyle.Regular, 8f);
            var slotRect = new Rectangle(_layout.CloseButton.Left - 132, titleRect.Top, 120, titleRect.Height);
            EnhSelectorFrameRenderer.DrawText(g, $"Slot {_slotIndex + 1} of {_owner.SlotCount}", slotFont, Palette.Text, slotRect, ContentAlignment.MiddleRight, StringTrimming.EllipsisCharacter);
            titleRect.Width = Math.Max(0, slotRect.Left - titleRect.Left - 10);
        }
        EnhSelectorFrameRenderer.DrawText(g, title, titleFont, Palette.HeaderText, titleRect, ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);

        _closeHovered = _layout.CloseButton.Contains(PointToClient(MousePosition));
        EnhSelectorFrameRenderer.DrawCloseButton(g, _layout.CloseButton, Palette, _closeHovered, false);
    }

    private void DrawTabs(Graphics g)
    {
        using var labelFont = CreateScaledFont("Segoe UI", 10.5f, FontStyle.Bold, 9.5f);
        EnhSelectorFrameRenderer.DrawPanel(g, _layout.TabStrip, Palette, 6);

        for (var i = 0; i < _layout.TabButtons.Length; i++)
        {
            var rect = _layout.TabButtons[i];
            var selected = !InDesigner && _model.View.TabId == HeaderIndexToType(i) || InDesigner && i == 4;
            var hovered = _hoverHeaderIndex == i;

            _headerRects.Add((rect, i));
            EnhSelectorFrameRenderer.DrawTab(g, rect, Palette, selected, hovered);
            if (i > 0)
            {
                using var divider = new Pen(Color.FromArgb(72, Palette.Divider));
                g.DrawLine(divider, rect.Left, rect.Top + 8, rect.Left, rect.Bottom - 8);
            }

            var iconSize = GetScaleBand() <= 0.5f ? 32 : GetScaleBand() <= 0.75f ? 34 : 36;
            var iconRect = new Rectangle(rect.Left + (rect.Width - iconSize) / 2, rect.Top + 2, iconSize, iconSize);
            DrawHeaderIcon(g, i, iconRect);

            var labelText = GetHeaderLabel(i);
            var labelRect = Rectangle.FromLTRB(
                rect.Left + 2,
                iconRect.Bottom,
                rect.Right - 2,
                rect.Bottom - 1);
            EnhSelectorFrameRenderer.DrawText(
                g,
                labelText,
                labelFont,
                selected ? Palette.Text : Palette.HeaderText,
                labelRect,
                ContentAlignment.MiddleCenter,
                StringTrimming.EllipsisCharacter);
        }
    }

    private void DrawContent(Graphics g)
    {
        EnhSelectorFrameRenderer.DrawPanel(g, _layout.MainPanel, Palette, 10);
        if (!_layout.RailPanel.IsEmpty) EnhSelectorFrameRenderer.DrawPanel(g, _layout.RailPanel, Palette, 10);
        EnhSelectorFrameRenderer.DrawPanel(g, _layout.InspectorPanel, Palette, 10);

        DrawMainPanel(g);
        if (!_layout.RailPanel.IsEmpty) DrawRailPanel(g);
        else _railScrollbar = ScrollBarVisualState.Empty;
        DrawInspectorPanel(g);
    }

    private void DrawMainPanel(Graphics g)
    {
        if (_model.View.TabId == Enums.eType.None) { DrawClearActions(g); return; }
        using var headerFont = CreateScaledFont("Segoe UI", 12.5f, FontStyle.Bold, 10.5f);
        using var subHeaderFont = CreateScaledFont("Segoe UI", 9.5f, FontStyle.Regular, 8.5f);
        using var chipFont = CreateScaledFont("Segoe UI", 10.5f, FontStyle.Regular, 9f);

        var titleBounds = _layout.MainHeader;

        if (ShouldShowBackButton())
        {
            titleBounds.Width = Math.Max(0, _layout.BackButton.Left - 8 - titleBounds.Left);
            _backHovered = _layout.BackButton.Contains(PointToClient(MousePosition));
            EnhSelectorFrameRenderer.DrawSmallButton(g, _layout.BackButton, Palette, "Back", chipFont, _backHovered, false, true);

        }

        EnhSelectorFrameRenderer.DrawText(g, GetMainHeaderText(), headerFont, Palette.HeaderText, titleBounds, ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);

        var subHeaderText = GetMainSubHeaderText();
        if (!string.IsNullOrWhiteSpace(subHeaderText))
        {
            EnhSelectorFrameRenderer.DrawText(g, subHeaderText, subHeaderFont, Palette.Text, _layout.MainSubHeader, ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);
        }

        var chips = GetMainContextChips();
        if (chips.Count > 0)
        {
            var chipGap = ScalePaintMetric(8, 6);
            var widths = chips
                .Select(chip => Math.Max(72, ScalePaintMetric(18, 12) + TextRenderer.MeasureText(chip.Text, chipFont).Width))
                .ToArray();
            var totalWidth = widths.Sum() + chipGap * Math.Max(0, widths.Length - 1);
            var x = Math.Max(_layout.MainSubHeader.Left, _layout.MainSubHeader.Right - totalWidth);
            var availableLeft = _layout.MainSubHeader.Left + TextRenderer.MeasureText(subHeaderText, subHeaderFont).Width + ScalePaintMetric(18, 12);
            x = Math.Max(x, availableLeft);

            foreach (var chip in chips)
            {
                var chipWidth = Math.Max(72, ScalePaintMetric(18, 12) + TextRenderer.MeasureText(chip.Text, chipFont).Width);
                if (x + chipWidth > _layout.MainSubHeader.Right) break;
                var chipRect = new Rectangle(x, _layout.MainSubHeader.Top, chipWidth, _layout.MainSubHeader.Height);
                EnhSelectorFrameRenderer.DrawChip(g, chipRect, Palette, chip.Text, chipFont, chip.Emphasized);
                x += chipWidth + chipGap;
                if (x >= _layout.MainSubHeader.Right)
                    break;
            }
        }

        using var rule = new Pen(Palette.Divider);
        g.DrawLine(rule, _layout.MainPanel.Left + 2, _layout.MainViewport.Top - 4, _layout.MainPanel.Right - 2, _layout.MainViewport.Top - 4);
        if (_model.View.TabId == Enums.eType.None) DrawClearActions(g);
        else DrawMainItems(g);
    }

    private void DrawMainItems(Graphics g)
    {
        _mainItemRects.Clear();
        var items = BuildMainItemLayouts(out var contentHeight);
        var viewport = _layout.MainViewport;
        _mainScrollOffset = ClampScrollOffset(_mainScrollOffset, contentHeight, viewport.Height);

        var clipState = g.Save();
        g.SetClip(viewport);

        foreach (var item in items)
        {
            var translated = new Rectangle(item.Bounds.X, item.Bounds.Y - _mainScrollOffset, item.Bounds.Width, item.Bounds.Height);
            if (translated.Bottom < viewport.Top || translated.Top > viewport.Bottom)
                continue;

            var isSelected = item.Index >= 0 && IsMainItemSelected(item.Index);
            var isHovered = item.Index >= 0 && _hoverMainIndex == item.Index;
            var isDisabled = item.Kind == MainItemKind.Enhancement && item.Index >= 0 && IsEnhancementGrayed(item.Index);

            if (item.Index >= 0)
            {
                _mainItemRects.Add((Rectangle.Intersect(translated, viewport), item.Index));
            }

            if (isSelected || isHovered)
                EnhSelectorFrameRenderer.DrawCard(g, translated, Palette, isSelected, isHovered, false, 8);

            DrawMainItemContent(g, translated, item, isSelected, isDisabled);
        }

        g.Restore(clipState);
        _mainScrollbar = DrawScrollbar(g, ScrollArea.Main, _layout.MainScrollbarBounds, viewport.Height, contentHeight, _mainScrollOffset);
    }

    private void DrawRailPanel(Graphics g)
    {
        _railItemRects.Clear();
        var items = BuildRailItemLayouts(out var contentHeight);
        var viewport = _layout.RailViewport;
        if (_revealRailSelection)
        {
            var selected = items.FirstOrDefault(item => IsRailItemSelected(item.DataIndex));
            if (!selected.Bounds.IsEmpty && selected.Bounds.Bottom > viewport.Bottom)
                _railScrollOffset = selected.Bounds.Bottom - viewport.Bottom;
            _revealRailSelection = false;
        }
        _railScrollOffset = ClampScrollOffset(_railScrollOffset, contentHeight, viewport.Height);

        using var sectionFont = CreateScaledFont("Segoe UI", 10.5f, FontStyle.Bold, 9f);
        var headerRect = new Rectangle(
            _layout.RailPanel.Left + ScalePaintMetric(10, 6),
            _layout.RailPanel.Top + ScalePaintMetric(6, 4),
            _layout.RailPanel.Width - ScalePaintMetric(20, 12),
            ScalePaintMetric(18, 16));
        EnhSelectorFrameRenderer.DrawText(g, GetRailHeaderText(), sectionFont, Palette.SectionText, headerRect, ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);

        var clipState = g.Save();
        g.SetClip(viewport);

        foreach (var item in items)
        {
            var translated = new Rectangle(item.Bounds.X, item.Bounds.Y - _railScrollOffset, item.Bounds.Width, item.Bounds.Height);
            if (translated.Bottom < viewport.Top || translated.Top > viewport.Bottom)
                continue;

            var selected = IsRailItemSelected(item.DataIndex);
            var hovered = _hoverRailIndex == item.DataIndex;

            _railItemRects.Add((Rectangle.Intersect(translated, viewport), item.DataIndex));
            if (selected || hovered) EnhSelectorFrameRenderer.DrawCard(g, translated, Palette, selected, hovered, false, 7);
            DrawRailItemContent(g, translated, item, selected);
        }

        g.Restore(clipState);
        _railScrollbar = DrawScrollbar(g, ScrollArea.Rail, _layout.RailScrollbarBounds, viewport.Height, contentHeight, _railScrollOffset);
    }

    private void DrawInspectorPanel(Graphics g)
    {
        using var headerFont = CreateScaledFont("Segoe UI", 10.5f, FontStyle.Bold, 9f);
        using var titleFont = CreateScaledFont("Segoe UI", 13f, FontStyle.Bold, 11f);
        using var subtitleFont = CreateScaledFont("Segoe UI", 11f, FontStyle.Regular, 9.5f);
        using var sectionFont = CreateScaledFont("Segoe UI", 11f, FontStyle.Bold, 9.5f);
        using var lineFont = CreateScaledFont("Segoe UI", 10.75f, FontStyle.Regular, 9.5f);
        using var tagFont = CreateScaledFont("Segoe UI", 11f, FontStyle.Regular, 9.5f);

        EnhSelectorFrameRenderer.DrawText(g, "Selection Details", headerFont, Palette.SectionText, _layout.InspectorHeader, ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);
        using var toggleFont = CreateScaledFont("Segoe UI", 9.5f, FontStyle.Regular, 8f);
        EnhSelectorFrameRenderer.DrawText(g, _detailsExpanded ? "Details ▴" : "Details ▾", toggleFont,
            Palette.AccentText, _layout.InspectorToggle, ContentAlignment.MiddleRight, StringTrimming.EllipsisCharacter);

        var viewport = _layout.InspectorViewport;
        if (!_detailsExpanded)
        {
            var (title, subtitle) = GetCompactInspectorSummary();
            using var summaryFont = CreateScaledFont("Segoe UI", 10.5f, FontStyle.Bold, 9f);
            using var detailFont = CreateScaledFont("Segoe UI", 9.5f, FontStyle.Regular, 8f);
            EnhSelectorFrameRenderer.DrawText(g, title, summaryFont, Palette.HeaderText,
                new Rectangle(viewport.Left, viewport.Top, viewport.Width, Math.Min(16, viewport.Height)),
                ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);
            if (viewport.Height > 16)
                EnhSelectorFrameRenderer.DrawText(g, subtitle, detailFont, Palette.MutedText,
                    new Rectangle(viewport.Left, viewport.Top + 16, viewport.Width, viewport.Height - 16),
                    ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);
            _inspectorScrollbar = ScrollBarVisualState.Empty;
            return;
        }

        var snapshot = BuildInspectorSnapshot();
        var bodyWidth = Math.Max(40, viewport.Width);
        var contentHeight = MeasureInspectorSnapshot(g, snapshot, bodyWidth, titleFont, subtitleFont, sectionFont, lineFont, tagFont);
        _inspectorScrollOffset = ClampScrollOffset(_inspectorScrollOffset, contentHeight, viewport.Height);

        var clipState = g.Save();
        g.SetClip(viewport);
        RenderInspectorSnapshot(g, snapshot, viewport, _inspectorScrollOffset, titleFont, subtitleFont, sectionFont, lineFont, tagFont);
        g.Restore(clipState);

        _inspectorScrollbar = DrawScrollbar(g, ScrollArea.Inspector, _layout.InspectorScrollbarBounds, viewport.Height, contentHeight, _inspectorScrollOffset);
    }

    private (string Title, string Subtitle) GetCompactInspectorSummary()
    {
        if (_model.View.TabId == Enums.eType.None)
            return (_clearAction == 1 ? "Clear all enhancements" : "Clear this slot", "Allocated slots remain in the build.");

        if (_hoverRailIndex >= 0)
        {
            var railItems = BuildRailItems();
            var item = railItems.FirstOrDefault(x => x.DataIndex == _hoverRailIndex);
            if (!string.IsNullOrEmpty(item.Label))
                return (item.Label, _model.View.TabId == Enums.eType.SetO &&
                    _model.View.SetStage == SetPickerStage.SetEnhancementGrid ? "Click to view this set variant." : "Click to browse this category.");
        }

        if (_hoverMainIndex >= 0 && _model.View.TabId == Enums.eType.SetO &&
            _model.View.SetStage == SetPickerStage.SetFamilyGrid && _hoverMainIndex < _model.SetIds.Length)
        {
            var set = DatabaseAPI.Database.EnhancementSets[_model.SetIds[_hoverMainIndex]];
            return (set.DisplayName, $"Levels {set.LevelMin + 1}–{set.LevelMax + 1} · Click to open pieces");
        }

        var index = _hoverMainIndex >= 0 && _hoverMainIndex < _model.EnhancementIds.Length
            ? _hoverMainIndex : _model.View.PickerId;
        if (index >= 0 && index < _model.EnhancementIds.Length)
        {
            var id = _model.EnhancementIds[index];
            var reason = GetDisabledReason(index);
            var subtitle = BuildFooterBodyForEnhancement(id);
            if ((_model.View.TabId is Enums.eType.InventO or Enums.eType.SetO) &&
                !_model.IsNaturallyAttuned(id) && !DatabaseAPI.IsAttunedSetVariant(id))
                subtitle += $" · Level {CheckAndReturnIoLevel(id)}";
            return (GetDisplayNameForEnhancement(id), string.IsNullOrEmpty(reason) ? subtitle : reason);
        }

        return (GetMainHeaderText(), GetMainSubHeaderText());
    }

    private void DrawFooter(Graphics g)
    {
        EnhSelectorFrameRenderer.DrawPanel(g, _layout.FooterLevelPanel,
            Palette.PanelTop, Palette.PanelBottom, Palette.PanelBorder, Color.Transparent, 10);

        DrawFooterLevelPanel(g);
        DrawFooterHint(g);
    }

    private void DrawFooterLevelPanel(Graphics g)
    {
        using var font = CreateScaledFont("Segoe UI", 11f, FontStyle.Regular, 9.5f);
        using var buttonFont = CreateScaledFont("Segoe UI", 11f, FontStyle.Bold, 8f);
        if (_model.View.TabId == Enums.eType.None)
        {
            var enabled = _clearAction == 0 ? _initialEnhancementId >= 0 : _clearAction == 1 && _slotted.Length > 0;
            var text = _clearAction == 1 ? (_confirmClearAll ? "Confirm clear all" : "Clear all…") : "Clear this slot";
            EnhSelectorFrameRenderer.DrawSmallButton(g, _layout.FooterActionButton, Palette, text, font,
                _layout.FooterActionButton.Contains(PointToClient(MousePosition)), false, enabled);
            return;
        }
        if (!HasSelectedEnhancement()) return;
        var classic = _model.View.TabId is Enums.eType.Normal or Enums.eType.SpecialO;
        var hasIoLevel = _model.View.TabId is Enums.eType.InventO or Enums.eType.SetO;
        var id = _model.EnhancementIds[_model.View.PickerId];
        var attuned = _model.IsNaturallyAttuned(id) || DatabaseAPI.IsAttunedSetVariant(id);
        var panel = _layout.FooterLevelPanel;
        if (attuned)
        {
            // Attuned enhancements have neither an editable level nor a boost
            // count. Keep their status here, without a misleading disabled 0.
            EnhSelectorFrameRenderer.DrawText(g, "Attuned • Scales with character level", font, Palette.Text,
                Rectangle.Inflate(panel, -16, -5), ContentAlignment.MiddleRight, StringTrimming.EllipsisCharacter);
            return;
        }
        var middle = panel.Left + panel.Width / 2;
        var top = _layout.FooterMinusButton.Top;
        var height = _layout.FooterMinusButton.Height;
        using var divider = new Pen(Palette.Divider);
        g.DrawLine(divider, middle, panel.Top + 7, middle, panel.Bottom - 7);
        if (hasIoLevel)
        {
            EnhSelectorFrameRenderer.DrawText(g, "Level", font, Palette.Text,
                new Rectangle(panel.Left + 8, top, 44, height),
                ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);
            var pointer = PointToClient(MousePosition);
            EnhSelectorFrameRenderer.DrawSmallButton(g, _layout.FooterIoMinusButton, Palette, "−", buttonFont,
                _layout.FooterIoMinusButton.Contains(pointer), false, CanAdjustIoLevel(-1));
            EnhSelectorFrameRenderer.DrawSmallButton(g, _layout.FooterIoPlusButton, Palette, "+", buttonFont,
                _layout.FooterIoPlusButton.Contains(pointer), false, CanAdjustIoLevel(1));
            if (!_levelInput.Visible)
                EnhSelectorFrameRenderer.DrawCenteredText(g, CheckAndReturnIoLevel().ToString(), font, Palette.Text,
                    Rectangle.FromLTRB(_layout.FooterIoMinusButton.Right, top, _layout.FooterIoPlusButton.Left, top + height));
        }
        else
            EnhSelectorFrameRenderer.DrawText(g, $"Level {MidsContext.Config.ForceLevel}", font, Palette.Text,
                Rectangle.FromLTRB(panel.Left + 5, top, middle - 5, top + height), ContentAlignment.MiddleCenter, StringTrimming.EllipsisCharacter);
        EnhSelectorFrameRenderer.DrawText(g, classic ? "Rel." : "Boost", font, Palette.Text, new Rectangle(middle + 8, top, 46, height),
            ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);
        var value = _model.View.RelLevel.ToInt();
        EnhSelectorFrameRenderer.DrawCenteredText(g, classic && value > 0 ? $"+{value}" : value.ToString(), font, Palette.Text,
            Rectangle.FromLTRB(_layout.FooterMinusButton.Right, top, _layout.FooterPlusButton.Left, top + height));
        EnhSelectorFrameRenderer.DrawSmallButton(g, _layout.FooterMinusButton, Palette, "−", buttonFont, _minusHovered, _minusPressed, CanDecreaseBoost());
        EnhSelectorFrameRenderer.DrawSmallButton(g, _layout.FooterPlusButton, Palette, "+", buttonFont, _plusHovered, _plusPressed, CanIncreaseBoost());
    }

    private bool CanAdjustIoLevel(int delta = 0)
    {
        if (!HasSelectedEnhancement() || _model.View.TabId is not (Enums.eType.InventO or Enums.eType.SetO)) return false;
        var id = _model.EnhancementIds[_model.View.PickerId];
        if (_model.IsNaturallyAttuned(id) || DatabaseAPI.IsAttunedSetVariant(id)) return false;
        if (!TryGetEnhancementDisplayLevelRange(id, out var min, out var max)) return false;
        var current = CheckAndReturnIoLevel();
        return delta < 0 ? current > min : delta > 0 ? current < max : min < max;
    }

    private void AdjustIoLevel(int delta)
    {
        if (!CanAdjustIoLevel(delta)) return;
        var current = CheckAndReturnIoLevel();
        // Common IOs have discrete craft levels; step to the next valid level.
        for (var step = 1; step <= 5; step++)
        {
            _model.View.IoLevel = current + delta * step;
            if (CheckAndReturnIoLevel() != current) break;
        }
        _model.View.IoLevel = CheckAndReturnIoLevel();
        _levelError = null;
        _inspectorScrollOffset = 0;
        Invalidate();
    }

    private void SyncLevelInput()
    {
        var show = HasSelectedEnhancement() && (_model.View.TabId is Enums.eType.InventO or Enums.eType.SetO);
        var id = show ? _model.EnhancementIds[_model.View.PickerId] : -1;
        show &= id >= 0 && !_model.IsNaturallyAttuned(id) && !DatabaseAPI.IsAttunedSetVariant(id);
        if (!show)
        {
            _levelInput.Visible = false;
            return;
        }

        var left = _layout.FooterIoMinusButton.Right + 1;
        var right = _layout.FooterIoPlusButton.Left - 1;
        _levelInput.Bounds = new Rectangle(left, _layout.FooterIoMinusButton.Top, Math.Max(24, right - left),
            _layout.FooterIoMinusButton.Height);
        if (!_levelInput.Focused && string.IsNullOrEmpty(_levelError))
        {
            var text = CheckAndReturnIoLevel(id).ToString();
            if (_levelInput.Text != text)
            {
                _syncingLevelInput = true;
                _levelInput.Text = text;
                _syncingLevelInput = false;
            }
        }
        _levelInput.ForeColor = string.IsNullOrEmpty(_levelError) ? Palette.Text : Palette.WarningText;
        _levelInput.Visible = true;
    }

    private void OnLevelInputTextChanged(object? sender, EventArgs e)
    {
        if (_syncingLevelInput || !HasSelectedEnhancement()) return;
        TryAcceptTypedLevel(_model.EnhancementIds[_model.View.PickerId]);
        Invalidate();
    }

    private void OnLevelInputKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Enter when HasSelectedEnhancement():
                CommitEnhancementSelection(_model.View.PickerId);
                e.SuppressKeyPress = true;
                break;
            case Keys.Escape:
                EnhancementSelectionCancelled?.Invoke();
                e.SuppressKeyPress = true;
                break;
            case Keys.Up:
            case Keys.Down:
                AdjustIoLevel(e.KeyCode == Keys.Up ? 1 : -1);
                e.SuppressKeyPress = true;
                break;
        }
    }

    private bool TryAcceptTypedLevel(int enhancementId)
    {
        if (!_levelInput.Visible || _model.View.TabId is not (Enums.eType.InventO or Enums.eType.SetO) ||
            _model.IsNaturallyAttuned(enhancementId) || DatabaseAPI.IsAttunedSetVariant(enhancementId))
            return true;

        var hasRange = TryGetEnhancementDisplayLevelRange(enhancementId, out var min, out var max);
        if (!hasRange) { min = 10; max = 50; }
        if (!int.TryParse(_levelInput.Text, out var typed) || typed < min || typed > max)
        {
            _levelError = $"Enter a level from {min} to {max}.";
            _levelInput.ForeColor = Palette.WarningText;
            return false;
        }

        var previous = _model.View.IoLevel;
        _model.View.IoLevel = typed;
        if (CheckAndReturnIoLevel(enhancementId) != typed)
        {
            _model.View.IoLevel = previous;
            _levelError = "Use a valid crafted IO level.";
            _levelInput.ForeColor = Palette.WarningText;
            return false;
        }

        _levelError = null;
        _levelInput.ForeColor = Palette.Text;
        return true;
    }

    private void DrawClearActions(Graphics g)
    {
        _mainItemRects.Clear();
        _mainScrollbar = ScrollBarVisualState.Empty;
        using var title = CreateScaledFont("Segoe UI", 12f, FontStyle.Bold, 10f);
        using var body = CreateScaledFont("Segoe UI", 11f, FontStyle.Regular, 9.5f);
        for (var i = 0; i < 2; i++)
        {
            var rowHeight = ScalePaintMetric(68, 62);
            var rect = new Rectangle(_layout.MainPanel.Left + 9, _layout.MainViewport.Top + i * (rowHeight + 6),
                _layout.MainPanel.Width - 18, rowHeight);
            _mainItemRects.Add((rect, i));
            var enabled = i == 0 ? _initialEnhancementId >= 0 : _slotted.Length > 0;
            EnhSelectorFrameRenderer.DrawCard(g, rect, Palette, _clearAction == i && enabled, _hoverMainIndex == i, !enabled);
            var icon = new Rectangle(rect.Left + 12, rect.Top + (rect.Height - 38) / 2, 38, 38);
            if (enabled) DrawEmptySlotIcon(g, icon);
            else
            {
                using var pen = new Pen(Palette.MutedText, 2);
                g.DrawEllipse(pen, Rectangle.Inflate(icon, -4, -4));
            }
            if (i == 1) DrawEmptySlotIcon(g, new Rectangle(icon.Right + 2, icon.Top, icon.Width, icon.Height));
            var left = rect.Left + 98;
            EnhSelectorFrameRenderer.DrawText(g, i == 0 ? "Clear this slot" : "Clear all enhancements from this power", title,
                enabled ? Palette.HeaderText : Palette.MutedText,
                Rectangle.FromLTRB(left, rect.Top + 10, rect.Right - 10, rect.Top + 34), ContentAlignment.TopLeft, StringTrimming.EllipsisWord);
            EnhSelectorFrameRenderer.DrawText(g, i == 0
                    ? (_initialEnhancementId < 0 ? "This slot is already empty." : "Remove the enhancement in this slot.")
                    : $"{_slotted.Length} enhancements on {DatabaseAPI.Database.Power.ElementAtOrDefault(_powerId)?.DisplayName}",
                body, Palette.MutedText, Rectangle.FromLTRB(left, rect.Top + 36, rect.Right - 10, rect.Bottom - 4),
                ContentAlignment.TopLeft, StringTrimming.EllipsisWord);
        }
    }

    private EnhSelectorInspectorSnapshot BuildEmptySnapshot()
    {
        var all = _clearAction == 1;
        return new EnhSelectorInspectorSnapshot
        {
            Title = all ? "Clear all enhancements" : _clearAction == 0 ? "Clear this slot" : "Empty Slot",
            Subtitle = all ? $"{DatabaseAPI.Database.Power.ElementAtOrDefault(_powerId)?.DisplayName} • {_slotted.Length} enhancements"
                : "Choose an action",
            Sections = [new EnhSelectorInspectorSection
            {
                Lines = [
                    all ? $"Removes all {_slotted.Length} enhancements from this power." : "Removes only the enhancement in this slot.",
                    $"All {_owner?.SlotCount ?? 0} allocated slots and their placement levels are preserved.",
                    "Alternate slotting is preserved."
                ]
            }],
            Note = _confirmClearAll ? "Confirm below to clear all enhancements, or Esc to close." : ""
        };
    }

    private void DrawFooterHint(Graphics g)
    {
        var text = _levelError ?? GetFooterHintText();
        if (string.IsNullOrWhiteSpace(text) || _layout.FooterHintBounds.IsEmpty)
            return;

        using var hintFont = CreateScaledFont("Segoe UI", 9.1f, FontStyle.Regular, 7.1f);
        EnhSelectorFrameRenderer.DrawText(
            g,
            text,
            hintFont,
            _levelError is null ? Palette.Text : Palette.WarningText,
            _layout.FooterHintBounds,
            ContentAlignment.MiddleLeft,
            StringTrimming.EllipsisCharacter);
    }

    private void DrawHeaderIcon(Graphics g, int index, Rectangle rect)
    {
        if (!InDesigner && index == 0 && AssetManager.EmptySlot?.Bitmap is not null)
        {
            DrawEmptySlotIcon(g, rect);
            return;
        }

        if (!InDesigner &&
            AssetManager.EnhTypes.TryGetValue(index, out var iconBitmap) &&
            iconBitmap?.Bitmap is not null)
        {
            g.DrawImage(iconBitmap.Bitmap, rect);
            return;
        }

        using var fallbackFont = CreateScaledFont("Segoe UI", index == 0 ? 14f : 11f, FontStyle.Bold, 8f);
        var glyph = index switch
        {
            0 => "O",
            1 => "OR",
            2 => "IO",
            3 => "SP",
            4 => "ST",
            _ => "?"
        };

        EnhSelectorFrameRenderer.DrawCenteredText(g, glyph, fallbackFont, Palette.AccentText, rect);
    }

    private static void DrawEmptySlotIcon(Graphics g, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        EnhSelectorFrameRenderer.DrawEmptyEnhancementSocket(g, bounds,
            (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).PowerSlot);
    }

    private void DrawMainItemContent(Graphics g, Rectangle bounds, MainItemLayout item, bool selected, bool disabled)
    {
        if (item.Kind == MainItemKind.Placeholder) return;
        var iconRect = GetContentIconBounds(bounds, false);
        switch (item.Kind)
        {
            case MainItemKind.SetFamily:
                AssetManager.DrawEnhancementSet(g, iconRect, item.DataId);
                break;
            case MainItemKind.Enhancement:
                if (IsValidEnhancementId(item.DataId))
                {
                    using var attributes = GetImageAttributes(disabled);
                    AssetManager.DrawEnhancementAt(g, iconRect, GetEnhImageIndex(item.DataId), item.DataId,
                        _model.View.TabId, _model.View.GradeId, attributes);
                }
                break;
        }
        // The compact grid uses the game's enhancement icons. Full names and
        // eligibility reasons are shown in the detail strip on hover/focus.
    }

    private void DrawRailItemContent(Graphics g, Rectangle bounds, RailItemLayout item, bool selected)
    {
        using var textFont = CreateScaledFont("Segoe UI", 9f, FontStyle.Regular, 8f);
        var showLabel = _model.View.TabId == Enums.eType.SetO &&
                        _model.View.SetStage == SetPickerStage.SetEnhancementGrid;
        var iconSize = showLabel ? 22 : GetRailCategoryIconSize();
        var iconRect = showLabel
            ? GetContentIconBounds(bounds, true)
            : new Rectangle(bounds.Left + (bounds.Width - iconSize) / 2,
                bounds.Top + (bounds.Height - iconSize) / 2, iconSize, iconSize);
        var textRect = Rectangle.FromLTRB(iconRect.Right + 3, bounds.Top + 2, bounds.Right - 2, bounds.Bottom - 2);

        switch (_model.View.TabId)
        {
            case Enums.eType.Normal:
                if (AssetManager.EnhGrades.TryGetValue(item.IconKey, out var gradeIcon) && gradeIcon?.Bitmap is not null)
                {
                    if (AssetManager.TryGetClassicGradeBorderBitmap(
                            (Enums.eEnhGrade)item.IconKey,
                            AssetManager.OriginIndex,
                            out var borderImage) &&
                        borderImage?.Bitmap is not null)
                    {
                        g.DrawImage(borderImage.Bitmap, iconRect);
                    }

                    g.DrawImage(gradeIcon.Bitmap, iconRect);
                }

                break;

            case Enums.eType.SpecialO:
                if (AssetManager.EnhSpecials.TryGetValue(item.IconKey, out var specialIcon) && specialIcon?.Bitmap is not null)
                {
                    g.DrawImage(specialIcon.Bitmap, iconRect);
                }

                break;

            case Enums.eType.SetO when _model.View.SetStage == SetPickerStage.SetEnhancementGrid:
                if (_model.View.SetId >= 0)
                    AssetManager.DrawEnhancementSetVariant(g, iconRect, _model.View.SetId, (SetVariantKind)item.IconKey);
                break;

            case Enums.eType.SetO:
                if (AssetManager.SetTypes.TryGetValue(item.IconKey, out var setIcon) && setIcon?.Bitmap is not null)
                {
                    g.DrawImage(setIcon.Bitmap, iconRect);
                }

                break;
        }

        if (showLabel)
            EnhSelectorFrameRenderer.DrawText(g, item.Label, textFont, Palette.Text, textRect,
                ContentAlignment.MiddleLeft, StringTrimming.None);
    }

    private ScrollBarVisualState DrawScrollbar(Graphics g, ScrollArea area, Rectangle bounds, int viewportHeight, int contentHeight, int offset)
    {
        if (bounds.IsEmpty)
            return ScrollBarVisualState.Empty;

        var state = ScrollBarVisualState.Create(bounds, viewportHeight, contentHeight, offset);
        if (!state.Scrollable)
            return state;

        using var trackPen = new Pen(Color.FromArgb(95, Palette.Divider), 2f);
        var centerX = bounds.Left + bounds.Width / 2;
        g.DrawLine(trackPen, centerX, state.Track.Top, centerX, state.Track.Bottom);

        var hovered = area switch
        {
            ScrollArea.Main => state.Thumb.Contains(PointToClient(MousePosition)),
            ScrollArea.Rail => state.Thumb.Contains(PointToClient(MousePosition)),
            ScrollArea.Inspector => state.Thumb.Contains(PointToClient(MousePosition)),
            _ => false
        };

        using var thumbBrush = new SolidBrush(_dragScrollArea == area || hovered ? Palette.AccentText : Color.FromArgb(170, Palette.AccentText));
        g.FillRectangle(thumbBrush, state.Thumb);
        return state;
    }

    private IReadOnlyList<MainItemLayout> BuildMainItemLayouts(out int contentHeight)
    {
        var items = BuildMainItems();
        var viewport = _layout.MainViewport;
        var columns = MainGridColumns;
        var horizontalInset = 5;
        var verticalInset = 3;
        var cell = GetMainGridCellSize(out var gap);
        var usableWidth = Math.Max(0, viewport.Width - horizontalInset * 2);
        var usedWidth = cell.Width * columns + gap * Math.Max(0, columns - 1);
        var originX = viewport.Left + horizontalInset + Math.Max(0, (usableWidth - usedWidth) / 2);
        var y = viewport.Top + verticalInset;
        var layouts = new List<MainItemLayout>(items.Count);
        for (var first = 0; first < items.Count; first += columns)
        {
            var rowEnd = Math.Min(first + columns, items.Count);
            for (var i = first; i < rowEnd; i++)
                layouts.Add(items[i] with { Bounds = new Rectangle(originX + (i - first) * (cell.Width + gap), y, cell.Width, cell.Height), Index = i });
            y += cell.Height + gap;
        }
        var measuredHeight = items.Count == 0 ? 0 : y - viewport.Top - gap + verticalInset;
        contentHeight = Math.Max(viewport.Height, measuredHeight);
        return layouts;
    }

    private Size GetMainGridCellSize(out int gap)
    {
        var viewport = _layout.MainViewport;
        var columns = MainGridColumns;
        var horizontalInset = 5;
        var usableWidth = Math.Max(0, viewport.Width - horizontalInset * 2);
        gap = 5;
        var cardWidth = Math.Max(52, (usableWidth - gap * (columns - 1)) / columns);
        return new Size(cardWidth, 56);
    }

    private IReadOnlyList<MainItemLayout> BuildMainItems()
    {
        if (InDesigner)
        {
            return
            [
                new MainItemLayout(MainItemKind.SetFamily, 0, 0, "Decimation", "Levels 25 - 40", "6 pieces"),
                new MainItemLayout(MainItemKind.SetFamily, 1, 1, "Thunderstrike", "Levels 20 - 35", "6 pieces"),
                new MainItemLayout(MainItemKind.SetFamily, 2, 2, "Positron's Blast", "Levels 25 - 40", "6 pieces"),
                new MainItemLayout(MainItemKind.SetFamily, 3, 3, "Devastation", "Levels 22 - 35", "6 pieces")
            ];
        }

        if (_model.View.TabId == Enums.eType.SetO && _model.View.SetStage == SetPickerStage.SetFamilyGrid)
        {
            return _model.SetIds.Select((setId, index) =>
            {
                var set = DatabaseAPI.Database.EnhancementSets[setId];
                var pieceCount = DatabaseAPI.GetEnhancementSetProjection(setId).VisiblePieces.Count;
                var range = $"{set.LevelMin + 1}-{set.LevelMax + 1}";
                return new MainItemLayout(
                    MainItemKind.SetFamily,
                    index,
                    setId,
                    set.DisplayName,
                    $"Lv {range}",
                    $"{pieceCount} Pieces");
            }).ToArray();
        }

        return _model.EnhancementIds.Select((enhId, index) =>
        {
            var title = GetDisplayNameForEnhancement(enhId);
            // Special item names include their compact source-provided axes in
            // parentheses. Keep the full name in Details, use those axes on the tile.
            if (_model.View.TabId == Enums.eType.SpecialO && title.EndsWith(')') && title.LastIndexOf(" (", StringComparison.Ordinal) is var suffix && suffix >= 0)
                title = title[(suffix + 2)..^1];
            var subtitle = GetSecondaryLabelForEnhancement(enhId);
            if (string.Equals(title, subtitle, StringComparison.OrdinalIgnoreCase))
            {
                subtitle = string.Empty;
            }

            var detail = GetTertiaryLabelForEnhancement(enhId, index);
            return new MainItemLayout(MainItemKind.Enhancement, index, enhId, title, subtitle, detail);
        }).ToArray();
    }

    private IReadOnlyList<RailItemLayout> BuildRailItemLayouts(out int contentHeight)
    {
        var viewport = _layout.RailViewport;
        var items = BuildRailItems();
        var gap = 2;
        var variantRail = _model.View.TabId == Enums.eType.SetO &&
                          _model.View.SetStage == SetPickerStage.SetEnhancementGrid;
        var categoryIconSize = GetRailCategoryIconSize();
        var layouts = new List<RailItemLayout>(items.Count);
        var y = viewport.Top;

        for (var i = 0; i < items.Count; i++)
        {
            var cardHeight = variantRail
                ? items[i].Label.Contains(' ') ? 46 : 32
                : categoryIconSize + 4;
            var rect = new Rectangle(
                viewport.Left,
                y,
                viewport.Width,
                cardHeight);
            layouts.Add(items[i] with { Bounds = rect });
            y += cardHeight + gap;
        }

        var measuredHeight = items.Count == 0 ? 0 : y - viewport.Top - gap;
        contentHeight = Math.Max(viewport.Height, measuredHeight);
        return layouts;
    }

    private IReadOnlyList<RailItemLayout> BuildRailItems()
    {
        if (InDesigner)
        {
            return
            [
                new RailItemLayout(0, 0, "Ranged Damage"),
                new RailItemLayout(1, 1, "Melee Damage"),
                new RailItemLayout(2, 2, "Debuff Damage")
            ];
        }

        return _model.View.TabId switch
        {
            Enums.eType.Normal => _model.NoGrades.Select((grade, index) => new RailItemLayout(index, grade, DatabaseAPI.Database.EnhGradeStringLong[grade])).ToArray(),
            Enums.eType.SpecialO => _model.SpecialTypes.Skip(1).Select((special, index) =>
            {
                var dataIndex = index + 1;
                var specialEnh = DatabaseAPI.GetSpecialEnhByIndex(_model.SpecialTypes[dataIndex]);
                return new RailItemLayout(dataIndex, _model.SpecialTypes[dataIndex], specialEnh.Name);
            }).ToArray(),
            Enums.eType.SetO when _model.View.SetStage == SetPickerStage.SetEnhancementGrid =>
                _model.SetVariants.Select((variant, index) => new RailItemLayout(index, (int)variant, GetSetVariantDisplayName(variant))).ToArray(),
            Enums.eType.SetO => _model.SetTypes.Select((setType, index) => new RailItemLayout(index, setType, DatabaseAPI.GetSetTypeByIndex(setType).Name)).ToArray(),
            _ => []
        };
    }

    private EnhSelectorInspectorSnapshot BuildInspectorSnapshot()
    {
        if (!InDesigner && _model.View.TabId == Enums.eType.None) return BuildEmptySnapshot();
        if (InDesigner)
        {
            return new EnhSelectorInspectorSnapshot
            {
                Title = "Decimation",
                Subtitle = "Ranged Damage Set",
                AccentLine = "Browse a set family, then drill into pieces without relying on popups.",
                Tags = Chips("Sets", "Persistent Details"),
                Sections =
                [
                    new EnhSelectorInspectorSection
                    {
                        Heading = "Flow",
                        Lines =
                        [
                            "Set type rail -> set family grid -> variant rail and set piece grid.",
                            "Footer keeps level and boost controls in view."
                        ]
                    }
                ]
            };
        }

        if (_hoverHeaderIndex >= 0)
            return BuildHeaderSnapshot(_hoverHeaderIndex);

        if (_hoverRailIndex >= 0)
            return BuildRailSnapshot(_hoverRailIndex);

        if (_hoverMainIndex >= 0)
            return BuildMainHoverSnapshot(_hoverMainIndex);

        if (_model.View.TabId == Enums.eType.SetO)
        {
            return _model.View.SetStage switch
            {
                SetPickerStage.SetEnhancementGrid when _model.View.PickerId >= 0 && _model.View.PickerId < _model.EnhancementIds.Length
                    => BuildEnhancementSnapshot(_model.EnhancementIds[_model.View.PickerId], _model.View.PickerId, true),
                SetPickerStage.SetFamilyGrid when _model.View.SetTypeId >= 0 && _model.View.SetTypeId < _model.SetTypes.Length
                    => BuildSetTypeSnapshot(_model.View.SetTypeId),
                _ => BuildTabSnapshot(_model.View.TabId)
            };
        }

        if (_model.View.PickerId >= 0 && _model.View.PickerId < _model.EnhancementIds.Length)
            return BuildEnhancementSnapshot(_model.EnhancementIds[_model.View.PickerId], _model.View.PickerId, true);

        return BuildTabSnapshot(_model.View.TabId);
    }

    private EnhSelectorInspectorSnapshot BuildHeaderSnapshot(int index)
    {
        var headerTag = GetHeaderCountText(index);
        return new EnhSelectorInspectorSnapshot
        {
            Title = GetHeaderHoverInfo(index),
            Subtitle = GetHeaderLabel(index),
            AccentLine = index == 0
                ? "Clear the current slot without leaving the picker."
                : HeaderIndexToType(index) switch
                {
                    Enums.eType.Normal => $"{_normalEnhs.Length} compatible origin enhancements for this power.",
                    Enums.eType.InventO => $"{_inventionEnhs.Length} compatible IO enhancements for this power.",
                    Enums.eType.SpecialO => $"{Math.Max(0, _model.SpecialTypes.Length - 1)} special enhancement categories for this power.",
                    Enums.eType.SetO => $"{_setFamilyCount} set families across {_model.SetTypes.Length} set categories.",
                    _ => string.Empty
                },
            Tags = string.IsNullOrWhiteSpace(headerTag) ? [] : Chips(headerTag),
            Sections =
            [
                new EnhSelectorInspectorSection
                {
                    Heading = "Current View",
                    Lines =
                    [
                        index == 0
                            ? "Empty-slot selection remains available until you commit or close the picker."
                            : index == 2 ? "Select an IO to inspect it and adjust its invention level."
                            : "Select a category to refresh the main pane with matching enhancements."
                    ]
                }
            ]
        };
    }

    private EnhSelectorInspectorSnapshot BuildRailSnapshot(int dataIndex)
    {
        return _model.View.TabId switch
        {
            Enums.eType.Normal => BuildGradeSnapshot(dataIndex),
            Enums.eType.SpecialO => BuildSpecialSnapshot(dataIndex),
            Enums.eType.SetO when _model.View.SetStage == SetPickerStage.SetEnhancementGrid &&
                _model.View.SetId >= 0 && dataIndex >= 0 && dataIndex < _model.SetVariants.Length =>
                BuildVariantSnapshot(_model.View.SetId, _model.SetVariants[dataIndex]),
            Enums.eType.SetO => BuildSetTypeSnapshot(dataIndex),
            _ => BuildTabSnapshot(_model.View.TabId)
        };
    }

    private EnhSelectorInspectorSnapshot BuildGradeSnapshot(int dataIndex)
    {
        if (dataIndex < 0 || dataIndex >= _model.NoGrades.Length)
            return BuildTabSnapshot(_model.View.TabId);

        var grade = (Enums.eEnhGrade)_model.NoGrades[dataIndex];
        var gradeName = DatabaseAPI.Database.EnhGradeStringLong[(int)grade];
        return new EnhSelectorInspectorSnapshot
        {
            Title = gradeName,
            Subtitle = "Origin Enhancement Grade",
            AccentLine = $"{_normalEnhs.Length} compatible origin enhancements at this grade.",
            Tags = Chips("Origin"),
            Sections =
            [
                new EnhSelectorInspectorSection
                {
                    Heading = "Available",
                    Lines = [$"{_normalEnhs.Length} compatible origin enhancements for this power."]
                }
            ]
        };
    }

    private EnhSelectorInspectorSnapshot BuildSpecialSnapshot(int dataIndex)
    {
        if (dataIndex < 0 || dataIndex >= _model.SpecialTypes.Length)
            return BuildTabSnapshot(_model.View.TabId);

        var special = DatabaseAPI.GetSpecialEnhByIndex(_model.SpecialTypes[dataIndex]);
        return new EnhSelectorInspectorSnapshot
        {
            Title = special.Name,
            Subtitle = "Special Enhancement Type",
            AccentLine = special.Description,
            Tags = Chips("Special"),
            Sections =
            [
                new EnhSelectorInspectorSection
                {
                    Heading = "Available",
                    Lines = [$"{GetValidEnhancements(_powerId, Enums.eType.SpecialO, _model.SpecialTypes[dataIndex]).Count} matching enhancements for this power."]
                }
            ]
        };
    }

    private EnhSelectorInspectorSnapshot BuildSetTypeSnapshot(int dataIndex)
    {
        if (dataIndex < 0 || dataIndex >= _model.SetTypes.Length)
            return BuildTabSnapshot(_model.View.TabId);

        var setType = _model.SetTypes[dataIndex];
        var label = DatabaseAPI.GetSetTypeByIndex(setType).Name;
        var sets = GetSets(setType)
            .Take(5)
            .Select(setId => DatabaseAPI.Database.EnhancementSets[setId].DisplayName)
            .ToArray();

        return new EnhSelectorInspectorSnapshot
        {
            Title = label,
            Subtitle = "Set Category",
            AccentLine = $"{GetSets(setType).Length} set families in this category.",
            Tags = Chips($"{GetSets(setType).Length} sets"),
            Sections =
            [
                new EnhSelectorInspectorSection
                {
                    Heading = "Examples",
                    Lines = sets.Length > 0 ? sets : ["No visible sets in this category."]
                }
            ]
        };
    }

    private EnhSelectorInspectorSnapshot BuildMainHoverSnapshot(int index)
    {
        if (_model.View.TabId == Enums.eType.SetO && _model.View.SetStage == SetPickerStage.SetFamilyGrid)
        {
            if (index >= 0 && index < _model.SetIds.Length)
                return BuildSetFamilySnapshot(_model.SetIds[index]);
        }

        if (index >= 0 && index < _model.EnhancementIds.Length)
            return BuildEnhancementSnapshot(_model.EnhancementIds[index], index, false);

        return BuildTabSnapshot(_model.View.TabId);
    }

    private EnhSelectorInspectorSnapshot BuildSetFamilySnapshot(int setId)
    {
        var set = DatabaseAPI.Database.EnhancementSets[setId];
        return new EnhSelectorInspectorSnapshot
        {
            Title = set.DisplayName,
            Subtitle = DatabaseAPI.GetSetTypeByIndex(set.SetType).Name,
            AccentLine = $"Levels {set.LevelMin + 1}–{set.LevelMax + 1} • {GetVisiblePieceCount(setId)} pieces",
            Tags = Chips(GetOrderedSetVariants(setId).Select(GetSetVariantDisplayName).ToArray()),
            Sections = BuildPopupBonusSections(setId)
        };
    }

    private EnhSelectorInspectorSnapshot BuildVariantSnapshot(int setId, SetVariantKind variantKind)
    {
        var set = DatabaseAPI.Database.EnhancementSets[setId];
        return new EnhSelectorInspectorSnapshot
        {
            Title = GetSetVariantDisplayName(variantKind),
            Subtitle = set.DisplayName,
            AccentLine = $"{DatabaseAPI.GetSetTypeByIndex(set.SetType).Name} | {FormatVisiblePieceCount(setId)}",
            Tags = Chips(DatabaseAPI.GetSetTypeByIndex(set.SetType).Name),
            Sections =
            [
                new EnhSelectorInspectorSection
                {
                    Heading = "Level Range",
                    Lines = [$"{set.LevelMin + 1} to {set.LevelMax + 1}"]
                },
                new EnhSelectorInspectorSection
                {
                    Heading = "Pieces",
                    Lines = [FormatVisiblePieceCount(setId)]
                }
            ]
        };
    }

    private EnhSelectorInspectorSnapshot BuildEnhancementSnapshot(int enhId, int index, bool fromSelection)
    {
        if (!IsValidEnhancementId(enhId)) return BuildTabSnapshot(_model.View.TabId);
        var enhancement = DatabaseAPI.Database.Enhancements[enhId];
        var tags = new List<EnhSelectorChip>();
        if (TryGetEnhancementRarityChip(enhId, out var rarityChip)) tags.Add(rarityChip);
        if (enhancement.Unique) tags.Add(Chip("Unique"));
        var sections = new List<EnhSelectorInspectorSection>();
        var description = GetResolvedEnhancementDescription(enhId);
        if (!string.IsNullOrWhiteSpace(description))
            sections.Add(new EnhSelectorInspectorSection { Lines = [description] });
        if (enhancement.TypeID is Enums.eType.InventO or Enums.eType.SetO &&
            EnhancementLevelPolicy.GetMinimumSlotLevelZeroBased(enhancement) is int minimumSlotLevel)
        {
            var plannedLevel = PlannerLevelContext.Current.EarnedLevelZeroBased;
            sections.Add(new EnhSelectorInspectorSection
            {
                Heading = "Slotting level",
                Lines = plannedLevel < minimumSlotLevel
                    ? [$"Provider data requires level {minimumSlotLevel + 1} to newly slot this enhancement; the current plan is level {plannedLevel + 1}."]
                    : [$"Can be newly slotted from level {minimumSlotLevel + 1}, according to provider data."],
                IsWarning = plannedLevel < minimumSlotLevel
            });
        }
        if (enhancement.TypeID == Enums.eType.SetO && enhancement.nIDSet >= 0)
            sections.AddRange(BuildSetEnhancementSections(enhId));
        else
        {
            var values = BuildEnhancementValues(enhId);
            if (values.Count > 0) sections.Add(new EnhSelectorInspectorSection { Heading = "Enhancement", Values = values });
        }
        var disabled = GetDisabledReason(index);
        if (!string.IsNullOrWhiteSpace(disabled))
            sections.Add(new EnhSelectorInspectorSection { Heading = "Unavailable", Lines = [disabled], IsWarning = true });
        var subtitle = GetInspectorSubtitleForEnhancement(enhId);
        if (enhancement.TypeID == Enums.eType.SetO)
            subtitle += $" • {GetSetVariantDisplayName(DatabaseAPI.GetSetVariantKind(enhId))}";
        if (enhancement.TypeID is Enums.eType.SetO or Enums.eType.InventO &&
            !_model.IsNaturallyAttuned(enhId) && !DatabaseAPI.IsAttunedSetVariant(enhId))
            subtitle += $" • Level {CheckAndReturnIoLevel(enhId)}";
        return new EnhSelectorInspectorSnapshot
        {
            Title = GetDisplayNameForEnhancement(enhId),
            TitleColor = TryGetEnhancementRarityLabel(enhId, out _, out var rarity) ? rarity switch
            {
                Recipe.RecipeRarity.Rare => PopUp.Colors.Rare,
                Recipe.RecipeRarity.Uncommon => PopUp.Colors.Uncommon,
                Recipe.RecipeRarity.UltraRare => PopUp.Colors.UltraRare,
                _ => Palette.HeaderText
            } : Palette.HeaderText,
            Subtitle = subtitle,
            AccentLine = BuildEnhancementInspectorAccentLine(enhId, index),
            Tags = tags,
            Sections = sections
        };
    }

    private IReadOnlyList<EnhSelectorInspectorSection> BuildSetEnhancementSections(int enhId)
    {
        var setId = DatabaseAPI.Database.Enhancements[enhId].nIDSet;
        var set = DatabaseAPI.Database.EnhancementSets[setId];
        var sections = new List<EnhSelectorInspectorSection>
        {
            new()
            {
                Heading = "",
                Lines = [$"Set Type: {DatabaseAPI.GetSetTypeByIndex(set.SetType).Name}",
                    $"Set Level Range: {set.LevelMin + 1} to {set.LevelMax + 1}"]
            }
        };
        sections.AddRange(BuildPopupBonusSections(setId));
        sections.Add(new EnhSelectorInspectorSection
        {
            Heading = "Set Pieces",
            Lines = DatabaseAPI.GetEnhancementSetProjection(setId).VisiblePieces.Select(p => p.DisplayLabel).ToArray()
        });
        return sections;
    }

    private IReadOnlyList<EnhSelectorInspectorSection> BuildPopupBonusSections(int setId)
    {
        var data = new PopUp.PopupData();
        Character.AppendPopupSetBonuses(ref data, setId, _owner);
        var set = DatabaseAPI.Database.EnhancementSets[setId];
        var context = $"{set.DisplayName} • {GetSlottedPieceCountForSet(setId)} / {GetVisiblePieceCount(setId)}";
        return (data.Sections ?? []).Select(section => new EnhSelectorInspectorSection { PopupSection = section,
            Context = section.Heading?.Contains("SET BONUSES", StringComparison.OrdinalIgnoreCase) == true ? context : "" }).ToArray();
    }

    private EnhSelectorInspectorSnapshot BuildTabSnapshot(Enums.eType tabId)
    {
        var tabTag = GetHeaderCountText(TypeToHeaderIndex(tabId));
        var title = tabId switch
        {
            Enums.eType.None => "Empty Slot",
            Enums.eType.Normal => "Origin Enhancements",
            Enums.eType.InventO => "Invention Origin Enhancements",
            Enums.eType.SpecialO => "Special Enhancements",
            Enums.eType.SetO => "Invention Sets",
            _ => "Enhancements"
        };

        var countLine = tabId switch
        {
            Enums.eType.Normal => $"{_normalEnhs.Length} compatible origin enhancements.",
            Enums.eType.InventO => $"{_inventionEnhs.Length} compatible IO enhancements.",
            Enums.eType.SpecialO => $"{Math.Max(0, _model.SpecialTypes.Length - 1)} special enhancement categories.",
            Enums.eType.SetO => $"{_setFamilyCount} set families across {_model.SetTypes.Length} categories.",
            _ => "Choose whether to clear this slot or all enhancements from this power."
        };

        return new EnhSelectorInspectorSnapshot
        {
            Title = title,
            Subtitle = tabId == Enums.eType.None ? "Clear the current slot" : "Current category",
            AccentLine = tabId switch
            {
                Enums.eType.None => "The picker stays open until you close it or commit an empty slot.",
                Enums.eType.SetO => $"{_setFamilyCount} set families across {_model.SetTypes.Length} set categories.",
                Enums.eType.SpecialO => $"{Math.Max(0, _model.SpecialTypes.Length - 1)} special enhancement categories for this power.",
                Enums.eType.InventO => $"{_inventionEnhs.Length} compatible IO enhancements for this power.",
                Enums.eType.Normal => $"{_normalEnhs.Length} compatible origin enhancements for this power.",
                _ => "Browse compatible enhancements for this power."
            },
            Tags = string.IsNullOrWhiteSpace(tabTag) ? [] : Chips(tabTag),
            Sections =
            [
                new EnhSelectorInspectorSection
                {
                    Heading = "Current View",
                    Lines = [countLine]
                },
                new EnhSelectorInspectorSection
                {
                    Heading = tabId == Enums.eType.SetO ? "Set Flow" : "Selection",
                    Lines =
                    [
                        tabId switch
                        {
                            Enums.eType.None => "Double-click an action to clear it, or use the button below. Allocated slots are preserved.",
                            Enums.eType.SetO => "Choose a set type, open a set family, then select a final set piece to commit.",
                            _ => "Hover to inspect an enhancement. Click or press Enter to slot it."
                        }
                    ]
                }
            ]
        };
    }

    private string BuildFooterBodyForEnhancement(int enhId)
    {
        if (!IsValidEnhancementId(enhId))
            return string.Empty;

        var enhancement = DatabaseAPI.Database.Enhancements[enhId];
        return enhancement.TypeID switch
        {
            Enums.eType.SetO when enhancement.nIDSet >= 0
                => $"{DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].DisplayName} • {GetSetVariantDisplayName(DatabaseAPI.GetSetVariantKind(enhId))}",
            Enums.eType.SpecialO
                => $"Special • {DatabaseAPI.GetSpecialEnhByIndex(enhancement.SubTypeID).Name}",
            Enums.eType.InventO
                => "Invention Origin",
            Enums.eType.Normal
                => $"Origin • {DatabaseAPI.Database.EnhGradeStringLong[(int)_model.View.GradeId]}",
            _ => GetSecondaryLabelForEnhancement(enhId)
        };
    }

    private string GetFooterHintText()
    {
        return _model.View.TabId switch
        {
            Enums.eType.None => "Choose a clear action • Enter to confirm • Esc to close",
            Enums.eType.SetO when _model.View.SetStage == SetPickerStage.SetFamilyGrid && _model.View.SetTypeId < 0
                => "Choose a set category to continue browsing matching set families.",
            Enums.eType.SetO when _model.View.SetStage == SetPickerStage.SetFamilyGrid
                => "Click a set family to open its pieces.",
            Enums.eType.SetO
                => "Hover to inspect • Click or Enter to slot • Esc to close",
            Enums.eType.SpecialO or Enums.eType.InventO or Enums.eType.Normal
                => "Hover to inspect • Click or Enter to slot • Esc to close",
            _ => string.Empty
        };
    }

    private string GetInspectorSubtitleForEnhancement(int enhId)
    {
        if (!IsValidEnhancementId(enhId))
            return string.Empty;

        var enhancement = DatabaseAPI.Database.Enhancements[enhId];
        var title = GetDisplayNameForEnhancement(enhId);
        var subtitle = enhancement.TypeID switch
        {
            Enums.eType.SetO when enhancement.nIDSet >= 0 => DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].DisplayName,
            Enums.eType.SpecialO => DatabaseAPI.GetSpecialEnhByIndex(enhancement.SubTypeID).Name,
            Enums.eType.InventO => "Invention Origin",
            Enums.eType.Normal => DatabaseAPI.Database.EnhGradeStringLong[(int)_model.View.GradeId],
            _ => string.Empty
        };

        return string.Equals(subtitle, title, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : subtitle;
    }

    private bool TryGetEnhancementRarityChip(int enhId, out EnhSelectorChip chip)
    {
        chip = Chip(string.Empty);
        if (!TryGetEnhancementRarityLabel(enhId, out var rarityLabel, out var rarity))
            return false;

        chip = Chip(rarityLabel, style: GetChipStyleForRarity(rarity));
        return true;
    }

    private bool TryGetEnhancementRarityLabel(int enhId, out string rarityLabel)
    {
        if (TryGetEnhancementRarityLabel(enhId, out rarityLabel, out _))
            return true;

        rarityLabel = string.Empty;
        return false;
    }

    private bool TryGetEnhancementRarityLabel(int enhId, out string rarityLabel, out Recipe.RecipeRarity rarity)
    {
        rarityLabel = string.Empty;
        rarity = Recipe.RecipeRarity.Common;

        if (!IsValidEnhancementId(enhId) || !DatabaseAPI.TryGetEnhancementResolvedRarity(enhId, out rarity))
            return false;

        rarityLabel = FormatRarityLabel(rarity);
        return true;
    }

    private static string FormatRarityLabel(Recipe.RecipeRarity rarity)
    {
        return rarity switch
        {
            Recipe.RecipeRarity.UltraRare => "Ultra Rare",
            _ => rarity.ToString()
        };
    }

    private static EnhSelectorChipStyle GetChipStyleForRarity(Recipe.RecipeRarity rarity)
    {
        return rarity switch
        {
            Recipe.RecipeRarity.Uncommon => EnhSelectorChipStyle.RarityUncommon,
            Recipe.RecipeRarity.Rare => EnhSelectorChipStyle.RarityRare,
            Recipe.RecipeRarity.UltraRare => EnhSelectorChipStyle.RarityUltraRare,
            _ => EnhSelectorChipStyle.RarityCommon
        };
    }

    private static EnhSelectorChip Chip(string text, bool emphasized = false, EnhSelectorChipStyle style = EnhSelectorChipStyle.Default)
    {
        return new EnhSelectorChip
        {
            Text = text,
            Emphasized = emphasized,
            Style = style
        };
    }

    private static IReadOnlyList<EnhSelectorChip> Chips(params string[] texts)
    {
        return texts
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .Select(text => Chip(text))
            .ToArray();
    }

    private string BuildEnhancementInspectorAccentLine(int enhId, int index)
    {
        var disabledReason = GetDisabledReason(index);
        if (!string.IsNullOrWhiteSpace(disabledReason))
            return disabledReason;

        if (_model.View.TabId is Enums.eType.InventO or Enums.eType.SetO)
        {
            if (_model.IsNaturallyAttuned(enhId) || DatabaseAPI.IsAttunedSetVariant(enhId))
                return "Attuned • Scales with character level";
            return string.Empty;
        }

        if (_model.View.TabId == Enums.eType.Normal)
        {
            return TryGetEnhancementDisplayLevelRange(enhId, out var min, out var max) ? $"Level Range: {min} – {max}" : "";
        }

        if (TryGetEnhancementDisplayLevelRange(enhId, out var ioMin, out var ioMax))
            return $"Levels {ioMin}-{ioMax}";

        return string.Empty;
    }

    private string GetMainHeaderText()
    {
        if (InDesigner)
            return "Set: Decimation [ 0 / 6 ]";

        if (_model.View.TabId == Enums.eType.SetO)
        {
            return _model.View.SetStage switch
                {
                SetPickerStage.SetFamilyGrid when _model.View.SetTypeId >= 0 && _model.View.SetTypeId < _model.SetTypes.Length
                    => DatabaseAPI.GetSetTypeByIndex(_model.SetTypes[_model.View.SetTypeId]).Name,
                SetPickerStage.SetEnhancementGrid when _model.View.SetId >= 0
                    => DatabaseAPI.Database.EnhancementSets[_model.View.SetId].DisplayName,
                _ => "Set Enhancements"
            };
        }

        return GetHeaderHoverInfo(TypeToHeaderIndex(_model.View.TabId));
    }

    private string GetMainSubHeaderText()
    {
        if (InDesigner)
            return "6 visible pieces in this set.";

        if (_model.View.TabId == Enums.eType.SetO)
        {
            return _model.View.SetStage switch
            {
                SetPickerStage.SetFamilyGrid when _model.View.SetTypeId < 0 => $"{_setFamilyCount} set families available. Please choose a category.",
                SetPickerStage.SetFamilyGrid => $"{_model.SetIds.Length} set families available in this category.",
                SetPickerStage.SetEnhancementGrid when _model.View.SetId >= 0 && _model.View.SetVariant.HasValue
                    => DatabaseAPI.GetSetTypeByIndex(DatabaseAPI.Database.EnhancementSets[_model.View.SetId].SetType).Name,
                SetPickerStage.SetEnhancementGrid when _model.View.SetId >= 0
                    => $"{DatabaseAPI.GetSetTypeByIndex(DatabaseAPI.Database.EnhancementSets[_model.View.SetId].SetType).Name} | {GetVisiblePieceCount(_model.View.SetId)} visible pieces",
                _ => string.Empty
            };
        }

        return _model.View.TabId switch
        {
            Enums.eType.None => "Remove enhancements without removing allocated slots.",
            Enums.eType.Normal => $"{_normalEnhs.Length} compatible enhancements",
            Enums.eType.InventO => $"{_inventionEnhs.Length} compatible enhancements",
            Enums.eType.SpecialO => _model.View.SpecialId > 0 ? DatabaseAPI.GetSpecialEnhByIndex(_model.View.SpecialId).Name : "Choose a Special Type",
            _ => string.Empty
        };
    }

    private List<(string Text, bool Emphasized)> GetMainContextChips()
    {
        return [];
    }

    private string GetRailHeaderText()
    {
        if (InDesigner)
            return "Set Type";

        return _model.View.TabId switch
        {
            Enums.eType.Normal => "Grade",
            Enums.eType.SpecialO => "Special Type",
            Enums.eType.SetO when _model.View.SetStage == SetPickerStage.SetEnhancementGrid => "Variant",
            Enums.eType.SetO => "Set Type",
            _ => "Filter"
        };
    }

    private bool ShouldShowBackButton()
    {
        return _model.View.TabId == Enums.eType.SetO &&
               (_model.View.SetStage != SetPickerStage.SetFamilyGrid || _model.View.SetTypeId > -1);
    }

    private string GetHeaderCountText(int index)
    {
        return index switch
        {
            0 => string.Empty,
            1 => $"({_normalEnhs.Length})",
            2 => $"({_inventionEnhs.Length})",
            3 => $"({Math.Max(0, _model.SpecialTypes.Length - 1)})",
            4 => $"({_setFamilyCount})",
            _ => string.Empty
        };
    }

    private static string GetHeaderLabel(int index)
    {
        return index switch
        {
            0 => "Empty",
            1 => "Origin",
            2 => "IO",
            3 => "Special",
            4 => "Sets",
            _ => string.Empty
        };
    }

    private static string GetHeaderHoverInfo(int index)
    {
        return HeaderIndexToType(index) switch
        {
            Enums.eType.None => "Empty Slot",
            Enums.eType.Normal => "Origin Enhancements",
            Enums.eType.InventO => "Invention Origin (IO)",
            Enums.eType.SpecialO => "Special Enhancements",
            Enums.eType.SetO => "Invention Sets",
            _ => string.Empty
        };
    }

    private static Enums.eType HeaderIndexToType(int index)
    {
        return index switch
        {
            0 => Enums.eType.None,
            1 => Enums.eType.Normal,
            2 => Enums.eType.InventO,
            3 => Enums.eType.SpecialO,
            4 => Enums.eType.SetO,
            _ => Enums.eType.Normal
        };
    }

    private static int TypeToHeaderIndex(Enums.eType type)
    {
        return type switch
        {
            Enums.eType.None => 0,
            Enums.eType.Normal => 1,
            Enums.eType.InventO => 2,
            Enums.eType.SpecialO => 3,
            Enums.eType.SetO => 4,
            _ => 1
        };
    }

    private void HandleHeaderClick(int index)
    {
        _clearAction = -1;
        _confirmClearAll = false;
        _hoverMainIndex = _hoverRailIndex = _hoverHeaderIndex = -1;
        var newTabId = HeaderIndexToType(index);
        if (newTabId == Enums.eType.SetO && _model.View.TabId == Enums.eType.SetO && StepBackSetSelection())
        {
            Invalidate();
            return;
        }

        _model.View.TabId = newTabId;
        _revealRailSelection = true;
        if (newTabId == Enums.eType.Normal && !_model.NoGrades.Contains((int)_model.View.GradeId))
            _model.View.GradeId = _lastGrade;
        if (newTabId == Enums.eType.SpecialO && (_model.View.SpecialId <= 0 || !_model.SpecialTypes.Contains(_model.View.SpecialId)))
            _model.View.SpecialId = _lastSpecial > 0 && _model.SpecialTypes.Contains(_lastSpecial)
                ? _lastSpecial : _model.SpecialTypes.FirstOrDefault(id => id > 0);
        _model.View.RelLevel = ValidateRelativeLevel(_model.View.RelLevel, _model.View.TabId, -1);

        if (newTabId != Enums.eType.None)
            _lastTab = newTabId;

        if (newTabId == Enums.eType.None)
        {
            ResetSetSelection();
            _model.View.PickerId = -1;
            _mainScrollOffset = 0;
            _railScrollOffset = 0;
            _inspectorScrollOffset = 0;
            Invalidate();
            return;
        }

        ResetSetSelection();
        if (newTabId == Enums.eType.SetO && _model.SetTypes.Length > 0)
            EnterSetType(Math.Clamp(_lastSet, 0, _model.SetTypes.Length - 1));
        _hoverRailIndex = -1;
        _mainScrollOffset = 0;
        _railScrollOffset = 0;
        _inspectorScrollOffset = 0;
        SetActiveEnhancements(_powerId, -1, _normalEnhs, _inventionEnhs);
        Invalidate();
    }

    private void HandleRailClick(int index)
    {
        switch (_model.View.TabId)
        {
            case Enums.eType.Normal:
                if (index >= 0 && index < _model.NoGrades.Length)
                {
                    _model.View.GradeId = (Enums.eEnhGrade)_model.NoGrades[index];
                    _lastGrade = _model.View.GradeId;
                }

                break;

            case Enums.eType.SpecialO:
                if (index >= 0 && index < _model.SpecialTypes.Length)
                {
                    _model.View.SpecialId = _model.SpecialTypes[index];
                    _lastSpecial = _model.View.SpecialId;
                    SetActiveEnhancements(_powerId, -1, _normalEnhs, _inventionEnhs);
                }

                break;

            case Enums.eType.SetO:
                if (_model.View.SetStage == SetPickerStage.SetEnhancementGrid &&
                    index >= 0 && index < _model.SetVariants.Length)
                {
                    _model.View.SetVariant = _model.SetVariants[index];
                    SetActiveEnhancements(_powerId, -1, _normalEnhs, _inventionEnhs);
                }
                else if (index >= 0 && index < _model.SetTypes.Length)
                {
                    _lastSet = index;
                    EnterSetType(index);
                }

                break;
        }

        _mainScrollOffset = 0;
        _inspectorScrollOffset = 0;
        Invalidate();
    }

    private void HandleMainItemClick(int index)
    {
        if (_model.View.TabId == Enums.eType.None)
        {
            _clearAction = index;
            _confirmClearAll = false;
            _inspectorScrollOffset = 0;
            Invalidate();
            return;
        }
        if (_model.View.TabId == Enums.eType.SetO && _model.View.SetStage == SetPickerStage.SetFamilyGrid)
        {
            if (index < 0 || index >= _model.SetIds.Length)
                return;

            _model.View.SetId = _model.SetIds[index];
            _model.View.SetVariant = null;
            OpenSelectedSetFamily(-1);
            _mainScrollOffset = 0;
            _inspectorScrollOffset = 0;
            Invalidate();
            return;
        }

        if (index < 0 || index >= _model.EnhancementIds.Length)
            return;

        _model.View.PickerId = index;
        if (IsEnhancementGrayed(index) || !TryAcceptTypedLevel(_model.EnhancementIds[index]))
        {
            Invalidate();
            return;
        }
        CommitEnhancementSelection(index);
    }

    private bool HandleMainItemEnter(int index, bool commitFinalSelection)
    {
        if (_model.View.TabId == Enums.eType.SetO && _model.View.SetStage == SetPickerStage.SetFamilyGrid)
        {
            if (index < 0 || index >= _model.SetIds.Length)
                return false;

            HandleMainItemClick(index);
            return true;
        }

        if (index < 0 || index >= _model.EnhancementIds.Length)
            return false;

        _model.View.PickerId = index;
        if (commitFinalSelection)
        {
            return CommitEnhancementSelection(index);
        }

        Invalidate();
        return true;
    }

    private bool CommitEnhancementSelection(int index)
    {
        if (index < 0 || index >= _model.EnhancementIds.Length)
            return false;

        var enhId = _model.EnhancementIds[index];
        if (!TryAcceptTypedLevel(enhId))
        {
            Invalidate();
            return false;
        }
        var slot = CreateSlotForEnh(enhId, index);
        if (slot is null)
        {
            Invalidate();
            return false;
        }

        PersistLastStateForCurrentView();
        EnhancementPicked?.Invoke(slot);
        return true;
    }

    private void CommitEmptySelection()
    {
        if (_clearAction == 0 && _initialEnhancementId >= 0)
            EnhancementPicked?.Invoke(new I9Slot());
        else if (_clearAction == 1 && _slotted.Length > 0)
        {
            if (_confirmClearAll) ClearAllEnhancementsRequested?.Invoke();
            else _confirmClearAll = true;
        }
    }

    private bool TryHandleScrollbarMouseDown(MouseEventArgs e)
    {
        var target = GetScrollbarAreaAtPoint(e.Location);
        if (target == ScrollArea.None)
            return false;

        Focus();
        var state = GetScrollbarState(target);
        if (!state.Scrollable)
            return true;

        if (state.Thumb.Contains(e.Location))
        {
            _dragScrollArea = target;
            _dragThumbGrabOffsetY = e.Y - state.Thumb.Y;
            Capture = true;
            Invalidate(state.Bounds);
            return true;
        }

        if (state.Track.Contains(e.Location))
        {
            var delta = e.Y < state.Thumb.Top ? -state.ViewportHeight : state.ViewportHeight;
            AdjustScroll(target, delta);
            return true;
        }

        return true;
    }

    private void DragScrollbar(int mouseY)
    {
        var state = GetScrollbarState(_dragScrollArea);
        if (!state.Scrollable)
            return;

        var available = Math.Max(0, state.Track.Height - state.Thumb.Height);
        var maxScroll = Math.Max(0, state.ContentHeight - state.ViewportHeight);
        if (available <= 0 || maxScroll <= 0)
            return;

        var newThumbY = mouseY - _dragThumbGrabOffsetY;
        newThumbY = Math.Max(state.Track.Top, Math.Min(newThumbY, state.Track.Top + available));
        var ratio = (double)(newThumbY - state.Track.Top) / available;
        var offset = (int)Math.Round(ratio * maxScroll);
        SetScrollOffset(_dragScrollArea, offset);
        Invalidate();
    }

    private bool UpdateScrollbarHover(Point pt)
    {
        var area = GetScrollbarAreaAtPoint(pt);
        if (area == ScrollArea.None)
            return false;

        Cursor = Cursors.Hand;
        if (_hoverHeaderIndex != -1 || _hoverMainIndex != -1 || _hoverRailIndex != -1)
        {
            _hoverHeaderIndex = -1;
            _hoverMainIndex = -1;
            _hoverRailIndex = -1;
            Invalidate();
        }

        return true;
    }

    private void UpdateButtonHoverStates(Point pt)
    {
        var oldClose = _closeHovered;
        var oldBack = _backHovered;
        var oldMinus = _minusHovered;
        var oldPlus = _plusHovered;

        _closeHovered = _layout.CloseButton.Contains(pt);
        _backHovered = ShouldShowBackButton() && _layout.BackButton.Contains(pt);
        _minusHovered = _layout.FooterMinusButton.Contains(pt) && CanDecreaseBoost();
        _plusHovered = _layout.FooterPlusButton.Contains(pt) && CanIncreaseBoost();

        if (oldClose != _closeHovered || oldBack != _backHovered || oldMinus != _minusHovered || oldPlus != _plusHovered)
            Invalidate();
    }

    private ScrollArea ResolveScrollArea(Point pt)
    {
        if (_layout.MainViewport.Contains(pt) || _mainScrollbar.Bounds.Contains(pt))
            return ScrollArea.Main;
        if (_layout.RailViewport.Contains(pt) || _railScrollbar.Bounds.Contains(pt))
            return ScrollArea.Rail;
        if (_layout.InspectorViewport.Contains(pt) || _inspectorScrollbar.Bounds.Contains(pt))
            return ScrollArea.Inspector;
        return ScrollArea.None;
    }

    private ScrollArea GetScrollbarAreaAtPoint(Point pt)
    {
        if (_mainScrollbar.Bounds.Contains(pt))
            return ScrollArea.Main;
        if (_railScrollbar.Bounds.Contains(pt))
            return ScrollArea.Rail;
        if (_inspectorScrollbar.Bounds.Contains(pt))
            return ScrollArea.Inspector;
        return ScrollArea.None;
    }

    private ScrollBarVisualState GetScrollbarState(ScrollArea area)
    {
        return area switch
        {
            ScrollArea.Main => _mainScrollbar,
            ScrollArea.Rail => _railScrollbar,
            ScrollArea.Inspector => _inspectorScrollbar,
            _ => ScrollBarVisualState.Empty
        };
    }

    private int GetScrollStep(ScrollArea area)
    {
        return area switch
        {
            ScrollArea.Main => ScalePaintMetric(108, 64),
            ScrollArea.Rail => ScalePaintMetric(92, 64),
            ScrollArea.Inspector => ScalePaintMetric(120, 72),
            _ => 0
        };
    }

    private void AdjustScroll(ScrollArea area, int delta)
    {
        switch (area)
        {
            case ScrollArea.Main:
                _mainScrollOffset = ClampScrollOffset(_mainScrollOffset + delta, _mainScrollbar.ContentHeight, _mainScrollbar.ViewportHeight);
                break;
            case ScrollArea.Rail:
                _railScrollOffset = ClampScrollOffset(_railScrollOffset + delta, _railScrollbar.ContentHeight, _railScrollbar.ViewportHeight);
                break;
            case ScrollArea.Inspector:
                _inspectorScrollOffset = ClampScrollOffset(_inspectorScrollOffset + delta, _inspectorScrollbar.ContentHeight, _inspectorScrollbar.ViewportHeight);
                break;
        }

        Invalidate();
    }

    private void SetScrollOffset(ScrollArea area, int offset)
    {
        switch (area)
        {
            case ScrollArea.Main:
                _mainScrollOffset = ClampScrollOffset(offset, _mainScrollbar.ContentHeight, _mainScrollbar.ViewportHeight);
                break;
            case ScrollArea.Rail:
                _railScrollOffset = ClampScrollOffset(offset, _railScrollbar.ContentHeight, _railScrollbar.ViewportHeight);
                break;
            case ScrollArea.Inspector:
                _inspectorScrollOffset = ClampScrollOffset(offset, _inspectorScrollbar.ContentHeight, _inspectorScrollbar.ViewportHeight);
                break;
        }
    }

    private bool CanDecreaseBoost()
    {
        return InDesigner || HasSelectedEnhancement() && _model.View.RelLevel.ToInt() > GetMinBoostCountForCurrentSelection();
    }

    private bool CanIncreaseBoost()
    {
        return InDesigner || HasSelectedEnhancement() && _model.View.RelLevel.ToInt() < GetMaxBoostCountForCurrentSelection();
    }

    private bool HasSelectedEnhancement()
    {
        return _model.View.TabId != Enums.eType.None && _model.View.PickerId >= 0 &&
               _model.View.PickerId < _model.EnhancementIds.Length &&
               IsValidEnhancementId(_model.EnhancementIds[_model.View.PickerId]);
    }

    private int GetMinBoostCountForCurrentSelection()
    {
        if (HasSelectedEnhancement())
            return DatabaseAPI.NormalizeEnhancementRelativeLevel(_model.EnhancementIds[_model.View.PickerId], (-3).ToEnhRelative()).ToInt();
        return _model.View.TabId switch
        {
            Enums.eType.Normal => -3,
            Enums.eType.SpecialO => -3,
            Enums.eType.InventO or Enums.eType.SetO => 0,
            _ => -3
        };
    }

    private int GetMaxBoostCountForCurrentSelection()
    {
        if (InDesigner)
            return 5;

        if (HasSelectedEnhancement())
            return DatabaseAPI.NormalizeEnhancementRelativeLevel(_model.EnhancementIds[_model.View.PickerId], 5.ToEnhRelative()).ToInt();

        return _model.View.TabId switch
        {
            Enums.eType.Normal => 3,
            Enums.eType.SpecialO => 3,
            Enums.eType.InventO or Enums.eType.SetO => 5,
            _ => 5
        };
    }

    private void AdjustRelativeLevel(int delta)
    {
        var current = _model.View.RelLevel.ToInt();
        var newRaw = current + delta;

        var enhId = -1;
        if (_hoverMainIndex >= 0 && _hoverMainIndex < _model.EnhancementIds.Length)
        {
            enhId = _model.EnhancementIds[_hoverMainIndex];
        }
        else if (_model.View.PickerId >= 0 && _model.View.PickerId < _model.EnhancementIds.Length)
        {
            enhId = _model.EnhancementIds[_model.View.PickerId];
        }

        _model.View.RelLevel = ValidateRelativeLevel(newRaw.ToEnhRelative(), _model.View.TabId, enhId);
    }

    private Enums.eEnhRelative ValidateRelativeLevel(Enums.eEnhRelative current, Enums.eType tabId, int enhId)
    {
        if (IsValidEnhancementId(enhId))
            return DatabaseAPI.NormalizeEnhancementRelativeLevel(enhId, current);

        var value = current.ToInt();
        var clamped = tabId switch
        {
            Enums.eType.Normal => Math.Clamp(value, -3, 3),
            Enums.eType.SpecialO => Math.Clamp(value, -3, 3),
            Enums.eType.InventO or Enums.eType.SetO => Math.Clamp(value, 0, 5),
            _ => Math.Clamp(value, -3, 5)
        };

        return clamped.ToEnhRelative();
    }

    private string GetRelativeLevelLabelForDisplay(Enums.eEnhRelative relLevel)
    {
        var value = relLevel.ToInt();
        return value switch
        {
            > 0 => $" +{value}",
            < 0 => $" {value}",
            _ => string.Empty
        };
    }

    private I9Slot? CreateSlotForEnh(int enhId, int index)
    {
        if (IsEnhancementGrayed(index))
            return default;

        var slot = new I9Slot
        {
            Enh = enhId,
            RelativeLevel = _model.View.RelLevel
        };

        if (_model.View.TabId is Enums.eType.InventO or Enums.eType.SetO)
            slot.IOLevel = _model.View.IoLevel - 1;

        if (_model.View.TabId == Enums.eType.Normal)
            slot.Grade = _model.View.GradeId;

        return slot;
    }

    private void SetActiveEnhancements(int iPower, int initialEnhId, int[] normalEnhs, int[] inventionEnhs)
    {
        _levelError = null;
        int[] enhIdList;
        var tab = _model.View.TabId;
        var specialSubType = _model.View.SpecialId;

        _model.EnhancementNames.Clear();
        _model.EnhancementDescriptions.Clear();
        _model.VisiblePieceIndexes = [];
        _model.SetVariants = [];

        switch (tab)
        {
            case Enums.eType.Normal:
                enhIdList = normalEnhs;
                break;

            case Enums.eType.InventO:
                enhIdList = inventionEnhs;
                break;

            case Enums.eType.SpecialO:
                enhIdList = GetValidEnhancements(iPower, tab, specialSubType).ToArray();
                break;

            case Enums.eType.SetO:
                ConfigureSetSelection(initialEnhId);
                enhIdList = _model.EnhancementIds;
                break;

            default:
                enhIdList = [];
                break;
        }

        if (tab != Enums.eType.SetO)
        {
            _model.EnhancementIds = enhIdList;
        }

        if (tab != Enums.eType.SetO && enhIdList.Length > 0 && enhIdList[0] > -1)
        {
            _model.EnhancementNames = enhIdList.ToDictionary(id => id, id => DatabaseAPI.Database.Enhancements[id].Name);
            _model.EnhancementDescriptions = enhIdList.ToDictionary(id => id, id => DatabaseAPI.Database.Enhancements[id].ShortName);
        }

        if (tab != Enums.eType.SetO && initialEnhId > -1 && _model.Initial.TabId == _model.View.TabId)
        {
            _model.Initial.PickerId = Array.IndexOf(enhIdList, initialEnhId);
            _model.View.PickerId = _model.Initial.PickerId;
        }

        // A level can be chosen before clicking a final enhancement icon.
        // Use the first legal candidate for the compact footer's initial range.
        if (_model.View.PickerId < 0 && enhIdList.Length > 0)
            _model.View.PickerId = 0;

        var focusEnhancementId = _model.View.PickerId >= 0 && _model.View.PickerId < enhIdList.Length
            ? enhIdList[_model.View.PickerId]
            : enhIdList.FirstOrDefault(-1);

        _model.View.RelLevel = ValidateRelativeLevel(_model.View.RelLevel, _model.View.TabId, focusEnhancementId);
    }

    private void ConfigureSetSelection(int initialEnhId)
    {
        _model.EnhancementIds = [];
        _model.VisiblePieceIndexes = [];
        _model.View.PickerId = -1;

        if (_model.View.SetTypeId < 0 || _model.View.SetTypeId >= _model.SetTypes.Length)
        {
            _model.View.SetStage = SetPickerStage.SetFamilyGrid;
            _model.View.SetId = -1;
            _model.View.SetVariant = null;
            return;
        }

        _model.SetIds = GetSets(_model.SetTypes[_model.View.SetTypeId]);
        if (_model.View.SetId < 0 || !_model.SetIds.Contains(_model.View.SetId))
        {
            _model.View.SetId = -1;
            _model.View.SetVariant = null;
            _model.View.SetStage = SetPickerStage.SetFamilyGrid;
            return;
        }

        var setId = _model.View.SetId;
        var variants = GetOrderedSetVariants(setId);
        _model.SetVariants = variants;

        if (variants.Length == 1)
        {
            _model.View.SetVariant = variants[0];
            _model.View.SetStage = SetPickerStage.SetEnhancementGrid;
        }
        else
        {
            if (!_model.View.SetVariant.HasValue || !variants.Contains(_model.View.SetVariant.Value))
            {
                if (initialEnhId > -1 && DatabaseAPI.Database.Enhancements[initialEnhId].nIDSet == setId)
                {
                    _model.View.SetVariant = DatabaseAPI.GetSetVariantKind(initialEnhId);
                }
                else
                {
                    _model.View.SetVariant = null;
                }
            }

            // Keep variants beside the piece grid instead of opening another
            // navigation screen. The authored set and piece identities remain
            // resolved by the existing projection below.
            _model.View.SetVariant ??= variants[0];
            _model.View.SetStage = SetPickerStage.SetEnhancementGrid;
        }

        if (!_model.View.SetVariant.HasValue)
            return;

        var projection = DatabaseAPI.GetEnhancementSetProjection(setId);
        var visiblePieces = projection.VisiblePieces
            .Select(piece => new
            {
                piece.PieceIndex,
                piece.DisplayLabel,
                EnhancementId = DatabaseAPI.ResolveEnhancementVariantForSetPiece(setId, piece.PieceIndex, _model.View.SetVariant.Value)
            })
            .Where(piece => piece.EnhancementId >= 0)
            .ToArray();

        _model.EnhancementIds = visiblePieces.Select(piece => piece.EnhancementId).ToArray();
        _model.VisiblePieceIndexes = visiblePieces.Select(piece => piece.PieceIndex).ToArray();
        _model.EnhancementNames = visiblePieces.ToDictionary(piece => piece.EnhancementId, piece => piece.DisplayLabel);
        _model.EnhancementDescriptions = visiblePieces.ToDictionary(piece => piece.EnhancementId, piece => DatabaseAPI.Database.Enhancements[piece.EnhancementId].ShortName);

        if (initialEnhId > -1 &&
            DatabaseAPI.TryGetSetPieceIndexForEnhancement(initialEnhId, out var initialSetId, out var initialPieceIndex) &&
            initialSetId == setId)
        {
            _model.View.PickerId = Array.IndexOf(_model.VisiblePieceIndexes, initialPieceIndex);
        }
        if (_model.View.PickerId < 0 && _model.EnhancementIds.Length > 0)
            _model.View.PickerId = 0;
    }

    private void ApplyLastUsedStateForEmptySlot()
    {
        _model.Initial.TabId = _lastTab;
        _model.Initial.GradeId = _lastGrade;
        _model.Initial.RelLevel = _lastRelativeLevel;
        _model.Initial.IoLevel = _lastLevel > 0 ? _lastLevel : MidsContext.Config.I9.DefaultIOLevel + 1;
        _model.Initial.SetTypeId = -1;
        _model.Initial.SetId = -1;
        _model.Initial.SetVariant = null;
        _model.Initial.SetStage = SetPickerStage.SetFamilyGrid;

        var hasSingleSlottedSet = TryGetOnlySlottedSetSelection(out var slottedSelection, out var hasSlottedSet);
        if (hasSlottedSet)
            _model.Initial.TabId = Enums.eType.SetO;
        if (hasSingleSlottedSet)
        {
            var setTypeId = SetTypeToId(slottedSelection.SetType);
            if (setTypeId >= 0)
            {
                _model.Initial.SetTypeId = setTypeId;
                _model.Initial.SetId = slottedSelection.SetId;
                _model.Initial.SetVariant = slottedSelection.SetVariant;
                _model.Initial.SetStage = SetPickerStage.SetEnhancementGrid;
                _model.SetIds = GetSets(_model.SetTypes[setTypeId]);
                return;
            }
        }
    }

    private bool TryGetOnlySlottedSetSelection(out SlottedSetSelection selection, out bool hasSlottedSet)
    {
        selection = default;
        hasSlottedSet = false;
        foreach (var slottedEnhancementId in _slotted)
        {
            if (!TryBuildSlottedSetSelection(slottedEnhancementId, out var slottedSelection) ||
                !IsSlottedSetSelectionValid(slottedSelection))
            {
                continue;
            }

            if (hasSlottedSet && selection != slottedSelection)
            {
                selection = default;
                return false;
            }

            selection = slottedSelection;
            hasSlottedSet = true;
        }

        return hasSlottedSet;
    }

    private bool IsSlottedSetSelectionValid(SlottedSetSelection selection)
    {
        if (selection.SetId < 0 ||
            selection.SetId >= DatabaseAPI.Database.EnhancementSets.Count)
        {
            return false;
        }

        var setTypeId = SetTypeToId(selection.SetType);
        return setTypeId >= 0 && GetSets(_model.SetTypes[setTypeId]).Contains(selection.SetId);
    }

    private bool TryBuildSlottedSetSelection(int enhancementId, out SlottedSetSelection selection)
    {
        selection = default;

        if (!IsValidEnhancementId(enhancementId))
            return false;

        var enhancement = DatabaseAPI.Database.Enhancements[enhancementId];
        if (enhancement.TypeID != Enums.eType.SetO ||
            enhancement.nIDSet < 0 ||
            enhancement.nIDSet >= DatabaseAPI.Database.EnhancementSets.Count)
        {
            return false;
        }

        selection = new SlottedSetSelection(
            DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].SetType,
            enhancement.nIDSet,
            DatabaseAPI.GetSetVariantKind(enhancementId));
        return true;
    }

    private void ResetSetSelection()
    {
        _model.View.SetTypeId = -1;
        _model.View.SetId = -1;
        _model.View.SetVariant = null;
        _model.View.SetStage = SetPickerStage.SetFamilyGrid;
        _model.View.PickerId = -1;
        _model.SetIds = [];
        _model.SetVariants = [];
        _model.EnhancementIds = [];
        _model.VisiblePieceIndexes = [];
    }

    private void EnterSetType(int setTypeIndex)
    {
        _model.View.SetTypeId = setTypeIndex;
        _model.View.SetId = -1;
        _model.View.SetVariant = null;
        _model.View.SetStage = SetPickerStage.SetFamilyGrid;
        _model.View.PickerId = -1;
        _model.SetIds = setTypeIndex >= 0 && setTypeIndex < _model.SetTypes.Length
            ? GetSets(_model.SetTypes[setTypeIndex])
            : [];
        _model.SetVariants = [];
        _model.EnhancementIds = [];
        _model.VisiblePieceIndexes = [];
    }

    private bool StepBackSetSelection()
    {
        if (_model.View.TabId != Enums.eType.SetO)
            return false;

        switch (_model.View.SetStage)
        {
            case SetPickerStage.SetEnhancementGrid:
                _model.View.SetStage = SetPickerStage.SetFamilyGrid;
                _model.View.SetId = -1;
                _model.View.SetVariant = null;
                _model.View.PickerId = -1;
                _model.SetVariants = [];
                _model.EnhancementIds = [];
                _model.VisiblePieceIndexes = [];
                return true;

            case SetPickerStage.SetFamilyGrid when _model.View.SetTypeId > -1:
                ResetSetSelection();
                return true;

            default:
                return false;
        }
    }

    private void OpenSelectedSetFamily(int initialEnhId)
    {
        if (initialEnhId > -1 && DatabaseAPI.Database.Enhancements[initialEnhId].nIDSet == _model.View.SetId)
        {
            _model.View.SetVariant = DatabaseAPI.GetSetVariantKind(initialEnhId);
        }

        SetActiveEnhancements(_powerId, initialEnhId, _normalEnhs, _inventionEnhs);
    }

    private void PersistLastStateForCurrentView()
    {
        _lastTab = _model.View.TabId;
        _lastRelativeLevel = _model.View.RelLevel;
        _lastLevel = _model.View.IoLevel;
        switch (_model.View.TabId)
        {
            case Enums.eType.Normal:
                _lastGrade = _model.View.GradeId;
                break;
            case Enums.eType.SpecialO:
                _lastSpecial = _model.View.SpecialId;
                break;
            case Enums.eType.SetO:
                _lastSet = _model.View.SetTypeId;
                break;
        }
    }

    private bool IsEnhancementGrayed(int index)
    {
        var enhId = _model.EnhancementIds.ElementAtOrDefault(index);
        if (enhId < 0)
            return false;

        var enh = DatabaseAPI.Database.Enhancements[enhId];
        if (enh.Unique)
        {
            var ignoredUniqueMatches = DatabaseAPI.AreEnhancementsSameSetPiece(_initialEnhancementId, enhId) ? 1 : 0;
            var uniqueMatches = MidsContext.Character.CurrentBuild.Powers
                .Where(p => p is not null)
                .SelectMany(p => p!.Slots)
                .Count(s => DatabaseAPI.AreEnhancementsSameSetPiece(s.Enhancement.Enh, enhId));
            return uniqueMatches > ignoredUniqueMatches;
        }

        if (enh.TypeID == Enums.eType.SetO && DatabaseAPI.TryGetSetPieceIndexForEnhancement(enhId, out _, out _))
        {
            var ignoredMatches = DatabaseAPI.AreEnhancementsSameSetPiece(_initialEnhancementId, enhId) ? 1 : 0;
            var currentPowerMatches = _slotted?.Count(slottedEnhId => DatabaseAPI.AreEnhancementsSameSetPiece(slottedEnhId, enhId)) ?? 0;
            return currentPowerMatches > ignoredMatches;
        }

        return false;
    }

    private string GetDisabledReason(int index)
    {
        var enhId = _model.EnhancementIds.ElementAtOrDefault(index);
        if (enhId < 0)
            return string.Empty;

        var enh = DatabaseAPI.Database.Enhancements[enhId];
        if (enh.Unique)
        {
            var ignoredUniqueMatches = DatabaseAPI.AreEnhancementsSameSetPiece(_initialEnhancementId, enhId) ? 1 : 0;
            var build = MidsContext.Character?.CurrentBuild;
            if (build == null)
                return string.Empty;
            var uniqueMatches = build.Powers
                .Where(p => p is not null)
                .SelectMany(p => p!.Slots)
                .Count(s => DatabaseAPI.AreEnhancementsSameSetPiece(s.Enhancement.Enh, enhId));
            if (uniqueMatches > ignoredUniqueMatches)
                return "This unique enhancement is already slotted elsewhere.";
        }

        if (enh.TypeID == Enums.eType.SetO && DatabaseAPI.TryGetSetPieceIndexForEnhancement(enhId, out _, out _))
        {
            var ignoredMatches = DatabaseAPI.AreEnhancementsSameSetPiece(_initialEnhancementId, enhId) ? 1 : 0;
            var currentPowerMatches = _slotted?.Count(slottedEnhId => DatabaseAPI.AreEnhancementsSameSetPiece(slottedEnhId, enhId)) ?? 0;
            if (currentPowerMatches > ignoredMatches)
                return "Another slot in this power already uses the same set piece.";
        }

        return string.Empty;
    }

    private static ImageAttributes GetImageAttributes(bool gray)
    {
        if (!gray)
            return new ImageAttributes();

        var colorMatrix = new ColorMatrix(BuildRenderer.HeroMatrix);
        for (var row = 0; row <= 2; row++)
        {
            for (var column = 0; column <= 2; column++)
            {
                colorMatrix[row, column] /= 2f;
            }
        }

        var attributes = new ImageAttributes();
        attributes.SetColorMatrix(colorMatrix);
        return attributes;
    }

    private bool IsMainItemSelected(int index)
    {
        return _model.View.PickerId == index;
    }

    private bool IsRailItemSelected(int dataIndex)
    {
        return _model.View.TabId switch
        {
            Enums.eType.Normal => dataIndex >= 0 && dataIndex < _model.NoGrades.Length && _model.View.GradeId == (Enums.eEnhGrade)_model.NoGrades[dataIndex],
            Enums.eType.SpecialO => dataIndex >= 0 && dataIndex < _model.SpecialTypes.Length && _model.View.SpecialId == _model.SpecialTypes[dataIndex],
            Enums.eType.SetO when _model.View.SetStage == SetPickerStage.SetEnhancementGrid =>
                dataIndex >= 0 && dataIndex < _model.SetVariants.Length && _model.View.SetVariant == _model.SetVariants[dataIndex],
            Enums.eType.SetO => _model.View.SetTypeId == dataIndex,
            _ => false
        };
    }



    private string GetSecondaryLabelForEnhancement(int enhId)
    {
        if (!IsValidEnhancementId(enhId))
            return string.Empty;

        var enhancement = DatabaseAPI.Database.Enhancements[enhId];
        var displayName = GetDisplayNameForEnhancement(enhId);
        return enhancement.TypeID switch
        {
            Enums.eType.SetO when enhancement.nIDSet >= 0 => $"{DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].DisplayName} | {enhancement.ShortName}",
            Enums.eType.SpecialO => string.Equals(enhancement.ShortName, displayName, StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : enhancement.ShortName ?? string.Empty,
            Enums.eType.InventO => enhancement.ShortName ?? string.Empty,
            Enums.eType.Normal => DatabaseAPI.Database.EnhGradeStringLong[(int)_model.View.GradeId],
            _ => enhancement.ShortName ?? string.Empty
        };
    }

    private string GetTertiaryLabelForEnhancement(int enhId, int index)
    {
        if (!IsValidEnhancementId(enhId))
            return string.Empty;

        if (IsEnhancementGrayed(index))
            return GetDisabledReason(index);

        if (TryGetEnhancementDisplayLevelRange(enhId, out var ioMin, out var ioMax))
            return $"Levels {ioMin}-{ioMax}";

        return string.Empty;
    }

    private string GetResolvedEnhancementDescription(int enhId)
    {
        if (!IsValidEnhancementId(enhId))
            return string.Empty;

        var slot = new I9Slot
        {
            Enh = enhId,
            Grade = _model.View.GradeId,
            RelativeLevel = _model.View.RelLevel,
            IOLevel = CheckAndReturnIoLevel(enhId) - 1
        };
        return slot.GetResolvedEnhancementDescription();
    }

    private IReadOnlyList<(string Label, string Value)> BuildEnhancementValues(int enhId)
    {
        var slot = new I9Slot
        {
            Enh = enhId, Grade = _model.View.GradeId,
            RelativeLevel = _model.View.RelLevel, IOLevel = CheckAndReturnIoLevel(enhId) - 1
        };
        // The picker presents the slot evaluator's results, never its own copy of
        // grade/level/booster math. Only ordinary enhancement axes belong here.
        return DatabaseAPI.Database.Enhancements[enhId].Effect
            .Where(effect => effect.Mode == Enums.eEffMode.Enhancement && effect.Schedule != Enums.eSchedule.None)
            .Select(effect => (effect.Enhance.ID, effect.Enhance.SubID, effect.BuffMode)).Distinct()
            .Select(axis =>
            {
                var kind = (Enums.eEnhance)axis.ID;
                var label = kind == Enums.eEnhance.Mez ? ((Enums.eMez)axis.SubID).ToString()
                    : EnhancementDisplayNameFormatter.Format(kind);
                var value = slot.GetEnhancementEffect(kind, axis.SubID, axis.BuffMode == Enums.eBuffDebuff.DeBuffOnly ? -1 : 1);
                return (label, DisplayValueFormatter.FormatPercentFromScale(value) + "%");
            }).ToArray();
    }

    private static bool TryGetEnhancementDisplayLevelRange(int enhancementId, out int ioMin, out int ioMax)
    {
        ioMin = 10;
        ioMax = 50;

        if (!IsValidEnhancementId(enhancementId))
            return false;

        var enhancement = DatabaseAPI.Database.Enhancements.ElementAtOrDefault(enhancementId);
        if (enhancement is null)
            return false;

        if (enhancement.TypeID == Enums.eType.SetO &&
            enhancement.nIDSet > -1 &&
            DatabaseAPI.IsAttunedSetVariant(enhancementId))
        {
            var boostPower = enhancement.GetPower() as Power;
            ioMin = enhancement.LevelMin + 1;
            ioMax = (boostPower?.ImportedMaxBoostLevelZeroBased ?? enhancement.LevelMax) + 1;
        }
        else
        {
            ioMin = enhancement.LevelMin + 1;
            ioMax = enhancement.LevelMax + 1;
        }

        return true;
    }

    private static List<int> GetValidEnhancements(int powerIndex, Enums.eType type, int subType = 0)
    {
        return !IsValidPowerId(powerIndex)
            ? []
            : DatabaseAPI.Database.Power[powerIndex].GetValidEnhancements(type, subType);
    }

    private static int[] GetValidSetTypes(int powerIndex)
    {
        return !IsValidPowerId(powerIndex)
            ? []
            : DatabaseAPI.Database.Power[powerIndex].SetTypes.OrderBy(setType => setType).ToArray();
    }

    private static int[] GetOrderedSpecialTypes()
    {
        var desiredOrder = new[]
        {
            "None",
            "HO",
            "SynHO",
            "HyO",
            "TnO",
            "DSyncO",
            "Yin"
        };

        var orderLookup = desiredOrder
            .Select((shortName, index) => new { shortName, index })
            .ToDictionary(x => x.shortName, x => x.index, StringComparer.OrdinalIgnoreCase);

        return DatabaseAPI.Database.SpecialEnhancements
            .OrderBy(x => orderLookup.TryGetValue(x.ShortName, out var index) ? index : int.MaxValue)
            .ThenBy(x => x.Index)
            .Select(x => x.Index)
            .ToArray();
    }

    private static int[] GetSets(int setType)
    {
        return DatabaseAPI.Database.EnhancementSets
            .Select((set, index) => new { set, index })
            .Where(x => x.set.SetType == setType)
            .Select(x => x.index)
            .ToArray();
    }

    private static SetVariantKind[] GetOrderedSetVariants(int setId)
    {
        return DatabaseAPI.GetAvailableSetVariants(setId)
            .OrderBy(DatabaseAPI.GetSetVariantSortKey)
            .ToArray();
    }

    private static string GetSetVariantDisplayName(SetVariantKind variantKind)
    {
        return variantKind switch
        {
            SetVariantKind.Attuned => "Attuned",
            SetVariantKind.Superior => "Superior",
            SetVariantKind.SuperiorAttuned => "Superior Attuned",
            _ => "Crafted"
        };
    }

    private int SetTypeToId(int setType)
    {
        for (var i = 0; i < _model.SetTypes.Length; i++)
        {
            if (setType == _model.SetTypes[i])
                return i;
        }

        return -1;
    }

    private static bool IsValidPowerId(int powerId)
    {
        return DatabaseAPI.Database?.Power is not null &&
               powerId >= 0 &&
               powerId < DatabaseAPI.Database.Power.Length &&
               DatabaseAPI.Database.Power[powerId] is not null;
    }

    private static bool IsValidEnhancementId(int enhancementId)
    {
        return DatabaseAPI.Database?.Enhancements is not null &&
               enhancementId >= 0 &&
               enhancementId < DatabaseAPI.Database.Enhancements.Length;
    }

    private int GetEnhImageIndex(int enhId)
    {
        return IsValidEnhancementId(enhId) ? DatabaseAPI.Database.Enhancements[enhId].ImageIdx : -1;
    }

    private string GetDisplayNameForEnhancement(int enhId)
    {
        if (!IsValidEnhancementId(enhId))
            return string.Empty;

        var enhancement = DatabaseAPI.Database.Enhancements[enhId];
        if (_model.EnhancementNames.TryGetValue(enhId, out var canonicalName) &&
            !string.IsNullOrWhiteSpace(canonicalName))
        {
            return enhancement.TypeID == Enums.eType.InventO && canonicalName.StartsWith("Invention:", StringComparison.Ordinal)
                ? canonicalName["Invention:".Length..].Trim() : canonicalName;
        }

        if (enhancement.TypeID == Enums.eType.SpecialO)
        {
            var specialEnh = DatabaseAPI.GetSpecialEnhByIndex(enhancement.SubTypeID);
            if (!string.IsNullOrWhiteSpace(specialEnh.Name))
                return specialEnh.Name;

            var resolved = enhancement.GetSpecialName();
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved;
        }

        return enhancement.Name;
    }



    private string FormatVisiblePieceCount(int setId)
    {
        var visiblePieceCount = GetVisiblePieceCount(setId);
        return $"{visiblePieceCount} visible pieces";
    }

    private int GetVisiblePieceCount(int setId)
    {
        if (setId < 0 || setId >= DatabaseAPI.Database.EnhancementSets.Count)
            return 0;

        return DatabaseAPI.GetEnhancementSetProjection(setId).VisiblePieces.Count;
    }

    private int GetSlottedPieceCountForSet(int setId)
    {
        if (setId < 0 || _slotted.Length == 0)
            return 0;

        return DatabaseAPI.CountDistinctVisibleSetPieces(setId, _slotted);
    }

    private int MeasureInspectorSnapshot(Graphics g, EnhSelectorInspectorSnapshot snapshot, int width,
        Font titleFont, Font subtitleFont, Font sectionFont, Font lineFont, Font tagFont)
        => LayoutInspectorSnapshot(g, snapshot, new Rectangle(0, 0, width, 0), 0,
            titleFont, subtitleFont, sectionFont, lineFont, tagFont, false);

    private void RenderInspectorSnapshot(Graphics g, EnhSelectorInspectorSnapshot snapshot, Rectangle viewport,
        int scrollOffset, Font titleFont, Font subtitleFont, Font sectionFont, Font lineFont, Font tagFont)
        => LayoutInspectorSnapshot(g, snapshot, viewport, scrollOffset,
            titleFont, subtitleFont, sectionFont, lineFont, tagFont, true);

    private int LayoutInspectorSnapshot(Graphics g, EnhSelectorInspectorSnapshot snapshot, Rectangle viewport,
        int scrollOffset, Font titleFont, Font subtitleFont, Font sectionFont, Font lineFont, Font tagFont, bool draw)
    {
        var left = viewport.Left;
        var width = viewport.Width;
        var y = viewport.Top - scrollOffset;
        var start = y;
        void Text(string text, Font font, Color color, int gap = 4)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var height = MeasureTextBlock(g, text, font, width);
            if (draw) EnhSelectorFrameRenderer.DrawText(g, text, font, color, new Rectangle(left, y, width, height),
                ContentAlignment.TopLeft, StringTrimming.EllipsisWord);
            y += height + gap;
        }
        Text(snapshot.Title, titleFont, snapshot.TitleColor ?? Palette.HeaderText);
        Text(snapshot.Subtitle, subtitleFont, Palette.SectionText);
        Text(snapshot.AccentLine, subtitleFont, Palette.Text);
        if (snapshot.Tags.Count > 0)
        {
            var color = snapshot.Tags[0].Style switch
            {
                EnhSelectorChipStyle.RarityRare => PopUp.Colors.Rare,
                EnhSelectorChipStyle.RarityUltraRare => PopUp.Colors.UltraRare,
                EnhSelectorChipStyle.RarityUncommon => PopUp.Colors.Uncommon,
                _ => Palette.MutedText
            };
            Text(string.Join(" • ", snapshot.Tags.Select(tag => tag.Text)), tagFont, color);
        }
        y += 10;
        using var divider = new Pen(Palette.Divider);
        foreach (var section in snapshot.Sections)
        {
            if (section.PopupSection is { } popup)
            {
                y += LayoutPopupBonusSection(g, popup, new Rectangle(left, y, width, 0), sectionFont, lineFont, draw, section.Context);
                y += 12;
                continue;
            }
            if (section.VariantSetId >= 0 || section.Values.Count > 0)
            {
                var rowHeight = section.VariantSetId >= 0 ? 48 : lineFont.Height + 16;
                var variants = section.VariantSetId >= 0 ? GetOrderedSetVariants(section.VariantSetId) : [];
                var rowCount = section.VariantSetId >= 0 ? variants.Length : section.Values.Count;
                var headerHeight = sectionFont.Height + 12;
                var card = new Rectangle(left, y, width, headerHeight + rowCount * rowHeight + 4);
                if (draw)
                {
                    EnhSelectorFrameRenderer.DrawPanel(g, card, Palette.PanelBottom, Palette.PanelBottom, Palette.PanelBorder, Color.Transparent, 6);
                    var header = new Rectangle(left + 1, y + 1, width - 2, headerHeight);
                    using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(header, Palette.ButtonTop, Palette.ButtonBottom, 90f))
                        g.FillRectangle(fill, header);
                    EnhSelectorFrameRenderer.DrawText(g, section.Heading, sectionFont, Palette.Text,
                        Rectangle.Inflate(header, -8, 0), ContentAlignment.MiddleLeft, StringTrimming.EllipsisWord);
                    for (var i = 0; i < rowCount; i++)
                    {
                        var row = new Rectangle(left + 8, y + headerHeight + i * rowHeight, width - 16, rowHeight);
                        if (section.VariantSetId >= 0)
                        {
                            var icon = new Rectangle(row.Left, row.Top + 5, 38, 38);
                            AssetManager.DrawEnhancementSetVariant(g, icon, section.VariantSetId, variants[i]);
                            EnhSelectorFrameRenderer.DrawText(g, GetSetVariantDisplayName(variants[i]), lineFont, Palette.Text,
                                Rectangle.FromLTRB(icon.Right + 10, row.Top, row.Right, row.Bottom), ContentAlignment.MiddleLeft, StringTrimming.EllipsisWord);
                        }
                        else
                        {
                            var value = section.Values[i];
                            EnhSelectorFrameRenderer.DrawText(g, value.Label, lineFont, Palette.Text,
                                new Rectangle(row.Left, row.Top, row.Width * 2 / 3, row.Height), ContentAlignment.MiddleLeft, StringTrimming.EllipsisWord);
                            EnhSelectorFrameRenderer.DrawText(g, value.Value, sectionFont, PopUp.Colors.Effect,
                                new Rectangle(row.Left + row.Width * 2 / 3, row.Top, row.Width / 3, row.Height), ContentAlignment.MiddleRight, StringTrimming.EllipsisWord);
                        }
                        if (i + 1 < rowCount) g.DrawLine(divider, row.Left, row.Bottom, row.Right, row.Bottom);
                    }
                }
                y += card.Height + 12;
                continue;
            }
            if (!string.IsNullOrEmpty(section.Heading))
            {
                Text(section.Heading, sectionFont, Palette.SectionText);
                if (draw) g.DrawLine(divider, left, y, left + width, y);
                y += 7;
            }
            for (var i = 0; i < section.Lines.Count; i++)
                Text(section.Lines[i], lineFont, section.IsWarning ? Palette.WarningText
                    : section.SuccessLineIndexes.Contains(i) ? PopUp.Colors.Effect
                    : section.Heading == "Set Pieces" ? Palette.SectionText : Palette.Text,
                    _model.View.TabId == Enums.eType.None ? 17 : 3);
            y += 7;
            if (_model.View.TabId != Enums.eType.None && string.IsNullOrEmpty(section.Heading) && draw)
                g.DrawLine(divider, left, y - 5, left + width, y - 5);
        }
        Text(snapshot.Note, lineFont, Palette.Text);
        return y - start;
    }

    private int LayoutPopupBonusSection(Graphics g, PopUp.Section section, Rectangle bounds, Font headingFont, Font font, bool draw, string context = "")
    {
        var inset = 8;
        var width = Math.Max(20, bounds.Width - inset * 2);
        var headerHeight = headingFont.Height + 12;
        var y = bounds.Top + headerHeight + 5;
        var contextHeight = string.IsNullOrEmpty(context) ? 0 : MeasureTextBlock(g, context, font, width) + 7;
        y += contextHeight;
        var rows = new List<(PopUp.StringValue Line, int Top, int Height, int TextHeight, int Width, string Note)>();
        foreach (var line in section.Content ?? [])
        {
            var textWidth = Math.Max(20, width - (line.BonusSources.HasValue ? 57 : 0));
            var textHeight = MeasureTextBlock(g, line.Text, font, textWidth);
            var note = line.BonusSources > line.BonusLimit
                ? $"{line.BonusSources} sources • {line.BonusLimit} allowed • {line.BonusSources - line.BonusLimit} over limit" : "";
            var height = Math.Max(textHeight, font.Height + 2) + 7;
            if (note.Length > 0) height += MeasureTextBlock(g, note, font, width) + 3;
            rows.Add((line, y, height, textHeight, textWidth, note));
            y += height;
        }
        var total = y - bounds.Top + 3;
        if (!draw) return total;
        EnhSelectorFrameRenderer.DrawPanel(g, new Rectangle(bounds.Left, bounds.Top, bounds.Width, total),
            Palette.PanelBottom, Palette.PanelBottom, Palette.PanelBorder, Color.Transparent, 6);
        var header = new Rectangle(bounds.Left + 1, bounds.Top + 1, bounds.Width - 2, headerHeight);
        using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(header, Palette.ButtonTop, Palette.ButtonBottom, 90f))
            g.FillRectangle(fill, header);
        var captionWidth = string.IsNullOrEmpty(section.Caption) ? 0 : Math.Min(width / 2, TextRenderer.MeasureText(section.Caption, font).Width);
        EnhSelectorFrameRenderer.DrawText(g, section.Heading ?? "", headingFont, Palette.HeaderText,
            new Rectangle(bounds.Left + inset, bounds.Top + 5, width - captionWidth, headingFont.Height + 3),
            ContentAlignment.MiddleLeft, StringTrimming.EllipsisCharacter);
        if (captionWidth > 0) EnhSelectorFrameRenderer.DrawText(g, section.Caption!, font, Palette.Text,
            new Rectangle(bounds.Right - inset - captionWidth, bounds.Top + 5, captionWidth, font.Height + 3),
            ContentAlignment.MiddleRight, StringTrimming.EllipsisCharacter);
        using var rule = new Pen(Color.FromArgb(100, Palette.Divider));
        if (contextHeight > 0)
            EnhSelectorFrameRenderer.DrawText(g, context, font, Palette.Text,
                new Rectangle(bounds.Left + inset, bounds.Top + headerHeight + 5, width, contextHeight),
                ContentAlignment.TopLeft, StringTrimming.EllipsisWord);
        foreach (var row in rows)
        {
            EnhSelectorFrameRenderer.DrawText(g, row.Line.Text, font, row.Line.Color,
                new Rectangle(bounds.Left + inset, row.Top, row.Width, row.TextHeight),
                ContentAlignment.TopLeft, StringTrimming.EllipsisWord);
            if (row.Line.BonusSources is { } count)
            {
                var color = count > row.Line.BonusLimit ? Palette.ValueHighlightText : row.Line.Color;
                var badge = new Rectangle(bounds.Right - inset - 49, row.Top, 49, font.Height + 3);
                using var path = EnhSelectorFrameRenderer.CreateRoundedRectanglePath(badge, 6);
                using var pen = new Pen(color);
                g.DrawPath(pen, path);
                EnhSelectorFrameRenderer.DrawCenteredText(g, $"{Math.Min(count, row.Line.BonusLimit)} / {row.Line.BonusLimit}", font, color, badge);
                if (row.Note.Length > 0)
                    EnhSelectorFrameRenderer.DrawText(g, row.Note, font, color,
                        new Rectangle(bounds.Left + inset, row.Top + row.TextHeight + 3, width, row.Height - row.TextHeight - 3),
                        ContentAlignment.TopLeft, StringTrimming.EllipsisWord);
            }
            g.DrawLine(rule, bounds.Left + inset, row.Top + row.Height - 2, bounds.Right - inset, row.Top + row.Height - 2);
        }
        return total;
    }

    private int MeasureTextBlock(Graphics g, string text, Font font, int width)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;

        var measured = g.MeasureString(text, font, width);
        return Math.Max(font.Height, (int)Math.Ceiling(measured.Height));
    }



    private static int ClampScrollOffset(int offset, int contentHeight, int viewportHeight)
    {
        return Math.Clamp(offset, 0, Math.Max(0, contentHeight - viewportHeight));
    }

    private EnhSelectorLayoutOptions CreateResolvedLayoutOptions()
    {
        var resolved = _layoutOptions.Clone();
        var band = GetScaleBand();
        var compact = band <= .5f;
        var middle = band <= .75f;
        resolved.IconSize = 48;
        resolved.Margin = compact ? 6 : 8;
        resolved.Gap = 5;
        resolved.TitleHeight = 30;
        resolved.CloseButtonSize = 22;
        resolved.TabHeight = compact ? 52 : 56;
        resolved.TabInnerPadding = 0;
        resolved.ContentHeight = compact ? 300 : middle ? 304 : 308;
        resolved.FooterHeight = _layoutOptions.FooterHeight;
        resolved.FooterHintHeight = 16;
        resolved.BaseMainWidth = compact ? 254 : middle ? 280 : 316;
        resolved.RailWidth = compact ? 86 : middle ? 94 : 100;
        resolved.InspectorHeight = _detailsExpanded ? 154 : 56;
        resolved.InnerPadding = compact ? 6 : 8;
        resolved.MainHeaderHeight = 23;
        resolved.MainSubHeaderHeight = 18;
        resolved.InspectorHeaderHeight = 16;
        resolved.BackButtonWidth = 58;
        resolved.BackButtonHeight = 21;
        resolved.ButtonWidth = 21;
        resolved.ButtonHeight = 23;
        resolved.ScrollbarWidth = 8;
        return resolved;
    }

    private void RefreshScaledSize()
    {
        var preferredSize = EnhSelectorLayout.CalculatePreferredSize(CreateResolvedLayoutOptions());
        var shouldAutoResize = Size.IsEmpty || Size == _autoPreferredSize;
        _autoPreferredSize = preferredSize;
        MinimumSize = preferredSize;

        if (shouldAutoResize)
        {
            Size = preferredSize;
        }
        else
        {
            Invalidate();
        }
    }

    private static int ScaleMetric(int value, float scale, int minimum)
    {
        return Math.Max(minimum, (int)Math.Round(value * scale));
    }

    private Font CreateScaledFont(string family, float baseSize, FontStyle style, float minimumSize)
    {
        var scale = GetPaintScale();
        return new Font(family, Math.Max(minimumSize, baseSize * scale), style);
    }

    private int ScalePaintMetric(int baseValue, int minimum)
    {
        var scale = GetPaintScale();
        return Math.Max(minimum, (int)Math.Round(baseValue * scale));
    }

    private static int MeasureSingleLineTextWidth(Graphics graphics, string text, Font font)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;

        using var format = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.None,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.LineLimit
        };

        return (int)Math.Ceiling(graphics.MeasureString(text, font, int.MaxValue, format).Width);
    }

    private float GetPaintScale()
    {
        var rawScale = Math.Clamp(_uiScale, 0.5f, 1f);
        var t = (rawScale - 0.5f) / 0.5f;
        return MinReadablePaintScale + (1f - MinReadablePaintScale) * Math.Clamp(t, 0f, 1f);
    }

    private Rectangle GetContentIconBounds(Rectangle bounds, bool rail)
    {
        var size = rail ? 22 : Math.Min(48, Math.Max(24, Math.Min(bounds.Width - 6, bounds.Height - 6)));
        return rail
            ? new Rectangle(bounds.Left + 2, bounds.Top + (bounds.Height - size) / 2, size, size)
            : new Rectangle(bounds.Left + (bounds.Width - size) / 2, bounds.Top + (bounds.Height - size) / 2, size, size);
    }

    private float GetScaleBand()
    {
        if (_uiScale >= 0.875f)
            return 1f;

        if (_uiScale >= 0.625f)
            return 0.75f;

        return 0.5f;
    }

    private int GetRailCategoryIconSize() => GetScaleBand() switch
    {
        <= 0.5f => 38,
        <= 0.75f => 40,
        _ => 44
    };

    private sealed class EnhSelectorModel
    {
        public EnhSelectorState View { get; set; } = new();
        public EnhSelectorState Initial { get; set; } = new();
        public int[] EnhancementIds { get; set; } = [];
        public int[] SetIds { get; set; } = [];
        public int[] VisiblePieceIndexes { get; set; } = [];
        public int[] NoGrades { get; set; } = [];
        public int[] SpecialTypes { get; set; } = [];
        public int[] SetTypes { get; set; } = [];
        public SetVariantKind[] SetVariants { get; set; } = [];
        public Dictionary<int, string> EnhancementNames { get; set; } = new();
        public Dictionary<int, string> EnhancementDescriptions { get; set; } = new();

        public bool HasCatalyst(int enhId) =>
            IsValidEnhancementId(enhId) &&
            DatabaseAPI.EnhHasCatalyst(DatabaseAPI.Database.Enhancements[enhId].UID);

        public bool IsNaturallyAttuned(int enhId) =>
            IsValidEnhancementId(enhId) &&
            DatabaseAPI.EnhIsNaturallyAttuned(enhId);
    }

    public sealed class EnhSelectorState
    {
        public Enums.eType TabId { get; set; } = Enums.eType.Normal;
        public Enums.eEnhGrade GradeId { get; set; } = Enums.eEnhGrade.SingleO;
        public Enums.eEnhRelative RelLevel { get; set; } = Enums.eEnhRelative.Even;
        public int PickerId { get; set; } = -1;
        public int IoLevel { get; set; } = MidsContext.Config.I9.DefaultIOLevel + 1;
        public int SpecialLevel { get; set; } = -1;
        public int SetTypeId { get; set; } = -1;
        public int SetId { get; set; } = -1;
        public int SpecialId { get; set; } = -1;
        public SetVariantKind? SetVariant { get; set; }
        public SetPickerStage SetStage { get; set; } = SetPickerStage.SetFamilyGrid;

        public EnhSelectorState()
        {
        }

        public EnhSelectorState(EnhSelectorState source)
        {
            ArgumentNullException.ThrowIfNull(source);
            TabId = source.TabId;
            GradeId = source.GradeId;
            RelLevel = source.RelLevel;
            PickerId = source.PickerId;
            IoLevel = source.IoLevel;
            SpecialLevel = source.SpecialLevel;
            SetTypeId = source.SetTypeId;
            SetId = source.SetId;
            SpecialId = source.SpecialId;
            SetVariant = source.SetVariant;
            SetStage = source.SetStage;
        }
    }

    private readonly record struct SlottedSetSelection(
        int SetType,
        int SetId,
        SetVariantKind? SetVariant);

    private enum MainItemKind
    {
        Enhancement,
        SetFamily,
        Placeholder
    }

    private readonly record struct MainItemLayout(
        MainItemKind Kind,
        int Index,
        int DataId,
        string Title,
        string Subtitle,
        string Detail)
    {
        public Rectangle Bounds { get; init; }
    }

    private readonly record struct RailItemLayout(
        int DataIndex,
        int IconKey,
        string Label)
    {
        public Rectangle Bounds { get; init; }
    }

    private readonly record struct ScrollBarVisualState(
        Rectangle Bounds,
        Rectangle Track,
        Rectangle Thumb,
        int ViewportHeight,
        int ContentHeight,
        int Offset)
    {
        public static ScrollBarVisualState Empty { get; } = new(Rectangle.Empty, Rectangle.Empty, Rectangle.Empty, 0, 0, 0);
        public bool Scrollable => ContentHeight > ViewportHeight && Bounds.Width > 0 && Bounds.Height > 0;

        public static ScrollBarVisualState Create(Rectangle bounds, int viewportHeight, int contentHeight, int offset)
        {
            if (bounds.IsEmpty || contentHeight <= viewportHeight || viewportHeight <= 0)
            {
                return new ScrollBarVisualState(bounds, Rectangle.Empty, Rectangle.Empty, viewportHeight, contentHeight, offset);
            }

            var inset = Math.Max(1, bounds.Width / 4);
            var track = Rectangle.FromLTRB(bounds.Left + inset, bounds.Top + 4, bounds.Right - inset, bounds.Bottom - 4);
            var scrollMax = Math.Max(0, contentHeight - viewportHeight);
            var thumbHeight = Math.Max(24, (int)Math.Round((double)viewportHeight / contentHeight * track.Height));
            thumbHeight = Math.Min(thumbHeight, track.Height);
            var available = Math.Max(0, track.Height - thumbHeight);
            var thumbY = track.Top;
            if (available > 0 && scrollMax > 0)
            {
                var ratio = (double)offset / scrollMax;
                thumbY = track.Top + (int)Math.Round(available * ratio);
            }

            var thumb = new Rectangle(track.Left, thumbY, Math.Max(2, track.Width), thumbHeight);
            return new ScrollBarVisualState(bounds, track, thumb, viewportHeight, contentHeight, offset);
        }
    }
}
