using System.Text.RegularExpressions;
using System.Drawing.Drawing2D;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Controls.Test;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms
{
    public partial class FrmCombatContext : Form
    {
        private sealed record TargetProfileOption(CombatTargetProfileId Id, string DisplayName)
        {
            public override string ToString() => DisplayName;
        }

        private sealed record FocusFireOption(MercenaryFocusFireAttack Attack, string DisplayName)
        {
            public override string ToString() => DisplayName;
        }

        private sealed record TeammateArchetypeOption(string Value, string DisplayName)
        {
            public override string ToString() => DisplayName;
        }

        private readonly Action _refreshInfo;
        private readonly Action _markModified;
        private readonly Dictionary<string, (MidsVScrollPanel Host, TableLayoutPanel Layout)> _pages = new();
        private readonly Dictionary<string, MidsSettingsButton> _navigation = new();
        private readonly List<Action> _readControls = [];
        private readonly List<Action> _readRoster = [];
        private readonly List<Action> _readDefiance = [];
        private readonly ToolTip _toolTip = new();
        private readonly System.Windows.Forms.Timer _scenarioRefreshTimer;
        private readonly BuildCombatContextState _emptyState = CombatContextState.CreateDefault();
        private bool _refreshing = true;
        private bool _committing;
        private bool _shuttingDown;
        private int _lastPositiveHp = 100;
        private Character? _observedCharacter;
        private string _selectedPage = "Encounter";
        private string? _mechanic;
        private string _rosterShape = string.Empty;
        private string _defianceShape = string.Empty;
        private TableLayoutPanel _root = null!;
        private Panel _content = null!;
        private Label _modeSummary = null!;
        private Label _enemySummary = null!;
        private Label _teamSummary = null!;
        private Label _playerSummary = null!;
        private Control _pvpIdentityCard = null!;
        private Label _encounterSummary = null!;
        private Label _relativeValue = null!;
        private Label _appliedShiftSummary = null!;
        private Label _effectiveRelativeValue = null!;
        private Label _levelShiftHelp = null!;
        private Label _mechanicHeading = null!;
        private Label _mechanicSummary = null!;
        private TableLayoutPanel _relativeCard = null!;
        private TableLayoutPanel _classificationCard = null!;
        private TableLayoutPanel _rosterCard = null!;
        private TableLayoutPanel _rosterRows = null!;
        private TableLayoutPanel _defianceRows = null!;
        private Label _rosterSummary = null!;
        private MidsSettingsButton _addTeammate = null!;
        private MidsSettingsButton _keepOnTop = null!;
        private MidsSettingsButton _decreaseLevel = null!;
        private MidsSettingsButton _increaseLevel = null!;
        private MidsSettingsButton _clearPage = null!;
        private MidsSegmentedToggle _combatState = null!;
        private MidsSegmentedToggle _levelShiftRules = null!;
        private Label _opportunitySummary = null!;
        private Label _assassinationSummary = null!;
        private readonly Dictionary<string, Label> _computedSummaries = new();
        private readonly Dictionary<string, Label> _resultValues = new();
        private readonly Dictionary<string, TableLayoutPanel> _rosterMounts = new();

        private BuildCombatContextState State => MidsContext.Character?.CurrentBuild?.CombatContextState ?? _emptyState;
        private bool IsPvp => MidsContext.Config?.Inc.DisablePvE == true;
        private bool UsesTeam => _mechanic is "Vigilance" or "Assassination" or "Cosmic Balance" or "Dark Sustenance" ||
                                 UsesPowerTeamContext;
        private bool UsesPowerTeamContext => MidsContext.Character?.CurrentBuild?.Powers.Any(entry =>
            PowerEntry.GetPlannerInputBindings(entry?.Power).Any(binding =>
                binding.Kind == "combat-context-team-count")) == true;
        private bool UsesComposition => _mechanic is "Cosmic Balance" or "Dark Sustenance";
        private bool UsesTeammateHp => _mechanic == "Vigilance";
        internal string ActivePageForPreview => _selectedPage;
        internal IReadOnlyList<string> AvailablePagesForPreview => _navigation.Keys.Where(IsPageAvailable).ToArray();

        public FrmCombatContext(Action refreshInfo, Action? markModified = null)
        {
            _refreshInfo = refreshInfo ?? (() => { });
            _markModified = markModified ?? (() => { });
            _scenarioRefreshTimer = new System.Windows.Forms.Timer { Interval = 100 };
            _scenarioRefreshTimer.Tick += (_, _) => FlushPendingScenarioRefresh();
            InitializeComponent();
            Icon = MRBResourceLib.Resources.MRB_Icon_Concept;
            BuildInterface();
            _refreshing = false;
            ThemeManager.ThemeChanged += OnThemeChanged;
            VisibleChanged += (_, _) =>
            {
                if (Visible && !_shuttingDown)
                {
                    FitToWorkingArea();
                    RefreshFromConfig();
                }
            };
            FormClosing += (_, args) =>
            {
                if (!_shuttingDown && args.CloseReason == CloseReason.UserClosing)
                {
                    args.Cancel = true;
                    Hide();
                }
            };
            Disposed += (_, _) =>
            {
                _shuttingDown = true;
                _scenarioRefreshTimer.Stop();
                _scenarioRefreshTimer.Dispose();
                ThemeManager.ThemeChanged -= OnThemeChanged;
                if (_observedCharacter != null) _observedCharacter.AlignmentChanged -= CharacterOnAlignmentChanged;
                _toolTip.Dispose();
                foreach (var button in _navigation.Values) button.Image?.Dispose();
            };
            ApplyTheme();
            HandleCreated += (_, _) => ApplyWindowChrome();
            RefreshFromConfig();
        }

        public void PrepareForOwnerShutdown()
        {
            _shuttingDown = true;
            _scenarioRefreshTimer.Stop();
        }
        public void SelectContextSection() => SelectPage("Encounter");
        internal void SelectPageForPreview(string page) => SelectPage(page);

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Hide(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void BuildInterface()
        {
            SuspendLayout();
            _root = Grid(-100);
            _root.Name = "combat-root";
            _root.Dock = DockStyle.Fill;
            _root.AutoSize = false;
            _root.RowCount = 2;
            _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var body = Grid(188, -100);
            body.Dock = DockStyle.Fill;
            body.AutoSize = false;
            var rail = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, Padding = new Padding(0, 16, 0, 0), Margin = Padding.Empty,
                Name = "scenario-navigation", Tag = "navigation"
            };
            foreach (var page in new[] { "Encounter", "Player", "Enemy Target", "Team", "Defiance", "Vigilance", "Assassination", "Opportunity", "Cosmic Balance", "Dark Sustenance" })
            {
                if (page == "Defiance")
                {
                    _mechanicHeading = TextLabel("Archetype Mechanic", "muted");
                    _mechanicHeading.Name = "mechanic-heading";
                    _mechanicHeading.Dock = DockStyle.None;
                    _mechanicHeading.Margin = new Padding(14, 24, 0, 12);
                    rail.Controls.Add(_mechanicHeading);
                }
                var capturedPage = page;
                var button = Button(page, () => SelectPage(capturedPage));
                button.Name = "nav-" + page;
                button.Width = 184;
                button.Height = 46;
                button.Margin = Padding.Empty;
                button.Role = MidsSettingsButtonRole.Navigation;
                button.TextAlign = ContentAlignment.MiddleLeft;
                button.FontChanged += (_, _) => UpdateNavigationIcon(button, capturedPage);
                _navigation.Add(page, button);
                rail.Controls.Add(button);
            }
            var workspace = Grid(-100);
            workspace.Dock = DockStyle.Fill;
            workspace.AutoSize = false;
            workspace.Padding = new Padding(16, 12, 14, 0);
            workspace.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var summary = Grid(-33, -34, -33);
            summary.Name = "scenario-summary-strip";
            summary.Margin = new Padding(0, 0, 0, 8);
            summary.Controls.Add(SummaryTile("Enemy Target", out _enemySummary), 0, 0);
            summary.Controls.Add(SummaryTile("context", out _teamSummary), 1, 0);
            summary.Controls.Add(SummaryTile("healthy", out _playerSummary), 2, 0);
            _content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            workspace.Controls.Add(_content, 0, 1);
            body.Controls.Add(rail, 0, 0);
            body.Controls.Add(workspace, 1, 0);
            _root.Controls.Add(body, 0, 0);

            _keepOnTop = Button("Pin", () =>
            {
                TopMost = !TopMost;
                _keepOnTop.Text = TopMost ? "Pinned" : "Pin";
                _keepOnTop.Role = TopMost ? MidsSettingsButtonRole.Primary : MidsSettingsButtonRole.Secondary;
            });
            _keepOnTop.Name = "keep-on-top";
            _keepOnTop.AccessibleName = "Keep on top";
            _keepOnTop.Width = 62;
            _keepOnTop.Margin = new Padding(0, 8, 0, 0);
            _toolTip.SetToolTip(_keepOnTop, "Keep Combat Context on top of other windows.");
            var header = Grid(-100, 62);
            header.Controls.Add(summary, 0, 0);
            header.Controls.Add(_keepOnTop, 1, 0);
            workspace.Controls.Add(header, 0, 0);

            CreateEncounterPage();
            CreatePlayerPage();
            CreateTargetPage();
            CreateTeamPage();
            CreateMechanicPages();

            var footer = Grid(126, -100, 120, 110);
            footer.Name = "combat-footer";
            footer.Tag = "footer";
            footer.Padding = new Padding(12, 8, 12, 8);
            var immediate = TextLabel("Changes apply immediately to this build.", "muted");
            immediate.Anchor = AnchorStyles.Left;
            immediate.Margin = new Padding(14, 0, 8, 0);
            footer.Controls.Add(immediate, 1, 0);
            _clearPage = Button("Clear Page", () => ResetScenario(false));
            footer.Controls.Add(_clearPage, 0, 0);
            footer.Controls.Add(Button("Reset All", () => ResetScenario(true)), 2, 0);
            footer.Controls.Add(Button("Close", Hide), 3, 0);
            _root.Controls.Add(footer, 0, 1);
            Controls.Add(_root);
            // The runtime-built controls above use 96-DPI logical measurements. Establish the
            // design scale only after they exist so the form scales the complete tree once.
            AutoScaleDimensions = new SizeF(96F, 96F);
            ResumeLayout(true);
        }

        private void CreateEncounterPage()
        {
            var page = Page("Encounter", string.Empty);
            var summary = Card("Mode is controlled by the main planner", "This dialog configures the static scenario for the selected mode.");
            _modeSummary = TextLabel(string.Empty, "section");
            Append(summary, _modeSummary);
            _encounterSummary = TextLabel(string.Empty, "muted");
            Append(summary, _encounterSummary);
            Append(page, summary);

            var combatState = Card("Combat State", "In Combat assumes the character is actively attacking and being attacked. It does not assume an attack hit or caused damage.");
            _combatState = new MidsSegmentedToggle
            {
                Name = "combat-state",
                AccessibleName = "Combat state",
                Dock = DockStyle.Top,
                Height = 34,
                Margin = new Padding(0, 4, 0, 4),
                Font = new Font(Font, FontStyle.Bold)
            };
            _combatState.SetItems("Out of Combat", "In Combat");
            _combatState.SelectedIndexChanged += (_, _) =>
                CommitScenario(() => State.InCombat = _combatState.SelectedIndex == 1);
            _readControls.Add(() => _combatState.SelectedIndex = State.InCombat ? 1 : 0);
            Append(combatState, _combatState);
            Append(page, combatState);

            _relativeCard = Card("Enemy Relative Level", "Static PvE assumption. Selected powers supply level shifts; Mids does not infer mission content.");
            _relativeCard.Name = "pve-relative-level";
            _relativeCard.Padding = new Padding(12, 8, 12, 8);
            var inputs = Grid(-52, -48);
            inputs.Name = "level-shift-encounter-inputs";
            inputs.Margin = new Padding(0, 2, 0, 2);
            var rules = Stack();
            rules.Margin = new Padding(0, 0, 16, 0);
            Append(rules, TextLabel("Level-Shift Rules", "section"));
            _levelShiftRules = new MidsSegmentedToggle
            {
                Name = "level-shift-rules",
                AccessibleName = "Level-shift rules",
                Dock = DockStyle.Top,
                Height = 34,
                Margin = new Padding(0, 2, 0, 2),
                Font = new Font(Font, FontStyle.Bold)
            };
            _levelShiftRules.SetItems("No Shifts", "Alpha-Eligible", "Incarnate");
            _levelShiftRules.SelectedIndexChanged += (_, _) =>
                CommitScenario(() => State.LevelShiftRules = _levelShiftRules.SelectedIndex);
            _readControls.Add(() => _levelShiftRules.SelectedIndex = Math.Clamp(
                State.LevelShiftRules,
                CombatContextState.NoLevelShiftRules,
                CombatContextState.IncarnateLevelShiftRules));
            Append(rules, _levelShiftRules);
            inputs.Controls.Add(rules, 0, 0);

            var enemy = Stack();
            Append(enemy, TextLabel("Enemy Level", "section"));
            var stepper = Grid(-100, 64, 90, 64, -100);
            _decreaseLevel = Button("−", () => ChangeRelativeLevel(-1));
            _decreaseLevel.Name = "relative-level-minus";
            _decreaseLevel.AccessibleName = "Decrease enemy relative level";
            _decreaseLevel.Anchor = AnchorStyles.None;
            _decreaseLevel.Width = 56;
            _decreaseLevel.MinimumSize = new Size(56, MidsSettingsButton.LogicalHeight);
            _decreaseLevel.Padding = new Padding(0, 0, 0, 4);
            _decreaseLevel.Font = new Font(Font.FontFamily, 12F, FontStyle.Bold);
            _decreaseLevel.TextAlign = ContentAlignment.MiddleCenter;
            _decreaseLevel.Role = MidsSettingsButtonRole.Immediate;
            _increaseLevel = Button("+", () => ChangeRelativeLevel(1));
            _increaseLevel.Name = "relative-level-plus";
            _increaseLevel.AccessibleName = "Increase enemy relative level";
            _increaseLevel.Anchor = AnchorStyles.None;
            _increaseLevel.Width = 56;
            _increaseLevel.MinimumSize = new Size(56, MidsSettingsButton.LogicalHeight);
            _increaseLevel.Padding = new Padding(0, 0, 0, 4);
            _increaseLevel.Font = new Font(Font.FontFamily, 12F, FontStyle.Bold);
            _increaseLevel.TextAlign = ContentAlignment.MiddleCenter;
            _increaseLevel.Role = MidsSettingsButtonRole.Immediate;
            _relativeValue = TextLabel("+0", "metric");
            _relativeValue.Name = "relative-level-value";
            _relativeValue.TextAlign = ContentAlignment.MiddleCenter;
            _relativeValue.AutoSize = false;
            _relativeValue.Dock = DockStyle.Fill;
            _relativeValue.Margin = new Padding(0, 0, 0, 10);
            _relativeValue.MinimumSize = new Size(0, 52);
            stepper.Controls.Add(_decreaseLevel, 1, 0);
            stepper.Controls.Add(_relativeValue, 2, 0);
            stepper.Controls.Add(_increaseLevel, 3, 0);
            Append(enemy, stepper);
            inputs.Controls.Add(enemy, 1, 0);
            Append(_relativeCard, inputs);

            var receipt = Grid(-22, -48, -23, -7);
            receipt.Name = "level-shift-receipt";
            receipt.Tag = "table-row";
            receipt.Margin = Padding.Empty;
            receipt.MinimumSize = new Size(0, 60);
            var appliedHeading = TextLabel("Applied Build Shifts", "section");
            appliedHeading.Name = "applied-level-shifts-label";
            appliedHeading.AutoSize = false;
            appliedHeading.Dock = DockStyle.Fill;
            appliedHeading.Margin = Padding.Empty;
            appliedHeading.TextAlign = ContentAlignment.MiddleLeft;
            receipt.Controls.Add(appliedHeading, 0, 0);
            _appliedShiftSummary = TextLabel("None", "text");
            _appliedShiftSummary.Name = "applied-level-shifts";
            _appliedShiftSummary.AutoSize = false;
            _appliedShiftSummary.Dock = DockStyle.Fill;
            _appliedShiftSummary.Margin = Padding.Empty;
            _appliedShiftSummary.TextAlign = ContentAlignment.MiddleLeft;
            receipt.Controls.Add(_appliedShiftSummary, 1, 0);
            var effectiveHeading = TextLabel("Effective Enemy Level", "section");
            effectiveHeading.Name = "effective-relative-level-label";
            effectiveHeading.AutoSize = false;
            effectiveHeading.Dock = DockStyle.Fill;
            effectiveHeading.Margin = Padding.Empty;
            effectiveHeading.TextAlign = ContentAlignment.MiddleRight;
            receipt.Controls.Add(effectiveHeading, 2, 0);
            _effectiveRelativeValue = TextLabel("+0", "metric");
            _effectiveRelativeValue.Name = "effective-relative-level";
            _effectiveRelativeValue.AutoSize = false;
            _effectiveRelativeValue.Dock = DockStyle.Fill;
            _effectiveRelativeValue.Margin = new Padding(0, 0, 0, 8);
            _effectiveRelativeValue.MinimumSize = new Size(0, 52);
            _effectiveRelativeValue.TextAlign = ContentAlignment.MiddleLeft;
            receipt.Controls.Add(_effectiveRelativeValue, 3, 0);
            Append(_relativeCard, receipt);
            _levelShiftHelp = TextLabel(string.Empty, "muted");
            _levelShiftHelp.Name = "level-shift-help";
            Append(_relativeCard, _levelShiftHelp);
            Append(page, _relativeCard);
            Append(page, Card("Your archetype mechanic",
                "Only the selected archetype's supported scenario mechanic appears in the sidebar. Power-local sliders and inherent toggles remain on the build."));
        }

        private void CreatePlayerPage()
        {
            var page = Page("Player", "Assumptions about your character, not the enemy or pets.");
            var vitals = Grid(-34, -33, -33);
            vitals.Name = "player-vitals";
            vitals.Controls.Add(VitalTile("Health", "Player HP", "player-hp", () => State.CombatContextSettings.PlayerSettings.HpPercent, value =>
            {
                var player = State.CombatContextSettings.PlayerSettings;
                player.HpPercent = value;
                player.IsAlive = value > 0;
                if (value > 0) _lastPositiveHp = value;
            }), 0, 0);
            vitals.Controls.Add(VitalTile("Endurance", "Player endurance", "player-endurance", () => State.CombatContextSettings.PlayerSettings.EndPercent,
                value => State.CombatContextSettings.PlayerSettings.EndPercent = value), 1, 0);
            var status = MetricTile("Player", "Status", out var alive);
            _readControls.Add(() => alive.Text = State.CombatContextSettings.PlayerSettings.IsAlive ? "Alive" : "Defeated");
            Append(status, Check("Alive", "player-alive", () => State.CombatContextSettings.PlayerSettings.IsAlive, value =>
            {
                var player = State.CombatContextSettings.PlayerSettings;
                if (!value && player.HpPercent > 0) _lastPositiveHp = player.HpPercent;
                player.IsAlive = value;
                player.HpPercent = value ? Math.Max(1, _lastPositiveHp) : 0;
            }));
            vitals.Controls.Add(status, 2, 0);
            Append(page, vitals);
            Append(page, Check("Near Ground", "player-near-ground", () => State.CombatContextSettings.PlayerSettings.NearGround,
                value => State.CombatContextSettings.PlayerSettings.NearGround = value));

        }

        private void CreateTargetPage()
        {
            var page = Page("Enemy Target", string.Empty);
            _classificationCard = Card(string.Empty, string.Empty);
            _classificationCard.Name = "pve-enemy-classification";
            var combo = DropDown("enemy-classification");
            foreach (var profile in CombatTargetProfiles.GetAll()) combo.Items.Add(new TargetProfileOption(profile.Id, profile.DisplayName));
            combo.SelectedIndexChanged += (_, _) =>
            {
                if (combo.SelectedItem is TargetProfileOption profile)
                    CommitScenario(() => State.CombatContextSettings.TargetSettings.ProfileId = (int)profile.Id);
            };
            _readControls.Add(() => combo.SelectedItem = combo.Items.OfType<TargetProfileOption>()
                .FirstOrDefault(profile => (int)profile.Id == State.CombatContextSettings.TargetSettings.ProfileId));
            var identity = Grid(42, -45, -55);
            identity.Controls.Add(IconBox("Enemy Target", 34), 0, 0);
            var choice = Stack();
            Append(choice, TextLabel("Enemy Classification", "section"));
            Append(choice, combo);
            identity.Controls.Add(choice, 1, 0);
            var guidance = TextLabel("Used by supported enemy rank, class and tag checks. This does not load an enemy build, defenses, resistances, or AI.", "muted");
            guidance.Margin = new Padding(18, 2, 2, 2);
            guidance.Anchor = AnchorStyles.Left;
            identity.Controls.Add(guidance, 2, 0);
            Append(_classificationCard, identity);
            Append(page, _classificationCard);
            _pvpIdentityCard = Card("Enemy Player", "A hostile player character. PvP is selected in the main planner; NPC classifications and PvE level differences do not apply.");
            _pvpIdentityCard.Name = "pvp-enemy-identity";
            Append(page, _pvpIdentityCard);
            var vitals = Grid(-50, -50);
            vitals.Name = "target-vitals";
            vitals.Controls.Add(VitalTile("Health", "Enemy HP", "target-hp", () => State.CombatContextSettings.TargetSettings.HpPercent,
                value => State.CombatContextSettings.TargetSettings.HpPercent = value), 0, 0);
            vitals.Controls.Add(VitalTile("Endurance", "Enemy endurance", "target-endurance", () => State.CombatContextSettings.TargetSettings.EndPercent,
                value => State.CombatContextSettings.TargetSettings.EndPercent = value), 1, 0);
            Append(page, vitals);
            var condition = Card("Enemy Status", "Apply only the enemy conditions to assume in this scenario. These do not describe a complete opponent build.");
            var statuses = Grid(-34, -33, -33);
            statuses.Name = "target-status-grid";
            AddCell(statuses, Check("Near Ground", "target-near-ground", () => State.CombatContextSettings.TargetSettings.NearGround,
                value => State.CombatContextSettings.TargetSettings.NearGround = value));
            AddCell(statuses, Check("Held", "target-held", () => State.CombatContextSettings.TargetSettings.Held,
                value => State.CombatContextSettings.TargetSettings.Held = value));
            AddCell(statuses, Check("Immobilized", "target-immobilized", () => State.CombatContextSettings.TargetSettings.Immobilized,
                value => State.CombatContextSettings.TargetSettings.Immobilized = value));
            AddCell(statuses, Check("Stunned", "target-stunned", () => State.CombatContextSettings.TargetSettings.Stunned,
                value => State.CombatContextSettings.TargetSettings.Stunned = value));
            AddCell(statuses, Check("Terrorized", "target-terrorized", () => State.CombatContextSettings.TargetSettings.Terrorized,
                value => State.CombatContextSettings.TargetSettings.Terrorized = value));
            AddCell(statuses, Check("Slept Recently", "target-slept", () => State.CombatContextSettings.TargetSettings.SleptRecently,
                value => State.CombatContextSettings.TargetSettings.SleptRecently = value));
            AddCell(statuses, Check("Disintegrating", "target-disintegrating", () => State.CombatContextSettings.TargetSettings.Disintegrating,
                value => State.CombatContextSettings.TargetSettings.Disintegrating = value));
            Append(condition, statuses);
            Append(page, condition);

            var focusFire = Card("Mercenary Focus Fire",
                "Assume the selected Mercenary attack marked this enemy in the last 30 seconds. " +
                "Its matching henchman damage branch gains 3.33%. Mids does not simulate attacks or uptime.");
            focusFire.Name = "mercenary-focus-fire-card";
            var focusFireChoice = DropDown("mercenary-focus-fire-attack");
            focusFireChoice.SelectedIndexChanged += (_, _) =>
            {
                if (focusFireChoice.SelectedItem is FocusFireOption option)
                    CommitScenario(() => State.CombatContextSettings.MercenaryFocusFireAttack = option.Attack);
            };
            _readControls.Add(() =>
            {
                var build = MidsContext.Character?.CurrentBuild;
                focusFire.Visible = MercenaryFocusFirePlanner.HasAnyOwnerPower(build);
                focusFireChoice.Items.Clear();
                focusFireChoice.Items.Add(new FocusFireOption(MercenaryFocusFireAttack.None, "No mark assumed"));
                foreach (var attack in Enum.GetValues<MercenaryFocusFireAttack>().Skip(1)
                             .Where(attack => MercenaryFocusFirePlanner.HasOwnerPower(build, attack)))
                    focusFireChoice.Items.Add(new FocusFireOption(attack, attack switch
                    {
                        MercenaryFocusFireAttack.M30Grenade => "M30 Grenade",
                        _ => attack.ToString()
                    }));
                focusFireChoice.SelectedItem = focusFireChoice.Items.OfType<FocusFireOption>()
                    .FirstOrDefault(option => option.Attack == State.CombatContextSettings.MercenaryFocusFireAttack)
                    ?? focusFireChoice.Items[0];
            });
            Append(focusFire, focusFireChoice);
            Append(page, focusFire);
        }

        private void CreateTeamPage()
        {
            Page("Team", "The roster is shared with your archetype mechanic. One In Range assumption replaces distance entry.");
            _rosterMounts["Team"] = _pages["Team"].Layout;
            _rosterCard = Card("Teammate Inputs", "Range is specific to this mechanic. Your character is counted in team size, never as a teammate row.");
            _rosterCard.Name = "shared-team-roster";
            _rosterSummary = TextLabel(string.Empty, "muted");
            _rosterRows = Stack();
            _rosterRows.Name = "team-rows";
            Append(_rosterCard, _rosterRows);
            _addTeammate = Button("Add teammate", () => CommitScenario(() =>
            {
                if (State.TeamRoster.Count < TeamContextDefaults.MaxTeammates) State.TeamRoster.Add(new());
            }));
            _addTeammate.Name = "add-teammate";
            _addTeammate.Width = 150;
            var footer = Grid(-100, 154);
            _rosterSummary.Anchor = AnchorStyles.Left;
            footer.Controls.Add(_rosterSummary, 0, 0);
            footer.Controls.Add(_addTeammate, 1, 0);
            Append(_rosterCard, footer);
            Append(_pages["Team"].Layout, _rosterCard);
        }

        private void CreateMechanicPages()
        {
            var defiance = Page("Defiance", "Declare active grants from eligible powers taken in this build. Mids does not simulate an attack sequence.");
            Append(defiance, ResultStrip("defiance-results", ("defiance-bonus", "Current Bonus", "Defiance"), ("defiance-sources", "Active Sources", "layers")));
            var defianceCard = Card("Active Contributors", "Choose the active grant count for each taken power. Contributions use the imported power payloads.");
            _mechanicSummary = _resultValues["defiance-bonus"];
            _defianceRows = Stack();
            Append(defianceCard, _defianceRows);
            Append(defiance, defianceCard);

            var assassination = Page("Assassination", "Assassin's Focus and nearby teammates. From Hide remains on its inherent-grid control.");
            Append(assassination, ResultStrip("assassination-results", ("focus-bonus", "Focus Chance Bonus", "Assassination"), ("team-crit", "Team Critical Chance", "Team")));
            var focus = Card("Assassin's Focus", "Declare the current stack count.");
            Append(focus, Slider("Focus stacks", "focus-stacks", () => State.CombatContextSettings.Assassination.FocusStacks,
                value => State.CombatContextSettings.Assassination.FocusStacks = value, AssassinationPlanner.MaxFocusStacks, false));
            _assassinationSummary = TextLabel(string.Empty, "value");
            Append(focus, _assassinationSummary);
            Append(assassination, focus);
            AddRosterMount("Assassination");

            var opportunity = Page("Opportunity", "Declare the current meter. Power-local controls remain on their powers.");
            var meter = Card("Opportunity meter", "Uses the loaded package's supported Opportunity control.");
            Append(meter, Slider("Meter", "opportunity-meter", () => State.CombatContextSettings.Opportunity.MeterPercent,
                value => State.CombatContextSettings.Opportunity.MeterPercent = value));
            _opportunitySummary = TextLabel(string.Empty, "value");
            Append(meter, _opportunitySummary);
            Append(opportunity, meter);

            foreach (var name in new[] { "Vigilance", "Cosmic Balance", "Dark Sustenance" })
            {
                var page = Page(name, string.Empty);
                if (name == "Vigilance")
                    Append(page, ResultStrip("vigilance-results", ("vigilance-damage", "Damage Bonus", "Vigilance"), ("vigilance-endurance", "Endurance Discount", "Endurance")));
                AddRosterMount(name);
                if (name != "Vigilance")
                {
                    Append(page, TextLabel("Calculated Result", "section"));
                    Append(page, ResultStrip(name + "-results", (name + "-damage", "Damage", "Vigilance"), (name + "-resistance", "Damage Resistance", "Defiance"),
                        (name + "-control", "Control", "Dark Sustenance"), (name + "-recharge", "Recharge-slow Resistance", "Endurance")));
                }
                var summary = TextLabel(string.Empty, "muted");
                _computedSummaries[name] = summary;
                Append(page, summary);
            }
        }

        private void AddRosterMount(string name)
        {
            var mount = Stack();
            _rosterMounts[name] = mount;
            Append(_pages[name].Layout, mount);
        }

        public void RefreshFromConfig()
        {
            if (_shuttingDown || IsDisposed || _refreshing) return;
            _refreshing = true;
            try
            {
                if (!ReferenceEquals(_observedCharacter, MidsContext.Character))
                {
                    if (_observedCharacter != null) _observedCharacter.AlignmentChanged -= CharacterOnAlignmentChanged;
                    _observedCharacter = MidsContext.Character;
                    if (_observedCharacter != null) _observedCharacter.AlignmentChanged += CharacterOnAlignmentChanged;
                    _rosterShape = _defianceShape = string.Empty;
                }
                _mechanic = ResolveMechanic();
                Text = IsPvp ? "Combat Context — PvP" : "Combat Context — PvE";
                _modeSummary.Text = IsPvp ? "Enemy Player · PvP Rules" : "Enemy NPC · PvE Rules";
                if (!IsPageAvailable(_selectedPage)) _selectedPage = "Encounter";
                foreach (var (name, button) in _navigation)
                {
                    button.Visible = IsPageAvailable(name);
                    button.Tag = name == _selectedPage ? "nav-selected" : null;
                    button.Invalidate();
                }
                _mechanicHeading.Visible = _mechanic != null;
                // Native handle creation during hide/show can move a label ahead of a UserControl.
                // Keep the shared Team item outside the archetype group on every refresh.
                _mechanicHeading.Parent!.Controls.SetChildIndex(_mechanicHeading, 4);
                _relativeCard.Visible = !IsPvp;
                _classificationCard.Visible = !IsPvp;
                _pvpIdentityCard.Visible = IsPvp;
                CombatContextState.Normalize(State);
                var combatContext = DatabaseAPI.GetPlannerRuleset().ResolveStaticCombatContext(MidsContext.Config);
                var delta = combatContext.SelectedEnemyRelativeLevel;
                _relativeValue.Text = Signed(delta);
                _effectiveRelativeValue.Text = Signed(combatContext.EffectiveEnemyRelativeLevel);
                var (minimumLevel, _) = ConfigData.GetEnemyRelativeLevelBounds();
                var maximumLevel = DatabaseAPI.GetLevelShiftEnemyRelativeMaximum(combatContext.LevelShiftRules);
                _decreaseLevel.Enabled = !IsPvp && delta > minimumLevel;
                _increaseLevel.Enabled = !IsPvp && delta < maximumLevel;
                _appliedShiftSummary.Text = AppliedShiftSummary(combatContext);
                _levelShiftHelp.Text = LevelShiftHelp(combatContext);
                _encounterSummary.Text = IsPvp
                    ? $"{(State.InCombat ? "In Combat" : "Out of Combat")} · Enemy Player · PvP Rules\nEnemy classification and PvE relative level are not applied."
                    : $"{(State.InCombat ? "In Combat" : "Out of Combat")} · {CombatTargetProfiles.GetDisplayName(State.CombatContextSettings.TargetSettings.ProfileId)} · Enemy {Signed(delta)} · Effective {Signed(combatContext.EffectiveEnemyRelativeLevel)}";
                _enemySummary.Text = IsPvp ? "Enemy Player\nPvP Rules" : $"Enemy {Signed(delta)} · Effective {Signed(combatContext.EffectiveEnemyRelativeLevel)}\n{CombatTargetProfiles.GetDisplayName(State.CombatContextSettings.TargetSettings.ProfileId)} · PvE";
                _teamSummary.Text = UsesTeam ? $"Team of {State.TeamRoster.Count + 1}\n{State.TeamRoster.Count(slot => slot.InRange)} teammates in range" : _mechanic != null
                    ? $"{MidsContext.Character?.Archetype?.DisplayName}\n{_mechanic}" : "No team context\nrequired";
                var player = State.CombatContextSettings.PlayerSettings;
                _playerSummary.Text = $"Player {(player.IsAlive ? "Alive" : "Defeated")} · {(State.InCombat ? "In Combat" : "Out of Combat")}\n{player.HpPercent}% HP · {player.EndPercent}% End";
                foreach (var update in _readControls) update();
                UpdateRoster();
                UpdateDefiance();
                UpdateComputedSummaries();
                PlaceRoster();
                foreach (var (name, page) in _pages) page.Host.Visible = name == _selectedPage;
                _pages[_selectedPage].Host.BringToFront();
                _clearPage.Enabled = true;
                _toolTip.SetToolTip(_clearPage, UsesTeam && (_selectedPage == "Team" || _selectedPage == _mechanic)
                    ? "Resets this page, including the shared Team roster."
                    : "Restores this page's scenario inputs to defaults.");
            }
            finally { _refreshing = false; }
        }

        private string? ResolveMechanic()
        {
            var build = MidsContext.Character?.CurrentBuild;
            var archetype = MidsContext.Character?.Archetype ?? MidsContext.Archetype;
            if (build == null || archetype == null) return null;
            var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            if (runtime.TryGetControlByBehavior("computed-defiance", out var defiance) && runtime.ShouldAutoGrantPower(build, defiance.Power)) return "Defiance";
            if (ComputedTeamInherentPlanner.SupportsCurrentContext()) return "Vigilance";
            if (AssassinationPlanner.SupportsCurrentContext(build)) return "Assassination";
            if (OpportunityPlanner.SupportsCurrentContext()) return "Opportunity";
            var kheldianKind = KheldianTeamPlanner.GetKind(archetype);
            if (kheldianKind != KheldianInherentKind.None &&
                DatabaseAPI.GetPowerByFullName(KheldianTeamPlanner.GetPowerFullName(kheldianKind)) != null)
                return KheldianTeamPlanner.GetDisplayName(kheldianKind);
            return null;
        }

        private bool IsPageAvailable(string page) => page is "Encounter" or "Player" or "Enemy Target" ||
            page == "Team" && UsesTeam || page == _mechanic;

        private void SelectPage(string page)
        {
            _selectedPage = IsPageAvailable(page) ? page : "Encounter";
            RefreshFromConfig();
        }

        private void PlaceRoster()
        {
            var destination = UsesTeam && _selectedPage == _mechanic ? _rosterMounts[_mechanic!] : _rosterMounts["Team"];
            if (ReferenceEquals(_rosterCard.Parent, destination)) return;
            _rosterCard.Parent?.Controls.Remove(_rosterCard);
            Append(destination, _rosterCard);
        }

        private void UpdateRoster()
        {
            var state = State;
            var definitions = CombatContextState.GetAvailableTeammateArchetypes();
            var shape = $"{UsesComposition}:{UsesTeammateHp}:{state.TeamRoster.Count}:" +
                string.Join("|", definitions.Select(item => item.Key));
            if (shape != _rosterShape)
            {
                _rosterShape = shape;
                _readRoster.Clear();
                DisposeChildren(_rosterRows);
                var columns = UsesComposition || UsesTeammateHp ? new float[] { 34, -38, -62, 84, 76 } : new float[] { 34, -100, 84, 76 };
                var headings = UsesComposition || UsesTeammateHp
                    ? new[] { "", "Teammate", UsesComposition ? "Archetype" : "HP", "In Range", "" }
                    : new[] { "", "Teammate", "In Range", "" };
                Append(_rosterRows, TableHeading(columns, headings));
                for (var index = 0; index < state.TeamRoster.Count; index++)
                {
                    var rowIndex = index;
                    var row = Grid(columns);
                    row.Name = $"teammate-{index}";
                    row.Tag = "table-row";
                    row.Margin = new Padding(0, 0, 0, 3);
                    row.Controls.Add(IconBox("Player", 28), 0, 0);
                    var label = TextLabel($"Teammate {index + 1}", "text");
                    label.Anchor = AnchorStyles.Left;
                    row.Controls.Add(label, 1, 0);
                    if (UsesComposition)
                    {
                        var choice = DropDown($"teammate-archetype-{index}");
                        choice.Items.Add(new TeammateArchetypeOption(string.Empty, "Choose archetype"));
                        foreach (var definition in definitions) choice.Items.Add(new TeammateArchetypeOption(definition.Key, definition.DisplayName));
                        choice.SelectedIndexChanged += (_, _) =>
                        {
                            if (choice.SelectedItem is TeammateArchetypeOption selected)
                                CommitScenario(() => State.TeamRoster[rowIndex].Archetype = selected.Value);
                        };
                        _readRoster.Add(() => choice.SelectedItem = choice.Items.OfType<TeammateArchetypeOption>()
                            .FirstOrDefault(item => item.Value.Equals(State.TeamRoster[rowIndex].Archetype, StringComparison.OrdinalIgnoreCase))
                            ?? choice.Items[0]);
                        row.Controls.Add(choice, 2, 0);
                    }
                    if (UsesTeammateHp)
                    {
                        row.Controls.Add(Slider(string.Empty, $"teammate-hp-{index}", () => State.TeamRoster[rowIndex].HpPercent,
                            value => State.TeamRoster[rowIndex].HpPercent = value, updates: _readRoster), 2, 0);
                    }
                    var range = Check(string.Empty, $"teammate-range-{index}", () => State.TeamRoster[rowIndex].InRange,
                        value => State.TeamRoster[rowIndex].InRange = value, _readRoster);
                    range.Anchor = AnchorStyles.None;
                    range.AccessibleName = $"Teammate {index + 1} in range";
                    row.Controls.Add(range, columns.Length - 2, 0);
                    var remove = Button("Remove", () => CommitScenario(() => State.TeamRoster.RemoveAt(rowIndex)));
                    remove.Name = $"remove-teammate-{index}";
                    remove.Width = 72;
                    row.Controls.Add(remove, columns.Length - 1, 0);
                    Append(_rosterRows, row);
                }
                if (state.TeamRoster.Count == 0) Append(_rosterRows, TextLabel("Solo — add a teammate to declare team inputs.", "muted"));
                ApplyTheme();
            }
            foreach (var update in _readRoster) update();
            _rosterSummary.Text = $"Team of {1 + state.TeamRoster.Count} = You + {state.TeamRoster.Count} teammates · {state.TeamRoster.Count(item => item.InRange)} in range";
            _addTeammate.Enabled = state.TeamRoster.Count < TeamContextDefaults.MaxTeammates;
        }

        private void UpdateDefiance()
        {
            // Resolve synchronizes its input; use a detached copy during read-only UI refresh.
            var settings = CombatContextState.CloneCombatContext(State.CombatContextSettings).Defiance;
            var resolution = _mechanic == "Defiance"
                ? DefiancePlanner.Resolve(MidsContext.Character?.CurrentBuild, settings)
                : new DefianceResolution();
            var shape = string.Join("|", resolution.Contributors.Select(item =>
                $"{item.Descriptor.SourcePowerFullName}:{item.Descriptor.ResolvedPowerFullName}:{item.Descriptor.MaxActiveCount}"));
            if (shape != _defianceShape || _defianceRows.Controls.Count == 0)
            {
                _defianceShape = shape;
                _readDefiance.Clear();
                DisposeChildren(_defianceRows);
                Append(_defianceRows, TableHeading([36, -100, 116, 132], ["", "Taken Power", "Active Grants", "Contribution"]));
                foreach (var contributor in resolution.Contributors)
                {
                    var descriptor = contributor.Descriptor;
                    var row = Grid(36, -100, 116, 132);
                    row.Tag = "table-row";
                    row.Controls.Add(IconBox("Encounter", 30, descriptor.SourcePowerFullName), 0, 0);
                    var description = TextLabel(descriptor.SourceDisplayName, "text");
                    description.Anchor = AnchorStyles.Left;
                    _toolTip.SetToolTip(description, $"+{descriptor.Magnitude * 100:0.##}% per grant · {descriptor.Duration:0.##}s");
                    row.Controls.Add(description, 1, 0);
                    var count = new NumericUpDown
                    {
                        Name = "defiance-" + descriptor.SourcePowerFullName, Minimum = 0,
                        Maximum = descriptor.MaxActiveCount, Anchor = AnchorStyles.Left, Width = 90,
                        Margin = new Padding(6, 8, 8, 8), Font = Font,
                        AccessibleName = descriptor.SourceDisplayName + " active grant count"
                    };
                    count.ValueChanged += (_, _) => CommitScenario(() =>
                        DefiancePlanner.SetActiveCount(State.CombatContextSettings.Defiance, descriptor, (int)count.Value));
                    _readDefiance.Add(() => count.Value = Math.Clamp(State.CombatContextSettings.Defiance.Contributors
                        .FirstOrDefault(item => item.SourcePowerFullName.Equals(descriptor.SourcePowerFullName, StringComparison.OrdinalIgnoreCase))?.ActiveCount ?? 0, 0, descriptor.MaxActiveCount));
                    row.Controls.Add(count, 2, 0);
                    var magnitude = TextLabel(string.Empty, "value");
                    magnitude.Anchor = AnchorStyles.Left;
                    _readDefiance.Add(() => magnitude.Text = $"+{(int)count.Value * descriptor.Magnitude * 100:0.##}%");
                    row.Controls.Add(magnitude, 3, 0);
                    Append(_defianceRows, row);
                }
                if (resolution.Contributors.Count == 0) Append(_defianceRows, TextLabel("Take an eligible power to declare its active Defiance grants.", "muted"));
                ApplyTheme();
            }
            foreach (var update in _readDefiance) update();
            _mechanicSummary.Text = $"+{resolution.TotalMagnitude * 100:0.##}%";
            _resultValues["defiance-sources"].Text = resolution.ActiveContributorCount.ToString();
        }

        private void UpdateComputedSummaries()
        {
            var config = MidsContext.Config!;
            var focus = State.CombatContextSettings.Assassination.FocusStacks;
            _resultValues["focus-bonus"].Text = $"+{AssassinationPlanner.GetFocusChanceBonusMagnitude(focus) * 100:0.##}%";
            _resultValues["team-crit"].Text = $"+{AssassinationPlanner.GetTeamCritChanceBonusMagnitude(State.TeamRoster.Count(slot => slot.InRange)) * 100:0.##}%";
            _assassinationSummary.Text = $"Focus: {focus} / {AssassinationPlanner.MaxFocusStacks}. Team critical chance follows the supported rule, including the caster.";
            _opportunitySummary.Text = OpportunityPlanner.IsReady(State.CombatContextSettings.Opportunity.MeterPercent) ? "Opportunity ready" : "Opportunity not ready";
            foreach (var name in new[] { "Cosmic Balance", "Dark Sustenance" })
            {
                if (_mechanic != name) continue;
                var computed = KheldianTeamPlanner.GetComputedState(config);
                _resultValues[name + "-damage"].Text = $"+{computed.DamageMagnitude * 100:0.##}%";
                _resultValues[name + "-resistance"].Text = $"+{computed.ResistanceMagnitude * 100:0.##}%";
                _resultValues[name + "-control"].Text = IsPvp ? $"+{computed.MezResistanceMagnitude * 100:0.##}%" : $"+{computed.MezProtectionMagnitude:0.##}";
                _resultValues[name + "-recharge"].Text = $"+{computed.RechargeSlowResistanceMagnitude * 100:0.##}%";
                _computedSummaries[name].Text = $"Qualifying in-range contributors after caps — Damage: {computed.DamageContributors} · Resistance: {computed.ResistanceContributors} · Control: {computed.ControlContributors} · Recharge: {computed.RechargeContributors}.\n" +
                    (IsPvp ? "Control is mez resistance in PvP." : "Control is mez protection in PvE.");
            }
            if (_mechanic == "Vigilance")
            {
                _resultValues["vigilance-damage"].Text = "—";
                _resultValues["vigilance-endurance"].Text = "—";
                var toon = MidsContext.Character;
                var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
                if (runtime.TryGetComputedTeamPowers(toon?.Archetype, out var main, out var adjustment))
                {
                    var buffed = (toon as Toon)?.LastCalculationSnapshot?.PlayerActorSnapshot?.BuffedPowers
                        .FirstOrDefault(power => power.FullName == main.FullName);
                    var damage = buffed?.Effects.Where(effect => effect.EffectType == Enums.eEffectType.DamageBuff && effect.CanInclude() && effect.PvXInclude())
                        .Select(effect => effect.BuffedMag).DefaultIfEmpty(0f).Max() ?? 0f;
                    var payload = ComputedTeamInherentPlanner.CreateTeamAdjustmentPower(config);
                    var discount = payload?.Effects.Where(effect => effect.EffectType == Enums.eEffectType.EnduranceDiscount && effect.PvXInclude())
                        .Select(effect => Expressions.Parse(effect, Expressions.ExpressionType.Magnitude, out _)).DefaultIfEmpty(0f).Sum() ?? 0f;
                    var applies = adjustment.Effects.Any(effect => effect.PvXInclude());
                    _resultValues["vigilance-damage"].Text = buffed == null ? "—" : $"{damage * 100:0.##}%";
                    _resultValues["vigilance-endurance"].Text = applies ? $"{discount * 100:0.##}%" : "Not applicable";
                    _computedSummaries["Vigilance"].Text = (buffed == null ? "Damage bonus awaits the current build calculation. " : "") +
                        (applies ? "Teammate adjustment follows the loaded package." : "Teammate adjustment is not applicable in this mode in the loaded package; PvE verification remains pending.");
                }
            }
        }

        private void ChangeRelativeLevel(int step)
        {
            if (IsPvp) return;
            CommitScenario(() => State.EnemyRelativeLevel = CombatContextState.ClampEnemyRelativeLevelForRules(
                State.EnemyRelativeLevel + step,
                State.LevelShiftRules));
        }

        private static string AppliedShiftSummary(PlannerCombatContext context)
        {
            if (context.LevelShiftRules == CombatContextState.NoLevelShiftRules)
                return "Disabled for this encounter";

            var shifts = new List<string>();
            if (context.AlphaLevelShift > 0) shifts.Add($"Alpha +{context.AlphaLevelShift}");
            if (context.LevelShiftRules == CombatContextState.IncarnateLevelShiftRules)
            {
                if (context.LoreLevelShift > 0) shifts.Add($"Lore +{context.LoreLevelShift}");
                if (context.DestinyLevelShift > 0) shifts.Add($"Destiny +{context.DestinyLevelShift}");
            }
            return shifts.Count == 0 ? "None selected in this build" : string.Join(" · ", shifts);
        }

        private static string LevelShiftHelp(PlannerCombatContext context) =>
            context.LevelShiftRules switch
            {
                CombatContextState.AlphaEligibleLevelShiftRules =>
                    "Alpha-Eligible applies a qualifying Alpha shift selected in this build. Enemy levels up to +5.",
                CombatContextState.IncarnateLevelShiftRules =>
                    "Incarnate applies qualifying Alpha, Lore, and Destiny shifts selected in this build. Enemy levels up to +7.",
                _ => "No Shifts applies no Incarnate level shift. Enemy levels up to +5."
            };

        private void CommitScenario(Action edit)
        {
            if (_refreshing || _committing || _shuttingDown) return;
            var changed = false;
            _committing = true;
            try
            {
                var state = State;
                var before = Serializer.GetSerializer().Serialize(state);
                edit();
                CombatContextState.Normalize(state);
                if (before == Serializer.GetSerializer().Serialize(state)) return;
                changed = true;
                _markModified();
                SynchronizeLinkedVariables();
            }
            finally
            {
                _committing = false;
                RefreshFromConfig();
                if (changed) QueueScenarioRefresh();
            }
        }

        private void QueueScenarioRefresh()
        {
            _scenarioRefreshTimer.Stop();
            _scenarioRefreshTimer.Start();
        }

        internal void FlushPendingScenarioRefresh()
        {
            if (!_scenarioRefreshTimer.Enabled) return;
            _scenarioRefreshTimer.Stop();
            if (_shuttingDown || IsDisposed) return;
            _refreshInfo();
        }

        private void SynchronizeLinkedVariables()
        {
            var context = State.CombatContextSettings;
            var values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["cfg.player.hp"] = context.PlayerSettings.HpPercent,
                ["cfg.player.end"] = context.PlayerSettings.EndPercent,
                ["cfg.player.isalive"] = context.PlayerSettings.IsAlive ? 1 : 0,
                ["cfg.player.nearground"] = context.PlayerSettings.NearGround ? 1 : 0,
                ["cfg.target.hp"] = context.TargetSettings.HpPercent,
                ["cfg.target.end"] = context.TargetSettings.EndPercent,
                ["cfg.target.nearground"] = context.TargetSettings.NearGround ? 1 : 0,
                ["cfg.target.profileid"] = context.TargetSettings.ProfileId,
                ["cfg.target.held"] = context.TargetSettings.Held ? 1 : 0,
                ["cfg.target.immobilized"] = context.TargetSettings.Immobilized ? 1 : 0,
                ["cfg.target.stunned"] = context.TargetSettings.Stunned ? 1 : 0,
                ["cfg.target.terrorized"] = context.TargetSettings.Terrorized ? 1 : 0,
                ["cfg.target.sleptrecently"] = context.TargetSettings.SleptRecently ? 1 : 0,
                ["cfg.target.vulnerabilityactive"] = context.TargetSettings.VulnerabilityActive ? 1 : 0,
                ["cfg.target.disintegrating"] = context.TargetSettings.Disintegrating ? 1 : 0,
                ["cfg.target.opportunitystate"] = context.TargetSettings.OpportunityState
            };
            foreach (var entry in MidsContext.Character?.CurrentBuild?.Powers ?? [])
            {
                if (entry?.Power is not { VariableEnabled: true } power) continue;
                foreach (Match match in Regex.Matches(power.DescLong ?? string.Empty, @"\{link:([a-zA-Z0-9.\-_]+)\}"))
                    if (values.TryGetValue(match.Groups[1].Value, out var value)) entry.VariableValue = value;
            }
        }

        public void FeedbackUpdate(string settingName, float value)
        {
            if (_refreshing || _committing) return;
            CommitScenario(() =>
            {
                var context = State.CombatContextSettings;
                var number = (int)Math.Round(value);
                switch (settingName.ToLowerInvariant())
                {
                    case "cfg.player.hp":
                        context.PlayerSettings.HpPercent = number;
                        context.PlayerSettings.IsAlive = number > 0;
                        if (number > 0) _lastPositiveHp = number;
                        break;
                    case "cfg.player.end": context.PlayerSettings.EndPercent = number; break;
                    case "cfg.player.isalive": context.PlayerSettings.IsAlive = number != 0; break;
                    case "cfg.player.nearground": context.PlayerSettings.NearGround = number != 0; break;
                    case "cfg.target.hp": context.TargetSettings.HpPercent = number; break;
                    case "cfg.target.end": context.TargetSettings.EndPercent = number; break;
                    case "cfg.target.nearground": context.TargetSettings.NearGround = number != 0; break;
                    case "cfg.target.profileid": context.TargetSettings.ProfileId = number; break;
                    case "cfg.target.held": context.TargetSettings.Held = number != 0; break;
                    case "cfg.target.immobilized": context.TargetSettings.Immobilized = number != 0; break;
                    case "cfg.target.stunned": context.TargetSettings.Stunned = number != 0; break;
                    case "cfg.target.terrorized": context.TargetSettings.Terrorized = number != 0; break;
                    case "cfg.target.sleptrecently": context.TargetSettings.SleptRecently = number != 0; break;
                    case "cfg.target.vulnerabilityactive": context.TargetSettings.VulnerabilityActive = number != 0; break;
                    case "cfg.target.disintegrating": context.TargetSettings.Disintegrating = number != 0; break;
                    case "cfg.target.opportunitystate":
                        context.TargetSettings.OpportunityState = number;
                        context.TargetSettings.VulnerabilityActive = number != 0;
                        break;
                }
            });
        }

        private void ResetScenario(bool all)
        {
            CommitScenario(() =>
            {
                var state = State;
                var context = state.CombatContextSettings;
                if (all)
                {
                    state.LevelShiftRules = CombatContextState.NoLevelShiftRules;
                    state.EnemyRelativeLevel = ConfigData.ClampEnemyRelativeLevel(MidsContext.Config?.DefaultEnemyRelativeLevel ?? 0);
                    state.InCombat = MidsContext.Config?.DefaultInCombat ?? true;
                }
                else if (_selectedPage == "Encounter")
                {
                    state.LevelShiftRules = CombatContextState.NoLevelShiftRules;
                    if (!IsPvp)
                    {
                        state.EnemyRelativeLevel = ConfigData.ClampEnemyRelativeLevel(MidsContext.Config?.DefaultEnemyRelativeLevel ?? 0);
                    }
                    state.InCombat = MidsContext.Config?.DefaultInCombat ?? true;
                }
                if (all || _selectedPage == "Player") { context.PlayerSettings = new(); _lastPositiveHp = 100; }
                if (all || _selectedPage == "Enemy Target")
                {
                    var savedPveProfile = context.TargetSettings.ProfileId;
                    context.TargetSettings = new();
                    context.MercenaryFocusFireAttack = MercenaryFocusFireAttack.None;
                    if (!all && IsPvp) context.TargetSettings.ProfileId = savedPveProfile;
                }
                if (all || _selectedPage == "Defiance") context.Defiance = new();
                if (all || _selectedPage == "Assassination") context.Assassination = new();
                if (all || _selectedPage == "Opportunity") context.Opportunity = new();
                if (all || _selectedPage == "Team" || UsesTeam && _selectedPage == _mechanic) state.TeamRoster.Clear();
            });
        }

        private Control Slider(string title, string name, Func<int> read, Action<int> write, int maximum = 100, bool percent = true, List<Action>? updates = null)
        {
            var row = Grid(title.Length == 0 ? 0 : 130, -100, 54);
            var track = Track(name, read, write, maximum, updates);
            track.AccessibleName = title.Length == 0 ? name : title;
            var value = TextLabel(string.Empty, "value");
            value.Anchor = AnchorStyles.None;
            (updates ?? _readControls).Add(() =>
            {
                value.Text = track.Value + (percent ? "%" : "");
            });
            row.Controls.Add(TextLabel(title, "text"), 0, 0);
            row.Controls.Add(track, 1, 0);
            row.Controls.Add(value, 2, 0);
            return row;
        }

        private MidsTrackBar Track(string name, Func<int> read, Action<int> write, int maximum = 100, List<Action>? updates = null)
        {
            var track = new MidsTrackBar
            {
                Name = name, AccessibleName = name, Minimum = 0, Maximum = maximum,
                SmallChange = 1, LargeChange = maximum > 10 ? 10 : 1, Dock = DockStyle.Fill,
                Height = 30, ShowText = false, ShowValue = false, Margin = new Padding(0, 2, 8, 2),
                AccentColor = Palette.AccentStrong, TrackColor = Palette.Input
            };
            track.ValueChanged += (_, _) => CommitScenario(() => write(track.Value));
            (updates ?? _readControls).Add(() => track.Value = Math.Clamp(read(), 0, maximum));
            return track;
        }

        private TableLayoutPanel VitalTile(string title, string accessibleName, string name, Func<int> read, Action<int> write)
        {
            var tile = MetricTile(title, title, out var value);
            tile.Name = name + "-tile";
            var track = Track(name, read, write);
            track.AccessibleName = accessibleName;
            Append(tile, track);
            _readControls.Add(() => value.Text = read() + "%");
            return tile;
        }

        private TableLayoutPanel SummaryTile(string icon, out Label summary)
        {
            var tile = Card(string.Empty, string.Empty);
            tile.Padding = new Padding(10, 8, 8, 8);
            tile.Margin = new Padding(0, 0, 8, 0);
            var row = Grid(34, -100);
            row.Controls.Add(IconBox(icon, 28), 0, 0);
            summary = TextLabel(string.Empty, "text");
            summary.Margin = new Padding(4, 0, 0, 0);
            row.Controls.Add(summary, 1, 0);
            Append(tile, row);
            tile.Dock = DockStyle.Fill;
            return tile;
        }

        private TableLayoutPanel MetricTile(string icon, string title, out Label value)
        {
            var tile = Card(string.Empty, string.Empty);
            tile.Margin = new Padding(0, 0, 10, 10);
            tile.Padding = new Padding(12, 10, 10, 8);
            var row = Grid(48, -100);
            row.Controls.Add(IconBox(icon, 40), 0, 0);
            var text = Stack();
            Append(text, TextLabel(title, "text"));
            value = TextLabel("—", "metric");
            Append(text, value);
            row.Controls.Add(text, 1, 0);
            Append(tile, row);
            tile.Dock = DockStyle.Fill;
            return tile;
        }

        private TableLayoutPanel ResultStrip(string name, params (string Key, string Title, string Icon)[] items)
        {
            var strip = items.Length > 2 ? Stack() : Grid(-50, -50);
            strip.Name = name;
            foreach (var (key, title, icon) in items)
            {
                if (items.Length > 2)
                {
                    var row = Grid(36, -100, 120);
                    row.Tag = "table-row";
                    row.Name = key + "-tile";
                    row.Margin = new Padding(0, 0, 6, 4);
                    row.Controls.Add(IconBox(icon, 28), 0, 0);
                    var heading = TextLabel(title, "text");
                    heading.Anchor = AnchorStyles.Left;
                    row.Controls.Add(heading, 1, 0);
                    var value = TextLabel("—", "value");
                    value.Name = key;
                    value.Anchor = AnchorStyles.Left;
                    row.Controls.Add(value, 2, 0);
                    _resultValues[key] = value;
                    Append(strip, row);
                    continue;
                }
                var tile = MetricTile(icon, title, out var label);
                tile.Name = key + "-tile";
                label.Name = key;
                _resultValues[key] = label;
                AddCell(strip, tile);
            }
            return strip;
        }

        private TableLayoutPanel TableHeading(float[] columns, string[] headings)
        {
            var header = Grid(columns);
            header.Tag = "table-header";
            for (var i = 0; i < headings.Length; i++) header.Controls.Add(TextLabel(headings[i], "text"), i, 0);
            return header;
        }

        private static void AddCell(TableLayoutPanel grid, Control control)
        {
            var index = grid.Controls.Count;
            var row = index / grid.ColumnCount;
            grid.RowCount = row + 1;
            while (grid.RowStyles.Count <= row) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (control is CheckBox) control.Dock = DockStyle.Top;
            grid.Controls.Add(control, index % grid.ColumnCount, row);
        }

        private CheckBox Check(string text, string name, Func<bool> read, Action<bool> write, List<Action>? updates = null)
        {
            var check = new CheckBox
            {
                Name = name, Text = text, AccessibleName = text, AutoSize = false, Tag = "text",
                Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat,
                Margin = new Padding(2, 4, 8, 4), Padding = Padding.Empty, Font = Font,
                Width = TextRenderer.MeasureText(text, Font).Width + 36, Height = 30
            };
            check.FlatAppearance.BorderSize = 0;
            void FitLabel()
            {
                var scale = check.Font.Size / 9.75f;
                var needed = TextRenderer.MeasureText(check.Text, check.Font, new Size(Math.Max(1, check.Width - (int)(27 * scale)), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                var height = Math.Max((int)(30 * scale), needed.Height + (int)(6 * scale));
                if (check.Height != height) check.Height = height;
            }
            check.SizeChanged += (_, _) => FitLabel();
            check.FontChanged += (_, _) => FitLabel();
            // Keep the native checkbox's focus, accessibility and keyboard behavior; paint its
            // existing surface with the same outlined check treatment as the approved mock.
            check.Paint += (_, args) =>
            {
                var background = check.Parent;
                while (background?.BackColor.A < 255) background = background.Parent;
                args.Graphics.Clear(background?.BackColor ?? Palette.Page);
                var scale = check.Font.Size / 9.75f;
                var size = (int)(18 * scale);
                var box = new Rectangle(1, (check.Height - size) / 2, size, size);
                using var fill = new SolidBrush(Palette.Input);
                using var outline = new Pen(check.Enabled ? Palette.AccentStrong : Palette.DisabledText, Math.Max(1, scale));
                args.Graphics.FillRectangle(fill, box);
                args.Graphics.DrawRectangle(outline, box);
                if (check.Checked)
                {
                    using var tick = new Pen(Palette.Focus, Math.Max(2, 2 * scale)) { LineJoin = LineJoin.Round };
                    args.Graphics.DrawLines(tick, [new PointF(box.Left + size * .2f, box.Top + size * .52f), new PointF(box.Left + size * .43f, box.Top + size * .75f), new PointF(box.Left + size * .83f, box.Top + size * .23f)]);
                }
                TextRenderer.DrawText(args.Graphics, check.Text, check.Font,
                    new Rectangle((int)(27 * scale), 0, Math.Max(0, check.Width - (int)(27 * scale)), check.Height),
                    check.Enabled ? Palette.Text : Palette.DisabledText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                if (check.Focused) ControlPaint.DrawFocusRectangle(args.Graphics, Rectangle.Inflate(check.ClientRectangle, -1, -1), Palette.Focus, background?.BackColor ?? Palette.Page);
            };
            check.CheckedChanged += (_, _) => CommitScenario(() => write(check.Checked));
            (updates ?? _readControls).Add(() => check.Checked = read());
            return check;
        }

        private MidsDropDownList DropDown(string name) => new()
        {
            Name = name, AccessibleName = name, Dock = DockStyle.Top, Height = 34,
            Margin = new Padding(0, 4, 0, 8), Font = Font
        };

        private MidsSettingsButton Button(string text, Action clicked)
        {
            var button = new MidsSettingsButton
            {
                Text = text, Width = 108, Height = 34,
                Role = MidsSettingsButtonRole.Secondary,
                Margin = new Padding(4, 4, 4, 4), Font = Font, AccessibleName = text, TabStop = true
            };
            button.Click += (_, _) => clicked();
            button.KeyDown += (_, args) =>
            {
                if (args.KeyCode is not (Keys.Enter or Keys.Space)) return;
                args.Handled = args.SuppressKeyPress = true;
                clicked();
            };
            return button;
        }

        private TableLayoutPanel Page(string name, string description)
        {
            var host = new MidsVScrollPanel { Dock = DockStyle.Fill, Name = "page-" + name, Visible = false };
            var layout = Stack();
            host.ContentPanel.Controls.Add(layout);
            Append(layout, TextLabel(name == "Player" ? "Player State" : name, "title"));
            if (!string.IsNullOrWhiteSpace(description)) Append(layout, TextLabel(description, "muted"));
            _pages.Add(name, (host, layout));
            _content.Controls.Add(host);
            return layout;
        }

        private TableLayoutPanel Card(string title, string description)
        {
            var card = Stack();
            card.Tag = "card";
            card.Padding = new Padding(12);
            card.Margin = new Padding(0, 4, 6, 12);
            card.Paint += (_, args) =>
            {
                if (card.Width < 10 || card.Height < 10) return;
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var bounds = new Rectangle(1, 1, card.Width - 3, card.Height - 3);
                var diameter = Math.Min(Math.Min(bounds.Width, bounds.Height), Math.Max(6, (int)(8 * Font.Size / 9.75f)));
                using var path = new GraphicsPath();
                path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
                path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
                path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
                path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
                using var pen = new Pen(Palette.Accent);
                args.Graphics.DrawPath(pen, path);
            };
            if (!string.IsNullOrWhiteSpace(title)) Append(card, TextLabel(title, "section"));
            if (!string.IsNullOrWhiteSpace(description)) Append(card, TextLabel(description, "muted"));
            return card;
        }

        private Label TextLabel(string text, string role)
        {
            var label = new Label
            {
                Text = text, AutoSize = true, Tag = role, Dock = DockStyle.Top, BackColor = Color.Transparent,
                Margin = new Padding(0, 2, 0, role == "title" ? 10 : 5),
                Font = role switch
                {
                    "title" => new Font(Font.FontFamily, 18, FontStyle.Regular),
                    "metric" => new Font(Font.FontFamily, 24, FontStyle.Regular),
                    "section" => new Font(Font.FontFamily, 11, FontStyle.Bold),
                    "value" => new Font(Font, FontStyle.Bold),
                    _ => Font
                }
            };
            return label;
        }

        private static TableLayoutPanel Stack() => Grid(-100);
        private static TableLayoutPanel Grid(params float[] widths)
        {
            var grid = new TableLayoutPanel
            {
                ColumnCount = widths.Length, Dock = DockStyle.Top, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, Padding = Padding.Empty,
                BackColor = Color.Transparent, GrowStyle = TableLayoutPanelGrowStyle.AddRows
            };
            foreach (var width in widths) grid.ColumnStyles.Add(new ColumnStyle(width < 0 ? SizeType.Percent : SizeType.Absolute, Math.Abs(width)));
            return grid;
        }

        private static void Append(TableLayoutPanel parent, Control child)
        {
            var row = parent.Controls.Count;
            parent.RowCount = row + 1;
            if (parent.RowStyles.Count <= row) parent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (child is not CheckBox && child is not System.Windows.Forms.Button) child.Dock = DockStyle.Top;
            parent.Controls.Add(child, 0, row);
        }

        private static void DisposeChildren(TableLayoutPanel parent)
        {
            foreach (var child in parent.Controls.Cast<Control>().ToArray()) child.Dispose();
            parent.Controls.Clear();
            parent.RowStyles.Clear();
            parent.RowCount = 0;
        }

        private Control IconBox(string kind, int size, string? powerFullName = null)
        {
            var icon = new Panel { Width = size, Height = size, Anchor = AnchorStyles.None, Margin = new Padding(0, 3, 5, 3), AccessibleName = kind, Tag = "icon" };
            icon.Paint += (_, args) =>
            {
                if (powerFullName != null && AssetManager.TryGetPowerBitmap(DatabaseAPI.GetPowerByFullName(powerFullName), out var powerImage) && powerImage?.Bitmap != null)
                    args.Graphics.DrawImage(powerImage.Bitmap, icon.ClientRectangle);
                else
                    DrawScenarioIcon(args.Graphics, icon.ClientRectangle, kind == "context" ? UsesTeam || _mechanic == null ? "Team" : _mechanic : kind,
                        kind == "Enemy Target" ? Palette.Error : kind == "healthy" ? Palette.Success : Palette.AccentStrong);
            };
            return icon;
        }

        private void UpdateNavigationIcon(MidsSettingsButton button, string kind)
        {
            var size = Math.Max(18, (int)(22 * button.Font.Size / 9.75f));
            var bitmap = new Bitmap(size, size);
            using (var graphics = Graphics.FromImage(bitmap)) DrawScenarioIcon(graphics, new Rectangle(0, 0, size, size), kind, Palette.Text);
            var previous = button.Image;
            button.Image = bitmap;
            previous?.Dispose();
        }

        private static void DrawScenarioIcon(Graphics graphics, Rectangle bounds, string kind, Color color)
        {
            if (kind is not ("Player" or "Team" or "layers"))
            {
                var glyph = kind switch
                {
                    "Encounter" => MidsTotalsGlyph.SectionCore,
                    "Enemy Target" => MidsTotalsGlyph.DamageLethal,
                    "Defiance" => MidsTotalsGlyph.SectionResistance,
                    "Vigilance" => MidsTotalsGlyph.DamageSmashing,
                    "Assassination" => MidsTotalsGlyph.DamageMelee,
                    "Opportunity" or "Cosmic Balance" => MidsTotalsGlyph.DamageEnergy,
                    "Dark Sustenance" => MidsTotalsGlyph.DamageNegative,
                    "Health" => MidsTotalsGlyph.QuickRegen,
                    "healthy" => MidsTotalsGlyph.QuickRecovery,
                    _ => MidsTotalsGlyph.QuickRecharge
                };
                MidsTotalsIconCache.Draw(graphics, bounds, glyph, color);
                return;
            }
            var saved = graphics.Save();
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TranslateTransform(bounds.Left, bounds.Top);
            graphics.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);
            using var brush = new SolidBrush(color);
            if (kind == "layers")
                for (var y = 4; y <= 16; y += 6)
                    graphics.FillPolygon(brush, [new PointF(2, y + 3), new PointF(12, y - 2), new PointF(22, y + 3), new PointF(12, y + 8)]);
            else
            {
                var people = kind == "Team" ? new[] { new RectangleF(0, 7, 9, 16), new RectangleF(15, 7, 9, 16), new RectangleF(6, 1, 12, 22) } : [new RectangleF(4, 1, 16, 22)];
                foreach (var person in people)
                {
                    graphics.FillEllipse(brush, person.X + person.Width * .25f, person.Y, person.Width * .5f, person.Width * .5f);
                    graphics.FillPie(brush, person.X, person.Y + person.Height * .44f, person.Width, person.Height * .85f, 180, 180);
                    graphics.FillRectangle(brush, person.X, person.Y + person.Height * .78f, person.Width, person.Height * .2f);
                }
            }
            graphics.Restore(saved);
        }

        private SettingsTheme Palette => (ThemeManager.CurrentTheme?.Settings ?? ThemeManager.DesignTime.Settings)!;
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            BackColor = Palette.Page;
            ForeColor = Palette.Text;
            ApplyThemeToControlTree(this);
            foreach (var (name, button) in _navigation) UpdateNavigationIcon(button, name);
            ApplyWindowChrome();
            Invalidate(true);
        }

        private void ApplyWindowChrome()
        {
            if (!IsHandleCreated) return;
            WinApi.SetDarkMode(Handle, true);
            WinApi.StylizeWindow(Handle, Palette.Accent, Palette.Navigation, Palette.Text);
        }

        private void ApplyThemeToControlTree(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                child.ForeColor = child.Tag as string == "muted" ? Palette.MutedText : Palette.Text;
                if (child.Tag as string == "card") child.BackColor = Palette.Card;
                if (child.Tag as string is "navigation" or "footer") child.BackColor = Palette.Navigation;
                if (child.Tag as string == "table-header") child.BackColor = Palette.CardRaised;
                if (child.Tag as string == "table-row") child.BackColor = Palette.Input;
                if (child is NumericUpDown) child.BackColor = Palette.Input;
                if (child is MidsTrackBar track) { track.AccentColor = Palette.AccentStrong; track.TrackColor = Palette.Input; }
                ApplyThemeToControlTree(child);
            }
        }

        private void OnThemeChanged()
        {
            if (IsDisposed || _shuttingDown) return;
            if (InvokeRequired) { BeginInvoke((Action)ApplyTheme); return; }
            ApplyTheme();
        }

        private void CharacterOnAlignmentChanged(object? sender, Enums.Alignment alignment) => ApplyTheme();
        private static string Signed(int value) => value >= 0 ? "+" + value : value.ToString();

        private void FitToWorkingArea()
        {
            var area = Screen.FromControl(Owner ?? this).WorkingArea;
            var scale = DeviceDpi / 96f;
            MinimumSize = new Size(Math.Min((int)(900 * scale), area.Width), Math.Min((int)(600 * scale), area.Height));
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            if (Owner != null)
                Location = new Point(Math.Clamp(Owner.Left + (Owner.Width - Width) / 2, area.Left, Math.Max(area.Left, area.Right - Width)),
                    Math.Clamp(Owner.Top + (Owner.Height - Height) / 2, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        }
    }
}
