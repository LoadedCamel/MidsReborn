using ProtoBuf;

namespace MidsReborn.Data;

public enum GrantLevelBasis
{
    Unknown = 0,
    CharacterLevel = 1,
    LevelsSincePowerAcquired = 2
}

[ProtoContract]
public sealed class PackageProvenance
{
    [ProtoMember(1)]
    public string SourcePath { get; set; } = string.Empty;

    [ProtoMember(2)]
    public string SourceHash { get; set; } = string.Empty;

    [ProtoMember(3)]
    public string SourceField { get; set; } = string.Empty;

    [ProtoMember(4)]
    public string SemanticReference { get; set; } = string.Empty;

    [ProtoMember(5)]
    public string Reason { get; set; } = string.Empty;

    [ProtoMember(6)]
    public bool TemporaryFallback { get; set; }
}

[ProtoContract]
public sealed class CharacterLevelProgression
{
    [ProtoMember(1)]
    public int Level { get; set; }

    [ProtoMember(2)]
    public int PowerPicks { get; set; }

    [ProtoMember(3)]
    public int EnhancementSlotPicks { get; set; }

    [ProtoMember(4)]
    public int PoolPowerSetUnlocks { get; set; }

    [ProtoMember(5)]
    public int EpicPowerSetUnlocks { get; set; }
}

[ProtoContract]
public sealed class PowerOwnedProgression
{
    [ProtoMember(1)]
    public int Level { get; set; }

    [ProtoMember(2)]
    public int FreeEnhancementSlotsOnPower { get; set; }
}

[ProtoContract]
public sealed class FixedPowerSlotGrant
{
    [ProtoMember(1)]
    public string RuleKey { get; set; } = string.Empty;

    [ProtoMember(2)]
    public string TargetPowerKey { get; set; } = string.Empty;

    [ProtoMember(3)]
    public GrantLevelBasis LevelBasis { get; set; }

    [ProtoMember(4)]
    public List<int> GrantLevels { get; set; } = [];

    [ProtoMember(5)]
    public PackageProvenance Provenance { get; set; } = new();
}

[ProtoContract]
public sealed class ProviderProgressionSection
{
    [ProtoMember(1)]
    public List<CharacterLevelProgression> CharacterLevels { get; set; } = [];

    [ProtoMember(2)]
    public List<PowerOwnedProgression> PowerOwnedLevels { get; set; } = [];

    [ProtoMember(3)]
    public List<FixedPowerSlotGrant> FixedPowerSlotGrants { get; set; } = [];

    public void Canonicalize()
    {
        CharacterLevels = CharacterLevels.OrderBy(row => row.Level).ToList();
        PowerOwnedLevels = PowerOwnedLevels.OrderBy(row => row.Level).ToList();
        FixedPowerSlotGrants = FixedPowerSlotGrants
            .OrderBy(grant => grant.RuleKey, DataKeyComparer.Instance)
            .ToList();
        foreach (var grant in FixedPowerSlotGrants)
        {
            grant.RuleKey = DataKey.Parse(grant.RuleKey).Value;
            grant.TargetPowerKey = DataKey.Parse(grant.TargetPowerKey).Value;
            grant.GrantLevels = grant.GrantLevels.OrderBy(level => level).ToList();
        }
    }
}
