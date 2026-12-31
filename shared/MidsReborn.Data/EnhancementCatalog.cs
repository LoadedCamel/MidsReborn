using System.ComponentModel;
using ProtoBuf;

namespace MidsReborn.Data;

public enum EnhancementRuntimeKind
{
    None = 0,
    Normal = 1,
    Invention = 2,
    SpecialOrigin = 3,
    Set = 4
}

public enum EnhancementAttribute
{
    None = 0,
    Accuracy = 1,
    Damage = 2,
    Defense = 3,
    EnduranceDiscount = 4,
    Endurance = 5,
    SpeedFlying = 6,
    Heal = 7,
    HitPoints = 8,
    Interrupt = 9,
    JumpHeight = 10,
    SpeedJumping = 11,
    Mez = 12,
    Range = 13,
    RechargeTime = 14,
    XRechargeTime = 15,
    Recovery = 16,
    Regeneration = 17,
    Resistance = 18,
    SpeedRunning = 19,
    ToHit = 20,
    Slow = 21,
    Absorb = 22
}

public enum EnhancementSchedule
{
    None = -1,
    A = 0,
    B = 1,
    C = 2,
    D = 3,
    Multiple = 4
}

public enum EnhancementBuffMode
{
    Any = 0,
    BuffOnly = 1,
    DebuffOnly = 2
}

public enum EnhancementMutexKind
{
    None = 0,
    Stealth = 1,
    ArchetypeA = 2,
    ArchetypeB = 3,
    ArchetypeC = 4,
    ArchetypeD = 5,
    ArchetypeE = 6,
    ArchetypeF = 7
}

public enum EnhancementBonusPvMode
{
    Any = 0,
    PvE = 1,
    PvP = 2
}

[ProtoContract]
public sealed class EnhancementCatalogSection
{
    public const int CurrentContractVersion = 1;

    [ProtoMember(1)] public int ContractVersion { get; set; } = CurrentContractVersion;
    [ProtoMember(2)] public List<EnhancementClassContract> Classes { get; set; } = [];
    [ProtoMember(3)] public List<EnhancementSetTypeContract> SetTypes { get; set; } = [];
    [ProtoMember(4)] public List<EnhancementContract> Enhancements { get; set; } = [];
    [ProtoMember(5)] public List<EnhancementSetContract> Sets { get; set; } = [];
    [ProtoMember(6)] public List<ClassicEnhancementVariantGroup> ClassicVariantGroups { get; set; } = [];

    public int RecordCount => Classes.Count + SetTypes.Count + Enhancements.Count + Sets.Count + ClassicVariantGroups.Count;

    public void Canonicalize()
    {
        foreach (var item in Classes) item.Canonicalize();
        foreach (var item in SetTypes) item.Canonicalize();
        foreach (var item in Enhancements) item.Canonicalize();
        foreach (var item in Sets) item.Canonicalize();
        foreach (var item in ClassicVariantGroups) item.Canonicalize();
        Classes = Classes.OrderBy(item => item.Order).ThenBy(item => item.Key, DataKeyComparer.Instance).ToList();
        SetTypes = SetTypes.OrderBy(item => item.Order).ThenBy(item => item.Key, DataKeyComparer.Instance).ToList();
        Enhancements = Enhancements.OrderBy(item => item.Key, DataKeyComparer.Instance).ToList();
        Sets = Sets.OrderBy(item => item.Key, DataKeyComparer.Instance).ToList();
        ClassicVariantGroups = ClassicVariantGroups.OrderBy(item => item.CanonicalEnhancementKey, DataKeyComparer.Instance).ToList();
    }
}

[ProtoContract]
public sealed class EnhancementClassContract
{
    [ProtoMember(1)] public string Key { get; set; } = string.Empty;
    [ProtoMember(2)] public string InternalName { get; set; } = string.Empty;
    [ProtoMember(3)] public string DisplayName { get; set; } = string.Empty;
    [ProtoMember(4)] public string ShortName { get; set; } = string.Empty;
    [ProtoMember(5)] public string Description { get; set; } = string.Empty;
    [ProtoMember(6)] public int Order { get; set; }
    [ProtoMember(7)] public List<string> Aliases { get; set; } = [];
    [ProtoMember(8)] public List<EnhancementAttribute> Attributes { get; set; } = [];
    [ProtoMember(9)] public PackageProvenance Provenance { get; set; } = new();

    public void Canonicalize()
    {
        Key = DataKey.Parse(Key).Value;
        Aliases = Aliases.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        Attributes = Attributes.Distinct().Order().ToList();
    }
}

