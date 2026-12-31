namespace Mids_Reborn.Core.BuildFile.DataModels;

/// <summary>
/// Persisted user-selected planner control state. Derived payload powers are
/// deliberately excluded from the build-file contract and are re-resolved.
/// </summary>
public sealed class PlannerControlStateData
{
    public string PowerKey { get; set; } = string.Empty;
    public string PowerName { get; set; } = string.Empty;
    public bool StatInclude { get; set; }
    public int VariableValue { get; set; }
}
