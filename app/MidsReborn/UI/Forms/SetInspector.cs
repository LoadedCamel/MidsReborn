using System.Globalization;
using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;
using static Mids_Reborn.Core.EnhancementSet;
using static Mids_Reborn.Core.Enums;

namespace Mids_Reborn.UI.Forms
{
    public partial class SetInspector : Form
    {
        protected override void WndProc(ref Message message)
        {
            if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
        }

        private static readonly ePowerSetType[] SlottingPowerSetTypes =
        [
            ePowerSetType.Primary,
            ePowerSetType.Secondary,
            ePowerSetType.Pool,
            ePowerSetType.Ancillary,
            ePowerSetType.Inherent
        ];

        private static List<EnhancementSet> EnhancementSetList => DatabaseAPI.Database.EnhancementSets;

        private readonly List<ResolvedSetBonusEntry> _bonusIndex = [];
        private List<SetInspectorResult> _setResults = [];
        private SetInspectorResult? _selectedResult;
        private EnhancementSet? _selectedSet;

        private List<IPower>? _baseFilteredPowers;
        private bool _suppressFilterEvents;
        private bool _suppressArchetypeEvents;
        private bool _suppressPowerEvents;
        private readonly MidsDropDownList cbPower = new() { Name = "cbPower", DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Dictionary<(int SetIndex, int ArchetypeIndex, SetVariantKind? Variant), List<IPower>> _eligiblePowerCache = [];
        private FlowLayoutPanel? _filterRail;
        private MidsVScrollPanel? _filterScroll;
        private FlowLayoutPanel? _eligiblePowerGrid;
        private MidsVScrollPanel? _eligiblePowerScroll;
        private (int SetIndex, int ArchetypeIndex, SetVariantKind? Variant)? _renderedEligibleSignature;
        private Label? _matchingCount;
        private Label? _matchQuery;
        private TableLayoutPanel? _matchQueryRow;
        private MidsSettingsButton? _clearPowerFilter;
        private Label? _eligiblePowerHeading;
        private Control? _typeField;
        private Control? _strengthField;

        public SetInspector(Form parent)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            InitializeComponent();
            InitializeToolLayout();

            Owner = parent;
            ConfigureDropDowns();
            ApplyTheme();
            if (!DesignMode)
            {
                ThemeManager.ThemeChanged += OnThemeChanged;
            }

            Load += OnLoad;
        }

        private void OnLoad(object? sender, EventArgs e)
        {
            CenterToParent();
            ApplyTheme();
            ApplyWindowChrome();
            LayoutControls();
            setImageList ??= new ImageList
            {
                ImageSize = new Size(1, 68),
                ColorDepth = ColorDepth.Depth32Bit
            };

            BuildBonusIndex();
            AssignFilterDropDowns();
            AssignArchetypes();
            AssignSets();
            RenderEligiblePowers();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!IsDisposed && IsHandleCreated)
            {
                LayoutControls();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyWindowChrome();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (!DesignMode)
            {
                ThemeManager.ThemeChanged -= OnThemeChanged;
            }

            base.OnFormClosed(e);
        }

        private ApplicationTheme CurrentAppTheme => DesignMode
            ? ThemeManager.DesignTime
            : ThemeManager.CurrentTheme ?? ThemeManager.DesignTime;

        private void ConfigureDropDowns()
        {
            foreach (var dropDown in new MidsDropDownList[] { cbEffect, cbEffectType, cbEffectStr, cbPvMode, cbVariant, cbPower })
            {
                dropDown.IconSize = 8;
                dropDown.ItemHeight = 23;
                dropDown.MaxDropDownItems = 12;
                dropDown.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            }

            cbArchetype.IconSize = 20;
            cbArchetype.ItemHeight = 26;
            cbArchetype.MaxDropDownItems = 12;
            cbArchetype.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            cbArchetype.IconProvider = ResolveArchetypeIcon;
            cbPower.IconSize = 20;
            cbPower.ItemHeight = 26;
            cbPower.IconProvider = item => item is PowerChoice choice && choice.Power != null
                ? AssetManager.GetPowerImage(choice.Power).Bitmap
                : null;
            cbPower.SelectedIndexChanged += CbPower_SelectedIndexChanged;
        }

        private Bitmap? ResolveArchetypeIcon(object item)
        {
            if (item is not Archetype archetype)
            {
                return null;
            }

            var index = ResolveArchetypeIconIndex(archetype);
            if (index < 0)
            {
                return null;
            }

            AssetManager.Archetypes.TryGetValue(index, out var icon);
            return icon?.Bitmap;
        }

        private static int ResolveArchetypeIconIndex(Archetype archetype)
        {
            if (archetype.Idx >= 0 && archetype.Idx < DatabaseAPI.Database.Classes.Length)
            {
                return archetype.Idx;
            }

            return Array.FindIndex(
                DatabaseAPI.Database.Classes,
                cls => cls != null &&
                       string.Equals(cls.ClassName, archetype.ClassName, StringComparison.OrdinalIgnoreCase));
        }

        private void ApplyTheme()
        {
            ThemeManager.ApplyToolColors(this);
            var appTheme = CurrentAppTheme;
            var theme = appTheme.DataView;

            BackColor = ResolveColor(theme.Background, Color.Black);
            ForeColor = ResolveColor(theme.Text, Color.WhiteSmoke);
            foreach (var heading in Controls.Find("inspectorRailHeading", true))
                heading.ForeColor = Blend(theme.TabActiveTop, theme.Text, 0.55f);
            foreach (var caption in Controls.Find("inspectorRailCaption", true))
                caption.ForeColor = theme.Accent;
            foreach (var note in Controls.Find("inspectorRailNote", true))
                note.ForeColor = theme.Muted;
            ApplyListTheme(alvSets, theme);
            enhSetInfo1.ApplyTheme(theme);
            UpdateEligiblePowerCardSelection();

            cbEffect.Invalidate();
            cbEffectType.Invalidate();
            cbEffectStr.Invalidate();
            cbPvMode.Invalidate();
            cbVariant.Invalidate();
            cbArchetype.Invalidate();
            cbPower.Invalidate();
            ApplyWindowChrome();
        }

        private static void ApplyListTheme(Mids_Reborn.UI.Forms.Controls.AdvListView listView, DataViewTheme theme)
        {
            listView.UseAppTheme = true;
            listView.BackColor = ResolveColor(theme.GridRowEven, theme.Card);
            listView.ForeColor = ResolveColor(theme.Text, Color.WhiteSmoke);
            listView.RefreshTheme();
        }

        private void ApplyWindowChrome()
        {
            if (!IsHandleCreated)
            {
                return;
            }

            var theme = CurrentAppTheme.DataView;
            var captionColor = Blend(ResolveColor(theme.HeaderBottom, Color.Black), ResolveColor(theme.Background, Color.Black), 0.28f);
            WinApi.SetDarkMode(Handle, true);
            WinApi.SetWindowCornerPreference(Handle, WinApi.CornerPreference.RoundSmall);
            WinApi.StylizeWindow(
                Handle,
                borderColor: CurrentAppTheme.Settings!.Accent,
                captionColor: captionColor,
                textColor: ResolveColor(theme.Text, Color.WhiteSmoke));
        }