[ProtoContract]
public sealed class EnhancementSetTypeContract
{
    [ProtoMember(1)] public string Key { get; set; } = string.Empty;
    [ProtoMember(2)] public string Name { get; set; } = string.Empty;
    [ProtoMember(3)] public string ShortName { get; set; } = string.Empty;
    [ProtoMember(4)] public string Description { get; set; } = string.Empty;
    [ProtoMember(5)] public int Order { get; set; }
    [ProtoMember(6)] public List<string> Aliases { get; set; } = [];
    [ProtoMember(7)] public List<string> ClassKeys { get; set; } = [];
    [ProtoMember(8)] public PackageProvenance Provenance { get; set; } = new();

    public void Canonicalize()
    {
        Key = DataKey.Parse(Key).Value;
        Aliases = Aliases.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        ClassKeys = ClassKeys.Select(value => DataKey.Parse(value).Value).Distinct(DataKeyComparer.Instance).Order(DataKeyComparer.Instance).ToList();
    }
}

[ProtoContract]
public sealed class EnhancementEffectContract
{
    [ProtoMember(1)] public EnhancementAttribute Attribute { get; set; }
    [ProtoMember(2)] public int SubAttribute { get; set; } = -1;
    // Schedule A is numeric zero. Tell protobuf-net that the semantic default is None (-1),
    // otherwise it omits A from the package and the property initializer restores it as None.
    [ProtoMember(3), DefaultValue(EnhancementSchedule.None)]
    public EnhancementSchedule Schedule { get; set; } = EnhancementSchedule.None;
    [ProtoMember(4)] public double Multiplier { get; set; } = 1d;
    [ProtoMember(5)] public EnhancementBuffMode BuffMode { get; set; }
    [ProtoMember(6)] public string SourceTag { get; set; } = string.Empty;
    [ProtoMember(7)] public PackageProvenance Provenance { get; set; } = new();
}

[ProtoContract]
public sealed class EnhancementContract
{
    [ProtoMember(1)] public string Key { get; set; } = string.Empty;
    [ProtoMember(2)] public string Uid { get; set; } = string.Empty;
    [ProtoMember(3)] public string Name { get; set; } = string.Empty;
    [ProtoMember(4)] public string ShortName { get; set; } = string.Empty;
    [ProtoMember(5)] public string Description { get; set; } = string.Empty;
    [ProtoMember(6)] public string Icon { get; set; } = string.Empty;
    [ProtoMember(7)] public EnhancementRuntimeKind Kind { get; set; }
    [ProtoMember(8)] public string SpecialSubtypeCode { get; set; } = string.Empty;
    [ProtoMember(9)] public List<string> ClassKeys { get; set; } = [];
    [ProtoMember(10)] public string SetKey { get; set; } = string.Empty;
    [ProtoMember(11)] public string BoostPowerKey { get; set; } = string.Empty;
    [ProtoMember(12)] public List<string> EffectPowerKeys { get; set; } = [];
    [ProtoMember(13)] public string RecipeKey { get; set; } = string.Empty;
    [ProtoMember(14)] public string RecipeName { get; set; } = string.Empty;
    [ProtoMember(15)] public int LevelMin { get; set; }
    [ProtoMember(16)] public int LevelMax { get; set; }
    [ProtoMember(17)] public bool Unique { get; set; }
    [ProtoMember(18)] public EnhancementMutexKind Mutex { get; set; }
    [ProtoMember(19)] public EnhancementBuffMode BuffMode { get; set; }
    [ProtoMember(20)] public bool IsProc { get; set; }
    [ProtoMember(21)] public bool Superior { get; set; }
    [ProtoMember(22)] public bool Attuned { get; set; }
    [ProtoMember(23)] public string SlotRequires { get; set; } = string.Empty;
    [ProtoMember(24)] public List<EnhancementEffectContract> Effects { get; set; } = [];
    [ProtoMember(25)] public List<string> Aliases { get; set; } = [];
    [ProtoMember(26)] public PackageProvenance Provenance { get; set; } = new();
    [ProtoMember(27)] public AdvancedConditionContract? SlotRequirement { get; set; }

