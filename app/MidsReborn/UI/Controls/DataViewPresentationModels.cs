using System.Globalization;
using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.PlannerRulesets;
using MidsReborn.Data;

namespace Mids_Reborn.UI.Controls;

internal enum DataViewLayoutMode
{
    Narrow,
    Standard,
    Wide
}

internal static class DataViewResponsiveLayout
{
    internal const int StandardLogicalWidth = 360;
    internal const int WideLogicalWidth = 600;
    internal const int RestoreHysteresisLogical = 12;

    internal static DataViewLayoutMode Select(
        int availableDeviceWidth,
        float dpiScale,
        DataViewLayoutMode current,
        int measuredStandardLogicalWidth = StandardLogicalWidth,
        int measuredWideLogicalWidth = WideLogicalWidth)
    {
        var safeScale = dpiScale <= 0f ? 1f : dpiScale;
        var available = availableDeviceWidth / safeScale;
        var standard = Math.Max(StandardLogicalWidth, measuredStandardLogicalWidth);
        var wide = Math.Max(WideLogicalWidth, measuredWideLogicalWidth);

        return current switch
        {
            DataViewLayoutMode.Wide when available < wide =>
                available >= standard ? DataViewLayoutMode.Standard : DataViewLayoutMode.Narrow,
            DataViewLayoutMode.Standard when available < standard => DataViewLayoutMode.Narrow,
            DataViewLayoutMode.Standard when available >= wide + RestoreHysteresisLogical => DataViewLayoutMode.Wide,
            DataViewLayoutMode.Narrow when available >= wide + RestoreHysteresisLogical => DataViewLayoutMode.Wide,
            DataViewLayoutMode.Narrow when available >= standard + RestoreHysteresisLogical => DataViewLayoutMode.Standard,
            _ => current
        };
    }
}

internal static class DataViewDirectionText
{
    private static string DirectionLabel(string label)
    {
        var suffix = label.LastIndexOf(" (", StringComparison.Ordinal);
        return suffix >= 0 && label.EndsWith(" types)", StringComparison.OrdinalIgnoreCase)
            ? label[..suffix]
            : label;
    }

    internal static bool IsDebuff(string label) =>
        DirectionLabel(label).EndsWith(" Debuff", StringComparison.OrdinalIgnoreCase);

    private static bool IsPositiveNamedEffect(string label)
    {
        var named = DirectionLabel(label);
        return named.EndsWith(" Buff", StringComparison.OrdinalIgnoreCase) ||
               named.EndsWith(" Defense", StringComparison.OrdinalIgnoreCase) ||
               named.EndsWith(" Resistance", StringComparison.OrdinalIgnoreCase) ||
               named.EndsWith(" Elusivity", StringComparison.OrdinalIgnoreCase) ||
               named.EndsWith(" Strength", StringComparison.OrdinalIgnoreCase) ||
               named is "To Hit" or "Accuracy" or "Recovery" or "Regeneration" or "Recharge Speed";
    }

    internal static bool MatchesDirection(string label, double value) =>
        (IsDebuff(label) && value <= 0d) ||
        (IsPositiveNamedEffect(label) && value >= 0d);

    private static double DisplayAmount(string label, double value) =>
        MatchesDirection(label, value) ? Math.Abs(value) : value;

    internal static string FormatAmount(string label, double value, bool signPositive = false)
    {
        // The terminal word names the direction. Earlier words may describe a
        // different stat (e.g. "Defense Debuff Resistance"). Keep a sign
        // if a base/secondary contribution actually opposes that direction.
        var magnitude = MatchesDirection(label, value);
        var displayed = DisplayAmount(label, value);
        var formatted = PowerOutcomePresentationBuilder.FormatNumber(displayed);
        return (signPositive || IsDebuff(label) || IsPositiveNamedEffect(label)) && !magnitude && value > 0.000001d
            ? "+" + formatted
            : formatted;
    }

    internal static string FormatModifiedValue(string label, double baseValue, double buildValue, string unit) =>
        PowerOutcomePresentationBuilder.FormatModifiedValue(
            DisplayAmount(label, baseValue), DisplayAmount(label, buildValue), unit);

    internal static string FormatSourceChange(string label, double signedChange, string unit) =>
        PowerOutcomePresentationBuilder.FormatModifiedValue(
            0d, IsDebuff(label) ? -signedChange : signedChange, unit);
}

internal enum PowerEffectScope
{
    All,
    Self,
    Allies,
    Enemies,
    Mixed,
    Unspecified
}

internal sealed record PowerEffectContributionPresentation(
    string SourceName,
    string Subtype,
    double Amount,
    string Unit,
    string Recipient,
    float DurationSeconds,
    float Probability,
    string Condition,
    Enums.eStacking Stacking,
    string SourceIdentity,
    int NominalTicks = 1,
    float EffectiveTicks = 1f,
    float ApplicationPeriodSeconds = 0f,
    bool CancelOnMiss = false);

internal sealed record PowerEffectRowPresentation(
    string StableKey,
    Enums.eEffectType EffectType,
    DataViewSemanticColorRole ColorRole,
    string Label,
    string ValueText,
    string BaseText,
    PowerEffectScope Scope,
    IReadOnlyList<string> SubtypeChips,
    IReadOnlyList<string> ContextChips,
    string TooltipText,
    IReadOnlyList<PowerEffectContributionPresentation> Contributions,
    PowerDamageEffectPresentation? Damage = null);

internal sealed record PowerDamageEffectPresentation(
    string Target,
    float DurationSeconds,
    int Ticks,
    float PeriodSeconds,
    float Chance,
    bool IsCriticalBonus = false,
    string? CriticalName = null,
    float CriticalChance = 0f,
    double CriticalTriggerAmount = 0d,
    double CriticalDisplayedAmount = 0d);

internal sealed record PowerEffectGroupPresentation(
    string Title,
    IReadOnlyList<PowerEffectRowPresentation> Rows);

/// <summary>
/// Builds the compact, player-facing EFFECTS model. This is the only Data View
/// presentation layer that inspects resolved effects; the controls render this
/// model and never regroup or recalculate effect records themselves.
/// </summary>
internal static class PowerEffectPresentationBuilder
{
    private const double Epsilon = 0.000001d;
    private static readonly Enums.eDamage[] DamageVectors =
    [
        Enums.eDamage.Smashing, Enums.eDamage.Lethal, Enums.eDamage.Fire, Enums.eDamage.Cold,
        Enums.eDamage.Energy, Enums.eDamage.Negative, Enums.eDamage.Toxic, Enums.eDamage.Psionic
    ];
    private static readonly Enums.eDamage[] PositionVectors =
        [Enums.eDamage.Melee, Enums.eDamage.Ranged, Enums.eDamage.AoE];
    private static readonly Enums.eDamage[] AllDefenseVectors = [..DamageVectors, ..PositionVectors];

    private readonly record struct SemanticKey(
        string Category,
        Enums.eEffectType EffectType,
        Enums.eAspect Aspect,
        Enums.eEffectType Modifies,
        Enums.eDamage Vector,
        Enums.eMez MezType,
        int Direction,
        string Unit,
        Enums.eToWho Recipient,
        PowerEffectScope Scope,
        int DurationMillis,
        int ApplicationPeriodMillis,
        int NominalTicks,
        bool CancelOnMiss,
        bool CriticalDamage,
        int DelayMillis,
        int ProbabilityBasisPoints,
        string Condition,
        Enums.eStacking Stacking,
        bool EnhancementEffect,
        bool PseudoPetSource,
        bool ConditionalPseudoPetSource);

    private sealed record IndexedEffect(IEffect Effect, IEffect? BaseEffect, int SourceIndex);

    internal static IReadOnlyList<PowerEffectGroupPresentation> Build(IPower basePower, IPower enhancedPower)
        => BuildCore(basePower, enhancedPower, null);

    private static IReadOnlyList<PowerEffectGroupPresentation> BuildCore(
        IPower basePower,
        IPower enhancedPower,
        PowerEntry? buildEntry)
    {
        var allBindings = PowerEntry.GetPlannerInputBindings(basePower);
        var derivedBindings = (buildEntry == null
                ? allBindings.Take(0)
                : allBindings.Where(binding => binding.Kind == "derived-grant-count"))
            .ToArray();
        var resolved = enhancedPower.Effects
            .Select((effect, index) => new IndexedEffect(effect, ResolveBaseEffect(basePower, effect, index), index))
            .Where(item => IsPlayerFacing(item.Effect))
            .Where(item => !derivedBindings.Any(binding => PowerEntry.BindingMatchesSource(
                binding.PowerKey,
                binding.SourceSelector,
                item.Effect.OmniSource)))
            .ToArray();

        var grouped = resolved
            .GroupBy(item => CreateKey(enhancedPower, item.Effect))
            .Select(group => (Key: group.Key, Effects: group.ToArray(), Built: BuildRow(enhancedPower, group.Key, group.ToArray())))
            .Where(group => group.Built.HasValue)
            .ToArray();

        // A tagged critical is an extra roll on its matching damage payload, not
        // another independent hit. Never fold an ordinary chance proc into it.
        var absorbed = new HashSet<int>();
        var rows = new List<(SemanticKey Key, PowerEffectRowPresentation Row)>();
        for (var index = 0; index < grouped.Length; index++)
        {
            if (absorbed.Contains(index)) continue;
            var current = grouped[index];
            if (IsCriticalGroup(current.Effects))
            {
                // Orphaned criticals remain visible instead of disappearing.
                var matchingBases = grouped.Where(candidate => !IsCriticalGroup(candidate.Effects) &&
                    DamagePairMatches(candidate, current)).ToArray();
                if (matchingBases.Length == 1 &&
                    grouped.Count(candidate => IsCriticalGroup(candidate.Effects) &&
                        DamagePairMatches(matchingBases[0], candidate)) == 1)
                    continue;
            }

            var row = current.Built!.Value.Row;
            if (row.Damage != null && !IsCriticalGroup(current.Effects))
            {
                var matches = grouped.Select((candidate, candidateIndex) => (candidate, candidateIndex))
                    .Where(pair => IsCriticalGroup(pair.candidate.Effects) && DamagePairMatches(current, pair.candidate) &&
                        grouped.Count(candidate => !IsCriticalGroup(candidate.Effects) &&
                            DamagePairMatches(candidate, pair.candidate)) == 1)
                    .ToArray();
                if (matches.Length == 1)
                {
                    var critical = matches[0];
                    var effect = critical.candidate.Effects[0].Effect;
                    var trigger = critical.candidate.Effects.Sum(item =>
                        (double)Power.GetDamageEffectTriggerTotal(item.Effect, enhancedPower, absolute: true, applyReturnScaling: false));
                    var displayed = critical.candidate.Effects.Sum(item => PresentationAmount(enhancedPower, item.Effect));
                    var criticalName = effect.EffectTags?.Any(tag => tag.Contains("SentCrit", StringComparison.OrdinalIgnoreCase)) == true
                        ? "Opportunity critical"
                        : "Critical Hit";
                    var periodic = row.Damage.DurationSeconds > 0f;
                    var triggerPerEvent = periodic ? trigger / Math.Max(1, row.Damage.Ticks) : trigger;
                    var resultLabel = MidsContext.Config.DamageMath.Calculate switch
                    {
                        ConfigData.EDamageMath.Average => "expected bonus",
                        ConfigData.EDamageMath.Minimum => "minimum bonus",
                        _ => "maximum bonus"
                    };
                    var criticalSummary = $"{criticalName}: {PowerOutcomePresentationBuilder.FormatNumber(effect.Probability * 100f)}% chance" +
                        (periodic ? " per tick" : string.Empty) +
                        $" · +{PowerOutcomePresentationBuilder.FormatNumber(triggerPerEvent)}" +
                        (periodic ? " per critical tick" : " when it triggers") +
                        $" · +{PowerOutcomePresentationBuilder.FormatNumber(displayed)} {resultLabel}";
                    row = row with
                    {
                        Damage = row.Damage with
                        {
                            CriticalName = criticalName,
                            CriticalChance = effect.Probability,
                            CriticalTriggerAmount = trigger,
                            CriticalDisplayedAmount = displayed
                        },
                        TooltipText = row.TooltipText + "\r\n" + criticalSummary,
                        Contributions = row.Contributions.Concat(critical.candidate.Built!.Value.Row.Contributions).ToArray()
                    };
                    absorbed.Add(critical.candidateIndex);
                }
            }
            rows.Add((current.Key, row));
        }

        return CollapseUniformVectorRows(rows)
            .GroupBy(item => item.Key.Category, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => CategoryOrder(group.Key))
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new PowerEffectGroupPresentation(
                group.Key,
                group.Select(item => item.Row)
                    .OrderBy(row => EffectRowOrder(row.Label))
                    .ThenBy(row => row.Label, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(row => row.StableKey, StringComparer.Ordinal)
                    .ToArray()))
            .ToArray();
    }

    private static IReadOnlyList<(SemanticKey Key, PowerEffectRowPresentation Row)> CollapseUniformVectorRows(
        IReadOnlyList<(SemanticKey Key, PowerEffectRowPresentation Row)> rows)
    {
        var result = new List<(SemanticKey Key, PowerEffectRowPresentation Row)>(rows.Count);
        var consumed = new HashSet<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (consumed.Contains(index)) continue;
            var current = rows[index];
            var positional = current.Key.Vector is Enums.eDamage.Melee or Enums.eDamage.Ranged or Enums.eDamage.AoE;
            if (current.Key.EffectType is not (Enums.eEffectType.Defense or Enums.eEffectType.Resistance) ||
                !AllDefenseVectors.Contains(current.Key.Vector) ||
                positional && current.Key.EffectType != Enums.eEffectType.Defense)
            {
                result.Add(current);
                continue;
            }

            var matching = Enumerable.Range(index, rows.Count - index)
                .Where(candidateIndex => !consumed.Contains(candidateIndex))
                .Select(candidateIndex => (Index: candidateIndex, Item: rows[candidateIndex]))
                .Where(candidate => (candidate.Item.Key with { Vector = Enums.eDamage.None }) ==
                    (current.Key with { Vector = Enums.eDamage.None }) &&
                    candidate.Item.Row.ValueText == current.Row.ValueText &&
                    candidate.Item.Row.BaseText == current.Row.BaseText &&
                    Math.Abs(candidate.Item.Row.Contributions.Sum(contribution => contribution.Amount) -
                        current.Row.Contributions.Sum(contribution => contribution.Amount)) < 0.0001d)
                .ToArray();
            var allDefense = current.Key.EffectType == Enums.eEffectType.Defense &&
                AllDefenseVectors.All(vector => matching.Any(candidate => candidate.Item.Key.Vector == vector));
            var vectors = allDefense ? AllDefenseVectors : positional ? PositionVectors : DamageVectors;
            var peers = matching.Where(candidate => vectors.Contains(candidate.Item.Key.Vector)).ToArray();
            if (peers.Length < 2)
            {
                result.Add(current);
                continue;
            }

            foreach (var peer in peers) consumed.Add(peer.Index);
            var allVectors = vectors.All(vector => peers.Any(peer => peer.Item.Key.Vector == vector));
            var kind = current.Key.EffectType == Enums.eEffectType.Defense ? "Defense" : "Resistance";
            var direction = current.Key.Direction < 0 ? " Debuff" : string.Empty;
            var label = allDefense ? "All Defense" : allVectors
                ? !positional
                    ? kind == "Resistance" ? "All Resistance" : "All Damage-Type Defense"
                    : "All Positional Defense"
                : (positional ? "Positional " : string.Empty) + kind;
            label += direction;
            if (!allVectors) label += $" ({peers.Length} types)";
            var contributions = peers.SelectMany(peer => peer.Item.Row.Contributions).ToArray();
            var merged = current.Row with
            {
                StableKey = "uniform|" + string.Join("|", peers.Select(peer => peer.Item.Row.StableKey)
                    .OrderBy(key => key, StringComparer.Ordinal)),
                Label = label,
                SubtypeChips = [],
                TooltipText = BuildTooltip(label, contributions),
                Contributions = contributions
            };
            result.Add((current.Key, merged));
        }

