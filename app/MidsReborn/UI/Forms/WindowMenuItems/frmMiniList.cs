using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Theming;
using Mids_Reborn.UI.Controls;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

public partial class frmMiniList : Form
{
    protected override void WndProc(ref Message message)
    {
        if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
    }

    private readonly MainWindow2 MyParent;
    private PopUp.PopupData PData = new();
    private bool respecMode;
    private bool synchronizing;
    private bool layingOutGuide;

    public frmMiniList(MainWindow2 parent)
    {
        MyParent = parent;
        InitializeComponent();
        Name = nameof(frmMiniList);
        Icon = Resources.MRB_Icon_Concept;
        ThemeManager.ThemeChanged += ApplyTheme;
        HandleCreated += (_, _) => WinApi.SetDarkMode(Handle, true);
        Load += (_, _) =>
        {
            var area = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            DisplayData();
        };
        FormClosed += (_, _) => MyParent.UnSetMiniList();
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        ThemeManager.ApplyToolColors(this);
        DisplayData();
    }

    public void SetData(PopUp.PopupData data, bool instantDisplay = true)
    {
        respecMode = false;
        respecOptions.Visible = false;
        PData = data;
        guideHeading.Text = Text;
        guideContext.Text = "Reference only — no changes are made in game";
        if (instantDisplay) DisplayData();
    }

    internal void SetRespec(bool detailed, int level)
    {
        synchronizing = true;
        respecMode = true;
        Text = guideHeading.Text = "In-Game Respec Helper";
        respecOptions.Visible = true;
        respecLevel.Maximum = Math.Max(1, DatabaseAPI.Database.Levels.Length);
        respecLevel.Value = Math.Clamp(level + 1, 1, (int)respecLevel.Maximum);
        respecDensity.SelectedIndex = detailed ? 1 : 0;
        synchronizing = false;
        RefreshRespec();
    }

    private void RefreshRespec()
    {
        if (synchronizing || !respecMode) return;
        var toon = MidsContext.Character;
        guideContext.Text = ThemeManager.ToolBuildContext();
        PData = toon?.CurrentBuild?.GetRespecHelper2(respecDensity.SelectedIndex == 1, (int)respecLevel.Value - 1) ?? new PopUp.PopupData();
        DisplayData();
    }

    public void UpdateData() => RefreshRespec();

