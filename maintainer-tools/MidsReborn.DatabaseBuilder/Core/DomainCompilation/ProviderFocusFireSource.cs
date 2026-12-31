using System.IO;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Omni;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

// Exact Homecoming source shape, kept separate from the runtime scenario choice.
// A changed condition or magnitude must be reviewed instead of being guessed.
internal static class MercenaryFocusFireSource
{
    internal const string GroupRequirement =
        "(((target.mode?(kFocusFire_Burst)) && (Source.Mode?(kPersonalAttack1))) || ((target.mode?(kFocusFire_Slug)) && (Source.Mode?(kPersonalAttack2)))) || ((target.mode?(kFocusFire_M30)) && (Source.Mode?(kPersonalAttack3)))";

    internal const string DamageExpression =
        "@StdResult * (target.mode?(kFocusFire_Burst)) && (Source.Mode?(kPersonalAttack1)) + (target.mode?(kFocusFire_Slug)) && (Source.Mode?(kPersonalAttack2)) + (target.mode?(kFocusFire_M30)) && (Source.Mode?(kPersonalAttack3)) * 0.033 + 1";

    internal static bool IsGuardedPetPower(OmniPowerDefinition power)
    {
        if (!power.FullName.StartsWith("Mastermind_Pets.", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var groups = Descendants(power.Effects).ToArray();
        var related = groups.Where(group =>
            group.RequiresExpression.Contains("kFocusFire_", StringComparison.OrdinalIgnoreCase) ||
            group.Templates.Any(template => template.MagnitudeExpression.Contains(
                "kFocusFire_", StringComparison.OrdinalIgnoreCase))).ToArray();
        if (related.Length == 0)
        {
            return false;
        }

        var conditionGroups = groups.Where(group =>
            group.RequiresExpression.Contains("kFocusFire_", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (conditionGroups.Length != 1 ||
            !string.Equals(conditionGroups[0].RequiresExpression, GroupRequirement, StringComparison.Ordinal) ||
            groups.Count(group => group.Flags.Any(flag => flag.StartsWith("Fallback", StringComparison.OrdinalIgnoreCase))) != 1 ||
            !conditionGroups[0].Templates.Concat(Descendants(conditionGroups[0].ChildEffects).SelectMany(group => group.Templates))
                .Any(template => string.Equals(template.MagnitudeExpression, DamageExpression, StringComparison.Ordinal)) ||
            groups.SelectMany(group => group.Templates).Any(template =>
                template.MagnitudeExpression.Contains("kFocusFire_", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(template.MagnitudeExpression, DamageExpression, StringComparison.Ordinal)))
        {
            throw new InvalidDataException(
                $"{power.FullName}: Mercenary Focus Fire source branch changed; review the grouped mode predicate, fallback, and damage expression.");
        }

        return true;
    }

    internal static bool IsFallback(IEnumerable<string> tags) =>
        tags.Any(tag => tag.StartsWith("Fallback", StringComparison.OrdinalIgnoreCase));

    internal static AdvancedConditionSet ToConditions(
        string powerFullName,
        IReadOnlyList<string> expressions,
        bool fallback)
    {
        var set = new AdvancedConditionSet();
        foreach (var expression in expressions.Where(expression => !string.IsNullOrWhiteSpace(expression)))
        {
            var rows = string.Equals(expression, GroupRequirement, StringComparison.Ordinal)
                ? new List<AdvancedConditionRow> { FocusFireRow(expression, negated: false) }
                : OmniExpressionConverter.ToRows(
                    expression, AdvancedConditionEvaluationMode.ReportOnly, powerFullName);
            foreach (var row in rows)
            {
                row.Link = set.Rows.Count == 0 ? AdvancedConditionLink.And : row.Link;
                set.Rows.Add(row);
            }
        }

        if (fallback)
        {
            set.Rows.Add(FocusFireRow(GroupRequirement, negated: true));
        }

        return set;
    }

    private static AdvancedConditionRow FocusFireRow(string source, bool negated) => new()
    {
        Link = AdvancedConditionLink.And,
        Kind = AdvancedConditionKind.MercenaryFocusFirePair,
        Subject = "MercenaryFocusFireAttack",
        Negated = negated,
        RawExpression = source,
        EvaluationMode = AdvancedConditionEvaluationMode.BuildEvaluated
    };

    private static IEnumerable<OmniEffectDefinition> Descendants(IEnumerable<OmniEffectDefinition> groups)
    {
        foreach (var group in groups)
        {
            yield return group;
            foreach (var child in Descendants(group.ChildEffects))
                yield return child;
        }
    }
}