        return result;
    }

    private static bool IsCriticalGroup(IReadOnlyList<IndexedEffect> effects) =>
        effects.Count > 0 && effects.All(item => IsCriticalDamage(item.Effect));

    private static bool IsCriticalDamage(IEffect effect) =>
        effect.EffectType == Enums.eEffectType.Damage && !effect.isEnhancementEffect &&
        effect.EffectTags?.Any(tag => tag.Contains("SentCrit", StringComparison.OrdinalIgnoreCase) ||
                tag.Contains("ScrapperCrit", StringComparison.OrdinalIgnoreCase) ||
                tag.StartsWith("Crit", StringComparison.OrdinalIgnoreCase) ||
                tag.Contains("Critical", StringComparison.OrdinalIgnoreCase)) == true;

    private static bool DamagePairMatches(
        (SemanticKey Key, IndexedEffect[] Effects, (string Category, PowerEffectRowPresentation Row)? Built) baseGroup,
        (SemanticKey Key, IndexedEffect[] Effects, (string Category, PowerEffectRowPresentation Row)? Built) criticalGroup)
    {
        var left = baseGroup.Key;
        var right = criticalGroup.Key;
        if (left.EffectType != Enums.eEffectType.Damage || right.EffectType != Enums.eEffectType.Damage ||
            left.Vector != right.Vector || left.Aspect != right.Aspect || left.Scope != right.Scope ||
            left.Recipient != right.Recipient || left.DurationMillis != right.DurationMillis ||
            left.DelayMillis != right.DelayMillis || left.Direction != right.Direction ||
            baseGroup.Effects.Length != 1 || criticalGroup.Effects.Length != 1)
            return false;

        var baseEffect = baseGroup.Effects[0].Effect;
        var criticalEffect = criticalGroup.Effects[0].Effect;
        return baseEffect.Probability >= 0.9999f &&
               baseEffect.PvMode == criticalEffect.PvMode &&
               baseEffect.CancelOnMiss == criticalEffect.CancelOnMiss &&
               Math.Abs(Power.GetDamageEffectApplicationPeriod(baseEffect) -
                        Power.GetDamageEffectApplicationPeriod(criticalEffect)) < 0.0001f &&
               Power.GetDamageEffectNominalTicks(baseEffect) == Power.GetDamageEffectNominalTicks(criticalEffect) &&
               string.Equals(baseEffect.PowerFullName, criticalEffect.PowerFullName, StringComparison.OrdinalIgnoreCase);
    }

    internal static IReadOnlyList<PowerEffectGroupPresentation> Build(
        IPower basePower,
        IPower enhancedPower,
        PowerEntry? buildEntry)
    {
        var groups = BuildCore(basePower, enhancedPower, buildEntry).ToList();
        if (buildEntry == null) return groups;

        var descriptors = PowerEntry.GetPlannerInputs(basePower)
            .ToDictionary(input => input.Key, StringComparer.Ordinal);
        foreach (var binding in PowerEntry.GetPlannerInputBindings(basePower)
                     .Where(binding => binding.Kind == "derived-grant-count" &&
                                       binding.GrantCount > 0 &&
                                       descriptors.ContainsKey(binding.InputKey)))
        {
            var descriptor = descriptors[binding.InputKey];
            var inputValue = Math.Clamp(
                buildEntry.PlannerInputs.GetValueOrDefault(descriptor.Key, descriptor.DefaultValue),
                descriptor.Minimum,
                descriptor.Maximum);
            if (inputValue < binding.Minimum ||
                binding.MaximumExclusive.HasValue && inputValue >= binding.MaximumExclusive.Value)
            {
                continue;
            }

            var grantedPowerName = DataKey.TryParse(binding.GrantedPowerKey, out var grantedKey)
                ? grantedKey.Identity
                : string.Empty;
            var variableSourceName = DatabaseSessionManager.Instance.Current.RuntimePlannerState
                .ResolveVariableSourcePower(grantedPowerName);
            var assumedEntry = MidsContext.Character?.CurrentBuild?.Powers.FirstOrDefault(entry =>
                entry?.Power?.FullName.Equals(variableSourceName, StringComparison.OrdinalIgnoreCase) == true);
            var assumed = assumedEntry?.VariableValue ?? 0;
            var maximum = assumedEntry?.Power?.VariableMax > assumedEntry?.Power?.VariableMin
                ? assumedEntry.Power.VariableMax
                : Math.Max(assumed, 5);
            var projected = Math.Min(maximum, assumed + binding.GrantCount);
            var resourceName = string.IsNullOrWhiteSpace(variableSourceName)
                ? string.IsNullOrWhiteSpace(grantedPowerName)
                ? "Resource"
                    : FriendlyPowerName(grantedPowerName)
                : FriendlyPowerName(variableSourceName);
            var unit = string.IsNullOrWhiteSpace(descriptor.Unit) ? string.Empty : $" {descriptor.Unit}";
            var detail = $"Grants {binding.GrantCount} {(binding.GrantCount == 1 ? "stack" : "stacks")} at {inputValue}{unit}" +
                         $" · Assumed before activation: {assumed} · Projected after activation: {projected}";
            var contribution = new PowerEffectContributionPresentation(
                basePower.DisplayName,
                resourceName,
                binding.GrantCount,
                "stacks",
                "self",
                0f,
                1f,
                $"{descriptor.Label}: {inputValue}{unit}",
                Enums.eStacking.Yes,
                $"{binding.PowerKey}|{binding.SourceSelector}");
            var row = new PowerEffectRowPresentation(
                $"derived-grant|{binding.InputKey}|{binding.PowerKey}|{binding.SourceSelector}",
                Enums.eEffectType.GrantPower,
                DataViewSemanticColors.ForEffect(
                    Enums.eEffectType.GrantPower,
                    Enums.eEffectType.None,
                    Enums.eMez.None,
                    1),
                resourceName,
                $"+{binding.GrantCount} {(binding.GrantCount == 1 ? "stack" : "stacks")}",
                string.Empty,
                PowerEffectScope.Self,
                [resourceName],
                [$"{inputValue}{unit} · {assumed} → {projected}"],
                detail,
                [contribution]);
            const string groupTitle = "Status / Special";
            var groupIndex = groups.FindIndex(group =>
                group.Title.Equals(groupTitle, StringComparison.OrdinalIgnoreCase));
            if (groupIndex < 0)
            {
                groups.Add(new PowerEffectGroupPresentation(groupTitle, [row]));
            }
            else
            {
                groups[groupIndex] = groups[groupIndex] with
                {
                    Rows = groups[groupIndex].Rows.Append(row).ToArray()
                };
            }
        }

        return groups
            .OrderBy(group => CategoryOrder(group.Title))
            .ThenBy(group => group.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static (string Category, PowerEffectRowPresentation Row)? BuildRow(
        IPower owner,
        SemanticKey key,
        IReadOnlyList<IndexedEffect> effects)
    {
        var enhancedAmount = effects.Sum(item => PresentationAmount(owner, item.Effect));
        var baseAmount = effects.Sum(item => item.BaseEffect == null ? 0d : PresentationAmount(owner, item.BaseEffect));
        if (Math.Abs(enhancedAmount) <= Epsilon &&
            key.EffectType is not (Enums.eEffectType.EntCreate or Enums.eEffectType.EntCreate_x or
                Enums.eEffectType.GrantPower or Enums.eEffectType.RevokePower or Enums.eEffectType.ExecutePower))
        {
            return null;
        }

        var contributions = effects
            .Select(item => BuildContribution(owner, item))
            .OrderBy(item => item.Subtype, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.SourceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.SourceIdentity, StringComparer.Ordinal)
            .ToArray();
        var subtypeChips = contributions
            .Select(item => item.Subtype)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var context = BuildContextChips(key);
        var label = BuildLabel(key, enhancedAmount);
        var value = key.EffectType == Enums.eEffectType.DamageBuff
                ? BuildDamageBuffValue(effects, label, baseValues: false)
                : BuildValueText(key, enhancedAmount, effects, label);
        var baseText = Math.Abs(baseAmount - enhancedAmount) > Epsilon
            ? key.EffectType == Enums.eEffectType.DamageBuff
                ? BuildDamageBuffValue(effects, label, baseValues: true)
                : BuildValueText(key, baseAmount, effects, label)
            : string.Empty;
        var stableKey = string.Join("|",
            key.Category,
            key.EffectType,
            key.Aspect,
            key.Modifies,
            key.Vector,
            key.MezType,
            key.Direction,
            key.Unit,
            key.Recipient,
            key.Scope,
            key.DurationMillis,
            key.ApplicationPeriodMillis,
            key.NominalTicks,
            key.CancelOnMiss,
            key.CriticalDamage,
            key.DelayMillis,
            key.ProbabilityBasisPoints,
            key.Condition,
            key.Stacking,
            key.EnhancementEffect,
            key.PseudoPetSource,
            key.ConditionalPseudoPetSource);

        var damage = key.EffectType == Enums.eEffectType.Damage && effects.Count > 0
            ? BuildDamagePresentation(owner, effects[0].Effect)
            : null;
        return (key.Category, new PowerEffectRowPresentation(
            stableKey,
            key.EffectType,
            DataViewSemanticColors.ForEffect(key.EffectType, key.Modifies, key.MezType,
                key.EffectType == Enums.eEffectType.MezProtect ? 1 : key.Direction),
            label,
            value,
            baseText,
            key.Scope,
            subtypeChips,
            context,
            BuildTooltip(label, contributions, key.EffectType == Enums.eEffectType.MezProtect) +
            (key.ConditionalPseudoPetSource
                ? "\r\n\r\nThis pseudo-pet effect requires an in-game trigger or target. Its occurrence is not assumed in ordinary build totals."
                : string.Empty),
            contributions,
            damage));
    }

    private static PowerDamageEffectPresentation BuildDamagePresentation(IPower owner, IEffect effect)
    {
        var target = ResolveScope(owner, effect) switch
            {
                PowerEffectScope.Self => "Self",
                PowerEffectScope.Allies => "Ally",
                // One effect row describes what happens to each affected foe,
                // regardless of whether the activation is single-target or AoE.
                PowerEffectScope.Enemies => "Foe",
                PowerEffectScope.Mixed => "Mixed",
                _ => "Target"
            };
        return new PowerDamageEffectPresentation(
            target, Math.Max(0f, effect.Duration), Power.GetDamageEffectNominalTicks(effect),
            Power.GetDamageEffectApplicationPeriod(effect), Math.Clamp(effect.Probability, 0f, 1f),
            IsCriticalDamage(effect));
    }

    private static string BuildDamageBuffValue(IReadOnlyList<IndexedEffect> effects, string label, bool baseValues)
    {
        // Damage-type bonuses apply independently. Eight +33% types are not a +264% buff.
        // Contributions to the same type remain additive and fully described in the tooltip.
        var amounts = effects.GroupBy(item => item.Effect.DamageType)
            .ToDictionary(group => group.Key, group => group.Sum(item =>
                baseValues ? item.BaseEffect == null ? 0d : NativeAmount(item.BaseEffect) : NativeAmount(item.Effect)));
        var all = amounts.GetValueOrDefault(Enums.eDamage.None);
        var typed = amounts.Where(pair => pair.Key != Enums.eDamage.None).Select(pair => pair.Value + all).ToArray();
        if (typed.Length == 0) return $"{DataViewDirectionText.FormatAmount(label, all, signPositive: true)}%";
        var displayed = typed.Select(amount => new
            {
                Actual = amount,
                Magnitude = DataViewDirectionText.MatchesDirection(label, amount) ? Math.Abs(amount) : amount
            })
            .OrderBy(item => item.Magnitude).ToArray();
        var low = displayed[0];
        var high = displayed[^1];
        return Math.Abs(high.Magnitude - low.Magnitude) <= Epsilon
            ? $"{DataViewDirectionText.FormatAmount(label, low.Actual, signPositive: true)}%"
            : $"{DataViewDirectionText.FormatAmount(label, low.Actual, signPositive: true)}% to {DataViewDirectionText.FormatAmount(label, high.Actual, signPositive: true)}%";
    }

    private static SemanticKey CreateKey(IPower owner, IEffect effect)
    {
        // Negative Current mez offsets incoming magnitude. The calculation layer
        // already treats it as protection; mirror that meaning in the Effects tab.
        var presentationType = effect.EffectType switch
        {
            Enums.eEffectType.Mez when effect.Aspect == Enums.eAspect.Cur && effect.BuffedMag < -Epsilon =>
                Enums.eEffectType.MezProtect,
            Enums.eEffectType.MezProtect when effect.Aspect == Enums.eAspect.Res =>
                Enums.eEffectType.MezResist,
            Enums.eEffectType.EnduranceDiscount or Enums.eEffectType.Heal when effect.Aspect == Enums.eAspect.Res =>
                Enums.eEffectType.ResEffect,
            _ => effect.EffectType
        };
        var modifies = presentationType == Enums.eEffectType.ResEffect && effect.EffectType != Enums.eEffectType.ResEffect
            ? effect.EffectType
            : effect.ETModifies;
        var unit = ResolveUnit(effect);
        var amount = NativeAmount(effect);
        return new SemanticKey(
            ResolveCategory(presentationType, modifies),
            presentationType,
            effect.Aspect,
            presentationType is Enums.eEffectType.Enhancement or Enums.eEffectType.ResEffect
                ? modifies
                : Enums.eEffectType.None,
            presentationType is Enums.eEffectType.Damage or Enums.eEffectType.Defense or Enums.eEffectType.Resistance or Enums.eEffectType.Elusivity ||
            presentationType == Enums.eEffectType.ResEffect && modifies == Enums.eEffectType.Defense
                ? effect.DamageType
                : Enums.eDamage.None,
            presentationType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect or Enums.eEffectType.MezResist
                ? effect.MezType
                : Enums.eMez.None,
            amount < -Epsilon ? -1 : amount > Epsilon ? 1 : 0,
            unit,
            effect.ToWho,
            ResolveScope(owner, effect),
            (int)Math.Round(Math.Max(0f, effect.Duration) * 1000f),
            presentationType == Enums.eEffectType.Damage
                ? (int)Math.Round(Power.GetDamageEffectApplicationPeriod(effect) * 1000f)
                : 0,
            presentationType == Enums.eEffectType.Damage ? Power.GetDamageEffectNominalTicks(effect) : 0,
            presentationType == Enums.eEffectType.Damage && effect.CancelOnMiss,
            IsCriticalDamage(effect),
            (int)Math.Round(Math.Max(0f, effect.DelayedTime) * 1000f),
            (int)Math.Round(Math.Clamp(effect.Probability, 0f, 1f) * 10000f),
            effect.ConditionIdentity ?? string.Empty,
            effect.Stacking,
            effect.isEnhancementEffect,
            effect.HasResolvedEffectKind(PlannerResolvedEffectKind.PseudoPetChild) ||
                (effect.EffectType is Enums.eEffectType.EntCreate or Enums.eEffectType.EntCreate_x) &&
                effect.nSummon >= 0 && effect.nSummon < DatabaseAPI.Database.Entities.Length &&
                DatabaseAPI.Database.Entities[effect.nSummon].IsPseudoPet,
            effect.HasResolvedEffectKind(PlannerResolvedEffectKind.ConditionalPseudoPetChild));
    }

    private static IEffect? ResolveBaseEffect(IPower basePower, IEffect enhancedEffect, int preferredIndex)
    {
        if (preferredIndex >= 0 && preferredIndex < basePower.Effects.Length &&
            CompatibleSource(basePower.Effects[preferredIndex], enhancedEffect))
        {
            return basePower.Effects[preferredIndex];
        }

        return basePower.Effects.FirstOrDefault(candidate => CompatibleSource(candidate, enhancedEffect));
    }

    private static bool CompatibleSource(IEffect left, IEffect right)
    {
        if (left.UniqueID != 0 && right.UniqueID != 0 && left.UniqueID == right.UniqueID)
        {
            return true;
        }

        return left.EffectType == right.EffectType &&
               left.Aspect == right.Aspect &&
               left.ETModifies == right.ETModifies &&
               left.DamageType == right.DamageType &&
               left.MezType == right.MezType &&
               left.ToWho == right.ToWho &&
               left.Stacking == right.Stacking &&
               string.Equals(left.ConditionIdentity, right.ConditionIdentity, StringComparison.Ordinal) &&
               string.Equals(left.EffectId, right.EffectId, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlayerFacing(IEffect effect)
    {
        if (!effect.PvXInclude() || effect.Probability <= 0f)
        {
            return false;
        }

        if (effect.HasResolvedEffectKind(PlannerResolvedEffectKind.ConditionalPseudoPetChild))
        {
            if (PlannerEffectSourceSupport.IsSuppressedByScenario(effect) ||
                PlannerEffectSourceSupport.ShouldSuppressFallbackEffect(effect))
            {
                return false;
            }
        }
        else if (!effect.CanInclude())
        {
            return false;
        }

        // A resistance-aspect modifier is not direct damage, even when an
        // older package typed it as Damage.
        if (effect.EffectType == Enums.eEffectType.Damage &&
            effect.Aspect == Enums.eAspect.Res)
            return false;

        return effect.EffectType is not (Enums.eEffectType.None or Enums.eEffectType.Null or
            Enums.eEffectType.NullBool or Enums.eEffectType.DesignerStatus or Enums.eEffectType.ViewAttrib);
    }

    private static PowerEffectContributionPresentation BuildContribution(IPower owner, IndexedEffect item)
    {
        var effect = item.Effect;
        var source = FirstNonEmpty(
            effect.Enhancement?.Name,
            FriendlyPowerName(effect.PowerFullName),
            owner.DisplayName,
            FriendlyPowerName(effect.OmniSource));
        var condition = DescribeConditions(effect.AdvancedConditions);
        if (string.IsNullOrWhiteSpace(condition) && !string.IsNullOrWhiteSpace(effect.ConditionIdentity))
        {
            // ConditionIdentity is compiled evaluator syntax and is retained only
            // as part of the semantic grouping key. It must never become UI text.
            condition = "special combat requirements are met";
        }
        return new PowerEffectContributionPresentation(
            source,
            ResolveSubtype(effect),
            PresentationAmount(owner, effect),
            ResolveUnit(effect),
            ResolveRecipient(owner, effect),
            Math.Max(0f, effect.Duration),
            Math.Clamp(effect.Probability, 0f, 1f),
            condition,
            effect.Stacking,
            $"{FirstNonEmpty(effect.PowerFullName, owner.FullName)}|{effect.EffectId}|{effect.UniqueID}|{item.SourceIndex}",
            effect.EffectType == Enums.eEffectType.Damage ? Power.GetDamageEffectNominalTicks(effect) : 1,
            effect.EffectType == Enums.eEffectType.Damage ? Power.GetDamageEffectEffectiveTicks(effect) : 1f,
            effect.EffectType == Enums.eEffectType.Damage ? Power.GetDamageEffectApplicationPeriod(effect) : 0f,
            effect.EffectType == Enums.eEffectType.Damage && effect.CancelOnMiss);
    }

    private static string BuildTooltip(
        string label,
        IReadOnlyList<PowerEffectContributionPresentation> contributions,
        bool protectionMagnitude = false)
    {
        var lines = new List<string>();
        // The presentation keeps every contribution for provenance, but the player-facing
        // tooltip explains the additive result by subtype. Listing one line per database
        // effect would merely recreate the rejected raw-record view in a tooltip.
        var subtypeTotals = contributions
            .GroupBy(contribution =>
                $"{(string.IsNullOrWhiteSpace(contribution.Subtype) ? label : contribution.Subtype)}\u001f{contribution.Unit}",
                StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group.First();
                return new
                {
                    Subtype = string.IsNullOrWhiteSpace(first.Subtype) ? label : first.Subtype,
                    first.Unit,
                    Amount = group.Sum(contribution => contribution.Amount)
                };
            })
            .OrderBy(item => item.Subtype, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var subtotal in subtypeTotals)
        {
            var displayed = protectionMagnitude ? Math.Abs(subtotal.Amount) : subtotal.Amount;
            lines.Add($"{subtotal.Subtype}: {DataViewDirectionText.FormatAmount(label, displayed, signPositive: !protectionMagnitude)}{UnitSuffix(subtotal.Unit)}");
        }

        var recipients = contributions.Select(contribution => FriendlyRecipient(contribution.Recipient))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var durations = contributions.Where(contribution => contribution.DurationSeconds > 0f)
            .Select(contribution => $"{PowerOutcomePresentationBuilder.FormatNumber(contribution.DurationSeconds)} s")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var chances = contributions.Where(contribution => contribution.Probability < 0.9999f)
            .Select(contribution => $"{PowerOutcomePresentationBuilder.FormatNumber(contribution.Probability * 100f)}%")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var conditions = contributions.Select(contribution => contribution.Condition)
            .Where(condition => !string.IsNullOrWhiteSpace(condition))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var stacking = contributions.All(contribution => contribution.Stacking == Enums.eStacking.Yes)
            ? "Can stack"
            : contributions.All(contribution => contribution.Stacking != Enums.eStacking.Yes)
                ? "Does not stack with itself"
                : "Stacking varies by contribution";

        lines.Add(string.Empty);
        lines.Add($"Recipient: {string.Join(", ", recipients)}" +
                  (durations.Length > 0 ? $"  ·  Duration: {string.Join(", ", durations)}" : string.Empty) +
                  (chances.Length > 0 ? $"  ·  Chance: {string.Join(", ", chances)}" : string.Empty));
        if (conditions.Length > 0)
        {
            lines.Add($"Applies when: {string.Join("; ", conditions)}");
        }
        foreach (var timing in contributions
                     .Where(contribution => contribution.NominalTicks > 1 || contribution.ApplicationPeriodSeconds > Epsilon)
                     .GroupBy(contribution => string.Join("|",
                         contribution.NominalTicks,
                         contribution.EffectiveTicks.ToString("R", CultureInfo.InvariantCulture),
                         contribution.ApplicationPeriodSeconds.ToString("R", CultureInfo.InvariantCulture),
                         contribution.Probability.ToString("R", CultureInfo.InvariantCulture),
                         contribution.CancelOnMiss))
                     .Select(group => group.First()))
        {
            var period = timing.ApplicationPeriodSeconds > Epsilon
                ? $" every {PowerOutcomePresentationBuilder.FormatNumber(timing.ApplicationPeriodSeconds)} s"
                : string.Empty;
            var chance = timing.Probability < 0.9999f
                ? $" · {PowerOutcomePresentationBuilder.FormatNumber(timing.Probability * 100f)}% chance per tick"
                : string.Empty;
            var mode = MidsContext.Config.DamageMath.Calculate switch
            {
                ConfigData.EDamageMath.Average =>
                    $" · {PowerOutcomePresentationBuilder.FormatNumber(timing.EffectiveTicks)} expected ticks",
                ConfigData.EDamageMath.Max when timing.Probability < 0.9999f => " · maximum includes every nominal tick",
                ConfigData.EDamageMath.Minimum when timing.Probability < 0.9999f => " · minimum excludes non-guaranteed ticks",
                _ => string.Empty
            };
            var stop = timing.CancelOnMiss ? " · stops after the first miss" : string.Empty;
            lines.Add($"Timing: {timing.NominalTicks} nominal ticks{period}{chance}{mode}{stop}");
        }
        lines.Add($"Stacking: {stacking}");

        var sources = contributions.Select(contribution => contribution.SourceName)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (sources.Length == 1)
        {
            lines.Add(contributions.Count == 1
                ? $"Source: {sources[0]}"
                : $"Combined from {contributions.Count} effects in {sources[0]}");
        }
        else
        {
            lines.Add($"Combined from {contributions.Count} effects across {sources.Length} sources");
            var visibleSources = sources.Take(3).ToArray();
            var remainder = Math.Max(0, sources.Length - visibleSources.Length);
            lines.Add($"Sources: {string.Join(", ", visibleSources)}" +
                      (remainder > 0 ? $" and {remainder} more" : string.Empty));
        }

        return string.Join("\r\n", lines);
    }

    private static string FriendlyRecipient(string recipient) => recipient switch
    {
        "self" => "Self",
        "allies" => "Allies",
        "enemies" => "Enemies",
        "mixed recipients" => "Mixed recipients",
        "recipient not specified" => "Recipient not specified",
        _ => string.IsNullOrWhiteSpace(recipient) ? "Affected target" : recipient
    };

    private static string[] BuildContextChips(SemanticKey key)
    {
        var chips = new List<string> { key.Scope switch
        {
            PowerEffectScope.Mixed => "Mixed recipients",
            PowerEffectScope.Unspecified => "Recipient not specified",
            _ => key.Scope.ToString()
        } };
        if (key.DurationMillis > 0)
        {
            chips.Add($"{PowerOutcomePresentationBuilder.FormatNumber(key.DurationMillis / 1000d)} s");
        }
        if (key.ProbabilityBasisPoints < 10000)
        {
            chips.Add($"{PowerOutcomePresentationBuilder.FormatNumber(key.ProbabilityBasisPoints / 100d)}% chance");
        }
        if (!string.IsNullOrWhiteSpace(key.Condition))
        {
            chips.Add("Conditional");
        }
        if (key.PseudoPetSource)
        {
            chips.Add("Pseudo-pet");
        }
        if (key.ConditionalPseudoPetSource)
        {
            chips.Add("Conditional");
        }
        if (key.Stacking == Enums.eStacking.Yes)
        {
            chips.Add("Stacks");
        }
        return chips.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string BuildLabel(SemanticKey key, double value)
    {
        var direction = value < -Epsilon ? " Debuff" : string.Empty;
        var resistanceReduction = value < -Epsilon ? " Reduction" : string.Empty;
        return key.EffectType switch
        {
            Enums.eEffectType.Heal when key.Aspect == Enums.eAspect.Str => $"Healing Strength{direction}",
            Enums.eEffectType.Heal when key.Aspect == Enums.eAspect.Res => $"Healing Resistance{direction}",
            Enums.eEffectType.Heal or Enums.eEffectType.HitPoints => value < -Epsilon ? "Healing Reduction" : "Healing",
            Enums.eEffectType.EnduranceDiscount when key.Aspect == Enums.eAspect.Res => $"Endurance Discount Resistance{direction}",
            Enums.eEffectType.Absorb => value < -Epsilon ? "Absorb Reduction" : "Absorb",
            Enums.eEffectType.Endurance => value < -Epsilon ? "Endurance Drain" : "Endurance Gain",
            Enums.eEffectType.Recovery => $"Recovery{direction}",
            Enums.eEffectType.Regeneration => $"Regeneration{direction}",
            Enums.eEffectType.Resistance => $"{VectorPrefix(key.Vector)}Resistance{direction}",
            Enums.eEffectType.Defense => $"{VectorPrefix(key.Vector)}Defense{direction}",
            Enums.eEffectType.Elusivity => $"{VectorPrefix(key.Vector)}Elusivity{direction}",
            Enums.eEffectType.ToHit => $"To Hit{direction}",
            Enums.eEffectType.DamageBuff => value < -Epsilon ? "Damage Debuff" : "Damage Buff",
            Enums.eEffectType.Damage => key.DurationMillis > 0 ? "Damage over Time" : "Initial Damage",
            Enums.eEffectType.RechargeTime => value < -Epsilon ? "Recharge Reduction" : "Recharge Speed",
            Enums.eEffectType.Accuracy => $"Accuracy{direction}",
            Enums.eEffectType.SpeedRunning => "Run Speed",
            Enums.eEffectType.SpeedFlying => "Fly Speed",
            Enums.eEffectType.SpeedJumping => "Jump Speed",
            Enums.eEffectType.JumpHeight => "Jump Height",
            Enums.eEffectType.Mez => key.MezType == Enums.eMez.None ? "Control" : FriendlyMezName(key.MezType),
            Enums.eEffectType.MezProtect => MezSemantics.GetStatusProtectionLabel(key.MezType),
            Enums.eEffectType.MezResist => MezSemantics.GetStatusResistanceLabel(key.MezType),
            Enums.eEffectType.EntCreate or Enums.eEffectType.EntCreate_x => "Summon",
            Enums.eEffectType.GrantPower => "Grants Power",
            Enums.eEffectType.ExecutePower => "Delivers Power",
            Enums.eEffectType.RevokePower => "Removes Power",
            Enums.eEffectType.Enhancement when key.Modifies != Enums.eEffectType.None => $"{FriendlyEnum(Enums.GetEffectName(key.Modifies))} Strength{direction}",
            Enums.eEffectType.ResEffect when key.Modifies == Enums.eEffectType.Defense =>
                $"{VectorPrefix(key.Vector)}Defense Debuff Resistance{resistanceReduction}",
            Enums.eEffectType.ResEffect when key.Modifies == Enums.eEffectType.Heal => $"Healing Strength Resistance{resistanceReduction}",
            Enums.eEffectType.ResEffect when key.Modifies == Enums.eEffectType.EnduranceDiscount => $"Endurance Discount Resistance{resistanceReduction}",
            Enums.eEffectType.ResEffect when key.Modifies == Enums.eEffectType.Endurance => $"Endurance Drain Resistance{resistanceReduction}",
            Enums.eEffectType.ResEffect when IsDebuffResistedAttribute(key.Modifies) =>
                $"{ResistanceAttributeName(key.Modifies)} Debuff Resistance{resistanceReduction}",
            Enums.eEffectType.ResEffect when key.Modifies != Enums.eEffectType.None => $"{FriendlyEnum(Enums.GetEffectName(key.Modifies))} Effect Resistance{resistanceReduction}",
            _ => FriendlyEnum(Enums.GetEffectName(key.EffectType))
        };
    }

    private static string VectorPrefix(Enums.eDamage vector) =>
        vector == Enums.eDamage.None ? string.Empty : $"{FriendlyEnum(Enums.GetDamageName(vector))} ";

    private static bool IsDebuffResistedAttribute(Enums.eEffectType modifies) => modifies is
        Enums.eEffectType.Accuracy or Enums.eEffectType.Defense or Enums.eEffectType.Endurance or Enums.eEffectType.Recovery or
        Enums.eEffectType.Regeneration or Enums.eEffectType.RechargeTime or Enums.eEffectType.ToHit or
        Enums.eEffectType.PerceptionRadius or Enums.eEffectType.SpeedRunning or
        Enums.eEffectType.SpeedFlying or Enums.eEffectType.SpeedJumping or Enums.eEffectType.JumpHeight;

    private static string ResistanceAttributeName(Enums.eEffectType modifies) => modifies switch
    {
        Enums.eEffectType.ToHit => "To Hit",
        Enums.eEffectType.RechargeTime => "Recharge",
        Enums.eEffectType.SpeedRunning => "Run Speed",
        Enums.eEffectType.SpeedFlying => "Fly Speed",
        Enums.eEffectType.SpeedJumping => "Jump Speed",
        Enums.eEffectType.PerceptionRadius => "Perception",
        _ => FriendlyEnum(Enums.GetEffectName(modifies))
    };

    private static string BuildValueText(SemanticKey key, double amount, IReadOnlyList<IndexedEffect> effects, string label)
    {
        if (key.EffectType is Enums.eEffectType.EntCreate or Enums.eEffectType.EntCreate_x)
        {
            var names = effects.Select(item => item.Effect.SummonedEntityName)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return names.Length == 0 ? "Temporary entity" : string.Join(", ", names);
        }
        if (key.EffectType is Enums.eEffectType.GrantPower or Enums.eEffectType.ExecutePower or Enums.eEffectType.RevokePower)
        {
            var names = effects.Select(item => FriendlyPowerName(FirstNonEmpty(item.Effect.Summon, item.Effect.Override, item.Effect.RevokedPower)))
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return names.Length == 0 ? "Power effect" : string.Join(", ", names);
        }
        if (key.EffectType == Enums.eEffectType.Mez && key.DurationMillis > 0)
        {
            return $"Mag {PowerOutcomePresentationBuilder.FormatNumber(Math.Abs(amount))} · {PowerOutcomePresentationBuilder.FormatNumber(key.DurationMillis / 1000d)} s";
        }
        if (key.EffectType == Enums.eEffectType.MezProtect)
        {
            return $"Mag {PowerOutcomePresentationBuilder.FormatNumber(Math.Abs(amount))}";
        }
        return $"{DataViewDirectionText.FormatAmount(label, amount, signPositive: true)}{UnitSuffix(key.Unit)}";
    }

    private static double NativeAmount(IEffect effect)
    {
        var value = effect.BuffedMag;
        return ResolveUnit(effect) == "%" ? value * 100d : value;
    }

    private static double PresentationAmount(IPower owner, IEffect effect)
    {
        return effect.EffectType == Enums.eEffectType.Damage
            ? Power.GetDamageEffectTotal(effect, owner, absolute: true, applyReturnScaling: false)
            : NativeAmount(effect);
    }

    private static string ResolveUnit(IEffect effect)
    {
        if (effect.DisplayPercentage ||
            effect.EffectType == Enums.eEffectType.MezProtect && effect.Aspect == Enums.eAspect.Res ||
            effect.EffectType == Enums.eEffectType.Heal &&
            (effect.Aspect is Enums.eAspect.Str or Enums.eAspect.Res) ||
            effect.EffectType is Enums.eEffectType.Defense or
            Enums.eEffectType.Resistance or Enums.eEffectType.DamageBuff or Enums.eEffectType.ToHit or
            Enums.eEffectType.Accuracy or Enums.eEffectType.RechargeTime or Enums.eEffectType.EnduranceDiscount or
            Enums.eEffectType.Recovery or Enums.eEffectType.Regeneration or Enums.eEffectType.SpeedRunning or
            Enums.eEffectType.SpeedFlying or Enums.eEffectType.SpeedJumping or Enums.eEffectType.JumpHeight or
            Enums.eEffectType.Enhancement or Enums.eEffectType.ResEffect)
        {
            return "%";
        }
        return effect.EffectType switch
        {
            Enums.eEffectType.Heal or Enums.eEffectType.HitPoints or Enums.eEffectType.Absorb => "HP",
            Enums.eEffectType.Endurance => "End",
            _ => string.Empty
        };
    }

    internal static PowerEffectScope ResolveScope(IPower owner, IEffect effect)
    {
        // Direction is effect-specific. An enemy-targeted activation can still buff its caster.
        if (effect.ToWho == Enums.eToWho.Self) return PowerEffectScope.Self;
        if (effect.ToWho == Enums.eToWho.Unspecified) return PowerEffectScope.Unspecified;

        // Only a mandatory, positive relationship condition proves a narrower recipient.
        // Do not turn optional/negated clauses or generic player/critter identity into allegiance.
        var conditions = effect.AdvancedConditions?.Rows;
        if (conditions is { Count: > 0 } && !conditions.Skip(1).Any(row => row.Link == AdvancedConditionLink.Or))
        {
            var explicitScopes = conditions
                .Where(row => row.Kind == AdvancedConditionKind.TargetEntityType && !row.Negated &&
                              row.Operator == AdvancedConditionOperator.Equals &&
                              (row.Subject ?? string.Empty).Trim().ToLowerInvariant() is not ("critter" or "npc" or "player" or "pc"))
                .Select(row => row.TargetScope switch
                {
                    AdvancedConditionTargetScope.Self => PowerEffectScope.Self,
                    AdvancedConditionTargetScope.Ally or AdvancedConditionTargetScope.Pet => PowerEffectScope.Allies,
                    AdvancedConditionTargetScope.Foe => PowerEffectScope.Enemies,
                    _ => PowerEffectScope.Unspecified
                })
                .Where(scope => scope != PowerEffectScope.Unspecified).Distinct().ToArray();
            if (explicitScopes.Length == 1) return explicitScopes[0];
            if (explicitScopes.Length > 1) return PowerEffectScope.Unspecified;
        }

        // Resolved child effects retain their originating power identity even when their
        // calculation owner is the outer activation. Do not borrow that activation's targets.
        var source = effect.GetPower() ?? owner;
        if (!string.IsNullOrWhiteSpace(effect.PowerFullName) &&
            !effect.PowerFullName.Equals(source.FullName, StringComparison.OrdinalIgnoreCase))
        {
            source = DatabaseAPI.GetPowerByFullName(effect.PowerFullName);
            if (source == null) return PowerEffectScope.Unspecified;
        }

        // Global Enhancements are self-owned carriers, but their on-hit Target
        // payloads follow the affected target of the power they are attached to.
        if (effect.ToWho == Enums.eToWho.Target &&
            source.PowerType == Enums.ePowerType.GlobalBoost &&
            !source.FullName.Equals(owner.FullName, StringComparison.OrdinalIgnoreCase))
            source = owner;

        var affected = TargetingExtensions.ResolveCohorts(source.EntitiesAffected, source.EntitiesAutoHit);
        if (affected == Enums.eEntity.None) affected = source.Target;
        const Enums.eEntity allies = Enums.eEntity.Friend | Enums.eEntity.DeadFriend |
            Enums.eEntity.Teammate | Enums.eEntity.DeadTeammate | Enums.eEntity.DeadOrAliveTeammate |
            Enums.eEntity.Leaguemate | Enums.eEntity.AnyLeaguemate | Enums.eEntity.DeadLeaguemate |
            Enums.eEntity.DeadPlayerFriend | Enums.eEntity.MyPet | Enums.eEntity.DeadMyPet |
            Enums.eEntity.DeadMyCreation | Enums.eEntity.MyOwner;
        const Enums.eEntity enemies = Enums.eEntity.Foe | Enums.eEntity.DeadFoe |
            Enums.eEntity.DeadOrAliveFoe | Enums.eEntity.FoeRezzingFoe;
        if (affected == Enums.eEntity.None || (affected & ~(allies | enemies | Enums.eEntity.Caster)) != 0)
            return PowerEffectScope.Unspecified;

        var self = affected.HitsCaster() || effect.ToWho == Enums.eToWho.All;
        var friendly = (affected & allies) != 0;
        var hostile = (affected & enemies) != 0;
        if ((self ? 1 : 0) + (friendly ? 1 : 0) + (hostile ? 1 : 0) > 1)
            return PowerEffectScope.Mixed;
        return self ? PowerEffectScope.Self : friendly ? PowerEffectScope.Allies :
            hostile ? PowerEffectScope.Enemies : PowerEffectScope.Unspecified;
    }

    private static string ResolveRecipient(IPower owner, IEffect effect) => ResolveScope(owner, effect) switch
    {
        PowerEffectScope.Self => "self",
        PowerEffectScope.Allies => "allies",
        PowerEffectScope.Enemies => "enemies",
        PowerEffectScope.Mixed => "mixed recipients",
        _ => "recipient not specified"
    };

    private static string ResolveSubtype(IEffect effect)
    {
        if (effect.EffectType is Enums.eEffectType.Damage or Enums.eEffectType.DamageBuff or
            Enums.eEffectType.Defense or Enums.eEffectType.Resistance &&
            effect.DamageType != Enums.eDamage.None)
        {
            return FriendlyEnum(effect.DamageType.ToString());
        }
        if (effect.EffectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect or Enums.eEffectType.MezResist &&
            effect.MezType != Enums.eMez.None)
        {
            return MezSemantics.GetFriendlyMezLabel(effect.MezType);
        }
        if (effect.EffectType is Enums.eEffectType.Enhancement or Enums.eEffectType.ResEffect &&
            effect.ETModifies != Enums.eEffectType.None)
        {
            return FriendlyEnum(Enums.GetEffectName(effect.ETModifies));
        }
        return string.Empty;
    }

    private static string ResolveCategory(Enums.eEffectType effectType, Enums.eEffectType modifies) => effectType switch
    {
        Enums.eEffectType.Damage => "Damage",
        Enums.eEffectType.Heal or Enums.eEffectType.HitPoints or Enums.eEffectType.Absorb or
            Enums.eEffectType.Endurance or Enums.eEffectType.EnduranceDiscount or Enums.eEffectType.Recovery or
            Enums.eEffectType.Regeneration => "Healing / Endurance",
        Enums.eEffectType.MezProtect => "Status Protection",
        Enums.eEffectType.MezResist => "Status Resistance",
        Enums.eEffectType.Mez or Enums.eEffectType.DropToggles or Enums.eEffectType.ForceMove => "Status / Special",
        Enums.eEffectType.ResEffect when IsDebuffResistedAttribute(modifies) => "Debuff Resistance",
        Enums.eEffectType.ResEffect => "Effect Resistance",
        Enums.eEffectType.Defense or Enums.eEffectType.Resistance => "Defense / Resistance",
        Enums.eEffectType.ToHit or Enums.eEffectType.DamageBuff or Enums.eEffectType.Accuracy or Enums.eEffectType.RechargeTime or
            Enums.eEffectType.InterruptTime or Enums.eEffectType.Range or Enums.eEffectType.Enhancement or
            Enums.eEffectType.Elusivity => "Other Modifiers",
        Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedJumping or Enums.eEffectType.SpeedFlying or
            Enums.eEffectType.JumpHeight or Enums.eEffectType.Fly or Enums.eEffectType.MovementControl or
            Enums.eEffectType.MovementFriction => "Movement",
        Enums.eEffectType.EntCreate or Enums.eEffectType.EntCreate_x or Enums.eEffectType.GrantPower or
            Enums.eEffectType.ExecutePower or Enums.eEffectType.RevokePower => "Delivered / Summoned",
        _ => "Other Effects"
    };

    private static int CategoryOrder(string category) => category switch
    {
        "Damage" => 0,
        "Defense / Resistance" => 1,
        "Debuff Resistance" or "Effect Resistance" => 2,
        "Healing / Endurance" => 3,
        "Status Protection" or "Status Resistance" or "Status / Special" => 4,
        "Other Modifiers" => 5,
        "Movement" => 6,
        "Delivered / Summoned" => 7,
        _ => 8
    };

    private static int EffectRowOrder(string label)
    {
        if (label.Equals("Initial Damage", StringComparison.OrdinalIgnoreCase)) return -2;
        if (label.Equals("Damage over Time", StringComparison.OrdinalIgnoreCase)) return -1;
        if (label.Contains("Resistance", StringComparison.OrdinalIgnoreCase)) return 0;
        if (label.Contains("Defense", StringComparison.OrdinalIgnoreCase)) return 1;
        if (label.Contains("To Hit", StringComparison.OrdinalIgnoreCase)) return 2;
        if (label.Contains("Recharge", StringComparison.OrdinalIgnoreCase)) return 3;
        return 10;
    }

    private static string UnitSuffix(string unit) => string.IsNullOrWhiteSpace(unit) ? string.Empty : unit == "%" ? "%" : $" {unit}";
    private static string FriendlyEnum(string value) => value.Replace('_', ' ').Trim();
    private static string FriendlyMezName(Enums.eMez mez) => mez switch
    {
        Enums.eMez.Held => "Hold",
        Enums.eMez.Immobilized => "Immobilize",
        Enums.eMez.Stunned => "Stun",
        Enums.eMez.Sleep => "Sleep",
        _ => FriendlyEnum(mez.ToString())
    };
    private static string FriendlyPowerName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var last = value.Split('.').LastOrDefault() ?? value;
        return FriendlyEnum(last);
    }
    internal static string DescribeConditions(AdvancedConditionSet? conditions)
    {
        if (conditions is not { Rows.Count: > 0 }) return string.Empty;

        var parts = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in conditions.Rows)
        {
            var description = DescribeConditionRow(row);
            if (string.IsNullOrWhiteSpace(description) || !seen.Add(description))
            {
                continue;
            }

            var link = parts.Count == 0
                ? string.Empty
                : row.Link == AdvancedConditionLink.Or ? "or " : "and ";
            parts.Add($"{link}{description}");
        }

        return string.Join(" ", parts);
    }

    private static string DescribeConditionRow(AdvancedConditionRow row)
    {
        var isTrue = ExpectedBoolean(row);
        var subject = FriendlyToken(row.Subject);
        var value = FriendlyToken(row.Value);
        return row.Kind switch
        {
            AdvancedConditionKind.PowerActive =>
                $"{FriendlyPowerName(row.Subject)} is {(isTrue ? string.Empty : "not ")}active",
            AdvancedConditionKind.PowerTaken or AdvancedConditionKind.SourceOwnPower =>
                $"you {(isTrue ? "have" : "do not have")} {FriendlyPowerName(row.Subject)}",
            AdvancedConditionKind.PowerStacks =>
                $"{FriendlyPowerName(row.Subject)} has {ComparisonPhrase(row)} {value} stacks",
            AdvancedConditionKind.TeamMembers =>
                $"your team has {ComparisonPhrase(row)} {value} {FirstNonEmpty(subject, "members")}",
            AdvancedConditionKind.CombatSetting =>
                $"{subject} {ComparisonPhrase(row)} {value}",
            AdvancedConditionKind.SourceMode =>
                $"{subject} mode is {(isTrue ? string.Empty : "not ")}active",
            AdvancedConditionKind.TargetMode =>
                $"the target {(isTrue ? "has" : "does not have")} {subject} mode active",
            AdvancedConditionKind.TargetEntityType when row.TargetScope != AdvancedConditionTargetScope.Unknown =>
                $"the target is {(IsNegativeComparison(row) ? "not " : string.Empty)}{FriendlyTargetScope(row.TargetScope)}",
            AdvancedConditionKind.TargetEntityType =>
                $"the target type {ComparisonPhrase(row)} {value}",
            AdvancedConditionKind.TargetGroup when row.Subject.Equals("tag", StringComparison.OrdinalIgnoreCase) =>
                $"the target {(IsNegativeComparison(row) ? "does not have" : "has")} the {value} tag",
            AdvancedConditionKind.TargetGroup =>
                $"the target group {ComparisonPhrase(row)} {value}",
            AdvancedConditionKind.TargetArchetype =>
                $"the target archetype {ComparisonPhrase(row)} {value}",
            AdvancedConditionKind.CharacterArchetype =>
                $"your archetype {ComparisonPhrase(row)} {value}",
            AdvancedConditionKind.CharacterLevel =>
                $"your level {ComparisonPhrase(row)} {value}",
            AdvancedConditionKind.PowerRequirementGroup => DescribePowerRequirement(row),
            AdvancedConditionKind.BoostsSlotted =>
                $"this power has {ComparisonPhrase(row)} {value} {FirstNonEmpty(subject, "matching")} enhancements slotted",
            AdvancedConditionKind.PowerCount =>
                $"you have {ComparisonPhrase(row)} {value} copies of {FriendlyPowerName(row.Subject)}",
            AdvancedConditionKind.BooleanLiteral when isTrue => string.Empty,
            AdvancedConditionKind.AdvancedExpression => DescribeAdvancedExpression(row),
            _ => "special combat requirements are met"
        };
    }

    private static string DescribeAdvancedExpression(AdvancedConditionRow row)
    {
        var expression = FirstNonEmpty(row.RawExpression, row.Value);
        if (AdvancedConditionEvaluator.TryDescribePreservedTargetExpression(expression, out var description))
        {
            return description.Length == 0
                ? "special combat requirements are met"
                : char.ToLowerInvariant(description[0]) + description[1..];
        }

        // Arbitrary expressions cannot be translated reliably without changing
        // their meaning. A neutral phrase is safer and remains player-facing.
        return "special combat requirements are met";
    }

    private static string DescribePowerRequirement(AdvancedConditionRow row)
    {
        var required = new[] { row.Subject, row.Value }
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(FriendlyPowerName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (required.Length == 0)
        {
            return "the required powers are selected";
        }

        return $"you {(row.Negated ? "do not have" : "have")} {string.Join(" and ", required)}";
    }

    private static bool ExpectedBoolean(AdvancedConditionRow row)
    {
        var expected = !bool.TryParse(row.Value, out var parsed) || parsed;
        if (row.Operator == AdvancedConditionOperator.NotEquals)
        {
            expected = !expected;
        }
        return row.Negated ? !expected : expected;
    }

    private static bool IsNegativeComparison(AdvancedConditionRow row) =>
        row.Negated ^ row.Operator == AdvancedConditionOperator.NotEquals;

    private static string ComparisonPhrase(AdvancedConditionRow row)
    {
        var op = row.Operator;
        if (row.Negated)
        {
            op = op switch
            {
                AdvancedConditionOperator.Equals => AdvancedConditionOperator.NotEquals,
                AdvancedConditionOperator.NotEquals => AdvancedConditionOperator.Equals,
                AdvancedConditionOperator.GreaterThan => AdvancedConditionOperator.LessThanOrEqual,
                AdvancedConditionOperator.LessThan => AdvancedConditionOperator.GreaterThanOrEqual,
                AdvancedConditionOperator.GreaterThanOrEqual => AdvancedConditionOperator.LessThan,
                AdvancedConditionOperator.LessThanOrEqual => AdvancedConditionOperator.GreaterThan,
                _ => op
            };
        }

        return op switch
        {
            AdvancedConditionOperator.NotEquals => "is not",
            AdvancedConditionOperator.GreaterThan => "more than",
            AdvancedConditionOperator.LessThan => "fewer than",
            AdvancedConditionOperator.GreaterThanOrEqual => "at least",
            AdvancedConditionOperator.LessThanOrEqual => "at most",
            _ => "is"
        };
    }

    private static string FriendlyTargetScope(AdvancedConditionTargetScope scope) => scope switch
    {
        AdvancedConditionTargetScope.Self => "you",
        AdvancedConditionTargetScope.Pet => "a pet",
        AdvancedConditionTargetScope.Player => "a player",
        AdvancedConditionTargetScope.Ally => "an ally",
        AdvancedConditionTargetScope.Foe => "a foe",
        _ => "an affected target"
    };

    private static string FriendlyToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var token = value.Trim().Trim('\'', '"');
        token = token.Split('.').LastOrDefault() ?? token;
        token = Regex.Replace(token.Replace('_', ' '), "(?<=[a-z0-9])(?=[A-Z])", " ");
        return Regex.Replace(token, @"\s+", " ").Trim();
    }
    private static string FirstNonEmpty(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;
}

internal sealed record SelectedEnhancementAttributePresentation(
    string Name,
    string ValueText,
    bool IsAffectedByEnhancementDiversification);

internal sealed record SelectedEnhancementProcOutcomePresentation(
    string Label,
    double TriggerAmount,
    double ExpectedPerActivation,
    string Unit);

internal sealed record SelectedEnhancementPowerEffectPresentation(
    string Name,
    string ValueText,
    string DurationText);

internal sealed record SelectedEnhancementPresentation(
    bool HasSelection,
    int SlotIndex,
    bool IsAlternate,
    int EnhancementId,
    string Name,
    string LevelText,
    string TypeText,
    string SetProgressText,
    IReadOnlyList<SelectedEnhancementAttributePresentation> Attributes,
    string EffectText,
    bool IsProc,
    bool IsProcIncluded,
    string ProcTypeText,
    float ProcsPerMinute,
    float ResolvedChance,
    double TriggerAmount,
    double ExpectedPerActivation,
    string ProcUnit,
    string TriggerText,
    string ExpectedText,
    IReadOnlyList<SelectedEnhancementProcOutcomePresentation> ProcOutcomes,
    string TooltipText)
{
    public IReadOnlyList<SelectedEnhancementPowerEffectPresentation> PowerEffects { get; init; } =
        Array.Empty<SelectedEnhancementPowerEffectPresentation>();

    internal static readonly SelectedEnhancementPresentation Empty = new(
        false, -1, false, -1, string.Empty, string.Empty, string.Empty, string.Empty,
        Array.Empty<SelectedEnhancementAttributePresentation>(), string.Empty, false, false, string.Empty,
        0f, 0f, 0d, 0d, string.Empty, string.Empty, string.Empty,
        Array.Empty<SelectedEnhancementProcOutcomePresentation>(), string.Empty);
}

internal static class SelectedEnhancementPresentationBuilder
{
    private const double Epsilon = 0.000001d;

    internal static SelectedEnhancementPresentation Build(
        PowerEntry? powerEntry,
        int slotIndex,
        bool alternate,
        PowerCalculationSnapshot? calculationSnapshot)
    {
        if (powerEntry?.Slots == null || slotIndex < 0 || slotIndex >= powerEntry.Slots.Length)
        {
            return SelectedEnhancementPresentation.Empty;
        }

        var slotEntry = powerEntry.Slots[slotIndex];
        var slot = alternate ? slotEntry.FlippedEnhancement : slotEntry.Enhancement;
        if (slot == null || slot.Enh < 0 || slot.Enh >= (DatabaseAPI.Database?.Enhancements?.Length ?? 0))
        {
            return SelectedEnhancementPresentation.Empty with { SlotIndex = slotIndex, IsAlternate = alternate };
        }

        var enhancement = DatabaseAPI.Database.Enhancements[slot.Enh];
        var isProc = EnhancementProcRules.IsProcToggleEligible(enhancement);
        var isDeterministicSpecial = EnhancementProcRules.HasDeterministicSpecialEffect(enhancement);
        var attributes = enhancement.Effect
            .Where(effect => effect.Mode == Enums.eEffMode.Enhancement)
            .Where(effect => !isDeterministicSpecial || effect.Multiplier >= 0f)
            .GroupBy(effect => (
                Kind: (Enums.eEnhance)effect.Enhance.ID,
                SubId: effect.Enhance.ID == (int)Enums.eEnhance.Mez ? effect.Enhance.SubID : -1))
            .Select(group =>
            {
                var debuffOnly = group.Any(effect => effect.BuffMode == Enums.eBuffDebuff.DeBuffOnly) &&
                                 group.All(effect => effect.BuffMode != Enums.eBuffDebuff.BuffOnly);
                var value = slot.GetEnhancementEffect(group.Key.Kind, group.Key.SubId, debuffOnly ? -1f : 1f);
                var schedule = group.Select(effect => effect.Schedule).FirstOrDefault(item => item != Enums.eSchedule.None);
                return new SelectedEnhancementAttributePresentation(
                    FriendlyAttribute(group.Key.Kind, group.Key.SubId, debuffOnly),
                    $"{(value > 0f ? "+" : string.Empty)}{PowerOutcomePresentationBuilder.FormatNumber(value * 100f)}%",
                    schedule != Enums.eSchedule.None);
            })
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var procRows = calculationSnapshot?.OutcomeReceipt.Families
            .SelectMany(family => family.Rows.Select(row => (Family: family.Family, Row: row)))
            .Where(item => item.Row.IsProc && item.Row.IsEnhancementEffect && item.Row.Lineage == PowerOutcomeLineage.Proc)
            .Where(item => SourceMatchesEnhancement(item.Row, enhancement))
            .ToArray() ?? Array.Empty<(PowerOutcomeFamily Family, PowerOutcomeRow Row)>();
        isProc |= procRows.Length > 0;
        var procIncluded = isProc && !powerEntry.ProcInclude;
        var procDefinitions = GetProcDefinitionEffects(enhancement);
        var procOutcomes = BuildProcOutcomes(procRows);
        var primaryProcOutcome = procOutcomes.FirstOrDefault();
        var procType = primaryProcOutcome?.Label ?? string.Empty;
        var trigger = primaryProcOutcome?.TriggerAmount ?? 0d;
        var expected = primaryProcOutcome?.ExpectedPerActivation ?? 0d;
        var ppm = procRows.Select(item => item.Row.ProcsPerMinute)
            .Concat(procDefinitions.Select(item => item.Effect.ProcsPerMinute))
            .DefaultIfEmpty(0f)
            .Max();
        var probability = procRows.Length > 0
            ? procRows.Select(item => item.Row.Probability).DefaultIfEmpty(0f).Max()
            : ResolveProcProbability(procDefinitions, calculationSnapshot, powerEntry.Power);
        var procUnit = primaryProcOutcome?.Unit ?? string.Empty;
        var triggerText = string.Join(" · ", procOutcomes.Select(item => FormatProcOutcome(item, expected: false)));
        var expectedText = string.Join(" · ", procOutcomes.Select(item => FormatProcOutcome(item, expected: true)));
        var setText = BuildSetProgress(powerEntry, enhancement);
        var level = enhancement.TypeID is Enums.eType.InventO or Enums.eType.SetO
            ? $"Level {slot.IOLevel + 1}{RelativeLevelSuffix(slot.RelativeLevel)}"
            : slot.Grade == Enums.eEnhGrade.None ? string.Empty : FriendlyEnum(slot.Grade.ToString());
        var effectText = BuildEffectText(enhancement, isProc, isDeterministicSpecial);
        var powerEffects = BuildPowerEffects(enhancement, calculationSnapshot);
        var tooltip = BuildTooltip(enhancement, attributes, powerEffects, effectText, isProc, procIncluded, ppm, probability, procOutcomes);

        return new SelectedEnhancementPresentation(
            true,
            slotIndex,
            alternate,
            slot.Enh,
            enhancement.LongName,
            level,
            FriendlyType(enhancement.TypeID),
            setText,
            attributes,
            effectText,
            isProc,
            procIncluded,
            procType,
            ppm,
            probability,
            trigger,
            expected,
            procUnit,
            triggerText,
            expectedText,
            procOutcomes,
            tooltip)
        {
            PowerEffects = powerEffects
        };
    }

    private static IReadOnlyList<SelectedEnhancementPowerEffectPresentation> BuildPowerEffects(
        IEnhancement enhancement,
        PowerCalculationSnapshot? calculationSnapshot)
    {
        var enhancedMezTypes = enhancement.Effect
            .Where(effect => effect.Mode == Enums.eEffMode.Enhancement &&
                             effect.Enhance.ID == (int)Enums.eEnhance.Mez &&
                             effect.Enhance.SubID is (int)Enums.eMez.Knockback or (int)Enums.eMez.Knockup)
            .Select(effect => (Enums.eMez)effect.Enhance.SubID)
            .Distinct()
            .ToArray();
        if (enhancedMezTypes.Length == 0 ||
            calculationSnapshot?.OutcomeReceipt.TryGetFamily(PowerOutcomeFamily.Mez, out var mezReceipt) != true)
        {
            return Array.Empty<SelectedEnhancementPowerEffectPresentation>();
        }

        return enhancedMezTypes.SelectMany(mez => mezReceipt.Rows
                .Where(row => row.MezType == mez && !row.IsProc && !row.IsEnhancementEffect)
                .Select(row => new SelectedEnhancementPowerEffectPresentation(
                    FriendlyEnum(mez.ToString()),
                    $"Mag {PowerOutcomePresentationBuilder.FormatNumber(Math.Abs(row.FinalValue))}",
                    row.DurationSeconds > 0f
                        ? $"{PowerOutcomePresentationBuilder.FormatNumber(row.DurationSeconds)} s"
                        : "Instant"))
                .Distinct())
            .ToArray();
    }

    private static IReadOnlyList<(IPower Power, IEffect Effect)> GetProcDefinitionEffects(IEnhancement enhancement)
    {
        var powers = new List<IPower>();
        if (enhancement.GetPower() is { } boostPower)
        {
            powers.Add(boostPower);
        }

        powers.AddRange(EnhancementProcRules.GetLinkedSpecialBonusPowers(enhancement));
        return powers
            .SelectMany(power => power.Effects
                .Where(EnhancementProcRules.IsToggleableProcEffect)
                .Select(effect => (Power: power, Effect: effect)))
            .ToArray();
    }

    private static float ResolveProcProbability(
        IReadOnlyList<(IPower Power, IEffect Effect)> procDefinitions,
        PowerCalculationSnapshot? calculationSnapshot,
        IPower? fallbackPower)
    {
        // The rules profile removes character-wide recharge from the evaluated
        // power before applying PPM. Prefer the fully evaluated power here so
        // the same server equation is used by both receipt and fallback paths.
        var ownerPower = calculationSnapshot?.BuffedPower ??
                         calculationSnapshot?.PreBuffPower ??
                         calculationSnapshot?.MathPower ??
                         fallbackPower;
        if (ownerPower == null || procDefinitions.Count == 0)
        {
            return 0f;
        }

        return procDefinitions
            .Select(item => DatabaseAPI.GetServerRulesProfile().EvaluateProcProbability(
                MidsContext.Character,
                ownerPower,
                item.Effect,
                item.Effect.BaseProbability))
            .DefaultIfEmpty(0f)
            .Max();
    }

    private static string BuildEffectText(IEnhancement enhancement, bool isProc, bool isDeterministicSpecial)
    {
        if (!isProc && !isDeterministicSpecial)
        {
            return string.Empty;
        }

        var descriptor = enhancement.LongName;
        var separator = descriptor.IndexOf(':');
        if (separator >= 0 && separator < descriptor.Length - 1)
        {
            descriptor = descriptor[(separator + 1)..].Trim();
        }

        descriptor = Regex.Replace(descriptor.Replace('_', ' '), @"\s+", " ").Trim();
        if (descriptor.Contains("Knockback to Knockdown", StringComparison.OrdinalIgnoreCase))
        {
            return "Converts this power's Knockback and Knockup to Knockdown.";
        }

        descriptor = descriptor
            .Replace("+Def(All)", "+Defense to all", StringComparison.OrdinalIgnoreCase)
            .Replace("+Res(All)", "+Resistance to all", StringComparison.OrdinalIgnoreCase)
            .Replace("/", " and ", StringComparison.Ordinal);
        if (isProc && descriptor.EndsWith(" Proc", StringComparison.OrdinalIgnoreCase))
        {
            descriptor = $"Chance for {descriptor[..^5].Trim()}";
        }

        if (descriptor.EndsWith('.'))
        {
            return descriptor;
        }

        return isProc || descriptor.StartsWith("Chance", StringComparison.OrdinalIgnoreCase)
            ? $"{descriptor}."
            : $"Provides {descriptor}.";
    }

    private static bool SourceMatchesEnhancement(PowerOutcomeRow row, IEnhancement enhancement)
    {
        if (!string.IsNullOrWhiteSpace(row.EnhancementUid) &&
            row.EnhancementUid.Equals(enhancement.UID, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var candidates = new[] { enhancement.Name, enhancement.ShortName, enhancement.LongName, enhancement.UID };
        return candidates.Where(item => !string.IsNullOrWhiteSpace(item)).Any(candidate =>
            row.SourceName.Contains(candidate, StringComparison.OrdinalIgnoreCase) ||
            row.OmniSource.Contains(candidate, StringComparison.OrdinalIgnoreCase) ||
            row.EffectId.Contains(candidate, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildSetProgress(PowerEntry powerEntry, IEnhancement enhancement)
    {
        if (enhancement.nIDSet < 0 || enhancement.nIDSet >= (DatabaseAPI.Database?.EnhancementSets?.Count ?? 0))
        {
            return string.Empty;
        }

        var count = powerEntry.Slots.Count(slot =>
        {
            var selected = slot.Enhancement;
            return selected != null && selected.Enh >= 0 && selected.Enh < DatabaseAPI.Database.Enhancements.Length &&
                   DatabaseAPI.Database.Enhancements[selected.Enh].nIDSet == enhancement.nIDSet;
        });
        var set = DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet];
        return $"{set.DisplayName} {count}/{Math.Max(1, DatabaseAPI.GetVisibleSetPieceCount(enhancement.nIDSet))}";
    }

    private static double ResolveTrigger(PowerOutcomeRow row) =>
        Math.Abs(row.TriggerValue) > Epsilon ? row.TriggerValue : row.FinalValue;

    private static double ResolveExpected(PowerOutcomeRow row) =>
        Math.Abs(row.ExpectedValue) > Epsilon ? row.ExpectedValue : ResolveTrigger(row) * row.Probability;

    private static IReadOnlyList<SelectedEnhancementProcOutcomePresentation> BuildProcOutcomes(
        IReadOnlyList<(PowerOutcomeFamily Family, PowerOutcomeRow Row)> rows)
    {
        return rows
            .GroupBy(item => (
                item.Family,
                DamageType: item.Family == PowerOutcomeFamily.Damage ? item.Row.DamageType : null,
                MezType: item.Family == PowerOutcomeFamily.Mez ? item.Row.MezType : null))
            .Select(group =>
            {
                var representative = group.First();
                var scale = ProcValueScale(representative.Family);
                return new SelectedEnhancementProcOutcomePresentation(
                    FriendlyProcType(representative.Family, representative.Row),
                    AggregateProcValues(representative.Family, group.Select(item => ResolveTrigger(item.Row))) * scale,
                    AggregateProcValues(representative.Family, group.Select(item => ResolveExpected(item.Row))) * scale,
                    ProcUnit(representative.Family));
            })
            .OrderByDescending(item => Math.Abs(item.ExpectedPerActivation))
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static double AggregateProcValues(PowerOutcomeFamily family, IEnumerable<double> values)
    {
        var materialized = values.ToArray();
        if (materialized.Length == 0) return 0d;

        // Damage buffs are represented once per damage channel by the game data.
        // Those channels describe one buff and must not turn a +100% Build Up into
        // an invented +800% total.
        return family == PowerOutcomeFamily.DamageBuff
            ? materialized.MaxBy(Math.Abs)
            : materialized.Sum();
    }

    private static string FormatProcOutcome(SelectedEnhancementProcOutcomePresentation outcome, bool expected)
    {
        var value = expected ? outcome.ExpectedPerActivation : outcome.TriggerAmount;
        var number = PowerOutcomePresentationBuilder.FormatNumber(value);
        if (value > Epsilon && outcome.Unit == "%") number = "+" + number;
        var suffix = UnitSuffix(outcome.Unit);
        return string.IsNullOrWhiteSpace(outcome.Label)
            ? $"{number}{suffix}"
            : $"{number}{suffix} {outcome.Label}";
    }

    private static string FriendlyProcType(PowerOutcomeFamily family, PowerOutcomeRow row) => family switch
    {
        PowerOutcomeFamily.Damage when row.DamageType is { } damage && damage != Enums.eDamage.None => $"{FriendlyEnum(damage.ToString())} damage",
        PowerOutcomeFamily.Damage => "Damage",
        PowerOutcomeFamily.Heal or PowerOutcomeFamily.HitPoints => "Healing",
        PowerOutcomeFamily.Absorb => "Absorb",
        PowerOutcomeFamily.Endurance => "Endurance",
        PowerOutcomeFamily.DamageBuff => "Damage",
        PowerOutcomeFamily.ToHit => "To Hit",
        PowerOutcomeFamily.Mez when row.MezType is { } mez && mez != Enums.eMez.None => FriendlyEnum(mez.ToString()),
        _ => FriendlyEnum(family.ToString())
    };

    private static string ProcUnit(PowerOutcomeFamily family) => family switch
    {
        PowerOutcomeFamily.Heal or PowerOutcomeFamily.HitPoints or PowerOutcomeFamily.Absorb => "HP",
        PowerOutcomeFamily.Endurance => "End",
        PowerOutcomeFamily.Defense or PowerOutcomeFamily.Resistance or PowerOutcomeFamily.DamageBuff or PowerOutcomeFamily.ToHit or
            PowerOutcomeFamily.Recovery or PowerOutcomeFamily.Regeneration => "%",
        _ => string.Empty
    };

    private static double ProcValueScale(PowerOutcomeFamily family) => family is
        PowerOutcomeFamily.Defense or PowerOutcomeFamily.Resistance or PowerOutcomeFamily.DamageBuff or
        PowerOutcomeFamily.ToHit or PowerOutcomeFamily.Recovery or PowerOutcomeFamily.Regeneration
            ? 100d
            : 1d;

    private static string BuildTooltip(
        IEnhancement enhancement,
        IReadOnlyList<SelectedEnhancementAttributePresentation> attributes,
        IReadOnlyList<SelectedEnhancementPowerEffectPresentation> powerEffects,
        string effectText,
        bool isProc,
        bool procIncluded,
        float ppm,
        float chance,
        IReadOnlyList<SelectedEnhancementProcOutcomePresentation> procOutcomes)
    {
        var lines = new List<string> { enhancement.LongName };
        lines.AddRange(attributes.Select(attribute => $"{attribute.Name}: {attribute.ValueText}"));
        lines.AddRange(powerEffects.Select(effect =>
            $"{effect.Name} in this power: {effect.ValueText}, {effect.DurationText}"));
        if (!string.IsNullOrWhiteSpace(effectText))
        {
            lines.Add(effectText);
        }
        if (isProc)
        {
            if (ppm > 0f) lines.Add($"PPM: {PowerOutcomePresentationBuilder.FormatNumber(ppm)}");
            if (chance > 0f) lines.Add($"Chance in this power: {PowerOutcomePresentationBuilder.FormatNumber(chance * 100f)}%");
            if (!procIncluded) lines.Add("Excluded from outcome totals.");
            foreach (var outcome in procOutcomes)
            {
                lines.Add($"Actual trigger: {FormatProcOutcome(outcome, expected: false)}");
                lines.Add($"Expected per activation: {FormatProcOutcome(outcome, expected: true)}");
            }
        }
        return string.Join("\r\n", lines);
    }

    private static string FriendlyAttribute(Enums.eEnhance enhance, int subId, bool debuffOnly)
    {
        var text = EnhancementDisplayNameFormatter.Format(enhance);
        if (subId >= 0 && enhance == Enums.eEnhance.Mez && Enum.IsDefined(typeof(Enums.eMez), subId))
        {
            var mez = (Enums.eMez)subId;
            return $"{FriendlyEnum(mez.ToString())} {(mez is Enums.eMez.Knockback or Enums.eMez.Knockup ? "magnitude" : "duration")}";
        }
        return debuffOnly ? $"{text} Debuff" : text;
    }

    private static string FriendlyType(Enums.eType type) => type switch
    {
        Enums.eType.SetO => "Set enhancement",
        Enums.eType.InventO => "Invention enhancement",
        Enums.eType.SpecialO => "Special enhancement",
        Enums.eType.Normal => "Origin enhancement",
        _ => "Enhancement"
    };

    private static string RelativeLevelSuffix(Enums.eEnhRelative relative) => relative switch
    {
        Enums.eEnhRelative.PlusOne => "+1",
        Enums.eEnhRelative.PlusTwo => "+2",
        Enums.eEnhRelative.PlusThree => "+3",
        Enums.eEnhRelative.PlusFour => "+4",
        Enums.eEnhRelative.PlusFive => "+5",
        Enums.eEnhRelative.MinusOne => "-1",
        Enums.eEnhRelative.MinusTwo => "-2",
        Enums.eEnhRelative.MinusThree => "-3",
        _ => string.Empty
    };

    private static string UnitSuffix(string unit) => string.IsNullOrWhiteSpace(unit) ? string.Empty : unit == "%" ? "%" : $" {unit}";
    private static string FriendlyEnum(string value) => value.Replace('_', ' ').Trim();
}

internal enum DataViewEnhancementEditAction
{
    OpenPicker,
    Remove
}

internal sealed class DataViewEnhancementEditRequestedEventArgs : EventArgs
{
    internal DataViewEnhancementEditRequestedEventArgs(
        int powerIndex,
        int slotIndex,
        DataViewEnhancementEditAction action,
        Rectangle anchorBounds,
        Control anchorControl)
    {
        PowerIndex = powerIndex;
        SlotIndex = slotIndex;
        Action = action;
        AnchorBounds = anchorBounds;
        AnchorControl = anchorControl;
    }

    internal int PowerIndex { get; }
    internal int SlotIndex { get; }
    internal DataViewEnhancementEditAction Action { get; }
    internal Rectangle AnchorBounds { get; }
    internal Control AnchorControl { get; }
}

internal enum PowerOutcomeKind
{
    Damage,
    Healing,
    Absorb,
    Endurance,
    Recovery,
    Support,
    Control,
    Revive,
    Summon,
    TemporarySummon,
    PetUpgrade,
    Delivery
}

internal sealed record PowerOutcomeContribution(
    string SourceName,
    string Detail,
    double TriggerValue,
    double ExpectedValue,
    float Probability,
    float ProcsPerMinute,
    string Recipient,
    string Unit,
    float NominalTicks = 1f,
    float EffectiveTicks = 1f,
    float DurationSeconds = 0f,
    float DelaySeconds = 0f,
    float ApplicationPeriodSeconds = 0f,
    bool CancelOnMiss = false,
    PseudoPetRecurrenceInfo? Recurrence = null,
    Enums.eDamage? DamageType = null);

internal sealed record PowerOutcomePresentation(
    PowerOutcomeKind Kind,
    string Title,
    string PrimaryText,
    string UnitText,
    string RecipientText,
    double BaseValue,
    double SlottedValue,
    double BuildValue,
    double ProcExpectedValue,
    string CompositionLabel,
    IReadOnlyList<string> TypeLabels,
    string SecondaryValueText,
    string DurationText,
    IReadOnlyList<string> DescriptorLines,
    IReadOnlyList<PowerOutcomeContribution> Contributions,
    string TooltipText,
    string EntityUid = "",
    bool CanOpenPetView = false,
    bool HasImmediateDamage = false,
    bool HasPeriodicDamage = false)
{
    internal PowerOutcomeFamily? Family { get; init; }
    internal PowerEffectScope Scope { get; init; } = PowerEffectScope.Unspecified;
    internal IReadOnlyList<PowerOutcomeRow> SourceRows { get; init; } = Array.Empty<PowerOutcomeRow>();
    internal Enums.eEffectType? NativeEffectType { get; init; }
    internal bool IsPrimary { get; init; }
    internal bool IsDrawback { get; init; }
    internal bool EffectsOnly { get; init; }
    internal bool IsZeroScenarioProjection { get; init; }
    internal double InitialBuildValue { get; init; }
    internal double PeriodicBuildValue { get; init; }
    internal double ConditionalExpectedValue { get; init; }
    internal double ConditionalTriggerValue { get; init; }
    internal float? ConditionalProbability { get; init; }
    internal string ConditionalContributionLabel { get; init; } = string.Empty;
    internal int AggregateTargetCount { get; init; } = 1;
    internal double AggregateBuildValue { get; init; }
    internal bool HasAggregateResult => AggregateTargetCount > 1;
    internal bool HasConditionalContribution => Math.Abs(ConditionalExpectedValue) > 0.000001d;
    internal double ModifiedContributionValue =>
        BuildValue - BaseValue - ConditionalExpectedValue;
    internal bool IsQuantitative => Kind is not (PowerOutcomeKind.Revive or PowerOutcomeKind.Summon or PowerOutcomeKind.TemporarySummon or PowerOutcomeKind.PetUpgrade or PowerOutcomeKind.Delivery);
    internal bool HasProcContribution => ProcExpectedValue > 0.000001d;
}

internal sealed record PowerOutcomeGroup(
    IReadOnlyList<PowerOutcomePresentation> Outcomes,
    bool HasQualifyingSlottedProc,
    bool IncludeSlottedProcs)
{
    internal static readonly PowerOutcomeGroup Empty = new(Array.Empty<PowerOutcomePresentation>(), false, false);
    internal IReadOnlyList<PowerOutcomePresentation> Primary => Outcomes.Any(o => o.IsPrimary)
        ? Outcomes.Where(o => o.IsPrimary).ToArray() : Outcomes.Where(o => !o.EffectsOnly).Take(1).ToArray();
    internal PowerOutcomePresentation? Dominant => Primary.FirstOrDefault();
    internal IReadOnlyList<PowerOutcomePresentation> Secondary => Outcomes.Except(Primary).Where(o => !o.EffectsOnly).Take(3).ToArray();
    internal int OverflowCount => Outcomes.Count - Primary.Count - Secondary.Count;
}

/// <summary>
/// Keeps the Info tab's secondary results limited to effects controlled by the
/// selected power's own scenario slider. The complete receipt remains available
/// to Effects; a fixed secondary result must never be presented as if it scales.
/// </summary>
internal static class PowerInfoScaledOutcomeSelector
{
    internal static IReadOnlyList<PowerOutcomePresentation> Select(
        PowerOutcomeGroup group,
        IPower authoredPower,
        IPower resolvedPower,
        bool hasScenarioSlider)
    {
        if (!hasScenarioSlider || group.Outcomes.Count == 0)
            return Array.Empty<PowerOutcomePresentation>();

        var inputKeys = PowerEntry.GetPlannerInputs(authoredPower)
            .Select(input => input.Key)
            .ToHashSet(StringComparer.Ordinal);
        var bindings = PowerEntry.GetPlannerInputBindings(authoredPower)
            .Where(binding => inputKeys.Contains(binding.InputKey) &&
                binding.Kind is ("repeat-source-count" or "source-presence-count" or "expression-variable"))
            .ToArray();
        var variableEffects = authoredPower.VariableEnabled
            ? resolvedPower.Effects.Where(effect => effect.VariableModified && !effect.IgnoreScaling).ToArray()
            : Array.Empty<IEffect>();

        return group.Outcomes
            .Where(outcome => !outcome.IsPrimary && outcome.IsQuantitative)
            .Where(outcome => outcome.SourceRows.Any(row =>
                !row.IsProc && !row.IsEnhancementEffect &&
                (bindings.Any(binding => PowerEntry.BindingMatchesSource(
                     binding.PowerKey, binding.SourceSelector, row.OmniSource)) ||
                 variableEffects.Any(effect =>
                     !string.IsNullOrWhiteSpace(row.OmniSource) &&
                     string.Equals(effect.OmniSource, row.OmniSource, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(effect.EffectId, row.EffectId, StringComparison.OrdinalIgnoreCase)))) ||
                outcome.NativeEffectType is { } type && authoredPower.Effects.Any(effect =>
                    effect.EffectType == type && bindings.Any(binding => PowerEntry.BindingMatchesSource(
                        binding.PowerKey, binding.SourceSelector, effect.OmniSource))))
            .Take(3)
            .ToArray();
    }
}

internal sealed class DataViewProcInclusionChangedEventArgs(int historyIndex, bool include) : EventArgs
{
    internal int HistoryIndex { get; } = historyIndex;
    internal bool Include { get; } = include;
}

internal static class PowerOutcomePresentationBuilder
{
    private const double Epsilon = 0.000001d;

    private static readonly PowerOutcomeFamily[] NumericOrder =
    [
        PowerOutcomeFamily.Damage,
        PowerOutcomeFamily.Heal,
        PowerOutcomeFamily.HitPoints,
        PowerOutcomeFamily.Absorb,
        PowerOutcomeFamily.DamageBuff,
        PowerOutcomeFamily.Mez,
        PowerOutcomeFamily.Defense,
        PowerOutcomeFamily.Resistance,
        PowerOutcomeFamily.ToHit,
        PowerOutcomeFamily.Recovery,
        PowerOutcomeFamily.Endurance,
        PowerOutcomeFamily.Regeneration,
        PowerOutcomeFamily.RunSpeed,
        PowerOutcomeFamily.FlySpeed,
        PowerOutcomeFamily.JumpSpeed,
        PowerOutcomeFamily.JumpHeight
    ];

    internal static PowerOutcomeGroup Build(
        IPower basePower,
        IPower enhancedPower,
        PowerCalculationSnapshot? calculationSnapshot,
        PowerEntry? buildEntry,
        IPower? authoredPower = null,
        bool powersAlreadyResolved = false,
        PlannerCombatContext? combatContext = null,
        bool stabilizeScenarioPrimary = true)
    {
        var presentationSource = authoredPower ?? basePower;
        if (buildEntry?.Power?.FullName == presentationSource.FullName)
            presentationSource = buildEntry.Power;
        var receipt = calculationSnapshot?.OutcomeReceipt ?? BuildResolvedPresentationReceipt(
            basePower,
            enhancedPower,
            powersAlreadyResolved,
            combatContext);
        // PowerEntry.ProcInclude is the long-standing planner exclusion toggle:
        // false means the slotted proc participates in the power calculation.
        var includeProcs = buildEntry != null && !buildEntry.ProcInclude;
        var hasSlottedProc = buildEntry?.HasProc() == true;
        var outcomes = new List<PowerOutcomePresentation>();

        AddSummonOrDeliveryOutcome(outcomes, presentationSource, ResolvePresentationPower(enhancedPower));

        foreach (var family in NumericOrder)
        {
            if (!receipt.TryGetFamily(family, out var familyReceipt))
            {
                continue;
            }

            foreach (var recipientRows in familyReceipt.Rows
                         .GroupBy(row => (Scope: ResolveOutcomeScope(row, enhancedPower),
                             Aspect: family == PowerOutcomeFamily.HitPoints ? row.Aspect : Enums.eAspect.Cur,
                             Protection: family == PowerOutcomeFamily.Mez && (row.AssembledBaseValue < 0 || row.FinalValue < 0))))
            {
                var rows = recipientRows.ToArray();
                var channels = family == PowerOutcomeFamily.Mez
                    ? rows.GroupBy(row => row.MezType).Select(g => g.ToArray()).ToArray()
                    : family is PowerOutcomeFamily.Defense or PowerOutcomeFamily.Resistance or PowerOutcomeFamily.DamageBuff
                    ? rows.GroupBy(row => row.DamageType ?? Enums.eDamage.None).Select(g => g.ToArray()).ToArray()
                    : new[] { rows };
                // Equal typed channels describe coverage, not additive bonuses. Keep unequal
                // channels as distinct results instead of inventing one summed percentage.
                var values = channels.Select(channel => (Rows: channel, Outcome: BuildNumericOutcome(
                        family, OutcomeRecipient(recipientRows.Key.Scope), channel,
                        // Family-wide attribution cannot be assigned to a narrower
                        // recipient/type without per-channel source evidence.
                        channel.Length == familyReceipt.Rows.Count ? familyReceipt.SourceDeltas : Array.Empty<PowerOutcomeSourceDelta>(),
                        enhancedPower, includeProcs)))
                    .Where(item => item.Outcome != null)
                    .GroupBy(item => (item.Outcome!.BaseValue, item.Outcome.SlottedValue, item.Outcome.BuildValue,
                        item.Outcome.ProcExpectedValue, item.Outcome.DurationText));
                foreach (var equalChannels in values)
                {
                    var outcome = equalChannels.First().Outcome!;
                    var types = equalChannels.SelectMany(item => item.Outcome!.TypeLabels).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    outcomes.Add(outcome with
                    {
                        Family = family, Scope = recipientRows.Key.Scope,
                        SourceRows = equalChannels.SelectMany(item => item.Rows).ToArray(),
                        TypeLabels = types,
                        Title = family == PowerOutcomeFamily.Mez && types.Length > 1
                            ? outcome.Kind == PowerOutcomeKind.Support ? "CONTROL PROTECTION" : "CONTROL"
                            : outcome.Title
                    });
                }
            }
        }

        AddReviveOutcome(outcomes, enhancedPower);
        AddNativeSupportOutcomes(outcomes, basePower, enhancedPower);

        outcomes = SelectPurposes(outcomes, presentationSource, basePower);
        ApplyAggregateTargetResult(outcomes, basePower, buildEntry);

        var group = outcomes.Count == 0
            ? PowerOutcomeGroup.Empty
            : new PowerOutcomeGroup(outcomes, hasSlottedProc, includeProcs);
        if (!stabilizeScenarioPrimary || buildEntry?.Power == null ||
            !HasScenarioScaledEffects(presentationSource)) return group;

        // A reviewed redirect payload may define the headline for a branch whose
        // bound effect disappears entirely at zero targets. The snapshot already
        // selected that payload, so use its source binding rather than evaluating
        // its life-state condition again against whichever character is current.
        var reviewedZeroLead = KeepReviewedPayloadPrimaryAtZero(
            group, presentationSource, basePower, buildEntry);
        if (reviewedZeroLead != null) return reviewedZeroLead;

        // Decide the headline from the authored, unscaled power instead of the
        // current target count. A count of zero can suppress the very effect
        // that defines the power (for example Dark Regeneration's self heal).
        // Use the redirect branch already selected for this snapshot. Re-resolving
        // the shell here can read a different ambient character's alive state and
        // promote the wrong headline when the scenario count is zero.
        var selectedPayload = !string.Equals(basePower.FullName, presentationSource.FullName,
                StringComparison.OrdinalIgnoreCase)
            ? DatabaseAPI.GetPowerByFullName(basePower.FullName)
            : null;
        var authoredPayload = selectedPayload is null
            ? PlannerEffectResolver.ApplyRedirect(new Power(presentationSource))
            : new Power(selectedPayload) { Level = basePower.Level, Stacks = basePower.Stacks };
        var authoredGroup = Build(authoredPayload, authoredPayload, null, null,
            presentationSource, combatContext: combatContext, stabilizeScenarioPrimary: false);
        var authoredPrimary = authoredGroup.Dominant;
        // Direct-damage drains such as Dark Consumption describe their damage
        // first, then the caster's Endurance return. The generic friendly-effect
        // preference would otherwise promote that variable return to the
        // headline as soon as one target is counted.
        if (authoredPrimary?.Family == PowerOutcomeFamily.Endurance &&
            DeclaredLeadFamily(presentationSource.DescShort, authoredGroup.Outcomes) == PowerOutcomeFamily.Damage)
        {
            authoredPrimary = authoredGroup.Outcomes.FirstOrDefault(outcome =>
                outcome.Family == PowerOutcomeFamily.Damage && outcome.Scope == PowerEffectScope.Enemies &&
                outcome.IsQuantitative) ?? authoredPrimary;
        }

        return KeepAuthoredPrimary(group, authoredPrimary, presentationSource, enhancedPower, buildEntry);
    }

    private static PowerOutcomeGroup? KeepReviewedPayloadPrimaryAtZero(
        PowerOutcomeGroup current, IPower source, IPower resolvedPower, PowerEntry entry)
    {
        if (string.Equals(source.FullName, resolvedPower.FullName, StringComparison.OrdinalIgnoreCase) ||
            resolvedPower is not Power payload ||
            !Enum.TryParse<PowerOutcomeFamily>(payload.PlannerPrimaryOutcomeFamily, true, out var family))
            return null;

        var effectType = family switch
        {
            PowerOutcomeFamily.Heal => Enums.eEffectType.Heal,
            PowerOutcomeFamily.Absorb => Enums.eEffectType.Absorb,
            _ => Enums.eEffectType.None
        };
        if (effectType == Enums.eEffectType.None ||
            current.Outcomes.Any(outcome => outcome.Family == family && outcome.IsQuantitative))
            return null;

        var values = PowerEntry.GetEffectivePlannerInputs(source, entry);
        var zeroBindings = PowerEntry.GetPlannerInputBindings(source)
            .Where(binding => binding.Kind is ("repeat-source-count" or "source-presence-count") &&
                values.TryGetValue(binding.InputKey, out var value) && value == 0)
            .ToArray();
        if (zeroBindings.Length == 0) return null;

        var effect = resolvedPower.Effects.FirstOrDefault(candidate =>
            candidate.EffectType == effectType &&
            candidate.EffectClass is not (Enums.eEffectClass.Ignored or Enums.eEffectClass.Special) &&
            candidate.PvXInclude() &&
            candidate.AdvancedConditions.Rows.All(row =>
                row.EvaluationMode == AdvancedConditionEvaluationMode.ReportOnly ||
                row.Kind == AdvancedConditionKind.CombatSetting &&
                row.Subject.Equals("cfg.player.isAlive", StringComparison.OrdinalIgnoreCase)) &&
            zeroBindings.Any(binding => PowerEntry.BindingMatchesSource(
                binding.PowerKey, binding.SourceSelector, candidate.OmniSource)));
        if (effect == null) return null;

        var scope = PowerEffectPresentationBuilder.ResolveScope(resolvedPower, effect);
        var recipient = OutcomeRecipient(scope);
        var zeroLead = new PowerOutcomePresentation(
            GetKind(family, false), GetTitle(family, recipient, false, 0), "0",
            GetUnit(family, []), recipient, 0, 0, 0, 0,
            GetCompositionLabel(family), Array.Empty<string>(), string.Empty, string.Empty,
            Array.Empty<string>(), Array.Empty<PowerOutcomeContribution>(),
            "No affected targets at the selected count.")
        {
            Family = family,
            Scope = scope,
            NativeEffectType = effectType,
            IsPrimary = true,
            IsZeroScenarioProjection = true
        };
        return current with
        {
            Outcomes = [zeroLead, .. current.Outcomes.Select(outcome => outcome with { IsPrimary = false })]
        };
    }

    private static bool HasScenarioScaledEffects(IPower source)
    {
        if (source.VariableEnabled) return true;
        var inputs = PowerEntry.GetPlannerInputs(source).Select(input => input.Key)
            .ToHashSet(StringComparer.Ordinal);
        return PowerEntry.GetPlannerInputBindings(source).Any(binding =>
            inputs.Contains(binding.InputKey) &&
            binding.Kind is ("repeat-source-count" or "source-presence-count" or "expression-variable"));
    }

    private static PowerOutcomeGroup KeepAuthoredPrimary(
        PowerOutcomeGroup current,
        PowerOutcomePresentation? authoredPrimary,
        IPower source,
        IPower enhancedPower,
        PowerEntry entry)
    {
        if (authoredPrimary?.Family == null || !authoredPrimary.IsQuantitative)
            return current;

        var authoredScope = authoredPrimary.Scope == PowerEffectScope.Unspecified
            ? ResolveBoundScope(authoredPrimary, source)
            : authoredPrimary.Scope;
        var selected = current.Outcomes.FirstOrDefault(outcome =>
            outcome.Family == authoredPrimary.Family && outcome.Scope == authoredScope &&
            outcome.Kind == authoredPrimary.Kind &&
            string.Equals(outcome.Title, authoredPrimary.Title, StringComparison.OrdinalIgnoreCase) &&
            (authoredPrimary.TypeLabels.Count == 0 ||
             outcome.TypeLabels.SequenceEqual(authoredPrimary.TypeLabels, StringComparer.OrdinalIgnoreCase)));
        if (selected == null)
        {
            // Do not resurrect an effect hidden by combat mode, PvP rules, or a
            // different condition. A zero count is the only case where the
            // authored effect is shown as an explicitly empty result.
            var values = PowerEntry.GetEffectivePlannerInputs(source, entry);
            var bindings = PowerEntry.GetPlannerInputBindings(source);
            var suppressedByZeroCount = bindings.Any(binding =>
                (binding.Kind is "repeat-source-count" or "source-presence-count") &&
                values.TryGetValue(binding.InputKey, out var value) && value == 0 &&
                (authoredPrimary.SourceRows.Any(row => PowerEntry.BindingMatchesSource(
                     binding.PowerKey, binding.SourceSelector, row.OmniSource)) ||
                 authoredPrimary.NativeEffectType is { } type && source.Effects.Any(effect =>
                     effect.EffectType == type && PowerEntry.BindingMatchesSource(
                         binding.PowerKey, binding.SourceSelector, effect.OmniSource))));
            // Older packages may omit a zero-presence binding for the authored
            // headline. The resolved effect itself still proves the zero-count
            // scenario suppressed it, without projecting unrelated PvP effects.
            suppressedByZeroCount |= values.Values.Any(value => value == 0) &&
                authoredPrimary.SourceRows.Any(row => enhancedPower.Effects.Any(effect =>
                    effect.PvXInclude() && Math.Abs(effect.Scale) <= Epsilon &&
                    string.Equals(effect.OmniSource, row.OmniSource, StringComparison.OrdinalIgnoreCase)));
            if (!suppressedByZeroCount) return current;

            selected = authoredPrimary with
            {
                PrimaryText = "0",
                BaseValue = 0,
                SlottedValue = 0,
                BuildValue = 0,
                ProcExpectedValue = 0,
                SecondaryValueText = string.Empty,
                Contributions = Array.Empty<PowerOutcomeContribution>(),
                SourceRows = Array.Empty<PowerOutcomeRow>(),
                TooltipText = "No affected targets at the selected count.",
                InitialBuildValue = 0,
                PeriodicBuildValue = 0,
                ConditionalExpectedValue = 0,
                ConditionalTriggerValue = 0,
                AggregateTargetCount = 1,
                AggregateBuildValue = 0,
                Scope = authoredScope,
                RecipientText = OutcomeRecipient(authoredScope),
                IsZeroScenarioProjection = true
            };
            return current with
            {
                Outcomes = [selected with { IsPrimary = true, EffectsOnly = false },
                    .. current.Outcomes.Select(outcome => outcome with { IsPrimary = false })]
            };
        }

        if (selected.IsPrimary) return current;
        return current with
        {
            Outcomes = current.Outcomes.Select(outcome => outcome with
            {
                IsPrimary = ReferenceEquals(outcome, selected),
                EffectsOnly = ReferenceEquals(outcome, selected) ? false : outcome.EffectsOnly
            }).OrderByDescending(outcome => outcome.IsPrimary).ToArray()
        };
    }

    private static PowerEffectScope ResolveBoundScope(PowerOutcomePresentation outcome, IPower source)
    {
        var scopes = new HashSet<PowerEffectScope>();
        foreach (var binding in PowerEntry.GetPlannerInputBindings(source))
        {
            var boundRows = outcome.SourceRows.Where(row => PowerEntry.BindingMatchesSource(
                binding.PowerKey, binding.SourceSelector, row.OmniSource)).ToArray();
            if (boundRows.Length == 0) continue;
            if (!DataKey.TryParse(binding.PowerKey, out var key) ||
                DatabaseAPI.GetPowerByFullName(key.Identity) is not { } boundPower)
                continue;
            foreach (var row in boundRows)
            {
                foreach (var effect in boundPower.Effects.Where(effect =>
                             string.Equals(effect.OmniSource, row.OmniSource, StringComparison.OrdinalIgnoreCase)))
                {
                    var scope = PowerEffectPresentationBuilder.ResolveScope(boundPower, effect);
                    if (scope != PowerEffectScope.Unspecified) scopes.Add(scope);
                }
            }
        }

        return scopes.Count == 1 ? scopes.Single() : PowerEffectScope.Unspecified;
    }

    private static PowerOutcomeReceipt BuildResolvedPresentationReceipt(
        IPower basePower,
        IPower enhancedPower,
        bool powersAlreadyResolved,
        PlannerCombatContext? combatContext)
    {
        IPower resolvedBase;
        IPower resolvedEnhanced;
        if (powersAlreadyResolved)
        {
            resolvedBase = new Power(basePower);
            resolvedEnhanced = new Power(enhancedPower);
        }
        else
        {
            var context = new PlannerEffectResolutionContext(useRulesetDefaults: false)
            {
                ApplyRedirects = false,
                AbsorbPetEffects = true,
                ExpandGrantPowers = true,
                ExpandExecutePowers = true,
                MaxExpansionDepth = PlannerEffectResolutionContext.DefaultMaxExpansionDepth
            };
            resolvedBase = PlannerEffectResolver.ResolvePower(basePower, context).ResolvedPower;
            resolvedEnhanced = PlannerEffectResolver.ResolvePower(enhancedPower, context).ResolvedPower;
        }

        var assembled = new Power(resolvedBase);
        var preBuff = new Power(resolvedEnhanced);
        var final = new Power(resolvedEnhanced);
        return PowerOutcomeReceiptBuilder.Build(
            resolvedBase,
            assembled,
            resolvedEnhanced,
            preBuff,
            final,
            null,
            combatContext);
    }

    private static void AddReviveOutcome(List<PowerOutcomePresentation> outcomes, IPower power)
    {
        if (outcomes.Any(outcome => outcome.Kind == PowerOutcomeKind.Revive)) return;
        var text = $"{power.DescShort} {power.DescLong} {power.DescLongFormatted}";
        var explicitlyTargetsDefeated = IsDeadTarget(power.Target) || IsDeadTarget(power.EntitiesAffected);
        var describedAsRevive = text.Contains("revive", StringComparison.OrdinalIgnoreCase) ||
                                text.Contains("resurrect", StringComparison.OrdinalIgnoreCase) ||
                                text.Contains("ally rez", StringComparison.OrdinalIgnoreCase) ||
                                text.Contains("self rez", StringComparison.OrdinalIgnoreCase);
        if (!explicitlyTargetsDefeated && !describedAsRevive)
        {
            return;
        }

        var restoresFull = text.Contains("full Hit Points", StringComparison.OrdinalIgnoreCase) ||
                           text.Contains("full health", StringComparison.OrdinalIgnoreCase);
        var restoresEndurance = text.Contains("Endurance", StringComparison.OrdinalIgnoreCase);
        var primary = restoresFull ? "100" : "Revives";
        var unit = restoresFull ? "% HP" : string.Empty;
        // Legacy description fallback only: a caster-targeted delivery power may
        // revive allies, so Caster on the activation alone does not prove self-rez.
        var selfRevive = power.Target == Enums.eEntity.Caster && !explicitlyTargetsDefeated &&
                         text.Contains("self rez", StringComparison.OrdinalIgnoreCase);
        var descriptors = new List<string> { selfRevive ? "Revives the caster" : "Restores a defeated ally" };
        if (restoresEndurance) descriptors.Add("Restores Endurance");
        if (text.Contains("protected", StringComparison.OrdinalIgnoreCase)) descriptors.Add("Includes post-revive protection");

        outcomes.Add(new PowerOutcomePresentation(
            PowerOutcomeKind.Revive,
            "REVIVE",
            primary,
            unit,
            selfRevive ? "Self" : "Defeated ally",
            restoresFull ? 100d : 0d,
            restoresFull ? 100d : 0d,
            restoresFull ? 100d : 0d,
            0d,
            string.Empty,
            Array.Empty<string>(),
            restoresEndurance ? "HP + Endurance" : string.Empty,
            string.Empty,
            descriptors,
            Array.Empty<PowerOutcomeContribution>(),
            string.Join("\r\n", descriptors)) { Family = PowerOutcomeFamily.Revive,
                Scope = selfRevive ? PowerEffectScope.Self : PowerEffectScope.Allies });
    }

    private static void AddNativeSupportOutcomes(
        List<PowerOutcomePresentation> outcomes,
        IPower basePower,
        IPower enhancedPower)
    {
        var supportedTypes = new HashSet<Enums.eEffectType>
        {
            Enums.eEffectType.RechargeTime,
            Enums.eEffectType.Accuracy,
            Enums.eEffectType.MezProtect,
            Enums.eEffectType.MezResist,
            Enums.eEffectType.Elusivity
        };
        var baseRows = PowerEffectPresentationBuilder.Build(basePower, basePower)
            .SelectMany(group => group.Rows)
            .ToDictionary(row => row.StableKey, row => row, StringComparer.Ordinal);
        var enhancedRows = PowerEffectPresentationBuilder.Build(basePower, enhancedPower)
            .SelectMany(group => group.Rows)
            .Where(row => supportedTypes.Contains(row.EffectType));

        foreach (var row in enhancedRows)
        {
            var finalValue = row.Contributions.Sum(contribution => contribution.Amount);
            var baseValue = baseRows.TryGetValue(row.StableKey, out var baseRow)
                ? baseRow.Contributions.Sum(contribution => contribution.Amount)
                : finalValue;
            if (Math.Abs(finalValue) <= Epsilon && Math.Abs(baseValue) <= Epsilon)
            {
                continue;
            }

            var recipient = OutcomeRecipient(row.Scope);
            var duration = row.Contributions.Select(contribution => contribution.DurationSeconds).DefaultIfEmpty(0f).Max();
            var unit = row.Contributions.Select(contribution => contribution.Unit)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
            var title = row.Label.ToUpperInvariant();
            if (outcomes.Any(outcome => outcome.Title.Equals(title, StringComparison.OrdinalIgnoreCase) &&
                                        outcome.RecipientText.Equals(recipient, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            outcomes.Add(new PowerOutcomePresentation(
                PowerOutcomeKind.Support,
                title,
                FormatNumber(finalValue),
                unit,
                recipient,
                baseValue,
                finalValue,
                finalValue,
                0d,
                string.Empty,
                row.SubtypeChips,
                string.Empty,
                duration > Epsilon ? $"{FormatNumber(duration)} s" : string.Empty,
                Array.Empty<string>(),
                Array.Empty<PowerOutcomeContribution>(),
                row.TooltipText) { Scope = row.Scope, NativeEffectType = baseRow != null ? row.EffectType : null,
                    Family = row.EffectType switch
                    {
                        Enums.eEffectType.RechargeTime => PowerOutcomeFamily.Recharge,
                        Enums.eEffectType.Accuracy => PowerOutcomeFamily.Accuracy,
                        Enums.eEffectType.MezProtect or Enums.eEffectType.MezResist => PowerOutcomeFamily.Mez,
                        _ => null
                    } });
        }
    }

    private static PowerOutcomePresentation? BuildNumericOutcome(
        PowerOutcomeFamily family,
        string recipient,
        IReadOnlyList<PowerOutcomeRow> rows,
        IReadOnlyList<PowerOutcomeSourceDelta> sourceDeltas,
        IPower power,
        bool includeProcs)
    {
        var procRows = rows.Where(IsQualifyingProcRow).ToArray();
        var nativeRows = rows.Where(row => !IsQualifyingProcRow(row)).ToArray();
        var conditionalRows = family == PowerOutcomeFamily.Damage
            ? nativeRows.Where(row =>
                row.Lineage == PowerOutcomeLineage.ConditionalBonus &&
                !string.IsNullOrWhiteSpace(row.ConditionName)).ToArray()
            : Array.Empty<PowerOutcomeRow>();
        var baseRows = family == PowerOutcomeFamily.Damage
            ? nativeRows.Where(row =>
                row.Lineage == PowerOutcomeLineage.BasePower ||
                row.Lineage == PowerOutcomeLineage.ConditionalBonus &&
                string.IsNullOrWhiteSpace(row.ConditionName)).ToArray()
            : nativeRows;
        var nativeBase = baseRows.Sum(row => row.AssembledBaseValue);
        var nativeSlotted = baseRows.Sum(row => row.PreBuffValue);
        var nativeBuild = nativeRows.Sum(row => row.FinalValue);
        var conditionalExpected = conditionalRows.Sum(row => row.FinalValue);
        var conditionalTrigger = conditionalRows.Sum(ResolveTriggerValue);
        var conditionalProbability = ResolveCommonConditionalProbability(conditionalRows);
        var conditionalLabel = ResolveConditionalContributionLabel(conditionalRows);
        var procExpected = includeProcs
            ? AggregateOutcomeValues(family, procRows.Select(ResolveExpectedValue))
            : 0d;
        var displayTotal = nativeBuild + procExpected;

        if (Math.Abs(displayTotal) <= Epsilon && Math.Abs(nativeBase) <= Epsilon && Math.Abs(nativeSlotted) <= Epsilon &&
            nativeRows.All(row => row.IsEnhancementEffect || row.Lineage is PowerOutcomeLineage.Proc or PowerOutcomeLineage.OtherBonusEffect))
        {
            return null;
        }

        var isDeadTarget = recipient != "Self" && (IsDeadTarget(power.Target) || IsDeadTarget(power.EntitiesAffected));
        var kind = GetKind(family, isDeadTarget);
        var title = GetTitle(family, recipient, isDeadTarget, nativeBuild);
        var unit = GetUnit(family, rows);
        var scale = UsesPercentUnit(family, rows) ? 100d : 1d;
        var primary = family == PowerOutcomeFamily.Mez
            ? $"Mag {FormatNumber(Math.Abs(displayTotal))}"
            : DataViewDirectionText.FormatAmount(title, displayTotal * scale);
        var duration = rows.Max(row => row.DurationSeconds);
        var secondaryValue = family switch
        {
            PowerOutcomeFamily.Mez => string.Empty,
            PowerOutcomeFamily.Recharge when Math.Abs(nativeBase) > Epsilon =>
                FormatSignedPercent((nativeBase - nativeBuild) / Math.Abs(nativeBase) * 100d),
            _ => string.Empty
        };

        // Proc damage is already identified in the proc contribution and composition
        // segment. The approved Damage types field describes the power's direct damage
        // and must not repeat a slotted proc's damage type.
        var typeRows = family == PowerOutcomeFamily.Damage ? nativeRows : rows;
        var typeLabels = typeRows
            .Select(row => family switch
            {
                PowerOutcomeFamily.Damage when row.DamageType is { } damage && damage != Enums.eDamage.None => damage.ToString(),
                PowerOutcomeFamily.Defense or PowerOutcomeFamily.Resistance or PowerOutcomeFamily.DamageBuff when row.DamageType is { } damage && damage != Enums.eDamage.None => damage.ToString(),
                PowerOutcomeFamily.Mez when row.MezType is { } mez && mez != Enums.eMez.None => mez.ToString(),
                _ => string.Empty
            })
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (family == PowerOutcomeFamily.Mez && typeLabels.Length == 1)
        {
            title = typeLabels[0].ToUpperInvariant();
        }
        if (family == PowerOutcomeFamily.Mez && nativeBase < 0)
        {
            title = (typeLabels.Length == 1 ? typeLabels[0].ToUpperInvariant() : "CONTROL") + " PROTECTION";
            kind = PowerOutcomeKind.Support;
        }
        if (family == PowerOutcomeFamily.HitPoints && rows.All(row => row.Aspect == Enums.eAspect.Max))
        {
            title = "MAXIMUM HIT POINTS";
            kind = PowerOutcomeKind.Support;
        }

        var contributions = BuildOutcomeContributions(family, procRows, recipient, unit, scale);

        var hasPeriodicDamage = family == PowerOutcomeFamily.Damage && nativeRows.Any(IsPeriodicDamageRow);
        var hasImmediateDamage = family == PowerOutcomeFamily.Damage && nativeRows.Any(row => !IsPeriodicDamageRow(row));
        var presentationSourceDeltas = family == PowerOutcomeFamily.Damage
            ? ScaleDamageSourceDeltasToDirectDamage(sourceDeltas, nativeRows, baseRows)
            : sourceDeltas;
        var modifierDeltas = BuildOutcomeModifierDeltas(
            presentationSourceDeltas,
            nativeRows,
            nativeBuild - nativeBase - conditionalExpected,
            scale);

        var tooltip = BuildOutcomeTooltip(
            title,
            nativeBase * scale,
            nativeBuild * scale,
            conditionalExpected * scale,
            conditionalTrigger * scale,
            conditionalProbability,
            conditionalLabel,
            procExpected * scale,
            unit,
            contributions,
            family,
            nativeRows,
            scale,
            modifierDeltas);

        return new PowerOutcomePresentation(
            kind,
            title,
            primary,
            unit,
            recipient,
            nativeBase * scale,
            nativeSlotted * scale,
            nativeBuild * scale,
            procExpected * scale,
            GetCompositionLabel(family),
            typeLabels,
            secondaryValue,
            duration > Epsilon ? $"{FormatNumber(duration)} s" : string.Empty,
            Array.Empty<string>(),
            contributions,
            tooltip,
            HasImmediateDamage: hasImmediateDamage,
            HasPeriodicDamage: hasPeriodicDamage)
        {
            Family = family,
            SourceRows = rows,
            InitialBuildValue = family == PowerOutcomeFamily.Damage
                ? nativeRows.Where(row => !IsPeriodicDamageRow(row)).Sum(row => row.FinalValue) * scale
                : 0d,
            PeriodicBuildValue = family == PowerOutcomeFamily.Damage
                ? nativeRows.Where(IsPeriodicDamageRow).Sum(row => row.FinalValue) * scale
                : 0d,
            ConditionalExpectedValue = conditionalExpected * scale,
            ConditionalTriggerValue = conditionalTrigger * scale,
            ConditionalProbability = conditionalProbability,
            ConditionalContributionLabel = conditionalLabel
        };
    }

    private static IReadOnlyList<PowerOutcomeSourceDelta> ScaleDamageSourceDeltasToDirectDamage(
        IReadOnlyList<PowerOutcomeSourceDelta> sourceDeltas,
        IReadOnlyList<PowerOutcomeRow> nativeRows,
        IReadOnlyList<PowerOutcomeRow> baseRows)
    {
        if (sourceDeltas.Count == 0)
        {
            return sourceDeltas;
        }

        var allScaledDelta = nativeRows
            .Where(row => row.Lineage is PowerOutcomeLineage.BasePower or PowerOutcomeLineage.ConditionalBonus)
            .Sum(row => row.FinalValue - row.AssembledBaseValue);
        var directScaledDelta = baseRows.Sum(row => row.FinalValue - row.AssembledBaseValue);
        if (Math.Abs(allScaledDelta) <= Epsilon ||
            Math.Abs(allScaledDelta - directScaledDelta) <= Epsilon)
        {
            return sourceDeltas;
        }

        var directShare = directScaledDelta / allScaledDelta;
        return sourceDeltas
            .Select(delta => delta with { Value = delta.Value * directShare })
            .ToArray();
    }

    private static string ResolveConditionalContributionLabel(
        IReadOnlyList<PowerOutcomeRow> conditionalRows)
    {
        var labels = conditionalRows
            .Select(row => row.ConditionName)
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return labels.Length switch
        {
            0 when conditionalRows.Count > 0 => "Conditional",
            1 => labels[0],
            _ => "Conditional"
        };
    }

    private static float? ResolveCommonConditionalProbability(
        IReadOnlyList<PowerOutcomeRow> conditionalRows)
    {
        if (conditionalRows.Count == 0)
        {
            return null;
        }

        var probability = Math.Clamp(conditionalRows[0].Probability, 0f, 1f);
        return conditionalRows.All(row => Math.Abs(Math.Clamp(row.Probability, 0f, 1f) - probability) <= 0.000001f)
            ? probability
            : null;
    }

    private static void ApplyAggregateTargetResult(
        IList<PowerOutcomePresentation> outcomes,
        IPower power,
        PowerEntry? buildEntry)
    {
        if (buildEntry == null) return;
        var metadataPower = buildEntry.Power ?? power;
        var bindings = PowerEntry.GetPlannerInputBindings(metadataPower)
            .Where(binding => binding.Kind == "aggregate-recipient-count")
            .ToArray();
        if (bindings.Length == 0) return;
        var descriptors = PowerEntry.GetPlannerInputs(metadataPower)
            .Where(input => bindings.Any(binding => binding.InputKey == input.Key))
            .ToDictionary(input => input.Key, StringComparer.Ordinal);

        for (var index = 0; index < outcomes.Count; index++)
        {
            var outcome = outcomes[index];
            if (outcome.Family != PowerOutcomeFamily.Damage || outcome.Scope != PowerEffectScope.Enemies)
                continue;

            var applicable = bindings.Where(binding => descriptors.ContainsKey(binding.InputKey) &&
                outcome.SourceRows.Any(row => PowerEntry.BindingMatchesSource(
                    binding.PowerKey,
                    binding.SourceSelector,
                    row.OmniSource))).ToArray();
            if (applicable.Length == 0) continue;
            var descriptor = descriptors[applicable[0].InputKey];
            var targetCount = Math.Clamp(
                buildEntry.PlannerInputs.GetValueOrDefault(descriptor.Key, descriptor.DefaultValue),
                descriptor.Minimum,
                descriptor.Maximum);
            var boundValue = outcome.SourceRows
                .Where(row => !IsQualifyingProcRow(row) && applicable.Any(binding =>
                    PowerEntry.BindingMatchesSource(binding.PowerKey, binding.SourceSelector, row.OmniSource)))
                .Sum(row => row.FinalValue);
            if (Math.Abs(boundValue) <= Epsilon) continue;

            // Only package-bound enemy contributions repeat. Self effects, grants,
            // shared procs, chains, pets, and all unbound rows remain single-instance.
            outcomes[index] = outcome with
            {
                AggregateTargetCount = targetCount,
                AggregateBuildValue = targetCount == 0
                    ? 0d
                    : outcome.BuildValue + outcome.ProcExpectedValue +
                      boundValue * (targetCount - 1)
            };
        }
    }

    private static IReadOnlyList<PowerOutcomeContribution> BuildOutcomeContributions(
        PowerOutcomeFamily family,
        IReadOnlyList<PowerOutcomeRow> procRows,
        string recipient,
        string unit,
        double scale)
    {
        var groups = family == PowerOutcomeFamily.DamageBuff
            ? procRows.GroupBy(row => string.Join("|",
                row.EnhancementUid,
                row.SourceName,
                row.Probability.ToString("R", CultureInfo.InvariantCulture),
                row.ProcsPerMinute.ToString("R", CultureInfo.InvariantCulture),
                row.ToWho,
                row.Aspect,
                row.DurationSeconds.ToString("R", CultureInfo.InvariantCulture),
                row.EffectId,
                row.ConditionName,
                row.Stacking))
            : procRows.GroupBy(row => row.RowKey);

        return groups
            .Select(group =>
            {
                var row = group.First();
                return new PowerOutcomeContribution(
                    string.IsNullOrWhiteSpace(row.SourceName) ? "Slotted proc" : row.SourceName,
                    BuildContributionDetail(row, family),
                    AggregateOutcomeValues(family, group.Select(ResolveTriggerValue)) * scale,
                    AggregateOutcomeValues(family, group.Select(ResolveExpectedValue)) * scale,
                    row.Probability,
                    row.ProcsPerMinute,
                    recipient,
                    unit,
                    group.Max(item => item.NominalTicks),
                    group.Max(item => item.EffectiveTicks),
                    group.Max(item => item.DurationSeconds),
                    group.Max(item => item.DelaySeconds),
                    group.Max(item => item.ApplicationPeriodSeconds),
                    group.Any(item => item.CancelOnMiss),
                    group.Select(item => item.Recurrence).FirstOrDefault(recurrence => recurrence is { IsValid: true }),
                    row.DamageType);
            })
            .ToArray();
    }

    private static void AddSummonOrDeliveryOutcome(
        List<PowerOutcomePresentation> outcomes,
        IPower sourcePower,
        IPower resolvedPower)
    {
        var summonEffects = sourcePower.Effects
            .Where(effect => effect.EffectType is Enums.eEffectType.EntCreate or Enums.eEffectType.EntCreate_x)
            .Where(effect => effect.Probability > 0f && effect.CanInclude() && effect.PvXInclude())
            .ToArray();
        if (summonEffects.Length == 0)
        {
            if (IsPetUpgrade(sourcePower) || IsPetUpgrade(resolvedPower))
            {
                outcomes.Add(BuildPetUpgradeOutcome(sourcePower));
            }
            else if (LooksLikeTemporarySummon(sourcePower))
            {
                outcomes.Add(BuildDescribedTemporarySummon(sourcePower));
            }
            return;
        }

        var realEntities = summonEffects
            .Select(ResolveEntity)
            .Where(entity => entity is { IsRealPet: true })
            .DistinctBy(entity => entity!.UID, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (realEntities.Length > 0)
        {
            var duration = summonEffects
                .Select(effect => Math.Max(effect.Duration, effect.Absorbed_Duration))
                .DefaultIfEmpty(0f)
                .Max();
            var realGroupName = sourcePower.DisplayName.StartsWith("Summon ", StringComparison.OrdinalIgnoreCase)
                ? sourcePower.DisplayName["Summon ".Length..].Trim()
                : realEntities.Length == 1
                    ? realEntities[0]!.DisplayName
                    : sourcePower.DisplayName;
            var countSuffix = realEntities.Length > 1 ? $" ×{realEntities.Length}" : string.Empty;
            var descriptors = new[]
            {
                $"Type: Commandable {(realEntities.Length > 1 ? "pets" : "pet")}",
                duration >= 9999f || duration <= 0f ? "Duration: Permanent" : $"Duration: {FormatNumber(duration)} s"
            };
            outcomes.Insert(0, new PowerOutcomePresentation(
                PowerOutcomeKind.Summon,
                "SUMMON",
                $"{realGroupName}{countSuffix}",
                string.Empty,
                realEntities.Length > 1 ? "Pets" : "Pet",
                0, 0, 0, 0,
                string.Empty,
                Array.Empty<string>(),
                string.Empty,
                duration > 0f && duration < 9999f ? $"{FormatNumber(duration)} s" : string.Empty,
                descriptors,
                Array.Empty<PowerOutcomeContribution>(),
                "Combat details remain in Pet View.",
                realEntities[0]!.UID,
                true));
            return;
        }

        var pseudoEntities = summonEffects.Select(ResolveEntity).Where(entity => entity is { IsPseudoPet: true }).ToArray();
        if (pseudoEntities.Length == summonEffects.Length || summonEffects.All(effect => ResolveEntity(effect) == null))
        {
            var duration = summonEffects.Select(effect => Math.Max(effect.Duration, effect.Absorbed_Duration)).DefaultIfEmpty(0f).Max();
            var descriptors = BuildDeliveryDescriptors(sourcePower, resolvedPower, duration);
            outcomes.Add(new PowerOutcomePresentation(
                PowerOutcomeKind.Delivery,
                "DELIVERS PLAYER EFFECTS (NOT A SUMMON)",
                sourcePower.DisplayName,
                string.Empty,
                "Area",
                0, 0, 0, 0,
                string.Empty,
                Array.Empty<string>(),
                string.Empty,
                duration > 0f ? $"{FormatNumber(duration)} s" : string.Empty,
                descriptors,
                Array.Empty<PowerOutcomeContribution>(),
                $"Delivered through the {sourcePower.DisplayName} entity. Delivery mechanics only; this is not a controllable pet."));
            return;
        }

        var groupName = summonEffects
            .Select(effect => effect.SummonedEntityName)
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "Temporary allies";
        var groupDuration = summonEffects.Select(effect => Math.Max(effect.Duration, effect.Absorbed_Duration)).DefaultIfEmpty(0f).Max();
        outcomes.Insert(0, new PowerOutcomePresentation(
            PowerOutcomeKind.TemporarySummon,
            "TEMPORARY SUMMON",
            $"{groupName}{(summonEffects.Length > 1 ? $" ×{summonEffects.Length}" : string.Empty)}",
            string.Empty,
            "Group",
            0, 0, 0, 0,
            string.Empty,
            Array.Empty<string>(),
            string.Empty,
            groupDuration > 0f ? $"{FormatNumber(groupDuration)} s" : string.Empty,
            new[] { "Type: Non-commandable group", groupDuration > 0f ? $"Duration: {FormatNumber(groupDuration)} s" : "Duration: Temporary" },
            Array.Empty<PowerOutcomeContribution>(),
            "Temporary summon. Combat details remain in Pet View."));
    }

    private static IReadOnlyList<string> BuildDeliveryDescriptors(IPower sourcePower, IPower resolvedPower, float duration)
    {
        var descriptors = PowerEffectPresentationBuilder.Build(sourcePower, resolvedPower)
            .SelectMany(group => group.Rows)
            .Where(row => !row.Label.Contains("Summon", StringComparison.OrdinalIgnoreCase))
            .Where(row => !string.IsNullOrWhiteSpace(row.ValueText))
            .Select(row => $"{row.Label}: {row.ValueText}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToList();
        if (descriptors.Count == 0 && sourcePower.DescShort.Contains("-Res", StringComparison.OrdinalIgnoreCase))
        {
            descriptors.Add("Resistance Debuff: Applied to affected foes");
        }
        if (descriptors.Count < 2 && sourcePower.DescShort.Contains("-Speed", StringComparison.OrdinalIgnoreCase))
        {
            descriptors.Add("Run Speed: Reduced for affected foes");
        }
        if (duration > 0f)
        {
            descriptors.Add($"Duration: {FormatNumber(duration)} s");
        }
        if (sourcePower.Radius > 0f)
        {
            descriptors.Add($"Radius: {FormatNumber(sourcePower.Radius)} ft");
        }
        if (descriptors.Count == 0)
        {
            descriptors.Add("Result: Delivers the listed target effects at this location");
        }
        return descriptors;
    }

    private static bool LooksLikeTemporarySummon(IPower power)
    {
        var summary = $"{power.DescShort} {power.DescLong}";
        return power.DescShort.Contains("Summon", StringComparison.OrdinalIgnoreCase) ||
               (summary.Contains("come to your aid", StringComparison.OrdinalIgnoreCase) &&
                summary.Contains("stick around", StringComparison.OrdinalIgnoreCase));
    }

    private static PowerOutcomePresentation BuildDescribedTemporarySummon(IPower power)
    {
        var countMatch = Regex.Match(power.DescLong, @"(?<count>\d+)\s+or\s+so", RegexOptions.IgnoreCase);
        var nameMatch = Regex.Match(power.DescLong,
            @"(?:of|summons?)\s+(?:\d+\s+or\s+so\s+)?(?<name>[A-Z][A-Za-z' -]+?)\s+(?:to|who|that)\b");
        var name = nameMatch.Success
            ? nameMatch.Groups["name"].Value.Trim()
            : power.DescShort.StartsWith("Summon ", StringComparison.OrdinalIgnoreCase)
                ? power.DescShort["Summon ".Length..].Trim()
                : power.DisplayName;
        var count = countMatch.Success ? $" ≈ {countMatch.Groups["count"].Value}" : string.Empty;
        return new PowerOutcomePresentation(
            PowerOutcomeKind.TemporarySummon,
            "TEMPORARY SUMMON",
            $"{name}{count}",
            string.Empty,
            "Group",
            0, 0, 0, 0,
            string.Empty,
            Array.Empty<string>(),
            string.Empty,
            string.Empty,
            new[] { "Type: Non-commandable group", "Duration: Temporary" },
            Array.Empty<PowerOutcomeContribution>(),
            "A temporary non-commandable group that does not replace the dedicated Pet View.");
    }

    private static IPower ResolvePresentationPower(IPower power)
    {
        var context = new PlannerEffectResolutionContext(useRulesetDefaults: false)
        {
            ApplyRedirects = false,
            AbsorbPetEffects = true,
            ExpandGrantPowers = true,
            ExpandExecutePowers = true,
            MaxExpansionDepth = PlannerEffectResolutionContext.DefaultMaxExpansionDepth
        };
        return PlannerEffectResolver.ResolvePower(power, context).ResolvedPower;
    }

    private static SummonedEntity? ResolveEntity(IEffect effect)
    {
        if (effect.nSummon < 0 || effect.nSummon >= (DatabaseAPI.Database?.Entities?.Length ?? 0))
        {
            return null;
        }
        return DatabaseAPI.Database.Entities[effect.nSummon];
    }

    private static bool IsPetUpgrade(IPower power)
    {
        return power.Effects.Any(effect =>
            effect.EffectType == Enums.eEffectType.GrantPower &&
            (effect.AffectsPetsOnly() || power.EntitiesAffected.HasFlag(Enums.eEntity.MyPet)));
    }

    private static PowerOutcomePresentation BuildPetUpgradeOutcome(IPower power)
    {
        var petGroups = power.Effects
            .Where(effect => effect.EffectType == Enums.eEffectType.GrantPower)
            .Select(effect => PetGroupName(effect.Summon))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var petEntityUid = ResolvePetUpgradeEntityUid(power);
        return new PowerOutcomePresentation(
            PowerOutcomeKind.PetUpgrade,
            "PET UPGRADE",
            power.DisplayName,
            string.Empty,
            "Pets",
            0, 0, 0, 0,
            string.Empty,
            Array.Empty<string>(),
            string.Empty,
            string.Empty,
            petGroups.Length == 0
                ? new[] { "Result: Grants upgraded powers and abilities" }
                : new[] { $"Applies to: {string.Join(", ", petGroups)}", "Result: Grants upgraded powers and abilities" },
            Array.Empty<PowerOutcomeContribution>(),
            "Resulting pet abilities are shown in Pet View.",
            petEntityUid,
            !string.IsNullOrWhiteSpace(petEntityUid));
    }

    private static string PetGroupName(string fullPowerName)
    {
        var parts = fullPowerName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return string.Empty;
        var petName = Regex.Replace(parts[1], @"_\d+$", string.Empty);
        if (petName.Contains("Demonling", StringComparison.OrdinalIgnoreCase)) return "Demonlings";
        if (petName.Contains("Demon_Prince", StringComparison.OrdinalIgnoreCase)) return "Demon Prince";
        if (petName.Contains("Demon", StringComparison.OrdinalIgnoreCase) ||
            petName.Contains("Gargoyle", StringComparison.OrdinalIgnoreCase)) return "Demons";
        return string.Join(" ", petName.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
    }

    private static string ResolvePetUpgradeEntityUid(IPower power)
    {
        var petKeys = power.Effects
            .Where(effect => effect.EffectType == Enums.eEffectType.GrantPower)
            .Select(effect => effect.Summon.Split('.', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2)
            .Select(parts => Regex.Replace(parts[1], @"_\d+$", string.Empty))
            .ToArray();
        return (DatabaseAPI.Database?.Entities ?? Array.Empty<SummonedEntity>())
            .FirstOrDefault(entity => petKeys.Any(key =>
                entity.UID.Replace("_", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Contains(key.Replace("_", string.Empty, StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase)))
            ?.UID ?? string.Empty;
    }

    private static bool IsQualifyingProcRow(PowerOutcomeRow row)
    {
        return row.IsProc && row.IsEnhancementEffect && row.Lineage == PowerOutcomeLineage.Proc;
    }

    private static double AggregateOutcomeValues(PowerOutcomeFamily family, IEnumerable<double> values)
    {
        var materialized = values.ToArray();
        if (materialized.Length == 0) return 0d;
        return family == PowerOutcomeFamily.DamageBuff
            ? materialized.MaxBy(Math.Abs)
            : materialized.Sum();
    }

    private static double ResolveTriggerValue(PowerOutcomeRow row) =>
        Math.Abs(row.TriggerValue) > Epsilon ? row.TriggerValue : row.FinalValue;

    private static double ResolveExpectedValue(PowerOutcomeRow row) =>
        Math.Abs(row.ExpectedValue) > Epsilon
            ? row.ExpectedValue
            : ResolveTriggerValue(row) * Math.Max(0f, row.Probability);

    private static PowerOutcomeKind GetKind(PowerOutcomeFamily family, bool deadTarget) => family switch
    {
        PowerOutcomeFamily.Damage => PowerOutcomeKind.Damage,
        PowerOutcomeFamily.Heal or PowerOutcomeFamily.HitPoints when deadTarget => PowerOutcomeKind.Revive,
        PowerOutcomeFamily.Heal or PowerOutcomeFamily.HitPoints => PowerOutcomeKind.Healing,
        PowerOutcomeFamily.Absorb => PowerOutcomeKind.Absorb,
        PowerOutcomeFamily.Endurance => PowerOutcomeKind.Endurance,
        PowerOutcomeFamily.Recovery or PowerOutcomeFamily.Regeneration => PowerOutcomeKind.Recovery,
        PowerOutcomeFamily.Mez => PowerOutcomeKind.Control,
        _ => PowerOutcomeKind.Support
    };

    private static List<PowerOutcomePresentation> SelectPurposes(
        List<PowerOutcomePresentation> outcomes, IPower source, IPower resolvedPower)
    {
        // Info leads with one authored purpose and up to three other authored
        // outcomes. Effects retains the complete receipt. This is presentation
        // policy, never an execution EffectClass or a game rule.
        static bool Native(PowerOutcomePresentation o, IPower power)
        {
            if (o.NativeEffectType != null) return true;
            var authoredType = o.Family switch
            {
                PowerOutcomeFamily.Defense => Enums.eEffectType.Defense,
                PowerOutcomeFamily.Resistance => Enums.eEffectType.Resistance,
                PowerOutcomeFamily.Mez => Enums.eEffectType.Mez,
                _ => Enums.eEffectType.None
            };
            return o.SourceRows.Any(row =>
                !row.IsEnhancementEffect && !row.IsProc &&
                row.Lineage is not (PowerOutcomeLineage.OtherBonusEffect or PowerOutcomeLineage.Proc) &&
                // Typed/scalar receipts also contain bonuses imported from other
                // powers. A value absent from this power's base cannot define its
                // authored purpose merely because another build buff supplied it.
                (row.Lineage != PowerOutcomeLineage.Scalar || Math.Abs(row.AssembledBaseValue) > Epsilon ||
                 authoredType != Enums.eEffectType.None && power.Effects.Any(effect => effect.EffectType == authoredType)));
        }
        static bool Friendly(PowerOutcomePresentation o) => o.Scope is PowerEffectScope.Self or PowerEffectScope.Allies or PowerEffectScope.Mixed;
        static bool AdverseFriendlyControl(PowerOutcomePresentation o) =>
            o.Kind == PowerOutcomeKind.Control &&
            o.Scope is (PowerEffectScope.Self or PowerEffectScope.Allies) &&
            o.SourceRows.Any(row => row.MezType is Enums.eMez.Confused or Enums.eMez.Held or
                Enums.eMez.Immobilized or Enums.eMez.Sleep or Enums.eMez.Stunned or
                Enums.eMez.Terrorized or Enums.eMez.Afraid or Enums.eMez.ToggleDrop);
        static bool Drawback(PowerOutcomePresentation o) =>
            o.Family == PowerOutcomeFamily.Damage && o.Scope == PowerEffectScope.Self ||
            AdverseFriendlyControl(o) ||
            Friendly(o) && o.BaseValue < -Epsilon && o.Family != PowerOutcomeFamily.Mez;

        static bool AuxiliaryGroup(PowerOutcomePresentation outcome, IPower power) =>
            Friendly(outcome) && outcome.SourceRows.Count > 0 && outcome.SourceRows.All(row => power.Effects.Any(effect =>
                effect.EffectType == row.EffectType && effect.ToWho == row.ToWho &&
                !string.IsNullOrWhiteSpace(row.OmniSource) && effect.OmniSource == row.OmniSource &&
                effect.EffectId == row.EffectId &&
                effect.EffectTags.Contains("Defiance", StringComparer.OrdinalIgnoreCase)));

        var identity = outcomes.Where(o => o.Kind is PowerOutcomeKind.Revive or PowerOutcomeKind.Summon or
                PowerOutcomeKind.TemporarySummon or PowerOutcomeKind.PetUpgrade)
            .OrderBy(o => o.Kind)
            .ThenBy(o => o.Title, StringComparer.Ordinal)
            .FirstOrDefault();
        var candidates = outcomes.Where(o => Native(o, source) && !Drawback(o) && o.Kind != PowerOutcomeKind.Delivery &&
            !AuxiliaryGroup(o, source)).ToArray();
        // A targeted attack is described by its outgoing damage. For a caster-
        // centered drain or a targeted debuff that feeds an ally benefit, show
        // the received benefit; the hostile component remains in Effects.
        var targetedDamage = source.Target.HasFlag(Enums.eEntity.Foe)
            ? candidates.Where(o => o.Scope == PowerEffectScope.Enemies && o.Family == PowerOutcomeFamily.Damage).ToArray()
            : [];
        // A power can primarily affect foes while granting a secondary self
        // benefit. Follow the authored foe-first shorthand for its headline.
        var foeIndex = source.DescShort?.IndexOf("Foe", StringComparison.OrdinalIgnoreCase) ?? -1;
        var selfIndex = source.DescShort?.IndexOf("Self", StringComparison.OrdinalIgnoreCase) ?? -1;
        var teamIndex = source.DescShort?.IndexOf("Team", StringComparison.OrdinalIgnoreCase) ?? -1;
        var allyIndex = source.DescShort?.IndexOf("Ally", StringComparison.OrdinalIgnoreCase) ?? -1;
        var alliesIndex = source.DescShort?.IndexOf("Allies", StringComparison.OrdinalIgnoreCase) ?? -1;
        var foeFocusedPower = foeIndex >= 0 &&
            new[] { selfIndex, teamIndex, allyIndex, alliesIndex }.Where(index => index >= 0)
                .All(index => foeIndex < index);
        var hostileLeadEffects = foeFocusedPower
            ? candidates.Where(o => o.Scope == PowerEffectScope.Enemies).ToArray()
            : [];
        var friendlyBenefits = candidates.Where(o => Friendly(o) && o.BaseValue >= 0).ToArray();
        var headlineCandidates = targetedDamage.Length > 0 ? targetedDamage :
            hostileLeadEffects.Length > 0 ? hostileLeadEffects :
            friendlyBenefits.Length > 0 ? friendlyBenefits : candidates;
        // The Builder may resolve an authored mixed-purpose power's lead from
        // source evidence. This changes presentation only; Effects still lists
        // every received and outgoing contribution.
        PowerOutcomePresentation? authoredQuantitativeLead = null;
        // A redirect payload can carry a branch-specific Info lead. Prefer its
        // reviewed metadata over the selectable shell, whose identity and inputs
        // still belong to the build entry.
        var familyName = (resolvedPower as Power)?.PlannerPrimaryOutcomeFamily;
        if (string.IsNullOrWhiteSpace(familyName))
            familyName = (source as Power)?.PlannerPrimaryOutcomeFamily;
        // Packages built before DNA Siphon's lead was authored still contain
        // its fixed hostile damage and variable self benefits. Keep the
        // former as the Info headline when a living/dead count changes.
        if (string.IsNullOrWhiteSpace(familyName) &&
            source.FullName.EndsWith(".Bio_Organic_Armor.DNA_Siphon", StringComparison.OrdinalIgnoreCase))
            familyName = nameof(PowerOutcomeFamily.Damage);
        if (Enum.TryParse<PowerOutcomeFamily>(familyName, true, out var packageLead))
        {
            var packageCandidates = candidates.Where(outcome => outcome.Family == packageLead &&
                outcome.IsQuantitative).ToArray();
            if (packageCandidates.Length > 0)
            {
                headlineCandidates = packageCandidates;
                authoredQuantitativeLead = packageCandidates
                    .OrderByDescending(outcome => outcome.Scope == PowerEffectScope.Self)
                    .ThenByDescending(outcome => outcome.BuildValue)
                    .First();
            }
        }
        var leadFamily = DeclaredLeadFamily(source.DescShort, headlineCandidates);
        var preferredScope = targetedDamage.Length > 0 ? PowerEffectScope.Enemies :
            source.Target.HasFlag(Enums.eEntity.Caster) ? PowerEffectScope.Self : PowerEffectScope.Allies;
        // A temporary creature emitted by a targeted attack is secondary to the
        // attack itself (for example, Necromancy's Specter proc). Authored
        // identities such as Revive and Pet Upgrade remain authoritative even
        // when the power also damages foes.
        var selectedIdentity = targetedDamage.Length > 0 &&
            identity?.Kind is PowerOutcomeKind.Summon or PowerOutcomeKind.TemporarySummon
                ? null
                : identity;
        // A reviewed, source-backed numeric lead is more useful in the Info HUD
        // than a descriptive identity such as Revive. Powers without an authored
        // lead keep their usual selection policy.
        var selected = authoredQuantitativeLead ?? selectedIdentity ?? headlineCandidates
            .OrderByDescending(o => o.Family == leadFamily)
            .ThenByDescending(o => o.Scope == preferredScope)
            .ThenByDescending(o => o.Scope == PowerEffectScope.Enemies && o.Family == PowerOutcomeFamily.Damage)
            .ThenByDescending(o => o.TypeLabels.Count)
            .ThenBy(o => o.Family)
            .ThenBy(o => o.Title, StringComparer.Ordinal)
            .FirstOrDefault() ?? outcomes.Where(o => !Drawback(o))
            .OrderBy(o => o.Family).ThenBy(o => o.Title, StringComparer.Ordinal).FirstOrDefault() ??
            outcomes.OrderBy(o => o.Family).ThenBy(o => o.Title, StringComparer.Ordinal).FirstOrDefault();

        // A small set of native, non-drawback results belongs in the power HUD.
        // Do not promote build bonuses, enhancement-only effects, procs, or a
        // description-derived Revive whose live/dead branch is not established.
        var secondary = candidates
            .Where(o => !ReferenceEquals(o, selected) && o.IsQuantitative &&
                        Math.Abs(o.BuildValue) > Epsilon &&
                        (o.NativeEffectType != null || o.SourceRows.Any(row =>
                            !row.IsProc && !row.IsEnhancementEffect &&
                            (row.Lineage is PowerOutcomeLineage.BasePower or PowerOutcomeLineage.ConditionalBonus ||
                             row.Lineage == PowerOutcomeLineage.Scalar &&
                             Math.Abs(row.AssembledBaseValue) > Epsilon))))
            .GroupBy(o => (o.Family, o.Scope))
            .Select(group => group.OrderByDescending(o => o.TypeLabels.Count)
                .ThenByDescending(o => Math.Abs(o.BuildValue)).First())
            .Take(3)
            .ToArray();

        return outcomes.Select(o =>
        {
            var drawback = Drawback(o);
            return o with
            {
                IsPrimary = ReferenceEquals(o, selected),
                IsDrawback = drawback,
                EffectsOnly = !ReferenceEquals(o, selected) &&
                              !secondary.Any(candidate => ReferenceEquals(candidate, o))
            };
        })
        .OrderBy(o => o.IsPrimary ? 0 : 1)
        .ThenBy(o => o.Family)
        .ThenBy(o => o.Scope)
        .ToList();
    }

    private static PowerOutcomeFamily? DeclaredLeadFamily(string shortHelp, IReadOnlyCollection<PowerOutcomePresentation> candidates)
    {
        // Use authored shorthand only when it names a native typed effect actually
        // present on the power. It is a tie-breaker, not a source of calculations.
        const string pattern = @"(?<HitPoints>\bMax(?:imum)?\s*(?:HP|Hit\s*Points)\b)|" +
            @"(?<Absorb>\bAbsorb\b)|(?<ToHit>\bTo\s*Hit\b)|" +
            @"(?<Defense>\b(?:DEF|Defense)\b)|(?<Resistance>\b(?:RES|Resistance)\b)|" +
            @"(?<Heal>\bHeal(?:ing)?\b|[+-]\s*HP\b)|" +
            @"(?<DamageBuff>[+-]\s*(?:DMG|Damage)\b|\bDamage\s+Buff\b)|" +
            @"(?<Damage>\b(?:DMG|Damage)\b)|(?<Mez>\b(?:Hold|Stun|Sleep|Confuse|Immobilize|Terrorize)\b)|" +
            @"(?<RunSpeed>[+-]\s*(?:SPD|Speed)\b)|(?<JumpHeight>[+-]\s*Jump\b)|" +
            @"(?<Recharge>[+-]\s*Recharge\b)|(?<Recovery>\bRecovery\b)|(?<Regeneration>\bRegeneration\b)|" +
            @"(?<Endurance>[+-]\s*(?:End|Endurance)\b)";
        foreach (Match match in Regex.Matches(shortHelp ?? string.Empty, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var family = match.Groups.Cast<Group>().Skip(1).FirstOrDefault(group => group.Success)?.Name switch
            {
                "HitPoints" => PowerOutcomeFamily.HitPoints,
                "Absorb" => PowerOutcomeFamily.Absorb,
                "ToHit" => PowerOutcomeFamily.ToHit,
                "Defense" => PowerOutcomeFamily.Defense,
                "Resistance" => PowerOutcomeFamily.Resistance,
                "Heal" => PowerOutcomeFamily.Heal,
                "DamageBuff" => PowerOutcomeFamily.DamageBuff,
                "Damage" => PowerOutcomeFamily.Damage,
                "Mez" => PowerOutcomeFamily.Mez,
                "RunSpeed" => PowerOutcomeFamily.RunSpeed,
                "JumpHeight" => PowerOutcomeFamily.JumpHeight,
                "Recharge" => PowerOutcomeFamily.Recharge,
                "Recovery" => PowerOutcomeFamily.Recovery,
                "Regeneration" => PowerOutcomeFamily.Regeneration,
                "Endurance" => PowerOutcomeFamily.Endurance,
                _ => (PowerOutcomeFamily?)null
            };
            if (family != null && candidates.Any(outcome => outcome.Family == family)) return family;
        }

        return null;
    }

    private static string GetTitle(PowerOutcomeFamily family, string recipient, bool deadTarget, double value) => family switch
    {
        PowerOutcomeFamily.Damage => "DAMAGE",
        PowerOutcomeFamily.Heal or PowerOutcomeFamily.HitPoints when deadTarget => "REVIVE",
        PowerOutcomeFamily.Heal when recipient.Equals("Target", StringComparison.OrdinalIgnoreCase) => "ALLY HEALING",
        PowerOutcomeFamily.Heal => "HEALING",
        PowerOutcomeFamily.HitPoints => "HIT POINTS",
        PowerOutcomeFamily.Absorb when recipient.Equals("Self", StringComparison.OrdinalIgnoreCase) => "SELF ABSORB",
        PowerOutcomeFamily.Absorb => "ABSORB",
        PowerOutcomeFamily.Endurance => "ENDURANCE",
        PowerOutcomeFamily.Recovery => value < 0 ? "RECOVERY DEBUFF" : "RECOVERY",
        PowerOutcomeFamily.Regeneration => value < 0 ? "REGENERATION DEBUFF" : "REGENERATION",
        PowerOutcomeFamily.ToHit => value < 0 ? "TO HIT DEBUFF" : "TO HIT",
        PowerOutcomeFamily.DamageBuff => value < 0 ? "DAMAGE DEBUFF" : "DAMAGE BUFF",
        PowerOutcomeFamily.Defense => value < 0 ? "DEFENSE DEBUFF" : "DEFENSE",
        PowerOutcomeFamily.Resistance => value < 0 ? "RESISTANCE DEBUFF" : "RESISTANCE",
        PowerOutcomeFamily.Mez => "CONTROL",
        PowerOutcomeFamily.Recharge => "RECHARGE REDUCTION",
        PowerOutcomeFamily.RunSpeed => "RUN SPEED",
        PowerOutcomeFamily.FlySpeed => "FLY SPEED",
        PowerOutcomeFamily.JumpSpeed => "JUMP SPEED",
        PowerOutcomeFamily.JumpHeight => "JUMP HEIGHT",
        _ => family.ToString().ToUpperInvariant()
    };

    private static string GetCompositionLabel(PowerOutcomeFamily family) => family switch
    {
        PowerOutcomeFamily.Damage => "DAMAGE COMPOSITION",
        PowerOutcomeFamily.Heal or PowerOutcomeFamily.HitPoints => "HEAL COMPOSITION",
        PowerOutcomeFamily.Absorb => "ABSORB COMPOSITION",
        _ => string.Empty
    };

    private static bool UsesPercentUnit(PowerOutcomeFamily family, IReadOnlyList<PowerOutcomeRow> rows)
    {
        return family is PowerOutcomeFamily.Defense or PowerOutcomeFamily.Resistance or PowerOutcomeFamily.DamageBuff or PowerOutcomeFamily.ToHit or
               PowerOutcomeFamily.Recovery or PowerOutcomeFamily.Regeneration or PowerOutcomeFamily.RunSpeed or
               PowerOutcomeFamily.FlySpeed or PowerOutcomeFamily.JumpSpeed or PowerOutcomeFamily.JumpHeight ||
               rows.Any(row => row.Aspect == Enums.eAspect.Str);
    }

    private static string GetUnit(PowerOutcomeFamily family, IReadOnlyList<PowerOutcomeRow> rows) => family switch
    {
        PowerOutcomeFamily.Heal or PowerOutcomeFamily.HitPoints or PowerOutcomeFamily.Absorb => "HP",
        PowerOutcomeFamily.Endurance => "End",
        PowerOutcomeFamily.Defense or PowerOutcomeFamily.Resistance or PowerOutcomeFamily.DamageBuff or PowerOutcomeFamily.ToHit or
            PowerOutcomeFamily.Recovery or PowerOutcomeFamily.Regeneration or PowerOutcomeFamily.RunSpeed or
            PowerOutcomeFamily.FlySpeed or PowerOutcomeFamily.JumpSpeed or PowerOutcomeFamily.JumpHeight => "%",
        _ when rows.Any(row => row.Aspect == Enums.eAspect.Str) => "%",
        _ => string.Empty
    };

    private static PowerEffectScope ResolveOutcomeScope(PowerOutcomeRow row, IPower power)
    {
        if (row.ToWho == Enums.eToWho.Target &&
            (IsDeadTarget(power.Target) || IsDeadTarget(power.EntitiesAffected)))
            return PowerEffectScope.Allies;
        // Legacy calculated damage/proc receipts have no recipient field. These are
        // outgoing attack contributions, not the self recipient of the global buff
        // that supplied them. Native self-damage retains its explicit ToWho value.
        if (row.ToWho != Enums.eToWho.Self &&
            (row.ToWho == Enums.eToWho.Unspecified || row.Lineage is PowerOutcomeLineage.OtherBonusEffect or PowerOutcomeLineage.Proc) &&
            row.EffectType is Enums.eEffectType.Damage or Enums.eEffectType.Mez &&
            power.Target.HasFlag(Enums.eEntity.Foe))
            return PowerEffectScope.Enemies;
        var candidates = power.Effects.Where(effect => effect.EffectType == row.EffectType &&
            effect.ToWho == row.ToWho && effect.Aspect == row.Aspect &&
            (row.DamageType == null || effect.DamageType == row.DamageType) &&
            (string.IsNullOrEmpty(row.EffectId) || effect.EffectId == row.EffectId) &&
            (string.IsNullOrEmpty(row.OmniSource) || effect.OmniSource == row.OmniSource)).ToArray();
        var scopes = candidates.Select(effect => PowerEffectPresentationBuilder.ResolveScope(power, effect)).Distinct().ToArray();
        if (scopes.Length == 1) return scopes[0];
        if (scopes.Length > 1) return PowerEffectScope.Mixed;
        // Isolated/synthetic receipts may not have a source effect. Only self is
        // unambiguous without one; do not infer a beneficiary from an activation target.
        return row.ToWho == Enums.eToWho.Self ? PowerEffectScope.Self : PowerEffectScope.Unspecified;
    }

    private static string OutcomeRecipient(PowerEffectScope scope) => scope switch
        {
            PowerEffectScope.Self => "Self",
            PowerEffectScope.Allies => "Allies",
            PowerEffectScope.Enemies => "Enemies",
            PowerEffectScope.Mixed => "Mixed recipients",
            _ => "Recipient not specified"
        };

    private static bool IsDeadTarget(Enums.eEntity entity)
    {
        const Enums.eEntity dead = Enums.eEntity.DeadPlayer | Enums.eEntity.DeadTeammate |
                                   Enums.eEntity.DeadFriend | Enums.eEntity.DeadLeaguemate |
                                   Enums.eEntity.DeadMyCreation | Enums.eEntity.DeadMyPet;
        return (entity & dead) != 0;
    }

    private static string BuildContributionDetail(PowerOutcomeRow row, PowerOutcomeFamily family)
    {
        if (family == PowerOutcomeFamily.Damage && row.DamageType is { } damage && damage != Enums.eDamage.None)
        {
            return IsPeriodicDamageRow(row)
                ? $"{damage} damage over time"
                : $"{damage} damage";
        }
        if (row.EffectType is { } effectType && effectType != Enums.eEffectType.None)
        {
            return Enums.GetEffectName(effectType);
        }
        return family.ToString();
    }

    private static string BuildOutcomeTooltip(
        string title,
        double baseValue,
        double buildValue,
        double conditionalExpected,
        double conditionalTrigger,
        float? conditionalProbability,
        string conditionalLabel,
        double procExpected,
        string unit,
        IReadOnlyList<PowerOutcomeContribution> contributions,
        PowerOutcomeFamily family,
        IReadOnlyList<PowerOutcomeRow> nativeRows,
        double scale,
        IReadOnlyList<PowerOutcomeSourceDelta> modifierDeltas)
    {
        if (family == PowerOutcomeFamily.Damage)
        {
            return BuildDamageOutcomeTooltip(
                buildValue,
                procExpected,
                unit,
                contributions,
                nativeRows,
                scale);
        }

        var totalValue = buildValue + procExpected;
        var outcomeName = GetTooltipOutcomeName(family, title);
        var lines = new List<string>
        {
            $"Base {outcomeName}: {DataViewDirectionText.FormatAmount(title, baseValue)}{FormatUnit(unit)}"
        };

        if (modifierDeltas.Count > 0)
        {
            lines.Add("Modifiers:");
            lines.AddRange(modifierDeltas.Select(delta =>
                $"  {FormatModifierSource(delta)}: {DataViewDirectionText.FormatSourceChange(title, delta.Value, unit)}"));
        }

        lines.Add($"Modified {outcomeName}: {DataViewDirectionText.FormatModifiedValue(title, baseValue, buildValue, unit)}");

        if (contributions.Count > 0)
        {
            lines.Add(Math.Abs(procExpected) > Epsilon
                ? $"Proc: {FormatSignedNumber(procExpected)}{FormatUnit(unit)} expected"
                : "Proc: excluded");
            lines.AddRange(contributions.Select(contribution => $"  {BuildContributionTooltipLine(contribution)}"));
        }

        lines.Add($"Total {outcomeName}: {DataViewDirectionText.FormatAmount(title, totalValue)}{FormatUnit(unit)}");

        return $"TOTAL {outcomeName.ToUpperInvariant()} — {DataViewDirectionText.FormatAmount(title, totalValue)}{FormatUnit(unit)}\r\n" +
               string.Join("\r\n", lines);
    }

    private static string BuildDamageOutcomeTooltip(
        double buildValue,
        double procExpected,
        string unit,
        IReadOnlyList<PowerOutcomeContribution> contributions,
        IReadOnlyList<PowerOutcomeRow> nativeRows,
        double scale)
    {
        var totalValue = buildValue + procExpected;
        var mode = MidsContext.Config?.DamageMath.Calculate ?? ConfigData.EDamageMath.Average;
        var includedContributions = Math.Abs(procExpected) > Epsilon
            ? contributions
            : Array.Empty<PowerOutcomeContribution>();
        var lines = BuildDamageReceiptLines(nativeRows, includedContributions, scale, unit);
        return $"TOTAL DAMAGE — {FormatDamageNumber(totalValue)}{FormatUnit(unit)} ({FormatDamageMode(mode)})\r\n\r\n" +
               string.Join("\r\n", lines);
    }

    private static IReadOnlyList<string> BuildDamageReceiptLines(
        IReadOnlyList<PowerOutcomeRow> nativeRows,
        IReadOnlyList<PowerOutcomeContribution> contributions,
        double scale,
        string unit)
    {
        var groups = nativeRows
            .Where(row => Math.Abs(row.FinalValue * scale) > Epsilon)
            .GroupBy(row => string.Join("|",
                row.Lineage,
                row.DamageType,
                ResolveDamageReceiptSource(row),
                row.Probability.ToString("R", CultureInfo.InvariantCulture),
                row.NominalTicks.ToString("R", CultureInfo.InvariantCulture),
                row.DurationSeconds.ToString("R", CultureInfo.InvariantCulture),
                row.ApplicationPeriodSeconds.ToString("R", CultureInfo.InvariantCulture),
                row.DelaySeconds.ToString("R", CultureInfo.InvariantCulture),
                row.CancelOnMiss,
                row.Recurrence?.EntityName,
                row.Recurrence?.TicksPerSpawn,
                row.Recurrence?.SpawnCount,
                row.Recurrence?.SourceUsageTime.ToString("R", CultureInfo.InvariantCulture)))
            .OrderBy(group => DamageReceiptLineageOrder(group.First().Lineage))
            .ThenBy(group => IsPeriodicDamageRow(group.First()) ? 1 : 0)
            .ThenBy(group => group.First().DamageType)
            .ToArray();
        var lines = new List<string>();
        foreach (var group in groups)
        {
            var first = group.First();
            if (IsCriticalDamageRow(first))
            {
                AddCriticalDamageReceiptLines(lines, group, scale, unit);
                continue;
            }

            lines.Add(FormatDamageReceiptLine(
                Math.Abs(group.Sum(row => row.FinalValue) * scale),
                first.DamageType,
                unit,
                BuildDamageReceiptDetail(first)));
        }

        lines.AddRange(contributions
            .Where(contribution => Math.Abs(contribution.ExpectedValue) > Epsilon)
            .Select(contribution => FormatDamageReceiptLine(
                Math.Abs(contribution.ExpectedValue),
                contribution.DamageType,
                unit,
                BuildDamageReceiptDetail(contribution))));

        return lines;
    }

    private static void AddCriticalDamageReceiptLines(
        ICollection<string> lines,
        IEnumerable<PowerOutcomeRow> rows,
        double scale,
        string unit)
    {
        var materialized = rows.ToArray();
        var first = materialized[0];
        var selectedContribution = Math.Abs(materialized.Sum(row => row.FinalValue) * scale);
        var triggerValue = Math.Abs(materialized.Sum(ResolveTriggerValue) * scale);
        var damageName = first.DamageType is { } damage && damage != Enums.eDamage.None
            ? $" {FormatDamageTypeName(damage)}"
            : string.Empty;
        var chance = first.Probability is > 0f and < .999f
            ? FormatNumber(first.Probability * 100d)
            : string.Empty;
        var mode = MidsContext.Config?.DamageMath.Calculate ?? ConfigData.EDamageMath.Average;
        var chanceText = string.IsNullOrWhiteSpace(chance) ? string.Empty : $" ({chance}% chance)";
        var prefix = $"Critical Hit{chanceText}: +{FormatDamageNumber(triggerValue)}{FormatUnit(unit)}" +
                     $"{damageName} damage";

        if (mode == ConfigData.EDamageMath.Average)
        {
            lines.Add($"{prefix} (+{FormatDamageNumber(selectedContribution)}{FormatUnit(unit)} avg)");
            return;
        }

        lines.Add($"{prefix} (included)");
    }

    private static bool IsCriticalDamageRow(PowerOutcomeRow row) =>
        row.Lineage == PowerOutcomeLineage.ConditionalBonus &&
        row.ConditionName.Equals("Critical", StringComparison.OrdinalIgnoreCase);

    private static int DamageReceiptLineageOrder(PowerOutcomeLineage lineage) => lineage switch
    {
        PowerOutcomeLineage.BasePower => 0,
        PowerOutcomeLineage.ConditionalBonus => 1,
        PowerOutcomeLineage.OtherBonusEffect => 2,
        PowerOutcomeLineage.Proc => 3,
        _ => 4
    };

    private static string FormatDamageReceiptLine(
        double value,
        Enums.eDamage? damageType,
        string unit,
        string detail)
    {
        var damageName = damageType is { } damage && damage != Enums.eDamage.None
            ? $" {FormatDamageTypeName(damage)}"
            : string.Empty;
        var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" ({detail})";
        return $"{FormatDamageNumber(value)}{FormatUnit(unit)}{damageName} damage{suffix}";
    }

    private static string FormatDamageTypeName(Enums.eDamage damage) => damage switch
    {
        Enums.eDamage.Negative => "Negative Energy",
        _ => Enums.GetDamageName(damage)
    };

    private static string BuildDamageReceiptDetail(PowerOutcomeRow row)
    {
        var details = new List<string>(5);
        var source = ResolveDamageReceiptSource(row);
        if (!string.IsNullOrWhiteSpace(source)) details.Add(source);

        AppendDamageTimingDetails(
            details,
            row.Probability,
            row.NominalTicks,
            row.DurationSeconds,
            row.DelaySeconds,
            row.CancelOnMiss,
            row.Recurrence);
        return string.Join(" — ", details);
    }

    private static string BuildDamageReceiptDetail(PowerOutcomeContribution contribution)
    {
        var details = new List<string>(5);
        if (!string.IsNullOrWhiteSpace(contribution.SourceName)) details.Add(contribution.SourceName);

        AppendDamageTimingDetails(
            details,
            contribution.Probability,
            contribution.NominalTicks,
            contribution.DurationSeconds,
            contribution.DelaySeconds,
            contribution.CancelOnMiss,
            contribution.Recurrence);
        if (contribution.ProcsPerMinute > Epsilon)
        {
            details.Add($"{FormatNumber(contribution.ProcsPerMinute)} PPM");
        }

        return string.Join(" — ", details);
    }

    private static string ResolveDamageReceiptSource(PowerOutcomeRow row)
    {
        if (!string.IsNullOrWhiteSpace(row.ConditionName))
        {
            return row.ConditionName.Equals("Critical", StringComparison.OrdinalIgnoreCase)
                ? "Critical Hit"
                : row.ConditionName.Trim();
        }

        return row.Lineage is PowerOutcomeLineage.OtherBonusEffect or PowerOutcomeLineage.Proc
            ? row.SourceName.Trim()
            : string.Empty;
    }

    private static void AppendDamageTimingDetails(
        ICollection<string> details,
        float probability,
        float nominalTicks,
        float durationSeconds,
        float delaySeconds,
        bool cancelOnMiss,
        PseudoPetRecurrenceInfo? recurrence)
    {
        if (recurrence is { IsValid: true })
        {
            details.Add($"{recurrence.TicksPerSpawn} ticks per spawn × {recurrence.SpawnCount} spawns over " +
                        $"{FormatNumber(recurrence.SourceUsageTime)} s");
        }
        else if (nominalTicks > 1.0001f)
        {
            var duration = durationSeconds > Epsilon
                ? $" over {FormatNumber(durationSeconds)} s"
                : string.Empty;
            details.Add($"{FormatNumber(nominalTicks)} ticks{duration}");
        }

        if (probability is > 0f and < 0.999f)
        {
            details.Add($"{FormatNumber(probability * 100f)}% chance" +
                        (nominalTicks > 1.0001f ? " per tick" : string.Empty));
        }

        if (cancelOnMiss) details.Add("stops after the first miss");
        if (delaySeconds > Epsilon) details.Add($"after {FormatNumber(delaySeconds)} s");
    }

    private static IReadOnlyList<PowerOutcomeSourceDelta> BuildOutcomeModifierDeltas(
        IReadOnlyList<PowerOutcomeSourceDelta> receiptDeltas,
        IReadOnlyList<PowerOutcomeRow> nativeRows,
        double actualModifierDelta,
        double scale)
    {
        if (Math.Abs(actualModifierDelta) <= Epsilon)
        {
            return Array.Empty<PowerOutcomeSourceDelta>();
        }

        var candidates = receiptDeltas
            .Where(delta => Math.Abs(delta.Value) > Epsilon)
            .ToList();
        candidates.AddRange(nativeRows
            .Where(row => row.Lineage == PowerOutcomeLineage.OtherBonusEffect ||
                          row.Lineage == PowerOutcomeLineage.Proc && !IsQualifyingProcRow(row))
            .Where(row => Math.Abs(row.FinalValue - row.AssembledBaseValue) > Epsilon)
            .Select(row => new PowerOutcomeSourceDelta(
                IsIncarnateDamageSource(row) ? PowerOutcomeSourceKind.IncarnateBonus : PowerOutcomeSourceKind.OtherPowerBuff,
                string.IsNullOrWhiteSpace(row.SourceName) ? "Additional power effect" : row.SourceName,
                row.OmniSource,
                row.FinalValue - row.AssembledBaseValue)));

        var grouped = candidates
            .GroupBy(delta => (delta.SourceKind, delta.SourceName, delta.SourceFullName))
            .Select(group => new PowerOutcomeSourceDelta(
                group.Key.SourceKind,
                group.Key.SourceName,
                group.Key.SourceFullName,
                group.Sum(delta => delta.Value)))
            .Where(delta => Math.Abs(delta.Value) > Epsilon)
            .ToList();
        var accounted = grouped.Sum(delta => delta.Value);
        var residual = actualModifierDelta - accounted;
        if (Math.Abs(residual) > 0.001d)
        {
            // A receipt can contain more than one recipient group. Keep the visible
            // arithmetic exact without inventing a named source for an unidentified
            // receipt remainder.
            grouped.Add(new PowerOutcomeSourceDelta(
                PowerOutcomeSourceKind.MiscExternal,
                "Other applicable modifiers",
                "Power.External.Unattributed",
                residual));
        }

        return grouped
            .Select(delta => delta with { Value = delta.Value * scale })
            .OrderBy(delta => IsLocalEnhancementSource(delta)
                ? 0
                : delta.SourceKind == PowerOutcomeSourceKind.Enhancement ? 2 : 1)
            .ThenByDescending(delta => Math.Abs(delta.Value))
            .ThenBy(delta => delta.SourceName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsIncarnateDamageSource(PowerOutcomeRow row)
    {
        return row.OmniSource.Contains("Incarnate", StringComparison.OrdinalIgnoreCase) ||
               row.OmniSource.Contains("Interface", StringComparison.OrdinalIgnoreCase) ||
               row.OmniSource.Contains("Hybrid", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatModifierSource(PowerOutcomeSourceDelta delta)
    {
        return delta.SourceKind switch
        {
            PowerOutcomeSourceKind.Enhancement when IsLocalEnhancementSource(delta) => "Enhancements in this power",
            PowerOutcomeSourceKind.Enhancement => delta.SourceName,
            PowerOutcomeSourceKind.SetBonus => $"Set bonus — {delta.SourceName}",
            PowerOutcomeSourceKind.IncarnateBonus => $"Incarnate — {delta.SourceName}",
            PowerOutcomeSourceKind.OtherPowerBuff => $"Buff — {delta.SourceName}",
            PowerOutcomeSourceKind.ComputedState => $"Combat state — {delta.SourceName}",
            _ => delta.SourceName
        };
    }

    private static string GetTooltipOutcomeName(PowerOutcomeFamily family, string title) => family switch
    {
        PowerOutcomeFamily.Damage => "damage",
        PowerOutcomeFamily.Heal or PowerOutcomeFamily.HitPoints => "healing",
        PowerOutcomeFamily.Absorb => "absorb",
        _ => title.ToLowerInvariant()
    };

    private static bool IsPeriodicDamageRow(PowerOutcomeRow row)
    {
        return row.Recurrence is { IsValid: true } ||
               row.ApplicationPeriodSeconds > Epsilon ||
               row.NominalTicks > 1.0001f;
    }

    private static bool IsLocalEnhancementSource(PowerOutcomeSourceDelta delta) =>
        delta.SourceFullName.Equals("Power.Local.Enhancements", StringComparison.OrdinalIgnoreCase);

    private static string BuildContributionTooltipLine(PowerOutcomeContribution contribution)
    {
        var unit = FormatUnit(contribution.Unit);
        var chance = $"{FormatNumber(contribution.Probability * 100f)}% chance";
        var ppm = contribution.ProcsPerMinute > Epsilon
            ? $" ({FormatNumber(contribution.ProcsPerMinute)} PPM)"
            : string.Empty;
        var detail = contribution.Detail.Trim();

        if (contribution.ApplicationPeriodSeconds > Epsilon || contribution.NominalTicks > 1.0001f)
        {
            var nominalTicks = Math.Max(1f, contribution.NominalTicks);
            var perTick = Math.Abs(contribution.TriggerValue) / nominalTicks;
            var duration = contribution.DurationSeconds > Epsilon
                ? $" over {FormatNumber(contribution.DurationSeconds)} s"
                : string.Empty;
            return $"{contribution.SourceName}: {chance} per tick; " +
                   $"{FormatNumber(perTick)}{unit} {detail} × {FormatNumber(nominalTicks)}{duration}{ppm}";
        }

        return $"{contribution.SourceName}: {chance} for " +
               $"{FormatNumber(Math.Abs(contribution.TriggerValue))}{unit} {detail}{ppm}";
    }

    private static string FormatDamageMode(ConfigData.EDamageMath mode) => mode switch
    {
        ConfigData.EDamageMath.Minimum => "Minimum",
        ConfigData.EDamageMath.Max => "Maximum",
        _ => "Average"
    };

    private static string FormatUnit(string unit) => string.IsNullOrWhiteSpace(unit)
        ? string.Empty
        : unit == "%" ? "%" : $" {unit}";
    internal static string FormatModifiedValue(double baseValue, double buildValue, string unit)
    {
        // BuildValue is the native result before separately displayed procs, not
        // the modifier contribution. Keep the shared stage and tooltip additive.
        var delta = buildValue - baseValue;
        if (Math.Abs(delta) <= Epsilon) delta = 0d;
        return $"{FormatSignedNumber(delta)}{FormatUnit(unit)}";
    }
    private static string FormatSignedPercent(double value) => $"{(value > 0 ? "+" : string.Empty)}{FormatNumber(value)}%";
    private static string FormatSignedNumber(double value) => $"{(value > 0 ? "+" : string.Empty)}{FormatNumber(value)}";
    private static string FormatDamageNumber(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    internal static string FormatNumber(double value) => value.ToString(Math.Abs(value) >= 100d ? "0.#" : Math.Abs(value) >= 10d ? "0.##" : "0.###", CultureInfo.InvariantCulture);
}
