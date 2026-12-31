using MidsReborn.Data;
using Mids_Reborn.Core.Base.Data_Classes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Mids_Reborn.Core;
using Mids_Reborn.Core.PlannerRulesets;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using Mids_Reborn.Core.Omni;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal sealed partial class ProviderDomainCompiler
{

    private static Powerset CreatePowerset(OmniPowersetDefinition source)
    {
        var powerset = new Powerset();
        ApplyPowersetMetadata(powerset, source, Enums.ePowerSetType.None, preserveExistingValues: false);
        powerset.IsNew = true;
        powerset.IsModified = true;
        return powerset;
    }

    private static bool IsBoostFullName(string fullName)
    {
        return GroupNamePart(CanonicalizeOmniFullName(fullName)).Equals("Boosts", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSetBonusFullName(string fullName)
    {
        return GroupNamePart(CanonicalizeOmniFullName(fullName)).Equals("Set_Bonus", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplyPowersetMetadata(
        IPowerset powerset,
        OmniPowersetDefinition source,
        Enums.ePowerSetType scopedSetType,
        bool preserveExistingValues)
    {
        powerset.FullName = source.FullName;
        powerset.DisplayName = string.IsNullOrWhiteSpace(source.DisplayName) ? LastNamePart(source.FullName) : source.DisplayName;
        powerset.SetName = string.IsNullOrWhiteSpace(source.Name) ? LastNamePart(source.FullName) : source.Name;
        powerset.Description = source.DisplayHelp ?? string.Empty;
        powerset.SubName = source.DisplayShortHelp ?? string.Empty;
        if (!preserveExistingValues || string.IsNullOrWhiteSpace(powerset.ImageName))
        {
            powerset.ImageName = string.IsNullOrWhiteSpace(source.Icon)
                ? string.Empty
                : Path.GetFileName(source.Icon.Trim());
        }
        var archetypes = source.Archetypes
            .Where(archetype => !string.IsNullOrWhiteSpace(archetype))
            .Select(NormalizeClassName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var mappedSetType = scopedSetType != Enums.ePowerSetType.None
            ? scopedSetType
            : MapPowersetType(source.PowerCategory, source.FullName);
        if (!preserveExistingValues || mappedSetType != Enums.ePowerSetType.None)
        {
            powerset.SetType = mappedSetType;
        }

        powerset.GroupName = GroupNamePart(source.FullName);

        if (!preserveExistingValues)
        {
            powerset.ATClass = string.Empty;
            powerset.UIDTrunkSet = string.Empty;
            powerset.UIDLinkSecondary = string.Empty;
        }

        var trunkSetFullName = CompositePowersetRules.GetTrunkPowersetFullName(source.FullName);
        if (!string.IsNullOrWhiteSpace(trunkSetFullName))
        {
            powerset.UIDTrunkSet = trunkSetFullName;
        }

        if (archetypes.Length == 1)
        {
            powerset.ATClass = archetypes[0];
        }
        else if (archetypes.Length > 1)
        {
            powerset.ATClass = string.Empty;
        }

        powerset.UIDMutexSets ??= [];
        powerset.nIDMutexSets ??= [];
        powerset.Power ??= [];
        powerset.Powers ??= [];
    }

    private static IPower CreatePower(IDatabase database, OmniPowerDefinition source, int staticIndex)
    {
        var power = new Power
        {
            IsNew = true,
            StaticIndex = staticIndex
        };
        ApplyPowerMetadata(power, source);

        var powers = database.Power ?? [];
        Array.Resize(ref powers, powers.Length + 1);
        powers[^1] = power;
        database.Power = powers;
        return power;
    }

    private static void ApplyPowerMetadata(IPower power, OmniPowerDefinition source)
    {
        var (ignoreEnh, typedIgnoreEnh, ignoreEnhAxes, _) = ResolveDisallowedEnhancementPolicy(source, source.StrengthsDisallowed);
        var (ignoreBuff, typedIgnoreBuff, ignoreBuffAxes, _) = ResolveDisallowedEnhancementPolicy(source, source.GlobalStrengthsDisallowed);
        power.FullName = source.FullName;
        power.GroupName = GroupNamePart(source.FullName);
        power.SetName = SetNamePart(source.FullName);
        power.PowerName = string.IsNullOrWhiteSpace(source.Name) ? LastNamePart(source.FullName) : source.Name;
        power.IconName = string.IsNullOrWhiteSpace(source.Icon) ? string.Empty : Path.GetFileName(source.Icon);
        power.DisplayName = string.IsNullOrWhiteSpace(source.DisplayName) ? power.PowerName : source.DisplayName;
        power.DescLong = source.DisplayHelp ?? string.Empty;
        power.DescShort = source.DisplayShortHelp ?? string.Empty;
        power.Available = source.PlannerAvailableLevel;
        power.Level = source.PlannerAvailableLevel;
        power.PowerType = MapPowerType(source.Type);
        power.Accuracy = source.Accuracy;
        power.AccuracyMult = 1f;
        power.AttackTypes = MapAttackTypes(source.AttackTypes);
        power.EntitiesAffected = MapEntities(source.TargetsAffected);
        power.EntitiesAutoHit = MapEntities(source.TargetsAutoHit);
        power.Target = MapEntity(source.TargetType);
        power.TargetSecondary = MapEntity(source.TargetTypeSecondary);
        power.TargetLoS = string.IsNullOrWhiteSpace(source.TargetVisibility) ||
                          source.TargetVisibility.Contains("LineOfSight", StringComparison.OrdinalIgnoreCase);
        power.ModesRequired = OmniModeMapper.ToFlags(source.ModesRequired, out _);
        power.ModesDisallowed = OmniModeMapper.ToFlags(source.ModesDisallowed, out _);
        power.Range = source.Range;
        power.RangeSecondary = source.RangeSecondary;
        power.EndCost = source.EnduranceCost;
        power.InterruptTime = source.InterruptTime;
        power.RootTime = source.RootTime;
        power.CastTime = source.ActivationTime;
        power.RechargeTime = source.RechargeTime;
        power.BaseRechargeTime = source.RechargeTime;
        power.ActivatePeriod = source.ActivatePeriod;
        power.EffectArea = MapEffectArea(source.EffectArea);
        power.Radius = source.Radius;
        power.Arc = float.IsFinite(source.Arc)
            ? (int)MathF.Round(source.Arc * 180f / MathF.PI)
            : 0;
        power.MaxTargets = ResolveImportedMaxTargets(source);
        power.MaxBoosts = string.IsNullOrWhiteSpace(source.MaxBoosts) ? "0" : source.MaxBoosts;
        power.NumAllowed = source.NumberAllowed;
        power.NumCharges = ResolveNumberOfCharges(source);
        power.UsageTime = ResolveUsageTime(source);
        power.LifeTime = source.PowerLifetime;
        power.LifeTimeInGame = source.PowerLifetimeInGame;
        power.DoNotSave = source.DoNotSave;
        power.BoostsAllowed = source.BoostsAllowed.ToArray();
        power.RechargeGroups = source.RechargeGroups
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        power.IgnoreEnh = ignoreEnh;
        power.Ignore_Buff = ignoreBuff;
        power.IgnoreEnhancementAxes = ignoreEnhAxes;
        power.IgnoreBuffEnhancementAxes = ignoreBuffAxes;
        power.TypedEnhancementRestrictions = TypedEnhancementLegality.Normalize(
            typedIgnoreEnh.Concat(typedIgnoreBuff));
        power.GroupMembership = source.ImportedGroupMembership
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        power.NGroupMembership = new int[power.GroupMembership.Length];
        power.CastFlags = ResolveCastFlags(source);
        if (TryMapAiReport(source.NotifyAiWhen, out var aiReport))
        {
            power.AIReport = aiReport;
        }

        power.CastThroughHold = source.CastThrough.Any(IsHoldCastThroughToken);
        power.IgnoreStrength = source.IgnoreStrength;
        power.IsModified = true;
    }

    private static int ResolveImportedMaxTargets(OmniPowerDefinition source)
    {
        return TryResolveKnownDynamicMaxTargets(source.MaxTargetsExpression, out var resolved)
            ? resolved
            : source.MaxTargetsHit;
    }

    private static bool TryResolveKnownDynamicMaxTargets(string? expression, out int maxTargets)
    {
        maxTargets = 0;
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }

        // Homecoming Tanker Gauntlet expressions are of the form:
        //   16 - Source.Mode?(kDisable_GauntletTargetCap) * 6
        // and occasionally append an unrelated ownPower conditional. Mids does not
        // model the Gauntlet-disable mode, so assume the normal live state where
        // the Gauntlet bonus target cap is active and import the base cap.
        var match = Regex.Match(
            expression,
            @"^\s*(?<base>\d+)\s*-\s*source\.mode\?\(\s*kdisable_gauntlettargetcap\s*\)\s*\*\s*(?<delta>\d+)(?:\s*\+\s*source\.ownpower\?\([^)]+\)\s*\*\s*(?<bonus>\d+))?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return false;
        }

        return int.TryParse(match.Groups["base"].Value, out maxTargets);
    }

    private static void RebuildScopedPowerEnhancementLegality(
        IDatabase database,
        IEnumerable<OmniPowerDefinition> scopedPowers,
        ProviderCompilationDiagnostics applyResult)
    {
        var enhancementClasses = database.EnhancementClasses ?? Array.Empty<Enums.sEnhClass>();
        if (enhancementClasses.Length == 0 || database.Power == null || database.Power.Length == 0)
        {
            return;
        }

        var enhancementClassLookup = BuildEnhancementClassLookup(database);
        var powersByFullName = database.Power
            .Where(power => power != null && !string.IsNullOrWhiteSpace(power.FullName))
            .GroupBy(power => CanonicalizeOmniFullName(power.FullName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var scopedPowerDefinitions = scopedPowers
            .Where(source => !string.IsNullOrWhiteSpace(source.FullName))
            .GroupBy(source => CanonicalizeOmniFullName(source.FullName), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .Where(ShouldRebuildScopedPowerEnhancementLegality)
            .ToList();

        var enhancementClassesById = enhancementClasses
            .Where(item => item.ID > 0)
            .GroupBy(item => item.ID)
            .ToDictionary(group => group.Key, group => group.First());
        var unresolvedLabelsInScope = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var scopedPower in scopedPowerDefinitions)
        {
            var canonicalFullName = CanonicalizeOmniFullName(scopedPower.FullName);
            if (!powersByFullName.TryGetValue(canonicalFullName, out var midsPower))
            {
                applyResult.ScopedPowerEnhancementLegalityUnresolvedAfterRebuild++;
                applyResult.AddLimited(applyResult.ScopedPowerEnhancementLegalityDetails,
                    $"{canonicalFullName}: scoped power was not present in the database after import, so enhancement legality could not be rebuilt.");
                continue;
            }

            var prior = midsPower.Enhancements ?? Array.Empty<int>();
            var resolved = new List<int>();
            var unresolved = new List<string>();
            var seen = new HashSet<int>();
            foreach (var boostAllowed in scopedPower.BoostsAllowed.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                if (!TryResolvePowerBoostAllowedEnhancementClasses(
                        boostAllowed,
                        enhancementClassLookup,
                        enhancementClasses,
                        out var mappedClassIds) ||
                    mappedClassIds.Length == 0)
                {
                    unresolved.Add(boostAllowed);
                    var unresolvedKey = NormalizeLookupKey(boostAllowed);
                    if (!string.IsNullOrWhiteSpace(unresolvedKey) && !unresolvedLabelsInScope.ContainsKey(unresolvedKey))
                    {
                        unresolvedLabelsInScope[unresolvedKey] = $"{boostAllowed} (sample: {canonicalFullName})";
                    }

                    continue;
                }

                foreach (var classId in mappedClassIds)
                {
                    if (seen.Add(classId))
                    {
                        resolved.Add(classId);
                    }
                }
            }

            var preservedExistingLegality = false;
            if (scopedPower.BoostsAllowed.Count > 0 && resolved.Count == 0 && prior.Length > 0)
            {
                midsPower.Enhancements = prior;
                preservedExistingLegality = true;
                applyResult.ScopedPowerEnhancementLegalityPreserved++;
            }
            else
            {
                midsPower.Enhancements = resolved.ToArray();
            }

            midsPower.IsModified = true;
            applyResult.ScopedPowerEnhancementLegalityRebuilt++;

            if (!prior.SequenceEqual(midsPower.Enhancements))
            {
                applyResult.ScopedPowerEnhancementLegalityChanged++;
            }

            if (scopedPower.BoostsAllowed.Count > 0 && midsPower.Enhancements.Length == 0)
            {
                applyResult.ScopedPowerEnhancementLegalityEmptyAfterRebuild++;
            }

            if (unresolved.Count == 0 && !(scopedPower.BoostsAllowed.Count > 0 && midsPower.Enhancements.Length == 0))
            {
                continue;
            }

            if (unresolved.Count > 0)
            {
                applyResult.ScopedPowerEnhancementLegalityUnresolvedAfterRebuild++;
            }

            var sourceSummary = scopedPower.BoostsAllowed.Count == 0
                ? "<empty>"
                : string.Join(", ", scopedPower.BoostsAllowed.Distinct(StringComparer.OrdinalIgnoreCase));
            var priorSummary = FormatEnhancementLegalitySummary(prior, enhancementClassesById);
            var currentSummary = FormatEnhancementLegalitySummary(midsPower.Enhancements, enhancementClassesById);
            var unresolvedSummary = unresolved.Count == 0 ? "<none>" : string.Join(", ", unresolved.Distinct(StringComparer.OrdinalIgnoreCase));
            applyResult.AddLimited(applyResult.ScopedPowerEnhancementLegalityDetails,
                preservedExistingLegality
                    ? $"{canonicalFullName}: source boosts_allowed=[{sourceSummary}], preserved existing legality=[{currentSummary}] because translation was incomplete (prior [{priorSummary}]), unresolved=[{unresolvedSummary}]"
                    : $"{canonicalFullName}: source boosts_allowed=[{sourceSummary}], rebuilt legality -> [{currentSummary}] (was [{priorSummary}]), unresolved=[{unresolvedSummary}]");
        }

        applyResult.ScopedPowerEnhancementLegalityUnresolvedLabelCount = unresolvedLabelsInScope.Count;
        foreach (var unresolvedLabel in unresolvedLabelsInScope.Values.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
        {
            applyResult.AddLimited(applyResult.ScopedPowerEnhancementLegalityUnknownLabelDetails, unresolvedLabel);
        }
    }

    private static void RepairImportedBoostAndSetBonusPowerEnhancementLegality(
        IDatabase database,
        IEnumerable<OmniPowerDefinition> scopedPowers,
        ProviderCompilationDiagnostics applyResult)
    {
        if (database?.Power == null || database.Power.Length == 0)
        {
            return;
        }

        var enhancementClasses = database.EnhancementClasses ?? Array.Empty<Enums.sEnhClass>();
        var enhancementClassLookup = enhancementClasses.Length == 0
            ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            : BuildEnhancementClassLookup(database);
        var enhancementClassesById = enhancementClasses
            .Where(item => item.ID > 0)
            .GroupBy(item => item.ID)
            .ToDictionary(group => group.Key, group => group.First());
        var categoryOnlyBoostPowerFullNames = (database.EnhancementImportMetadata?.CategoryOnlyBoostPowerFullNames ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(CanonicalizeOmniFullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var powersByFullName = database.Power
            .Where(power => power != null && !string.IsNullOrWhiteSpace(power.FullName))
            .GroupBy(power => CanonicalizeOmniFullName(power.FullName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var linkedBoostLegality = BuildBoostPowerLinkedEnhancementLegalityLookup(database, enhancementClasses);
        var scopedDefinitions = scopedPowers
            .Where(source => !string.IsNullOrWhiteSpace(source.FullName))
            .GroupBy(source => CanonicalizeOmniFullName(source.FullName), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .Where(source => IsBoostFullName(source.FullName) || IsSetBonusFullName(source.FullName))
            .ToList();

        foreach (var scopedPower in scopedDefinitions)
        {
            var canonicalFullName = CanonicalizeOmniFullName(scopedPower.FullName);
            if (!powersByFullName.TryGetValue(canonicalFullName, out var midsPower))
            {
                continue;
            }

            var prior = midsPower.Enhancements ?? Array.Empty<int>();
            var priorSummary = FormatEnhancementLegalitySummary(prior, enhancementClassesById);

            if (IsSetBonusFullName(canonicalFullName))
            {
                applyResult.SetBonusPowerLegalityRepairInspected++;
                if (prior.Length == 0)
                {
                    applyResult.SetBonusPowerLegalityRepairAlreadyEmpty++;
                    continue;
                }

                midsPower.Enhancements = Array.Empty<int>();
                midsPower.IsModified = true;
                applyResult.SetBonusPowerLegalityRepairCleared++;
                applyResult.BoostSetBonusPowerLegalityRepairChanged++;
                applyResult.AddLimited(applyResult.BoostSetBonusPowerLegalityRepairDetails,
                    $"{canonicalFullName}: cleared stale Set_Bonus legality -> [<empty>] (was [{priorSummary}]).");
                continue;
            }

            applyResult.BoostPowerLegalityRepairInspected++;
            if (TryResolveBoostPowerEnhancementLegality(
                    canonicalFullName,
                    midsPower,
                    scopedPower,
                    categoryOnlyBoostPowerFullNames,
                    linkedBoostLegality,
                    enhancementClassLookup,
                    enhancementClasses,
                    out var resolved,
                    out var repairSource,
                    out var unresolved))
            {
                if (prior.SequenceEqual(resolved))
                {
                    continue;
                }

                midsPower.Enhancements = resolved;
                midsPower.IsModified = true;
                applyResult.BoostPowerLegalityRepairRebuilt++;
                applyResult.BoostSetBonusPowerLegalityRepairChanged++;
                var currentSummary = FormatEnhancementLegalitySummary(resolved, enhancementClassesById);
                var unresolvedSummary = unresolved.Length == 0
                    ? "<none>"
                    : string.Join(", ", unresolved.Distinct(StringComparer.OrdinalIgnoreCase));
                applyResult.AddLimited(applyResult.BoostSetBonusPowerLegalityRepairDetails,
                    $"{canonicalFullName}: repaired boost legality from {repairSource} -> [{currentSummary}] (was [{priorSummary}]), unresolved=[{unresolvedSummary}]");
                continue;
            }

            applyResult.BoostPowerLegalityRepairUnresolved++;
            var unresolvedDetail = unresolved.Length == 0
                ? "<none>"
                : string.Join(", ", unresolved.Distinct(StringComparer.OrdinalIgnoreCase));
            if (prior.Length > 0)
            {
                applyResult.BoostPowerLegalityRepairPreserved++;
                applyResult.AddLimited(applyResult.BoostSetBonusPowerLegalityRepairDetails,
                    $"{canonicalFullName}: preserved existing boost legality [{priorSummary}] because no canonical repair source was available, unresolved=[{unresolvedDetail}]");
                continue;
            }

            applyResult.AddLimited(applyResult.BoostSetBonusPowerLegalityRepairDetails,
                $"{canonicalFullName}: no canonical boost legality source was available; leaving legality empty, unresolved=[{unresolvedDetail}]");
        }
    }

    private static bool ShouldRebuildScopedPowerEnhancementLegality(OmniPowerDefinition source)
    {
        if (source == null || string.IsNullOrWhiteSpace(source.FullName))
        {
            return false;
        }

        if (source.Type.Equals("Enhancement", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (MapPowerType(source.Type) == Enums.ePowerType.GlobalBoost)
        {
            return source.BoostsAllowed.Count > 0;
        }

        if (IsBoostFullName(source.FullName) || IsSetBonusFullName(source.FullName))
        {
            return false;
        }

        // Some provider exports (notably Rebirth Health and Stamina) expose
        // legal enhancement categories but leave max_boosts unset.  The
        // structured boosts_allowed list is authoritative evidence that the
        // power is slottable; Mids still enforces its normal six-slot cap.
        return source.BoostsAllowed.Count > 0 || TryGetPositiveMaxBoosts(source, out _);
    }

    private static bool TryGetPositiveMaxBoosts(OmniPowerDefinition source, out int maxBoosts)
    {
        maxBoosts = 0;
        if (source == null || string.IsNullOrWhiteSpace(source.MaxBoosts))
        {
            return false;
        }

        if (!int.TryParse(source.MaxBoosts, out maxBoosts))
        {
            return false;
        }

        return maxBoosts > 0;
    }

    private static bool TryResolvePowerBoostAllowedEnhancementClasses(
        string boostAllowed,
        IReadOnlyDictionary<string, int> enhancementClassLookup,
        Enums.sEnhClass[] enhancementClasses,
        out int[] classIds)
    {
        var resolved = new List<int>();
        var seen = new HashSet<int>();

        foreach (var candidate in EnumeratePowerBoostAllowedLookupCandidates(boostAllowed))
        {
            if (!enhancementClassLookup.TryGetValue(NormalizeLookupKey(candidate), out var classIndex) ||
                classIndex < 0 ||
                classIndex >= enhancementClasses.Length)
            {
                continue;
            }

            var classId = enhancementClasses[classIndex].ID;
            if (seen.Add(classId))
            {
                resolved.Add(classId);
            }
        }

        classIds = resolved.ToArray();
        return classIds.Length > 0;
    }

    private static Dictionary<string, int[]> BuildBoostPowerLinkedEnhancementLegalityLookup(
        IDatabase database,
        Enums.sEnhClass[] enhancementClasses)
    {
        var result = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var enhancement in (database.Enhancements ?? Array.Empty<IEnhancement>())
                     .Where(enhancement => enhancement != null && enhancement.TypeID != Enums.eType.None))
        {
            var boostPower = enhancement.GetPower();
            if (boostPower == null || !IsBoostFullName(boostPower.FullName))
            {
                continue;
            }

            var translated = TranslateEnhancementClassRefsToPowerEnhancementIds(enhancement.ClassID, enhancementClasses);
            if (translated.Length == 0)
            {
                continue;
            }

            var canonicalFullName = CanonicalizeOmniFullName(boostPower.FullName);
            if (!result.TryGetValue(canonicalFullName, out var values))
            {
                values = new List<int>();
                result[canonicalFullName] = values;
            }

            foreach (var classId in translated)
            {
                if (!values.Contains(classId))
                {
                    values.Add(classId);
                }
            }
        }

        return result.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    private static int[] TranslateEnhancementClassRefsToPowerEnhancementIds(
        IReadOnlyCollection<int>? classRefs,
        Enums.sEnhClass[] enhancementClasses)
    {
        if (classRefs == null || classRefs.Count == 0 || enhancementClasses.Length == 0)
        {
            return Array.Empty<int>();
        }

        var ids = new List<int>();
        var seen = new HashSet<int>();
        var enhancementClassIds = enhancementClasses
            .Where(item => item.ID > 0)
            .Select(item => item.ID)
            .ToHashSet();

        foreach (var classRef in classRefs)
        {
            if (classRef >= 0 && classRef < enhancementClasses.Length)
            {
                var classId = enhancementClasses[classRef].ID;
                if (classId > 0 && seen.Add(classId))
                {
                    ids.Add(classId);
                }

                continue;
            }

            if (enhancementClassIds.Contains(classRef) && seen.Add(classRef))
            {
                ids.Add(classRef);
            }
        }

        return ids.ToArray();
    }

    private static bool TryResolveBoostPowerEnhancementLegality(
        string canonicalFullName,
        IPower midsPower,
        OmniPowerDefinition scopedPower,
        IReadOnlySet<string> categoryOnlyBoostPowerFullNames,
        IReadOnlyDictionary<string, int[]> linkedBoostLegality,
        IReadOnlyDictionary<string, int> enhancementClassLookup,
        Enums.sEnhClass[] enhancementClasses,
        out int[] resolved,
        out string repairSource,
        out string[] unresolved)
    {
        if (categoryOnlyBoostPowerFullNames.Contains(canonicalFullName))
        {
            resolved = Array.Empty<int>();
            repairSource = "linked category-only enhancement";
            unresolved = Array.Empty<string>();
            return true;
        }

        if (linkedBoostLegality.TryGetValue(canonicalFullName, out var linked) && linked.Length > 0)
        {
            resolved = linked.ToArray();
            repairSource = "linked enhancement";
            unresolved = Array.Empty<string>();
            return true;
        }

        var boostAllowed = scopedPower.BoostsAllowed.Count > 0
            ? scopedPower.BoostsAllowed
            : (midsPower.BoostsAllowed ?? Array.Empty<string>()).ToList();
        var filtered = boostAllowed
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Where(value => !IsNonStatBoostPowerCompatibilityTag(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var mapped = new List<int>();
        var seen = new HashSet<int>();
        var unresolvedLabels = new List<string>();
        foreach (var boostAllowedLabel in filtered)
        {
            if (!TryResolvePowerBoostAllowedEnhancementClasses(
                    boostAllowedLabel,
                    enhancementClassLookup,
                    enhancementClasses,
                    out var mappedClassIds) ||
                mappedClassIds.Length == 0)
            {
                unresolvedLabels.Add(boostAllowedLabel);
                continue;
            }

            foreach (var classId in mappedClassIds)
            {
                if (seen.Add(classId))
                {
                    mapped.Add(classId);
                }
            }
        }

        unresolved = unresolvedLabels.ToArray();
        if (mapped.Count > 0)
        {
            resolved = mapped.ToArray();
            repairSource = "fallback concrete boost tags";
            return true;
        }

        resolved = Array.Empty<int>();
        repairSource = "unresolved";
        return false;
    }

    private static bool IsNonStatBoostPowerCompatibilityTag(string boostAllowed)
    {
        var normalized = NormalizeLookupKey(boostAllowed);
        return normalized == "enhancemultiple" || normalized.EndsWith("boost", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatEnhancementLegalitySummary(
        IReadOnlyCollection<int> classIds,
        IReadOnlyDictionary<int, Enums.sEnhClass> enhancementClassesById)
    {
        if (classIds == null || classIds.Count == 0)
        {
            return "<empty>";
        }

        return string.Join(", ", classIds.Select(classId =>
        {
            if (enhancementClassesById.TryGetValue(classId, out var enhClass))
            {
                return $"{classId}:{enhClass.ClassID}";
            }

            return classId.ToString();
        }));
    }

    internal static IEnumerable<string> EnumeratePowerBoostAllowedLookupCandidates(string boostAllowed)
    {
        if (string.IsNullOrWhiteSpace(boostAllowed))
        {
            yield break;
        }

        yield return boostAllowed;

        switch (NormalizeLookupKey(boostAllowed))
        {
            case "enhanceaccuracy":
                yield return "Accuracy_Boost";
                break;
            case "reduceinterrupttime":
                yield return "Interrupt_Boost";
                break;
            case "enhanceconfuse":
                yield return "Confuse_Boost";
                break;
            case "enhancedamage":
                yield return "Damage_Boost";
                break;
            case "enhancedefense":
                yield return "Buff_Defense_Boost";
                break;
            case "enhancedefensedebuff":
                yield return "Debuff_Defense_Boost";
                break;
            case "enhanceendurancemodification":
                yield return "Recovery_Boost";
                break;
            case "reduceendurancecost":
                yield return "EnduranceDiscount_Boost";
                break;
            case "enhancefear":
                yield return "Fear_Boost";
                break;
            case "enhanceflyingspeed":
                yield return "SpeedFlying_Boost";
                break;
            case "enhanceheal":
                yield return "Heal_Boost";
                break;
            case "enhancerez":
                yield return "Rez_Boost";
                break;
            case "enhancerest":
                yield return "Rest_Boost";
                break;
            case "enhancehold":
                yield return "Hold_Boost";
                break;
            case "enhanceimmobilization":
                yield return "Immobilized_Boost";
                break;
            case "enhanceintangibility":
                yield return "Intangible_Boost";
                break;
            case "enhancejump":
                yield return "Jump_Boost";
                break;
            case "enhanceknockback":
                yield return "Knockback_Boost";
                break;
            case "enhancerange":
                yield return "Range_Boost";
                break;
            case "enhancerechargespeed":
                yield return "Recharge_Boost";
                break;
            case "enhancedamageresistance":
                yield return "Res_Damage_Boost";
                break;
            case "enhancerunningspeed":
                yield return "SpeedRunning_Boost";
                break;
            case "enhancesleep":
                yield return "Sleep_Boost";
                break;
            case "enhanceslowmovement":
                yield return "Slow_Boost";
                break;
            case "enhancedisorient":
                yield return "Stunned_Boost";
                break;
            case "enhancethreatduration":
            case "enhancetaunt":
                yield return "Taunt_Boost";
                break;
            case "enhancetohitbuffs":
                yield return "Buff_ToHit_Boost";
                break;
            case "enhancetohitdebuffs":
                yield return "Debuff_ToHit_Boost";
                break;
            case "incarnatealphacapable":
                yield return "Incarnate_Alpha_Boost";
                break;
            case "incarnatedestinycapable":
                yield return "Incarnate_Destiny_Boost";
                break;
            case "incarnatehybridcapable":
                yield return "Incarnate_Hybrid_Boost";
                break;
            case "incarnateinterfacecapable":
                yield return "Incarnate_Interface_Boost";
                break;
            case "incarnatejudgementcapable":
                yield return "Incarnate_Judgement_Boost";
                break;
            case "incarnatelorecapable":
                yield return "Incarnate_Lore_Boost";
                break;
        }
    }

    private static int ResolveUsageTime(OmniPowerDefinition source)
    {
        return HasJsonValue(source.MaxToggleOnTimeValue)
            ? source.MaxToggleOnTime
            : source.UsageTime;
    }

    private static Enums.eCastFlags ResolveCastFlags(OmniPowerDefinition source)
    {
        var castFlags = Enums.eCastFlags.None;
        if (source.CasterNearGround)
        {
            castFlags |= Enums.eCastFlags.NearGround;
        }

        if (source.TargetNearGround)
        {
            castFlags |= Enums.eCastFlags.TargetNearGround;
        }

        if (CanCastAfterDeath(source.CastWhenDead))
        {
            castFlags |= Enums.eCastFlags.CastableAfterDeath;
        }

        return castFlags;
    }

    private static bool CanCastAfterDeath(string castWhenDead)
    {
        var normalized = OmniModeMapper.Normalize(castWhenDead);
        return normalized.Equals("DeadOnly", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("DeadOrAlive", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("ktrue", StringComparison.OrdinalIgnoreCase);
    }

    private static int ResolveNumberOfCharges(OmniPowerDefinition source)
    {
        if (source.NumberOfCharges > 0 || !HasJsonValue(source.MaxNumberOfChargesValue))
        {
            return source.NumberOfCharges;
        }

        return source.MaxNumberOfCharges;
    }

    private static bool TryMapAiReport(string value, out Enums.eNotify notify)
    {
        if (!string.IsNullOrWhiteSpace(value) &&
            Enum.TryParse(value.Trim(), ignoreCase: true, out notify))
        {
            return true;
        }

        notify = Enums.eNotify.Always;
        return false;
    }

    private static bool IsHoldCastThroughToken(string value)
    {
        return value.Equals("Hold", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("Held", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("kHeld", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("Hold", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasJsonValue(JToken? token)
    {
        return token is { Type: not JTokenType.Null };
    }

    private static void ApplyCanonicalPowerName(IPower power, string fullName)
    {
        power.FullName = fullName;
        power.GroupName = GroupNamePart(fullName);
        power.SetName = SetNamePart(fullName);
        power.PowerName = LastNamePart(fullName);
    }

    private static void ApplyCanonicalPowersetName(IPowerset powerset, string fullName)
    {
        powerset.FullName = fullName;
        powerset.GroupName = GroupNamePart(fullName);
        powerset.SetName = SetNamePart(fullName);
    }

    private static string CanonicalizeOmniFullName(string value) => value;

    private static string FullSetName(string fullName)
    {
        var parts = (fullName ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : string.Empty;
    }

    private static Enums.ePowerSetType MapPowersetType(string category, string fullName)
    {
        var normalizedCategory = NormalizeName(category);
        var group = NormalizeName(GroupNamePart(fullName));
        return normalizedCategory switch
        {
            "primary" => Enums.ePowerSetType.Primary,
            "secondary" => Enums.ePowerSetType.Secondary,
            "epic" or "ancillary" => Enums.ePowerSetType.Ancillary,
            "pool" => Enums.ePowerSetType.Pool,
            "inherent" => Enums.ePowerSetType.Inherent,
            "temporarypowers" or "temporary" or "temp" => Enums.ePowerSetType.Temp,
            "prestige" => Enums.ePowerSetType.Temp,
            "setbonus" => Enums.ePowerSetType.SetBonus,
            "boosts" or "boost" => Enums.ePowerSetType.Boost,
            "incarnate" => Enums.ePowerSetType.Incarnate,
            "redirects" or "redirect" => Enums.ePowerSetType.Redirect,
            _ when group == "pool" => Enums.ePowerSetType.Pool,
            _ when group == "inherent" => Enums.ePowerSetType.Inherent,
            _ when group == "epic" => Enums.ePowerSetType.Ancillary,
            _ when group == "temporarypowers" => Enums.ePowerSetType.Temp,
            _ when group == "prestige" => Enums.ePowerSetType.Temp,
            _ when group == "setbonus" => Enums.ePowerSetType.SetBonus,
            _ when group == "boosts" => Enums.ePowerSetType.Boost,
            _ when group == "incarnate" => Enums.ePowerSetType.Incarnate,
            _ when group == "redirects" => Enums.ePowerSetType.Redirect,
            _ when group.Contains("pets", StringComparison.OrdinalIgnoreCase) => Enums.ePowerSetType.Pet,
            _ => Enums.ePowerSetType.None
        };
    }

    private static Enums.ePowerSetType InferPowersetType(IDatabase database, string fullName)
    {
        var groupName = GroupNamePart(fullName);
        if (string.IsNullOrWhiteSpace(groupName) || database.Classes == null)
        {
            return Enums.ePowerSetType.None;
        }

        foreach (var archetype in database.Classes.Where(a => a != null))
        {
            if (string.Equals(groupName, archetype.PrimaryGroup, StringComparison.OrdinalIgnoreCase))
            {
                return Enums.ePowerSetType.Primary;
            }

            if (string.Equals(groupName, archetype.SecondaryGroup, StringComparison.OrdinalIgnoreCase))
            {
                return Enums.ePowerSetType.Secondary;
            }

            if (string.Equals(groupName, archetype.EpicGroup, StringComparison.OrdinalIgnoreCase))
            {
                return Enums.ePowerSetType.Ancillary;
            }
        }

        return Enums.ePowerSetType.None;
    }

    private static Enums.ePowerType MapPowerType(string type)
    {
        return ProviderEffectMapper.MapPowerType(type);
    }

    private static Enums.eEffectArea MapEffectArea(string area)
    {
        return NormalizeName(area) switch
        {
            "singletarget" or "character" => Enums.eEffectArea.Character,
            "aoe" or "sphere" or "targetedaoe" or "pbaoe" => Enums.eEffectArea.Sphere,
            "cone" => Enums.eEffectArea.Cone,
            "chain" => Enums.eEffectArea.Chain,
            "location" or "locationaoe" => Enums.eEffectArea.Location,
            "volume" => Enums.eEffectArea.Volume,
            "map" => Enums.eEffectArea.Map,
            "room" => Enums.eEffectArea.Room,
            "touch" => Enums.eEffectArea.Touch,
            _ => Enums.eEffectArea.None
        };
    }

    private static Enums.eVector MapAttackTypes(IEnumerable<string> attackTypes)
    {
        var result = Enums.eVector.None;
        foreach (var attackType in attackTypes)
        {
            result |= NormalizeName(attackType).ToLowerInvariant() switch
            {
                "melee" => Enums.eVector.Melee_Attack,
                "ranged" => Enums.eVector.Ranged_Attack,
                "aoe" or "areaofeffect" => Enums.eVector.AOE_Attack,
                "smashing" or "smash" => Enums.eVector.Smashing_Attack,
                "lethal" => Enums.eVector.Lethal_Attack,
                "cold" => Enums.eVector.Cold_Attack,
                "fire" => Enums.eVector.Fire_Attack,
                "energy" => Enums.eVector.Energy_Attack,
                "negativeenergy" or "negative" or "negativeenergydamage" => Enums.eVector.Negative_Energy_Attack,
                "psionic" or "psi" => Enums.eVector.Psionic_Attack,
                "toxic" => Enums.eVector.Toxic_Attack,
                _ => Enums.eVector.None
            };
        }

        return result;
    }

    private static Enums.eEntity MapEntities(IEnumerable<string> values)
    {
        var result = Enums.eEntity.None;
        foreach (var value in values)
        {
            result |= MapEntity(value);
        }

        return result;
    }

    private static Enums.eEntity MapEntity(string value)
    {
        var normalized = NormalizeName(value);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return Enums.eEntity.None;
        }

        // OmniParser currently emits the SCORE kTargetType_Teammate enum
        // ordinal for some aura powers (notably Prismatic Shield).
        if (normalized == "8")
        {
            return Enums.eEntity.Teammate;
        }

        if (normalized.Contains("caster", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("self", StringComparison.OrdinalIgnoreCase))
        {
            return Enums.eEntity.Caster;
        }

        if (normalized.Contains("mypet", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("pet", StringComparison.OrdinalIgnoreCase))
        {
            return Enums.eEntity.MyPet;
        }

        if (normalized.Contains("player", StringComparison.OrdinalIgnoreCase))
        {
            return normalized.Contains("dead", StringComparison.OrdinalIgnoreCase)
                ? Enums.eEntity.DeadPlayer
                : Enums.eEntity.Player;
        }

        if (normalized.Contains("teammate", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("ally", StringComparison.OrdinalIgnoreCase))
        {
            return normalized.Contains("dead", StringComparison.OrdinalIgnoreCase)
                ? Enums.eEntity.DeadTeammate
                : Enums.eEntity.Teammate;
        }

        if (normalized.Contains("friend", StringComparison.OrdinalIgnoreCase))
        {
            return normalized.Contains("dead", StringComparison.OrdinalIgnoreCase)
                ? Enums.eEntity.DeadFriend
                : Enums.eEntity.Friend;
        }

        if (normalized.Contains("villain", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("foe", StringComparison.OrdinalIgnoreCase))
        {
            return normalized.Contains("dead", StringComparison.OrdinalIgnoreCase)
                ? Enums.eEntity.DeadFoe
                : Enums.eEntity.Foe;
        }

        if (normalized.Contains("location", StringComparison.OrdinalIgnoreCase))
        {
            return Enums.eEntity.Location;
        }

        if (normalized.Contains("any", StringComparison.OrdinalIgnoreCase))
        {
            return Enums.eEntity.Any;
        }

        return Enums.eEntity.None;
    }

    private static string GroupNamePart(string fullName)
    {
        var parts = (fullName ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[0] : string.Empty;
    }

    private static string SetNamePart(string fullName)
    {
        var parts = (fullName ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[1] : string.Empty;
    }

    private static string LastNamePart(string fullName)
    {
        var parts = (fullName ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[^1] : string.Empty;
    }

    private static string NormalizeName(string? value)
    {
        return (value ?? string.Empty)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("(", string.Empty, StringComparison.Ordinal)
            .Replace(")", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();
    }

    private static string NormalizeClassName(string value)
    {
        return Archetype.NormalizeClassName(value);
    }

    private static string PowerPowersetFullName(OmniPowerDefinition power)
    {
        return CanonicalizeOmniFullName(string.IsNullOrWhiteSpace(power.Powerset)
            ? FullSetName(power.FullName)
            : power.Powerset);
    }

    internal static OmniClassAttributeTable BuildClassAttributeTable(
        OmniArchetypeDefinition archetype,
        OmniDataProviderId providerId = OmniDataProviderId.Unknown,
        string? sourcePath = null,
        string? sourceHash = null)
    {
        var table = new OmniClassAttributeTable
        {
            ClassName = NormalizeClassName(archetype.InternalName),
            DisplayName = archetype.DisplayName,
            PrimaryCategory = archetype.PrimaryCategory,
            SecondaryCategory = archetype.SecondaryCategory,
            Playable = archetype.Playable
        };

        if (archetype.ExtensionData == null)
        {
            return table;
        }

        table.Base = ReadFloatMap(archetype.ExtensionData, "attrib_base");
        table.Min = ReadFloatMap(archetype.ExtensionData, "attrib_min");
        table.Max = ReadFloatArrayMap(archetype.ExtensionData, "attrib_max", archetype.Playable, providerId);
        table.MaxMax = ReadFloatArrayMap(archetype.ExtensionData, "attrib_max_max", archetype.Playable, providerId);
        table.StrengthMin = ReadFloatMap(archetype.ExtensionData, "attrib_strength_min");
        table.StrengthMax = ReadFloatArrayMap(archetype.ExtensionData, "attrib_strength_max", archetype.Playable, providerId);
        table.ResistanceMin = ReadFloatMap(archetype.ExtensionData, "attrib_resistance_min");
        table.ResistanceMax = ReadFloatArrayMap(archetype.ExtensionData, "attrib_resistance_max", archetype.Playable, providerId);
        table.DiminishingStrength = ReadFloatMap(archetype.ExtensionData, "attrib_diminishing_str");
        table.DiminishingStrengthOuter = ReadFloatMap(archetype.ExtensionData, "attrib_diminishing_str_outer");
        table.DiminishingCurrent = ReadFloatMap(archetype.ExtensionData, "attrib_diminishing_cur");
        table.DiminishingCurrentOuter = ReadFloatMap(archetype.ExtensionData, "attrib_diminishing_cur_outer");
        table.DiminishingResistance = ReadFloatMap(archetype.ExtensionData, "attrib_diminishing_res");
        table.DiminishingResistanceOuter = ReadFloatMap(archetype.ExtensionData, "attrib_diminishing_res_outer");
        table.NamedTables = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);

        ApplyHomecomingStalkerPvpResistanceCorrection(table, providerId, sourcePath, sourceHash);
        ApplySourceConfirmedScoreDefaults(table, providerId);
        RejectNonzeroUnresolvedPlayableClassValues(table, sourcePath);

        return table;
    }

    private static void ApplyHomecomingStalkerPvpResistanceCorrection(
        OmniClassAttributeTable table, OmniDataProviderId providerId,
        string? sourcePath, string? sourceHash)
    {
        if (providerId != OmniDataProviderId.OmniHomecoming ||
            !table.ClassName.Equals("Class_Stalker", StringComparison.OrdinalIgnoreCase))
            return;

        // Homecoming Issue 28 Page 4 raised Stalker typed damage-resistance DR
        // from A/B 0.95/0.75 to 1.07/0.70. The November Omni export retained
        // the old values. Guard the exact raw class record and channel shape so
        // a later export must be reviewed instead of silently correcting it twice.
        const string reviewedHash = "58cca563289e6fc931586528c029c9d494bb0f8c1f2ecb576177ea35423654fa";
        if (!string.Equals(sourceHash, reviewedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                $"Homecoming Stalker PvP curve source changed at '{sourcePath}'; review the published resistance coefficients before rebuilding.");

        var typed = table.DiminishingResistance
            .Where(entry => entry.Key.StartsWith("damage_type.", StringComparison.Ordinal))
            .ToArray();
        if (typed.Length != 17 || typed.Any(entry =>
                entry.Value != (entry.Key == "damage_type.heal" ? 0f : 0.95f) ||
                !table.DiminishingResistanceOuter.TryGetValue(entry.Key, out var outer) ||
                outer != (entry.Key is "damage_type.heal" or "damage_type.unique1" ? 0f : 0.75f)))
            throw new InvalidDataException(
                "Homecoming Stalker PvP resistance source channels changed; review the class curve correction.");

        foreach (var entry in typed)
        {
            if (entry.Value > 0f)
                table.DiminishingResistance[entry.Key] = 1.07f;
            if (table.DiminishingResistanceOuter[entry.Key] > 0f)
                table.DiminishingResistanceOuter[entry.Key] = 0.70f;
        }
    }

    private static void RejectNonzeroUnresolvedPlayableClassValues(
        OmniClassAttributeTable table, string? sourcePath)
    {
        if (!table.Playable)
            return;

        // Zero-only reserved slots remain in raw class provenance. A nonzero
        // unnamed slot could affect a build, so it cannot enter a playable
        // planner profile until the provider gives it a reviewed name.
        var source = string.IsNullOrWhiteSpace(sourcePath)
            ? $"archetypes/{table.ClassName.ToLowerInvariant()}.json"
            : sourcePath;
        var vectors = new (string Section, Dictionary<string, float[]> Values)[]
        {
            ("attrib_max", table.Max), ("attrib_max_max", table.MaxMax),
            ("attrib_strength_max", table.StrengthMax), ("attrib_resistance_max", table.ResistanceMax)
        };
        foreach (var (section, values) in vectors)
        {
            foreach (var (channel, vector) in values.Where(item =>
                         item.Key.Contains(".index_", StringComparison.OrdinalIgnoreCase)))
            {
                for (var level = 0; level < vector.Length; level++)
                {
                    if (vector[level] != 0f)
                        throw new InvalidDataException(
                            $"Playable class '{table.ClassName}' in '{source}' has nonzero unresolved " +
                            $"'{section}.{channel}' at combat level {level + 1}: {vector[level]}. " +
                            "Name the source channel before using this class profile in planner calculations.");
                }
            }
        }

        var scalars = new (string Section, Dictionary<string, float> Values)[]
        {
            ("attrib_base", table.Base), ("attrib_min", table.Min),
            ("attrib_strength_min", table.StrengthMin), ("attrib_resistance_min", table.ResistanceMin),
            ("attrib_diminishing_str", table.DiminishingStrength),
            ("attrib_diminishing_str_outer", table.DiminishingStrengthOuter),
            ("attrib_diminishing_cur", table.DiminishingCurrent),
            ("attrib_diminishing_cur_outer", table.DiminishingCurrentOuter),
            ("attrib_diminishing_res", table.DiminishingResistance),
            ("attrib_diminishing_res_outer", table.DiminishingResistanceOuter)
        };
        foreach (var (section, values) in scalars)
        {
            foreach (var (channel, value) in values.Where(item =>
                         item.Key.Contains(".index_", StringComparison.OrdinalIgnoreCase) && item.Value != 0f))
                throw new InvalidDataException(
                    $"Playable class '{table.ClassName}' in '{source}' has nonzero unresolved " +
                    $"'{section}.{channel}': {value}. " +
                    "Name the source channel before using this class profile in planner calculations.");
        }
    }

    private static void ApplySourceConfirmedScoreDefaults(
        OmniClassAttributeTable table, OmniDataProviderId providerId)
    {
        // SCORE classes.c derives iNumLevels from MaxMax.HitPoints and creates
        // all four max sections with fDefault=1.0. Its TransposeArray fills an
        // empty attribute with that default at every combat level. Current
        // Rebirth/ThunderSpy BIN exports have only these named empty fields;
        // indexed and unidentified fields remain uninterpreted.
        var defaultedNames = SourceConfirmedScoreDefaultNames(providerId);
        if (defaultedNames.Length == 0)
            return;
        var sections = new[] { table.Max, table.MaxMax, table.StrengthMax, table.ResistanceMax };
        if (!sections.Any(section => defaultedNames.Any(name =>
                section.TryGetValue(name, out var vector) && vector.Length == 0)))
            return;
        if (!table.MaxMax.TryGetValue("hit_points", out var hitPoints) || hitPoints.Length == 0)
            throw new InvalidDataException($"Class '{table.ClassName}' has no MaxMax hit-point level count for SCORE defaulting.");

        foreach (var section in sections)
        {
            foreach (var name in defaultedNames)
            {
                if (section.TryGetValue(name, out var vector) && vector.Length == 0)
                    section[name] = Enumerable.Repeat(1f, hitPoints.Length).ToArray();
            }
        }
    }

    private static void ApplyLegacyArchetypeSummary(Archetype archetype, OmniClassAttributeTable table)
    {
        archetype.DisplayName = string.IsNullOrWhiteSpace(table.DisplayName) ? archetype.DisplayName : table.DisplayName;
        archetype.PrimaryGroup = string.IsNullOrWhiteSpace(table.PrimaryCategory) ? archetype.PrimaryGroup : table.PrimaryCategory;
        archetype.SecondaryGroup = string.IsNullOrWhiteSpace(table.SecondaryCategory) ? archetype.SecondaryGroup : table.SecondaryCategory;
        archetype.Playable = table.Playable;

        archetype.Hitpoints = (int)Math.Round(table.GetMax("hit_points", 50) ?? archetype.Hitpoints);
        archetype.HPCap = table.GetMaxMax("hit_points", 50) ?? archetype.HPCap;
        archetype.PerceptionCap = table.GetMaxMax("perception_radius", 50) ?? archetype.PerceptionCap;
        archetype.BaseRegen = table.GetBase("regeneration") ?? archetype.BaseRegen;
        archetype.BaseRecovery = table.GetBase("recovery") ?? archetype.BaseRecovery;
        archetype.BaseThreat = table.GetBase("threat_level") ?? archetype.BaseThreat;

        archetype.RegenCap = table.GetMax("regeneration", 50) ?? archetype.RegenCap;
        archetype.RecoveryCap = table.GetMax("recovery", 50) ?? archetype.RecoveryCap;
        archetype.RechargeCap = table.GetMax("recharge_time", 50) ?? archetype.RechargeCap;
        archetype.ResCap = table.GetResistanceMax("damage_type.smashing", 50) ?? archetype.ResCap;
        archetype.DamageCap = table.GetStrengthMax("damage_type.smashing", 50) ?? archetype.DamageCap;
    }

    private static Dictionary<string, float> ReadFloatMap(IDictionary<string, JToken> data, string key)
    {
        var obj = FirstObject(data, key);
        var values = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        if (obj == null) return values;

        foreach (var property in obj.Properties())
        {
            if (property.Value is JObject group && IsNamedAttributeGroup(property.Name))
            {
                foreach (var channel in group.Properties())
                {
                    AddScalar($"{property.Name}.{channel.Name}", channel.Value);
                }
            }
            else
            {
                AddScalar(property.Name, property.Value);
            }
        }

        return values;

        void AddScalar(string name, JToken token)
        {
            if (name.Contains('[') || HasMalformedIndexedChannel(name) ||
                token.Type is not (JTokenType.Float or JTokenType.Integer))
                throw new InvalidDataException($"Class attribute '{key}.{name}' is not a resolved numeric value.");
            var value = token.Value<float>();
            if (!float.IsFinite(value) || !values.TryAdd(name, value))
                throw new InvalidDataException($"Class attribute '{key}.{name}' is invalid or duplicated.");
        }
    }

    private static Dictionary<string, float[]> ReadFloatArrayMap(
        IDictionary<string, JToken> data, string key, bool playable, OmniDataProviderId providerId)
    {
        var obj = FirstObject(data, key);
        var values = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        if (obj == null) return values;

        foreach (var property in obj.Properties())
        {
            if (property.Value is JObject group && IsNamedAttributeGroup(property.Name))
            {
                foreach (var channel in group.Properties())
                {
                    AddVector($"{property.Name}.{channel.Name}", channel.Value);
                }
            }
            else
            {
                AddVector(property.Name, property.Value);
            }
        }

        return values;

        void AddVector(string name, JToken token)
        {
            if (name.Contains('[') || HasMalformedIndexedChannel(name) || token is not JArray array ||
                (array.Count == 0 && !IsStructuralIndexedChannel(name) && !IsKnownAbsentClassVector(key, name, playable, providerId)) ||
                array.Any(item => item.Type is not (JTokenType.Float or JTokenType.Integer)))
                throw new InvalidDataException($"Class attribute '{key}.{name}' is not a resolved numeric level vector.");
            var vector = array.Values<float>().ToArray();
            if (vector.Any(value => !float.IsFinite(value)) || !values.TryAdd(name, vector))
                throw new InvalidDataException($"Class attribute '{key}.{name}' is invalid or duplicated.");
        }
    }

    private static bool IsNamedAttributeGroup(string name) =>
        name.Equals("damage_type", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("defense_type", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("elusivity", StringComparison.OrdinalIgnoreCase);

    // The Homecoming export has these named attributes, but their listed level
    // vectors are absent. Preserve [] as absence (lookups return null), while
    // rejecting an empty planner cap such as damage, defense, or playable Absorb.
    private static bool IsKnownAbsentClassVector(
        string section, string name, bool playable, OmniDataProviderId providerId)
    {
        if (!IsMaximumClassSection(section)) return false;

        // Rebirth's source has an additional unnamed, empty table slot before
        // its duplicate Defense and real Absorb fields. Preserve the unknown
        // slot without assigning it gameplay meaning.
        if (providerId == OmniDataProviderId.OmniRebirth &&
            name.Equals("unknown_table_field_113", StringComparison.OrdinalIgnoreCase))
            return true;

        if (SourceConfirmedScoreDefaultNames(providerId).Contains(name, StringComparer.OrdinalIgnoreCase))
            return true;

        if (name.StartsWith("elusivity.", StringComparison.OrdinalIgnoreCase) &&
            name.Length > "elusivity.".Length)
            return true;

        if (name.Equals("insight", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("insight_recovery", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("prestige_gain", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("insight_discount", StringComparison.OrdinalIgnoreCase))
            return true;

        // NPC class records used by summoned actors leave reward multipliers
        // empty even while their combat vectors are complete. Player classes
        // still require explicit Max/MaxMax values for these fields.
        if (!playable &&
            (name.Equals("experience_gain", StringComparison.OrdinalIgnoreCase) ||
             name.Equals("influence_gain", StringComparison.OrdinalIgnoreCase)))
            return true;

        if ((section is "attrib_strength_max" or "attrib_resistance_max") &&
            (name.Equals("experience_gain", StringComparison.OrdinalIgnoreCase) ||
             name.Equals("influence_gain", StringComparison.OrdinalIgnoreCase)))
            return true;

        return !playable && name.Equals("absorb", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMaximumClassSection(string section) =>
        section is "attrib_max" or "attrib_max_max" or
            "attrib_strength_max" or "attrib_resistance_max";

    private static readonly string[] RebirthScoreDefaultNames =
        ["defense_type.toxic_attack", "experience_gain", "influence_gain", "meter"];
    private static readonly string[] ThunderSpyScoreDefaultNames =
        ["absorb", "defense_type.toxic_attack", "elusivity_base", "endurance_discount",
         "experience_gain", "influence_gain", "meter"];

    private static string[] SourceConfirmedScoreDefaultNames(OmniDataProviderId providerId) => providerId switch
    {
        OmniDataProviderId.OmniRebirth => RebirthScoreDefaultNames,
        OmniDataProviderId.OmniThunderspy => ThunderSpyScoreDefaultNames,
        _ => []
    };

    private static bool IsStructuralIndexedChannel(string name)
    {
        var separator = name.IndexOf('.');
        if (separator <= 0 || separator != name.LastIndexOf('.') ||
            !IsNamedAttributeGroup(name[..separator]))
            return false;

        var channel = name[(separator + 1)..];
        return channel.StartsWith("index_", StringComparison.OrdinalIgnoreCase) &&
               channel.Length > "index_".Length &&
               channel["index_".Length..].All(char.IsAsciiDigit) &&
               int.TryParse(channel.AsSpan("index_".Length), out _);
    }

    private static bool HasMalformedIndexedChannel(string name) =>
        name.Contains(".index_", StringComparison.OrdinalIgnoreCase) &&
        !IsStructuralIndexedChannel(name);

    private static Dictionary<string, float[]> ReadNamedTables(IDictionary<string, JToken> data, string key)
    {
        if (!data.TryGetValue(key, out var token) || token is not JObject obj)
        {
            return new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        }

        return ReadNamedTables(obj, key);
    }

    private static Dictionary<string, float[]> ReadNamedTables(JObject data, string key)
    {
        if (!data.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out var token) || token is not JObject obj)
        {
            return new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        }

        return obj.Properties()
            .Where(p => p.Value is JArray)
            .ToDictionary(p => p.Name, p => p.Value.Values<float>().ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    private static JObject? FirstObject(IDictionary<string, JToken> data, string key)
    {
        if (!data.TryGetValue(key, out var token))
        {
            return null;
        }

        if (token is JArray { Count: > 0 } array && array[0] is JObject first)
        {
            return first;
        }

        return token as JObject;
    }

    private static void ApplyStrengthsDisallowedToEffects(
        IList<IEffect> effects,
        IReadOnlyCollection<Enums.eEnhance> disallowedEnhancements,
        IReadOnlyCollection<TypedEnhancementRestriction> typedRestrictions)
    {
        if (effects.Count == 0 || (disallowedEnhancements.Count == 0 && typedRestrictions.Count == 0))
        {
            return;
        }

        var blockedEnhancements = disallowedEnhancements.ToHashSet();
        foreach (var effect in effects.Where(effect => effect != null))
        {
            var mappedEnhance = MapEnhanceFromEffect(effect);
            var blockedByEnhance = mappedEnhance != Enums.eEnhance.None && blockedEnhancements.Contains(mappedEnhance);
            var blockedByTyped = TypedEnhancementLegality.EffectMatchesRestrictions(effect, typedRestrictions);
            if (blockedByEnhance || blockedByTyped)
            {
                effect.Buffable = false;
            }
        }
    }

    private static (Enums.eEnhance[] Mapped, TypedEnhancementRestriction[] Typed, EnhancementPolicyAxis[] Axes, string[] Unresolved) ResolveDisallowedEnhancementPolicy(
        OmniPowerDefinition power,
        IEnumerable<string> labels)
    {
        var mapped = new List<Enums.eEnhance>();
        var typed = new List<TypedEnhancementRestriction>();
        var axes = new List<EnhancementPolicyAxis>();
        var unresolved = new List<string>();
        var seenMapped = new HashSet<Enums.eEnhance>();
        var seenTyped = new HashSet<TypedEnhancementRestriction>();
        var seenAxes = new HashSet<EnhancementPolicyAxis>();
        var seenUnresolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TypedEnhancementRestriction[]? inferredTypedRestrictions = null;

        TypedEnhancementRestriction[] GetInferredTypedRestrictions()
        {
            inferredTypedRestrictions ??= TypedEnhancementLegality.InferRestrictionsFromEffects(
                ProviderEffectMapper.FlattenEffects(power).Cast<IEffect>());
            return inferredTypedRestrictions;
        }

        foreach (var label in labels.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            var resolvedAny = false;
            foreach (var candidate in EnumerateDisallowedEnhancementCandidates(label))
            {
                if (NormalizeLookupKey(candidate) == "toxic")
                {
                    var inferredForCandidate = GetInferredTypedRestrictions()
                        .Where(restriction => restriction.DamageType == Enums.eDamage.Toxic)
                        .ToArray();
                    if (inferredForCandidate.Length > 0)
                    {
                        resolvedAny = true;
                        foreach (var restriction in inferredForCandidate)
                        {
                            if (seenTyped.Add(restriction))
                            {
                                typed.Add(restriction);
                            }
                        }
                    }

                    continue;
                }

                if (EnhancementPolicyAxes.TryParse(candidate, out var axis))
                {
                    resolvedAny = true;
                    if (seenAxes.Add(axis))
                    {
                        axes.Add(axis);
                    }
                    continue;
                }

                if (!TryMapDisallowedEnhancementCandidate(candidate, out var mappedEnhancements))
                {
                    continue;
                }

                resolvedAny = true;
                foreach (var enhance in mappedEnhancements)
                {
                    if (enhance != Enums.eEnhance.None && seenMapped.Add(enhance))
                    {
                        mapped.Add(enhance);
                    }
                }
            }

            if (!resolvedAny && seenUnresolved.Add(label))
            {
                unresolved.Add(label);
            }
        }

        return (mapped.ToArray(), TypedEnhancementLegality.Normalize(typed), EnhancementPolicyAxes.Normalize(axes), unresolved.ToArray());
    }

    private static IEnumerable<string> EnumerateDisallowedEnhancementCandidates(string label)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in EnumeratePowerBoostAllowedLookupCandidates(label))
        {
            if (!string.IsNullOrWhiteSpace(candidate) && seen.Add(candidate))
            {
                yield return candidate;
            }
        }

        foreach (var candidate in label.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!string.IsNullOrWhiteSpace(candidate) && seen.Add(candidate))
            {
                yield return candidate;
            }
        }
    }

    private static bool TryMapDisallowedEnhancementCandidate(string candidate, out Enums.eEnhance[] mapped)
    {
        mapped = NormalizeLookupKey(candidate) switch
        {
            "accuracy" or "accuracyboost" => [Enums.eEnhance.Accuracy],
            "damage" or "damageboost" or "debuffdamageboost" or "buffdamageboost" => [Enums.eEnhance.Damage],
            "defense" or "buffdefenseboost" or "debuffdefenseboost" => [Enums.eEnhance.Defense],
            "endurancediscount" or "endurancediscountboost" => [Enums.eEnhance.EnduranceDiscount],
            "endurance" => [Enums.eEnhance.Endurance],
            "recovery" or "recoveryboost" => [Enums.eEnhance.Endurance, Enums.eEnhance.Recovery],
            "speedflying" or "speedflyingboost" => [Enums.eEnhance.SpeedFlying],
            "heal" or "hitpoints" or "regeneration" or "absorb" or "healboost"
                => [Enums.eEnhance.Heal, Enums.eEnhance.HitPoints, Enums.eEnhance.Regeneration, Enums.eEnhance.Absorb],
            "interrupt" or "interruptboost" => [Enums.eEnhance.Interrupt],
            "jumpheight" or "speedjumping" or "jumpboost" => [Enums.eEnhance.JumpHeight, Enums.eEnhance.SpeedJumping],
            "mez" or "confuseboost" or "fearboost" or "holdboost" or "immobilizedboost" or "intangibleboost" or
                "knockbackboost" or "sleepboost" or "stunnedboost" or "tauntboost"
                => [Enums.eEnhance.Mez],
            "range" or "rangeboost" => [Enums.eEnhance.Range],
            "rechargetime" or "xrechargetime" or "rechargeboost" => [Enums.eEnhance.RechargeTime],
            "resistance" or "resdamageboost" => [Enums.eEnhance.Resistance],
            "speedrunning" or "speedrunningboost" => [Enums.eEnhance.SpeedRunning],
            "tohit" or "bufftohitboost" or "debufftohitboost" => [Enums.eEnhance.ToHit],
            "slow" or "slowboost" => [Enums.eEnhance.Slow],
            _ => []
        };

        return mapped.Length > 0;
    }
}
