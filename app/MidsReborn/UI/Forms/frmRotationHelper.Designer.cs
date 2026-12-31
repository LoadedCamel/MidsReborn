#nullable enable
using System.ComponentModel;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Forms.Controls;
using Mids_Reborn.UI.Theming;
namespace Mids_Reborn.UI.Forms;

public partial class frmRotationHelper
{
    private IContainer? components;
    private ListBox listBox1, listBox2;
    private ComboBox cbViewProfile;
    private ProgressBarEx progressBarEx1;
    private MidsSettingsButton imageButtonEx1, btnClearPowers, btnClearBoosts, btnCopyRotation,
        btnAddPower, btnAddBoost, btnCalcTimeline, btnClearLastPower, btnColorsRef, btnAddAllBoosts, ibxZoomOut, ibxZoomIn;
    private CheckBox imageButtonEx2, chkCastTimeReal;
    private Label label4, lblBoosts, lblDamage, lblDps;
    private DataGridView lblRotation;
    private ctlCombatTimeline ctlCombatTimeline1;
    private TimelineCursorZoom timelineCursorZoom1;
    private ToolTip toolTip1;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Application.RemoveMessageFilter(this);
            ThemeManager.ThemeChanged -= UpdateColorTheme;
            fTimelineColorRefTable?.Dispose();
            components?.Dispose();
        }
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
        MinimumSize = new Size(960, 700);
        Text = "Rotation Helper (Beta)";
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterParent;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), RowCount = 6, ColumnCount = 1 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        header.Controls.Add(ThemeManager.ToolHeading("Rotation Helper (Beta)", "Theoretical sequence planning, not a combat simulation"));
        imageButtonEx2 = new CheckBox { Text = "Keep on top", AutoSize = true, Anchor = AnchorStyles.Right };
        imageButtonEx2.CheckedChanged += imageButtonEx2_Click;
        header.Controls.Add(imageButtonEx2, 1, 0);
        root.Controls.Add(header, 0, 0);
        var options = new FlowLayoutPanel { Dock = DockStyle.Fill };
        options.Controls.Add(new Label { Text = ThemeManager.ToolBuildContext(), AutoSize = true, Margin = new Padding(3, 9, 15, 3) });
        options.Controls.Add(new Label { Text = "Profile", AutoSize = true, Margin = new Padding(3, 9, 3, 3) });
        cbViewProfile = new MidsDropDownList { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
        cbViewProfile.Items.AddRange(["Damage", "Healing", "Survival", "Debuff"]);
        cbViewProfile.SelectedIndexChanged += cbViewProfile_SelectedIndexChanged;
        options.Controls.Add(cbViewProfile);
        chkCastTimeReal = new CheckBox { Text = "Use server-tick timing", AutoSize = true, Margin = new Padding(15, 7, 3, 3) };
        chkCastTimeReal.CheckedChanged += chkCastTimeReal_CheckedChanged;
        options.Controls.Add(chkCastTimeReal);
        root.Controls.Add(ThemeManager.ToolSection(options), 0, 1);
        var panes = new TableLayoutPanel { Name = "rotationPanes", Dock = DockStyle.Fill, ColumnCount = 3 };
        panes.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var width in new[] { 33f, 34f, 33f }) panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
        listBox1 = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, BorderStyle = BorderStyle.None };
        listBox2 = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, BorderStyle = BorderStyle.None };
        foreach (var list in new[] { listBox1, listBox2 })
        {
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = 28;
            list.DrawItem += DrawPowerRow;
        }
        listBox1.DoubleClick += listBox1_DoubleClick;
        listBox2.DoubleClick += listBox2_DoubleClick;
        listBox2.SelectedIndexChanged += (_, _) => UpdateBoostsText();
        lblRotation = new DataGridView { Name = "rotationSequence", Dock = DockStyle.Fill, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
            BorderStyle = BorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, ColumnHeadersHeight = 30,
            RowTemplate = { Height = 30 }, MultiSelect = false };
        lblRotation.Columns.Add("order", "#");
        lblRotation.Columns.Add("power", "Power");
        lblRotation.Columns.Add("category", "Category");
        lblRotation.Columns.Add("time", "Start (s)");
        lblRotation.Columns[0].FillWeight = 18;
        lblRotation.Columns[1].FillWeight = 100;
        lblRotation.Columns[2].FillWeight = 85;
        lblRotation.Columns[3].FillWeight = 40;
        lblRotation.Columns[3].MinimumWidth = 66;
        lblRotation.Columns[3].Visible = false;
        lblBoosts = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false };
        btnAddPower = new MidsSettingsButton { Text = "Add to rotation", Dock = DockStyle.Fill };
        btnAddPower.Click += btnAddPower_Click;
        btnClearLastPower = new MidsSettingsButton { Text = "Remove last", Dock = DockStyle.Fill };
        btnClearLastPower.Click += btnClearLastPower_Click;
        btnClearPowers = new MidsSettingsButton { Text = "Clear sequence", Dock = DockStyle.Fill };
        btnClearPowers.Click += btnClearPowers_Click;
        btnAddBoost = new MidsSettingsButton { Text = "Add selected", Dock = DockStyle.Fill };
        btnAddBoost.Click += btnAddBoost_Click;
        btnAddAllBoosts = new MidsSettingsButton { Text = "Add all", Dock = DockStyle.Fill };
        btnAddAllBoosts.Click += btnAddAllBoosts_Click;
        btnClearBoosts = new MidsSettingsButton { Text = "Clear boosts", Dock = DockStyle.Fill };
        btnClearBoosts.Click += btnClearBoosts_Click;
        var titles = new[] { "Available powers", "Sequence", "Available boosts" };
        for (var col = 0; col < 3; col++)
        {
            var pane = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(5) };
            pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            if (col == 1) pane.Controls.Add(lblRotation, 0, 0);
            else
            {
                var rows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
                rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
                rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
                columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
                columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
                columns.Controls.Add(new Label { Name = "toolSectionHeading", Text = col == 0 ? "Power" : "Boost", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft });
                columns.Controls.Add(new Label { Name = "toolSectionHeading", Text = "Category", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 1, 0);
                rows.Controls.Add(columns, 0, 0);
                rows.Controls.Add(col == 0 ? listBox1 : listBox2, 0, 1);
                pane.Controls.Add(rows, 0, 0);
            }
            var buttons = col == 0 ? new[] { btnAddPower } : col == 1 ? new[] { btnClearLastPower, btnClearPowers } : new[] { btnAddBoost, btnAddAllBoosts, btnClearBoosts };
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = buttons.Length, Margin = Padding.Empty, RowCount = 1 };
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (var i = 0; i < buttons.Length; i++) { actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / buttons.Length)); buttons[i].Margin = new Padding(2); actions.Controls.Add(buttons[i], i, 0); }
            pane.Controls.Add(actions, 0, 1);
            if (col == 2) pane.Controls.Add(lblBoosts, 0, 2);
            panes.Controls.Add(ThemeManager.ToolSection(pane, titles[col]), col, 0);
        }
        root.Controls.Add(panes, 0, 2);
        var timeline = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        timeline.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        timeline.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        timeline.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var timelineHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4 };
        timelineHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        timelineHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var w in new[] { 110, 140, 180 }) timelineHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, w));
        timelineHeader.Controls.Add(new Label { Text = "Timeline", Font = new Font(Font, FontStyle.Bold), AutoSize = true, Anchor = AnchorStyles.Left });
        label4 = new Label { Text = "Calculating…", AutoSize = true, Anchor = AnchorStyles.Left };
        timelineHeader.Controls.Add(label4, 1, 0);
        progressBarEx1 = new ProgressBarEx { Dock = DockStyle.Fill };
        timelineHeader.Controls.Add(progressBarEx1, 2, 0);
        btnCalcTimeline = new MidsSettingsButton { Text = "Calculate timeline", Dock = DockStyle.Fill };
        btnCalcTimeline.Click += btnCalcTimeline_Click;
        timelineHeader.Controls.Add(btnCalcTimeline, 3, 0);
        timeline.Controls.Add(timelineHeader, 0, 0);
        ctlCombatTimeline1 = new ctlCombatTimeline { Dock = DockStyle.Fill, UseArcanaTime = true, ShowSequenceStrip = true };
        var timelineMenu = new ContextMenuStrip(components);
        var effectLanes = new ToolStripMenuItem("Show effect detail lanes") { CheckOnClick = true };
        effectLanes.CheckedChanged += (_, _) =>
        {
            ctlCombatTimeline1.ShowSequenceStrip = !effectLanes.Checked;
            ctlCombatTimeline1.SetView(null);
            timelineCursorZoom1.SetData(ctlCombatTimeline1.Timeline.Select(item => item.Time).ToList(), new Mids_Reborn.Core.Utils.Interval(ctlCombatTimeline1.DisplayDuration));
            ctlCombatTimeline1.Invalidate();
        };
        timelineMenu.Items.Add(effectLanes);
        ctlCombatTimeline1.ContextMenuStrip = timelineMenu;
        ctlCombatTimeline1.CalcEnhancedProgress += ctlCombatTimeline1_CalcEnhancedProgress;
        ctlCombatTimeline1.SetZoom += ctlCombatTimeline1_SetZoom;
        timeline.Controls.Add(ctlCombatTimeline1, 0, 1);
        timelineCursorZoom1 = new TimelineCursorZoom { Dock = DockStyle.Fill, UseToolStyle = true, AccessibleName = "Timeline zoom range" };
        timelineCursorZoom1.ViewIntervalChanged += timelineCursorZoom1_ViewIntervalChanged;
        timelineCursorZoom1.HoveredPosChanged += timelineCursorZoom1_HoveredPosChanged;
        root.Controls.Add(ThemeManager.ToolSection(timeline), 0, 3);
        var results = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6 };
        results.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        results.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        foreach (var w in new[] { 42, 150, 42, 130 }) results.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, w));
        lblDamage = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        lblDps = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        ibxZoomOut = new MidsSettingsButton { Text = "−", AccessibleName = "Zoom out", Dock = DockStyle.Fill };
        ibxZoomOut.Click += ibxZoomOut_Click;
        ibxZoomIn = new MidsSettingsButton { Text = "+", AccessibleName = "Zoom in", Dock = DockStyle.Fill };
        ibxZoomIn.Click += ibxZoomIn_Click;
        btnColorsRef = new MidsSettingsButton { Text = "Color legend", Dock = DockStyle.Fill };
        btnColorsRef.Click += btnColorsRef_Click;
        foreach (var control in new Control[] { lblDamage, lblDps, ibxZoomOut, timelineCursorZoom1, ibxZoomIn, btnColorsRef }) results.Controls.Add(control);
        root.Controls.Add(results, 0, 4);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        footer.Controls.Add(new Label { Text = "Build changes retain valid entries; recalculate to refresh results.", AutoSize = true, Anchor = AnchorStyles.Left });
        btnCopyRotation = new MidsSettingsButton { Text = "Copy rotation", Dock = DockStyle.Fill };
        btnCopyRotation.Click += btnCopyRotation_Click;
        footer.Controls.Add(btnCopyRotation, 1, 0);
        imageButtonEx1 = new MidsSettingsButton { Text = "Close", Name = "closeTool", Dock = DockStyle.Fill };
        imageButtonEx1.Click += imageButtonEx1_Click;
        footer.Controls.Add(imageButtonEx1, 2, 0);
        root.Controls.Add(ThemeManager.ToolFooter(footer), 0, 5);
        toolTip1 = new ToolTip(components);
        Controls.Add(root);
        Load += frmRotationHelper_Load;
        Move += frmRotationHelper_Move;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        ResumeLayout(true);
    }
}
