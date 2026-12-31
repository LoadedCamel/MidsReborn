using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net;
using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Controls.Test;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

[DesignerCategory("Code")]
public sealed class PetActorDetailView : UserControl
{
    private const float MinimumResponsiveUiScale = 0.90f;
    private enum DetailTab { Info, Effects, Totals, Bonuses }

    private readonly TableLayoutPanel _rootLayout;
    private readonly TableLayoutPanel _tabStrip;
    private readonly Dictionary<DetailTab, PetActorTabButton> _tabButtons = new();
    private readonly MidsPowerIdentityHeader _powerIdentity;
    private readonly Panel _pageHost;
    private readonly MidsVScrollPanel _infoScrollPanel;
    private readonly Panel _infoStackHost;
    private readonly Button _descriptionToggle;
    private readonly Label _descriptionLabel;
    private readonly Panel _descriptionDivider;
    private readonly PowerStatsGrid _statsGrid;
    private readonly PowerOutcomeDisplay _outcomeDisplay;
    private readonly TableLayoutPanel _effectsPage;
    private readonly PowerEffectScopeBar _effectsScopeBar;
    private readonly Label _effectsCountLabel;
    private readonly PowerEffectsGrid _effectsGrid;
    private readonly MidsVScrollPanel _totalsScrollPanel;
    private readonly Panel _totalsStackHost;
    private readonly MidsTotalsContextStrip _totalsContext;
    private readonly Label _previewContext;
    private readonly MidsTotalsBarList _defenseBarListLeft;
    private readonly MidsTotalsBarList _defenseBarListRight;
    private readonly MidsTotalsBarList _resistanceBarListLeft;
    private readonly MidsTotalsBarList _resistanceBarListRight;
    private readonly MidsTotalsDualColumnHost _defenseListsHost;
    private readonly MidsTotalsDualColumnHost _resistanceListsHost;
    private readonly MidsTotalsValueGrid _coreMiscGrid;
    private readonly MidsTotalsSectionPanel _defenseSection;
    private readonly MidsTotalsSectionPanel _resistanceSection;
    private readonly MidsTotalsDisclosurePanel _moreTotals;
    private readonly MidsVScrollPanel _bonusesScrollPanel;
    private readonly PetActorBonusesView _bonusesView;
    private IReadOnlyList<PowerEffectGroupPresentation> _effectPresentations = [];
    private PetActorSnapshot? _snapshot;
    private IPower? _basePower;
    private IPower? _enhancedPower;
    private DetailTab _activeTab;
    private int _selectedPowerIndex = -1;
    private float _uiScale = 1f;
    private bool _layingOut;
    private bool _designSample;
    private bool _descriptionExpanded;
    private bool _hasDescription;

    public event EventHandler? BonusesTabActivated;
    public bool IsBonusesTabActive => _activeTab == DetailTab.Bonuses;
    public float UiScale { get => _uiScale; set => ApplyUiScale(value); }

    internal PowerOutcomeGroup InfoPresentation => _outcomeDisplay.Presentation;
    internal IReadOnlyList<PowerStatsGrid.Row> InfoStats => _statsGrid.Rows;
    internal IReadOnlyList<PowerEffectGroupPresentation> EffectPresentations => _effectPresentations;
    internal IReadOnlyList<string> MoreTotalsLabels => _coreMiscGrid.MetricLabels;
    internal string ResistanceCapText => _resistanceSection.MetaText;
    internal string TotalsContextText => _totalsContext.ContextText;
    internal void SelectTab(string tab) => SelectTab(Enum.Parse<DetailTab>(tab, true));
    internal void SetMoreTotalsExpanded(bool expanded)
    {
        _moreTotals.Expanded = expanded;
        if (expanded) _totalsScrollPanel.ScrollControlIntoView(_moreTotals);
    }

