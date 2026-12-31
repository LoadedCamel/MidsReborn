namespace Mids_Reborn.Core.BuildFile.DataModels;

public sealed class ProviderAliasUsageData
{
    public string SourceKey { get; set; } = string.Empty;

    public string TargetKey { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;
}
