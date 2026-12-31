using Mids_Reborn.UI.Theming;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms;

public partial class frmBuildSalvageHud : Form
{
    private readonly MainWindow2 _myParent;
    private bool _executeOnCloseUpdates = true;
    private Point dragOrigin;

    public frmBuildSalvageHud(MainWindow2 parent)
    {
        _myParent = parent;
        InitializeComponent();
        Icon = Resources.MRB_Icon_Concept;
        TopMost = true;
        ThemeManager.ThemeChanged += UpdateColorTheme;
        HandleCreated += (_, _) => ThemeManager.ApplyToolWindowBorder(this);
        Load += (_, _) =>
        {
            RecalcSalvage();
        };
        FormClosed += (_, _) => { if (_executeOnCloseUpdates) _myParent.FloatBuildSalvageHud(false); };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        UpdateColorTheme();
        UpdateEnhObtained();
    }

    public void RecalcSalvage() => UpdateEnhObtained();
    public void UpdateEnhObtained()
    {
        var progress = BuildSalvageSummary.GetFinishedProgress();
        var percent = progress.Total == 0 ? 0 : (int)Math.Round(100d * progress.Obtained / progress.Total);
        lblEnhObtained.Text = "Finished enhancements obtained:";
        obtainedCount.Text = $"{progress.Obtained} / {progress.Total}";
        remaining.Text = (progress.Total - progress.Obtained).ToString();
        obtainedProgress.Value = Math.Clamp(percent, 0, 100);
        percentage.Text = $"{percent}%";
    }

    public void UpdateColorTheme()
    {
        var theme = ThemeManager.CurrentTheme?.DataView ?? ThemeManager.DesignTime.DataView;
        BackColor = theme.Background;
        ForeColor = Color.WhiteSmoke;
        foreach (Control child in Controls) ThemeManager.ApplyToolColors(child);
        obtainedProgress.Colors.BackColor = theme.Background;
        obtainedProgress.Colors.BarStartColor = Color.YellowGreen;
        obtainedProgress.Colors.BarEndColor = Color.ForestGreen;
        obtainedProgress.Colors.BorderColor = theme.HeaderBottom;
        ThemeManager.ApplyToolWindowBorder(this);
        Invalidate(true);
    }

    public void SetOnCloseUpdatesExecution(bool value) => _executeOnCloseUpdates = value;
}
