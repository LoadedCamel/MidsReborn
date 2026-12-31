#nullable enable
using System.ComponentModel;
using Mids_Reborn.Core;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

public partial class frmStats
{
    private IContainer? components;
    private CheckBox chkOnTop;
    private MidsSettingsButton btnClose;
    private Label graphContext;
    private Label graphMetric;

    protected override void Dispose(bool disposing)
    {
        if (disposing) { ThemeManager.ThemeChanged -= UpdateColorTheme; components?.Dispose(); }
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
        MinimumSize = new Size(800, 540);
        Text = "Power Graphs";
        KeyPreview = true;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), RowCount = 4, ColumnCount = 1 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var h in new[] { 64, 36 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        header.Controls.Add(ThemeManager.ToolHeading("Power Graphs", "Compare the current build's powers"));
        chkOnTop = new CheckBox { Text = "Keep on top", AutoSize = true, Anchor = AnchorStyles.Right };
        header.Controls.Add(chkOnTop, 1, 0);
        root.Controls.Add(header, 0, 0);
        graphContext = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        root.Controls.Add(ThemeManager.ToolSection(graphContext), 0, 1);
        var chart = new TableLayoutPanel { Name = "powerGraphCard", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        chart.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        chart.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        chart.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        chart.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        var filters = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1 };
        for (var i = 0; i < 3; i++) { filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3)); }
        filters.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        cbSet = new MidsDropDownList { Name = "cbSet", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        cbValues = new MidsDropDownList { Name = "cbValues", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        cbStyle = new MidsDropDownList { Name = "cbStyle", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        var boxes = new[] { cbSet, cbValues, cbStyle };
        var captions = new[] { "Scope", "Metric", "Display" };
        for (var i = 0; i < 3; i++)
        {
            filters.Controls.Add(new Label { Text = captions[i] + ":", AutoSize = true, Anchor = AnchorStyles.Left }, i * 2, 0);
            boxes[i].Anchor = AnchorStyles.Left | AnchorStyles.Right;
            filters.Controls.Add(boxes[i], i * 2 + 1, 0);
        }
        cbSet.SelectedIndexChanged += cbSet_SelectedIndexChanged;
        cbValues.SelectedIndexChanged += cbValues_SelectedIndexChanged;
        cbStyle.SelectedIndexChanged += cbStyle_SelectedIndexChanged;
        chart.Controls.Add(filters, 0, 0);
        graphMetric = new Label { Name = "graphMetric", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 12, FontStyle.Bold) };
        chart.Controls.Add(graphMetric, 0, 1);
        var graphViewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        Graph = new CtlMultiGraph { Name = "Graph", Dock = DockStyle.Top, Height = 440, Border = false, TextWidth = 280, ItemFontSizeOverride = 12, DrawRuler = true, ShowScale = true, ScaleIndex = 7, Style = Enums.GraphStyle.Twin };
        graphViewport.Controls.Add(Graph);
        graphViewport.SizeChanged += (_, _) => Graph.Height = Math.Max(graphViewport.ClientSize.Height, Graph.ContentHeight);
        chart.Controls.Add(graphViewport, 0, 2);
        var scale = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 2 };
        scale.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        scale.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        foreach (var w in new[] { 22, 105, 52 }) scale.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, w));
        scale.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scale.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        lblKeyColor1 = new Label { Dock = DockStyle.Fill, Margin = new Padding(3, 12, 3, 10) };
        lblKey1 = new Label { Text = "Base", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        lblKeyColor2 = new Label { Dock = DockStyle.Fill, Margin = new Padding(3, 3, 3, 5) };
        lblKey2 = new Label { Text = "Enhanced", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        tbScaleX = new MidsTrackBar { Dock = DockStyle.Fill, Minimum = 0, Maximum = Graph.ScaleCount - 1, ShowValue = false, RoundedStyle = true };
        tbScaleX.ValueChanged += tbScaleX_Scroll;
        lblScale = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
        scale.Controls.Add(lblKeyColor1, 0, 0); scale.Controls.Add(lblKey1, 1, 0);
        scale.Controls.Add(lblKeyColor2, 0, 1); scale.Controls.Add(lblKey2, 1, 1);
        scale.Controls.Add(new Label { Text = "Scale:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 2, 0);
        scale.Controls.Add(tbScaleX, 3, 0); scale.Controls.Add(lblScale, 4, 0);
        var scaleHint = new Label { Text = "Drag to change the displayed graph scale.", Dock = DockStyle.Fill, Font = new Font(Font, FontStyle.Italic) };
        scale.Controls.Add(scaleHint, 2, 1); scale.SetColumnSpan(scaleHint, 3);
        chart.Controls.Add(ThemeManager.ToolSection(scale), 0, 3);
        root.Controls.Add(ThemeManager.ToolSection(chart), 0, 2);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        footer.Controls.Add(new Label { Text = "Damage is per target. Overlay compares values; it does not add them.", AutoSize = true, Anchor = AnchorStyles.Left });
        btnClose = new MidsSettingsButton { Text = "Close", Name = "closeTool", Dock = DockStyle.Fill };
        footer.Controls.Add(btnClose, 1, 0);
        root.Controls.Add(ThemeManager.ToolFooter(footer), 0, 3);
        tTip = new ToolTip(components);
        Controls.Add(root);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        ResumeLayout(true);
    }
}
