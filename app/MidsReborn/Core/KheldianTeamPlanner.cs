using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Omni;

namespace Mids_Reborn.Core;

internal enum KheldianInherentKind
{
    None,
    CosmicBalance,
    DarkSustenance
}

internal sealed record KheldianTeamState
{
    public KheldianInherentKind Kind { get; init; }
    public int DamageContributors { get; init; }
    public int ResistanceContributors { get; init; }
    public int ControlContributors { get; init; }
    public int RechargeContributors { get; init; }
    public float DamageMagnitude { get; init; }
    public float ResistanceMagnitude { get; init; }
    public float MezProtectionMagnitude { get; init; }
    public float MezResistanceMagnitude { get; init; }
    public float RechargeSlowResistanceMagnitude { get; init; }

    public string DisplayName => KheldianTeamPlanner.GetDisplayName(Kind);
    public string ContributionKey => Kind switch
    {
        KheldianInherentKind.CosmicBalance => "Planner.Computed.CosmicBalance",
        KheldianInherentKind.DarkSustenance => "Planner.Computed.DarkSustenance",
        _ => string.Empty
    };
    public IReadOnlyList<Enums.eDamage> DamageTypes => KheldianTeamPlanner.GetDamageTypes(Kind);
}

/// <summary>
/// One calculation for the two Kheldian team inherents. Their category counts,
/// caps and effect magnitudes match; Warshade reverses the damage and resistance
/// archetype groups and uses Negative instead of Energy damage.
/// </summary>
internal static class KheldianTeamPlanner
{
    private const int MaxContributorsPerCategory = 2;
    private const float DamageMagnitudePerContributor = 0.2f;
    private const float ResistanceMagnitudePerContributor = 0.1f;
    private const float MezProtectionPerContributor = 1f;
    private const float MezResistancePerContributor = 0.1f;
    private const float RechargeSlowResistancePerContributor = 0.1f;

    private static readonly HashSet<string> HomecomingDefensiveArchetypes = CreateArchetypeSet(
        "Class_Tanker", "Class_Defender", "Class_Mastermind", "Class_Corruptor");
    private static readonly HashSet<string> HomecomingOffensiveArchetypes = CreateArchetypeSet(
        "Class_Scrapper", "Class_Blaster", "Class_Sentinel", "Class_Brute", "Class_Stalker");
    private static readonly HashSet<string> RebirthDefensiveArchetypes = CreateArchetypeSet(
        "Class_Tanker", "Class_Defender", "Class_Mastermind", "Class_Corruptor", "Class_Guardian");
    private static readonly HashSet<string> RebirthOffensiveArchetypes = CreateArchetypeSet(
        "Class_Scrapper", "Class_Blaster", "Class_Brute", "Class_Stalker");
    private static readonly HashSet<string> ControlArchetypes = CreateArchetypeSet(
        "Class_Controller", "Class_Dominator");
    private static readonly HashSet<string> RechargeArchetypes = CreateArchetypeSet(
        "Class_Peacebringer", "Class_Warshade", "Class_Arachnos_Soldier", "Class_Arachnos_Widow");

    private static readonly Enums.eDamage[] CosmicDamageTypes =
        [Enums.eDamage.Smashing, Enums.eDamage.Energy];
    private static readonly Enums.eDamage[] DarkDamageTypes =
        [Enums.eDamage.Smashing, Enums.eDamage.Negative];
    private static readonly Enums.eDamage[] ResistanceChannels =
    [
        Enums.eDamage.Smashing, Enums.eDamage.Lethal, Enums.eDamage.Fire, Enums.eDamage.Cold,
        Enums.eDamage.Energy, Enums.eDamage.Negative, Enums.eDamage.Toxic, Enums.eDamage.Psionic
    ];
    private static readonly Enums.eMez[] MezChannels =
    [
        Enums.eMez.Confused, Enums.eMez.Terrorized, Enums.eMez.Held,
        Enums.eMez.Immobilized, Enums.eMez.Stunned, Enums.eMez.Sleep
    ];

    internal static IReadOnlyList<Enums.eDamage> ResistanceTypes => ResistanceChannels;
    internal static IReadOnlyList<Enums.eMez> MezTypes => MezChannels;

    internal static IReadOnlyList<Enums.eDamage> GetDamageTypes(KheldianInherentKind kind) => kind switch
    {
        KheldianInherentKind.CosmicBalance => CosmicDamageTypes,
        KheldianInherentKind.DarkSustenance => DarkDamageTypes,
        _ => []
    };

