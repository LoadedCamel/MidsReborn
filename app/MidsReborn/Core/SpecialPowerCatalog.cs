using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.Data;

namespace Mids_Reborn.Core;

public static class SpecialPowerCatalog
{
    public const string AllChipKey = "all";
    public const string OtherChipKey = "other";
    public const string TempPowersChipKey = "temp_powers";
    public const string DayJobChipKey = "day_job";
    private const string AccoladeDestinationKey = "accolade";
    private const string PrestigeDestinationKey = "prestige";

    private static readonly string[] IncarnateDisplayOrder =
    [
        "Alpha",
        "Judgement",
        "Interface",
        "Lore",
        "Destiny",
        "Hybrid",
        "Genesis",
        "Omega",
        "Stance",
        "Vitae"
    ];

    private static readonly IReadOnlyList<(string Key, string Label)> PrestigeChipDisplayOrder =
    [
        ("combatpets", "Combat Pets"),
        ("prestigeattacks", "Attacks"),
        ("prestigesprints", "Sprints"),
        ("prestigetravel", "Travel"),
        ("prestigeutility", "Utility"),
        (OtherChipKey, "Other")
    ];

    private static readonly IReadOnlyList<(string Key, string Label)> TempChipDisplayOrder =
    [
        (TempPowersChipKey, "Temp Powers"),
        (DayJobChipKey, "Day Job")
    ];

    private static readonly HashSet<string> LegacyBackfillTempPowerDisplayWhitelist = new(StringComparer.OrdinalIgnoreCase)
    {
        "Anger Monument",
        "Arachnos Power Shield",
        "Biological Mutagens",
        "Call to Justice",
        "Cimeroran",
        "Combat Shield",
        "Confusion Resistance",
        "Crey Narcotic",
        "Cryonite Armor",
        "Dimensional Shield",
        "Disorient Resistance",
        "Endurance Discount",
        "Endurance Drain Resistance",
        "Endurance Increase",
        "Energy Resistance",
        "Fear Resistance",
        "Fire Resistance",
        "Health Increase",
        "Heart of a Storm Elemental",
        "Hold Resistance",
        "Immobilize Resistance",
        "Increase Attack Speed",
        "Increase Flight Speed",
        "Increase Jump Speed",
        "Increase Perception",
        "Increase Recovery",
        "Increase Run Speed",
        "Kinetic Shield",
        "Knockback Increase",
        "Knockback Protection",
        "Lethal Resistance",
        "Monument of Iron",
        "Movement Increase",
        "Offense Amplifier",
        "Raptor Pack",
        "Regeneration Increase",
        "Sleep Resistance",
        "Slow Resistance",
        "Smashing Resistance",
        "Survival Amplifier",
        "The Perfect Eye",
        "The True Furnace",
        "Toxic Resistance",
        "Wedding Band",
        "Wedding Band (Echo)",
        "Zero-G Pack"
    };

