using System.Diagnostics;
using System.Runtime.InteropServices;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.BuildFile;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Forms.UpdateSystem;
using Mids_Reborn.UI.Theming;
using Newtonsoft.Json.Linq;
using MidsReborn.UpdateCore;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems;

public partial class frmCalcOpt
{
    private static readonly string[] DragDropScenarioNames =
    [
        "Power is moved or swapped too low",
        "Power is moved too high (some powers will no longer fit)",
        "Power is moved or swapped higher than slots' levels",
        "Power is moved or swapped too high to have the requested slots",
        "Power being replaced is swapped too low",
        "Power being replaced is swapped higher than slots' levels",
        "Power being replaced is swapped too high to have the requested slots",
        "Power being shifted down cannot shift to the necessary level",
        "Power being shifted up has slots from lower levels",
        "Power being shifted up has an impossible number of slots",
        "There is a gap in a group of powers being shifted",
        "A power placed at its minimum level is shifted up",
        "The destination power is prevented from shifting up",
        "A level-swapped slot is too low for the destination power",
        "A level-swapped slot is too low for the source power"
    ];

    private sealed record SearchSetting(string Page, string Label, string Description, string Keywords, Control Target, Control Card);

    private readonly Dictionary<string, Panel> _settingsPages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Panel> _pageBodies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Panel, List<MidsCardPanel>> _pageCards = [];
    private readonly Dictionary<MidsCardPanel, int> _cardMinimumHeights = [];
    private readonly Dictionary<string, MidsVScrollPanel> _pageScrollHosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MidsSettingsButton> _navigationButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SearchSetting> _searchIndex = [];
    private readonly ToolTip _settingsToolTip = new();
    private TabControl? _pageHost;
    private TextBox? _settingsSearch;
    private Label? _settingsSearchCue;
    private ToolStripDropDown? _searchPopup;
    private MidsVScrollPanel? _searchResultsScroll;
    private FlowLayoutPanel? _searchResults;
    private List<SearchResultItem> _visibleSearchResults = [];
    private int _selectedSearchResultIndex = -1;
    private Label? _databaseStatus;
    private Label? _updateStatus;
    private Label? _buildsStatus;
    private Label? _lastBuildStatus;
    private Label? _dirtyStatus;
    private MidsToggleSwitch? _automaticUpdatesToggle;
    private MidsSettingsButton? _saveChangesButton;
    private SettingsDraft _draft = null!;
    private string _baselineFingerprint = string.Empty;
    private string _activeSettingsPage = string.Empty;

    private static readonly Font PageTitleFont = new("Segoe UI Semibold", 16f);
    private static readonly Font BodyFont = new("Segoe UI", 9.25f);
    private static readonly Font SupportingFont = new("Segoe UI", 8.25f);

