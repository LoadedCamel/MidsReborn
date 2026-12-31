#nullable enable
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

public partial class frmData
{
    private Label selectionHeading;
    private Label selectionContext;
    private MidsSegmentedToggle referenceViews;
    private DataGridView referenceOverview;
    private DataGridView referenceEffects;
    private DataGridView referenceTechnical;
    private RichTextBox effectDetails;
    private DataGridView effectProperties;
    private Label referenceBuildContext;
    private RichTextBox powerDescription;
    private Control[] referencePages;

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= ApplyTheme;
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(1100, 740);
        MinimumSize = new Size(820, 600);
        Text = "Power Data";
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterParent;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 8 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new[] { 64, 34, 82, 36 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        header.Controls.Add(ThemeManager.ToolHeading("Power Data", "Base power reference — not enhanced build totals"));
        var onTop = new CheckBox { Text = "Keep on top", AutoSize = true, Anchor = AnchorStyles.Right };
        onTop.CheckedChanged += (_, _) => TopMost = onTop.Checked;
        header.Controls.Add(onTop, 1, 0);
        root.Controls.Add(header, 0, 0);
        referenceBuildContext = new Label { Name = "referenceBuildContext", Dock = DockStyle.Fill, Text = ThemeManager.ToolBuildContext(), TextAlign = ContentAlignment.MiddleLeft };
        root.Controls.Add(ThemeManager.ToolSection(referenceBuildContext), 0, 1);
        var identity = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(10, 4, 0, 0) };
        identity.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        identity.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        identity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        identity.Controls.Add(new Label { Text = "Current Data View selection:", AutoSize = true }, 0, 0);
        selectionHeading = new Label { Name = "selectionHeading", AutoSize = true, Text = "No power selected", Font = new Font("Segoe UI", 18, FontStyle.Bold) };
        selectionContext = new Label { AutoSize = true, Text = "Follows the current Data View selection." };
        identity.Controls.Add(selectionHeading, 0, 1);
        identity.Controls.Add(selectionContext, 0, 2);
        root.Controls.Add(identity, 0, 2);
        referenceViews = new MidsSegmentedToggle { Name = "referenceViews", Size = new Size(390, 34), UseSettingsPalette = true };
        referenceViews.SetItems("Overview", "Effects", "Technical");
        root.Controls.Add(referenceViews, 0, 3);
        var viewport = new Panel { Dock = DockStyle.Fill };
        referenceOverview = ReferenceGrid("referenceOverview", "Attribute", "Imported base value");
        referenceTechnical = ReferenceGrid("referenceTechnical", "Metadata", "Source value");
        referenceEffects = ReferenceGrid("referenceEffects", "Recipient", "Effect", "Base magnitude", "Duration");
        effectDetails = new RichTextBox { Name = "effectDetails", Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false };
        var effectsPage = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        effectsPage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        effectsPage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        effectsPage.Controls.Add(ThemeManager.ToolSection(referenceEffects, "Imported base effects"), 0, 0);
        var details = new TableLayoutPanel { Name = "effectDetailCards", Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        effectProperties = ReferenceGrid("effectProperties", "Property", "Value");
        effectProperties.ColumnHeadersVisible = false;
        details.Controls.Add(ThemeManager.ToolSection(effectProperties, "Selected effect"), 0, 0);
        details.Controls.Add(ThemeManager.ToolSection(effectDetails, "Conditions and applicability"), 0, 1);
        effectsPage.Controls.Add(details, 1, 0);
        var overviewPage = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        overviewPage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        overviewPage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        powerDescription = new RichTextBox { Name = "powerDescription", Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None };
        overviewPage.Controls.Add(ThemeManager.ToolSection(referenceOverview, "Base attributes"), 0, 0);
        overviewPage.Controls.Add(ThemeManager.ToolSection(powerDescription, "Power description"), 1, 0);
        referencePages = [overviewPage, effectsPage, ThemeManager.ToolSection(referenceTechnical, "Imported metadata")];
        foreach (var page in referencePages) viewport.Controls.Add(page);
        referenceViews.SelectedIndexChanged += (_, _) => ShowReferencePage();
        referenceEffects.SelectionChanged += (_, _) => ShowEffectDetails();
        referenceViews.SelectedIndex = 0;
        ShowReferencePage();
        root.Controls.Add(viewport, 0, 4);
        var technicalLink = new Label { Name = "technicalLink", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Text = "›  Technical metadata     Source keys, modes, requirements and variable bounds", Cursor = Cursors.Hand, TabStop = true };
        technicalLink.Click += (_, _) => referenceViews.SelectedIndex = 2;
        technicalLink.KeyDown += (_, e) => { if (e.KeyCode is Keys.Enter or Keys.Space) referenceViews.SelectedIndex = 2; };
        root.Controls.Add(ThemeManager.ToolSection(technicalLink), 0, 5);
        root.Controls.Add(ThemeManager.ToolSection(new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Text = "ⓘ  No combat event is simulated when this window is opened." }), 0, 6);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var close = new MidsSettingsButton { Name = "closeTool", Text = "Close", Width = 110 };
        close.Click += (_, _) => Close();
        footer.Controls.Add(close);
        root.Controls.Add(ThemeManager.ToolFooter(footer), 0, 7);
        Controls.Add(root);
        ResumeLayout(true);
    }

    private static DataGridView ReferenceGrid(string name, params string[] columns)
    {
        var grid = new DataGridView
        {
            Name = name, Dock = DockStyle.Fill, ReadOnly = true, RowHeadersVisible = false,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, BorderStyle = BorderStyle.None,
            ColumnHeadersHeight = 32, RowTemplate = { Height = 30 }
        };
        foreach (var caption in columns) grid.Columns.Add(caption, caption);
        return grid;
    }
}
