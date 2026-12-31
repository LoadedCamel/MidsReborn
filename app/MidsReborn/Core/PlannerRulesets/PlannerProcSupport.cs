using Mids_Reborn.Core.Base.Data_Classes;

namespace Mids_Reborn.Core.PlannerRulesets;

internal readonly record struct ProcEvaluationLineage(
    float AreaFactorProduct,
    float HomecomingAreaFactorProduct,
    float SourceActivatePeriod,
    float SourceBaseRechargeTime,
    float SourceActivationTime,
    float SourceEndCost,
    float SourceRange,
    string SourcePowerFullName)
{
    public bool IsValid =>
        AreaFactorProduct > float.Epsilon ||
        HomecomingAreaFactorProduct > float.Epsilon ||
        SourceActivatePeriod > float.Epsilon ||
        SourceBaseRechargeTime > float.Epsilon ||
        SourceActivationTime > float.Epsilon ||
        SourceEndCost > float.Epsilon ||
        SourceRange > float.Epsilon ||
        !string.IsNullOrWhiteSpace(SourcePowerFullName);
}

internal static class PlannerProcSupport
{
    public static bool IsPlannerProcContributionEffect(IEffect? effect)
    {
        if (effect == null)
        {
            return false;
        }

        if (effect.IgnoreScaling || effect.IsFromProc)
        {
            return true;
        }

        if (!effect.isEnhancementEffect)
        {
            return false;
        }

        return effect is Effect concreteEffect &&
               concreteEffect.ProcContributionFlags.HasFlag(ProcContributionFlags.InheritedFromProcWrapper);
    }

    public static bool IsDirectProcDamageEffect(IEffect? effect)
    {
        return effect is { EffectType: Enums.eEffectType.Damage } &&
               IsPlannerProcContributionEffect(effect);
    }

    public static bool IsProcDerivedChanceModifier(IEffect? effect)
    {
        return effect is { EffectType: Enums.eEffectType.GlobalChanceMod } &&
               IsPlannerProcContributionEffect(effect);
    }

    public static bool IsAssumedActiveProcEffect(IEffect? effect)
    {
        return effect is Effect concreteEffect &&
               concreteEffect.ProcContributionFlags.HasFlag(
                   ProcContributionFlags.AssumedActiveByPlannerToggle);
    }

