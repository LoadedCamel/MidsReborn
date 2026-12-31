using System.Drawing.Drawing2D;
using System.Text;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Theming;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms;

public partial class frmRecipeViewer : Form
{
    protected override void WndProc(ref Message message)
    {
        if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
    }
    private readonly MainWindow2 myParent;
    private bool Loading = true;
    private object? displayedBuild;
    private readonly List<(I9Slot Slot, string Key, string Power, int SlotNumber)> displayedSlots = [];
    private DataViewTheme Palette => ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;

    public frmRecipeViewer(MainWindow2 parent)
    {
        myParent = parent;
        InitializeComponent();
        Icon = Resources.MRB_Icon_Concept;
        HandleCreated += (_, _) => WinApi.SetDarkMode(Handle, true);
        chkRecipe.Checked = MidsContext.Config.ShoppingListIncludesRecipes;
        ThemeManager.ThemeChanged += UpdateColorTheme;
        Load += (_, _) => UpdateData();
        FormClosed += (_, _) => { StoreLocation(); myParent.FloatRecipe(false); };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        UpdateColorTheme();
        Loading = false;
    }

    public void UpdateData()
    {
        if (IsDisposed) return;
        var build = MidsContext.Character?.CurrentBuild;
        if (!ReferenceEquals(build, displayedBuild))
        {
            Loading = true;
            lvPower.Items.Clear();
            lvDPA.Items.Clear();
            Loading = false;
            displayedBuild = build;
        }
        var toon = MidsContext.Character;
        contextLabel.Text = $"{(string.IsNullOrWhiteSpace(toon?.Name) ? "Unnamed Build" : toon.Name)} • {toon?.Archetype?.DisplayName} • Level {(toon?.Level ?? 0) + 1} • {DatabaseSessionManager.Instance.Current.DisplayName}";
        FillPowerList();
        UpdateEnhObtained();
    }

    public void RecalcSalvage() { RefreshRequirements(); UpdateEnhObtained(); }

    public void UpdateEnhObtained()
    {
        var progress = BuildSalvageSummary.GetFinishedProgress();
        lblEnhObtained.Text = $"Whole build: {progress.Obtained} / {progress.Total} finished items obtained";
        checkButton.Text = MidsContext.EnhCheckMode ? "Exit Check Mode" : "Enter Check Mode";
    }

    private void FillPowerList()
    {
        var first = lvPower.Items.Count == 0;
        var selected = lvPower.CheckedItems.Cast<ListViewItem>().Select(item => item.Name).ToHashSet();
        Loading = true;
        lvPower.BeginUpdate();
        try
        {
            lvPower.Items.Clear();
            lvPower.Items.Add(new ListViewItem("All powers") { Name = "all", Tag = -1, Checked = first || selected.Contains("all") });
            var powers = MidsContext.Character?.CurrentBuild?.Powers;
            if (powers != null)
                for (var i = 0; i < powers.Count; i++)
                {
                    var power = powers[i];
                    if (power?.Power == null || !power.Slots.Any(slot => Valid(slot.Enhancement))) continue;
                    lvPower.Items.Add(new ListViewItem(power.Power.DisplayName)
                    { Name = power.Power.FullName, Tag = i, Checked = !first && selected.Contains(power.Power.FullName) });
                }
        }
        finally { lvPower.EndUpdate(); Loading = false; }
        FillEnhList();
    }

    private static bool Valid(I9Slot slot) => slot.Enh >= 0 && slot.Enh < DatabaseAPI.Database.Enhancements.Length;

    private void lvPower_ItemChecked(object? sender, ItemCheckedEventArgs e)
    {
        if (Loading || e.Item == null) return;
        Loading = true;
        if (e.Item.Checked)
            foreach (ListViewItem item in lvPower.Items)
                if (item != e.Item && (e.Item.Name == "all" || item.Name == "all")) item.Checked = false;
        Loading = false;
        FillEnhList();
    }

