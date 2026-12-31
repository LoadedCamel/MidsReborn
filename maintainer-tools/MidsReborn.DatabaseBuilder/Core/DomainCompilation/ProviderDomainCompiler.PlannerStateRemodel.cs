using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;

using Mids_Reborn.Core.Omni;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal sealed partial class ProviderDomainCompiler
{
    private const string ScourgeProbabilityExpression = "minmax((50 - cfg>target>hp) / 40, 0, 1)";
    private const string DominationRagePowerFullName = "Inherent.Inherent.Domination_Rage";
    private const string DominationSuppressionTag = "DominationSuppression";
    private const string ScrapperArchetypeClassName = "Class_Scrapper";
    private const string ScrapperCritGenericTag = "ScrapperCrit";
    private const float StandardScrapperCritSmallChance = 0.05f;
    private const float StandardScrapperCritLargeChance = 0.10f;
    private const string MinionProfileClassName = "Class_Minion_Grunt";

    private enum ScrapperCritVariant
    {
        None,
        Small,
        Large,
        Player,
        GenericCritter,
        GenericPlayer
    }

    private static string[] MergeMutexGroups(IEnumerable<string>? existingGroups, string plannerGroup)
    {
        return (existingGroups ?? [])
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Append(plannerGroup)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static int[] ResolveMutexGroupIds(IDatabase database, IEnumerable<string>? groupMembership)
    {
        var mutexList = database.MutexList ?? DatabaseAPI.Database?.MutexList ?? [];
        var groups = groupMembership?
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];
        if (groups.Length == 0 || mutexList.Length == 0)
        {
            return [];
        }

        var ids = new List<int>(groups.Length);
        foreach (var group in groups)
        {
            var index = Array.FindIndex(mutexList,
                item => string.Equals(item, group, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                ids.Add(index);
            }
        }

        return ids.Distinct().ToArray();
    }

    private static AdvancedConditionRow SourceModeRequirement(PlannerMode mode, bool negated = false)
    {
        return new AdvancedConditionRow
        {
            Link = AdvancedConditionLink.And,
            Negated = negated,
            Kind = AdvancedConditionKind.SourceMode,
            Subject = PlannerModeMapper.ToCanonicalName(mode),
            Operator = AdvancedConditionOperator.Equals,
            Value = "true"
        };
    }

    private static bool TryConfigureComputedInherentSupportPower(IPower power, string plannerBehavior = "")
    {
        if (ConfigureDominationPlannerSupport(power, plannerBehavior))
        {
            return true;
        }

        if (ConfigureScrapperCriticalHitRows(power))
        {
            return true;
        }

        if (ConfigureScourgeDamageRows(power))
        {
            return true;
        }

        if (IsDominatorDominationTaggedPower(power) &&
            ConfigureDominationTaggedRows(power))
        {
            return true;
        }

        return false;
    }

    private static bool ConfigureDominationPlannerSupport(IPower power, string plannerBehavior)
    {
        if (plannerBehavior.Equals("active-click", StringComparison.OrdinalIgnoreCase))
        {
            return StripDominationChancePlumbing(power);
        }

        if (power.FullName.Equals(DominationRagePowerFullName, StringComparison.OrdinalIgnoreCase))
        {
            return GateDominationSuppressionWhileActive(power);
        }

        return false;
    }

    private static bool IsDominatorDominationTaggedPower(IPower power)
    {
        if (power == null)
        {
            return false;
        }

        var fullName = power.FullName ?? string.Empty;
        var groupName = power.GroupName ?? string.Empty;
        var setName = power.SetName ?? string.Empty;

        return fullName.StartsWith("Dominator_", StringComparison.OrdinalIgnoreCase) ||
               groupName.StartsWith("Dominator_", StringComparison.OrdinalIgnoreCase) ||
               setName.StartsWith("Dominator_", StringComparison.OrdinalIgnoreCase) ||
               (fullName.StartsWith("Pets.", StringComparison.OrdinalIgnoreCase) &&
                fullName.Contains("_Dominator", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ConfigureScrapperCriticalHitRows(IPower power)
    {
        if (power.Effects is not { Length: > 0 })
        {
            return false;
        }

        var changed = false;
        var rewrittenEffects = new List<IEffect>(power.Effects.Length);
        foreach (var sourceEffect in power.Effects)
        {
            if (sourceEffect is not Effect effect)
            {
                if (sourceEffect != null)
                {
                    rewrittenEffects.Add(sourceEffect);
                }

                continue;
            }

            var variant = ClassifyScrapperCritVariant(effect);
            switch (variant)
            {
                case ScrapperCritVariant.None:
                    rewrittenEffects.Add(effect);
                    break;

                case ScrapperCritVariant.Small:
                    changed |= NormalizeScrapperCritEffect(effect, ScrapperCritVariant.Small);
                    rewrittenEffects.Add(effect);
                    break;

                case ScrapperCritVariant.Large:
                    changed |= NormalizeScrapperCritEffect(effect, ScrapperCritVariant.Large);
                    rewrittenEffects.Add(effect);
                    break;

                case ScrapperCritVariant.Player:
                    changed |= NormalizeScrapperCritEffect(effect, ScrapperCritVariant.Player);
                    rewrittenEffects.Add(effect);
                    break;

                case ScrapperCritVariant.GenericPlayer:
                    changed |= NormalizeScrapperCritEffect(effect, ScrapperCritVariant.Player);
                    rewrittenEffects.Add(effect);
                    break;

                case ScrapperCritVariant.GenericCritter:
                    rewrittenEffects.Add(effect);
                    break;
            }
        }

        if (!changed)
        {
            return false;
        }

        power.Effects = rewrittenEffects.ToArray();
        power.HasGrantPowerEffect = power.Effects.Any(effect => effect?.EffectType == Enums.eEffectType.GrantPower);
        power.IsModified = true;
        return true;
    }

    private static ScrapperCritVariant ClassifyScrapperCritVariant(Effect effect)
    {
        if (!IsScrapperCriticalHitDamageEffect(effect))
        {
            return ScrapperCritVariant.None;
        }

        if (HasEffectTag(effect, "CritSmall"))
        {
            return ScrapperCritVariant.Small;
        }

        if (HasEffectTag(effect, "CritLarge"))
        {
            return ScrapperCritVariant.Large;
        }

        if (HasEffectTag(effect, "CritPlayer"))
        {
            return ScrapperCritVariant.Player;
        }

        if (!TryGetArchetypeCondition(effect, out var archetypeClass) ||
            !archetypeClass.Equals(ScrapperArchetypeClassName, StringComparison.OrdinalIgnoreCase))
        {
            return ScrapperCritVariant.None;
        }

        if (TargetsPlayer(effect))
        {
            return ScrapperCritVariant.GenericPlayer;
        }

        return TargetsCritter(effect)
            ? ScrapperCritVariant.GenericCritter
            : ScrapperCritVariant.None;
    }

    private static bool IsScrapperCriticalHitDamageEffect(Effect effect)
    {
        if (effect == null || effect.EffectType != Enums.eEffectType.Damage)
        {
            return false;
        }

        var modifierTable = effect.ModifierTable ?? string.Empty;
        if (!modifierTable.Contains("InherentDamage", StringComparison.OrdinalIgnoreCase) &&
            !modifierTable.Contains("PvPDamage", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return HasEffectTag(effect, "CritSmall") ||
               HasEffectTag(effect, "CritLarge") ||
               HasEffectTag(effect, "CritPlayer") ||
               HasEffectTag(effect, "ScrapperCrit") ||
               (TryGetArchetypeCondition(effect, out var archetypeClass) &&
                archetypeClass.Equals(ScrapperArchetypeClassName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool NormalizeScrapperCritEffect(Effect effect, ScrapperCritVariant variant)
    {
        var changed = false;
        if (effect.AdvancedConditions == null)
        {
            effect.AdvancedConditions = new AdvancedConditionSet();
            changed = true;
        }

        var rewrittenConditions = CloneNonTargetConditions(effect.AdvancedConditions);
        switch (variant)
        {
            case ScrapperCritVariant.Small:
                changed |= AddTargetArchetypeRequirement(rewrittenConditions, MinionProfileClassName, AdvancedConditionOperator.Equals);
                changed |= EnsurePvMode(effect, Enums.ePvX.PvE);
                changed |= EnsureBaseProbability(effect, StandardScrapperCritSmallChance);
                changed |= EnsureCritTags(effect, "CritSmall");
                break;

            case ScrapperCritVariant.Large:
                changed |= AddTargetArchetypeRequirement(rewrittenConditions, MinionProfileClassName, AdvancedConditionOperator.NotEquals);
                changed |= EnsurePvMode(effect, Enums.ePvX.PvE);
                changed |= EnsureBaseProbability(effect, StandardScrapperCritLargeChance);
                changed |= EnsureCritTags(effect, "CritLarge");
                break;

            case ScrapperCritVariant.Player:
                changed |= AddTargetEntityRequirement(rewrittenConditions, AdvancedConditionTargetScope.Player);
                changed |= EnsurePvMode(effect, Enums.ePvX.PvP);
                changed |= EnsureBaseProbability(effect, StandardScrapperCritSmallChance);
                changed |= EnsureCritTags(effect, "CritPlayer");
                break;
        }

        if (!ConditionSetsEquivalent(effect.AdvancedConditions, rewrittenConditions))
        {
            effect.AdvancedConditions = rewrittenConditions;
            effect.NormalizeConditionState();
            changed = true;
        }

        return changed;
    }

    private static AdvancedConditionSet CloneNonTargetConditions(AdvancedConditionSet source)
    {
        var rewritten = new AdvancedConditionSet();
        if (source?.Rows == null)
        {
            return rewritten;
        }

        foreach (var row in source.Rows)
        {
            if (IsTargetScopedCondition(row))
            {
                continue;
            }

            var clone = row.Clone();
            clone.Link = rewritten.Rows.Count == 0 ? AdvancedConditionLink.And : row.Link;
            rewritten.Rows.Add(clone);
        }

        return rewritten;
    }

    private static bool IsTargetScopedCondition(AdvancedConditionRow row)
    {
        if (row == null)
        {
            return false;
        }

        if (row.Kind is AdvancedConditionKind.TargetEntityType or
            AdvancedConditionKind.TargetArchetype or
            AdvancedConditionKind.TargetGroup or
            AdvancedConditionKind.TargetMode)
        {
            return true;
        }

        return row.EvaluationMode is AdvancedConditionEvaluationMode.RuntimeTargetOnly or AdvancedConditionEvaluationMode.ReportOnly
            && !string.IsNullOrWhiteSpace(row.RawExpression)
            && row.RawExpression.Contains("target", StringComparison.OrdinalIgnoreCase);
    }

    private static bool AddTargetArchetypeRequirement(
        AdvancedConditionSet conditions,
        string className,
        AdvancedConditionOperator op)
    {
        if (conditions.Rows.Any(row =>
                row.Kind == AdvancedConditionKind.TargetArchetype &&
                row.Operator == op &&
                row.Value.Equals(className, StringComparison.OrdinalIgnoreCase) &&
                !row.Negated))
        {
            return false;
        }

        conditions.Rows.Add(new AdvancedConditionRow
        {
            Link = conditions.Rows.Count == 0 ? AdvancedConditionLink.And : AdvancedConditionLink.And,
            Kind = AdvancedConditionKind.TargetArchetype,
            Subject = "arch",
            Operator = op,
            Value = className,
            Negated = false,
            RawExpression = op == AdvancedConditionOperator.NotEquals
                ? $"target>arch ne '{className}'"
                : $"target>arch eq '{className}'",
            EvaluationMode = AdvancedConditionEvaluationMode.BuildEvaluated
        });

        return true;
    }

    private static bool AddTargetEntityRequirement(
        AdvancedConditionSet conditions,
        AdvancedConditionTargetScope scope)
    {
        if (conditions.Rows.Any(row =>
                row.Kind == AdvancedConditionKind.TargetEntityType &&
                row.TargetScope == scope &&
                row.Operator == AdvancedConditionOperator.Equals &&
                !row.Negated))
        {
            return false;
        }

        conditions.Rows.Add(new AdvancedConditionRow
        {
            Link = conditions.Rows.Count == 0 ? AdvancedConditionLink.And : AdvancedConditionLink.And,
            Kind = AdvancedConditionKind.TargetEntityType,
            Subject = scope == AdvancedConditionTargetScope.Player ? "player" : "critter",
            Value = scope.ToString(),
            TargetScope = scope,
            Operator = AdvancedConditionOperator.Equals,
            Negated = false,
            RawExpression = scope == AdvancedConditionTargetScope.Player
                ? "target>enttype eq 'player'"
                : "target>enttype eq 'critter'",
            Unsupported = true,
            EvaluationMode = AdvancedConditionEvaluationMode.RuntimeTargetOnly
        });

        return true;
    }

    private static bool EnsurePvMode(Effect effect, Enums.ePvX pvMode)
    {
        if (effect.PvMode == pvMode)
        {
            return false;
        }

        effect.PvMode = pvMode;
        return true;
    }

    private static bool EnsureBaseProbability(Effect effect, float probability)
    {
        if (Approximately(effect.BaseProbability, probability))
        {
            return false;
        }

        effect.BaseProbability = probability;
        return true;
    }

    private static bool EnsureCritTags(Effect effect, string primaryTag)
    {
        var changed = false;
        effect.EffectTags ??= [];
        if (!effect.EffectTags.Contains(primaryTag, StringComparer.OrdinalIgnoreCase))
        {
            effect.EffectTags.Insert(0, primaryTag);
            changed = true;
        }

        if (!effect.EffectTags.Contains(ScrapperCritGenericTag, StringComparer.OrdinalIgnoreCase) &&
            !effect.EffectTags.Any(tag => tag.Contains("ScrapperCrit", StringComparison.OrdinalIgnoreCase)))
        {
            effect.EffectTags.Add(ScrapperCritGenericTag);
            changed = true;
        }

        if (!string.Equals(effect.EffectId, primaryTag, StringComparison.OrdinalIgnoreCase))
        {
            effect.EffectId = primaryTag;
            changed = true;
        }

        return changed;
    }

    private static bool TargetsPlayer(Effect effect)
    {
        return effect.AdvancedConditions?.Rows.Any(row =>
                   row.Kind == AdvancedConditionKind.TargetEntityType &&
                   row.TargetScope == AdvancedConditionTargetScope.Player &&
                   row.Operator == AdvancedConditionOperator.Equals &&
                   !row.Negated) == true;
    }

    private static bool TargetsCritter(Effect effect)
    {
        return effect.AdvancedConditions?.Rows.Any(row =>
                   row.Kind == AdvancedConditionKind.TargetEntityType &&
                   row.TargetScope == AdvancedConditionTargetScope.Foe &&
                   row.Operator == AdvancedConditionOperator.Equals &&
                   !row.Negated) == true;
    }

    private static bool TryGetArchetypeCondition(Effect effect, out string archetypeClass)
    {
        archetypeClass = effect.AdvancedConditions?.Rows
            .FirstOrDefault(row =>
                row.Kind == AdvancedConditionKind.CharacterArchetype &&
                !row.Negated &&
                row.Operator == AdvancedConditionOperator.Equals &&
                !string.IsNullOrWhiteSpace(row.Value))
            ?.Value ?? string.Empty;
        return !string.IsNullOrWhiteSpace(archetypeClass);
    }

    private static bool HasEffectTag(Effect effect, string tag)
    {
        return effect.EffectTags?.Any(value => value.Equals(tag, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private static bool ConditionSetsEquivalent(AdvancedConditionSet left, AdvancedConditionSet right)
    {
        return string.Equals(
            AdvancedConditionCompiler.Compile(left),
            AdvancedConditionCompiler.Compile(right),
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool Approximately(float left, float right)
    {
        return Math.Abs(left - right) <= 0.0001f;
    }

    private static bool ConfigureScourgeDamageRows(IPower power)
    {
        var changed = false;
        foreach (var effect in power.Effects ?? [])
        {
            if (effect == null || effect.EffectType != Enums.eEffectType.Damage)
            {
                continue;
            }

            var rows = effect.AdvancedConditions?.Rows;
            if (rows is not { Count: > 0 })
            {
                continue;
            }

            var hasScourgeHpRoll = rows.Any(row =>
                !string.IsNullOrWhiteSpace(row.RawExpression) &&
                row.RawExpression.Contains("kHitPoints%", StringComparison.OrdinalIgnoreCase) &&
                row.RawExpression.Contains("rand 100", StringComparison.OrdinalIgnoreCase));
            if (!hasScourgeHpRoll)
            {
                continue;
            }

            var rewritten = new AdvancedConditionSet();
            var removedRows = false;
            var forcedPvMode = effect.PvMode;

            foreach (var row in rows)
            {
                var raw = row.RawExpression ?? string.Empty;
                if (TryResolveScourgePvMode(raw, out var rowPvMode))
                {
                    forcedPvMode = rowPvMode;
                }

                if (raw.Contains("kHitPoints%", StringComparison.OrdinalIgnoreCase) &&
                    raw.Contains("rand 100", StringComparison.OrdinalIgnoreCase))
                {
                    removedRows = true;
                    continue;
                }

                if (raw.Contains("target>enttype", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("enttype target>", StringComparison.OrdinalIgnoreCase))
                {
                    if (raw.Contains("player", StringComparison.OrdinalIgnoreCase))
                    {
                        forcedPvMode = Enums.ePvX.PvP;
                    }
                    else if (raw.Contains("critter", StringComparison.OrdinalIgnoreCase))
                    {
                        forcedPvMode = Enums.ePvX.PvE;
                    }

                    removedRows = true;
                    continue;
                }

                var clone = row.Clone();
                clone.Link = rewritten.Rows.Count == 0 ? AdvancedConditionLink.And : row.Link;
                rewritten.Rows.Add(clone);
            }

            if (!removedRows)
            {
                continue;
            }

            effect.AdvancedConditions = rewritten;
            effect.NormalizeConditionState();
            effect.Expressions ??= new Expressions();
            effect.Expressions.Probability = ScourgeProbabilityExpression;
            effect.PvMode = forcedPvMode;
            changed = true;
        }

        return changed;
    }

    private static bool ConfigureDominationTaggedRows(IPower power)
    {
        var changed = false;
        foreach (var effect in power.Effects ?? [])
        {
            if (effect == null ||
                !effect.EffectTags.Contains("Domination", StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            effect.AdvancedConditions ??= new AdvancedConditionSet();
            if (!effect.AdvancedConditions.Rows.Any(row =>
                    row.Kind == AdvancedConditionKind.SourceMode &&
                    row.Operator == AdvancedConditionOperator.Equals &&
                    row.Subject.Equals(PlannerModeMapper.ToCanonicalName(PlannerMode.DominationActive), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(row.Value, "true", StringComparison.OrdinalIgnoreCase)))
            {
                effect.AdvancedConditions.Rows.Add(SourceModeRequirement(PlannerMode.DominationActive));
                effect.NormalizeConditionState();
                changed = true;
            }

            effect.Expressions ??= new Expressions();
            if (!string.Equals(effect.Expressions.Probability, "1", StringComparison.OrdinalIgnoreCase) ||
                Math.Abs(effect.BaseProbability - 1f) > float.Epsilon)
            {
                // Live servers gate these rows through Domination-tag chance suppression.
                // For planner snapshots, model them directly as "active while Domination is on".
                effect.Expressions.Probability = "1";
                effect.BaseProbability = 1f;
                changed = true;
            }
        }

        return changed;
    }

    private static bool StripDominationChancePlumbing(IPower power)
    {
        if (power.Effects == null || power.Effects.Length == 0)
        {
            return false;
        }

        var filtered = new List<IEffect>(power.Effects.Length);
        var changed = false;
        foreach (var effect in power.Effects)
        {
            if (effect == null)
            {
                continue;
            }

            var isSuppressionChanceMod = effect.EffectType == Enums.eEffectType.GlobalChanceMod &&
                                         (effect.EffectTags.Contains(DominationSuppressionTag, StringComparer.OrdinalIgnoreCase) ||
                                          string.Equals(effect.Reward, DominationSuppressionTag, StringComparison.OrdinalIgnoreCase));
            var isSuppressionCancel = effect.EffectType == Enums.eEffectType.Null &&
                                      (effect.EffectTags.Contains("Cancel_Effects", StringComparer.OrdinalIgnoreCase) ||
                                       string.Equals(effect.EffectId, "Cancel_Effects", StringComparison.OrdinalIgnoreCase));
            if (isSuppressionChanceMod || isSuppressionCancel)
            {
                changed = true;
                continue;
            }

            filtered.Add(effect);
        }

        if (changed)
        {
            power.Effects = filtered.ToArray();
            power.HasGrantPowerEffect = power.Effects.Any(effect => effect?.EffectType == Enums.eEffectType.GrantPower);
        }

        return changed;
    }

    private static bool GateDominationSuppressionWhileActive(IPower power)
    {
        var changed = false;
        foreach (var effect in power.Effects ?? [])
        {
            if (effect == null ||
                effect.EffectType != Enums.eEffectType.GlobalChanceMod ||
                !effect.EffectTags.Contains(DominationSuppressionTag, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            effect.AdvancedConditions ??= new AdvancedConditionSet();
            if (!effect.AdvancedConditions.Rows.Any(row =>
                    row.Kind == AdvancedConditionKind.SourceMode &&
                    row.Operator == AdvancedConditionOperator.Equals &&
                    row.Negated &&
                    row.Subject.Equals(PlannerModeMapper.ToCanonicalName(PlannerMode.DominationActive), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(row.Value, "true", StringComparison.OrdinalIgnoreCase)))
            {
                effect.AdvancedConditions.Rows.Add(SourceModeRequirement(PlannerMode.DominationActive, negated: true));
                effect.NormalizeConditionState();
                changed = true;
            }
        }

        return changed;
    }

    private static bool TryResolveScourgePvMode(string rawExpression, out Enums.ePvX pvMode)
    {
        if (rawExpression.Contains("player", StringComparison.OrdinalIgnoreCase))
        {
            pvMode = Enums.ePvX.PvP;
            return true;
        }

        if (rawExpression.Contains("critter", StringComparison.OrdinalIgnoreCase))
        {
            pvMode = Enums.ePvX.PvE;
            return true;
        }

        pvMode = Enums.ePvX.Any;
        return false;
    }
}
