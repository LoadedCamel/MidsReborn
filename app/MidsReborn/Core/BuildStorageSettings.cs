namespace Mids_Reborn.Core;

public sealed class BuildStorageSettings
{
    public bool AutomaticBackupsEnabled { get; set; } = true;

    public int BackupRetentionCount { get; set; } = 10;

    public bool WarnOnMissingOrInvalidEnhancementsOnLoad { get; set; } = true;

    public void Normalize()
    {
        BackupRetentionCount = Math.Clamp(BackupRetentionCount, 1, 100);
    }

    public BuildStorageSettings Clone() => new()
    {
        AutomaticBackupsEnabled = AutomaticBackupsEnabled,
        BackupRetentionCount = Math.Clamp(BackupRetentionCount, 1, 100),
        WarnOnMissingOrInvalidEnhancementsOnLoad = WarnOnMissingOrInvalidEnhancementsOnLoad
    };
}