    private void FillEnhList()
    {
        var selection = lvDPA.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.Name;
        var top = lvDPA.TopItem?.Name;
        Loading = true;
        lvDPA.BeginUpdate();
        try
        {
            displayedSlots.Clear();
            var powers = MidsContext.Character?.CurrentBuild?.Powers;
            var all = lvPower.Items.Count > 0 && lvPower.Items[0].Checked;
            if (powers != null)
            {
                foreach (ListViewItem powerRow in lvPower.Items)
                {
                    if (powerRow.Tag is not int index || index < 0 || index >= powers.Count || (!all && !powerRow.Checked)) continue;
                    var power = powers[index];
                    for (var slotIndex = 0; slotIndex < power.Slots.Length; slotIndex++)
                    {
                        var slot = power.Slots[slotIndex].Enhancement;
                        if (Valid(slot)) displayedSlots.Add((slot, $"{power.Power.FullName}\u001f{slotIndex}", power.Power.DisplayName, slotIndex + 1));
                    }
                }
            }
            if (sortOrder.SelectedIndex == 1)
                displayedSlots.Sort((a, b) => string.Compare(DatabaseAPI.GetEnhancementDisplayName(a.Slot), DatabaseAPI.GetEnhancementDisplayName(b.Slot), StringComparison.CurrentCultureIgnoreCase));
            else if (sortOrder.SelectedIndex == 2)
                displayedSlots.Sort((a, b) => BuildSalvageSummary.GetAcquisitionRecipeLevel(a.Slot).CompareTo(BuildSalvageSummary.GetAcquisitionRecipeLevel(b.Slot)));
            lvDPA.Items.Clear();
            ilSets.Images.Clear();
            // ImageList otherwise retains source bitmaps until its first native handle.
            // Materialize it before disposing the per-row drawing buffers below.
            _ = ilSets.Handle;
            foreach (var item in displayedSlots)
            {
                var slot = item.Slot;
                var name = DatabaseAPI.GetEnhancementDisplayName(slot);
                var fixedLevel = DatabaseAPI.CanSetEnhancementLevel(slot.Enh);
                using var icon = new Bitmap(32, 42);
                using (var graphics = Graphics.FromImage(icon))
                {
                    AssetManager.TryDrawNamedEnhancementAt(graphics, new Rectangle(0, 5, 32, 32), DatabaseAPI.Database.Enhancements[slot.Enh], slot.Grade);
                }
                ilSets.Images.Add(icon);
                var row = new ListViewItem([name, fixedLevel ? (slot.IOLevel + 1).ToString() : "*", item.Power,
                    VariantLabel(slot), DatabaseAPI.CanBoostEnhancement(slot.Enh) ? (GetNumBoosters(slot) == 0 ? "0" : $"+{GetNumBoosters(slot)}") : "—"], ilSets.Images.Count - 1)
                { Name = item.Key, Tag = slot.Enh, ToolTipText = $"{name}\n{item.Power} • Slot {item.SlotNumber}" };
                row.SubItems[1].Tag = slot;
                lvDPA.Items.Add(row);
            }
            if (lvDPA.Items.Count > 0)
            {
                (lvDPA.Items.Cast<ListViewItem>().FirstOrDefault(item => item.Name == selection) ?? lvDPA.Items[0]).Selected = true;
                var topRow = lvDPA.Items.Cast<ListViewItem>().FirstOrDefault(item => item.Name == top);
                if (topRow != null) lvDPA.TopItem = topRow;
            }
            powersButton.Text = all ? "Powers: All ▾" : $"Powers: {lvPower.CheckedItems.Count} selected ▾";
            FillShoppingPlan();
        }
        finally { lvDPA.EndUpdate(); Loading = false; }
        RefreshRequirements();
    }

    private static string VariantLabel(I9Slot slot) => DatabaseAPI.Database.Enhancements[slot.Enh].TypeID is Enums.eType.SetO
        ? DatabaseAPI.GetSetVariantKind(slot.Enh) switch
        {
            SetVariantKind.SuperiorAttuned => "Superior Attuned",
            SetVariantKind.Superior => "Superior",
            SetVariantKind.Attuned => "Attuned",
            _ => "Crafted"
        } : DatabaseAPI.CanSetEnhancementLevel(slot.Enh) ? "Crafted" : slot.Grade.ToString();