    public static bool ContributesAssumedProcToActor(IEffect? effect)
    {
        if (!IsAssumedActiveProcEffect(effect) ||
            effect!.ToWho is not (Enums.eToWho.Self or Enums.eToWho.All) ||
            effect.Duration <= float.Epsilon)
        {
            return false;
        }

        // Live hit-point state is deliberately not guessed by the static planner.
        // Effects such as Preventive Medicine remain visible on their host power,
        // but are not promoted into a character-wide total without a resolvable state.
        if (effect.ConditionIdentity.Contains(
                "HitPoints%",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return effect.EffectType != Enums.eEffectType.GlobalChanceMod ||
               effect.BuffedMag > 0f;
    }

    public static void MarkAssumedActive(IEffect? effect)
    {
        if (effect is Effect concreteEffect)
        {
            concreteEffect.ProcContributionFlags |=
                ProcContributionFlags.AssumedActiveByPlannerToggle;
        }
    }

    public static void AppendProcEvaluationLineage(
        IEffect effect,
        IPower activationRootPower,
        IPower? expandedFromPower = null,
        bool forceActivationRoot = false)
    {
        if (effect is not Effect concreteEffect || activationRootPower == null)
        {
            return;
        }

        var existing = concreteEffect.ProcEvaluationLineage;
        var areaSourcePower = expandedFromPower;
        var sourceAreaFactor = ResolveRawProcAreaFactor(areaSourcePower, homecomingChain: false);
        var homecomingSourceAreaFactor = ResolveRawProcAreaFactor(areaSourcePower, homecomingChain: true);
        var shouldReplaceRoot = forceActivationRoot || string.IsNullOrWhiteSpace(existing.SourcePowerFullName);
        concreteEffect.ProcEvaluationLineage = new ProcEvaluationLineage(
            MultiplyAreaFactors(existing.AreaFactorProduct, sourceAreaFactor),
            MultiplyAreaFactors(existing.HomecomingAreaFactorProduct, homecomingSourceAreaFactor),
            shouldReplaceRoot || existing.SourceActivatePeriod <= float.Epsilon
                ? Math.Max(0f, activationRootPower.ActivatePeriod)
                : existing.SourceActivatePeriod,
            shouldReplaceRoot || existing.SourceBaseRechargeTime <= float.Epsilon
                ? Math.Max(0f, activationRootPower.BaseRechargeTime)
                : existing.SourceBaseRechargeTime,
            shouldReplaceRoot || existing.SourceActivationTime <= float.Epsilon
                ? Math.Max(0f, activationRootPower.CastTime)
                : existing.SourceActivationTime,
            shouldReplaceRoot || existing.SourceEndCost <= float.Epsilon
                ? Math.Max(0f, activationRootPower.EndCost)
                : existing.SourceEndCost,
            shouldReplaceRoot || existing.SourceRange <= float.Epsilon
                ? Math.Max(0f, activationRootPower.Range)
                : existing.SourceRange,
            shouldReplaceRoot
                ? activationRootPower.FullName ?? string.Empty
                : existing.SourcePowerFullName);
    }

    private static float MultiplyAreaFactors(float existing, float source)
    {
        if (source <= float.Epsilon) return existing;
        return existing > float.Epsilon ? existing * source : source;
    }

    private static float ResolveRawProcAreaFactor(IPower? power, bool homecomingChain)
    {
        if (power == null) return 0f;
        if (homecomingChain && power.EffectArea == Enums.eEffectArea.Chain)
        {
            // I28 Page 4 changes the proc area factor only; AoEModifier also serves
            // non-proc expressions and must retain its existing meaning.
            return 1f + 0.15f * Math.Max(0f, power.Radius) * (Math.Max(0, power.MaxTargets) / 10f);
        }

        return Math.Max(0f, power.AoEModifier);
    }

    public static float ResolveProcAreaFactor(IPower ownerPower, IEffect procEffect, bool homecomingChain = false)
    {
        var areaFactorProduct = ResolveRawProcAreaFactor(ownerPower, homecomingChain);
        if (areaFactorProduct <= float.Epsilon) areaFactorProduct = 1f;
        if (procEffect is Effect concreteEffect)
        {
            var lineage = concreteEffect.ProcEvaluationLineage;
            var inheritedFactor = homecomingChain
                ? lineage.HomecomingAreaFactorProduct
                : lineage.AreaFactorProduct;
            if (inheritedFactor > float.Epsilon) areaFactorProduct *= inheritedFactor;
        }

        return areaFactorProduct * 0.75f + 0.25f;
    }

    public static float ResolveProcSourceActivatePeriod(IPower ownerPower, IEffect procEffect)
    {
        if (procEffect is Effect concreteEffect &&
            concreteEffect.ProcEvaluationLineage.SourceActivatePeriod > float.Epsilon)
        {
            return concreteEffect.ProcEvaluationLineage.SourceActivatePeriod;
        }

        return Math.Max(0f, ownerPower?.ActivatePeriod ?? 0f);
    }

    public static float ResolvePowerBaseActivatePeriod(IEffect effect)
    {
        if (effect is Effect concreteEffect &&
            concreteEffect.ProcEvaluationLineage.SourceActivatePeriod > float.Epsilon)
        {
            return concreteEffect.ProcEvaluationLineage.SourceActivatePeriod;
        }

        return Math.Max(0f, effect.GetPower()?.ActivatePeriod ?? 0f);
    }

    public static float ResolvePowerBaseActivationTime(IEffect effect)
    {
        if (effect is Effect concreteEffect &&
            concreteEffect.ProcEvaluationLineage.SourceActivationTime > float.Epsilon)
        {
            return concreteEffect.ProcEvaluationLineage.SourceActivationTime;
        }

        return Math.Max(0f, effect.GetPower()?.CastTime ?? 0f);
    }

    public static float ResolvePowerBaseAreaFactor(IEffect effect)
    {
        return Math.Max(0f, effect.GetPower()?.AoEModifier ?? 0f);
    }

    public static float ResolvePowerBaseRechargeTime(IEffect effect)
    {
        if (effect is Effect concreteEffect &&
            concreteEffect.ProcEvaluationLineage.SourceBaseRechargeTime > float.Epsilon)
        {
            return concreteEffect.ProcEvaluationLineage.SourceBaseRechargeTime;
        }

        return Math.Max(0f, effect.GetPower()?.BaseRechargeTime ?? 0f);
    }

    public static float ResolvePowerBaseEndCost(IEffect effect)
    {
        if (effect is Effect concreteEffect &&
            concreteEffect.ProcEvaluationLineage.SourceEndCost > float.Epsilon)
        {
            return concreteEffect.ProcEvaluationLineage.SourceEndCost;
        }

        return Math.Max(0f, effect.GetPower()?.EndCost ?? 0f);
    }

    public static float ResolvePowerBaseRange(IEffect effect)
    {
        if (effect is Effect concreteEffect &&
            concreteEffect.ProcEvaluationLineage.SourceRange > float.Epsilon)
        {
            return concreteEffect.ProcEvaluationLineage.SourceRange;
        }

        return Math.Max(0f, effect.GetPower()?.Range ?? 0f);
    }

    public static string ResolvePowerBaseFullName(IEffect effect)
    {
        if (effect is Effect concreteEffect &&
            !string.IsNullOrWhiteSpace(concreteEffect.ProcEvaluationLineage.SourcePowerFullName))
        {
            return concreteEffect.ProcEvaluationLineage.SourcePowerFullName;
        }

        return effect.GetPower()?.FullName ?? string.Empty;
    }

    public static string ResolvePowerBaseSetFullName(IEffect effect)
    {
        var fullName = ResolvePowerBaseFullName(effect);
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return string.Empty;
        }

        var lastDotIndex = fullName.LastIndexOf('.');
        return lastDotIndex > 0 ? fullName[..lastDotIndex] : fullName;
    }
}
