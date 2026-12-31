#nullable enable
using FontAwesome.Sharp;
using Mids_Reborn.Core;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

partial class frmAbout
{
    private System.ComponentModel.IContainer? components;
    private PictureBox aboutLogo = null!;
    private Label logoFallback = null!, descriptionLabel = null!, versionLabel = null!;
    private Label databaseName = null!, databaseIssue = null!, databaseDate = null!, identityNote = null!;
    private LinkLabel identityLink = null!;
    private Panel databaseDivider = null!;
    private MidsCardPanel databaseCard = null!;
    private TableLayoutPanel projectLinks = null!;
    private ContextMenuStrip supportMenu = null!;
    private MidsSettingsButton btnCopy = null!, btnClose = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ThemeManager.ThemeChanged -= ApplyTheme;
            aboutLogo.Image?.Dispose();
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 11);
        ClientSize = new Size(780, 490);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterParent;
        Name = nameof(frmAbout);
        Text = "About Mids Reborn";
        Icon = MRBResourceLib.Resources.MRB_Icon_Concept;
        DoubleBuffered = true;

        var layout = new TableLayoutPanel { Name = "aboutLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 172));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 146));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        Controls.Add(layout);

        var brand = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, Padding = new Padding(24, 18, 24, 8) };
        brand.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        brand.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        brand.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        brand.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        var logoHost = new Panel { Dock = DockStyle.Fill, Margin = new Padding(38, 0, 38, 5) };
        aboutLogo = new PictureBox { Name = "aboutLogo", Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, TabStop = false };
        logoFallback = new Label { Text = "Mids Reborn / Resurgence", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 24, FontStyle.Bold), Visible = false };
        logoHost.Controls.Add(aboutLogo);
        logoHost.Controls.Add(logoFallback);
        descriptionLabel = new Label { Text = "Static character build planner for City of Heroes", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 12.5f), Margin = Padding.Empty };
        versionLabel = new Label { Name = "aboutVersion", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 14, FontStyle.Bold), Margin = Padding.Empty };
        brand.Controls.Add(logoHost, 0, 0);
        brand.Controls.Add(descriptionLabel, 0, 1);
        brand.Controls.Add(versionLabel, 0, 2);
        layout.Controls.Add(brand, 0, 0);

        var database = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(14, 4, 14, 3) };
        database.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        database.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        foreach (var height in new[] { 32, 25, 1 }) database.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        database.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        databaseName = new Label { Name = "aboutDatabaseName", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 16, FontStyle.Bold), AutoEllipsis = true, UseMnemonic = false, Margin = Padding.Empty };
        databaseIssue = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 12), AutoEllipsis = true, Margin = Padding.Empty };
        databaseDate = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft, Font = new Font("Segoe UI", 11.5f), Margin = Padding.Empty };
        databaseDivider = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        identityNote = new Label { Text = "Package identity is available in Settings.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 10.5f), Margin = Padding.Empty };
        identityLink = new LinkLabel { Name = "aboutIdentityLink", Text = "View identity…", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Margin = Padding.Empty, LinkBehavior = LinkBehavior.AlwaysUnderline };
        identityLink.LinkClicked += ViewIdentity;
        database.Controls.Add(databaseName, 0, 0);
        database.Controls.Add(databaseIssue, 1, 0);
        database.Controls.Add(databaseDate, 0, 1); database.SetColumnSpan(databaseDate, 2);
        database.Controls.Add(databaseDivider, 0, 2); database.SetColumnSpan(databaseDivider, 2);
        database.Controls.Add(identityNote, 0, 3); database.Controls.Add(identityLink, 1, 3);
        databaseCard = ThemeManager.ToolSection(database, "Active database");
        databaseCard.Name = "aboutDatabaseCard";
        databaseCard.Margin = new Padding(12, 0, 12, 0);
        layout.Controls.Add(databaseCard, 0, 1);

        supportMenu = new ContextMenuStrip(components);
        supportMenu.Items.Add("Ko-fi", null, (_, _) => SupportSites.KoFi());
        supportMenu.Items.Add("Patreon", null, (_, _) => SupportSites.Patreon());
        projectLinks = new TableLayoutPanel { Name = "aboutProjectLinks", Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 7, Margin = new Padding(28, 15, 28, 15) };
        projectLinks.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (var i = 0; i < 7; i++) projectLinks.ColumnStyles.Add(new ColumnStyle(i % 2 == 0 ? SizeType.Percent : SizeType.Absolute, i % 2 == 0 ? 25 : 1));
        var labels = new[] { "Website", "Discord", "GitHub", "Support Mids" };
        var icons = new[] { IconChar.Globe, IconChar.Discord, IconChar.Github, IconChar.Heart };
        for (var i = 0; i < labels.Length; i++)
        {
            var action = i;
            var item = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(14, 0, 8, 0) };
            item.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 31));
            item.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            item.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var icon = new IconPictureBox { IconChar = icons[i], IconFont = IconFont.Auto, IconSize = 27, Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.CenterImage, Margin = new Padding(0, 4, 3, 4), TabStop = false };
            var link = new LinkLabel { Text = labels[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 11.5f), Margin = Padding.Empty, LinkBehavior = LinkBehavior.AlwaysUnderline };
            link.LinkClicked += (_, _) =>
            {
                switch (action)
                {
                    case 0: SupportSites.Website(); break;
                    case 1: SupportSites.DiscordServer(); break;
                    case 2: SupportSites.GoToGitHub(); break;
                    default: supportMenu.Show(link, new Point(0, link.Height)); break;
                }
            };
            item.Controls.Add(icon, 0, 0); item.Controls.Add(link, 1, 0);
            projectLinks.Controls.Add(item, i * 2, 0);
            if (i < 3) projectLinks.Controls.Add(new Panel { Name = "projectLinkDivider", Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 6) }, i * 2 + 1, 0);
        }
        layout.Controls.Add(projectLinks, 0, 2);

        var commands = new TableLayoutPanel { ColumnCount = 3, RowCount = 1 };
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 122));
        commands.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        btnCopy = new MidsSettingsButton { Name = "btnCopy", Text = "Copy details", Dock = DockStyle.Fill, Margin = new Padding(0, 7, 0, 7) };
        btnClose = new MidsSettingsButton { Name = "btnClose", Text = "Close", Dock = DockStyle.Fill, Margin = new Padding(0, 7, 0, 7), DialogResult = DialogResult.Cancel };
        btnCopy.Click += btnCopy_Click;
        btnClose.Click += (_, _) => Close();
        commands.Controls.Add(btnCopy, 0, 0); commands.Controls.Add(btnClose, 2, 0);
        CancelButton = btnClose;
        layout.Controls.Add(ThemeManager.ToolFooter(commands), 0, 3);
        ResumeLayout(true);
    }
}
