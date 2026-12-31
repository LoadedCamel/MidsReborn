using FastDeepCloner;
using FontAwesome.Sharp;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.UI.Controls.Test;
using Mids_Reborn.UI.Controls.Test.EnhSelector;
using Mids_Reborn.UI.Renderer;
using Mids_Reborn.UI.Theming;
using MidsReborn.Data;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Mids_Reborn.UI.Controls
{
    public partial class MidsDataView : UserControl
    {
        #region Constants

        private readonly record struct TabDescriptor(string Title, string CompactTitle, int PageIndex);
        private readonly TabDescriptor[] _allTabs =
        [
            new("INFO", "INFO", 0),
            new("EFFECTS", "FX", 1),
            new("TOTALS", "TOT", 2),
            new("ENHANCE", "ENH", 3)
        ];
        private const int TabPaddingX = 16;
        private const int CompactTabPaddingX = 8;
        private const int TabHeight = 24;
        private const int CompactTabHeight = 22;
        private const int TabSpacing = 4;
        private const int CornerRadius = 4;
        private const int FrameBorderWidth = 2;
        private const int HeaderChromeHeight = 34;
        private const int CompactHeaderChromeHeight = 28;
        private const int ContentInset = 8;
        private const int CompactContentInset = 5;
        private const int InfoDescriptionDividerHeight = 3;
        private const int MinimumInfoDescriptionDividerHeight = 2;
        private const int InfoShortDescriptionMaxLines = 2;
        private const int InfoLongDescriptionMinLines = 1;
        private const int HeaderOuterInset = 6;
        private const int CompactHeaderOuterInset = 3;
        private const int HeaderActionGap = 3;
        private const int TotalsSectionGap = 10;
        private const int MinimumInfoStatVisualRows = 3;
        private const int CompactInfoStatVisualRows = 2;
        private const int InfoStatHeaderHeight = 0;
        private const int MinimumInfoStatHeaderHeight = 0;
        private const int MinimumDamageDisplayHeight = 60;
        private const int CompactMinimumDamageDisplayHeight = 40;
        private const int MinimumEnhancementSlotPanelHeight = 40;
        private const int CompactMinimumEnhancementSlotPanelHeight = 30;
        private const int MinimumEnhancementListHeight = 60;
        private const int CompactMinimumEnhancementListHeight = 36;
        private const int CompactVerticalLayoutHeight = 300;
        private const int PowerScalerRowHeight = 30;
        private const int PowerScalerVerticalPadding = 2;
        private const int EM_SETMARGINS = 0xD3;
        private const int EM_SETRECT = 0xB3;
        private const int EC_LEFTMARGIN = 0x1;
        private const int EC_RIGHTMARGIN = 0x2;

        #endregion

        #region Win32

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern nint SendMessage(nint hWnd, int msg, nint wParam, nint lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern nint SendMessage(nint hWnd, int msg, nint wParam, ref NativeRect lParam);

        #endregion

        #region Fields

        private int _hoveredTabIndex = -1;
        private int _selectedTabIndex;
        private float _uiScale = 1f;
        private readonly Dictionary<Control, float> _baseFontSizes = new();
        private readonly Dictionary<Control, int> _baseHeights = new();

        private Form? _floatingHostForm;
        private bool _isDocked = true;

        // Docking/parent data for reliable redocking
        private Control? _originalParent;
        private DockStyle _originalDock;
        private int _originalIndex;
        private Rectangle _originalBounds;
        private TableLayoutPanelCellPosition _originalTableCellPosition = new(-1, -1);
        private int _originalTableColumnSpan = 1;
        private int _originalTableRowSpan = 1;

        private readonly Color[] _tabSelectedColors =
        [
            Color.FromArgb(55, 115, 220), // INFO (Blue)
            Color.FromArgb(70, 175, 115), // EFFECTS (Green)
            Color.FromArgb(220, 180, 60), // TOTALS (Gold)
            Color.FromArgb(180, 80, 200)  // ENHANCE (Purple)
        ];


        private bool bFloating;
        private ExtendedBitmap? bxFlip;
        private int _enhancementBufferGeneration;
        private EnhancementSlotPanelDiagnostics _enhancementSlotPanelDiagnostics;
        private bool _updatingPowerScaler;
        private readonly Label _powerScaleLabel = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly MidsSettingsNumberBox _powerScaleNumber = new() { TextAlignment = HorizontalAlignment.Center, ShowSpinner = false, UseDataViewPalette = true, CommitOnValidation = true };
        private readonly MidsSettingsButton _powerScaleMinus = new() { Text = "−", Padding = Padding.Empty, MinimumSize = Size.Empty, AccessibleName = "Decrease scenario value" };
        private readonly MidsSettingsButton _powerScalePlus = new() { Text = "+", Padding = Padding.Empty, MinimumSize = Size.Empty, AccessibleName = "Increase scenario value" };
        private readonly List<MidsTrackBar> _powerScaleTracks = [];
        private readonly Dictionary<MidsTrackBar, (string? InputKey, int DefaultValue)> _powerScaleBindings = [];
        private readonly Dictionary<MidsTrackBar, Label> _powerScaleLabels = [];
        private readonly Dictionary<MidsTrackBar, MidsSettingsNumberBox> _powerScaleNumbers = [];
        private readonly Dictionary<MidsTrackBar, MidsSettingsButton> _powerScaleMinusButtons = [];
        private readonly Dictionary<MidsTrackBar, MidsSettingsButton> _powerScalePlusButtons = [];
        private ToolTip? _powerScaleToolTip;
        private int HistoryIDX;
        private bool _isLocked;
        private IPower? pBase;
        private IPower? pEnh;
        private IPower? _effectsComparisonBase;
        private IPower? rootPowerBase;
        private IPower? rootPowerEnh;
        private PowerCalculationSnapshot? _powerCalculationSnapshot;
        private CalculationContributionSnapshot? _displayContributions;
        private bool _displayPowersResolvedForPresentation;
        private PlannerCombatContext? _displayCombatContext;
        private DataViewLayoutMode _layoutMode = DataViewLayoutMode.Standard;
        private float? _responsiveDpiScaleOverride;
        private Panel? _totalsStackHost;
        private MidsTotalsSectionPanel? _defenseSection;
        private MidsTotalsSectionPanel? _resistanceSection;
        private MidsTotalsSectionPanel? _miscTotalsSection;
        private MidsTotalsBarList? _defenseBarListLeft;
        private MidsTotalsBarList? _defenseBarListRight;
        private MidsTotalsBarList? _resistanceBarListLeft;
        private MidsTotalsBarList? _resistanceBarListRight;
        private MidsTotalsValueGrid? _coreMiscGrid;
        private MidsTotalsDualColumnHost? _defenseListsHost;
        private MidsTotalsDualColumnHost? _resistanceListsHost;
        private MidsTotalsContextStrip? _totalsContextStrip;
        private MidsVScrollPanel? _infoScrollPanel;
        private Panel? _infoStackHost;
        private readonly Button _infoDescriptionDisclosure = new()
        {
            Name = "infoDescriptionDisclosure",
            Text = "More description",
            TextAlign = ContentAlignment.MiddleLeft,
            FlatStyle = FlatStyle.Flat,
            TabStop = true,
            AccessibleRole = AccessibleRole.PushButton,
            Visible = false
        };
        private bool _infoDescriptionExpanded;
        private bool _infoDescriptionRelayoutPending;
        private MidsVScrollPanel? _enhanceScrollPanel;
        private Panel? _enhanceStackHost;
        private MidsEnhancementValuesPanel _enhancementValuesPanel = null!;
        private SelectedEnhancementDetailsPanel _selectedEnhancementDetails = null!;
        private Button _slotSwapButton = null!;
        private int _selectedEnhancementSlotIndex = -1;
        private bool _selectedEnhancementIsAlternate;
        private int _selectedEnhancementPowerIndex = -1;
        private PowerEffectScopeBar _effectsScopeBar = null!;
        private Label _effectsCountLabel = null!;
        private MidsPowerIdentityHeader _powerIdentityHeader = null!;
        private IReadOnlyList<PowerEffectGroupPresentation> _effectPresentations =
            Array.Empty<PowerEffectGroupPresentation>();

        public PetInfo PetInfo;

#if DEBUG
        private int _debugApplyUiScaleCount;
#endif

        #endregion

        #region Events

        /// <summary>Fires when the selected tab changes.</summary>
        public event EventHandler<int>? TabChanged;

        public delegate void FloatChangeEventHandler();
        public delegate void SlotFlipEventHandler(int powerIndex);
        public delegate void SlotUpdateEventHandler(IPower? power, int val);
        public delegate void LockStateChangedEventHandler(object? sender, bool locked);
        public delegate void EntityDetailsEventHandler(string entityUid, HashSet<string> powers, int basePowerHistoryIdx, PetInfo petInfo);

        public event FloatChangeEventHandler? FloatChange;
        public event SlotFlipEventHandler? SlotFlip;
        public event SlotUpdateEventHandler? SlotUpdate;
        public event LockStateChangedEventHandler? LockStateChanged;
        public event EntityDetailsEventHandler EntityDetails;
        internal event EventHandler<DataViewProcInclusionChangedEventArgs>? ProcInclusionChanged;
        internal event EventHandler<DataViewEnhancementEditRequestedEventArgs>? EnhancementEditRequested;

        #endregion

        #region Properties

        public const float MinimumResponsiveUiScale = 0.82f;

        public bool IsLocked
        {
            get => _isLocked;
            set => SetLock(value, true);
        }

        public bool IsDocked => _isDocked;

        internal DataViewLayoutMode LayoutMode => _layoutMode;
        internal IReadOnlyList<string> VisibleTabTitles => VisibleTabs.Select(tab => tab.Title).ToArray();
        internal bool EffectsUseBalancedColumns => effectsGrid.BalancedColumns;
        internal IReadOnlyList<string> InfoOutcomeTitles => infoOutcomeDisplay.Presentation.Primary
            .Concat(infoOutcomeDisplay.ScaledInfoOutcomes)
            .Concat(infoOutcomeDisplay.FixedInfoOutcomes)
            .Select(outcome => outcome.Title)
            .ToArray();
        internal IReadOnlyList<PowerOutcomePresentation> InfoScaledOutcomes => infoOutcomeDisplay.ScaledInfoOutcomes;
        internal bool InfoViewAllEffectsVisible => infoOutcomeDisplay.ViewAllEffectsActionVisible;
        internal IReadOnlyList<string> InfoCoreMetricLabels => powerStatsGrid.Rows
            .Select(row => row.Label)
            .ToArray();
        internal int InfoCoreMetricColumnCount => powerStatsGrid.ResponsiveColumnCount;
        internal bool InfoCoreMetricsAreStacked => powerStatsGrid.ResponsiveCellsAreStacked;
        internal float InfoCoreMetricFontSize => powerStatsGrid.ResponsiveFontSize;
        internal bool InfoCoreMetricTextFits => powerStatsGrid.ResponsiveTextFits;
        internal Size InfoCoreMetricClientSize => powerStatsGrid.ClientSize;
        internal int InfoCoreMetricHeaderHeight => powerStatsGrid.HeaderHeight;
        internal bool InfoPowerScaleEditorVisible => sliderHost.Visible;
        internal bool InfoProcControlVisible => infoOutcomeDisplay.ProcToggleVisible;
        internal int InfoOutcomeOverflowCount => infoOutcomeDisplay.Presentation.OverflowCount;
        internal PowerOutcomeCompositionPlan? InfoComposition => infoOutcomeDisplay.CurrentCompositionForDiagnostics;
        internal IReadOnlyList<string> InfoDominantStageLabels => infoOutcomeDisplay.Presentation.Dominant is { } dominant
            ? PowerOutcomeDisplay.StageLabelsForDiagnostics(dominant)
            : Array.Empty<string>();
        internal string InfoDominantTooltip => infoOutcomeDisplay.Presentation.Dominant?.TooltipText ?? string.Empty;
        internal bool InfoDominantUsesSeparateTypeRow =>
            infoOutcomeDisplay.DominantUsesSeparateTypeRow(infoOutcomeDisplay.ClientSize.Width);
        internal IReadOnlyList<string> EffectScopeLabels => _effectsScopeBar.VisibleScopes;
        internal string SelectedEffectScope => _effectsScopeBar.SelectedScope.ToString();
        internal int VisibleEffectGroupCount => effectsGrid.Groups.Count;
        internal int VisibleEffectRowCount => effectsGrid.Groups.Sum(group => group.Rows.Count);
        internal int EffectSourceContributionCount => _effectPresentations
            .SelectMany(group => group.Rows)
            .Sum(row => row.Contributions.Count);
        internal IReadOnlyList<string> EffectColorRoles => _effectPresentations
            .SelectMany(group => group.Rows)
            .Select(row => $"{row.Label}:{row.ColorRole}")
            .ToArray();
        internal int VerticalScrollOwnerCount =>
            (_infoScrollPanel == null ? 0 : 1) + 1 + 1 + (_enhanceScrollPanel == null ? 0 : 1);
        internal bool FullTabNamesFit
        {
            get
            {
                var rects = GetVisibleTabRects(VisibleTabs, out var fontSize);
                using var font = new Font(Font.FontFamily, fontSize, FontStyle.Bold);
                return rects.Length == VisibleTabs.Count && rects.Select((rect, index) =>
                {
                    var measured = TextRenderer.MeasureText(
                        VisibleTabs[index].Title,
                        font,
                        new Size(int.MaxValue, rect.Height),
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                    return rect.Width >= measured;
                }).All(fits => fits);
            }
        }

        internal float? ResponsiveDpiScaleOverride
        {
            get => _responsiveDpiScaleOverride;
            set
            {
                _responsiveDpiScaleOverride = value is > 0f ? value : null;
                UpdateResponsiveLayoutMode();
                RefreshResponsiveLayout();
            }
        }

        internal IReadOnlyList<string> TotalsSectionTitles =>
            _totalsStackHost?.Controls
                .OfType<MidsTotalsSectionPanel>()
                .OrderBy(section => section.Top)
                .Select(section => section.Title)
                .ToArray() ?? Array.Empty<string>();

        internal IReadOnlyList<string> CoreMiscMetricLabels =>
            _coreMiscGrid?.MetricLabels ?? Array.Empty<string>();
        internal string ResistanceCapText => _resistanceSection?.MetaText ?? string.Empty;
        internal string DefenseSoftCapText => _defenseSection?.MetaText ?? string.Empty;
        internal string DefenseSoftCapNote => _defenseSection?.FooterText ?? string.Empty;
        internal bool DefenseSoftCapNoteFits => _defenseSection != null &&
            _defenseSection.Height >= _defenseSection.GetPreferredSize(new Size(_defenseSection.Width, 0)).Height;
        internal float EnhancementSlotLabelFontSize => pnlEnhActive.Font.SizeInPoints;
        internal float EffectiveUiScale => _uiScale;
        internal IReadOnlyList<string> DefenseTotalLabels =>
            (_defenseBarListLeft?.MetricLabels ?? Array.Empty<string>())
            .Concat(_defenseBarListRight?.MetricLabels ?? Array.Empty<string>())
            .ToArray();
        internal IReadOnlyList<string> ResistanceTotalLabels =>
            (_resistanceBarListLeft?.MetricLabels ?? Array.Empty<string>())
            .Concat(_resistanceBarListRight?.MetricLabels ?? Array.Empty<string>())
            .ToArray();
        internal bool TotalsPrimaryCardsSideBySide => _defenseSection != null && _resistanceSection != null &&
                                                       _resistanceSection.Left > _defenseSection.Left;
        internal bool TotalsUseInternalColumns => _defenseListsHost?.UseTwoColumns == true &&
                                                  _resistanceListsHost?.UseTwoColumns == true;
        internal bool TotalsPrimaryMetricsFit =>
            new[] { _defenseBarListLeft, _defenseBarListRight, _resistanceBarListLeft, _resistanceBarListRight }
                .All(list => list?.ContentFitsWithoutEllipsis != false);
        internal bool TotalsPrimaryColumnsAligned
        {
            get
            {
                var lists = new[] { _defenseBarListLeft, _defenseBarListRight, _resistanceBarListLeft, _resistanceBarListRight }
                    .Where(list => list != null)
                    .Cast<MidsTotalsBarList>()
                    .ToArray();
                return lists.Length == 4 &&
                       lists.Select(list => list.SharedLabelWidth).Distinct().Count() == 1 &&
                       lists.Select(list => list.SharedValueWidth).Distinct().Count() == 1;
            }
        }
        internal PairedListLayoutResult EnhancementValuesLayoutDiagnostics =>
            enhDataList.ResponsiveLayoutDiagnostics;

        internal EnhancementSlotPanelDiagnostics EnhancementSlotDiagnostics =>
            _enhancementSlotPanelDiagnostics;
        internal SelectedEnhancementPresentation SelectedEnhancementPresentation =>
            _selectedEnhancementDetails.Presentation;
        internal string PowerIdentityTitle => _powerIdentityHeader?.TitleText ?? string.Empty;
        internal IReadOnlyList<EnhancementValueMetricDiagnostics> EnhancementValueMetrics =>
            _enhancementValuesPanel?.MetricDiagnostics ?? Array.Empty<EnhancementValueMetricDiagnostics>();
        internal bool SelectedEnhancementShowsEditActions => _selectedEnhancementDetails?.ShowsEditActions == true;
        internal bool EnhancementLayoutIsWide => _layoutMode == DataViewLayoutMode.Wide &&
                                                 enhDataList.Left > pnlEnhActive.Left;
        internal int EnhancementMinimumActionTargetHeight => _selectedEnhancementDetails.MinimumActionTargetHeight;
        internal void SelectEnhancementSlotForDiagnostics(int slotIndex, bool alternate) =>
            SelectEnhancementSlot(slotIndex, alternate, focus: false);
        internal void RequestEnhancementEditForDiagnostics(DataViewEnhancementEditAction action) =>
            RequestSelectedEnhancementEdit(action);
        internal void SetDockedForDiagnostics(bool docked, Size? floatingClientSize = null)
        {
            if (docked)
            {
                Redock();
                return;
            }

            Undock();
            if (_floatingHostForm != null && floatingClientSize is { Width: > 0, Height: > 0 } size)
            {
                _floatingHostForm.ClientSize = size;
                _floatingHostForm.PerformLayout();
            }
        }

        internal void RefreshEnhancementSlotDiagnostics()
        {
            DisplayFlippedEnhancements();
        }

        internal Rectangle GetEnhancementSlotHitBoundsForDiagnostics(int index, bool alternate)
        {
            return GetEnhancementSlotPanelBounds(index, alternate);
        }

        private DataViewTheme CurrentTheme
        {
            get
            {
                if (DesignMode)
                {
                    return ThemeManager.DesignTime.DataView;
                }
                return ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;
            }
        }

        private IReadOnlyList<TabDescriptor> VisibleTabs => _allTabs;

        private bool HeaderActionsVisible => true;

        #endregion

        #region Constructor

        public MidsDataView()
        {
            InitializeComponent();
            infoOutcomeDisplay.FocusedInfoLayout = true;
            powerStatsGrid.MaximumColumnCount = 2;
            InitializePowerScaler();
            InitializePowerIdentityHeader();
            enhDataList.LayoutMode = PairedListLayoutMode.ResponsivePairs;
            enhDataList.Columns = 2;
            enhDataList.ResponsiveColumnGapLogical = 12;
            enhDataList.PaddingH = 0;
            enhDataList.PaddingV = 0;
            InitializeTotalsPage();
            InitializeScrollableTabSurfaces();
            InitializeEffectsSurface();
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);

            // Ensure the header panel itself is double-buffered (prevents flicker)
            WinFormsBuffering.Enable(headerPanel);
            ApplyShellLayout();
            ApplyShellTheme();
            ApplyMetricScale(_uiScale);
            infoSDesc.HandleCreated += (_, _) => ApplyShortDescriptionMargins();
            infoSDesc.SizeChanged += (_, _) => ApplyShortDescriptionMargins();
            infoLDesc.HandleCreated += (_, _) => ScheduleInfoDescriptionRelayout();

            
            LockButton.Click += LockButton_Click;
            ApplyLockVisuals();
            ApplyDockVisuals();

            _selectedTabIndex = 0;
            SelectTab(_selectedTabIndex);
            dvPages.SelectedIndexChanged += DvPages_SelectedIndexChanged;
            enhanceView.Resize += EnhanceView_Resize;
            pnlEnhActive.SizeChanged += EnhancementPanel_SizeChanged;
            pnlEnhInactive.SizeChanged += EnhancementPanel_SizeChanged;
            pnlEnhActive.Paint += pnlEnhActive_Paint;
            pnlEnhInactive.Paint += pnlEnhInactive_Paint;
            pnlEnhActive.MouseClick += pnlEnhActive_MouseClick;
            pnlEnhInactive.MouseClick += pnlEnhInactive_MouseClick;
            pnlEnhActive.MouseDoubleClick += pnlEnhActive_MouseDoubleClick;
            pnlEnhActive.KeyDown += pnlEnhActive_KeyDown;
            pnlEnhInactive.KeyDown += pnlEnhInactive_KeyDown;
            pnlEnhActive.TabStop = true;
            pnlEnhInactive.TabStop = true;
            LayoutEnhancementPage();
            infoOutcomeDisplay.ProcInclusionChanged += (_, include) =>
            {
                var historyIndex = ResolveDisplayedBuildHistoryIndex();
                if (historyIndex >= 0)
                {
                    ProcInclusionChanged?.Invoke(
                        this,
                        new DataViewProcInclusionChangedEventArgs(historyIndex, include));
                }
            };
            infoOutcomeDisplay.MoreEffectsRequested += (_, _) =>
            {
                SelectTab(1);
                effectsGrid.FocusFirstRow();
            };
            infoOutcomeDisplay.PetViewRequested += (_, entityUid) => OpenOutcomePetView(entityUid);
            totalViewScrollPanel.AvailableClientWidthChanged += TotalViewScrollPanel_AvailableClientWidthChanged;
            totalViewScrollPanel.ContentPanel.SizeChanged += TotalViewContentPanel_SizeChanged;

            PetInfo = new PetInfo();
            if (!DesignMode) ThemeManager.ThemeChanged += ThemeManagerOnThemeChanged;
        }

        private void InitializeEffectsSurface()
        {
            _effectsScopeBar = new PowerEffectScopeBar
            {
                Dock = DockStyle.Top,
                Name = "effectsScopeBar",
                Height = ScalePx(42),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point),
                SelectedScope = PowerEffectScope.All,
                TabIndex = 0
            };
            _effectsCountLabel = new Label
            {
                AutoEllipsis = true,
                BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = CurrentTheme.Muted,
                Name = "effectsCountLabel",
                TabStop = false,
                TextAlign = ContentAlignment.MiddleLeft
            };
            effectsGrid.TabIndex = 1;
            effectView.Controls.Add(_effectsScopeBar);
            effectView.Controls.Add(_effectsCountLabel);
            effectsGrid.Dock = DockStyle.None;
            _effectsScopeBar.Dock = DockStyle.None;
            effectView.Resize += (_, _) => LayoutEffectsSurface();
            _effectsScopeBar.SelectedScopeChanged += (_, _) => ApplyEffectScopeFilter();
            LayoutEffectsSurface();
        }

        private void LayoutEffectsSurface()
        {
            if (_effectsScopeBar == null || _effectsCountLabel == null || effectsGrid == null) return;
            var horizontalInset = ScalePx(_layoutMode == DataViewLayoutMode.Narrow ? 5 : 8);
            var barHeight = ScalePx(40);
            var countHeight = ScalePx(27);
            _effectsScopeBar.SetBounds(horizontalInset, 0,
                Math.Max(1, effectView.ClientSize.Width - horizontalInset * 2), barHeight);
            _effectsCountLabel.SetBounds(horizontalInset + ScalePx(2), barHeight,
                Math.Max(1, effectView.ClientSize.Width - horizontalInset * 2 - ScalePx(4)), countHeight);
            effectsGrid.SetBounds(
                0,
                barHeight + countHeight,
                effectView.ClientSize.Width,
                Math.Max(0, effectView.ClientSize.Height - barHeight - countHeight));
        }

        private void InitializePowerIdentityHeader()
        {
            _powerIdentityHeader = new MidsPowerIdentityHeader
            {
                Dock = DockStyle.Fill,
                Name = "powerIdentityHeader"
            };
            title.Visible = false;
            titlePanel.Controls.Add(_powerIdentityHeader);
            _powerIdentityHeader.BringToFront();
        }

        private void InitializeScrollableTabSurfaces()
        {
            _infoScrollPanel = new MidsVScrollPanel
            {
                Dock = DockStyle.Fill,
                Name = "infoScrollPanel",
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                TabStop = true
            };
            _infoStackHost = new Panel
            {
                Name = "infoStackHost",
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Location = Point.Empty
            };
            infoView.Controls.Clear();
            infoView.Controls.Add(_infoScrollPanel);
            _infoScrollPanel.ContentPanel.Controls.Add(_infoStackHost);
            foreach (var control in new Control[] { infoSDesc, infoDescDivider, infoLDesc,
                         _infoDescriptionDisclosure, sliderHost, powerStatsGrid, infoOutcomeDisplay })
            {
                control.Dock = DockStyle.None;
                _infoStackHost.Controls.Add(control);
            }
            infoLDesc.WheelScrollEnabled = false;
            infoLDesc.InternalScrollEnabled = false;
            infoLDesc.ScrollToTop();
            infoLDesc.TabStop = false;
            infoLDesc.AccessibleName = "Power description";
            _infoDescriptionDisclosure.FlatAppearance.BorderSize = 0;
            _infoDescriptionDisclosure.Click += (_, _) =>
            {
                _infoDescriptionExpanded = !_infoDescriptionExpanded;
                LayoutScrollableInfo();
                _infoScrollPanel?.ScrollToTop();
                _infoDescriptionDisclosure.Focus();
            };
            _infoScrollPanel.AvailableClientWidthChanged += (_, _) => LayoutScrollableInfo();
            _infoScrollPanel.ContentPanel.SizeChanged += (_, _) => LayoutScrollableInfo();

            _enhanceScrollPanel = new MidsVScrollPanel
            {
                Dock = DockStyle.Fill,
                Name = "enhanceScrollPanel",
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                TabStop = true
            };
            _enhanceStackHost = new Panel
            {
                Name = "enhanceStackHost",
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Location = Point.Empty
            };
            _slotSwapButton = new Button
            {
                Name = "slotSwapButton",
                Text = "⇄",
                AccessibleName = "Swap active and alternate slotting",
                AccessibleDescription = "Swap active and alternate enhancement slotting",
                TabStop = true,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                Font = new Font("Segoe UI", 8.25f, FontStyle.Bold, GraphicsUnit.Point)
            };
            _slotSwapButton.Click += (_, _) => RequestSlotFlip();
            _selectedEnhancementDetails = new SelectedEnhancementDetailsPanel
            {
                Name = "selectedEnhancementDetails",
                TabIndex = 3
            };
            _selectedEnhancementDetails.ReplaceRequested += (_, _) => RequestSelectedEnhancementEdit(DataViewEnhancementEditAction.OpenPicker);
            _selectedEnhancementDetails.RemoveRequested += (_, _) => RequestSelectedEnhancementEdit(DataViewEnhancementEditAction.Remove);
            _enhancementValuesPanel = new MidsEnhancementValuesPanel
            {
                Name = "enhancementValuesPanel",
                TabIndex = 4
            };
            enhanceView.Controls.Clear();
            enhanceView.Controls.Add(_enhanceScrollPanel);
            _enhanceScrollPanel.ContentPanel.Controls.Add(_enhanceStackHost);
            foreach (var control in new Control[]
                     {
                         pnlEnhActive, _slotSwapButton, pnlEnhInactive, _selectedEnhancementDetails,
                         enhanceSubtitlePanel, enhDataList, _enhancementValuesPanel
                     })
            {
                control.Dock = DockStyle.None;
                _enhanceStackHost.Controls.Add(control);
            }
            enhanceSubtitlePanel.Visible = false;
            enhDataList.Visible = false;
            _enhanceScrollPanel.AvailableClientWidthChanged += (_, _) => LayoutEnhancementPage();
            _enhanceScrollPanel.ContentPanel.SizeChanged += (_, _) => LayoutEnhancementPage();
        }

        private void InitializeTotalsPage()
        {
            _totalsStackHost = new Panel
            {
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                Location = Point.Empty,
                Size = totalViewScrollPanel.ContentPanel.ClientSize
            };

            _defenseBarListLeft = new MidsTotalsBarList { Palette = MidsTotalsBarList.FillPalette.Defense, ShowIcons = false };
            _defenseBarListRight = new MidsTotalsBarList { Palette = MidsTotalsBarList.FillPalette.Defense, ShowIcons = false };
            _resistanceBarListLeft = new MidsTotalsBarList { Palette = MidsTotalsBarList.FillPalette.Resistance, ShowIcons = false };
            _resistanceBarListRight = new MidsTotalsBarList { Palette = MidsTotalsBarList.FillPalette.Resistance, ShowIcons = false };
            _coreMiscGrid = new MidsTotalsValueGrid { ShowIcons = false };
            _totalsContextStrip = new MidsTotalsContextStrip();

            _defenseListsHost = new MidsTotalsDualColumnHost(_defenseBarListLeft, _defenseBarListRight);
            _resistanceListsHost = new MidsTotalsDualColumnHost(_resistanceBarListLeft, _resistanceBarListRight);

            _defenseSection = new MidsTotalsSectionPanel
            {
                Title = "DEFENSE",
                MetaText = "softcap: 45%",
                FooterText = "Incarnate Trials: enemies effectively gain +14% ToHit, raising the defense softcap to 59%.",
                ContentControl = _defenseListsHost
            };
            _resistanceSection = new MidsTotalsSectionPanel
            {
                Title = "RESISTANCE",
                ContentControl = _resistanceListsHost
            };
            _miscTotalsSection = new MidsTotalsSectionPanel
            {
                Title = "OTHER TOTALS",
                ContentControl = _coreMiscGrid
            };

            ApplyTotalsSectionTheme(CurrentTheme);

            totalViewScrollPanel.ContentPanel.Controls.Clear();
            totalViewScrollPanel.ContentPanel.Controls.Add(_totalsStackHost);
            _totalsStackHost.Controls.Add(_defenseSection);
            _totalsStackHost.Controls.Add(_resistanceSection);
            _totalsStackHost.Controls.Add(_totalsContextStrip);
            _totalsStackHost.Controls.Add(_miscTotalsSection);
        }

        #endregion

        #region Theme

        private void ThemeManagerOnThemeChanged()
        {
            ApplyShellTheme();
            Invalidate(true);
        }

        public void RefreshResponsiveLayout()
        {
            ApplyPowerScalerMetrics(_uiScale);
            LayoutPowerIdentityHeader();
            UpdateInfoDescriptionLayout();
            LayoutEffectsSurface();
            LayoutTotalsSections();
            LayoutEnhancementPage();
            headerPanel.Invalidate();
            totalViewScrollPanel.Invalidate();
            if (enhanceView.Visible)
            {
                enhanceView.Invalidate();
            }
        }

        public void ApplyUiScale(float scale)
        {
            scale = ClampUiScale(scale);
            if (Math.Abs(scale - _uiScale) < 0.01f) return;

            _uiScale = scale;
            var contentScale = Math.Max(1f, scale);

            SuspendLayout();
            ApplyShellLayout();
            ApplyFontScale(this, contentScale);
            ApplyMetricScale(contentScale);
            ScaleHeight(infoOutcomeDisplay, contentScale);
            ScaleHeight(pnlEnhActive, contentScale);
            ScaleHeight(pnlEnhInactive, contentScale);
            ScaleHeight(enhanceSubtitlePanel, contentScale);
            _slotSwapButton.MinimumSize = new Size(ScalePx(32), ScalePx(32));
            ApplyTotalsUiScale(contentScale);

            var buttonSize = Math.Max(22, ScalePx(29));
            DockButton.Width = buttonSize;
            LockButton.Width = buttonSize;
            DockButton.IconSize = Math.Max(18, ScalePx(24));
            LockButton.IconSize = Math.Max(18, ScalePx(24));

            RefreshResponsiveLayout();
            ResumeLayout(performLayout: true);
            headerPanel.Invalidate();
            Invalidate();

#if DEBUG
            _debugApplyUiScaleCount++;
            Debug.WriteLine($"[MidsDataView] ApplyUiScale #{_debugApplyUiScaleCount} scale={scale:F3}");
#endif
        }

        public int GetMinimumResponsiveHeight(float scale)
        {
            scale = ClampUiScale(scale);

            int headerHeight = ScaleMetric(HeaderChromeHeight, scale, 24);
            int titleHeight = ScaleMetric(58, scale, 44);
            int shortDescriptionHeight = 0;
            int longDescriptionHeight = string.IsNullOrWhiteSpace(infoLDesc.Text)
                ? 0
                : MeasureMinimumInfoLongDescriptionHeight(scale);
            int dividerHeight = longDescriptionHeight > 0 ? GetInfoDescriptionDividerHeight(scale) : 0;
            int sliderHeight = sliderHost.Visible ? sliderHost.Height : 0;
            int statsHeight = MeasureMinimumPowerStatsHeight(scale);
            int damageHeight = ScaleMetric(MinimumDamageDisplayHeight, scale, 50);
            int infoPageMinimumHeight = shortDescriptionHeight + dividerHeight + longDescriptionHeight + sliderHeight + statsHeight + damageHeight + ScaleMetric(8, scale, 4);

            int enhanceSubtitleHeight = MeasureScaledBaseHeight(enhanceSubtitlePanel, scale, 19, 15);
            int slotPanelHeight = ScaleMetric(CompactMinimumEnhancementSlotPanelHeight, scale, 28);
            int swapHeight = ScaleMetric(32, scale, 32);
            int selectedHeight = ScaleMetric(92, scale, 76);
            int enhancementGap = ScaleMetric(6, scale, 4);
            int enhancementListHeight = ScaleMetric(CompactMinimumEnhancementListHeight, scale, 32);
            int enhancePageMinimumHeight =
                enhanceSubtitleHeight +
                enhancementGap +
                slotPanelHeight +
                enhancementGap +
                swapHeight +
                enhancementGap +
                slotPanelHeight +
                enhancementGap +
                selectedHeight +
                enhancementGap +
                enhancementListHeight +
                ScaleMetric(4, scale, 2);

            return headerHeight + titleHeight + Math.Max(infoPageMinimumHeight, enhancePageMinimumHeight);
        }

        private int ScalePx(int value) => Math.Max(1, (int)Math.Round(value * _uiScale));

        private int GetInfoDescriptionDividerHeight() => GetInfoDescriptionDividerHeight(_uiScale);

        private static int GetInfoDescriptionDividerHeight(float scale)
            => ScaleMetric(InfoDescriptionDividerHeight, ClampUiScale(scale), MinimumInfoDescriptionDividerHeight);

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateResponsiveLayoutMode();
            RefreshResponsiveLayout();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ApplyPowerScalerMetrics(_uiScale);
            UpdateResponsiveLayoutMode();
            enhDataList.Invalidate();
            LayoutEnhancementPage();
            ResetFlipBuffer();
        }

        // The Data View has its own measured responsive layouts. Growing its local
        // typography from the main-window scale makes a 416 px Data View behave
        // like a much narrower control and no longer match the approved design.
        // SystemAware DPI scaling still supplies the required device-pixel growth.
        private static float ClampUiScale(float scale) => Math.Clamp(scale, MinimumResponsiveUiScale, 1f);

        private void UpdateResponsiveLayoutMode()
        {
            var dpiScale = Math.Max(0.01f, _responsiveDpiScaleOverride ?? DeviceDpi / 96f);
            var next = DataViewResponsiveLayout.Select(
                Math.Max(0, dvPages.ClientSize.Width),
                dpiScale,
                _layoutMode,
                measuredStandardLogicalWidth: MeasureStandardMinimumLogicalWidth(),
                measuredWideLogicalWidth: MeasureWideMinimumLogicalWidth());
            if (next == _layoutMode)
            {
                return;
            }

            _layoutMode = next;
            effectsGrid.BalancedColumns = _layoutMode == DataViewLayoutMode.Wide;
            LayoutTotalsSections();
            LayoutEnhancementPage();
            headerPanel.Invalidate();
        }

        private int MeasureStandardMinimumLogicalWidth()
        {
            using var font = new Font(Font.FontFamily, Math.Max(7.5f, Font.Size - 1.35f), FontStyle.Bold);
            var tabWidth = MeasureTabPreferredWidth(_allTabs, font, ScalePx(TabHeight), ScalePx(CompactTabPaddingX));
            var actionWidth = DockButton.Width + LockButton.Width + ScalePx(TabSpacing * 5 + HeaderOuterInset * 2);
            var deviceWidth = Math.Max(ScalePx(DataViewResponsiveLayout.StandardLogicalWidth), tabWidth + actionWidth);
            return (int)Math.Ceiling(deviceWidth / Math.Max(0.01f, _responsiveDpiScaleOverride ?? DeviceDpi / 96f));
        }

        private int MeasureWideMinimumLogicalWidth()
        {
            var measuredTotals = ScalePx(560);
            var measuredEnhance = ScalePx(580);
            var deviceWidth = Math.Max(ScalePx(DataViewResponsiveLayout.WideLogicalWidth), Math.Max(measuredTotals, measuredEnhance));
            return (int)Math.Ceiling(deviceWidth / Math.Max(0.01f, _responsiveDpiScaleOverride ?? DeviceDpi / 96f));
        }

        private static int ScaleMetric(int value, float scale, int minimum)
            => Math.Max(minimum, (int)Math.Round(value * scale));

        private void ApplyMetricScale(float scale)
        {
            ApplyPowerScalerMetrics(scale);

            powerStatsGrid.HeaderHeight = ScaleMetric(InfoStatHeaderHeight, scale, MinimumInfoStatHeaderHeight);
            powerStatsGrid.RowHeight = ScaleMetric(28, scale, 20);

            effectsGrid.HeaderHeight = ScaleMetric(28, scale, 20);
            effectsGrid.RowHeight = ScaleMetric(28, scale, 20);
            effectsGrid.GroupHeaderHeight = ScaleMetric(32, scale, 22);
            effectsGrid.MezLabelHeight = ScaleMetric(24, scale, 18);
            effectsGrid.MezChildHeight = ScaleMetric(28, scale, 20);
            effectsGrid.DescriptorRowHeight = ScaleMetric(56, scale, 36);
            LayoutEffectsSurface();

        }

        private void ApplyPowerScalerMetrics(float scale)
        {
            var rowCount = Math.Max(1, _powerScaleTracks.Count);
            var logicalHeight = rowCount * PowerScalerRowHeight + PowerScalerVerticalPadding * 2;
            sliderHost.Height = ScaleMetric(logicalHeight,
                Math.Max(.82f, scale) * (_responsiveDpiScaleOverride ?? DeviceDpi / 96f),
                logicalHeight);
            LayoutPowerScaler();
        }

        private void InitializePowerScaler()
        {
            _powerScaleToolTip = new ToolTip(components ??= new System.ComponentModel.Container());
            midsTrackBar1.Dock = DockStyle.None;
            midsTrackBar1.ShowText = false;
            midsTrackBar1.ShowValue = false;
            midsTrackBar1.RoundedStyle = true;
            sliderHost.Controls.AddRange([_powerScaleLabel, _powerScaleNumber, _powerScaleMinus, _powerScalePlus]);
            RegisterPowerScalerRow(
                midsTrackBar1,
                _powerScaleLabel,
                _powerScaleNumber,
                _powerScaleMinus,
                _powerScalePlus);
            sliderHost.SizeChanged += (_, _) => LayoutPowerScaler();
            sliderHost.Paint += PaintPowerScaler;
        }

        private void RegisterPowerScalerRow(
            MidsTrackBar track,
            Label label,
            MidsSettingsNumberBox number,
            MidsSettingsButton minus,
            MidsSettingsButton plus)
        {
            _powerScaleTracks.Add(track);
            _powerScaleLabels[track] = label;
            _powerScaleNumbers[track] = number;
            _powerScaleMinusButtons[track] = minus;
            _powerScalePlusButtons[track] = plus;
            track.ValueChanged += MidsTrackBar_ValueChanged;
            track.InteractionCompleted += MidsTrackBar_InteractionCompleted;
            minus.Click += (_, _) => track.Value -= track.SmallChange;
            plus.Click += (_, _) => track.Value += track.SmallChange;
            number.ValueChanged += (_, _) =>
            {
                if (!_updatingPowerScaler)
                    track.Value = (int)Math.Round((double)number.Value * track.DisplayDivisor);
            };
        }

        private void EnsurePowerScalerRowCount(int count)
        {
            count = Math.Max(1, count);
            while (_powerScaleTracks.Count < count)
            {
                var label = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
                var number = new MidsSettingsNumberBox
                {
                    TextAlignment = HorizontalAlignment.Center,
                    ShowSpinner = false,
                    UseDataViewPalette = true,
                    CommitOnValidation = true
                };
                var minus = new MidsSettingsButton
                {
                    Text = "−", Padding = Padding.Empty, MinimumSize = Size.Empty,
                    AccessibleName = "Decrease scenario value"
                };
                var plus = new MidsSettingsButton
                {
                    Text = "+", Padding = Padding.Empty, MinimumSize = Size.Empty,
                    AccessibleName = "Increase scenario value"
                };
                var track = new MidsTrackBar
                {
                    Dock = DockStyle.None,
                    BackColor = Color.Transparent,
                    ForeColor = Color.WhiteSmoke,
                    ShowText = false,
                    ShowValue = false,
                    RoundedStyle = true
                };
                sliderHost.Controls.AddRange([label, number, minus, plus, track]);
                RegisterPowerScalerRow(track, label, number, minus, plus);
            }

            while (_powerScaleTracks.Count > count)
            {
                var track = _powerScaleTracks[^1];
                var controls = new Control[]
                {
                    track,
                    _powerScaleLabels[track],
                    _powerScaleNumbers[track],
                    _powerScaleMinusButtons[track],
                    _powerScalePlusButtons[track]
                };
                _powerScaleTracks.RemoveAt(_powerScaleTracks.Count - 1);
                _powerScaleBindings.Remove(track);
                _powerScaleLabels.Remove(track);
                _powerScaleNumbers.Remove(track);
                _powerScaleMinusButtons.Remove(track);
                _powerScalePlusButtons.Remove(track);
                foreach (var control in controls)
                {
                    sliderHost.Controls.Remove(control);
                    control.Dispose();
                }
            }
        }

        private void LayoutPowerScaler()
        {
            if (_powerScaleTracks.Count == 0) return;
            var logicalHeight = _powerScaleTracks.Count * PowerScalerRowHeight + PowerScalerVerticalPadding * 2;
            var scale = Math.Max(.82f, sliderHost.Height / (float)Math.Max(1, logicalHeight));
            int S(int value) => Math.Max(1, (int)Math.Round(value * scale));
            var width = sliderHost.ClientSize.Width;
            var pad = S(4);
            var gap = S(4);
            var rowHeight = Math.Max(S(26), (sliderHost.ClientSize.Height - pad * 2) / _powerScaleTracks.Count);
            var buttonWidth = S(24);
            var numberWidth = S(48);
            var minimumTrackWidth = S(48);
            var maximumLabelWidth = Math.Max(S(48),
                width - pad * 2 - gap * 4 - buttonWidth * 2 - numberWidth - minimumTrackWidth);
            var measuredLabelWidth = _powerScaleTracks
                .Select(track => _powerScaleLabels[track].GetPreferredSize(Size.Empty).Width)
                .DefaultIfEmpty(0)
                .Max() + S(6);
            var labelWidth = Math.Min(maximumLabelWidth,
                Math.Max(Math.Min(S(92), Math.Max(S(64), width / 4)), measuredLabelWidth));
            for (var index = 0; index < _powerScaleTracks.Count; index++)
            {
                var track = _powerScaleTracks[index];
                var label = _powerScaleLabels[track];
                var number = _powerScaleNumbers[track];
                var minus = _powerScaleMinusButtons[track];
                var plus = _powerScalePlusButtons[track];
                var y = pad + index * rowHeight;
                var controlHeight = Math.Min(S(24), Math.Max(S(20), rowHeight - S(4)));
                var top = y + Math.Max(0, (rowHeight - controlHeight) / 2);
                label.SetBounds(pad, y, labelWidth, rowHeight);
                minus.SetBounds(label.Right + gap, top, buttonWidth, controlHeight);
                number.SetBounds(width - pad - numberWidth, top, numberWidth, controlHeight);
                plus.SetBounds(number.Left - gap - buttonWidth, top, buttonWidth, controlHeight);
                track.SetBounds(minus.Right + gap, top,
                    Math.Max(minimumTrackWidth, plus.Left - gap - (minus.Right + gap)), controlHeight);
                track.TextAreaWidth = 0;
                track.HorizontalPadding = 5;
                track.TrackThickness = 4;
                track.ThumbDiameter = 13;
            }
            sliderHost.Invalidate();
        }

        private void PaintPowerScaler(object? sender, PaintEventArgs e)
        {
            var theme = ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;
            if (_powerScaleTracks.Count < 2) return;
            using var pen = new Pen(Color.FromArgb(72, theme.GridRowLine));
            for (var index = 1; index < _powerScaleTracks.Count; index++)
            {
                var y = _powerScaleTracks[index].Top - Math.Max(1, ScalePx(2));
                e.Graphics.DrawLine(pen, ScalePx(4), y, sliderHost.Width - ScalePx(4), y);
            }
        }

        private int MeasureMinimumPowerStatsHeight(float scale)
        {
            float dpiScale = DeviceDpi / 96f;
            int gridPadding = Math.Max(6, (int)Math.Round(ScaleMetric(8, scale, 6) * dpiScale));
            int headerHeight = Math.Max(
                (int)Math.Round(MinimumInfoStatHeaderHeight * dpiScale),
                (int)Math.Round(ScaleMetric(InfoStatHeaderHeight, scale, MinimumInfoStatHeaderHeight) * dpiScale));
            int rowHeight = Math.Max(20, (int)Math.Round(ScaleMetric(28, scale, 20) * dpiScale));
            return gridPadding + headerHeight + (CompactInfoStatVisualRows * rowHeight) + gridPadding;
        }

        private int MeasureMinimumInfoLongDescriptionHeight(float scale)
        {
            var fontHeight = infoLDesc?.Font?.Height ?? Font.Height;
            return Math.Max(
                ScaleMetric(22, scale, 18),
                fontHeight * InfoLongDescriptionMinLines + ScaleMetric(6, scale, 4));
        }

        private int MeasureScaledBaseHeight(Control control, float scale, int fallbackHeight, int minimumHeight)
        {
            int baseHeight = _baseHeights.TryGetValue(control, out var storedHeight)
                ? storedHeight
                : Math.Max(fallbackHeight, control.Height);
            return Math.Max(minimumHeight, (int)Math.Round(baseHeight * scale));
        }

        private void ScaleHeight(Control control, float scale)
        {
            if (!_baseHeights.TryGetValue(control, out var height))
            {
                height = control.Height;
                _baseHeights[control] = height;
            }

            control.Height = Math.Max(1, (int)Math.Round(height * scale));
        }

        private void ApplyFontScale(Control root, float scale)
        {
            var controls = EnumerateControls(root).ToArray();

            // Capture every inherited font before changing the root. Updating a
            // parent first changes Font on its descendants; capturing as we walked
            // the tree previously multiplied the scale once per container level.
            foreach (var control in controls)
            {
                if (control.Font is null) continue;
                if (!_baseFontSizes.TryGetValue(control, out var baseSize))
                {
                    baseSize = control.Font.Size;
                    _baseFontSizes[control] = baseSize;
                }
            }

            foreach (var control in controls)
            {
                if (control.Font is null || !_baseFontSizes.TryGetValue(control, out var baseSize)) continue;

                var scaledSize = Math.Max(6f, baseSize * scale);
                if (Math.Abs(control.Font.Size - scaledSize) < 0.05f) continue;

                control.Font = new Font(control.Font.FontFamily, scaledSize, control.Font.Style, control.Font.Unit,
                    control.Font.GdiCharSet, control.Font.GdiVerticalFont);
            }
        }

        private static IEnumerable<Control> EnumerateControls(Control root)
        {
            yield return root;
            foreach (Control child in root.Controls)
            {
                foreach (var descendant in EnumerateControls(child))
                {
                    yield return descendant;
                }
            }
        }

        #endregion

        #region Paint (Shell)

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            var g = e.Graphics;
            var theme = CurrentTheme;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var bounds = ClientRectangle;
            var stroke = ScalePx(FrameBorderWidth);
            bounds.Inflate(-stroke / 2, -stroke / 2);
            bounds.Width -= 1;
            bounds.Height -= 1;

            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            var radius = ScalePx(6);
            var headerHeight = Math.Min(ScalePx(HeaderChromeHeight), Math.Max(1, bounds.Height));
            using var framePath = RoundedRect(bounds, radius);
            using var frameBack = new SolidBrush(theme.Background);
            using var frameBorder = new Pen(Blend(theme.Border, theme.TabActiveBottom, 0.55f), stroke);

            g.FillPath(frameBack, framePath);

            var headerRect = new Rectangle(bounds.Left, bounds.Top, bounds.Width, headerHeight);
            using (var previousClip = g.Clip.Clone())
            using (var headerBrush = new LinearGradientBrush(headerRect, theme.HeaderTop, theme.HeaderBottom, LinearGradientMode.Vertical))
            {
                g.SetClip(framePath);
                g.FillRectangle(headerBrush, headerRect);
                g.Clip = previousClip;
            }

            g.DrawPath(frameBorder, framePath);

            var inner = Rectangle.Inflate(bounds, -1, -1);
            if (inner.Width > 0 && inner.Height > 0)
            {
                using var innerPath = RoundedRect(inner, ScalePx(5));
                using var innerBorder = new Pen(Color.FromArgb(110, theme.GridHeaderBorder));
                g.DrawPath(innerBorder, innerPath);
            }
        }

        private void ApplyShellTheme()
        {
            var theme = CurrentTheme;

            BackColor = theme.Background;
            ForeColor = theme.Text;

            headerPanel.BackColor = theme.TabStripBackground;
            titlePanel.BackColor = theme.Background;
            title.ForeColor = theme.Text;
            if (_powerIdentityHeader != null)
            {
                _powerIdentityHeader.BackColor = theme.Background;
                _powerIdentityHeader.ForeColor = theme.Text;
                _powerIdentityHeader.Invalidate();
            }

            dvPages.BackColor = theme.Background;
            infoView.BackColor = theme.Background;
            effectView.BackColor = theme.Background;
            totalView.BackColor = theme.Background;
            enhanceView.BackColor = theme.Background;
            infoSDesc.BackColor = theme.Background;
            infoSDesc.ForeColor = theme.Text;
            infoLDesc.BackColor = theme.Background;
            infoLDesc.ForeColor = theme.Text;
            _infoDescriptionDisclosure.BackColor = theme.Background;
            _infoDescriptionDisclosure.ForeColor = theme.Accent;
            _infoDescriptionDisclosure.FlatAppearance.MouseOverBackColor = theme.Chip;
            _infoDescriptionDisclosure.FlatAppearance.MouseDownBackColor = theme.Border;
            infoDescDivider.BackColor = theme.Background;
            infoDescDivider.Invalidate();
            powerStatsGrid.BackColor = theme.Background;
            effectsGrid.BackColor = theme.Background;
            if (_effectsCountLabel != null) _effectsCountLabel.ForeColor = theme.Muted;

            if (_infoScrollPanel != null)
            {
                _infoScrollPanel.BackColor = theme.Background;
                _infoScrollPanel.ContentPanel.BackColor = theme.Background;
            }
            if (_infoStackHost != null) _infoStackHost.BackColor = theme.Background;

            totalViewScrollPanel.BackColor = theme.Background;
            totalViewScrollPanel.ContentPanel.BackColor = theme.Background;
            if (_totalsStackHost != null) _totalsStackHost.BackColor = theme.Background;
            if (_totalsContextStrip != null)
            {
                _totalsContextStrip.BackColor = theme.Background;
                _totalsContextStrip.Invalidate();
            }

            ApplyPairedListTheme(enhDataList, theme);
            ApplyTotalsSectionTheme(theme);
            ApplyEnhanceSurfaceTheme(theme);
            _defenseSection?.Invalidate();
            _resistanceSection?.Invalidate();
            _miscTotalsSection?.Invalidate();
            _defenseBarListLeft?.Invalidate();
            _defenseBarListRight?.Invalidate();
            _resistanceBarListLeft?.Invalidate();
            _resistanceBarListRight?.Invalidate();
            _coreMiscGrid?.Invalidate();

            sliderHost.BackColor = theme.Background;
            foreach (var track in _powerScaleTracks)
            {
                _powerScaleLabels[track].ForeColor = theme.Text;
                _powerScaleNumbers[track].BackColor = theme.Background;
                _powerScaleNumbers[track].ForeColor = theme.Text;
                track.AccentColor = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!.AccentStrong;
            }
            if (_enhanceScrollPanel != null)
            {
                _enhanceScrollPanel.BackColor = theme.Background;
                _enhanceScrollPanel.ContentPanel.BackColor = theme.Background;
            }
            if (_enhanceStackHost != null) _enhanceStackHost.BackColor = theme.Background;

            ConfigureHeaderActionButton(LockButton, theme);
            ConfigureHeaderActionButton(DockButton, theme);

            headerPanel.Invalidate();
        }

        private void ApplyEnhanceSurfaceTheme(DataViewTheme theme)
        {
            var background = theme.Background;

            enhanceView.BackColor = background;
            enhanceSubtitlePanel.BackColor = background;
            subTitle.BackColor = background;
            enhDataList.BackColor = background;
            pnlEnhActive.BackColor = background;
            pnlEnhInactive.BackColor = background;
            _selectedEnhancementDetails.BackColor = background;
            _selectedEnhancementDetails.ForeColor = theme.Text;
            _selectedEnhancementDetails.Invalidate();
            _enhancementValuesPanel.BackColor = background;
            _enhancementValuesPanel.Invalidate();
            _slotSwapButton.BackColor = theme.Chip;
            _slotSwapButton.ForeColor = theme.Text;
            _slotSwapButton.FlatAppearance.BorderColor = theme.Border;
            _slotSwapButton.FlatAppearance.BorderSize = 1;
            _slotSwapButton.FlatAppearance.MouseDownBackColor = Blend(theme.ChipActive, theme.Background, .18f);
            _slotSwapButton.FlatAppearance.MouseOverBackColor = theme.ChipActive;

            ResetFlipBuffer();
            enhanceView.Invalidate(true);
            enhDataList.Invalidate();
        }

        private void ConfigureHeaderActionButton(Button button, DataViewTheme theme)
        {
            button.BackColor = Color.Transparent;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseDownBackColor = Blend(theme.TabActiveBottom, theme.Background, 0.35f);
            button.FlatAppearance.MouseOverBackColor = Blend(theme.TabInactiveTop, theme.TabActiveTop, 0.35f);
            button.UseVisualStyleBackColor = false;
        }

        private Rectangle HeaderActionBounds(Control button)
        {
            var inset = ScalePx(HeaderActionGap);
            var height = Math.Min(ScalePx(TabHeight), Math.Max(1, headerPanel.ClientSize.Height - inset * 2));
            var top = Math.Max(inset, (headerPanel.ClientSize.Height - height) / 2);
            return new Rectangle(button.Left + inset, top, Math.Max(1, button.Width - inset * 2), height);
        }

        private void ApplyShellLayout()
        {
            var frameInset = ScalePx(FrameBorderWidth);
            // Keep the docked tab strip inside the painted frame on every side.
            // A zero top inset lets the child panel cover the top outline.
            Padding = new Padding(frameInset);
            headerPanel.Height = ScalePx(HeaderChromeHeight);

            var horizontalInset = ScalePx(ContentInset);
            title.Padding = new Padding(horizontalInset + ScalePx(2), 0, 0, 0);
            infoSDesc.Padding = new Padding(horizontalInset, 0, horizontalInset, 0);
            infoLDesc.Padding = new Padding(horizontalInset, 0, horizontalInset, 0);
            infoDescDivider.Height = GetInfoDescriptionDividerHeight();
            ApplyShortDescriptionMargins();

            powerStatsGrid.GridPadding = Math.Max(6, ContentInset);
            effectsGrid.GridPadding = Math.Max(6, ContentInset);
            enhDataList.Padding = new Padding(horizontalInset, 0, horizontalInset, 0);
            LayoutPowerIdentityHeader();
            UpdateInfoDescriptionLayout();
            LayoutTotalsSections();
            UpdateResponsiveLayoutMode();
        }

        private void LayoutPowerIdentityHeader()
        {
            if (_powerIdentityHeader == null || titlePanel == null) return;
            var showMetadata = _selectedTabIndex == 0;
            _powerIdentityHeader.ShowMetadata = showMetadata;
            _powerIdentityHeader.Power = pBase;
            _powerIdentityHeader.TitleText = ResolvePowerIdentityTitle();
            _powerIdentityHeader.MetadataText = showMetadata ? ResolvePowerIdentityMetadata() : string.Empty;
            var logicalHeight = showMetadata ? 58 : 44;
            titlePanel.Height = ScalePx(logicalHeight);
        }

        private string ResolvePowerIdentityTitle()
        {
            if (pBase == null)
            {
                return string.Empty;
            }

            var displayedLevel = rootPowerBase?.Level ?? pBase.Level;
            return displayedLevel > 0
                ? $"[{displayedLevel}] {pBase.DisplayName}"
                : pBase.DisplayName;
        }

        private string ResolvePowerIdentityMetadata()
        {
            return infoOutcomeDisplay?.Presentation.Dominant?.Kind switch
            {
                PowerOutcomeKind.Summon => "Summon · Command · Pet",
                PowerOutcomeKind.TemporarySummon => "Summon · Group · Temporary",
                PowerOutcomeKind.PetUpgrade => "Enhancement · Pet Upgrade",
                PowerOutcomeKind.Delivery => "Control · Ground · Debuff Delivery",
                _ => infoSDesc?.Text ?? string.Empty
            };
        }

        private void ApplyTotalsUiScale(float scale)
        {
            if (_defenseSection == null || _resistanceSection == null || _miscTotalsSection == null)
            {
                return;
            }

            _defenseSection.UiScale = scale;
            _resistanceSection.UiScale = scale;
            _miscTotalsSection.UiScale = scale;
            if (_defenseListsHost != null) _defenseListsHost.UiScale = scale;
            if (_resistanceListsHost != null) _resistanceListsHost.UiScale = scale;
            if (_defenseBarListLeft != null) _defenseBarListLeft.UiScale = scale;
            if (_defenseBarListRight != null) _defenseBarListRight.UiScale = scale;
            if (_resistanceBarListLeft != null) _resistanceBarListLeft.UiScale = scale;
            if (_resistanceBarListRight != null) _resistanceBarListRight.UiScale = scale;
            if (_coreMiscGrid != null) _coreMiscGrid.UiScale = scale;
            if (_totalsContextStrip != null) _totalsContextStrip.UiScale = scale;
            if (_enhancementValuesPanel != null) _enhancementValuesPanel.UiScale = scale;
        }

        private void ApplyTotalsSectionTheme(DataViewTheme theme)
        {
            var sectionMeta = Blend(theme.Muted, theme.GridNeutral, 0.30f);

            if (_defenseSection != null)
            {
                _defenseSection.TitleColor = theme.Text;
                _defenseSection.MetaColor = sectionMeta;
            }

            if (_resistanceSection != null)
            {
                _resistanceSection.TitleColor = theme.Text;
                _resistanceSection.MetaColor = sectionMeta;
            }

            if (_miscTotalsSection != null)
            {
                _miscTotalsSection.TitleColor = theme.Text;
                _miscTotalsSection.MetaColor = sectionMeta;
            }

        }

        private void UpdateInfoDescriptionLayout()
        {
            if (infoSDesc == null || infoLDesc == null || infoView == null || infoOutcomeDisplay == null)
            {
                return;
            }

            if (_infoScrollPanel != null && _infoStackHost != null)
            {
                LayoutScrollableInfo();
                return;
            }

            var shortHeight = MeasureShortDescriptionHeight();
            var hasLongDescription = !string.IsNullOrWhiteSpace(infoLDesc.Text);
            var reservedDividerHeight = shortHeight > 0 && hasLongDescription ? GetInfoDescriptionDividerHeight() : 0;
            var targetOutcomeHeight = CalculateInfoOutcomeDisplayHeight();
            var longHeight = CalculateLongDescriptionHeight(shortHeight, reservedDividerHeight, targetOutcomeHeight);
            var dividerVisible = shortHeight > 0 && longHeight > 0;
            var dividerHeight = dividerVisible ? reservedDividerHeight : 0;

            if (!dividerVisible && reservedDividerHeight > 0)
            {
                longHeight = CalculateLongDescriptionHeight(shortHeight, 0, targetOutcomeHeight);
            }

            if (infoSDesc.Height != shortHeight)
            {
                infoSDesc.Height = shortHeight;
            }
            else
            {
                ApplyShortDescriptionMargins();
            }

            if (infoDescDivider.Visible != dividerVisible)
            {
                infoDescDivider.Visible = dividerVisible;
            }

            if (infoDescDivider.Height != dividerHeight)
            {
                infoDescDivider.Height = dividerHeight;
            }

            if (infoLDesc.Height != longHeight)
            {
                infoLDesc.Height = longHeight;
            }

            if (infoOutcomeDisplay.Height != targetOutcomeHeight)
            {
                infoOutcomeDisplay.Height = targetOutcomeHeight;
            }

            infoView.PerformLayout();
        }

        private void LayoutScrollableInfo()
        {
            if (_infoScrollPanel == null || _infoStackHost == null || _infoScrollPanel.ClientSize.Width <= 0)
            {
                return;
            }

            var width = Math.Max(1, _infoScrollPanel.AvailableClientWidth);
            var inset = ScalePx(_layoutMode == DataViewLayoutMode.Narrow ? 6 : 10);
            var contentWidth = Math.Max(1, width - inset * 2);
            var compactDescriptionHeight = string.IsNullOrWhiteSpace(infoLDesc.Text)
                ? 0
                : CalculateCompactDescriptionHeight(ScalePx(58));
            var fullDescriptionHeight = compactDescriptionHeight == 0
                ? 0
                : Math.Max(compactDescriptionHeight, infoLDesc.ContentHeight + ScalePx(6));
            var hasDescriptionOverflow = compactDescriptionHeight > 0 &&
                infoLDesc.ContentHeight > compactDescriptionHeight - infoLDesc.Padding.Vertical + 1;
            var longHeight = _infoDescriptionExpanded && hasDescriptionOverflow
                ? fullDescriptionHeight
                : compactDescriptionHeight;
            var disclosureHeight = hasDescriptionOverflow ? Math.Max(ScalePx(22), infoLDesc.Font.Height + ScalePx(6)) : 0;
            var dividerHeight = longHeight > 0 ? ScalePx(8) : 0;
            var sliderHeight = sliderHost.Visible ? sliderHost.Height : 0;
            var gap = ScalePx(8);
            var y = ScalePx(4);

            // The compact power classification belongs beside the icon in the
            // identity header. Keeping a second copy here was both redundant
            // and the reason the approved outcome disappeared below the first
            // narrow viewport.
            infoSDesc.Visible = false;
            infoSDesc.SetBounds(0, 0, 0, 0);
            infoDescDivider.Visible = dividerHeight > 0;
            _infoDescriptionDisclosure.Visible = hasDescriptionOverflow;
            _infoDescriptionDisclosure.Text = _infoDescriptionExpanded ? "Less description" : "More description";
            _infoDescriptionDisclosure.AccessibleName = _infoDescriptionDisclosure.Text;
            _infoDescriptionDisclosure.AccessibleDescription = _infoDescriptionExpanded
                ? "Collapse the power description."
                : "Expand the complete power description in the Info page.";
            infoLDesc.AccessibleDescription = hasDescriptionOverflow && !_infoDescriptionExpanded
                ? "Preview of the power description. Use More description to read the complete text."
                : "Complete power description.";
            if (_infoDescriptionExpanded && hasDescriptionOverflow)
            {
                _infoDescriptionDisclosure.SetBounds(inset, y, contentWidth, disclosureHeight);
                y += disclosureHeight;
            }
            var previousDescriptionWidth = infoLDesc.Width;
            infoLDesc.Visible = longHeight > 0;
            infoLDesc.SetBounds(inset, y, contentWidth, longHeight);
            y += longHeight;
            if (!_infoDescriptionExpanded && hasDescriptionOverflow)
            {
                _infoDescriptionDisclosure.SetBounds(inset, y, contentWidth, disclosureHeight);
                y += disclosureHeight;
            }
            else if (!hasDescriptionOverflow)
            {
                _infoDescriptionDisclosure.SetBounds(0, 0, 0, 0);
            }
            infoDescDivider.SetBounds(inset, y, contentWidth, dividerHeight);
            y += dividerHeight;
            sliderHost.SetBounds(inset, y, contentWidth, sliderHeight);
            y += sliderHeight > 0 ? sliderHeight + gap : 0;

            infoOutcomeDisplay.LayoutMode = _layoutMode;
            var statsHeight = CalculatePowerStatsPreferredHeight(contentWidth);
            var outcomeHeight = CalculateInfoOutcomeDisplayHeight(contentWidth);
            powerStatsGrid.Visible = statsHeight > 0;
            powerStatsGrid.SetBounds(inset, y, contentWidth, statsHeight);
            y += statsHeight > 0 ? statsHeight + gap : 0;
            infoOutcomeDisplay.Visible = outcomeHeight > 0;
            infoOutcomeDisplay.SetBounds(inset, y, contentWidth, outcomeHeight);
            y += outcomeHeight;

            // ContentBottomPadding belongs to the scroll panel. Stretching the
            // host to the viewport added that padding beyond the viewport and
            // made the scrollbar appear even when every Info section fitted.
            _infoStackHost.Bounds = new Rectangle(0, 0, width, y);
            _infoScrollPanel.RecalculateLayout();
            // RichEdit measures wrapped text after its width change. Recheck the
            // disclosure after that measurement so a wide view does not retain
            // the narrow view's stale overflow state.
            if (previousDescriptionWidth != contentWidth)
                ScheduleInfoDescriptionRelayout();
        }

        private void ScheduleInfoDescriptionRelayout()
        {
            if (!IsHandleCreated || IsDisposed || _infoDescriptionRelayoutPending) return;
            _infoDescriptionRelayoutPending = true;
            BeginInvoke((Action)(() =>
            {
                _infoDescriptionRelayoutPending = false;
                if (!IsDisposed) LayoutScrollableInfo();
            }));
        }

        private int CalculateCompactDescriptionHeight(int maximumHeight)
        {
            var minimumHeight = MeasureMinimumInfoLongDescriptionHeight(_uiScale);
            var desiredHeight = Math.Max(minimumHeight, infoLDesc.ContentHeight + ScalePx(6));
            var lineHeight = Math.Max(1, infoLDesc.Font.Height);
            var verticalPadding = infoLDesc.Padding.Vertical;
            var availableTextHeight = Math.Max(lineHeight, maximumHeight - verticalPadding);
            var completeRows = Math.Max(1, availableTextHeight / lineHeight);
            var alignedMaximum = completeRows * lineHeight + verticalPadding;

            return Math.Min(desiredHeight, alignedMaximum);
        }

        private int CalculateInfoOutcomeDisplayHeight()
        {
            var width = Math.Max(1, _infoScrollPanel?.AvailableClientWidth ?? infoView.ClientSize.Width);
            return CalculateInfoOutcomeDisplayHeight(width);
        }

        private int CalculateInfoOutcomeDisplayHeight(int availableWidth)
        {
            infoOutcomeDisplay.LayoutMode = _layoutMode;
            return infoOutcomeDisplay.GetPreferredHeight(Math.Max(1, availableWidth));
        }

        private int CalculateLongDescriptionHeight(int shortHeight, int dividerHeight, int damageHeight)
        {
            if (string.IsNullOrWhiteSpace(infoLDesc.Text))
            {
                return 0;
            }

            int minLongHeight = MeasureMinimumInfoLongDescriptionHeight(_uiScale);
            int desiredLongHeight = Math.Max(minLongHeight, infoLDesc.ContentHeight + ScalePx(4));
            int sliderHeight = sliderHost.Visible ? sliderHost.Height : 0;
            int preferredStatsHeight = CalculatePowerStatsPreferredHeight();

            int availableForLong = infoView.ClientSize.Height
                                   - shortHeight
                                   - dividerHeight
                                   - sliderHeight
                                   - damageHeight
                                   - preferredStatsHeight;

            if (availableForLong < minLongHeight)
            {
                return 0;
            }

            return Math.Min(desiredLongHeight, availableForLong);
        }

        private int CalculatePowerStatsPreferredHeight(int proposedWidth = 0)
        {
            if (powerStatsGrid.Rows.Count == 0)
            {
                return 0;
            }

            var availableWidth = proposedWidth > 0
                ? proposedWidth
                : powerStatsGrid.ClientSize.Width > 0
                ? powerStatsGrid.ClientSize.Width
                : Math.Max(1, infoView.ClientSize.Width - (ScalePx(ContentInset) * 2));
            return powerStatsGrid.GetFullyVisiblePreferredHeight(availableWidth);
        }

        private void ApplyShortDescriptionMargins()
        {
            if (infoSDesc == null || !infoSDesc.IsHandleCreated)
            {
                return;
            }

            var horizontalInset = Math.Max(0, ScalePx(ContentInset));
            var packedMargins = PackRichEditMargins(horizontalInset, horizontalInset);
            SendMessage(infoSDesc.Handle, EM_SETMARGINS, EC_LEFTMARGIN | EC_RIGHTMARGIN, packedMargins);

            var formatRect = new NativeRect
            {
                Left = horizontalInset,
                Top = 0,
                Right = Math.Max(horizontalInset + 1, infoSDesc.ClientSize.Width - horizontalInset),
                Bottom = Math.Max(1, infoSDesc.ClientSize.Height)
            };

            SendMessage(infoSDesc.Handle, EM_SETRECT, 0, ref formatRect);
            infoSDesc.Invalidate();
        }

        private static nint PackRichEditMargins(int left, int right)
        {
            left = Math.Clamp(left, 0, ushort.MaxValue);
            right = Math.Clamp(right, 0, ushort.MaxValue);
            return (nint)((right << 16) | left);
        }

        private int MeasureShortDescriptionHeight()
        {
            var text = infoSDesc.Text.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            var contentWidth = Math.Max(1, infoSDesc.ClientSize.Width - infoSDesc.Padding.Horizontal - ScalePx(4));
            var lineHeight = TextRenderer.MeasureText("Ag", infoSDesc.Font, new Size(contentWidth, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
            var measured = TextRenderer.MeasureText(text, infoSDesc.Font, new Size(contentWidth, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;

            var minHeight = lineHeight + ScalePx(4);
            var maxHeight = lineHeight * InfoShortDescriptionMaxLines + ScalePx(4);
            return Math.Clamp(measured + ScalePx(4), minHeight, maxHeight);
        }

        private static void ApplyPairedListTheme(PairedListEx list, DataViewTheme theme)
        {
            list.ShowRuntimeSamples = false;
            list.ItemColor = theme.Muted;
            list.ValueColor = theme.Text;
            list.ValueAlternateColor = theme.GridBandLow;
            list.ValueConditionColor = theme.GridBandHigh;
            list.ValueSpecialColor = theme.GridBandMid;
            list.HighlightColor = theme.ChipActive;
            list.HighlightTextColor = theme.Text;
            list.Invalidate();
        }

        private void TotalViewScrollPanel_AvailableClientWidthChanged(object? sender, int availableWidth)
        {
            LayoutTotalsSections();
        }

        private void TotalViewContentPanel_SizeChanged(object? sender, EventArgs e)
        {
            LayoutTotalsSections();
        }

        private void LayoutTotalsSections()
        {
            if (_totalsStackHost == null || _defenseSection == null || _resistanceSection == null ||
                _totalsContextStrip == null || _miscTotalsSection == null ||
                _defenseListsHost == null || _resistanceListsHost == null)
            {
                return;
            }

            var outerInset = Math.Max(0, ScalePx(ContentInset));
            var gap = ScalePx(TotalsSectionGap);
            var width = Math.Max(1, totalViewScrollPanel.AvailableClientWidth - outerInset * 2);
            var y = outerInset;

            var contextSize = _totalsContextStrip.GetPreferredSize(new Size(width, 0));
            _totalsContextStrip.Bounds = new Rectangle(outerInset, y, width, contextSize.Height);
            y = _totalsContextStrip.Bottom + gap;

            SynchronizeTotalsPrimaryColumnWidths();
            var primarySectionWidth = _layoutMode == DataViewLayoutMode.Wide && width >= ScalePx(600)
                ? Math.Max(1, (width - gap) / 2)
                : width;
            var availableHostWidth = Math.Min(
                _defenseSection.GetContentWidth(primarySectionWidth),
                _resistanceSection.GetContentWidth(primarySectionWidth));
            var requiredHostWidth = Math.Max(
                _defenseListsHost.MeasureMinimumTwoColumnWidth(),
                _resistanceListsHost.MeasureMinimumTwoColumnWidth());
            var currentlyUsingInternalColumns = _defenseListsHost.UseTwoColumns && _resistanceListsHost.UseTwoColumns;
            var restoreHeadroom = currentlyUsingInternalColumns ? 0 : ScalePx(12);
            var internalColumnsFit = _layoutMode != DataViewLayoutMode.Narrow &&
                                     availableHostWidth >= requiredHostWidth + restoreHeadroom;
            var totalsRowHeight = _layoutMode == DataViewLayoutMode.Narrow ? 24 : 26;
            foreach (var list in new[] { _defenseBarListLeft, _defenseBarListRight, _resistanceBarListLeft, _resistanceBarListRight })
            {
                if (list != null) list.RowHeightLogical = totalsRowHeight;
            }
            _defenseListsHost.UseTwoColumns = internalColumnsFit;
            _resistanceListsHost.UseTwoColumns = internalColumnsFit;
            if (_layoutMode == DataViewLayoutMode.Wide && width >= ScalePx(600))
            {
                var cardWidth = Math.Max(1, (width - gap) / 2);
                var defenseContentHeight = _defenseListsHost.GetPreferredSize(new Size(Math.Max(1, cardWidth - ScalePx(12)), 0)).Height;
                var resistanceContentHeight = _resistanceListsHost.GetPreferredSize(new Size(Math.Max(1, cardWidth - ScalePx(12)), 0)).Height;
                var sharedContentHeight = Math.Max(defenseContentHeight, resistanceContentHeight);
                _defenseSection.MinimumContentHeight = sharedContentHeight;
                _resistanceSection.MinimumContentHeight = sharedContentHeight;
                var defenseSize = _defenseSection.GetPreferredSize(new Size(cardWidth, 0));
                var resistanceSize = _resistanceSection.GetPreferredSize(new Size(cardWidth, 0));
                _defenseSection.Bounds = new Rectangle(outerInset, y, cardWidth, defenseSize.Height);
                _resistanceSection.Bounds = new Rectangle(outerInset + cardWidth + gap, y,
                    Math.Max(1, width - cardWidth - gap), resistanceSize.Height);
                y += Math.Max(defenseSize.Height, resistanceSize.Height) + gap;
            }
            else
            {
                _defenseSection.MinimumContentHeight = 0;
                _resistanceSection.MinimumContentHeight = 0;
                LayoutTotalsSection(_defenseSection, width, outerInset, ref y, gap);
                LayoutTotalsSection(_resistanceSection, width, outerInset, ref y, gap);
            }

            LayoutTotalsSection(_miscTotalsSection, width, outerInset, ref y, gap);

            _totalsStackHost.Bounds = new Rectangle(0, 0, totalViewScrollPanel.ContentPanel.ClientSize.Width, y + outerInset);
        }

        private void SynchronizeTotalsPrimaryColumnWidths()
        {
            var lists = new[] { _defenseBarListLeft, _defenseBarListRight, _resistanceBarListLeft, _resistanceBarListRight }
                .Where(list => list != null)
                .Cast<MidsTotalsBarList>()
                .ToArray();
            if (lists.Length == 0)
            {
                return;
            }

            var sharedLabelWidth = lists.Max(list => list.MeasureDesiredLabelWidth());
            var sharedValueWidth = lists.Max(list => list.MeasureDesiredValueWidth());
            foreach (var list in lists)
            {
                list.SharedLabelWidth = sharedLabelWidth;
                list.SharedValueWidth = sharedValueWidth;
            }
        }

        private static void LayoutTotalsSection(MidsTotalsSectionPanel section, int width, int left, ref int y, int gap)
        {
            var preferred = section.GetPreferredSize(new Size(width, 0));
            section.Bounds = new Rectangle(left, y, width, preferred.Height);
            y = section.Bottom + gap;
        }

        #endregion

        #region Paint (Header)

        private void InfoDescDivider_Paint(object? sender, PaintEventArgs e)
        {
            var bounds = infoDescDivider.ClientRectangle;
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            var inset = ScalePx(ContentInset + 4);
            var y = bounds.Height / 2;

            using var pen = new Pen(CurrentTheme.GridRowLine);
            e.Graphics.DrawLine(
                pen,
                inset,
                y,
                Math.Max(inset, bounds.Width - inset),
                y);
        }

        private void HeaderPanel_Paint(object? sender, PaintEventArgs e)
        {
            // DO NOT call base.OnPaint(e) here: this is an event handler, not an override.
            var g = e.Graphics;

            // Quality settings (cheap here, header is small)
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var hr = headerPanel.ClientRectangle;
            if (hr.Width <= 0 || hr.Height <= 0)
            {
                return;
            }

            var theme = CurrentTheme;
            using (var stripBrush = new SolidBrush(theme.TabStripBackground))
            {
                g.FillRectangle(stripBrush, hr);
            }
            using (var bottomPen = new Pen(theme.GridHeaderBorder))
            {
                g.DrawLine(bottomPen, hr.Left, hr.Bottom - 1, hr.Right, hr.Bottom - 1);
            }

            var visibleTabs = VisibleTabs;
            var tabRects = GetVisibleTabRects(visibleTabs, out var tabFontSize);

            if (HeaderActionsVisible)
            {
                DrawHeaderActionWell(g, HeaderActionBounds(LockButton), theme, LockButton.ClientRectangle.Contains(LockButton.PointToClient(Cursor.Position)));
                DrawHeaderActionWell(g, HeaderActionBounds(DockButton), theme, DockButton.ClientRectangle.Contains(DockButton.PointToClient(Cursor.Position)));
            }

            // Draw tabs
            using var hoverBrush = new SolidBrush(Blend(theme.TabInactiveTop, theme.TabActiveTop, 0.24f));
            using var outlineColor = new SolidBrush(Color.Black); // for outline method
            using var font = new Font(Font.FontFamily, Font.Size, FontStyle.Bold);

            for (int i = 0; i < visibleTabs.Count; i++)
            {
                var rect = tabRects[i];
                var tab = visibleTabs[i];

                using var path = RoundedRect(rect, ScalePx(CornerRadius));

                if (tab.PageIndex == _selectedTabIndex)
                {
                    //using var selectedBrush = new SolidBrush(_tabSelectedColors[i]);
                    using var selectedBrush = new LinearGradientBrush(rect, theme.TabActiveTop, theme.TabActiveBottom, LinearGradientMode.Vertical);
                    g.FillPath(selectedBrush, path);
                }
                else if (i == _hoveredTabIndex)
                {
                    g.FillPath(hoverBrush, path);
                }
                else
                {
                    using var inactiveBrush = new LinearGradientBrush(rect, theme.TabInactiveTop, theme.TabInactiveBottom, LinearGradientMode.Vertical);
                    g.FillPath(inactiveBrush, path);
                }

                using var tabBorder = new Pen(tab.PageIndex == _selectedTabIndex ? Blend(theme.Border, theme.TabActiveTop, 0.45f) : theme.TabBorder);
                g.DrawPath(tabBorder, path);

                var textColor = tab.PageIndex == _selectedTabIndex ? theme.Text : Blend(theme.Muted, theme.Text, 0.24f);
                DrawTextWithOutline(g, tab.Title, font, rect, textColor, Color.Black);
            }
        }

        private void DrawHeaderActionWell(Graphics g, Rectangle bounds, DataViewTheme theme, bool hovered)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            using var path = RoundedRect(bounds, ScalePx(CornerRadius));
            var top = hovered ? Blend(theme.TabInactiveTop, theme.TabActiveTop, 0.28f) : theme.TabInactiveTop;
            var bottom = hovered ? Blend(theme.TabInactiveBottom, theme.TabActiveBottom, 0.22f) : theme.TabInactiveBottom;
            using var fill = new LinearGradientBrush(bounds, top, bottom, LinearGradientMode.Vertical);
            using var border = new Pen(theme.TabBorder);
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        private Rectangle[] GetVisibleTabRects(IReadOnlyList<TabDescriptor> visibleTabs, out float tabFontSize)
        {
            tabFontSize = Font.Size;
            if (visibleTabs.Count == 0)
            {
                return Array.Empty<Rectangle>();
            }

            var tabSpacing = ScalePx(TabSpacing);
            var outerInset = ScalePx(HeaderOuterInset);
            var actionWidth = HeaderActionsVisible ? DockButton.Width + LockButton.Width + tabSpacing : 0;
            var availableWidth = Math.Max(0, headerPanel.ClientSize.Width - actionWidth - (outerInset * 2) - (tabSpacing * Math.Max(0, visibleTabs.Count - 1)));
            var tabTop = Math.Max(ScalePx(2), (headerPanel.ClientSize.Height - ScalePx(TabHeight)) / 2);

            var tabHeight = ScalePx(TabHeight);
            var padding = ResolveTabPaddingAndFont(visibleTabs, availableWidth, tabHeight, out tabFontSize);
            using var font = new Font(Font.FontFamily, tabFontSize, FontStyle.Bold);
            return ComputeTabRects(availableWidth, visibleTabs, font, new Point(outerInset, tabTop), tabHeight, tabSpacing, padding);
        }

        private int ResolveTabPaddingAndFont(IReadOnlyList<TabDescriptor> tabs, int availableWidth, int tabHeight, out float tabFontSize)
        {
            tabFontSize = Font.Size;
            int fullPadding = ScalePx(TabPaddingX);
            using (var fullFont = new Font(Font.FontFamily, tabFontSize, FontStyle.Bold))
            {
                if (MeasureTabPreferredWidth(tabs, fullFont, tabHeight, fullPadding) <= availableWidth)
                {
                    return fullPadding;
                }
            }

            int compactPadding = ScalePx(CompactTabPaddingX);
            using (var compactFont = new Font(Font.FontFamily, tabFontSize, FontStyle.Bold))
            {
                if (MeasureTabPreferredWidth(tabs, compactFont, tabHeight, compactPadding) <= availableWidth)
                {
                    return compactPadding;
                }
            }

            float minimumFontSize = Math.Max(7.5f, Font.Size - 1.35f);
            for (float candidate = Font.Size - 0.25f; candidate >= minimumFontSize; candidate -= 0.25f)
            {
                using var smallerFont = new Font(Font.FontFamily, candidate, FontStyle.Bold);
                if (MeasureTabPreferredWidth(tabs, smallerFont, tabHeight, compactPadding) <= availableWidth)
                {
                    tabFontSize = candidate;
                    return compactPadding;
                }
            }

            tabFontSize = minimumFontSize;
            return Math.Max(ScalePx(4), compactPadding / 2);
        }

        private static int MeasureTabPreferredWidth(IReadOnlyList<TabDescriptor> tabs, Font font, int height, int paddingX)
        {
            var preferredTotal = 0;
            for (int i = 0; i < tabs.Count; i++)
            {
                int measuredWidth = TextRenderer.MeasureText(
                    tabs[i].Title,
                    font,
                    new Size(int.MaxValue, height),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                preferredTotal += Math.Max(1, measuredWidth + paddingX);
            }

            return preferredTotal;
        }

        private static Rectangle[] ComputeTabRects(int totalWidth, IReadOnlyList<TabDescriptor> tabs, Font font, Point origin, int height, int spacing, int paddingX)
        {
            if (tabs.Count == 0)
            {
                return Array.Empty<Rectangle>();
            }

            var preferredWidths = new int[tabs.Count];
            int preferredTotal = 0;

            for (int i = 0; i < tabs.Count; i++)
            {
                int measuredWidth = TextRenderer.MeasureText(
                    tabs[i].Title,
                    font,
                    new Size(int.MaxValue, height),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                preferredWidths[i] = Math.Max(1, measuredWidth + paddingX);
                preferredTotal += preferredWidths[i];
            }

            var allocatedWidths = new int[tabs.Count];
            if (totalWidth <= 0)
            {
                return tabs.Select((_, i) => new Rectangle(origin.X + i * spacing, origin.Y, 0, height)).ToArray();
            }

            if (preferredTotal <= totalWidth)
            {
                Array.Copy(preferredWidths, allocatedWidths, tabs.Count);

                int extra = totalWidth - preferredTotal;
                int extraPerTab = extra / tabs.Count;
                int extraRemainder = extra % tabs.Count;
                for (int i = 0; i < tabs.Count; i++)
                {
                    allocatedWidths[i] += extraPerTab + (i < extraRemainder ? 1 : 0);
                }
            }
            else
            {
                double scale = preferredTotal > 0 ? (double)totalWidth / preferredTotal : 1d;
                var fractional = new (int Index, double Fraction)[tabs.Count];
                int allocatedTotal = 0;

                for (int i = 0; i < tabs.Count; i++)
                {
                    double scaledWidth = preferredWidths[i] * scale;
                    int width = Math.Max(0, (int)Math.Floor(scaledWidth));
                    allocatedWidths[i] = width;
                    allocatedTotal += width;
                    fractional[i] = (i, scaledWidth - width);
                }

                int remainder = totalWidth - allocatedTotal;
                foreach (var candidate in fractional.OrderByDescending(item => item.Fraction).ThenBy(item => item.Index))
                {
                    if (remainder <= 0)
                    {
                        break;
                    }

                    allocatedWidths[candidate.Index]++;
                    remainder--;
                }

                for (int i = tabs.Count - 1; remainder < 0 && i >= 0; i--)
                {
                    int reduction = Math.Min(allocatedWidths[i], -remainder);
                    allocatedWidths[i] -= reduction;
                    remainder += reduction;
                }
            }

            var rects = new Rectangle[tabs.Count];
            int x = origin.X;

            for (int i = 0; i < tabs.Count; i++)
            {
                rects[i] = new Rectangle(x, origin.Y, allocatedWidths[i], height);
                x += allocatedWidths[i] + spacing;
            }

            return rects;
        }

        private static void DrawTextWithOutline(Graphics g, string text, Font font, Rectangle bounds, Color foreColor, Color outlineColor)
        {
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

            // simple 1px outline
            const int off = 1;
            for (int dx = -off; dx <= off; dx++)
            {
                for (int dy = -off; dy <= off; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var shadowRect = new Rectangle(bounds.X + dx, bounds.Y + dy, bounds.Width, bounds.Height);
                    TextRenderer.DrawText(g, text, font, shadowRect, outlineColor, flags);
                }
            }

            TextRenderer.DrawText(g, text, font, bounds, foreColor, flags);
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

        #region Mouse (Header)

        private void HeaderPanel_MouseMove(object? sender, MouseEventArgs e)
        {
            // Ignore hover when over either right-side button
            if (HeaderActionsVisible && (DockButton.Bounds.Contains(e.Location) || LockButton.Bounds.Contains(e.Location)))
            {
                if (_hoveredTabIndex != -1)
                {
                    _hoveredTabIndex = -1;
                    headerPanel.Invalidate();
                }
                return;
            }

            var visibleTabs = VisibleTabs;
            var tabRects = GetVisibleTabRects(visibleTabs, out _);

            int newHovered = -1;
            for (int i = 0; i < tabRects.Length; i++)
            {
                if (tabRects[i].Contains(e.Location))
                {
                    newHovered = i;
                    break;
                }
            }

            if (newHovered != _hoveredTabIndex)
            {
                _hoveredTabIndex = newHovered;
                headerPanel.Invalidate();
            }
        }

        private void HeaderPanel_MouseLeave(object? sender, EventArgs e)
        {
            if (_hoveredTabIndex != -1)
            {
                _hoveredTabIndex = -1;
                headerPanel.Invalidate();
            }
        }

        private void HeaderPanel_MouseDown(object? sender, MouseEventArgs e)
        {
            if (_hoveredTabIndex >= 0 && _hoveredTabIndex != _selectedTabIndex)
            {
                SelectTab(_hoveredTabIndex);
            }
        }

        #endregion

        #region Public API

        public void SelectTab(int index)
        {
            var tabs = VisibleTabs;
            if (index < 0 || index >= tabs.Count)
            {
                return;
            }

            var actualPageIndex = tabs[index].PageIndex;
            if (actualPageIndex == _selectedTabIndex)
                return;

            if (_selectedTabIndex != actualPageIndex)
            {
                _selectedTabIndex = actualPageIndex;
                dvPages.SelectedIndex = _selectedTabIndex;
                headerPanel.Invalidate();
                RefreshSelectedTabHeader();
                TabChanged?.Invoke(this, _selectedTabIndex);
            }
        }

        private void RefreshSelectedTabHeader()
        {
            if (titlePanel != null)
            {
                titlePanel.Visible = _selectedTabIndex != 2;
            }

            if (_selectedTabIndex == 2)
            {
                title.Text = string.Empty;
                subTitle.Text = string.Empty;
                DisplayTotals();
                return;
            }

            if (_selectedTabIndex == 3)
            {
                DisplayEdFigures();
                LayoutPowerIdentityHeader();
                return;
            }

            if (pBase != null)
            {
                DisplayInfo();
            }

            LayoutPowerIdentityHeader();
        }

        public void SetData(IPower? basePower, IPower? enhancedPower, bool noLevel = false, bool locked = false, int iHistoryIdx = -1)
        {
            if (basePower == null)
            {
                if (!_isLocked)
                {
                    Clear();
                }

                return;
            }

            SetLock(locked, false);

            PowerDisplaySnapshot snapshot;
            if (MainModule.MidsController.Toon != null)
            {
                snapshot = MainModule.MidsController.Toon.GetDisplayPowerSnapshot(iHistoryIdx, basePower.PowerIndex);
            }
            else
            {
                snapshot = new PowerDisplaySnapshot(
                    new Power(basePower),
                    enhancedPower == null ? new Power(basePower) { PowerIndex = -1 } : new Power(enhancedPower),
                    string.IsNullOrEmpty(Power.GetRootPowerName(iHistoryIdx, basePower, enhancedPower))
                        ? null
                        : DatabaseAPI.GetPowerByFullName(Power.GetRootPowerName(iHistoryIdx, basePower, enhancedPower)),
                    string.IsNullOrEmpty(Power.GetRootPowerName(iHistoryIdx, basePower, enhancedPower))
                        ? null
                        : MainModule.MidsController.Toon?.GetEnhancedPower(iHistoryIdx),
                    iHistoryIdx,
                    false,
                    false,
                    false,
                    false);
            }

            SetData(snapshot, noLevel, locked);
        }

        private int GetDisplayedBaseHitPoints()
        {
            return DatabaseAPI.GetClassHitPoints(MidsContext.Archetype);
        }

        public void SetData(PowerDisplaySnapshot snapshot, bool noLevel = false, bool locked = false)
        {
            bool descriptionChanged = HistoryIDX != snapshot.HistoryIndex ||
                !string.Equals(rootPowerBase?.FullName ?? pBase?.FullName,
                    snapshot.DescriptionPowerFullName, StringComparison.OrdinalIgnoreCase);
            if (descriptionChanged) _infoDescriptionExpanded = false;
            SetLock(locked, false);
            var calculationSnapshot = snapshot.PowerCalculationSnapshot;
            _powerCalculationSnapshot = calculationSnapshot;
            _displayContributions = snapshot.ContributionSnapshot;
            _displayPowersResolvedForPresentation = snapshot.BaseWasResolvedForDisplay &&
                                                    snapshot.EnhancedWasResolvedForDisplay;
            _displayCombatContext = snapshot.CombatContext;

            pBase = snapshot.BasePower;
            pEnh = snapshot.EnhancedPower;
            _effectsComparisonBase = calculationSnapshot?.AssembledBasePower ??
                                     (pBase == null ? null : new Power(pBase));
            rootPowerBase = snapshot.RootPowerBase;
            rootPowerEnh = snapshot.RootPowerEnh;
            HistoryIDX = snapshot.HistoryIndex;

            if (_selectedEnhancementPowerIndex != HistoryIDX)
            {
                _selectedEnhancementPowerIndex = HistoryIDX;
                _selectedEnhancementSlotIndex = -1;
                _selectedEnhancementIsAlternate = false;
            }

            if (pBase == null)
            {
                if (!_isLocked)
                {
                    Clear();
                }

                return;
            }

            if (pEnh == null)
            {
                pEnh = new Power(pBase)
                {
                    PowerIndex = -1
                };
            }

            DisplayData(noLevel);
            if (descriptionChanged) infoLDesc.ScrollToTop();
        }

        public void Clear()
        {
            pBase = null;
            pEnh = null;
            _effectsComparisonBase = null;
            rootPowerBase = null;
            rootPowerEnh = null;
            _powerCalculationSnapshot = null;
            _displayContributions = null;
            _displayPowersResolvedForPresentation = false;
            _displayCombatContext = null;
            HistoryIDX = -1;
            _selectedEnhancementPowerIndex = -1;
            _selectedEnhancementSlotIndex = -1;
            _selectedEnhancementIsAlternate = false;
            title.Text = string.Empty;
            subTitle.Text = string.Empty;
            infoSDesc.Clear();
            infoLDesc.Text = string.Empty;
            _infoDescriptionExpanded = false;
            UpdateInfoDescriptionLayout();
            powerStatsGrid.Clear();
            effectsGrid.Clear();
            enhDataList.Clear(true);
            _enhancementValuesPanel.SetItems(Array.Empty<PairedListEx.Item>());
            sliderHost.Visible = false;
            infoOutcomeDisplay.Clear();
            _selectedEnhancementDetails.Presentation = SelectedEnhancementPresentation.Empty;
            _selectedEnhancementDetails.CanEdit = false;

            ClearEnhancementPanels();
        }

        public void SetEnhancement(I9Slot iEnh, int iLevel = -1)
        {
            if ((_isLocked & _selectedTabIndex != 3) || iLevel < 0)
            {
                return;
            }

            string str1;
            if (iEnh.Enh > -1)
            {
                var enhancement = DatabaseAPI.Database.Enhancements[iEnh.Enh];
                str1 = enhancement.TypeID == Enums.eType.Normal
                    ? DatabaseAPI.GetEnhancementDisplayName(iEnh, includeFlavor: true)
                    : enhancement.LongName;
                if (enhancement.TypeID != Enums.eType.Normal && str1.Length > 38 & iLevel > -1)
                {
                    str1 = DatabaseAPI.GetEnhancementNameShortWSet(iEnh.Enh);
                }
            }
            else
            {
                str1 = pBase?.DisplayName ?? string.Empty;
                if (pBase != null)
                {
                    infoSDesc.Rtf = RTF.StartRTF(infoSDesc.Font) + pBase.DescShort + "\r\n" +
                                     RTF.Color(RTF.ElementID.Faded) +
                                     "Shift+Click to move slot. Right-Click to place enh." + RTF.EndRTF();
                    UpdateInfoDescriptionLayout();
                }
            }

            if (iLevel > -1 & !MidsContext.Config.ShowSlotLevels)
            {
                str1 += $" (Slot Level {iLevel + 1})";
            }

            title.Text = str1;
            if (_selectedTabIndex > 1 || iEnh.Enh < 0)
            {
                UpdateInfoDescriptionLayout();
                return;
            }

            var iStr1 = string.Empty;
            var effectPrefixRtf = string.Empty;
            if (DatabaseAPI.Database.Enhancements[iEnh.Enh].TypeID == Enums.eType.InventO | DatabaseAPI.Database.Enhancements[iEnh.Enh].TypeID == Enums.eType.SetO)
            {
                iStr1 = $"{RTF.Color(RTF.ElementID.Invention)}Invention Level: {iEnh.IOLevel + 1}{Enums.GetRelativeString(iEnh.RelativeLevel, false)}{RTF.Color(RTF.ElementID.Text)}";
            }

            switch (DatabaseAPI.Database.Enhancements[iEnh.Enh].TypeID)
            {
                case Enums.eType.SetO:
                    if (DatabaseAPI.Database.Enhancements[iEnh.Enh].Unique)
                    {
                        iStr1 += $"{RTF.Color(RTF.ElementID.Warning)} (Unique) {RTF.Color(RTF.ElementID.Text)}";
                    }

                    if (DatabaseAPI.Database.Enhancements[iEnh.Enh].EffectChance is < 1 and > 0)
                    {

                        effectPrefixRtf += $"{RTF.Color(RTF.ElementID.Enhancement)}{DisplayValueFormatter.FormatPercentFromScale(DatabaseAPI.Database.Enhancements[iEnh.Enh].EffectChance, 2)}% chance of ";
                    }

                    break;

                case Enums.eType.SpecialO:
                    iStr1 += RTF.Color(RTF.ElementID.Enhancement) + "Hamidon/Synthetic Hamidon Origin Enhancement";
                    break;

                default:
                    if (iStr1 != string.Empty)
                    {
                        iStr1 += " - ";
                    }

                    iStr1 += GetEnhancementStringRtf(iEnh);
                    break;
            }

            string iStr2;
            if (DatabaseAPI.Database.Enhancements[iEnh.Enh].TypeID == Enums.eType.SetO)
            {
                iStr2 = effectPrefixRtf + GetEnhancementStringLongRtf(iEnh) + RTF.Crlf() + EnhancementSetCollection.GetSetInfoLongRTF(DatabaseAPI.Database.Enhancements[iEnh.Enh].nIDSet);
            }
            else
            {
                var str3 = DatabaseAPI.Database.Enhancements[iEnh.Enh].Desc;
                if (!string.IsNullOrEmpty(str3))
                {
                    str3 = RTF.ToRTF(str3) + RTF.Crlf();
                }

                iStr2 = effectPrefixRtf + str3 + GetEnhancementStringLongRtf(iEnh);
            }

            infoSDesc.Rtf = RTF.StartRTF(infoSDesc.Font) + iStr1 + RTF.Crlf() +
                             RTF.Color(RTF.ElementID.Faded) +
                             "Shift+Click to move slot. Right-Click to place enh." + RTF.EndRTF();
            infoLDesc.Rtf = RTF.StartRTF(infoLDesc.Font) + iStr2 + RTF.EndRTF();
            UpdateInfoDescriptionLayout();
        }

        public void DisplayTotals()
        {
            if (MidsContext.Character == null ||
                _defenseBarListLeft == null ||
                _defenseBarListRight == null ||
                _resistanceBarListLeft == null ||
                _resistanceBarListRight == null ||
                _coreMiscGrid == null ||
                _defenseSection == null ||
                _resistanceSection == null)
            {
                return;
            }

            var totals = MidsContext.Character.Totals;
            var totalsCapped = MidsContext.Character.TotalsCapped;
            string FormatPercentValue(float value, int maxDecimal = 2) => $"{DisplayValueFormatter.FormatPercentValue(value, maxDecimal)}%";
            string FormatSignedPercentValue(float value, int maxDecimal = 0) =>
                $"{(value > 0 ? "+" : string.Empty)}{DisplayValueFormatter.FormatPercentValue(value, maxDecimal)}%";
            var resistanceCapValue = NormalizePercentValue(DatabaseAPI.GetClassResistanceCap(MidsContext.Character.Archetype));
            float GetDefense(int damageType) => MidsContext.Character.DisplayStats.Defense(damageType);
            float GetResistance(int damageType, bool uncapped) => MidsContext.Character.DisplayStats.DamageResistance(damageType, uncapped);
            float GetRecoveryNumeric() => MidsContext.Character.DisplayStats.EnduranceRecoveryNumeric;
            float GetEndUsage() => MidsContext.Character.DisplayStats.EnduranceUsage;
            float GetEndRecoveryNet() => MidsContext.Character.DisplayStats.EnduranceRecoveryNet;
            float GetEndRecoveryLossNet() => MidsContext.Character.DisplayStats.EnduranceRecoveryLossNet;
            float GetEndTimeToZero() => MidsContext.Character.DisplayStats.EnduranceTimeToZero;
            float GetEndTimeToFullNet() => MidsContext.Character.DisplayStats.EnduranceTimeToFullNet;
            float GetBuffToHit() => MidsContext.Character.DisplayStats.BuffToHit;
            float GetBuffAccuracy() => MidsContext.Character.DisplayStats.BuffAccuracy;
            float GetBuffDamage() => MidsContext.Character.DisplayStats.BuffDamage(false);
            float GetBuffEndRdx() => MidsContext.Character.DisplayStats.BuffEndRdx;
            float GetBuffHaste() => MidsContext.Character.DisplayStats.BuffHaste(false);
            var endDrainTooltip = string.Empty;
            switch (GetEndRecoveryNet())
            {
                case > 0:
                    {
                        endDrainTooltip = $"Net Endurance Gain (Recovery - Drain): {DisplayValueFormatter.FormatRate(GetEndRecoveryNet())}/s.";
                        if (Math.Abs(GetEndRecoveryNet() - GetRecoveryNumeric()) > float.Epsilon)
                        {
                            endDrainTooltip += $"\r\nTime to go from 0-100% end (using net gain): {DisplayValueFormatter.FormatSeconds(GetEndTimeToFullNet())}s.";
                        }

                        break;
                    }
                case < 0:
                    endDrainTooltip = $"With current end drain, you will lose end at a rate of: {DisplayValueFormatter.FormatRate(GetEndRecoveryLossNet())}/s.\r\nFrom 100% you would run out of end in: {DisplayValueFormatter.FormatSeconds(GetEndTimeToZero())}s.";
                    break;
            }

            var damageNames = Enum.GetNames(typeof(Enums.eDamage));
            var defenseLeft = BuildBarMetrics(
                [
                    Enums.eDamage.Smashing,
                    Enums.eDamage.Lethal,
                    Enums.eDamage.Energy,
                    Enums.eDamage.Negative,
                    Enums.eDamage.Toxic,
                    Enums.eDamage.Psionic
                ],
                damage =>
                {
                    var damageIndex = (int)damage;
                    return (
                        Math.Max(0, GetDefense(damageIndex)),
                        45f,
                        $"{FormatPercentValue(GetDefense(damageIndex))} {damageNames[damageIndex]} defense");
                },
                FormatPercentValue,
                45f);

            if (!DatabaseAPI.RealmUsesToxicDef())
            {
                defenseLeft = defenseLeft.Where(metric => metric.Label != nameof(Enums.eDamage.Toxic)).ToList();
            }

            var defenseRight = BuildBarMetrics(
                [
                    Enums.eDamage.Fire,
                    Enums.eDamage.Cold,
                    Enums.eDamage.Melee,
                    Enums.eDamage.Ranged,
                    Enums.eDamage.AoE
                ],
                damage =>
                {
                    var damageIndex = (int)damage;
                    return (
                        Math.Max(0, GetDefense(damageIndex)),
                        45f,
                        $"{FormatPercentValue(GetDefense(damageIndex))} {damageNames[damageIndex]} defense");
                },
                FormatPercentValue,
                45f);

            var resistanceLeft = BuildBarMetrics(
                [
                    Enums.eDamage.Smashing,
                    Enums.eDamage.Lethal,
                    Enums.eDamage.Energy,
                    Enums.eDamage.Negative,
                    Enums.eDamage.Toxic
                ],
                damage =>
                {
                    var damageIndex = (int)damage;
                    var uncapped = Math.Max(0, GetResistance(damageIndex, true));
                    var capped = Math.Max(0, GetResistance(damageIndex, false));
                    var tooltip = totalsCapped.Res[damageIndex] < totals.Res[damageIndex]
                        ? $"{FormatPercentValue(uncapped)} {damageNames[damageIndex]} resistance capped at {FormatPercentValue(capped)}"
                        : $"{FormatPercentValue(uncapped)} {damageNames[damageIndex]} resistance. (cap: {FormatPercentValue(resistanceCapValue, 0)})";
                    return (capped, resistanceCapValue, tooltip);
                },
                FormatPercentValue,
                resistanceCapValue);

            var resistanceRight = BuildBarMetrics(
                [
                    Enums.eDamage.Psionic,
                    Enums.eDamage.Fire,
                    Enums.eDamage.Cold
                ],
                damage =>
                {
                    var damageIndex = (int)damage;
                    var uncapped = Math.Max(0, GetResistance(damageIndex, true));
                    var capped = Math.Max(0, GetResistance(damageIndex, false));
                    var tooltip = totalsCapped.Res[damageIndex] < totals.Res[damageIndex]
                        ? $"{FormatPercentValue(uncapped)} {damageNames[damageIndex]} resistance capped at {FormatPercentValue(capped)}"
                        : $"{FormatPercentValue(uncapped)} {damageNames[damageIndex]} resistance. (cap: {FormatPercentValue(resistanceCapValue, 0)})";
                    return (capped, resistanceCapValue, tooltip);
                },
                FormatPercentValue,
                resistanceCapValue);

            _defenseSection.MetaText = MidsContext.Config?.Inc.DisablePvE == true
                ? "PvP rules"
                : "softcap: 45%";
            _defenseSection.FooterText = MidsContext.Config?.Inc.DisablePvE == true
                ? string.Empty
                : "Incarnate Trials: enemies effectively gain +14% ToHit, raising the defense softcap to 59%.";
            _defenseSection.AccessibleDescription = MidsContext.Config?.Inc.DisablePvE == true
                ? "Defense follows the selected PvP calculation rules."
                : "Standard PvE defense soft cap: 45%. Incarnate Trials have an effective +14% enemy ToHit, making 59% the corresponding benchmark. Other enemy buffs and debuffs can change the effective threshold.";
            _resistanceSection.MetaText = $"cap: {FormatPercentValue(resistanceCapValue, 0)}";
            if (_totalsContextStrip != null)
            {
                _totalsContextStrip.ArchetypeText = MidsContext.Character.Archetype?.DisplayName ?? string.Empty;
            }

            _defenseBarListLeft.ScaleMax = 100f;
            _defenseBarListRight.ScaleMax = 100f;
            _resistanceBarListLeft.ScaleMax = 100f;
            _resistanceBarListRight.ScaleMax = 100f;
            _defenseBarListLeft.SetMetrics(defenseLeft);
            _defenseBarListRight.SetMetrics(defenseRight);
            _resistanceBarListLeft.SetMetrics(resistanceLeft);
            _resistanceBarListRight.SetMetrics(resistanceRight);
            var recovery = MidsContext.Character.DisplayStats.EnduranceRecoveryPercentage(false);
            var regeneration = MidsContext.Character.DisplayStats.HealthRegenPercent(false);
            var recoveryTooltip = $"Time to recover from 0–100% endurance: {DisplayValueFormatter.FormatSeconds(MidsContext.Character.DisplayStats.EnduranceTimeToFull)}s.\r\nEndurance recovered: {DisplayValueFormatter.FormatRate(GetRecoveryNumeric())}/s.";
            var regenerationTooltip = $"Time to regenerate from 0–100% health: {DisplayValueFormatter.FormatSeconds(MidsContext.Character.DisplayStats.HealthRegenTimeToFull)}s.\r\nHealth regenerated: {FormatPercentValue(MidsContext.Character.DisplayStats.HealthRegenHealthPerSec)} per second.";
            _coreMiscGrid.SetMetrics(
            [
                new TotalsValueMetric("Global Recharge", FormatSignedPercentValue(GetBuffHaste() - 100, 0), "This value changes the recharge rate of your powers.", default, DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Recharge, CurrentTheme)),
                new TotalsValueMetric("Recovery", $"{FormatPercentValue(recovery, 1)} ({DisplayValueFormatter.FormatRate(GetRecoveryNumeric())}/s)", recoveryTooltip, default, DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Endurance, CurrentTheme)),
                new TotalsValueMetric("Regeneration", FormatPercentValue(regeneration, 1), regenerationTooltip, default, DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Healing, CurrentTheme)),
                new TotalsValueMetric("End Drain", $"{DisplayValueFormatter.FormatRate(GetEndUsage())}/s", endDrainTooltip, default, DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Endurance, CurrentTheme)),
                new TotalsValueMetric("To Hit", FormatPercentValue(GetBuffToHit(), 0), "This effect is increasing the accuracy of all powers on this actor.", default, DataViewSemanticColors.Resolve(DataViewSemanticColorRole.ToHit, CurrentTheme)),
                new TotalsValueMetric("End Reduction", FormatPercentValue(GetBuffEndRdx(), 0), "The end cost of all powers on this actor is being reduced by this effect.\r\nThis is applied like an end-reduction enhancement.", default, DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Endurance, CurrentTheme)),
                new TotalsValueMetric("Accuracy", FormatSignedPercentValue(GetBuffAccuracy(), 0), "This effect is increasing the accuracy scale of this actor's powers.", default, DataViewSemanticColors.Resolve(DataViewSemanticColorRole.ToHit, CurrentTheme)),
                new TotalsValueMetric("Damage Buff", FormatSignedPercentValue(GetBuffDamage() - 100, 0), "This effect is modifying the outgoing damage of this actor's attack powers.", default, DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Damage, CurrentTheme))
            ]);

            LayoutTotalsSections();

            static float NormalizePercentValue(float value)
            {
                // Database providers historically expose class caps either as a
                // fraction (0.9) or percentage points (90). The UI uses points.
                return Math.Abs(value) <= 1.5f ? value * 100f : value;
            }

            List<TotalsBarMetric> BuildBarMetrics(
                IReadOnlyList<Enums.eDamage> damages,
                Func<Enums.eDamage, (float value, float marker, string tooltip)> getter,
                Func<float, int, string> formatter,
                float defaultMarker)
            {
                var list = new List<TotalsBarMetric>(damages.Count);
                foreach (var damage in damages)
                {
                    var (value, marker, tooltip) = getter(damage);
                    list.Add(new TotalsBarMetric(
                        GetDamageDisplayName(damage),
                        formatter(value, 1),
                        value,
                        marker <= 0 ? defaultMarker : marker,
                        tooltip,
                        default,
                        Color.Empty));
                }

                return list;
            }
        }

        private static string GetDamageDisplayName(Enums.eDamage damage) => damage switch
        {
            Enums.eDamage.AoE => "AoE",
            _ => damage.ToString()
        };

        public void FlipStage(int Index, int Enh1, int Enh2, float State, int PowerID, Enums.eEnhGrade Grade1, Enums.eEnhGrade Grade2)
        {
            if (pBase == null)
            {
                if (_selectedTabIndex == 3)
                {
                    title.Text = string.Empty;
                }

                subTitle.Text = string.Empty;
                ClearEnhancementPanels();
                enhDataList.Clear(true);
                _enhancementValuesPanel.SetItems(Array.Empty<PairedListEx.Item>());
                return;
            }

            EnsureFlipBuffer();
            if (bxFlip?.Graphics == null)
            {
                return;
            }

            using var solidBrush2 = new SolidBrush(Color.FromArgb(160, 0, 0, 0));
            if (!MatchesDisplayedPower(PowerID))
            {
                return;
            }

            var palette = EnhancementSlotPanelPaletteResolver.Resolve(CurrentTheme);
            using var activeFill = new SolidBrush(palette.ActiveFill);
            using var alternateFill = new SolidBrush(palette.AlternateFill);
            var rectangle1 = GetEnhancementSlotBufferBounds(Index, alternate: false);
            var activePanelRect = GetEnhancementSlotPanelBounds(Index, alternate: false);
            bxFlip.Graphics.FillRectangle(activeFill, rectangle1);
            var scaledWidth = Math.Max(1, (int)Math.Round(rectangle1.Width * State));
            var rectangle2 = new Rectangle(
                rectangle1.X + (rectangle1.Width - scaledWidth) / 2,
                rectangle1.Y,
                scaledWidth,
                rectangle1.Height);
            Graphics graphics;
            if (Enh1 > -1)
            {
                graphics = bxFlip.Graphics;
                AssetManager.DrawFlippingEnhancement(graphics, rectangle1, State,
                    DatabaseAPI.Database.Enhancements[Enh1].ImageIdx,
                    AssetManager.ToGfxGrade(DatabaseAPI.Database.Enhancements[Enh1].TypeID, Grade1));
            }
            else
            {
                EnhSelectorFrameRenderer.DrawEmptyEnhancementSocket(bxFlip.Graphics, rectangle2,
                    (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).PowerSlot);
            }

            pnlEnhActive.Invalidate(activePanelRect);
            rectangle1 = GetEnhancementSlotBufferBounds(Index, alternate: true);
            var alternatePanelRect = GetEnhancementSlotPanelBounds(Index, alternate: true);
            bxFlip.Graphics.FillRectangle(alternateFill, rectangle1);
            scaledWidth = Math.Max(1, (int)Math.Round(rectangle1.Width * State));
            rectangle2 = new Rectangle(
                rectangle1.X + (rectangle1.Width - scaledWidth) / 2,
                rectangle1.Y,
                scaledWidth,
                rectangle1.Height);
            if (Enh2 > -1)
            {
                graphics = bxFlip.Graphics;
                AssetManager.DrawFlippingEnhancement(graphics, rectangle1, State,
                    DatabaseAPI.Database.Enhancements[Enh2].ImageIdx,
                    AssetManager.ToGfxGrade(DatabaseAPI.Database.Enhancements[Enh2].TypeID, Grade2));
            }
            else
            {
                EnhSelectorFrameRenderer.DrawEmptyEnhancementSocket(bxFlip.Graphics, rectangle2,
                    (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).PowerSlot);
            }

            rectangle2.Inflate(2, 2);
            bxFlip.Graphics.FillEllipse(solidBrush2, rectangle2);
            pnlEnhInactive.Invalidate(alternatePanelRect);
        }

        public void SetGraphType(Enums.MDmgGraphType graphType, Enums.MDmgDisplayStyle graphStyle)
        {
            // Retained for the existing host contract. The approved outcome view is
            // intentionally independent of the legacy damage-graph preference.
            infoOutcomeDisplay.Invalidate();
            UpdateInfoDescriptionLayout();
        }

        #endregion

        #region Private Methods

        private void DvPages_SelectedIndexChanged(object? sender, int pageIndex)
        {
            // Reflect FormPages selection into header state and raise external event
            if (pageIndex < 0 || pageIndex >= _allTabs.Length)
                return;

            if (_selectedTabIndex != pageIndex)
            {
                _selectedTabIndex = pageIndex;
                headerPanel.Invalidate();
                TabChanged?.Invoke(this, pageIndex);
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();

            if (bounds.Width <= 0 || bounds.Height <= 0)
                return path; // empty, safe

            // Clamp radius to fit within the rectangle
            int r = Math.Max(0, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2));
            if (r == 0)
            {
                path.AddRectangle(bounds);
                path.CloseFigure();
                return path;
            }

            int d = r * 2;

            // careful with Right/Bottom – subtract diameter to avoid negative sizes
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static string FormatActorClassName(string className)
        {
            return string.IsNullOrWhiteSpace(className)
                ? "Actor"
                : className.Replace('_', ' ').Trim();
        }

        private static PairedListEx.Item BuildEdItem(int index, float[] value, Enums.eSchedule[] schedule, string name, float[] afterEd)
        {
            var flag1 = value[index] > (double)DatabaseAPI.Database.MultED[(int)schedule[index]][0];
            var flag2 = value[index] > (double)DatabaseAPI.Database.MultED[(int)schedule[index]][1];
            var iSpecialCase = value[index] > (double)DatabaseAPI.Database.MultED[(int)schedule[index]][2];
            PairedListEx.Item itemPair;
            if (value[index] < 0)
            {
                itemPair = new PairedListEx.Item(string.Empty, string.Empty, false, false, false, string.Empty);
            }
            else
            {
                var iName = $"{name}:";
                var num1 = value[index] * 100f;
                var num2 = Enhancement.ApplyED(schedule[index], value[index]) * 100f;
                var num3 = num2 + afterEd[index] * 100f;
                var num4 = (float)Math.Round(num1 - (double)num2, 3);

                var str1 = $"{DisplayValueFormatter.FormatPercentValue(num1, 2)} %";
                var str2 = $"{DisplayValueFormatter.FormatPercentValue(num4, 2)} %";
                var str3 = $"{DisplayValueFormatter.FormatPercentValue(num3, 2)} %";
                var str4 = $"Total Effect: {DisplayValueFormatter.FormatPercentValue(num1 + afterEd[index] * 100, 2)}%\r\nWith ED Applied: {str3}\r\n\r\n";
                string iValue;
                string iTip;
                if (num4 > 0)
                {
                    iValue = $"{str3} (Pre-ED: {DisplayValueFormatter.FormatPercentValue(num1 + afterEd[index] * 100, 2)}%)";
                    if (afterEd[index] > 0)
                    {
                        str4 += $"Amount from pre-ED sources: {str1}\r\n";
                    }

                    iTip = $"{str4} ED reduction: {str2} ({DisplayValueFormatter.FormatPercentValue(num4 / (double)num1 * 100, 2)}% of total)\r\n";
                    if (iSpecialCase)
                    {
                        iTip = $"{iTip} The highest level of ED reduction is being applied.\r\nThreshold: {DisplayValueFormatter.FormatPercentValue(DatabaseAPI.Database.MultED[(int)schedule[index]][2] * 100, 2)} %\r\n";
                    }
                    else if (flag2)
                    {
                        iTip = $"{iTip} The middle level of ED reduction is being applied.\r\nThreshold: {DisplayValueFormatter.FormatPercentValue(DatabaseAPI.Database.MultED[(int)schedule[index]][1] * 100, 2)} %\r\n";
                    }
                    else if (flag1)
                    {
                        iTip = $"{iTip} The lowest level of ED reduction is being applied.\r\nThreshold: {DisplayValueFormatter.FormatPercentValue(DatabaseAPI.Database.MultED[(int)schedule[index]][0] * 100, 2)} %\r\n";
                    }

                    if (afterEd[index] > 0)
                    {
                        iTip = $"{iTip} Amount from post-ED sources: {DisplayValueFormatter.FormatPercentValue(afterEd[index] * 100, 2)} %\r\n";
                    }
                }
                else
                {
                    iValue = str3;
                    if (afterEd[index] > 0)
                    {
                        str4 = $"{str4} Amount from post-ED sources: {DisplayValueFormatter.FormatPercentValue(afterEd[index] * 100, 2)} %\r\n";
                    }

                    iTip = $"{str4}This effect has not been affected by ED.\r\n";
                }

                itemPair = new PairedListEx.Item(iName, iValue, flag2 & !iSpecialCase, flag1 & !flag2, iSpecialCase, iTip);
            }

            return itemPair;
        }

        private void DisplayEdFigures()
        {
            if (pBase == null)
            {
                if (_selectedTabIndex == 3)
                {
                    title.Text = string.Empty;
                }

                subTitle.Text = string.Empty;
                enhDataList.Clear(true);
                _enhancementValuesPanel.SetItems(Array.Empty<PairedListEx.Item>());
                ClearEnhancementPanels();
                RefreshSelectedEnhancementPresentation();
                return;
            }

            title.Text = pBase.Level > 0
                ? $"[{(rootPowerBase?.Level ?? pBase.Level)}] {pBase.DisplayName}"
                : pBase.DisplayName;
            enhDataList.Clear();
            if (MidsContext.Character == null)
            {
                if (_selectedTabIndex == 3)
                {
                    title.Text = string.Empty;
                }

                subTitle.Text = string.Empty;
                ClearEnhancementPanels();
                enhDataList.Redraw();
                _enhancementValuesPanel.SetItems(Array.Empty<PairedListEx.Item>());
                RefreshSelectedEnhancementPresentation();

                return;
            }

            var buildHistoryIdx = ResolveDisplayedBuildHistoryIndex(allowPowerLookup: false);
            if (buildHistoryIdx < 0)
            {
                if (_selectedTabIndex == 3)
                {
                    title.Text = string.Empty;
                }

                subTitle.Text = string.Empty;
                ClearEnhancementPanels();
                enhDataList.Redraw();
                _enhancementValuesPanel.SetItems(Array.Empty<PairedListEx.Item>());
                RefreshSelectedEnhancementPresentation();

                return;
            }

            var eEnhs = Enum.GetValues(typeof(Enums.eEnhance)).Length;
            var buffs = new float[eEnhs];
            var debuffs = new float[eEnhs];
            var buffDebuffs = new float[eEnhs];
            var buffsSchedule = new Enums.eSchedule[eEnhs];
            var debuffsSchedule = new Enums.eSchedule[eEnhs];
            var buffsDebuffsSchedule = new Enums.eSchedule[eEnhs];
            var buffsAfterEd = new float[eEnhs];
            var debuffsAfterEd = new float[eEnhs];
            var buffsDebuffsAfterEd = new float[eEnhs];
            var mezBuffs = new float[Enum.GetValues(typeof(Enums.eMez)).Length];
            var mezSchedule = new Enums.eSchedule[mezBuffs.Length];
            var mezAfterED = new float[mezBuffs.Length];

            Array.Fill(buffs, 0);
            Array.Fill(debuffs, 0);
            Array.Fill(buffDebuffs, 0);
            Array.Fill(mezBuffs, 0);

            for (var i = 0; i < buffs.Length; i++)
            {
                buffsSchedule[i] = Enhancement.GetSchedule((Enums.eEnhance)i);
                debuffsSchedule[i] = buffsSchedule[i];
                buffsDebuffsSchedule[i] = buffsSchedule[i];
            }

            debuffsSchedule[(int)Enums.eEnhance.Defense] = Enums.eSchedule.A; // 3
            for (var tSub = 0; tSub < mezBuffs.Length; tSub++)
            {
                mezSchedule[tSub] = Enhancement.GetSchedule(Enums.eEnhance.Mez, tSub);
            }

            var buildPower = MidsContext.Character.CurrentBuild.Powers[buildHistoryIdx];
            subTitle.Text = "Enhancement Values and ED";

            for (var i = 0; i < buildPower?.SlotCount; i++)
            {
                var slot = buildPower.Slots[i];
                if (slot.Enhancement.Enh <= -1)
                {
                    continue;
                }

                var slotEnh = slot.Enhancement.Enh;
                if (slotEnh < 0 || slotEnh >= DatabaseAPI.Database.Enhancements.Length)
                {
                    continue;
                }

                var seenEffects = new HashSet<(int Attribute, int SubAttribute, Enums.eBuffDebuff BuffMode)>();
                for (var se = 0; se < DatabaseAPI.Database.Enhancements[slotEnh].Effect.Length; se++)
                {
                    var effect = DatabaseAPI.Database.Enhancements[slotEnh].Effect;
                    if (effect[se].Mode != Enums.eEffMode.Enhancement)
                    {
                        continue;
                    }

                    if (!seenEffects.Add((effect[se].Enhance.ID, effect[se].Enhance.SubID, effect[se].BuffMode)))
                    {
                        continue;
                    }

                    var enhancementType = effect[se].Enhance.ID;
                    if (enhancementType < 0 || enhancementType >= eEnhs)
                    {
                        continue;
                    }

                    if (enhancementType == (int)Enums.eEnhance.Mez)
                    {
                        var mezType = effect[se].Enhance.SubID;
                        if (mezType < 0 || mezType >= mezBuffs.Length)
                        {
                            continue;
                        }

                        var sign = effect[se].BuffMode == Enums.eBuffDebuff.DeBuffOnly ? -1f : 1f;
                        mezBuffs[mezType] += slot.Enhancement.GetEnhancementEffect(Enums.eEnhance.Mez, mezType, sign);
                    }
                    else
                    {
                        switch (DatabaseAPI.Database.Enhancements[slotEnh].Effect[se].BuffMode)
                        {
                            case Enums.eBuffDebuff.BuffOnly:
                                buffs[effect[se].Enhance.ID] += slot.Enhancement.GetEnhancementEffect((Enums.eEnhance)effect[se].Enhance.ID, -1, 1);
                                break;

                            case Enums.eBuffDebuff.DeBuffOnly:
                                if (effect[se].Enhance.ID is not 6 and not 11 and not 19)
                                {
                                    debuffs[effect[se].Enhance.ID] += slot.Enhancement.GetEnhancementEffect((Enums.eEnhance)effect[se].Enhance.ID, -1, -1);
                                }

                                break;
                            default:
                                buffDebuffs[effect[se].Enhance.ID] += slot.Enhancement.GetEnhancementEffect((Enums.eEnhance)effect[se].Enhance.ID, -1, 1);
                                break;
                        }
                    }
                }
            }

            foreach (var p in MidsContext.Character.CurrentBuild.Powers)
            {
                if (p == null)
                {
                    continue;
                }

                if (!p.StatInclude)
                {
                    continue;
                }

                IPower power1 = PlannerEffectResolver.ResolvePower(new Power(p.Power), new PlannerEffectResolutionContext
                {
                    AbsorbPetEffects = true
                }).ResolvedPower;
                foreach (var effect in power1.Effects)
                {
                    if (power1.PowerType != Enums.ePowerType.GlobalBoost & (!effect.Absorbed_Effect | effect.Absorbed_PowerType != Enums.ePowerType.GlobalBoost))
                    {
                        continue;
                    }

                    if (effect.Absorbed_Effect & effect.Absorbed_Power_nID > -1)
                    {
                        power1 = DatabaseAPI.Database.Power[effect.Absorbed_Power_nID];
                    }

                    var eBuffDebuff = Enums.eBuffDebuff.Any;
                    var flag = false;
                    if (MidsContext.Character.CurrentBuild.Powers[buildHistoryIdx] == null)
                    {
                        continue;
                    }

                    foreach (var b in buildPower.Power.BoostsAllowed)
                    {
                        if (power1 != null && power1.BoostsAllowed.Any(e => b == e))
                        {
                            if (b.Contains("Buff"))
                            {
                                eBuffDebuff = Enums.eBuffDebuff.BuffOnly;
                            }

                            if (b.Contains("Debuff"))
                            {
                                eBuffDebuff = Enums.eBuffDebuff.DeBuffOnly;
                            }

                            flag = true;
                        }

                        if (flag)
                        {
                            break;
                        }
                    }

                    if (!flag)
                    {
                        continue;
                    }

                    switch (effect.EffectType)
                    {
                        case Enums.eEffectType.Enhancement:
                            switch (effect.ETModifies)
                            {
                                case Enums.eEffectType.Defense:
                                    if (effect.DamageType == Enums.eDamage.Smashing)
                                    {
                                        if (effect.IgnoreED)
                                        {
                                            switch (eBuffDebuff)
                                            {
                                                case Enums.eBuffDebuff.BuffOnly:
                                                    buffsAfterEd[(int)Enums.eEnhance.Defense] += effect.BuffedMag; // 3
                                                    break;

                                                case Enums.eBuffDebuff.DeBuffOnly:
                                                    debuffsAfterEd[(int)Enums.eEnhance.Defense] += effect.BuffedMag;
                                                    break;

                                                default:
                                                    buffsDebuffsAfterEd[(int)Enums.eEnhance.Defense] += effect.BuffedMag;
                                                    break;
                                            }
                                        }
                                        else
                                        {
                                            switch (eBuffDebuff)
                                            {
                                                case Enums.eBuffDebuff.BuffOnly:
                                                    buffs[(int)Enums.eEnhance.Defense] += effect.BuffedMag; // 3
                                                    break;

                                                case Enums.eBuffDebuff.DeBuffOnly:
                                                    debuffs[(int)Enums.eEnhance.Defense] += effect.BuffedMag;
                                                    break;

                                                default:
                                                    buffDebuffs[(int)Enums.eEnhance.Defense] += effect.BuffedMag;
                                                    break;
                                            }
                                        }
                                    }

                                    break;
                                case Enums.eEffectType.Mez:
                                    if (effect.IgnoreED)
                                    {
                                        mezAfterED[(int)effect.MezType] += effect.BuffedMag;
                                        break;
                                    }

                                    mezBuffs[(int)effect.MezType] += effect.BuffedMag;
                                    break;

                                default:
                                    var rechargeBuffIndex = effect.ETModifies != Enums.eEffectType.RechargeTime
                                        ? Convert.ToInt32(Enum.Parse(typeof(Enums.eEnhance), effect.ETModifies.ToString()))
                                        : (int)Enums.eEnhance.RechargeTime; // 14
                                    if (effect.IgnoreED)
                                    {
                                        buffsDebuffsAfterEd[rechargeBuffIndex] += effect.BuffedMag;
                                        break;
                                    }

                                    buffDebuffs[rechargeBuffIndex] += effect.BuffedMag;
                                    break;
                            }

                            break;
                        default:
                            {
                                if (effect.EffectType == Enums.eEffectType.DamageBuff & effect.DamageType == Enums.eDamage.Smashing)
                                {
                                    switch (effect.IgnoreED)
                                    {
                                        case true:
                                            {
                                                foreach (var b in power1?.BoostsAllowed)
                                                {
                                                    if (b.StartsWith("Res_Damage"))
                                                    {
                                                        buffsDebuffsAfterEd[(int)Enums.eEnhance.Resistance] += effect.BuffedMag; // 18
                                                        break;
                                                    }

                                                    if (!b.StartsWith("Damage"))
                                                    {
                                                        continue;
                                                    }

                                                    buffsDebuffsAfterEd[(int)Enums.eEnhance.Damage] += effect.BuffedMag; // 2
                                                    break;
                                                }

                                                break;
                                            }
                                        default:
                                            {
                                                foreach (var b in power1?.BoostsAllowed)
                                                {
                                                    if (b.StartsWith("Res_Damage"))
                                                    {
                                                        buffDebuffs[(int)Enums.eEnhance.Resistance] += effect.BuffedMag;
                                                        break;
                                                    }

                                                    if (!b.StartsWith("Damage"))
                                                    {
                                                        continue;
                                                    }

                                                    buffDebuffs[(int)Enums.eEnhance.Damage] += effect.BuffedMag;
                                                    break;
                                                }

                                                break;
                                            }
                                    }
                                }

                                break;
                            }
                    }
                }
            }

            var zeroedEnhanceBuffs = new[]
            {
                Enums.eEnhance.HitPoints, Enums.eEnhance.Regeneration, Enums.eEnhance.Recovery // 8, 16, 17
            }.Cast<int>();

            foreach (var buff in zeroedEnhanceBuffs)
            {
                buffs[buff] = 0;
                debuffs[buff] = 0;
                buffDebuffs[buff] = 0;
            }

            var liBuffsDebuffs = new List<List<PairedListEx.Item>>
            {
                new(),
                new(),
                new()
            };

            for (var i = 0; i < buffs.Length; i++)
            {
                var enhancementName = EnhancementDisplayNameFormatter.Format((Enums.eEnhance)i);
                if (buffs[i] > 0)
                {
                    liBuffsDebuffs[0].Add(BuildEdItem(i, buffs, buffsSchedule, enhancementName, buffsAfterEd));
                }

                if (debuffs[i] > 0)
                {
                    liBuffsDebuffs[1].Add(BuildEdItem(i, debuffs, debuffsSchedule, $"{enhancementName} Debuff", debuffsAfterEd));
                }

                if (buffDebuffs[i] > 0)
                {
                    liBuffsDebuffs[2].Add(BuildEdItem(i, buffDebuffs, buffsDebuffsSchedule, enhancementName, buffsDebuffsAfterEd));
                }
            }

            for (var mezType = 1; mezType < mezBuffs.Length; mezType++)
            {
                if (mezBuffs[mezType] <= 0) continue;
                var mez = (Enums.eMez)mezType;
                var unit = mez is Enums.eMez.Knockback or Enums.eMez.Knockup ? "magnitude" : "duration";
                liBuffsDebuffs[0].Add(BuildEdItem(mezType, mezBuffs, mezSchedule,
                    $"{mez} {unit}", mezAfterED));
            }

            for (var i = 0; i < liBuffsDebuffs.Count; i++)
            {
                if (liBuffsDebuffs[i].Count <= 0)
                {
                    continue;
                }

                var slowIdx = liBuffsDebuffs[i].TryFindIndex(e => e.Name is "Slow:");
                if (slowIdx >= 0 & slowIdx <= liBuffsDebuffs.Count)
                {
                    var slowValue = liBuffsDebuffs[i][slowIdx].Value;
                    liBuffsDebuffs[i] = liBuffsDebuffs[i]
                        .Where(e => !(e.Name is "SpeedFlying:" or "SpeedJumping:" or "SpeedRunning:" & (e.Value != null && e.Value == slowValue)))
                        .ToList();
                }

                for (var j = 0; j < liBuffsDebuffs[i].Count; j++)
                {
                    enhDataList.AddItem(liBuffsDebuffs[i][j]);
                    if (enhDataList.IsSpecialColor())
                    {
                        enhDataList.SetUnique();
                    }
                }
            }

            if (enhDataList.ItemCount == 0)
            {
                enhDataList.AddItem(new PairedListEx.Item("Local bonuses:", "None"));
            }

            enhDataList.Redraw();
            _enhancementValuesPanel.SetItems(enhDataList.Items);
            DisplayFlippedEnhancements();
            RefreshSelectedEnhancementPresentation();
            LayoutEnhancementPage();
        }

        private static bool HasEnhancementCarrier(IPower p, Enums.eEffectType modifies)
        {
            if (p?.Effects == null || p.Effects.Length == 0) return false;
            for (int i = 0; i < p.Effects.Length; i++)
                if (p.Effects[i].EffectType == Enums.eEffectType.Enhancement &&
                    p.Effects[i].ETModifies == modifies)
                    return true;
            return false;
        }

        private static bool HasSlottedEnhancements(PowerEntry? power)
        {
            if (power?.Slots == null)
            {
                return false;
            }

            for (var i = 0; i < power.SlotCount; i++)
            {
                if (power.Slots[i].Enhancement.Enh > -1 || power.Slots[i].FlippedEnhancement.Enh > -1)
                {
                    return true;
                }
            }

            return false;
        }

        private static (bool HasAny, bool HasNonProc, bool HasProc) GetActiveSlotDamageComposition(PowerEntry? power)
        {
            if (power?.Slots == null)
            {
                return (false, false, false);
            }

            var hasAny = false;
            var hasNonProc = false;
            var hasProc = false;

            for (var i = 0; i < power.SlotCount; i++)
            {
                var enhancementId = power.Slots[i].Enhancement.Enh;
                if (enhancementId <= -1)
                {
                    continue;
                }

                hasAny = true;

                var enhancement = DatabaseAPI.Database.Enhancements[enhancementId];
                if (EnhancementProcRules.IsProcToggleEligible(enhancement))
                {
                    hasProc = true;
                }
                else
                {
                    hasNonProc = true;
                }
            }

            return (hasAny, hasNonProc, hasProc);
        }

        private PowerEntry? GetDisplayedBuildPowerEntry()
        {
            var build = MidsContext.Character?.CurrentBuild;
            if (build == null)
            {
                return null;
            }

            var historyIndex = ResolveDisplayedBuildHistoryIndex();
            if (historyIndex < 0 || historyIndex >= build.Powers.Count)
            {
                return null;
            }

            return build.Powers[historyIndex];
        }

        private IPower? GetDisplayedScenarioPower()
        {
            var build = MidsContext.Character?.CurrentBuild;
            if (pBase == null || build == null || HistoryIDX < 0 || HistoryIDX >= build.Powers.Count)
                return null;

            // A redirect changes the power used to calculate effects, not the
            // build entry that owns the planner inputs and the editable slider.
            var authoredPower = rootPowerBase ?? pBase;
            return string.Equals(build.Powers[HistoryIDX]?.Power?.FullName, authoredPower.FullName,
                StringComparison.OrdinalIgnoreCase)
                ? authoredPower
                : null;
        }

        private bool IsPlannerInputActiveForDisplay(IPower authoredPower, string inputKey)
        {
            if (pEnh == null) return true;

            var bindings = PowerEntry.GetPlannerInputBindings(authoredPower, inputKey);
            if (bindings.Count == 0 || bindings.Any(binding => binding.Kind is not
                    ("repeat-source-count" or "source-presence-count" or "expression-variable")))
                return true;

            var boundEffects = pEnh.Effects.Where(effect => bindings.Any(binding =>
                PowerEntry.BindingMatchesSource(binding.PowerKey, binding.SourceSelector,
                    effect.OmniSource))).ToArray();
            if (boundEffects.Length == 0) return true;

            // A target or team condition can be changed by the slider itself.
            // Only a false, independent Combat Context condition can make the
            // input inert for this displayed scenario.
            return boundEffects.Any(effect => !IsBlockedByCombatContext(effect));
        }

        private static bool IsBlockedByCombatContext(IEffect effect)
        {
            var conditions = effect.AdvancedConditions;
            if (conditions is not { Rows.Count: > 0 } ||
                conditions.Rows.Skip(1).Any(row => row.Link == AdvancedConditionLink.Or))
                return false;

            var build = MidsContext.Character?.CurrentBuild;
            var combatContext = build?.CombatContextState?.CombatContextSettings;
            var isPvp = MidsContext.Config?.Inc.DisablePvE == true;
            return conditions.Rows
                .Where(row => row.Kind == AdvancedConditionKind.CombatSetting &&
                              row.EvaluationMode == AdvancedConditionEvaluationMode.BuildEvaluated)
                .Any(row => AdvancedConditionEvaluator.TryEvaluateForPlannerScenario(
                    effect, new AdvancedConditionSet { Rows = [row] }, build,
                    combatContext, isPvp, out var active) && !active);
        }

        private int ResolveDisplayedBuildHistoryIndex(bool allowPowerLookup = true)
        {
            var build = MidsContext.Character?.CurrentBuild;
            if (build == null)
            {
                return -1;
            }

            if (HistoryIDX >= 0 && HistoryIDX < build.Powers.Count && build.Powers[HistoryIDX] != null)
            {
                return HistoryIDX;
            }

            if (!allowPowerLookup)
            {
                return -1;
            }

            var powerBase = rootPowerBase ?? pBase;
            return powerBase == null ? -1 : build.FindInToonHistory(powerBase.PowerIndex);
        }

        private bool MatchesDisplayedPower(int powerId)
        {
            if (powerId < 0)
            {
                return false;
            }

            if (pBase?.PowerIndex == powerId || rootPowerBase?.PowerIndex == powerId)
            {
                return true;
            }

            var build = MidsContext.Character?.CurrentBuild;
            var historyIdx = ResolveDisplayedBuildHistoryIndex();
            return build != null &&
                   historyIdx >= 0 &&
                   historyIdx < build.Powers.Count &&
                   build.Powers[historyIdx]?.NIDPower == powerId;
        }

        private List<PowerStatsGrid.Row> BuildCanonicalStatRows(IPower pBase, IPower pEnh)
        {
            const double eps = 1e-6;
            var rows = new List<PowerStatsGrid.Row>();
            bool isToggle = pBase.PowerType == Enums.ePowerType.Toggle;
            bool isAuto = pBase.PowerType == Enums.ePowerType.Auto_;

            // --- Shape: Arc/Radius + Range ---
            if (pBase.Arc > eps)
            {
                rows.Add(new PowerStatsGrid.Row(
                    "Arc",
                    pBase.Arc,
                    pEnh.Arc,
                    "°",
                    higherIsBetter: false,
                    tooltip: EnhancementPolicyAxes.GetStatPolicyTooltip(pBase, "Arc")));
                if (pBase.Range > eps || pEnh.Range > eps)
                    rows.Add(new PowerStatsGrid.Row(
                        "Range",
                        pBase.Range,
                        pEnh.Range,
                        "ft",
                        higherIsBetter: true,
                        tooltip: EnhancementPolicyAxes.GetStatPolicyTooltip(pBase, "Range")));
            }
            else if (pBase.Radius > eps)
            {
                rows.Add(new PowerStatsGrid.Row(
                    "Radius",
                    pBase.Radius,
                    pEnh.Radius,
                    "ft",
                    higherIsBetter: true,
                    tooltip: EnhancementPolicyAxes.GetStatPolicyTooltip(pBase, "Radius")));
                if (pBase.Range > eps || pEnh.Range > eps)
                    rows.Add(new PowerStatsGrid.Row(
                        "Range",
                        pBase.Range,
                        pEnh.Range,
                        "ft",
                        higherIsBetter: true,
                        tooltip: EnhancementPolicyAxes.GetStatPolicyTooltip(pBase, "Range")));
            }
            else if (pBase.Range > eps || pEnh.Range > eps)
            {
                rows.Add(new PowerStatsGrid.Row(
                    "Range",
                    pBase.Range,
                    pEnh.Range,
                    "ft",
                    higherIsBetter: true,
                    tooltip: EnhancementPolicyAxes.GetStatPolicyTooltip(pBase, "Range")));
            }

            // --- Timing ---
            if (!isAuto)
            {
                if (!isToggle && (pBase.CastTime > eps || pEnh.CastTime > eps))
                    rows.Add(new PowerStatsGrid.Row("Cast Time", pBase.CastTime, pEnh.CastTime, "s", higherIsBetter: false,
                        tooltip: $"CastTime: {pEnh.CastTimeBase:0.###}s\nArcana CastTime: {pEnh.ArcanaCastTime:0.###}s"));

                if (!isToggle && (pBase.InterruptTime > eps || pEnh.InterruptTime > eps))
                    rows.Add(new PowerStatsGrid.Row(
                        "Interrupt",
                        pBase.InterruptTime,
                        pEnh.InterruptTime,
                        "s",
                        higherIsBetter: false,
                        tooltip: EnhancementPolicyAxes.GetStatPolicyTooltip(pBase, "Interrupt")));

                if (isToggle && (pBase.ActivatePeriod > eps || pEnh.ActivatePeriod > eps))
                    rows.Add(new PowerStatsGrid.Row("Activate", pBase.ActivatePeriod, pEnh.ActivatePeriod, "s", higherIsBetter: false,
                        tooltip: "The effects of this toggle are applied at this interval."));
            }

            // Recharge (lower is better)
            if (pBase.RechargeTime > eps || pEnh.RechargeTime > eps)
                rows.Add(new PowerStatsGrid.Row("Recharge", pBase.RechargeTime, pEnh.RechargeTime, "s", higherIsBetter: false,
                    affectedByEd: HasEnhancementCarrier(pEnh, Enums.eEffectType.RechargeTime)));

            // Endurance cost
            if (isToggle)
            {
                if (pBase.ToggleCost > eps || pEnh.ToggleCost > eps)
                    rows.Add(new PowerStatsGrid.Row("End Cost", pBase.ToggleCost, pEnh.ToggleCost, "/s", higherIsBetter: false,
                        affectedByEd: HasEnhancementCarrier(pEnh, Enums.eEffectType.EnduranceDiscount),
                        tooltip: "Per-second endurance upkeep for a running toggle."));
            }
            else
            {
                if (pBase.EndCost > eps || pEnh.EndCost > eps)
                    rows.Add(new PowerStatsGrid.Row("End Cost", pBase.EndCost, pEnh.EndCost, "End", higherIsBetter: false,
                        affectedByEd: HasEnhancementCarrier(pEnh, Enums.eEffectType.EnduranceDiscount)));
            }

            // Accuracy (Real Numbers style multiplier, higher is better)
            double baseAcc = PowerMath.CalculateContextualBaseAccuracy(pBase.Accuracy);
            double enhAcc = pEnh.Accuracy;

            // Show Accuracy only if autohit caveats or a to-hit check is present (matches prior UI logic)
            bool requiresToHit = pBase.Effects.Any(t => t.RequiresToHitCheck);
            bool entitiesAutoHit = pBase.EntitiesAutoHit == Enums.eEntity.None ||
                pBase.Effects.Where(e => e.EffectType == Enums.eEffectType.EntCreate)
                             .SelectMany(e =>
                             {
                                 var ent = DatabaseAPI.Database.Entities.ElementAtOrDefault(e.nSummon);
                                 if (ent == null) return [];
                                 var nps = ent.GetNPowerset();
                                 if (nps.Count == 0) return [];
                                 var psidx = nps[0];
                                 var ps = DatabaseAPI.Database.Powersets.ElementAtOrDefault(psidx);
                                 return ps?.Powers ?? [];
                             })
                             .Any(p => p?.EntitiesAutoHit == Enums.eEntity.None);

            bool showAcc = entitiesAutoHit || requiresToHit || pBase.Range > 20 ||
                           pBase.I9FXPresentP(Enums.eEffectType.Mez, Enums.eMez.Taunt);

            if (showAcc && (baseAcc > eps || enhAcc > eps))
            {
                var star = (pBase.EntitiesAutoHit != Enums.eEntity.None && requiresToHit) ? "*" : "";
                var tip = $"Accuracy multiplier without other buffs (Real Numbers style): {pBase.AccuracyMult:0.00}x" +
                          (star.Length > 0 ? "\n* Autohit power with at least one effect that requires a ToHit roll." : "");
                rows.Add(new PowerStatsGrid.Row($"Accuracy (per activation){star}",
                    baseAcc, enhAcc, "", higherIsBetter: true,
                    affectedByEd: HasEnhancementCarrier(pEnh, Enums.eEffectType.Accuracy), tooltip: tip));
            }

            // Optional: Duration when discoverable (e.g., mez duration as a canonical timing stat)
            var durId = pBase.GetDurationEffectID();
            if (durId > -1 &&
                pBase.Effects[durId].Duration <= 9999 &&
                pEnh.Effects[durId].Duration <= 9999)
            {
                var d1 = pBase.Effects[durId].Duration;
                var d2 = pEnh.Effects[durId].Duration;
                if (d1 <= float.Epsilon && d2 > float.Epsilon)
                {
                    d1 = d2;
                }

                if (Math.Max(d1, d2) > float.Epsilon)
                {
                rows.Add(new PowerStatsGrid.Row("Duration", d1, d2, "s", higherIsBetter: true));
                }
            }

            return rows;
        }

        private PowerCalculationSnapshot? TryResolveDisplayedPowerCalculationSnapshot(int historyIndex)
        {
            // Picker rows use a detached build slot, so their evaluated receipt
            // carries that temporary slot index rather than UI history index -1.
            if (historyIndex < 0)
            {
                return _powerCalculationSnapshot;
            }

            if (_powerCalculationSnapshot != null && _powerCalculationSnapshot.HistoryIndex == historyIndex)
            {
                return _powerCalculationSnapshot;
            }

            var snapshots = MainModule.MidsController.Toon?.LastCalculationSnapshot?.PowerSnapshots;
            return snapshots != null && historyIndex < snapshots.Count
                ? snapshots[historyIndex]
                : null;
        }

        private void RefreshOutcomePresentation(IPower? basePower = null, IPower? enhancedPower = null)
        {
            var sourceBase = basePower ?? pBase;
            var sourceEnhanced = enhancedPower ?? pEnh ?? sourceBase;
            if (sourceBase == null || sourceEnhanced == null)
            {
                infoOutcomeDisplay.Clear();
                return;
            }

            // A picker preview remains a proposed unslotted choice even when
            // that same power is already present elsewhere in the build.
            var pickerPreview = HistoryIDX < 0 && _powerCalculationSnapshot != null;
            var historyIndex = pickerPreview ? -1 : ResolveDisplayedBuildHistoryIndex();
            var powerSnapshot = TryResolveDisplayedPowerCalculationSnapshot(historyIndex);
            var authoredPower = rootPowerBase ?? sourceBase;
            // The detached evaluation used a default proposed entry. Give the
            // HUD that same default input when choosing its primary outcome.
            var displayedEntry = pickerPreview
                ? new PowerEntry(0, authoredPower, chosen: true)
                : GetDisplayedBuildPowerEntry();
            var hasScenarioSlider = GetDisplayedScenarioPower() != null &&
                (PowerEntry.GetPlannerInputs(authoredPower).Any(input =>
                     IsPlannerInputActiveForDisplay(authoredPower, input.Key)) ||
                 sourceBase.VariableEnabled &&
                 !DatabaseSessionManager.Instance.Current.RuntimePlannerState.ContainsPayload(sourceBase));
            var presentation = PowerOutcomePresentationBuilder.Build(
                sourceBase,
                sourceEnhanced,
                powerSnapshot,
                displayedEntry,
                authoredPower,
                _displayPowersResolvedForPresentation,
                _displayCombatContext);
            infoOutcomeDisplay.Presentation = presentation;
            infoOutcomeDisplay.ScaledInfoOutcomes = PowerInfoScaledOutcomeSelector.Select(
                presentation,
                authoredPower,
                sourceEnhanced,
                hasScenarioSlider);
            infoOutcomeDisplay.ShowAllEffectsAction = true;
            LayoutScrollableInfo();
        }

        private void DisplayInfo(bool noLevel = false, int iEnhLvl = -1)
        {
            if (pBase == null)
            {
                powerStatsGrid.Clear();
                infoSDesc.Clear();
                infoLDesc.Text = string.Empty;
                UpdateInfoDescriptionLayout();
                title.Text = string.Empty;
                subTitle.Text = string.Empty;
                infoOutcomeDisplay.Clear();
                _powerIdentityHeader.Power = null;
                _powerIdentityHeader.MetadataText = string.Empty;
                return;
            }

            var enhancedPower = (pEnh == null || pEnh.PowerIndex == -1) ? pBase : pEnh;

            title.Text = !noLevel && pBase.Level > 0
                ? $"[{(rootPowerBase?.Level ?? pBase.Level)}] {pBase.DisplayName}"
                : pBase.DisplayName;
            if (iEnhLvl > -1) title.Text += $" (Slot Level {iEnhLvl + 1})";
            subTitle.Text = "Enhancement Values";

            var longInfo = Regex.Replace(pBase.DescLongFormatted.Trim().Replace("\0", ""), @"[ \t]{2,}", " ");
            var shortDescription = pBase.DescShort.Trim();
            var castDiagnostic = Mids_Reborn.Core.PlannerRulesets.PlannerEffectSourceSupport.GetCastAvailabilityDiagnostic(pBase);
            if (!string.IsNullOrEmpty(castDiagnostic)) longInfo = $"{castDiagnostic}\r\n\r\n{longInfo}";
            var sharedRechargeSummary = BuildSharedRechargeInfoSummary(pBase);
            if (!string.IsNullOrWhiteSpace(sharedRechargeSummary))
            {
                shortDescription = string.IsNullOrWhiteSpace(shortDescription)
                    ? sharedRechargeSummary
                    : $"{sharedRechargeSummary}\r\n{shortDescription}";
            }
            if (PowerEntry.TryGetSharedStackRecharge(pBase, out var stackPowerName,
                    out var maximumConsumed, out var secondsPerStack))
            {
                var stackName = DatabaseAPI.GetPowerByFullName(stackPowerName)?.DisplayName ?? stackPowerName;
                var stackSummary = $"Uses up to {maximumConsumed} {stackName} stacks to reduce " +
                                   $"base recharge by up to {maximumConsumed * secondsPerStack:0.##}s " +
                                   "before recharge bonuses. Mids holds the chosen buff steady for this snapshot; " +
                                   "using this power in game spends those stacks.";
                shortDescription = string.IsNullOrWhiteSpace(shortDescription)
                    ? stackSummary
                    : $"{stackSummary}\r\n{shortDescription}";
            }

            var canonicalStatRows = PowerCanonicalStats.BuildInfoRows(
                pBase,
                enhancedPower,
                _displayContributions,
                HistoryIDX,
                _displayCombatContext);
            infoSDesc.Rtf = RTF.FormatMarkupDocument(shortDescription, infoSDesc.Font);
            infoLDesc.Rtf = RTF.FormatMarkupDocument(longInfo, infoLDesc.Font);
            _powerIdentityHeader.Power = pBase;
            _powerIdentityHeader.TitleText = title.Text;
            _powerIdentityHeader.MetadataText = infoSDesc.Text;
            powerStatsGrid.SetRows(canonicalStatRows);
            // Visibility and measured height must be final before arranging the
            // results, including the first hover from a power without a scenario.
            SetPowerScaler();
            LayoutPowerIdentityHeader();
            UpdateInfoDescriptionLayout();

            RefreshOutcomePresentation(pBase, enhancedPower);

        }

        private void DisplayData(bool noLevel = false, int iEnhLevel = -1)
        {
            if (IsDisposed)
            {
                // Occurs when trying to load a build made for a different database
                // and auto switch
                return;
            }

            UpdateInfoDescriptionLayout();

            //lblLock.Visible = Lock & (_selectedTabIndex != 2);
            DisplayInfo(noLevel, iEnhLevel);
            DisplayEffects(noLevel, iEnhLevel);
            DisplayEdFigures();
        }

        private void DisplayEffects(bool noLevel = false, int iEnhLvl = -1)
        {
            if (pBase == null)
            {
                _effectPresentations = Array.Empty<PowerEffectGroupPresentation>();
                effectsGrid.Clear();
                _effectsCountLabel.Text = string.Empty;
                return;
            }

            var enh = pEnh ?? pBase;
            var effectBase = _effectsComparisonBase ?? pBase;
            _effectPresentations = PowerEffectPresentationBuilder.Build(
                effectBase,
                enh,
                GetDisplayedBuildPowerEntry());
            ApplyEffectScopeFilter();
        }

        private void ApplyEffectScopeFilter()
        {
            effectsGrid.SetPresentations(_effectPresentations, _effectsScopeBar.SelectedScope);
            var groupCount = effectsGrid.Groups.Count;
            _effectsCountLabel.Text = groupCount == 1 ? "1 grouped effect" : $"{groupCount} grouped effects";
        }

        private static List<int> GetRankedEffectsSafe(IPower power)
        {
            var ranked = power?.GetRankedEffects(true)?.ToList();
            if (ranked == null || ranked.Count == 0)
            {
                var n = power?.Effects?.Length ?? 0;
                ranked = Enumerable.Range(0, n).ToList();
            }
            return ranked;
        }

        private static string BuildSharedRechargeInfoSummary(IPower power)
        {
            var groups = power.RechargeGroups
                .Where(group => !string.IsNullOrWhiteSpace(group))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (groups.Length == 0)
            {
                return string.Empty;
            }

            var linkedPowers = (DatabaseAPI.Database?.Power ?? Array.Empty<IPower>())
                .Where(other => other != null &&
                                !string.Equals(other.FullName, power.FullName, StringComparison.OrdinalIgnoreCase) &&
                                other.RechargeGroups.Any(group => groups.Contains(group, StringComparer.OrdinalIgnoreCase)))
                .Select(other => other.DisplayName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Take(5)
                .ToArray();

            return linkedPowers.Length > 0
                ? $"Shared Recharge: {string.Join(", ", linkedPowers)}"
                : $"Shared Recharge Group{(groups.Length == 1 ? "" : "s")}: {string.Join(", ", groups.Select(group => group.Replace('_', ' ').Trim()))}";
        }

        private void DisplayFlippedEnhancements()
        {
            EnsureFlipBuffer();
            if (bxFlip?.Graphics == null)
            {
                return;
            }

            var palette = EnhancementSlotPanelPaletteResolver.Resolve(CurrentTheme);
            var strokeWidth = Math.Max(1, (int)Math.Round((DeviceDpi / 96f) * _uiScale));
            bxFlip.Graphics.Clear(CurrentTheme.Background);
            var activeBounds = new Rectangle(0, 0, pnlEnhActive.Width, pnlEnhActive.Height);
            var alternateBounds = new Rectangle(
                0,
                pnlEnhActive.Height,
                pnlEnhInactive.Width,
                pnlEnhInactive.Height);
            DrawEnhancementSlotCard(bxFlip.Graphics, activeBounds, palette.ActiveFill, palette.ActiveBorder, strokeWidth);
            DrawEnhancementSlotCard(bxFlip.Graphics, alternateBounds, palette.AlternateFill, palette.AlternateBorder, strokeWidth);
            _enhancementBufferGeneration++;
            _enhancementSlotPanelDiagnostics = new EnhancementSlotPanelDiagnostics(
                palette,
                activeBounds,
                alternateBounds,
                strokeWidth,
                _enhancementBufferGeneration);

            if (pBase == null)
            {
                RedrawFlip();
                return;
            }

            var build = MidsContext.Character?.CurrentBuild;
            if (build == null)
            {
                RedrawFlip();
                return;
            }

            var inToonHistory = ResolveDisplayedBuildHistoryIndex(allowPowerLookup: false);
            if (inToonHistory < 0 || build.Powers[inToonHistory] == null)
            {
                RedrawFlip();
            }
            else
            {
                using var format = new StringFormat();
                var activeSlotLeft = GetEnhancementSlotBufferBounds(0, alternate: false).Left;
                var alternateSlotLeft = GetEnhancementSlotBufferBounds(0, alternate: true).Left;
                format.Alignment = StringAlignment.Far;
                format.LineAlignment = StringAlignment.Center;
                using var activeLabelBrush = new SolidBrush(palette.ActiveLabel);
                using var alternateLabelBrush = new SolidBrush(palette.AlternateLabel);
                var compactSlotRows = pnlEnhActive.Width < ScalePx(440);
                format.Alignment = compactSlotRows ? StringAlignment.Near : StringAlignment.Far;
                bxFlip.Graphics.DrawString(
                    "Active",
                    pnlEnhActive.Font,
                    activeLabelBrush,
                    compactSlotRows
                        ? new Rectangle(ScalePx(10), activeBounds.Top + ScalePx(22), ScalePx(80), ScalePx(18))
                        : new Rectangle(-4, activeBounds.Top + ScalePx(20), activeSlotLeft, Math.Max(1, activeBounds.Height - ScalePx(20))),
                    format);
                bxFlip.Graphics.DrawString(
                    "Alternate",
                    pnlEnhInactive.Font,
                    alternateLabelBrush,
                    compactSlotRows
                        ? new Rectangle(ScalePx(10), alternateBounds.Top + ScalePx(5), ScalePx(90), ScalePx(18))
                        : new Rectangle(-4, alternateBounds.Top, alternateSlotLeft, alternateBounds.Height),
                    format);
                using var slotHeadingFont = new Font(pnlEnhActive.Font.FontFamily,
                    Math.Max(8f, pnlEnhActive.Font.Size - .2f), FontStyle.Bold);
                bxFlip.Graphics.DrawString("SLOTTING", slotHeadingFont, activeLabelBrush,
                    new Rectangle(ScalePx(10), activeBounds.Top + ScalePx(5), Math.Max(1, activeBounds.Width - ScalePx(20)), ScalePx(18)));
                //ImageAttributes recolorIa = clsDrawX.GetRecolorIa(MidsContext.Character.IsHero);
                using var solidBrush2 = new SolidBrush(Color.FromArgb(160, 0, 0, 0));
                var power = build.Powers[inToonHistory];
                for (var index = 0; index < power.SlotCount; index++)
                {
                    var iDest = GetEnhancementSlotBufferBounds(index, alternate: false);
                    var rectangle2 = GetEnhancementSlotBufferBounds(index, alternate: true);
                    Rectangle destRect;
                    if (power.Slots[index].Enhancement?.Enh > -1)
                    {
                        var graphics1 = bxFlip.Graphics;
                        AssetManager.DrawEnhancementAt(graphics1, iDest, DatabaseAPI.Database.Enhancements[power.Slots[index].Enhancement.Enh].ImageIdx, power.Slots[index].Enhancement.Enh, DatabaseAPI.Database.Enhancements[power.Slots[index].Enhancement.Enh].TypeID, power.Slots[index].Enhancement.Grade);
                        DrawEnhancementLevelOverlay(bxFlip.Graphics, iDest, power.Slots[index].Enhancement);
                    }
                    else
                    {
                        destRect = iDest;
                        EnhSelectorFrameRenderer.DrawEmptyEnhancementSocket(bxFlip.Graphics, destRect,
                            (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).PowerSlot);
                    }

                    if (power.Slots[index].FlippedEnhancement?.Enh > -1)
                    {
                        var graphics1 = bxFlip.Graphics;
                        AssetManager.DrawEnhancementAt(graphics1, rectangle2, DatabaseAPI.Database.Enhancements[power.Slots[index].FlippedEnhancement.Enh].ImageIdx, power.Slots[index].FlippedEnhancement.Enh, DatabaseAPI.Database.Enhancements[power.Slots[index].FlippedEnhancement.Enh].TypeID, power.Slots[index].FlippedEnhancement.Grade);
                    }
                    else
                    {
                        destRect = rectangle2;
                        EnhSelectorFrameRenderer.DrawEmptyEnhancementSocket(bxFlip.Graphics, destRect,
                            (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).PowerSlot);
                    }

                    rectangle2.Inflate(2, 2);
                    bxFlip.Graphics.FillEllipse(solidBrush2, rectangle2);
                    if (power.Slots[index].FlippedEnhancement != null)
                    {
                        DrawEnhancementLevelOverlay(
                            bxFlip.Graphics,
                            GetEnhancementSlotBufferBounds(index, alternate: true),
                            power.Slots[index].FlippedEnhancement);
                    }
                }

                RedrawFlip();
            }
        }

        private static void DrawEnhancementSlotCard(
            Graphics graphics,
            Rectangle bounds,
            Color fillColor,
            Color borderColor,
            int strokeWidth)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            using var fill = new SolidBrush(fillColor);
            graphics.FillRectangle(fill, bounds);

            var borderBounds = new Rectangle(
                bounds.Left,
                bounds.Top,
                Math.Max(0, bounds.Width - 1),
                Math.Max(0, bounds.Height - 1));
            if (borderBounds.Width <= 0 || borderBounds.Height <= 0)
            {
                return;
            }

            using var border = new Pen(borderColor, strokeWidth)
            {
                Alignment = PenAlignment.Inset
            };
            graphics.DrawRectangle(border, borderBounds);
        }

        private void DrawEnhancementLevelOverlay(Graphics graphics, Rectangle slotBounds, I9Slot enhancement)
        {
            if (enhancement.Enh < 0)
            {
                return;
            }

            var enhancementDef = DatabaseAPI.Database.Enhancements[enhancement.Enh];
            var displayIoLevel = EnhancementLevelPolicy.ResolveIoLevel(
                enhancementDef,
                enhancement.IOLevel,
                PlannerLevelContext.Current,
                DatabaseAPI.Database.MultIO.Length,
                out var isAttuned);
            var overlayText = BuildRenderer.FormatEnhancementLevelText(
                enhancementDef.TypeID,
                displayIoLevel,
                enhancement.RelativeLevel,
                !MidsContext.Config.I9.HideIOLevels,
                MidsContext.Config.ShowSoLevels,
                MidsContext.Config.ShowEnhRel,
                MidsContext.Config.ShowRelSymbols,
                isAttuned);
            var overlayColor = enhancementDef.TypeID is Enums.eType.SetO or Enums.eType.InventO
                ? Color.Cyan
                : GetEnhancementRelativeLevelColor(enhancement.RelativeLevel);

            if (string.IsNullOrWhiteSpace(overlayText))
            {
                return;
            }

            var fontSize = Math.Max(6f, pnlEnhActive.Font.SizeInPoints - 3f);
            using var overlayFont = new Font(pnlEnhActive.Font.FontFamily, fontSize, FontStyle.Bold, GraphicsUnit.Point);
            var overlayBounds = new RectangleF(
                slotBounds.X,
                slotBounds.Y - ScalePx(1),
                slotBounds.Width,
                Math.Max(ScalePx(9), overlayFont.GetHeight(graphics) + 1));

            BuildRenderer.DrawOutlineText(overlayText, overlayBounds, overlayColor,
                Color.FromArgb(160, 0, 0, 0), overlayFont, 0.85f, graphics,
                fitToBounds: true);
        }

        private static Color GetEnhancementRelativeLevelColor(Enums.eEnhRelative relativeLevel)
        {
            if (relativeLevel == Enums.eEnhRelative.None)
            {
                return Color.Red;
            }

            if (relativeLevel < Enums.eEnhRelative.Even)
            {
                return Color.Yellow;
            }

            return relativeLevel == Enums.eEnhRelative.Even
                ? Color.White
                : Color.FromArgb(0, byte.MaxValue, byte.MaxValue);
        }

        private string GetToWhoShort(IEffect fx)
        {
            return fx.ToWho switch
            {
                Enums.eToWho.Target => " (Tgt)",
                Enums.eToWho.Self => " (Self)",
                _ => ""
            };
        }

        private List<IEffect[]> SwapExtraEffects(IEffect[] baseEffects, IEffect[] enhEffects)
        {
            var enhFxList = enhEffects.ToList();
            for (var i = enhEffects.Length; i < baseEffects.Length; i++)
            {
                enhFxList.Add((IEffect)baseEffects[i].Clone());
            }

            var baseFxList = new List<IEffect>();
            for (var i = 0; i < enhEffects.Length; i++)
            {
                baseFxList.Add((IEffect)baseEffects[i].Clone());
            }

            baseEffects = baseFxList.ToArray();
            enhEffects = enhFxList.ToArray();

            return [baseEffects, enhEffects];
        }

        private List<Enums.ShortFX[]> SwapExtraEffects(Enums.ShortFX[] baseEffects, Enums.ShortFX[] enhEffects)
        {
            var enhFxList = enhEffects.ToList();
            for (var i = enhEffects.Length; i < baseEffects.Length; i++)
            {
                enhFxList.Add((Enums.ShortFX)baseEffects[i].Clone());
            }

            var baseFxList = new List<Enums.ShortFX>();
            for (var i = 0; i < enhEffects.Length; i++)
            {
                baseFxList.Add((Enums.ShortFX)baseEffects[i].Clone());
            }

            baseEffects = baseFxList.ToArray();
            enhEffects = enhFxList.ToArray();

            return [baseEffects, enhEffects];
        }

        private static string ConvertNewlinesToRtf(string str)
        {
            return str
                .Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Replace("\n", RTF.Crlf());
        }

        private static string GetEnhancementStringLongRtf(I9Slot iEnh)
        {
            var str = iEnh.GetEnhancementStringLong();
            if (!string.IsNullOrEmpty(str))
            {
                str = RTF.Color(RTF.ElementID.Enhancement) + RTF.Italic(ConvertNewlinesToRtf(str)) + RTF.Color(RTF.ElementID.Text);
            }

            return str;
        }

        private static string GetEnhancementStringRtf(I9Slot iEnh)
        {
            var str = iEnh.GetEnhancementString();
            if (!string.IsNullOrEmpty(str))
            {
                str = RTF.Color(RTF.ElementID.Enhancement) + ConvertNewlinesToRtf(str) + RTF.Color(RTF.ElementID.Text);
            }

            return str;
        }

        private PairedListEx.Item GetRankedEffect(int[] index, int id)
        {
            var title = string.Empty;
            var shortFxBase = new Enums.ShortFX();
            var shortFxEnh = new Enums.ShortFX();
            var tag2 = new Enums.ShortFX();
            var suffix = string.Empty;
            var enhancedPower = pEnh ?? pBase;
            var fx = pEnh != null && index[id] < pEnh.Effects.Length
                ? pEnh.Effects[index[id]]
                : index[id] < pBase.Effects.Length
                    ? pBase.Effects[index[id]]
                        : null;

            var fx2 = id <= 0
                ? null
                : pEnh != null && index[id - 1] < pEnh.Effects.Length
                    ? pEnh.Effects[index[id - 1]]
                    : index[id - 1] < pBase.Effects.Length
                        ? pBase.Effects[index[id - 1]]
                        : null;

            if (fx == null)
            {
                return FastItemBuilder.Fi.FastItem("", 0f, 0f, string.Empty);
            }

            if (index[id] > -1)
            {
                var flag = false;
                var onlySelf = fx.ToWho == Enums.eToWho.Self;
                var onlyTarget = fx.ToWho == Enums.eToWho.Target;
                if (id > 0)
                {
                    flag = (fx.EffectType == fx2.EffectType) &
                           (fx.ToWho == Enums.eToWho.Self) &
                           (fx2.ToWho == Enums.eToWho.Self) &
                           (fx.ToWho == Enums.eToWho.Target);
                }

                if (fx.DelayedTime > 5)
                {
                    flag = true;
                }

                var names = Enum.GetNames(typeof(Enums.eEffectTypeShort));
                if (fx.EffectType == Enums.eEffectType.Enhancement)
                {
                    title = fx.ETModifies switch
                    {
                        Enums.eEffectType.EnduranceDiscount => "+EndRdx",
                        Enums.eEffectType.RechargeTime => "+Rechg",
                        Enums.eEffectType.Mez => fx.MezType == Enums.eMez.None
                            ? "+Effects"
                            : $"Enh({Enum.GetName(Enums.eMezShort.None.GetType(), fx.MezType)})",
                        Enums.eEffectType.Defense => "Enh(Def)",
                        Enums.eEffectType.Resistance => "Enh(Res)",
                        _ => FastItemBuilder.Str.CapString(Enum.GetName(fx.ETModifies.GetType(), fx.ETModifies), 7)
                    };

                    shortFxBase.Assign(pBase.GetEffectMagSum(fx.EffectType,
                        fx.ETModifies, fx.DamageType,
                        fx.MezType, false, onlySelf, onlyTarget));

                    shortFxEnh.Assign(enhancedPower.GetEffectMagSum(enhancedPower.Effects[index[id]].EffectType,
                        enhancedPower.Effects[index[id]].ETModifies, enhancedPower.Effects[index[id]].DamageType,
                        enhancedPower.Effects[index[id]].MezType, false, onlySelf, onlyTarget));
                }
                else
                {
                    title = fx.EffectType switch
                    {
                        Enums.eEffectType.Mez => Enums.GetMezName((Enums.eMezShort)fx.MezType),
                        Enums.eEffectType.MezProtect => MezSemantics.GetStatusProtectionLabel(fx.MezType),
                        Enums.eEffectType.MezResist => MezSemantics.GetStatusResistanceLabel(fx.MezType),
                        _ => names[(int)fx.EffectType]
                    };
                }

                var temp = string.Empty;
                switch (fx.EffectType)
                {
                    case Enums.eEffectType.HitPoints:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.HitPoints, false, onlySelf, onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.HitPoints, false, onlySelf, onlyTarget));
                        tag2.Assign(shortFxBase);
                        var baseHitPoints = GetDisplayedBaseHitPoints();
                        shortFxBase.Sum = (float)(shortFxBase.Sum / (double)baseHitPoints * 100);
                        shortFxEnh.Sum = (float)(shortFxEnh.Sum / (double)baseHitPoints * 100);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Heal:
                        if (fx.BuffedMag <= 1)
                        {
                            temp = $"{fx.BuffedMag:P2}";
                            shortFxBase.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            shortFxEnh.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            tag2.Assign(shortFxBase);
                        }
                        else
                        {
                            shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Heal, false, onlySelf, onlyTarget));
                            shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Heal, false, onlySelf, onlyTarget));
                            var healBaseHitPoints = GetDisplayedBaseHitPoints();
                            shortFxBase.Sum = (float)(shortFxBase.Sum / (double)healBaseHitPoints * 100);
                            shortFxEnh.Sum = (float)(shortFxEnh.Sum / (double)healBaseHitPoints * 100);
                            tag2.Assign(shortFxBase);
                        }
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Absorb:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Absorb, false, onlySelf, onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Absorb, false, onlySelf, onlyTarget));
                        var absorbPercent = pBase.Effects
                            .Where(e => e.EffectType == Enums.eEffectType.Absorb)
                            .Any(e => e.DisplayPercentage);
                        tag2.Assign(shortFxBase);
                        suffix = absorbPercent ? "%" : "";
                        break;
                    case Enums.eEffectType.Endurance:
                        if (fx.BuffedMag < -0.01 && fx.BuffedMag > -1)
                        {
                            temp = $"{fx.BuffedMag:P2}";
                            shortFxBase.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            shortFxEnh.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            tag2.Assign(shortFxBase);
                        }
                        else
                        {
                            shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Endurance, false, onlySelf, onlyTarget));
                            shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Endurance, false, onlySelf, onlyTarget));
                            tag2.Assign(shortFxBase);
                        }
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Regeneration:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Regeneration, false, onlySelf, onlyTarget));
                        shortFxBase.Sum *= 100f;
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Regeneration, false, onlySelf, onlyTarget));
                        shortFxEnh.Sum *= 100;
                        tag2.Assign(shortFxBase);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Null:
                        if (fx.BuffedMag < 1)
                        {
                            temp = $"{fx.BuffedMag:P2}";
                            shortFxBase.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            shortFxEnh.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            tag2.Assign(shortFxBase);
                        }
                        else
                        {
                            shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Null, false, onlySelf, onlyTarget));
                            shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Null, false, onlySelf, onlyTarget));
                            tag2.Assign(shortFxBase);
                        }
                        suffix = "%";
                        break;
                    case Enums.eEffectType.ToHit:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.ToHit, false, onlySelf, onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.ToHit, false, onlySelf, onlyTarget));
                        shortFxBase.Sum *= 100f;
                        shortFxEnh.Sum *= 100f;
                        tag2.Assign(shortFxBase);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Fly:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Fly, false, onlySelf, onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Fly, false, onlySelf, onlyTarget));
                        shortFxBase.Sum *= 100f;
                        shortFxEnh.Sum *= 100f;
                        tag2.Assign(shortFxBase);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Recovery:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Recovery, false, onlySelf, onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Recovery, false, onlySelf, onlyTarget));
                        shortFxBase.Sum *= 100f;
                        shortFxEnh.Sum *= 100f;
                        tag2.Assign(shortFxBase);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Mez when fx.Duration > float.Epsilon &&
                                                     fx.MezType is not (Enums.eMez.Knockback or Enums.eMez.Knockup or Enums.eMez.Repel or Enums.eMez.Teleport):
                    {
                        var baseEffect = index[id] < pBase.Effects.Length ? pBase.Effects[index[id]] : fx;
                        var enhancedEffect = index[id] < enhancedPower.Effects.Length ? enhancedPower.Effects[index[id]] : fx;
                        var useAlternate = Math.Abs(baseEffect.Duration - enhancedEffect.Duration) > 0.01f ||
                                           Math.Abs(baseEffect.BuffedMag - enhancedEffect.BuffedMag) > 0.01f;
                        var mezTip = enhancedPower.BuildTooltipStringAllVectorsEffects(
                            enhancedEffect.EffectType,
                            enhancedEffect.ETModifies,
                            enhancedEffect.DamageType,
                            enhancedEffect.MezType);
                        var mezValue = $"{DisplayValueFormatter.FormatSeconds(enhancedEffect.Duration, 2)}s (Mag {DisplayValueFormatter.FormatMagnitude(enhancedEffect.BuffedMag, 2)}){suffix}";
                        return new PairedListEx.Item(title, mezValue, useAlternate, fx.Probability < 1, fx.HasConditions, mezTip);
                    }
                    case Enums.eEffectType.Mez when fx.MezType is Enums.eMez.Taunt or Enums.eMez.Placate:
                        shortFxBase.Add(index[id], fx.Duration);
                        shortFxEnh.Add(index[id], enhancedPower.Effects[index[id]].Duration);
                        tag2.Assign(shortFxBase);
                        suffix = "s";
                        break;

                    // Set list of effects below that are treated as percentages
                    // Base and enhanced values will be multiplied by 100
                    case Enums.eEffectType.DamageBuff:
                    case Enums.eEffectType.Defense:
                    case Enums.eEffectType.Resistance:
                    case Enums.eEffectType.ResEffect:
                    case Enums.eEffectType.Enhancement:
                    case Enums.eEffectType.MezProtect:
                    case Enums.eEffectType.MezResist:
                    case Enums.eEffectType.RechargeTime:
                    case Enums.eEffectType.SpeedFlying:
                    case Enums.eEffectType.SpeedRunning:
                    case Enums.eEffectType.SpeedJumping:
                    case Enums.eEffectType.JumpHeight:
                    case Enums.eEffectType.PerceptionRadius:
                    case Enums.eEffectType.Meter:
                    case Enums.eEffectType.Range:
                    case Enums.eEffectType.MaxFlySpeed:
                    case Enums.eEffectType.MaxRunSpeed:
                    case Enums.eEffectType.MaxJumpSpeed:
                    case Enums.eEffectType.Jumppack:
                    case Enums.eEffectType.GlobalChanceMod:
                        if (fx.EffectType != Enums.eEffectType.Enhancement)
                        {
                            shortFxBase.Add(index[id], fx.BuffedMag);
                            shortFxEnh.Add(index[id], enhancedPower.Effects[index[id]].BuffedMag);
                        }

                        shortFxBase.Multiply();
                        shortFxEnh.Multiply();

                        tag2.Assign(enhancedPower.GetEffectMagSum(fx.EffectType, false, onlySelf, onlyTarget));
                        break;
                    case Enums.eEffectType.SilentKill:
                        shortFxBase.Add(index[id], fx.Absorbed_Duration);
                        shortFxEnh.Add(index[id], enhancedPower.Effects[index[id]].Absorbed_Duration);
                        tag2.Assign(shortFxBase);
                        break;
                    default:
                        shortFxBase.Add(index[id], fx.BuffedMag);
                        shortFxEnh.Add(index[id], enhancedPower.Effects[index[id]].BuffedMag);
                        tag2.Assign(shortFxBase);
                        break;
                }

                if (fx.DisplayPercentage)
                {
                    suffix = "%";
                }

                suffix += fx.ToWho switch
                {
                    Enums.eToWho.Target => " (Tgt)",
                    Enums.eToWho.Self => " (Self)",
                    _ => ""
                };

                if (flag)
                {
                    return FastItemBuilder.Fi.FastItem("", 0f, 0f, string.Empty);
                }
            }

            for (var fxIndex = 0; fxIndex < shortFxEnh.Index.Length; fxIndex++)
            {
                var sFxIdx = shortFxEnh.Index[fxIndex];
                if (sFxIdx >= pBase.Effects.Length & sFxIdx >= pEnh.Effects.Length)
                {
                    continue;
                }

                var effect = sFxIdx < pBase.Effects.Length
                    ? pBase.Effects[sFxIdx]
                    : pEnh.Effects[sFxIdx];

                if (sFxIdx <= -1 || !effect.DisplayPercentage)
                {
                    continue;
                }

                if (shortFxEnh.Value[fxIndex] > 1)
                {
                    continue;
                }

                switch (effect.EffectType)
                {
                    case Enums.eEffectType.Absorb:
                        //Fixes the Absorb display to correctly show the percentage
                        shortFxEnh.Sum = float.Parse(shortFxEnh.Sum.ToString("P", CultureInfo.InvariantCulture).Replace("%", ""));
                        break;
                    case Enums.eEffectType.ToHit:
                        //Fixes the ToHit display to correctly show the percentage
                        if (effect.Stacking == Enums.eStacking.Yes)
                        {
                            var overage = fx.Ticks * 0.05f;
                            shortFxEnh.Sum -= overage;
                            shortFxEnh.Sum /= 2;
                        }

                        break;
                    default:
                        shortFxEnh.ReSum();
                        break;
                }

                break;
            }

            // shortFxEnh.Index.Length == 0 will occur if all effects of the same kind
            // have non validated conditionals.
            // E.g. -Recovery on Kick if Cross Punch has not been picked.
            var tip = shortFxEnh.Index.Length <= 0
                ? ""
                : pEnh.BuildTooltipStringAllVectorsEffects(pEnh.Effects[shortFxEnh.Index[0]].EffectType,
                pEnh.Effects[shortFxEnh.Index[0]].ETModifies, pEnh.Effects[shortFxEnh.Index[0]].DamageType,
                pEnh.Effects[shortFxEnh.Index[0]].MezType);

            if (fx.HasConditions)
            {
                return FastItemBuilder.Fi.FastItem(title, shortFxBase, shortFxEnh, suffix, true, false, fx.Probability < 1, fx.HasConditions, tip);
            }

            return FastItemBuilder.Fi.FastItem(title, shortFxBase, shortFxEnh, suffix, true, false, fx.Probability < 1, false, tip);
        }

        private static bool IsMezEffect(string iStr)
        {
            var names = Enum.GetNames(Enums.eMez.None.GetType());
            var num = names.Length - 1;
            for (var index = 0; index <= num; ++index)
                if (string.Equals(iStr, names[index], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

            return false;
        }

        private void RedrawFlip()
        {
            pnlEnhActive.Invalidate();
            pnlEnhInactive.Invalidate();
        }

        private void ClearEnhancementPanels()
        {
            EnsureFlipBuffer();
            if (bxFlip?.Graphics != null)
            {
                bxFlip.Graphics.Clear(CurrentTheme.Background);
            }

            RedrawFlip();
        }

        private void EnsureFlipBuffer()
        {
            var width = Math.Max(1, Math.Max(pnlEnhActive.Width, pnlEnhInactive.Width));
            var height = Math.Max(1, pnlEnhActive.Height + pnlEnhInactive.Height);

            if (bxFlip?.Size == new Size(width, height))
            {
                return;
            }

            bxFlip?.Dispose();
            bxFlip = new ExtendedBitmap(width, height);
        }

        private Rectangle GetEnhancementSlotBufferBounds(int index, bool alternate)
        {
            var panel = alternate ? pnlEnhInactive : pnlEnhActive;
            var top = alternate ? pnlEnhActive.Height : 0;
            var compact = panel.Width < ScalePx(440);
            var slotPitch = compact
                ? Math.Max(ScalePx(34), (panel.Width - ScalePx(18)) / 6)
                : ScalePx(42);
            var iconSize = Math.Min(ScalePx(38), Math.Max(ScalePx(32), slotPitch - ScalePx(3)));
            var rightInset = ScalePx(8);
            const int maximumSlots = 6;
            var groupWidth = maximumSlots * slotPitch;
            var topInset = compact ? (alternate ? ScalePx(18) : ScalePx(34)) : (alternate ? 0 : ScalePx(18));
            var left = compact ? ScalePx(9) : Math.Max(1, panel.Width - rightInset - groupWidth);
            return new Rectangle(
                left + slotPitch * index + Math.Max(0, (slotPitch - iconSize) / 2),
                top + topInset + Math.Max(0, (panel.Height - topInset - iconSize) / 2),
                iconSize,
                iconSize);
        }

        private Rectangle GetEnhancementSlotPanelBounds(int index, bool alternate)
        {
            var bounds = GetEnhancementSlotBufferBounds(index, alternate);
            if (alternate)
            {
                bounds.Y -= pnlEnhActive.Height;
            }
            bounds.Inflate(1, 1);
            return bounds;
        }

        private void DisposeFlipBuffer()
        {
            bxFlip?.Dispose();
            bxFlip = null;
        }

        private void ResetFlipBuffer()
        {
            DisposeFlipBuffer();
            RedrawFlip();
        }

        private void DrawFlipPanel(Graphics graphics, bool inactive)
        {
            graphics.Clear(CurrentTheme.Background);

            if (bxFlip == null)
            {
                DisplayFlippedEnhancements();
            }

            if (bxFlip?.Bitmap == null)
            {
                return;
            }

            var target = inactive ? pnlEnhInactive : pnlEnhActive;
            var sourceY = inactive ? pnlEnhActive.Height : 0;
            var srcRect = new Rectangle(0, sourceY, target.Width, target.Height);
            var destRect = new Rectangle(Point.Empty, target.Size);
            graphics.DrawImage(bxFlip.Bitmap, destRect, srcRect, GraphicsUnit.Pixel);

            if (_selectedEnhancementSlotIndex >= 0 && _selectedEnhancementIsAlternate == inactive)
            {
                var selectedBounds = GetEnhancementSlotPanelBounds(_selectedEnhancementSlotIndex, inactive);
                selectedBounds.Inflate(-1, -1);
                using var selectionPen = new Pen(CurrentTheme.Accent, Math.Max(2, ScalePx(2)));
                graphics.DrawRectangle(selectionPen, selectedBounds);
            }
        }

        private Power? GetPowerRedirectParent(IPower pSrc)
        {
            var pSrcRedirectParent = new Power
            {
                FullName = ""
            };
            foreach (var power in DatabaseAPI.Database.Power)
            {
                if (power is null) continue;
                var powerset = power.GetPowerSet();
                if (powerset is null) continue;
                if (powerset.SetType != Enums.ePowerSetType.Primary & powerset.SetType != Enums.ePowerSetType.Secondary & powerset.SetType != Enums.ePowerSetType.Pool & powerset.SetType != Enums.ePowerSetType.Ancillary)
                {
                    continue;
                }

                foreach (var fx in power.Effects)
                {
                    if (fx.EffectType != Enums.eEffectType.PowerRedirect)
                    {
                        continue;
                    }

                    if (fx.Override != pSrc.FullName)
                    {
                        continue;
                    }

                    pSrcRedirectParent = new Power(DatabaseAPI.GetPowerByFullName(power.FullName));
                }
            }

            return pSrcRedirectParent.FullName == "" ? null : pSrcRedirectParent;
        }

        private void SetPowerScaler()
        {
            var scenarioPower = GetDisplayedScenarioPower();
            if (scenarioPower == null)
            {
                sliderHost.Visible = false;
                return;
            }

            var entry = MidsContext.Character!.CurrentBuild!.Powers[HistoryIDX];
            var inputs = PowerEntry.GetPlannerInputs(scenarioPower)
                .Where(input => IsPlannerInputActiveForDisplay(scenarioPower, input.Key))
                .ToList();
            if (inputs.Count > 0)
            {
                var effectiveInputs = PowerEntry.GetEffectivePlannerInputs(scenarioPower, entry);
                var sharedLimits = PowerEntry.GetSharedPlannerLimits(scenarioPower);
                EnsurePowerScalerRowCount(inputs.Count);
                _updatingPowerScaler = true;
                try
                {
                    for (var index = 0; index < inputs.Count; index++)
                    {
                        var input = inputs[index];
                        var isRecast = input.Kind == "recast-overlap";
                        var maximum = input.Maximum;
                        var estimatedOverlap = isRecast && pEnh != null
                            ? PowerEntry.GetFeasibleRecastMaximum(scenarioPower, pEnh)
                            : 0;
                        var beyondEstimate = estimatedOverlap > 0 &&
                            effectiveInputs[input.Key] > estimatedOverlap;
                        ConfigurePowerScalerRow(
                            _powerScaleTracks[index],
                            input.Key,
                            input.DefaultValue,
                            beyondEstimate ? $"{input.Label}*" : input.Label,
                            input.Minimum,
                            maximum,
                            input.Increment,
                            1f,
                            0,
                            Math.Min(effectiveInputs[input.Key], maximum));
                        var shared = sharedLimits.FirstOrDefault(item => item.Key == input.Key);
                        var hint = string.IsNullOrWhiteSpace(shared.Group)
                            ? string.Empty
                            : $"These target counts share a maximum of {shared.Maximum}. Changing one may reduce the other.";
                        if (isRecast)
                        {
                            hint = pEnh == null
                                ? $"Choose a scenario up to {maximum} casts. This build's overlap cannot be estimated without effective recharge and cast time. Only stackable effects gain copies."
                                : $"Choose a scenario up to {maximum} casts. Current recharge and cast time suggest up to {estimatedOverlap} overlapping cast{(estimatedOverlap == 1 ? "" : "s")} when recast as soon as ready.\nRecharge: {pEnh.RechargeTime:0.##}s  Cast: {pEnh.ArcanaCastTime:0.##}s\nOnly stackable effects gain copies; this is not an uptime prediction.";
                            if (beyondEstimate)
                                hint += $"\n* Selected {effectiveInputs[input.Key]} casts is a hypothetical scenario above this build's overlap estimate. Calculations use the selected count.";
                        }
                        else if (input.Kind == "application-count")
                        {
                            hint = $"Choose a planning scenario up to {maximum} applications. This is not a verified in-game stack limit or an uptime estimate. Only the source-bound stackable effects gain copies.";
                        }
                        else if (input.Kind == "elapsed-seconds")
                        {
                            hint = "Choose a fixed point after using this power. Timed stat effects that have expired by then are excluded. Mids does not advance time automatically.";
                        }
                        else if (input.Kind == "existing-stacks")
                        {
                            var grant = PowerEntry.GetPlannerInputBindings(scenarioPower, input.Key)
                                .FirstOrDefault(binding => binding.Kind == "assumed-self-grant");
                            if (DataKey.TryParse(grant.GrantedPowerKey, out var grantedKey) &&
                                grantedKey.Kind == "power")
                            {
                                var stackName = DatabaseAPI.GetPowerByFullName(grantedKey.Identity)?.DisplayName
                                                ?? grantedKey.Identity;
                                hint = $"{stackName} is a buff granted by this power, not a separate selection. " +
                                       $"Choose {input.Minimum}–{input.Maximum} stacks on your character for a static snapshot. " +
                                       "Another power may use fewer stacks than you have; its own limit appears in its details. " +
                                       "Mids does not spend stacks or simulate combat over time; the game can.";
                            }
                            else
                            {
                                hint = "Choose the number of stacks to assume for this build. Mids does not track stacks during play.";
                            }
                        }
                        var row = _powerScaleTracks[index];
                        _powerScaleLabels[row].AccessibleDescription = hint;
                        row.AccessibleDescription = hint;
                        _powerScaleToolTip?.SetToolTip(_powerScaleLabels[row],
                            string.IsNullOrWhiteSpace(hint) ? input.Label : $"{input.Label}\n{hint}");
                        _powerScaleToolTip?.SetToolTip(row, hint);
                        _powerScaleToolTip?.SetToolTip(_powerScaleNumbers[row], hint);
                    }
                }
                finally
                {
                    _updatingPowerScaler = false;
                }
                sliderHost.Visible = true;
                ApplyPowerScalerMetrics(Math.Max(.82f, _uiScale));
                ApplyShellTheme();
                return;
            }

            if (pBase.VariableEnabled &&
                !DatabaseSessionManager.Instance.Current.RuntimePlannerState.ContainsPayload(pBase))
            {
                EnsurePowerScalerRowCount(1);
                _updatingPowerScaler = true;
                try
                {
                    ConfigurePowerScalerRow(
                        midsTrackBar1,
                        null,
                        0,
                        string.IsNullOrEmpty(pBase.VariableName) ? "Value" : pBase.VariableName,
                        pBase.VariableMin,
                        pBase.VariableMax,
                        Math.Max(1, (int)Math.Round(pBase.VariableDisplayStep * pBase.VariableDisplayDivisor,
                            MidpointRounding.AwayFromZero)),
                        (float)pBase.VariableDisplayDivisor,
                        pBase.VariableDisplayPrecision,
                        entry.VariableValue);
                    _powerScaleLabel.AccessibleDescription = string.Empty;
                    midsTrackBar1.AccessibleDescription = string.Empty;
                    _powerScaleToolTip?.SetToolTip(_powerScaleLabel, _powerScaleLabel.Text);
                    _powerScaleToolTip?.SetToolTip(midsTrackBar1, string.Empty);
                    _powerScaleToolTip?.SetToolTip(_powerScaleNumber, string.Empty);
                }
                finally
                {
                    _updatingPowerScaler = false;
                }
                sliderHost.Visible = true;
                ApplyPowerScalerMetrics(Math.Max(.82f, _uiScale));
                ApplyShellTheme();
                return;
            }

            sliderHost.Visible = false;
        }

        private void ConfigurePowerScalerRow(
            MidsTrackBar track,
            string? inputKey,
            int defaultValue,
            string labelText,
            int minimum,
            int maximum,
            int rawStep,
            float displayDivisor,
            int displayPrecision,
            int currentValue)
        {
            var label = _powerScaleLabels[track];
            var number = _powerScaleNumbers[track];
            _powerScaleBindings[track] = (inputKey, defaultValue);
            currentValue = Math.Clamp(currentValue, minimum, maximum);
            displayDivisor = displayDivisor <= 0f ? 1f : displayDivisor;
            rawStep = Math.Max(1, rawStep);
            label.Text = labelText;
            track.AccessibleName = labelText;
            number.AccessibleName = labelText;
            track.Minimum = minimum;
            track.Maximum = maximum;
            track.DisplayDivisor = displayDivisor;
            track.DisplayPrecision = displayPrecision;
            track.DisplayStep = rawStep / displayDivisor;
            track.SmallChange = rawStep;
            track.LargeChange = displayPrecision > 0
                ? rawStep * 10
                : Math.Max(rawStep, (maximum - minimum) / 10);
            track.ValueTextFormat = "{0}";
            track.ShowValue = false;
            track.Value = currentValue;
            number.Minimum = (decimal)(minimum / displayDivisor);
            number.Maximum = (decimal)(maximum / displayDivisor);
            number.DecimalPlaces = displayPrecision;
            number.Increment = (decimal)(rawStep / displayDivisor);
            number.Value = (decimal)(currentValue / displayDivisor);
        }

        private bool SFxCheck(Enums.ShortFX isFx)
        {
            return isFx.Index != null && isFx.Index.Any(t => pBase?.Effects.Length > t & t > -1 && pBase?.Effects[t].isEnhancementEffect == true);
        }

        private string ShortStr(string full, string brief)
        {
            return effectsGrid.Font.Size <= 100f / full.Length ? full : brief;
        }

        private int MiniGetEnhIndex(int iX, int iY, bool alternate)
        {
            if (bxFlip == null) return -1;
            var build = MidsContext.Character?.CurrentBuild;
            if (build == null)
            {
                return -1;
            }

            var inToonHistory = ResolveDisplayedBuildHistoryIndex(allowPowerLookup: false);
            if (inToonHistory < 0)
            {
                return -1;
            }

            for (var index = 0; index < build.Powers[inToonHistory].SlotCount; index++)
            {
                var rectangle = GetEnhancementSlotPanelBounds(index, alternate);
                if ((iX > rectangle.X) & (iX < rectangle.X + rectangle.Width) &&
                    (iY > rectangle.Y) & (iY < rectangle.Y + rectangle.Height))
                {
                    return index;
                }
            }

            return -1;
        }

        private bool SplitFX_AddToList(ref Enums.ShortFX baseSfx, ref Enums.ShortFX enhSfx, ref PairedListEx iList, string specialTitle = "")
        {
            if (!baseSfx.Present)
            {
                return false;
            }

            var shortFxArray1 = Power.SplitFX(ref baseSfx, ref pBase);
            var shortFxArray2 = Power.SplitFX(ref enhSfx, ref pEnh);
            if (shortFxArray2.Length < shortFxArray1.Length)
            {
                var swappedFx = SwapExtraEffects(shortFxArray1, shortFxArray2);
                shortFxArray1 = (Enums.ShortFX[])swappedFx[0].Clone();
                shortFxArray2 = (Enums.ShortFX[])swappedFx[1].Clone();
            }

            for (var index = 0; index < shortFxArray1.Length; index++)
            {
                if (!shortFxArray1[index].Present)
                {
                    continue;
                }

                var Suffix = string.Empty;
                var num2 = shortFxArray1[index].Value[0];
                var num3 = index < shortFxArray2.Length
                    ? shortFxArray2[index].Value[0]
                    : shortFxArray2[index - 1].Value[0];
                if (pEnh.Effects[shortFxArray1[index].Index[0]].DisplayPercentage)
                {
                    Suffix = "%";
                    var effect = pEnh.Effects[shortFxArray1[index].Index[0]];
                    if ((effect.EffectType == Enums.eEffectType.Heal |
                         effect.EffectType == Enums.eEffectType.Endurance |
                         effect.EffectType == Enums.eEffectType.Damage) &
                        pEnh.Effects[shortFxArray1[index].Index[0]].Aspect == Enums.eAspect.Cur)
                    {
                        num2 *= 100;
                        num3 *= 100;
                    }
                }
                else
                {
                    switch (pEnh.Effects[shortFxArray1[index].Index[0]].EffectType)
                    {
                        case Enums.eEffectType.Heal:
                        case Enums.eEffectType.HitPoints:
                            Suffix = " HP";
                            break;
                    }
                }

                var title = Enums.GetEffectNameShort(pEnh.Effects[shortFxArray1[index].Index[0]].EffectType);
                if (specialTitle != string.Empty)
                {
                    title = specialTitle;
                }

                var s1 = num2;
                var s2 = num3;
                if (Mids_Reborn.Core.PlannerRulesets.PlannerEffectSourceSupport.IsSuppressedByScenario(pEnh.Effects[shortFxArray1[index].Index[0]]))
                {
                    s1 = 0;
                    s2 = 0;
                }

                iList.AddItem(FastItemBuilder.Fi.FastItem(title, s1, s2, Suffix, false, false, pEnh.Effects[shortFxArray1[index].Index[0]].Probability < 1.0, pEnh.Effects[shortFxArray1[index].Index[0]].HasConditions, Power.SplitFXGroupTip(ref shortFxArray1[index], ref pEnh, false)));
                if (pEnh.Effects[shortFxArray1[index].Index[0]].isEnhancementEffect)
                {
                    iList.SetUnique();
                }
            }

            return true;
        }

        #endregion

        #region Dock/Undock

        private void DockButton_Click(object? sender, EventArgs e)
        {
            if (_isDocked)
                Undock();
            else
                Redock();
        }

        private void ApplyDockVisuals()
        {
            DockButton.IconChar = _isDocked ? IconChar.AnchorLock : IconChar.Anchor;
            DockButton.IconColor = Color.Silver;
            DockButton.AccessibleName = _isDocked ? "Undock Data View" : "Dock Data View";
            DockButton.Invalidate();
        }

        private void Undock()
        {
            if (!_isDocked) return;

            // Remember original placement info for a reliable round-trip
            _originalParent = Parent;
            _originalDock = Dock;
            _originalBounds = Bounds;
            _originalIndex = _originalParent?.Controls.IndexOf(this) ?? -1;
            var owner = FindForm();
            if (_originalParent is TableLayoutPanel originalTable)
            {
                _originalTableCellPosition = originalTable.GetCellPosition(this);
                _originalTableColumnSpan = originalTable.GetColumnSpan(this);
                _originalTableRowSpan = originalTable.GetRowSpan(this);
            }
            else
            {
                _originalTableCellPosition = new TableLayoutPanelCellPosition(-1, -1);
                _originalTableColumnSpan = 1;
                _originalTableRowSpan = 1;
            }

            _floatingHostForm = new Form
            {
                Text = @"Data View",
                ClientSize = new Size(Math.Max(400, Width), Math.Max(300, Height)),
                StartPosition = FormStartPosition.Manual,
                Location = PointToScreen(Point.Empty),
                FormBorderStyle = FormBorderStyle.SizableToolWindow,
                BackColor = BackColor,
                ShowInTaskbar = false
            };

            // Move into floating form
            _isDocked = false;
            ApplyDockVisuals();
            _originalParent?.SuspendLayout();
            _originalParent?.Controls.Remove(this);
            _originalParent?.ResumeLayout(performLayout: true);
            _floatingHostForm.Controls.Add(this);
            Dock = DockStyle.Fill;

            // When the toolwindow closes, re-dock automatically
            _floatingHostForm.FormClosing += FloatingHostForm_FormClosing;

            if (owner != null && owner != _floatingHostForm)
                _floatingHostForm.Show(owner);
            else
                _floatingHostForm.Show();
            FloatChange?.Invoke();
        }

        private void FloatingHostForm_FormClosing(object? sender, FormClosingEventArgs e)
        {
            // Return to original parent on close (unless app is exiting)
            Redock();
        }

        private void Redock()
        {
            if (_isDocked)
                return;

            // Detach from floating form
            if (_floatingHostForm != null)
            {
                _floatingHostForm.FormClosing -= FloatingHostForm_FormClosing;
                _floatingHostForm.Controls.Remove(this);
                _floatingHostForm.Close();
                _floatingHostForm.Dispose();
                _floatingHostForm = null;
            }

            _isDocked = true;
            ApplyDockVisuals();

            // Restore to original parent/position if still available
            if (_originalParent != null && !_originalParent.IsDisposed)
            {
                _originalParent.SuspendLayout();
                if (_originalParent is TableLayoutPanel originalTable &&
                    _originalTableCellPosition.Column >= 0 &&
                    _originalTableCellPosition.Column < originalTable.ColumnCount &&
                    _originalTableCellPosition.Row >= 0 &&
                    _originalTableCellPosition.Row < originalTable.RowCount)
                {
                    originalTable.Controls.Add(
                        this,
                        _originalTableCellPosition.Column,
                        _originalTableCellPosition.Row);
                    originalTable.SetColumnSpan(this, Math.Max(1, _originalTableColumnSpan));
                    originalTable.SetRowSpan(this, Math.Max(1, _originalTableRowSpan));
                    if (_originalIndex >= 0 && _originalIndex < originalTable.Controls.Count)
                        originalTable.Controls.SetChildIndex(this, _originalIndex);
                }
                else if (_originalIndex >= 0 && _originalIndex <= _originalParent.Controls.Count)
                {
                    _originalParent.Controls.Add(this);
                    _originalParent.Controls.SetChildIndex(this, _originalIndex);
                }
                else
                {
                    _originalParent.Controls.Add(this);
                }

                Dock = _originalDock;
                if (_originalDock == DockStyle.None)
                    Bounds = _originalBounds;
                _originalParent.ResumeLayout(performLayout: true);
            }

            FloatChange?.Invoke();
        }

        #endregion

        #region Lock/Unlock

        private void ApplyLockVisuals()
        {
            LockButton.IconChar = _isLocked ? IconChar.Lock : IconChar.Unlock;
            LockButton.IconColor = _isLocked ? Color.Red : Color.LimeGreen;
            LockButton.Invalidate();
        }

        private void SetLock(bool locked, bool raiseEvent)
        {
            if (_isLocked == locked) return;
            _isLocked = locked;
            ApplyLockVisuals();
            if (raiseEvent)
                LockStateChanged?.Invoke(this, _isLocked);
        }

        public void ToggleLock() => SetLock(!_isLocked, true);

        private void LockButton_Click(object? sender, EventArgs e)
        {
            ToggleLock();
        }

        #endregion

        #region Lifecycle

        private void MidsDataView_Resize(object? sender, EventArgs e)
        {
            headerPanel.Invalidate();
            LayoutEnhancementPage();
            ResetFlipBuffer();
        }

        private void EnhanceView_Resize(object? sender, EventArgs e)
        {
            LayoutEnhancementPage();
        }

        private void EnhancementPanel_SizeChanged(object? sender, EventArgs e)
        {
            ResetFlipBuffer();
        }

        private void LayoutEnhancementPage()
        {
            if (enhanceView.ClientSize.Width <= 0 || enhanceView.ClientSize.Height <= 0)
            {
                return;
            }

            if (_enhanceScrollPanel != null && _enhanceStackHost != null)
            {
                LayoutScrollableEnhancementPage();
                return;
            }

            var width = enhanceView.ClientSize.Width;
            var subtitleBottom = enhanceSubtitlePanel.Bottom;
            int activeSlotHeight = Math.Max(ScalePx(MinimumEnhancementSlotPanelHeight), pnlEnhActive.Height);
            int inactiveSlotHeight = Math.Max(ScalePx(MinimumEnhancementSlotPanelHeight), pnlEnhInactive.Height);
            int minimumSlotHeight = ScalePx(CompactMinimumEnhancementSlotPanelHeight);
            int minimumListHeight = ScalePx(CompactMinimumEnhancementListHeight);
            int gap = ScalePx(6);
            int bottomInset = ScalePx(3);
            var listTop = subtitleBottom + 1;
            var availableHeight = Math.Max(0, enhanceView.ClientSize.Height - listTop - bottomInset);
            var requiredHeight = minimumListHeight + activeSlotHeight + inactiveSlotHeight + (gap * 2);
            if (requiredHeight > availableHeight)
            {
                var deficit = requiredHeight - availableHeight;
                var activeReduction = Math.Min(Math.Max(0, activeSlotHeight - minimumSlotHeight), (deficit + 1) / 2);
                activeSlotHeight -= activeReduction;
                deficit -= activeReduction;

                var inactiveReduction = Math.Min(Math.Max(0, inactiveSlotHeight - minimumSlotHeight), deficit);
                inactiveSlotHeight -= inactiveReduction;
                deficit -= inactiveReduction;

                if (deficit > 0)
                {
                    minimumListHeight = Math.Max(0, minimumListHeight - deficit);
                }
            }

            var listHeight = Math.Max(0, availableHeight - activeSlotHeight - inactiveSlotHeight - (gap * 2));
            if (listHeight < minimumListHeight)
            {
                var deficit = minimumListHeight - listHeight;
                var activeReduction = Math.Min(Math.Max(0, activeSlotHeight - minimumSlotHeight), (deficit + 1) / 2);
                activeSlotHeight -= activeReduction;
                deficit -= activeReduction;

                var inactiveReduction = Math.Min(Math.Max(0, inactiveSlotHeight - minimumSlotHeight), deficit);
                inactiveSlotHeight -= inactiveReduction;
                listHeight = Math.Max(0, availableHeight - activeSlotHeight - inactiveSlotHeight - (gap * 2));
            }

            var activeTop = listTop + listHeight + gap;
            var inactiveTop = activeTop + activeSlotHeight + gap;

            enhDataList.SetBounds(0, listTop, width, listHeight);
            pnlEnhActive.SetBounds(0, activeTop, width, activeSlotHeight);
            pnlEnhInactive.SetBounds(0, inactiveTop, width, inactiveSlotHeight);
        }

        private void LayoutScrollableEnhancementPage()
        {
            if (_enhanceScrollPanel == null || _enhanceStackHost == null || _enhanceScrollPanel.ClientSize.Width <= 0)
            {
                return;
            }

            var width = Math.Max(1, _enhanceScrollPanel.AvailableClientWidth);
            var gap = ScalePx(8);
            var activeHeight = Math.Max(ScalePx(92), pnlEnhActive.Height);
            var alternateHeight = Math.Max(ScalePx(76), pnlEnhInactive.Height);
            var swapHeight = Math.Max(ScalePx(32), _slotSwapButton.MinimumSize.Height);
            var swapWidth = Math.Min(width, Math.Max(ScalePx(32), _slotSwapButton.MinimumSize.Width));
            var y = 0;

            if (_layoutMode == DataViewLayoutMode.Wide && width >= ScalePx(600))
            {
                var columnGap = ScalePx(12);
                var leftWidth = Math.Max(ScalePx(286), (width - columnGap) / 2);
                var rightX = leftWidth + columnGap;
                var rightWidth = Math.Max(1, width - rightX);
                pnlEnhActive.SetBounds(0, 0, leftWidth, activeHeight);
                _slotSwapButton.SetBounds(Math.Max(0, (leftWidth - swapWidth) / 2), pnlEnhActive.Bottom + gap, Math.Min(leftWidth, swapWidth), swapHeight);
                pnlEnhInactive.SetBounds(0, _slotSwapButton.Bottom + gap, leftWidth, alternateHeight);
                var selectedTop = pnlEnhInactive.Bottom + gap;
                var selectedHeight = _selectedEnhancementDetails.GetPreferredHeight(leftWidth);
                _selectedEnhancementDetails.SetBounds(0, selectedTop, leftWidth, selectedHeight);

                var valuesHeight = Math.Max(ScalePx(300), _enhancementValuesPanel.GetPreferredSize(new Size(rightWidth, 0)).Height);
                _enhancementValuesPanel.SetBounds(rightX, 0, rightWidth, valuesHeight);
                // Preserve legacy diagnostics without exposing the superseded list.
                enhDataList.SetBounds(rightX, 0, rightWidth, valuesHeight);
                y = Math.Max(_selectedEnhancementDetails.Bottom, _enhancementValuesPanel.Bottom);
            }
            else
            {
                pnlEnhActive.SetBounds(0, y, width, activeHeight);
                y += activeHeight + gap;
                _slotSwapButton.SetBounds(Math.Max(0, (width - swapWidth) / 2), y, Math.Min(width, swapWidth), swapHeight);
                y += swapHeight + gap;
                pnlEnhInactive.SetBounds(0, y, width, alternateHeight);
                y += alternateHeight + gap;
                var selectedHeight = _selectedEnhancementDetails.GetPreferredHeight(width);
                _selectedEnhancementDetails.SetBounds(0, y, width, selectedHeight);
                y += selectedHeight + gap;
                var valuesHeight = Math.Max(ScalePx(250), _enhancementValuesPanel.GetPreferredSize(new Size(width, 0)).Height);
                _enhancementValuesPanel.SetBounds(0, y, width, valuesHeight);
                enhDataList.SetBounds(0, y, width, valuesHeight);
                y += valuesHeight;
            }

            _enhanceStackHost.Bounds = new Rectangle(0, 0, width, Math.Max(y, _enhanceScrollPanel.ClientSize.Height));
            _enhanceScrollPanel.RecalculateLayout();
        }

        private void Fx_ListItemClick(object? sender, PairedListEx.Item? item, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            if (item?.EntTag == null)
            {
                return;
            }

            var allPowers = item.EntTag.GetPowers();
            var currentBuildPowers = MidsContext.Character.CurrentBuild.Powers
                .Where(pe => pe?.Power != null)
                .Select(pe => pe?.Power)
                .ToHashSet();

            var filteredPowers = allPowers
                .Where(powerPair => powerPair.Value == null || currentBuildPowers.Contains(powerPair.Value))
                .Select(powerPair => powerPair.Key)
                .ToList();

            if (pBase != null)
            {
                PetInfo = new PetInfo(item.EntTag, HistoryIDX, pBase);
            }

            var hashsetPowers = filteredPowers.Select(x => x.FullName).ToHashSet();

            EntityDetails?.Invoke(item.EntTag.UID, hashsetPowers, HistoryIDX, PetInfo);
        }

        private void OpenOutcomePetView(string entityUid)
        {
            var entity = DatabaseAPI.Database.Entities.FirstOrDefault(candidate =>
                candidate?.UID.Equals(entityUid, StringComparison.OrdinalIgnoreCase) == true);
            if (entity == null)
            {
                return;
            }

            if (pBase != null)
            {
                PetInfo = new PetInfo(entity, HistoryIDX, pBase);
            }

            var currentBuildPowers = MidsContext.Character.CurrentBuild.Powers
                .Where(entry => entry?.Power != null)
                .Select(entry => entry!.Power)
                .ToHashSet();
            var powers = entity.GetPowers()
                .Where(pair => pair.Value == null || currentBuildPowers.Contains(pair.Value))
                .Select(pair => pair.Key.FullName)
                .ToHashSet();
            EntityDetails?.Invoke(entity.UID, powers, HistoryIDX, PetInfo);
        }

        private void PairedList_Hover(object? sender, int index, Enums.ShortFX tag, string tooltip)
        {
            var str1 = string.Empty;
            if (tag.Present)
            {
                var selectedEffects = tag.Index
                    .Where(t => t >= 0 && pEnh != null && t < pEnh.Effects.Length)
                    .ToArray();

                if (selectedEffects.Length > 0 && pEnh != null)
                {
                    str1 = GroupedFx.BuildPopupTooltipText(new Power(pEnh), selectedEffects);
                }

                if (string.IsNullOrWhiteSpace(str1))
                {
                    str1 = tooltip;
                }
            }
            else if (string.IsNullOrWhiteSpace(tooltip))
            {
                str1 = string.Empty;
            }
            else
            {
                str1 = tooltip;
            }

            if (!string.IsNullOrWhiteSpace(str1))
            {
                //dvToolTip.SetToolTip((Control)sender, str1);
            }
            else
            {
                //dvToolTip.SetToolTip((Control)sender, string.Empty);
            }
        }

        private void PairedList_ItemOut(object sender)
        {
            //dvToolTip.SetToolTip((Control)sender, string.Empty);
        }

        private void pnlEnhActive_MouseClick(object? sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var slotIndex = MiniGetEnhIndex(e.X, e.Y, alternate: false);
            if (slotIndex < 0) return;
            SelectEnhancementSlot(slotIndex, alternate: false, focus: true);
            if (!SelectedEnhancementIsOccupied())
            {
                RequestSelectedEnhancementEdit(DataViewEnhancementEditAction.OpenPicker);
            }
        }

        private void pnlEnhActive_MouseDoubleClick(object? sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var slotIndex = MiniGetEnhIndex(e.X, e.Y, alternate: false);
            if (slotIndex < 0) return;
            SelectEnhancementSlot(slotIndex, alternate: false, focus: true);
            if (SelectedEnhancementIsOccupied()) RequestSelectedEnhancementEdit(DataViewEnhancementEditAction.OpenPicker);
        }

        private void pnlEnhActive_Paint(object? sender, PaintEventArgs e)
        {
            DrawFlipPanel(e.Graphics, inactive: false);
        }

        private void pnlEnhInactive_MouseClick(object? sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var slotIndex = MiniGetEnhIndex(e.X, e.Y, alternate: true);
            if (slotIndex < 0) return;
            SelectEnhancementSlot(slotIndex, alternate: true, focus: true);
        }

        private void pnlEnhActive_KeyDown(object? sender, KeyEventArgs e)
        {
            HandleEnhancementSlotKey(e, alternate: false);
        }

        private void pnlEnhInactive_KeyDown(object? sender, KeyEventArgs e)
        {
            HandleEnhancementSlotKey(e, alternate: true);
        }

        private void HandleEnhancementSlotKey(KeyEventArgs e, bool alternate)
        {
            var entry = GetDisplayedBuildPowerEntry();
            if (entry?.Slots == null || entry.SlotCount <= 0) return;
            var current = _selectedEnhancementIsAlternate == alternate ? _selectedEnhancementSlotIndex : 0;
            if (e.KeyCode is Keys.Left or Keys.Up)
            {
                SelectEnhancementSlot(Math.Max(0, current - 1), alternate, focus: true);
                e.Handled = true;
            }
            else if (e.KeyCode is Keys.Right or Keys.Down)
            {
                SelectEnhancementSlot(Math.Min(entry.SlotCount - 1, current + 1), alternate, focus: true);
                e.Handled = true;
            }
            else if (!alternate && e.KeyCode == Keys.Enter)
            {
                if (_selectedEnhancementIsAlternate) SelectEnhancementSlot(Math.Max(0, current), alternate: false, focus: true);
                RequestSelectedEnhancementEdit(DataViewEnhancementEditAction.OpenPicker);
                e.Handled = true;
            }
            else if (!alternate && e.KeyCode == Keys.Delete && SelectedEnhancementIsOccupied())
            {
                RequestSelectedEnhancementEdit(DataViewEnhancementEditAction.Remove);
                e.Handled = true;
            }
        }

        private void SelectEnhancementSlot(int slotIndex, bool alternate, bool focus)
        {
            var entry = GetDisplayedBuildPowerEntry();
            if (entry?.Slots == null || slotIndex < 0 || slotIndex >= entry.SlotCount) return;
            _selectedEnhancementSlotIndex = slotIndex;
            _selectedEnhancementIsAlternate = alternate;
            RefreshSelectedEnhancementPresentation();
            RedrawFlip();
            if (focus) (alternate ? pnlEnhInactive : pnlEnhActive).Focus();
        }

        private void RefreshSelectedEnhancementPresentation()
        {
            var entry = GetDisplayedBuildPowerEntry();
            if (entry?.Slots == null || entry.SlotCount <= 0)
            {
                _selectedEnhancementSlotIndex = -1;
                _selectedEnhancementIsAlternate = false;
                _selectedEnhancementDetails.CanEdit = false;
                _selectedEnhancementDetails.Presentation = SelectedEnhancementPresentation.Empty;
                return;
            }

            if (_selectedEnhancementSlotIndex < 0 || _selectedEnhancementSlotIndex >= entry.SlotCount)
            {
                _selectedEnhancementSlotIndex = Enumerable.Range(0, entry.SlotCount)
                    .FirstOrDefault(index => entry.Slots[index].Enhancement?.Enh >= 0);
                _selectedEnhancementIsAlternate = false;
            }

            _selectedEnhancementDetails.CanEdit = !_selectedEnhancementIsAlternate;
            _selectedEnhancementDetails.Presentation = SelectedEnhancementPresentationBuilder.Build(
                entry,
                _selectedEnhancementSlotIndex,
                _selectedEnhancementIsAlternate,
                _powerCalculationSnapshot);
            if (_enhanceScrollPanel?.IsHandleCreated == true) LayoutEnhancementPage();
        }

        private bool SelectedEnhancementIsOccupied() => _selectedEnhancementDetails.Presentation.HasSelection;

        private void RequestSlotFlip()
        {
            var historyIndex = ResolveDisplayedBuildHistoryIndex(allowPowerLookup: false);
            if (historyIndex >= 0) SlotFlip?.Invoke(historyIndex);
        }

        private void RequestSelectedEnhancementEdit(DataViewEnhancementEditAction action)
        {
            if (_selectedEnhancementIsAlternate || _selectedEnhancementSlotIndex < 0) return;
            if (_selectedEnhancementDetails.Presentation.IsProc) return;
            var historyIndex = ResolveDisplayedBuildHistoryIndex(allowPowerLookup: false);
            var entry = GetDisplayedBuildPowerEntry();
            if (historyIndex < 0 || entry?.Slots == null || _selectedEnhancementSlotIndex >= entry.SlotCount) return;
            if (action == DataViewEnhancementEditAction.Remove && !SelectedEnhancementIsOccupied()) return;
            EnhancementEditRequested?.Invoke(this, new DataViewEnhancementEditRequestedEventArgs(
                historyIndex,
                _selectedEnhancementSlotIndex,
                action,
                GetEnhancementSlotPanelBounds(_selectedEnhancementSlotIndex, alternate: false),
                pnlEnhActive));
        }

        private void pnlEnhInactive_Paint(object? sender, PaintEventArgs e)
        {
            DrawFlipPanel(e.Graphics, inactive: true);
        }

        private void MidsTrackBar_ValueChanged(object? sender, EventArgs e)
        {
            if (_updatingPowerScaler || sender is not MidsTrackBar track ||
                !_powerScaleNumbers.TryGetValue(track, out var number)) return;
            _updatingPowerScaler = true;
            try { number.Value = (decimal)(track.Value / track.DisplayDivisor); }
            finally { _updatingPowerScaler = false; }
            // Dragging previews only the editor. Commit once on release, without a timer
            // writing intermediate build state or losing the final dirty notification.
            if (!track.IsInteracting) PowerScaler_BarClick(track, notifyHost: true);
        }

        private void MidsTrackBar_InteractionCompleted(object? sender, EventArgs e)
        {
            if (!_updatingPowerScaler && sender is MidsTrackBar track)
                PowerScaler_BarClick(track, notifyHost: true);
        }

        private void PowerScaler_BarClick(MidsTrackBar track, bool notifyHost)
        {
            var scenarioPower = GetDisplayedScenarioPower();
            if (scenarioPower == null)
            {
                return;
            }

            var num = track.Value;
            var minimum = track.Minimum;
            var maximum = track.Maximum;
            if (num < minimum)
            {
                num = minimum;
            }

            if (num > maximum)
            {
                num = maximum;
            }

            var entry = MidsContext.Character!.CurrentBuild!.Powers[HistoryIDX];
            if (_powerScaleBindings.TryGetValue(track, out var binding) && binding.InputKey != null)
            {
                var changed = PowerEntry.SetPlannerInput(scenarioPower, entry, binding.InputKey, num);
                var effectiveInputs = PowerEntry.GetEffectivePlannerInputs(scenarioPower, entry);
                _updatingPowerScaler = true;
                try
                {
                    foreach (var row in _powerScaleTracks)
                    {
                        if (!_powerScaleBindings.TryGetValue(row, out var rowBinding) ||
                            rowBinding.InputKey == null ||
                            !effectiveInputs.TryGetValue(rowBinding.InputKey, out var value)) continue;
                        var visibleValue = Math.Clamp(value, row.Minimum, row.Maximum);
                        row.Value = visibleValue;
                        _powerScaleNumbers[row].Value = (decimal)(visibleValue / row.DisplayDivisor);
                    }
                }
                finally { _updatingPowerScaler = false; }
                if (!changed) return;
            }
            else
            {
                if (entry.VariableValue == num) return;
                entry.VariableValue = num;
            }

            if (notifyHost)
            {
                SlotUpdate?.Invoke(scenarioPower, num);
            }
        }

        private void RefreshCurrentPowerDisplaySnapshot(bool updateStatRows)
        {
            if (HistoryIDX < 0)
            {
                return;
            }

            var snapshot = MainModule.MidsController.Toon?.GetDisplayPowerSnapshot(HistoryIDX);
            if (snapshot == null)
            {
                return;
            }

            var calculationSnapshot = snapshot.PowerCalculationSnapshot;
            pBase = snapshot.BasePower;
            pEnh = snapshot.EnhancedPower;
            _effectsComparisonBase = calculationSnapshot?.AssembledBasePower ??
                                     (pBase == null ? null : new Power(pBase));
            rootPowerBase = snapshot.RootPowerBase;
            rootPowerEnh = snapshot.RootPowerEnh;
            _displayPowersResolvedForPresentation = snapshot.BaseWasResolvedForDisplay &&
                                                    snapshot.EnhancedWasResolvedForDisplay;
            _powerCalculationSnapshot = calculationSnapshot;
            _displayContributions = snapshot.ContributionSnapshot;
            _displayCombatContext = snapshot.CombatContext;

            if (pBase == null)
            {
                infoOutcomeDisplay.Clear();
                return;
            }

            if (pEnh == null)
            {
                pEnh = new Power(pBase)
                {
                    PowerIndex = -1
                };
            }

            if (updateStatRows)
            {
                var statRows = PowerCanonicalStats.BuildInfoRows(
                    pBase,
                    pEnh,
                    _displayContributions,
                    HistoryIDX,
                    _displayCombatContext);
                powerStatsGrid.SetRows(statRows);
            }
            RefreshOutcomePresentation(pBase, pEnh);
        }

        #endregion
    }
}
