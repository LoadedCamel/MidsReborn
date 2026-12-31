using System.ComponentModel;
using FontAwesome.Sharp;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.BuildFile;
using Mids_Reborn.Core.ShareSystem.RestModels;
using Mids_Reborn.Core.Theming;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.Core.Utils.Scopes;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Controls.Test;
using Mids_Reborn.UI.Forms.Controls;
using Mids_Reborn.UI.Forms.ImportExportItems;
using Mids_Reborn.UI.Forms.UpdateSystem;
using Mids_Reborn.UI.Forms.WindowMenuItems;
using Mids_Reborn.UI.Renderer;
using Mids_Reborn.UI.Theming;
using MRBResourceLib;
using RestSharp;
using System.Data;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms.VisualStyles;
using Mids_Reborn.UI.Forms.OptionsMenuItems;
using Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor.DatabasePackageEditor;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.Data;

namespace Mids_Reborn.UI.Forms
{
    public partial class MainWindow2 : Form, IDatabaseSessionConsumer
    {

        #region Constants

        private const int LButtonDown = 0xA1;
        private const int Caption = 0x2;
        private const string UriScheme = "mrb";
        private static readonly Color OpaqueBodySurfaceColor = Color.Black;

        #endregion

        #region Fields

        private readonly EventSuppressionController _events = new();

        private bool _gfxDrawing;
        private bool _isAppClosing;
        private int _originalIndex = -1;
        private bool _startupRevealQueued;
        private bool _startupRevealCompleted;

        private const int BaselineFormWidth = 1280;
        private const int BaselineFormHeight = 768;
        private const int LandscapeMinimumWindowWidth = 1366;
        private const int LandscapeMinimumWindowHeight = 768;
        private const int PortraitMinimumWindowWidth = 1080;
        private const int PortraitMinimumWindowHeight = 768;
        private const float PickerMaxVisualWidth = 350f;
        private const float PickerMaxVisualHeight = 550f;
        private const float PickerClientWidthRatio = 0.30f;
        private const float PickerClientHeightRatio = 0.72f;
        private const float MinimumUiScale = 0.90f;
        private const float MaximumUiScale = 1.25f;
        private const float UiScaleIntensity = 0.35f;
        private const float MinimumRendererMasterScale = 0.90f;
        private const float StandardRendererMasterScale = 1.00f;
        private const float WideRendererTargetScale = 1.15f;
        private const float MaximumRendererMasterScale = 1.35f;
        private const float RendererScaleIntensity = 0.50f;
        private const float BaselineMainLeftColumnWidth = 620f;
        private const float BaselineLeftPowerColumnWidth = 410f;
        private const float BaselinePoolRailWidth = 210f;
        private const float PoolRailExtraWidthRatio = 0.20f;
        private const float BaselineHeaderContentHeight = 40f;
        private const float BaselineHeaderInteractiveHeight = 32f;
        private const float BaselinePowerSetHeaderRowHeight = 18f;
        private const float BaselinePowerSetDropDownRowHeight = 24f;
        private const int PowerSetChromeTopSpacing = 1;
        private const int PowerSetChromeBottomSpacing = 0;
        private const float BaselinePoolRailRightInset = 4f;
        private const float BaselineCombatStateToggleWidth = 136f;
        private const float BaselineUtilityButtonWidth = 104f;
        private const float BaselinePetButtonWidth = 82f;
        private const float BaselineFlyoutGroupGap = 20f;
        private const float BaselineRightActionRowHeight = 40f;
        private const float BaselineLayoutNoticeRowHeight = 28f;
        private const int RendererFallbackRestoreMarginLogical = 8;
        private const int CompactTwoColumnBreakpoint = 1180;
        private const int PortraitSupportedMaxWidth = 1080;
        private const float CompactMainLeftColumnWidth = 456f;
        private const float CompactLeftPowerColumnWidth = 292f;
        private const float CompactPowerListHardMinimumHeight = 72f;
        private const float CompactPowerListMinHeight = 96f;
        private const float CompactPowerListMaxHeight = 132f;
        private const float CompactPowerListHeightRatio = 0.10f;
        private const float CompactPoolsSectionMinHeight = 132f;
        private const float CompactPoolsSectionMaxHeight = 176f;
        private const float CompactPoolsSectionHeightRatio = 0.16f;
        private const float CompactDataViewMaximumHeight = 436f;
        private const float CompactDataViewHeightRatio = 0.38f;
        private const float PlannerSummaryVerticalInset = 4f;
        private const float PlannerStaticLevelInputWidth = 72f;
        private const float ResponsiveWideSlackWidth = 220f;
        private const float ResponsiveMainShellGap = 6f;
        private const float ResponsiveRightShellChromeWidth = 16f;
        private const float PortraitTopPaneHeightRatio = 0.42f;
        private const float PortraitTopPaneMinimumHeight = 360f;
        private const float PortraitTopPaneMaximumHeight = 760f;
        private const float PortraitBuildPaneMinimumHeight = 220f;
        private const float PortraitPowerListColumnMinimumWidth = 420f;
        private const float PortraitPowerListColumnMaximumWidth = 500f;
        private const float PortraitPowerListMinimumHeight = 72f;
        private const float PortraitPowerListHardMinimumHeight = 56f;
        private const float PortraitPoolSectionMinimumHeight = 96f;
        private const float PortraitPoolSectionMaximumHeight = 160f;
        private const float LeftUiScaleBucketGranularity = 100f;
        private float _lastMasterScale = 1f;
        private int _lastCanvasWidth = -1;
        private bool _rendererViewportDeferred;
        private float _lastLeftUiScale = 1f;
        private float _pendingDataViewScale = 1f;
        private float _liveResizeMetricsScale = 1f;
        private int _lastLeftUiScaleBucket = -1;
        private int _lastLeftUiDpi = -1;
        private readonly Dictionary<Control, float> _leftUiFontSizes = new();
        private readonly Dictionary<Label, HeaderMeasurementCacheEntry> _headerMeasurementCache = new();
        private readonly Dictionary<Control, Rectangle> _leftUiBounds = new();
        private readonly Dictionary<MidsListView, (int ScrollBarWidth, int PaddingX, int PaddingY, int LineSpacing)> _leftListMetrics = new();
        private readonly Dictionary<MidsVectorButton, int> _leftButtonCornerRadii = new();
        private static readonly Enums.Alignment[] HeaderAlignmentOptions =
        [
            Enums.Alignment.Hero,
            Enums.Alignment.Vigilante,
            Enums.Alignment.Villain,
            Enums.Alignment.Rogue,
        ];
        private PoolSectionBinding[] _poolSections = [];
        private Label? _modeLabel;
        private MidsSegmentedToggle? _plannerModeToggle;
        private TableLayoutPanel? _plannerModeHost;
        private Label? _staticLevelLabel;
        private MidsLevelStepper? _staticLevelInput;
        private MidsVectorButton? _pvModeToggle;
        private MidsVectorModeButton? _combatStateToggle;
        // UI tests redirect the immediate save so they never write the user's settings file.
        private Action? _persistPvModePreferenceOverride;
        private Panel? _headerChromeHost;
        private MidsVScrollPanel? _portraitPowerSelectionScrollPanel;
        private TableLayoutPanel? _portraitPowerListStack;
        private MidsWorkspaceShellPanel? _nameInputShell;
        private MidsWorkspaceShellPanel? _leftDetailsShell;
        private MidsWorkspaceShellPanel? _poolShell;
        private MidsWorkspaceShellPanel? _rightBuildShell;
        private TableLayoutPanel? _rightBuildShellLayout;
        private Label? _layoutFallbackNoticeLabel;
        private bool _syncingPlannerModeToggle;
        private bool _syncingStaticLevelInput;
        private PlannerBuildLoadModeScope? _activePlannerBuildLoadModeScope;
        private PlannerBuildLoadResolution? _lastPlannerBuildLoadResolution;
        private ResizeLayoutMode? _leftDetailsStructureMode;
        private ResizeLayoutMode? _workspaceStructureMode;
        private bool _poolStackStructureInitialized;
        private int _headerLayoutGeneration;
        private LeftDetailsLayoutSnapshot? _leftDetailsExactLayout;
        private PoolStackLayoutSnapshot? _poolStackExactLayout;
        private ActionStripLayoutSnapshot? _actionStripExactLayout;
        private float _preferredUtilityActionWidth = BaselineUtilityButtonWidth;
        private float _preferredFlyoutGroupGap = BaselineFlyoutGroupGap;
        private MainWindowResponsiveProfile? _lastResponsiveProfile;
        private RendererDisplayLayoutState? _lastRendererDisplayLayout;
        private bool _portraitLayoutEnabled;
        private System.Drawing.Icon? _shellLargeIcon;
        private System.Drawing.Icon? _shellSmallIcon;

        internal PlannerBuildLoadResolution? LastPlannerBuildLoadResolution => _lastPlannerBuildLoadResolution;

        // Drag & drop / mouse tracking
        private readonly short[]? dragdropScenarioAction;
        private bool DoneDblClick;
        private int dragFinishPower;
        private int dragFinishSlot;
        private Rectangle dragRect;
        private int dragStartPower;
        private int dragStartSlot;
        private int dragStartX;
        private int dragStartY;
        private int dragXOffset;
        private int dragYOffset;

        // Drawing / DV caching
        private BuildRenderer? drawing;
        internal BuildRenderer? Drawing => drawing;
        private int dvLastEnh;
        private int dvLastHistoryIdx;
        private bool dvLastNoLev;
        private int dvLastPower;

        private enum PopupRequestKind
        {
            None,
            PowersetInfo,
            PowerInfo,
            SlotInfo,
            ListPowerInfo,
            PickerEnhancementInfo,
            PickerSetInfo
        }

        private readonly record struct PopupRequestKey(
            PopupRequestKind Kind,
            int HistoryIndex = -1,
            int PowerIndex = -1,
            int SlotIndex = -1,
            int PowersetIndex = -1,
            int ClassIndex = -1,
            int SetIndex = -1)
        {
            public static PopupRequestKey None { get; } = new(PopupRequestKind.None);
        }

        private readonly record struct ListHoverState(
            MidsListView? List,
            PowerListViewItem? Item,
            Rectangle Bounds,
            Point Location)
        {
            public static ListHoverState None { get; } = new(null, null, Rectangle.Empty, Point.Empty);
        }

        private readonly record struct PickerSessionState(
            int PowerIndex,
            int SlotIndex,
            int AnchorHistoryIndex,
            long OpenedAtTicks)
        {
            public static PickerSessionState None { get; } = new(-1, -1, -1, 0);
            public bool IsActive => PowerIndex >= 0 && SlotIndex >= 0;
        }

        private sealed class InteractionState
        {
            public BuildRenderer.BuildHitTestResult CanvasHover { get; set; } = BuildRenderer.BuildHitTestResult.None;
            public ListHoverState ListHover { get; set; } = ListHoverState.None;
            public PopupRequestKey ActivePopup { get; set; } = PopupRequestKey.None;
            public PickerSessionState Picker { get; set; } = PickerSessionState.None;
        }

        private readonly InteractionState _interaction = new();

        // Top-level windows / forms
        private SetInspector? _setInspector;
        private PickerControl? _i9Picker;
        private EnhCheckMode? _enhCheckMode;
        private MidsPopupDisplay? _popupHost;
        private frmBusy? _frmBusy;
        private FrmCombatContext? _frmCombatContext;
        private frmAccolade? fAccolade;
        private frmData? fData;
        private frmCompare? fGraphCompare;
        private frmStats? fGraphStats;
        private FrmIncarnate? fIncarnate;
        private frmPrestige? fPrestige;
        private frmMiniList? fMini;
        private frmRecipeViewer? fRecipe;
        private frmRotationHelper? fRotationHelper;
        private frmSetFind? fSetFinder;
        private frmSetViewer? fSets;
        private frmTemp? fTemp;
        private frmTotalsV2? fTotals2;
        private frmBuildSalvageHud? fSalvageHud;

        // Theme fields
        private ToolStripMenuItem? _themeMenu;
        private FileSystemWatcher? _themeWatcher;
        private string? _lastAppliedTheme;

        // Flip animation state
        private bool FlipActive;
        private PowerEntry? FlipGP;
        private readonly int FlipInterval;
        private int FlipPowerID;
        private int[]? FlipSlotState;
        private readonly int FlipStepDelay;
        private readonly int FlipSteps;

        // Misc state
        private bool HasSentBack;
        private bool HasSentForwards;
        private bool LastClickPlacedSlot;
        private I9Slot? LastEnhPlaced;
        private string? LastFileName;
        private int[]? _cachedPlayableArchetypeIds;
        private int _cachedOriginArchetypeId = -1;
        private int _cachedPrimaryArchetypeId = -1;
        private int _cachedPrimarySecondaryPowersetId = -1;
        private int _cachedSecondaryArchetypeId = -1;
        private int _cachedSecondaryPrimaryPowersetId = -1;
        private int _cachedAncillaryArchetypeId = -1;
        private string _cachedDatabaseIdentity = string.Empty;
        private readonly Dictionary<MidsListView, BoundListSignature> _powerListBindingSignatures = new();
        private readonly Dictionary<MidsListView, PreferredListHeightCacheEntry> _preferredListHeightCache = new();
        private readonly BuildMutationCoordinator _mutationCoordinator = new();

        private sealed record PoolSectionBinding(
            string Key,
            int PowersetIndex,
            Label Label,
            PowersetDropDownList DropDown,
            MidsListView List,
            int LabelRowIndex,
            int DropDownRowIndex,
            int ListRowIndex,
            bool IsAncillary = false);

        private readonly record struct LeftDetailsLayoutSnapshot(float HeaderRowHeight, float DropDownRowHeight);
        private readonly record struct PoolStackLayoutSnapshot(float LabelRowHeight, float DropDownRowHeight);
        private readonly record struct ActionStripLayoutSnapshot(
            float RowHeight,
            float CombatStateToggleWidth);
        private readonly record struct PreferredListHeightCacheEntry(
            int Width,
            int Dpi,
            string FontName,
            float FontSize,
            FontStyle FontStyle,
            BoundListSignature Binding,
            int ItemCount,
            int LayoutSignature,
            int Height);

        private FormWindowState LastState;
        private bool _canvasLayoutSettleQueued;
        private bool _deferredInfoRefreshQueued;
        private bool _deferredSalvageRecalculationRequested;
        private bool _deferredToolWindowRefreshQueued;
        internal PlannerToggleDiagnostics PlannerTogglePasses { get; } = new();
        private bool NoResizeEvent;
        private bool NoUpdate;
        private Rectangle oldDragRect;

        // Z-order hints for tool windows
        private bool top_fData;
        private bool top_fGraphCompare;
        private bool top_fGraphStats;
        private bool top_fRecipe;
        private bool top_fSetFinder;
        private bool top_fSets;
        private bool top_fTotals;

        // Cursor offsets
        private int xCursorOffset;
        private int yCursorOffset;

        private readonly BuildManager _buildManager;

        #endregion

        #region Resize State

        private enum ResizeLayoutMode
        {
            Standard,
            CompactTwoColumn,
            Portrait
        }

        private enum MainWindowResponsiveProfile
        {
            WideDesktop,
            StandardDesktop,
            LowResLaptop,
            Portrait
        }

        private readonly record struct RendererLayoutCandidate(
            int Columns,
            Enums.eColumnStacking StackingMode,
            BuildRendererLayoutMetrics BaseMetrics,
            BuildRendererLayoutMetrics MinimumScaleMetrics);

        private readonly record struct RendererDisplayLayoutState(
            int RequestedColumns,
            Enums.eColumnStacking RequestedStackingMode,
            int Columns,
            Enums.eColumnStacking StackingMode,
            int AvailableViewportWidth,
            int RequiredMinimumWidth,
            int Dpi,
            float MasterScale,
            BuildRendererLayoutMetrics BaseMetrics,
            BuildRendererLayoutMetrics Metrics,
            RendererFallbackReason FallbackReason)
        {
            internal bool IsFallback => FallbackReason != RendererFallbackReason.None;
        }

        private readonly record struct HeaderMeasurementCacheEntry(
            string Text,
            string FontFamily,
            float FontSize,
            FontStyle FontStyle,
            Padding Padding,
            Padding Margin,
            int Dpi,
            HeaderSingleLineMetrics Metrics);

        private bool _isInLiveResize;
        private bool _pendingEndLiveResizeMetrics;
        private bool _pendingResumeSmartLayout;
        private bool _resizeFrameQueued;
        private bool _resizeFrameForceExactPending;
        private Size _pendingClientSize;
        private Size _lastProcessedClientSize;
        private ResizeLayoutMode? _lastLayoutMode;

#if DEBUG
        private int _debugProcessedResizeFrames;
        private int _debugSameModeLiveResizeFrames;
        private int _debugStructureRebuilds;
        private int _debugControlReparents;
        private int _debugStyleCollectionResets;
#endif

        #endregion

        #region Properties

        public bool DbChangeRequested { get; set; }
        private string[]? CommandArgs { get; }
        private bool FileModified { get; set; }

        private FrmPetActorDetails? FrmPetActorDetailsWindow { get; set; }
        private ToolStripMenuItem? TsViewPetActors { get; set; }
        private bool _hasPetActors;
        private bool EnhPickerActive => _i9Picker?.Visible == true && _interaction.Picker.IsActive;
        private int EnhancingPower
        {
            get => _interaction.Picker.PowerIndex;
            set => _interaction.Picker = _interaction.Picker with { PowerIndex = value };
        }

        private int EnhancingSlot
        {
            get => _interaction.Picker.SlotIndex;
            set => _interaction.Picker = _interaction.Picker with { SlotIndex = value };
        }

        private int PickerHID
        {
            get => _interaction.Picker.AnchorHistoryIndex;
            set => _interaction.Picker = _interaction.Picker with { AnchorHistoryIndex = value };
        }

        private long PickerOpenedAtTicks
        {
            get => _interaction.Picker.OpenedAtTicks;
            set => _interaction.Picker = _interaction.Picker with { OpenedAtTicks = value };
        }

        private PickerControl I9Picker
        {
            get => _i9Picker ?? throw new InvalidOperationException("Enhancement picker has not been initialized.");
            set => _i9Picker = value;
        }

        private bool PickerUsesPersistentOverlay => _i9Picker is Mids_Reborn.UI.Controls.Test.EnhSelector.EnhSelector;

        private HeaderTheme CurrentTheme => DesignMode ? ThemeManager.DesignTime.Header : ThemeManager.CurrentTheme?.Header ?? ThemeManager.DesignTime.Header;

        #endregion

        #region Events

        public event EventHandler? TitleUpdated;
        public static MainWindow2? MainInstance { get; private set; }
        private readonly TaskCompletionSource _startupReadySource = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task StartupReady => _startupReadySource.Task;

        #endregion

        #region Constructor

        public MainWindow2(string[]? args)
        {
            FormBorderStyle = FormBorderStyle.None;
            Opacity = 0d;
            InitializeComponent();
            InitializeBufferedBodySurfaces();
            ApplyWindowSurfaceTheme();
            InitializePoolSectionBindings();
            ApplyPowerSetChromeSpacing();
            EnsureWorkspaceShells();
            InitializeNativeHeaderLayout();
            ConfigurePowersetDropDownAvailability();
            ConfigurePowerListHeadings();
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            UpdateStyles();

            Load += MainWindow2_Load;
            Shown += MainWindow2_Shown;
            FormClosed += (_, _) => _startupReadySource.TrySetCanceled();
            Closing += MainWindow2_Closing;
            ResizeEnd += OnResizeEnd;
            TitleUpdated += OnTitleUpdated;
            midsvScrollPanel1.AvailableClientWidthChanged += MidsvScrollPanel1_AvailableClientWidthChanged;
            canvasScrollPanel.SizeChanged += CanvasScrollPanel_SizeChanged;

            MainInstance = this;
            EnhancingSlot = -1;
            EnhancingPower = -1;
            PickerHID = -1;
            FileModified = false;
            dvLastPower = -1;
            dvLastEnh = -1;
            dvLastHistoryIdx = -1;
            dvLastNoLev = true;
            LastState = FormWindowState.Normal;
            FlipSteps = 5;
            FlipInterval = 10;
            FlipStepDelay = 3;
            FlipPowerID = -1;
            FlipSlotState = [];
            dragStartPower = -1;
            dragStartSlot = -1;
            dragdropScenarioAction = new short[20];
            DoneDblClick = false;
            DbChangeRequested = false;
            KeyPreview = true;

            _buildManager = BuildManager.Instance;

            Icon = Resources.MRB_Icon_Concept;

            InitializeThemeMenu();
            InitializeBuildMenuHandlers();
            UpdatePortraitLayoutMenuState();

            if (!DesignMode)
            {
                ThemeManager.ThemeChanged += OnThemeChanged;
            }

            ApplyTheme();
            InitializePopup();
            InitializePicker();
            InitializeSpecialPowerFlyout();
            tmrGfx.Tick += tmrGfx_Tick;
            dataView.SlotUpdate += DataView_SlotUpdate;
            dataView.SlotFlip += DataView_SlotFlip;
            dataView.FloatChange += DataView_FloatChange;
            dataView.EntityDetails += dvAnchored_EntityDetails;
            dataView.ProcInclusionChanged += DataView_ProcInclusionChanged;
            dataView.EnhancementEditRequested += DataView_EnhancementEditRequested;
            PetView.SliderUpdated += OnPetViewSliderUpdated;
            EnsurePetActorMenuItem();
            buttonsLayoutPanel.SizeChanged += (_, _) => FitPetActionColumn();
            InitializeCombatContextEntryPoints();
            UpdateFooterSummary();
            DatabaseSessionConsumerRegistry.Register(this);
        }

        public void SuspendDatabaseSessionUi()
        {
            SuspendLayout();
            NoUpdate = true;
            EnhancingSlot = -1;
            EnhancingPower = -1;
            dvLastPower = -1;
            dvLastEnh = -1;
            dvLastHistoryIdx = -1;
            _interaction.CanvasHover = BuildRenderer.BuildHitTestResult.None;
            _interaction.ListHover = ListHoverState.None;
            _interaction.ActivePopup = PopupRequestKey.None;
            dataView?.SetData(null, null, true);
        }

        public void ApplyDatabaseSession(DatabaseSession session)
        {
            try
            {
                I9Picker.ResetSessionDefaults();
                _cachedDatabaseIdentity = string.Empty;
                EnsureDropDownCacheIdentity();
                UpdateUiControls(suppressDuringSetup: true);
                NewDraw();
                Info_Totals();
                UpdatePetActorMenuState();
                UpdateTitle();
            }
            finally
            {
                NoUpdate = false;
                ResumeLayout(true);
            }
        }

        private void ConfigurePowerListHeadings()
        {
            foreach (var list in new[] { primaryList, secondaryList }.Concat(_poolSections.Select(section => section.List)))
            {
                list.DecorateHeadings = false;
            }
        }

        private void InitializeNativeHeaderLayout()
        {
            EnsureHeaderChromeHost();
            EnsureHeaderNameShell();

            ApplyHeaderLabelStyle(lblName);
            ApplyHeaderLabelStyle(lblAT);
            ApplyHeaderLabelStyle(lblOrigin);
            ApplyHeaderLabelStyle(lblAlignment);
            ApplyHeaderLabelStyle(plannerModeLabel);
            ApplyHeaderLabelStyle(staticLevelLabel);
            staticLevelLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;

            _modeLabel = plannerModeLabel;
            _plannerModeToggle = plannerModeToggle;
            _plannerModeHost = plannerModeHost;
            _staticLevelLabel = staticLevelLabel;
            _staticLevelInput = staticLevelInput;
            _pvModeToggle = pvModeToggle;
            _combatStateToggle = combatStateToggle;

            plannerModeLabel.Text = "Planner:";
            staticLevelLabel.Text = "Lv:";
            plannerModeHost.ColumnCount = 4;
            plannerModeHost.ColumnStyles.Clear();
            plannerModeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, PlannerModeLabelWidth));
            plannerModeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            plannerModeHost.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            plannerModeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, PlannerStaticLevelInputWidth));
            plannerModeToggle.SetItems("Level-Up", "Respec");
            staticLevelInput.Minimum = 1;
            staticLevelInput.Maximum = Character.MaxLevel + 1;
            ConfigureAlignmentDropDownIcons();
            tTip.SetToolTip(alignmentDropDown, "Character alignment");
            tTip.SetToolTip(plannerModeToggle, "Build Mode");
            tTip.SetToolTip(staticLevelInput, "Static build level");

            characterLayoutPanel.SuspendLayout();
            buttonsLayoutPanel.SuspendLayout();

            modeEx.Visible = false;
            pvXEx.Visible = false;
            dynMode.Visible = false;

            characterLayoutPanel.Controls.Remove(modeEx);
            buttonsLayoutPanel.Controls.Remove(dynMode);
            buttonsLayoutPanel.Controls.Remove(pvXEx);

            ConfigureRightActionStripColumns();
            PopulateAlignmentDropDown();
            ConfigureHeaderDropDownLayout(atDropDown);
            ConfigureHeaderDropDownLayout(originDropDown);
            ConfigureHeaderDropDownLayout(alignmentDropDown);

            leftLayoutPanel.Margin = new Padding(3, 3, 0, 0);
            rightLayoutPanel.Margin = new Padding(0, 3, 0, 0);
            leftInnerLayoutPanel.Margin = Padding.Empty;
            ApplyHeaderDropDownMetrics(atDropDown, 1f);
            ApplyHeaderDropDownMetrics(originDropDown, 1f);
            ApplyHeaderDropDownMetrics(alignmentDropDown, 1f);
            combatEx.Margin = new Padding(4, 4, 4, 4);
            totalsEx.Margin = new Padding(8, 4, 4, 4);
            buttonsLayoutPanel.Margin = Padding.Empty;
            canvasScrollPanel.Margin = new Padding(0, 4, 0, 0);
            midsvScrollPanel1.Margin = Padding.Empty;

            BuildPlannerChrome();

            characterLayoutPanel.ResumeLayout(performLayout: true);
            buttonsLayoutPanel.ResumeLayout(performLayout: true);

            ApplyHeaderNameInputStyle();
            LayoutHeaderNameInput();
            ApplyPlannerModeHostMetrics(1f);
            SyncPlannerModeToggle();
            SyncStaticLevelControl();
            SyncPvModeToggle();
            SyncCombatStateToggle();
            SyncAlignmentDropDown();
        }

        private static void AttachHeaderControl(TableLayoutPanel layout, Control control, int column, int row = 0, int columnSpan = 1)
        {
            if (control.Parent != layout)
            {
#if DEBUG
                if (layout.FindForm() is MainWindow2 mainWindow)
                {
                    mainWindow._debugControlReparents++;
                }
#endif
                control.Parent?.Controls.Remove(control);
                layout.Controls.Add(control, column, row);
            }

            layout.SetColumn(control, column);
            layout.SetRow(control, row);
            layout.SetColumnSpan(control, columnSpan);
            layout.SetRowSpan(control, 1);
        }

        private bool IsDataViewDocked()
            => dataView?.IsDocked ?? true;

        private float GetHeaderLabelRequiredWidth(Label label, float scale, float fallbackWidth)
        {
            float scaledFallback = ScaleLayoutValue(fallbackWidth, scale);
            int dpi = label.DeviceDpi > 0 ? label.DeviceDpi : DeviceDpi;
            if (!_headerMeasurementCache.TryGetValue(label, out var cached) ||
                cached.Text != label.Text ||
                cached.FontFamily != label.Font.FontFamily.Name ||
                Math.Abs(cached.FontSize - label.Font.Size) > 0.01f ||
                cached.FontStyle != label.Font.Style ||
                cached.Padding != label.Padding ||
                cached.Margin != label.Margin ||
                cached.Dpi != dpi)
            {
                cached = new HeaderMeasurementCacheEntry(
                    label.Text,
                    label.Font.FontFamily.Name,
                    label.Font.Size,
                    label.Font.Style,
                    label.Padding,
                    label.Margin,
                    dpi,
                    HeaderSingleLineMetrics.Measure(label));
                _headerMeasurementCache[label] = cached;
            }

            var metrics = cached.Metrics;
            return Math.Max(scaledFallback, metrics.RequiredWidth);
        }

        private static bool UsesPortraitMainLayout(MainWindowResponsiveProfile profile)
            => profile == MainWindowResponsiveProfile.Portrait;

        private static bool UsesWideDesktopLayout(MainWindowResponsiveProfile profile)
            => profile == MainWindowResponsiveProfile.WideDesktop;

        private (int Columns, Enums.eColumnStacking StackingMode) GetSelectedRendererLayout()
        {
            int columns = Math.Clamp(MidsContext.Config?.Columns ?? 3, 2, 6);
            var stackingMode = columns == 3
                ? MidsContext.Config?.ColumnStackingMode ?? Enums.eColumnStacking.None
                : Enums.eColumnStacking.None;
            return (columns, stackingMode);
        }

        private BuildRendererLayoutMetrics MeasureRendererLayoutMetrics(int columns, Enums.eColumnStacking stackingMode, float masterScale = 1f)
            => drawing?.GetLayoutMetrics(columns, stackingMode, masterScale)
               ?? BuildRenderer.MeasureLayoutMetrics(columns, stackingMode, DeviceDpi > 0 ? DeviceDpi / 96f : 1f, masterScale);

        private static float ComputeCanvasMasterScale(int availableWidth, int preferredWidthAtOneX)
        {
            if (availableWidth <= 0 || preferredWidthAtOneX <= 0)
            {
                return 1f;
            }

            float rawScale = 1f + ((((float)availableWidth / preferredWidthAtOneX) - 1f) * RendererScaleIntensity);
            return Math.Clamp(rawScale, MinimumRendererMasterScale, MaximumRendererMasterScale);
        }

        private RendererLayoutCandidate CreateRendererLayoutCandidate(
            int columns,
            Enums.eColumnStacking stackingMode)
        {
            columns = Math.Clamp(columns, 2, 6);
            return new RendererLayoutCandidate(
                columns,
                stackingMode,
                MeasureRendererLayoutMetrics(columns, stackingMode, StandardRendererMasterScale),
                MeasureRendererLayoutMetrics(columns, stackingMode, MinimumRendererMasterScale));
        }

        private RendererDisplayLayoutState CreateRendererDisplayLayoutState(
            RendererLayoutCandidate candidate,
            int availableWidth,
            RendererFallbackReason fallbackReason = RendererFallbackReason.None)
        {
            var (requestedColumns, requestedStackingMode) = GetSelectedRendererLayout();
            int fitWidth = Math.Max(1, availableWidth);
            float masterScale = ComputeCanvasMasterScale(fitWidth, candidate.BaseMetrics.PreferredWidth);
            var scaledMetrics = MeasureRendererLayoutMetrics(candidate.Columns, candidate.StackingMode, masterScale);
            return new RendererDisplayLayoutState(
                requestedColumns,
                requestedStackingMode,
                candidate.Columns,
                candidate.StackingMode,
                fitWidth,
                candidate.MinimumScaleMetrics.MinimumWidth,
                DeviceDpi,
                masterScale,
                candidate.BaseMetrics,
                scaledMetrics,
                fallbackReason);
        }

        private RendererLayoutCandidate GetDefaultRendererLayoutCandidate()
            => CreateRendererLayoutCandidate(3, Enums.eColumnStacking.None);

        private RendererLayoutCandidate GetSelectedRendererLayoutCandidate()
            => EnumerateRendererLayoutCandidates(allowFallback: false).FirstOrDefault(GetDefaultRendererLayoutCandidate());

        private IEnumerable<RendererLayoutCandidate> EnumerateRendererLayoutCandidates(bool allowFallback)
        {
            var (selectedColumns, selectedStackingMode) = GetSelectedRendererLayout();
            var seen = new HashSet<(int Columns, Enums.eColumnStacking StackingMode)>();

            bool TryYield(
                int columns,
                Enums.eColumnStacking stackingMode,
                out RendererLayoutCandidate candidate)
            {
                columns = Math.Clamp(columns, 2, 6);
                if (!seen.Add((columns, stackingMode)))
                {
                    candidate = default;
                    return false;
                }

                candidate = CreateRendererLayoutCandidate(columns, stackingMode);
                return true;
            }

            if (TryYield(selectedColumns, selectedStackingMode, out var selected))
            {
                yield return selected;
            }

            if (!allowFallback)
            {
                yield break;
            }

            if (selectedStackingMode != Enums.eColumnStacking.None &&
                TryYield(selectedColumns, Enums.eColumnStacking.None, out var unstackedSelected))
            {
                yield return unstackedSelected;
            }

            for (int columns = selectedColumns - 1; columns >= 2; columns--)
            {
                if (TryYield(columns, Enums.eColumnStacking.None, out var fallback))
                {
                    yield return fallback;
                }
            }
        }

        private RendererDisplayLayoutState ResolveRendererDisplayLayout(int availableWidth, bool allowFallback)
        {
            int fitWidth = Math.Max(1, availableWidth);
            var candidates = EnumerateRendererLayoutCandidates(allowFallback).ToArray();
            if (candidates.Length == 0)
            {
                candidates = [GetDefaultRendererLayoutCandidate()];
            }

            var (requestedColumns, requestedStackingMode) = GetSelectedRendererLayout();
            var request = new RendererLayoutRequest(
                requestedColumns,
                requestedStackingMode,
                fitWidth,
                DeviceDpi,
                StandardRendererMasterScale);
            var fitCandidates = candidates
                .Select(candidate => new RendererLayoutFitCandidate(
                    candidate.Columns,
                    candidate.StackingMode,
                    candidate.MinimumScaleMetrics.MinimumWidth))
                .ToArray();
            int previousEffectiveColumns = _lastRendererDisplayLayout?.Columns ?? 0;
            int restorationMargin = ScalePx(
                RendererFallbackRestoreMarginLogical,
                DeviceDpi > 0 ? DeviceDpi / 96f : 1f);
            var resolution = RendererLayoutResolver.Resolve(
                request,
                fitCandidates,
                previousEffectiveColumns,
                restorationMargin);
            var selectedCandidate = candidates.First(candidate =>
                candidate.Columns == resolution.EffectiveColumns &&
                candidate.StackingMode == resolution.EffectiveStackingMode);
            return CreateRendererDisplayLayoutState(
                selectedCandidate,
                fitWidth,
                resolution.FallbackReason);
        }

        private int GetActionStripMinimumWidth()
            => (int)Math.Round(BaselineCombatStateToggleWidth + BaselineFlyoutGroupGap +
                               4f * BaselineUtilityButtonWidth +
                               (_hasPetActors ? BaselinePetButtonWidth : 0f) + ResponsiveRightShellChromeWidth);

        private int GetMainContentWidthBudget()
            => Math.Max(1, ClientSize.Width - mainLayoutPanel.Padding.Horizontal);

        private MainWindowResponsiveProfile GetResponsiveProfile()
        {
            if (_portraitLayoutEnabled)
            {
                return MainWindowResponsiveProfile.Portrait;
            }

            int mainContentWidth = GetMainContentWidthBudget();
            int leftColumnWidth = (int)Math.Round(BaselineMainLeftColumnWidth);
            int availableRightWidth = Math.Max(1, mainContentWidth - leftColumnWidth - (int)Math.Round(ResponsiveMainShellGap));
            int actionStripMinimumWidth = GetActionStripMinimumWidth();
            int summaryMinimumWidth = PlannerSummaryMinimumWidth;
            int summaryPreferredWidth = PlannerSummaryPreferredWidth;
            var selectedRenderer = GetSelectedRendererLayoutCandidate();
            var selectedRendererState = CreateRendererDisplayLayoutState(selectedRenderer, availableRightWidth);
            int standardRightMinimumWidth = Math.Max(actionStripMinimumWidth, selectedRenderer.MinimumScaleMetrics.MinimumWidth);
            int wideRightPreferredWidth = Math.Max(
                actionStripMinimumWidth,
                MeasureRendererLayoutMetrics(selectedRenderer.Columns, selectedRenderer.StackingMode, WideRendererTargetScale).PreferredWidth);
            int standardRequiredWidth = Math.Max(
                summaryMinimumWidth,
                leftColumnWidth + standardRightMinimumWidth + (int)Math.Round(ResponsiveMainShellGap));
            int standardComfortWidth = Math.Max(
                standardRequiredWidth,
                Math.Max(summaryPreferredWidth - 40, summaryMinimumWidth + 80));
            if (mainContentWidth < standardComfortWidth || selectedRendererState.MasterScale < StandardRendererMasterScale - 0.01f)
            {
                return MainWindowResponsiveProfile.LowResLaptop;
            }

            int widePreferredWidth = Math.Max(
                summaryPreferredWidth,
                leftColumnWidth + wideRightPreferredWidth + (int)Math.Round(ResponsiveWideSlackWidth));

            if (mainContentWidth >= widePreferredWidth && selectedRendererState.MasterScale >= WideRendererTargetScale - 0.01f)
            {
                return MainWindowResponsiveProfile.WideDesktop;
            }

            return MainWindowResponsiveProfile.StandardDesktop;
        }

        private void ConfigureRightActionStripColumns()
        {
            buttonsLayoutPanel.ColumnCount = 7;
            CountStyleCollectionReset();
            buttonsLayoutPanel.ColumnStyles.Clear();
            buttonsLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BaselineCombatStateToggleWidth));
            buttonsLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            buttonsLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, _hasPetActors ? BaselinePetButtonWidth : 0f));
            buttonsLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BaselineUtilityButtonWidth));
            buttonsLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BaselineUtilityButtonWidth));
            buttonsLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BaselineUtilityButtonWidth));
            buttonsLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BaselineUtilityButtonWidth));
        }

        private static void ApplyHeaderLabelStyle(Label label)
        {
            label.AutoEllipsis = true;
            label.AutoSize = false;
            label.Font = new Font("Segoe UI Semibold", 9.75F, FontStyle.Bold, GraphicsUnit.Point, 0);
            label.ForeColor = Color.White;
            label.Margin = new Padding(0, 0, 6, 0);
            label.Padding = Padding.Empty;
            label.FlatStyle = FlatStyle.Flat;
            label.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            label.UseMnemonic = false;
        }

        private void EnsureHeaderNameShell()
        {
            if (_nameInputShell is not null)
            {
                return;
            }

            _nameInputShell = CreateWorkspaceShell("headerNameShell", 1, Padding.Empty);
            _nameInputShell.CornerRadius = 6;
            _nameInputShell.Margin = new Padding(3, 6, 3, 6);
            _nameInputShell.ShowInnerBorder = false;
            _nameInputShell.Resize += (_, _) => LayoutHeaderNameInput();

            characterLayoutPanel.SuspendLayout();
            characterLayoutPanel.Controls.Remove(txtName);

            txtName.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            txtName.BorderStyle = BorderStyle.None;
            txtName.Margin = Padding.Empty;
            txtName.Font = new Font("Segoe UI Semibold", 9.25F, FontStyle.Bold, GraphicsUnit.Point, 0);

            _nameInputShell.Controls.Add(txtName);
            characterLayoutPanel.ResumeLayout(performLayout: false);
        }

        private void ApplyHeaderNameInputStyle()
        {
            var theme = ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;
            txtName.BackColor = Blend(theme.Card, theme.Background, 0.35f);
            txtName.ForeColor = theme.ValueText;
            _nameInputShell?.Invalidate();
        }

        private void LayoutHeaderNameInput()
        {
            if (_nameInputShell is null)
            {
                return;
            }

            int horizontalInset = Math.Max(8, _nameInputShell.Padding.Left);
            int availableWidth = Math.Max(1, _nameInputShell.ClientSize.Width - horizontalInset * 2);
            int textHeight = Math.Max(txtName.PreferredHeight, TextRenderer.MeasureText("Ag", txtName.Font).Height);
            int top = Math.Max(0, (_nameInputShell.ClientSize.Height - textHeight) / 2);

            txtName.SetBounds(horizontalInset, top, availableWidth, textHeight);
        }

        private int GetHeaderInteractiveHeight(float scale)
        {
            int baselineHeight = (int)Math.Round(BaselineHeaderInteractiveHeight);
            return Math.Max(baselineHeight, ScalePx(baselineHeight, scale));
        }

        private Padding GetHeaderInteractiveMargin(float scale)
        {
            int headerRowHeight = Math.Max(
                (int)Math.Round(BaselineHeaderContentHeight),
                ScalePx((int)Math.Round(BaselineHeaderContentHeight), scale));
            int interactiveHeight = GetHeaderInteractiveHeight(scale);
            int verticalInset = Math.Max(4, (headerRowHeight - interactiveHeight) / 2);
            return new Padding(3, verticalInset, 3, verticalInset);
        }

        private Padding GetHeaderDropDownMargin(float scale)
        {
            return new Padding(3, 6, 3, 0);
        }

        private void ApplyHeaderDropDownMetrics(MidsDropDownList dropDown, float scale)
        {
            dropDown.IntegralHeight = false;
            dropDown.Margin = GetHeaderDropDownMargin(scale);
            dropDown.Height = Math.Max(dropDown.PreferredHeight, GetHeaderInteractiveHeight(scale));
        }

        private static void ConfigureHeaderDropDownLayout(MidsDropDownList dropDown)
        {
            dropDown.Dock = DockStyle.None;
            dropDown.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            dropDown.IntegralHeight = false;
        }

        private void EnsureHeaderChromeHost()
        {
            if (_headerChromeHost is null)
            {
                _headerChromeHost = new Panel
                {
                    BackColor = OpaqueBodySurfaceColor,
                    Dock = DockStyle.Fill,
                    Margin = Padding.Empty,
                    Name = "headerChromeHost",
                    Padding = Padding.Empty
                };
                WinFormsBuffering.Enable(_headerChromeHost);

                mainLayoutPanel.SuspendLayout();
                mainLayoutPanel.Controls.Remove(characterLayoutPanel);
                characterLayoutPanel.Dock = DockStyle.None;
                characterLayoutPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                characterLayoutPanel.Margin = Padding.Empty;
                characterLayoutPanel.Location = Point.Empty;
                mainLayoutPanel.Controls.Add(_headerChromeHost, 0, 0);
                mainLayoutPanel.SetColumnSpan(_headerChromeHost, 2);
                mainLayoutPanel.ResumeLayout(performLayout: true);
                ApplyWindowSurfaceTheme();
            }
        }

        private float ApplyHeaderLayout(float metricsScale)
        {
            return ApplyPlannerChromeMetrics(GetHeaderGeometryScale(metricsScale));
        }

        private bool IsPlannerStaticMode()
            => NormalizePlannerBuildMode(MidsContext.Config?.BuildMode ?? Enums.dmModes.LevelUp) == Enums.dmModes.Respec;

        private float GetPlannerStaticLevelInputWidth(float scale)
            => ScaleLayoutValue(PlannerStaticLevelInputWidth, Math.Max(1f, scale));

        private float GetHeaderGeometryScale(float uiScale)
        {
            float dpiScale = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
            return Math.Max(0.1f, uiScale) * dpiScale;
        }

        private float GetPlannerStaticLevelLabelWidth(float scale)
            => GetHeaderLabelRequiredWidth(staticLevelLabel, Math.Max(1f, scale), 28f);

        private void ApplyPlannerModeHostMetrics(float scale, float? alignedLabelWidth = null)
        {
            if (_plannerModeHost is null || _plannerModeHost.ColumnStyles.Count < 4)
            {
                return;
            }

            float widthScale = Math.Max(1f, scale);
            _plannerModeHost.ColumnStyles[0].SizeType = SizeType.Absolute;
            _plannerModeHost.ColumnStyles[0].Width = alignedLabelWidth ?? ScaleLayoutValue(PlannerModeLabelWidth, widthScale);
            _plannerModeHost.ColumnStyles[2].SizeType = SizeType.Absolute;
            _plannerModeHost.ColumnStyles[2].Width = IsPlannerStaticMode() ? GetPlannerStaticLevelLabelWidth(widthScale) : 0f;
            _plannerModeHost.ColumnStyles[3].SizeType = SizeType.Absolute;
            _plannerModeHost.ColumnStyles[3].Width = IsPlannerStaticMode() ? GetPlannerStaticLevelInputWidth(widthScale) : 0f;
        }

        private int ResolveCompactPowerListHeight(float scale)
        {
            float desiredHeight = ClientSize.Height * CompactPowerListHeightRatio;
            float minimumHeight = ScaleLayoutValue(CompactPowerListMinHeight, scale);
            float maximumHeight = ScaleLayoutValue(CompactPowerListMaxHeight, scale);
            return (int)Math.Round(Math.Clamp(desiredHeight, minimumHeight, maximumHeight));
        }

        private int ResolveCompactPowerListHeight(MidsListView list, float scale)
        {
            int width = Math.Max(1, leftInnerLayoutPanel.ClientSize.Width - list.Margin.Horizontal);
            int preferredHeight = GetCachedPreferredListHeight(list, width);
            int minimumHeight = (int)Math.Round(ScaleLayoutValue(CompactPowerListMinHeight, scale));
            int maximumHeight = (int)Math.Round(ScaleLayoutValue(CompactPowerListMaxHeight, scale));
            return Math.Clamp(preferredHeight, minimumHeight, maximumHeight);
        }

        private int ResolveCompactPoolsSectionHeight(float scale)
        {
            float desiredHeight = ClientSize.Height * CompactPoolsSectionHeightRatio;
            float minimumHeight = ScaleLayoutValue(CompactPoolsSectionMinHeight, scale);
            float maximumHeight = ScaleLayoutValue(CompactPoolsSectionMaxHeight, scale);
            return (int)Math.Round(Math.Clamp(desiredHeight, minimumHeight, maximumHeight));
        }

        private static void ConsumeExcessHeight(ref int currentHeight, int minimumHeight, ref int excessHeight)
        {
            if (excessHeight <= 0)
            {
                return;
            }

            int reduction = Math.Min(Math.Max(0, currentHeight - minimumHeight), excessHeight);
            currentHeight -= reduction;
            excessHeight -= reduction;
        }

        private int ResolveCompactDataViewHeight(float scale, int minimumHeight)
        {
            float desiredHeight = ClientSize.Height * CompactDataViewHeightRatio;
            float maximumHeight = ScaleLayoutValue(CompactDataViewMaximumHeight, scale);
            return (int)Math.Round(Math.Clamp(desiredHeight, minimumHeight, Math.Max(minimumHeight, maximumHeight)));
        }

        private float ResolveCompactDataViewScale(float preferredScale, int availableHeight)
        {
            preferredScale = Math.Clamp(preferredScale, MidsDataView.MinimumResponsiveUiScale, MaximumUiScale);
            if (availableHeight <= 0)
            {
                return MidsDataView.MinimumResponsiveUiScale;
            }

            if (dataView.GetMinimumResponsiveHeight(preferredScale) <= availableHeight)
            {
                return preferredScale;
            }

            float minimumScale = MidsDataView.MinimumResponsiveUiScale;
            if (dataView.GetMinimumResponsiveHeight(minimumScale) >= availableHeight)
            {
                return minimumScale;
            }

            float low = minimumScale;
            float high = preferredScale;
            for (var i = 0; i < 8; i++)
            {
                float mid = (low + high) * 0.5f;
                if (dataView.GetMinimumResponsiveHeight(mid) <= availableHeight)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            return low;
        }

        private void ApplyLeftDetailsLayout(ResizeLayoutMode layoutMode, float scale, float metricsScale, bool sameModeLiveResize, bool captureExactMetrics)
        {
            leftInnerLayoutPanel.SuspendLayout();

            switch (layoutMode)
            {
                case ResizeLayoutMode.CompactTwoColumn:
                    EnsureCompactLeftDetailsStructure();
                    break;
                case ResizeLayoutMode.Portrait:
                    EnsurePortraitLeftDetailsStructure();
                    break;
                default:
                    EnsureStandardLeftDetailsStructure();
                    break;
            }

            UpdateLeftDetailsMetrics(layoutMode, scale, metricsScale, sameModeLiveResize, captureExactMetrics);
            leftInnerLayoutPanel.ResumeLayout(performLayout: false);
        }

        private void ApplyLeftWorkspaceLayout(ResizeLayoutMode layoutMode, float scale, float metricsScale, float poolRailWidth, bool sameModeLiveResize, bool captureExactMetrics)
        {
            if (_leftDetailsShell is null)
            {
                return;
            }

            leftLayoutPanel.SuspendLayout();

            switch (layoutMode)
            {
                case ResizeLayoutMode.CompactTwoColumn:
                    EnsureCompactWorkspaceStructure();
                    break;
                case ResizeLayoutMode.Portrait:
                    EnsurePortraitWorkspaceStructure();
                    break;
                default:
                    EnsureStandardWorkspaceStructure();
                    break;
            }

            UpdateWorkspaceMetrics(layoutMode, metricsScale, poolRailWidth, sameModeLiveResize, captureExactMetrics);
            leftLayoutPanel.ResumeLayout(performLayout: false);
        }

        private void EnsureStandardLeftDetailsStructure()
        {
            var needsRebuild =
                _leftDetailsStructureMode != ResizeLayoutMode.Standard
                || leftInnerLayoutPanel.ColumnStyles.Count != 2
                || leftInnerLayoutPanel.RowStyles.Count != 4;

            if (!needsRebuild)
            {
                return;
            }

            CountStructureRebuild();
            leftInnerLayoutPanel.SuspendLayout();
            DetachPortraitPowerSelectionContainer();
            leftInnerLayoutPanel.ColumnCount = 2;
            CountStyleCollectionReset();
            leftInnerLayoutPanel.ColumnStyles.Clear();
            leftInnerLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            leftInnerLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            leftInnerLayoutPanel.RowCount = 4;
            CountStyleCollectionReset();
            leftInnerLayoutPanel.RowStyles.Clear();
            leftInnerLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, BaselinePowerSetHeaderRowHeight));
            leftInnerLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, BaselinePowerSetDropDownRowHeight));
            leftInnerLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 33.3333321F));
            leftInnerLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 66.6666641F));

            AttachHeaderControl(leftInnerLayoutPanel, lblPrimary, 0, 0);
            AttachHeaderControl(leftInnerLayoutPanel, label1, 1, 0);
            AttachHeaderControl(leftInnerLayoutPanel, primaryDropDown, 0, 1);
            AttachHeaderControl(leftInnerLayoutPanel, secondaryDropDown, 1, 1);
            AttachHeaderControl(leftInnerLayoutPanel, primaryList, 0, 2);
            AttachHeaderControl(leftInnerLayoutPanel, secondaryList, 1, 2);
            if (IsDataViewDocked())
            {
                AttachHeaderControl(leftInnerLayoutPanel, dataView, 0, 3, 2);
                leftInnerLayoutPanel.SetColumnSpan(dataView, 2);
            }

            leftInnerLayoutPanel.ResumeLayout(performLayout: false);
            _leftDetailsStructureMode = ResizeLayoutMode.Standard;
        }

        private void EnsureCompactLeftDetailsStructure()
        {
            var needsRebuild =
                _leftDetailsStructureMode != ResizeLayoutMode.CompactTwoColumn
                || leftInnerLayoutPanel.ColumnStyles.Count != 2
                || leftInnerLayoutPanel.RowStyles.Count != 7;

            if (!needsRebuild)
            {
                return;
            }

            CountStructureRebuild();
            leftInnerLayoutPanel.SuspendLayout();
            DetachPortraitPowerSelectionContainer();
            leftInnerLayoutPanel.ColumnCount = 2;
            CountStyleCollectionReset();
            leftInnerLayoutPanel.ColumnStyles.Clear();
            leftInnerLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 1f));
            leftInnerLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 1f));
            leftInnerLayoutPanel.RowCount = 7;
            CountStyleCollectionReset();
            leftInnerLayoutPanel.RowStyles.Clear();
            for (var row = 0; row < 7; row++)
            {
                leftInnerLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 1f));
            }

            AttachHeaderControl(leftInnerLayoutPanel, lblPrimary, 0, 0);
            AttachHeaderControl(leftInnerLayoutPanel, primaryDropDown, 0, 1);
            AttachHeaderControl(leftInnerLayoutPanel, primaryList, 0, 2);
            AttachHeaderControl(leftInnerLayoutPanel, label1, 0, 3);
            AttachHeaderControl(leftInnerLayoutPanel, secondaryDropDown, 0, 4);
            AttachHeaderControl(leftInnerLayoutPanel, secondaryList, 0, 5);
            if (_poolShell is not null)
            {
                AttachHeaderControl(leftInnerLayoutPanel, _poolShell, 1, 0);
                leftInnerLayoutPanel.SetRowSpan(_poolShell, 6);
            }
            if (IsDataViewDocked())
            {
                AttachHeaderControl(leftInnerLayoutPanel, dataView, 0, 6, 2);
                leftInnerLayoutPanel.SetColumnSpan(dataView, 2);
            }

            leftInnerLayoutPanel.ResumeLayout(performLayout: false);
            _leftDetailsStructureMode = ResizeLayoutMode.CompactTwoColumn;
        }

        private MidsVScrollPanel EnsurePortraitPowerSelectionScrollPanel()
        {
            if (_portraitPowerSelectionScrollPanel is not null)
            {
                return _portraitPowerSelectionScrollPanel;
            }

            var shellContentColor = ResolveShellContentSurfaceColor();
            _portraitPowerSelectionScrollPanel = new MidsVScrollPanel
            {
                BackColor = shellContentColor,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Name = "portraitPowerSelectionScrollPanel",
                Padding = Padding.Empty,
                ScrollbarEnabled = true
            };
            _portraitPowerSelectionScrollPanel.ContentPanel.BackColor = shellContentColor;
            WinFormsBuffering.Enable(_portraitPowerSelectionScrollPanel);
            WinFormsBuffering.Enable(_portraitPowerSelectionScrollPanel.ContentPanel);
            return _portraitPowerSelectionScrollPanel;
        }

        private TableLayoutPanel EnsurePortraitPowerListStack()
        {
            if (_portraitPowerListStack is not null)
            {
                return _portraitPowerListStack;
            }

            _portraitPowerListStack = new TableLayoutPanel
            {
                BackColor = ResolveShellContentSurfaceColor(),
                ColumnCount = 1,
                Dock = DockStyle.None,
                GrowStyle = TableLayoutPanelGrowStyle.FixedSize,
                Location = Point.Empty,
                Margin = Padding.Empty,
                Name = "portraitPowerListStack",
                Padding = Padding.Empty,
                RowCount = 7
            };
            _portraitPowerListStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (var row = 0; row < 7; row++)
            {
                _portraitPowerListStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 1f));
            }

            WinFormsBuffering.Enable(_portraitPowerListStack);
            return _portraitPowerListStack;
        }

        private void DetachPortraitPowerSelectionContainer()
        {
            if (_portraitPowerSelectionScrollPanel?.Parent is Control scrollParent)
            {
                scrollParent.Controls.Remove(_portraitPowerSelectionScrollPanel);
            }

            if (_portraitPowerListStack?.Parent is Control parent)
            {
                parent.Controls.Remove(_portraitPowerListStack);
            }
        }

        private void EnsurePortraitLeftDetailsStructure()
        {
            var portraitPowerSelectionScrollPanel = EnsurePortraitPowerSelectionScrollPanel();
            var portraitPowerListStack = EnsurePortraitPowerListStack();
            var needsRebuild =
                _leftDetailsStructureMode != ResizeLayoutMode.Portrait
                || leftInnerLayoutPanel.ColumnStyles.Count != 2
                || leftInnerLayoutPanel.RowStyles.Count != 1
                || portraitPowerSelectionScrollPanel.Parent != leftInnerLayoutPanel
                || portraitPowerListStack.Parent != portraitPowerSelectionScrollPanel.ContentPanel
                || (IsDataViewDocked() && dataView.Parent != leftInnerLayoutPanel);

            if (!needsRebuild)
            {
                return;
            }

            CountStructureRebuild();
            leftInnerLayoutPanel.SuspendLayout();
            portraitPowerSelectionScrollPanel.SuspendLayout();
            portraitPowerSelectionScrollPanel.ContentPanel.SuspendLayout();
            portraitPowerListStack.SuspendLayout();
            leftInnerLayoutPanel.ColumnCount = 2;
            CountStyleCollectionReset();
            leftInnerLayoutPanel.ColumnStyles.Clear();
            leftInnerLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 1f));
            leftInnerLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            leftInnerLayoutPanel.RowCount = 1;
            CountStyleCollectionReset();
            leftInnerLayoutPanel.RowStyles.Clear();
            leftInnerLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            AttachHeaderControl(leftInnerLayoutPanel, portraitPowerSelectionScrollPanel, 0, 0);
            if (portraitPowerListStack.Parent != portraitPowerSelectionScrollPanel.ContentPanel)
            {
                portraitPowerListStack.Parent?.Controls.Remove(portraitPowerListStack);
                portraitPowerSelectionScrollPanel.ContentPanel.Controls.Add(portraitPowerListStack);
            }

            if (IsDataViewDocked())
            {
                AttachHeaderControl(leftInnerLayoutPanel, dataView, 1, 0);
            }

            AttachHeaderControl(portraitPowerListStack, lblPrimary, 0, 0);
            AttachHeaderControl(portraitPowerListStack, primaryDropDown, 0, 1);
            AttachHeaderControl(portraitPowerListStack, primaryList, 0, 2);
            AttachHeaderControl(portraitPowerListStack, label1, 0, 3);
            AttachHeaderControl(portraitPowerListStack, secondaryDropDown, 0, 4);
            AttachHeaderControl(portraitPowerListStack, secondaryList, 0, 5);
            if (_poolShell is not null)
            {
                AttachHeaderControl(portraitPowerListStack, _poolShell, 0, 6);
            }

            portraitPowerListStack.ResumeLayout(performLayout: false);
            portraitPowerSelectionScrollPanel.ContentPanel.ResumeLayout(performLayout: false);
            portraitPowerSelectionScrollPanel.ResumeLayout(performLayout: false);
            leftInnerLayoutPanel.ResumeLayout(performLayout: false);
            _leftDetailsStructureMode = ResizeLayoutMode.Portrait;
        }

        private void UpdateLeftDetailsMetrics(ResizeLayoutMode layoutMode, float scale, float metricsScale, bool sameModeLiveResize, bool captureExactMetrics)
        {
            float headerRowHeight = sameModeLiveResize && _leftDetailsExactLayout is { } exactSnapshot
                ? exactSnapshot.HeaderRowHeight
                : ScaleLayoutValue(BaselinePowerSetHeaderRowHeight, metricsScale);
            float dropDownRowHeight = sameModeLiveResize && _leftDetailsExactLayout is { } exactSnapshot2
                ? exactSnapshot2.DropDownRowHeight
                : GetRequiredDropDownRowHeight(BaselinePowerSetDropDownRowHeight, metricsScale, primaryDropDown, secondaryDropDown);

            if (layoutMode == ResizeLayoutMode.CompactTwoColumn)
            {
                primaryList.Scrollable = true;
                secondaryList.Scrollable = true;
                int preferredMinimumListHeight = (int)Math.Round(ScaleLayoutValue(CompactPowerListMinHeight, scale));
                int hardMinimumListHeight = (int)Math.Round(ScaleLayoutValue(CompactPowerListHardMinimumHeight, scale));
                int fixedChromeHeight = (int)Math.Round(headerRowHeight) * 2 + (int)Math.Round(dropDownRowHeight) * 2;
                int availableHeight = Math.Max(0, leftInnerLayoutPanel.ClientSize.Height);
                int maximumDataViewHeight = Math.Max(0, availableHeight - fixedChromeHeight - (preferredMinimumListHeight * 2));
                float dataViewScale = ResolveCompactDataViewScale(scale, maximumDataViewHeight);
                int minimumDataViewHeight = dataView.GetMinimumResponsiveHeight(dataViewScale);
                int dataViewHeight = ResolveCompactDataViewHeight(dataViewScale, minimumDataViewHeight);
                int remainingHeight = Math.Max(0, availableHeight - fixedChromeHeight - dataViewHeight);
                int primaryListHeight = Math.Max(preferredMinimumListHeight, remainingHeight / 2);
                int secondaryListHeight = Math.Max(preferredMinimumListHeight, remainingHeight - primaryListHeight);
                int excessHeight = fixedChromeHeight + dataViewHeight + primaryListHeight + secondaryListHeight - availableHeight;

                ConsumeExcessHeight(ref secondaryListHeight, hardMinimumListHeight, ref excessHeight);
                ConsumeExcessHeight(ref primaryListHeight, hardMinimumListHeight, ref excessHeight);
                ConsumeExcessHeight(ref dataViewHeight, minimumDataViewHeight, ref excessHeight);

                _pendingDataViewScale = dataViewScale;
                float availableWidth = Math.Max(0f, leftInnerLayoutPanel.ClientSize.Width);
                float minimumPowerColumnWidth = ScaleLayoutValue(CompactLeftPowerColumnWidth * 0.79f, scale);
                float poolColumnWidth = Math.Clamp(
                    availableWidth * 0.478f,
                    ScaleLayoutValue(214f, scale),
                    ScaleLayoutValue(258f, scale));
                if (availableWidth - poolColumnWidth < minimumPowerColumnWidth)
                {
                    poolColumnWidth = Math.Max(ScaleLayoutValue(198f, scale), availableWidth - minimumPowerColumnWidth);
                }

                float powerColumnWidth = Math.Max(1f, availableWidth - poolColumnWidth);
                leftInnerLayoutPanel.ColumnStyles[0].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.ColumnStyles[0].Width = powerColumnWidth;
                leftInnerLayoutPanel.ColumnStyles[1].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.ColumnStyles[1].Width = poolColumnWidth;

                leftInnerLayoutPanel.RowStyles[0].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[0].Height = headerRowHeight;
                leftInnerLayoutPanel.RowStyles[1].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[1].Height = dropDownRowHeight;
                leftInnerLayoutPanel.RowStyles[2].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[2].Height = primaryListHeight;
                leftInnerLayoutPanel.RowStyles[3].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[3].Height = headerRowHeight;
                leftInnerLayoutPanel.RowStyles[4].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[4].Height = dropDownRowHeight;
                leftInnerLayoutPanel.RowStyles[5].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[5].Height = secondaryListHeight;
                leftInnerLayoutPanel.RowStyles[6].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[6].Height = dataViewHeight;
            }
            else if (layoutMode == ResizeLayoutMode.Portrait)
            {
                int availableHeight = Math.Max(0, leftInnerLayoutPanel.ClientSize.Height);
                float dataViewScale = ResolveCompactDataViewScale(scale, availableHeight);
                _pendingDataViewScale = dataViewScale;

                float availableWidth = Math.Max(0f, leftInnerLayoutPanel.ClientSize.Width);
                float listColumnWidth = Math.Clamp(
                    availableWidth * 0.42f,
                    ScaleLayoutValue(PortraitPowerListColumnMinimumWidth, scale),
                    ScaleLayoutValue(PortraitPowerListColumnMaximumWidth, scale));
                listColumnWidth = Math.Clamp(listColumnWidth, 1f, Math.Max(1f, availableWidth - 1f));

                leftInnerLayoutPanel.ColumnStyles[0].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.ColumnStyles[0].Width = listColumnWidth;
                leftInnerLayoutPanel.ColumnStyles[1].SizeType = SizeType.Percent;
                leftInnerLayoutPanel.ColumnStyles[1].Width = 100f;

                leftInnerLayoutPanel.RowStyles[0].SizeType = SizeType.Percent;
                leftInnerLayoutPanel.RowStyles[0].Height = 100f;

                var portraitPowerSelectionScrollPanel = EnsurePortraitPowerSelectionScrollPanel();
                var portraitPowerListStack = EnsurePortraitPowerListStack();
                int minimumListHeight = (int)Math.Round(ScaleLayoutValue(PortraitPowerListMinimumHeight, scale));
                int hardMinimumListHeight = (int)Math.Round(ScaleLayoutValue(PortraitPowerListHardMinimumHeight, scale));
                int minimumPoolHeight = (int)Math.Round(ScaleLayoutValue(PortraitPoolSectionMinimumHeight, scale));
                int fallbackPoolHeight = (int)Math.Round(ScaleLayoutValue(PortraitPoolSectionMaximumHeight, scale));
                int fixedChromeHeight = ((int)Math.Round(headerRowHeight) + (int)Math.Round(dropDownRowHeight)) * 2;
                int measureWidth = Math.Max(1, (int)Math.Round(listColumnWidth) - SystemInformation.VerticalScrollBarWidth);
                int primaryListHeight = Math.Max(
                    minimumListHeight,
                    GetCachedPreferredListHeight(primaryList, measureWidth));
                int secondaryListHeight = Math.Max(
                    minimumListHeight,
                    GetCachedPreferredListHeight(secondaryList, measureWidth));
                int poolHeight = Math.Max(
                    minimumPoolHeight,
                    Math.Max(fallbackPoolHeight, midsvScrollPanel1.ContentPanel.Height + (_poolShell?.Padding.Vertical ?? 0)));
                int contentHeight = fixedChromeHeight + primaryListHeight + secondaryListHeight + poolHeight;

                if (contentHeight < availableHeight)
                {
                    int extraHeight = availableHeight - contentHeight;
                    primaryListHeight += extraHeight / 2;
                    secondaryListHeight += extraHeight - (extraHeight / 2);
                    contentHeight = availableHeight;
                }
                else
                {
                    primaryListHeight = Math.Max(hardMinimumListHeight, primaryListHeight);
                    secondaryListHeight = Math.Max(hardMinimumListHeight, secondaryListHeight);
                }

                portraitPowerListStack.RowStyles[0].SizeType = SizeType.Absolute;
                portraitPowerListStack.RowStyles[0].Height = headerRowHeight;
                portraitPowerListStack.RowStyles[1].SizeType = SizeType.Absolute;
                portraitPowerListStack.RowStyles[1].Height = dropDownRowHeight;
                portraitPowerListStack.RowStyles[2].SizeType = SizeType.Absolute;
                portraitPowerListStack.RowStyles[2].Height = primaryListHeight;
                portraitPowerListStack.RowStyles[3].SizeType = SizeType.Absolute;
                portraitPowerListStack.RowStyles[3].Height = headerRowHeight;
                portraitPowerListStack.RowStyles[4].SizeType = SizeType.Absolute;
                portraitPowerListStack.RowStyles[4].Height = dropDownRowHeight;
                portraitPowerListStack.RowStyles[5].SizeType = SizeType.Absolute;
                portraitPowerListStack.RowStyles[5].Height = secondaryListHeight;
                portraitPowerListStack.RowStyles[6].SizeType = SizeType.Absolute;
                portraitPowerListStack.RowStyles[6].Height = poolHeight;
                int stackWidth = Math.Max(
                    1,
                    portraitPowerSelectionScrollPanel.GetAvailableWidthForChildHeight(contentHeight));
                if (stackWidth <= 1)
                {
                    stackWidth = measureWidth;
                }

                portraitPowerListStack.Bounds = new Rectangle(0, 0, stackWidth, contentHeight);
                primaryList.Scrollable = false;
                secondaryList.Scrollable = false;
                portraitPowerSelectionScrollPanel.RecalculateLayout();
            }
            else
            {
                _pendingDataViewScale = scale;
                primaryList.Scrollable = true;
                secondaryList.Scrollable = true;
                leftInnerLayoutPanel.ColumnStyles[0].SizeType = SizeType.Percent;
                leftInnerLayoutPanel.ColumnStyles[0].Width = 50f;
                leftInnerLayoutPanel.ColumnStyles[1].SizeType = SizeType.Percent;
                leftInnerLayoutPanel.ColumnStyles[1].Width = 50f;

                leftInnerLayoutPanel.RowStyles[0].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[0].Height = headerRowHeight;
                leftInnerLayoutPanel.RowStyles[1].SizeType = SizeType.Absolute;
                leftInnerLayoutPanel.RowStyles[1].Height = dropDownRowHeight;
                leftInnerLayoutPanel.RowStyles[2].SizeType = SizeType.Percent;
                leftInnerLayoutPanel.RowStyles[2].Height = 33.3333321F;
                leftInnerLayoutPanel.RowStyles[3].SizeType = SizeType.Percent;
                leftInnerLayoutPanel.RowStyles[3].Height = 66.6666641F;
            }

            if (captureExactMetrics)
            {
                _leftDetailsExactLayout = new LeftDetailsLayoutSnapshot(headerRowHeight, dropDownRowHeight);
            }
        }

        private void EnsureStandardWorkspaceStructure()
        {
            if (_leftDetailsShell is null || _poolShell is null || _plannerControlBlock is null)
            {
                return;
            }

            var needsRebuild =
                _workspaceStructureMode != ResizeLayoutMode.Standard
                || leftLayoutPanel.ColumnStyles.Count != 2
                || leftLayoutPanel.RowStyles.Count != 2
                || _plannerControlBlock.Parent != leftLayoutPanel
                || _leftDetailsShell.Parent != leftLayoutPanel
                || _poolShell.Parent != leftLayoutPanel;

            if (!needsRebuild)
            {
                return;
            }

            CountStructureRebuild();
            leftLayoutPanel.SuspendLayout();
            leftLayoutPanel.ColumnCount = 2;
            CountStyleCollectionReset();
            leftLayoutPanel.ColumnStyles.Clear();
            leftLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            leftLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BaselinePoolRailWidth));
            leftLayoutPanel.RowCount = 2;
            CountStyleCollectionReset();
            leftLayoutPanel.RowStyles.Clear();
            leftLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, PlannerControlBlockHeight));
            leftLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            AttachHeaderControl(leftLayoutPanel, _plannerControlBlock, 0, 0, 2);
            AttachHeaderControl(leftLayoutPanel, _leftDetailsShell, 0, 1);
            AttachHeaderControl(leftLayoutPanel, _poolShell, 1, 1);
            leftLayoutPanel.SetColumnSpan(_plannerControlBlock, 2);
            leftLayoutPanel.SetColumnSpan(_leftDetailsShell, 1);
            leftLayoutPanel.SetRowSpan(_leftDetailsShell, 1);
            leftLayoutPanel.SetColumnSpan(_poolShell, 1);
            leftLayoutPanel.SetRowSpan(_poolShell, 1);
            leftLayoutPanel.PreferredGrowRow = 1;
            leftLayoutPanel.FlexibleRow = 1;
            leftLayoutPanel.ResumeLayout(performLayout: false);
            _workspaceStructureMode = ResizeLayoutMode.Standard;
        }

        private void EnsureCompactWorkspaceStructure()
        {
            if (_leftDetailsShell is null || _plannerControlBlock is null)
            {
                return;
            }

            var needsRebuild =
                _workspaceStructureMode != ResizeLayoutMode.CompactTwoColumn
                || leftLayoutPanel.ColumnStyles.Count != 1
                || leftLayoutPanel.RowStyles.Count != 2
                || _plannerControlBlock.Parent != leftLayoutPanel
                || _leftDetailsShell.Parent != leftLayoutPanel;

            if (!needsRebuild)
            {
                return;
            }

            CountStructureRebuild();
            leftLayoutPanel.SuspendLayout();
            leftLayoutPanel.ColumnCount = 1;
            CountStyleCollectionReset();
            leftLayoutPanel.ColumnStyles.Clear();
            leftLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            leftLayoutPanel.RowCount = 2;
            CountStyleCollectionReset();
            leftLayoutPanel.RowStyles.Clear();
            leftLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, PlannerControlBlockHeight));
            leftLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            AttachHeaderControl(leftLayoutPanel, _plannerControlBlock, 0, 0);
            AttachHeaderControl(leftLayoutPanel, _leftDetailsShell, 0, 1);
            leftLayoutPanel.SetColumnSpan(_leftDetailsShell, 1);
            leftLayoutPanel.SetRowSpan(_leftDetailsShell, 1);
            leftLayoutPanel.ResumeLayout(performLayout: false);
            _workspaceStructureMode = ResizeLayoutMode.CompactTwoColumn;
        }

        private void EnsurePortraitWorkspaceStructure()
        {
            if (_leftDetailsShell is null || _plannerControlBlock is null)
            {
                return;
            }

            var needsRebuild =
                _workspaceStructureMode != ResizeLayoutMode.Portrait
                || leftLayoutPanel.ColumnStyles.Count != 1
                || leftLayoutPanel.RowStyles.Count != 2
                || _plannerControlBlock.Parent != leftLayoutPanel
                || _leftDetailsShell.Parent != leftLayoutPanel;

            if (!needsRebuild)
            {
                return;
            }

            CountStructureRebuild();
            leftLayoutPanel.SuspendLayout();
            leftLayoutPanel.ColumnCount = 1;
            CountStyleCollectionReset();
            leftLayoutPanel.ColumnStyles.Clear();
            leftLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            leftLayoutPanel.RowCount = 2;
            CountStyleCollectionReset();
            leftLayoutPanel.RowStyles.Clear();
            leftLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, PlannerControlBlockHeight));
            leftLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            AttachHeaderControl(leftLayoutPanel, _plannerControlBlock, 0, 0);
            AttachHeaderControl(leftLayoutPanel, _leftDetailsShell, 0, 1);
            leftLayoutPanel.SetColumnSpan(_leftDetailsShell, 1);
            leftLayoutPanel.SetRowSpan(_leftDetailsShell, 1);
            leftLayoutPanel.ResumeLayout(performLayout: false);
            _workspaceStructureMode = ResizeLayoutMode.Portrait;
        }

        private void UpdateWorkspaceMetrics(ResizeLayoutMode layoutMode, float metricsScale, float poolRailWidth, bool sameModeLiveResize, bool captureExactMetrics)
        {
            if (layoutMode is ResizeLayoutMode.CompactTwoColumn or ResizeLayoutMode.Portrait)
            {
                leftLayoutPanel.ColumnStyles[0].SizeType = SizeType.Percent;
                leftLayoutPanel.ColumnStyles[0].Width = 100f;
                leftLayoutPanel.RowStyles[0].SizeType = SizeType.Absolute;
                leftLayoutPanel.RowStyles[0].Height = ScaleLayoutValue(PlannerControlBlockHeight, metricsScale);
                leftLayoutPanel.RowStyles[1].SizeType = SizeType.Percent;
                leftLayoutPanel.RowStyles[1].Height = 100f;
                return;
            }

            leftLayoutPanel.ColumnStyles[0].SizeType = SizeType.Percent;
            leftLayoutPanel.ColumnStyles[0].Width = 100f;
            leftLayoutPanel.ColumnStyles[1].SizeType = SizeType.Absolute;
            leftLayoutPanel.ColumnStyles[1].Width = poolRailWidth;
            leftLayoutPanel.RowStyles[0].SizeType = SizeType.Absolute;
            leftLayoutPanel.RowStyles[0].Height = ScaleLayoutValue(PlannerControlBlockHeight, metricsScale);
            leftLayoutPanel.RowStyles[1].SizeType = SizeType.Percent;
            leftLayoutPanel.RowStyles[1].Height = 100f;
        }

        private void UpdateWindowMinimumSize(MainWindowResponsiveProfile responsiveProfile)
        {
            if (!IsHandleCreated)
            {
                return;
            }

            var desiredMinimum = GetRequiredMinimumWindowSize(responsiveProfile);
            if (MinimumSize != desiredMinimum)
            {
                MinimumSize = desiredMinimum;
            }

            EnforceWindowMinimumSize(desiredMinimum);
        }

        private Size GetRequiredMinimumWindowSize(MainWindowResponsiveProfile responsiveProfile)
        {
            var desiredMinimum = UsesPortraitMainLayout(responsiveProfile)
                ? new Size(PortraitMinimumWindowWidth, PortraitMinimumWindowHeight)
                : new Size(LandscapeMinimumWindowWidth, LandscapeMinimumWindowHeight);

            if (!UsesPortraitMainLayout(responsiveProfile))
            {
                return desiredMinimum;
            }

            var workingArea = (IsHandleCreated ? Screen.FromControl(this) : Screen.PrimaryScreen)?.WorkingArea.Size;
            if (workingArea is not { Width: > 0, Height: > 0 })
            {
                return desiredMinimum;
            }

            return new Size(
                Math.Min(desiredMinimum.Width, workingArea.Value.Width),
                Math.Min(desiredMinimum.Height, workingArea.Value.Height));
        }

        private void EnforceWindowMinimumSize(Size minimumWindowSize)
        {
            if (WindowState != FormWindowState.Normal)
            {
                return;
            }

            int targetWidth = Math.Max(Width, minimumWindowSize.Width);
            int targetHeight = Math.Max(Height, minimumWindowSize.Height);
            if (targetWidth == Width && targetHeight == Height)
            {
                return;
            }

            Size = new Size(targetWidth, targetHeight);
        }

        private void ApplyNativeMinimumTrackSize(ref Message message)
        {
            var minMaxInfo = Marshal.PtrToStructure<WinApi.MINMAXINFO>(message.LParam);
            var minimumWindowSize = GetRequiredMinimumWindowSize(GetResponsiveProfile());
            minMaxInfo.ptMinTrackSize.X = minimumWindowSize.Width;
            minMaxInfo.ptMinTrackSize.Y = minimumWindowSize.Height;
            Marshal.StructureToPtr(minMaxInfo, message.LParam, fDeleteOld: false);
            message.Result = IntPtr.Zero;
        }

        private void EnsureWorkspaceShells()
        {
            EnsureLeftWorkspaceShells();
            EnsureRightBuildShell();
        }

        private void EnsureLeftWorkspaceShells()
        {
            if (_leftDetailsShell is null)
            {
                _leftDetailsShell = CreateWorkspaceShell("leftDetailsShell", 1, new Padding(10, 8, 10, 8));

                leftLayoutPanel.SuspendLayout();
                leftLayoutPanel.Controls.Remove(leftInnerLayoutPanel);
                leftInnerLayoutPanel.Dock = DockStyle.Fill;
                leftInnerLayoutPanel.Margin = Padding.Empty;
                _leftDetailsShell.Controls.Add(leftInnerLayoutPanel);
                leftLayoutPanel.Controls.Add(_leftDetailsShell, 0, 0);
                leftLayoutPanel.SetRowSpan(_leftDetailsShell, 2);
                leftLayoutPanel.ResumeLayout(performLayout: true);
            }

            if (_poolShell is null)
            {
                _poolShell = CreateWorkspaceShell("poolShell", 1, new Padding(6, 10, 6, 10));

                leftLayoutPanel.SuspendLayout();
                leftLayoutPanel.Controls.Remove(midsvScrollPanel1);
                midsvScrollPanel1.Dock = DockStyle.Fill;
                midsvScrollPanel1.Margin = Padding.Empty;
                _poolShell.Controls.Add(midsvScrollPanel1);
                leftLayoutPanel.Controls.Add(_poolShell, 1, 0);
                leftLayoutPanel.SetRowSpan(_poolShell, 2);
                leftLayoutPanel.ResumeLayout(performLayout: true);
            }
        }

        private void EnsureRightBuildShell()
        {
            if (_rightBuildShell is not null)
            {
                return;
            }

            _rightBuildShell = CreateWorkspaceShell("rightBuildShell", 2, new Padding(8, 8, 8, 8));
            _rightBuildShellLayout = new TableLayoutPanel
            {
                BackColor = ResolveShellContentSurfaceColor(),
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                RowCount = 3
            };
            _rightBuildShellLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _rightBuildShellLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, BaselineRightActionRowHeight));
            _rightBuildShellLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));
            _rightBuildShellLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            WinFormsBuffering.Enable(_rightBuildShellLayout);

            _layoutFallbackNoticeLabel = new Label
            {
                AccessibleDescription = "The selected power-grid column layout is temporarily reduced until the window is wide enough.",
                AccessibleName = "Power-grid layout notice",
                AccessibleRole = AccessibleRole.Alert,
                AutoEllipsis = true,
                AutoSize = false,
                BackColor = Color.FromArgb(68, 48, 8),
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(255, 211, 86),
                Margin = new Padding(0, 3, 0, 1),
                Name = "layoutFallbackNoticeLabel",
                Padding = new Padding(8, 0, 8, 0),
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft,
                UseMnemonic = false,
                Visible = false
            };
            tTip.SetToolTip(
                _layoutFallbackNoticeLabel,
                "This is a temporary display fallback. Widen the window to restore the selected column layout.");

            rightLayoutPanel.SuspendLayout();
            rightLayoutPanel.Controls.Remove(buttonsLayoutPanel);
            rightLayoutPanel.Controls.Remove(canvasScrollPanel);
            rightLayoutPanel.RowCount = 1;
            rightLayoutPanel.RowStyles.Clear();
            rightLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            buttonsLayoutPanel.Dock = DockStyle.Fill;
            buttonsLayoutPanel.Margin = Padding.Empty;
            canvasScrollPanel.Dock = DockStyle.Fill;
            canvasScrollPanel.Margin = new Padding(0, 4, 0, 0);

            _rightBuildShellLayout.Controls.Add(buttonsLayoutPanel, 0, 0);
            _rightBuildShellLayout.Controls.Add(_layoutFallbackNoticeLabel, 0, 1);
            _rightBuildShellLayout.Controls.Add(canvasScrollPanel, 0, 2);
            _rightBuildShell.Controls.Add(_rightBuildShellLayout);

            rightLayoutPanel.Controls.Add(_rightBuildShell, 0, 0);
            rightLayoutPanel.ResumeLayout(performLayout: true);
            ApplyWindowSurfaceTheme();
        }

        private static MidsWorkspaceShellPanel CreateWorkspaceShell(string name, int borderThickness, Padding padding)
            => new()
            {
                BackColor = Color.Transparent,
                BorderThickness = borderThickness,
                CornerRadius = 8,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Name = name,
                Padding = padding,
                ShowInnerBorder = true
            };

        private static Enums.dmModes NormalizePlannerBuildMode(Enums.dmModes buildMode)
            => ConfigData.NormalizePlannerBuildMode(buildMode);

        private void SyncPlannerModeToggle()
        {
            if (_plannerModeToggle is null)
            {
                return;
            }

            var plannerMode = NormalizePlannerBuildMode(MidsContext.Config?.BuildMode ?? Enums.dmModes.LevelUp);
            if (MidsContext.Config is not null && MidsContext.Config.BuildMode != plannerMode)
            {
                MidsContext.Config.BuildMode = plannerMode;
            }

            _syncingPlannerModeToggle = true;
            _plannerModeToggle.SelectedIndex = plannerMode switch
            {
                Enums.dmModes.LevelUp => 0,
                Enums.dmModes.Respec => 1,
                _ => 0
            };
            _syncingPlannerModeToggle = false;
        }

        private void SyncStaticLevelControl()
        {
            if (_staticLevelLabel is null || _staticLevelInput is null || MidsContext.Character is null)
            {
                return;
            }

            var isStaticMode = IsPlannerStaticMode();
            bool visibilityChanged = _staticLevelLabel.Visible != isStaticMode || _staticLevelInput.Visible != isStaticMode;
            _staticLevelLabel.Visible = isStaticMode;
            _staticLevelInput.Visible = isStaticMode;
            ApplyPlannerModeHostMetrics(GetHeaderGeometryScale(
                _lastLeftUiScale > 0f ? _lastLeftUiScale : 1f));

            if (!isStaticMode)
            {
                return;
            }

            _syncingStaticLevelInput = true;
            _staticLevelInput.Value = Math.Clamp(
                MidsContext.Character.GetEffectiveStaticBuildLevel() + 1,
                _staticLevelInput.Minimum,
                _staticLevelInput.Maximum);
            _syncingStaticLevelInput = false;

            if (visibilityChanged)
            {
                _plannerModeHost?.Invalidate(true);
            }
        }

        private void SyncPvModeToggle()
        {
            if (_pvModeToggle is null)
            {
                return;
            }

            bool isPvp = MidsContext.Config?.Inc.DisablePvE == true;
            _pvModeToggle.Text = isPvp ? "PvP" : "PvE";
            _pvModeToggle.IsSelected = isPvp;
            _pvModeToggle.Invalidate();
            _pvModeToggle.AccessibleName = $"Rules: {(isPvp ? "PvP" : "PvE")}";
            string nextRules = isPvp ? "PvE" : "PvP";
            _pvModeToggle.AccessibleDescription = $"Switch to {nextRules} rules.";
            tTip.SetToolTip(_pvModeToggle, $"{(isPvp ? "PvP" : "PvE")} rules active. Click to switch to {nextRules}.");
        }

        private void SyncCombatStateToggle()
        {
            if (_combatStateToggle is null)
            {
                return;
            }

            bool inCombat = MidsContext.Character?.CurrentBuild?.CombatContextState.InCombat == true;
            _combatStateToggle.Text = inCombat ? "In Combat" : "Out of Combat";
            _combatStateToggle.SwitchIsRight = inCombat;
            _combatStateToggle.Invalidate();
            _combatStateToggle.AccessibleName = $"Combat state: {(inCombat ? "In Combat" : "Out of Combat")}";
            _combatStateToggle.AccessibleDescription =
                $"Switch to {(inCombat ? "Out of Combat" : "In Combat")}.";
            tTip.SetToolTip(_combatStateToggle, inCombat
                ? "In Combat effects active. Click to switch to Out of Combat."
                : "Out of Combat effects active. Click to switch to In Combat. In Combat assumes attacking and being attacked, not that an attack hit.");
        }

        private void PopulateAlignmentDropDown()
        {
            using (_events.Suppress(true))
            {
                alignmentDropDown.BeginUpdate();
                alignmentDropDown.Items.Clear();
                alignmentDropDown.Items.AddRange(HeaderAlignmentOptions.Cast<object>().ToArray());
                alignmentDropDown.RefreshIcons();
                alignmentDropDown.EndUpdate();
            }
        }

        private void ConfigureAlignmentDropDownIcons()
        {
            alignmentDropDown.IconProvider = item =>
            {
                if (item is not Enums.Alignment alignment)
                {
                    return null;
                }

                var iconName = GetAlignmentIconName(alignment);
                return iconName != null &&
                       AssetManager.TryGetNamedAlignmentBitmap(iconName, out var icon)
                    ? icon.Bitmap
                    : null;
            };
        }

        private static string? GetAlignmentIconName(Enums.Alignment alignment)
            => alignment switch
            {
                Enums.Alignment.Hero => "hero_alignment.png",
                Enums.Alignment.Vigilante => "vigilante_alignment.png",
                Enums.Alignment.Villain => "villain_alignment.png",
                Enums.Alignment.Rogue => "rogue_alignment.png",
                _ => null
            };

        private static bool IsHeroSideAlignment(Enums.Alignment alignment)
            => AccoladeSideRules.IsHeroSideAlignment(alignment);

        private static bool IsVillainSideAlignment(Enums.Alignment alignment)
            => AccoladeSideRules.IsVillainSideAlignment(alignment);

        private static bool IsSameAlignmentSide(Enums.Alignment left, Enums.Alignment right)
            => AccoladeSideRules.IsSameAlignmentSide(left, right);

        private void SyncAlignmentDropDown()
        {
            if (MidsContext.Character is null)
            {
                return;
            }

            if (!Equals(alignmentDropDown.SelectedItem, MidsContext.Character.Alignment))
            {
                alignmentDropDown.SelectedItem = MidsContext.Character.Alignment;
            }
        }

        private int RemapFactionSpecificAccolades(Enums.Alignment previousAlignment, Enums.Alignment newAlignment)
        {
            if (MidsContext.Character?.CurrentBuild is null || IsSameAlignmentSide(previousAlignment, newAlignment))
            {
                return 0;
            }

            if (fAccolade is { IsDisposed: false })
            {
                fAccolade.Dispose();
            }

            var factionSpecificAccolades = frmAccolade.FactionSpecificAccolades();
            var sourceNames = IsHeroSideAlignment(previousAlignment)
                ? factionSpecificAccolades.Select(x => x.Hero).ToList()
                : factionSpecificAccolades.Select(x => x.Villain).ToList();
            var targetNames = IsHeroSideAlignment(newAlignment)
                ? factionSpecificAccolades.Select(x => x.Hero).ToList()
                : factionSpecificAccolades.Select(x => x.Villain).ToList();

            var accoladeMap = sourceNames
                .Zip(targetNames, KeyValuePair.Create)
                .ToDictionary(x => x.Key, x => x.Value);

            var selectedAccolades = MidsContext.Character.CurrentBuild.Powers
                .Where(x => x is { Power.InherentType: Enums.eGridType.Accolade })
                .Select(x => x?.Power)
                .Where(x => x is not null)
                .ToList();

            var updatedCount = 0;
            foreach (var accolade in selectedAccolades)
            {
                if (accolade is null || !accoladeMap.TryGetValue(accolade.DisplayName, out var targetDisplayName))
                {
                    continue;
                }

                var replacement = DatabaseAPI.Database.Power
                    .DefaultIfEmpty(null)
                    .FirstOrDefault(x => x is not null
                                         && x.FullName.StartsWith("Temporary_Powers.Accolades.")
                                         && x.DisplayName == targetDisplayName);

                if (replacement is null)
                {
                    continue;
                }

                MidsContext.Character.CurrentBuild.RemovePower(accolade);
                MidsContext.Character.CurrentBuild.AddPower(replacement, 49).StatInclude = true;
                updatedCount++;
            }

            return updatedCount;
        }

        private void ApplyBuildMode(Enums.dmModes buildMode)
        {
            if (MainModule.MidsController.Toon == null)
            {
                return;
            }

            buildMode = NormalizePlannerBuildMode(buildMode);

            if (buildMode == Enums.dmModes.Respec && MidsContext.Character is not null && !MidsContext.Character.HasExplicitBuildLevel)
            {
                MidsContext.Character.SetExplicitBuildLevel(Character.MaxLevel);
            }

            var preferenceChanged = MidsContext.Config.BuildMode != buildMode;
            MidsContext.Config.BuildMode = buildMode;
            if (preferenceChanged)
            {
            }

            if (buildMode == Enums.dmModes.LevelUp)
            {
                MainModule.MidsController.Toon.ClearInvalidInherentSlots();
            }

            SyncStaticLevelControl();
            MidsContext.Character?.ResetLevel();
            PowerModified(markModified: false);
            UpdateDmBuffer();
        }

        private void StaticLevelInput_ValueChanged(object? sender, EventArgs e)
        {
            if (_syncingStaticLevelInput || _staticLevelInput is null || MidsContext.Character is null)
            {
                return;
            }

            MidsContext.Character.SetExplicitBuildLevel(_staticLevelInput.Value - 1);
            MidsContext.Character.Validate();
            PowerModified(markModified: true);
            UpdateDmBuffer();
        }

        private void ApplyPvXMode(bool disablePvE)
        {
            var config = MidsContext.Config;
            bool previous = config.Inc.DisablePvE;
            if (previous == disablePvE)
            {
                SyncPvModeToggle();
                return;
            }

            config.Inc.DisablePvE = disablePvE;
            PersistMenuPreference(() => config.Inc.DisablePvE = previous,
                _persistPvModePreferenceOverride);
            SyncPvModeToggle();
            RefreshInfo();
        }

        private void InitializePoolSectionBindings()
        {
            _poolSections =
            [
                new PoolSectionBinding("Pool 1", 3, pool0Label, pool0DropDown, pool0List, 0, 1, 2),
                new PoolSectionBinding("Pool 2", 4, pool1Label, pool1DropDown, pool1List, 3, 4, 5),
                new PoolSectionBinding("Pool 3", 5, pool2Label, pool2DropDown, pool2List, 6, 7, 8),
                new PoolSectionBinding("Pool 4", 6, pool3Label, pool3DropDown, pool3List, 9, 10, 11),
                new PoolSectionBinding("Ancillary / Epic", 7, ancillaryLabel, ancillaryDropDown, ancillaryList, 12, 13, 14, true)
            ];

            foreach (var section in _poolSections)
            {
                section.Label.Margin = new Padding(2, section.Label.Margin.Top, 2, section.Label.Margin.Bottom);
                section.List.Scrollable = false;
                section.List.PaddingY = 1;
                section.List.LineSpacing = -1;
            }
        }

        private void ApplyPowerSetChromeSpacing()
        {
            ApplyPowerSetSectionChromeSpacing(primaryDropDown, primaryList, 3);
            ApplyPowerSetSectionChromeSpacing(secondaryDropDown, secondaryList, 3);

            foreach (var section in _poolSections)
            {
                ApplyPowerSetSectionChromeSpacing(section.DropDown, section.List, 2);
            }
        }

        private static void ApplyPowerSetSectionChromeSpacing(MidsDropDownList dropDown, MidsListView list, int horizontalInset)
        {
            dropDown.Margin = new Padding(horizontalInset, PowerSetChromeTopSpacing, horizontalInset, PowerSetChromeBottomSpacing);
            list.Margin = new Padding(horizontalInset, PowerSetChromeTopSpacing, horizontalInset, PowerSetChromeBottomSpacing);
        }

        private IEnumerable<PoolSectionBinding> StandardPoolSections()
            => _poolSections.Where(section => !section.IsAncillary);

        private PoolSectionBinding AncillaryPoolSection()
            => _poolSections.First(section => section.IsAncillary);

        private void OnResizeEnd(object? sender, EventArgs e)
        {
            _isInLiveResize = false;
            _pendingEndLiveResizeMetrics = true;
            _pendingResumeSmartLayout = true;
            QueueResizeFrame(forceExact: true);
        }

        private void MidsvScrollPanel1_AvailableClientWidthChanged(object? sender, int availableWidth)
        {
            if (availableWidth <= 0 || IsDisposed || Disposing)
            {
                return;
            }

            ApplyPoolRailWidth(availableWidth, performFullLayout: !_isInLiveResize);
        }

        private void CanvasScrollPanel_SizeChanged(object? sender, EventArgs e)
        {
            if (_rendererViewportDeferred)
            {
                QueueResizeFrame(forceExact: true);
            }
        }

        private void OnPetViewSliderUpdated()
        {
            FrmPetActorDetailsWindow?.UpdateData();
        }

        private void DataView_FloatChange()
        {
            _leftDetailsStructureMode = null;
            QueueResizeFrame(forceExact: true);
        }

        private void ApplyPoolRailWidth(int availableWidth, bool performFullLayout = true)
        {
            if (availableWidth <= 0)
            {
                return;
            }

            rightInnerLayoutPanel.Width = availableWidth;
            UpdatePoolRailSectionHeights(performFullLayout);
        }

        private void UpdatePoolRailSectionHeights(bool performFullLayout)
        {
            if (_poolSections.Length == 0 || rightInnerLayoutPanel.Width <= 0)
            {
                return;
            }

            int fixedRowHeight = rightInnerLayoutPanel.Padding.Vertical;
            foreach (var section in _poolSections)
            {
                fixedRowHeight += (int)Math.Ceiling(rightInnerLayoutPanel.RowStyles[section.LabelRowIndex].Height);
                fixedRowHeight += (int)Math.Ceiling(rightInnerLayoutPanel.RowStyles[section.DropDownRowIndex].Height);
            }

            var minimumListHeights = new int[_poolSections.Length];
            for (int index = 0; index < _poolSections.Length; index++)
            {
                var section = _poolSections[index];
                int proposedWidth = Math.Max(1,
                    rightInnerLayoutPanel.ClientSize.Width
                    - rightInnerLayoutPanel.Padding.Horizontal
                    - section.List.Margin.Horizontal);
                minimumListHeights[index] = Math.Max(
                    section.List.MinimumSize.Height,
                    GetCachedPreferredListHeight(section.List, proposedWidth) + section.List.Margin.Vertical);
            }

            int availableListHeight = Math.Max(0,
                midsvScrollPanel1.ClientSize.Height - midsvScrollPanel1.ContentBottomPadding - fixedRowHeight);
            int extraHeight = Math.Max(0, availableListHeight - minimumListHeights.Sum());
            int extraPerList = extraHeight / _poolSections.Length;
            int extraRemainder = extraHeight % _poolSections.Length;

            rightInnerLayoutPanel.SuspendLayout();
            for (int index = 0; index < _poolSections.Length; index++)
            {
                var section = _poolSections[index];
                var rowStyle = rightInnerLayoutPanel.RowStyles[section.ListRowIndex];
                rowStyle.SizeType = SizeType.Absolute;
                rowStyle.Height = minimumListHeights[index] + extraPerList + (index < extraRemainder ? 1 : 0);
            }
            rightInnerLayoutPanel.ResumeLayout(performLayout: performFullLayout);
        }

        private void RefreshPoolRailLayout(bool performFullLayout = true)
        {
            rightInnerLayoutPanel.AutoSize = true;
            rightInnerLayoutPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            ApplyPoolRailWidth(Math.Max(1, midsvScrollPanel1.AvailableClientWidth), performFullLayout);
            if (performFullLayout)
            {
                midsvScrollPanel1.RecalculateLayout();
            }
        }

        private void UpdateFooterSummary()
        {
            if (footerSummaryLabel.IsDisposed || footerBuildFileLabel.IsDisposed || footerTotalSlotsLabel.IsDisposed)
            {
                return;
            }

            UpdateFooterBuildFileName();

            var character = MidsContext.Character;
            if (character == null)
            {
                footerSummaryLabel.Text = "No active build";
                UpdateSlotBudgetPresentation();
                return;
            }

            var name = string.IsNullOrWhiteSpace(character.Name) ? "Unnamed Build" : character.Name.Trim();
            var archetype = character.Archetype?.DisplayName ?? "Unknown Archetype";
            var originText = originDropDown.SelectedItem?.ToString() ?? originDropDown.Text;
            originText = string.IsNullOrWhiteSpace(originText) ? "Unknown Origin" : originText;

            var primary = character.Powersets.ElementAtOrDefault(0)?.DisplayName;
            var secondary = character.Powersets.ElementAtOrDefault(1)?.DisplayName;
            var setPair = string.IsNullOrWhiteSpace(primary) || string.IsNullOrWhiteSpace(secondary)
                ? string.Empty
                : $"  |  {primary} / {secondary}";
            footerSummaryLabel.Text = $"{name}  |  Level {character.Level + 1} {originText} {archetype}{setPair}";
            tTip.SetToolTip(footerSummaryLabel, footerSummaryLabel.Text);
            UpdateSlotBudgetPresentation();
        }

        private void UpdateFooterBuildFileName()
        {
            if (footerBuildFileLabel.IsDisposed)
            {
                return;
            }

            var buildFile = LastFileName?.Trim();
            if (string.IsNullOrWhiteSpace(buildFile))
            {
                footerBuildFileLabel.Text = "Not yet saved";
                tTip.SetToolTip(footerBuildFileLabel, "This build has not been saved yet.");
                return;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(buildFile);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                fullPath = buildFile;
            }

            var fileName = Path.GetFileName(fullPath);
            footerBuildFileLabel.Text = string.IsNullOrWhiteSpace(fileName) ? fullPath : fileName;
            tTip.SetToolTip(footerBuildFileLabel, fullPath);
        }

        private void OnTitleUpdated(object? sender, EventArgs e)
        {
            UpdateTitleLabel();
        }

        public void UpdateTitle()
        {
            TitleUpdated?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateTitleLabel()
        {
            if (titleLabel.IsDisposed)
            {
                return;
            }

            var database = DatabaseAPI.Database;
            var issueText = database.PageVol > 0
                ? $"Issue {database.Issue} {database.PageVolText} {database.PageVol}"
                : $"Issue {database.Issue}";
            // Package trust is explained in Settings and the database manager, not as header decoration.
            titleLabel.Text = $"{DatabaseAPI.DatabaseName} • {issueText}";
            titleLabel.ForeColor = Color.White;
            Text = $"{MidsContext.AppName} v{MidsContext.DisplayVersionWithConfiguration} - {DatabaseAPI.DatabaseName} {issueText}";
        }

        #endregion

        #region Overrides

        private void ApplyWindowEffects()
        {
            WinApi.DisableSystemCaptionAndBorder(Handle);
            WinApi.SetWindowCornerPreference(Handle, WinApi.CornerPreference.Round);
            WinApi.SetWindowBackdropType(Handle, WinApi.BackdropTypes.MainWindow);
            ApplyShellIcon();
        }

        private void ApplyShellIcon()
        {
            if (!IsHandleCreated)
            {
                return;
            }

            _shellLargeIcon?.Dispose();
            _shellSmallIcon?.Dispose();

            var baseIcon = Resources.MRB_Icon_Concept;
            _shellLargeIcon = new System.Drawing.Icon(baseIcon, SystemInformation.IconSize);
            _shellSmallIcon = new System.Drawing.Icon(baseIcon, SystemInformation.SmallIconSize);

            ShowIcon = true;
            ShowInTaskbar = true;
            Icon = baseIcon;
            WinApi.SetWindowShellIcon(Handle, _shellSmallIcon.Handle, _shellLargeIcon.Handle);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyWindowEffects();
            QueueResizeFrame(forceExact: true);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            _shellLargeIcon?.Dispose();
            _shellLargeIcon = null;
            _shellSmallIcon?.Dispose();
            _shellSmallIcon = null;
            base.OnHandleDestroyed(e);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            _pendingClientSize = ClientSize;
            QueueResizeFrame();
        }

        private float ComputeLeftUiScale()
        {
            float widthRatio = Math.Max(0.01f, (float)ClientSize.Width / BaselineFormWidth);
            float heightRatio = Math.Max(0.01f, (float)ClientSize.Height / BaselineFormHeight);
            float blendedRatio = widthRatio * 0.70f + heightRatio * 0.30f;
            float rawScale = 1f + ((blendedRatio - 1f) * UiScaleIntensity);

            if (_portraitLayoutEnabled)
            {
                rawScale = Math.Min(rawScale, 1.15f);
            }

            return Math.Clamp(rawScale, MinimumUiScale, MaximumUiScale);
        }

        private static int ComputeScaleBucket(float scale)
            => (int)Math.Round(scale * LeftUiScaleBucketGranularity);

        private static ResizeLayoutMode GetResizeLayoutMode(MainWindowResponsiveProfile profile)
            => profile switch
            {
                MainWindowResponsiveProfile.Portrait => ResizeLayoutMode.Portrait,
                _ => ResizeLayoutMode.Standard
            };

        private bool IsSameProfileLiveResize(MainWindowResponsiveProfile profile, bool forceExact)
            => _isInLiveResize && !forceExact && profile == _lastResponsiveProfile;

        [Conditional("DEBUG")]
        private void CountStructureRebuild()
        {
#if DEBUG
            _debugStructureRebuilds++;
#endif
        }

        [Conditional("DEBUG")]
        private void CountStyleCollectionReset()
        {
#if DEBUG
            _debugStyleCollectionResets++;
#endif
        }

        private float ResolveResponsiveLeftWidth(MainWindowResponsiveProfile profile)
        {
            int mainContentWidth = GetMainContentWidthBudget();
            if (UsesPortraitMainLayout(profile))
            {
                return Math.Max(1f, mainContentWidth);
            }

            if (profile == MainWindowResponsiveProfile.LowResLaptop)
            {
                float compactMinimum = CompactMainLeftColumnWidth + (BaselinePoolRailWidth * 0.75f);
                return Math.Clamp(mainContentWidth * 0.40f, compactMinimum, BaselineMainLeftColumnWidth);
            }

            float maximumWidth = Math.Max(BaselineMainLeftColumnWidth, mainContentWidth * (UsesWideDesktopLayout(profile) ? 0.46f : 0.48f));
            float desiredWidth = BaselineMainLeftColumnWidth;
            if (UsesWideDesktopLayout(profile))
            {
                desiredWidth += Math.Max(0f, mainContentWidth - BaselineFormWidth) * 0.08f;
            }

            return Math.Clamp(desiredWidth, BaselineMainLeftColumnWidth, maximumWidth);
        }

        private float ResolveResponsivePoolRailWidth(MainWindowResponsiveProfile profile)
        {
            if (UsesPortraitMainLayout(profile))
            {
                return 0f;
            }

            return UsesWideDesktopLayout(profile)
                ? Math.Clamp(BaselinePoolRailWidth + 20f, BaselinePoolRailWidth, 244f)
                : BaselinePoolRailWidth;
        }

        private float ResolvePortraitTopPaneHeight(float headerRowHeight)
        {
            float availableHeight = Math.Max(0f, mainLayoutPanel.ClientSize.Height - headerRowHeight);
            float maximumHeight = Math.Min(
                PortraitTopPaneMaximumHeight,
                Math.Max(0f, availableHeight - PortraitBuildPaneMinimumHeight));
            if (maximumHeight < PortraitTopPaneMinimumHeight)
            {
                return maximumHeight;
            }

            float desiredHeight = availableHeight * PortraitTopPaneHeightRatio;
            return Math.Clamp(desiredHeight, PortraitTopPaneMinimumHeight, maximumHeight);
        }

        private void EnsureMainLayoutStructure(MainWindowResponsiveProfile profile)
        {
            bool portrait = UsesPortraitMainLayout(profile);
            bool needsRebuild = portrait
                ? mainLayoutPanel.ColumnStyles.Count != 1 || mainLayoutPanel.RowStyles.Count != 3
                : mainLayoutPanel.ColumnStyles.Count != 2 || mainLayoutPanel.RowStyles.Count != 2;

            if (!needsRebuild)
            {
                return;
            }

            CountStructureRebuild();
            mainLayoutPanel.SuspendLayout();
            mainLayoutPanel.ColumnCount = portrait ? 1 : 2;
            mainLayoutPanel.RowCount = portrait ? 3 : 2;
            CountStyleCollectionReset();
            mainLayoutPanel.ColumnStyles.Clear();
            CountStyleCollectionReset();
            mainLayoutPanel.RowStyles.Clear();

            if (portrait)
            {
                mainLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                mainLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, BaselineHeaderContentHeight));
                mainLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, PortraitTopPaneMinimumHeight));
                mainLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            }
            else
            {
                mainLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BaselineMainLeftColumnWidth));
                mainLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                mainLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, BaselineHeaderContentHeight));
                mainLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            }

            if (_headerChromeHost is not null)
            {
                mainLayoutPanel.SetColumn(_headerChromeHost, 0);
                mainLayoutPanel.SetRow(_headerChromeHost, 0);
                mainLayoutPanel.SetColumnSpan(_headerChromeHost, portrait ? 1 : 2);
            }

            mainLayoutPanel.SetColumn(leftLayoutPanel, 0);
            mainLayoutPanel.SetRow(leftLayoutPanel, portrait ? 1 : 1);
            mainLayoutPanel.SetColumnSpan(leftLayoutPanel, 1);

            mainLayoutPanel.SetColumn(rightLayoutPanel, portrait ? 0 : 1);
            mainLayoutPanel.SetRow(rightLayoutPanel, portrait ? 2 : 1);
            mainLayoutPanel.SetColumnSpan(rightLayoutPanel, 1);
            mainLayoutPanel.ResumeLayout(performLayout: false);
        }

        private void ApplyMainLayoutProfile(MainWindowResponsiveProfile profile, float headerRowHeight)
        {
            EnsureMainLayoutStructure(profile);

            bool portrait = UsesPortraitMainLayout(profile);
            float leftWidth = ResolveResponsiveLeftWidth(profile);
            mainLayoutPanel.RowStyles[0].SizeType = SizeType.Absolute;
            mainLayoutPanel.RowStyles[0].Height = headerRowHeight;

            if (portrait)
            {
                float topPaneHeight = ResolvePortraitTopPaneHeight(headerRowHeight);
                mainLayoutPanel.ColumnStyles[0].SizeType = SizeType.Percent;
                mainLayoutPanel.ColumnStyles[0].Width = 100f;
                mainLayoutPanel.RowStyles[1].SizeType = SizeType.Absolute;
                mainLayoutPanel.RowStyles[1].Height = topPaneHeight;
                mainLayoutPanel.RowStyles[2].SizeType = SizeType.Percent;
                mainLayoutPanel.RowStyles[2].Height = 100f;
                leftLayoutPanel.Margin = new Padding(3, 3, 0, 0);
                rightLayoutPanel.Margin = new Padding(3, 3, 0, 0);
            }
            else
            {
                mainLayoutPanel.ColumnStyles[0].SizeType = SizeType.Absolute;
                mainLayoutPanel.ColumnStyles[0].Width = leftWidth;
                mainLayoutPanel.ColumnStyles[1].SizeType = SizeType.Percent;
                mainLayoutPanel.ColumnStyles[1].Width = 100f;
                mainLayoutPanel.RowStyles[1].SizeType = SizeType.Percent;
                mainLayoutPanel.RowStyles[1].Height = 100f;
                leftLayoutPanel.Margin = new Padding(3, 3, 0, 0);
                rightLayoutPanel.Margin = new Padding(0, 3, 0, 0);
            }

            if (_headerChromeHost is not null)
            {
                mainLayoutPanel.SetColumnSpan(_headerChromeHost, portrait ? 1 : 2);
            }
        }

        private float GetLiveResizeMetricsScale(float scale, bool forceExact)
            => forceExact || !_isInLiveResize ? scale : Math.Max(0.01f, _liveResizeMetricsScale);

        private void BeginLiveResizeMetrics()
        {
            _liveResizeMetricsScale = _lastLeftUiScale > 0f ? _lastLeftUiScale : ComputeLeftUiScale();
            foreach (var control in EnumerateLiveResizeAwareControls())
            {
                control.BeginLiveResizeMetrics();
            }
        }

        private void EndLiveResizeMetrics()
        {
            foreach (var control in EnumerateLiveResizeAwareControls())
            {
                control.EndLiveResizeMetrics();
            }
        }

        private IEnumerable<ILiveResizeMetricsAware> EnumerateLiveResizeAwareControls()
        {
            var seen = new HashSet<Control>();
            foreach (var root in new Control?[] { leftLayoutPanel, buttonsLayoutPanel, _headerChromeHost })
            {
                if (root is null)
                {
                    continue;
                }

                foreach (var control in EnumerateScaleControls(root))
                {
                    if (control is not ILiveResizeMetricsAware liveResizeAware || !seen.Add(control))
                    {
                        continue;
                    }

                    yield return liveResizeAware;
                }
            }
        }

        private void QueueResizeFrame(bool forceExact = false)
        {
            _pendingClientSize = ClientSize;
            _resizeFrameForceExactPending |= forceExact;

            if (!IsHandleCreated)
            {
                return;
            }

            if (_resizeFrameQueued)
            {
                return;
            }

            _resizeFrameQueued = true;
            BeginInvoke(new Action(() =>
            {
                _resizeFrameQueued = false;
                var exact = _resizeFrameForceExactPending;
                _resizeFrameForceExactPending = false;
                ProcessResizeFrame(exact);
            }));
        }

        private void ProcessResizeFrame(bool forceExact = false)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            var pendingSize = _pendingClientSize.IsEmpty ? ClientSize : _pendingClientSize;
            if (pendingSize.Width <= 0 || pendingSize.Height <= 0)
            {
                return;
            }

            var responsiveProfile = GetResponsiveProfile();
            var layoutMode = GetResizeLayoutMode(responsiveProfile);
            if (!forceExact && pendingSize == _lastProcessedClientSize && responsiveProfile == _lastResponsiveProfile)
            {
                return;
            }

            float scale = ComputeLeftUiScale();

            if (forceExact && _pendingEndLiveResizeMetrics)
            {
                EndLiveResizeMetrics();
                _pendingEndLiveResizeMetrics = false;
            }

            if (forceExact && _pendingResumeSmartLayout)
            {
                leftLayoutPanel.SuspendSmartLayoutScheduling = false;
                leftLayoutPanel.RefreshSmartLayout();
                _pendingResumeSmartLayout = false;
            }

            float metricsScale = GetLiveResizeMetricsScale(scale, forceExact);
            bool sameModeLiveResize = IsSameProfileLiveResize(responsiveProfile, forceExact);

            int scaleBucket = ComputeScaleBucket(scale);
            bool scaleArtifactsChanged = forceExact
                || scaleBucket != _lastLeftUiScaleBucket
                || responsiveProfile != _lastResponsiveProfile
                || DeviceDpi != _lastLeftUiDpi;

            SuspendLayout();
            mainLayoutPanel.SuspendLayout();
            rightLayoutPanel.SuspendLayout();
            leftLayoutPanel.SuspendLayout();
            leftInnerLayoutPanel.SuspendLayout();
            rightInnerLayoutPanel.SuspendLayout();
            characterPanel.SuspendLayout();

            PrepareHeaderMeasurementScale(scale, metricsScale);
            ApplyLeftUiGeometry(scale, metricsScale, responsiveProfile, sameModeLiveResize, forceExact || !_isInLiveResize);

            if (scaleArtifactsChanged)
            {
                ApplyLeftUiScaleArtifacts(scale, metricsScale, layoutMode);
            }

            dataView.RefreshResponsiveLayout();

            var performFullLayout = !sameModeLiveResize;
            characterPanel.ResumeLayout(performLayout: performFullLayout);
            rightInnerLayoutPanel.ResumeLayout(performLayout: performFullLayout);
            leftInnerLayoutPanel.ResumeLayout(performLayout: performFullLayout);
            leftLayoutPanel.ResumeLayout(performLayout: performFullLayout);
            rightLayoutPanel.ResumeLayout(performLayout: performFullLayout);
            mainLayoutPanel.ResumeLayout(performLayout: performFullLayout);
            ResumeLayout(performLayout: performFullLayout);

            if (sameModeLiveResize)
            {
                _headerChromeHost?.PerformLayout();
                _plannerSummaryStrip?.PerformLayout();
                _plannerControlBlock?.PerformLayout();
                leftInnerLayoutPanel.PerformLayout();
                leftLayoutPanel.PerformLayout();
                rightInnerLayoutPanel.PerformLayout();
                buttonsLayoutPanel.PerformLayout();
                rightLayoutPanel.PerformLayout();
                mainLayoutPanel.PerformLayout();
#if DEBUG
                _debugSameModeLiveResizeFrames++;
#endif
            }

            // Font scaling and the parent layout may both change the available width
            // after ApplyPoolStackLayout measured the lists earlier in this frame.
            RefreshPoolRailLayout(performFullLayout: true);

            // Parent layout can temporarily leave the build viewport only a few pixels
            // wide. Measure and redraw after the panels have their final widths.
            if (drawing != null)
            {
                UpdateUiLayout(forceExact);
            }

            _headerChromeHost?.Invalidate();
            _nameInputShell?.Invalidate();
            _leftDetailsShell?.Invalidate();
            _poolShell?.Invalidate();
            _rightBuildShell?.Invalidate();
            canvasScrollPanel.Invalidate();
            canvas.Invalidate();

            _lastProcessedClientSize = pendingSize;
            _lastLayoutMode = layoutMode;
            _lastResponsiveProfile = responsiveProfile;
            _lastLeftUiScale = scale;
            if (forceExact || !_isInLiveResize)
            {
                _liveResizeMetricsScale = scale;
            }
            _lastLeftUiScaleBucket = scaleBucket;
            _lastLeftUiDpi = DeviceDpi;

#if DEBUG
            _debugProcessedResizeFrames++;
            Debug.WriteLine(
                $"[Resize] frame #{_debugProcessedResizeFrames} size={pendingSize.Width}x{pendingSize.Height} " +
                $"scale={scale:F3} bucket={scaleBucket} mode={layoutMode} profile={responsiveProfile} live={_isInLiveResize} exact={forceExact} " +
                $"sameModeLive={sameModeLiveResize} structureRebuilds={_debugStructureRebuilds} " +
                $"reparents={_debugControlReparents} styleClears={_debugStyleCollectionResets}");
#endif
        }

        private void ApplyLeftUiGeometry(float scale, float metricsScale, MainWindowResponsiveProfile responsiveProfile, bool sameModeLiveResize, bool captureExactMetrics)
        {
            var layoutMode = GetResizeLayoutMode(responsiveProfile);
            UpdateWindowMinimumSize(responsiveProfile);

            if (_rightBuildShellLayout is not null)
            {
                var actionRowHeight = sameModeLiveResize && _actionStripExactLayout is { } actionStripSnapshot
                    ? actionStripSnapshot.RowHeight
                    : ScaleLayoutValue(BaselineRightActionRowHeight, metricsScale);
                _rightBuildShellLayout.RowStyles[0].Height = actionRowHeight;
                if (captureExactMetrics)
                {
                    _actionStripExactLayout = new ActionStripLayoutSnapshot(
                        actionRowHeight,
                        sameModeLiveResize && _actionStripExactLayout is { } combatSnapshot
                            ? combatSnapshot.CombatStateToggleWidth
                            : ScaleLayoutValue(BaselineCombatStateToggleWidth, metricsScale));
                }
            }

            var headerContentHeight = ApplyHeaderLayout(metricsScale);
            var headerRowHeight = headerContentHeight +
                                  ScaleLayoutValue(
                                      PlannerSummaryVerticalInset,
                                      GetHeaderGeometryScale(metricsScale));
            ApplyMainLayoutProfile(responsiveProfile, headerRowHeight);
            ApplyPlannerControlWidths(scale, ResolveResponsiveLeftWidth(responsiveProfile));

            float poolRailWidth = ResolveResponsivePoolRailWidth(responsiveProfile);
            ApplyLeftWorkspaceLayout(layoutMode, scale, metricsScale, poolRailWidth, sameModeLiveResize, captureExactMetrics);
            ApplyLeftDetailsLayout(layoutMode, scale, metricsScale, sameModeLiveResize, captureExactMetrics);

            if (buttonsLayoutPanel.ColumnStyles.Count >= 7)
            {
                var combatStateToggleWidth = sameModeLiveResize && _actionStripExactLayout is { } combatStateSnapshot
                    ? combatStateSnapshot.CombatStateToggleWidth
                    : ScaleLayoutValue(BaselineCombatStateToggleWidth, metricsScale);
                buttonsLayoutPanel.ColumnStyles[0].Width = combatStateToggleWidth;
                _preferredUtilityActionWidth = ScaleLayoutValue(BaselineUtilityButtonWidth, scale);
                _preferredFlyoutGroupGap = ScaleLayoutValue(BaselineFlyoutGroupGap, metricsScale);
                for (int column = 3; column <= 6; column++)
                {
                    buttonsLayoutPanel.ColumnStyles[column].Width = _preferredUtilityActionWidth;
                }
                FitPetActionColumn();

                if (captureExactMetrics)
                {
                    var rowHeight = _rightBuildShellLayout?.RowStyles[0].Height ?? ScaleLayoutValue(BaselineRightActionRowHeight, metricsScale);
                    _actionStripExactLayout = new ActionStripLayoutSnapshot(
                        rowHeight,
                        combatStateToggleWidth);
                }
            }

            for (var i = 0; i < rightInnerLayoutPanel.RowStyles.Count; i++)
            {
                if (rightInnerLayoutPanel.RowStyles[i].SizeType != SizeType.Absolute) continue;
                rightInnerLayoutPanel.RowStyles[i].Height = ScaleLayoutValue(i % 3 switch
                {
                    0 => 20f,
                    1 => 26f,
                    _ => 114f
                }, metricsScale);
            }

            ApplyPoolStackLayout(scale, metricsScale, sameModeLiveResize, captureExactMetrics);
            if (layoutMode != ResizeLayoutMode.CompactTwoColumn)
            {
                if (_lastResponsiveProfile != responsiveProfile)
                {
                    leftLayoutPanel.RefreshSmartLayout();
                }
            }
        }

        private void ApplyLeftUiScaleArtifacts(float scale, float metricsScale, ResizeLayoutMode layoutMode)
        {
            bool useCompactSpacing = layoutMode != ResizeLayoutMode.Standard;
            ApplyWorkspaceShellScale(metricsScale, useCompactSpacing);
            ScaleLeftUiControlTree(leftLayoutPanel, scale, metricsScale);
            ScaleLeftUiControlTree(buttonsLayoutPanel, scale, metricsScale);
            // A previously hidden UserControl can defer font autoscaling until it is shown.
            petsEx.Margin = accoladesEx.Margin;
            if (_headerChromeHost is not null)
            {
                ScaleLeftUiControlTree(_headerChromeHost, scale, metricsScale);
            }

            if (IsDataViewDocked())
            {
                dataView.ApplyUiScale(_pendingDataViewScale);
            }
            if (layoutMode != ResizeLayoutMode.CompactTwoColumn)
            {
                leftLayoutPanel.RefreshSmartLayout();
            }
        }

        private static float ScaleLayoutValue(float value, float scale) => Math.Max(1f, (float)Math.Round(value * scale));

        private int ScalePx(int value, float scale) => Math.Max(1, (int)Math.Round(value * scale));

        private void ApplyWorkspaceShellScale(float scale, bool useCompactSpacing)
        {
            ApplyHeaderDropDownMetrics(atDropDown, scale);
            ApplyHeaderDropDownMetrics(originDropDown, scale);
            ApplyHeaderDropDownMetrics(alignmentDropDown, scale);
            ApplyPlannerModeHostMetrics(GetHeaderGeometryScale(scale));

            if (_nameInputShell is not null)
            {
                _nameInputShell.CornerRadius = ScalePx(6, scale);
                _nameInputShell.BorderThickness = Math.Max(1, (int)Math.Round(scale));
                _nameInputShell.Padding = ScalePadding(useCompactSpacing ? new Padding(8, 0, 8, 0) : new Padding(10, 0, 10, 0), scale);
                _nameInputShell.Margin = GetHeaderInteractiveMargin(scale);
                LayoutHeaderNameInput();
            }

            if (_leftDetailsShell is not null)
            {
                _leftDetailsShell.CornerRadius = ScalePx(8, scale);
                _leftDetailsShell.BorderThickness = Math.Max(1, (int)Math.Round(scale));
                _leftDetailsShell.Padding = ScalePadding(useCompactSpacing ? new Padding(8, 6, 8, 6) : new Padding(10, 8, 10, 8), scale);
                _leftDetailsShell.Margin = ScalePadding(new Padding(3, 3, 2, 3), scale);
            }

            if (_poolShell is not null)
            {
                _poolShell.CornerRadius = ScalePx(8, scale);
                _poolShell.BorderThickness = Math.Max(1, (int)Math.Round(scale));
                _poolShell.Padding = ScalePadding(useCompactSpacing ? new Padding(6, 8, 6, 8) : new Padding(6, 10, 6, 10), scale);
                _poolShell.Margin = ScalePadding(useCompactSpacing ? new Padding(3, 3, 0, 3) : new Padding(2, 3, 0, 3), scale);
            }

            rightInnerLayoutPanel.Padding = new Padding(0, 0, ScalePx((int)(useCompactSpacing ? 2f : BaselinePoolRailRightInset), scale), 0);

            if (_rightBuildShell is not null)
            {
                _rightBuildShell.CornerRadius = ScalePx(8, scale);
                _rightBuildShell.BorderThickness = Math.Max(1, (int)Math.Round(1.5f * scale));
                _rightBuildShell.Padding = ScalePadding(useCompactSpacing ? new Padding(6) : new Padding(8), scale);
                _rightBuildShell.Margin = ScalePadding(useCompactSpacing ? new Padding(2, 3, 0, 0) : new Padding(3, 3, 0, 0), scale);
            }
        }

        private Padding ScalePadding(Padding padding, float scale)
            => new(
                ScalePx(padding.Left, scale),
                ScalePx(padding.Top, scale),
                ScalePx(padding.Right, scale),
                ScalePx(padding.Bottom, scale));

        private static Color Blend(Color first, Color second, float amountSecond)
        {
            amountSecond = Math.Clamp(amountSecond, 0f, 1f);
            float amountFirst = 1f - amountSecond;
            return Color.FromArgb(
                (int)Math.Round(first.A * amountFirst + second.A * amountSecond),
                (int)Math.Round(first.R * amountFirst + second.R * amountSecond),
                (int)Math.Round(first.G * amountFirst + second.G * amountSecond),
                (int)Math.Round(first.B * amountFirst + second.B * amountSecond));
        }

        private void ScaleLeftUiControlTree(Control root, float scale, float metricsScale)
        {
            foreach (var control in EnumerateScaleControls(root))
            {
                var controlScale = _isInLiveResize && control is ILiveResizeMetricsAware ? metricsScale : scale;
                ApplyScaledFont(control, controlScale);

                switch (control)
                {
                    case MidsDropDownList dropDown:
                        dropDown.ApplyUiScale(scale);
                        break;

                    case MidsListView listView:
                        if (!_leftListMetrics.TryGetValue(listView, out var metrics))
                        {
                            metrics = (listView.ScrollBarWidth, listView.PaddingX, listView.PaddingY, listView.LineSpacing);
                            _leftListMetrics[listView] = metrics;
                        }

                        listView.ApplyUiMetrics(
                            ScalePx(metrics.ScrollBarWidth, scale),
                            ScalePx(metrics.PaddingX, scale),
                            Math.Max(0, (int)Math.Round(metrics.PaddingY * scale)),
                            (int)Math.Round(metrics.LineSpacing * scale));
                        break;

                    case MidsVectorButton button:
                        if (!_leftButtonCornerRadii.TryGetValue(button, out var radius))
                        {
                            radius = button.CornerRadius;
                            _leftButtonCornerRadii[button] = radius;
                        }

                        button.CornerRadius = ScalePx(radius, scale);
                        break;
                }
            }
        }

        private void ApplyScaledFont(Control control, float scale)
        {
            if (control.Font is null) return;
            if (!_leftUiFontSizes.TryGetValue(control, out var baseSize))
            {
                baseSize = control.Font.Size;
                _leftUiFontSizes[control] = baseSize;
            }

            var scaledSize = Math.Max(6f, baseSize * scale);
            if (Math.Abs(control.Font.Size - scaledSize) < 0.05f) return;

            control.Font = new Font(control.Font.FontFamily, scaledSize, control.Font.Style, control.Font.Unit,
                control.Font.GdiCharSet, control.Font.GdiVerticalFont);
        }

        private void ScaleCharacterPanelBounds(float scale)
        {
            foreach (Control control in characterPanel.Controls)
            {
                if (!_leftUiBounds.TryGetValue(control, out var bounds))
                {
                    bounds = control.Bounds;
                    _leftUiBounds[control] = bounds;
                }

                control.Bounds = new Rectangle(
                    ScalePx(bounds.X, scale),
                    ScalePx(bounds.Y, scale),
                    ScalePx(bounds.Width, scale),
                    ScalePx(bounds.Height, scale));
            }
        }

        private void ApplyPoolStackLayout(float scale, float metricsScale, bool sameModeLiveResize, bool captureExactMetrics)
        {
            EnsurePoolStackStructure();
            midsvScrollPanel1.ScrollbarEnabled = true;
            rightInnerLayoutPanel.AutoSize = true;
            rightInnerLayoutPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            float labelRowHeight = sameModeLiveResize && _poolStackExactLayout is { } exactSnapshot
                ? exactSnapshot.LabelRowHeight
                : ScaleLayoutValue(20f, metricsScale);
            float dropDownRowHeight = sameModeLiveResize && _poolStackExactLayout is { } exactSnapshot2
                ? exactSnapshot2.DropDownRowHeight
                : GetRequiredDropDownRowHeight(26f, metricsScale, _poolSections.Select(section => section.DropDown).ToArray());

            foreach (var section in _poolSections)
            {
                rightInnerLayoutPanel.RowStyles[section.LabelRowIndex].SizeType = SizeType.Absolute;
                rightInnerLayoutPanel.RowStyles[section.LabelRowIndex].Height = labelRowHeight;
                rightInnerLayoutPanel.RowStyles[section.DropDownRowIndex].SizeType = SizeType.Absolute;
                rightInnerLayoutPanel.RowStyles[section.DropDownRowIndex].Height = dropDownRowHeight;
                section.List.Scrollable = false;
            }

            if (captureExactMetrics)
            {
                _poolStackExactLayout = new PoolStackLayoutSnapshot(labelRowHeight, dropDownRowHeight);
            }

            RefreshPoolRailLayout(performFullLayout: !sameModeLiveResize);
        }

        private void EnsurePoolStackStructure()
        {
            if (_poolStackStructureInitialized)
            {
                return;
            }

            CountStructureRebuild();
            _poolStackStructureInitialized = true;
        }

        private static float GetRequiredDropDownRowHeight(float baselineHeight, float scale, params MidsDropDownList[] dropDowns)
        {
            float rowHeight = ScaleLayoutValue(baselineHeight, scale);
            foreach (var dropDown in dropDowns)
            {
                int preferredHeight = Math.Max(dropDown.Height, dropDown.PreferredHeight);
                int requiredHeight = preferredHeight + dropDown.Margin.Top + dropDown.Margin.Bottom;
                rowHeight = Math.Max(rowHeight, requiredHeight);
            }

            return rowHeight;
        }

        private static IEnumerable<Control> EnumerateScaleControls(Control root)
        {
            yield return root;

            foreach (Control child in root.Controls)
            {
                if (child is MidsDataView)
                {
                    continue;
                }

                foreach (var descendant in EnumerateScaleControls(child))
                {
                    yield return descendant;
                }
            }
        }

        #endregion

        #region Form Event Methods

        private void MainWindow2_Load(object? sender, EventArgs e)
        {
            if (MidsContext.Config is null) return;

            ThemeManager.SetTheme(MidsContext.Config.SelectedTheme);
            UpdateCheckedTheme();
            RestoreWindowPlacement(this, MidsContext.Config);

            NewToon(skipDraw: true);
            PowerModified(true);

            tsViewIOLevels.Checked = !MidsContext.Config.I9.HideIOLevels;
            tsViewRelative.Checked = MidsContext.Config.ShowEnhRel;
            tsViewSOLevels.Checked = MidsContext.Config.ShowSoLevels;
            tsViewSlotLevels.Checked = MidsContext.Config.ShowSlotLevels;
            tsViewRelativeAsSigns.Checked = MidsContext.Config.ShowRelSymbols;
            TsViewSelected();
            tsIODefault.Text = $"Saved Default ({MidsContext.Config.I9.DefaultIOLevel + 1})";

            GetBestDamageValues();

            DlgSave!.InitialDirectory = MidsContext.Config.BuildsPath;
            DlgOpen!.InitialDirectory = MidsContext.Config.BuildsPath;
            tsViewSlotLevels.Checked = MidsContext.Config.ShowSlotLevels;
            slotLevelsEx.ToggleState = MidsContext.Config.ShowSlotLevels switch
            {
                true => MidsVectorButton.States.ToggledOn,
                false => MidsVectorButton.States.ToggledOff
            };

            UpdateModeInfo();
            tsViewRelative.Checked = MidsContext.Config.ShowEnhRel;
            SyncPowerDetailPopupPreferenceUi();

            recipeEx.ToggleState = MidsContext.Config.PopupRecipes switch
            {
                true => MidsVectorButton.States.ToggledOn,
                false => MidsVectorButton.States.ToggledOff
            };
            SetColumns(MidsContext.Config.Columns < 1 ? 3 : MidsContext.Config.Columns, MidsContext.Config.Columns == 3 ? MidsContext.Config.ColumnStackingMode : Enums.eColumnStacking.None);
            UpdateCombatContextSummary();
            NewDraw();
            UpdateTitleLabel();

        }

        private void MainWindow2_Shown(object? sender, EventArgs e)
        {
            NewDraw();
            QueueDeferredCanvasLayoutSettle();
            QueueStartupReveal();

            var explicitBuildInput = TryGetCommandLineBuildPath(CommandArgs, out var commandLineBuild);
            if (explicitBuildInput)
            {
                TryLoadStartupBuild(commandLineBuild);
                return;
            }

            if (CommandArgs is { Length: > 0 } &&
                Uri.TryCreate(CommandArgs[0], UriKind.Absolute, out var uri) &&
                string.Equals(uri.Scheme, UriScheme, StringComparison.OrdinalIgnoreCase))
            {
                _ = RunSchemaCommands(CommandArgs[0]);
                return;
            }

            var recentBuild = GetLastBuildStartupPath(
                MidsContext.Config.DisableLoadLastFileOnStart,
                MidsContext.Config.LastFileName);
            if (!string.IsNullOrWhiteSpace(recentBuild) && File.Exists(recentBuild))
            {
                TryLoadStartupBuild(recentBuild);
            }
        }

        internal static bool TryGetCommandLineBuildPath(string[]? arguments, out string path)
        {
            path = string.Empty;
            if (arguments is not { Length: > 0 })
            {
                return false;
            }

            var candidate = arguments[0].Equals("-load", StringComparison.OrdinalIgnoreCase)
                ? string.Join(" ", arguments.Skip(1)).Trim()
                : arguments[0].Trim();
            if (string.IsNullOrWhiteSpace(candidate) || candidate.StartsWith("mrb://", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var extension = Path.GetExtension(candidate);
            if (!extension.Equals(".mbd", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".mxd", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".txt", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            path = candidate;
            return true;
        }

        internal static string? GetLastBuildStartupPath(bool loadLastDisabled, string? lastFileName) =>
            !loadLastDisabled && !string.IsNullOrWhiteSpace(lastFileName)
                ? lastFileName
                : null;

        private void TryLoadStartupBuild(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            var extension = Path.GetExtension(path);
            if (extension.Equals(".mbd", StringComparison.OrdinalIgnoreCase))
            {
                _ = LoadCharacterFile(path);
            }
            else if (extension.Equals(".mxd", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".txt", StringComparison.OrdinalIgnoreCase))
            {
                LoadLegacyOrGameFile(path);
            }
        }

        private void QueueStartupReveal()
        {
            if (_startupRevealQueued || _startupRevealCompleted)
            {
                return;
            }

            _startupRevealQueued = true;
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || !IsHandleCreated || _startupRevealCompleted)
                {
                    _startupRevealQueued = false;
                    return;
                }

                // Run one turn after the deferred resize/layout callback so the first visible frame is the settled UI.
                BeginInvoke(new Action(() =>
                {
                    _startupRevealQueued = false;

                    if (IsDisposed || !IsHandleCreated || _startupRevealCompleted)
                    {
                        return;
                    }

                    _startupRevealCompleted = true;
                    ProcessResizeFrame(forceExact: true);
                    Opacity = 1d;
                    Invalidate(true);
                    Update();
                    _startupReadySource.TrySetResult();
                }));
            }));
        }

        private void QueueDeferredCanvasLayoutSettle()
        {
            if (_canvasLayoutSettleQueued)
            {
                return;
            }

            _canvasLayoutSettleQueued = true;
            BeginInvoke(new Action(() =>
            {
                _canvasLayoutSettleQueued = false;

                if (IsDisposed || !IsHandleCreated || drawing is null || canvas.IsDisposed)
                {
                    return;
                }

                QueueResizeFrame(forceExact: true);
            }));
        }

        private void MainWindow2_Closing(object? sender, CancelEventArgs e)
        {
            e.Cancel = ShouldCancelClose();
            if (e.Cancel)
            {
                return;
            }

            _isAppClosing = true;
            ShutdownCombatContextWindow();
            SuppressMainWindowToolTips();
        }

        private void OnThemeChanged()
        {
            ApplyTheme();
            FrmPetActorDetailsWindow?.UpdateColorTheme(MidsContext.Character?.Alignment ?? Enums.Alignment.Hero);
            // Force the form to redraw its background and non-client areas
            Invalidate(true);
        }

        private void Title_MouseDown(object? sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                WinApi.ReleaseCapture();
                WinApi.SendMessage(Handle, LButtonDown, Caption, 0);
            }
        }

        private void BtnMaximize_Click(object? sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
                btnMaximize.IconChar = IconChar.WindowMaximize;
                tTip.SetToolTip(btnMaximize, "Maximize");
            }
            else
            {
                MaximumSize = Screen.FromControl(this).WorkingArea.Size;
                WindowState = FormWindowState.Maximized;
                btnMaximize.IconChar = IconChar.WindowRestore;
                tTip.SetToolTip(btnMaximize, "Restore");
            }
        }

        private void BtnMinimize_Click(object? sender, EventArgs e)
        {
            WindowState = FormWindowState.Minimized;
        }

        private void BtnClose_Click(object? sender, EventArgs e)
        {
            Close();
        }

        #endregion

        #region Initializers

        private void InitializeThemeMenu()
        {
            if (ViewToolStripMenuItem is null) return;

            _themeMenu = ViewToolStripMenuItem.DropDownItems
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(i => i == themeMenuItem);
            if (_themeMenu == null) return;

            PopulateThemeMenuItems();
        }

        private void InitializePopup()
        {
            _popupHost = new MidsPopupDisplay
            {
                BackColor = Color.Black,
                ColumnRight = false,
                Font = new Font("Segoe UI", 9.25f, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(96, 48, 255),
                Location = new Point(513, 490),
                Name = "Popup",
                Size = new Size(450, 203),
                TabIndex = 102,
                Visible = false
            };

            //_popup.MouseMove += Popup_MouseMove;

            Controls.Add(_popupHost);
            ApplyPopupScale(_lastMasterScale);
            _popupHost.BringToFront();
            _popupHost.Invalidate();
        }

        private void InitializePicker()
        {
            _i9Picker = new PickerControl
            {
                BackColor = Color.Black,
                ForeColor = Color.Blue,
                Location = new Point(20, 20),
                Name = "i9Picker",
                TabIndex = 83,
                Visible = false
            };

            _i9Picker.EnhancementPicked += I9Picker_EnhancementPicked;
            _i9Picker.ClearAllEnhancementsRequested += I9Picker_ClearAllEnhancements;
            _i9Picker.EnhancementSelectionCancelled += I9Picker_EnhancementSelectionCancelled;
            _i9Picker.HoverEnhancement += I9Picker_HoverEnhancement;
            _i9Picker.HoverSet += I9Picker_HoverSet;
            _i9Picker.HoverCleared += HidePopup;
            _i9Picker.MouseDown += I9Picker_MouseDown;
            _i9Picker.MouseEnter += I9Picker_MouseEnter;
            _i9Picker.KeyDown += I9Picker_KeyDown;

            Controls.Add(_i9Picker);
            _i9Picker.BringToFront();
            ApplyPickerScale();
        }

        #endregion

        #region Control Event Methods

        private void AtDropDown_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_events.IsSuppressed) return;
            var preservedAlignment = MidsContext.Character?.Alignment;
            NewToon(false, preservedAlignment: preservedAlignment);
            GetBestDamageValues();
            if (_frmCombatContext?.Visible == true)
            {
                _frmCombatContext.RefreshFromConfig();
            }

            UpdateFooterSummary();
        }

        private void OriginDropDown_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_events.IsSuppressed) return;
            MidsContext.Character.Origin = originDropDown.SelectedIndex;
            AssetManager.SetOrigin(originDropDown.SelectedItem);
            UpdateFooterSummary();
        }

        private void AlignmentDropDown_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_events.IsSuppressed || MidsContext.Character is null || alignmentDropDown.SelectedItem is not Enums.Alignment selectedAlignment)
            {
                return;
            }

            var previousAlignment = MidsContext.Character.Alignment;
            MidsContext.Character.Alignment = selectedAlignment;

            int remappedAccolades = RemapFactionSpecificAccolades(previousAlignment, selectedAlignment);
            if (remappedAccolades > 0)
            {
                PowerModified(markModified: true, redraw: false);
            }
            else
            {
                MidsContext.Character.Validate();
                UpdateFooterSummary();
            }

            RefreshInfo();
            fTotals2?.UpdateData();
            FrmPetActorDetailsWindow?.UpdateColorTheme(MidsContext.Character.Alignment);
            DoRedraw();
            RefreshActiveSpecialPowerFlyout();
        }

        private void txtName_TextChanged(object? sender, EventArgs e)
        {
            if (_events.IsSuppressed || MidsContext.Character == null)
            {
                return;
            }

            MidsContext.Character.Name = txtName.Text;
            UpdateFooterSummary();
        }

        private void PrimaryDropDown_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_events.IsSuppressed) return;
            ChangeSets();
            SyncPrimarySecondaryDropDowns();
            UpdatePowerLists();
            ProcessLocks();
            UpdateFooterSummary();
        }

        private void SecondaryDropDown_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_events.IsSuppressed) return;
            ChangeSets();
            SyncPrimarySecondaryDropDowns();
            UpdatePowerLists();
            ProcessLocks();
            UpdateFooterSummary();
        }

        private void PoolsDropDown_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_events.IsSuppressed) return;
            ChangeSets();
            SyncPoolDropDowns();
            UpdatePowerLists();
            ProcessLocks();
            UpdateFooterSummary();
        }

        private void AncillaryDropDown_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_events.IsSuppressed) return;
            ChangeSets();
            UpdatePowerLists();
            ProcessLocks();
            UpdateFooterSummary();
        }

        private void MListView_ItemHovered(object? sender, MidsListViewItemHoverEventArgs e)
        {
            if (sender is not MidsListView listView)
            {
                return;
            }

            if (e.Item is not PowerListViewItem item)
            {
                _interaction.ListHover = ListHoverState.None;
                HidePopup();
                return;
            }

            var bounds = MapRectToThis(listView, e.ItemBounds);
            var point = MapPointToThis(listView, e.Location);
            bool sameItem = ReferenceEquals(_interaction.ListHover.List, listView) &&
                            ReferenceEquals(_interaction.ListHover.Item, item);
            if (sameItem)
            {
                return;
            }

            _interaction.ListHover = new ListHoverState(listView, item, bounds, point);
            if (item.State != MidsItemState.Heading)
            {
                Info_Power(item.NIdPower);
            }

            ShowPopupForHover(_interaction.ListHover);
        }

        private void PrimaryList_ItemClicked(object? sender, MidsListViewItemClickEventArgs e)
        {
            if (sender is MidsListView listView && e.Item is PowerListViewItem item)
            {
                HandlePowerListClick(listView, item, e.Button);
            }
        }

        private void SecondaryList_ItemClicked(object? sender, MidsListViewItemClickEventArgs e)
        {
            if (sender is MidsListView listView && e.Item is PowerListViewItem item)
            {
                HandlePowerListClick(listView, item, e.Button);
            }
        }

        private void Pool0List_ItemClicked(object? sender, MidsListViewItemClickEventArgs e)
        {
            if (sender is MidsListView listView && e.Item is PowerListViewItem item)
            {
                HandlePowerListClick(listView, item, e.Button, (int)Enums.PowersetType.Pool0);
            }
        }

        private void Pool1List_ItemClicked(object? sender, MidsListViewItemClickEventArgs e)
        {
            if (sender is MidsListView listView && e.Item is PowerListViewItem item)
            {
                HandlePowerListClick(listView, item, e.Button, (int)Enums.PowersetType.Pool1);
            }
        }

        private void Pool2List_ItemClicked(object? sender, MidsListViewItemClickEventArgs e)
        {
            if (sender is MidsListView listView && e.Item is PowerListViewItem item)
            {
                HandlePowerListClick(listView, item, e.Button, (int)Enums.PowersetType.Pool2);
            }
        }

        private void Pool3List_ItemClicked(object? sender, MidsListViewItemClickEventArgs e)
        {
            if (sender is MidsListView listView && e.Item is PowerListViewItem item)
            {
                HandlePowerListClick(listView, item, e.Button, (int)Enums.PowersetType.Pool3);
            }
        }

        private void AncillaryList_ItemClicked(object? sender, MidsListViewItemClickEventArgs e)
        {
            if (sender is MidsListView listView && e.Item is PowerListViewItem item)
            {
                HandlePowerListClick(listView, item, e.Button);
            }
        }

        private void HandlePowerListClick(MidsListView list, PowerListViewItem item, MouseButtons button, int? fixedPowersetId = null)
        {
            if (item.State == MidsItemState.Heading)
            {
                return;
            }

            switch (button)
            {
                case MouseButtons.Left:
                    if (fixedPowersetId.HasValue)
                    {
                        PowerPicked((Enums.PowersetType)fixedPowersetId.Value, item.NIdPower);
                    }
                    else
                    {
                        PowerPicked(item.NIdSet, item.NIdPower);
                    }

                    if (ReferenceEquals(list, ancillaryList))
                    {
                        frmTotalsV2.SetTitle(fTotals2);
                    }
                    break;

                case MouseButtons.Right:
                    TogglePowerInfoLock(item.NIdPower);
                    break;
            }
        }

        private void I9Picker_EnhancementSelectionCancelled()
        {
            CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
        }

        private void I9Picker_EnhancementPicked(I9Slot? e)
        {
            int enhancingPower = EnhancingPower;
            int enhancingSlot = EnhancingSlot;
            if (e == null)
            {
                CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
                return;
            }

            e.RelativeLevel = I9Picker.View.RelLevel;
            ApplyEnhancementSlotMutation(enhancingPower, enhancingSlot, e, closePicker: true);
        }

        private void I9Picker_ClearAllEnhancements()
        {
            var power = MidsContext.Character?.CurrentBuild?.Powers.ElementAtOrDefault(EnhancingPower);
            if (power == null) return;
            var changed = power.ClearActiveEnhancements();
            CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
            CompleteBulkEnhancementEdit(changed);
        }

        private bool ApplyEnhancementSlotMutation(int enhancingPower, int enhancingSlot, I9Slot replacement, bool closePicker)
        {
            var build = MidsContext.Character?.CurrentBuild;
            if (build == null || enhancingSlot < 0 || enhancingPower < 0 || enhancingPower >= build.Powers.Count)
            {
                if (closePicker) CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
                return false;
            }

            var power = build.Powers[enhancingPower];
            if (power?.Slots == null || enhancingSlot >= power.SlotCount)
            {
                if (closePicker) CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
                return false;
            }

            if (!(build.EnhancementTest(enhancingSlot, enhancingPower, replacement.Enh) | replacement.Enh < 0))
            {
                if (closePicker) CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
                return false;
            }

            // Let popup visible when repeating enhancement
            if (!_gfxDrawing)
            {
                HidePopup();
            }

            var enhChanged = replacement.Enh != power.Slots[enhancingSlot].Enhancement.Enh;
            var hasProc = power.HasProc();
            var placed = (I9Slot)replacement.Clone();
            placed.RetainAcquisitionPlanFrom(power.Slots[enhancingSlot].Enhancement);
            power.Slots[enhancingSlot].Enhancement = placed;
            if (replacement.Enh > -1)
            {
                LastEnhPlaced = (I9Slot)replacement.Clone();
            }
            else
            {
                MidsContext.Character!.PEnhancementsList.Clear();
            }

            if (enhChanged)
            {
                // Keep the established StatInclude rules shared by picker placement and Data View removal.
                if (power.Power is { PowerType: Enums.ePowerType.Click, ClickBuff: false })
                {
                    power.StatInclude = true;
                }
                else
                {
                    if (replacement.Enh > -1)
                    {
                        if ((!hasProc && DatabaseAPI.Database.Enhancements[replacement.Enh].Probability == 0) ||
                            DatabaseAPI.Database.Enhancements[replacement.Enh].Probability > 0)
                        {
                            power.StatInclude = true;
                        }
                        else if (!power.CanIncludeForStats(MidsContext.Character.CurrentBuild))
                        {
                            power.StatInclude = false;
                        }
                    }
                    else if (!power.CanIncludeForStats(MidsContext.Character.CurrentBuild))
                    {
                        power.StatInclude = false;
                    }
                }
            }

            if (closePicker)
            {
                CloseEnhancementPicker(hidePopup: false, refreshInfo: false);
            }

            if (!_gfxDrawing)
            {
                FileModified = true;
                ClearTransientInteractionState();
                RedrawSinglePower(enhancingPower, ref power, singleDraw: true);
                canvas.Update();
                QueueDeferredMutationRefresh(
                    BuildMutationKind.Enhancement,
                    requiresValidation: true,
                    refreshHover: true);
            }

            return true;
        }

        private void I9Picker_MouseEnter(object? sender, EventArgs e)
        {
            if (I9Picker.Visible)
            {
                // Give focus to the control so when hitting ESC
                // one doesn't have to click on the picker first.
                I9Picker.Focus();
            }
        }

        private void I9Picker_HoverEnhancement(int e, PickerControl.EnhUniqueStatus? enhUniqueStatus)
        {
            var i9Slot = new I9Slot
            {
                Enh = e,
                IOLevel = I9Picker.CheckAndReturnIoLevel(e) - 1,
                Grade = I9Picker.View.GradeId,
                RelativeLevel = I9Picker.View.RelLevel
            };

            ShowPopupForHover(
                new PopupRequestKey(
                    PopupRequestKind.PickerEnhancementInfo,
                    HistoryIndex: PickerHID,
                    PowerIndex: i9Slot.Enh,
                    SlotIndex: (int)i9Slot.RelativeLevel,
                    ClassIndex: (int)i9Slot.Grade),
                () => ShowPopup(PickerHID, -1, -1, I9Picker.Bounds, i9Slot, -1, VerticalAlignment.Top, enhUniqueStatus));
        }

        private void I9Picker_HoverSet(int e)
        {
            ShowPopupForHover(
                new PopupRequestKey(PopupRequestKind.PickerSetInfo, HistoryIndex: PickerHID, SetIndex: e),
                () => ShowPopup(PickerHID, -1, -1, I9Picker.Bounds, null, e));
        }

        private void I9Picker_MouseDown(object? sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || EnhancingSlot <= -1)
            {
                return;
            }

            CloseEnhancementPicker(hidePopup: false, refreshInfo: true);
        }

        private void I9Picker_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Escape)
            {
                return;
            }

            CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
        }

        private void CloseEnhancementPicker(bool hidePopup, bool refreshInfo)
        {
            if (_i9Picker != null)
            {
                I9Picker.Visible = false;
            }

            _interaction.Picker = PickerSessionState.None;
            if (hidePopup)
            {
                HidePopup();
            }

            if (refreshInfo)
            {
                RefreshInfo();
            }
        }

        private void OpenEnhancementPicker(int powerIndex, int slotIndex, Rectangle anchorRect)
        {
            if (powerIndex < 0 || slotIndex < 0 || MidsContext.Character?.CurrentBuild == null)
            {
                return;
            }

            var powerEntry = MidsContext.Character.CurrentBuild.Powers[powerIndex];
            var enhancements = MainModule.MidsController.Toon?.GetEnhancements(powerIndex);
            if (powerEntry == null || enhancements == null)
            {
                return;
            }

            _interaction.Picker = new PickerSessionState(powerIndex, slotIndex, powerIndex, DateTime.Now.Ticks);
            HidePopup();

            I9Picker.SetData(powerEntry.NIDPower, powerEntry.Slots[slotIndex].Enhancement, enhancements, powerEntry, slotIndex);
            ApplyPickerScale();
            var point = PickerUsesPersistentOverlay
                ? GetPickerLocationWithPopupSpace(canvas, anchorRect)
                : GetAnchoredPickerLocation(canvas, anchorRect, Point.Empty);

            I9Picker.Location = point;
            I9Picker.BringToFront();
            I9Picker.Visible = true;
            I9Picker.Select();
        }

        private void RefreshAllPowerLists(bool performLayout = true)
        {
            UpdatePowerLists(performLayout);
        }

        private void RefreshBuildSurfaceAfterMutation(
            bool markModified,
            BuildMutationKind mutationKind,
            bool refreshPowerLists,
            bool redraw = true)
        {
            PowerModified(
                markModified,
                redraw,
                validateCharacter: false,
                refreshInfo: false,
                resizeCanvas: false);
            if (refreshPowerLists)
            {
                if (MidsContext.Character is { } character && StandardPoolSections().Any(section =>
                        (section.DropDown.SelectedItem as IPowerset)?.nID !=
                        character.Powersets[section.PowersetIndex]?.nID))
                {
                    SyncPoolDropDowns();
                }

                RefreshAllPowerLists(performLayout: false);
            }

            _interaction.ListHover = ListHoverState.None;
            _interaction.CanvasHover = BuildRenderer.BuildHitTestResult.None;
            HidePopup();

            if (EnhPickerActive && MidsContext.Character?.CurrentBuild != null)
            {
                bool pickerStillValid = EnhancingPower >= 0 &&
                                        EnhancingPower < MidsContext.Character.CurrentBuild.Powers.Count &&
                                        EnhancingSlot >= 0 &&
                                        EnhancingSlot < MidsContext.Character.CurrentBuild.Powers[EnhancingPower].Slots.Length;
                if (!pickerStillValid)
                {
                    CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
                }
            }

            QueueDeferredMutationRefresh(
                mutationKind,
                requiresValidation: true,
                refreshHover: true);
        }

        private int GetCachedPreferredListHeight(MidsListView list, int width)
        {
            width = Math.Max(1, width);
            var binding = _powerListBindingSignatures.TryGetValue(list, out var signature)
                ? signature
                : new BoundListSignature(GetDatabaseIdentity(), -1, string.Empty);
            var font = list.Font;
            if (_preferredListHeightCache.TryGetValue(list, out var cached) &&
                cached.Width == width &&
                cached.Dpi == list.DeviceDpi &&
                cached.ItemCount == list.Items.Count &&
                cached.LayoutSignature == list.PreferredHeightSignature &&
                cached.Binding == binding &&
                string.Equals(cached.FontName, font.Name, StringComparison.Ordinal) &&
                Math.Abs(cached.FontSize - font.Size) < 0.001f &&
                cached.FontStyle == font.Style)
            {
                return cached.Height;
            }

            var height = list.GetPreferredSize(new Size(width, int.MaxValue)).Height;
            _preferredListHeightCache[list] = new PreferredListHeightCacheEntry(
                width,
                list.DeviceDpi,
                font.Name,
                font.Size,
                font.Style,
                binding,
                list.Items.Count,
                list.PreferredHeightSignature,
                height);
            return height;
        }

        private void SelectBuildTarget(int powerIndex)
        {
            if (drawing == null || MidsContext.Character?.CurrentBuild == null || powerIndex < 0 ||
                powerIndex >= MidsContext.Character.CurrentBuild.Powers.Count)
            {
                return;
            }

            drawing.SelectedPowerIndex = powerIndex;
            MainModule.MidsController.Toon.RequestedLevel = MidsContext.Character.CurrentBuild.Powers[powerIndex].Level;
            RefreshAllPowerLists(performLayout: false);
            canvas.RequestFullRedraw();
        }

        private void HandleCanvasHover(Point location)
        {
            if (drawing == null || MidsContext.Character?.CurrentBuild == null)
            {
                return;
            }

            if (EnhPickerActive)
            {
                canvas.Cursor = Cursors.Default;
                drawing.HighlightSlot(-1);
                return;
            }

            var hit = canvas.HitTest(location);
            var previousHit = _interaction.CanvasHover;
            if (hit == previousHit)
            {
                // The target may be unchanged while its popup was hidden or disabled.
                // The popup request cache already reuses an open matching popup.
                ShowPopupForHover(hit);
                return;
            }

            _interaction.CanvasHover = hit;

            if (!hit.HasPower || hit.PowerIndex >= MidsContext.Character.CurrentBuild.Powers.Count)
            {
                canvas.Cursor = Cursors.Default;
                HidePopup();
                drawing.HighlightSlot(-1);
                return;
            }

            if (drawing.InterfaceMode != Enums.eInterfaceMode.PowerToggle)
            {
                drawing.HighlightSlot(hit.PowerIndex);
                canvas.Cursor = Cursors.Hand;
            }
            else
            {
                drawing.HighlightSlot(-1);
                canvas.Cursor = Cursors.Default;
            }

            bool hoverTargetChanged = previousHit.PowerIndex != hit.PowerIndex ||
                                      previousHit.EnhancementIndex != hit.EnhancementIndex;
            if (hoverTargetChanged)
            {
                var powerEntry = MidsContext.Character.CurrentBuild.Powers[hit.PowerIndex];
                if (hit.EnhancementIndex > -1 && hit.EnhancementIndex < powerEntry.Slots.Length)
                {
                    RefreshTabs(powerEntry.NIDPower, powerEntry.Slots[hit.EnhancementIndex].Enhancement,
                        powerEntry.Slots[hit.EnhancementIndex].Level, hit.PowerIndex);
                }
                else
                {
                    RefreshTabs(powerEntry.NIDPower, new I9Slot(), buildHistoryIdx: hit.PowerIndex);
                }
            }

            ShowPopupForHover(hit);
        }

        private void HandleCanvasClick(BuildRenderer.BuildHitTestResult hit, MouseButtons button, Keys modifiers)
        {
            if (drawing == null || MidsContext.Character?.CurrentBuild == null || !hit.HasPower ||
                hit.PowerIndex < 0 || hit.PowerIndex >= MidsContext.Character.CurrentBuild.Powers.Count)
            {
                return;
            }

            var powerEntry = MidsContext.Character.CurrentBuild.Powers[hit.PowerIndex];
            bool isPowerChosen = powerEntry.NIDPower > -1;
            int slotId = hit.EnhancementIndex;

            if (button == MouseButtons.Left)
            {
                if (MidsContext.EnhCheckMode)
                {
                    if (slotId > -1 && powerEntry.Slots[slotId].Enhancement.Enh >= 0)
                    {
                        powerEntry.Slots[slotId].Enhancement.Obtained = !powerEntry.Slots[slotId].Enhancement.Obtained;
                        FileModified = true;
                        fRecipe?.UpdateEnhObtained();
                        fSalvageHud?.UpdateEnhObtained();
                        RedrawSinglePower(hit.PowerIndex, ref powerEntry, true);
                        canvas.Invalidate(canvas.GetPowerAreaRect(hit.PowerIndex));
                    }
                    return;
                }

                if (drawing.InterfaceMode == Enums.eInterfaceMode.PowerToggle)
                {
                    if (isPowerChosen)
                    {
                        var toggleStatesBefore = BuildRenderer.CaptureToggleVisualStates(
                            MidsContext.Character.CurrentBuild.Powers);
                        bool stateChanged = false;
                        var mutationKind = BuildMutationKind.StatToggle;
                        if (powerEntry.CanIncludeForStats(MidsContext.Character.CurrentBuild))
                        {
                            if (powerEntry.StatInclude)
                            {
                                powerEntry.StatInclude = false;
                                powerEntry.Active = false;
                                stateChanged = true;
                            }
                            else
                            {
                                var eMutex = MainModule.MidsController.Toon.CurrentBuild.MutexV2(hit.PowerIndex);
                                if (eMutex == Enums.eMutex.NoConflict || eMutex == Enums.eMutex.NoGroup)
                                {
                                    powerEntry.StatInclude = true;
                                    powerEntry.Active = true;
                                    stateChanged = true;
                                }
                            }
                        }
                        else if (powerEntry.HasProc())
                        {
                            powerEntry.ProcInclude = !powerEntry.ProcInclude;
                            mutationKind = BuildMutationKind.ProcToggle;
                            stateChanged = true;
                        }

                        if (stateChanged)
                        {
                            CommitImmediatePowerMutation(
                                hit.PowerIndex,
                                ref powerEntry,
                                mutationKind,
                                requiresValidation: mutationKind != BuildMutationKind.ProcToggle,
                                toggleStatesBefore);
                        }
                    }
                    return;
                }

                if (hit.ToggleType != Enums.eToggleType.None)
                {
                    var toggleStatesBefore = BuildRenderer.CaptureToggleVisualStates(
                        MidsContext.Character.CurrentBuild.Powers);
                    switch (hit.ToggleType)
                    {
                        case Enums.eToggleType.Stat:
                            if (powerEntry.StatInclude)
                            {
                                powerEntry.StatInclude = false;
                                powerEntry.Active = false;
                            }
                            else
                            {
                                var eMutex = MainModule.MidsController.Toon.CurrentBuild.MutexV2(hit.PowerIndex);
                                if (eMutex == Enums.eMutex.NoConflict || eMutex == Enums.eMutex.NoGroup)
                                {
                                    powerEntry.StatInclude = true;
                                    powerEntry.Active = true;
                                }
                            }
                            CommitImmediatePowerMutation(
                                hit.PowerIndex,
                                ref powerEntry,
                                BuildMutationKind.StatToggle,
                                requiresValidation: true,
                                toggleStatesBefore);
                            break;

                        case Enums.eToggleType.Proc:
                            powerEntry.ProcInclude = !powerEntry.ProcInclude;
                            CommitImmediatePowerMutation(
                                hit.PowerIndex,
                                ref powerEntry,
                                BuildMutationKind.ProcToggle,
                                requiresValidation: false,
                                toggleStatesBefore);
                            break;
                    }

                    LastClickPlacedSlot = false;
                    return;
                }

                if (modifiers == (Keys.Shift | Keys.Control))
                {
                    EditAccoladesOrTemps(hit.PowerIndex);
                    return;
                }

                if (modifiers == Keys.Alt)
                {
                    MainModule.MidsController.Toon?.BuildPower(
                        powerEntry.NIDPowerset,
                        powerEntry.NIDPower,
                        preferredHistoryIndex: -1,
                        noPoolShuffle: false,
                        deferValidation: true);
                    RefreshBuildSurfaceAfterMutation(
                        markModified: true,
                        mutationKind: BuildMutationKind.Power,
                        refreshPowerLists: true);
                    LastClickPlacedSlot = false;
                    return;
                }

                if (modifiers == Keys.Shift && slotId > -1)
                {
                    if (MidsContext.Config.BuildMode == Enums.dmModes.LevelUp)
                    {
                        MainModule.MidsController.Toon.RequestedLevel = powerEntry.Slots[slotId].Level;
                        MidsContext.Character.ResetLevel();
                    }
                    MainModule.MidsController.Toon?.BuildSlot(hit.PowerIndex, slotId, deferValidation: true);
                    RefreshBuildSurfaceAfterMutation(
                        markModified: true,
                        mutationKind: BuildMutationKind.Slot,
                        refreshPowerLists: false);
                    LastClickPlacedSlot = false;
                    return;
                }

                if (EnhPickerActive || hit.Area == BuildRenderer.BuildHitArea.EnhancementSlot)
                {
                    return;
                }

                if (!isPowerChosen && powerEntry.Level > -1)
                {
                    SelectBuildTarget(hit.PowerIndex);
                    return;
                }

                if (MainModule.MidsController.Toon.BuildSlot(hit.PowerIndex, deferValidation: true) > -1)
                {
                    RefreshBuildSurfaceAfterMutation(
                        markModified: false,
                        mutationKind: BuildMutationKind.Slot,
                        refreshPowerLists: false);
                    LastClickPlacedSlot = true;
                }
                else
                {
                    LastClickPlacedSlot = false;
                }

                return;
            }

            if (button == MouseButtons.Right)
            {
                if (modifiers == Keys.Shift)
                {
                    StartFlip(hit.PowerIndex);
                }
                else if (slotId > -1)
                {
                    OpenEnhancementPicker(hit.PowerIndex, slotId, hit.AnchorRect);
                }
                else if (isPowerChosen)
                {
                    TogglePowerInfoLock(powerEntry.NIDPower, noLevel: true, buildHistoryIdx: hit.PowerIndex);
                }

                LastClickPlacedSlot = false;
                return;
            }

            if (button == MouseButtons.Middle && slotId > -1 && !MidsContext.Config.DisableRepeatOnMiddleClick)
            {
                EnhancingSlot = slotId;
                EnhancingPower = hit.PowerIndex;
                _gfxDrawing = true;
                I9Picker_EnhancementPicked(GetRepeatEnhancement(hit.PowerIndex, slotId));
                _gfxDrawing = false;
                EnhancementModified();
                canvas.Invalidate();
            }
        }

        private void Canvas_DragDrop(object sender, DragEventArgs e)
        {
            if (MidsContext.Config.ColumnStackingMode != Enums.eColumnStacking.None)
            {
                return;
            }

            if (!sender.Equals(canvas))
            {
                return;
            }

            canvas.AllowDrop = false;
            ControlPaint.DrawReversibleFrame(dragRect, Color.White, FrameStyle.Thick);
            oldDragRect = Rectangle.Empty;
            dragRect = Rectangle.Empty;
            var iValue1 = e.X + xCursorOffset;
            var iValue2 = e.Y + yCursorOffset;
            dragFinishPower = canvas.WhichSlot(iValue1, iValue2);
            if (dragStartSlot != -1)
            {
                dragFinishSlot = canvas.WhichEnh(iValue1, iValue2);
                if (dragFinishSlot == 0)
                {
                    ShowThemedMessage(
                        "You cannot change the level of any power's automatic slot.",
                        "Automatic Slot",
                        icon: MessageBoxEx.MessageBoxExIcon.Warning);
                }
                else
                {
                    SlotLevelSwap(dragStartPower, dragStartSlot, dragFinishPower, dragFinishSlot);
                }
            }
            else if ((e.KeyState & 4) > 0)
            {
                PowerMoveByUser(dragStartPower, dragFinishPower);
            }
            else
            {
                PowerSwapByUser(dragStartPower, dragFinishPower);
            }
        }

        private void Canvas_DragEnter(object sender, DragEventArgs e)
        {
            if (MidsContext.Config.ColumnStackingMode != Enums.eColumnStacking.None)
            {
                return;
            }

            e.Effect = sender.Equals(canvas) ? DragDropEffects.Move : DragDropEffects.None;
        }

        private void Canvas_DragOver(object sender, DragEventArgs e)
        {
            if (MidsContext.Config.ColumnStackingMode != Enums.eColumnStacking.None)
            {
                return;
            }

            Point position;
            int num1;
            if (sender.Equals(canvas))
            {
                if (!dragRect.IsEmpty)
                {
                    var top = dragRect.Top;
                    position = Cursor.Position;
                    var num2 = position.Y - dragYOffset;
                    var num3 = top != num2 ? 1 : 0;
                    var left = dragRect.Left;
                    position = Cursor.Position;
                    var num4 = position.X - dragXOffset;
                    var num5 = left != num4 ? 1 : 0;
                    num1 = (num3 | num5) == 0 ? 1 : 0;
                }
                else
                {
                    num1 = 0;
                }
            }
            else
            {
                num1 = 1;
            }

            if (num1 != 0)
            {
                return;
            }

            if (dragStartSlot != -1)
            {
                position = Cursor.Position;
                var x = position.X - dragXOffset;
                position = Cursor.Position;
                var y = position.Y - dragYOffset;
                var width = drawing.SzSlot.Width;
                var height = drawing.SzSlot.Height;
                dragRect = new Rectangle(x, y, width, height);
            }
            else
            {
                position = Cursor.Position;
                var x = position.X - dragXOffset;
                position = Cursor.Position;
                var y = position.Y - dragYOffset;
                var width = drawing.SzPower.Width;
                var height = drawing.SzPower.Height;
                dragRect = new Rectangle(x, y, width, height);
            }

            if (!oldDragRect.IsEmpty)
            {
                ControlPaint.DrawReversibleFrame(oldDragRect, Color.White, FrameStyle.Thick);
            }

            if (ClientRectangle.Contains(RectangleToClient(dragRect)))
            {
                oldDragRect = dragRect;
            }
            else
            {
                dragRect = oldDragRect;
            }

            ControlPaint.DrawReversibleFrame(dragRect, Color.White, FrameStyle.Thick);
        }

        private void Canvas_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            // Lock double click usage when enhancement check mode is active
            // Disable the ability to double click an enhancement slot to remove it
            if (MidsContext.EnhCheckMode)
            {
                return;
            }

            if (e.Button != MouseButtons.Left && e.Clicks != 2)
            {
                return;
            }

            if (!(!LastClickPlacedSlot && dragStartSlot >= 0))
            {
                return;
            }

            MainModule.MidsController.Toon.BuildSlot(
                dragStartPower,
                dragStartSlot,
                deferValidation: true);
            var powerEntryArray = DeepCopyPowerList();
            ShallowCopyPowerList(powerEntryArray);
            RefreshBuildSurfaceAfterMutation(
                markModified: true,
                mutationKind: BuildMutationKind.Slot,
                refreshPowerLists: false);
            DoneDblClick = true;
            LastClickPlacedSlot = false;
        }

        private void Canvas_MouseDown(object sender, MouseEventArgs e)
        {
            if (MidsContext.EnhCheckMode)
            {
                return;
            }

            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            canvas.AllowDrop = true;
            dragStartX = e.X;
            dragStartY = e.Y;
            var hit = canvas.HitTest(e.Location);
            dragStartPower = hit.PowerIndex;
            dragStartSlot = hit.EnhancementIndex;
        }

        private void Canvas_MouseLeave(object sender, EventArgs e)
        {
            _interaction.CanvasHover = BuildRenderer.BuildHitTestResult.None;
            HidePopup();
            drawing?.HighlightSlot(-1);
            canvas.Cursor = Cursors.Default;
        }

        private void Canvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left & canvas.AllowDrop && Math.Abs(e.X - dragStartX) + Math.Abs(e.Y - dragStartY) > 7)
            {
                if (dragStartSlot == 0)
                {
                    ShowThemedMessage(
                        "You cannot change the level of any power's automatic slot.",
                        "Automatic Slot",
                        icon: MessageBoxEx.MessageBoxExIcon.Warning);
                    canvas.AllowDrop = false;
                }
                else
                {
                    xCursorOffset = e.X - Cursor.Position.X;
                    yCursorOffset = e.Y - Cursor.Position.Y;
                    if (dragStartSlot != -1)
                    {
                        if (drawing != null)
                        {
                            dragXOffset = drawing.SzSlot.Width / 2;
                            dragYOffset = drawing.SzSlot.Height / 2;
                        }
                    }
                    else
                    {
                        if (drawing != null)
                        {
                            dragXOffset = drawing.SzPower.Width / 2;
                            dragYOffset = drawing.SzPower.Height / 2;
                        }
                    }

                    var dataObject = new DataObject();
                    dataObject.SetText("This is some filler power text right here");
                    HidePopup();
                    _interaction.CanvasHover = BuildRenderer.BuildHitTestResult.None;
                    canvas.Cursor = Cursors.Default;
                    drawing?.HighlightSlot(-1);
                    Application.DoEvents();
                    popupEx.DoDragDrop(dataObject, DragDropEffects.Move);
                }
            }
            else
            {
                if (drawing == null)
                    return;

                HandleCanvasHover(e.Location);
            }
        }

        private void Canvas_MouseUp(object sender, MouseEventArgs e)
        {
            canvas.AllowDrop = false;

            if (DoneDblClick)
            {
                DoneDblClick = false;
                return;
            }

            var hit = canvas.HitTest(e.Location);
            HandleCanvasClick(hit, e.Button, ModifierKeys);
        }

        private void IncarnatesEx_OnClick(object? sender, EventArgs e)
        {
            ToggleSpecialPowerFlyout(incarnatesEx, SpecialPowerCategory.Incarnate);
        }

        private void PvXEx_OnClick(object? sender, EventArgs e)
        {
            ApplyPvXMode(pvXEx.ToggleState switch
            {
                MidsVectorButton.States.ToggledOff => false,
                MidsVectorButton.States.ToggledOn => true,
                _ => MidsContext.Config.Inc.DisablePvE
            });
        }

        private void TotalsEx_OnClick(object? sender, EventArgs e)
        {
            FloatTotals(true);
        }

        private void DynMode_Click(object? sender, EventArgs e)
        {
            if (MainModule.MidsController.Toon == null)
            {
                return;
            }

            if (MidsContext.Config.BuildMode == Enums.dmModes.LevelUp && !dynMode.Lock)
            {
                dynMode.Lock = true;
            }

            MidsContext.Config.BuildOption = MidsContext.Config.BuildOption switch
            {
                Enums.dmItem.Power => Enums.dmItem.Slot,
                _ => Enums.dmItem.Power
            };

            UpdateDmBuffer();
        }

        private void PlannerModeToggle_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_syncingPlannerModeToggle || _plannerModeToggle is null)
            {
                return;
            }

            ApplyBuildMode(_plannerModeToggle.SelectedIndex switch
            {
                0 => Enums.dmModes.LevelUp,
                1 => Enums.dmModes.Respec,
                _ => Enums.dmModes.LevelUp
            });
        }

        private void PvModeButton_Click(object? sender, EventArgs e)
        {
            if (_pvModeToggle is null)
            {
                return;
            }

            ApplyPvXMode(disablePvE: MidsContext.Config?.Inc.DisablePvE != true);
        }

        private void CombatStateButton_Click(object? sender, EventArgs e)
        {
            if (_combatStateToggle is null ||
                MidsContext.Character?.CurrentBuild?.CombatContextState is not { } state)
            {
                return;
            }

            state.InCombat = !state.InCombat;
            SyncCombatStateToggle();
            PowerModified(markModified: true, redraw: true, validateCharacter: true, refreshInfo: true);
        }

        private void InitializeBuildMenuHandlers()
        {
            tsFileNew.Click += TsFileNew_Click;
            InitializeMenuCommands();
        }

        private DialogResult ShowThemedMessage(
            string message,
            string title = "Mids Reborn",
            MessageBoxEx.MessageBoxExButtons buttons = MessageBoxEx.MessageBoxExButtons.Ok,
            MessageBoxEx.MessageBoxExIcon icon = MessageBoxEx.MessageBoxExIcon.Information) =>
            MessageBoxEx.ShowDialog(this, message, title, buttons, icon, centerToParent: true);

        private bool ConfirmDiscardCurrentBuild(string promptText)
        {
            if (MainModule.MidsController.Toon?.Locked != true || !FileModified)
            {
                return true;
            }

            FloatTop(false);
            try
            {
                var msgBoxResult = ShowThemedMessage(
                    promptText,
                    "Question",
                    MessageBoxEx.MessageBoxExButtons.YesNo,
                    MessageBoxEx.MessageBoxExIcon.Question);
                return msgBoxResult != DialogResult.No;
            }
            finally
            {
                FloatTop(true);
            }
        }

        private void PrepareForBuildTransition(BuildTransitionKind transitionKind)
        {
            if (transitionKind == BuildTransitionKind.LoadedBuild)
            {
                RollbackPlannerBuildLoadModeScope();
                _lastPlannerBuildLoadResolution = null;
                EnsurePlannerBuildLoadModeScope();
            }
            else
            {
                RollbackPlannerBuildLoadModeScope();
                _lastPlannerBuildLoadResolution = null;
            }

            dataView.IsLocked = false;
            MidsContext.EnhCheckMode = false;
            CloseEnhancementPicker(hidePopup: true, refreshInfo: false);
            CloseSpecialPowerFlyout();
            ClearTransientInteractionState();

            if (fSalvageHud is { Visible: true })
            {
                FloatBuildSalvageHud(false);
            }

            if (drawing != null)
            {
                drawing.Highlight = -1;
                drawing.SelectedPowerIndex = -1;
                drawing.HighlightSlot(-1);
            }

            canvas.Cursor = Cursors.Default;
            dvLastPower = -1;
            dvLastEnh = -1;
            dvLastHistoryIdx = -1;
            dvLastNoLev = true;
            _mutationCoordinator.Clear();
            dataView?.SetData(null, null, true);
        }

        private void ClearLoadedBuildFileState()
        {
            LastFileName = string.Empty;
            MidsContext.Config.LastFileName = string.Empty;
            UpdateFooterBuildFileName();
        }

        private void EnsurePlannerBuildLoadModeScope()
        {
            _activePlannerBuildLoadModeScope ??= PlannerBuildLoadModeScope.Begin(MidsContext.Config);
        }

        private void RollbackPlannerBuildLoadModeScope()
        {
            if (_activePlannerBuildLoadModeScope is null)
            {
                return;
            }

            _activePlannerBuildLoadModeScope.Rollback();
            _activePlannerBuildLoadModeScope.Dispose();
            _activePlannerBuildLoadModeScope = null;
        }

        private bool RunLoadedBuildReader(Func<bool> reader)
        {
            try
            {
                return reader();
            }
            catch
            {
                RollbackPlannerBuildLoadModeScope();
                throw;
            }
        }

        private void FinalizeBuildTransition(
            BuildTransitionKind transitionKind,
            bool skipResize,
            bool refreshToolWindows)
        {
            PlannerBuildLoadResolution? plannerResolution = null;
            try
            {
                if (transitionKind == BuildTransitionKind.LoadedBuild)
                {
                    EnsurePlannerBuildLoadModeScope();
                    plannerResolution = _activePlannerBuildLoadModeScope!.Resolve(MainModule.MidsController.Toon);
                }
                else
                {
                    RollbackPlannerBuildLoadModeScope();
                    PlannerBuildLoadPolicy.InitializeBlankBuild(
                        MainModule.MidsController.Toon,
                        MidsContext.Config);
                }

                var loadResult = BuildLoadTransaction.Commit(MainModule.MidsController.Toon);
                PowerModified(
                    markModified: false,
                    redraw: false,
                    validateCharacter: false,
                    refreshInfo: false,
                    syncPlannerMode: false);
                SyncLoadedBuildUi(skipResize);
                DoRedraw();
                RefreshInfo(recalculate: false, newData: refreshToolWindows);
                FileModified = loadResult.Normalization.Changed ||
                               MidsContext.Character?.GridNormalizationPendingSave == true;
                ShowBuildLoadDiagnostics(loadResult);

                if (plannerResolution is { } successfulResolution)
                {
                    _activePlannerBuildLoadModeScope!.Commit(successfulResolution);
                    _activePlannerBuildLoadModeScope.Dispose();
                    _activePlannerBuildLoadModeScope = null;
                    _lastPlannerBuildLoadResolution = successfulResolution;
                }
            }
            catch
            {
                RollbackPlannerBuildLoadModeScope();
                throw;
            }
        }

        private void ShowBuildLoadDiagnostics(BuildLoadResult result)
        {
            var details = BuildUserVisibleLoadWarnings(result);
            if (details.Count == 0) return;

            MessageBoxEx.ShowDialog(
                this,
                "Some build data could not be restored automatically:" +
                $"{Environment.NewLine}{Environment.NewLine}{string.Join(Environment.NewLine, details)}",
                "Build Load Warning",
                MessageBoxEx.MessageBoxExButtons.Ok,
                MessageBoxEx.MessageBoxExIcon.Warning,
                centerToParent: true);
        }

        internal static IReadOnlyList<string> BuildUserVisibleLoadWarnings(BuildLoadResult result)
        {
            var details = new List<string>();
            if (result.UnresolvedReferences.Count > 0)
            {
                details.Add("Unavailable powersets:");
                details.AddRange(result.UnresolvedReferences.Select(reference =>
                    $"  Slot {reference.Slot + 1}: {reference.SerializedIdentity}"));
            }

            if (result.Normalization.Warnings.Count > 0)
            {
                if (details.Count > 0)
                {
                    details.Add(string.Empty);
                }

                details.Add("Powers that could not be placed:");
                details.AddRange(result.Normalization.Warnings.Select(message => $"  {message}"));
            }

            if (result.PowerChoiceRepairs.Count > 0)
            {
                if (details.Count > 0)
                {
                    details.Add(string.Empty);
                }

                details.Add("Power-choice repairs:");
                details.AddRange(result.PowerChoiceRepairs.Select(repair =>
                    $"  Kept {repair.PreservedPower}; removed conflicting later pick {repair.RemovedPower} at level {repair.RemovedAtLevel + 1}."));
            }

            return details;
        }

        private void StartNewBlankBuild(bool refreshToolWindows = true, bool assumePrepared = false,
            Archetype? preservedArchetype = null)
        {
            RollbackPlannerBuildLoadModeScope();
            if (!assumePrepared)
            {
                PrepareForBuildTransition(BuildTransitionKind.BlankBuild);
            }

            ResetCharacterModel(reinit: true, preservedArchetype: preservedArchetype);
            ClearLoadedBuildFileState();
            FinalizeBuildTransition(
                BuildTransitionKind.BlankBuild,
                skipResize: true,
                refreshToolWindows: refreshToolWindows);
        }

        private void TsFileNew_Click(object? sender, EventArgs e)
        {
            if (!ConfirmDiscardCurrentBuild(@"Current build data will be discarded, are you sure?"))
            {
                return;
            }

            // New Build keeps the user's archetype; load/recovery callers still use the default.
            StartNewBlankBuild(preservedArchetype: MidsContext.Character?.Archetype);
        }

        private void TsFileOpen_Click(object? sender, EventArgs e)
        {
            if (!ConfirmDiscardCurrentBuild(@"Current hero/villain data will be discarded, are you sure?"))
            {
                return;
            }

            if (DlgOpen.ShowDialog() != DialogResult.OK)
            {
                return;
            }

            FloatTop(false);
            if (fRecipe is { Visible: true })
            {
                fRecipe.UpdateData();
            }

            switch (DlgOpen.FileName)
            {
                case var legacyBuild when DlgOpen.FileName.EndsWith(".mxd", StringComparison.OrdinalIgnoreCase):
                    LoadLegacyOrGameFile(legacyBuild);
                    break;

                case var newBuild when DlgOpen.FileName.EndsWith(".mbd", StringComparison.OrdinalIgnoreCase):
                    LoadCharacterFile(newBuild);
                    break;

                default:
                    if (DlgOpen.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                    {
                        LoadLegacyOrGameFile(DlgOpen.FileName);
                    }

                    break;
            }
            FloatTop(true);
            var containsPower = MidsContext.Character?.CurrentBuild?.Powers
                .Where(pe => pe?.Power != null)
                .ToList()
                .Exists(x => Enum.IsDefined(typeof(Enums.eGridType), x?.Power?.InherentType ?? Enums.eGridType.None));

            if (containsPower != true || ActiveForm != this)
            {
                return;
            }
        }

        private void TsFileSave_Click(object sender, EventArgs e)
        {
            SaveBuild();
        }

        private void TsFileSaveAs_Click(object sender, EventArgs e)
        {
            SaveBuildAs();
        }

        private void tsFileQuit_Click(object? sender, EventArgs e)
        {
            Close();
        }

        private void tsGenFreebies_Click(object sender, EventArgs e)
        {
            if (MainModule.MidsController.Toon == null)
            {
                return;
            }

            FloatTop(false);
            // Zed:
            // Rev. 2: use a folder picker instead of a file picker so the data folder
            // and subdirectories can be automatically created.
            var dirSelector = new FolderBrowserDialog
            {
                Description = @"Select your base CoH directory:",
                ShowNewFolderButton = false
            };
            var dsr = dirSelector.ShowDialog();
            if (dsr == DialogResult.Cancel)
            {
                return;
            }

            var iResult = InputBox.Show("Enter a name for the popmenu", "Name your menu", false, clsGenFreebies.DefaultMenuName, InputBox.InputBoxIcon.Info, inputBox_Validating);
            if (!iResult.OK)
            {
                return;
            }

            clsGenFreebies.MenuName = iResult.Text;
            Directory.CreateDirectory($@"{dirSelector.SelectedPath}\data\texts\English\Menus");
            var mnuFileName = $@"{dirSelector.SelectedPath}\data\texts\English\Menus\{clsGenFreebies.MenuName}.{clsGenFreebies.MenuExt}";
            var saveOp = clsGenFreebies.MenuExport.SaveTo(mnuFileName);
            if (!saveOp)
            {
                ShowThemedMessage(
                    $"Couldn't save popmenu to file: {mnuFileName}",
                    "Welp",
                    icon: MessageBoxEx.MessageBoxExIcon.Error);
            }
            else
            {
                ShowThemedMessage($"Popmenu created.\r\nIf necessary, restart your client for it to become available for use.\r\nUse /popmenu {clsGenFreebies.MenuName} to open it.",
                    "Woop",
                    icon: MessageBoxEx.MessageBoxExIcon.Information);
            }

            dirSelector.Dispose();
            FloatTop(true);
        }

        private static void inputBox_Validating(object sender, InputBoxValidatingArgs e)
        {
            if (e.Text.Trim().Length != 0)
            {
                return;
            }

            e.Cancel = true;
            e.Message = "Required";
        }

        private void tsIODefault_Click(object sender, EventArgs e)
        {
            CompleteBulkEnhancementEdit(MidsContext.Character?.CurrentBuild.SetIOLevels(MidsContext.Config.I9.DefaultIOLevel, false, false) == true);
        }

        private void tsIOMin_Click(object sender, EventArgs e)
        {
            CompleteBulkEnhancementEdit(MidsContext.Character?.CurrentBuild.SetIOLevels(0, true, false) == true);
        }

        private void tsIOMax_Click(object sender, EventArgs e)
        {
            CompleteBulkEnhancementEdit(MidsContext.Character?.CurrentBuild.SetIOLevels(0, false, true) == true);
        }

        private void tsEnhToSO_Click(object sender, EventArgs e)
        {
            OnGradePick(Enums.eEnhGrade.SingleO);
        }

        private void tsEnhToDO_Click(object sender, EventArgs e)
        {
            OnGradePick(Enums.eEnhGrade.DualO);
        }

        private void tsEnhToTO_Click(object sender, EventArgs e)
        {
            OnGradePick(Enums.eEnhGrade.TrainingO);
        }

        private void tsEnhToEven_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.Even);
        }

        private void tsEnhToMinus1_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.MinusOne);
        }

        private void tsEnhToMinus2_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.MinusTwo);
        }

        private void tsEnhToMinus3_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.MinusThree);
        }

        private void tsEnhToNone_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.None);
        }

        private void tsEnhToPlus1_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.PlusOne);
        }

        private void tsEnhToPlus2_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.PlusTwo);
        }

        private void tsEnhToPlus3_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.PlusThree);
        }

        private void tsEnhToPlus4_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.PlusFour);
        }

        private void tsEnhToPlus5_Click(object sender, EventArgs e)
        {
            OnRelativeClick(Enums.eEnhRelative.PlusFive);
        }

        private void OnRelativeClick(Enums.eEnhRelative newVal)
        {
            CompleteBulkEnhancementEdit(MidsContext.Character?.CurrentBuild.SetEnhRelativeLevels(newVal) == true);
        }

        private void tsFlipAllEnh_Click(object sender, EventArgs e)
        {
            var before = CaptureMenuSlotting();
            MainModule.MidsController.Toon?.FlipAllSlots();
            CompleteBulkEnhancementEdit(before != CaptureMenuSlotting());
        }

        private void tsClearAllEnh_Click(object sender, EventArgs e)
        {
            if (MidsContext.Character?.CurrentBuild is not { } build) return;
            FloatTop(false);
            try
            {
                if (ShowThemedMessage(
                        "Clear active enhancements?\r\nAlternate slotting and slots themselves are preserved.",
                        "Clear Active Enhancements",
                        MessageBoxEx.MessageBoxExButtons.YesNo,
                        MessageBoxEx.MessageBoxExIcon.Question) != DialogResult.Yes) return;
                var before = CaptureMenuSlotting();
                foreach (var power in build.Powers)
                {
                    if (power == null) continue;
                    power.ClearActiveEnhancements();
                }
                CompleteBulkEnhancementEdit(before != CaptureMenuSlotting());
            }
            finally { FloatTop(true); }
        }

        private void tsRemoveAllSlots_Click(object sender, EventArgs e)
        {
            if (MidsContext.Character?.CurrentBuild is not { } build) return;
            FloatTop(false);
            try
            {
                if (ShowThemedMessage(
                        "Remove manually added slots and their enhancements?\r\nAutomatically granted slots are preserved.",
                        "Remove Added Slots",
                        MessageBoxEx.MessageBoxExButtons.YesNo,
                        MessageBoxEx.MessageBoxExIcon.Question) != DialogResult.Yes) return;
                var before = CaptureMenuSlotting();
                foreach (var power in build.Powers) power?.RemoveBoughtSlots();
                if (before == CaptureMenuSlotting()) return;
                MidsContext.Character.ResetLevel();
                CompleteBulkEnhancementEdit(true);
            }
            finally { FloatTop(true); }
        }

        private void AutoArrangeAllSlotsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var before = CaptureMenuSlotting();
            var powers = DeepCopyPowerList();
            RearrangeAllSlotsInBuild(powers, true);
            ShallowCopyPowerList(powers);
            CompleteBulkEnhancementEdit(before != CaptureMenuSlotting());
        }

        private string CaptureMenuSlotting() => string.Join(";", MidsContext.Character?.CurrentBuild.Powers.Select(
            power => string.Join("|", (power?.Slots ?? []).Select(slot =>
                (slot.Level, slot.Source, slot.GrantedRuleId,
                 slot.Enhancement.Enh, slot.Enhancement.Grade, slot.Enhancement.IOLevel, slot.Enhancement.RelativeLevel, slot.Enhancement.Obtained,
                 slot.FlippedEnhancement.Enh, slot.FlippedEnhancement.Grade, slot.FlippedEnhancement.IOLevel,
                 slot.FlippedEnhancement.RelativeLevel, slot.FlippedEnhancement.Obtained)))) ?? []);

        private void UpdateColumnLayoutMenuState(int columns)
        {
            tsView2Col.Checked = columns == 2;
            tsView3Col.Checked = columns == 3;
            tsView4Col.Checked = columns == 4;
        }

        private void UpdatePortraitLayoutMenuState()
        {
            tsViewPortraitLayout.Checked = _portraitLayoutEnabled;
        }

        private void tsView2Col_Click(object sender, EventArgs e)
        {
            CommitColumnLayout(2);
        }

        private void tsView3Col_Click(object sender, EventArgs e)
        {
            CommitColumnLayout(3);
        }

        private void tsView4Col_Click(object sender, EventArgs e)
        {
            CommitColumnLayout(4);
        }

        private void tsViewPortraitLayout_Click(object? sender, EventArgs e)
        {
            _portraitLayoutEnabled = !_portraitLayoutEnabled;
            UpdatePortraitLayoutMenuState();
            ProcessResizeFrame(forceExact: true);
        }

        private void tsViewIOLevels_Click(object sender, EventArgs e)
        {
            var previous = MidsContext.Config.I9.HideIOLevels;
            MidsContext.Config.I9.HideIOLevels = !tsViewIOLevels.Checked;
            PersistMenuPreference(() => MidsContext.Config.I9.HideIOLevels = previous);
            SyncEnhancementDisplayMenuState();

            DoRedraw();
        }

        private void tsViewSOLevels_Click(object sender, EventArgs e)
        {
            var previous = MidsContext.Config.ShowSoLevels;
            MidsContext.Config.ShowSoLevels = tsViewSOLevels.Checked;
            PersistMenuPreference(() => MidsContext.Config.ShowSoLevels = previous);
            SyncEnhancementDisplayMenuState();

            DoRedraw();
        }

        private void tsViewRelative_Click(object sender, EventArgs e)
        {
            var previous = MidsContext.Config.ShowEnhRel;
            MidsContext.Config.ShowEnhRel = tsViewRelative.Checked;
            PersistMenuPreference(() => MidsContext.Config.ShowEnhRel = previous);
            SyncEnhancementDisplayMenuState();

            DoRedraw();
        }

        private void tsViewRelativeAsSigns_Click(object sender, EventArgs e)
        {
            var previous = MidsContext.Config.ShowRelSymbols;
            MidsContext.Config.ShowRelSymbols = tsViewRelativeAsSigns.Checked;
            PersistMenuPreference(() => MidsContext.Config.ShowRelSymbols = previous);
            SyncEnhancementDisplayMenuState();

            DoRedraw();
        }

        private void tsViewSlotLevels_Click(object sender, EventArgs e)
        {
            CommitSlotLevelPreference(tsViewSlotLevels.Checked);
        }

        private void CommitSlotLevelPreference(bool enabled)
        {
            var previous = MidsContext.Config.ShowSlotLevels;
            MidsContext.Config.ShowSlotLevels = enabled;
            PersistMenuPreference(() => MidsContext.Config.ShowSlotLevels = previous);
            SyncEnhancementDisplayMenuState();
            slotLevelsEx.ToggleState = enabled ? MidsVectorButton.States.ToggledOn : MidsVectorButton.States.ToggledOff;

            DoRedraw();
        }

        private void tsViewActualDamage_New_Click(object sender, EventArgs e)
        {
            SetDamageDisplayMode(ConfigData.EDamageReturn.Numeric);
        }

        private void tsViewDPS_New_Click(object sender, EventArgs e)
        {
            SetDamageDisplayMode(ConfigData.EDamageReturn.DPS);
        }

        private void tlsDPA_Click(object sender, EventArgs e)
        {
            SetDamageDisplayMode(ConfigData.EDamageReturn.DPA);
        }

        private void SetDamageDisplayMode(ConfigData.EDamageReturn returnValue)
        {
            var previous = MidsContext.Config.DamageMath.ReturnValue;
            if (previous == returnValue)
            {
                SetDamageMenuCheckMarks();
                return;
            }

            MidsContext.Config.DamageMath.ReturnValue = returnValue;
            PersistMenuPreference(() => MidsContext.Config.DamageMath.ReturnValue = previous);
            SetDamageMenuCheckMarks();
            DisplayFormatChanged();
        }

        private void tsViewSets_Click(object? sender, EventArgs e)
        {
            if (MainModule.MidsController.Toon == null)
            {
                return;
            }

            FloatSets(true);
        }

        private void tsViewGraphs_Click(object? sender, EventArgs e)
        {
            FloatStatGraph(true);
        }

        private void tsViewData_Click(object? sender, EventArgs e)
        {
            FloatData(true);
        }

        private void tsViewSetCompare_Click(object? sender, EventArgs e)
        {
            FloatCompareGraph(true);
        }

        private void tsSetFind_Click(object? sender, EventArgs e)
        {
            if (_setInspector == null || _setInspector.IsDisposed)
            {
                _setInspector = new SetInspector(this);
                _setInspector.FormClosing += (_, _) => _setInspector.Dispose(); // Dispose when closing
            }

            ShowCenteredTool(_setInspector);
        }

        private void tsRecipeViewer_Click(object? sender, EventArgs e)
        {
            FloatRecipe(true);
        }

        private void tsRotationHelper_Click(object? sender, EventArgs e)
        {
            FloatRotationHelper(true);
        }

        private void tsRespecHelper_Click(object sender, EventArgs e)
        {
            SmlRespecLong(MidsContext.Character?.Level ?? 49);
        }

        private void InitializeCombatContextEntryPoints()
        {
            combatEx.ButtonType = MidsVectorButton.ButtonTypes.Toggle;
            combatEx.Text = "Combat Context";
            combatEx.ToggleText.Indeterminate = "Combat Context";
            combatEx.ToggleText.ToggledOff = "Combat Context";
            combatEx.ToggleText.ToggledOn = "Combat Context";
            combatEx.ToggleState = MidsVectorButton.States.ToggledOff;
            tTip.SetToolTip(combatEx, "Combat Context");
            combatEx.Click += CombatEx_OnClick;

            setEnemyRelativeLevelToolStripMenuItem.DropDownItems.Clear();
            setEnemyRelativeLevelToolStripMenuItem.Text = "Combat Context...";
            setEnemyRelativeLevelToolStripMenuItem.ToolTipText = "Open the combat-context planner window.";
            setEnemyRelativeLevelToolStripMenuItem.Click += CombatContextMenuItemOnClick;
        }

        private void CombatEx_OnClick(object? sender, EventArgs e)
        {
            ToggleCombatContextWindow();
        }

        private void CombatContextMenuItemOnClick(object? sender, EventArgs e)
        {
            ShowCombatContextWindow();
        }

        private FrmCombatContext EnsureCombatContextWindow()
        {
            if (_frmCombatContext == null || _frmCombatContext.IsDisposed)
            {
                _frmCombatContext = new FrmCombatContext(
                    RefreshCombatContextDrivenState,
                    () => FileModified = true);
                _frmCombatContext.VisibleChanged += CombatContextWindowOnVisibleChanged;
                _frmCombatContext.Disposed += CombatContextWindowOnDisposed;
            }

            return _frmCombatContext;
        }

        private void ToggleCombatContextWindow()
        {
            var window = EnsureCombatContextWindow();
            if (window.Visible)
            {
                window.Hide();
            }
            else
            {
                window.SelectContextSection();
                window.Show(this);
                window.BringToFront();
                window.Focus();
            }

            UpdateCombatContextSummary();
        }

        private void ShowCombatContextWindow()
        {
            var window = EnsureCombatContextWindow();
            window.SelectContextSection();

            if (!window.Visible)
            {
                window.Show(this);
            }

            window.BringToFront();
            window.Focus();
            UpdateCombatContextSummary();
        }

        private void CombatContextWindowOnVisibleChanged(object? sender, EventArgs e)
        {
            if (_isAppClosing || IsDisposed || Disposing)
            {
                return;
            }

            if (IsHandleCreated)
            {
                BeginInvoke((Action)(() =>
                {
                    if (!IsDisposed && !Disposing)
                    {
                        UpdateCombatContextSummary();
                    }
                }));
            }
            else
            {
                UpdateCombatContextSummary();
            }
        }

        private void CombatContextWindowOnDisposed(object? sender, EventArgs e)
        {
            if (_frmCombatContext != null)
            {
                _frmCombatContext.VisibleChanged -= CombatContextWindowOnVisibleChanged;
                _frmCombatContext.Disposed -= CombatContextWindowOnDisposed;
            }

            _frmCombatContext = null;
            if (!_isAppClosing)
            {
                UpdateCombatContextSummary();
            }
        }

        private void tsDatabasePackageEditorPreview_Click(object? sender, EventArgs e)
        {
            try
            {
                using var editor = new frmDatabasePackageEditorPreview();
                editor.ShowDialog(this);
            }
            catch (Exception ex)
            {
                ShowThemedMessage(
                    ex.Message,
                    "Database Package Editor Preview",
                    icon: MessageBoxEx.MessageBoxExIcon.Error);
            }
        }

        private async void tsUpdateCheck_Click(object? sender, EventArgs e)
        {
            await UpdateCoordinator.CheckAndHandleUpdatesAsync(this, true);
        }

        private void Github_Link(object? sender, EventArgs e)
        {
            SupportSites.GoToGitHub();
        }

        private void tsSupport_Click(object? sender, EventArgs e)
        {
            SupportSites.DiscordServer();
        }

        private void tsWebsite_Click(object? sender, EventArgs e)
        {
            SupportSites.Website();
        }

        private void tsAbout_Click(object? sender, EventArgs e)
        {
            using var frmAbout = new frmAbout();
            if (frmAbout.ShowDialog(this) == DialogResult.Yes)
                tsConfig_Click(this, EventArgs.Empty);
        }

        private void tsImportChunk_Click(object? sender, EventArgs e)
        {
            using var importBuild = new ImportCode();
            var result = importBuild.ShowDialog(this);
            if (result != DialogResult.OK)
            {
                return;
            }

            if (!ConfirmDiscardCurrentBuild(@"Current build data will be discarded, are you sure?"))
            {
                return;
            }

            PrepareForBuildTransition(BuildTransitionKind.LoadedBuild);
            if (RunLoadedBuildReader(() =>
                    _buildManager.ValidateAndLoadImportData(importBuild.ImportClassificationResult)))
            {
                ClearLoadedBuildFileState();
                FinalizeBuildTransition(
                    BuildTransitionKind.LoadedBuild,
                    skipResize: true,
                    refreshToolWindows: true);
                return;
            }

            StartNewBlankBuild(refreshToolWindows: true, assumePrepared: true);
        }

        private void tsImportLegacyForumPost_Click(object? sender, EventArgs e)
        {
            FloatTop(false);
            var buildTransitionStarted = false;
            try
            {
                if (ShowThemedMessage(
                        "Copy the build data on the forum to the clipboard. When that's done, click on OK.",
                        "Standing By",
                        MessageBoxEx.MessageBoxExButtons.OkayCancel,
                        MessageBoxEx.MessageBoxExIcon.Information) != DialogResult.OK)
                {
                    return;
                }

                string str;
                try
                {
                    str = Clipboard.GetDataObject()?.GetData(DataFormats.StringFormat, true) as string
                          ?? Clipboard.GetText();
                }
                catch (ExternalException)
                {
                    ShowThemedMessage(
                        "The clipboard is busy. Copy the forum build again and retry.",
                        "Forum Import",
                        icon: MessageBoxEx.MessageBoxExIcon.Error);
                    return;
                }

                if (string.IsNullOrWhiteSpace(str))
                {
                    ShowThemedMessage(
                        "No data. Please check that you copied the build data from the forum correctly and that it's a valid format.",
                        "Forum Import",
                        icon: MessageBoxEx.MessageBoxExIcon.Information);
                    return;
                }

                if (!ConfirmDiscardCurrentBuild(@"Current character data will be discarded, are you sure?")) return;

                buildTransitionStarted = true;
                PrepareForBuildTransition(BuildTransitionKind.LoadedBuild);
                ResetCharacterModel(reinit: true);
                var loaded = false;
                if (str.Contains("MxDz") || str.Contains("MxDu") ||
                    str.Contains(AppDataPaths.Headers.Save.LegacyCompressed, StringComparison.OrdinalIgnoreCase) ||
                    str.Contains(AppDataPaths.Headers.Save.LegacyUncompressed, StringComparison.OrdinalIgnoreCase))
                {
                    Debug.WriteLine("Loading because contains");
                    Stream? mStream = new MemoryStream(new ASCIIEncoding().GetBytes(str));
                    loaded = MainModule.MidsController.Toon.Load("", ref mStream);
                }
                else if (str.Contains("Character Profile:") || str.Contains("build.txt"))
                {
                    loaded = GameImport(str, finalizeTransition: false);
                }
                else if (str.Contains("Hero Profile:") || str.Contains("Villain Profile:"))
                {
                    loaded = ForumImport(str, finalizeTransition: false);
                }

                if (!loaded) loaded = MainModule.MidsController.Toon.StringToInternalData(str);

                if (loaded)
                {
                    ClearLoadedBuildFileState();
                    FinalizeBuildTransition(
                        BuildTransitionKind.LoadedBuild,
                        skipResize: true,
                        refreshToolWindows: true);
                }
                else
                {
                    StartNewBlankBuild(refreshToolWindows: true, assumePrepared: true);
                }
            }
            catch (Exception ex)
            {
                ShowThemedMessage(
                    $"Message: {ex.Message}\r\nTrace: {ex.StackTrace}",
                    "Forum Import",
                    icon: MessageBoxEx.MessageBoxExIcon.Error);
                if (buildTransitionStarted) StartNewBlankBuild(refreshToolWindows: true, assumePrepared: true);
            }
            finally
            {
                FloatTop(true);
            }
        }

        private void ShareMenu_Click(object? sender, EventArgs e)
        {
            if (MidsContext.Character.CurrentBuild.PowersPlaced <= 0)
            {
                var errorMsg = new MessageBoxEx("Share Protection Activated", "You cannot access the Share Menu at this time as there is not any build data to share.\r\nPlease either start creating a build or load one prior to accessing the menu.", MessageBoxEx.MessageBoxExButtons.Ok, MessageBoxEx.MessageBoxExIcon.Protected, true);
                errorMsg.ShowDialog(this);
            }
            else
            {
                using var fe = new ShareMenu(_buildManager);
                fe.ShowDialog(this);
            }
        }

        private void TempPowersEx_OnClick(object? sender, EventArgs e)
        {
            ToggleSpecialPowerFlyout(tempPowersEx, SpecialPowerCategory.Temp);
        }

        private void ibPrestigePowersEx_OnClick(object? sender, EventArgs e)
        {
            ToggleSpecialPowerFlyout(ibPrestigePowersEx, SpecialPowerCategory.Prestige);
        }

        private void ibAccoladesEx_OnClick(object? sender, EventArgs e)
        {
            ToggleSpecialPowerFlyout(accoladesEx, SpecialPowerCategory.Accolade);
        }

        private void ibModeEx_OnClick(object sender, EventArgs eventArgs)
        {
            ApplyBuildMode(modeEx.ToggleState switch
            {
                MidsVectorButton.States.ToggledOff => Enums.dmModes.LevelUp,
                MidsVectorButton.States.ToggledOn => Enums.dmModes.Respec,
                MidsVectorButton.States.Indeterminate => Enums.dmModes.Respec,
                _ => throw new ArgumentOutOfRangeException()
            });
        }

        private void tsConfig_Click(object sender, EventArgs e)
        {
            FloatTop(false);
            var iParent = this;
            var frmCalcOpt = new frmCalcOpt(ref iParent);
            if (frmCalcOpt.ShowDialog(this) == DialogResult.OK)
            {
                ApplyCommittedSettings();
            }

            frmCalcOpt.Dispose();
            FloatTop(true);

            // if (DbChangeRequested)
            // {
            //     using var iFrm = new frmBusy();
            //     _frmBusy = iFrm;
            //     _frmBusy.SetTitle(@"Database Change Requested");
            //     _frmBusy.Show();
            //     await MainModule.MidsController.ChangeDatabase(_frmBusy);
            // }
        }

        #endregion

        #region Internal Methods

        internal void PowerModified(
            bool markModified,
            bool redraw = true,
            bool validateCharacter = true,
            bool refreshInfo = true,
            bool resizeCanvas = true,
            bool syncPlannerMode = true)
        {
            var index = -1;
            if (MainModule.MidsController.Toon != null)
            {
                MainModule.MidsController.Toon.Complete = false;
                FixStatIncludes();
                if (markModified)
                {
                    FileModified = true;
                }

                if (MidsContext.Config is { BuildMode: Enums.dmModes.Normal or Enums.dmModes.Respec })
                {
                    index = MainModule.MidsController.Toon.GetFirstAvailablePowerIndex(MainModule.MidsController.Toon.RequestedLevel);
                    if (index < 0)
                    {
                        index = MainModule.MidsController.Toon.GetFirstAvailablePowerIndex();
                    }
                }
                else if (MidsContext.Character != null && DatabaseAPI.Database.Levels[MidsContext.Character.Level].LevelType() == Enums.dmItem.Power)
                {
                    index = MainModule.MidsController.Toon.GetFirstAvailablePowerIndex();
                    drawing?.HighlightSlot(-1);
                }

                if (MainModule.MidsController.Toon.Complete)
                {
                    drawing?.HighlightSlot(-1);
                }

                if (MidsContext.Character is { } slotCharacter)
                {
                    int slotsLeft = Build.PurchasedSlotsAvailable - slotCharacter.CurrentBuild.BoughtSlotsPlaced;
                    if (slotsLeft < 0)
                    {
                        ShowThemedMessage(
                            $"This build exceeds the slot limit.\r\nPlease remove {-slotsLeft} slots from the build.",
                            "Invalid Slotting",
                            icon: MessageBoxEx.MessageBoxExIcon.Warning);
                    }
                }
            }

            if (MidsContext.Character != null && index > -1 & index <= MidsContext.Character.CurrentBuild.Powers.Count)
            {
                MidsContext.Character.RequestedLevel = MidsContext.Character.CurrentBuild.Powers[index].Level;
            }

            if (drawing != null)
            {
                drawing.SelectedPowerIndex = index;
            }

            if (validateCharacter)
            {
                MidsContext.Character?.Validate();
            }

            ProcessLocks();
            UpdateFooterSummary();
            if (redraw)
            {
                if (resizeCanvas && IsHandleCreated)
                {
                    QueueResizeFrame(forceExact: true);
                }
                else
                {
                    canvas.RequestFullRedraw();
                    if (resizeCanvas)
                    {
                        canvas.ResizeToContent();
                    }
                }
            }

            // if (redraw)
            // {
            //     UpdateUiControls();
            // }
            // if (redraw)
            // {
            //     DoRedraw();
            //     Application.DoEvents();
            //     UpdateControls();
            // }

            // RefreshInfo();
            if (syncPlannerMode)
            {
                UpdateModeInfo();
            }

            if (refreshInfo)
            {
                RefreshInfo();
            }
        }

        private int GetSelectedBuildTargetIndex()
        {
            if (drawing == null || MidsContext.Character?.CurrentBuild == null)
            {
                return -1;
            }

            int targetIndex = drawing.SelectedPowerIndex;
            if (targetIndex < 0 || targetIndex >= MidsContext.Character.CurrentBuild.Powers.Count)
            {
                return -1;
            }

            var targetPower = MidsContext.Character.CurrentBuild.Powers[targetIndex];
            return targetPower is { Chosen: false, Level: > -1 } ? targetIndex : -1;
        }

        private void SyncLoadedBuildUi(bool skipResize = false)
        {
            SetLockedPoolsState();
            UpdateUiControls(suppressDuringSetup: true, skipResize: skipResize);
        }

        private void RefreshPlannerSummaryLayout()
        {
            if (!IsHandleCreated || IsDisposed || Disposing)
            {
                return;
            }

            float uiScale = _lastLeftUiScale > 0f
                ? _lastLeftUiScale
                : ComputeLeftUiScale();
            PrepareHeaderMeasurementScale(uiScale, uiScale);
            ApplyHeaderLayout(uiScale);
            _plannerSummaryStrip?.PerformLayout();
            _plannerControlBlock?.PerformLayout();
            _headerChromeHost?.Invalidate(true);
        }

        internal void ShowCenteredTool(Form tool)
        {
            ThemeManager.ShowCenteredTool(this, tool);
        }

        internal void FloatCompareGraph(bool show)
        {
            if (show)
            {
                if (fGraphCompare == null)
                {
                    var iFrm = this;
                    fGraphCompare = new frmCompare(ref iFrm);
                }

                ShowCenteredTool(fGraphCompare);
                fGraphCompare.Activate();
            }
            else
            {
                if (fGraphCompare == null)
                {
                    return;
                }

                fGraphCompare.Hide();
                fGraphCompare.Dispose();
                fGraphCompare = null;
            }
        }

        internal void FloatSets(bool show)
        {
            if (show)
            {
                fSets ??= new frmSetViewer(this);
                ShowCenteredTool(fSets);
                FloatUpdate();
                fSets.Activate();
            }
            else
            {
                if (fSets == null)
                {
                    return;
                }

                fSets.Hide();
                fSets.Dispose();
                fSets = null;
            }
        }

        internal void FloatStatGraph(bool show)
        {
            if (show)
            {
                if (fGraphStats == null)
                {
                    var iParent = this;
                    fGraphStats = new frmStats(ref iParent);
                }

                ShowCenteredTool(fGraphStats);
                fGraphStats.Activate();
            }
            else
            {
                if (fGraphStats == null)
                {
                    return;
                }

                fGraphStats.Hide();
                fGraphStats.Dispose();
                fGraphStats = null;
            }
        }

        internal void FloatBuildSalvageHud(bool show)
        {
            if (show)
            {
                if (fSalvageHud?.IsDisposed == true) fSalvageHud = null;
                fSalvageHud ??= new frmBuildSalvageHud(this);
                ShowCenteredTool(fSalvageHud);
                MidsContext.EnhCheckMode = true;
                ToggleCheckModeToolStripMenuItem.Checked = true;
                DoRedraw();
                FloatUpdate();
                //fSalvageHud.Activate();
            }
            else
            {
                var hud = fSalvageHud;
                fSalvageHud = null;
                MidsContext.EnhCheckMode = false;
                ToggleCheckModeToolStripMenuItem.Checked = false;
                hud?.SetOnCloseUpdatesExecution(false);
                hud?.Dispose();
                DoRedraw();
                fRecipe?.UpdateEnhObtained();
            }
        }

        internal void MarkAcquisitionChanged()
        {
            // Shopping and obtained state are persisted, but never invalidate combat math.
            FileModified = true;
        }

        internal void FloatTotals(bool show)
        {
            if (show)
            {
                if (fTotals2 != null)
                {
                    ShowCenteredTool(fTotals2);
                    return;
                }

                var iParent = this;
                fTotals2 = new frmTotalsV2(ref iParent);
                ShowCenteredTool(fTotals2);
                fTotals2.BringToFront();
                fTotals2.UpdateData();
                frmTotalsV2.SetTitle(fTotals2);
                fTotals2.Activate();
            }
            else
            {
                if (fTotals2 == null)
                {
                    return;
                }

                fTotals2.Hide();
                fTotals2.Dispose();
                fTotals2 = null;
            }
        }

        internal string? GetBuildFile(bool stripExt = false)
        {
            if (MainModule.MidsController.Toon == null)
            {
                return "";
            }

            if (!stripExt)
            {
                return LastFileName;
            }

            var r = new Regex(@"\.(([tT][xX][tT])|([mM][hHxX][dD]))$");
            return r.Replace(LastFileName, "");
        }

        internal void SmlRespecShort(int iLevel)
        {
            ShowRespecGuide(false, iLevel);
        }

        internal void SmlRespecLong(int iLevel)
        {
            ShowRespecGuide(true, iLevel);
        }

        private void ShowRespecGuide(bool detailed, int level)
        {
            if (fMini?.IsDisposed == true) fMini = null;
            fMini ??= new frmMiniList(this);
            fMini.SetRespec(detailed, level);
            ShowCenteredTool(fMini);
            fMini.Activate();
        }

        internal void SetMiniList(PopUp.PopupData iData, string iTitle)
        {
            if (fMini?.IsDisposed == true) fMini = null;
            var newMini = fMini == null;
            fMini ??= new frmMiniList(this);
            fMini.Text = iTitle;
            fMini.SetData(iData, !newMini);
            if (newMini)
            {
                ShowCenteredTool(fMini);
            }
            fMini.BringToFront();
        }

        internal void UnSetMiniList()
        {
            var mini = fMini;
            fMini = null;
            mini?.Dispose();
        }

        internal void FloatRecipe(bool show)
        {
            if (show)
            {
                fRecipe ??= new frmRecipeViewer(this);
                ShowCenteredTool(fRecipe);
                FloatUpdate();
                fRecipe.Activate();
            }
            else
            {
                if (fRecipe == null)
                {
                    return;
                }

                fRecipe.Hide();
                fRecipe.Dispose();
                fRecipe = null;
            }
        }

        #endregion

        #region Private Methods

        private static void RestoreWindowPlacement(Form form, ConfigData cfg)
        {
            // 1) Bounds
            var target = RestoreBoundsSafe(cfg.Bounds);

            // If cfg.Bounds was empty/unset, center the form reasonably:
            if (target.Width <= 0 || target.Height <= 0)
            {
                var wa = Screen.PrimaryScreen!.WorkingArea;
                target = new Rectangle(
                    wa.Left + (wa.Width - form.Width) / 2,
                    wa.Top + (wa.Height - form.Height) / 2,
                    Math.Max(form.Width, 1280), // your defaults
                    Math.Max(form.Height, 720));
            }

            // Ensure the rectangle is visible on any screen (handles multi-monitor changes)
            target = CoerceToVisible(target);

            form.Bounds = target;

            // 2) WindowState (apply after Bounds so it maximizes on the correct screen)
            if (Enum.TryParse(cfg.WindowState, out FormWindowState state))
            {
                // Never start minimized on fresh launch; fall back to Normal
                if (state == FormWindowState.Minimized) state = FormWindowState.Normal;
                form.WindowState = state;
            }
            else
            {
                form.WindowState = FormWindowState.Normal;
            }
        }

        private static Rectangle RestoreBoundsSafe(Rectangle r)
        {
            // Defend against default(Rectangle) or negative sizes from old configs
            if (r.Width <= 0 || r.Height <= 0)
                return Rectangle.Empty;
            return r;
        }

        private static Rectangle CoerceToVisible(Rectangle desired)
        {
            // If any portion of the window intersects an attached screen, accept it; otherwise, move to primary
            var any = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(desired));
            if (any) return desired;

            var wa = Screen.PrimaryScreen!.WorkingArea;
            var width = Math.Min(desired.Width, wa.Width);
            var height = Math.Min(desired.Height, wa.Height);

            return new Rectangle(
                wa.Left + Math.Max(0, Math.Min(desired.Left - wa.Left, wa.Width - width)),
                wa.Top + Math.Max(0, Math.Min(desired.Top - wa.Top, wa.Height - height)),
                width,
                height);
        }

        private bool ShouldCancelClose()
        {
            var toon = MainModule.MidsController.Toon;
            if (toon is null) return false;

            if (!(toon.Locked && FileModified)) return false;

            DialogResult choice;
            FloatTop(false);
            try
            {
                choice = MessageBoxEx.ShowDialog(this,
                    @"Your current build has unsaved changes. Save it before closing Mids Reborn?",
                    @"Unsaved build",
                    MessageBoxEx.MessageBoxExButtons.YesNoCancel,
                    MessageBoxEx.MessageBoxExIcon.Question,
                    centerToParent: true,
                    primaryText: @"Save",
                    secondaryText: @"Don't Save",
                    cancelText: @"Cancel");
            }
            finally
            {
                FloatTop(true);
            }

            return ResolveCloseCancellation(choice, SaveBuild);
        }

        internal static bool ResolveCloseCancellation(DialogResult choice, Func<bool> saveBuild) => choice switch
        {
            DialogResult.Yes => !saveBuild(),
            DialogResult.No => false,
            _ => true
        };

        private void PopulateThemeMenuItems()
        {
            if (_themeMenu is null) return;

            _themeMenu.DropDownItems.Clear();


            var themes = ThemeManager.AvailableThemes.OrderBy(t => t.IsUser)
                .ThenBy(t => t.Name)
                .ToList();

            var active = ThemeManager.CurrentTheme?.Name;

            foreach (var theme in themes)
            {
                var display = theme.IsUser ? $"{theme.Name} (User)" : theme.Name;
                var item = new ToolStripMenuItem(display)
                {
                    Tag = theme.Name,
                    Checked = string.Equals(theme.Name, active, StringComparison.OrdinalIgnoreCase)
                };
                item.Click += (_, __) =>
                {
                    var previous = ThemeManager.CurrentTheme?.Name ?? MidsContext.Config.SelectedTheme;
                    ThemeManager.SetTheme((string)item.Tag!);
                    try
                    {
                        MidsContext.Config.SaveConfigChecked();
                    }
                    catch (Exception exception)
                    {
                        MidsContext.Config.SelectedTheme = previous;
                        ThemeManager.SetTheme(previous);
                        ShowThemedMessage(
                            exception.Message,
                            "Save Theme",
                            icon: MessageBoxEx.MessageBoxExIcon.Error);
                    }
                    UpdateCheckedTheme();
                };
                _themeMenu.DropDownItems.Add(item);
            }

            _themeMenu.DropDownItems.Add(new ToolStripSeparator());
            var edit = new ToolStripMenuItem("Edit Theme…");
            edit.Click += (_, _) => ShowThemeEditor();
            _themeMenu.DropDownItems.Add(edit);
            var reload = new ToolStripMenuItem("Reload Custom Themes…");
            reload.Click += (_, __) =>
            {
                var previous = ThemeManager.CurrentTheme?.Name ?? MidsContext.Config.SelectedTheme;
                ThemeManager.ReloadCustomThemes();
                if (ThemeManager.CurrentTheme is { } current)
                {
                    MidsContext.Config.SelectedTheme = current.Name;
                    try
                    {
                        MidsContext.Config.SaveConfigChecked();
                    }
                    catch (Exception exception)
                    {
                        MidsContext.Config.SelectedTheme = previous;
                        ThemeManager.SetTheme(previous);
                        ShowThemedMessage(
                            exception.Message,
                            "Reload Custom Themes",
                            icon: MessageBoxEx.MessageBoxExIcon.Error);
                    }
                }
                PopulateThemeMenuItems();
                UpdateCheckedTheme();
            };
            _themeMenu.DropDownItems.Add(reload);
        }

        private void UpdateCheckedTheme()
        {
            if (_themeMenu is null) return;
            var active = ThemeManager.CurrentTheme?.Name;
            foreach (var mi in _themeMenu.DropDownItems.OfType<ToolStripMenuItem>())
            {
                if (mi.Tag is string name)
                    mi.Checked = string.Equals(name, active, StringComparison.OrdinalIgnoreCase);
            }
        }

        private void FloatRotationHelper(bool show)
        {
            if (show)
            {
                // ???
                if (fRotationHelper?.IsDisposed == true)
                {
                    fRotationHelper = null;
                }

                fRotationHelper ??= new frmRotationHelper(this);
                ShowCenteredTool(fRotationHelper);
                FloatUpdate();
                fRotationHelper.Activate();
            }
            else
            {
                if (fRotationHelper == null)
                {
                    return;
                }

                fRotationHelper.Hide();
                fRotationHelper = null;
            }
        }

        private void LoadLegacyOrGameFile(string? fName)
        {
            if (!File.Exists(fName)) return;

            PrepareForBuildTransition(BuildTransitionKind.LoadedBuild);
            var loaded = false;
            if (fName.Trim(' ', '"').EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                ResetCharacterModel(reinit: true);
                loaded = RunLoadedBuildReader(() => GameImport(fName, finalizeTransition: false));
            }
            else
            {
                ResetCharacterModel(reinit: true);
                Stream? mStream = null;
                loaded = RunLoadedBuildReader(() =>
                    MainModule.MidsController.Toon != null &&
                    MainModule.MidsController.Toon.Load(fName, ref mStream));
                if (loaded)
                {
                    LastFileName = fName;
                    if (!fName.EndsWith("mids_build.mxd"))
                    {
                        MidsContext.Config.LastFileName = fName;
                    }
                }
            }

            if (!loaded)
            {
                StartNewBlankBuild(refreshToolWindows: true, assumePrepared: true);
                return;
            }

            FinalizeBuildTransition(
                BuildTransitionKind.LoadedBuild,
                skipResize: true,
                refreshToolWindows: true);
            RememberSuccessfulBuild(fName);
        }

        private bool LoadCharacterFile(string? fileName)
        {
            if (!File.Exists(fileName))
            {
                return false;
            }

            var preservedCombatContext = CombatContextState.Clone(CombatContextState.TryGetActiveBuildState());
            PrepareForBuildTransition(BuildTransitionKind.LoadedBuild);
            if (RunLoadedBuildReader(() =>
                    _buildManager.LoadFromFile(fileName, preservedCombatContext)))
            {
                MidsContext.Config.LastFileName = fileName;
                LastFileName = fileName;
            }
            else
            {
                StartNewBlankBuild(refreshToolWindows: true, assumePrepared: true);
                return false;
            }

            FinalizeBuildTransition(
                BuildTransitionKind.LoadedBuild,
                skipResize: true,
                refreshToolWindows: true);

            RememberSuccessfulBuild(fileName);
            return true;
        }

        private bool SaveBuild()
        {
            if (string.IsNullOrEmpty(LastFileName))
            {
                return SaveBuildAs();
            }

            var fileInfo = new FileInfo(LastFileName);
            switch (fileInfo.Extension)
            {
                case ".mxd" or ".txt":
                    var fileName = LastFileName.Replace(fileInfo.Extension, ".mbd");
                    LastFileName = fileName;
                    break;
            }
            if (!_buildManager.SaveToFile(LastFileName))
            {
                return false;
            }

            MidsContext.Config.LastFileName = LastFileName;
            RememberSuccessfulBuild(LastFileName);
            FileModified = false;
            UpdateFooterBuildFileName();
            if (MidsContext.Character != null)
            {
                MidsContext.Character.GridNormalizationPendingSave = false;
            }
            //SetTitleBar();
            return true;
        }

        private bool SaveBuildAs()
        {
            FloatTop(false);
            try
            {
                string saveFile;

                if (!string.IsNullOrWhiteSpace(LastFileName))
                {
                    var fileInfo = new FileInfo(LastFileName);
                    saveFile = fileInfo.Name.Replace(fileInfo.Extension, "");
                    DlgSave.InitialDirectory = fileInfo.Directory.FullName;
                }
                else if (!string.IsNullOrWhiteSpace(MidsContext.Character.Name))
                {
                    saveFile = $"{MidsContext.Character.Name} - {MidsContext.Character.Archetype.DisplayName} ({MidsContext.Character.Powersets[0]?.DisplayName ?? "Unresolved"} - {MidsContext.Character.Powersets[1]?.DisplayName ?? "Unresolved"})";
                }
                else
                {
                    saveFile = $"{MidsContext.Character.Archetype.DisplayName} ({MidsContext.Character.Powersets[0]?.DisplayName ?? "Unresolved"} - {MidsContext.Character.Powersets[1]?.DisplayName ?? "Unresolved"})";
                }

                DlgSave.FileName = saveFile;

                if (DlgSave.ShowDialog() == DialogResult.OK)
                {
                    var buildFile = DlgSave.FileName;
                    var extension = Path.GetExtension(buildFile).ToUpperInvariant();
                    switch (extension)
                    {
                        case ".MBD":
                            if (!_buildManager.SaveToFile(buildFile))
                            {
                                return false;
                            }
                            break;
                        case ".MXD":
                            if (!MainModule.MidsController.Toon.Save(DlgSave.FileName))
                            {
                                return false;
                            }
                            break;
                    }

                    LastFileName = buildFile;
                    MidsContext.Config.LastFileName = buildFile;
                    RememberSuccessfulBuild(buildFile);
                    FileModified = false;
                    UpdateFooterBuildFileName();
                    if (MidsContext.Character != null)
                    {
                        MidsContext.Character.GridNormalizationPendingSave = false;
                    }
                    //SetTitleBar(MidsContext.Character.IsHero);

                    return true;
                }

                return false;
            }
            finally { FloatTop(true); }
        }

        private void SetLockedPoolsState()
        {
            // Pool powerset must be selected and have at least one power picked
            for (var i = 0; i < 5; i++)
            {
                MainModule.MidsController.Toon.PoolLocked[i] = (MidsContext.Character.Powersets[i + 3]?.nID ?? -1) > -1 &&
                                                               MidsContext.Character.CurrentBuild.Powers.Any(e => e?.Power != null && e.Power.FullName.StartsWith(MidsContext.Character.Powersets[i + 3] == null ? "   " : MidsContext.Character.Powersets[i + 3].FullName));
            }
        }

        private bool GameImport(string? buildString, bool finalizeTransition = true)
        {
            try
            {
                var importHandle = new ImportFromBuildsave(buildString);
                var listPowers = importHandle.Parse();

                if (listPowers == null)
                {
                    return false;
                }

                return InjectBuild(buildString, listPowers, importHandle.GetPowersets(), importHandle.GetCharacterInfo(),
                    finalizeTransition: finalizeTransition);
            }
            catch (Exception e)
            {
                ShowThemedMessage(
                    $"{e.Message}\r\n\r\n{e.StackTrace}",
                    "Import Build",
                    icon: MessageBoxEx.MessageBoxExIcon.Error);
                return false;
            }
        }

        private bool ForumImport(string? buildString, bool finalizeTransition = true)
        {
            try
            {
                var importHandle = new ImportFromBuildsave(buildString);
                var listPowers = importHandle.ParseForumPost();

                if (listPowers == null)
                {
                    return false;
                }

                return InjectBuild(buildString, listPowers, importHandle.GetPowersets(), importHandle.GetCharacterInfo(),
                    finalizeTransition: finalizeTransition);
            }
            catch (Exception e)
            {
                ShowThemedMessage(
                    $"{e.StackTrace}\r\n\r\n{e.Message}",
                    "Import Build",
                    icon: MessageBoxEx.MessageBoxExIcon.Error);
                return false;
            }
        }

        private bool InjectBuild(string? buildFile, List<PowerEntry> listPowers, UniqueList<string> listPowersetsFull,
            RawCharacterInfo characterInfo, bool addToAutoOpen = false, bool finalizeTransition = true)
        {
            bool ownsPlannerLoadScope = _activePlannerBuildLoadModeScope is null;
            EnsurePlannerBuildLoadModeScope();

            var psFullNames = listPowersetsFull
                .Where(e => !e.StartsWith("Incarnate.Lore_Pet_"))
                .Select(e => e.Contains('.')
                    ? e
                    : DatabaseAPI.GetPowersetByName(e, characterInfo.Archetype)?.FullName)
                .Distinct()
                .ToList();

            listPowersetsFull = new UniqueList<string>();
            foreach (var ps in psFullNames)
            {
                listPowersetsFull.Add(ps);
            }

            var listPowersets = new UniqueList<string>();
            var trunkPowersets = listPowersetsFull
                .Select(e => DatabaseAPI.GetPowersetByFullname(e) ?? null)
                .Where(e => e is { SetType: Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary, nIDTrunkSet: > -1 })
                .Select(e => DatabaseAPI.Database.Powersets[e.nIDTrunkSet].FullName)
                .ToList();

            foreach (var ps in listPowersetsFull)
            {
                if (!trunkPowersets.Contains(ps))
                {
                    listPowersets.Add(ps);
                }
            }

            // Need to pad pools powers list so there are 4
            // So epic pools doesn't end up shown as a regular pool...
            ImportBase.FilterVEATPools(ref listPowersets);
            ImportBase.FixUndetectedPowersets(ref listPowersets);
            ImportBase.FinalizePowersetsList(ref listPowersets, listPowers, trunkPowersets);
            ImportBase.PadPowerPools(ref listPowersets);
            ImportBase.FilterTempPowersets(ref listPowersets);
            ImportBase.SortPowersets(ref listPowersets);

            _ = MidsContext.Character.LoadPowerSetsByName(listPowersets);
            var importedLevel = Math.Clamp(characterInfo.Level - 1, 0, Character.MaxLevel);
            var progressionPolicy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
            MidsContext.Character.SetExplicitBuildLevel(importedLevel);
            MidsContext.Character.CurrentBuild.LastPower =
                Math.Max(0, progressionPolicy.GetNormalPowerPickCountAtLevel(importedLevel) - 1);

            var powerEntryList = listPowers.OrderBy(x => x.Level).ToList();
            var pickedSlots = 0;
            try
            {
                for (var k = 0; k < listPowers.Count; k++)
                {
                    if (powerEntryList[k].PowerSet?.FullName.Contains("Inherent") == true)
                    {
                        continue;
                    }

                    // Incarnate, Temps, Accolades
                    if (powerEntryList[k].PowerSet?.FullName.StartsWith("Incarnate") == true |
                        powerEntryList[k].PowerSet?.FullName.StartsWith("Temporary_Powers") == true)
                    {
                        if (!MidsContext.Character.CurrentBuild.PowerUsed(powerEntryList[k].Power))
                        {
                            MidsContext.Character.CurrentBuild.AddPower(powerEntryList[k].Power, 49).StatInclude = true;
                        }

                        continue;
                    }

                    // Regular powers
                    PowerPickedNoRedraw(powerEntryList[k]);
                }
            }
            catch (Exception ex)
            {
                if (ownsPlannerLoadScope)
                {
                    RollbackPlannerBuildLoadModeScope();
                }

                ShowThemedMessage(
                    $"{ex.Message}\r\n{ex.StackTrace}",
                    "Load Build",
                    icon: MessageBoxEx.MessageBoxExIcon.Error);
                return false;
            }

            // Automatic inherents such as Sprint, Health, and Stamina are created by
            // validation. Materialize them before copying the game's enhancement slots.
            MidsContext.Character.Validate();

            var sl = new SlotLevelQueue();
            try
            {
                foreach (var pe in MidsContext.Character.CurrentBuild.Powers)
                {
                    if (pe?.Power == null)
                    {
                        continue; // Not picked power will be in the list, but not instantiated!
                    }

                    var pList = powerEntryList.Where(e => pe.Power.FullName == e.Power?.FullName).ToArray();
                    if (pList.Length == 0)
                    {
                        continue;
                    }

                    if (!DatabaseAPI.Database.Power[pe.NIDPower].Slottable)
                    {
                        continue;
                    }

                    if (DatabaseAPI.Database.Power[pe.NIDPower].VariableEnabled)
                    {
                        var initialStacks = Math.Max(DatabaseAPI.Database.Power[pe.NIDPower].VariableMin,
                            Math.Min(DatabaseAPI.Database.Power[pe.NIDPower].VariableMax,
                                DatabaseAPI.Database.Power[pe.NIDPower].VariableStart));
                        pe.VariableValue = initialStacks;
                    }

                    var p = pList.First();
                    while (pe.Slots.Length < p.Slots.Length)
                    {
                        pe.AddSlot(Character.MaxLevel);
                    }

                    p.Slots.CopyTo(pe.Slots, 0);
                    for (var i = 0; i < pe.Slots.Length; i++)
                    {
                        if (i == 0)
                        {
                            pe.Slots[i].Source = SlotSourceKind.AutoBase;
                            pe.Slots[i].Level = pe.Level;
                        }
                        else if (pe.Slots[i].Source == SlotSourceKind.Granted || pe.Slots[i].IsInherent)
                        {
                            pe.Slots[i].Source = SlotSourceKind.Granted;
                            pe.Slots[i].Level = Math.Max(pe.Level, pe.Slots[i].Level);
                        }
                        else
                        {
                            pe.Slots[i].Source = SlotSourceKind.Bought;
                            pe.Slots[i].Level = sl.PickSlot();
                            pickedSlots++;
                        }
                    }
                }

                MidsContext.Character.CurrentBuild.ReconcileFixedSlots();
            }
            catch (Exception ex)
            {
                if (ownsPlannerLoadScope)
                {
                    RollbackPlannerBuildLoadModeScope();
                }

                ShowThemedMessage(
                    $"{ex.Message}\r\n{ex.StackTrace}",
                    "Load Build",
                    icon: MessageBoxEx.MessageBoxExIcon.Error);
                return false;
            }

            FixStatIncludes();
            FileModified = false;
            MidsContext.Character.Lock();
            MidsContext.Character.RefreshPoolLocks();
            AssetManager.OriginIndex = MidsContext.Character.Origin;
            if (addToAutoOpen)
            {
                MidsContext.Config.LastFileName = buildFile;
                LastFileName = buildFile;
            }
            else
            {
                MidsContext.Config.LastFileName = "";
                LastFileName = "";
            }

            //SetEnhCheckModePosition();
            //SetTitleBar();

            var idx = -1;
            if (MidsContext.Config.BuildMode is Enums.dmModes.Normal or Enums.dmModes.Respec)
            {
                idx = MainModule.MidsController.Toon.GetFirstAvailablePowerIndex(MainModule.MidsController.Toon.RequestedLevel);
                if (idx < 0)
                {
                    idx = MainModule.MidsController.Toon.GetFirstAvailablePowerIndex();
                }
            }
            else if (DatabaseAPI.Database.Levels[MidsContext.Character.Level].LevelType() == Enums.dmItem.Power)
            {
                idx = MainModule.MidsController.Toon.GetFirstAvailablePowerIndex();
                drawing.HighlightSlot(-1);
            }

            if (MainModule.MidsController.Toon.Complete)
            {
                drawing.HighlightSlot(-1);
            }

            if ((idx > -1) & (idx <= MidsContext.Character.CurrentBuild.Powers.Count))
            {
                MidsContext.Character.RequestedLevel = MidsContext.Character.CurrentBuild.Powers[idx].Level;
                MidsContext.Character.SetLevelTo(MidsContext.Character.CurrentBuild.Powers[idx].Level);
            }
            else
            {
                MidsContext.Character.RequestedLevel = importedLevel;
                MidsContext.Character.SetLevelTo(importedLevel);
            }

            MidsContext.Archetype = MidsContext.Character.Archetype;
            MidsContext.Character.Lock();
            MidsContext.Character.ResetLevel();
            MidsContext.Character.RefreshPoolLocks();
            AssetManager.OriginIndex = MidsContext.Character.Origin;
            var powerEntryArray = DeepCopyPowerList();
            RearrangeAllSlotsInBuild(powerEntryArray, true);
            ShallowCopyPowerList(powerEntryArray);
            if (finalizeTransition)
            {
                FinalizeBuildTransition(
                    BuildTransitionKind.LoadedBuild,
                    skipResize: true,
                    refreshToolWindows: true);
            }

            return true;
        }

        private bool RunSchemaCommands(string url)
        {
            var returnData = false;
            var code = url.Replace("mrb://", "");
            var options = new RestClientOptions("https://api.midsreborn.com")
            {
                Timeout = TimeSpan.FromSeconds(30),
            };
            using var client = new RestClient(options);
            var response = client.Get<SchemaData>($"build/redirect-to-schema/{code}");
            if (response is not null)
            {
                returnData = DoLoadFromSchema(response);
            }
            return returnData;
        }

        private bool DoLoadFromSchema(SchemaData response)
        {
            PrepareForBuildTransition(BuildTransitionKind.LoadedBuild);
            var ret = response.Data != null &&
                      RunLoadedBuildReader(() => _buildManager.ValidateAndLoadSchemaData(response.Data));
            if (ret)
            {
                ClearLoadedBuildFileState();
                FinalizeBuildTransition(
                    BuildTransitionKind.LoadedBuild,
                    skipResize: true,
                    refreshToolWindows: true);
                return true;
            }

            StartNewBlankBuild(refreshToolWindows: true, assumePrepared: true);
            return false;
        }

        private static bool HasCachedIds(int[]? cachedIds, IReadOnlyList<int> ids)
        {
            return cachedIds is not null && cachedIds.Length == ids.Count && cachedIds.SequenceEqual(ids);
        }

        private void PowerPickedNoRedraw(PowerEntry source)
        {
            var build = MidsContext.Character.CurrentBuild;
            var preferredIndex = build.Powers.FindIndex(entry =>
                entry is { Chosen: true, NIDPower: < 0 } &&
                entry.Level == source.Level);
            var previousRequestedLevel = MainModule.MidsController.Toon.RequestedLevel;
            try
            {
                MainModule.MidsController.Toon.RequestedLevel = source.Level;
                MainModule.MidsController.Toon.BuildPower(
                    source.NIDPowerset,
                    source.NIDPower,
                    preferredHistoryIndex: preferredIndex,
                    noPoolShuffle: true,
                    deferValidation: true);
            }
            finally
            {
                MainModule.MidsController.Toon.RequestedLevel = previousRequestedLevel;
            }

            var placedIndex = build.FindInToonHistory(source.NIDPower);
            if (placedIndex < 0 || placedIndex >= build.Powers.Count || build.Powers[placedIndex] == null)
            {
                return;
            }

            var placed = build.Powers[placedIndex]!;
            placed.StatInclude = source.StatInclude;
            placed.ProcInclude = source.ProcInclude;
            placed.Tag = source.Tag;
            placed.VariableValue = source.VariableValue;
            placed.PlannerInputs = new Dictionary<string, int>(source.PlannerInputs, StringComparer.Ordinal);
            placed.InherentSlotsUsed = source.InherentSlotsUsed;
            placed.SubPowers = (PowerSubEntry[])source.SubPowers.Clone();
        }

        private void FloatTop(bool onTop)
        {
            if (!onTop)
            {
                if (fSets != null)
                {
                    top_fSets = fSets.TopMost;
                    if (fSets.TopMost)
                    {
                        fSets.TopMost = false;
                    }
                }

                if (fGraphStats != null)
                {
                    top_fGraphStats = fGraphStats.TopMost;
                    if (fGraphStats.TopMost)
                    {
                        fGraphStats.TopMost = false;
                    }
                }

                if (fGraphCompare != null)
                {
                    top_fGraphCompare = fGraphCompare.TopMost;
                    if (fGraphCompare.TopMost)
                    {
                        fGraphCompare.TopMost = false;
                    }
                }

                if (fTotals2 != null)
                {
                    top_fTotals = fTotals2.TopMost;
                    if (fTotals2.TopMost)
                    {
                        fTotals2.TopMost = false;
                    }
                }

                if (fRecipe != null)
                {
                    top_fRecipe = fRecipe.TopMost;
                    if (fRecipe.TopMost)
                    {
                        fRecipe.TopMost = false;
                    }
                }

                if (fData != null)
                {
                    top_fData = fData.TopMost;
                    if (fData.TopMost)
                    {
                        fData.TopMost = false;
                    }
                }

                if (fSetFinder == null)
                {
                    return;
                }

                top_fSetFinder = fSetFinder.TopMost;
                if (fSetFinder.TopMost)
                {
                    fSetFinder.TopMost = false;
                }
            }
            else
            {
                BringToFront();
                if (fSets != null && fSets.TopMost != top_fSets)
                {
                    fSets.TopMost = top_fSets;
                    if (fSets.TopMost)
                    {
                        fSets.BringToFront();
                    }
                }

                if (fGraphStats != null && fGraphStats.TopMost != top_fGraphStats)
                {
                    fGraphStats.TopMost = top_fGraphStats;
                    if (fGraphStats.TopMost)
                    {
                        fGraphStats.BringToFront();
                    }
                }

                if (fGraphCompare != null && fGraphCompare.TopMost != top_fGraphCompare)
                {
                    fGraphCompare.TopMost = top_fGraphCompare;
                    if (fGraphCompare.TopMost)
                    {
                        fGraphCompare.BringToFront();
                    }
                }

                if (fTotals2 != null && fTotals2.TopMost != top_fTotals)
                {
                    fTotals2.TopMost = top_fTotals;
                    if (fTotals2.TopMost)
                    {
                        fTotals2.BringToFront();
                    }
                }

                if (fRecipe != null && fRecipe.TopMost != top_fRecipe)
                {
                    fRecipe.TopMost = top_fRecipe;
                    if (fRecipe.TopMost)
                    {
                        fRecipe.BringToFront();
                    }
                }

                if (fData != null && fData.TopMost != top_fData)
                {
                    fData.TopMost = top_fData;
                    if (fData.TopMost)
                    {
                        fData.BringToFront();
                    }
                }

                if (fSetFinder == null || fSetFinder.TopMost == top_fSetFinder)
                {
                    return;
                }

                fSetFinder.TopMost = top_fSetFinder;
                if (fSetFinder.TopMost)
                {
                    fSetFinder.BringToFront();
                }
            }
        }

        private void EditAccoladesOrTemps(int hIdPower)
        {
            if (hIdPower <= -1 || MidsContext.Character.CurrentBuild.Powers[hIdPower].SubPowers.Length <= 0)
            {
                return;
            }

            var iPowers = MidsContext.Character.CurrentBuild.Powers[hIdPower].SubPowers
                .Select(t => DatabaseAPI.Database.Power[t.nIDPower])
                .ToList();
            var title = DatabaseAPI.Database.Power[MidsContext.Character.CurrentBuild.Powers[hIdPower].NIDPower].DisplayName;
            var powerAnchor = drawing?.GetPowerButtonRect(hIdPower) ?? Rectangle.Empty;
            var anchorBounds = powerAnchor == Rectangle.Empty
                ? Rectangle.Empty
                : ToFormClientRect(canvas, powerAnchor);

            ShowSpecialPowerFlyout(
                anchorControl: null,
                category: SpecialPowerCategory.Subset,
                explicitPowers: iPowers.OfType<IPower>().ToList(),
                title: title,
                anchorOverride: anchorBounds);
            LastClickPlacedSlot = false;
        }

        private void OnGradePick(Enums.eEnhGrade grade)
        {
            CompleteBulkEnhancementEdit(MidsContext.Character?.CurrentBuild.SetEnhGrades(grade) == true);
        }

        private void DisplayFormatChanged()
        {
            GetBestDamageValues();
            RefreshInfo();
        }

        private void FloatData(bool show)
        {
            if (show)
            {
                if (fData == null)
                {
                    var iParent = this;
                    fData = new frmData(() => FloatData(false));
                }

                ShowCenteredTool(fData);
                FloatUpdate();
                fData.Activate();
            }
            else
            {
                if (fData == null)
                {
                    return;
                }

                fData.Hide();
                fData.Dispose();
                fData = null;
            }
        }

        private void SetDamageMenuCheckMarks()
        {
            switch (MidsContext.Config.DamageMath.ReturnValue)
            {
                case ConfigData.EDamageReturn.Numeric:
                    tsViewDPS_New.Checked = false;
                    tsViewActualDamage_New.Checked = true;
                    tlsDPA.Checked = false;
                    break;
                case ConfigData.EDamageReturn.DPS:
                    tsViewDPS_New.Checked = true;
                    tsViewActualDamage_New.Checked = false;
                    tlsDPA.Checked = false;
                    break;
                case ConfigData.EDamageReturn.DPA:
                    tsViewDPS_New.Checked = false;
                    tsViewActualDamage_New.Checked = false;
                    tlsDPA.Checked = true;
                    break;
            }
        }

        private I9Slot? GetRepeatEnhancement(int powerIndex, int iSlotIndex)
        {
            if (LastEnhPlaced == null)
            {
                return new I9Slot();
            }

            if (MidsContext.Character.CurrentBuild.Powers[powerIndex].NIDPower < 0)
            {
                return new I9Slot();
            }

            if (LastEnhPlaced.Enh <= -1)
            {
                return new I9Slot();
            }

            if (DatabaseAPI.Database.Enhancements[LastEnhPlaced.Enh].TypeID != Enums.eType.SetO)
            {
                return DatabaseAPI.Database.Power[MidsContext.Character.CurrentBuild.Powers[powerIndex].NIDPower]
                    .IsEnhancementValid(LastEnhPlaced.Enh)
                    ? LastEnhPlaced
                    : new I9Slot();
            }

            var firstValidSetEnh = GetFirstValidSetEnh(iSlotIndex, powerIndex);
            if (firstValidSetEnh <= -1)
            {
                return new I9Slot();
            }

            LastEnhPlaced.Enh = firstValidSetEnh;
            LastEnhPlaced.IOLevel = DatabaseAPI.Database.Enhancements[firstValidSetEnh]
                .CheckAndFixIOLevel(LastEnhPlaced.IOLevel);
            return LastEnhPlaced;
        }

        private int GetFirstValidSetEnh(int slotIndex, int hID)
        {
            if (LastEnhPlaced == null || LastEnhPlaced.Enh < 0 || DatabaseAPI.Database.Enhancements[LastEnhPlaced.Enh].TypeID != Enums.eType.SetO)
            {
                return -1;
            }

            var nIdSet = DatabaseAPI.Database.Enhancements[LastEnhPlaced.Enh].nIDSet;
            if (nIdSet < 0)
            {
                return -1;
            }

            if (MidsContext.Character.CurrentBuild.EnhancementTest(slotIndex, hID, LastEnhPlaced.Enh, true))
            {
                return LastEnhPlaced.Enh;
            }

            var variantKind = DatabaseAPI.GetSetVariantKind(LastEnhPlaced.Enh);
            var setEnhancements = DatabaseAPI.GetOrderedRepeatSetEnhancementCandidates(nIdSet, LastEnhPlaced.Enh, variantKind);
            for (var index = 0; index < setEnhancements.Count; index++)
            {
                if (MidsContext.Character.CurrentBuild.EnhancementTest(slotIndex, hID, setEnhancements[index], true))
                {
                    return setEnhancements[index];
                }
            }

            return -1;
        }

        private void StartFlip(int iPowerIndex)
        {
            if (FlipActive)
            {
                EndFlip();
            }

            if (iPowerIndex <= -1 || MidsContext.Character.CurrentBuild.Powers[iPowerIndex].Slots.Length == 0)
            {
                return;
            }

            FileModified = true;
            MainModule.MidsController.Toon.FlipSlots(iPowerIndex);
            QueueDeferredMutationRefresh(
                BuildMutationKind.Enhancement,
                requiresValidation: true,
                refreshHover: true);
            FlipPowerID = iPowerIndex;
            FlipSlotState = new int[MidsContext.Character.CurrentBuild.Powers[iPowerIndex].Slots.Length];
            var num = FlipSlotState.Length - 1;
            for (var index = 0; index <= num; ++index)
                FlipSlotState[index] = -(FlipStepDelay * index);
            FlipGP = new PowerEntry();
            FlipGP.Assign(MidsContext.Character.CurrentBuild.Powers[iPowerIndex]);
            FlipGP.Slots = Array.Empty<SlotEntry>();
            tmrGfx ??= new System.Windows.Forms.Timer(Container!);
            tmrGfx.Interval = FlipInterval;
            FlipActive = true;
            tmrGfx.Enabled = true;
            tmrGfx.Start();
        }

        private void DoFlipStep()
        {
            if (!FlipActive)
            {
                return;
            }

            var currentBuild = MidsContext.Character.CurrentBuild;
            var power = currentBuild.Powers[FlipPowerID];
            drawing.DrawPowerSlot(ref power);
            var index = -1;
            var Enh1 = -1;
            var Enh2 = -1;
            I9Slot? i9Slot1 = null;
            I9Slot? i9Slot2 = null;
            var recolorIa = BuildRenderer.GetRecolorIa(MainModule.MidsController.Toon.IsHero);
            using var solidBrush = new SolidBrush(Color.FromArgb(160, 0, 0, 0));
            var num1 = FlipSlotState.Length - 1;
            Rectangle rectangle1;
            for (var i = 0; i <= num1; ++i)
            {
                ++FlipSlotState[i];
                var num2 = 1f;
                var powerEntry = MidsContext.Character.CurrentBuild.Powers[FlipPowerID];
                var slot = powerEntry.Slots[i];
                if (FlipSlotState[i] < 0)
                {
                    index = slot.FlippedEnhancement.Enh;
                    Enh1 = index;
                    Enh2 = slot.Enhancement.Enh;
                    i9Slot1 = slot.FlippedEnhancement;
                    i9Slot2 = slot.Enhancement;
                }
                else if (FlipSlotState[i] > FlipSteps)
                {
                    index = slot.Enhancement.Enh;
                    Enh1 = index;
                    Enh2 = slot.FlippedEnhancement.Enh;
                    i9Slot1 = slot.Enhancement;
                    i9Slot2 = slot.FlippedEnhancement;
                }

                if (FlipSlotState[i] >= 0 && FlipSlotState[i] <= FlipSteps)
                {
                    var num3 = FlipSlotState[i] / (FlipSteps / 2f);
                    if (num3 > 1.0)
                    {
                        num2 = (float)(-1.0 * (1.0 - num3));
                        index = slot.Enhancement.Enh;
                        Enh1 = index;
                        Enh2 = slot.FlippedEnhancement.Enh;
                        i9Slot1 = slot.Enhancement;
                        i9Slot2 = slot.FlippedEnhancement;
                    }
                    else
                    {
                        num2 = 1f - num3;
                        index = slot.FlippedEnhancement.Enh;
                        Enh1 = index;
                        Enh2 = slot.Enhancement.Enh;
                        i9Slot1 = slot.FlippedEnhancement;
                        i9Slot2 = slot.Enhancement;
                    }
                }

                rectangle1 = drawing.GetEnhancementSlotRect(FlipPowerID, i);
                if (!(num2 > 0.0))
                {
                    continue;
                }

                if (rectangle1.IsEmpty)
                {
                    continue;
                }

                var rectangle2 = new Rectangle((int)Math.Round(rectangle1.X + (rectangle1.Width - rectangle1.Width * num2) / 2.0),
                    rectangle1.Y,
                    (int)Math.Round(rectangle1.Width * num2),
                    rectangle1.Height);
                if (index > -1)
                {
                    var graphics = drawing.BxBuffer.Graphics;
                    if (i9Slot1 != null)
                    {
                        AssetManager.DrawFlippingEnhancement(graphics, rectangle1, num2,
                            DatabaseAPI.Database.Enhancements[index].ImageIdx,
                            AssetManager.ToGfxGrade(DatabaseAPI.Database.Enhancements[index].TypeID, i9Slot1.Grade));
                    }
                }
                else
                {
                    drawing.BxBuffer.Graphics?.DrawImage(AssetManager.EmptySlot.Bitmap, rectangle2, 0, 0, 64, 64,
                        GraphicsUnit.Pixel, recolorIa);
                }

                if ((MidsContext.Config.CalcEnhLevel == Enums.eEnhRelative.None) | (slot.Level >= MidsContext.Config.ForceLevel) | ((drawing.InterfaceMode == Enums.eInterfaceMode.PowerToggle) & !powerEntry.StatInclude))
                {
                    rectangle2.Inflate(1, 1);
                    drawing.BxBuffer.Graphics?.FillEllipse(solidBrush, rectangle2);
                }

                if (!((dataView == null) | (i9Slot1 == null) | (i9Slot2 == null)))
                {
                    dataView?.FlipStage(i, Enh1, Enh2, num2, powerEntry.NIDPower, i9Slot1.Grade, i9Slot2.Grade);
                }
            }

            rectangle1 = drawing.GetPowerAreaRect(FlipPowerID);
            rectangle1.Inflate(2, 2);
            canvas.Invalidate(rectangle1);
            if (FlipSlotState[^1] >= FlipSteps)
            {
                EndFlip();
            }
        }

        private void tmrGfx_Tick(object? sender, EventArgs e)
        {
            if (FlipActive)
            {
                DoFlipStep();
            }
        }

        private void EndFlip()
        {
            FlipActive = false;
            tmrGfx.Enabled = false;
            FlipPowerID = -1;
            FlipSlotState = [];
            DoRedraw();
        }

        private void EnhancementModified()
        {
            DoRedraw();
            FileModified = true;
            ClearTransientInteractionState();
            QueueDeferredMutationRefresh(
                BuildMutationKind.Enhancement,
                requiresValidation: true,
                refreshHover: true);
        }

        private void CommitImmediatePowerMutation(
            int powerIndex,
            ref PowerEntry? powerEntry,
            BuildMutationKind mutationKind,
            bool requiresValidation,
            IReadOnlyList<PowerToggleVisualState> toggleStatesBefore)
        {
            FileModified = true;
            ClearTransientInteractionState();
            if (mutationKind == BuildMutationKind.StatToggle)
            {
                var plannerState = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
                // Enabling Pack Mentality represents at least one active stack. Keep
                // a previously selected higher count when toggling it off and back on.
                if (powerEntry is { StatInclude: true, VariableValue: <= 0 } &&
                    powerEntry.Power?.FullName.Equals("Inherent.Inherent.Pack_Mentality", StringComparison.OrdinalIgnoreCase) == true)
                {
                    powerEntry.VariableValue = 1;
                }
                var resolutionPassesBefore = plannerState.ResolutionPassCount;
                MidsContext.Character?.RefreshPlannerState(powerEntry?.Power);
                PlannerTogglePasses.RecordStateResolutions(
                    plannerState.ResolutionPassCount - resolutionPassesBefore);
                // Static planner payloads are hidden and pre-materialized. Their active
                // state changes totals, not visible membership, so keep the layout stable.
                RedrawChangedTogglePowers(powerIndex, toggleStatesBefore);
                PlannerTogglePasses.RecordRepaint();
            }
            else
            {
                RedrawChangedTogglePowers(powerIndex, toggleStatesBefore);
            }
            QueueDeferredMutationRefresh(
                mutationKind,
                requiresValidation && mutationKind != BuildMutationKind.StatToggle,
                refreshHover: true);
        }

        private void RedrawChangedTogglePowers(
            int fallbackPowerIndex,
            IReadOnlyList<PowerToggleVisualState> toggleStatesBefore)
        {
            var powers = MidsContext.Character?.CurrentBuild?.Powers;
            if (powers == null)
            {
                canvas.Invalidate();
                return;
            }

            var changedIndices = BuildRenderer.GetChangedToggleVisualStateIndices(
                toggleStatesBefore,
                powers);
            if (changedIndices.Count == 0)
            {
                if (fallbackPowerIndex < 0 || fallbackPowerIndex >= powers.Count)
                {
                    canvas.Invalidate();
                    return;
                }

                changedIndices = [fallbackPowerIndex];
            }

            foreach (var changedIndex in changedIndices)
            {
                var changedPower = powers[changedIndex];
                RedrawSinglePower(changedIndex, ref changedPower, singleDraw: true);
            }
        }

        private void ClearTransientInteractionState()
        {
            _interaction.ListHover = ListHoverState.None;
            _interaction.CanvasHover = BuildRenderer.BuildHitTestResult.None;
            HidePopup();
        }

        private void QueueDeferredInfoRefresh(bool refreshHover = true)
        {
            QueueDeferredMutationRefresh(
                BuildMutationKind.DerivedRefresh,
                requiresValidation: false,
                refreshHover);
        }

        private void QueueDeferredMutationRefresh(
            BuildMutationKind mutationKind,
            bool requiresValidation,
            bool refreshHover)
        {
            MainModule.MidsController.Toon?.InvalidateDisplaySnapshotCache();
            _mutationCoordinator.Record(mutationKind, requiresValidation, refreshHover);
            if (_deferredInfoRefreshQueued || !IsHandleCreated || IsDisposed || Disposing)
            {
                return;
            }

            _deferredInfoRefreshQueued = true;
            BeginInvoke((MethodInvoker)FlushDeferredInfoRefresh);
        }

        private void FlushDeferredInfoRefresh()
        {
            _deferredInfoRefreshQueued = false;
            var mutationBatch = _mutationCoordinator.Drain();

            if (IsDisposed || Disposing)
            {
                return;
            }

            if (mutationBatch.Kind == BuildMutationKind.None)
            {
                return;
            }

            if (mutationBatch.Kind.HasFlag(BuildMutationKind.Power))
            {
                var normalization = BuildGridNormalizer.Normalize(MidsContext.Character);
                if (normalization.Changed)
                {
                    DoRedraw();
                }
            }

            if (mutationBatch.RequiresValidation)
            {
                MidsContext.Character?.Validate();
                // Validation can materialize or remove automatic/inherent powers. The
                // mutation's immediate redraw happened before validation, so remeasure
                // the build surface now that the final inherent grid is known.
                DoRedraw();
            }

            var refreshTimer = Stopwatch.StartNew();
            if (MidsContext.Character != null && MainModule.MidsController.Toon != null)
            {
                var calculationInput = CalculationInputSnapshot.Capture(
                    MidsContext.Character,
                    mutationBatch.Revision,
                    mutationBatch.Kind);
                MainModule.MidsController.Toon.GenerateCalculation(calculationInput);
                if (mutationBatch.Kind.HasFlag(BuildMutationKind.StatToggle))
                {
                    PlannerTogglePasses.RecordTotalsPass();
                }
            }

            RefreshInfo(
                recalculate: false,
                newData: false,
                refreshFloatingWindows: false);
            refreshTimer.Stop();
            if (refreshTimer.ElapsedMilliseconds > 100)
            {
                Debug.WriteLine(
                    $"Deferred {mutationBatch.Kind} refresh took {refreshTimer.ElapsedMilliseconds} ms.");
            }

            QueueDeferredToolWindowRefresh(
                recalculateSalvage: mutationBatch.Kind.HasFlag(BuildMutationKind.Enhancement));

            if (!_mutationCoordinator.IsCurrent(mutationBatch.Revision) && _mutationCoordinator.HasPending)
            {
                QueueDeferredMutationRefresh(
                    BuildMutationKind.DerivedRefresh,
                    requiresValidation: false,
                    refreshHover: mutationBatch.RefreshHover);
                return;
            }

            var cursorOnCanvas = canvas.ClientRectangle.Contains(canvas.PointToClient(Cursor.Position));
            if (!mutationBatch.RefreshHover || EnhPickerActive || !cursorOnCanvas)
            {
                return;
            }

            HandleCanvasHover(canvas.PointToClient(Cursor.Position));
        }

        private void QueueDeferredToolWindowRefresh(bool recalculateSalvage)
        {
            _deferredSalvageRecalculationRequested |= recalculateSalvage;
            if (_deferredToolWindowRefreshQueued || !IsHandleCreated || IsDisposed || Disposing)
            {
                return;
            }

            _deferredToolWindowRefreshQueued = true;
            BeginInvoke((MethodInvoker)(() =>
            {
                _deferredToolWindowRefreshQueued = false;
                if (IsDisposed || Disposing)
                {
                    return;
                }

                var shouldRecalculateSalvage = _deferredSalvageRecalculationRequested;
                _deferredSalvageRecalculationRequested = false;
                if (shouldRecalculateSalvage)
                {
                    fRecipe?.RecalcSalvage();
                }

                FloatUpdate();
            }));
        }

        private void DataView_SlotFlip(int powerIndex)
        {
            StartFlip(powerIndex);
        }

        private void ApplyCommittedSettings()
        {
            I9Picker.ResetSessionDefaults();

            tsViewIOLevels.Checked = !MidsContext.Config.I9.HideIOLevels;
            tsViewRelative.Checked = MidsContext.Config.ShowEnhRel;
            tsViewSOLevels.Checked = MidsContext.Config.ShowSoLevels;
            tsViewSlotLevels.Checked = MidsContext.Config.ShowSlotLevels;
            tsViewRelativeAsSigns.Checked = MidsContext.Config.ShowRelSymbols;
            tsIODefault.Text = $"Saved Default ({MidsContext.Config.I9.DefaultIOLevel + 1})";
            slotLevelsEx.ToggleState = MidsContext.Config.ShowSlotLevels
                ? MidsVectorButton.States.ToggledOn
                : MidsVectorButton.States.ToggledOff;
            SyncPowerDetailPopupPreferenceUi();

            DlgOpen.InitialDirectory = MidsContext.Config.BuildsPath;
            DlgSave.InitialDirectory = MidsContext.Config.BuildsPath;
            _lastRendererDisplayLayout = null;
            MainModule.MidsController.Toon?.InvalidateDisplaySnapshotCache();
            UpdateUiControls(suppressDuringSetup: true);
            PowerModified(markModified: false, redraw: true, validateCharacter: true, refreshInfo: true);
            Info_Totals(recalculate: true, newData: true, refreshFloatingWindows: true);
            UpdateTitle();
        }

        private void DataView_EnhancementEditRequested(object? sender, DataViewEnhancementEditRequestedEventArgs e)
        {
            if (e.Action == DataViewEnhancementEditAction.Remove)
            {
                ApplyEnhancementSlotMutation(e.PowerIndex, e.SlotIndex, new I9Slot { Enh = -1 }, closePicker: false);
                return;
            }

            var screenAnchor = e.AnchorControl.RectangleToScreen(e.AnchorBounds);
            var canvasAnchor = canvas.RectangleToClient(screenAnchor);
            OpenEnhancementPicker(e.PowerIndex, e.SlotIndex, canvasAnchor);
        }

        private void DataView_ProcInclusionChanged(object? sender, DataViewProcInclusionChangedEventArgs e)
        {
            var powers = MidsContext.Character?.CurrentBuild?.Powers;
            var powerIndex = e.HistoryIndex;
            if (powers == null || powerIndex < 0 || powerIndex >= powers.Count || powers[powerIndex] == null)
            {
                return;
            }

            var powerEntry = powers[powerIndex];
            var currentlyIncluded = !powerEntry.ProcInclude;
            if (!powerEntry.HasProc() || currentlyIncluded == e.Include)
            {
                return;
            }

            var toggleStatesBefore = BuildRenderer.CaptureToggleVisualStates(powers);
            powerEntry.ProcInclude = !e.Include;
            dvLastHistoryIdx = powerIndex;
            dvLastPower = powerEntry.NIDPower;
            CommitImmediatePowerMutation(
                powerIndex,
                ref powerEntry,
                BuildMutationKind.ProcToggle,
                requiresValidation: false,
                toggleStatesBefore);

            // Unlike canvas toggles, this checkbox renders calculated per-power
            // outcomes. Complete the already-queued canonical calculation now so
            // the checked state and proc contribution can never be painted from
            // different revisions.
            FlushDeferredInfoRefresh();
        }

        private void DataView_SlotUpdate(IPower? power, int val)
        {
            if (power == null) return;
            FileModified = true;
            QueueDeferredMutationRefresh(
                BuildMutationKind.DerivedRefresh,
                requiresValidation: true,
                refreshHover: false);
            if (_frmCombatContext?.Visible != true)
            {
                return;
            }

            var pKey = power.CSPrimaryKey;
            if (pKey == null)
            {
                return;
            }

            _frmCombatContext.FeedbackUpdate(pKey, val);
        }

        internal void DoRedraw()
        {
            if (IsHandleCreated)
            {
                // Resolve renderer geometry, backing-buffer extent, canvas height, and the
                // scroll range in one UI-thread transaction. Deferring a second resize pass
                // left the extent stale until the outer window happened to resize.
                UpdateUiLayout(force: true);
                canvas.ResizeToContent();
                canvasScrollPanel.RecalculateLayout();
                canvas.Invalidate();
                return;
            }

            canvas.RequestFullRedraw();
            canvas.ResizeToContent();
        }

        private void UpdateModeInfo()
        {
            if (MidsContext.Config is not null)
            {
                MidsContext.Config.BuildMode = NormalizePlannerBuildMode(MidsContext.Config.BuildMode);
            }

            SyncPlannerModeToggle();
            SyncStaticLevelControl();
        }

        private void FixStatIncludes()
        {
            if (MainModule.MidsController.Toon == null)
            {
                return;
            }

            foreach (var pe in MidsContext.Character.CurrentBuild.Powers)
            {
                if (pe?.Power == null)
                {
                    continue;
                }

                if (PowerEntry.ShouldForceAutoIncluded(pe.Power))
                {
                    pe.StatInclude = true;
                }
                else if (pe.Power.FullName.StartsWith("Temporary_Powers.Temporary_Powers."))
                {
                    pe.StatInclude |= pe.Power.AlwaysToggle;
                }
                else if (pe.Power is not ({ PowerType: Enums.ePowerType.Toggle } or { PowerType: Enums.ePowerType.GlobalBoost } or { PowerType: Enums.ePowerType.Auto_ }) & // Not a toggle, global boost, auto
                         pe.Power is { ClickBuff: false } & // Not a click-buff
                         pe.Slots.Select(e => e.Enhancement.Enh).Any(e => e > -1)) // Has at least one enhancement slotted
                {
                    pe.StatInclude = true;
                }
            }
        }

        private void TsViewSelected()
        {
            UpdateColumnLayoutMenuState(0);
            UpdatePortraitLayoutMenuState();

            switch (MidsContext.Config.ColumnStackingMode)
            {
                // case Enums.eColumnStacking.Horizontal:
                //     tsView3ColH.Checked = true;
                //     break;
                //
                // case Enums.eColumnStacking.Vertical:
                //     tsView3ColV.Checked = true;
                //     break;

                default:
                    switch (MidsContext.Config.Columns)
                    {
                        case 2:
                            UpdateColumnLayoutMenuState(2);
                            break;
                        case 3:
                            UpdateColumnLayoutMenuState(3);
                            break;
                        case 4:
                            UpdateColumnLayoutMenuState(4);
                            break;
                    }

                    break;
            }
        }

        private void UpdateDmBuffer()
        {
            if (MainModule.MidsController.Toon == null || MidsContext.Character == null)
            {
                return;
            }

            Enums.ePowerState powerState;
            string? text;
            switch (MidsContext.Config.BuildMode)
            {
                case Enums.dmModes.Normal or Enums.dmModes.Respec when MidsContext.Config.BuildOption == Enums.dmItem.Slot:
                    powerState = Enums.ePowerState.Open;
                    text = @"Power / Slot";
                    break;
                case Enums.dmModes.Normal or Enums.dmModes.Respec:
                    powerState = Enums.ePowerState.Used;
                    text = @"Power Only";
                    break;
                case Enums.dmModes.LevelUp when DatabaseAPI.Database.Levels[MidsContext.Character.Level].LevelType() == Enums.dmItem.Power:
                    powerState = Enums.ePowerState.Used;
                    text = @"Power";
                    break;
                default:
                    {
                        var slotsLeft = MainModule.MidsController.Toon.SlotsRemaining;
                        var slotText = slotsLeft > 9 ? @"Slots" : @"Slot";
                        powerState = Enums.ePowerState.Open;
                        text = $"{slotsLeft} {slotText}";
                        break;
                    }
            }

            if (MainModule.MidsController.Toon.Complete)
            {
                if (MidsContext.Config is { BuildMode: Enums.dmModes.LevelUp })
                {
                    powerState = Enums.ePowerState.Used;
                }

                text = @"Complete";
            }

            if (dynMode.Lock && MidsContext.Config.BuildMode == Enums.dmModes.LevelUp)
            {
                dynMode.Lock = false;
            }
            else if (MidsContext.Config.BuildMode != Enums.dmModes.LevelUp)
            {
                dynMode.Lock = false;
            }

            switch (powerState)
            {
                case Enums.ePowerState.Used:
                    dynMode.ToggleText.ToggledOff = text;
                    dynMode.ToggleState = MidsVectorButton.States.ToggledOff;
                    break;
                case Enums.ePowerState.Open:
                    dynMode.ToggleText.ToggledOn = text;
                    dynMode.ToggleState = MidsVectorButton.States.ToggledOn;
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }

            if (!dynMode.Lock && MidsContext.Config.BuildMode == Enums.dmModes.LevelUp)
            {
                dynMode.Lock = true;
            }
        }

        private void SetColumns(int columns, Enums.eColumnStacking stackingMode = Enums.eColumnStacking.None)
        {
            bool preferenceChanged =
                columns != MidsContext.Config.Columns ||
                stackingMode != MidsContext.Config.ColumnStackingMode;
            if (preferenceChanged)
            {
                MidsContext.Config.Columns = columns;
                MidsContext.Config.ColumnStackingMode = stackingMode;
            }

            _lastRendererDisplayLayout = null;
            UpdateColumnLayoutMenuState(columns);

            if (drawing != null)
            {
                drawing.Columns = columns;
                drawing.ColumnStackingMode = stackingMode;
                drawing.GetPowersLayout();
                ProcessResizeFrame(forceExact: true);
            }
            else if (IsHandleCreated)
            {
                ProcessResizeFrame(forceExact: true);
            }
        }

        private void UpdateUiControls(bool suppressDuringSetup = false, bool skipResize = false)
        {
            EnsureDropDownCacheIdentity();
            MidsContext.Character?.NormalizeSelectablePowerSets();
            SyncPvModeToggle();
            SyncCombatStateToggle();
            SyncPlannerModeToggle();
            SyncStaticLevelControl();

            slotInfoEx.ToggleState = MidsContext.Config.ShowSlotsRemaining switch
            {
                true => MidsVectorButton.States.ToggledOff,
                false => MidsVectorButton.States.ToggledOn
            };

            using (_events.SuppressIf(suppressDuringSetup))
            {
                Load_AtDropDown();
                atDropDown.SelectedItem = MidsContext.Character?.Archetype;

                LoadOrigins(atDropDown.SelectedItem);
                if (originDropDown.SelectedIndex != MidsContext.Character.Origin)
                {
                    if (MidsContext.Character.Origin < originDropDown.Items.Count)
                        originDropDown.SelectedIndex = MidsContext.Character.Origin;
                    else
                        originDropDown.SelectedIndex = 0;
                    AssetManager.SetOrigin(originDropDown.SelectedItem);
                }

                SyncAlignmentDropDown();

                LoadPrimary(atDropDown.SelectedItem);
                SelectPowersetDropDown(primaryDropDown, MidsContext.Character.Powersets[(int)Enums.PowersetType.Primary]);

                LoadSecondary(atDropDown.SelectedItem);
                SelectPowersetDropDown(secondaryDropDown, MidsContext.Character.Powersets[(int)Enums.PowersetType.Secondary]);

                LoadPools();
                var poolSelectionIndex = 0;
                foreach (var poolSection in StandardPoolSections())
                {
                    var selectedPowerset = MidsContext.Character.Powersets[poolSection.PowersetIndex];
                    SelectPoolDropDown(poolSection.DropDown, selectedPowerset);
                    AuditPoolDropDownSelection(poolSection.DropDown, selectedPowerset, poolSelectionIndex++);
                }

                LoadAncillary();
                var ancillarySection = AncillaryPoolSection();
                SelectPowersetDropDown(
                    ancillarySection.DropDown,
                    MidsContext.Character.Powersets[ancillarySection.PowersetIndex]);

                txtName.Text = MidsContext.Character.Name ?? string.Empty;
                UpdatePowerLists(performLayout: !skipResize);
                ProcessLocks();
                UpdateFooterSummary();

                if (MidsContext.Config.BuildMode == Enums.dmModes.LevelUp)
                {
                    UpdateDmBuffer();
                }
            }

            RefreshPlannerSummaryLayout();
        }

        private static void SetSelectedIndexIfAvailable(ComboBox dropDown, int selectedIndex)
        {
            if (dropDown.Items.Count == 0)
            {
                dropDown.SelectedIndex = -1;
                return;
            }

            dropDown.SelectedIndex = selectedIndex >= 0 && selectedIndex < dropDown.Items.Count
                ? selectedIndex
                : 0;
        }

        private static void SelectPoolDropDown(ComboBox dropDown, IPowerset? selectedPowerset)
        {
            SelectPowersetDropDown(dropDown, selectedPowerset);
        }

        private static void SelectPowersetDropDown(ComboBox dropDown, IPowerset? selectedPowerset)
        {
            if (dropDown.Items.Count == 0 || selectedPowerset == null || selectedPowerset.nID < 0)
            {
                dropDown.SelectedIndex = -1;
                return;
            }

            var selectedIndex = -1;
            for (var index = 0; index < dropDown.Items.Count; index++)
            {
                if (dropDown.Items[index] is IPowerset powerset && powerset.nID == (selectedPowerset?.nID ?? -1))
                {
                    selectedIndex = index;
                    break;
                }
            }

            dropDown.SelectedIndex = selectedIndex;
        }

        private static void AuditPoolDropDownSelection(ComboBox dropDown, IPowerset? characterPowerset, int poolSlot)
        {
            if (dropDown.SelectedItem is not IPowerset selectedPowerset ||
                characterPowerset == null ||
                selectedPowerset.nID == characterPowerset.nID)
            {
                return;
            }

            Debug.WriteLine(
                $"Pool dropdown mismatch: slot {poolSlot}, dropdown={selectedPowerset.FullName} ({selectedPowerset.nID}), character={characterPowerset.FullName} ({characterPowerset.nID})");
        }

        private static bool IsPowersetUsed(IPowerset? powerset)
        {
            var build = MidsContext.Character?.CurrentBuild;
            return powerset is not null &&
                   build?.Powers.Any(power => power is not null &&
                                              power.NIDPowerset == powerset.nID &&
                                              power.IDXPower > -1) == true;
        }

        private static string GetDropDownLockText(MidsDropDownList dropDown)
        {
            return dropDown.SelectedItem switch
            {
                Archetype archetype when !string.IsNullOrWhiteSpace(archetype.DisplayName) => archetype.DisplayName,
                IPowerset powerset when !string.IsNullOrWhiteSpace(powerset.DisplayName) => powerset.DisplayName,
                string text when !string.IsNullOrWhiteSpace(text) => text,
                _ when !string.IsNullOrWhiteSpace(dropDown.Text) => dropDown.Text,
                _ => "Locked"
            };
        }

        private static void ApplyDropDownLock(MidsDropDownList dropDown, bool isLocked)
        {
            if (isLocked)
            {
                var lockText = GetDropDownLockText(dropDown);
                if (!dropDown.IsLocked || !string.Equals(dropDown.LockedText, lockText, StringComparison.Ordinal))
                {
                    dropDown.Lock(lockText);
                }
            }
            else if (dropDown.IsLocked)
            {
                dropDown.Unlock();
            }
        }

        private void ProcessLocks()
        {
            if (MidsContext.Character == null)
            {
                return;
            }

            var primaryUsed = IsPowersetUsed(MidsContext.Character.Powersets[0]);
            var secondaryUsed = IsPowersetUsed(MidsContext.Character.Powersets[1]);
            var secondaryLinked = MidsContext.Character.Powersets[0]?.nIDLinkSecondary > -1;

            ApplyDropDownLock(atDropDown, primaryUsed || secondaryUsed);
            ApplyDropDownLock(primaryDropDown, primaryUsed);
            ApplyDropDownLock(secondaryDropDown, secondaryUsed || secondaryLinked);
            foreach (var poolSection in StandardPoolSections())
            {
                ApplyDropDownLock(
                    poolSection.DropDown,
                    IsPowersetUsed(MidsContext.Character.Powersets[poolSection.PowersetIndex]));
            }

            var ancillarySection = AncillaryPoolSection();
            if (ancillarySection.DropDown.Items.Count is 0)
            {
                ancillarySection.DropDown.Lock("Not Available", true);
            }
            else
            {
                ApplyDropDownLock(
                    ancillarySection.DropDown,
                    IsPowersetUsed(MidsContext.Character.Powersets[ancillarySection.PowersetIndex]));
            }
        }

        private void UpdatePowerLists(bool performLayout = true)
        {
            var ch = MidsContext.Character;
            bool needPrimaryPairRebuild = NeedRebuild(primaryList, ch?.Powersets[0]) ||
                                          NeedRebuild(secondaryList, ch?.Powersets[1]);

            if (needPrimaryPairRebuild)
            {
                UpdateOrAssemble(primaryList, ch?.Powersets[0], true);
                UpdateOrAssemble(secondaryList, ch?.Powersets[1], true);
            }
            else
            {
                RefreshItemStates(primaryList);
                RefreshItemStates(secondaryList);
            }

            var ancillarySection = AncillaryPoolSection();
            bool needAncillaryRebuild = NeedRebuild(ancillarySection.List, ch?.Powersets[ancillarySection.PowersetIndex]) ||
                                        needPrimaryPairRebuild;

            UpdateOrAssemble(ancillarySection.List, ch?.Powersets[ancillarySection.PowersetIndex], needAncillaryRebuild);

            foreach (var poolSection in StandardPoolSections())
            {
                bool needPoolRebuild = needPrimaryPairRebuild || NeedRebuild(poolSection.List, ch?.Powersets[poolSection.PowersetIndex]);
                UpdateOrAssemble(poolSection.List, ch?.Powersets[poolSection.PowersetIndex], forceRebuild: needPoolRebuild);
            }

            if (performLayout)
            {
                RefreshPoolRailLayout();
            }
        }

        private void PrepareHeaderMeasurementScale(float scale, float metricsScale)
        {
            if (_headerChromeHost is null)
            {
                return;
            }

            foreach (var control in EnumerateScaleControls(_headerChromeHost))
            {
                float controlScale = _isInLiveResize && control is ILiveResizeMetricsAware
                    ? metricsScale
                    : scale;
                ApplyScaledFont(control, controlScale);

                if (control is MidsDropDownList dropDown)
                {
                    dropDown.ApplyUiScale(scale);
                }
            }

            ApplyPlannerModeHostMetrics(GetHeaderGeometryScale(metricsScale));
        }

        private void UpdateOrAssemble(MidsListView list, IPowerset? powerset, bool forceRebuild)
        {
            // Null/empty powerset: show “Nothing” and bail
            if (powerset?.Powers is null || powerset.Powers.Length == 0)
            {
                list.ClearItems();
                _powerListBindingSignatures[list] = GetPowersetBindingSignature(powerset);
                _preferredListHeightCache.Remove(list);
                return;
            }

            // Rebuild if needed or forced
            if (forceRebuild || NeedRebuild(list, powerset))
            {
                var built = BuildPowerListItems(powerset); // List<PowerListViewItem>

                // Convert to List<MidsListViewItem> (List<T> is invariant)
                var items = (built.Count > 0)
                    ? built.Cast<MidsListViewItem>().ToList()
                    : [new PowerListViewItem("Nothing", MidsItemState.Disabled)];

                list.Items = items;
                _powerListBindingSignatures[list] = GetPowersetBindingSignature(powerset);
                _preferredListHeightCache.Remove(list);

                // Mirror legacy behavior: refresh states after a rebuild too
                RefreshItemStates(list);
                return;
            }

            // Otherwise, just refresh the existing list in-place
            RefreshItemStates(list);
        }

        private bool NeedRebuild(MidsListView list, IPowerset? powerset)
        {
            var expectedSignature = GetPowersetBindingSignature(powerset);
            return !_powerListBindingSignatures.TryGetValue(list, out var actualSignature) ||
                   actualSignature != expectedSignature;
        }

        private BoundListSignature GetPowersetBindingSignature(IPowerset? powerset)
        {
            if (powerset == null)
            {
                return new BoundListSignature(GetDatabaseIdentity(), -1, string.Empty);
            }

            var sectionSignature = string.Join(
                ",",
                CompositePowersetRules.GetDisplaySections(powerset)
                    .Select(section => $"{section.nID}:{section.Powers?.Length ?? 0}"));
            return new BoundListSignature(GetDatabaseIdentity(), powerset.nID, sectionSignature);
        }

        private List<PowerListViewItem> BuildPowerListItems(IPowerset? powerset)
        {
            var result = new List<PowerListViewItem>();
            if (powerset is null) return result;

            bool pairedBold = MidsContext.Config?.RtFont.PairedBold ?? false;
            var sections = CompositePowersetRules.GetDisplaySections(powerset);
            var showHeadings = sections.Length > 1;

            foreach (var section in sections)
            {
                AddPowersetSectionItems(result, section, pairedBold, showHeadings);
            }

            return result;
        }

        private void AddPowersetSectionItems(
            List<PowerListViewItem> items,
            IPowerset sectionPowerset,
            bool pairedBold,
            bool showHeading)
        {
            if (showHeading)
            {
                items.Add(new PowerListViewItem(
                    displayName: CompositePowersetRules.FormatDisplaySectionHeading(sectionPowerset.DisplayName),
                    state: MidsItemState.Heading,
                    nidSet: sectionPowerset.nID,
                    idxPower: -1,
                    nidPower: -1,
                    tag: sectionPowerset,
                    style: MidsItemFontStyles.Bold,
                    alignment: MidsItemAlign.Center)
                {
                    Bold = pairedBold
                });
            }

            var toon = MainModule.MidsController.Toon;
            var session = DatabaseSessionManager.Instance.Current;
            var packageSession = session.Provider != ProviderId.Unknown;
            var containerKey = new DataKey("powerset", sectionPowerset.FullName).Value;
            var powers = (sectionPowerset.Powers ?? [])
                .Select((power, sourceIndex) => (Power: power, SourceIndex: sourceIndex))
                .Where(item => item.Power is not null &&
                               !item.Power.HiddenPower &&
                               item.Power.Level > 0 &&
                               item.Power.AllowedForClass(MidsContext.Character.Archetype.Idx) &&
                               (!packageSession || session.RuntimeProjections
                                   .QueryForPower(item.Power, PlannerSurface.NormalPowerset)
                                   .Any(projection => projection.Selectable &&
                                                      DataKeyComparer.Instance.Equals(projection.ContainerKey, containerKey))))
                .OrderBy(item => item.Power.Level)
                .ThenBy(item => item.SourceIndex);

            foreach (var presentedPower in powers)
            {
                var power = presentedPower.Power;

                var message = string.Empty;
                var state = toon?.PowerState(power.PowerIndex, ref message) ?? MidsItemState.Enabled;
                items.Add(new PowerListViewItem(
                    power.DisplayName,
                    state,
                    nidSet: sectionPowerset.nID,
                    idxPower: presentedPower.SourceIndex,
                    nidPower: power.PowerIndex,
                    tag: power,
                    style: MidsItemFontStyles.Bold)
                {
                    Bold = pairedBold,
                    Italic = state == MidsItemState.Invalid
                });
            }
        }

        private void RefreshItemStates(MidsListView list)
        {
            bool pairedBold = MidsContext.Config?.RtFont.PairedBold ?? false;
            string message = string.Empty;
            var toon = MainModule.MidsController.Toon;

            if (list.Items.Count is 0)
            {
                list.Items = [new PowerListViewItem("Nothing", MidsItemState.Disabled)];
            }

            foreach (var baseItem in list.Items)
            {
                if (baseItem is not PowerListViewItem item) continue;

                if (item.NIdSet <= -1 || item.NIdPower <= -1) continue;

                var state = toon?.PowerState(item.NIdPower, ref message) ?? MidsItemState.Enabled;
                item.State = state;
                item.Bold = pairedBold;
                item.Italic = state == MidsItemState.Invalid;
            }

            list.Invalidate();
        }

        private int AssignSetIndex(Enums.PowersetType setId, Enums.ePowerSetType setType)
        {
            var powersetIndexes = GetHeaderPowersets(setType);
            return DatabaseAPI.ToDisplayIndex(MidsContext.Character.Powersets[(int)setId], powersetIndexes);
        }

        private IPowerset?[] GetHeaderPowersets(Enums.ePowerSetType setType)
        {
            return GetHeaderPowersets(MidsContext.Character?.Archetype, setType);
        }

        private static IPowerset?[] GetHeaderPowersets(Archetype? archetype, Enums.ePowerSetType setType)
        {
            return archetype is null
                ? Array.Empty<IPowerset?>()
                : DatabaseAPI.GetPowersetIndexes(archetype, setType);
        }

        private static int ResolveArchetypeIconIndex(Archetype archetype)
        {
            if (archetype.Idx >= 0 && archetype.Idx < DatabaseAPI.Database.Classes.Length)
            {
                return archetype.Idx;
            }

            return Array.FindIndex(
                DatabaseAPI.Database.Classes,
                dbArchetype => dbArchetype != null &&
                               string.Equals(dbArchetype.ClassName, archetype.ClassName, StringComparison.OrdinalIgnoreCase));
        }

        private static int ResolvePowersetIconIndex(IPowerset powerset)
        {
            if (powerset.nID >= 0 && powerset.nID < DatabaseAPI.Database.Powersets.Length)
            {
                return powerset.nID;
            }

            return Array.FindIndex(
                DatabaseAPI.Database.Powersets,
                dbPowerset => dbPowerset != null &&
                              string.Equals(dbPowerset.FullName, powerset.FullName, StringComparison.OrdinalIgnoreCase));
        }

        private void Load_AtDropDown()
        {
            var ats = ArchetypeSelectionOrder.OrderForSelection(DatabaseAPI.Database.Classes).ToList();
            var archetypeIds = ats.Select(at => at.Idx).ToArray();

            if (atDropDown.DataSource != null && HasCachedIds(_cachedPlayableArchetypeIds, archetypeIds))
            {
                return;
            }

            atDropDown.DisplayMember = "DisplayName";
            atDropDown.IconProvider = item =>
            {
                if (item is not Archetype archetype)
                {
                    return null;
                }

                int index = ResolveArchetypeIconIndex(archetype);
                if (index < 0) return null;

                AssetManager.Archetypes.TryGetValue(index, out var icon);
                return icon?.Bitmap;
            };
            atDropDown.DataSource = ats;
            _cachedPlayableArchetypeIds = archetypeIds;
        }

        private void LoadOrigins(Archetype? selectedItem)
        {
            int archetypeId = selectedItem?.Idx ?? -1;
            if (originDropDown.DataSource != null && _cachedOriginArchetypeId == archetypeId)
            {
                return;
            }

            originDropDown.IconProvider = item =>
            {
                if (selectedItem == null)
                {
                    return null;
                }

                int index = Array.IndexOf(selectedItem.Origin, item);
                if (index < 0) return null;

                AssetManager.Origins.TryGetValue(index, out var icon);
                return icon?.Bitmap;
            };
            originDropDown.DataSource = selectedItem?.Origin ?? Array.Empty<string>();
            _cachedOriginArchetypeId = archetypeId;
        }

        private void LoadPrimary(Archetype? selectedItem)
        {
            int archetypeId = selectedItem?.Idx ?? -1;
            int secondaryId = MidsContext.Character?.Powersets[1]?.nID ?? -1;
            if (primaryDropDown.DataSource != null &&
                _cachedPrimaryArchetypeId == archetypeId &&
                _cachedPrimarySecondaryPowersetId == secondaryId)
            {
                return;
            }

            var powerSets = GetHeaderPowersets(selectedItem, Enums.ePowerSetType.Primary).ToList();

            primaryDropDown.DisplayMember = "DisplayName";
            primaryDropDown.IconProvider = item =>
            {
                if (item is not IPowerset powerset)
                {
                    return null;
                }

                int index = ResolvePowersetIconIndex(powerset);
                if (index < 0) return null;

                AssetManager.Powersets.TryGetValue(index, out var icon);
                return icon?.Bitmap;
            };
            primaryDropDown.DataSource = powerSets;
            _cachedPrimaryArchetypeId = archetypeId;
            _cachedPrimarySecondaryPowersetId = secondaryId;
            primaryDropDown.RefreshItemAvailability();
        }

        private void LoadSecondary(Archetype? selectedItem)
        {
            int archetypeId = selectedItem?.Idx ?? -1;
            var selectedPrimary = primaryDropDown.SelectedItem as IPowerset ?? MidsContext.Character?.Powersets[0];
            int primaryId = selectedPrimary?.nID ?? -1;
            if (secondaryDropDown.DataSource != null &&
                _cachedSecondaryArchetypeId == archetypeId &&
                _cachedSecondaryPrimaryPowersetId == primaryId)
            {
                return;
            }

            var powerSets = GetHeaderPowersets(selectedItem, Enums.ePowerSetType.Secondary).ToList();

            secondaryDropDown.DisplayMember = "DisplayName";
            secondaryDropDown.IconProvider = item =>
            {
                if (item is not IPowerset powerset)
                {
                    return null;
                }

                int index = ResolvePowersetIconIndex(powerset);
                if (index < 0) return null;

                AssetManager.Powersets.TryGetValue(index, out var icon);
                return icon?.Bitmap;
            };
            secondaryDropDown.DataSource = powerSets;
            _cachedSecondaryArchetypeId = archetypeId;
            _cachedSecondaryPrimaryPowersetId = primaryId;
            secondaryDropDown.RefreshItemAvailability();
        }

        private void SyncPrimarySecondaryDropDowns()
        {
            if (MidsContext.Character?.Archetype is null)
            {
                return;
            }

            using (_events.Suppress(true))
            {
                _cachedPrimaryArchetypeId = -1;
                _cachedPrimarySecondaryPowersetId = -1;
                _cachedSecondaryArchetypeId = -1;
                _cachedSecondaryPrimaryPowersetId = -1;

                LoadPrimary(atDropDown.SelectedItem);
                SelectPowersetDropDown(primaryDropDown, MidsContext.Character.Powersets[0]);

                LoadSecondary(atDropDown.SelectedItem);
                SelectPowersetDropDown(secondaryDropDown, MidsContext.Character.Powersets[1]);

                RefreshPowersetDropDownAvailability();
            }
        }

        private void ConfigurePowersetDropDownAvailability()
        {
            primaryDropDown.ItemDisabledReasonProvider = item =>
                GetPowersetDropDownDisabledReason(Enums.ePowerSetType.Primary, item as IPowerset);
            secondaryDropDown.ItemDisabledReasonProvider = item =>
                GetPowersetDropDownDisabledReason(Enums.ePowerSetType.Secondary, item as IPowerset);
        }

        private string? GetPowersetDropDownDisabledReason(Enums.ePowerSetType setType, IPowerset? powerset)
        {
            if (powerset is null || MidsContext.Character is null)
            {
                return null;
            }

            var counterpart = setType switch
            {
                Enums.ePowerSetType.Primary => secondaryDropDown.SelectedItem as IPowerset ?? MidsContext.Character.Powersets[1],
                Enums.ePowerSetType.Secondary => primaryDropDown.SelectedItem as IPowerset ?? MidsContext.Character.Powersets[0],
                _ => null
            };

            if (!MainUiLogic.PowersetsAreMutuallyExclusive(powerset, counterpart))
            {
                return null;
            }

            var counterpartName = !string.IsNullOrWhiteSpace(counterpart?.DisplayName)
                ? counterpart.DisplayName
                : "the selected powerset";
            var counterpartKind = setType == Enums.ePowerSetType.Primary ? "secondary" : "primary";
            return $"{powerset.DisplayName} cannot be paired with {counterpartName}. Choose a different {counterpartKind} powerset first.";
        }

        private void RefreshPowersetDropDownAvailability()
        {
            primaryDropDown.RefreshItemAvailability();
            secondaryDropDown.RefreshItemAvailability();
        }

        private void LoadPools()
        {
            var allPoolSets = DatabaseAPI
                .GetPowersetIndexes(MidsContext.Character.Archetype, Enums.ePowerSetType.Pool)
                .Where(powerset => powerset != null)
                .ToArray();
            foreach (var poolSection in StandardPoolSections())
            {
                var selectedId = MidsContext.Character.Powersets[poolSection.PowersetIndex]?.nID ?? -1;
                var availableIds = MidsContext.Character
                    .GetAvailablePools(poolSection.PowersetIndex)
                    .ToHashSet();
                var poolSets = allPoolSets
                    .Where(powerset => availableIds.Contains(powerset.nID) || powerset.nID == selectedId)
                    .ToList();

                poolSection.DropDown.DisplayMember = "DisplayName";
                poolSection.DropDown.IconProvider = item =>
                {
                    if (item is not IPowerset powerset)
                    {
                        return null;
                    }

                    int index = ResolvePowersetIconIndex(powerset);
                    if (index < 0) return null;
                    AssetManager.Powersets.TryGetValue(index, out var icon);
                    return icon?.Bitmap;
                };
                poolSection.DropDown.DataSource = poolSets;
            }
        }

        private void SyncPoolDropDowns()
        {
            if (MidsContext.Character?.Archetype is null)
            {
                return;
            }

            using (_events.Suppress(true))
            {
                LoadPools();
                foreach (var poolSection in StandardPoolSections())
                {
                    SelectPoolDropDown(
                        poolSection.DropDown,
                        MidsContext.Character.Powersets[poolSection.PowersetIndex]);
                }
            }
        }

        private void LoadAncillary()
        {
            int archetypeId = MidsContext.Character.Archetype.Idx;
            var ancillaryPool = AncillaryPoolSection().DropDown;

            var ancillarySets = DatabaseAPI.GetPowersetIndexes(MidsContext.Character.Archetype, Enums.ePowerSetType.Ancillary).ToList();
            ancillaryPool.DisplayMember = "DisplayName";
            ancillaryPool.IconProvider = item =>
            {
                if (item is not IPowerset powerset)
                {
                    return null;
                }

                int index = ResolvePowersetIconIndex(powerset);
                if (index < 0) return null;
                AssetManager.Powersets.TryGetValue(index, out var icon);
                return icon?.Bitmap;
            };
            ancillaryPool.DataSource = ancillarySets;
            _cachedAncillaryArchetypeId = archetypeId;
        }

        private string GetDatabaseIdentity()
        {
            return DatabaseGenerationIdentity.Current;
        }

        private void EnsureDropDownCacheIdentity()
        {
            var identity = GetDatabaseIdentity();
            if (string.Equals(_cachedDatabaseIdentity, identity, StringComparison.Ordinal))
            {
                return;
            }

            _cachedDatabaseIdentity = identity;
            _cachedPlayableArchetypeIds = null;
            _cachedOriginArchetypeId = -1;
            _cachedPrimaryArchetypeId = -1;
            _cachedPrimarySecondaryPowersetId = -1;
            _cachedSecondaryArchetypeId = -1;
            _cachedSecondaryPrimaryPowersetId = -1;
            _cachedAncillaryArchetypeId = -1;
            _powerListBindingSignatures.Clear();
            _preferredListHeightCache.Clear();
        }

        private void ChangeSets()
        {
            UpdateToon(
                MainModule.MidsController.Toon,
                MidsContext.Character,
                primaryDropDown.SelectedItem as IPowerset,
                secondaryDropDown.SelectedItem as IPowerset,
                pool0DropDown.SelectedItem as IPowerset,
                pool1DropDown.SelectedItem as IPowerset,
                pool2DropDown.SelectedItem as IPowerset,
                pool3DropDown.SelectedItem as IPowerset,
                ancillaryDropDown.SelectedItem as IPowerset,
                GetHeaderPowersets,
                () => secondaryDropDown.Unlock());
        }

        private void NewToon(bool reinit = true, bool skipDraw = false, Enums.Alignment? preservedAlignment = null)
        {
            ResetCharacterModel(reinit, preservedAlignment);
            ResetUiForCurrentCharacter(clearDataView: true, skipDraw: skipDraw);
        }

        private void ResetCharacterModel(bool reinit, Enums.Alignment? preservedAlignment = null,
            Archetype? preservedArchetype = null)
        {
            MainModule.MidsController.Toon ??= new Toon();

            if (reinit)
            {
                MidsContext.Character.Reset(preservedArchetype);
                // Supplying an archetype must not turn a fresh build into the partial reset below.
                MidsContext.Character.Alignment = Enums.Alignment.Hero;
            }
            else
            {
                string str;
                if (!MainModule.MidsController.Toon.Locked)
                    str = MidsContext.Character.Name;
                else
                    str = string.Empty;
                MidsContext.Character.Reset(atDropDown.SelectedItem, originDropDown.SelectedIndex);
                if (MidsContext.Character.Powersets[0].nIDLinkSecondary > -1)
                {
                    MidsContext.Character.Powersets[1] =
                        DatabaseAPI.Database.Powersets[MidsContext.Character.Powersets[0].nIDLinkSecondary];
                }

                MidsContext.Character.Name = str;
            }

            if (preservedAlignment.HasValue && MidsContext.Character is not null)
            {
                MidsContext.Character.Alignment = preservedAlignment.Value;
            }

            if (fAccolade is { IsDisposed: false })
            {
                fAccolade.Dispose();
            }

            if (fTemp is { IsDisposed: false })
            {
                fTemp.Dispose();
            }

            if (fIncarnate is { IsDisposed: false })
            {
                fIncarnate.Dispose();
            }

            if (fPrestige is { IsDisposed: false })
            {
                fPrestige.Dispose();
            }

            if (FrmPetActorDetailsWindow is { IsDisposed: false })
            {
                FrmPetActorDetailsWindow.Dispose();
            }
        }

        private void ResetUiForCurrentCharacter(bool clearDataView, bool skipDraw = false)
        {
            NewDraw(skipDraw);
            UpdateUiControls(true);

            MidsContext.EnhCheckMode = false;
            Info_Totals();
            UpdatePetActorMenuState();
            FileModified = false;
            if (clearDataView)
            {
                dataView?.SetData(null, null, true);
            }
        }

        private void NewDraw(bool skipDraw = false)
        {
            if (drawing == null)
            {
                drawing = new BuildRenderer(canvas);
                canvas.Renderer = drawing;           // <-- make the panel own the renderer immediately
                canvas.ManageRendererOnSize = false;
            }

            drawing.Highlight = -1;
            if (IsHandleCreated)
            {
                ProcessResizeFrame(forceExact: true);
            }

            if (skipDraw) return;

            if (!IsHandleCreated)
            {
                canvas.RequestFullRedraw();
                canvas.ResizeToContent();
            }
        }

        private static bool RendererLayoutMatches(RendererDisplayLayoutState left, RendererDisplayLayoutState right)
            => left.RequestedColumns == right.RequestedColumns
               && left.RequestedStackingMode == right.RequestedStackingMode
               && left.Columns == right.Columns
               && left.StackingMode == right.StackingMode
               && left.FallbackReason == right.FallbackReason
               && Math.Abs(left.MasterScale - right.MasterScale) < 0.01f;

        private bool UpdateLayoutFallbackNotice(RendererDisplayLayoutState layoutState)
        {
            if (_layoutFallbackNoticeLabel is null ||
                _rightBuildShellLayout is null ||
                _rightBuildShellLayout.RowStyles.Count < 3)
            {
                return false;
            }

            bool shouldShow = layoutState.IsFallback &&
                              layoutState.Columns < layoutState.RequestedColumns;
            string text = shouldShow
                ? RendererLayoutNotice.CreateText(
                    layoutState.RequestedColumns,
                    layoutState.Columns)
                : string.Empty;
            float uiScale = Math.Max(0.1f, ComputeLeftUiScale());
            ApplyScaledFont(_layoutFallbackNoticeLabel, uiScale);
            float dpiScale = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
            float targetHeight = shouldShow
                ? ScaleLayoutValue(
                    BaselineLayoutNoticeRowHeight,
                    dpiScale * uiScale)
                : 0f;
            bool changed = _layoutFallbackNoticeLabel.Visible != shouldShow ||
                           _layoutFallbackNoticeLabel.Text != text ||
                           Math.Abs(_rightBuildShellLayout.RowStyles[1].Height - targetHeight) > 0.1f;

            _layoutFallbackNoticeLabel.Text = text;
            _layoutFallbackNoticeLabel.Visible = shouldShow;
            _rightBuildShellLayout.RowStyles[1].SizeType = SizeType.Absolute;
            _rightBuildShellLayout.RowStyles[1].Height = targetHeight;
            if (changed)
            {
                _rightBuildShellLayout.PerformLayout();
                canvasScrollPanel.PerformLayout();
            }

            return changed;
        }

        private void ApplyRendererDisplayLayout(RendererDisplayLayoutState layoutState, bool trackState)
        {
            if (drawing is null)
            {
                return;
            }

            drawing.Columns = layoutState.Columns;
            drawing.ColumnStackingMode = layoutState.StackingMode;
            if (layoutState.StackingMode != Enums.eColumnStacking.None)
            {
                drawing.GetPowersLayout();
            }

            if (trackState)
            {
                _lastRendererDisplayLayout = layoutState;
            }
        }

        private void UpdateUiLayout(bool force = false)
        {
            if (IsDisposed || drawing is null)
            {
                return;
            }

            var responsiveProfile = _lastResponsiveProfile ?? GetResponsiveProfile();
            const bool allowFallback = true;
            int rawWidth = Math.Max(1, canvasScrollPanel.ClientSize.Width);
            int layoutBudgetWidth = UsesPortraitMainLayout(responsiveProfile)
                ? Math.Min(rawWidth, PortraitSupportedMaxWidth)
                : rawWidth;
            int resolvedWidth = rawWidth;
            RendererDisplayLayoutState resolvedLayout = ResolveRendererDisplayLayout(layoutBudgetWidth, allowFallback);

            for (var pass = 0; pass < 4; pass++)
            {
                if (resolvedWidth < resolvedLayout.Metrics.MinimumWidth)
                {
                    _rendererViewportDeferred = true;
#if DEBUG
                    Debug.WriteLine(
                        $"[BuildRenderer] deferred narrow viewport width={resolvedWidth} " +
                        $"minimum={resolvedLayout.Metrics.MinimumWidth} " +
                        $"window={ClientSize.Width} canvasScroll={canvasScrollPanel.ClientSize.Width}");
#endif
                    return;
                }

                UpdateLayoutFallbackNotice(resolvedLayout);
                ApplyRendererDisplayLayout(resolvedLayout, trackState: false);
                drawing.MasterScale = resolvedLayout.MasterScale;
                drawing.UpdateFontScale(resolvedLayout.MasterScale);
                drawing.UpdateLayout(resolvedWidth);

                int measuredHeight = drawing.GetRequiredDrawingArea().Height;
                int nextWidth = Math.Max(1, canvasScrollPanel.GetAvailableWidthForChildHeight(measuredHeight));
                int nextLayoutBudgetWidth = UsesPortraitMainLayout(responsiveProfile)
                    ? Math.Min(nextWidth, PortraitSupportedMaxWidth)
                    : nextWidth;
                var nextLayout = ResolveRendererDisplayLayout(nextLayoutBudgetWidth, allowFallback);

                if (nextWidth == resolvedWidth && RendererLayoutMatches(nextLayout, resolvedLayout))
                {
                    break;
                }

                resolvedWidth = nextWidth;
                resolvedLayout = nextLayout;
            }

            if (resolvedWidth < resolvedLayout.Metrics.MinimumWidth)
            {
                _rendererViewportDeferred = true;
                return;
            }

            UpdateLayoutFallbackNotice(resolvedLayout);

            bool rendererLayoutChanged = _lastRendererDisplayLayout is not { } previousLayout
                || !RendererLayoutMatches(previousLayout, resolvedLayout);

            if (!force &&
                Math.Abs(resolvedLayout.MasterScale - _lastMasterScale) < 0.01f &&
                resolvedWidth == _lastCanvasWidth &&
                !rendererLayoutChanged)
            {
                return;
            }

            ApplyRendererDisplayLayout(resolvedLayout, trackState: true);
            _lastMasterScale = resolvedLayout.MasterScale;
            _lastCanvasWidth = resolvedWidth;
            ApplyPopupScale(resolvedLayout.MasterScale);

            if (canvasScrollPanel.ContentPanel.Width != resolvedWidth)
            {
                canvasScrollPanel.ContentPanel.Width = resolvedWidth;
            }
            if (canvas.Width != resolvedWidth)
            {
                canvas.Width = resolvedWidth;
            }

            drawing.ApplyLiveResize(canvas, resolvedWidth, resolvedLayout.MasterScale);
            _rendererViewportDeferred = false;
            canvas.ResizeToContent();
        }

        private void ApplyPopupScale(float masterScale)
        {
            if (_popupHost is null)
            {
                ApplyPickerScale();
                return;
            }

            var popupScale = 1f + (masterScale - 1f) * 0.55f;
            _popupHost.ContentScale = Math.Clamp(popupScale, 0.95f, 1.18f);
            ApplyPickerScale();
        }

        private void ApplyPickerScale()
        {
            if (_i9Picker is null)
            {
                return;
            }

            var baseSize = _i9Picker.BasePreferredSize;
            if (baseSize.Width <= 0 || baseSize.Height <= 0)
            {
                _i9Picker.UiScale = 1f;
                return;
            }

            if (PickerUsesPersistentOverlay)
            {
                var budget = GetPersistentPickerBudget(ClientSize, MenuBar.Height);
                float overlayWidthBudget = budget.Width;
                float overlayHeightBudget = budget.Height;
                float targetScale = ResolvePersistentPickerTargetScale(overlayWidthBudget, overlayHeightBudget, true);
                var candidates = targetScale >= 1f
                    ? new[] { 1f, 0.75f, 0.5f }
                    : targetScale >= 0.75f
                        ? new[] { 0.75f, 0.5f }
                        : new[] { 0.5f };

                foreach (var candidate in candidates)
                {
                    if (TryApplyPersistentPickerScale(candidate, overlayWidthBudget, overlayHeightBudget))
                    {
                        RepositionVisiblePicker();
                        return;
                    }
                }

                _i9Picker.UiScale = 0.5f;
                RepositionVisiblePicker();
                return;
            }

            float legacyWidthRatio = Math.Max(0.1f, (float)ClientSize.Width / BaselineFormWidth);
            float legacyHeightRatio = Math.Max(0.1f, (float)ClientSize.Height / BaselineFormHeight);
            float legacyScale = Math.Clamp(Math.Min(legacyWidthRatio, legacyHeightRatio), 0.5f, 1f);

            float widthBudget = Math.Min(PickerMaxVisualWidth, Math.Max(160f, ClientSize.Width * PickerClientWidthRatio));
            float heightBudget = Math.Min(PickerMaxVisualHeight, Math.Max(220f, (ClientSize.Height - MenuBar.Height) * PickerClientHeightRatio));

            if (leftLayoutPanel?.ClientSize.Width > 0)
            {
                widthBudget = Math.Min(widthBudget, Math.Max(160f, leftLayoutPanel.ClientSize.Width - 12f));
            }

            float budgetScale = Math.Min(widthBudget / baseSize.Width, heightBudget / baseSize.Height);
            _i9Picker.UiScale = Math.Clamp(Math.Min(legacyScale, budgetScale), 0.5f, 1f);
        }

        private bool TryApplyPersistentPickerScale(float scale, float widthBudget, float heightBudget)
        {
            if (_i9Picker is null)
            {
                return false;
            }

            _i9Picker.UiScale = scale;
            return _i9Picker.Width <= widthBudget && _i9Picker.Height <= heightBudget;
        }

        private void RepositionVisiblePicker()
        {
            if (_i9Picker is not { Visible: true } || !PickerUsesPersistentOverlay ||
                EnhancingPower < 0 || EnhancingSlot < 0)
                return;

            var anchorRect = canvas.GetEnhancementSlotRect(EnhancingPower, EnhancingSlot);
            var oldBounds = _i9Picker.Bounds;
            _i9Picker.Location = GetPickerLocationWithPopupSpace(canvas, anchorRect);
            if (_popupHost is { IsOpen: true } && _i9Picker.Bounds != oldBounds)
                _popupHost.TryShowAt(_i9Picker.Bounds, MidsPopupDisplay.PlacementBias.PreferRight, margin: 8);
        }

        private static Size GetPersistentPickerBudget(Size clientSize, int menuHeight)
        {
            // Pick the largest approved layout that fits the actual host. A normal
            // (non-maximized) window must not force the old compact picker budget.
            return new Size(
                (int)Math.Min(1180f, Math.Max(640f, clientSize.Width - 32f)),
                (int)Math.Min(900f, Math.Max(460f, clientSize.Height - menuHeight - 28f)));
        }

        private static float ResolvePersistentPickerTargetScale(float widthBudget, float heightBudget, bool allowLargeBand)
        {
            if (allowLargeBand && widthBudget >= 1000f && heightBudget >= 700f)
                return 1f;

            if (widthBudget >= 820f && heightBudget >= 560f)
                return 0.75f;

            return 0.5f;
        }

        private Point ClampPickerLocation(Point point)
        {
            point.Y = Math.Max(MenuBar.Height, Math.Min(point.Y, ClientSize.Height - I9Picker.Height));
            point.X = Math.Max(0, Math.Min(point.X, ClientSize.Width - I9Picker.Width));
            return point;
        }

        private Point GetPickerLocationWithPopupSpace(Control anchorHost, Rectangle anchorRect)
        {
            var availableTop = MenuBar.Height;
            var availableHeight = Math.Max(0, ClientSize.Height - availableTop);
            var point = new Point(
                Math.Max(0, (ClientSize.Width - I9Picker.Width) / 2),
                availableTop + Math.Max(0, (availableHeight - I9Picker.Height) / 2));

            if (_popupHost is not null && !MidsContext.Config.DisableShowPopup)
            {
                var popupSideWidth = (int)Math.Ceiling(520f * _popupHost.ContentScale * _popupHost.DeviceDpi / 96f) + 20;
                var sideMargin = 16;
                var leftSpace = point.X - sideMargin;
                var rightSpace = ClientSize.Width - point.X - I9Picker.Width - sideMargin;
                if (Math.Max(leftSpace, rightSpace) < popupSideWidth &&
                    I9Picker.Width + popupSideWidth + sideMargin <= ClientSize.Width)
                {
                    var anchorCenter = new Point(anchorRect.Left + anchorRect.Width / 2, anchorRect.Top + anchorRect.Height / 2);
                    var anchorX = PointToClient(anchorHost.PointToScreen(anchorCenter)).X;
                    point.X = anchorX <= ClientSize.Width / 2
                        ? ClientSize.Width - I9Picker.Width - popupSideWidth - sideMargin
                        : popupSideWidth + sideMargin;
                }
            }

            return ClampPickerLocation(point);
        }

        private Point GetAnchoredPickerLocation(Control anchorHost, Rectangle anchorRect, Point fallbackAnchor)
        {
            var anchorCenter = anchorRect.IsEmpty
                ? fallbackAnchor
                : new Point(anchorRect.Left + anchorRect.Width / 2, anchorRect.Top + anchorRect.Height / 2);
            var anchorOnForm = PointToClient(anchorHost.PointToScreen(anchorCenter));
            var point = new Point(
                (int)Math.Round(anchorOnForm.X - I9Picker.Width / 2f),
                (int)Math.Round(anchorOnForm.Y - I9Picker.Height / 2f));
            return ClampPickerLocation(point);
        }

        private void GetBestDamageValues()
        {
            // Neo now uses a composition bar for the selected power rather than
            // build-relative "highest damage" scaling, so there is nothing to update here.
        }

        private void PowerPicked(Enums.PowersetType setId, int nIdPower)
        {
            MainModule.MidsController.Toon.BuildPower(
                MidsContext.Character.Powersets[(int)setId].nID,
                nIdPower,
                GetSelectedBuildTargetIndex(),
                noPoolShuffle: false,
                deferValidation: true);
            RefreshBuildSurfaceAfterMutation(
                markModified: true,
                mutationKind: BuildMutationKind.Power,
                refreshPowerLists: true);
        }

        private void PowerPicked(int nIdPowerset, int nIdPower)
        {
            MainModule.MidsController.Toon.BuildPower(
                nIdPowerset,
                nIdPower,
                GetSelectedBuildTargetIndex(),
                noPoolShuffle: false,
                deferValidation: true);
            RefreshBuildSurfaceAfterMutation(
                markModified: true,
                mutationKind: BuildMutationKind.Power,
                refreshPowerLists: true);
        }

        private void Info_Enhancement(I9Slot? iEnh, int iLevel = -1)
        {
            dataView.SetEnhancement(iEnh, iLevel);
        }

        private void TogglePowerInfoLock(int powerIdx, bool noLevel = false, int buildHistoryIdx = -1)
        {
            if (dataView is null) return;

            if (dataView.IsLocked && dvLastPower == powerIdx &&
                (buildHistoryIdx < 0 || dvLastHistoryIdx == buildHistoryIdx))
            {
                // Info_Power deliberately preserves the lock during hover/refresh updates.
                // Only an explicit repeat click should release it.
                dataView.IsLocked = false;
                return;
            }

            Info_Power(powerIdx, -1, noLevel, true, buildHistoryIdx);
        }

        private void Info_Power(int powerIdx, int iEnhLvl = -1, bool noLevel = false, bool @lock = false,
            int buildHistoryIdx = -1)
        {
            if (dataView is null) return;

            if (!@lock & dataView.IsLocked)
            {
                if (dvLastPower != powerIdx)
                {
                    return;
                }

                @lock = true;
            }

            dvLastEnh = iEnhLvl;
            dvLastPower = powerIdx;
            dvLastNoLev = noLevel;
            //fData?.UpdateData(dvLastPower);
            var build = MidsContext.Character?.CurrentBuild;
            var powIndex = build != null &&
                           buildHistoryIdx >= 0 &&
                           buildHistoryIdx < build.Powers.Count &&
                           build.Powers[buildHistoryIdx]?.NIDPower == powerIdx
                ? buildHistoryIdx
                : -1;

            if (powIndex < 0 && build != null && MainModule.MidsController.Toon.Locked)
            {
                for (var index = 0; index < build.Powers.Count; index++)
                {
                    if (build.Powers[index] == null)
                    {
                        continue;
                    }

                    if (build.Powers[index].NIDPower != powerIdx)
                    {
                        continue;
                    }

                    powIndex = index;
                    break;
                }
            }

            dvLastHistoryIdx = powIndex;
            dataView.IsLocked = @lock;
            if (powIndex > -1)
            {
                var displaySnapshot = MainModule.MidsController.Toon.GetDisplayPowerSnapshot(powIndex, powerIdx);
                dataView.SetData(displaySnapshot, noLevel, dataView.IsLocked);
            }
            else
            {
                var displaySnapshot = MainModule.MidsController.Toon.GetDisplayPowerSnapshot(powIndex, powerIdx);
                dataView.SetData(displaySnapshot, noLevel, dataView.IsLocked);
            }

        }

        private void Info_Totals(
            bool recalculate = true,
            bool newData = false,
            bool refreshFloatingWindows = true)
        {
            if ((MainModule.MidsController.Toon == null) | !MainModule.MidsController.IsAppInitialized)
            {
                return;
            }

            if (recalculate)
            {
                MainModule.MidsController.Toon?.GenerateBuffedPowerArray();
            }

            dataView.DisplayTotals();
            if (refreshFloatingWindows)
            {
                FloatUpdate(newData);
            }
        }

        public DamageDisplayDebugSnapshot? CaptureUiDamageSnapshotForPower(int powerIdx, int buildHistoryIdx = -1)
        {
            if (dataView == null || IsDisposed)
            {
                return null;
            }

            var previousPower = dvLastPower;
            var previousEnh = dvLastEnh;
            var previousNoLev = dvLastNoLev;
            var previousHistoryIdx = dvLastHistoryIdx;
            var previousLock = dataView.IsLocked;

            try
            {
                Info_Power(powerIdx, -1, false, previousLock, buildHistoryIdx);
                return dataView.CreateDebugSnapshot();
            }
            finally
            {
                if (previousPower > -1)
                {
                    Info_Power(previousPower, previousEnh, previousNoLev, previousLock, previousHistoryIdx);
                }
            }
        }

        private void RefreshTabs(int iPower, I9Slot? iEnh, int iLevel = -1, int buildHistoryIdx = -1)
        {
            if (iEnh?.Enh > -1)
            {
                Info_Power(iPower, iLevel, buildHistoryIdx: buildHistoryIdx);
                Info_Enhancement(iEnh, iLevel);
            }
            else
            {
                Info_Power(iPower, iLevel, true, buildHistoryIdx: buildHistoryIdx);
            }
        }

        private void ShowPopupForHover(ListHoverState hoverState)
        {
            if (hoverState.Item == null)
            {
                HidePopup();
                return;
            }

            if (hoverState.Item.State == MidsItemState.Heading)
            {
                ShowPopupForHover(
                    new PopupRequestKey(PopupRequestKind.PowersetInfo, PowersetIndex: hoverState.Item.NIdSet),
                    () => ShowPopup(hoverState.Item.NIdSet, -1, hoverState.Bounds, string.Empty));
                return;
            }

            ShowPopupForHover(
                new PopupRequestKey(
                    PopupRequestKind.ListPowerInfo,
                    HistoryIndex: MidsContext.Character.CurrentBuild.FindInToonHistory(hoverState.Item.NIdPower),
                    PowerIndex: hoverState.Item.NIdPower),
                () => ShowPopup(-1, hoverState.Item.NIdPower, -1, hoverState.Bounds));
        }

        private void ShowPopupForHover(BuildRenderer.BuildHitTestResult hit)
        {
            if (!hit.HasPower || MidsContext.Character?.CurrentBuild == null ||
                hit.PowerIndex < 0 || hit.PowerIndex >= MidsContext.Character.CurrentBuild.Powers.Count)
            {
                HidePopup();
                return;
            }

            var powerEntry = MidsContext.Character.CurrentBuild.Powers[hit.PowerIndex];
            switch (hit.Area)
            {
                case BuildRenderer.BuildHitArea.EnhancementSlot when hit.EnhancementIndex > -1 &&
                                                                    hit.EnhancementIndex < powerEntry.Slots.Length:
                    ShowPopupForHover(
                        new PopupRequestKey(
                            PopupRequestKind.SlotInfo,
                            HistoryIndex: hit.PowerIndex,
                            PowerIndex: powerEntry.NIDPower,
                            SlotIndex: hit.EnhancementIndex),
                        () => ShowPopup(hit.PowerIndex, -1, hit.EnhancementIndex, hit.AnchorRect));
                    break;

                case BuildRenderer.BuildHitArea.PowerBody:
                case BuildRenderer.BuildHitArea.NewSlot:
                case BuildRenderer.BuildHitArea.StatToggle:
                case BuildRenderer.BuildHitArea.ProcToggle:
                    if (powerEntry.NIDPower < 0)
                    {
                        HidePopup();
                        return;
                    }

                    ShowPopupForHover(
                        new PopupRequestKey(
                            PopupRequestKind.PowerInfo,
                            HistoryIndex: hit.PowerIndex,
                            PowerIndex: powerEntry.NIDPower),
                        // Keep the popup outside the whole hoverable row, including
                        // the icon and slot band, so it cannot steal that hover.
                        () => ShowPopup(hit.PowerIndex, -1, -1, canvas.GetPowerAreaRect(hit.PowerIndex)));
                    break;

                default:
                    HidePopup();
                    break;
            }
        }

        private void ShowPopupForHover(PopupRequestKey requestKey, Action showPopup)
        {
            if (MidsContext.Config.DisableShowPopup)
            {
                HidePopup();
                return;
            }

            if (_interaction.ActivePopup == requestKey && _popupHost is { IsOpen: true })
            {
                return;
            }

            showPopup();
            if (_popupHost is { IsOpen: true })
            {
                _interaction.ActivePopup = requestKey;
            }
        }

        private void ShowPopup(int nIdPowerset, int nIdClass, Rectangle rBounds, string extraString = "", VerticalAlignment vAlign = VerticalAlignment.Top)
        {
            if (MidsContext.Config.DisableShowPopup) { HidePopup(); return; }

            if (vAlign == VerticalAlignment.Center) vAlign = VerticalAlignment.Bottom;
            if (nIdPowerset < 0 && nIdClass < 0) return;

            // Prepare content
            PopUp.PopupData data =
                nIdPowerset < 0
                    ? MidsContext.Character.Archetype.PopInfo()
                    : MainModule.MidsController.Toon.PopPowersetInfo(nIdPowerset, extraString);

            if (data.Sections == null) { HidePopup(); return; }

            // Update popup content
            _popupHost.SetPopup(data);

            // Bias: if caller asked "Bottom", we prefer below; otherwise prefer above (legacy parity).
            var bias = vAlign == VerticalAlignment.Bottom
                ? MidsPopupDisplay.PlacementBias.PreferBelow
                : MidsPopupDisplay.PlacementBias.PreferAbove;

            // Show: rBounds is in CANVAS client coords – constrain to the FORM (or change to 'canvas' to constrain inside canvas)
            _popupHost?.TryShowAt(rBounds, bias, margin: 8);

            // Legacy indices
            _popupHost.HIdx = -1;
            _popupHost.EIdx = -1;
            _popupHost.PIdx = -1;
            _popupHost.PsIdx = (nIdPowerset < 0 ? nIdClass : nIdPowerset);
        }

        private void ShowPopup(int hIdx, int pIdx, int sIdx, Rectangle rBounds, I9Slot? eSlot = null, int setIdx = -1, VerticalAlignment vAlign = VerticalAlignment.Bottom, PickerControl.EnhUniqueStatus? enhUniqueStatus = null, bool includePowerKindLabel = false)
        {
            if (MidsContext.Config.DisableShowPopup) { HidePopup(); return; }

            bool flag = false;
            bool picker = false;
            bool powerListing = false;

            // Normalize indices (legacy)
            if (hIdx < 0 && pIdx > -1)
                hIdx = MidsContext.Character.CurrentBuild.FindInToonHistory(pIdx);

            PowerEntry? powerEntry = (hIdx > -1) ? MidsContext.Character.CurrentBuild.Powers[hIdx] : null;

            // Choose data + anchor rectangle (in CANVAS client coords)
            Rectangle anchorRect = rBounds;
            PopUp.PopupData data = default;

            if (hIdx > -1 && sIdx < 0 && pIdx < 0 && eSlot == null && setIdx < 0)
            {
                // The grid already resolved the hovered power, including its icon.
                // rBounds is a placement anchor, not a second hit-test region.
                if (powerEntry?.NIDPower > -1)
                {
                    data = MainModule.MidsController.Toon.PopPowerInfo(hIdx, powerEntry.NIDPower, includePowerKindLabel);
                    flag = true;
                }
            }
            else if (sIdx > -1)
            {
                // enhancement slot inside a power – you may have your own method for this rect
                anchorRect = rBounds;

                if (powerEntry != null)
                    data = Character.PopEnhInfo(powerEntry.Slots[sIdx].Enhancement, powerEntry.Slots[sIdx].Level, powerEntry);
                flag = true;
            }
            else if (pIdx > -1)
            {
                // power listing item
                data = MainModule.MidsController.Toon.PopPowerInfo(hIdx, pIdx, includePowerKindLabel);
                flag = true; powerListing = true;
            }
            else if (eSlot != null && setIdx < 0)
            {
                // picker: enhancement slot from picker UI
                data = Character.PopEnhInfo(eSlot, -1, powerEntry);
                flag = true; picker = true;
            }
            else if (setIdx > -1)
            {
                // picker: set info
                data = Character.PopSetInfo(setIdx, powerEntry);
                flag = true; picker = true;
            }

            if (!(flag && data.Sections != null)) { HidePopup(); return; }

            
            // Update content + unique status
            _popupHost.SetPopup(data, enhUniqueStatus);

            // Bias: Bottom → prefer below; otherwise prefer above (legacy feel).
            var bias = vAlign == VerticalAlignment.Bottom
                ? MidsPopupDisplay.PlacementBias.PreferBelow
                : MidsPopupDisplay.PlacementBias.PreferAbove;

            if (sIdx > -1 || picker || powerListing) bias = MidsPopupDisplay.PlacementBias.PreferRight;

            // Show at anchor (client coords). Constrain to FORM so it auto-flips above when near bottom.
            Rectangle anchorFormRect =
                (!picker && !powerListing)
                    ? ToFormClientRect(canvas, anchorRect) // from control → form
                    : anchorRect;                           // already in form coords

            _popupHost.TryShowAt(anchorFormRect, bias, margin: 8);

            // Legacy indices
            _popupHost.HIdx = hIdx;
            _popupHost.EIdx = sIdx;
            _popupHost.PIdx = pIdx;
            _popupHost.PsIdx = -1;
        }

        private void HidePopup()
        {
            if (_popupHost is { IsOpen: false }) return;
            _popupHost?.HidePopup();  // hides + resets HIdx/EIdx/PIdx/PsIdx
            _interaction.ActivePopup = PopupRequestKey.None;
        }

        private Rectangle ToFormClientRect(Control from, Rectangle rectInFrom)
        {
            var screenPt = from.PointToScreen(rectInFrom.Location);
            var formPt = PointToClient(screenPt);
            return new Rectangle(formPt, rectInFrom.Size);
        }

        private void FloatUpdate(bool newData = false)
        {
            fSets?.UpdateData();
            fGraphStats?.UpdateData(newData);
            fTotals2?.UpdateData();
            fGraphCompare?.UpdateData();
            fRecipe?.UpdateData();
            fSalvageHud?.UpdateEnhObtained();
            fRotationHelper?.UpdateData();
            fData?.UpdateData(dvLastPower);
            fMini?.UpdateData();
            if (FrmPetActorDetailsWindow is { Visible: true, IsDisposed: false })
            {
                FrmPetActorDetailsWindow.QueueUpdateData();
            }
        }

        private void SlotLevelSwap(int sourcePower, int sourceSlot, int destPower, int destSlot)
        {
            if (MidsContext.Character.CurrentBuild.Powers[sourcePower].Slots[sourceSlot].Source == SlotSourceKind.Granted ||
                MidsContext.Character.CurrentBuild.Powers[destPower].Slots[destSlot].Source == SlotSourceKind.Granted)
            {
                ShowThemedMessage(
                    "Provider-granted fixed slots keep their assigned power and grant level, so their slot levels cannot be swapped.",
                    "Fixed Slot",
                    icon: MessageBoxEx.MessageBoxExIcon.Information);
                return;
            }

            var index = 0;
            do
            {
                dragdropScenarioAction[index] = MidsContext.Config.DragDropScenarioAction[index];
                ++index;
            } while (index <= 19);

            var enforceChronology = MidsContext.Config.BuildMode == Enums.dmModes.LevelUp;
            if (enforceChronology &&
                (MidsContext.Character.CurrentBuild.Powers[sourcePower].Slots[sourceSlot].Level <
                 MidsContext.Character.CurrentBuild.Powers[destPower].Level) & !DatabaseAPI.Database
                .Power[MidsContext.Character.CurrentBuild.Powers[destPower].NIDPower].AllowFrontLoading)
            {
                CheckInitDdsaValue(13, 0, "Slot being level-swapped is too low for the destination power",
                    "Allow swap anyway (mark as invalid)");
                if (dragdropScenarioAction[13] == 1)
                {
                    return;
                }
            }

            if (enforceChronology &&
                (MidsContext.Character.CurrentBuild.Powers[destPower].Slots[destSlot].Level <
                 MidsContext.Character.CurrentBuild.Powers[sourcePower].Level) & !DatabaseAPI.Database
                .Power[MidsContext.Character.CurrentBuild.Powers[sourcePower].NIDPower].AllowFrontLoading)
            {
                CheckInitDdsaValue(14, 0, "Slot being level-swapped is too low for the source power",
                    "Allow swap anyway (mark as invalid)");
                if (dragdropScenarioAction[14] == 1)
                {
                    return;
                }
            }

            var level = MidsContext.Character.CurrentBuild.Powers[sourcePower].Slots[sourceSlot].Level;
            MidsContext.Character.CurrentBuild.Powers[sourcePower].Slots[sourceSlot].Level =
                MidsContext.Character.CurrentBuild.Powers[destPower].Slots[destSlot].Level;
            MidsContext.Character.CurrentBuild.Powers[destPower].Slots[destSlot].Level = level;
            PowerModified(true);
            DoRedraw();
        }

        private bool? CheckInitDdsaValue(int index, int? defaultOpt, string description, params string[] options)
        {
            if (dragdropScenarioAction[index] != 0)
            {
                return null;
            }

            var (result, remember) = frmOptionListDlg.ShowWithOptions(true, defaultOpt ?? 1, description, options);
            dragdropScenarioAction[index] = (short)result;
            if (remember != true)
            {
                return remember;
            }

            MidsContext.Config.DragDropScenarioAction[index] = dragdropScenarioAction[index];

            return remember;
        }

        private int PowerMove(PowerEntry?[] tp, int start, int finish)
        {
            if (tp[start].NIDPower != -1 && DatabaseAPI.Database.Power[tp[start].NIDPower].Level - 1 > tp[finish].Level)
            {
                if (dragdropScenarioAction[0] == 0)
                {
                    var canOverride = DatabaseAPI.Database.Power[tp[start].NIDPower].Level - 1 == tp[start].Level;
                    var (result, remember) = canOverride
                        ? frmOptionListDlg.ShowWithOptions(true, 0, "Power is moved or swapped too low",
                            "Allow power to be moved anyway (mark as invalid)")
                        : frmOptionListDlg.ShowWithOptions(true, 1, "Power is moved or swapped too low",
                            "Move/swap power to its lowest possible level",
                            "Allow power to be moved anyway (mark as invalid)");
                    dragdropScenarioAction[0] = (short)result;
                    if (canOverride)
                    {
                        if (dragdropScenarioAction[0] == 2)
                        {
                            dragdropScenarioAction[0] = 3;
                        }
                    }

                    if (remember == true)
                    {
                        MidsContext.Config.DragDropScenarioAction[0] = dragdropScenarioAction[0];
                    }
                }

                if (dragdropScenarioAction[0] == 1)
                {
                    return 0;
                }

                if (dragdropScenarioAction[0] == 2)
                {
                    if (DatabaseAPI.Database.Power[tp[start].NIDPower].Level - 1 == tp[start].Level)
                    {
                        ShowThemedMessage(
                            @"You have chosen to always swap a power with its minimum level when attempting to move it too low, but the power you are trying to swap is already at its minimum level. Visit the Drag & Drop tab of the configuration window to change this setting.",
                            "Power Move",
                            icon: MessageBoxEx.MessageBoxExIcon.Warning);
                        return 0;
                    }

                    var lvl = DatabaseAPI.Database.Power[tp[start].NIDPower].Level - 1;
                    var index = 0;
                    while (tp[index].Level != lvl)
                    {
                        ++index;
                        if (index > 23)
                        {
                            return PowerMove(tp, start, lvl);
                        }
                    }
                }
            }

            var flag1 = start < finish;
            var flagArray = new bool[tp.Length - 1 + 1];
            if (flag1)
            {
                flagArray[start] = true;
                var level = tp[start].Level;
                var num = finish;
                for (var index = start + 1; index <= num; ++index)
                    if (tp[index].NIDPower < 0)
                    {
                        flagArray[index] = true;
                        level = tp[index].Level;
                    }
                    else if (DatabaseAPI.Database.Power[tp[index].NIDPower].Level - 1 == tp[index].Level)
                    {
                        flagArray[index] = false;
                    }
                    else if (level >= DatabaseAPI.Database.Power[tp[index].NIDPower].Level - 1)
                    {
                        flagArray[index] = true;
                        level = tp[index].Level;
                    }
                    else
                    {
                        flagArray[index] = false;
                    }
            }

            if (flag1 & !flagArray[finish])
            {
                CheckInitDdsaValue(1, null, "Power is moved too high (some powers will no longer fit)",
                    "Move to the last power slot that can be shifted");
                if (dragdropScenarioAction[1] == 1)
                {
                    return 0;
                }

                if (dragdropScenarioAction[1] == 2)
                {
                    var num1 = start + 1;
                    int index;
                    for (index = finish; index >= num1; index += -1)
                    {
                        if (!flagArray[index])
                        {
                            continue;
                        }

                        finish = index;
                        break;
                    }

                    if (finish != index)
                    {
                        ShowThemedMessage(
                            "None of the powers can be shifted, so the power was not moved.",
                            "Power Move",
                            icon: MessageBoxEx.MessageBoxExIcon.Information);
                        return 0;
                    }
                }
            }

            var powerEntry =
                tp[start].NIDPower != -1
                    ? new PowerEntry(DatabaseAPI.Database.Power[tp[start].NIDPower])
                    : new PowerEntry();
            powerEntry.Slots = (SlotEntry[])tp[start].Slots.Clone();
            powerEntry.Level = tp[start].Level;
            powerEntry.VariableValue = tp[start].VariableValue;
            powerEntry.PlannerInputs = new Dictionary<string, int>(tp[start].PlannerInputs, StringComparer.Ordinal);
            ClearPower(tp, start);
            var flag2 = false;
            int num3;
            int num4;
            int num5;
            if (flag1)
            {
                num3 = finish;
                num4 = start + 1;
                num5 = -1;
            }
            else
            {
                num3 = start + 1;
                num4 = finish;
                num5 = 1;
            }

            var num6 = num4;
            var num7 = num5;
            for (var index = num3; ((num7 >> 31) ^ index) <= ((num7 >> 31) ^ num6); index += num7)
            {
                if (tp[index].NIDPower != -1 && flag1 && !flagArray[index])
                {
                    CheckInitDdsaValue(7, null, "Power being shifted down cannot shift to the necessary level",
                        "Shift other powers around it",
                        "Overwrite it; leave previous power slot empty", "Allow anyway (mark as invalid)");
                    if (dragdropScenarioAction[7] == 1)
                    {
                        return 0;
                    }

                    if (dragdropScenarioAction[7] == 3)
                    {
                        if (!flag2)
                        {
                            start = index;
                        }

                        break;
                    }
                }

                if (!(!flag2 & (tp[index].NIDPower < 0)))
                {
                    continue;
                }

                CheckInitDdsaValue(10, null, "There is a gap in a group of powers that are being shifted",
                    "Fill empty slot; don't move powers unnecessarily", "Shift empty slot as if it were a power");
                if (dragdropScenarioAction[10] == 1)
                {
                    return 0;
                }

                if (dragdropScenarioAction[10] == 2)
                {
                    if (tp[finish].NIDPower < 0)
                    {
                        powerEntry.Level = tp[start].Level;
                        tp[start] = powerEntry;
                        return PowerSwap(1, ref tp, start, finish) == 0 ? 0 : -1;
                    }

                    start = index;
                }

                flag2 = true;
            }

            var index1 = start;
            var num8 = !flag1 ? index1 - 1 : index1 + 1;
            while (num8 != finish)
                switch (PowerSwap(2, ref tp, index1, num8))
                {
                    case -1:
                        index1 = num8;
                        if (flag1)
                        {
                            ++num8;
                            break;
                        }

                        --num8;
                        break;
                    case 0:
                        ShowThemedMessage(
                            @"Move canceled by user. If you didn't click Cancel, check that none of your Shift options are set to Cancel by default.",
                            "Power Move",
                            icon: MessageBoxEx.MessageBoxExIcon.Information);
                        return 0;
                    case 1:
                        if (flag1)
                        {
                            ++num8;
                            break;
                        }

                        --num8;
                        break;
                    case 2:
                        PowerMoveByUser(dragStartPower, dragFinishPower);
                        return 0;
                }

            powerEntry.Level = tp[index1].Level;
            tp[index1] = powerEntry;
            switch (PowerSwap(1, ref tp, index1, num8))
            {
                case 0:
                    return 0;
                case 3:
                    PowerSwapByUser(dragStartPower, dragFinishPower);
                    return 0;
                default:
                    return -1;
            }
        }

        private void PowerMoveByUser(int dragStart, int dragFinish)
        {
            if (dragStart < 0 || dragStart > 23 || dragFinish < 0 || dragFinish > 23 || dragStart == dragFinish)
            {
                return;
            }

            var index = 0;
            do
            {
                dragdropScenarioAction[index] = MidsContext.Config.DragDropScenarioAction[index];
                ++index;
            } while (index <= 19);

            var powerEntryArray = DeepCopyPowerList();
            if (PowerMove(powerEntryArray, dragStart, dragFinish) == 0)
            {
                return;
            }

            if (!BuildPowerPlacementRules.TryValidateStarterPowerSlots(powerEntryArray, MidsContext.Character?.Powersets, out var message))
            {
                ShowThemedMessage(
                    message,
                    "Invalid Power Placement",
                    icon: MessageBoxEx.MessageBoxExIcon.Information);
                return;
            }

            ShallowCopyPowerList(powerEntryArray);
            PowerModified(true);
            DoRedraw();
        }

        private int PowerSwap(int mode, ref PowerEntry?[] tp, int start, int finish)
        {
            int num1;
            if (start < 0 || start > 23 || finish < 0 || finish > 23 || start == finish)
            {
                return 0;
            }

            if (tp[start].NIDPower == -1 ||
                DatabaseAPI.Database.Power[tp[start].NIDPower].Level - 1 <= tp[finish].Level)
            {
                if (tp[finish].NIDPower != -1 &&
                    DatabaseAPI.Database.Power[tp[finish].NIDPower].Level - 1 > tp[start].Level)
                {
                    switch (mode)
                    {
                        case 0:
                            CheckInitDdsaValue(4, null, "Power being replaced is swapped too low",
                                "Overwrite rather than swap",
                                "Allow power to be swapped anyway (mark as invalid)");
                            if (dragdropScenarioAction[4] == 1)
                            {
                                return 0;
                            }

                            if (dragdropScenarioAction[4] == 2)
                            {
                                tp[finish].NIDPower = -1;
                                tp[finish].NIDPowerset = -1;
                                tp[finish].IDXPower = -1;
                                tp[finish].StatInclude = false;
                                tp[finish].ProcInclude = false;
                                tp[finish].VariableValue = 0;
                                tp[finish].Slots = new SlotEntry[0];
                            }

                            break;
                        case 2:
                            if (dragdropScenarioAction[7] == 2)
                            {
                                return 1;
                            }

                            break;
                    }
                }
            }
            else if (mode == 0)
            {
                if (dragdropScenarioAction[0] == 0)
                {
                    if (DatabaseAPI.Database.Power[tp[start].NIDPower].Level - 1 == tp[start].Level)
                    {
                        var remember = CheckInitDdsaValue(0, null, "Power is moved or swapped too low",
                            "Allow power to be moved anyway (mark as invalid)");
                        if (dragdropScenarioAction[0] == 2)
                        {
                            dragdropScenarioAction[0] = 3;
                            if (remember == true)
                            {
                                MidsContext.Config.DragDropScenarioAction[0] = dragdropScenarioAction[0];
                            }
                        }
                    }
                    else
                    {
                        CheckInitDdsaValue(0, 0, "Power is moved or swapped too low",
                            "Move/swap power to its lowest possible level",
                            "Allow power to be moved anyway (mark as invalid)");
                    }
                }

                if (dragdropScenarioAction[0] == 1)
                {
                    return 0;
                }

                if (dragdropScenarioAction[0] == 2)
                {
                    if (DatabaseAPI.Database.Power[tp[start].NIDPower].Level - 1 == tp[start].Level)
                    {
                        ShowThemedMessage(
                            @"You have chosen to always swap a power with its minimum level when attempting to swap it too low, but the power you are trying to swap is already at its minimum level. Visit the Drag & Drop tab of the configuration window to change this setting.",
                            "Power Swap",
                            icon: MessageBoxEx.MessageBoxExIcon.Warning);
                        return 0;
                    }

                    var lvl = DatabaseAPI.Database.Power[tp[start].NIDPower].Level - 1;
                    var index = 0;
                    while (tp[index].Level != lvl)
                    {
                        ++index;
                        if (index > 23)
                        {
                            return PowerSwap(mode, ref tp, start, lvl);
                        }
                    }

                    var num4 = index;
                    return PowerSwap(mode, ref tp, start, num4);
                }
            }

            if (mode == 1 || mode == 2 && tp[finish].NIDPower != -1 &&
                DatabaseAPI.Database.Power[tp[finish].NIDPower].Level - 1 == tp[finish].Level)
            {
                switch (mode)
                {
                    case 1:
                        {
                            CheckInitDdsaValue(12, null,
                                "The power in the destination slot is prevented from being shifted up",
                                "Unlock and shift all level-locked powers",
                                "Shift destination power to the first valid and empty slot",
                                "Swap instead of move");
                            if (dragdropScenarioAction[12] == 1)
                            {
                                return 0;
                            }

                            if (dragdropScenarioAction[12] == 2)
                            {
                                dragdropScenarioAction[11] = 2;
                                return 2;
                            }

                            if (dragdropScenarioAction[12] != 3 && dragdropScenarioAction[12] == 4)
                            {
                                return 3;
                            }

                            break;
                        }
                    case 2:
                        {
                            CheckInitDdsaValue(11, null, "A power placed at its minimum level is being shifted up",
                                "Shift it along with the other powers", "Shift other powers around it");
                            if (dragdropScenarioAction[11] == 1)
                            {
                                return 0;
                            }

                            if (dragdropScenarioAction[11] != 2 && dragdropScenarioAction[11] == 3)
                            {
                                return 1;
                            }

                            break;
                        }
                }
            }

            var num5 = tp[22].SlotCount + tp[23].SlotCount;
            var num6 = -1;
            if (start == 22 && finish < 22 && num5 <= 8 && tp[finish].SlotCount + tp[23].SlotCount > 8 ||
                start == 23 && finish < 22 && tp[start].SlotCount <= 4 && tp[finish].SlotCount > 4 ||
                start == 23 && finish < 22 && num5 <= 8 && tp[22].SlotCount + tp[finish].SlotCount > 8 ||
                start == 23 && finish == 22 && tp[finish].SlotCount > 4)
            {
                if (mode < 2)
                {
                    CheckInitDdsaValue(6, null, "Power being replaced is swapped too high to have # slots",
                        "Remove impossible slots",
                        "Allow anyway (Mark slots as invalid)");
                }

                num6 = 6;
            }
            else if ((start < 22) & (finish == 22) & (num5 <= 8) & (tp[start].SlotCount + tp[23].SlotCount > 8) ||
                     (start < 22) & (finish == 23) & (tp[finish].SlotCount <= 4) & (tp[start].SlotCount > 4) ||
                     (start < 22) & (finish == 23) & (num5 <= 8) & (tp[22].SlotCount + tp[start].SlotCount > 8) ||
                     (start == 22) & (finish == 23) & (tp[start].SlotCount > 4))
            {
                if (mode < 2)
                {
                    CheckInitDdsaValue(3, null, "Power is moved or swapped too high to have # slots",
                        "Remove impossible slots",
                        "Allow anyway (Mark slots as invalid)");
                }

                num6 = 3;
            }

            if (num6 != -1 && mode == 2)
            {
                CheckInitDdsaValue(9, null, "Power being shifted up has impossible # of slots",
                    "Remove impossible slots",
                    "Allow anyway (Mark slots as invalid)");
                num6 = 9;
            }

            if (((num6 != 6 ? 0 : mode < 2 ? 1 : 0) & (dragdropScenarioAction[6] == 1 ? 1 : 0)) != 0 ||
                ((num6 != 3 ? 0 : mode < 2 ? 1 : 0) & (dragdropScenarioAction[3] == 1 ? 1 : 0)) != 0 ||
                num6 == 9 && dragdropScenarioAction[9] == 1)
            {
                num1 = 0;
            }
            else
            {
                if (((num6 != 6 ? 0 : mode < 2 ? 1 : 0) & (dragdropScenarioAction[6] == 2 ? 1 : 0)) != 0 ||
                    ((num6 != 3 ? 0 : mode < 2 ? 1 : 0) & (dragdropScenarioAction[3] == 2 ? 1 : 0)) != 0 ||
                    num6 == 9 && dragdropScenarioAction[9] == 2)
                {
                    int index;
                    int num2;
                    if (start > finish)
                    {
                        index = finish;
                        num2 = start;
                    }
                    else
                    {
                        index = start;
                        num2 = finish;
                    }

                    //int integer1 = Convert.ToInt32(Interaction.IIf(num2 == 22, index, RuntimeHelpers.GetObjectValue(Interaction.IIf(index == 22, num2, 22))));
                    var integer1 = num2 == 22 ? index :
                        index == 22 ? num2 : 22;
                    var integer2 = num2 == 23 ? index : 23;
                    while (tp[integer1].SlotCount + tp[integer2].SlotCount > 8 ||
                           tp[index].SlotCount > 4 && integer2 != 23)
                        tp[index].Slots =
                            tp[index].Slots
                                .RemoveLast(); // (SlotEntry[])Utils.CopyArray(tp[index].Slots, (Array)new SlotEntry[tp[index].SlotCount - 2 + 1]);
                }
                else if (((num6 != 6 ? 0 : mode < 2 ? 1 : 0) & (dragdropScenarioAction[6] == (short)3 ? 1 : 0)) != 0 ||
                         ((num6 != 3 ? 0 : mode < 2 ? 1 : 0) & (dragdropScenarioAction[3] == (short)3 ? 1 : 0)) != 0 ||
                         num6 == 9 && dragdropScenarioAction[9] == 3)
                {
                    var index1 = start <= finish ? start : finish;
                    if ((start == 23) | (finish == 23))
                    {
                        for (var index2 = tp[index1].SlotCount - 1; index2 >= 1; index2 += -1)
                            if ((index2 + tp[22].SlotCount > 7) | (index2 > 3))
                            {
                                tp[index1].Slots[index2].Level = 50;
                            }
                    }
                    else
                    {
                        for (var index2 = tp[index1].SlotCount - 1; index2 >= 1; index2 += -1)
                            if (index2 + tp[22].SlotCount > 7)
                            {
                                tp[index1].Slots[index2].Level = 50;
                            }
                    }
                }

                var powerEntry = tp[start];
                tp[start] = tp[finish];
                tp[finish] = powerEntry;
                var level1 = tp[start].Level;
                tp[start].Level = tp[finish].Level;
                tp[finish].Level = level1;
                // swapping start and finish values
                var tmpSwap = start;
                start = finish;
                finish = tmpSwap;
                var index3 = 0;
                do
                {
                    if (tp[index3 == 0 ? start : finish].SlotCount > 0)
                    {
                        tp[index3 == 0 ? start : finish].Slots[0].Level = tp[index3 == 0 ? start : finish].Level;
                        var num2 = tp[index3 == 0 ? start : finish].SlotCount - 1;
                        var slotIDX = 1;
                        while (true)
                            if (slotIDX <= num2 && slotIDX <= tp[index3 == 0 ? start : finish].SlotCount - 1)
                            {
                                if (tp[index3 == 0 ? start : finish].Slots[slotIDX].Level <
                                    tp[index3 == 0 ? start : finish].Level)
                                {
                                    if ((mode < 2) & (index3 == 0) & (dragdropScenarioAction[2] == 0))
                                    {
                                        CheckInitDdsaValue(2, 3, "Power is moved or swapped higher than slots' levels",
                                            "Remove slots",
                                            "Mark invalid slots", "Swap slot levels if valid; remove invalid ones",
                                            "Swap slot levels if valid; mark invalid ones",
                                            "Rearrange all slots in build");
                                    }
                                    else if ((mode == 0) & (index3 == 1) & (dragdropScenarioAction[5] == 0))
                                    {
                                        CheckInitDdsaValue(5, 3,
                                            "Power being replaced is swapped higher than slots' levels", "Remove slots",
                                            "Mark invalid slots", "Swap slot levels if valid; remove invalid ones",
                                            "Swap slot levels if valid; mark invalid ones",
                                            "Rearrange all slots in build");
                                    }
                                    else if ((mode == 2) & (dragdropScenarioAction[8] == 0))
                                    {
                                        CheckInitDdsaValue(8, 3, "Power being shifted up has slots from lower levels",
                                            "Remove slots",
                                            "Mark invalid slots", "Swap slot levels if valid; remove invalid ones",
                                            "Swap slot levels if valid; mark invalid ones",
                                            "Rearrange all slots in build");
                                    }

                                    if (!((mode < 2) & (index3 == 0) & (dragdropScenarioAction[2] == 1) ||
                                          (mode == 0) & (index3 == 1) & (dragdropScenarioAction[5] == 1) ||
                                          (mode == 2) & (dragdropScenarioAction[8] == 1)))
                                    {
                                        var value = 1 - index3 == 0 ? start : finish;
                                        if ((mode < 2) & (index3 == 0) & (dragdropScenarioAction[2] == 2) ||
                                            (mode == 0) & (index3 == 1) & (dragdropScenarioAction[5] == 2) ||
                                            (mode == 2) & (dragdropScenarioAction[8] == 2))
                                        {
                                            RemoveSlotFromTempList(tp[index3 == 0 ? start : finish], slotIDX);
                                            --slotIDX;
                                        }
                                        else if ((mode < 2) & (index3 == 0) & (dragdropScenarioAction[2] == 4) ||
                                                 (mode == 0) & (index3 == 1) & (dragdropScenarioAction[5] == 4) ||
                                                 (mode == 2) & (dragdropScenarioAction[8] == 4))
                                        {
                                            if (tp[value].SlotCount > slotIDX)
                                            {
                                                var level2 = tp[value].Slots[slotIDX].Level;
                                                tp[value].Slots[slotIDX].Level = tp[index3 == 0 ? start : finish]
                                                    .Slots[slotIDX].Level;
                                                tp[index3 == 0 ? start : finish].Slots[slotIDX].Level = level2;
                                            }
                                            else
                                            {
                                                RemoveSlotFromTempList(tp[index3 == 0 ? start : finish], slotIDX);
                                                --slotIDX;
                                            }
                                        }
                                        else if ((mode < 2) & (index3 == 0) & (dragdropScenarioAction[2] == 5) ||
                                                 (mode == 0) & (index3 == 1) & (dragdropScenarioAction[5] == 5) ||
                                                 (mode == 2) & (dragdropScenarioAction[8] == 5))
                                        {
                                            if (tp[value].SlotCount > slotIDX)
                                            {
                                                var level2 = tp[value].Slots[slotIDX].Level;
                                                tp[value].Slots[slotIDX].Level = tp[index3 == 0 ? start : finish]
                                                    .Slots[slotIDX].Level;
                                                tp[index3 == 0 ? start : finish].Slots[slotIDX].Level = level2;
                                            }
                                        }
                                        else if ((mode < 2) & (index3 == 0) & (dragdropScenarioAction[2] == 6) ||
                                                 (mode == 0) & (index3 == 1) & (dragdropScenarioAction[5] == 6) ||
                                                 (mode == 2) & (dragdropScenarioAction[8] == 6))
                                        {
                                            RearrangeAllSlotsInBuild(tp, true);
                                        }
                                    }
                                    else
                                    {
                                        return 0;
                                    }
                                }

                                ++slotIDX;
                            }
                            else
                            {
                                break;
                            }
                    }

                    ++index3;
                } while (index3 <= 1);

                num1 = -1;
            }

            return num1;
        }

        private void RearrangeAllSlotsInBuild(PowerEntry?[] tp, bool notifyUser = false)
        {
            var index1 = 0;
            var numArray1 = new int[tp.Length];
            for (var index2 = 0; index2 < tp.Length; index2++)
            {
                if (tp[index2] == null || tp[index2].NIDPower == -1 || !DatabaseAPI.Database.Power[tp[index2].NIDPower].AllowFrontLoading)
                {
                    continue;
                }

                numArray1[index1] = index2;
                index1++;
            }

            var index3 = index1;
            for (var index2 = 0; index2 < tp.Length; index2++)
            {
                if (tp[index2] == null)
                {
                    continue;
                }

                if (((tp[index2].NIDPower == -1 ? 0 :
                         !DatabaseAPI.Database.Power[tp[index2].NIDPower].AllowFrontLoading ? 1 : 0) |
                     (tp[index2].NIDPower == -1 ? 1 : 0)) == 0)
                {
                    continue;
                }

                var flag = true;
                for (var index4 = index1; index4 < index2; index4++)
                {
                    if (tp[index2].Level >= tp[numArray1[index4]].Level)
                    {
                        continue;
                    }

                    for (var index5 = index3 - 1; index5 >= index4; index5 += -1)
                    {
                        numArray1[index5 + 1] = numArray1[index5];
                    }

                    numArray1[index4] = index2;
                    index3++;
                    flag = false;
                    break;
                }

                if (!flag)
                {
                    continue;
                }

                numArray1[index3] = index2;
                index3++;
            }

            var staticMode = NormalizePlannerBuildMode(MidsContext.Config.BuildMode) == Enums.dmModes.Respec;
            var slotLevels = GetSlotLevels(staticMode, tp);
            var flag1 = false;
            var index6 = 0;
            for (var index2 = 0; index2 < tp.Length; index2++)
            {
                for (var index4 = 1; index4 < tp[numArray1[index2]].SlotCount; index4++)
                {
                    var slot = tp[numArray1[index2]].Slots[index4];
                    if (slot.Source == SlotSourceKind.Granted)
                    {
                        tp[numArray1[index2]].Slots[index4].Level = Math.Max(tp[numArray1[index2]].Level, slot.Level);
                        continue;
                    }

                    if (index6 == slotLevels.Length)
                    {
                        flag1 = true;
                    }

                    tp[numArray1[index2]].Slots[index4].Level = 50;
                    if (flag1)
                    {
                        continue;
                    }

                    if (tp[numArray1[index2]].NIDPower == -1 ||
                         !DatabaseAPI.Database.Power[tp[numArray1[index2]].NIDPower].AllowFrontLoading)
                    {
                        while (slotLevels[index6] <= tp[numArray1[index2]].Level)
                        {
                            index6++;
                            if (index6 != slotLevels.Length)
                            {
                                continue;
                            }

                            flag1 = true;
                            break;
                        }
                    }

                    if (flag1)
                    {
                        continue;
                    }

                    tp[numArray1[index2]].Slots[index4].Level = slotLevels[index6] - 1;
                    index6++;
                }
            }

            if (!(flag1 & notifyUser))
            {
                return;
            }

            ShowThemedMessage(
                @"The current arrangement of powers and their slots is impossible in-game. Invalid slots have been darkened and marked as level 51.",
                "Invalid Slotting",
                icon: MessageBoxEx.MessageBoxExIcon.Warning);
        }

        private int[] GetSlotLevels(bool respec, PowerEntry?[] powers)
        {
            var slotLevels = new List<int>();
            var policy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
            var provider = DatabaseAPI.GetDataProviderId();
            for (var i = 0; i < DatabaseAPI.Database.Levels.Length; i++)
            {
                var capacity = policy.GetSlotPlacementPositionCountAtLevel(i, respec, provider);
                if (respec)
                {
                    capacity -= Build.AutoBaseSlotsPlacedAtLevel(powers, i);
                }

                for (var j = 0; j < capacity; j++)
                {
                    slotLevels.Add(i + 1);
                }
            }

            return slotLevels.ToArray();
        }

        private void RemoveSlotFromTempList(PowerEntry? tp, int slotIdx)
        {
            if (tp == null || !tp.CanRemoveSlot(slotIdx, out _))
            {
                return;
            }

            tp.Slots = tp.Slots.RemoveIndex(slotIdx);
        }

        private void PowerSwapByUser(int start, int finish)
        {
            var index = 0;
            do
            {
                dragdropScenarioAction[index] = MidsContext.Config.DragDropScenarioAction[index];
                ++index;
            } while (index <= 19);

            var tp = DeepCopyPowerList();
            if (PowerSwap(0, ref tp, start, finish) != -1)
            {
                return;
            }

            if (!BuildPowerPlacementRules.TryValidateStarterPowerSlots(tp, MidsContext.Character?.Powersets, out var message))
            {
                ShowThemedMessage(
                    message,
                    "Invalid Power Placement",
                    icon: MessageBoxEx.MessageBoxExIcon.Information);
                return;
            }

            ShallowCopyPowerList(tp);
            PowerModified(true);
            DoRedraw();
        }

        private void RedrawSinglePower(int powerIndex, ref PowerEntry? powerEntry, bool singleDraw = false, bool refreshInfo = false)
        {
            drawing.DrawPowerSlot(ref powerEntry, singleDraw);
            if (powerIndex > -1)
            {
                canvas.InvalidatePowerRegions(powerIndex);
            }
            else
            {
                canvas.Invalidate();
            }

            if (refreshInfo)
            {
                QueueDeferredInfoRefresh();
            }
        }

        private void ClearPower(PowerEntry?[] tp, int pwrIdx)
        {
            tp[pwrIdx].Slots = [];
            tp[pwrIdx].SubPowers = [];
            tp[pwrIdx].IDXPower = -1;
            tp[pwrIdx].NIDPower = -1;
            tp[pwrIdx].NIDPowerset = -1;
            tp[pwrIdx].Tag = false;
            tp[pwrIdx].StatInclude = false;
        }

        private static PowerEntry?[] DeepCopyPowerList()
        {
            return MidsContext.Character.CurrentBuild.Powers.Select(x => (PowerEntry)x?.Clone()).ToArray();
        }

        private static void ShallowCopyPowerList(PowerEntry?[] source)
        {
            for (var index = 0; index < MidsContext.Character.CurrentBuild.Powers.Count; index++)
            {
                MidsContext.Character.CurrentBuild.Powers[index] = source[index];
            }
        }

        private Rectangle Dilate(Rectangle iRect, int iAdd)
        {
            iRect.X -= iAdd;
            iRect.Y -= iAdd;
            iRect.Height += iAdd * 2;
            iRect.Width += iAdd * 2;

            return iRect;
        }

        private int GetIconSize()
        {
            using var g = CreateGraphics();
            float dpiScale = g.DpiX / 96f;
            return (int)(24 * dpiScale);
        }

        private void ApplyTheme()
        {
            var theme = CurrentTheme;
            ApplyWindowSurfaceTheme();
            UpdateFooterSummary();
            foreach (var button in Helpers.GetControlsOfType<IconButton>(this))
            {
                if (Equals(button.Tag, "KeepColors"))
                    continue;

                button.IconColor = theme.WindowIcon;
                button.IconSize = GetIconSize();

                if (button.Name != "btnClose")
                {
                    button.FlatAppearance.MouseOverBackColor = theme.WindowIconHover;
                    button.FlatAppearance.MouseDownBackColor = theme.WindowIconPressed;
                }
                else
                {
                    button.FlatAppearance.MouseOverBackColor = theme.WindowIconCloseHover;
                    button.FlatAppearance.MouseDownBackColor = theme.WindowIconClosePressed;
                }
            }

            ApplyHeaderNameInputStyle();
            canvas?.RequestFullRedraw();
        }

        private void InitializeBufferedBodySurfaces()
        {
            WinFormsBuffering.Enable(mainLayoutPanel);
            WinFormsBuffering.Enable(characterLayoutPanel);
            WinFormsBuffering.Enable(leftLayoutPanel);
            WinFormsBuffering.Enable(rightLayoutPanel);
            WinFormsBuffering.Enable(buttonsLayoutPanel);
            WinFormsBuffering.Enable(leftInnerLayoutPanel);
            WinFormsBuffering.Enable(rightInnerLayoutPanel);
            WinFormsBuffering.Enable(footerPanel);
            WinFormsBuffering.Enable(footerLayoutPanel);
            WinFormsBuffering.Enable(canvasScrollPanel.ContentPanel);
            WinFormsBuffering.Enable(midsvScrollPanel1.ContentPanel);
        }

        private void ApplyWindowSurfaceTheme()
        {
            var shellContentColor = ResolveShellContentSurfaceColor();
            var footer = ThemeManager.CurrentTheme?.Footer ?? ThemeManager.DesignTime.Footer!;

            mainLayoutPanel.BackColor = OpaqueBodySurfaceColor;
            characterLayoutPanel.BackColor = OpaqueBodySurfaceColor;
            leftLayoutPanel.BackColor = OpaqueBodySurfaceColor;
            rightLayoutPanel.BackColor = OpaqueBodySurfaceColor;
            buttonsLayoutPanel.BackColor = shellContentColor;
            leftInnerLayoutPanel.BackColor = shellContentColor;
            rightInnerLayoutPanel.BackColor = shellContentColor;
            footerPanel.BackColor = footer.Background;
            footerLayoutPanel.BackColor = footer.Background;
            footerSummaryLabel.ForeColor = footer.SummaryText;
            footerBuildFileLabel.ForeColor = footer.BuildFileText;
            footerTotalSlotsLabel.ForeColor = footer.TotalSlotsText;
            canvasScrollPanel.BackColor = shellContentColor;
            canvasScrollPanel.ContentPanel.BackColor = shellContentColor;
            midsvScrollPanel1.BackColor = shellContentColor;
            midsvScrollPanel1.ContentPanel.BackColor = shellContentColor;
            canvas.UseTransparentBackground = false;
            canvas.BackColor = shellContentColor;

            if (_headerChromeHost is not null)
            {
                _headerChromeHost.BackColor = OpaqueBodySurfaceColor;
            }

            if (_plannerSummaryStrip is not null) _plannerSummaryStrip.BackColor = OpaqueBodySurfaceColor;
            if (_plannerControlBlock is not null) _plannerControlBlock.BackColor = OpaqueBodySurfaceColor;

            if (_portraitPowerListStack is not null)
            {
                _portraitPowerListStack.BackColor = shellContentColor;
            }

            if (_portraitPowerSelectionScrollPanel is not null)
            {
                _portraitPowerSelectionScrollPanel.BackColor = shellContentColor;
                _portraitPowerSelectionScrollPanel.ContentPanel.BackColor = shellContentColor;
            }

            if (_rightBuildShellLayout is not null)
            {
                _rightBuildShellLayout.BackColor = shellContentColor;
            }
        }

        private static Color ResolveShellContentSurfaceColor()
        {
            var theme = ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;
            return Blend(theme.Card, theme.Background, 0.35f);
        }

        private Rectangle MapRectToThis(Control origin, Rectangle localRect)
        {
            var screen = origin.RectangleToScreen(localRect);
            return RectangleToClient(screen); // This form hosts the popup.
        }

        private Point MapPointToThis(Control origin, Point localPoint)
        {
            var screen = origin.PointToScreen(localPoint);
            return PointToClient(screen);
        }

        private void UpdateToon(
            Toon toon,
            Character? ch,
            IPowerset? selectedPrimary,
            IPowerset? selectedSecondary,
            IPowerset? selectedPool0,
            IPowerset? selectedPool1,
            IPowerset? selectedPool2,
            IPowerset? selectedPool3,
            IPowerset? selectedAncillary,
            Func<Archetype, Enums.ePowerSetType, IPowerset[]> getPowerSets,
            Action lockSecondary)
        {
            if (ch?.Archetype is not { } at)
            {
                return;
            }

            var primaryPowersets = getPowerSets(at, Enums.ePowerSetType.Primary);
            var newPrimaryPowerset = PowersetIdentityResolver.ResolvePreferred(
                primaryPowersets,
                selectedPrimary,
                ch.Powersets[0]);
            if (newPrimaryPowerset == null)
            {
                return;
            }

            IPowerset?[] ancPowersets = getPowerSets(at, Enums.ePowerSetType.Ancillary);
            if (toon != null)
            {
                var powerset1 = ch.Powersets[0];
                if (powerset1?.nID != newPrimaryPowerset.nID)
                {
                    if (powerset1 == null)
                    {
                        ch.Powersets[0] = newPrimaryPowerset;
                    }
                    else
                    {
                        toon.SwitchSets(newPrimaryPowerset, powerset1);
                    }
                }

                if (ch.Powersets[0]?.nIDLinkSecondary > -1)
                {
                    var powerset2 = ch.Powersets[1];
                    var powerset3 = DatabaseAPI.Database.Powersets[ch.Powersets[0]!.nIDLinkSecondary];
                    if (powerset2?.nID != powerset3.nID)
                    {
                        if (powerset2 == null)
                        {
                            ch.Powersets[1] = powerset3;
                        }
                        else
                        {
                            toon.SwitchSets(powerset3, powerset2);
                        }
                    }
                }
                else
                {
                    lockSecondary();
                    var powerset2 = ch.Powersets[1];
                    IPowerset?[] secondaryPowersets = getPowerSets(at, Enums.ePowerSetType.Secondary);
                    var requestedSecondary = PowersetIdentityResolver.ResolvePreferred(
                        secondaryPowersets,
                        selectedSecondary,
                        powerset2);
                    if (requestedSecondary == null)
                    {
                        return;
                    }

                    var newPowerset2 = MainUiLogic.ResolveCompatiblePowerset(
                        requestedSecondary,
                        secondaryPowersets,
                        ch.Powersets[0],
                        powerset2);
                    if (newPowerset2 == null)
                    {
                        return;
                    }

                    if (powerset2?.nID != newPowerset2.nID)
                    {
                        if (powerset2 == null)
                        {
                            ch.Powersets[1] = newPowerset2;
                        }
                        else
                        {
                            toon.SwitchSets(newPowerset2, powerset2);
                        }
                    }
                }
            }
            else
            {
                IPowerset?[] secondaryPowersets = getPowerSets(at, Enums.ePowerSetType.Secondary);
                ch.Powersets[0] = newPrimaryPowerset;
                var requestedSecondary = PowersetIdentityResolver.ResolvePreferred(
                    secondaryPowersets,
                    selectedSecondary,
                    ch.Powersets[1]);
                if (requestedSecondary == null)
                {
                    return;
                }

                var newSecondaryPowerset = MainUiLogic.ResolveCompatiblePowerset(
                    requestedSecondary,
                    secondaryPowersets,
                    ch.Powersets[0],
                    ch.Powersets[1]);
                if (newSecondaryPowerset == null)
                {
                    return;
                }

                ch.Powersets[1] = newSecondaryPowerset;
            }

            IPowerset?[] poolPowersets = getPowerSets(at, Enums.ePowerSetType.Pool);
            ch.Powersets[3] = PowersetIdentityResolver.ResolveExact(poolPowersets, selectedPool0);
            ch.Powersets[4] = PowersetIdentityResolver.ResolveExact(poolPowersets, selectedPool1);
            ch.Powersets[5] = PowersetIdentityResolver.ResolveExact(poolPowersets, selectedPool2);
            ch.Powersets[6] = PowersetIdentityResolver.ResolveExact(poolPowersets, selectedPool3);
            ch.Powersets[7] = PowersetIdentityResolver.ResolveExact(ancPowersets, selectedAncillary);

            ch.Validate();
        }

        private async void tsChangeDb_Click(object sender, EventArgs e)
        {
            using var dbSelector = new DatabaseSelector();
            var result = dbSelector.ShowDialog(this);
            if (result != DialogResult.OK)
            {
                return;
            }

            var dbSelected = dbSelector.SelectedDatabase;
            using var iFrm = new frmBusy();
            _frmBusy = iFrm;
            _frmBusy.SetTitle(@"Changing Database");
            _frmBusy.Show();
            await MainModule.MidsController.ChangeDatabase(_frmBusy, dbSelected);
        }

        #endregion

        #region Public Methods

        private void RefreshCombatContextDrivenState()
        {
            MainModule.MidsController.Toon?.RefreshPlannerState();
            MainModule.MidsController.Toon?.GenerateBuffedPowerArray();
            DoRedraw();
            RefreshInfo(recalculate: false);
            SyncCombatStateToggle();
        }

        public void RefreshInfo(
            bool recalculate = true,
            bool newData = false,
            bool refreshFloatingWindows = true)
        {
            Info_Totals(recalculate, newData, refreshFloatingWindows);
            UpdatePetActorMenuState();
            _frmCombatContext?.RefreshFromConfig();
            UpdateCombatContextSummary();
            if (dvLastPower <= -1)
            {
                return;
            }

            Info_Power(dvLastPower, dvLastEnh, dvLastNoLev, dataView.IsLocked, dvLastHistoryIdx);
        }

        private void EnsurePetActorMenuItem()
        {
            TsViewPetActors = new ToolStripMenuItem
            {
                Name = "tsViewPetActors",
                Text = "Pets"
            };
            TsViewPetActors.Click += (_, _) => ShowPetActorDetails();

            var insertIndex = Math.Max(0, ViewToolStripMenuItem.DropDownItems.IndexOf(tsViewData) + 1);
            ViewToolStripMenuItem.DropDownItems.Insert(insertIndex, TsViewPetActors);
            UpdatePetActorMenuState();
        }

        private void UpdatePetActorMenuState()
        {
            var hasPetActors = ShouldShowPetActorSurface(MainModule.MidsController.Toon);
            _hasPetActors = hasPetActors;
            if (TsViewPetActors != null)
            {
                TsViewPetActors.Visible = hasPetActors;
                TsViewPetActors.Enabled = hasPetActors;
            }
            buttonsLayoutPanel.SuspendLayout();
            try
            {
                if (!hasPetActors) petsEx.Visible = false;
                FitPetActionColumn();
                petsEx.Enabled = hasPetActors;
            }
            finally
            {
                buttonsLayoutPanel.ResumeLayout(performLayout: true);
            }
            petsEx.Visible = hasPetActors;
            petsEx.Margin = accoladesEx.Margin;
        }

        private void PetsEx_Click(object? sender, EventArgs e) => ShowPetActorDetails();

        private void FitPetActionColumn()
        {
            if (buttonsLayoutPanel.ColumnStyles.Count < 7) return;

            var columns = buttonsLayoutPanel.ColumnStyles;
            var preferredCombat = _actionStripExactLayout?.CombatStateToggleWidth is > 0f and var combatWidth
                ? combatWidth
                : columns[0].Width > 0f
                    ? columns[0].Width
                : BaselineCombatStateToggleWidth;
            // Use the uncompressed preference on each pass so repeated narrow resizes do not ratchet widths down.
            var preferredUtility = _preferredUtilityActionWidth;
            var preferredPet = preferredUtility * BaselinePetButtonWidth / BaselineUtilityButtonWidth;
            var available = Math.Max(1f,
                buttonsLayoutPanel.ClientSize.Width - buttonsLayoutPanel.Padding.Horizontal);
            var requiredControls = preferredCombat +
                                   preferredUtility * 4f + (_hasPetActors ? preferredPet : 0f);
            var minimumGap = Math.Max(6f, _preferredFlyoutGroupGap / 2f);
            var fit = Math.Min(1f, Math.Max(1f, available - minimumGap) / Math.Max(1f, requiredControls));

            columns[0].Width = preferredCombat * fit;
            for (var column = 3; column <= 6; column++)
            {
                columns[column].Width = preferredUtility * fit;
            }
            columns[2].Width = _hasPetActors ? preferredPet * fit : 0f;
        }

        internal static bool ShouldShowPetActorSurface(Toon? toon) =>
            toon?.GetRealPetActorRoster().Count > 0;

        private void ShowPetActorDetails(string? entityUid = null, int sourceHistoryIndex = -1)
        {
            if (MainModule.MidsController.Toon == null)
            {
                return;
            }

            if (FrmPetActorDetailsWindow is not { Visible: true })
            {
                FrmPetActorDetailsWindow = new FrmPetActorDetails(MainModule.MidsController.Toon, entityUid, sourceHistoryIndex);
                FrmPetActorDetailsWindow.Show(this);
            }
            else
            {
                FrmPetActorDetailsWindow.UpdateData(entityUid, sourceHistoryIndex);
                FrmPetActorDetailsWindow.Focus();
            }
        }

        private void dvAnchored_EntityDetails(string entityUid, HashSet<string> powers, int basePowerHistoryIdx, PetInfo petInfo)
        {
            ShowPetActorDetails(entityUid, basePowerHistoryIdx);
        }

        private void UpdateCombatContextSummary()
        {
            if (_isAppClosing || MidsContext.Config is null)
            {
                return;
            }

            var selectedRelativeLevel = ConfigData.NormalizeEnemyRelativeLevel(
                MidsContext.Config.EnemyRelativeLevel,
                MidsContext.Config.ScalingToHit);
            var tooltip = MidsContext.Config.Inc.DisablePvE
                ? "Combat Context — Enemy Player · PvP Rules"
                : $"Combat Context — PvE · Enemy Relative Level: {FormatSignedValue(selectedRelativeLevel)}";

            combatEx.ToggleState = _frmCombatContext?.Visible == true
                ? MidsVectorButton.States.ToggledOn
                : MidsVectorButton.States.ToggledOff;
            TrySetCombatContextToolTip(tooltip);
            setEnemyRelativeLevelToolStripMenuItem.ToolTipText = tooltip;
        }

        private void TrySetCombatContextToolTip(string tooltip)
        {
            if (_isAppClosing || IsDisposed || Disposing || combatEx.IsDisposed)
            {
                return;
            }

            try
            {
                tTip.SetToolTip(combatEx, tooltip);
            }
            catch (ObjectDisposedException)
            {
            }
            catch (NullReferenceException)
            {
            }
        }

        private void ShutdownCombatContextWindow()
        {
            if (_frmCombatContext == null)
            {
                return;
            }

            try
            {
                _frmCombatContext.VisibleChanged -= CombatContextWindowOnVisibleChanged;
                _frmCombatContext.Disposed -= CombatContextWindowOnDisposed;
                _frmCombatContext.PrepareForOwnerShutdown();

                if (!_frmCombatContext.IsDisposed)
                {
                    _frmCombatContext.Hide();
                    _frmCombatContext.Dispose();
                }
            }
            catch (ObjectDisposedException)
            {
            }
            catch (NullReferenceException)
            {
            }
            finally
            {
                _frmCombatContext = null;
            }
        }

        private void SuppressMainWindowToolTips()
        {
            try
            {
                tTip.Active = false;
                tTip.RemoveAll();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (NullReferenceException)
            {
            }
        }

        private static string FormatSignedValue(int value)
        {
            return value > 0 ? $"+{value}" : value.ToString();
        }

        #endregion

        #region Drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color menuBgColor = Color.FromArgb(200, 0, 0, 0); // 78% opaque black from MidsMenuStripRenderer

            int paddingLeft = Padding.Left;
            int paddingRight = Padding.Right;
            int menuBarHeight = MenuBar.Height;

            Rectangle leftRect = new(0, titlePanel.Bottom, paddingLeft, menuBarHeight);
            Rectangle rightRect = new(Width - paddingRight, titlePanel.Bottom, paddingRight, menuBarHeight);

            using SolidBrush menuBarBrush = new SolidBrush(menuBgColor);
            g.FillRectangle(menuBarBrush, leftRect);

            g.FillRectangle(menuBarBrush, rightRect);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle rect = ClientRectangle;
            var theme = CurrentTheme;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;

            // Define regions
            int blueAreaHeight = titlePanel.Height + MenuBar.Height;
            Rectangle blueRect = new Rectangle(0, 0, rect.Width, blueAreaHeight);

            // Define palette
            Color lightBlue = theme.HeaderLight;
            Color midBlue = theme.HeaderMid;
            Color darkBlue = theme.HeaderDark;
            Color baseBackground = Color.Black;

            // ---- 1. Fill entire background with gray
            using (var baseBrush = new SolidBrush(baseBackground))
                g.FillRectangle(baseBrush, rect);

            // ---- 2. Fill top 90px with vertical blue gradient
            using var blueGradient = new LinearGradientBrush(blueRect, lightBlue, darkBlue, LinearGradientMode.Vertical);
            var blend = new ColorBlend
            {
                Colors = [lightBlue, midBlue, darkBlue],
                Positions = [0f, 0.5f, 1f]
            };
            blueGradient.InterpolationColors = blend;
            g.FillRectangle(blueGradient, blueRect);
        }

        #endregion

        #region Window Logic

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_MINIMIZEBOX = 0x00020000;
                const int WS_MAXIMIZEBOX = 0x00010000;
                const int WS_THICKFRAME = 0x00040000; // resizable border (required for proper resize/snap/shadow)
                const int WS_SYSMENU = 0x00080000; // enables system behaviors (Alt+Space, etc.)
                const int WS_CAPTION = 0x00C00000; // keep for snap/shadow heuristics; we suppress drawing anyway

                var cp = base.CreateParams;
                cp.Style |= WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_THICKFRAME | WS_SYSMENU | WS_CAPTION;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_STYLECHANGED = 0x007D;
            const int WM_THEMECHANGED = 0x031A;
            const int WM_DPICHANGED = 0x02E0;
            const int WM_DWMCOMPOSITIONCHANGED = 0x031E;
            const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
            const int WM_ERASEBKGND = 0x0014;
            const int WM_ENTERSIZEMOVE = 0x0231;
            const int WM_EXITSIZEMOVE = 0x0232;
            const int WM_GETMINMAXINFO = 0x0024;
            const int WM_NCCALCSIZE = 0x0083;
            const int WM_NCHITTEST = 0x0084;

            if (m.Msg == WM_GETMINMAXINFO)
            {
                ApplyNativeMinimumTrackSize(ref m);
                return;
            }

            // prevent flicker
            if (m.Msg == WM_ERASEBKGND)
            {
                m.Result = IntPtr.Zero;
                return;
            }

            // remove non-client sizing border
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m); // let WinForms do its thing first

                if (WindowState != FormWindowState.Maximized && m.Result == (IntPtr)HitTest.Client)
                {
                    var pt = PointToClient(Cursor.Position);
                    int bw = Math.Max(6, WinApi.GetResizeBorderThicknessPx(Handle)); // DPI-aware

                    int x = pt.X, y = pt.Y, w = ClientSize.Width, h = ClientSize.Height;

                    if (x < bw && y < bw) m.Result = (IntPtr)HitTest.TopLeft;
                    else if (x >= w - bw && y < bw) m.Result = (IntPtr)HitTest.TopRight;
                    else if (x < bw && y >= h - bw) m.Result = (IntPtr)HitTest.BottomLeft;
                    else if (x >= w - bw && y >= h - bw) m.Result = (IntPtr)HitTest.BottomRight;
                    else if (y < bw) m.Result = (IntPtr)HitTest.Top;
                    else if (y >= h - bw) m.Result = (IntPtr)HitTest.Bottom;
                    else if (x < bw) m.Result = (IntPtr)HitTest.Left;
                    else if (x >= w - bw) m.Result = (IntPtr)HitTest.Right;
                }
                return;
            }

            base.WndProc(ref m);

            if (m.Msg == WM_ENTERSIZEMOVE)
            {
                _isInLiveResize = true;
                leftLayoutPanel.SuspendSmartLayoutScheduling = true;
                BeginLiveResizeMetrics();
                return;
            }

            if (m.Msg == WM_EXITSIZEMOVE)
            {
                _isInLiveResize = false;
                _pendingEndLiveResizeMetrics = true;
                _pendingResumeSmartLayout = true;
                QueueResizeFrame(forceExact: true);
                return;
            }

            if (m.Msg is WM_STYLECHANGED or WM_THEMECHANGED or WM_DPICHANGED
                or WM_DWMCOMPOSITIONCHANGED or WM_DWMCOLORIZATIONCOLORCHANGED)
            {
                ApplyWindowEffects(); // defensive re-apply
                if (m.Msg == WM_DPICHANGED)
                {
                    _lastLeftUiDpi = -1;
                    _lastProcessedClientSize = Size.Empty;
                    _headerMeasurementCache.Clear();
                    atDropDown.Invalidate();
                    originDropDown.Invalidate();
                    alignmentDropDown.Invalidate();
                    _pendingClientSize = ClientSize;
                    ProcessResizeFrame(forceExact: true);
                }
            }
        }

        private enum HitTest
        {
            Client = 1,
            Left = 10,
            Right = 11,
            Top = 12,
            TopLeft = 13,
            TopRight = 14,
            Bottom = 15,
            BottomLeft = 16,
            BottomRight = 17
        }

        #endregion
    }
}