    private void ApplyApprovedSettingsShell()
    {
        SuspendLayout();
        SetupScenarios();
        _draft = SettingsDraft.FromConfig(MidsContext.Config!);
        _baselineFingerprint = _draft.Fingerprint();

        // InitializeComponent owns the shell, pages, navigation, footer, and cards so
        // they remain editable in the Visual Studio WinForms designer. Runtime code
        // only binds data and inserts repeated setting rows into those designer hosts.
        BindDesignerOwnedShell();

        CreatePages();
        NavigateTo("General");
        Shown += (_, _) =>
        {
            // Page visibility set while the form is still hidden can be overridden by
            // the first WinForms layout pass. Re-apply it after the native window is
            // visible so Settings never opens with an empty page host. Preserve an
            // explicit pre-show page selection used by visual capture and testing.
            var initialPage = string.IsNullOrWhiteSpace(_activeSettingsPage) ? "General" : _activeSettingsPage;
            NavigateTo(initialPage);
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                NavigateTo(initialPage);
                _navigationButtons[initialPage].Focus();
            });
        };
        BuildSearchPopup();
        ApplyShellTheme();
        TryEnableDarkTitleBar();
        HandleCreated += (_, _) => TryEnableDarkTitleBar();
        ThemeManager.ThemeChanged += ApplyShellTheme;
        FormClosed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= ApplyShellTheme;
            _searchPopup?.Dispose();
        };
        ResumeLayout(true);
    }

    private void BindDesignerOwnedShell()
    {
        _pageHost = settingsPageHost;
        _settingsSearch = settingsSearchTextBox;
        _settingsSearchCue = settingsSearchCueLabel;
        _databaseStatus = settingsDatabaseStatus;
        _updateStatus = settingsUpdateStatus;
        _buildsStatus = settingsBuildsStatus;
        _lastBuildStatus = settingsRestoreStatus;
        _dirtyStatus = settingsDirtyStatus;
        _saveChangesButton = btnOK;

        // InitializeComponent deliberately leaves this as a stock TabControl so
        // VS 2022's out-of-process WinForms designer supplies its native page
        // selection behavior. Only runtime binding collapses the tab headers.
        settingsPageHost.Appearance = TabAppearance.FlatButtons;
        settingsPageHost.SizeMode = TabSizeMode.Fixed;
        settingsPageHost.ItemSize = new Size(0, 1);
        settingsPageHost.Dock = DockStyle.None;
        void FitRuntimePageHost()
        {
            var horizontalClip = Math.Max(4, (int)Math.Round(4 * settingsPageViewport.DeviceDpi / 96f));
            var verticalClip = Math.Max(5, (int)Math.Round(5 * settingsPageViewport.DeviceDpi / 96f));
            settingsPageHost.Bounds = new Rectangle(
                -horizontalClip,
                -verticalClip,
                settingsPageViewport.ClientSize.Width + horizontalClip * 2,
                settingsPageViewport.ClientSize.Height + verticalClip * 2);
        }
        settingsPageViewport.SizeChanged += (_, _) => FitRuntimePageHost();
        FitRuntimePageHost();

        _navigationButtons.Clear();
        var navigation = new (string Page, MidsSettingsButton Button)[]
        {
            ("General", navGeneralButton),
            ("Planner", navEnhancementsButton),
            ("Interaction", navInteractionButton),
            ("Updates", navUpdatesButton),
            ("Advanced", navAdvancedButton)
        };
        foreach (var (page, button) in navigation)
        {
            _navigationButtons[page] = button;
            button.Click += (_, _) => NavigateTo(page);
        }
        settingsNavigation.SizeChanged += (_, _) =>
        {
            var width = Math.Max(1, settingsNavigation.ClientSize.Width);
            foreach (Control child in settingsNavigation.Controls) child.Width = width;
        };

        settingsHeader.SizeChanged += (_, _) =>
        {
            var searchWidth = Math.Clamp(settingsHeader.ClientSize.Width / 3, 250, 380);
            if (Math.Abs(settingsHeader.ColumnStyles[1].Width - searchWidth) > 0.5f)
                settingsHeader.ColumnStyles[1].Width = searchWidth;
        };

        settingsSearchCueLabel.BringToFront();
        settingsSearchCueLabel.Click += (_, _) =>
        {
            settingsSearchCueLabel.Visible = false;
            settingsSearchTextBox.Focus();
        };
        settingsSearchTextBox.Enter += (_, _) => settingsSearchCueLabel.Visible = false;
        settingsSearchTextBox.Leave += (_, _) =>
            settingsSearchCueLabel.Visible = string.IsNullOrWhiteSpace(settingsSearchTextBox.Text);
        settingsSearchTextBox.TextChanged += (_, _) =>
        {
            settingsSearchCueLabel.Visible = string.IsNullOrWhiteSpace(settingsSearchTextBox.Text) &&
                                              !settingsSearchTextBox.Focused;
            UpdateSearchResults();
        };
        settingsSearchTextBox.KeyDown += SearchOnKeyDown;

        settingsDatabaseStatus.Text = DescribeCurrentDatabaseCompact();
        settingsUpdateStatus.Text = DescribeUpdateStateCompact();
        settingsUpdateStatus.Tag = UpdateStatusTone();
        settingsBuildsStatus.Text = "Builds · " + DescribeBuildsFolderCompact(_draft.BuildsPath);
        settingsRestoreStatus.Text = _draft.LoadLastBuildOnStartup ? "Restore · On" : "Restore · Off";
        foreach (var label in new[]
                 {
                     settingsDatabaseStatus, settingsUpdateStatus, settingsBuildsStatus, settingsRestoreStatus
                 })
        {
            label.Margin = new Padding(0, 0, 8, 0);
            label.UseMnemonic = false;
        }
        _settingsToolTip.SetToolTip(settingsDatabaseStatus, DescribeCurrentDatabase());
        _settingsToolTip.SetToolTip(settingsUpdateStatus, DescribeUpdateState());
        _settingsToolTip.SetToolTip(settingsBuildsStatus, "Builds folder: " + _draft.BuildsPath);
        _settingsToolTip.SetToolTip(settingsRestoreStatus, settingsRestoreStatus.Text);
        foreach (var label in new[] { settingsDatabaseStatus, settingsUpdateStatus, settingsRestoreStatus, settingsDirtyStatus })
        {
            // AutoSize alone can propose a wrapped width when its table is constrained.
            // These compact status phrases must remain single-line at the actual font/DPI.
            void MeasureStatus(object? sender, EventArgs args) => label.MinimumSize =
                TextRenderer.MeasureText(label.Text, label.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            label.FontChanged += MeasureStatus;
            label.TextChanged += MeasureStatus;
            MeasureStatus(null, EventArgs.Empty);
        }
    }

    private void CreatePages()
    {
        BuildGeneralPage();
        BuildPlannerPage();
        BuildInteractionPage();
        BuildUpdatesPage();
        BuildAdvancedPage();
    }

    private Panel AddPage(string name, string description)
    {
        var (page, heading, headingTitle, headingDescription, scrollHost, body) = name switch
        {
            "General" => (settingsGeneralPage, settingsGeneralHeading, settingsGeneralTitle, settingsGeneralDescription, settingsGeneralScroll, settingsGeneralBody),
            "Planner" => (settingsEnhancementsPage, settingsEnhancementsHeading, settingsEnhancementsTitle, settingsEnhancementsDescription, settingsEnhancementsScroll, settingsEnhancementsBody),
            "Interaction" => (settingsInteractionPage, settingsInteractionHeading, settingsInteractionTitle, settingsInteractionDescription, settingsInteractionScroll, settingsInteractionBody),
            "Updates" => (settingsUpdatesPage, settingsUpdatesHeading, settingsUpdatesTitle, settingsUpdatesDescription, settingsUpdatesScroll, settingsUpdatesBody),
            "Advanced" => (settingsAdvancedPage, settingsAdvancedHeading, settingsAdvancedTitle, settingsAdvancedDescription, settingsAdvancedScroll, settingsAdvancedBody),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown settings page.")
        };

        page.Tag = "page";
        if (string.IsNullOrWhiteSpace(headingTitle.Text)) headingTitle.Text = name;
        headingTitle.UseMnemonic = false;
        if (string.IsNullOrWhiteSpace(headingDescription.Text)) headingDescription.Text = description;
        headingDescription.AutoEllipsis = true;
        headingDescription.UseMnemonic = false;
        headingDescription.Tag = "muted";
        heading.Resize += (_, _) => headingDescription.Width = Math.Max(1, heading.ClientSize.Width - 2);
        scrollHost.Tag = "page-scroll";
        body.Tag = "page-body";
        var layoutBusy = false;
        void LayoutPageBody(int availableWidth)
        {
            if (layoutBusy || availableWidth <= 0) return;
            layoutBusy = true;
            body.SuspendLayout();
            body.Width = availableWidth;
            ResizePageCards(body, 0);
            body.ResumeLayout(false);
            scrollHost.RecalculateLayout();
            var resolvedWidth = scrollHost.AvailableClientWidth;
            layoutBusy = false;
            if (resolvedWidth != body.Width) LayoutPageBody(resolvedWidth);
        }
        scrollHost.AvailableClientWidthChanged += (_, width) => LayoutPageBody(width);
        scrollHost.SizeChanged += (_, _) => LayoutPageBody(scrollHost.AvailableClientWidth);
        body.SizeChanged += (_, _) =>
        {
            if (!layoutBusy) scrollHost.RecalculateLayout();
        };
        _settingsPages[name] = page;
        _pageBodies[name] = body;
        _pageCards[body] = [];
        _pageScrollHosts[name] = scrollHost;
        return body;
    }

    private MidsCardPanel AddCard(Panel page, string title, string description, bool fullWidth = false, int height = 160)
    {
        var card = title switch
        {
            "Database Identity" => generalDatabaseIdentityCard,
            "Startup" => generalStartupCard,
            "Build Storage" => generalBuildStorageCard,
            "Scenario Defaults" => enhancementsScenarioCard,
            "Regular Enhancements" => enhancementsRegularCard,
            "Invention Enhancements" => enhancementsInventionCard,
            "Enhancement Display" => enhancementsDisplayCard,
            "Drag & Drop Scenarios" => interactionScenariosCard,
            "Popup & Tooltip Behavior" => interactionPopupCard,
            "Input & Text" => interactionInputCard,
            "Automatic Updates" => updatesAutomaticCard,
            "Build File Associations" => advancedFileAssociationsCard,
            "Build Sharing Schema" => advancedSharingSchemaCard,
            _ => throw new ArgumentOutOfRangeException(nameof(title), title, "Unknown settings card.")
        };

        if (string.IsNullOrWhiteSpace(card.Title) || card.Title == "Section") card.Title = title;
        if (string.IsNullOrWhiteSpace(card.Description)) card.Description = description;
        card.FullWidth = fullWidth;
        card.Tag = fullWidth ? "full-card" : "half-card";
        // The serialized designer height is intentionally large enough to expose
        // every design-time child. Runtime sizing is based on the requested page
        // metric plus visible bound rows, so hidden/dynamic rows do not leave gaps.
        _cardMinimumHeights[card] = height;
        _pageCards[page].Add(card);
        return card;
    }

    // Settings rows are direct card children. This keeps them visible and
    // selectable in Visual Studio 2022's out-of-process WinForms designer.
    private static Control CardRows(MidsCardPanel card) => card;

    private Control AddSettingRow(
        string page,
        MidsCardPanel card,
        string label,
        string description,
        Control input,
        string keywords = "")
    {
        var rows = CardRows(card);
        var rowHeight = Math.Max(48, input.Height + 8);
        var row = rows.Controls.OfType<MidsSettingsRow>()
            .FirstOrDefault(candidate => !candidate.RuntimeBound && candidate.Title.Equals(label, StringComparison.OrdinalIgnoreCase));
        row ??= rows.Controls.OfType<MidsSettingsRow>()
            .FirstOrDefault(candidate => !candidate.RuntimeBound && candidate.ShowCopy);
        if (row is null)
        {
            row = new MidsSettingsRow
            {
                Title = label,
                Description = description,
                InputWidth = Math.Max(58, input.Width),
                Height = rowHeight,
                Preview = PreviewFor(input)
            };
            rows.Controls.Add(row);
        }
        row.RuntimeOwnsCopy = true;
        row.Height = Math.Max(row.Height, rowHeight);
        row.MinimumSize = new Size(1, row.Height);
        row.Width = rows.ClientSize.Width;
        input.AccessibleName = label;
        row.Bind(label, description, input, stacked: false);
        _searchIndex.Add(new SearchSetting(page, row.Title, row.Description, keywords, input, card));
        _settingsToolTip.SetToolTip(row, $"{row.Title}\r\n{row.Description}");
        return input;
    }

    private Control AddStackedSettingRow(
        string page,
        MidsCardPanel card,
        string label,
        string description,
        Control input,
        string keywords = "")
    {
        var rows = CardRows(card);
        var scale = Math.Max(1f, card.DeviceDpi / 96f);
        var copyHeight = Math.Max(42, (int)Math.Round(44 * scale));
        var gap = Math.Max(6, (int)Math.Round(8 * scale));
        var rowHeight = copyHeight + gap + input.Height;
        var row = rows.Controls.OfType<MidsSettingsRow>()
            .FirstOrDefault(candidate => !candidate.RuntimeBound && candidate.Title.Equals(label, StringComparison.OrdinalIgnoreCase));
        row ??= rows.Controls.OfType<MidsSettingsRow>()
            .FirstOrDefault(candidate => !candidate.RuntimeBound && candidate.ShowCopy);
        if (row is null)
        {
            row = new MidsSettingsRow
            {
                Title = label,
                Description = description,
                Stacked = true,
                Height = rowHeight,
                Preview = MidsSettingsInputPreview.List
            };
            rows.Controls.Add(row);
        }
        row.RuntimeOwnsCopy = true;
        row.Height = Math.Max(row.Height, rowHeight);
        row.MinimumSize = new Size(1, row.Height);
        row.Width = rows.ClientSize.Width;
        input.AccessibleName = label;
        row.Bind(label, description, input, stacked: true);
        _searchIndex.Add(new SearchSetting(page, row.Title, row.Description, keywords, input, card));
        _settingsToolTip.SetToolTip(row, $"{row.Title}\r\n{row.Description}");
        return input;
    }

    private static MidsSettingsInputPreview PreviewFor(Control input) => input switch
    {
        MidsToggleSwitch => MidsSettingsInputPreview.Toggle,
        MidsSettingsDropDownList or ComboBox => MidsSettingsInputPreview.DropDown,
        MidsSettingsNumberBox or NumericUpDown => MidsSettingsInputPreview.Number,
        MidsSegmentedToggle => MidsSettingsInputPreview.Segmented,
        MidsSettingsButton => MidsSettingsInputPreview.Button,
        TextBox => MidsSettingsInputPreview.TextBox,
        Label => MidsSettingsInputPreview.Value,
        FlowLayoutPanel or TableLayoutPanel => MidsSettingsInputPreview.ActionGroup,
        _ => MidsSettingsInputPreview.Value
    };

    private MidsSettingsRow BindDesignerSurface(string page, MidsCardPanel card, string designerKey, Control surface, string keywords)
    {
        var rows = CardRows(card);
        var row = rows.Controls.OfType<MidsSettingsRow>()
            .FirstOrDefault(candidate => !candidate.RuntimeBound && candidate.Title.Equals(designerKey, StringComparison.OrdinalIgnoreCase));
        row ??= rows.Controls.OfType<MidsSettingsRow>()
            .FirstOrDefault(candidate => !candidate.RuntimeBound && !candidate.ShowCopy);
        if (row is null)
        {
            row = new MidsSettingsRow
            {
                Title = designerKey,
                ShowCopy = false,
                Stacked = true,
                Height = surface.Height
            };
            rows.Controls.Add(row);
        }
        row.Width = rows.ClientSize.Width;
        row.Height = Math.Max(row.Height, surface.Height);
        row.BindSurface(surface);
        var cardTitle = card is MidsSettingsSectionCard settingsCard ? settingsCard.Title : row.Title;
        _searchIndex.Add(new SearchSetting(page, row.Title, cardTitle, keywords, surface, card));
        return row;
    }

    private MidsToggleSwitch Toggle(bool value, Action<bool> changed)
    {
        var toggle = new MidsToggleSwitch { Checked = value, Size = new Size(58, 24) };
        toggle.CheckedChanged += (_, _) => { changed(toggle.Checked); MarkDraftChanged(); };
        return toggle;
    }

    private MidsSettingsDropDownList Choice<T>(IEnumerable<T> values, T selected, Action<T> changed, Func<T, string>? display = null) where T : struct, Enum
    {
        var combo = new MidsSettingsDropDownList { Width = 190, Height = 34, Font = BodyFont };
        foreach (var value in values) combo.Items.Add(new ChoiceItem<T>(value, display?.Invoke(value) ?? value.ToString()));
        combo.SelectedItem = combo.Items.Cast<ChoiceItem<T>>().FirstOrDefault(item => EqualityComparer<T>.Default.Equals(item.Value, selected));
        combo.SelectedIndexChanged += (_, _) =>
        {
            if (combo.SelectedItem is ChoiceItem<T> item) { changed(item.Value); MarkDraftChanged(); }
        };
        return combo;
    }

    private MidsSegmentedToggle Segments<T>(IReadOnlyList<T> values, T selected, Action<T> changed, Func<T, string>? display = null)
    {
        var segmented = new MidsSegmentedToggle
        {
            Width = values.Count <= 2 ? 190 : 286,
            Height = 34,
            Font = new Font("Segoe UI Semibold", 9f),
            UseSettingsPalette = true
        };
        segmented.SetItems(values.Select(value => display?.Invoke(value) ?? value?.ToString() ?? string.Empty).ToArray());
        var selectedIndex = values
            .Select((value, index) => (value, index))
            .FirstOrDefault(item => EqualityComparer<T>.Default.Equals(item.value, selected)).index;
        segmented.SelectedIndex = Math.Max(0, selectedIndex);
        segmented.SelectedIndexChanged += (_, _) =>
        {
            if (segmented.SelectedIndex >= 0 && segmented.SelectedIndex < values.Count)
            {
                changed(values[segmented.SelectedIndex]);
                MarkDraftChanged();
            }
        };
        return segmented;
    }

    private sealed record ChoiceItem<T>(T Value, string Label) where T : struct, Enum
    {
        public override string ToString() => Label;
    }

    private MidsSettingsNumberBox Number(decimal value, decimal minimum, decimal maximum, Action<decimal> changed, int width = 92)
    {
        var number = new MidsSettingsNumberBox { Minimum = minimum, Maximum = maximum, Value = Math.Clamp(value, minimum, maximum), Width = width, Height = 34, Font = BodyFont };
        number.ValueChanged += (_, _) => { changed(number.Value); MarkDraftChanged(); };
        return number;
    }

    private MidsSettingsButton ActionButton(string text, EventHandler action, MidsSettingsButtonRole role = MidsSettingsButtonRole.Immediate, int width = 132)
    {
        var button = new MidsSettingsButton { Text = text, Role = role, Width = width, Height = MidsSettingsButton.LogicalHeight, Margin = Padding.Empty };
        button.Click += action;
        return button;
    }

    private void BuildGeneralPage()
    {
        var page = AddPage("General", "Startup behavior and safe, recoverable character build storage");
        BuildDatabaseIdentityCard(page);
        var startup = AddCard(page, "Startup", "Choose what Mids restores when it opens", fullWidth: true, height: 116);
        AddSettingRow("General", startup, "Load last build on startup", "Restore the most recently opened build when it still exists.",
            Toggle(_draft.LoadLastBuildOnStartup, value => _draft.LoadLastBuildOnStartup = value), "recent file restore startup");

        var storage = AddCard(page, "Build Storage", "Backups are stored separately from both Mids and your Builds folder", fullWidth: true, height: 388);
        var recentFile = string.IsNullOrWhiteSpace(MidsContext.Config?.LastFileName) ? "No recent build" : Path.GetFileName(MidsContext.Config.LastFileName);
        var recentMissing = !string.IsNullOrWhiteSpace(MidsContext.Config?.LastFileName) && !File.Exists(MidsContext.Config.LastFileName);
        AddSettingRow("General", storage, "Recent build", recentMissing ? "The recorded file is missing; startup will safely continue." : DescribeRecentBuildDatabase(MidsContext.Config?.LastFileName),
            new Label { Text = recentFile + (recentMissing ? "  •  Missing" : string.Empty), AutoSize = false, AutoEllipsis = true, Width = 260, Height = 30, TextAlign = ContentAlignment.MiddleRight },
            "last filename database identity missing");

        var pathEditor = new TableLayoutPanel { Width = 410, Height = 34, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
        pathEditor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        pathEditor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathEditor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        pathEditor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
        pathEditor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
        var pathBox = new TextBox { Text = _draft.BuildsPath, Dock = DockStyle.Fill, ReadOnly = true, Font = BodyFont, Margin = Padding.Empty };
        var browse = ActionButton("Browse", (_, _) => BrowseBuildsFolder(pathBox), width: 68);
        var open = ActionButton("Open", (_, _) => OpenFolder(_draft.BuildsPath), width: 56);
        var reset = ActionButton("Reset", (_, _) => { _draft.BuildsPath = AppDataPaths.DefaultBuildsPath; pathBox.Text = _draft.BuildsPath; MarkDraftChanged(); }, width: 60);
        browse.Margin = new Padding(4, 0, 0, 0);
        open.Margin = new Padding(4, 0, 0, 0);
        reset.Margin = new Padding(4, 0, 0, 0);
        pathEditor.Controls.Add(pathBox, 0, 0); pathEditor.Controls.Add(browse, 1, 0); pathEditor.Controls.Add(open, 2, 0); pathEditor.Controls.Add(reset, 3, 0);
        AddSettingRow("General", storage, "Builds folder", "Staged until Save Changes; optional copy is offered after validation.", pathEditor, "directory path browse open reset");
        AddSettingRow("General", storage, "Automatic build backups", "Protect the current bytes before overwrite and snapshot every successful save.",
            Toggle(_draft.BuildStorage.AutomaticBackupsEnabled, value => _draft.BuildStorage.AutomaticBackupsEnabled = value), "recovery snapshot sha256 atomic");
        AddSettingRow("General", storage, "Backup retention", "Versions retained per canonical original build path (1–100).",
            Number(_draft.BuildStorage.BackupRetentionCount, 1, 100, value => _draft.BuildStorage.BackupRetentionCount = (int)value), "versions prune cleanup");
        var catalog = BuildFilePersistenceService.Instance.GetCatalog();
        AddSettingRow("General", storage, "Manage Backups", $"{catalog.Count:N0} snapshots · {FormatBytes(catalog.TotalBytes)} in machine-local storage.",
            ActionButton("Manage Backups", (_, _) => { using var manager = new BuildBackupManagerForm(); manager.ShowDialog(this); }), "restore recovery open folder");
        AddSettingRow("General", storage, "Enhancement integrity warnings", "Warn once after loading a build with missing or invalid enhancement assignments.",
            Toggle(_draft.BuildStorage.WarnOnMissingOrInvalidEnhancementsOnLoad, value => _draft.BuildStorage.WarnOnMissingOrInvalidEnhancementsOnLoad = value), "missing invalid enhancement load warning");
    }

    private void BuildPlannerPage()
    {
        var page = AddPage("Planner", "Scenario defaults, enhancement behavior, display, and currency");
        var scenario = AddCard(page, "Scenario Defaults", "Starting assumptions copied into each new build", height: 174);
        var (minimumEnemyLevel, maximumEnemyLevel) = ConfigData.GetEnemyRelativeLevelBounds();
        AddSettingRow("Planner", scenario, "Default enemy relative level", "Initial PvE enemy level for new builds. Changing a build later does not alter this default.",
            Number(_draft.DefaultEnemyRelativeLevel, minimumEnemyLevel, maximumEnemyLevel,
                value => _draft.DefaultEnemyRelativeLevel = (int)value), "enemy relative level combat context");
        AddSettingRow("Planner", scenario, "Start new builds in combat", "When on, new builds begin In Combat; when off, they begin Out of Combat. Each build may override it.",
            Toggle(_draft.DefaultInCombat, value => _draft.DefaultInCombat = value), "combat engagement attack stealth suppression default");

        var regular = AddCard(page, "Regular Enhancements", "Defaults for non-invention enhancements", height: 174);
        AddSettingRow("Planner", regular, "Default regular-enhancement origin", "Seeds the first empty enhancement slot with Training, Dual, or Single Origin.",
            Choice(new[] { Enums.eEnhGrade.TrainingO, Enums.eEnhGrade.DualO, Enums.eEnhGrade.SingleO }, _draft.RegularEnhancementOrigin, value => _draft.RegularEnhancementOrigin = value,
                value => value switch
                {
                    Enums.eEnhGrade.TrainingO => "Training Origin",
                    Enums.eEnhGrade.DualO => "Dual Origin",
                    Enums.eEnhGrade.SingleO => "Single Origin",
                    _ => value.ToString()
                }), "TO DO SO origin");
        AddSettingRow("Planner", regular, "Default regular-enhancement relative level", "Seeds the first empty regular-enhancement slot with this +/− relationship.",
            Choice(Enum.GetValues<Enums.eEnhRelative>(), _draft.RegularEnhancementRelativeLevel, value => _draft.RegularEnhancementRelativeLevel = value,
                value => value switch
                {
                    Enums.eEnhRelative.None => "No relative level",
                    Enums.eEnhRelative.Even => "Even level",
                    _ => Enums.GetRelativeString(value, onlySign: true)
                }), "plus minus even");

        var invention = AddCard(page, "Invention Enhancements", "Level, effects, set behavior, and probabilistic damage", height: 366);
        AddSettingRow("Planner", invention, "Default invention level", "Seeds the first empty invention-enhancement slot (1–50).",
            Number(_draft.DefaultIoLevel + 1, 1, 50, value => _draft.DefaultIoLevel = (int)value - 1), "IO level");
        AddSettingRow("Planner", invention, "Show IO levels", "Display invention levels in planner slots.", Toggle(_draft.ShowIoLevels, value => _draft.ShowIoLevels = value), "display invention");
        AddSettingRow("Planner", invention, "Apply invention enhancement effects", "Include invention enhancement effects in calculations.", Toggle(_draft.ApplyInventionEffects, value => _draft.ApplyInventionEffects = value), "calculate IO effects");
        AddSettingRow("Planner", invention, "Apply set bonuses", "Include enhancement set bonus effects.", Toggle(_draft.ApplySetBonusEffects, value => _draft.ApplySetBonusEffects = value), "set effects bonus");
        AddSettingRow("Planner", invention, "Chance damage", "Choose whether probabilistic damage is ignored, averaged by chance, or assumed to trigger.",
            Choice(Enum.GetValues<ConfigData.EDamageMath>(), _draft.ChanceDamage, value => _draft.ChanceDamage = value,
                value => value switch
                {
                    ConfigData.EDamageMath.Minimum => "Ignore",
                    ConfigData.EDamageMath.Average => "Expected Average",
                    ConfigData.EDamageMath.Max => "Assume Trigger",
                    _ => value.ToString()
                }), "proc probability expected average trigger");

        var display = AddCard(page, "Enhancement Display", "Level markers, outlines, and rewards", height: 366);
        AddSettingRow("Planner", display, "Show enhancement relative levels", "Display the enhancement's level offset alongside any enabled IO or SO / HO level.", Toggle(_draft.ShowEnhancementRelativeLevels, value => _draft.ShowEnhancementRelativeLevels = value), "relative level offset enhancement");
        AddSettingRow("Planner", display, "Show relative levels as signs", "Use repeated + and − signs instead of numeric offsets such as +2 or −1.", Toggle(_draft.ShowRelativeLevelsAsSigns, value => _draft.ShowRelativeLevelsAsSigns = value), "symbol plus minus numeric");
        AddSettingRow("Planner", display, "Show SO / HO levels", "Display level detail for Single and Hamidon Origin enhancements.", Toggle(_draft.ShowSoHoLevels, value => _draft.ShowSoHoLevels = value), "single origin hamidon");
        AddSettingRow("Planner", display, "Thicker enhancement outlines", "Use stronger slot outlines to make enhancement boundaries easier to distinguish.",
            Toggle(_draft.HighVisibilityEnhancements, value => _draft.HighVisibilityEnhancements = value), "high visibility accessibility outline");
        AddSettingRow("Planner", display, "Preferred currency", "Currency used in recipe and shopping displays.",
            Choice(Enum.GetValues<Enums.RewardCurrency>(), _draft.PreferredCurrency, value => _draft.PreferredCurrency = value,
                value => { try { return clsRewardCurrency.GetCurrencyName(value); } catch { return value.ToString(); } }), "merits reward currency");
    }

    private void BuildInteractionPage()
    {
        var page = AddPage("Interaction", "Drag/drop rules, power details, guidance, wrapping, and middle-click behavior");
        var scenarios = AddCard(page, "Drag & Drop Scenarios", "The 15 implemented conflict scenarios are configurable", fullWidth: true, height: 390);
        var content = new TableLayoutPanel { Height = 282, ColumnCount = 2, RowCount = 3 };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var filter = new TextBox { PlaceholderText = "Filter scenarios…", Dock = DockStyle.Fill, Font = BodyFont };
        content.Controls.Add(filter, 0, 0);
        content.SetColumnSpan(filter, 2);
        var scenarioItems = Enumerable.Range(0, DragDropScenarioNames.Length).Select(index => new ScenarioItem(index, GetScenarioName(index))).ToList();
        var scenarioScroll = new MidsVScrollPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 8, 4), Tag = "settings-list-scroll" };
        var scenarioList = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            Tag = "settings-list-content"
        };
        var detailScroll = new MidsVScrollPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4), Tag = "settings-detail-scroll" };
        var detail = new Label
        {
            AutoSize = true,
            Font = BodyFont,
            Padding = new Padding(10, 8, 10, 8),
            Margin = Padding.Empty,
            UseMnemonic = false,
            Tag = "muted"
        };
        scenarioScroll.Controls.Add(scenarioList);
        detailScroll.Controls.Add(detail);
        content.Controls.Add(scenarioScroll, 0, 1);
        content.Controls.Add(detailScroll, 1, 1);
        var action = new MidsSettingsDropDownList { Dock = DockStyle.Fill, Font = BodyFont };
        content.Controls.Add(new Label { Text = "Action for selected scenario", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }, 0, 2);
        content.Controls.Add(action, 1, 2);
        var selectedScenarioIndex = 0;
        var changingAction = false;
        void LayoutScenarioList(int width)
        {
            scenarioList.Width = width;
            foreach (Control item in scenarioList.Controls) item.Width = width;
            scenarioList.Height = Math.Max(1, scenarioList.PreferredSize.Height);
            scenarioScroll.RecalculateLayout();
        }
        void LayoutScenarioDetail(int width)
        {
            var labelWidth = Math.Max(1, width);
            detail.MinimumSize = new Size(labelWidth, 0);
            detail.MaximumSize = new Size(labelWidth, 0);
            detail.Width = labelWidth;
            detailScroll.RecalculateLayout();
        }
        scenarioScroll.AvailableClientWidthChanged += (_, width) => LayoutScenarioList(width);
        detailScroll.AvailableClientWidthChanged += (_, width) => LayoutScenarioDetail(width);
        scenarioList.SizeChanged += (_, _) => scenarioScroll.RecalculateLayout();
        detail.SizeChanged += (_, _) => detailScroll.RecalculateLayout();
        void SelectScenario(ScenarioItem selected)
        {
            selectedScenarioIndex = selected.Index;
            foreach (var row in scenarioList.Controls.OfType<MidsSettingsListItem>())
                row.Selected = row.Tag is ScenarioItem item && item.Index == selected.Index;
            detail.Text = scenarioExample[selected.Index];
            LayoutScenarioDetail(detailScroll.AvailableClientWidth);
            changingAction = true;
            action.Items.Clear();
            action.Items.AddRange(scenActs[selected.Index].Cast<object>().ToArray());
            action.SelectedIndex = Math.Clamp(_draft.DragDropScenarioActions[selected.Index], (short)0, (short)Math.Max(0, action.Items.Count - 1));
            changingAction = false;
        }
        void RenderScenarioList(IEnumerable<ScenarioItem> items)
        {
            foreach (Control existing in scenarioList.Controls.Cast<Control>().ToArray()) existing.Dispose();
            scenarioList.Controls.Clear();
            foreach (var scenario in items)
            {
                var row = new MidsSettingsListItem
                {
                    Text = scenario.Label,
                    Tag = scenario,
                    Height = 34,
                    Selected = scenario.Index == selectedScenarioIndex,
                    AccessibleName = scenario.Label
                };
                row.Click += (_, _) => SelectScenario(scenario);
                scenarioList.Controls.Add(row);
            }
            LayoutScenarioList(scenarioScroll.AvailableClientWidth);
        }
        action.SelectedIndexChanged += (_, _) =>
        {
            if (!changingAction && action.SelectedIndex >= 0)
            {
                _draft.DragDropScenarioActions[selectedScenarioIndex] = (short)action.SelectedIndex;
                MarkDraftChanged();
            }
        };
        filter.TextChanged += (_, _) =>
        {
            var filtered = scenarioItems.Where(item => item.Label.Contains(filter.Text, StringComparison.OrdinalIgnoreCase) ||
                                                       scenarioExample[item.Index].Contains(filter.Text, StringComparison.OrdinalIgnoreCase)).ToList();
            RenderScenarioList(filtered);
            var selected = filtered.FirstOrDefault(item => item.Index == selectedScenarioIndex) ?? filtered.FirstOrDefault();
            if (selected is not null) SelectScenario(selected);
        };
        RenderScenarioList(scenarioItems);
        SelectScenario(scenarioItems[0]);
        BindDesignerSurface("Interaction", scenarios, "Scenario editor", content, "15 movement and slot conflict actions swap move overwrite invalid slots");

        var behavior = AddCard(page, "Popup & Tooltip Behavior", "Power details and contextual planner guidance", height: 270);
        AddSettingRow("Interaction", behavior, "Power detail popups", "Show the active power detail popup while browsing and editing powers.", Toggle(_draft.TooltipsEnabled, value => _draft.TooltipsEnabled = value), "power details popup hover");
        AddSettingRow("Interaction", behavior, "Usage tips", "Show contextual usage guidance.", Toggle(_draft.UsageTipsEnabled, value => _draft.UsageTipsEnabled = value), "guidance");
        AddSettingRow("Interaction", behavior, "Reset Tips", "Show every contextual usage tip again after settings are saved.",
            ActionButton("Reset Tips", (_, _) => { _draft.ResetUsageTips = true; MarkDraftChanged(); }, MidsSettingsButtonRole.Secondary), "guidance reset shown history");
        AddSettingRow("Interaction", behavior, "Alpha popup", "Show alpha-slot popup presentation.", Toggle(_draft.AlphaPopupEnabled, value => _draft.AlphaPopupEnabled = value), "incarnate popup");

        var input = AddCard(page, "Input & Text", "Middle-click and long-list presentation", height: 174);
        AddSettingRow("Interaction", input, "Repeat on middle-click", "Repeat the previous enhancement placement action.", Toggle(_draft.RepeatOnMiddleClick, value => _draft.RepeatOnMiddleClick = value), "mouse middle");
        AddSettingRow("Interaction", input, "Power list wrapping", "Choose legacy wrapping, modern wrapping, or ellipsis.",
            Choice(Enum.GetValues<Enums.WordwrapMode>(), _draft.WordwrapMode, value => _draft.WordwrapMode = value,
                value => value switch
                {
                    Enums.WordwrapMode.Legacy => "Legacy wrapping",
                    Enums.WordwrapMode.New => "Modern wrapping",
                    Enums.WordwrapMode.UseEllipsis => "Ellipsis",
                    _ => value.ToString()
                }), "word wrap ellipsis");
    }

    private sealed record ScenarioItem(int Index, string Label)
    {
        public override string ToString() => Label;
    }

    private string GetScenarioName(int index)
    {
        if (index >= 0 && index < DragDropScenarioNames.Length) return $"{index + 1}. {DragDropScenarioNames[index]}";
        return $"{index + 1}. Scenario {index + 1}";
    }

    private void BuildUpdatesPage()
    {
        var page = AddPage("Updates", "One MRB update policy for the application and every installed official database");
        var policy = AddCard(page, "Automatic Updates", "Deferring any offered component pauses automatic checks until manual resolution", fullWidth: true, height: 222);
        _automaticUpdatesToggle = Toggle(_draft.AutomaticUpdatesEnabled, value => _draft.AutomaticUpdatesEnabled = value);
        AddSettingRow("Updates", policy, "Check automatically", "Check once after the main window opens when no unresolved deferral exists.", _automaticUpdatesToggle, "startup update master toggle");
        var deferred = MidsContext.Config!.AutomaticUpdates.Deferrals;
        AddSettingRow("Updates", policy, "Deferred status", deferred.HasUnresolved ? "Automatic checks are paused; use the manual check to update." : "No application or database update is deferred.",
            deferred.HasUnresolved
                ? ActionButton("Clear Deferred", (_, _) => ClearDeferredUpdates(), MidsSettingsButtonRole.Secondary)
                : TrustBadge("Clear", TrustBadgeKind.Success), "not now postpone manual clear");
        AddSettingRow("Updates", policy, "Last checked", MidsContext.Config.AutomaticUpdates.LastCheckedUtc is { } checkedAt ? checkedAt.ToLocalTime().ToString("F") : "No update check has completed yet.",
            ActionButton("Check for Updates", async (_, _) => { await UpdateCoordinator.CheckAndHandleUpdatesAsync(this, startupCheck: false); RefreshUpdateStatus(); }), "manual bypass deferral");

        AddSettingRow("Updates", policy, "Update scope", "This one policy covers Mids Reborn and installed official databases.",
            RightLabel(MidsContext.DisplayVersionWithConfiguration), "application official database unified policy version");

        if (File.Exists(InstallLayout.StatePath(AppDataPaths.ExecutableRoot)))
        {
            var active = InstallStateStore.Load(AppDataPaths.ExecutableRoot);
            var rollbackCard = AddCard(page, "Previous Versions", "Restore one compatible application or official database version", fullWidth: true, height: 280);
            if (!string.IsNullOrWhiteSpace(active.PreviousAppVersion))
                AddSettingRow("Updates", rollbackCard, "Application", $"Previous version: {active.PreviousAppVersion}",
                    ActionButton("Roll back", (_, _) => UpdateCoordinator.LaunchRollback("application"), MidsSettingsButtonRole.Secondary), "application rollback");
            foreach (var (provider, previous) in active.PreviousProviders)
            {
                var selectedProvider = provider;
                AddSettingRow("Updates", rollbackCard, provider,
                    previous.Length == 0 ? "Previous state: not installed" : $"Previous version: {previous}",
                    ActionButton("Roll back", (_, _) => UpdateCoordinator.LaunchRollback(selectedProvider), MidsSettingsButtonRole.Secondary), "provider rollback");
            }
        }
    }

    private void ClearDeferredUpdates()
    {
        var deferrals = MidsContext.Config!.AutomaticUpdates.Deferrals;
        var previousApplication = deferrals.DeferredApplicationVersion;
        var previousProviders = new Dictionary<string, string>(
            deferrals.DeferredProviderVersions, StringComparer.OrdinalIgnoreCase);
        deferrals.ClearAll();
        try
        {
            MidsContext.Config.SaveConfigChecked();
            RefreshUpdateStatus();
        }
        catch (Exception ex)
        {
            deferrals.DeferredApplicationVersion = previousApplication;
            deferrals.DeferredProviderVersions = previousProviders;
            MessageBox.Show(this, ex.Message, "Clear Deferred Updates", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void BuildAdvancedPage()
    {
        var page = AddPage("Advanced", "Windows integration and build-sharing protocol repair");
        var fileAssoc = AddCard(page, "Build File Associations", "Associate MBD and MXD files with this Mids installation", fullWidth: true, height: 128);
        var fileOk = Association.FileTypeScan();
        AddSettingRow("Advanced", fileAssoc, "File associations", fileOk ? "All supported build files open with this Mids installation." : "One or more supported build file types need repair.",
            ActionWithBadge(fileOk, "Repair", (_, _) => { Association.RepairFileTypes(); RebuildAdvancedPage(); }), "MBD MXD Windows registry immediate");

        var schema = AddCard(page, "Build Sharing Schema", "Register the midsreborn:// sharing link protocol", fullWidth: true, height: 128);
        var schemaOk = Association.SchemaScan();
        AddSettingRow("Advanced", schema, "Sharing protocol", schemaOk ? "Build-sharing links are registered to this Mids installation." : "The sharing protocol needs repair.",
            ActionWithBadge(schemaOk, "Repair", (_, _) => { Association.RepairSchema(); RebuildAdvancedPage(); }), "URL protocol schema immediate");
    }

    private Control ActionWithBadge(bool valid, string actionText, EventHandler action)
    {
        var panel = new TableLayoutPanel
        {
            Width = 238,
            Height = 34,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Tag = "advanced-action"
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 10));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var badge = TrustBadge(valid ? "Valid" : "Needs repair", valid ? TrustBadgeKind.Success : TrustBadgeKind.Warning);
        badge.AutoSize = false;
        badge.Dock = DockStyle.Fill;
        badge.Margin = Padding.Empty;
        badge.TextAlign = ContentAlignment.MiddleRight;
        var button = ActionButton(actionText, action, width: 82);
        button.Dock = DockStyle.Fill;
        panel.Controls.Add(badge, 0, 0);
        panel.Controls.Add(button, 2, 0);
        return panel;
    }

    private void RebuildAdvancedPage()
    {
        if (_pageBodies.TryGetValue("Advanced", out var oldBody) && _pageCards.Remove(oldBody, out var oldCards))
        {
            foreach (var card in oldCards)
            {
                var rows = CardRows(card);
                foreach (var settingRow in rows.Controls.OfType<MidsSettingsRow>())
                    settingRow.ResetRuntimeBinding();
                _cardMinimumHeights.Remove(card);
            }
        }
        _settingsPages.Remove("Advanced");
        _pageBodies.Remove("Advanced");
        _pageScrollHosts.Remove("Advanced");
        _searchIndex.RemoveAll(item => item.Page == "Advanced");
        BuildAdvancedPage();
        NavigateTo("Advanced");
        ApplyShellTheme();
    }

    private enum TrustBadgeKind { Success, Warning, Development, Error }

    private Label TrustBadge(string text, TrustBadgeKind kind) => new()
    {
        Text = "  ●  " + text + "  ",
        AutoSize = true,
        Height = 28,
        TextAlign = ContentAlignment.MiddleCenter,
        Font = new Font("Segoe UI Semibold", 9f),
        Tag = "badge:" + kind
    };

    private void BuildDatabaseIdentityCard(Panel page)
    {
        var session = DatabaseSessionManager.Instance.Current;
        var card = AddCard(page, "Database Identity",
            "The package is validated when loaded. Local edits may be replaced by a provider update.",
            fullWidth: true, height: 250);
        var databaseName = RightLabel(session.DisplayName);
        _settingsToolTip.SetToolTip(databaseName, session.DisplayName);
        AddSettingRow("General", card, "Active database", $"Provider: {session.Provider} · Version: {session.Version}",
            databaseName, "database identity provider version package");
        AddStackedSettingRow("General", card, "Package identity",
            "Read-only. Manage installed databases under Tools → Databases…",
            TrustBadgeForCurrentDatabase(), "official custom development local edits database");

        var details = new TextBox
        {
            Name = "databaseIdentityDetails", AccessibleName = "Database identity technical details",
            ReadOnly = true, Multiline = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
            Font = BodyFont, Height = 210
        };
        string? detailsText = null;
        string GetDetails() => detailsText ??= DescribeDatabaseTechnicalDetails();
        var actions = new FlowLayoutPanel { Height = 38, WrapContents = false, Margin = Padding.Empty };
        var expand = ActionButton("Show Details", (_, _) => { }, MidsSettingsButtonRole.Secondary);
        expand.Tag = "collapsible-details";
        var copy = ActionButton("Copy Details", (_, _) =>
        {
            try { Clipboard.SetText(GetDetails()); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, "The clipboard is busy. Please try copying again.", "Database Identity",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }, MidsSettingsButtonRole.Secondary);
        copy.Margin = new Padding(8, 0, 0, 0);
        actions.Controls.Add(expand);
        actions.Controls.Add(copy);
        BindDesignerSurface("General", card, "Identity details", actions, "hash provenance copy");
        var detailsRow = BindDesignerSurface("General", card, "Technical identity", details, "signature public key fingerprint base parent");
        // Search opens the disclosure rather than trying to focus its hidden text box.
        _searchIndex.RemoveAll(setting => ReferenceEquals(setting.Target, actions) || ReferenceEquals(setting.Target, details));
        _searchIndex.Add(new SearchSetting("General", "Identity details", "Database Identity",
            "hash fingerprint provenance base parent copy", expand, card));
        detailsRow.Visible = false;
        expand.Click += (_, _) =>
        {
            var show = !detailsRow.Visible;
            if (show) details.Text = GetDetails();
            detailsRow.Visible = show;
            expand.Text = show ? "Hide Details" : "Show Details";
            ResizePageCards(page);
        };
    }

    private Control TrustBadgeForCurrentDatabase()
    {
        var current = DatabaseSessionManager.Instance.Current;
        return current.TrustKind switch
        {
            DatabaseTrustKind.OfficialProvider => TrustBadge("Official provider database", TrustBadgeKind.Success),
            DatabaseTrustKind.CustomUnsigned => TrustBadge("Custom database", TrustBadgeKind.Warning),
            DatabaseTrustKind.DevelopmentUnsigned => TrustBadge("Development database", TrustBadgeKind.Development),
            DatabaseTrustKind.LocallyModifiedProvider => TrustBadge("Locally edited provider database", TrustBadgeKind.Warning),
            _ => TrustBadge("Unverified — unavailable or unsupported database", TrustBadgeKind.Error)
        };
    }

    private static Label RightLabel(string text) => new()
    {
        Text = text,
        Width = 220,
        Height = 30,
        TextAlign = ContentAlignment.MiddleRight,
        AutoEllipsis = true
    };

    private void BrowseBuildsFolder(TextBox display)
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose the folder used for character builds", SelectedPath = _draft.BuildsPath };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _draft.BuildsPath = dialog.SelectedPath;
        display.Text = dialog.SelectedPath;
        MarkDraftChanged();
    }

    private void MarkDraftChanged()
    {
        RefreshDraftStatus();
        var dirty = _draft.Fingerprint() != _baselineFingerprint;
        if (_dirtyStatus != null)
        {
            _dirtyStatus.Text = dirty ? "●  Unsaved" : string.Empty;
            _dirtyStatus.Tag = dirty ? "warning" : "muted";
        }
        if (_saveChangesButton != null) _saveChangesButton.Enabled = dirty;
        ApplyShellTheme();
    }

    private void RefreshDraftStatus()
    {
        if (_buildsStatus != null)
        {
            _buildsStatus.Text = "Builds · " + DescribeBuildsFolderCompact(_draft.BuildsPath);
            _settingsToolTip.SetToolTip(_buildsStatus, "Builds folder: " + _draft.BuildsPath);
        }
        if (_lastBuildStatus != null) _lastBuildStatus.Text = _draft.LoadLastBuildOnStartup ? "Restore · On" : "Restore · Off";
        if (_updateStatus != null)
        {
            _updateStatus.Text = DescribeUpdateStateCompact(_draft.AutomaticUpdatesEnabled);
            _updateStatus.Tag = UpdateStatusTone(_draft.AutomaticUpdatesEnabled);
            _settingsToolTip.SetToolTip(_updateStatus, DescribeUpdateState());
        }
    }

    private bool CommitDraft()
    {
        var errors = _draft.Validate();
        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Settings Need Attention", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        var config = MidsContext.Config!;
        var persistedDraft = SettingsDraft.FromConfig(config);
        var previousBuildsPath = config.BuildsPath;
        try
        {
            _draft.Commit(config);
            config.SaveConfigChecked();
            _baselineFingerprint = _draft.Fingerprint();
        }
        catch (Exception ex)
        {
            persistedDraft.Commit(config);
            MessageBox.Show(this, $"Settings were not saved.\r\n\r\n{ex.Message}", "Save Settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        if (!string.Equals(previousBuildsPath, config.BuildsPath, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.CreateDirectory(config.BuildsPath);
                MovePrior(previousBuildsPath, config.BuildsPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"Settings were saved, but existing builds could not be copied automatically. They remain in the previous folder.\r\n\r\n{ex.Message}",
                    "Build Folder Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        try
        {
            BuildFilePersistenceService.Instance.PruneAll(config.BuildStorage.BackupRetentionCount);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                $"Settings were saved, but old backup cleanup could not be completed. Existing backups remain recoverable.\r\n\r\n{ex.Message}",
                "Backup Retention Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        return true;
    }

    private void NavigateTo(string pageName)
    {
        if (!_settingsPages.TryGetValue(pageName, out var selected)) return;
        _activeSettingsPage = pageName;
        if (selected is TabPage tabPage && _pageHost != null)
        {
            _pageHost.SelectedTab = tabPage;
        }
        else
        {
            foreach (var page in _settingsPages) page.Value.Visible = ReferenceEquals(page.Value, selected);
            selected.BringToFront();
        }
        foreach (var button in _navigationButtons)
        {
            var active = button.Key.Equals(pageName, StringComparison.OrdinalIgnoreCase);
            button.Value.Font = new Font("Segoe UI Semibold", 9.5f, active ? FontStyle.Bold : FontStyle.Regular);
            button.Value.Tag = active ? "nav-selected" : "nav";
            button.Value.Invalidate();
        }
        if (_pageBodies.TryGetValue(pageName, out var body))
        {
            if (_pageScrollHosts.TryGetValue(pageName, out var scrollHost))
            {
                scrollHost.RecalculateLayout();
                if (scrollHost.AvailableClientWidth > 0)
                {
                    body.Width = scrollHost.AvailableClientWidth;
                }
            }
            ResizePageCards(body, 0);
            body.PerformLayout();
            body.Invalidate(true);
        }
        if (_pageScrollHosts.TryGetValue(pageName, out var pageScroll)) pageScroll.RecalculateLayout();
        ApplyShellTheme();
    }

    private void BuildSearchPopup()
    {
        _searchResultsScroll = new MidsVScrollPanel
        {
            Width = 430,
            Height = 250,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            Tag = "search-results-scroll"
        };
        _searchResults = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            AutoScroll = false,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            Tag = "search-results-content"
        };
        _searchResultsScroll.AvailableClientWidthChanged += (_, width) => LayoutSearchResults(width);
        _searchResults.SizeChanged += (_, _) => _searchResultsScroll.RecalculateLayout();
        _searchResultsScroll.Controls.Add(_searchResults);
        var host = new ToolStripControlHost(_searchResultsScroll)
        {
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            AutoSize = false,
            Size = _searchResultsScroll.Size
        };
        _searchPopup = new ToolStripDropDown { Padding = new Padding(1), AutoClose = true };
        _searchPopup.Items.Add(host);
    }

    private void LayoutSearchResults(int width)
    {
        if (_searchResults is null || _searchResultsScroll is null) return;
        _searchResults.Width = width;
        foreach (Control item in _searchResults.Controls) item.Width = width;
        _searchResults.Height = Math.Max(1, _searchResults.PreferredSize.Height);
        _searchResultsScroll.RecalculateLayout();
    }

    private void UpdateSearchResults()
    {
        if (_settingsSearch == null || _searchResults == null || _searchPopup == null) return;
        var query = _settingsSearch.Text.Trim();
        if (query.Length < 2) { _searchPopup.Close(); return; }
        var matches = _searchIndex
            .Select(item => (Item: item, Score: SearchScore(item, query)))
            .Where(match => match.Score > 0)
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Item.Page)
            .Take(12)
            .Select(match => new SearchResultItem(match.Item))
            .ToList();
        _visibleSearchResults = matches.Count == 0 ? [SearchResultItem.Empty(query)] : matches;
        _selectedSearchResultIndex = _visibleSearchResults[0].Setting is null ? -1 : 0;
        foreach (Control existing in _searchResults.Controls.Cast<Control>().ToArray()) existing.Dispose();
        _searchResults.Controls.Clear();
        for (var index = 0; index < _visibleSearchResults.Count; index++)
        {
            var resultIndex = index;
            var result = _visibleSearchResults[index];
            var item = new MidsSettingsListItem
            {
                Text = result.Text,
                Height = 36,
                Selected = index == _selectedSearchResultIndex,
                Enabled = result.Setting is not null,
                Cursor = result.Setting is null ? Cursors.Default : Cursors.Hand,
                AccessibleName = result.Text
            };
            item.Click += (_, _) =>
            {
                if (result.Setting is null) return;
                SelectSearchResult(resultIndex, focus: false);
                ActivateSelectedSearchResult();
            };
            item.KeyDown += (_, args) =>
            {
                if (args.KeyCode == Keys.Down)
                {
                    SelectSearchResult(Math.Min(_visibleSearchResults.Count - 1, resultIndex + 1), focus: true);
                    args.Handled = true;
                }
                else if (args.KeyCode == Keys.Up)
                {
                    SelectSearchResult(Math.Max(0, resultIndex - 1), focus: true);
                    args.Handled = true;
                }
            };
            _searchResults.Controls.Add(item);
        }
        LayoutSearchResults(_searchResultsScroll.AvailableClientWidth);
        _searchResultsScroll.ScrollToTop();
        if (!_searchPopup.Visible) _searchPopup.Show(_settingsSearch, new Point(0, _settingsSearch.Height + 3));
    }

    private void SelectSearchResult(int index, bool focus)
    {
        if (_searchResults is null || index < 0 || index >= _visibleSearchResults.Count ||
            _visibleSearchResults[index].Setting is null) return;
        _selectedSearchResultIndex = index;
        var items = _searchResults.Controls.OfType<MidsSettingsListItem>().ToArray();
        for (var itemIndex = 0; itemIndex < items.Length; itemIndex++) items[itemIndex].Selected = itemIndex == index;
        if (index < items.Length)
        {
            _searchResultsScroll?.ScrollControlIntoView(items[index]);
            if (focus) items[index].Focus();
        }
    }

    private sealed record SearchResultItem(SearchSetting? Setting, string Text)
    {
        public SearchResultItem(SearchSetting setting) : this(setting, $"{setting.Page}   ·   {setting.Label}") { }
        public static SearchResultItem Empty(string query) => new(null, $"No settings found for “{query}”");
        public override string ToString() => Text;
    }

    private static int SearchScore(SearchSetting item, string query)
    {
        if (item.Label.Equals(query, StringComparison.OrdinalIgnoreCase)) return 100;
        if (item.Label.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 80;
        if (item.Label.Contains(query, StringComparison.OrdinalIgnoreCase)) return 60;
        if (item.Description.Contains(query, StringComparison.OrdinalIgnoreCase)) return 35;
        if (item.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase)) return 25;
        if (item.Page.Contains(query, StringComparison.OrdinalIgnoreCase)) return 15;
        return 0;
    }

    private void SearchOnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_searchResults == null || _searchPopup?.Visible != true) return;
        if (e.KeyCode == Keys.Down)
        {
            SelectSearchResult(Math.Max(0, _selectedSearchResultIndex), focus: true);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter)
        {
            ActivateSelectedSearchResult();
            e.Handled = true;
        }
    }

    private void ActivateSelectedSearchResult()
    {
        if (_selectedSearchResultIndex < 0 || _selectedSearchResultIndex >= _visibleSearchResults.Count ||
            _visibleSearchResults[_selectedSearchResultIndex].Setting is not { } setting) return;
        _searchPopup?.Close();
        NavigateTo(setting.Page);
        if (setting.Target is MidsSettingsButton { Tag: "collapsible-details", Text: "Show Details" } collapsible)
        {
            collapsible.PerformClick();
        }
        if (_pageScrollHosts.TryGetValue(setting.Page, out var scrollHost)) scrollHost.ScrollControlIntoView(setting.Card);
        setting.Target.Focus();
        FlashControl(setting.Card);
    }

    private async void FlashControl(Control control)
    {
        var original = control.BackColor;
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        control.BackColor = Color.FromArgb(75, palette.Focus);
        control.Invalidate(true);
        await Task.Delay(500);
        if (!control.IsDisposed) { control.BackColor = original; control.Invalidate(true); }
    }

    private void ResizePageCards(Panel page, int reservedScrollBarWidth = 0)
    {
        if (!_pageCards.TryGetValue(page, out var cards)) return;

        var metrics = SettingsLayoutMetrics.Calculate(
            page.ClientSize.Width - page.Padding.Horizontal,
            reservedScrollBarWidth,
            page.DeviceDpi);
        var scale = Math.Max(1f, page.DeviceDpi / 96f);
        var gap = Math.Max(1, (int)Math.Round(SettingsLayoutMetrics.LogicalCardGap * scale));
        var left = page.Padding.Left;
        var top = page.Padding.Top;
        var singleColumnTop = top;
        var columnTops = new[] { top, top };
        var nextColumn = 0;

        page.SuspendLayout();
        foreach (var card in cards)
        {
            var fullWidth = Equals(card.Tag, "full-card");
            var requiredHeight = CalculateRequiredCardHeight(card);
            if (card.Height != requiredHeight) card.Height = requiredHeight;

            if (fullWidth)
            {
                var fullTop = metrics.UsesTwoColumns ? Math.Max(columnTops[0], columnTops[1]) : singleColumnTop;
                card.Bounds = new Rectangle(left, fullTop, metrics.AvailableWidth, requiredHeight);
                var nextTop = fullTop + requiredHeight + gap;
                singleColumnTop = nextTop;
                columnTops[0] = nextTop;
                columnTops[1] = nextTop;
                nextColumn = 0;
                continue;
            }

            if (!metrics.UsesTwoColumns)
            {
                card.Bounds = new Rectangle(left, singleColumnTop, metrics.AvailableWidth, requiredHeight);
                singleColumnTop += requiredHeight + gap;
                continue;
            }

            // Keep the visual reading order (left, right, left, right) while allowing
            // each column to stack independently. A tall right-hand card must not
            // push the next left-hand card down and leave an artificial empty row.
            var column = nextColumn;
            var x = left + column * (metrics.CardWidth + gap);
            var cardTop = columnTops[column];
            card.Bounds = new Rectangle(x, cardTop, metrics.CardWidth, requiredHeight);
            columnTops[column] = cardTop + requiredHeight + gap;
            nextColumn = (nextColumn + 1) % 2;
        }

        var layoutBottom = metrics.UsesTwoColumns ? Math.Max(columnTops[0], columnTops[1]) : singleColumnTop;
        var contentBottom = Math.Max(top + 1, layoutBottom - (cards.Count > 0 ? gap : 0));
        var requiredPageHeight = contentBottom + page.Padding.Bottom;
        if (page.Height != requiredPageHeight) page.Height = requiredPageHeight;
        page.ResumeLayout(false);
    }

    private int CalculateRequiredCardHeight(MidsCardPanel card)
    {
        var requested = _cardMinimumHeights.TryGetValue(card, out var height) ? height : card.Height;
        var headerHeight = card is MidsSettingsSectionCard settingsCard &&
                           !string.IsNullOrWhiteSpace(settingsCard.Description)
            ? 44
            : 28;
        var rows = CardRows(card);
        var rowsHeight = rows.Controls.OfType<MidsSettingsRow>()
            .Where(control => control.Visible)
            .Sum(control => control.Height + control.Margin.Vertical);
        var measured = card.Padding.Vertical + headerHeight + rowsHeight;
        return Math.Max(requested, measured);
    }

    private void ApplyShellTheme()
    {
        var theme = ThemeManager.CurrentTheme ?? ThemeManager.DesignTime;
        var palette = theme.Settings!;
        BackColor = palette.Page;
        ForeColor = palette.Text;
        foreach (var control in EnumerateControls(this))
        {
            control.ForeColor = control.Tag switch
            {
                "muted" => palette.MutedText,
                "warning" => palette.Warning,
                _ => palette.Text
            };
            switch (control)
            {
                case TextBox textBox when textBox.Parent is MidsSettingsNumberBox:
                    // MidsSettingsNumberBox owns and themes this borderless editor.
                    // Re-applying a native FixedSingle border here creates the white
                    // inset rectangle that looks like a second overlapping control.
                    textBox.BorderStyle = BorderStyle.None;
                    textBox.BackColor = palette.Input;
                    textBox.ForeColor = textBox.Enabled ? palette.Text : palette.DisabledText;
                    break;
                case TextBox textBox:
                    textBox.BackColor = palette.Input;
                    textBox.ForeColor = palette.Text;
                    textBox.BorderStyle = Equals(textBox.Tag, "borderless-input") ? BorderStyle.None : BorderStyle.FixedSingle;
                    break;
                case MidsDropDownList customDropDown:
                    // This control paints its entire closed surface. Mutating the
                    // native ComboBox FlatStyle changes its non-client metrics after
                    // layout and can place the native surface over the custom one.
                    customDropDown.Invalidate();
                    break;
                case ComboBox comboBox:
                    comboBox.BackColor = palette.Input;
                    comboBox.ForeColor = palette.Text;
                    comboBox.FlatStyle = FlatStyle.Flat;
                    break;
                case NumericUpDown numeric:
                    numeric.BackColor = palette.Input;
                    numeric.ForeColor = palette.Text;
                    break;
                case CheckedListBox checkedList:
                    checkedList.BackColor = palette.Input;
                    checkedList.ForeColor = palette.Text;
                    break;
                case ListBox listBox:
                    listBox.BackColor = palette.Input;
                    listBox.ForeColor = palette.Text;
                    break;
            }
            switch (control.Tag as string)
            {
                case "header": control.BackColor = palette.CardRaised; break;
                case "shell-title": control.BackColor = Color.Transparent; break;
                case "footer-status": control.BackColor = palette.CardRaised; break;
                case "search-shell":
                    if (control is MidsCardPanel searchShell)
                    {
                        searchShell.CardColor = palette.Input;
                        searchShell.CardBorderColor = palette.Border;
                    }
                    break;
                case "navigation": control.BackColor = palette.Navigation; break;
                case "footer": control.BackColor = palette.CardRaised; break;
                case "page-viewport": case "page-host": case "page": case "page-scroll": case "page-body": control.BackColor = palette.Page; break;
                case "theme-gallery": case "theme-tile-flow": control.BackColor = palette.Card; break;
                case "settings-mini-scroll": case "settings-list-scroll": case "settings-detail-scroll":
                case "settings-list-content": control.BackColor = palette.Input; break;
                case "search-results-scroll": case "search-results-content": control.BackColor = palette.CardRaised; break;
                case "nav-selected": control.BackColor = palette.NavigationSelectedTop; break;
                case "badge:Success": control.BackColor = Color.FromArgb(38, palette.Success); control.ForeColor = palette.Success; break;
                case "badge:Warning": control.BackColor = Color.FromArgb(38, palette.Warning); control.ForeColor = palette.Warning; break;
                case "badge:Development": control.BackColor = Color.FromArgb(38, palette.TrustDevelopment); control.ForeColor = palette.TrustDevelopment; break;
                case "badge:Error": control.BackColor = Color.FromArgb(38, palette.Error); control.ForeColor = palette.Error; break;
                case "preview-accent": control.ForeColor = palette.Focus; break;
            }
        }
        if (_databaseStatus != null)
        {
            _databaseStatus.ForeColor = DatabaseSessionManager.Instance.Current.TrustKind switch
            {
                DatabaseTrustKind.OfficialProvider => palette.TrustOfficial,
                DatabaseTrustKind.CustomUnsigned => palette.TrustCustom,
                DatabaseTrustKind.DevelopmentUnsigned => palette.Warning,
                DatabaseTrustKind.LocallyModifiedProvider => palette.Error,
                _ => palette.Error
            };
        }
        if (_searchResults != null) { _searchResults.BackColor = palette.CardRaised; _searchResults.ForeColor = palette.Text; }
        if (_searchResultsScroll != null) _searchResultsScroll.BackColor = palette.CardRaised;
        if (_searchPopup != null) _searchPopup.BackColor = palette.Border;
        TryEnableDarkTitleBar();
        Invalidate(true);
    }

    private void RefreshUpdateStatus()
    {
        if (_updateStatus != null)
        {
            _updateStatus.Text = DescribeUpdateStateCompact();
            _updateStatus.Tag = UpdateStatusTone();
            _settingsToolTip.SetToolTip(_updateStatus, DescribeUpdateState());
            ApplyShellTheme();
        }
    }

    private static IEnumerable<Control> EnumerateControls(Control root)
    {
        foreach (Control control in root.Controls)
        {
            yield return control;
            foreach (var nested in EnumerateControls(control)) yield return nested;
        }
    }

    private static string DescribeBuildsFolderCompact(string path)
    {
        try
        {
            var trimmed = Path.TrimEndingDirectorySeparator(path);
            var name = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(name) ? trimmed : name;
        }
        catch
        {
            return path;
        }
    }

    private static string DescribeCurrentDatabaseCompact()
    {
        var current = DatabaseSessionManager.Instance.Current;
        var trust = current.TrustKind switch
        {
            DatabaseTrustKind.OfficialProvider => "Official",
            DatabaseTrustKind.CustomUnsigned => "Unofficial",
            DatabaseTrustKind.DevelopmentUnsigned => "Unofficial",
            DatabaseTrustKind.LocallyModifiedProvider => "Local edits",
            _ => "Unverified"
        };
        return $"● {trust}";
    }

    private static string DescribeUpdateStateCompact(bool? automaticUpdatesEnabled = null)
    {
        var updates = MidsContext.Config!.AutomaticUpdates;
        if (!(automaticUpdatesEnabled ?? updates.AutomaticUpdatesEnabled)) return "Updates · Off";
        if (updates.Deferrals.HasUnresolved) return "Updates · Deferred";
        // The full last-check wording is available on the Updates page and tooltip.
        // Keep the persistent strip compact enough to remain legible at minimum width.
        return updates.LastCheckedUtc is null ? "Updates · Ready" : "Updates · Current";
    }

    private static string UpdateStatusTone(bool? automaticUpdatesEnabled = null)
    {
        var updates = MidsContext.Config!.AutomaticUpdates;
        if (!(automaticUpdatesEnabled ?? updates.AutomaticUpdatesEnabled)) return "muted";
        return updates.Deferrals.HasUnresolved ? "warning" : "muted";
    }

    private static string DescribeCurrentDatabase()
    {
        var current = DatabaseSessionManager.Instance.Current;
        return current.TrustKind switch
        {
            DatabaseTrustKind.OfficialProvider => $"● {current.DisplayName} · Official provider",
            DatabaseTrustKind.CustomUnsigned => $"● {current.DisplayName} · Custom database",
            DatabaseTrustKind.DevelopmentUnsigned => $"● {current.DisplayName} · Development database",
            DatabaseTrustKind.LocallyModifiedProvider => $"● {current.DisplayName} · Local edits",
            _ => $"● {current.DisplayName} · Invalid / unsupported"
        };
    }

    private static string DescribeUpdateState()
    {
        var updates = MidsContext.Config!.AutomaticUpdates;
        if (!updates.AutomaticUpdatesEnabled) return "Updates: Automatic checks off";
        if (updates.Deferrals.HasUnresolved) return "Updates: Deferred · manual check required";
        return updates.LastCheckedUtc is { } checkedAt ? "Updates: Checked " + checkedAt.ToLocalTime().ToString("g") : "Updates: Not checked yet";
    }

    private static string DescribeDatabaseTechnicalDetails()
    {
        var session = DatabaseSessionManager.Instance.Current;
        var manifest = session.Manifest;
        var local = manifest.LocalDatabase;
        var trust = session.TrustEvaluation;
        string hash;
        try { hash = DatabaseSessionManager.ComputePackageHash(session.PackagePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            hash = "Unavailable (package file cannot be read)";
        }
        return $"Database: {session.DisplayName}\r\nID: {session.DatabaseId}\r\nProvider: {session.Provider}\r\nVersion: {session.Version}\r\n" +
               $"Trust evaluated when loaded: {trust.Summary}\r\n{trust.TechnicalDetails}\r\n" +
               $"Package file SHA-256 (on disk): {hash}\r\nRuntime fingerprint: {session.RuntimeFingerprint}\r\n" +
               (session.TrustKind != DatabaseTrustKind.CustomUnsigned ? string.Empty :
                   $"Base provider: {local.BaseProvider}\r\nBase version: {local.BasePackageVersion}\r\nBase package SHA-256: {local.BasePackageSha256}\r\n" +
                   $"Parent ID: {local.ParentDatabaseId}\r\nParent name: {local.ParentDisplayName}\r\nParent version: {local.ParentPackageVersion}\r\nParent content SHA-256: {local.ParentContentSha256}\r\n") +
               $"Package: {session.PackagePath}";
    }

    private static string DescribeRecentBuildDatabase(string? buildPath)
    {
        if (!string.IsNullOrWhiteSpace(buildPath) && File.Exists(buildPath) &&
            Path.GetExtension(buildPath).Equals(".mbd", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var metadata = JObject.Parse(File.ReadAllText(buildPath))[nameof(CharacterBuildData.BuiltWith)];
                if (metadata != null)
                {
                    var databaseId = metadata.Value<string>("DatabaseId");
                    var identity = string.IsNullOrWhiteSpace(databaseId)
                        ? metadata.Value<string>("DatabaseProvider")
                        : databaseId;
                    return $"Saved with {metadata.Value<string>("Database")} ({identity})";
                }
            }
            catch
            {
                return "Database identity could not be read from the recent build.";
            }
        }

        if (!string.IsNullOrWhiteSpace(buildPath) &&
            Path.GetExtension(buildPath).Equals(".mxd", StringComparison.OrdinalIgnoreCase))
        {
            return "Legacy MXD build · database identity is resolved during load.";
        }

        var current = DatabaseSessionManager.Instance.Current;
        return $"Current database · {current.DisplayName} ({current.DatabaseId})";
    }

    private static void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var value = (double)bytes;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1) { value /= 1024; index++; }
        return $"{value:0.#} {units[index]}";
    }

    private void TryEnableDarkTitleBar()
    {
        if (!OperatingSystem.IsWindows() || !IsHandleCreated) return;
        try
        {
            var enabled = 1;
            if (DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int)) != 0)
            {
                _ = DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
            }

            var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
            var caption = ColorTranslator.ToWin32(palette.CardRaised);
            var captionText = ColorTranslator.ToWin32(palette.Text);
            _ = DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
            _ = DwmSetWindowAttribute(Handle, 36, ref captionText, sizeof(int));
        }
        catch
        {
            // Cosmetic fallback only.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);
}
