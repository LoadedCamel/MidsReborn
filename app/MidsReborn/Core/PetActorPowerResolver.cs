using System.Text.RegularExpressions;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;

namespace Mids_Reborn.Core;

public static class PetActorPowerResolver
{
    private sealed class ResolutionContext
    {
        public required SummonedEntity Entity { get; init; }
        public required RealPetActorRosterItem RosterItem { get; init; }
        public required Build Build { get; init; }
        public required Dictionary<string, int> OwnedPowerHistoryByFullName { get; init; }
        public required PetActorPreviewState PreviewState { get; init; }
        public required IReadOnlyList<PetUpgradeOverlay> OwnedUpgrades { get; init; }
        public required IReadOnlySet<Enums.eEffectType> ActiveTargetStateAttributes { get; init; }
    }

    private sealed class UpgradeEffectChanges
    {
        public List<PetUpgradeGrantedPower> Grants { get; } = [];
        public HashSet<string> Revokes { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly Regex TargetVillainRegex = new(@"target\.VillainName>\s*[""']?([A-Za-z0-9_]+)[""']?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TargetEntTypeRegex = new(@"enttype\s+target>\s*[""']?([A-Za-z0-9_]+)[""']?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TargetCostumeRegex = new(@"target>costume\s+eq\s*[""']?([A-Za-z0-9_]+)[""']?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TargetModeRegex = new(@"target\.mode\?\(\s*([A-Za-z0-9_]+)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TargetStateMentionRegex = new(@"target>\s*k[A-Za-z_][A-Za-z0-9_]*\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TargetStateConditionRegex = new(@"target>\s*k(Meter|Rage)\s*(<|>)\s*0\.5\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly object CatalogSync = new();
    private static IDatabase? _cachedOverlayDatabase;
    private static PetUpgradeOverlayCatalog? _cachedOverlayCatalog;

    public static (
        IReadOnlyList<ResolvedPetPower> ResolvedPowers,
        IReadOnlyList<PetUpgradeOverlay> AvailableUpgrades,
        IReadOnlyList<ResolvedPetPower> AvailableSelfClickBuffs,
        PetActorPreviewState EffectivePreviewState)
        Resolve(Build build, SummonedEntity entity, RealPetActorRosterItem rosterItem, PetActorPreviewState? previewState)
    {
        var ownedPowerHistoryByFullName = build.Powers
            .Select((entry, historyIndex) => new { Entry = entry, HistoryIndex = historyIndex })
            .Where(pair => pair.Entry?.Power != null)
            .GroupBy(pair => pair.Entry!.Power!.FullName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().HistoryIndex, StringComparer.OrdinalIgnoreCase);

        var availableUpgrades = GetUpgradeOverlayCatalog()
            .OverlaysByEntityUid.TryGetValue(entity.UID, out var overlays)
            ? overlays.Where(overlay => ownedPowerHistoryByFullName.ContainsKey(overlay.UpgradePowerFullName)).ToArray()
            : [];

        var effectivePreviewState = CreateEffectivePreviewState(previewState, availableUpgrades);
        var context = new ResolutionContext
        {
            Entity = entity,
            RosterItem = rosterItem,
            Build = build,
            OwnedPowerHistoryByFullName = ownedPowerHistoryByFullName,
            PreviewState = effectivePreviewState,
            OwnedUpgrades = availableUpgrades,
            ActiveTargetStateAttributes = GetActiveTargetStateAttributes(availableUpgrades, effectivePreviewState)
        };

        var resolvedPowers = ResolveBaselinePowers(context).ToList();
        foreach (var overlay in context.OwnedUpgrades
                     .Where(overlay => context.PreviewState.IsUpgradeApplied(overlay.UpgradePowerFullName))
                     .Where(overlay => context.OwnedPowerHistoryByFullName.ContainsKey(overlay.UpgradePowerFullName))
                     .OrderBy(overlay => context.OwnedPowerHistoryByFullName[overlay.UpgradePowerFullName]))
        {
            ApplyUpgradeChanges(resolvedPowers, overlay, ResolveGrantedOverlayPowers(context, overlay));
        }

        var deduped = resolvedPowers
            .GroupBy(power => power.Power.FullName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Last())
            .OrderBy(power => power.Power.GetPowerSet()?.DisplayName ?? power.Power.SetName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(power => power.Power.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var availableSelfClickBuffs = deduped
            .Where(power => power.VisibleInGrid && power.IsSelfClickBuff)
            .ToArray();

        return (deduped, availableUpgrades, availableSelfClickBuffs, effectivePreviewState);
    }

    private static void ApplyUpgradeChanges(
        List<ResolvedPetPower> resolvedPowers,
        PetUpgradeOverlay overlay,
        IEnumerable<ResolvedPetPower> grantedPowers)
    {
        var revoked = overlay.RevokedPowerFullNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        resolvedPowers.RemoveAll(power => revoked.Contains(power.Power.FullName));
        resolvedPowers.AddRange(grantedPowers);
    }

    public static bool ShouldIncludeInTotals(ResolvedPetPower power, PetActorPreviewState previewState)
    {
        if (power.IncludeInTotalsByDefault)
        {
            return !previewState.ExcludedPetAutoToggleFullNames.Contains(power.Power.FullName);
        }

        return power.IsSelfClickBuff && previewState.IsPetClickBuffIncluded(power.Power.FullName);
    }

    public static bool CanTogglePreview(ResolvedPetPower power) =>
        power.VisibleInGrid && (power.IncludeInTotalsByDefault || power.IsSelfClickBuff);

    public static void SetPreviewIncluded(ResolvedPetPower power, PetActorPreviewState previewState, bool included)
    {
        if (!CanTogglePreview(power))
        {
            return;
        }

        if (power.IncludeInTotalsByDefault)
        {
            if (included)
                previewState.ExcludedPetAutoToggleFullNames.Remove(power.Power.FullName);
            else
                previewState.ExcludedPetAutoToggleFullNames.Add(power.Power.FullName);
        }
        else
        {
            if (included)
                previewState.IncludedPetSelfClickFullNames.Add(power.Power.FullName);
            else
                previewState.IncludedPetSelfClickFullNames.Remove(power.Power.FullName);
        }
    }

    public static string DescribePowerSource(ResolvedPetPower power)
    {
        return power.GrantKind switch
        {
            PetGrantKind.Baseline => "Baseline",
            PetGrantKind.GrantBoosted when !string.IsNullOrWhiteSpace(power.GrantedByPowerFullName)
                => $"Boosted by {GetPowerDisplayName(power.GrantedByPowerFullName!)}",
            PetGrantKind.Grant when !string.IsNullOrWhiteSpace(power.GrantedByPowerFullName)
                => $"Granted by {GetPowerDisplayName(power.GrantedByPowerFullName!)}",
            PetGrantKind.GrantBoosted => "Boosted grant",
            PetGrantKind.Grant => "Granted overlay",
            _ => "Baseline"
        };
    }

    private static PetActorPreviewState CreateEffectivePreviewState(PetActorPreviewState? previewState, IReadOnlyList<PetUpgradeOverlay> availableUpgrades)
    {
        var effective = previewState?.Clone() ?? new PetActorPreviewState();
        var ownedUpgradeNames = availableUpgrades
            .Select(overlay => overlay.UpgradePowerFullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        effective.AppliedUpgradePowerFullNames.RemoveWhere(fullName => !ownedUpgradeNames.Contains(fullName));
        if (!effective.UpgradeDefaultsInitialized)
        {
            foreach (var overlay in availableUpgrades)
            {
                effective.AppliedUpgradePowerFullNames.Add(overlay.UpgradePowerFullName);
            }

            effective.UpgradeDefaultsInitialized = true;
        }

        effective.IncludedPetSelfClickFullNames.RemoveWhere(string.IsNullOrWhiteSpace);
        return effective;
    }

    private static IEnumerable<ResolvedPetPower> ResolveBaselinePowers(ResolutionContext context)
    {
        foreach (var powersetFullName in context.Entity.PowersetFullName.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            var powerset = DatabaseAPI.GetPowersetByFullname(powersetFullName);
            if (powerset == null)
            {
                continue;
            }

            foreach (var basePower in powerset.Powers.OfType<IPower>())
            {
                var clonedPower = PrepareResolvedPower(basePower, context.Entity.ClassName);
                yield return new ResolvedPetPower
                {
                    Power = clonedPower,
                    SourceHistoryIndex = context.RosterItem.SourceHistoryIndex,
                    GrantKind = PetGrantKind.Baseline,
                    VisibleInGrid = IsVisiblePetPower(clonedPower),
                    IncludeInTotalsByDefault = ShouldIncludeInTotalsByDefault(clonedPower),
                    IsSelfClickBuff = IsPetSelfClickBuff(clonedPower)
                };
            }
        }
    }

    private static IEnumerable<ResolvedPetPower> ResolveGrantedOverlayPowers(
        ResolutionContext context, PetUpgradeOverlay overlay)
    {
        if (!context.OwnedPowerHistoryByFullName.TryGetValue(overlay.UpgradePowerFullName, out var upgradeHistoryIndex))
        {
            yield break;
        }

        foreach (var grant in overlay.GrantedPowers)
        {
            if (grant.RequiredTargetStateAttribute is { } stateAttribute &&
                context.ActiveTargetStateAttributes.Contains(stateAttribute) != grant.RequiredTargetStatePresent)
            {
                continue;
            }

            var grantedPower = DatabaseAPI.GetPowerByFullName(grant.GrantedPowerFullName);
            if (grantedPower == null)
            {
                continue;
            }

            var clonedPower = PrepareResolvedPower(grantedPower, context.Entity.ClassName);
            yield return new ResolvedPetPower
            {
                Power = clonedPower,
                SourceHistoryIndex = grant.GrantKind == PetGrantKind.GrantBoosted
                    ? upgradeHistoryIndex
                    : context.RosterItem.SourceHistoryIndex,
                GrantKind = grant.GrantKind,
                GrantedByPowerFullName = overlay.UpgradePowerFullName,
                RequiredUpgradePowerFullName = overlay.UpgradePowerFullName,
                VisibleInGrid = IsVisiblePetPower(clonedPower),
                IncludeInTotalsByDefault = ShouldIncludeInTotalsByDefault(clonedPower),
                IsSelfClickBuff = IsPetSelfClickBuff(clonedPower)
            };
        }
    }

    private static IReadOnlySet<Enums.eEffectType> GetActiveTargetStateAttributes(
        IReadOnlyList<PetUpgradeOverlay> upgrades, PetActorPreviewState previewState)
    {
        var active = new HashSet<Enums.eEffectType>();
        foreach (var grant in upgrades
                     .Where(upgrade => previewState.IsUpgradeApplied(upgrade.UpgradePowerFullName))
                     .SelectMany(upgrade => upgrade.GrantedPowers)
                     .Where(grant => grant.RequiredTargetStateAttribute == null &&
                                     !previewState.ExcludedPetAutoToggleFullNames.Contains(grant.GrantedPowerFullName)))
        {
            var power = DatabaseAPI.GetPowerByFullName(grant.GrantedPowerFullName);
            if (power?.PowerType != Enums.ePowerType.Auto_)
            {
                continue;
            }

            foreach (var effect in power.Effects.Where(effect => effect.ToWho == Enums.eToWho.Self &&
                         effect.EffectType is Enums.eEffectType.Meter or Enums.eEffectType.Rage))
            {
                active.Add(effect.EffectType);
            }
        }

        return active;
    }

    private static Power PrepareResolvedPower(IPower sourcePower, string actorClassName)
    {
        var clone = new Power(sourcePower)
        {
            OmniDisplayClassName = actorClassName
        };
        return clone;
    }

    private static bool IsVisiblePetPower(IPower power)
    {
        if (IsSpawnOnlyPetSetupPower(power))
        {
            return false;
        }

        if (power.FullName.Contains(".PM_", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !IsUpgradeMarkerPower(power) && !IsPresentationStateMarkerPower(power);
    }

    private static bool IsSpawnOnlyPetSetupPower(IPower power)
    {
        return power.FullName.Equals("Mastermind_Pets.Materialization.Materialization", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUpgradeMarkerPower(IPower power)
    {
        return power.PowerName.Equals("Train_Beasts", StringComparison.OrdinalIgnoreCase) ||
               power.PowerName.Equals("Tame_Beasts", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPresentationStateMarkerPower(IPower power)
    {
        return power.PowerType == Enums.ePowerType.Auto_ &&
               (power.PowerName.Equals("Equipped", StringComparison.OrdinalIgnoreCase) ||
                power.PowerName.Equals("Upgraded", StringComparison.OrdinalIgnoreCase)) &&
               power.Effects.Length > 0 &&
               power.Effects.All(effect => effect.EffectType == Enums.eEffectType.SetMode) &&
               (power is not Power concrete || concrete.ActivationEffectsRuntime.Length == 0);
    }

    private static bool ShouldIncludeInTotalsByDefault(IPower power)
    {
        if (IsUpgradeMarkerPower(power) || IsSpawnOnlyPetSetupPower(power) ||
            IsPresentationStateMarkerPower(power))
        {
            return false;
        }

        return power.PowerType is Enums.ePowerType.Auto_ or Enums.ePowerType.Toggle;
    }

    private static bool IsPetSelfClickBuff(IPower power)
    {
        if (power.PowerType != Enums.ePowerType.Click)
        {
            return false;
        }

        if (power.ClickBuff)
        {
            return true;
        }

        return power.Effects.Any(effect =>
            effect.ToWho == Enums.eToWho.Self &&
            effect.Duration > 0.25f &&
            effect.EffectType is not Enums.eEffectType.GrantPower and not Enums.eEffectType.EntCreate);
    }

    private static PetUpgradeOverlayCatalog GetUpgradeOverlayCatalog()
    {
        var database = DatabaseAPI.Database;
        lock (CatalogSync)
        {
            if (_cachedOverlayCatalog != null && ReferenceEquals(_cachedOverlayDatabase, database))
            {
                return _cachedOverlayCatalog;
            }

            _cachedOverlayCatalog = BuildUpgradeOverlayCatalog(database);
            _cachedOverlayDatabase = database;
            return _cachedOverlayCatalog;
        }
    }

    public static IReadOnlyList<string> GetUnsupportedUpgradeBindings() =>
        GetUpgradeOverlayCatalog().UnsupportedBindings.ToArray();

    internal static IReadOnlyList<string> FindUnsupportedUpgradeBindings(IDatabase database) =>
        BuildUpgradeOverlayCatalog(database).UnsupportedBindings;

    public static void ResetOverlayCatalog()
    {
        lock (CatalogSync)
        {
            _cachedOverlayCatalog = null;
            _cachedOverlayDatabase = null;
        }
    }

    private static PetUpgradeOverlayCatalog BuildUpgradeOverlayCatalog(IDatabase? database)
    {
        var catalog = new PetUpgradeOverlayCatalog();
        var powersByFullName = (database?.Power.OfType<IPower>() ?? [])
            .Where(power => !string.IsNullOrWhiteSpace(power.FullName))
            .GroupBy(power => power.FullName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var power in database?.Power.OfType<IPower>() ?? [])
        {
            if (!LooksLikePetUpgradePower(power))
            {
                continue;
            }

            foreach (var overlay in ReadUpgradeOverlaysFromImportedPower(
                         power, powersByFullName, catalog.UnsupportedBindings))
            {
                if (!catalog.OverlaysByEntityUid.TryGetValue(overlay.TargetEntityUid, out var bucket))
                {
                    bucket = [];
                    catalog.OverlaysByEntityUid[overlay.TargetEntityUid] = bucket;
                }

                bucket.Add(overlay);
            }
        }

        foreach (var overlays in catalog.OverlaysByEntityUid.Values)
        {
            overlays.Sort((left, right) => string.Compare(left.UpgradePowerDisplayName, right.UpgradePowerDisplayName, StringComparison.OrdinalIgnoreCase));
        }

        return catalog;
    }

    private static bool LooksLikePetUpgradePower(IPower power)
    {
        if (power.PowerType != Enums.ePowerType.Click)
        {
            return false;
        }

        // Upgrade powers are aimed at a henchman. A self-targeted power can affect
        // pets and grant a temporary payload without changing their power roster.
        if ((power.Target & Enums.eEntity.MyPet) != Enums.eEntity.MyPet ||
            !power.FullName.StartsWith("Mastermind_Summon.", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Keep malformed rows in an actual upgrade visible to the diagnostic pass.
        // Checking only GrantPower would miss boosted grants and revoke-only rows.
        return power.Effects.Any(effect =>
            effect.EffectType is Enums.eEffectType.GrantPower or Enums.eEffectType.RevokePower);
    }

    private static IEnumerable<PetUpgradeOverlay> ReadUpgradeOverlaysFromImportedPower(
        IPower power,
        IReadOnlyDictionary<string, IPower> powersByFullName,
        ICollection<string> unsupportedBindings)
    {
        var changesByTarget = new Dictionary<string, UpgradeEffectChanges>(StringComparer.OrdinalIgnoreCase);

        foreach (var effect in power.Effects.Where(effect =>
                     effect.EffectType is Enums.eEffectType.GrantPower or Enums.eEffectType.RevokePower))
        {
            var changedPowerName = effect.EffectType == Enums.eEffectType.RevokePower
                ? !string.IsNullOrWhiteSpace(effect.RevokedPower) ? effect.RevokedPower : effect.Override
                : effect.Summon;
            if (string.IsNullOrWhiteSpace(changedPowerName))
            {
                AddUnsupported(unsupportedBindings,
                    $"Unsupported pet upgrade payload: {power.FullName} effect {effect.OmniSource} " +
                    $"has {effect.EffectType} without a changed power identity.");
                continue;
            }

            var expressions = effect.AdvancedConditions?.Rows.Select(row => row.RawExpression).ToArray() ?? [];
            var costumeNames = expressions
                .SelectMany(expression => TargetCostumeRegex.Matches(expression ?? string.Empty)
                    .Select(match => match.Groups[1].Value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (costumeNames.Length > 0)
            {
                // Current Homecoming costume-targeted Thugs payloads only change appearance.
                // Verify the compiled target rather than inferring that from its name.
                if (powersByFullName.TryGetValue(changedPowerName, out var costumePower) &&
                    IsCosmeticOnlyPetPower(costumePower))
                {
                    continue;
                }

                AddUnsupported(unsupportedBindings,
                    $"Unsupported pet upgrade costume binding: {power.FullName} effect {effect.OmniSource} " +
                    $"changes {changedPowerName} for [{string.Join(", ", costumeNames)}]; " +
                    "the changed power is missing or is not proven SetCostume-only.");
                continue;
            }

            var requiredModes = expressions
                .SelectMany(expression => TargetModeRegex.Matches(expression ?? string.Empty)
                    .Select(match => match.Groups[1].Value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (requiredModes.Length > 0)
            {
                AddUnsupported(unsupportedBindings,
                    $"Unsupported pet upgrade mode binding: {power.FullName} effect {effect.OmniSource} " +
                    $"changes {changedPowerName} only when the target has mode " +
                    $"[{string.Join(", ", requiredModes)}]; no source-owned mode-to-upgrade relation is available.");
                continue;
            }

            if (effect.AdvancedConditions?.Rows.Any(row => row.Link != AdvancedConditionLink.And ||
                    row.Negated || row.EvaluationMode != AdvancedConditionEvaluationMode.RuntimeTargetOnly) == true ||
                expressions.Any(expression =>
                {
                    var remaining = TargetVillainRegex.Replace(expression ?? string.Empty, string.Empty);
                    remaining = TargetEntTypeRegex.Replace(remaining, string.Empty);
                    remaining = TargetStateConditionRegex.Replace(remaining, string.Empty);
                    return Regex.IsMatch(remaining, @"[^\s()&]");
                }) ||
                expressions.SelectMany(expression => TargetVillainRegex.Matches(expression ?? string.Empty)
                        .Select(match => match.Groups[1].Value))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any())
            {
                AddUnsupported(unsupportedBindings,
                    $"Unsupported pet upgrade condition: {power.FullName} effect {effect.OmniSource} " +
                    $"uses [{string.Join(", ", expressions)}].");
                continue;
            }

            if (!powersByFullName.ContainsKey(changedPowerName))
            {
                AddUnsupported(unsupportedBindings,
                    $"Unsupported pet upgrade payload: {power.FullName} effect {effect.OmniSource} " +
                    $"changes {changedPowerName}, which is absent from the compiled power catalog.");
                continue;
            }

            Enums.eEffectType? requiredStateAttribute = null;
            var requiredStatePresent = false;
            foreach (var expression in expressions)
            {
                if (!TargetStateMentionRegex.IsMatch(expression ?? string.Empty))
                    continue;

                var matches = TargetStateConditionRegex.Matches(expression ?? string.Empty);
                if (matches.Count != 1 || requiredStateAttribute != null)
                {
                    AddUnsupported(unsupportedBindings,
                        $"Unsupported pet upgrade state condition: {power.FullName} effect {effect.OmniSource} " +
                        $"uses '{expression}'.");
                    requiredStateAttribute = Enums.eEffectType.None;
                    break;
                }

                requiredStateAttribute = matches[0].Groups[1].Value.Equals("Meter", StringComparison.OrdinalIgnoreCase)
                    ? Enums.eEffectType.Meter
                    : Enums.eEffectType.Rage;
                requiredStatePresent = matches[0].Groups[2].Value == ">";
            }
            if (requiredStateAttribute == Enums.eEffectType.None)
                continue;
            if (requiredStateAttribute != null && effect.EffectType == Enums.eEffectType.RevokePower)
            {
                AddUnsupported(unsupportedBindings,
                    $"Unsupported conditional pet upgrade revoke: {power.FullName} effect {effect.OmniSource}.");
                continue;
            }

            var targetEntityUid = TryResolveTargetEntityUid(expressions);
            if (string.IsNullOrWhiteSpace(targetEntityUid))
            {
                AddUnsupported(unsupportedBindings,
                    $"Unsupported pet upgrade target: {power.FullName} effect {effect.OmniSource} " +
                    $"changes {changedPowerName} without a resolvable pet identity.");
                continue;
            }

            if (!changesByTarget.TryGetValue(targetEntityUid, out var changes))
            {
                changes = new UpgradeEffectChanges();
                changesByTarget[targetEntityUid] = changes;
            }

            if (effect.EffectType == Enums.eEffectType.RevokePower)
            {
                changes.Revokes.Add(changedPowerName);
                continue;
            }

            changes.Grants.Add(new PetUpgradeGrantedPower
            {
                GrantedPowerFullName = changedPowerName,
                GrantKind = effect.GrantBoosted
                    ? PetGrantKind.GrantBoosted
                    : PetGrantKind.Grant,
                RequiredTargetStateAttribute = requiredStateAttribute,
                RequiredTargetStatePresent = requiredStatePresent
            });
        }

        return changesByTarget.Select(pair => new PetUpgradeOverlay
        {
            TargetEntityUid = pair.Key,
            UpgradePowerFullName = power.FullName,
            UpgradePowerDisplayName = power.DisplayName,
            GrantedPowers = pair.Value.Grants,
            RevokedPowerFullNames = pair.Value.Revokes.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray()
        });
    }

    private static bool IsCosmeticOnlyPetPower(IPower power)
    {
        return power.PowerType == Enums.ePowerType.Auto_ &&
               power.Effects.Length > 0 &&
               power.Effects.All(effect => effect.EffectType == Enums.eEffectType.SetCostume) &&
               (power is not Power concrete ||
                (concrete.ActivationEffectsRuntime.Length == 0 &&
                 string.IsNullOrWhiteSpace(concrete.PrimaryPayloadPowerKey)));
    }

    private static void AddUnsupported(ICollection<string> diagnostics, string message)
    {
        if (!diagnostics.Contains(message))
            diagnostics.Add(message);
    }

    private static string TryResolveTargetEntityUid(IEnumerable<string?>? expressions)
    {
        foreach (var expression in expressions ?? [])
        {
            var parsed = TryParseTargetEntityUid(expression);
            if (!string.IsNullOrWhiteSpace(parsed))
            {
                return parsed;
            }
        }

        return string.Empty;
    }

    private static string TryParseTargetEntityUid(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return string.Empty;
        }

        var match = TargetVillainRegex.Match(expression);
        if (match.Success)
        {
            return match.Groups[1].Value.Trim().Trim('"', '\'');
        }

        match = TargetEntTypeRegex.Match(expression);
        return match.Success
            ? match.Groups[1].Value.Trim().Trim('"', '\'')
            : string.Empty;
    }

    private static string GetPowerDisplayName(string powerFullName)
    {
        return DatabaseAPI.GetPowerByFullName(powerFullName)?.DisplayName ?? powerFullName;
    }
}