    internal static KheldianInherentKind GetKind(Archetype? archetype)
    {
        if (archetype == null) return KheldianInherentKind.None;
        if (archetype.DisplayName.Equals("Peacebringer", StringComparison.OrdinalIgnoreCase) ||
            archetype.ClassName.Equals("Class_Peacebringer", StringComparison.OrdinalIgnoreCase) ||
            archetype.ClassName.Equals("Class_Kheldian", StringComparison.OrdinalIgnoreCase))
            return KheldianInherentKind.CosmicBalance;
        if (archetype.DisplayName.Equals("Warshade", StringComparison.OrdinalIgnoreCase) ||
            archetype.ClassName.Equals("Class_Warshade", StringComparison.OrdinalIgnoreCase) ||
            archetype.ClassName.Equals("Class_Shade", StringComparison.OrdinalIgnoreCase))
            return KheldianInherentKind.DarkSustenance;
        return KheldianInherentKind.None;
    }

    internal static string GetDisplayName(KheldianInherentKind kind) => kind switch
    {
        KheldianInherentKind.CosmicBalance => "Cosmic Balance",
        KheldianInherentKind.DarkSustenance => "Dark Sustenance",
        _ => string.Empty
    };

    internal static string GetPowerFullName(KheldianInherentKind kind) => kind switch
    {
        KheldianInherentKind.CosmicBalance => "Inherent.Inherent.Cosmic_Balance",
        KheldianInherentKind.DarkSustenance => "Inherent.Inherent.Dark_Sustenance",
        _ => string.Empty
    };

    internal static bool IsManagedComputedPower(IPower? power) =>
        power != null && !string.IsNullOrWhiteSpace(power.FullName) &&
        (power.FullName.Equals(GetPowerFullName(KheldianInherentKind.CosmicBalance), StringComparison.OrdinalIgnoreCase) ||
         power.FullName.Equals(GetPowerFullName(KheldianInherentKind.DarkSustenance), StringComparison.OrdinalIgnoreCase));

    internal static KheldianTeamState GetComputedState(ConfigData? config) =>
        GetComputedState(MidsContext.Character?.Archetype ?? MidsContext.Archetype,
            config?.TeamRoster, config?.Inc.DisablePvE == true);

    internal static KheldianTeamState GetComputedState(
        Archetype? archetype,
        IReadOnlyList<ConfigData.TeammateSlot>? roster,
        bool pvpContext)
    {
        var kind = GetKind(archetype);
        if (kind == KheldianInherentKind.None || roster == null)
            return new KheldianTeamState { Kind = kind };

        var counts = CombatContextState.BuildTeamMembersFromRoster(roster, inRangeOnly: true);
        var isRebirth = DatabaseAPI.GetServerRulesProfile().DataProviderId == OmniDataProviderId.OmniRebirth;
        var defensive = isRebirth ? RebirthDefensiveArchetypes : HomecomingDefensiveArchetypes;
        var offensive = isRebirth ? RebirthOffensiveArchetypes : HomecomingOffensiveArchetypes;
        var damageCount = CountContributors(counts,
            kind == KheldianInherentKind.CosmicBalance ? defensive : offensive);
        var resistanceCount = CountContributors(counts,
            kind == KheldianInherentKind.CosmicBalance ? offensive : defensive);
        var controlCount = CountContributors(counts, ControlArchetypes);
        var rechargeCount = CountContributors(counts, RechargeArchetypes);

        return new KheldianTeamState
        {
            Kind = kind,
            DamageContributors = damageCount,
            ResistanceContributors = resistanceCount,
            ControlContributors = controlCount,
            RechargeContributors = rechargeCount,
            DamageMagnitude = damageCount * DamageMagnitudePerContributor,
            ResistanceMagnitude = resistanceCount * ResistanceMagnitudePerContributor,
            MezProtectionMagnitude = pvpContext ? 0f : controlCount * MezProtectionPerContributor,
            MezResistanceMagnitude = pvpContext ? controlCount * MezResistancePerContributor : 0f,
            RechargeSlowResistanceMagnitude = rechargeCount * RechargeSlowResistancePerContributor
        };
    }

    private static int CountContributors(
        IReadOnlyDictionary<string, int> counts,
        IReadOnlySet<string> supportedArchetypes)
    {
        var total = 0;
        foreach (var (archetype, count) in counts)
        {
            if (!supportedArchetypes.Contains(archetype)) continue;
            total += Math.Max(0, count);
            if (total >= MaxContributorsPerCategory) return MaxContributorsPerCategory;
        }

        return total;
    }

    private static HashSet<string> CreateArchetypeSet(params string[] classNames) =>
        classNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
}