    public PetActorDetailView()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.ResizeRedraw, true);
        Margin = Padding.Empty;
        Font = new Font("Segoe UI", 9f);
        _rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Margin = Padding.Empty, Padding = Padding.Empty
        };
        _rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        _rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        _rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _tabStrip = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1,
            Margin = Padding.Empty, Padding = Padding.Empty
        };
        foreach (var tab in Enum.GetValues<DetailTab>())
        {
            _tabStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            var button = new PetActorTabButton { Text = tab.ToString(), Dock = DockStyle.Fill };
            button.Click += (_, _) => SelectTab(tab);
            _tabButtons.Add(tab, button);
            _tabStrip.Controls.Add(button);
        }
        _powerIdentity = new MidsPowerIdentityHeader { Dock = DockStyle.Fill, Margin = Padding.Empty };
        _pageHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        _infoScrollPanel = CreateScrollPanel();
        _infoStackHost = CreateStack(_infoScrollPanel);
        _descriptionToggle = new Button
        {
            Text = "▸ Power description", TextAlign = ContentAlignment.MiddleLeft,
            FlatStyle = FlatStyle.Flat, Margin = Padding.Empty, TabStop = true,
            AccessibleName = "Power description", AccessibleDescription = "Expand or collapse the selected power description."
        };
        _descriptionToggle.FlatAppearance.BorderSize = 0;
        _descriptionToggle.Click += (_, _) =>
        {
            _descriptionExpanded = !_descriptionExpanded;
            UpdateDescriptionDisclosure();
            RefreshResponsiveLayout();
        };
        _descriptionLabel = new Label { AutoSize = false, Margin = Padding.Empty, UseMnemonic = false };
        _descriptionDivider = new Panel { Height = 1, Margin = Padding.Empty };
        _statsGrid = new PowerStatsGrid
        {
            HeaderHeight = 0, Margin = Padding.Empty, GridPadding = 0, MaximumColumnCount = 3
        };
        _outcomeDisplay = new PowerOutcomeDisplay { Margin = Padding.Empty, PetSheetSummaryLayout = true };
        _outcomeDisplay.MoreEffectsRequested += (_, _) => SelectTab(DetailTab.Effects);
        _infoStackHost.Controls.AddRange([_descriptionToggle, _descriptionLabel, _descriptionDivider, _statsGrid, _outcomeDisplay]);

        _effectsPage = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Margin = Padding.Empty, Padding = new Padding(4, 0, 4, 0)
        };
        _effectsPage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _effectsPage.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        _effectsPage.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        _effectsPage.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _effectsScopeBar = new PowerEffectScopeBar
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty,
            AccessibleDescription = "Filter by effect recipient. Self means the selected pet, not your character. Mixed or unspecified recipients appear under All."
        };
        _effectsScopeBar.SelectedScopeChanged += (_, _) => ApplyEffectScopeFilter();
        _effectsCountLabel = new Label { Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft };
        _effectsGrid = new PowerEffectsGrid { Dock = DockStyle.Fill, Margin = Padding.Empty };
        _effectsPage.Controls.Add(_effectsScopeBar, 0, 0);
        _effectsPage.Controls.Add(_effectsCountLabel, 0, 1);
        _effectsPage.Controls.Add(_effectsGrid, 0, 2);

        _totalsScrollPanel = CreateScrollPanel();
        _totalsStackHost = CreateStack(_totalsScrollPanel);
        _totalsContext = new MidsTotalsContextStrip { AccessibleName = "Pet totals context" };
        _previewContext = new Label { UseMnemonic = false };
        _defenseBarListLeft = new MidsTotalsBarList { Palette = MidsTotalsBarList.FillPalette.Defense };
        _defenseBarListRight = new MidsTotalsBarList { Palette = MidsTotalsBarList.FillPalette.Defense };
        _resistanceBarListLeft = new MidsTotalsBarList { Palette = MidsTotalsBarList.FillPalette.Resistance };
        _resistanceBarListRight = new MidsTotalsBarList { Palette = MidsTotalsBarList.FillPalette.Resistance };
        _defenseListsHost = new MidsTotalsDualColumnHost(_defenseBarListLeft, _defenseBarListRight);
        _resistanceListsHost = new MidsTotalsDualColumnHost(_resistanceBarListLeft, _resistanceBarListRight);
        _defenseSection = new MidsTotalsSectionPanel
        {
            Title = "DEFENSE", TitleIcon = MidsTotalsGlyph.SectionDefense, ContentControl = _defenseListsHost
        };
        _resistanceSection = new MidsTotalsSectionPanel
        {
            Title = "RESISTANCE", TitleIcon = MidsTotalsGlyph.SectionResistance, ContentControl = _resistanceListsHost
        };
        _coreMiscGrid = new MidsTotalsValueGrid();
        _moreTotals = new MidsTotalsDisclosurePanel { ContentControl = _coreMiscGrid };
        _moreTotals.ExpandedChanged += (_, _) => RefreshResponsiveLayout();
        _totalsStackHost.Controls.AddRange([_totalsContext, _previewContext, _defenseSection, _resistanceSection, _moreTotals]);

        _bonusesScrollPanel = CreateScrollPanel();
        _bonusesView = new PetActorBonusesView { Margin = Padding.Empty };
        _bonusesScrollPanel.ContentPanel.Controls.Add(_bonusesView);
        _pageHost.Controls.AddRange([_bonusesScrollPanel, _totalsScrollPanel, _effectsPage, _infoScrollPanel]);
        _rootLayout.Controls.Add(_tabStrip, 0, 0);
        _rootLayout.Controls.Add(_powerIdentity, 0, 1);
        _rootLayout.Controls.Add(_pageHost, 0, 2);
        Controls.Add(_rootLayout);
        foreach (var scroll in new[] { _infoScrollPanel, _totalsScrollPanel, _bonusesScrollPanel })
        {
            scroll.AvailableClientWidthChanged += (_, _) => RefreshResponsiveLayout();
        }
        SizeChanged += (_, _) => RefreshResponsiveLayout();
        ThemeManager.ThemeChanged += ApplyTheme;
        Clear();
        ApplyUiScale(1f);
        if (IsInDesignMode) SetDesignTimeSample();
    }

    private static MidsVScrollPanel CreateScrollPanel() => new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private static Panel CreateStack(MidsVScrollPanel scroll)
    {
        var stack = new Panel { Margin = Padding.Empty, Padding = Padding.Empty };
        scroll.ContentPanel.Controls.Add(stack);
        return stack;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= ApplyTheme;
        base.Dispose(disposing);
    }

    public void Clear()
    {
        _snapshot = null;
        _basePower = _enhancedPower = null;
        _selectedPowerIndex = -1;
        _designSample = false;
        _descriptionExpanded = false;
        _hasDescription = false;
        _effectPresentations = [];
        _statsGrid.Clear();
        _outcomeDisplay.Clear();
        _effectsGrid.Clear();
        _effectsCountLabel.Text = string.Empty;
        _descriptionLabel.Text = "Select a pet power to inspect its details.";
        _descriptionToggle.Visible = false;
        _descriptionLabel.Visible = true;
        _bonusesView.Clear();
        PopulateTotals();
        RefreshActiveTabContent();
    }

    public void SetSnapshot(PetActorSnapshot? snapshot, int selectedPowerIndex)
    {
        if (snapshot == null) { Clear(); return; }
        _designSample = false;
        var previousPowerName = _basePower?.FullName;
        _snapshot = snapshot;
        _basePower = _enhancedPower = null;
        _selectedPowerIndex = selectedPowerIndex;
        if (selectedPowerIndex >= 0 && selectedPowerIndex < snapshot.ResolvedPowers.Count &&
            selectedPowerIndex < snapshot.BasePowers.Count && selectedPowerIndex < snapshot.BuffedPowers.Count)
        {
            _basePower = snapshot.BasePowers[selectedPowerIndex];
            _enhancedPower = snapshot.BuffedPowers[selectedPowerIndex];
        }
        if (!string.Equals(previousPowerName, _basePower?.FullName, StringComparison.OrdinalIgnoreCase))
            _descriptionExpanded = false;
        RefreshActiveTabContent();
        if (!_descriptionExpanded) _infoScrollPanel.ScrollToTop();
    }

    public void SetBonusEntries(IReadOnlyList<PetAppliedBonusEntry> entries)
    {
        _bonusesView.SetEntries(entries);
        RefreshResponsiveLayout();
    }

    private void SelectTab(DetailTab tab)
    {
        _activeTab = tab;
        RefreshActiveTabContent();
        if (tab == DetailTab.Bonuses) BonusesTabActivated?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshActiveTabContent()
    {
        foreach (var (tab, button) in _tabButtons) button.Selected = tab == _activeTab;
        _infoScrollPanel.Visible = _activeTab == DetailTab.Info;
        _effectsPage.Visible = _activeTab == DetailTab.Effects;
        _totalsScrollPanel.Visible = _activeTab == DetailTab.Totals;
        _bonusesScrollPanel.Visible = _activeTab == DetailTab.Bonuses;
        _powerIdentity.Visible = _activeTab is DetailTab.Info or DetailTab.Effects;
        _powerIdentity.ShowMetadata = _activeTab == DetailTab.Info;
        _powerIdentity.Power = _basePower;
        _powerIdentity.TitleText = _basePower?.DisplayName ?? "No power selected";
        _powerIdentity.MetadataText = NormalizeMarkupText(_basePower?.DescShort);
        if (!_designSample)
        {
            switch (_activeTab)
            {
                case DetailTab.Info: PopulateInfo(); break;
                case DetailTab.Effects:
                    _effectPresentations = _basePower == null ? [] :
                        PowerEffectPresentationBuilder.Build(_basePower, _enhancedPower ?? _basePower);
                    ApplyEffectScopeFilter();
                    break;
                case DetailTab.Totals: PopulateTotals(); break;
                case DetailTab.Bonuses: _bonusesView.SetEntries(_snapshot?.AppliedBonusEntries ?? []); break;
            }
        }
        ApplyTheme();
        RefreshResponsiveLayout();
    }

    private void PopulateInfo()
    {
        if (_basePower == null)
        {
            _descriptionLabel.Text = _snapshot == null ? "Select a pet power to inspect its details." : "No power selected.";
            _hasDescription = false;
            _descriptionToggle.Visible = false;
            _descriptionLabel.Visible = true;
            _statsGrid.Clear();
            _outcomeDisplay.Clear();
            return;
        }
        var enhanced = _enhancedPower ?? _basePower;
        _descriptionLabel.Text = string.Join(Environment.NewLine + Environment.NewLine,
            new[] { NormalizeMarkupText(_basePower.DescLongFormatted), BuildSharedRechargeInfoSummary(_basePower) }
                .Where(text => !string.IsNullOrWhiteSpace(text)).Distinct());
        _hasDescription = !string.IsNullOrWhiteSpace(_descriptionLabel.Text);
        _descriptionToggle.Visible = _hasDescription;
        UpdateDescriptionDisclosure();
        // The index is local to the actor; SourceHistoryIndex can belong to the owner's summon power.
        var calculation = _snapshot?.CalculationSnapshot;
        _statsGrid.SetRows(PowerCanonicalStats.BuildInfoRows(_basePower, enhanced,
            calculation?.Contributions, _selectedPowerIndex));
        var powerCalculation = calculation?.PowerSnapshots.ElementAtOrDefault(_selectedPowerIndex);
        // Do not expose player slot/proc editing on a pet's resolved power.
        var presentation = PowerOutcomePresentationBuilder.Build(_basePower, enhanced, powerCalculation, null);
        _outcomeDisplay.Presentation = presentation with
        {
            // Self status modifiers should not displace a pet's damage/buff outcome.
            Outcomes = presentation.Outcomes
                .OrderBy(outcome => outcome.Kind == PowerOutcomeKind.Control &&
                    outcome.RecipientText.Equals("Self", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .Select(outcome => outcome with { CanOpenPetView = false }).ToArray()
        };
    }

    private void UpdateDescriptionDisclosure()
    {
        _descriptionToggle.Text = _descriptionExpanded ? "▾ Power description" : "▸ Power description";
        _descriptionLabel.Visible = !_hasDescription || _descriptionExpanded;
    }

    private void ApplyEffectScopeFilter()
    {
        _effectsGrid.SetPresentations(_effectPresentations, _effectsScopeBar.SelectedScope);
        var count = _effectsGrid.Groups.Count;
        _effectsCountLabel.Text = (count == 1 ? "1 grouped effect" : $"{count} grouped effects") + " · Self = selected pet";
    }

    private void PopulateTotals()
    {
        var snapshot = _snapshot;
        if (snapshot?.Totals == null)
        {
            foreach (var list in BarLists) list.SetMetrics([]);
            _coreMiscGrid.SetMetrics([]);
            _totalsContext.ContextText = "Cumulative Totals · Per pet";
            _totalsContext.ArchetypeText = string.Empty;
            _previewContext.Text = string.Empty;
            _defenseSection.MetaText = _resistanceSection.MetaText = string.Empty;
            return;
        }
        var totals = snapshot.Totals;
        var cap = PetActorTotalsPresentation.ResistanceCap(totals.ClassName);
        _totalsContext.ContextText = "Cumulative Totals · Per pet";
        _totalsContext.ArchetypeText = snapshot.RosterItem.EntityDisplayName;
        var upgrades = snapshot.AvailableUpgrades.Where(upgrade => snapshot.PreviewState.IsUpgradeApplied(upgrade.UpgradePowerFullName))
            .Select(upgrade => upgrade.UpgradePowerDisplayName).ToArray();
        var buffs = snapshot.AvailableSelfClickBuffs.Where(power => snapshot.PreviewState.IsPetClickBuffIncluded(power.Power.FullName))
            .Select(power => power.Power.DisplayName).ToArray();
        var excludedPowers = snapshot.ResolvedPowers.Where(power => power.VisibleInGrid && power.IncludeInTotalsByDefault &&
                !PetActorPowerResolver.ShouldIncludeInTotals(power, snapshot.PreviewState))
            .Select(power => power.Power.DisplayName).ToArray();
        _previewContext.Text = string.Join(" · ", new[]
        {
            snapshot.PreviewState.InRange ? "In range of owner" : "Out of range of owner",
            upgrades.Length > 0 ? $"Upgrades: {string.Join(", ", upgrades)}" : "No applied upgrades",
            buffs.Length > 0 ? $"Included buffs: {string.Join(", ", buffs)}" : "No click buffs included",
            excludedPowers.Length > 0 ? $"Excluded powers: {string.Join(", ", excludedPowers)}" : null
        }.Where(text => !string.IsNullOrEmpty(text)));
        _defenseSection.MetaText = "softcap: 45%";
        _resistanceSection.MetaText = $"cap: {DisplayValueFormatter.FormatNumber(cap)}%";
        _defenseBarListLeft.SetMetrics(BuildBars([Enums.eDamage.Smashing, Enums.eDamage.Lethal, Enums.eDamage.Energy,
            Enums.eDamage.Negative, Enums.eDamage.Toxic, Enums.eDamage.Psionic], true));
        _defenseBarListRight.SetMetrics(BuildBars([Enums.eDamage.Fire, Enums.eDamage.Cold, Enums.eDamage.Melee,
            Enums.eDamage.Ranged, Enums.eDamage.AoE], true));
        _resistanceBarListLeft.SetMetrics(BuildBars([Enums.eDamage.Smashing, Enums.eDamage.Lethal,
            Enums.eDamage.Energy, Enums.eDamage.Negative], false));
        _resistanceBarListRight.SetMetrics(BuildBars([Enums.eDamage.Fire, Enums.eDamage.Cold,
            Enums.eDamage.Toxic, Enums.eDamage.Psionic], false));
        _coreMiscGrid.SetMetrics(PetActorTotalsPresentation.BuildMoreTotals(snapshot, CurrentTheme));

        IEnumerable<TotalsBarMetric> BuildBars(Enums.eDamage[] damageTypes, bool defense)
        {
            foreach (var type in damageTypes)
            {
                if (defense && type == Enums.eDamage.Toxic && !DatabaseAPI.RealmUsesToxicDef()) continue;
                var value = defense ? totals.DisplayStats.Defense((int)type) : totals.DisplayStats.DamageResistance((int)type, false);
                var uncapped = defense ? value : totals.DisplayStats.DamageResistance((int)type, true);
                var (icon, color) = GetDamageIcon(type, defense);
                var label = type.ToString();
                var text = DisplayValueFormatter.FormatPercentValue(value) + "%";
                var tip = defense ? $"{text} {label} defense." :
                    $"{DisplayValueFormatter.FormatPercentValue(uncapped)}% {label} resistance. Pet class cap: {cap:0.#}%.";
                yield return new TotalsBarMetric(label, text, Math.Max(0, value), defense ? 45 : cap, tip, icon, color);
            }
        }
    }

    private IEnumerable<MidsTotalsBarList> BarLists =>
        [_defenseBarListLeft, _defenseBarListRight, _resistanceBarListLeft, _resistanceBarListRight];

    private void ApplyTheme()
    {
        if (IsDisposed) return;
        var theme = CurrentTheme;
        BackColor = theme.Background;
        ForeColor = theme.Text;
        foreach (var panel in new Control[] { _rootLayout, _tabStrip, _pageHost, _infoScrollPanel, _infoStackHost,
            _totalsScrollPanel, _totalsStackHost, _bonusesScrollPanel, _effectsPage, _effectsGrid })
            panel.BackColor = theme.Background;
        _descriptionLabel.ForeColor = theme.Text;
        _descriptionToggle.BackColor = theme.Background;
        _descriptionToggle.ForeColor = theme.Accent;
        _descriptionDivider.BackColor = theme.GridRowLine;
        _effectsCountLabel.ForeColor = _previewContext.ForeColor = theme.Muted;
        _defenseSection.TitleColor = _defenseSection.TitleIconColor = DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Defense, theme);
        _resistanceSection.TitleColor = _resistanceSection.TitleIconColor = DataViewSemanticColors.Resolve(DataViewSemanticColorRole.Resistance, theme);
        _defenseSection.MetaColor = _resistanceSection.MetaColor = theme.Muted;
        if (_snapshot != null && _activeTab == DetailTab.Totals)
            _coreMiscGrid.SetMetrics(PetActorTotalsPresentation.BuildMoreTotals(_snapshot, theme));
        Invalidate(true);
    }

    public void ApplyUiScale(float scale)
    {
        _uiScale = Math.Clamp(scale, MinimumResponsiveUiScale, 1.25f);
        foreach (var (tab, button) in _tabButtons)
        {
            button.UiScale = _uiScale;
            button.Margin = new Padding(0, 0, tab == DetailTab.Bonuses ? 0 : ScalePx(8), ScalePx(5));
        }
        // These controls own their internal font scaling. Never recursively scale their child fonts.
        _defenseSection.UiScale = _resistanceSection.UiScale = _uiScale;
        _defenseListsHost.UiScale = _resistanceListsHost.UiScale = _uiScale;
        _totalsContext.UiScale = _moreTotals.UiScale = _coreMiscGrid.UiScale = _bonusesView.UiScale = _uiScale;
        foreach (var control in new Control[] { _powerIdentity, _descriptionToggle, _descriptionLabel, _statsGrid, _outcomeDisplay,
            _effectsScopeBar, _effectsCountLabel, _effectsGrid, _previewContext })
        {
            if (Math.Abs(control.Font.SizeInPoints - 9f * _uiScale) > 0.01f)
                control.Font = new Font("Segoe UI", 9f * _uiScale);
        }
        _statsGrid.HeaderHeight = 0;
        _statsGrid.RowHeight = ScalePx(24);
        _effectsGrid.HeaderHeight = ScalePx(28);
        _effectsGrid.RowHeight = ScalePx(28);
        _effectsGrid.GroupHeaderHeight = ScalePx(30);
        _effectsPage.RowStyles[0].Height = ScalePx(38);
        _effectsPage.RowStyles[1].Height = ScalePx(24);
        RefreshResponsiveLayout();
    }

    public void RefreshResponsiveLayout()
    {
        if (_layingOut || _bonusesView == null || IsDisposed) return;
        _layingOut = true;
        try
        {
            _rootLayout.RowStyles[0].Height = ScalePx(40);
            _rootLayout.RowStyles[1].Height = _activeTab == DetailTab.Info ? ScalePx(55) :
                _activeTab == DetailTab.Effects ? ScalePx(42) : 0;
            var inset = ScalePx(10);
            var gap = ScalePx(8);
            var infoWidth = Math.Max(1, _infoScrollPanel.AvailableClientWidth - inset * 2);
            var mode = DataViewResponsiveLayout.Select(infoWidth, DeviceDpi / 96f * _uiScale, _outcomeDisplay.LayoutMode);
            _outcomeDisplay.LayoutMode = mode;
            _effectsGrid.BalancedColumns = mode == DataViewLayoutMode.Wide;
            var y = ScalePx(4);
            var descHeight = string.IsNullOrWhiteSpace(_descriptionLabel.Text) ? 0 : TextRenderer.MeasureText(
                _descriptionLabel.Text, _descriptionLabel.Font, new Size(infoWidth, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + ScalePx(4);
            if (_hasDescription)
            {
                Place(_descriptionToggle, infoWidth, inset, ref y, 0, ScalePx(22));
                Place(_descriptionLabel, infoWidth, inset, ref y, _descriptionExpanded ? ScalePx(4) : 0,
                    _descriptionExpanded ? descHeight : 0);
                Place(_descriptionDivider, infoWidth, inset, ref y, ScalePx(4), ScalePx(1));
            }
            else
            {
                Place(_descriptionLabel, infoWidth, inset, ref y, gap, descHeight);
                _descriptionDivider.SetBounds(inset, y, infoWidth, 0);
            }
            Place(_statsGrid, infoWidth, inset, ref y, gap,
                _statsGrid.Rows.Count == 0 ? 0 : _statsGrid.GetPreferredSize(new Size(infoWidth, 0)).Height);
            Place(_outcomeDisplay, infoWidth, inset, ref y, 0, _outcomeDisplay.GetPreferredHeight(infoWidth));
            _infoStackHost.SetBounds(0, 0, _infoScrollPanel.AvailableClientWidth, y + inset);
            _infoScrollPanel.RecalculateLayout();

            var width = Math.Max(1, _totalsScrollPanel.AvailableClientWidth - inset * 2);
            y = ScalePx(4);
            Place(_totalsContext, width, inset, ref y, gap);
            var previewHeight = string.IsNullOrWhiteSpace(_previewContext.Text) ? 0 : TextRenderer.MeasureText(
                _previewContext.Text, _previewContext.Font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + ScalePx(4);
            Place(_previewContext, width, inset, ref y, gap, previewHeight);
            LayoutPrimaryTotals(width, inset, ref y, gap, mode);
            Place(_moreTotals, width, inset, ref y, gap);
            _totalsStackHost.SetBounds(0, 0, _totalsScrollPanel.AvailableClientWidth, y + inset);
            _totalsScrollPanel.RecalculateLayout();
            width = Math.Max(1, _bonusesScrollPanel.AvailableClientWidth - ScalePx(8));
            _bonusesView.SetBounds(ScalePx(4), ScalePx(4), width, _bonusesView.GetPreferredSize(new Size(width, 0)).Height);
            _bonusesScrollPanel.RecalculateLayout();
        }
        finally { _layingOut = false; }
    }

    private static void Place(Control control, int width, int left, ref int y, int gap, int? height = null)
    {
        var preferredHeight = height ?? control.GetPreferredSize(new Size(width, 0)).Height;
        control.SetBounds(left, y, width, preferredHeight);
        y += preferredHeight > 0 ? preferredHeight + gap : 0;
    }

    private void LayoutPrimaryTotals(int width, int inset, ref int y, int gap, DataViewLayoutMode mode)
    {
        var lists = BarLists.ToArray();
        var labelWidth = lists.Max(list => list.MeasureDesiredLabelWidth());
        var valueWidth = lists.Max(list => list.MeasureDesiredValueWidth());
        foreach (var list in lists)
        {
            list.SharedLabelWidth = labelWidth;
            list.SharedValueWidth = valueWidth;
            list.RowHeightLogical = mode == DataViewLayoutMode.Narrow ? 24 : 32;
        }
        var sideBySide = mode == DataViewLayoutMode.Wide && width >= ScalePx(600);
        var sectionWidth = sideBySide ? (width - gap) / 2 : width;
        var available = Math.Min(_defenseSection.GetContentWidth(sectionWidth), _resistanceSection.GetContentWidth(sectionWidth));
        var required = Math.Max(_defenseListsHost.MeasureMinimumTwoColumnWidth(), _resistanceListsHost.MeasureMinimumTwoColumnWidth());
        _defenseListsHost.UseTwoColumns = _resistanceListsHost.UseTwoColumns = mode != DataViewLayoutMode.Narrow && available >= required;
        _defenseSection.MinimumContentHeight = _resistanceSection.MinimumContentHeight = 0;
        if (sideBySide)
        {
            var contentHeight = Math.Max(_defenseListsHost.GetPreferredSize(new Size(available, 0)).Height,
                _resistanceListsHost.GetPreferredSize(new Size(available, 0)).Height);
            _defenseSection.MinimumContentHeight = _resistanceSection.MinimumContentHeight = contentHeight;
            var rowY = y;
            Place(_defenseSection, sectionWidth, inset, ref y, gap);
            var rightY = rowY;
            Place(_resistanceSection, sectionWidth, inset + sectionWidth + gap, ref rightY, gap);
            y = Math.Max(y, rightY);
        }
        else
        {
            Place(_defenseSection, width, inset, ref y, gap);
            Place(_resistanceSection, width, inset, ref y, gap);
        }
    }

    private int ScalePx(int value) => Math.Max(1, (int)Math.Round(value * _uiScale));

    public void SetDesignTimeSample()
    {
        _designSample = true;
        _powerIdentity.TitleText = "Vicious Bite";
        _powerIdentity.MetadataText = "Howler Wolf · Melee · Lethal damage";
        _descriptionLabel.Text = "The wolf viciously bites its target, dealing lethal damage.";
        _descriptionExpanded = false;
        _hasDescription = true;
        _descriptionToggle.Visible = true;
        UpdateDescriptionDisclosure();
        _statsGrid.SetRows([new PowerStatsGrid.Row("Recharge", 4, 4, "s", false),
            new PowerStatsGrid.Row("End Cost", 5.2, 5.2, "End", false), new PowerStatsGrid.Row("Cast Time", 0.79, 0.79, "s", false)]);
        _outcomeDisplay.Presentation = new PowerOutcomeGroup(
        [
            new PowerOutcomePresentation(
                PowerOutcomeKind.Damage, "DAMAGE", "42.0", "Expected / Activation", "Target",
                32, 32, 42, 0, "DAMAGE COMPOSITION", ["Lethal"], "", "", [], [], "Lethal damage per activation."),
            new PowerOutcomePresentation(
                PowerOutcomeKind.Support, "TO HIT DEBUFF", "6.1", "%", "Target",
                6.1, 6.1, 6.1, 0, "", [], "", "6 s", [], [], "To Hit Debuff for 6 seconds.")
        ], false, false);
        RefreshResponsiveLayout();
    }

    private static string NormalizeMarkupText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var normalized = text.Replace("\0", string.Empty);
        normalized = Regex.Replace(normalized, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        normalized = Regex.Replace(normalized, @"</p\s*>", "\n\n", RegexOptions.IgnoreCase);
        normalized = Regex.Replace(normalized, @"<p\s*>", string.Empty, RegexOptions.IgnoreCase);
        normalized = Regex.Replace(normalized, @"<li\s*>", "• ", RegexOptions.IgnoreCase);
        normalized = Regex.Replace(normalized, @"</li\s*>", "\n", RegexOptions.IgnoreCase);
        normalized = Regex.Replace(normalized, @"<[^>]+>", string.Empty, RegexOptions.IgnoreCase);
        normalized = WebUtility.HtmlDecode(normalized);
        normalized = normalized.Replace("\u00E2\u20AC\u00A2 ", "- ");
        normalized = normalized.Replace("\u00C3\u00A2\u00E2\u201A\u00AC\u00C2\u00A2 ", "- ");
        normalized = normalized.Replace("â€¢ ", "- ");
        normalized = normalized.Replace("\r\n", "\n").Replace('\r', '\n');
        normalized = Regex.Replace(normalized, @"[ \t]+\n", "\n");
        normalized = Regex.Replace(normalized, @"[ \t]{2,}", " ");
        normalized = Regex.Replace(normalized, @"\n{3,}", "\n\n");
        return normalized.Replace("\n", Environment.NewLine).Trim();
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
            : $"Shared Recharge Group{(groups.Length == 1 ? string.Empty : "s")}: {string.Join(", ", groups.Select(group => group.Replace('_', ' ').Trim()))}";
    }

    private static string FormatTokenizedName(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Replace('_', ' ').Trim();
    }

    private static (MidsTotalsGlyph icon, Color color) GetDamageIcon(Enums.eDamage damage, bool defense)
    {
        return damage switch
        {
            Enums.eDamage.Smashing => (MidsTotalsGlyph.DamageSmashing, Color.FromArgb(184, 154, 255)),
            Enums.eDamage.Lethal => (MidsTotalsGlyph.DamageLethal, Color.FromArgb(234, 234, 234)),
            Enums.eDamage.Fire => (MidsTotalsGlyph.DamageFire, Color.FromArgb(255, 118, 77)),
            Enums.eDamage.Cold => (MidsTotalsGlyph.DamageCold, Color.FromArgb(170, 230, 255)),
            Enums.eDamage.Energy => (MidsTotalsGlyph.DamageEnergy, Color.FromArgb(170, 205, 255)),
            Enums.eDamage.Negative => (MidsTotalsGlyph.DamageNegative, Color.FromArgb(196, 136, 255)),
            Enums.eDamage.Toxic => (MidsTotalsGlyph.DamageToxic, Color.FromArgb(170, 245, 112)),
            Enums.eDamage.Psionic => (MidsTotalsGlyph.DamagePsionic, Color.FromArgb(176, 132, 255)),
            Enums.eDamage.Melee => (MidsTotalsGlyph.DamageMelee, Color.FromArgb(225, 208, 190)),
            Enums.eDamage.Ranged => (MidsTotalsGlyph.DamageRanged, Color.FromArgb(205, 175, 255)),
            Enums.eDamage.AoE => (MidsTotalsGlyph.DamageAoE, Color.FromArgb(255, 160, 112)),
            _ => (defense ? MidsTotalsGlyph.SectionDefense : MidsTotalsGlyph.SectionResistance, Color.FromArgb(190, 200, 255))
        };
    }

    private DataViewTheme CurrentTheme => DesignMode
        ? ThemeManager.DesignTime.DataView
        : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    private bool IsInDesignMode =>
        DesignMode ||
        LicenseManager.UsageMode == LicenseUsageMode.Designtime ||
        AppDomain.CurrentDomain.FriendlyName.Contains("devenv", StringComparison.OrdinalIgnoreCase) ||
        AppDomain.CurrentDomain.FriendlyName.Contains("designtoolsserver", StringComparison.OrdinalIgnoreCase) ||
        Process.GetCurrentProcess().ProcessName.Contains("devenv", StringComparison.OrdinalIgnoreCase) ||
        Process.GetCurrentProcess().ProcessName.Contains("designtoolsserver", StringComparison.OrdinalIgnoreCase) ||
        Process.GetCurrentProcess().ProcessName.Contains("xdesproc", StringComparison.OrdinalIgnoreCase);

    private sealed class PetActorTabButton : Control
    {
        private bool _selected;
        private float _uiScale = 1f;

        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value)
                {
                    return;
                }

                _selected = value;
                Invalidate();
            }
        }

        public float UiScale
        {
            get => _uiScale;
            set
            {
                var clamped = Math.Clamp(value, 0.82f, 1.25f);
                if (Math.Abs(_uiScale - clamped) < 0.01f)
                {
                    return;
                }

                _uiScale = clamped;
                Invalidate();
            }
        }

        public PetActorTabButton()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint |
                ControlStyles.SupportsTransparentBackColor,
                true);

            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var theme = CurrentTheme;
            var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedRect(bounds, ScalePx(8));
            using var fillBrush = new LinearGradientBrush(
                bounds,
                _selected ? theme.HeaderTop : theme.GridHeaderTop,
                _selected ? theme.HeaderBottom : theme.Card,
                LinearGradientMode.Vertical);
            using var borderPen = new Pen(_selected ? theme.Accent : theme.Border, _selected ? 1.6f : 1f);
            e.Graphics.FillPath(fillBrush, path);
            e.Graphics.DrawPath(borderPen, path);

            using var font = new Font("Segoe UI", Math.Max(7f, 10f * _uiScale), FontStyle.Bold);
            TextRenderer.DrawText(
                e.Graphics,
                Text,
                font,
                bounds,
                _selected ? theme.ValueText : theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        private DataViewTheme CurrentTheme => DesignMode
            ? ThemeManager.DesignTime.DataView
            : ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

        private int ScalePx(int value)
            => Math.Max(1, (int)Math.Round(value * _uiScale));
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        radius = Math.Max(2, radius);
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
