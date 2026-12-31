using ProtoBuf;

namespace MidsReborn.Data;

/// <summary>
/// Describes the deliberately limited combat context used by the static build planner.
/// This is a Mids planner contract, not a copy of a provider's server combat tables.
/// </summary>
[ProtoContract]
public sealed class StaticPlannerProfile
{
    public const string SupportedProfileId = "mids-static-relative-to-hit-v1";
    public const string ProvenanceUri = "mids://planner/static-relative-to-hit-v1";

    [ProtoMember(1)] public string ProfileId { get; set; } = string.Empty;
    [ProtoMember(2)] public int MinimumEnemyRelativeLevel { get; set; }
    [ProtoMember(3)] public int MaximumEnemyRelativeLevel { get; set; }
    [ProtoMember(4)] public List<RelativeLevelToHitPoint> RelativeLevelToHitCurve { get; set; } = [];
    [ProtoMember(5)] public bool AppliesTargetAccuracyScaling { get; set; }
    [ProtoMember(6)] public bool AppliesTargetMagnitudeScaling { get; set; }
    [ProtoMember(7)] public bool AppliesTargetDurationScaling { get; set; }
    [ProtoMember(8)] public bool AppliesTeamSizeCombatBands { get; set; }
    [ProtoMember(9)] public PackageProvenance Provenance { get; set; } = new();

    public void Canonicalize()
    {
        ProfileId = ProfileId.Trim();
        RelativeLevelToHitCurve = RelativeLevelToHitCurve
            .OrderBy(point => point.RelativeLevel)
            .ToList();
    }

    public bool TryGetBaseToHit(int relativeLevel, out double baseToHit)
    {
        var point = RelativeLevelToHitCurve.FirstOrDefault(candidate => candidate.RelativeLevel == relativeLevel);
        if (point is null)
        {
            baseToHit = 0;
            return false;
        }

        baseToHit = point.BaseToHit;
        return true;
    }

    public static StaticPlannerProfile CreateMidsDefault() => new()
    {
        ProfileId = SupportedProfileId,
        MinimumEnemyRelativeLevel = -4,
        MaximumEnemyRelativeLevel = 7,
        RelativeLevelToHitCurve =
        [
            new() { RelativeLevel = -4, BaseToHit = 0.95 },
            new() { RelativeLevel = -3, BaseToHit = 0.90 },
            new() { RelativeLevel = -2, BaseToHit = 0.85 },
            new() { RelativeLevel = -1, BaseToHit = 0.80 },
            new() { RelativeLevel = 0, BaseToHit = 0.75 },
            new() { RelativeLevel = 1, BaseToHit = 0.65 },
            new() { RelativeLevel = 2, BaseToHit = 0.56 },
            new() { RelativeLevel = 3, BaseToHit = 0.48 },
            new() { RelativeLevel = 4, BaseToHit = 0.39 },
            new() { RelativeLevel = 5, BaseToHit = 0.30 },
            new() { RelativeLevel = 6, BaseToHit = 0.20 },
            new() { RelativeLevel = 7, BaseToHit = 0.08 }
        ],
        AppliesTargetAccuracyScaling = false,
        AppliesTargetMagnitudeScaling = false,
        AppliesTargetDurationScaling = false,
        AppliesTeamSizeCombatBands = false,
        Provenance = new PackageProvenance
        {
            SourcePath = ProvenanceUri,
            SemanticReference = SupportedProfileId,
            Reason = "Mids static enemy-relative-level to-hit curve; target and team-size combat simulation is intentionally excluded."
        }
    };
}

[ProtoContract]
public sealed class RelativeLevelToHitPoint
{
    [ProtoMember(1)] public int RelativeLevel { get; set; }
    [ProtoMember(2)] public double BaseToHit { get; set; }
}
