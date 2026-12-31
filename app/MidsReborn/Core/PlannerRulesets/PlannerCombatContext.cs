namespace Mids_Reborn.Core.PlannerRulesets;

public sealed class PlannerCombatContext
{
    public static PlannerCombatContext Default { get; } = new();

    public int SelectedEnemyRelativeLevel { get; init; }
    public int EffectiveEnemyRelativeLevel { get; init; }
    public int LevelShiftRules { get; init; }
    public int AlphaLevelShift { get; init; }
    public int LoreLevelShift { get; init; }
    public int DestinyLevelShift { get; init; }
    public int AppliedLevelShift { get; init; }
    public float ToHitScale { get; init; } = 0.75f;
    public float AccuracyScale { get; init; } = 1f;
    public float MagnitudeScale { get; init; } = 1f;
    public float DurationScale { get; init; } = 1f;
    public float BeginnerToHitModifier { get; init; }
    public int TeamSize { get; init; } = 1;
    public string ProfileId { get; init; } = string.Empty;
}