    private static int GetNumBoosters(I9Slot slot) => BuildSalvageSummary.GetBoosters(slot);
    private int GetNumBoostersFromLv(ListViewItem row) => row.SubItems[1].Tag is I9Slot slot ? GetNumBoosters(slot) : 0;
    private I9Slot? SelectedSlot => lvDPA.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.SubItems[1].Tag as I9Slot;

    private void FillShoppingPlan()
    {
        var selected = shoppingPlan.CurrentRow?.Tag;
        var column = shoppingPlan.CurrentCell?.ColumnIndex ?? 0;
        var first = shoppingPlan.FirstDisplayedScrollingRowIndex;
        shoppingPlan.Rows.Clear();
        foreach (var item in displayedSlots)
        {
            var slot = item.Slot;
            var index = shoppingPlan.Rows.Add();
            var row = shoppingPlan.Rows[index];
            row.Tag = slot;
            row.Cells[0].Value = $"{DatabaseAPI.GetEnhancementDisplayName(slot)}\n{item.Power} • Slot {item.SlotNumber}";
            row.Cells[1].Value = $"{VariantLabel(slot)}{(DatabaseAPI.CanSetEnhancementLevel(slot.Enh) ? $" {slot.IOLevel + 1}" : "")}{(GetNumBoosters(slot) > 0 ? $" +{GetNumBoosters(slot)}" : "")}";
            var routes = BuildSalvageSummary.GetAcquisitionRoutes(slot);
            var chosen = BuildSalvageSummary.GetAcquisitionRoute(slot);
            var routeCell = (DataGridViewComboBoxCell)row.Cells[2];
            routeCell.Items.AddRange(routes.Select(route => (object)BuildSalvageSummary.RouteLabel(route, slot)).ToArray());
            var label = BuildSalvageSummary.RouteLabel(chosen, slot);
            if (!routeCell.Items.Contains(label)) routeCell.Items.Add(label);
            routeCell.Value = label;
            routeCell.ReadOnly = routes.Length < 2 && routes.Contains(chosen);
            routeCell.DisplayStyle = routeCell.ReadOnly ? DataGridViewComboBoxDisplayStyle.Nothing : DataGridViewComboBoxDisplayStyle.DropDownButton;
            var levelCell = (DataGridViewComboBoxCell)row.Cells[3];
            var editable = chosen == "craft-attune";
            var levels = BuildSalvageSummary.GetAcquisitionRecipeLevels(slot);
            var level = BuildSalvageSummary.GetAcquisitionRecipeLevel(slot);
            if (editable)
            {
                levelCell.Items.AddRange(levels.Select(value => (object)(value + 1).ToString()).ToArray());
                var value = level >= 0 ? (level + 1).ToString() : "Unavailable";
                if (!levelCell.Items.Contains(value)) levelCell.Items.Add(value);
                levelCell.Value = value;
            }
            else { levelCell.Items.Add(chosen == "craft" ? (slot.IOLevel + 1).ToString() : "—"); levelCell.Value = levelCell.Items[0]; }
            levelCell.ReadOnly = !editable || levels.Length == 0;
            levelCell.DisplayStyle = levelCell.ReadOnly ? DataGridViewComboBoxDisplayStyle.Nothing : DataGridViewComboBoxDisplayStyle.DropDownButton;
            if (ReferenceEquals(selected, slot)) shoppingPlan.CurrentCell = row.Cells[column];
        }
        if (first >= 0 && first < shoppingPlan.Rows.Count) shoppingPlan.FirstDisplayedScrollingRowIndex = first;
    }