    private void DisplayData()
    {
        if (richTextBox1 == null || richTextBox1.IsDisposed) return;
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView;
        var selection = richTextBox1.SelectionStart;
        richTextBox1.Clear();
        using var headingFont = new Font(richTextBox1.Font, FontStyle.Bold);
        var previousLevel = "";
        foreach (var line in (PData.Sections ?? []).SelectMany(section => section.Content ?? []))
        {
            var text = line.Text.Trim();
            var level = respecMode ? Regex.Match(text, @"^Level (\d+):\s*") : Match.Empty;
            if (level.Success)
            {
                if (previousLevel != level.Groups[1].Value)
                {
                    previousLevel = level.Groups[1].Value;
                    richTextBox1.SelectionFont = headingFont;
                    richTextBox1.SelectionColor = palette.Text;
                    richTextBox1.SelectionIndent = 0;
                    richTextBox1.AppendText($"\nLevel {previousLevel}\n");
                }
                text = text[level.Length..];
            }
            richTextBox1.SelectionFont = richTextBox1.Font;
            richTextBox1.SelectionColor = text.Contains("[Empty]") ? palette.Muted : palette.Text;
            richTextBox1.SelectionIndent = line.Indent * 16;
            // Append plain text rather than interpreting imported braces/backslashes as RTF.
            richTextBox1.AppendText(text + (string.IsNullOrWhiteSpace(line.TextColumn) ? "" : $"    {line.TextColumn}") + "\n");
        }
        richTextBox1.SelectionStart = Math.Min(selection, richTextBox1.TextLength);
        richTextBox1.SelectionLength = 0;
        guideSections.Visible = respecMode;
        richTextBox1.Visible = !respecMode;
        if (!respecMode) return;
        guideSections.SuspendLayout();
        while (guideSections.Controls.Count > 0) guideSections.Controls[0].Dispose();
        // Use the same history and enhancement formatter as the copyable guide, with real asset identities.
        var build = MidsContext.Character?.CurrentBuild;
        if (build == null) { guideSections.ResumeLayout(true); return; }
        foreach (var group in build.BuildHistoryMap(true).Where(row => row.HID >= 0 && row.Level < respecLevel.Value).GroupBy(row => row.Level))
        {
            var body = new TableLayoutPanel { Name = "guideLevelBody", Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var history in group)
            {
                var entry = build.Powers[history.HID];
                if (entry.Slots.Length == 0 || history.SID < 0 || history.SID >= entry.Slots.Length) continue;
                var choose = DatabaseAPI.Database.Levels[history.Level].Powers > 0;
                var action = choose ? "Choose " : entry.Slots[history.SID].Source switch
                {
                    SlotSourceKind.Granted => "Fixed slot to ",
                    SlotSourceKind.AutoBase => "Received slot — ",
                    _ => "Add a slot to "
                };
                var row = body.RowCount++;
                body.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                var icon = new PictureBox { Name = "guidePowerIcon", Dock = DockStyle.Fill, Margin = new Padding(6) };
                if (entry.Power != null && AssetManager.TryGetPowerBitmap(entry.Power, out var asset)) { icon.Image = asset.Bitmap; icon.SizeMode = PictureBoxSizeMode.Zoom; }
                body.Controls.Add(icon, 0, row);
                body.Controls.Add(new Label { Text = action + (entry.Power?.DisplayName ?? "[Empty]"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Font = new Font("Segoe UI", 12) }, 1, row);
                if (respecDensity.SelectedIndex != 1) continue;
                var slot = entry.Slots[history.SID].Enhancement;
                row = body.RowCount++;
                body.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
                var enhancementRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
                enhancementRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
                enhancementRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var enhancementIcon = new PictureBox { Name = "guideEnhancementIcon", Dock = DockStyle.Fill, Margin = new Padding(3) };
                enhancementIcon.Paint += (_, e) => { if (slot.Enh >= 0 && slot.Enh < DatabaseAPI.Database.Enhancements.Length) AssetManager.TryDrawNamedEnhancementAt(e.Graphics, enhancementIcon.ClientRectangle, DatabaseAPI.Database.Enhancements[slot.Enh], slot.Grade); };
                enhancementRow.Controls.Add(enhancementIcon, 0, 0);
                enhancementRow.Controls.Add(new Label { Text = Build.RespecEnhancementLabel(slot), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, 1, 0);
                body.Controls.Add(enhancementRow, 1, row);
            }
            var section = ThemeManager.ToolSection(body, $"Level {group.Key + 1}");
            section.Dock = DockStyle.None;
            section.Width = Math.Max(180, guideSections.AvailableClientWidth - 12);
            section.Height = body.RowStyles.Cast<RowStyle>().Sum(row => (int)row.Height) + 34;
            guideSections.Controls.Add(section);
            ThemeManager.ApplyToolColors(section);
        }
        guideSections.ResumeLayout(true);
        ReflowGuideSections();
    }

    private void ReflowGuideSections()
    {
        if (layingOutGuide || guideSections == null || guideSections.IsDisposed) return;
        layingOutGuide = true;
        try
        {
            var top = 4;
            var width = Math.Max(180, guideSections.AvailableClientWidth - 12);
            foreach (Control section in guideSections.Controls)
            {
                var body = section.Controls.Find("guideLevelBody", true).OfType<TableLayoutPanel>().FirstOrDefault();
                if (body == null) continue;
                var height = body.RowStyles.Cast<RowStyle>().Sum(row => (int)row.Height) + 34;
                section.Bounds = new Rectangle(3, top, width, height);
                top += height + 8;
            }
            guideSections.RecalculateLayout();
        }
        finally { layingOutGuide = false; }
    }
}
