using System.Drawing;
using System.Windows.Forms;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Theming;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms;

public partial class MainWindow2
{
    private const float PlannerControlBlockHeight = 136f;
    private const float PlannerSummaryHeight = 34f;
    private const float PlannerCombatContextWidth = 142f;
    private const float PlannerFieldLabelWidth = 105f;
    private const float PlannerModeLabelWidth = 68f;
    private const int PlannerSummaryMinimumWidth = 850;
    private const int PlannerSummaryPreferredWidth = 980;
    private TableLayoutPanel? _plannerSummaryStrip;
    private TableLayoutPanel? _plannerControlBlock;
    private TableLayoutPanel? _plannerFieldGrid;
    private TableLayoutPanel? _plannerActionGrid;

    private void BuildPlannerChrome()
    {
        if (_headerChromeHost is null || _plannerControlBlock is not null)
        {
            return;
        }

        _plannerSummaryStrip = new TableLayoutPanel
        {
            Name = "plannerSummaryStrip",
            BackColor = OpaqueBodySurfaceColor,
            ColumnCount = 5,
            RowCount = 1,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        _plannerSummaryStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        _plannerSummaryStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100f));
        _plannerSummaryStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, PlannerCombatContextWidth));
        _plannerSummaryStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105f));
        _plannerSummaryStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105f));
        _plannerSummaryStrip.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        _plannerSummaryStrip.SuspendLayout();
        _headerChromeHost.Controls.Add(_plannerSummaryStrip);

        footerSummaryLabel.Parent?.Controls.Remove(footerSummaryLabel);
        footerSummaryLabel.Margin = new Padding(8, 0, 8, 0);
        footerSummaryLabel.TextAlign = ContentAlignment.MiddleLeft;
        AttachHeaderControl(_plannerSummaryStrip, footerSummaryLabel, 0);
        AttachHeaderControl(_plannerSummaryStrip, pvModeToggle, 1);
        AttachHeaderControl(_plannerSummaryStrip, combatEx, 2);
        AttachHeaderControl(_plannerSummaryStrip, popupEx, 3);
        AttachHeaderControl(_plannerSummaryStrip, recipeEx, 4);
        popupEx.Visible = true;
        recipeEx.Visible = true;
        popupEx.Click += (_, _) => CommitPowerDetailPopupPreference(popupEx.ToggleState == MidsVectorButton.States.ToggledOn);
        recipeEx.Click += (_, _) => CommitRecipePopupPreference(recipeEx.ToggleState == MidsVectorButton.States.ToggledOn);
        popupEx.ToggleText.ToggledOff = "Popups: Off";
        popupEx.ToggleText.ToggledOn = "Popups: On";
        popupEx.AccessibleName = "Power detail popups";
        recipeEx.ToggleText.ToggledOff = "Recipes: Off";
        recipeEx.ToggleText.ToggledOn = "Recipes: On";
        recipeEx.AccessibleName = "Recipe details in popups";
        tTip.SetToolTip(recipeEx, "Include recipe details in enhancement popups");

        _plannerFieldGrid = new TableLayoutPanel
        {
            Name = "plannerFieldGrid",
            ColumnCount = 2,
            RowCount = 4,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(0, 3, 5, 3),
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        _plannerFieldGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, PlannerFieldLabelWidth));
        _plannerFieldGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        for (int row = 0; row < 4; row++)
        {
            _plannerFieldGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));
        }

        _plannerActionGrid = new TableLayoutPanel
        {
            Name = "plannerActionGrid",
            ColumnCount = 2,
            RowCount = 4,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(4, 3, 2, 3),
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        _plannerActionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        _plannerActionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        _plannerActionGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 27f));
        _plannerActionGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));
        _plannerActionGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));
        _plannerActionGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 23f));

        _plannerControlBlock = new TableLayoutPanel
        {
            Name = "plannerControlBlock",
            BackColor = OpaqueBodySurfaceColor,
            ColumnCount = 3,
            RowCount = 1,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        _plannerControlBlock.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260f));
        _plannerControlBlock.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340f));
        _plannerControlBlock.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        _plannerControlBlock.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        _plannerControlBlock.SuspendLayout();
        _plannerFieldGrid.SuspendLayout();
        _plannerActionGrid.SuspendLayout();
        _plannerControlBlock.Controls.Add(_plannerFieldGrid, 0, 0);
        _plannerControlBlock.Controls.Add(_plannerActionGrid, 1, 0);

        Control[] labels = [lblName, lblAT, lblOrigin, lblAlignment];
        Control[] inputs = [_nameInputShell!, atDropDown, originDropDown, alignmentDropDown];
        for (int row = 0; row < labels.Length; row++)
        {
            labels[row].Dock = DockStyle.Fill;
            labels[row].Margin = new Padding(2, 1, 3, 1);
            inputs[row].Dock = DockStyle.Fill;
            inputs[row].Margin = new Padding(2, 2, 2, 2);
            AttachHeaderControl(_plannerFieldGrid, labels[row], 0, row);
            AttachHeaderControl(_plannerFieldGrid, inputs[row], 1, row);
        }

        plannerModeHost.Dock = DockStyle.Fill;
        plannerModeHost.Margin = new Padding(1, 1, 1, 1);
        AttachHeaderControl(_plannerActionGrid, plannerModeHost, 0, 0, 2);
        setsEx.Visible = true;
        setsEx.Text = "Active Sets";
        setsEx.Click += (_, _) => FloatSets(true);
        AttachHeaderControl(_plannerActionGrid, setsEx, 0, 1);
        totalsEx.Margin = new Padding(3, 2, 2, 2);
        AttachHeaderControl(_plannerActionGrid, totalsEx, 1, 1);
        slotLevelsEx.Visible = true;
        slotLevelsEx.AccessibleName = "Slot levels";
        slotLevelsEx.Click += (_, _) => CommitSlotLevelPreference(slotLevelsEx.ToggleState == MidsVectorButton.States.ToggledOn);
        AttachHeaderControl(_plannerActionGrid, slotLevelsEx, 0, 2);
        slotInfoEx.Visible = true;
        tTip.SetToolTip(slotInfoEx, "Switch between slots remaining and slots placed");
        slotInfoEx.Click += (_, _) => CommitSlotCountPreference(slotInfoEx.ToggleState == MidsVectorButton.States.ToggledOff);
        AttachHeaderControl(_plannerActionGrid, slotInfoEx, 1, 2);

        footerTotalSlotsLabel.AutoSize = false;
        footerTotalSlotsLabel.Dock = DockStyle.Fill;
        footerTotalSlotsLabel.Margin = Padding.Empty;
        footerTotalSlotsLabel.TextAlign = ContentAlignment.MiddleCenter;
        AttachHeaderControl(_plannerActionGrid, footerTotalSlotsLabel, 0, 3, 2);

        _plannerFieldGrid.ResumeLayout(performLayout: false);
        _plannerActionGrid.ResumeLayout(performLayout: false);
        _plannerControlBlock.ResumeLayout(performLayout: false);
        _plannerSummaryStrip.ResumeLayout(performLayout: false);

        WinFormsBuffering.Enable(_plannerSummaryStrip);
        WinFormsBuffering.Enable(_plannerControlBlock);
        WinFormsBuffering.Enable(_plannerFieldGrid);
        WinFormsBuffering.Enable(_plannerActionGrid);
    }

    private float ApplyPlannerChromeMetrics(float scale)
    {
        if (_plannerSummaryStrip is null)
        {
            return PlannerSummaryHeight;
        }

        float effectiveScale = Math.Max(1f, scale);
        for (int column = 1; column < _plannerSummaryStrip.ColumnStyles.Count; column++)
        {
            float width = column switch { 1 => 100f, 2 => PlannerCombatContextWidth, _ => 105f };
            _plannerSummaryStrip.ColumnStyles[column].Width = ScaleLayoutValue(width, effectiveScale);
        }

        return ScaleLayoutValue(PlannerSummaryHeight, effectiveScale);
    }

    private void ApplyPlannerControlWidths(float uiScale, float leftWidth)
    {
        if (_plannerControlBlock is null) return;
        float fitScale = Math.Min(Math.Max(1f, uiScale), Math.Max(0.9f, (leftWidth - 12f) / 600f));
        _plannerControlBlock.ColumnStyles[0].Width = ScaleLayoutValue(260f, fitScale);
        _plannerControlBlock.ColumnStyles[1].Width = ScaleLayoutValue(340f, fitScale);
        _plannerFieldGrid!.ColumnStyles[0].Width = ScaleLayoutValue(PlannerFieldLabelWidth, fitScale);
    }

    private void CommitRecipePopupPreference(bool enabled)
    {
        if (MidsContext.Config is not { } config) return;
        bool previous = config.PopupRecipes;
        config.PopupRecipes = enabled;
        PersistMenuPreference(() => config.PopupRecipes = previous);
        recipeEx.ToggleState = enabled ? MidsVectorButton.States.ToggledOn : MidsVectorButton.States.ToggledOff;
    }

    private void CommitSlotCountPreference(bool showLeft)
    {
        if (MidsContext.Config is not { } config) return;
        bool previous = config.ShowSlotsRemaining;
        config.ShowSlotsRemaining = showLeft;
        PersistMenuPreference(() => config.ShowSlotsRemaining = previous);
        slotInfoEx.ToggleState = showLeft ? MidsVectorButton.States.ToggledOff : MidsVectorButton.States.ToggledOn;
        slotInfoEx.AccessibleName = showLeft ? slotInfoEx.ToggleText.ToggledOff : slotInfoEx.ToggleText.ToggledOn;
    }

    private void UpdateSlotBudgetPresentation()
    {
        int budget = MidsContext.Character is null ? 0 : Build.PurchasedSlotsAvailable;
        int placed = MidsContext.Character?.CurrentBuild?.BoughtSlotsPlaced ?? 0;
        int left = budget - placed;
        slotInfoEx.ToggleText.ToggledOff = left switch
        {
            0 => "No slots to go",
            1 => "1 slot to go",
            > 1 => $"{left} slots to go",
            -1 => "1 slot over",
            _ => $"{-left} slots over"
        };
        slotInfoEx.ToggleText.ToggledOn = placed == 1 ? "1 slot placed" : $"{placed} slots placed";
        slotInfoEx.ToggleState = MidsContext.Config?.ShowSlotsRemaining == false
            ? MidsVectorButton.States.ToggledOn
            : MidsVectorButton.States.ToggledOff;
        footerTotalSlotsLabel.Text = $"{placed} of {budget} assignable slots placed";
        slotInfoEx.AccessibleName = MidsContext.Config?.ShowSlotsRemaining == false
            ? slotInfoEx.ToggleText.ToggledOn
            : slotInfoEx.ToggleText.ToggledOff;
        slotInfoEx.Invalidate();
        footerTotalSlotsLabel.ForeColor = left < 0
            ? (ThemeManager.CurrentTheme?.Footer ?? ThemeManager.DesignTime.Footer!).SlotsOverLimitText
            : (ThemeManager.CurrentTheme?.Footer ?? ThemeManager.DesignTime.Footer!).TotalSlotsText;
    }
}
