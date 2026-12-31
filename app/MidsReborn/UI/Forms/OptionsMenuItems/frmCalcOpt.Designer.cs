#nullable enable

using System.ComponentModel;
using Mids_Reborn.UI.Controls;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems;

partial class frmCalcOpt
{
    private IContainer? components;

    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new Container();
        settingsShell = new TableLayoutPanel();
        settingsHeader = new MidsSettingsHeaderPanel();
        settingsSearchShell = new MidsCardPanel();
        settingsSearchTextBox = new TextBox();
        settingsSearchCueLabel = new Label();
        settingsNavigation = new FlowLayoutPanel();
        navGeneralButton = CreateNavigationButton("  ◆    General", "General settings");
        navEnhancementsButton = CreateNavigationButton("  ◆    Planner", "Planner settings");
        navInteractionButton = CreateNavigationButton("  ◆    Interaction", "Interaction settings");
        navUpdatesButton = CreateNavigationButton("  ◆    Updates", "Update settings");
        navAdvancedButton = CreateNavigationButton("  ⚙    Advanced", "Advanced settings");
        settingsPageViewport = new Panel();
        settingsPageHost = new TabControl();

        settingsGeneralPage = new TabPage();
        settingsGeneralHeading = new Panel();
        settingsGeneralTitle = new Label();
        settingsGeneralDescription = new Label();
        settingsGeneralScroll = new MidsVScrollPanel();
        settingsGeneralBody = new Panel();
        generalDatabaseIdentityCard = CreateCard("Database Identity", true);
        generalStartupCard = CreateCard("Startup", true);
        generalBuildStorageCard = CreateCard("Build Storage", true);

        settingsEnhancementsPage = new TabPage();
        settingsEnhancementsHeading = new Panel();
        settingsEnhancementsTitle = new Label();
        settingsEnhancementsDescription = new Label();
        settingsEnhancementsScroll = new MidsVScrollPanel();
        settingsEnhancementsBody = new Panel();
        enhancementsScenarioCard = CreateCard("Scenario Defaults", false);
        enhancementsRegularCard = CreateCard("Regular Enhancements", false);
        enhancementsInventionCard = CreateCard("Invention Enhancements", false);
        enhancementsDisplayCard = CreateCard("Enhancement Display", false);

        settingsInteractionPage = new TabPage();
        settingsInteractionHeading = new Panel();
        settingsInteractionTitle = new Label();
        settingsInteractionDescription = new Label();
        settingsInteractionScroll = new MidsVScrollPanel();
        settingsInteractionBody = new Panel();
        interactionScenariosCard = CreateCard("Drag & Drop Scenarios", true);
        interactionPopupCard = CreateCard("Popup & Tooltip Behavior", false);
        interactionInputCard = CreateCard("Input & Text", false);

        settingsUpdatesPage = new TabPage();
        settingsUpdatesHeading = new Panel();
        settingsUpdatesTitle = new Label();
        settingsUpdatesDescription = new Label();
        settingsUpdatesScroll = new MidsVScrollPanel();
        settingsUpdatesBody = new Panel();
        updatesAutomaticCard = CreateCard("Automatic Updates", true);

        settingsAdvancedPage = new TabPage();
        settingsAdvancedHeading = new Panel();
        settingsAdvancedTitle = new Label();
        settingsAdvancedDescription = new Label();
        settingsAdvancedScroll = new MidsVScrollPanel();
        settingsAdvancedBody = new Panel();
        advancedFileAssociationsCard = CreateCard("Build File Associations", true);
        advancedSharingSchemaCard = CreateCard("Build Sharing Schema", true);

        settingsDatabaseStatus = CreateStatusLabel();
        settingsUpdateStatus = CreateStatusLabel();
        settingsBuildsStatus = CreateStatusLabel();
        settingsRestoreStatus = CreateStatusLabel();
        settingsDirtyStatus = CreateStatusLabel();
        btnCancel = new MidsSettingsButton();
        btnOK = new MidsSettingsButton();

        SuspendLayout();

