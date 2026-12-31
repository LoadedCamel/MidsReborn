using System.ComponentModel;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms;

public partial class frmRecipeViewer
{
    private IContainer components = null!;
    private TableLayoutPanel root = null!;
    private TabControl recipeTabs = null!;
    private MidsSegmentedToggle recipeNavigation = null!;
    private ListView lvPower = null!, lvDPA = null!;
    private DataGridView shoppingPlan = null!, requirements = null!, finishedItems = null!;
    private FlowLayoutPanel detail = null!;
    private MidsVScrollPanel detailHost = null!;
    private FlowLayoutPanel acquisitionRoute = null!;
    private ComboBox recipeLevel = null!, sortOrder = null!;
    private CheckBox chkRecipe = null!, keepOnTop = null!;
    private Label contextLabel = null!, detailHeading = null!, detailIdentity = null!, recipeLevelLabel = null!,
        routeNotice = null!, costSummary = null!, warningsLabel = null!, lblEnhObtained = null!;
    private DataGridView detailRequirements = null!;
    private Label recipeStep = null!, recipeFee = null!, afterCraft = null!, detailWarning = null!, purchaseNotice = null!;
    private FlowLayoutPanel recipeCard = null!, afterCraftCard = null!;
    private MidsSettingsButton powersButton = null!, copyButton = null!, miniButton = null!, checkButton = null!;
    private ToolStripDropDown powerFilter = null!;
    private ImageList ilSets = null!;
    private PictureBox detailIcon = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Mids_Reborn.UI.Theming.ThemeManager.ThemeChanged -= UpdateColorTheme;
            powerFilter?.Dispose();
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new Container();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10.5F);
        Text = "Mids Reborn — Recipe Viewer";
        Name = nameof(frmRecipeViewer);
        ClientSize = new Size(1100, 740);
        MinimumSize = new Size(900, 660);
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(12) };
        foreach (var height in new[] { 64, 36, 0 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        Controls.Add(root);
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135));
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        header.Controls.Add(new Label { Text = "Recipe Viewer", Font = new Font(Font.FontFamily, 20, FontStyle.Bold), Dock = DockStyle.Fill }, 0, 0);
        header.Controls.Add(new Label { Text = "Inspect requirements and plan how to obtain each enhancement", Dock = DockStyle.Fill }, 0, 1);
        keepOnTop = new CheckBox { Text = "Keep on top", AutoSize = true, Anchor = AnchorStyles.Right };
        keepOnTop.CheckedChanged += (_, _) => TopMost = keepOnTop.Checked;
        header.Controls.Add(keepOnTop, 1, 0);
        root.Controls.Add(header, 0, 0);
        contextLabel = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
        root.Controls.Add(ThemeManager.ToolSection(contextLabel), 0, 1);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 6, 0, 0) };
        powersButton = Command("Powers: All ▾", (_, _) => powerFilter.Show(powersButton, new Point(0, powersButton.Height)));
        sortOrder = new MidsDropDownList { Name = "sortOrder", DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Margin = new Padding(12, 5, 12, 0) };
        sortOrder.Items.AddRange(["Power / slot", "Enhancement name", "Recipe level"]);
        sortOrder.SelectedIndex = 0;
        sortOrder.SelectedIndexChanged += (_, _) => { if (!Loading) FillEnhList(); };
        chkRecipe = new CheckBox { Text = "Include recipes", AutoSize = true, Margin = new Padding(8, 8, 0, 0), Checked = true };
        chkRecipe.CheckedChanged += (_, _) =>
        {
            if (Loading) return;
            MidsContext.Config.ShoppingListIncludesRecipes = chkRecipe.Checked;
            RefreshRequirements();
        };
        toolbar.Controls.AddRange([powersButton, sortOrder, chkRecipe]);
        lvPower = new ListView { Name = "lvPower", View = View.Details, CheckBoxes = true, HeaderStyle = ColumnHeaderStyle.None, Size = new Size(290, 300), FullRowSelect = true };
        lvPower.Columns.Add("Powers", 260);
        lvPower.ItemChecked += lvPower_ItemChecked;
        powerFilter = new ToolStripDropDown { Padding = Padding.Empty, AutoClose = true };
        powerFilter.Items.Add(new ToolStripControlHost(lvPower) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = lvPower.Size });
        ilSets = new ImageList(components) { ImageSize = new Size(32, 42), ColorDepth = ColorDepth.Depth32Bit };
        // Reuse the existing native page host and themed segmented navigation.
        // Clip native borders/header so unpainted TabControl chrome cannot turn white.
        recipeTabs = new TabControl { Name = "recipeTabs", Appearance = TabAppearance.FlatButtons, ItemSize = new Size(0, 1), SizeMode = TabSizeMode.Fixed };
        var recipesPage = new TabPage("Recipes") { Padding = new Padding(8) };
        var shoppingPage = new TabPage("Shopping List") { Padding = new Padding(8) };
        recipeTabs.TabPages.AddRange([recipesPage, shoppingPage]);
        var pageLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        pageLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        pageLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        pageLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        recipeNavigation = new MidsSegmentedToggle { Size = new Size(320, 34), UseSettingsPalette = true };
        recipeNavigation.SetItems("Recipes", "Shopping List");
        recipeNavigation.SelectedIndex = 0;
        recipeNavigation.SelectedIndexChanged += (_, _) => recipeTabs.SelectedIndex = recipeNavigation.SelectedIndex;
        recipeTabs.SelectedIndexChanged += (_, _) =>
        {
            recipeNavigation.SelectedIndex = recipeTabs.SelectedIndex;
            if (!Loading) RefreshRequirements();
        };
        var pageViewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        pageViewport.Controls.Add(recipeTabs);
        pageViewport.SizeChanged += (_, _) =>
        {
            var clip = Math.Max(4, (int)Math.Round(5 * DeviceDpi / 96f));
            recipeTabs.Bounds = new Rectangle(-clip, -clip, pageViewport.ClientSize.Width + clip * 2, pageViewport.ClientSize.Height + clip * 2);
        };
        pageLayout.Controls.Add(recipeNavigation, 0, 0);
        pageLayout.Controls.Add(toolbar, 0, 1);
        pageLayout.Controls.Add(pageViewport, 0, 2);
        root.Controls.Add(pageLayout, 0, 3);
        var recipeLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        recipeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        recipeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        recipesPage.Controls.Add(recipeLayout);
        lvDPA = new ListView { Name = "lvDPA", Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, SmallImageList = ilSets, OwnerDraw = true, ShowItemToolTips = true };
        lvDPA.Columns.Add("Enhancement / Power", 275);
        lvDPA.Columns.Add("Level", 48);
        lvDPA.Columns.Add("Power", 0);
        lvDPA.Columns.Add("Variant", 85);
        lvDPA.Columns.Add("Boost", 48);
        lvDPA.Columns[3].DisplayIndex = 1;
        lvDPA.Columns[2].DisplayIndex = 4;
        lvDPA.DrawColumnHeader += DrawHeader;
        lvDPA.DrawSubItem += DrawEnhancement;
        lvDPA.SelectedIndexChanged += (_, _) => { if (!Loading) RefreshRequirements(); };
        lvDPA.Resize += (_, _) =>
        {
            if (!Disposing && !IsDisposed && lvDPA.Columns.Count > 0)
                lvDPA.Columns[0].Width = Math.Max(170, lvDPA.ClientSize.Width - 210);
        };
        recipeLayout.Controls.Add(ThemeManager.ToolSection(lvDPA, "Enhancements in this build"), 0, 0);
        detailHost = new MidsVScrollPanel { Dock = DockStyle.Fill, Padding = Padding.Empty };
        recipeLayout.Controls.Add(ThemeManager.ToolSection(detailHost), 1, 0);
        detail = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top };
        detailHost.Controls.Add(detail);
        detailHeading = new Label { Font = new Font("Segoe UI", 12, FontStyle.Bold), AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        detailIdentity = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
        var detailTitle = new TableLayoutPanel { Name = "recipeItemIdentity", ColumnCount = 2, RowCount = 2, Height = 98, Margin = new Padding(0, 0, 0, 6) };
        detailTitle.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62));
        detailTitle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        detailTitle.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        detailTitle.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        detailIcon = new PictureBox { Name = "recipeEnhancementIcon", Dock = DockStyle.Fill, Margin = new Padding(3, 5, 5, 3) };
        detailIcon.Paint += (_, e) =>
        {
            if (SelectedSlot is not { } slot || slot.Enh < 0 || slot.Enh >= DatabaseAPI.Database.Enhancements.Length) return;
            var size = Math.Min(detailIcon.ClientSize.Width, detailIcon.ClientSize.Height);
            AssetManager.TryDrawNamedEnhancementAt(e.Graphics, new Rectangle(0, 0, size, size), DatabaseAPI.Database.Enhancements[slot.Enh], slot.Grade);
        };
        detailTitle.Controls.Add(detailIcon, 0, 0);
        detailTitle.SetRowSpan(detailIcon, 2);
        detailTitle.Controls.Add(detailHeading, 1, 0);
        detailTitle.Controls.Add(detailIdentity, 1, 1);
        acquisitionRoute = new FlowLayoutPanel { Name = "acquisitionRoute", AutoSize = true, WrapContents = true, Margin = Padding.Empty };
        routeNotice = new Label { Text = "Changes shopping requirements only.", AutoSize = true, Margin = Padding.Empty };
        recipeLevelLabel = new Label { Text = "Base recipe level", AutoSize = true };
        recipeLevel = new MidsDropDownList { Name = "recipeLevel", DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        recipeLevel.SelectedIndexChanged += (_, _) => CommitPlan();
        var routeCard = DetailSection();
        routeCard.Controls.AddRange([new Label { Text = "Acquisition plan", AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, acquisitionRoute, routeNotice]);
        recipeStep = new Label { AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
        recipeFee = new Label { AutoSize = true };
        detailWarning = new Label { AutoSize = true };
        purchaseNotice = new Label { AutoSize = true, Text = "Recipe, salvage and finished-item purchase prices are not tracked.", Margin = new Padding(0, 4, 0, 8) };
        detailRequirements = Grid("recipeDetails");
        detailRequirements.Dock = DockStyle.None;
        detailRequirements.ReadOnly = true;
        detailRequirements.Columns.Add("item", "Required item");
        detailRequirements.Columns.Add("quantity", "Qty");
        detailRequirements.Columns[0].FillWeight = 500;
        detailRequirements.Columns[1].FillWeight = 50;
        detailRequirements.Columns[1].MinimumWidth = 50;
        detailRequirements.Columns[1].SortMode = DataGridViewColumnSortMode.NotSortable;
        recipeCard = DetailSection();
        recipeCard.Controls.AddRange([recipeStep, recipeLevelLabel, recipeLevel, detailRequirements, recipeFee, detailWarning]);
        afterCraft = new Label { AutoSize = true };
        afterCraftCard = DetailSection();
        afterCraftCard.Controls.Add(afterCraft);
        detail.Controls.AddRange([detailTitle, routeCard, recipeCard, afterCraftCard, purchaseNotice]);
        detailHost.Resize += (_, _) => SizeDetail();
        detailHost.AvailableClientWidthChanged += (_, _) => SizeDetail();
        var shoppingLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3 };
        shoppingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        shoppingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        shoppingLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
        shoppingLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
        shoppingLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        shoppingPage.Controls.Add(shoppingLayout);
        shoppingPlan = Grid("shoppingPlan");
        shoppingPlan.Columns.Add("item", "Planned enhancement / power");
        shoppingPlan.Columns.Add("variant", "Final variant");
        shoppingPlan.Columns.Add(new DataGridViewComboBoxColumn { Name = "route", HeaderText = "Route", FlatStyle = FlatStyle.Flat });
        shoppingPlan.Columns.Add(new DataGridViewComboBoxColumn { Name = "level", HeaderText = "Base recipe", FlatStyle = FlatStyle.Flat });
        shoppingPlan.Columns[0].FillWeight = 240;
        shoppingPlan.Columns[0].ReadOnly = shoppingPlan.Columns[1].ReadOnly = true;
        shoppingPlan.CurrentCellDirtyStateChanged += (_, _) => { if (shoppingPlan.IsCurrentCellDirty) shoppingPlan.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        shoppingPlan.CellValueChanged += ShoppingPlanChanged;
        var planCard = ThemeManager.ToolSection(shoppingPlan, "Acquisition plan");
        shoppingLayout.Controls.Add(planCard, 0, 0);
        shoppingLayout.SetColumnSpan(planCard, 2);
        requirements = Grid("requirements");
        requirements.ReadOnly = true;
        requirements.Columns.Add("item", "Crafting and upgrade requirements");
        requirements.Columns.Add("kind", "Kind");
        requirements.Columns.Add("quantity", "Qty");
        requirements.Columns[0].FillWeight = 300;
        requirements.Columns[2].FillWeight = 40;
        requirements.ColumnHeadersVisible = false;
        requirements.Columns[1].Visible = false;
        shoppingLayout.Controls.Add(ThemeManager.ToolSection(requirements, "Crafting and upgrade requirements"), 0, 1);
        var purchaseLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        purchaseLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        purchaseLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        finishedItems = Grid("finishedItems");
        finishedItems.ReadOnly = true;
        finishedItems.Columns.Add("item", "Finished items to obtain");
        finishedItems.Columns.Add("quantity", "Qty");
        finishedItems.Columns[0].FillWeight = 300;
        finishedItems.ColumnHeadersVisible = false;
        costSummary = new Label { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(4, 0, 4, 0) };
        purchaseLayout.Controls.Add(ThemeManager.ToolSection(finishedItems, "Finished items to obtain"), 0, 0);
        purchaseLayout.Controls.Add(ThemeManager.ToolSection(costSummary, "Costs"), 0, 1);
        shoppingLayout.Controls.Add(purchaseLayout, 1, 1);
        warningsLabel = new Label { Name = "toolWarning", AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(6) };
        shoppingLayout.Controls.Add(warningsLabel, 0, 2);
        shoppingLayout.SetColumnSpan(warningsLabel, 2);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var tracking = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        tracking.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tracking.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        lblEnhObtained = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        tracking.Controls.Add(lblEnhObtained, 0, 0);
        root.Controls.Add(ThemeManager.ToolSection(tracking), 0, 4);
        footer.Controls.Add(new Label { Text = "Selecting a row only changes the details shown.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        var commands = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Padding = Padding.Empty };
        copyButton = Command("Copy details", (_, _) => CopyToClipboard());
        miniButton = Command("In-game view", (_, _) => myParent.SetMiniList(BuildList(true), recipeTabs.SelectedIndex == 0 ? "Recipe details" : "Shopping List"));
        checkButton = Command("Enter Check Mode", (_, _) => { myParent.FloatBuildSalvageHud(!MidsContext.EnhCheckMode); UpdateEnhObtained(); });
        checkButton.Anchor = AnchorStyles.Right;
        tracking.Controls.Add(checkButton, 1, 0);
        commands.Controls.AddRange([copyButton, miniButton, Command("Close", (_, _) => Close())]);
        footer.Controls.Add(commands, 1, 0);
        root.Controls.Add(ThemeManager.ToolFooter(footer), 0, 5);
    }

    private static FlowLayoutPanel DetailSection() => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown, WrapContents = false,
        Name = "toolFlowSection", BorderStyle = BorderStyle.None, Padding = new Padding(8, 6, 8, 6), Margin = new Padding(0, 0, 0, 8)
    };

    private static MidsSettingsButton Command(string text, EventHandler click)
    {
        var button = new MidsSettingsButton { Text = text, Role = MidsSettingsButtonRole.Primary, AutoSize = true, Margin = new Padding(4, 0, 0, 0) };
        button.Click += click;
        return button;
    }

    private static DataGridView Grid(string name) => new()
    {
        Name = name, Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, RowHeadersVisible = false, MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, BorderStyle = BorderStyle.None,
        EnableHeadersVisualStyles = false, BackgroundColor = Color.FromArgb(5, 19, 31),
        ColumnHeadersHeight = 30,
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { Padding = Padding.Empty, WrapMode = DataGridViewTriState.False },
        DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True, Padding = new Padding(5) }
    };
}
