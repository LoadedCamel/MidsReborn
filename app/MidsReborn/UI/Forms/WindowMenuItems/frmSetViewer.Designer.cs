#nullable enable
using System.ComponentModel;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

public partial class frmSetViewer
{
    private IContainer? components;
    private MidsSegmentedToggle bonusViews;
    private MidsVScrollPanel panelBars;
    private TableLayoutPanel bonusTextLayout;
    private DataGridView appliedSources;
    private Label buildContext;
    private FlowLayoutPanel selectedEnhancements;
    private PictureBox selectedSetIcon;
    private Label selectedSetTitle;
    private TableLayoutPanel bonusRightLayout;
    private DataGridView selectedSetBonuses;

    protected override void Dispose(bool disposing)
    {
        if (disposing) { ThemeManager.ThemeChanged -= ApplyTheme; selectedSetIcon?.Image?.Dispose(); rtxtInfo?.Dispose(); components?.Dispose(); }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new Container();
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(1100, 740);
        MinimumSize = new Size(820, 530);
        Text = "Sets & Bonuses";
        KeyPreview = true;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 4 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        header.Controls.Add(ThemeManager.ToolHeading("Sets & Bonuses", "Bonuses from the current build"));
        chkOnTop = new CheckBox { Text = "Keep on top", AutoSize = true, Anchor = AnchorStyles.Right };
        chkOnTop.CheckedChanged += (_, _) => chkOnTop_CheckedChanged();
        header.Controls.Add(chkOnTop, 1, 0);
        root.Controls.Add(header, 0, 0);
        buildContext = new Label { Text = ThemeManager.ToolBuildContext(), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        root.Controls.Add(ThemeManager.ToolSection(buildContext), 0, 1);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2 };
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 57));
        ilSet = new ImageList(components) { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(24, 24) };
        ColumnHeader1 = new ColumnHeader { Text = "Set", Width = 200 };
        ColumnHeader2 = new ColumnHeader { Text = "Power", Width = 170 };
        ColumnHeader3 = new ColumnHeader { Text = "Pieces", Width = 58 };
        lstSets = new Mids_Reborn.UI.Forms.Controls.AdvListView { Name = "lstSets", UseAppTheme = true, Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, SmallImageList = ilSet, BorderStyle = BorderStyle.None };
        lstSets.Columns.AddRange([ColumnHeader1, ColumnHeader2, ColumnHeader3]);
        lstSets.SelectedIndexChanged += lstSets_SelectedIndexChanged;
        lstSets.SizeChanged += (_, _) =>
        {
            if (Disposing || IsDisposed || lstSets.Columns.Count < 3) return;
            var width = Math.Max(180, lstSets.ClientSize.Width - 78);
            ColumnHeader1.Width = width * 55 / 100;
            ColumnHeader2.Width = width * 45 / 100;
        };
        left.Controls.Add(ThemeManager.ToolSection(lstSets, "Sets in this build"), 0, 0);
        rtxtInfo = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false, Visible = false };
        var selected = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        selected.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        selected.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        selected.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var setIdentity = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        setIdentity.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
        setIdentity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        selectedSetIcon = new PictureBox { Name = "selectedSetIcon", Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(7) };
        selectedSetTitle = new Label { Name = "selectedSetTitle", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 12, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        setIdentity.Controls.Add(selectedSetIcon, 0, 0);
        setIdentity.Controls.Add(selectedSetTitle, 1, 0);
        selected.Controls.Add(setIdentity, 0, 0);
        selectedEnhancements = new FlowLayoutPanel { Name = "selectedEnhancements", Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(8, 0, 0, 0) };
        selected.Controls.Add(selectedEnhancements, 0, 1);
        selected.Controls.Add(rtxtInfo, 0, 2);
        selectedSetBonuses = new DataGridView { Name = "selectedSetBonuses", Dock = DockStyle.Fill, ReadOnly = true,
            RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, BorderStyle = BorderStyle.None,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, ColumnHeadersVisible = false };
        selectedSetBonuses.Columns.Add("pieces", "Pieces");
        selectedSetBonuses.Columns.Add("bonus", "Bonus");
        selectedSetBonuses.Columns[0].FillWeight = 15;
        selectedSetBonuses.Columns[1].FillWeight = 85;
        selectedSetBonuses.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        selected.Controls.Add(selectedSetBonuses, 0, 2);
        left.Controls.Add(ThemeManager.ToolSection(selected, "Selected set"), 0, 1);
        body.Controls.Add(left, 0, 0);
        var right = bonusRightLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4 };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        bonusViews = new MidsSegmentedToggle { Name = "bonusViews", Width = 350, Height = 34, UseSettingsPalette = true };
        bonusViews.SetItems("Summary", "By Source", "Graphs");
        bonusViews.SelectedIndexChanged += (_, _) => ShowBonusView();
        right.Controls.Add(bonusViews, 0, 0);
        Label1 = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        right.Controls.Add(Label1, 0, 1);
        var viewport = new Panel { Dock = DockStyle.Fill };
        bonusTextLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2 };
        bonusTextLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        bonusTextLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        rtApplied = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false };
        rtxtFX = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false };
        appliedSources = new DataGridView { Name = "appliedSources", Dock = DockStyle.Fill, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
            BorderStyle = BorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, ColumnHeadersHeight = 32,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, Visible = false };
        appliedSources.Columns.Add("effect", "Applied bonus / Source");
        appliedSources.Columns.Add("source", "Value");
        appliedSources.Columns.Add("recipient", "Recipient");
        appliedSources.Columns[0].FillWeight = 67;
        appliedSources.Columns[1].FillWeight = 18;
        appliedSources.Columns[2].FillWeight = 15;
        appliedSources.CellClick += (_, e) => ToggleSourceGroup(e.RowIndex);
        appliedSources.KeyDown += (_, e) => { if (e.KeyCode is Keys.Enter or Keys.Space) { ToggleSourceGroup(appliedSources.CurrentCell?.RowIndex ?? -1); e.Handled = true; } };
        var appliedHost = new Panel { Dock = DockStyle.Fill };
        appliedHost.Controls.Add(rtApplied);
        appliedHost.Controls.Add(appliedSources);
        bonusTextLayout.Controls.Add(appliedHost, 0, 0);
        bonusTextLayout.Controls.Add(rtxtFX, 0, 1);
        panelBars = new MidsVScrollPanel { Name = "panelBars", Dock = DockStyle.Fill, Visible = false };
        panelBars.SizeChanged += (_, _) => { if (EffectListOrder != null && panelBars.Visible && !Disposing) DrawBars(); };
        viewport.Controls.Add(bonusTextLayout);
        right.Controls.Add(viewport, 0, 2);
        right.Controls.Add(ThemeManager.ToolSection(panelBars, "Set bonus contribution / Build total"), 0, 3);
        body.Controls.Add(ThemeManager.ToolSection(right), 1, 0);
        root.Controls.Add(body, 0, 2);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        btnClose = new MidsSettingsButton { Name = "closeTool", Text = "Close", Width = 110 };
        btnClose.Click += (_, _) => btnClose_Click();
        footer.Controls.Add(btnClose);
        root.Controls.Add(ThemeManager.ToolFooter(footer), 0, 3);
        Controls.Add(root);
        ResumeLayout(true);
    }
}