        settingsShell.ColumnCount = 2;
        settingsShell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210F));
        settingsShell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        settingsShell.RowCount = 3;
        settingsShell.RowStyles.Add(new RowStyle(SizeType.Absolute, 58F));
        settingsShell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        settingsShell.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));
        settingsShell.Dock = DockStyle.Fill;
        settingsShell.Margin = Padding.Empty;
        settingsShell.Name = "settingsShell";

        var settingsTitleLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI Semibold", 16F),
            Margin = new Padding(18, 0, 0, 0),
            Text = "Settings",
            TextAlign = ContentAlignment.MiddleLeft,
            Tag = "shell-title",
            UseMnemonic = false
        };
        settingsHeader.ColumnCount = 2;
        settingsHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        settingsHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360F));
        settingsHeader.Controls.Add(settingsTitleLabel, 0, 0);
        settingsHeader.Controls.Add(settingsSearchShell, 1, 0);
        settingsHeader.Dock = DockStyle.Fill;
        settingsHeader.Margin = Padding.Empty;
        settingsHeader.Name = "settingsHeader";
        settingsHeader.Padding = new Padding(0, 10, 18, 10);
        settingsHeader.RowCount = 1;
        settingsHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        settingsHeader.Tag = "header";

        settingsSearchShell.CardColor = null;
        settingsSearchShell.CardBorderColor = null;
        settingsSearchShell.Controls.Add(settingsSearchTextBox);
        settingsSearchShell.Controls.Add(settingsSearchCueLabel);
        settingsSearchShell.Dock = DockStyle.Fill;
        settingsSearchShell.Margin = Padding.Empty;
        settingsSearchShell.Name = "settingsSearchShell";
        settingsSearchShell.Padding = new Padding(10, 3, 10, 3);
        settingsSearchShell.Tag = "search-shell";
        settingsSearchTextBox.BorderStyle = BorderStyle.None;
        settingsSearchTextBox.Dock = DockStyle.Fill;
        settingsSearchTextBox.Font = new Font("Segoe UI", 10F);
        settingsSearchTextBox.Name = "settingsSearchTextBox";
        settingsSearchTextBox.Tag = "borderless-input";
        settingsSearchTextBox.AccessibleName = "Search settings";
        settingsSearchCueLabel.BackColor = Color.Transparent;
        settingsSearchCueLabel.Dock = DockStyle.Fill;
        settingsSearchCueLabel.Font = new Font("Segoe UI", 9.25F);
        settingsSearchCueLabel.Name = "settingsSearchCueLabel";
        settingsSearchCueLabel.Tag = "muted";
        settingsSearchCueLabel.Text = "Search settings…";
        settingsSearchCueLabel.TextAlign = ContentAlignment.MiddleLeft;

        settingsNavigation.Controls.AddRange([
            navGeneralButton,
            navEnhancementsButton,
            navInteractionButton,
            navUpdatesButton,
            navAdvancedButton
        ]);
        settingsNavigation.Dock = DockStyle.Fill;
        settingsNavigation.FlowDirection = FlowDirection.TopDown;
        settingsNavigation.Margin = Padding.Empty;
        settingsNavigation.Name = "settingsNavigation";
        settingsNavigation.Padding = new Padding(0, 12, 0, 0);
        settingsNavigation.Tag = "navigation";
        settingsNavigation.WrapContents = false;

        settingsPageViewport.Controls.Add(settingsPageHost);
        settingsPageViewport.Dock = DockStyle.Fill;
        settingsPageViewport.Margin = Padding.Empty;
        settingsPageViewport.Name = "settingsPageViewport";
        settingsPageViewport.Tag = "page-viewport";
        settingsPageHost.Controls.AddRange([
            settingsGeneralPage,
            settingsEnhancementsPage,
            settingsInteractionPage,
            settingsUpdatesPage,
            settingsAdvancedPage
        ]);
        settingsPageHost.Dock = DockStyle.Fill;
        settingsPageHost.Margin = Padding.Empty;
        settingsPageHost.Name = "settingsPageHost";
        settingsPageHost.Tag = "page-host";

        ConfigurePage(settingsGeneralPage, "General", settingsGeneralHeading, settingsGeneralTitle,
            settingsGeneralDescription, settingsGeneralScroll, settingsGeneralBody,
            generalDatabaseIdentityCard, generalStartupCard, generalBuildStorageCard);
        ConfigurePage(settingsEnhancementsPage, "Planner", settingsEnhancementsHeading,
            settingsEnhancementsTitle, settingsEnhancementsDescription, settingsEnhancementsScroll,
            settingsEnhancementsBody, enhancementsScenarioCard, enhancementsRegularCard, enhancementsInventionCard,
            enhancementsDisplayCard);
        ConfigurePage(settingsInteractionPage, "Interaction", settingsInteractionHeading,
            settingsInteractionTitle, settingsInteractionDescription, settingsInteractionScroll,
            settingsInteractionBody, interactionScenariosCard, interactionPopupCard,
            interactionInputCard);
        ConfigurePage(settingsUpdatesPage, "Updates", settingsUpdatesHeading, settingsUpdatesTitle,
            settingsUpdatesDescription, settingsUpdatesScroll, settingsUpdatesBody,
            updatesAutomaticCard);
        ConfigurePage(settingsAdvancedPage, "Advanced", settingsAdvancedHeading,
            settingsAdvancedTitle, settingsAdvancedDescription, settingsAdvancedScroll,
            settingsAdvancedBody, advancedFileAssociationsCard, advancedSharingSchemaCard);

        var settingsStatusStrip = new TableLayoutPanel
        {
            ColumnCount = 5,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Name = "settingsStatusStrip",
            RowCount = 1,
            Tag = "footer-status"
        };
        settingsStatusStrip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        settingsStatusStrip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        settingsStatusStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        settingsStatusStrip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        settingsStatusStrip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        // Only the folder summary may ellipsize; statuses use their actual font's preferred width.
        settingsBuildsStatus.AutoSize = false;
        settingsStatusStrip.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        settingsStatusStrip.Controls.Add(settingsDatabaseStatus, 0, 0);
        settingsStatusStrip.Controls.Add(settingsUpdateStatus, 1, 0);
        settingsStatusStrip.Controls.Add(settingsBuildsStatus, 2, 0);
        settingsStatusStrip.Controls.Add(settingsRestoreStatus, 3, 0);
        settingsStatusStrip.Controls.Add(settingsDirtyStatus, 4, 0);
        var settingsFooterActions = new FlowLayoutPanel
        {
            Anchor = AnchorStyles.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = Padding.Empty,
            Name = "settingsFooterActions",
            WrapContents = false
        };
        btnCancel.DialogResult = DialogResult.Cancel;
        btnCancel.Margin = new Padding(8, 0, 0, 0);
        btnCancel.Name = "btnCancel";
        btnCancel.Role = MidsSettingsButtonRole.Secondary;
        btnCancel.Size = new Size(92, 34);
        btnCancel.Text = "Cancel";
        btnCancel.Click += btnCancel_Click;
        btnOK.Enabled = false;
        btnOK.Margin = Padding.Empty;
        btnOK.Name = "btnOK";
        btnOK.Role = MidsSettingsButtonRole.Primary;
        btnOK.Size = new Size(116, 34);
        btnOK.Text = "Save Changes";
        btnOK.Click += btnOK_Click;
        settingsFooterActions.Controls.Add(btnCancel);
        settingsFooterActions.Controls.Add(btnOK);
        var settingsFooter = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Name = "settingsFooter",
            Padding = new Padding(14, 0, 14, 0),
            RowCount = 1,
            Tag = "footer"
        };
        settingsFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        settingsFooter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        settingsFooter.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        settingsFooter.Controls.Add(settingsStatusStrip, 0, 0);
        settingsFooter.Controls.Add(settingsFooterActions, 1, 0);

        settingsShell.Controls.Add(settingsHeader, 0, 0);
        settingsShell.SetColumnSpan(settingsHeader, 2);
        settingsShell.Controls.Add(settingsNavigation, 0, 1);
        settingsShell.Controls.Add(settingsPageViewport, 1, 1);
        settingsShell.Controls.Add(settingsFooter, 0, 2);
        settingsShell.SetColumnSpan(settingsFooter, 2);
        Controls.Add(settingsShell);

        AcceptButton = btnOK;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        CancelButton = btnCancel;
        ClientSize = new Size(1180, 760);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        MinimumSize = new Size(960, 640);
        Name = "frmCalcOpt";
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Text = "Mids Reborn Settings";
        ResumeLayout(false);
    }

    private static MidsSettingsButton CreateNavigationButton(string text, string accessibleName) => new()
    {
        AccessibleName = accessibleName,
        Font = new Font("Segoe UI Semibold", 9F),
        Margin = Padding.Empty,
        MinimumSize = new Size(0, 34),
        Padding = new Padding(11, 0, 11, 0),
        Role = MidsSettingsButtonRole.Navigation,
        Size = new Size(210, 38),
        Text = text,
        TextAlign = ContentAlignment.MiddleLeft,
        UseVisualStyleBackColor = false
    };

    private static MidsSettingsSectionCard CreateCard(string title, bool fullWidth) => new()
    {
        BackColor = Color.Transparent,
        Description = string.Empty,
        FullWidth = fullWidth,
        Margin = new Padding(0, 0, 10, 10),
        Padding = new Padding(12),
        Size = new Size(fullWidth ? 900 : 444, 160),
        Tag = fullWidth ? "full-card" : "half-card",
        Title = title
    };

    private static Label CreateStatusLabel() => new()
    {
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        AutoSize = true,
        Margin = new Padding(0, 0, 8, 0),
        TextAlign = ContentAlignment.MiddleLeft,
        UseMnemonic = false,
        Width = 150
    };

    private static void ConfigurePage(
        TabPage page,
        string name,
        Panel heading,
        Label title,
        Label description,
        MidsVScrollPanel scroll,
        Panel body,
        params MidsSettingsSectionCard[] cards)
    {
        page.BackColor = Color.FromArgb(5, 20, 34);
        page.Controls.Add(scroll);
        page.Controls.Add(heading);
        page.Name = "settings" + name.Replace(" ", string.Empty) + "Page";
        page.Padding = new Padding(16, 12, 16, 8);
        page.Tag = "page";
        page.Text = name;

        heading.Controls.Add(description);
        heading.Controls.Add(title);
        heading.Dock = DockStyle.Top;
        heading.Height = 58;
        heading.Margin = Padding.Empty;
        heading.Tag = "page-heading";
        title.Dock = DockStyle.Top;
        title.Font = new Font("Segoe UI Semibold", 16F);
        title.Height = 29;
        title.Text = name;
        title.UseMnemonic = false;
        description.Dock = DockStyle.Fill;
        description.Font = new Font("Segoe UI", 9F);
        description.Padding = new Padding(0, 2, 0, 0);
        description.Tag = "muted";
        description.UseMnemonic = false;

        scroll.Controls.Add(body);
        scroll.DirectContent = true;
        scroll.Dock = DockStyle.Fill;
        scroll.Margin = Padding.Empty;
        scroll.MinimumSize = new Size(64, 64);
        scroll.Tag = "page-scroll";
        body.Controls.AddRange(cards);
        body.Dock = DockStyle.Top;
        body.Height = 1;
        body.Margin = Padding.Empty;
        body.Padding = new Padding(0, 0, 0, 8);
        body.Tag = "page-body";
    }

    private TableLayoutPanel settingsShell = null!;
    private MidsSettingsHeaderPanel settingsHeader = null!;
    private MidsCardPanel settingsSearchShell = null!;
    private TextBox settingsSearchTextBox = null!;
    private Label settingsSearchCueLabel = null!;
    private FlowLayoutPanel settingsNavigation = null!;
    private MidsSettingsButton navGeneralButton = null!;
    private MidsSettingsButton navEnhancementsButton = null!;
    private MidsSettingsButton navInteractionButton = null!;
    private MidsSettingsButton navUpdatesButton = null!;
    private MidsSettingsButton navAdvancedButton = null!;
    private Panel settingsPageViewport = null!;
    private TabControl settingsPageHost = null!;

    private TabPage settingsGeneralPage = null!;
    private Panel settingsGeneralHeading = null!;
    private Label settingsGeneralTitle = null!;
    private Label settingsGeneralDescription = null!;
    private MidsVScrollPanel settingsGeneralScroll = null!;
    private Panel settingsGeneralBody = null!;
    private MidsSettingsSectionCard generalDatabaseIdentityCard = null!;
    private MidsSettingsSectionCard generalStartupCard = null!;
    private MidsSettingsSectionCard generalBuildStorageCard = null!;

    private TabPage settingsEnhancementsPage = null!;
    private Panel settingsEnhancementsHeading = null!;
    private Label settingsEnhancementsTitle = null!;
    private Label settingsEnhancementsDescription = null!;
    private MidsVScrollPanel settingsEnhancementsScroll = null!;
    private Panel settingsEnhancementsBody = null!;
    private MidsSettingsSectionCard enhancementsScenarioCard = null!;
    private MidsSettingsSectionCard enhancementsRegularCard = null!;
    private MidsSettingsSectionCard enhancementsInventionCard = null!;
    private MidsSettingsSectionCard enhancementsDisplayCard = null!;

    private TabPage settingsInteractionPage = null!;
    private Panel settingsInteractionHeading = null!;
    private Label settingsInteractionTitle = null!;
    private Label settingsInteractionDescription = null!;
    private MidsVScrollPanel settingsInteractionScroll = null!;
    private Panel settingsInteractionBody = null!;
    private MidsSettingsSectionCard interactionScenariosCard = null!;
    private MidsSettingsSectionCard interactionPopupCard = null!;
    private MidsSettingsSectionCard interactionInputCard = null!;

    private TabPage settingsUpdatesPage = null!;
    private Panel settingsUpdatesHeading = null!;
    private Label settingsUpdatesTitle = null!;
    private Label settingsUpdatesDescription = null!;
    private MidsVScrollPanel settingsUpdatesScroll = null!;
    private Panel settingsUpdatesBody = null!;
    private MidsSettingsSectionCard updatesAutomaticCard = null!;

    private TabPage settingsAdvancedPage = null!;
    private Panel settingsAdvancedHeading = null!;
    private Label settingsAdvancedTitle = null!;
    private Label settingsAdvancedDescription = null!;
    private MidsVScrollPanel settingsAdvancedScroll = null!;
    private Panel settingsAdvancedBody = null!;
    private MidsSettingsSectionCard advancedFileAssociationsCard = null!;
    private MidsSettingsSectionCard advancedSharingSchemaCard = null!;

    private Label settingsDatabaseStatus = null!;
    private Label settingsUpdateStatus = null!;
    private Label settingsBuildsStatus = null!;
    private Label settingsRestoreStatus = null!;
    private Label settingsDirtyStatus = null!;
    private MidsSettingsButton btnCancel = null!;
    private MidsSettingsButton btnOK = null!;
}