    private void ShoppingPlanChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (Loading || e.RowIndex < 0 || e.ColumnIndex < 2) return;
        var row = shoppingPlan.Rows[e.RowIndex];
        if (row.Tag is not I9Slot slot) return;
        if (e.ColumnIndex == 2)
        {
            var route = BuildSalvageSummary.GetAcquisitionRoutes(slot).FirstOrDefault(value => BuildSalvageSummary.RouteLabel(value, slot) == row.Cells[2].Value?.ToString());
            if (route == null || route == BuildSalvageSummary.GetAcquisitionRoute(slot)) return;
            slot.AcquisitionRoute = route;
        }
        else
        {
            if (!int.TryParse(row.Cells[3].Value?.ToString(), out var level) || !BuildSalvageSummary.GetAcquisitionRecipeLevels(slot).Contains(level - 1)) return;
            if (level - 1 == BuildSalvageSummary.GetAcquisitionRecipeLevel(slot)) return;
            slot.AcquisitionRecipeLevel = level - 1;
        }
        myParent.MarkAcquisitionChanged();
        // Defer rebuilding combo cells until the editing control finishes committing.
        if (IsHandleCreated) BeginInvoke((MethodInvoker)(() => { if (!IsDisposed) { Loading = true; FillShoppingPlan(); Loading = false; RefreshRequirements(); } }));
        else RefreshRequirements();
    }

    private void CommitPlan(string? requestedRoute = null)
    {
        var slot = SelectedSlot;
        if (Loading || slot == null) return;
        var route = requestedRoute ?? BuildSalvageSummary.GetAcquisitionRoute(slot);
        if (!BuildSalvageSummary.GetAcquisitionRoutes(slot).Contains(route)) return;
        var changed = route != BuildSalvageSummary.GetAcquisitionRoute(slot);
        if (changed) slot.AcquisitionRoute = route;
        // A route change must not reuse the previous route's displayed level control.
        else if (route == "craft-attune" && recipeLevel.SelectedItem is int level && level - 1 != BuildSalvageSummary.GetAcquisitionRecipeLevel(slot))
        { slot.AcquisitionRecipeLevel = level - 1; changed = true; }
        if (!changed) return;
        myParent.MarkAcquisitionChanged();
        Loading = true;
        FillShoppingPlan();
        Loading = false;
        RefreshRequirements();
    }

    private List<(string Key, string Item, string Kind, int Quantity, long? Fee)> CollectRequirements(IEnumerable<I9Slot> slots, out List<string> warnings)
    {
        warnings = [];
        var rows = new List<(string Key, string Item, string Kind, int Quantity, long? Fee)>();
        foreach (var slot in slots)
        {
            rows.AddRange(BuildSalvageSummary.GetAcquisitionRequirements(slot, out var issues));
            warnings.AddRange(issues);
        }
        return rows.GroupBy(row => row.Key).Select(group =>
            {
                var first = group.First();
                return (first.Key, first.Item, first.Kind, group.Sum(row => row.Quantity),
                    group.All(row => row.Fee.HasValue) ? (long?)group.Sum(row => row.Fee!.Value) : null);
            }).ToList();
    }

    private void RefreshRequirements()
    {
        if (Loading || Disposing || IsDisposed) return;
        Loading = true;
        try
        {
            chkRecipe.Visible = recipeTabs.SelectedIndex == 1;
            copyButton.Text = recipeTabs.SelectedIndex == 0 ? "Copy details" : "Copy list";
            miniButton.Text = recipeTabs.SelectedIndex == 0 ? "In-game view" : "In-game list";
            var slot = SelectedSlot;
            foreach (var control in acquisitionRoute.Controls.Cast<Control>().ToArray()) control.Dispose();
            recipeLevel.Items.Clear();
            acquisitionRoute.Enabled = slot != null;
            detailHeading.Text = slot == null ? "No enhancements selected" : DatabaseAPI.GetEnhancementDisplayName(slot);
            detailIcon.Invalidate();
            var selected = displayedSlots.FirstOrDefault(item => ReferenceEquals(item.Slot, slot));
            detailIdentity.Text = slot == null ? "Choose a power in the filter." : $"{selected.Power} • Slot {selected.SlotNumber}\n{VariantLabel(slot)}{(DatabaseAPI.CanSetEnhancementLevel(slot.Enh) ? $" • Level {slot.IOLevel + 1}" : "")}{(GetNumBoosters(slot) > 0 ? $" • +{GetNumBoosters(slot)} boosted" : "")}";
            recipeLevel.Visible = recipeLevelLabel.Visible = slot != null && BuildSalvageSummary.GetAcquisitionRoute(slot) == "craft-attune";
            if (slot != null)
            {
                foreach (var route in BuildSalvageSummary.GetAcquisitionRoutes(slot))
                {
                    var option = new RadioButton { Text = BuildSalvageSummary.RouteLabel(route, slot), Tag = route,
                        AutoSize = true, Checked = BuildSalvageSummary.GetAcquisitionRoute(slot) == route, Margin = new Padding(0, 2, 12, 2) };
                    option.CheckedChanged += (_, _) => { if (option.Checked) CommitPlan(route); };
                    acquisitionRoute.Controls.Add(option);
                }
                foreach (var level in BuildSalvageSummary.GetAcquisitionRecipeLevels(slot)) recipeLevel.Items.Add(level + 1);
                recipeLevel.SelectedItem = BuildSalvageSummary.GetAcquisitionRecipeLevel(slot) + 1;
                recipeLevel.Enabled = recipeLevel.Items.Count > 0;
                FillRecipeDetails(slot);
            }
            else
            {
                detailRequirements.Rows.Clear();
                recipeCard.Visible = afterCraftCard.Visible = false;
            }
            var rows = CollectRequirements(displayedSlots.Select(item => item.Slot), out var warnings);
            requirements.Rows.Clear();
            finishedItems.Rows.Clear();
            foreach (var row in rows.Where(row => row.Kind != "Crafting fee" && (chkRecipe.Checked || row.Kind != "Recipe")))
            {
                if (row.Kind == "Finished item") finishedItems.Rows.Add(row.Item, row.Quantity);
                else requirements.Rows.Add(row.Item, row.Kind, row.Quantity);
            }
            var fees = rows.Where(row => row.Kind == "Crafting fee").ToArray();
            costSummary.Text = CraftingFeeText(fees.Select(row => row.Fee), warnings.Count > 0) + "\nPurchase prices are not tracked or included.";
            foreach (var warning in warnings.Distinct()) requirements.Rows.Add(warning, "Unavailable", "—");
            warningsLabel.Text = $"Incomplete requirements: {warnings.Distinct().Count()} missing or unsupported entries are listed above. Unknown costs are not treated as zero.";
            warningsLabel.Visible = warnings.Count > 0;
            detailRequirements.ClearSelection();
            requirements.ClearSelection();
            finishedItems.ClearSelection();
            SizeDetail();
        }
        finally { Loading = false; }
        UpdateEnhObtained();
    }

    private void FillRecipeDetails(I9Slot slot)
    {
        var route = BuildSalvageSummary.GetAcquisitionRoute(slot);
        var rows = BuildSalvageSummary.GetAcquisitionRequirements(slot, out var warnings);
        recipeCard.Visible = true;
        recipeStep.Text = route switch
        {
            "craft-attune" => "1. Craft the base enhancement",
            "craft" => "Craft the enhancement",
            "buy" => "Obtain the finished enhancement",
            _ => "Saved route unavailable"
        };
        detailRequirements.Rows.Clear();
        foreach (var row in rows.Where(row => row.Kind is "Recipe" or "Salvage" or "Finished item"))
            detailRequirements.Rows.Add(row.Item, row.Quantity);
        var fees = rows.Where(row => row.Kind == "Crafting fee").Select(row => row.Fee);
        recipeFee.Text = route == "buy"
            ? "Match the final variant, level and boosts shown above.\nNo recipe, salvage or catalyst is added for this route."
            : CraftingFeeText(fees, warnings.Count > 0);
        detailWarning.Text = string.Join("\n", warnings.Distinct());
        detailWarning.Visible = warnings.Count > 0;
        var upgrades = rows.Where(row => row.Kind == "After crafting").ToArray();
        afterCraftCard.Visible = upgrades.Length > 0;
        afterCraft.Text = (route == "craft-attune" ? "2. Attune the crafted enhancement" : "After crafting") + "\n\n" +
            string.Join("\n", upgrades.Select(row => $"{row.Item} ×{row.Quantity}")) +
            (route == "craft-attune" ? "\n\nApply to the eligible, unboosted base IO in game.\nThe Attuned result has no fixed level and cannot take boosters." : "\n\nBoosters are separate from recipe ingredients.");
    }

    private string FormatRequirements(IEnumerable<I9Slot> slots, bool aggregate)
    {
        var inputs = slots.ToArray();
        var output = new StringBuilder();
        if (!aggregate && inputs.Length == 1)
        {
            var slot = inputs[0];
            var route = BuildSalvageSummary.GetAcquisitionRoute(slot);
            output.AppendLine(BuildSalvageSummary.RouteLabel(route, slot)).AppendLine();
            if (route == "buy")
                output.AppendLine("Obtain the finished enhancement matching this build.").AppendLine("This route does not add recipe, salvage or catalyst requirements.").AppendLine();
            else if (route == "craft-attune")
                output.AppendLine("1. Craft the eligible base enhancement").AppendLine($"Base recipe level: {(BuildSalvageSummary.GetAcquisitionRecipeLevel(slot) < 0 ? "Unavailable" : (BuildSalvageSummary.GetAcquisitionRecipeLevel(slot) + 1).ToString())}").AppendLine();
        }
        var rows = CollectRequirements(inputs, out var warnings);
        foreach (var group in rows.Where(row => row.Kind != "Crafting fee" && (!aggregate || chkRecipe.Checked || row.Kind != "Recipe"))
                     .OrderBy(row => row.Kind == "After crafting" ? 1 : 0).GroupBy(row => row.Kind))
        {
            output.AppendLine(group.Key == "After crafting" ? "After crafting / attunement" : group.Key).AppendLine(new string('─', 24));
            foreach (var row in group) output.AppendLine($"{row.Item}  ×{row.Quantity}");
            output.AppendLine();
        }
        var fees = rows.Where(row => row.Kind == "Crafting fee").ToArray();
        if (fees.Length > 0 || warnings.Count > 0) output.AppendLine(CraftingFeeText(fees.Select(row => row.Fee), warnings.Count > 0));
        foreach (var warning in warnings.Distinct()) output.AppendLine(warning);
        if (inputs.Any(slot => BuildSalvageSummary.GetAcquisitionRoute(slot) == "craft-attune"))
            output.AppendLine().AppendLine("2. Apply the catalyst to the eligible, unboosted base IO in game.").AppendLine("The Attuned result cannot take Enhancement Boosters.");
        output.AppendLine().AppendLine("Recipe, salvage and finished-item purchase prices are not tracked.");
        return output.ToString();
    }

    private PopUp.PopupData BuildList(bool mini)
    {
        var popup = new PopUp.PopupData();
        var slots = recipeTabs.SelectedIndex == 1 ? displayedSlots.Select(item => item.Slot).ToArray() :
            SelectedSlot is { } slot ? new[] { slot } : [];
        if (slots.Length == 0) return popup;
        var section = popup.Add();
        popup.Sections[section].Add(recipeTabs.SelectedIndex == 1 ? "Shopping List — selected powers, all planned items" : DatabaseAPI.GetEnhancementDisplayName(slots[0]), PopUp.Colors.Title);
        foreach (var line in FormatRequirements(slots, recipeTabs.SelectedIndex == 1).Split('\n'))
            popup.Sections[section].Add(line.TrimEnd('\r'), PopUp.Colors.Text);
        return popup;
    }

    private void CopyToClipboard()
    {
        try
        {
            var popup = BuildList(true);
            Clipboard.SetText(string.Join(Environment.NewLine, popup.Sections.SelectMany(section => section.Content).Select(line => line.Text ?? string.Empty)));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to copy requirements", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void SizeDetail()
    {
        if (Disposing || IsDisposed || detailHost == null || detailRequirements == null) return;
        var width = Math.Max(180, detailHost.AvailableClientWidth - detailHost.Padding.Horizontal - 8);
        void Fit(Control container, int available)
        {
            foreach (Control child in container.Controls)
            {
                if (child is Label label) label.MaximumSize = new Size(available, 0);
                else if (child is FlowLayoutPanel flow)
                {
                    flow.MaximumSize = new Size(available, 0);
                    flow.MinimumSize = new Size(available, 0);
                    flow.Width = available;
                    Fit(flow, available - flow.Padding.Horizontal - 8);
                }
                else if (child is not RadioButton) child.Width = child == recipeLevel ? Math.Min(140, available) : available;
            }
        }
        Fit(detail, width);
        detailRequirements.Height = detailRequirements.ColumnHeadersHeight +
            detailRequirements.Rows.GetRowsHeight(DataGridViewElementStates.Visible) + 5;
        detailHost.RecalculateLayout();
    }

    public void UpdateColorTheme()
    {
        if (IsDisposed || root == null) return;
        var theme = Palette;
        ThemeManager.ApplyToolColors(this);
        lvPower.BackColor = theme.Card;
        lvPower.ForeColor = theme.Text;
        powerFilter.BackColor = theme.Card;
        warningsLabel.ForeColor = Color.Gold;
        detailWarning.ForeColor = Color.Gold;
        Invalidate(true);
    }

    private void DrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        if (e.Bounds.Width <= 0 || e.ColumnIndex == 2) return;
        using var brush = new LinearGradientBrush(e.Bounds, Palette.HeaderTop, Palette.Background, 90f);
        e.Graphics.FillRectangle(brush, e.Bounds);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text, Font, Rectangle.Inflate(e.Bounds, -5, 0), Palette.Text, TextFormatFlags.VerticalCenter);
    }

    private void DrawEnhancement(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Bounds.Width <= 0 || e.Item == null || e.ColumnIndex == 2) return;
        using var brush = new LinearGradientBrush(e.Bounds, e.Item.Selected ? Palette.TabActiveTop : Palette.Card,
            e.Item.Selected ? Palette.TabActiveBottom : Palette.Background, 90f);
        e.Graphics.FillRectangle(brush, e.Bounds);
        var bounds = Rectangle.Inflate(e.Bounds, -5, 0);
        if (e.ColumnIndex == 0)
        {
            if (e.Item.ImageIndex >= 0) ilSets.Draw(e.Graphics, bounds.X, bounds.Y, e.Item.ImageIndex);
            bounds.X += 36;
            bounds.Width -= 36;
            var slot = displayedSlots.FirstOrDefault(item => item.Key == e.Item.Name);
            TextRenderer.DrawText(e.Graphics, e.Item.Text, Font, new Rectangle(bounds.X, bounds.Y + 3, bounds.Width, bounds.Height / 2), Palette.Text, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics, $"{slot.Power} • Slot {slot.SlotNumber}", Font, new Rectangle(bounds.X, bounds.Y + bounds.Height / 2, bounds.Width, bounds.Height / 2), Palette.Muted, TextFormatFlags.EndEllipsis);
        }
        else TextRenderer.DrawText(e.Graphics, e.SubItem?.Text == "*" ? "—" : e.SubItem?.Text, Font, bounds, Palette.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    public void SetLocation()
    {
        var saved = MainModule.MidsController.SzFrmRecipe;
        var area = Screen.FromControl(myParent).WorkingArea;
        var size = new Size(Math.Min(area.Width, Math.Max(MinimumSize.Width, saved.Width > 0 ? saved.Width : Width)),
            Math.Min(area.Height, Math.Max(MinimumSize.Height, saved.Height > 0 ? saved.Height : Height)));
        Bounds = new Rectangle(Math.Clamp(saved.X > 0 ? saved.X : area.X + (area.Width - size.Width) / 2, area.Left, Math.Max(area.Left, area.Right - size.Width)),
            Math.Clamp(saved.Y > 0 ? saved.Y : area.Y + (area.Height - size.Height) / 2, area.Top, Math.Max(area.Top, area.Bottom - size.Height)), size.Width, size.Height);
    }

    private void StoreLocation()
    {
        if (!MainModule.MidsController.IsAppInitialized) return;
        MainModule.MidsController.SzFrmRecipe = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
    }

    private static string CraftingFeeText(IEnumerable<long?> fees, bool incomplete)
    {
        var known = fees.Where(value => value.HasValue).ToArray();
        return known.Length == 0
            ? incomplete ? "Crafting fees: unavailable" : "Crafting fees: not applicable"
            : $"Known crafting fees: {known.Sum(value => value!.Value):N0} Influence{(incomplete ? " (partial)" : "")}";
    }
}
