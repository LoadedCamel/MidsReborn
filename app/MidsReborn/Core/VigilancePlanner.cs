using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.DatabaseSessions;

namespace Mids_Reborn.Core;

internal static class ComputedTeamInherentPlanner
{
    public static bool SupportsCurrentContext()
    {
        var archetype = MidsContext.Character?.Archetype ?? MidsContext.Archetype;
        return DatabaseSessionManager.Instance.Current.RuntimePlannerState
            .SupportsComputedTeamContext(archetype);
    }

    public static bool IsManagedComputedPower(IPower? power)
    {
        return DatabaseSessionManager.Instance.Current.RuntimePlannerState
            .IsComputedTeamAdjustmentPower(power);
    }

    public static IPower? CreateTeamAdjustmentPower(ConfigData? config)
    {
        return CreateTeamAdjustmentPower(
            MidsContext.Character?.Archetype ?? MidsContext.Archetype,
            config?.TeamRoster);
    }

    internal static IPower? CreateTeamAdjustmentPower(
        Archetype? archetype,
        IReadOnlyList<ConfigData.TeammateSlot>? roster)
    {
        if (roster is not { Count: > 0 } ||
            !DatabaseSessionManager.Instance.Current.RuntimePlannerState.TryGetComputedTeamPowers(
                archetype,
                out _,
                out var sourcePower))
        {
            return null;
        }

        var teammates = roster
            .Where(slot => slot.InRange)
            .ToArray();
        if (teammates.Length == 0)
        {
            return null;
        }

        var aggregate = new Power(sourcePower);
        var effects = new List<IEffect>();
        foreach (var sourceEffect in aggregate.Effects ?? [])
        {
            if (sourceEffect == null)
            {
                continue;
            }

            if (sourceEffect.Clone() is not IEffect effect)
            {
                continue;
            }
            var total = 0f;
            foreach (var teammate in teammates)
            {
                total += Expressions.ParseForTargetHitPointsPercent(
                    effect,
                    Expressions.ExpressionType.Magnitude,
                    teammate.HpPercent,
                    out _);
            }

            effect.Expressions ??= new Expressions();
            effect.Expressions.Magnitude = total.ToString("R", CultureInfo.InvariantCulture);
            effect.MagnitudeExpression = effect.Expressions.Magnitude;
            effect.AttribType = Enums.eAttribType.Expression;
            effect.AdvancedConditions = RemoveSatisfiedPlayerTargetRows(effect.AdvancedConditions);
            effect.NormalizeConditionState();
            effect.SetPower(aggregate);
            effects.Add(effect);
        }

        aggregate.Effects = effects.ToArray();
        return aggregate;
    }

    private static AdvancedConditionSet RemoveSatisfiedPlayerTargetRows(AdvancedConditionSet? source)
    {
        var result = new AdvancedConditionSet();
        foreach (var row in source?.Rows ?? [])
        {
            if (row.RawExpression.Contains("target>enttype", StringComparison.OrdinalIgnoreCase) &&
                row.RawExpression.Contains("player", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var clone = row.Clone();
            clone.Link = result.Rows.Count == 0 ? AdvancedConditionLink.And : clone.Link;
            result.Rows.Add(clone);
        }

        return result;
    }
}
