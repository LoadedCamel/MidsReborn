#nullable enable
using System.ComponentModel;
using Mids_Reborn.Core;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;
namespace Mids_Reborn.UI.Forms.WindowMenuItems;

public partial class frmCompare
{
    private IContainer? components;
    private CheckBox ibExKeepOnTop;
    private MidsSettingsButton ibExClose;
    private Label comparisonStatus;

    protected override void Dispose(bool disposing)
    {
        if (disposing) { ThemeManager.ThemeChanged -= ApplyToolTheme; components?.Dispose(); }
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
        MinimumSize = new Size(820, 610);
        Text = "Powerset Comparison";
        KeyPreview = true;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), RowCount = 8, ColumnCount = 1 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var h in new[] { 64, 34, 138, 46 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        header.Controls.Add(ThemeManager.ToolHeading("Powerset Comparison", "Compare two powersets using the selected metric"));
        ibExKeepOnTop = new CheckBox { Text = "Keep on top", AutoSize = true, Anchor = AnchorStyles.Right };
        ibExKeepOnTop.CheckedChanged += ibExKeepOnTop_Click;
        header.Controls.Add(ibExKeepOnTop, 1, 0);
        root.Controls.Add(header, 0, 0);
        root.Controls.Add(ThemeManager.ToolSection(new Label { Name = "comparisonBuildContext", Text = ThemeManager.ToolBuildContext(), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }), 0, 1);
        var sides = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        sides.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        sides.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        cbAT1 = new MidsDropDownList(); cbAT2 = new MidsDropDownList();
        cbType1 = new MidsDropDownList(); cbType2 = new MidsDropDownList();
        cbSet1 = new MidsDropDownList(); cbSet2 = new MidsDropDownList();
        lblKeyColor1 = new Label(); lblKeyColor2 = new Label();
        for (var side = 0; side < 2; side++)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 2, RowCount = 4 };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (var r = 0; r < 4; r++) panel.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
            var legend = side == 0 ? lblKeyColor1 : lblKeyColor2;
            legend.Text = side == 0 ? "Powerset A" : "Powerset B";
            legend.Font = new Font(Font, FontStyle.Bold);
            legend.Dock = DockStyle.Fill;
            legend.Padding = new Padding(26, 0, 0, 0);
            var sideIndex = side;
            legend.Paint += (_, e) => { using var brush = new SolidBrush(sideIndex == 0 ? Color.DodgerBlue : Color.Gold); e.Graphics.FillRectangle(brush, 0, 4, 18, 16); };
            legend.TextAlign = ContentAlignment.MiddleLeft;
            panel.Controls.Add(legend, 0, 0);
            panel.SetColumnSpan(legend, 2);
            var boxes = side == 0 ? new[] { cbAT1, cbType1, cbSet1 } : new[] { cbAT2, cbType2, cbSet2 };
            var labels = new[] { "Archetype", "Category", "Powerset" };
            for (var r = 0; r < 3; r++)
            {
                panel.Controls.Add(new Label { Text = labels[r], AutoSize = true, Anchor = AnchorStyles.Left }, 0, r + 1);
                boxes[r].Dock = DockStyle.Fill;
                boxes[r].DropDownStyle = ComboBoxStyle.DropDownList;
                panel.Controls.Add(boxes[r], 1, r + 1);
            }
            sides.Controls.Add(ThemeManager.ToolSection(panel), side, 0);
        }
        cbAT1.SelectedIndexChanged += cbAT1_SelectedIndexChanged;
        cbAT2.SelectedIndexChanged += cbAT2_SelectedIndexChanged;
        cbType1.SelectedIndexChanged += cbType1_SelectedIndexChanged;
        cbType2.SelectedIndexChanged += cbType2_SelectedIndexChanged;
        cbSet1.SelectedIndexChanged += cbSet1_SelectedIndexChanged;
        cbSet2.SelectedIndexChanged += cbSet2_SelectedIndexChanged;
        root.Controls.Add(sides, 0, 2);
        var options = new FlowLayoutPanel { Dock = DockStyle.Fill };
        options.Controls.Add(new Label { Text = "Metric", AutoSize = true, Margin = new Padding(3, 9, 3, 3) });
        lstDisplay = new MidsDropDownList { Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
        lstDisplay.SelectedIndexChanged += lstDisplay_SelectedIndexChanged;
        options.Controls.Add(lstDisplay);
        chkMatching = new CheckBox { Text = "Attempt matching", AutoSize = true, Margin = new Padding(14, 7, 10, 3) };
        chkMatching.CheckedChanged += chkMatching_CheckedChanged;
        options.Controls.Add(chkMatching);
        btnTweakMatch = new MidsSettingsButton { Text = "Adjust matches…", Width = 150 };
        btnTweakMatch.Click += btnTweakMatch_Click;
        options.Controls.Add(btnTweakMatch);
        root.Controls.Add(ThemeManager.ToolSection(options), 0, 3);
        Graph = new CtlMultiGraph { Name = "Graph", Dock = DockStyle.Fill, Border = false, TextWidth = 230, ItemHeight = 34, ItemFontSizeOverride = 12, SingleLineLabels = false, SecondaryLabelPosition = CtlMultiGraph.Alignment.Left, DrawRuler = true, ShowScale = true, ScaleIndex = 8, Style = Enums.GraphStyle.Twin };
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        Graph.Dock = DockStyle.Top;
        viewport.Controls.Add(Graph);
        viewport.SizeChanged += (_, _) => Graph.Height = Math.Max(viewport.ClientSize.Height, Graph.ContentHeight);
        root.Controls.Add(ThemeManager.ToolSection(viewport, "Powerset comparison"), 0, 4);
        var scale = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        scale.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scale.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        tbScaleX = new MidsTrackBar { Dock = DockStyle.Fill, Minimum = 0, Maximum = Graph.ScaleCount - 1, ShowValue = false, RoundedStyle = true };
        tbScaleX.ValueChanged += tbScaleX_Scroll;
        lblScale = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
        scale.Controls.Add(tbScaleX); scale.Controls.Add(lblScale, 1, 0);
        root.Controls.Add(scale, 0, 5);
        var matchingDetails = new Label { Text = "›  Matching details — review automatically and manually matched powers", Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand, TabStop = true };
        matchingDetails.Click += btnTweakMatch_Click;
        root.Controls.Add(ThemeManager.ToolSection(matchingDetails), 0, 6);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        comparisonStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        footer.Controls.Add(comparisonStatus);
        ibExClose = new MidsSettingsButton { Text = "Close", Name = "closeTool", Dock = DockStyle.Fill };
        ibExClose.Click += ibExClose_Click;
        footer.Controls.Add(ibExClose, 1, 0);
        root.Controls.Add(ThemeManager.ToolFooter(footer), 0, 7);
        tTip = new ToolTip(components);
        Controls.Add(root);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        ResumeLayout(true);
    }
}
