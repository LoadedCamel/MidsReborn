using System.ComponentModel;
using System.Diagnostics;
using Mids_Reborn.Core;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Forms.Controls;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems;

public partial class frmCalcOpt : Form, IDatabaseSessionConsumer
{
    private const int ImplementedDragDropScenarioCount = 15;
    private readonly MainWindow2? myParent;
    private readonly string[][] scenActs;
    private readonly string[] scenarioExample;

    [EditorBrowsable(EditorBrowsableState.Never)]
    public frmCalcOpt()
    {
        InitializeComponent();
        scenarioExample = new string[ImplementedDragDropScenarioCount];
        scenActs = new string[ImplementedDragDropScenarioCount][];
        Name = nameof(frmCalcOpt);
        Icon = Resources.MRB_Icon_Concept;
    }

    public frmCalcOpt(ref MainWindow2 iParent)
    {
        InitializeComponent();
        scenarioExample = new string[ImplementedDragDropScenarioCount];
        scenActs = new string[ImplementedDragDropScenarioCount][];
        Name = nameof(frmCalcOpt);
        Icon = Resources.MRB_Icon_Concept;
        myParent = iParent;
        ApplyApprovedSettingsShell();
        DatabaseSessionConsumerRegistry.Register(this);
    }

    public void SuspendDatabaseSessionUi()
    {
        // Database actions live in Database Manager. Settings stays open while a
        // package switch is prepared by the shared session coordinator.
    }

    public void ApplyDatabaseSession(DatabaseSession session)
    {
        if (_databaseStatus != null)
        {
            _databaseStatus.Text = DescribeCurrentDatabaseCompact();
            _settingsToolTip.SetToolTip(_databaseStatus, DescribeCurrentDatabase());
            ApplyShellTheme();
        }
    }

    private void btnCancel_Click(object? sender, EventArgs e)
    {
        DialogResult = DialogResult.Cancel;
        Hide();
    }

    private void btnOK_Click(object? sender, EventArgs e)
    {
        if (!CommitDraft())
        {
            return;
        }

        DialogResult = DialogResult.OK;
        Hide();
    }

    private void MovePrior(string priorPath, string currentPath)
    {
        Debug.WriteLine($"Prev: {priorPath}\nCurrent: {currentPath}");
        if (string.Equals(currentPath, priorPath, StringComparison.OrdinalIgnoreCase) ||
            !Directory.Exists(priorPath) ||
            !Directory.EnumerateFileSystemEntries(priorPath, "*.*", SearchOption.AllDirectories).Any())
        {
            return;
        }

        if (MessageBox.Show(
                "Do you want to copy your builds to the new location?",
                "Builds Path Change Detected",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        using var mover = new FileMover(priorPath, currentPath);
        if (mover.ShowDialog(this) != DialogResult.Yes)
        {
            MessageBox.Show(
                "Some builds could not be copied. Your original files remain in the previous folder.",
                "Copy Completed With Exceptions",
                MessageBoxButtons.OK,
                MessageBoxIcon.Exclamation);
            return;
        }

        MessageBox.Show(
            "All builds have been copied to the new location.",
            "Copy Complete",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void SetupScenarios()
    {
        scenarioExample[0] = "Swap a travel power with a power taken at level 2.";
        scenActs[0] =
        [
            "Show dialog", "Cancel", "Move/swap power to its lowest possible level",
            "Allow power to be moved anyway (mark as invalid)"
        ];
        scenarioExample[1] = "Move a Primary power from level 35 into the level 44 slot of a character with 4 epic powers.";
        scenActs[1] = ["Show dialog", "Cancel", "Move to the last power that isn't at its min level"];
        scenarioExample[2] = "Power taken at level 2 with two level 3 slots is swapped with level 4, where there is a power with one slot.";
        scenActs[2] =
        [
            "Show dialog", "Cancel", "Remove slots", "Mark invalid slots",
            "Swap slot levels if valid; remove invalid ones",
            "Swap slot levels if valid; mark invalid ones", "Rearrange all slots in build"
        ];
        scenarioExample[3] = "A 6-slotted power taken at level 41 is moved to level 49. Impossible or invalid slots use the configured follow-up rule.";
        scenActs[3] = ["Show dialog", "Cancel", "Remove impossible slots", "Allow anyway (Mark slots as invalid)"];
        scenarioExample[4] = "Power taken at level 4 is swapped with power taken at level 14, which is a travel power.";
        scenActs[4] = ["Show dialog", "Cancel", "Overwrite rather than swap", "Allow power to be swapped anyway (mark as invalid)"];
        scenarioExample[5] = "Power taken at level 8 is swapped with power taken at level 2, when the level 2 power has level 3 slots.";
        scenActs[5] =
        [
            "Show dialog", "Cancel", "Remove slots", "Mark invalid slots",
            "Swap slot levels if valid; remove invalid ones",
            "Swap slot levels if valid; mark invalid ones", "Rearrange all slots in build"
        ];
        scenarioExample[6] = "Pool power taken at level 49 is swapped with a 6-slotted power at level 41. Impossible or invalid slots use the configured follow-up rule.";
        scenActs[6] = ["Show dialog", "Cancel", "Remove impossible slots", "Allow anyway (Mark slots as invalid)"];
        scenarioExample[7] = "Power taken at level 4 is moved to level 8 when the power taken at level 6 is a pool power.";
        scenActs[7] =
        [
            "Show dialog", "Cancel", "Shift other powers around it",
            "Overwrite it; leave previous power slot empty", "Allow anyway (mark as invalid)"
        ];
        scenarioExample[8] = "Power taken at level 8 has level 9 slots, and a power is moved from level 12 to level 6, shifting the earlier power upward.";
        scenActs[8] =
        [
            "Show dialog", "Cancel", "Remove slots", "Mark invalid slots",
            "Swap slot levels if valid; remove invalid ones",
            "Swap slot levels if valid; mark invalid ones", "Rearrange all slots in build"
        ];
        scenarioExample[9] = "Power taken at level 47 has 6 slots, and a power is moved from level 49 to level 44, shifting it to level 49.";
        scenActs[9] = ["Show dialog", "Cancel", "Remove impossible slots", "Allow anyway (Mark slots as invalid)"];
        scenarioExample[10] = "Power taken at level 8 is moved to 14, and the level 10 slot is blank.";
        scenActs[10] = ["Show dialog", "Cancel", "Fill empty slot; don't move powers unnecessarily", "Shift empty slot as if it were a power"];
        scenarioExample[11] = "A power placed at its minimum level is being shifted up.";
        scenActs[11] = ["Show dialog", "Cancel", "Shift it along with the other powers", "Shift other powers around it"];
        scenarioExample[12] = "The destination is a level-locked power while other powers are being shifted around level-locked entries.";
        scenActs[12] =
        [
            "Show dialog", "Cancel", "Unlock and shift all level-locked powers",
            "Shift destination power to the first valid and empty slot", "Swap instead of move"
        ];
        scenarioExample[13] = "Click and drag a level 21 slot from a level 20 power to a level 44 power.";
        scenActs[13] = ["Show dialog", "Cancel", "Allow swap anyway (mark as invalid)"];
        scenarioExample[14] = "Click and drag a slot from a level 44 power to a level 20 power in place of a level 21 slot.";
        scenActs[14] = ["Show dialog", "Cancel", "Allow swap anyway (mark as invalid)"];
    }
}