    private static readonly HashSet<string> LegacyBackfillDayJobPowerDisplayWhitelist = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cimeroran",
        "Cimeroran Citizen",
        "Cold Hand of Death",
        "Combat Shield",
        "Commuter",
        "Duelist",
        "Elite Ranger",
        "Experienced Pilot",
        "Expert Duelist",
        "Frequent Commuter",
        "Frozen Hand of Death",
        "Master Predator",
        "Master Psychologist",
        "Pilot",
        "Predator",
        "Psychologist",
        "Ranger",
        "Time Lord's Boon"
    };

    private static readonly HashSet<string> AccoladePickerExclusionFullNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Temporary_Powers.Accolades.Challenge_VanguardDummy_Pet",
        "Temporary_Powers.Accolades.Long_Range_Teleport",
        "Temporary_Powers.Accolades.MarkRecall",
        "Temporary_Powers.Accolades.Mark_and_Recall",
        "Temporary_Powers.Accolades.Portable_Workbench"
    };

    public static IReadOnlyList<IPower> GetPowers(
        SpecialPowerCategory category,
        int classId,
        Enums.Alignment alignment,
        IEnumerable<IPower?>? explicitPowers = null,
        string? incarnateSetName = null)
    {
        return category switch
        {
            SpecialPowerCategory.Accolade => GetAccoladePowers(classId, alignment),
            SpecialPowerCategory.Prestige => GetPrestigePowers(classId, alignment),
            SpecialPowerCategory.Temp => GetTempPowers(classId, alignment),
            SpecialPowerCategory.Incarnate => GetIncarnatePowers(incarnateSetName, classId),
            SpecialPowerCategory.Subset => GetSubsetPowers(explicitPowers),
            _ => []
        };
    }

    public static bool CanAssignToSpecialPowerPicker(IPower? power)
    {
        if (power != null && HasPackageProjectionCatalog())
        {
            return DatabaseSessionManager.Instance.Current.RuntimeProjections.FindSelectableSpecialPicker(power) != null;
        }

        return power is not null &&
               power.IncludeFlag &&
               TryGetSpecialPowerPickerDestination(power, out _, out _);
    }

    public static string GetSpecialPowerPickerDestinationLabel(IPower? power)
    {
        if (power != null && HasPackageProjectionCatalog())
        {
            var projections = DatabaseSessionManager.Instance.Current.RuntimeProjections
                .QueryForPower(power)
                .Where(item => item.Surface is PlannerSurface.Accolade or PlannerSurface.Prestige or
                    PlannerSurface.Temporary or PlannerSurface.DayJob)
                .Select(item => SurfaceLabel(item.Surface))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return projections.Length == 0 ? "N/A" : string.Join(" / ", projections);
        }

        return power is not null &&
               TryGetSpecialPowerPickerDestination(power, out _, out var destinationLabel)
            ? destinationLabel
            : "N/A";
    }

    public static bool ShouldBackfillSpecialPowerPicker(IPower? power)
    {
        if (HasPackageProjectionCatalog())
        {
            // MRB packages carry explicit projections; backfilling would reintroduce the legacy
            // name/namespace policy and can duplicate cataloged powers.
            return false;
        }

        if (power is null ||
            power.HiddenPower ||
            !power.IncludeFlag ||
            !TryGetSpecialPowerPickerDestination(power, out var destinationKey, out _))
        {
            return false;
        }

        return destinationKey switch
        {
            AccoladeDestinationKey => IsLegacySelectableSpecialPower(power) &&
                                      !IsExcludedAccoladePickerPower(power),
            PrestigeDestinationKey => true,
            TempPowersChipKey => IsLegacySelectableSpecialPower(power) &&
                                 LegacyBackfillTempPowerDisplayWhitelist.Contains(power.DisplayName),
            DayJobChipKey => IsLegacySelectableSpecialPower(power) &&
                             LegacyBackfillDayJobPowerDisplayWhitelist.Contains(power.DisplayName),
            _ => false
        };
    }

    public static IReadOnlyList<IPower> GetAccoladePowers(int classId, Enums.Alignment alignment)
    {
        if (HasPackageProjectionCatalog())
        {
            return QueryPackagePowers(PlannerSurface.Accolade, alignment, classId)
                .Where(power => !IsExcludedAccoladePickerPower(power))
                .ToArray();
        }

        return AccoladeSideRules.FilterAccoladesForAlignment(
                FilterPickerPowers(
                DatabaseAPI.Database.Power.OfType<IPower>()
                    .Where(power => MatchesSpecialPowerPicker(power, AccoladeDestinationKey) &&
                                    !IsExcludedAccoladePickerPower(power))),
                alignment)
            .OrderBy(power => power.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Exports the exact special-power placements represented by the transitional MHD path.
    /// This exists solely to bootstrap a draft provider catalog and deliberately reuses the
    /// legacy picker policy instead of duplicating that policy in DatabaseBuilder.
    /// </summary>
    public static IReadOnlyList<HistoricalMhdPickerPlacement> GetHistoricalMhdPickerPlacements(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        var placements = database.Power
            .OfType<IPower>()
            .Where(power => power.IncludeFlag && power.ShowInSpecialPowerPicker)
            .Select(power => TryGetLegacySpecialPowerPickerDestination(power, out var destinationKey, out _, resolvePowerset: false)
                ? new HistoricalMhdPickerPlacement(
                    power,
                    DestinationSurface(destinationKey),
                    destinationKey == AccoladeDestinationKey
                        ? AccoladeSideRules.GetHistoricalCatalogAudience(power)
                        : ProjectionAudienceScope.All)
                : null)
            .Where(item => item is { Surface: not PlannerSurface.Unspecified } &&
                           (item.Surface != PlannerSurface.Accolade || !IsExcludedAccoladePickerPower(item.Power)))
            .Cast<HistoricalMhdPickerPlacement>()
            .ToList();

        var powers = database.Power.OfType<IPower>().ToArray();
        var enabledIncarnates = DatabaseAPI.CalculationServerData.EnabledIncarnates;
        var incarnateSets = database.Powersets
            .OfType<IPowerset>()
            .Where(powerset => powerset.SetType == Enums.ePowerSetType.Incarnate)
            .Where(powerset => enabledIncarnates.TryGetValue(powerset.DisplayName, out var enabled) && enabled)
            .GroupBy(powerset => powerset.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .Select(powerset => new
                {
                    Powerset = powerset,
                    Powers = powers.Where(power => power.FullName.StartsWith($"{powerset.FullName}.", StringComparison.OrdinalIgnoreCase)).ToArray()
                })
                .OrderByDescending(item => item.Powers.Count(power => !power.HiddenPower &&
                    !power.DisplayName.Equals("Nothing", StringComparison.OrdinalIgnoreCase)))
                .ThenBy(item => IsIncarnateAuxiliaryPowerset(item.Powerset) ? 1 : 0)
                .ThenBy(item => item.Powerset.FullName, StringComparer.OrdinalIgnoreCase)
                .First())
            .ToArray();
        placements.AddRange(incarnateSets.SelectMany(item => item.Powers
            .Where(power => !power.HiddenPower && !power.DisplayName.Equals("Nothing", StringComparison.OrdinalIgnoreCase))
            .Select(power => new HistoricalMhdPickerPlacement(power, PlannerSurface.Incarnate, ProjectionAudienceScope.All))));

        return placements
            .DistinctBy(item => (item.Surface, item.Power.FullName), HistoricalPlacementComparer.Instance)
            .OrderBy(item => item.Surface)
            .ThenBy(item => item.Power.FullName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<IPower> GetPrestigePowers(int classId, Enums.Alignment? alignment = null)
    {
        if (HasPackageProjectionCatalog())
        {
            return QueryPackagePowers(PlannerSurface.Prestige, alignment, classId);
        }

        return GetVisiblePrestigePowers(classId)
            .OrderBy(power => power.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<SpecialPowerChipGroup> GetPrestigePowerGroups(
        int classId,
        Enums.Alignment? alignment = null)
    {
        if (HasPackageProjectionCatalog())
        {
            var projections = DatabaseSessionManager.Instance.Current.RuntimeProjections
                .Query(PlannerSurface.Prestige, alignment)
                .Where(item => classId < 0 || item.Power.AllowedForClass(classId))
                .ToArray();
            return projections
                .GroupBy(item => string.IsNullOrWhiteSpace(item.DisplayGroup) ? OtherChipKey : NormalizeName(item.DisplayGroup))
                .OrderBy(group => Array.FindIndex(PrestigeChipDisplayOrder.ToArray(), item => item.Key == group.Key) is var index && index >= 0 ? index : int.MaxValue)
                .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new SpecialPowerChipGroup(
                    group.Key,
                    PrestigeChipDisplayOrder.FirstOrDefault(item => item.Key == group.Key).Label ??
                    group.First().DisplayGroup,
                    group.Select(item => item.Power).DistinctBy(power => power.FullName, StringComparer.OrdinalIgnoreCase).ToArray()))
                .ToArray();
        }

        var visiblePowers = GetVisiblePrestigePowers(classId);
        if (visiblePowers.Count == 0)
        {
            return [];
        }

        var grouped = visiblePowers
            .GroupBy(GetPrestigeChipKey)
            .ToDictionary(
                grouping => grouping.Key,
                grouping => (IReadOnlyList<IPower>)grouping
                    .OrderBy(power => power.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        var groups = new List<SpecialPowerChipGroup>(PrestigeChipDisplayOrder.Count);
        foreach (var (key, label) in PrestigeChipDisplayOrder)
        {
            if (!grouped.TryGetValue(key, out var powers) || powers.Count == 0)
            {
                continue;
            }

            groups.Add(new SpecialPowerChipGroup(key, label, powers));
        }

        return groups;
    }

    public static IReadOnlyList<IPower> GetTempPowers(int classId, Enums.Alignment? alignment = null)
    {
        return GetTempPowerGroups(classId, alignment)
            .FirstOrDefault(group => string.Equals(group.Key, TempPowersChipKey, StringComparison.OrdinalIgnoreCase))
            ?.Powers ?? [];
    }

    public static IReadOnlyList<SpecialPowerChipGroup> GetTempPowerGroups(
        int classId,
        Enums.Alignment? alignment = null)
    {
        if (HasPackageProjectionCatalog())
        {
            var projections = DatabaseSessionManager.Instance.Current.RuntimeProjections
                .Query(PlannerSurface.Temporary, alignment)
                .Concat(DatabaseSessionManager.Instance.Current.RuntimeProjections.Query(PlannerSurface.DayJob, alignment))
                .Where(item => classId < 0 || item.Power.AllowedForClass(classId))
                .ToArray();
            var packageGroups = new List<SpecialPowerChipGroup>();
            foreach (var (key, label, surface) in new[]
                     {
                         (TempPowersChipKey, "Temp Powers", PlannerSurface.Temporary),
                         (DayJobChipKey, "Day Job", PlannerSurface.DayJob)
                     })
            {
                var powers = projections.Where(item => item.Surface == surface)
                    .Select(item => item.Power)
                    .DistinctBy(power => power.FullName, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(power => power.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (powers.Length > 0)
                {
                    packageGroups.Add(new SpecialPowerChipGroup(key, label, powers));
                }
            }
            return packageGroups;
        }

        var visiblePowers = FilterPickerPowers(
                DatabaseAPI.Database.Power.OfType<IPower>()
                    .Where(power => MatchesSpecialPowerPicker(power, TempPowersChipKey) ||
                                    MatchesSpecialPowerPicker(power, DayJobChipKey)))
            .ToList();

        if (visiblePowers.Count == 0)
        {
            return [];
        }

        var grouped = new Dictionary<string, IReadOnlyList<IPower>>(StringComparer.OrdinalIgnoreCase)
        {
            [TempPowersChipKey] = visiblePowers
                .Where(power => MatchesSpecialPowerPicker(power, TempPowersChipKey))
                .OrderBy(power => power.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            [DayJobChipKey] = visiblePowers
                .Where(power => MatchesSpecialPowerPicker(power, DayJobChipKey))
                .OrderBy(power => power.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

        var groups = new List<SpecialPowerChipGroup>(TempChipDisplayOrder.Count);
        foreach (var (key, label) in TempChipDisplayOrder)
        {
            if (!grouped.TryGetValue(key, out var powers) || powers.Count == 0)
            {
                continue;
            }

            groups.Add(new SpecialPowerChipGroup(key, label, powers));
        }

        return groups;
    }

    public static IReadOnlyList<IPowerset> GetEnabledIncarnateSets(int classId)
    {
        if (HasPackageProjectionCatalog())
        {
            var containerKeys = DatabaseSessionManager.Instance.Current.RuntimeProjections
                .Query(PlannerSurface.Incarnate)
                .Where(item => classId < 0 || item.Power.AllowedForClass(classId))
                .Select(item => item.ContainerKey)
                .ToHashSet(DataKeyComparer.Instance);
            return DatabaseAPI.Database.Powersets
                .OfType<IPowerset>()
                .Where(powerset => containerKeys.Contains(new DataKey("powerset", powerset.FullName).Value))
                .OrderBy(powerset => GetIncarnateOrderIndex(powerset.DisplayName))
                .ThenBy(powerset => powerset.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        var enabledLookup = DatabaseAPI.CalculationServerData.EnabledIncarnates;
        if (enabledLookup == null)
        {
            return [];
        }

        return DatabaseAPI.Database.Powersets
            .OfType<IPowerset>()
            .Where(powerset => powerset.SetType == Enums.ePowerSetType.Incarnate)
            .GroupBy(powerset => powerset.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(group => ChooseBestIncarnatePowerset(group, classId))
            .Where(powerset => powerset != null)
            .Where(powerset => enabledLookup.TryGetValue(powerset!.DisplayName, out var enabled) && enabled)
            .Where(powerset => FilterSelectableIncarnatePowers(powerset!.Powers, classId).Any())
            .Cast<IPowerset>()
            .OrderBy(powerset => GetIncarnateOrderIndex(powerset.DisplayName))
            .ThenBy(powerset => powerset.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<IPower> GetIncarnatePowers(string? incarnateSetName, int classId)
    {
        if (string.IsNullOrWhiteSpace(incarnateSetName))
        {
            return [];
        }

        if (HasPackageProjectionCatalog())
        {
            var projectedPowerset = GetEnabledIncarnateSets(classId).FirstOrDefault(candidate =>
                candidate.DisplayName.Equals(incarnateSetName, StringComparison.OrdinalIgnoreCase) ||
                candidate.SetName.Equals(incarnateSetName, StringComparison.OrdinalIgnoreCase) ||
                candidate.FullName.Equals(incarnateSetName, StringComparison.OrdinalIgnoreCase));
            if (projectedPowerset == null)
            {
                return [];
            }
            var containerKey = new DataKey("powerset", projectedPowerset.FullName).Value;
            return DatabaseSessionManager.Instance.Current.RuntimeProjections
                .Query(PlannerSurface.Incarnate)
                .Where(item => DataKeyComparer.Instance.Equals(item.ContainerKey, containerKey) &&
                               (classId < 0 || item.Power.AllowedForClass(classId)))
                .Select(item => item.Power)
                .DistinctBy(power => power.FullName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        var powerset = FindIncarnatePowerset(incarnateSetName, classId);

        return powerset?.Powers is { Length: > 0 } powers
            ? FilterSelectableIncarnatePowers(powers, classId).ToList()
            : [];
    }

    public static IReadOnlyList<IPower> GetSubsetPowers(IEnumerable<IPower?>? powers)
    {
        return powers?
            .Where(power => power != null)
            .Cast<IPower>()
            .ToList() ?? [];
    }

    private static IEnumerable<IPower> FilterVisiblePowers(IEnumerable<IPower?> powers, int classId)
    {
        return powers
            .Where(power => power is not null &&
                            power.IncludeFlag &&
                            !power.HiddenPower &&
                            (classId < 0 || power.AllowedForClass(classId)))
            .Cast<IPower>();
    }

    private static IEnumerable<IPower> FilterPickerPowers(IEnumerable<IPower?> powers)
    {
        return powers
            .Where(power => power is not null && power.IncludeFlag)
            .Cast<IPower>();
    }

    private static bool IsLegacySelectableSpecialPower(IPower power)
    {
        return power.ClickBuff ||
               power.PowerType == Enums.ePowerType.Auto_ ||
               power.PowerType == Enums.ePowerType.Toggle;
    }

    private static bool IsExcludedAccoladePickerPower(IPower power)
    {
        return AccoladePickerExclusionFullNames.Contains(power.FullName);
    }

    private static bool IsTempPowerChipMatch(IPower power, bool resolvePowerset = true)
    {
        return power.FullName.StartsWith("Temporary_Powers.Temporary_Powers.", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(power.GroupName, "Temporary_Powers", StringComparison.OrdinalIgnoreCase) &&
               string.Equals(power.SetName, "Temporary_Powers", StringComparison.OrdinalIgnoreCase) ||
               resolvePowerset &&
               string.Equals(power.GetPowerSet()?.FullName, "Temporary_Powers.Temporary_Powers", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDayJobChipMatch(IPower power, bool resolvePowerset = true)
    {
        return power.FullName.StartsWith("Temporary_Powers.Day_Job_Powers.", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(power.GroupName, "Temporary_Powers", StringComparison.OrdinalIgnoreCase) &&
               string.Equals(power.SetName, "Day_Job_Powers", StringComparison.OrdinalIgnoreCase) ||
               resolvePowerset &&
               string.Equals(power.GetPowerSet()?.FullName, "Temporary_Powers.Day_Job_Powers", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<IPower> FilterSelectableIncarnatePowers(IEnumerable<IPower?> powers, int classId)
    {
        return powers
            .Where(power => power is not null &&
                            !power.HiddenPower &&
                            !string.Equals(power.DisplayName, "Nothing", StringComparison.OrdinalIgnoreCase) &&
                            (classId < 0 || power.AllowedForClass(classId)))
            .Cast<IPower>();
    }

    private static bool IsPrestigeFallbackPower(IPower power, bool resolvePowerset = true)
    {
        if (power.InherentType == Enums.eGridType.Prestige)
        {
            return true;
        }

        if (power.FullName.StartsWith("Prestige.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(power.GroupName, "Prestige", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!resolvePowerset)
        {
            return false;
        }
        var powerset = power.GetPowerSet();
        return powerset != null &&
               (powerset.FullName.StartsWith("Prestige.", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(powerset.GroupName, "Prestige", StringComparison.OrdinalIgnoreCase));
    }

    private static List<IPower> GetVisiblePrestigePowers(int classId)
    {
        return FilterPickerPowers(
                DatabaseAPI.Database.Power.OfType<IPower>()
                    .Where(power => MatchesSpecialPowerPicker(power, PrestigeDestinationKey)))
            .ToList();
    }

    private static bool MatchesSpecialPowerPicker(IPower power, string destinationKey)
    {
        return power.ShowInSpecialPowerPicker &&
               TryGetSpecialPowerPickerDestination(power, out var candidateKey, out _) &&
               string.Equals(candidateKey, destinationKey, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetSpecialPowerPickerDestination(
        IPower power,
        out string destinationKey,
        out string destinationLabel)
    {
        destinationKey = string.Empty;
        destinationLabel = string.Empty;

        if (HasPackageProjectionCatalog())
        {
            var projection = DatabaseSessionManager.Instance.Current.RuntimeProjections.FindSelectableSpecialPicker(power);
            if (projection == null)
            {
                return false;
            }

            (destinationKey, destinationLabel) = projection.Surface switch
            {
                PlannerSurface.Accolade => (AccoladeDestinationKey, "Accolade"),
                PlannerSurface.Prestige => (PrestigeDestinationKey, "Prestige"),
                PlannerSurface.Temporary => (TempPowersChipKey, "Temp Powers"),
                PlannerSurface.DayJob => (DayJobChipKey, "Day Job"),
                _ => (string.Empty, string.Empty)
            };
            return !string.IsNullOrWhiteSpace(destinationKey);
        }

        return TryGetLegacySpecialPowerPickerDestination(power, out destinationKey, out destinationLabel);
    }

    private static bool TryGetLegacySpecialPowerPickerDestination(
        IPower power,
        out string destinationKey,
        out string destinationLabel,
        bool resolvePowerset = true)
    {
        destinationKey = string.Empty;
        destinationLabel = string.Empty;
        if (IsAccoladePickerMatch(power, resolvePowerset))
        {
            destinationKey = AccoladeDestinationKey;
            destinationLabel = "Accolade";
            return true;
        }

        if (IsPrestigeFallbackPower(power, resolvePowerset))
        {
            destinationKey = PrestigeDestinationKey;
            destinationLabel = "Prestige";
            return true;
        }

        if (power.InherentType == Enums.eGridType.Temp)
        {
            if (IsDayJobChipMatch(power, resolvePowerset))
            {
                destinationKey = DayJobChipKey;
                destinationLabel = "Day Job";
                return true;
            }

            if (IsTempPowerChipMatch(power, resolvePowerset))
            {
                destinationKey = TempPowersChipKey;
                destinationLabel = "Temp Powers";
                return true;
            }
        }

        return false;
    }

    private static PlannerSurface DestinationSurface(string destinationKey) => destinationKey switch
    {
        AccoladeDestinationKey => PlannerSurface.Accolade,
        PrestigeDestinationKey => PlannerSurface.Prestige,
        TempPowersChipKey => PlannerSurface.Temporary,
        DayJobChipKey => PlannerSurface.DayJob,
        _ => PlannerSurface.Unspecified
    };

    private static bool IsAccoladePickerMatch(IPower power, bool resolvePowerset = true)
    {
        return power.InherentType == Enums.eGridType.Accolade ||
               power.FullName.StartsWith("Temporary_Powers.Accolades.", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(power.SetName, "Accolades", StringComparison.OrdinalIgnoreCase) ||
               resolvePowerset &&
               string.Equals(power.GetPowerSet()?.FullName, "Temporary_Powers.Accolades", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetPrestigeChipKey(IPower power)
    {
        var normalizedSetName = NormalizeName(power.GetPowerSet()?.SetName);
        if (IsKnownPrestigeChipKey(normalizedSetName))
        {
            return normalizedSetName;
        }

        var normalizedPowerSetName = NormalizeName(power.SetName);
        if (IsKnownPrestigeChipKey(normalizedPowerSetName))
        {
            return normalizedPowerSetName;
        }

        return OtherChipKey;
    }

    private static bool IsKnownPrestigeChipKey(string normalizedSetName)
    {
        return normalizedSetName is
            "combatpets" or
            "prestigeattacks" or
            "prestigesprints" or
            "prestigetravel" or
            "prestigeutility";
    }

    private static string NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    private static bool HasPackageProjectionCatalog()
    {
        var session = DatabaseSessionManager.Instance.Current;
        return session.Provider != ProviderId.Unknown;
    }

    private static IReadOnlyList<IPower> QueryPackagePowers(
        PlannerSurface surface,
        Enums.Alignment? alignment,
        int classId)
    {
        return DatabaseSessionManager.Instance.Current.RuntimeProjections
            .Query(surface, alignment)
            .Select(item => item.Power)
            .Where(power => classId < 0 || power.AllowedForClass(classId))
            .DistinctBy(power => power.FullName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(power => power.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string SurfaceLabel(PlannerSurface surface) => surface switch
    {
        PlannerSurface.Accolade => "Accolade",
        PlannerSurface.Prestige => "Prestige",
        PlannerSurface.Temporary => "Temp Powers",
        PlannerSurface.DayJob => "Day Job",
        PlannerSurface.Incarnate => "Incarnate",
        PlannerSurface.Inherent => "Inherent",
        PlannerSurface.FormState => "Form State",
        _ => surface.ToString()
    };

    private static int GetIncarnateOrderIndex(string displayName)
    {
        var index = Array.FindIndex(
            IncarnateDisplayOrder,
            entry => string.Equals(entry, displayName, StringComparison.OrdinalIgnoreCase));

        return index >= 0 ? index : int.MaxValue;
    }

    private static IPowerset? FindIncarnatePowerset(string incarnateSetName, int classId)
    {
        var candidates = DatabaseAPI.Database.Powersets
            .OfType<IPowerset>()
            .Where(
                powerset => powerset.SetType == Enums.ePowerSetType.Incarnate &&
                            (string.Equals(powerset.DisplayName, incarnateSetName, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(powerset.SetName, incarnateSetName, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(powerset.FullName, incarnateSetName, StringComparison.OrdinalIgnoreCase)));

        return ChooseBestIncarnatePowerset(candidates, classId);
    }

    private static IPowerset? ChooseBestIncarnatePowerset(IEnumerable<IPowerset> candidates, int classId)
    {
        return candidates
            .Select(
                powerset => new
                {
                    Powerset = powerset,
                    SelectableCount = FilterSelectableIncarnatePowers(powerset.Powers, classId).Count(),
                    NonHiddenCount = powerset.Powers.Count(power => power is not null && !power.HiddenPower),
                    AuxiliaryPenalty = IsIncarnateAuxiliaryPowerset(powerset) ? 1 : 0
                })
            .OrderByDescending(entry => entry.SelectableCount)
            .ThenByDescending(entry => entry.NonHiddenCount)
            .ThenBy(entry => entry.AuxiliaryPenalty)
            .ThenBy(entry => entry.Powerset.FullName.Length)
            .Select(entry => entry.Powerset)
            .FirstOrDefault();
    }

    private static bool IsIncarnateAuxiliaryPowerset(IPowerset powerset)
    {
        return powerset.FullName.Contains("_Silent", StringComparison.OrdinalIgnoreCase) ||
               powerset.FullName.Contains("_Rez", StringComparison.OrdinalIgnoreCase) ||
               powerset.FullName.Contains("Lore_Pet_", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record HistoricalMhdPickerPlacement(
    IPower Power,
    PlannerSurface Surface,
    ProjectionAudienceScope Audience);

internal sealed class HistoricalPlacementComparer : IEqualityComparer<(PlannerSurface Surface, string FullName)>
{
    public static HistoricalPlacementComparer Instance { get; } = new();

    public bool Equals((PlannerSurface Surface, string FullName) left, (PlannerSurface Surface, string FullName) right) =>
        left.Surface == right.Surface && StringComparer.OrdinalIgnoreCase.Equals(left.FullName, right.FullName);

    public int GetHashCode((PlannerSurface Surface, string FullName) value) =>
        HashCode.Combine(value.Surface, StringComparer.OrdinalIgnoreCase.GetHashCode(value.FullName));
}