    public void Canonicalize()
    {
        Key = DataKey.Parse(Key).Value;
        ClassKeys = ClassKeys.Select(value => DataKey.Parse(value).Value).Distinct(DataKeyComparer.Instance).Order(DataKeyComparer.Instance).ToList();
        SetKey = CanonicalOptional(SetKey);
        BoostPowerKey = CanonicalOptional(BoostPowerKey);
        EffectPowerKeys = EffectPowerKeys.Select(value => DataKey.Parse(value).Value).Distinct(DataKeyComparer.Instance).Order(DataKeyComparer.Instance).ToList();
        RecipeKey = CanonicalOptional(RecipeKey);
        Aliases = Aliases.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        Effects = Effects.OrderBy(item => item.Attribute).ThenBy(item => item.SubAttribute).ThenBy(item => item.Schedule).ThenBy(item => item.Multiplier).ToList();
        SlotRequirement?.ExpressionTree.Canonicalize();
    }

    private static string CanonicalOptional(string value) => string.IsNullOrWhiteSpace(value) ? string.Empty : DataKey.Parse(value).Value;
}

[ProtoContract]
public sealed class EnhancementSetBonusContract
{
    [ProtoMember(1)] public int Slotted { get; set; }
    [ProtoMember(2)] public int Special { get; set; } = -1;
    [ProtoMember(3)] public EnhancementBonusPvMode PvMode { get; set; }
    [ProtoMember(4)] public string DisplayText { get; set; } = string.Empty;
    [ProtoMember(5)] public List<string> PowerKeys { get; set; } = [];
    [ProtoMember(6)] public string TargetMemberKey { get; set; } = string.Empty;
    [ProtoMember(7)] public string RawRequirement { get; set; } = string.Empty;
    [ProtoMember(8)] public PackageProvenance Provenance { get; set; } = new();

    public void Canonicalize()
    {
        PowerKeys = PowerKeys.Select(value => DataKey.Parse(value).Value).Distinct(DataKeyComparer.Instance).Order(DataKeyComparer.Instance).ToList();
        if (!string.IsNullOrWhiteSpace(TargetMemberKey)) TargetMemberKey = DataKey.Parse(TargetMemberKey).Value;
    }
}

[ProtoContract]
public sealed class EnhancementSetContract
{
    [ProtoMember(1)] public string Key { get; set; } = string.Empty;
    [ProtoMember(2)] public string Uid { get; set; } = string.Empty;
    [ProtoMember(3)] public string DisplayName { get; set; } = string.Empty;
    [ProtoMember(4)] public string ShortName { get; set; } = string.Empty;
    [ProtoMember(5)] public string Description { get; set; } = string.Empty;
    [ProtoMember(6)] public string Icon { get; set; } = string.Empty;
    [ProtoMember(7)] public string SetTypeKey { get; set; } = string.Empty;
    [ProtoMember(8)] public int LevelMin { get; set; }
    [ProtoMember(9)] public int LevelMax { get; set; }
    [ProtoMember(10)] public List<string> MemberKeys { get; set; } = [];
    [ProtoMember(11)] public List<EnhancementSetBonusContract> Bonuses { get; set; } = [];
    [ProtoMember(12)] public List<EnhancementSetBonusContract> SpecialBonuses { get; set; } = [];
    [ProtoMember(13)] public PackageProvenance Provenance { get; set; } = new();

    public void Canonicalize()
    {
        Key = DataKey.Parse(Key).Value;
        SetTypeKey = DataKey.Parse(SetTypeKey).Value;
        MemberKeys = MemberKeys.Select(value => DataKey.Parse(value).Value).Distinct(DataKeyComparer.Instance).ToList();
        foreach (var item in Bonuses) item.Canonicalize();
        foreach (var item in SpecialBonuses) item.Canonicalize();
        Bonuses = Bonuses.OrderBy(item => item.Slotted).ThenBy(item => item.DisplayText, StringComparer.Ordinal).ToList();
        SpecialBonuses = SpecialBonuses.OrderBy(item => item.TargetMemberKey, DataKeyComparer.Instance).ThenBy(item => item.DisplayText, StringComparer.Ordinal).ToList();
    }
}

[ProtoContract]
public sealed class ClassicEnhancementVariantGroup
{
    [ProtoMember(1)] public string CanonicalEnhancementKey { get; set; } = string.Empty;
    [ProtoMember(2)] public List<string> SourceEnhancementKeys { get; set; } = [];
    [ProtoMember(3)] public List<string> SourceNames { get; set; } = [];
    [ProtoMember(4)] public PackageProvenance Provenance { get; set; } = new();

    public void Canonicalize()
    {
        CanonicalEnhancementKey = DataKey.Parse(CanonicalEnhancementKey).Value;
        SourceEnhancementKeys = SourceEnhancementKeys.Select(value => DataKey.Parse(value).Value).Distinct(DataKeyComparer.Instance).Order(DataKeyComparer.Instance).ToList();
        SourceNames = SourceNames.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