        private void InitializeToolLayout()
        {
            SuspendLayout();
            Controls.Clear();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            Font = new Font("Segoe UI", 10);
            ClientSize = new Size(1280, 810);
            MinimumSize = new Size(1100, 650);
            KeyPreview = true;
            Icon = MRBResourceLib.Resources.MRB_Icon_Concept;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 3 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 91));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            header.Controls.Add(ThemeManager.ToolHeading("Set Inspector", "Find bonuses and see where a set can slot"), 0, 0);
            var onTop = new CheckBox { Text = "Keep on top", AutoSize = true, Anchor = AnchorStyles.Right };
            onTop.CheckedChanged += (_, _) => TopMost = onTop.Checked;
            header.Controls.Add(onTop, 1, 0);
            var contextBand = new MidsCardPanel { Name = "inspectorContextBand", Dock = DockStyle.Fill, CornerRadius = 2, Margin = new Padding(0, 0, 0, 2), Padding = new Padding(8, 2, 8, 2) };
            contextBand.Controls.Add(new Label { Name = "inspectorBuildContext", Text = "Current build  ·  " + ThemeManager.ToolBuildContext(), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Font = new Font("Segoe UI", 9.5f) });
            header.Controls.Add(contextBand, 0, 1);
            header.SetColumnSpan(contextBand, 2);
            root.Controls.Add(header, 0, 0);
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 225));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 61));

            _filterScroll = new MidsVScrollPanel { Name = "inspectorFilterScroll", Dock = DockStyle.Fill, Margin = Padding.Empty };
            _filterRail = new FlowLayoutPanel { Name = "inspectorFilterRail", Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = false, Padding = new Padding(8), Margin = Padding.Empty };
            Control AddRailField(string caption, Control input)
            {
                var field = new Panel { Height = 55, Margin = new Padding(0, 0, 0, 5) };
                field.Controls.Add(new Label { Name = "inspectorRailCaption", Text = caption, Dock = DockStyle.Top, Height = 20, Font = new Font("Segoe UI", 9, FontStyle.Bold) });
                input.Dock = DockStyle.Bottom;
                field.Controls.Add(input);
                _filterRail.Controls.Add(field);
                return field;
            }

            void AddRailHeading(string caption)
            {
                _filterRail.Controls.Add(new Label { Name = "inspectorRailHeading", Text = caption, Height = 29, Margin = new Padding(0, 8, 0, 2), Font = new Font("Segoe UI", 8, FontStyle.Bold) });
            }

            AddRailHeading("BONUS TO FIND");
            AddRailField("Effect", cbEffect);
            _typeField = AddRailField("Type", cbEffectType);
            _strengthField = AddRailField("Strength", cbEffectStr);
            _typeField.Name = "inspectorTypeField";
            _strengthField.Name = "inspectorStrengthField";
            _typeField.Visible = false;
            _strengthField.Visible = false;
            AddRailHeading("WHERE IT CAN SLOT");
            AddRailField("Archetype", cbArchetype);
            AddRailField("Power", cbPower);
            AddRailHeading("CATALOG OPTIONS");
            AddRailField("Bonus mode", cbPvMode);
            AddRailField("Set variant", cbVariant);
            _filterRail.Controls.Add(new Label { Name = "inspectorRailNote", Text = "Catalog only · selecting a set does not slot it into the build.", Height = 44, Margin = new Padding(0, 16, 0, 0), Font = new Font("Segoe UI", 8.5f) });
            _filterScroll.ContentPanel.Controls.Add(_filterRail);
            _filterScroll.AvailableClientWidthChanged += (_, _) => ResizeFilterFields();
            body.Controls.Add(ThemeManager.ToolSection(_filterScroll), 0, 0);

            var results = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0, 0, 6, 0) };
            results.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            results.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            results.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            results.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var resultHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            resultHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            resultHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 85));
            resultHeader.Controls.Add(new Label { Text = "Matching sets", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            _matchingCount = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
            resultHeader.Controls.Add(_matchingCount, 1, 0);
            results.Controls.Add(ThemeManager.ToolSection(resultHeader), 0, 0);
            _matchQueryRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            _matchQueryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _matchQueryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
            _matchQueryRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _matchQuery = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(5, 0, 0, 0) };
            _clearPowerFilter = new MidsSettingsButton { Name = "clearPowerFilter", Text = "Clear", Dock = DockStyle.Fill, Visible = false, Padding = Padding.Empty };
            _clearPowerFilter.Click += (_, _) => cbPower.SelectedIndex = 0;
            _matchQueryRow.Controls.Add(_matchQuery, 0, 0);
            _matchQueryRow.Controls.Add(_clearPowerFilter, 1, 0);
            results.Controls.Add(_matchQueryRow, 0, 1);
            alvSets.Dock = DockStyle.Fill;
            alvSets.Columns.Clear();
            alvSets.Columns.Add("Set", 260);
            alvSets.HeaderStyle = ColumnHeaderStyle.None;
            setImageList.ImageSize = new Size(1, 68);
            results.Controls.Add(alvSets, 0, 2);
            body.Controls.Add(results, 1, 0);

            var inspection = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            inspection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            inspection.RowStyles.Add(new RowStyle(SizeType.Percent, 72));
            inspection.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
            enhSetInfo1.Dock = DockStyle.Fill;
            inspection.Controls.Add(enhSetInfo1, 0, 0);
            var eligible = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            eligible.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            eligible.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            eligible.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _eligiblePowerHeading = new Label { Text = "Eligible powers", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10, FontStyle.Bold) };
            eligible.Controls.Add(_eligiblePowerHeading, 0, 0);
            _eligiblePowerScroll = new MidsVScrollPanel { Name = "eligiblePowerScroll", Dock = DockStyle.Fill, Margin = Padding.Empty };
            _eligiblePowerGrid = new FlowLayoutPanel { Name = "eligiblePowerGrid", Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, AutoScroll = false, Margin = Padding.Empty };
            _eligiblePowerScroll.ContentPanel.Controls.Add(_eligiblePowerGrid);
            _eligiblePowerScroll.AvailableClientWidthChanged += (_, _) => ResizeEligiblePowerCards();
            eligible.Controls.Add(_eligiblePowerScroll, 0, 1);
            inspection.Controls.Add(ThemeManager.ToolSection(eligible), 0, 1);
            body.Controls.Add(inspection, 2, 0);
            root.Controls.Add(body, 0, 1);
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 8, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
            footer.Controls.Add(new Label { Text = "Catalog reference · no changes to the build", AutoSize = true, Anchor = AnchorStyles.Left });
            var close = new MidsSettingsButton { Name = "closeTool", Text = "Close", Dock = DockStyle.Fill };
            close.Click += (_, _) => Close();
            footer.Controls.Add(close, 1, 0);
            root.Controls.Add(ThemeManager.ToolFooter(footer), 0, 2);
            Controls.Add(root);
            KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
            ResumeLayout(true);
        }

        private void LayoutControls()
        {
            ResizeSetColumns();
            ResizeFilterFields();
            ResizeEligiblePowerCards();
        }

        private void ResizeFilterFields()
        {
            if (_filterRail == null || _filterScroll == null) return;
            var fieldWidth = Math.Max(120, _filterScroll.AvailableClientWidth - _filterRail.Padding.Horizontal - 6);
            foreach (Control child in _filterRail.Controls) child.Width = fieldWidth;
            _filterRail.PerformLayout();
        }

        private void ResizeSetColumns()
        {
            if (alvSets.Columns.Count == 0)
            {
                return;
            }

            alvSets.Columns[0].Width = Math.Max(120, alvSets.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2);
        }

        private void ResizeEligiblePowerCards()
        {
            if (_eligiblePowerGrid == null)
            {
                return;
            }

            var availableWidth = Math.Max(100, _eligiblePowerScroll?.AvailableClientWidth ?? _eligiblePowerGrid.ClientSize.Width);
            var columns = availableWidth >= 575 ? 3 : availableWidth >= 365 ? 2 : 1;
            var buttonWidth = Math.Max(110, (availableWidth - 12) / columns - 8);
            foreach (Control child in _eligiblePowerGrid.Controls)
            {
                child.Width = buttonWidth;
            }
            _eligiblePowerGrid.PerformLayout();
        }

        private void OnThemeChanged()
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke((Action)ApplyTheme);
                return;
            }

            ApplyTheme();
        }

        private static Color ResolveColor(Color value, Color fallback)
        {
            return value.IsEmpty ? fallback : value;
        }

        private static Color Blend(Color first, Color second, float amountSecond)
        {
            amountSecond = Math.Clamp(amountSecond, 0f, 1f);
            var amountFirst = 1f - amountSecond;
            return Color.FromArgb(
                (int)Math.Round(first.A * amountFirst + second.A * amountSecond),
                (int)Math.Round(first.R * amountFirst + second.R * amountSecond),
                (int)Math.Round(first.G * amountFirst + second.G * amountSecond),
                (int)Math.Round(first.B * amountFirst + second.B * amountSecond));
        }

        private void AssignArchetypes()
        {
            List<Archetype?> archetypeList = [CreateGenericArchetype(), .. DatabaseAPI.Database.Classes
                .Where(archetype => archetype is { Playable: true })
                .OrderBy(archetype => archetype.DisplayName)];
            _suppressArchetypeEvents = true;
            cbArchetype.DisplayMember = "DisplayName";
            cbArchetype.DataSource = archetypeList;
            var currentArchetype = MidsContext.Character?.Archetype;
            var currentIndex = currentArchetype == null ? -1 : archetypeList.FindIndex(archetype => archetype != null &&
                string.Equals(archetype.ClassName, currentArchetype.ClassName, StringComparison.OrdinalIgnoreCase));
            cbArchetype.SelectedIndex = Math.Max(0, currentIndex);
            _suppressArchetypeEvents = false;
            PopulatePowersForSelectedArchetype();
        }

        private void AssignSets()
        {
            if (!EnhancementSetList.Any()) return;
            BindSetResults(CreateAllSetResults());
        }

        private void AssignFilterDropDowns()
        {
            var effects = _bonusIndex
                .SelectMany(entry => entry.Effects)
                .Where(effect => IsFilterableEffect(effect.EffectType))
                .Select(effect => GetEffectDisplayName(effect.EffectType))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(effectType => effectType, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _suppressFilterEvents = true;
            cbEffect.DataSource = GenerateComboBoxItems(effects, "Select Effect");
            cbEffectType.DataSource = GenerateComboBoxItems([], "Select Type");
            cbEffectType.Enabled = false;
            cbEffectStr.DataSource = GenerateComboBoxItems([], "Select Strength");
            cbEffectStr.Enabled = false;
            cbPvMode.DataSource = GenerateComboBoxItems(["PvE/Any", "PvP", "Any"], "Mode");
            cbPvMode.SelectedIndex = cbPvMode.Items.Count > 1 ? 1 : 0;
            cbVariant.DataSource = GenerateComboBoxItems(["Crafted", "Attuned", "Superior", "Superior Attuned"], "Any Variant");
            cbVariant.SelectedIndex = 0;
            _suppressFilterEvents = false;
        }

        private void BindSetResults(IEnumerable<SetInspectorResult> results)
        {
            var previousSetIndex = _selectedResult?.SetIndex ?? -1;
            _setResults = FilterBySlotting(results).ToList();
            FillImageList(_setResults);
            alvSets.DataSource = _setResults;

            alvSets.ColumnMappings?.Clear();
            alvSets.AddColumnMapping(0, obj => ((SetInspectorResult)obj).Set.DisplayName,
                tagFunction: obj => ((SetInspectorResult)obj).SetIndex);
            alvSets.AddColumnMapping(1, obj =>
            {
                var result = (SetInspectorResult)obj;
                var setType = DatabaseAPI.GetSetTypeByIndex(result.Set.SetType).Name;
                return $"{setType} · Lv {result.Set.LevelMin + 1}–{result.Set.LevelMax + 1}";
            });
            alvSets.AddColumnMapping(2, obj =>
            {
                var result = (SetInspectorResult)obj;
                var matched = result.MatchedEntries.FirstOrDefault();
                var requirement = result.RequirementText == "Enh" ? "special piece" : $"{result.RequirementText} pieces";
                return matched == null ? result.VariantText : $"{matched.DisplayText} · {requirement}";
            });
            alvSets.ShowItemToolTips = true;
            for (var index = 0; index < _setResults.Count && index < alvSets.Items.Count; index++)
            {
                var result = _setResults[index];
                var bonusLines = result.MatchedEntries
                    .Select(entry => $"{(entry.RequirementText == "Enh" ? "special piece" : entry.RequirementText + " pieces")} · {entry.DisplayText}")
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                alvSets.Items[index].ToolTipText = string.Join(Environment.NewLine,
                    new[] { result.Set.DisplayName, DatabaseAPI.GetSetTypeByIndex(result.Set.SetType).Name }
                        .Concat(bonusLines));
            }
            _matchingCount!.Text = $"{_setResults.Count} sets";
            var effectQuery = cbEffect.SelectedIndex > 0 ? cbEffect.GetItemText(cbEffect.SelectedItem) : string.Empty;
            var archetypeQuery = cbArchetype.SelectedIndex > 0 ? cbArchetype.GetItemText(cbArchetype.SelectedItem) : string.Empty;
            var powerQuery = cbPower.SelectedIndex > 0 && cbPower.SelectedItem is PowerChoice powerChoice
                ? powerChoice.Power?.DisplayName ?? string.Empty
                : string.Empty;
            _matchQuery!.Text = !string.IsNullOrEmpty(powerQuery)
                ? "Power: " + powerQuery + " · " + string.Join(" · ", new[] { effectQuery, archetypeQuery }.Where(value => !string.IsNullOrEmpty(value)))
                : string.IsNullOrEmpty(effectQuery) && string.IsNullOrEmpty(archetypeQuery)
                    ? "All enhancement sets"
                    : string.Join(" · ", new[] { effectQuery, archetypeQuery }.Where(value => !string.IsNullOrEmpty(value)));
            _matchQueryRow!.ColumnStyles[1].Width = string.IsNullOrEmpty(powerQuery) ? 0 : 70;
            _clearPowerFilter!.Visible = !string.IsNullOrEmpty(powerQuery);
            ResizeSetColumns();
            var selectedIndex = _setResults.FindIndex(result => result.SetIndex == previousSetIndex);
            if (alvSets.Items.Count == 0)
            {
                ClearSelectedSet();
                return;
            }

            // Keep the inspected set when it still matches; otherwise show the first result
            // instead of leaving the entire inspection side of the window blank.
            alvSets.Items[Math.Max(0, selectedIndex)].Selected = true;
        }

        private void FillImageList(IReadOnlyList<SetInspectorResult>? results = null)
        {
            setImageList.Images.Clear();
            using var bitmap = new Bitmap(1, 68);
            foreach (var _ in results ?? CreateAllSetResults())
            {
                setImageList.Images.Add(bitmap);
            }
        }

        private void BuildBonusIndex()
        {
            _bonusIndex.Clear();
            for (var setIndex = 0; setIndex < EnhancementSetList.Count; setIndex++)
            {
                var set = EnhancementSetList[setIndex];
                var variants = GetAvailableVariants(setIndex);

                for (var bonusIndex = 0; bonusIndex < set.Bonus.Length; bonusIndex++)
                {
                    var bonus = set.Bonus[bonusIndex];
                    AddBonusEntry(set, setIndex, variants, bonus, bonusIndex, special: false, pieceIndex: null);
                }

                foreach (var (rawMemberPosition, pieceIndex) in EnumerateSpecialBonusPositions(set, setIndex))
                {
                    if (rawMemberPosition < 0 || rawMemberPosition >= set.SpecialBonus.Length)
                    {
                        continue;
                    }

                    AddBonusEntry(set, setIndex, variants, set.SpecialBonus[rawMemberPosition], rawMemberPosition, special: true, pieceIndex);
                }
            }
        }

        private void AddBonusEntry(
            EnhancementSet set,
            int setIndex,
            IReadOnlyList<SetVariantKind> variants,
            BonusItem bonus,
            int bonusIndex,
            bool special,
            int? pieceIndex)
        {
            var powers = ResolveBonusPowers(bonus);
            if (powers.Count == 0)
            {
                return;
            }

            var pvMode = set.GetEffectiveBonusPvMode(bonusIndex, special);
            var requirement = special ? "Enh" : bonus.Slotted.ToString(CultureInfo.InvariantCulture);
            var source = special
                ? GetSpecialSourceText(setIndex, pieceIndex, bonusIndex)
                : requirement;
            var displayText = set.GetEffectString(bonusIndex, special, true, true, true);
            if (string.IsNullOrWhiteSpace(displayText))
            {
                displayText = string.Join(", ", powers.Select(power => power.DisplayName).Where(text => !string.IsNullOrWhiteSpace(text)));
            }

            var effects = powers
                .SelectMany(power => power.Effects.Select(effect => CreateResolvedEffect(effect, power)))
                .Where(effect => effect.EffectType != eEffectType.None)
                .ToList();
            if (effects.Count == 0)
            {
                return;
            }

            var entry = new ResolvedSetBonusEntry
            {
                Set = set,
                SetIndex = setIndex,
                SetUid = set.Uid ?? string.Empty,
                SetType = set.SetType,
                BonusIndex = bonusIndex,
                Kind = special ? SetBonusKind.Special : SetBonusKind.Standard,
                RequirementText = requirement,
                SourceText = source,
                PvMode = pvMode,
                Variants = variants.ToArray(),
                DisplayText = displayText,
                PowerFullNames = powers.Select(power => power.FullName).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            };

            foreach (var effect in effects)
            {
                effect.Entry = entry;
                entry.Effects.Add(effect);
            }

            foreach (var effect in entry.Effects)
            {
                var displayedMagnitude = ReadUniqueDisplayedMagnitude(entry, effect);
                if (displayedMagnitude != null) effect.MagnitudeText = displayedMagnitude;
                else if (effect.Magnitude == 0) effect.MagnitudeText = string.Empty;
            }

            entry.Signature = BuildEntrySignature(entry);
            if (_bonusIndex.Any(existing => existing.SetIndex == entry.SetIndex &&
                                            string.Equals(existing.Signature, entry.Signature, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            _bonusIndex.Add(entry);
        }

        private static string? ReadUniqueDisplayedMagnitude(ResolvedSetBonusEntry entry, ResolvedSetBonusEffect effect)
        {
            // Some bonus powers keep their raw MagPercent at zero while the resolved set-bonus
            // display supplies the usable strength. Only adopt that value when one text match
            // can be tied to one effect; ambiguous grouped bonuses keep the source magnitude.
            if (RequiresSubtype(effect.EffectType) ||
                entry.Effects.Count(candidate => candidate.EffectType == effect.EffectType) != 1)
            {
                return null;
            }

            var label = Regex.Escape(GetEffectDisplayName(effect.EffectType));
            var matches = Regex.Matches(entry.DisplayText,
                $@"(?<!\w)(?<value>[+-]?\d+(?:\.\d+)?)\s*%\s+{label}\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return matches.Count == 1 ? matches[0].Groups["value"].Value + "%" : null;
        }

        private static IEnumerable<(int RawMemberPosition, int? PieceIndex)> EnumerateSpecialBonusPositions(EnhancementSet set, int setIndex)
        {
            var yielded = new HashSet<int>();
            var projection = DatabaseAPI.GetEnhancementSetProjection(setIndex);
            if (projection.VisiblePieces.Count > 0)
            {
                for (var pieceIndex = 0; pieceIndex < projection.VisiblePieces.Count; pieceIndex++)
                {
                    var rawMemberPosition = DatabaseAPI.GetSpecialRawMemberPositionForSetPiece(setIndex, pieceIndex);
                    if (rawMemberPosition < 0 ||
                        rawMemberPosition >= set.SpecialBonus.Length ||
                        set.SpecialBonus[rawMemberPosition].Index.Length == 0 ||
                        !yielded.Add(rawMemberPosition))
                    {
                        continue;
                    }

                    yield return (rawMemberPosition, pieceIndex);
                }
            }

            if (yielded.Count > 0)
            {
                yield break;
            }

            for (var rawMemberPosition = 0; rawMemberPosition < set.SpecialBonus.Length; rawMemberPosition++)
            {
                if (set.SpecialBonus[rawMemberPosition].Index.Length > 0)
                {
                    yield return (rawMemberPosition, null);
                }
            }
        }

        private static string GetSpecialSourceText(int setIndex, int? pieceIndex, int rawMemberPosition)
        {
            if (!pieceIndex.HasValue)
            {
                return "Enh";
            }

            var projection = DatabaseAPI.GetEnhancementSetProjection(setIndex);
            return pieceIndex.Value >= 0 && pieceIndex.Value < projection.VisiblePieces.Count
                ? projection.VisiblePieces[pieceIndex.Value].DisplayLabel
                : $"Enh {rawMemberPosition + 1}";
        }

        private static IReadOnlyList<IPower> ResolveBonusPowers(BonusItem bonus)
        {
            var powers = new List<IPower>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var powerIndex in bonus.Index)
            {
                if (powerIndex < 0 || powerIndex >= DatabaseAPI.Database.Power.Length)
                {
                    continue;
                }

                AddPower(DatabaseAPI.Database.Power[powerIndex]);
            }

            foreach (var powerName in bonus.Name)
            {
                AddPower(DatabaseAPI.GetPowerByFullName(powerName));
            }

            return powers;

            void AddPower(IPower? power)
            {
                if (power == null)
                {
                    return;
                }

                var key = string.IsNullOrWhiteSpace(power.FullName)
                    ? power.DisplayName
                    : power.FullName;
                if (!string.IsNullOrWhiteSpace(key) && seen.Add(key))
                {
                    powers.Add(power);
                }
            }
        }

        private static ResolvedSetBonusEffect CreateResolvedEffect(IEffect effect, IPower sourcePower)
        {
            var effectType = effect.EffectType;
            var subtypeText = GetSubtypeText(effect, effectType);
            var magnitude = Math.Round(Convert.ToDecimal(effect.MagPercent), 2);
            return new ResolvedSetBonusEffect
            {
                Effect = effect,
                EffectType = effectType,
                DamageType = effect.DamageType,
                MezType = effect.MezType,
                EtModifies = effect.ETModifies,
                SubtypeText = subtypeText,
                Magnitude = magnitude,
                MagnitudeText = FormatMagnitude(effect, GetEffectDisplayName(effectType), subtypeText),
                PowerFullName = string.IsNullOrWhiteSpace(effect.PowerFullName) ? sourcePower.FullName : effect.PowerFullName
            };
        }

        private static string BuildEntrySignature(ResolvedSetBonusEntry entry)
        {
            var effects = entry.Effects
                .Select(effect => $"{effect.EffectType}:{effect.SubtypeText}:{effect.Magnitude.ToString(CultureInfo.InvariantCulture)}")
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase);
            return string.Join("|",
                entry.Kind,
                entry.RequirementText,
                entry.PvMode,
                string.Join(",", entry.PowerFullNames.OrderBy(value => value, StringComparer.OrdinalIgnoreCase)),
                string.Join(",", effects));
        }

        private void CbEffect_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressFilterEvents) return;
            if (cbEffect.SelectedIndex <= 0)
            {
                ResetSetFilter();
                ApplyCurrentFilter();
                return;
            }

            var selectedEffectType = cbEffect.GetItemText(cbEffect.SelectedItem);
            if (!TryParseEffectType(selectedEffectType, out var effectType))
            {
                ResetSetFilter();
                ApplyCurrentFilter();
                return;
            }

            var subtypeItems = RequiresSubtype(effectType) ? GetSubtypeItems(effectType) : [];

            _suppressFilterEvents = true;
            cbEffectType.DataSource = GenerateComboBoxItems(subtypeItems, "Any Type");
            cbEffectType.Enabled = subtypeItems.Count > 1;
            _typeField!.Visible = subtypeItems.Count > 1;
            _suppressFilterEvents = false;
            _filterRail?.Controls.SetChildIndex(_typeField, 2);
            _filterRail?.Controls.SetChildIndex(_strengthField, 3);
            PopulateStrengthFilter(autoSelect: true);
        }

        private void CbEffectType_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressFilterEvents) return;
            PopulateStrengthFilter(autoSelect: true);
        }

        private void CbEffectStr_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressFilterEvents) return;
            ApplyCurrentFilter();
        }

        private void CbPvMode_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressFilterEvents) return;
            CbEffect_SelectedIndexChanged(sender, e);
        }

        private void CbVariant_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressFilterEvents) return;
            CbEffect_SelectedIndexChanged(sender, e);
        }

        private void PopulateStrengthFilter(bool autoSelect)
        {
            if (cbEffect.SelectedIndex <= 0)
            {
                return;
            }

            var filteredEffects = GetEffectsForCurrentFilter(includeStrength: false).ToList();
            var formattedMagnitudes = filteredEffects
                .Select(effect => effect.MagnitudeText)
                .Where(magnitude => !string.IsNullOrWhiteSpace(magnitude))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(ParseMagnitudeForSort)
                .ToList();

            _suppressFilterEvents = true;
            cbEffectStr.DataSource = GenerateComboBoxItems(formattedMagnitudes, "Any Strength");
            cbEffectStr.Enabled = formattedMagnitudes.Count > 1;
            _strengthField!.Visible = formattedMagnitudes.Count > 1;
            _suppressFilterEvents = false;
            _filterRail?.Controls.SetChildIndex(_typeField!, 2);
            _filterRail?.Controls.SetChildIndex(_strengthField, 3);
            ApplyCurrentFilter();
        }

        private void ApplyCurrentFilter()
        {
            var variantFilter = GetSelectedVariantFilter();
            if (cbEffect.SelectedIndex <= 0)
            {
                var results = CreateAllSetResults(variantFilter)
                    .Where(result => EntryMatchesVariant(result.Variants, variantFilter));
                BindSetResults(results);
                return;
            }

            var selectedEffects = GetEffectsForCurrentFilter(includeStrength: true).ToList();
            if (selectedEffects.Count == 0)
            {
                BindSetResults([]);
                return;
            }

            var entries = selectedEffects
                .Select(effect => effect.Entry)
                .Where(entry => entry != null)
                .Cast<ResolvedSetBonusEntry>()
                .Distinct()
                .ToList();
            BindSetResults(CreateResultsFromEntries(entries, variantFilter));
        }

        private IEnumerable<ResolvedSetBonusEffect> GetEffectsForCurrentFilter(bool includeStrength)
        {
            var selectedEffectType = cbEffect.GetItemText(cbEffect.SelectedItem);
            if (!TryParseEffectType(selectedEffectType, out var effectType))
            {
                return [];
            }

            var selectedSubtype = _typeField?.Visible == true && cbEffectType.SelectedIndex > 0
                ? cbEffectType.GetItemText(cbEffectType.SelectedItem)
                : string.Empty;
            var selectedStrength = cbEffectStr.SelectedIndex > 0 ? cbEffectStr.GetItemText(cbEffectStr.SelectedItem) : string.Empty;
            var variantFilter = GetSelectedVariantFilter();

            var effects = _bonusIndex
                .Where(entry => EntryMatchesPvMode(entry) && EntryMatchesVariant(entry.Variants, variantFilter))
                .SelectMany(entry => entry.Effects)
                .Where(effect => effect.EffectType == effectType && EffectSubtypeMatches(effect, effectType, selectedSubtype));

            if (!includeStrength || string.IsNullOrWhiteSpace(selectedStrength) || selectedStrength == "Any")
            {
                return effects;
            }

            return effects.Where(effect => string.Equals(effect.MagnitudeText, selectedStrength, StringComparison.OrdinalIgnoreCase));
        }

        private List<string> GetSubtypeItems(eEffectType effectType)
        {
            return _bonusIndex
                .Where(entry => EntryMatchesPvMode(entry) && EntryMatchesVariant(entry.Variants, GetSelectedVariantFilter()))
                .SelectMany(entry => entry.Effects)
                .Where(effect => effect.EffectType == effectType)
                .Select(effect => effect.SubtypeText)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(text => text, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private bool EntryMatchesPvMode(ResolvedSetBonusEntry entry)
        {
            var selectedMode = cbPvMode.GetItemText(cbPvMode.SelectedItem);
            return selectedMode switch
            {
                "PvP" => entry.PvMode == ePvX.PvP,
                "Any" => true,
                _ => entry.PvMode != ePvX.PvP
            };
        }

        private static bool EntryMatchesVariant(IReadOnlyCollection<SetVariantKind> variants, SetVariantKind? selectedVariant)
        {
            return !selectedVariant.HasValue || variants.Contains(selectedVariant.Value);
        }

        private SetVariantKind? GetSelectedVariantFilter()
        {
            return cbVariant.SelectedIndex <= 0
                ? null
                : ParseVariant(cbVariant.GetItemText(cbVariant.SelectedItem));
        }

        private static SetVariantKind? ParseVariant(string text)
        {
            return text switch
            {
                "Crafted" => SetVariantKind.Crafted,
                "Attuned" => SetVariantKind.Attuned,
                "Superior" => SetVariantKind.Superior,
                "Superior Attuned" => SetVariantKind.SuperiorAttuned,
                _ => null
            };
        }

        private static bool TryParseEffectType(string selectedEffectType, out eEffectType effectType)
        {
            if (selectedEffectType == "MaxEnd")
            {
                selectedEffectType = nameof(eEffectType.Endurance);
            }

            return Enum.TryParse(selectedEffectType.Replace(" ", string.Empty, StringComparison.Ordinal), out effectType);
        }

        private static bool IsFilterableEffect(eEffectType effectType)
        {
            return effectType is not (eEffectType.Damage or eEffectType.GlobalChanceMod or eEffectType.GrantPower or eEffectType.Null);
        }

        private static string GetEffectDisplayName(eEffectType effectType)
        {
            return effectType is eEffectType.Endurance
                ? "MaxEnd"
                : Regex.Replace(effectType.ToString(), "([a-z])([A-Z])", "$1 $2");
        }

        private static bool RequiresSubtype(eEffectType effectType)
        {
            return effectType is eEffectType.Defense
                or eEffectType.Resistance
                or eEffectType.DamageBuff
                or eEffectType.Enhancement
                or eEffectType.ResEffect
                or eEffectType.Mez
                or eEffectType.MezProtect
                or eEffectType.MezResist;
        }

        private static string GetSubtypeText(IEffect effect, eEffectType effectType)
        {
            return effectType switch
            {
                eEffectType.Defense or eEffectType.Resistance or eEffectType.DamageBuff => effect.DamageType.ToString(),
                eEffectType.Enhancement or eEffectType.ResEffect => effect.ETModifies is eEffectType.Mez or eEffectType.MezProtect or eEffectType.MezResist
                    ? $"{effect.ETModifies} ({effect.MezType})"
                    : effect.ETModifies.ToString(),
                eEffectType.Mez or eEffectType.MezProtect or eEffectType.MezResist => effect.MezType.ToString(),
                _ => string.Empty
            };
        }

        private static bool EffectSubtypeMatches(ResolvedSetBonusEffect effect, eEffectType effectType, string selectedSubtype)
        {
            if (!RequiresSubtype(effectType))
            {
                return true;
            }

            return string.IsNullOrWhiteSpace(selectedSubtype) ||
                   string.Equals(effect.SubtypeText, selectedSubtype, StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatMagnitude(IEffect effect, string selectedEffectType, string selectedSubtype)
        {
            var magnitude = Math.Round(Convert.ToDecimal(effect.MagPercent), 2);
            if (effect.MezType is eMez.Knockback)
            {
                return $"Mag {Math.Abs(magnitude).ToString(CultureInfo.InvariantCulture)}";
            }

            var unit = selectedEffectType is "HitPoints" or "Hit Points" || selectedSubtype.Contains("HitPoints", StringComparison.OrdinalIgnoreCase)
                ? " HP"
                : "%";
            return $"{magnitude.ToString(CultureInfo.InvariantCulture)}{unit}";
        }

        private static decimal ParseMagnitudeForSort(string magnitude)
        {
            if (string.Equals(magnitude, "Any", StringComparison.OrdinalIgnoreCase))
            {
                return decimal.MinValue;
            }

            var cleaned = magnitude
                .Replace("Mag ", "", StringComparison.OrdinalIgnoreCase)
                .Replace(" HP", "", StringComparison.OrdinalIgnoreCase)
                .Replace("%", "", StringComparison.OrdinalIgnoreCase)
                .Trim();

            return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                ? value
                : 0;
        }

        private List<SetInspectorResult> CreateAllSetResults(SetVariantKind? variantFilter = null)
        {
            return EnhancementSetList
                .Select((set, index) => CreateResult(
                    set,
                    index,
                    [],
                    variantFilter))
                .Where(result => EntryMatchesVariant(result.Variants, variantFilter))
                .OrderBy(result => result.Set.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private IEnumerable<SetInspectorResult> CreateResultsFromEntries(IEnumerable<ResolvedSetBonusEntry> entries, SetVariantKind? variantFilter)
        {
            return entries
                .GroupBy(entry => entry.SetIndex)
                .Select(group =>
                {
                    var set = group.First().Set;
                    var matchedEntries = group
                        .GroupBy(entry => entry.Signature, StringComparer.OrdinalIgnoreCase)
                        .Select(entryGroup => entryGroup.First())
                        .ToList();
                    return CreateResult(set, group.Key, matchedEntries, variantFilter);
                })
                .Where(result => EntryMatchesVariant(result.Variants, variantFilter))
                .OrderBy(result => result.Set.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static SetInspectorResult CreateResult(
            EnhancementSet set,
            int setIndex,
            IReadOnlyList<ResolvedSetBonusEntry> matchedEntries,
            SetVariantKind? variantFilter)
        {
            var variants = GetAvailableVariants(setIndex);
            return new SetInspectorResult
            {
                Set = set,
                SetIndex = setIndex,
                MatchedEntries = matchedEntries.ToArray(),
                Variants = variants.ToArray(),
                VariantFilter = variantFilter,
                RepresentativeEnhancementIds = BuildRepresentativeEnhancementIds(set, setIndex, variantFilter),
                RequirementText = FormatRequirementText(matchedEntries),
                PvModeText = FormatPvModeText(matchedEntries),
                VariantText = FormatVariantBadges(variants)
            };
        }

        private static IReadOnlyList<SetVariantKind> GetAvailableVariants(int setIndex)
        {
            return setIndex < 0
                ? Array.Empty<SetVariantKind>()
                : DatabaseAPI.GetAvailableSetVariants(setIndex);
        }

        private static int[] BuildRepresentativeEnhancementIds(EnhancementSet set, int setIndex, SetVariantKind? variantFilter)
        {
            var enhancementIds = new List<int>();
            if (variantFilter.HasValue && setIndex >= 0)
            {
                var projection = DatabaseAPI.GetEnhancementSetProjection(setIndex);
                enhancementIds.AddRange(projection.VisiblePieces
                    .Select(piece => DatabaseAPI.ResolveEnhancementVariantForSetPiece(setIndex, piece.PieceIndex, variantFilter.Value))
                    .Where(IsValidEnhancementId));
            }

            if (enhancementIds.Count == 0)
            {
                enhancementIds.AddRange((set.Enhancements ?? Array.Empty<int>()).Where(IsValidEnhancementId));
            }

            return enhancementIds.Distinct().ToArray();
        }

        private static bool IsValidEnhancementId(int enhancementId)
        {
            return enhancementId >= 0 && enhancementId < DatabaseAPI.Database.Enhancements.Length;
        }

        private static string FormatRequirementText(IReadOnlyList<ResolvedSetBonusEntry> matchedEntries)
        {
            if (matchedEntries.Count == 0)
            {
                return "?";
            }

            var requirements = matchedEntries
                .Select(entry => entry.RequirementText)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(ParseRequirementForSort)
                .ThenBy(text => text, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return requirements.Length == 0 ? "-" : string.Join(", ", requirements);
        }

        private static int ParseRequirementForSort(string text)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : int.MaxValue;
        }

        private static string FormatPvModeText(IReadOnlyList<ResolvedSetBonusEntry> matchedEntries)
        {
            if (matchedEntries.Count == 0)
            {
                return "-";
            }

            var modes = matchedEntries
                .Select(entry => FormatPvMode(entry.PvMode))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(mode => mode, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return modes.Length == 0 ? "-" : string.Join(", ", modes);
        }

        private static string FormatPvMode(ePvX mode)
        {
            return mode switch
            {
                ePvX.PvP => "PvP",
                ePvX.PvE => "PvE",
                _ => "Any"
            };
        }

        private static string FormatVariantBadges(IReadOnlyCollection<SetVariantKind> variants)
        {
            if (variants.Count == 0)
            {
                return "-";
            }

            return string.Join(", ", variants
                .OrderBy(DatabaseAPI.GetSetVariantSortKey)
                .Select(FormatVariantName));
        }

        private static string FormatVariantName(SetVariantKind variant)
        {
            return variant switch
            {
                SetVariantKind.Crafted => "Crafted",
                SetVariantKind.Attuned => "Attuned",
                SetVariantKind.Superior => "Superior",
                SetVariantKind.SuperiorAttuned => "Superior Attuned",
                _ => variant.ToString()
            };
        }

        private void AdvListView1OnSelectedIndexChanged(object? sender, EventArgs e)
        {
            if (alvSets.SelectedItems.Count == 0) return;

            var selectedIndex = alvSets.SelectedIndices[0];
            if (selectedIndex < 0 || selectedIndex >= alvSets.Items.Count) return;
            if (alvSets.DataSource is not List<SetInspectorResult> results) return;

            _selectedResult = results[selectedIndex];
            _selectedSet = _selectedResult.Set;
            var setData = BuildSetData(_selectedResult);
            enhSetInfo1.SetInfo(setData);
            RenderEligiblePowers();
        }

        private EnhSetInfo.SetData BuildSetData(SetInspectorResult result)
        {
            var set = result.Set;
            var setData = new EnhSetInfo.SetData
            {
                SetIndex = result.SetIndex,
                Set = set.DisplayName,
                SetRarity = DatabaseAPI.TryGetEnhancementSetResolvedRarity(result.SetIndex, out var rarity)
                    ? rarity.ToString()
                    : set.GetEnhancementSetRarity(),
                SetType = DatabaseAPI.GetSetTypeByIndex(set.SetType).Name,
                LevelRange = $"{set.LevelMin + 1} to {set.LevelMax + 1}",
                EnhCount = GetVisibleEnhancementCount(result).ToString(CultureInfo.InvariantCulture),
                SetVariantText = result.VariantText,
            };

            var projection = DatabaseAPI.GetEnhancementSetProjection(result.SetIndex);
            foreach (var piece in projection.VisiblePieces)
            {
                setData.Enhancements.Add(piece.DisplayLabel);
                setData.EnhancementVariants.Add(string.Join(", ", piece.Variants.Keys.OrderBy(DatabaseAPI.GetSetVariantSortKey).Select(FormatVariantName)));
                var selectedVariant = result.VariantFilter.HasValue && piece.Variants.ContainsKey(result.VariantFilter.Value)
                    ? result.VariantFilter.Value
                    : piece.Variants.Keys.OrderBy(DatabaseAPI.GetSetVariantSortKey).FirstOrDefault();
                setData.EnhancementIds.Add(DatabaseAPI.ResolveEnhancementVariantForSetPiece(result.SetIndex, piece.PieceIndex, selectedVariant));
            }
            if (projection.VisiblePieces.Count == 0)
                foreach (var id in result.Set.Enhancements.Where(IsValidEnhancementId))
                {
                    setData.Enhancements.Add(DatabaseAPI.Database.Enhancements[id].Name);
                    setData.EnhancementVariants.Add(FormatVariantName(DatabaseAPI.GetSetVariantKind(id)));
                    setData.EnhancementIds.Add(id);
                }

            for (var index = 0; index < set.Bonus.Length; index++)
            {
                var bonus = set.Bonus[index];
                var effectString = set.GetEffectString(index, false, true, true, true);
                if (string.IsNullOrWhiteSpace(effectString)) continue;
                if (set.GetEffectiveBonusPvMode(index, false) is ePvX.PvP) effectString += " (PVP)";
                setData.Bonuses.Add($"({bonus.Slotted}) {effectString}");
            }

            foreach (var specialBonusRow in GetSpecialBonusDisplayRows(set, result.SetIndex))
            {
                foreach (var effectStringRaw in specialBonusRow.EffectStrings)
                {
                    var effectString = effectStringRaw;
                    if (specialBonusRow.PvMode is ePvX.PvP) effectString += " (PVP)";
                    setData.Bonuses.Add($"(Enh) {effectString}");
                }
            }

            var selectedBonuses = result.MatchedEntries
                .Select(entry => entry.DisplayText)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            setData.Selected = selectedBonuses.FirstOrDefault() ?? string.Empty;
            setData.SelectedBonuses.AddRange(selectedBonuses);
            return setData;
        }

        private static IReadOnlyList<(IReadOnlyList<string> EffectStrings, ePvX PvMode)> GetSpecialBonusDisplayRows(
            EnhancementSet enhancementSet, int setId)
        {
            var rows = new List<(IReadOnlyList<string> EffectStrings, ePvX PvMode)>();
            var seenEffects = new HashSet<string>(StringComparer.Ordinal);

            void AddRow(int rawMemberPosition)
            {
                if (rawMemberPosition < 0 || rawMemberPosition >= enhancementSet.SpecialBonus.Length) return;
                var effectStrings = GetSpecialBonusDisplayStrings(enhancementSet, rawMemberPosition);
                if (effectStrings.Count == 0) return;
                var key = string.Join("\u001f", effectStrings.OrderBy(text => text, StringComparer.Ordinal));
                if (seenEffects.Add(key))
                    rows.Add((effectStrings, enhancementSet.SpecialBonus[rawMemberPosition].PvMode));
            }

            if (setId >= 0)
            {
                var projection = DatabaseAPI.GetEnhancementSetProjection(setId);
                for (var pieceIndex = 0; pieceIndex < projection.VisiblePieces.Count; pieceIndex++)
                    AddRow(DatabaseAPI.GetSpecialRawMemberPositionForSetPiece(setId, pieceIndex));
            }

            if (rows.Count == 0)
            {
                for (var rawMemberPosition = 0; rawMemberPosition < enhancementSet.SpecialBonus.Length; rawMemberPosition++)
                    AddRow(rawMemberPosition);
            }

            return rows;
        }

        private static IReadOnlyList<string> GetSpecialBonusDisplayStrings(EnhancementSet enhancementSet, int rawMemberPosition)
        {
            var specialPowers = enhancementSet.GetEnhancementSetLinkedPowers(rawMemberPosition, true);
            var checkStatus = specialPowers is { Count: 1 } &&
                              (specialPowers[0].FullName.Contains("Skin", StringComparison.Ordinal) ||
                               specialPowers[0].FullName.Contains("Aegis", StringComparison.Ordinal));
            var effectStrings = enhancementSet.GetPopupEffectStrings(rawMemberPosition, true, true, checkStatus);
            if (effectStrings.Count > 0) return effectStrings;

            return specialPowers
                .Select(power => NormalizeSpecialBonusLabel(power?.DisplayName, enhancementSet.DisplayName))
                .Where(label => !string.IsNullOrWhiteSpace(label))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string NormalizeSpecialBonusLabel(string? label, string? setDisplayName)
        {
            if (string.IsNullOrWhiteSpace(label)) return string.Empty;
            var normalized = label.Trim();
            if (!string.IsNullOrWhiteSpace(setDisplayName))
            {
                var prefix = $"{setDisplayName.Trim()}:";
                if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    normalized = normalized[prefix.Length..].Trim();
            }

            return GroupedFx.FormatPresentationText(normalized);
        }

        private static int GetVisibleEnhancementCount(SetInspectorResult result)
        {
            var projection = DatabaseAPI.GetEnhancementSetProjection(result.SetIndex);
            return projection.VisiblePieces.Count > 0
                ? projection.VisiblePieces.Count
                : result.Set.Enhancements.Length;
        }

        private static List<StandardListItem> GenerateComboBoxItems(IEnumerable<string> items, string placeholderText)
        {
            var comboBoxItems = new List<StandardListItem> { new(placeholderText) };
            comboBoxItems.AddRange(items.Select(item => new StandardListItem(item)));
            return comboBoxItems;
        }

        private void CbArchetypeOnSelectedIndexChanged(object? sender, EventArgs e)
        {
            if (_suppressArchetypeEvents) return;
            PopulatePowersForSelectedArchetype();
            ApplyCurrentFilter();
        }

        private void PopulatePowersForSelectedArchetype()
        {
            var previousPower = (cbPower.SelectedItem as PowerChoice)?.Power;
            var previousKey = previousPower == null ? null : GetPowerIdentity(previousPower);
            var choices = new List<PowerChoice> { new(null, "Any eligible power") };
            if (cbArchetype.SelectedIndex > 0 && cbArchetype.SelectedItem is Archetype archetype)
            {
                choices.AddRange(GetAccessiblePowersets(archetype)
                    .SelectMany(powerset => powerset.Powers.Where(power => IsEligibleSlottingPower(power, archetype, powerset)))
                    .DistinctBy(GetPowerIdentity, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(power => power.GetPowerSet()?.DisplayName)
                    .ThenBy(power => power.DisplayName)
                    .Select(power => new PowerChoice(power, $"{power.GetPowerSet()?.DisplayName} · {power.DisplayName}")));
            }

            _suppressPowerEvents = true;
            cbPower.DisplayMember = nameof(PowerChoice.Label);
            cbPower.DataSource = choices;
            var previousIndex = choices.FindIndex(choice => choice.Power != null &&
                string.Equals(GetPowerIdentity(choice.Power), previousKey, StringComparison.OrdinalIgnoreCase));
            cbPower.SelectedIndex = Math.Max(0, previousIndex);
            cbPower.Enabled = choices.Count > 1;
            _suppressPowerEvents = false;
        }

        private void CbPower_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (!_suppressPowerEvents) ApplyCurrentFilter();
        }

        private void ResetSetFilter()
        {
            _suppressFilterEvents = true;
            cbEffectType.DataSource = GenerateComboBoxItems([], "Any Type");
            cbEffectType.Enabled = false;
            cbEffectStr.DataSource = GenerateComboBoxItems([], "Any Strength");
            cbEffectStr.Enabled = false;
            if (_typeField != null) _typeField.Visible = false;
            if (_strengthField != null) _strengthField.Visible = false;
            _suppressFilterEvents = false;
        }

        private void ClearSelectedSet()
        {
            _selectedResult = null;
            _selectedSet = null;
            _baseFilteredPowers = null;
            enhSetInfo1.Clear();
            RenderEligiblePowers();
        }

        private static Archetype CreateGenericArchetype()
        {
            return new Archetype
            {
                DisplayName = "Any archetype",
                Playable = false
            };
        }

        private IEnumerable<SetInspectorResult> FilterBySlotting(IEnumerable<SetInspectorResult> results)
        {
            var archetype = cbArchetype.SelectedIndex > 0 ? cbArchetype.SelectedItem as Archetype : null;
            var power = (cbPower.SelectedItem as PowerChoice)?.Power;
            return results.Where(result =>
                (archetype == null || GetCachedEligiblePowers(archetype, result).Count > 0) &&
                (power == null || PowerCanSlotSet(power, result)));
        }

        private List<IPower> GetCachedEligiblePowers(Archetype archetype, SetInspectorResult result)
        {
            var key = (result.SetIndex, archetype.Idx, result.VariantFilter);
            if (!_eligiblePowerCache.TryGetValue(key, out var powers))
            {
                powers = GetEligiblePowers(archetype, result).ToList();
                _eligiblePowerCache.Add(key, powers);
            }

            return powers;
        }

        private void RenderEligiblePowers()
        {
            if (_eligiblePowerGrid == null || _eligiblePowerHeading == null) return;
            if (_selectedResult == null || cbArchetype.SelectedIndex <= 0 || cbArchetype.SelectedItem is not Archetype archetype)
            {
                _renderedEligibleSignature = null;
                _eligiblePowerGrid.SuspendLayout();
                _eligiblePowerGrid.Controls.Clear();
                _eligiblePowerHeading.Text = "Eligible powers";
                _eligiblePowerGrid.Controls.Add(new Label { Text = _selectedResult == null ? "Select a set to inspect its eligible powers." : "Choose an archetype to see eligible powers.", AutoSize = true });
                _eligiblePowerGrid.ResumeLayout(true);
                return;
            }

            _baseFilteredPowers = GetCachedEligiblePowers(archetype, _selectedResult);
            _eligiblePowerHeading.Text = $"Eligible powers · {archetype.DisplayName} · {_baseFilteredPowers.Count}";
            var signature = (_selectedResult.SetIndex, archetype.Idx, _selectedResult.VariantFilter);
            if (_renderedEligibleSignature == signature)
            {
                UpdateEligiblePowerCardSelection();
                return;
            }

            _eligiblePowerGrid.SuspendLayout();
            _eligiblePowerGrid.Controls.Clear();
            var choices = cbPower.DataSource as List<PowerChoice>;
            foreach (var power in _baseFilteredPowers)
            {
                var theme = CurrentAppTheme.DataView;
                var choice = choices?.FirstOrDefault(item => item.Power != null &&
                    string.Equals(GetPowerIdentity(item.Power), GetPowerIdentity(power), StringComparison.OrdinalIgnoreCase));
                var card = new Button
                {
                    Name = "eligiblePowerCard",
                    Tag = power,
                    Height = 57,
                    Margin = new Padding(2),
                    FlatStyle = FlatStyle.Flat,
                    Text = $"{power.DisplayName}\n{power.GetPowerSet()?.DisplayName}" + (choice == null ? " · unavailable" : string.Empty),
                    TextAlign = ContentAlignment.MiddleLeft,
                    TextImageRelation = TextImageRelation.ImageBeforeText,
                    ImageAlign = ContentAlignment.MiddleLeft,
                    Image = AssetManager.GetPowerImage(power).Bitmap,
                    Font = new Font("Segoe UI", 8.5f),
                    AutoEllipsis = true,
                    BackColor = theme.GridRowEven,
                    ForeColor = theme.Text,
                    UseVisualStyleBackColor = false,
                    Enabled = choice != null
                };
                card.FlatAppearance.BorderColor = theme.Border;
                if (choice != null) card.Click += (_, _) => cbPower.SelectedItem = choice;
                _eligiblePowerGrid.Controls.Add(card);
            }

            if (_baseFilteredPowers.Count == 0)
                _eligiblePowerGrid.Controls.Add(new Label { Text = "No eligible powers for this archetype and set.", AutoSize = true });
            _eligiblePowerGrid.ResumeLayout(true);
            _renderedEligibleSignature = signature;
            ResizeEligiblePowerCards();
            UpdateEligiblePowerCardSelection();
        }

        private void UpdateEligiblePowerCardSelection()
        {
            if (_eligiblePowerGrid == null) return;
            var selectedPower = (cbPower.SelectedItem as PowerChoice)?.Power;
            var selectedKey = selectedPower == null ? null : GetPowerIdentity(selectedPower);
            var theme = CurrentAppTheme.DataView;
            foreach (var card in _eligiblePowerGrid.Controls.OfType<Button>())
            {
                if (card.Tag is not IPower power) continue;
                var isSelected = selectedKey != null && string.Equals(GetPowerIdentity(power), selectedKey, StringComparison.OrdinalIgnoreCase);
                var title = $"{(isSelected ? "✓ " : string.Empty)}{power.DisplayName}\n{power.GetPowerSet()?.DisplayName}";
                if (card.Enabled && card.Text != title) card.Text = title;
                card.BackColor = isSelected ? theme.TabActiveBottom : theme.GridRowEven;
                card.ForeColor = theme.Text;
                card.FlatAppearance.BorderColor = isSelected ? theme.Accent : theme.Border;
                card.FlatAppearance.BorderSize = isSelected ? 2 : 1;
                card.AccessibleDescription = isSelected ? "Selected power filter. Click Clear above the results to remove it." : "Filter matching sets to those that can slot in this power.";
            }
        }

        private static string GetPowerIdentity(IPower power)
        {
            if (!string.IsNullOrWhiteSpace(power.FullName)) return power.FullName;
            return $"{power.GetPowerSet()?.FullName}.{power.DisplayName}";
        }

        private static IEnumerable<IPower> GetEligiblePowers(Archetype archetype, SetInspectorResult result)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var powerset in GetAccessiblePowersets(archetype))
            {
                foreach (var power in powerset.Powers.Where(power => IsEligibleSlottingPower(power, archetype, powerset)))
                {
                    if (!PowerCanSlotSet(power, result))
                    {
                        continue;
                    }

                    var key = GetPowerIdentity(power);
                    if (seen.Add(key))
                    {
                        yield return power;
                    }
                }
            }
        }

        private static IEnumerable<IPowerset> GetAccessiblePowersets(Archetype archetype)
        {
            return SlottingPowerSetTypes
                .SelectMany(powerSetType => DatabaseAPI.GetPowersetIndexes(archetype, powerSetType))
                .Where(powerSet => powerSet != null)
                .Cast<IPowerset>()
                .Where(powerSet => SlottingPowerSetTypes.Contains(powerSet.SetType))
                .DistinctBy(powerSet => powerSet.nID);
        }

        private static bool IsEligibleSlottingPower(IPower? power, Archetype archetype, IPowerset powerset)
        {
            return power != null &&
                   !power.HiddenPower &&
                   !power.DoNotSave &&
                   !string.IsNullOrWhiteSpace(power.DisplayName) &&
                   SlottingPowerSetTypes.Contains(powerset.SetType) &&
                   power.AllowedForClass(archetype.Idx);
        }

        private static bool PowerCanSlotSet(IPower power, SetInspectorResult result)
        {
            return power.SetTypes.Contains(result.Set.SetType) &&
                   result.RepresentativeEnhancementIds.Any(enhancementId =>
                       DatabaseAPI.ValidateEnhancementForPower(power, enhancementId).IsValid);
        }

        private enum SetBonusKind
        {
            Standard,
            Special
        }

        private sealed class ResolvedSetBonusEntry
        {
            public required EnhancementSet Set { get; init; }
            public required int SetIndex { get; init; }
            public required string SetUid { get; init; }
            public required int SetType { get; init; }
            public required int BonusIndex { get; init; }
            public required SetBonusKind Kind { get; init; }
            public required string RequirementText { get; init; }
            public required string SourceText { get; init; }
            public required ePvX PvMode { get; init; }
            public required SetVariantKind[] Variants { get; init; }
            public required string DisplayText { get; init; }
            public required string[] PowerFullNames { get; init; }
            public string Signature { get; set; } = string.Empty;
            public List<ResolvedSetBonusEffect> Effects { get; } = [];
        }

        private sealed class ResolvedSetBonusEffect
        {
            public required IEffect Effect { get; init; }
            public required eEffectType EffectType { get; init; }
            public required eDamage DamageType { get; init; }
            public required eMez MezType { get; init; }
            public required eEffectType EtModifies { get; init; }
            public required string SubtypeText { get; init; }
            public required decimal Magnitude { get; init; }
            public required string MagnitudeText { get; set; }
            public required string PowerFullName { get; init; }
            public ResolvedSetBonusEntry? Entry { get; set; }
        }

        private sealed class SetInspectorResult
        {
            public required EnhancementSet Set { get; init; }
            public required int SetIndex { get; init; }
            public required ResolvedSetBonusEntry[] MatchedEntries { get; init; }
            public required SetVariantKind[] Variants { get; init; }
            public SetVariantKind? VariantFilter { get; init; }
            public required int[] RepresentativeEnhancementIds { get; init; }
            public required string RequirementText { get; init; }
            public required string PvModeText { get; init; }
            public required string VariantText { get; init; }
        }

        private sealed class PowerChoice(IPower? power, string label)
        {
            public IPower? Power { get; } = power;
            public string Label { get; } = label;
            public override string ToString() => Label;
        }

        internal class StandardListItem
        {
            public string Text { get; set; }

            public StandardListItem(string text)
            {
                Text = text;
            }

            public override string ToString()
            {
                return Text;
            }
        }
    }
}
