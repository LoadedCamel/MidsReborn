using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Theming;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

public partial class frmData : Form
{
    protected override void WndProc(ref Message message)
    {
        if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
    }

    private readonly Action _onClosing;
    public frmData(Action onClosing)
    {
        _onClosing = onClosing;
        InitializeComponent();
        Name = nameof(frmData);
        Icon = Resources.MRB_Icon_Concept;
        HandleCreated += (_, _) => WinApi.SetDarkMode(Handle, true);
        FormClosed += (_, _) => { StoreLocation(); _onClosing(); };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        ThemeManager.ThemeChanged += ApplyTheme;
        ApplyTheme();
    }

    private void ApplyTheme() => ThemeManager.ApplyToolColors(this);

    private void ShowReferencePage()
    {
        for (var i = 0; i < referencePages.Length; i++)
            referencePages[i].Visible = i == referenceViews.SelectedIndex;
    }

    public void SetLocation()
    {
        var saved = MainModule.MidsController.SzFrmData;
        var area = Screen.FromControl(this).WorkingArea;
        var size = saved.Width > 0 ? saved.Size : Size;
        size = new Size(Math.Min(area.Width, Math.Max(MinimumSize.Width, size.Width)),
            Math.Min(area.Height, Math.Max(MinimumSize.Height, size.Height)));
        var x = saved.Width > 0 ? saved.X : area.Left + (area.Width - size.Width) / 2;
        var y = saved.Height > 0 ? saved.Y : area.Top + (area.Height - size.Height) / 2;
        Bounds = new Rectangle(new Point(Math.Clamp(x, area.Left, area.Right - size.Width),
            Math.Clamp(y, area.Top, area.Bottom - size.Height)), size);
    }

    private void StoreLocation()
    {
        if (MainModule.MidsController.IsAppInitialized && WindowState == FormWindowState.Normal)
            MainModule.MidsController.SzFrmData = Bounds;
    }

    public void UpdateData(int powerID)
    {
        referenceOverview.Rows.Clear();
        referenceTechnical.Rows.Clear();
        referenceEffects.Rows.Clear();
        effectProperties.Rows.Clear();
        referenceBuildContext.Text = ThemeManager.ToolBuildContext();
        effectDetails.Clear();
        powerDescription.Clear();
        var powers = DatabaseAPI.Database.Power;
        if (powerID < 0 || powerID >= powers.Length || powers[powerID] == null)
        {
            selectionHeading.Text = "No power selected";
            selectionContext.Text = "Choose a power in the main Data View.";
            return;
        }
        var power = powers[powerID];
        selectionHeading.Text = power.DisplayName;
        var description = string.IsNullOrWhiteSpace(power.DescLong) ? power.DescShort : power.DescLong;
        powerDescription.Text = System.Text.RegularExpressions.Regex.Replace(System.Net.WebUtility.HtmlDecode(description), "<[^>]+>", "") +
            "\n\nHow to read this view\n\nThis window shows imported base power information. Use Data View for results with your build and declared scenario.\n\nTechnical metadata is available on the Technical tab.";
        selectionContext.Text = $"{power.GetPowerSet()?.DisplayName} • {power.PowerType} • Imported base reference";
        selectionContext.Tag = power.PowerType;
        void Attribute(string label, object? value) => referenceOverview.Rows.Add(label, value?.ToString() ?? "—");
        Attribute("Power type", power.PowerType);
        Attribute("Accuracy", power.Accuracy);
        Attribute("Activation interval (s)", power.ActivatePeriod);
        Attribute("Arc (degrees)", power.Arc);
        Attribute("Attack types", power.AttackTypes);
        Attribute("Cast time (s)", power.CastTime);
        Attribute("Area", power.EffectArea);
        Attribute("Endurance cost", power.EndCost);
        Attribute("Auto hit", power.EntitiesAutoHit);
        Attribute("Interrupt time (s)", power.InterruptTime);
        Attribute("Available level", power.Level);
        Attribute("Maximum targets", power.MaxTargets);
        Attribute("Radius (ft)", power.Radius);
        Attribute("Range (ft)", power.Range);
        Attribute("Recharge time (s)", power.RechargeTime);
        Attribute("Affected entities", power.EntitiesAffected);
        Attribute("Requires line of sight", power.TargetLoS);
        void Metadata(string label, object? value) => referenceTechnical.Rows.Add(label, value?.ToString() ?? "—");
        Metadata("Source power", power.FullName);
        Metadata("Notify AI", power.AIReport);
        Metadata("Variable enabled", power.VariableEnabled);
        Metadata("Variable", power.VariableName);
        Metadata("Variable bounds", $"{power.VariableMin} – {power.VariableMax}");
        Metadata("Linked powers", string.Join(", ", power.UIDSubPower ?? []));
        if (power is Power imported)
        {
            Metadata("Stable key", imported.StableKey);
            Metadata("Target requirements", imported.OmniTargetRequiresRaw);
            Metadata("Required modes", string.Join(", ", imported.OmniRequiredModesRaw));
            Metadata("Disallowed modes", string.Join(", ", imported.OmniDisallowedModesRaw));
            Metadata("Suspended modes", string.Join(", ", imported.OmniSuspendedModesRaw));
        }
        // Keep the database template immutable while the existing formatter assigns its owner.
        var reference = new Power(power);
        foreach (var effect in reference.Effects)
        {
            effect.SetPower(reference);
            var magnitude = string.IsNullOrWhiteSpace(effect.MagnitudeExpression)
                ? effect.Mag.ToString("0.###") : "Expression";
            var index = referenceEffects.Rows.Add(effect.ToWho, effect.EffectType, magnitude, effect.Duration.ToString("0.###") + " s");
            referenceEffects.Rows[index].Tag =
                $"{effect.BuildEffectString()}\n\nSource: {power.FullName}\nRecipient: {effect.ToWho}\nApplicability: {effect.PvMode}" +
                $"\n\nMagnitude expression: {effect.MagnitudeExpression}\nRequirements: {effect.ConditionIdentity}" +
                "\n\nThis is an imported reference. Use the build Data View for effective contributions.";
        }
        ShowEffectDetails();
    }

    private void ShowEffectDetails()
    {
        effectProperties.Rows.Clear();
        var heading = effectProperties.Parent?.Controls.Find("toolSectionHeading", true).OfType<Label>().FirstOrDefault();
        if (heading != null) heading.Text = "Selected effect";
        if (referenceEffects.SelectedRows.Count > 0)
        {
            var row = referenceEffects.SelectedRows[0];
            if (heading != null) heading.Text = row.Cells[1].Value?.ToString() ?? "Selected effect";
            effectProperties.Rows.Add("Recipient", row.Cells[0].Value);
            effectProperties.Rows.Add("Source", selectionHeading.Text);
            effectProperties.Rows.Add("Activation", selectionContext.Tag);
        }
        effectDetails.Text = referenceEffects.SelectedRows.Count > 0
            ? referenceEffects.SelectedRows[0].Tag as string ?? "" : "Select an imported effect to inspect its source and conditions.";
    }
}
