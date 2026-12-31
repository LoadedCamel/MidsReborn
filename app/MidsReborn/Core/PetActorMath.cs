using System.Globalization;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

internal static class PetActorMath
{
    public static IPower CreateEnhancementSourcePower(IPower evaluatedPower)
    {
        var source = new Power(evaluatedPower);
        // DamageBuff's enhancement pass expects a multiplier, but evaluated powers
        // store the final amount in Math_Mag. Freeze that amount for this bucket pass.
        foreach (var effect in source.Effects.Where(effect => effect.EffectType == Enums.eEffectType.DamageBuff))
        {
            var magnitude = effect.BuffedMag.ToString("R", CultureInfo.InvariantCulture);
            effect.AttribType = Enums.eAttribType.Expression;
            effect.MagnitudeExpression = magnitude;
            effect.Expressions.Magnitude = magnitude;
            effect.Math_Mag = 0;
        }
        return source;
    }

    public static void ApplyLocalBuffs(
        string className,
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers,
        IReadOnlyCollection<int> includedIndexes,
        IReadOnlyList<IPower> externalPowers)
    {
        var ruleset = DatabaseAPI.GetPlannerRuleset();
        // Each power was generated in isolation with owner buffs and its own effects.
        // Capture the other enabled pet powers before modifying any preview, so buffs
        // propagate once without depending on the order of the power list.
        var sources = includedIndexes.Select(index => new
        {
            Index = index,
            Math = CreateEnhancementSourcePower(buffedPowers[index]),
            Buffed = new Power(buffedPowers[index])
        }).ToArray();

        for (var index = 0; index < mathPowers.Count && index < buffedPowers.Count; index++)
        {
            var enhance = new Enums.BuffsX();
            var selfBuffs = new Enums.BuffsX();
            enhance.Reset();
            selfBuffs.Reset();
            ruleset.AccumulateBuckets(buffedPowers[index], ref selfBuffs, PlannerBucketPass.SelfBuff);
            foreach (var externalPower in externalPowers)
                ruleset.AccumulateBuckets(externalPower, ref selfBuffs, PlannerBucketPass.SelfBuff);
            var oldAccuracy = selfBuffs.Effect[(int)Enums.eStatType.BuffAcc];
            var oldToHit = selfBuffs.Effect[(int)Enums.eStatType.ToHit];

            foreach (var source in sources.Where(source => source.Index != index))
            {
                ruleset.AccumulateBuckets(source.Math, ref enhance, PlannerBucketPass.Enhancement);
                ruleset.AccumulateBuckets(source.Buffed, ref selfBuffs, PlannerBucketPass.SelfBuff);
            }

            IPower? math = mathPowers[index];
            IPower? buffed = buffedPowers[index];
            if (PowerMath.HasSupplementalEnhancementBuckets(enhance))
            {
                PowerMath.ApplySupplementalEnhancementBuckets(
                    ref math,
                    ref buffed,
                    enhance,
                    selfBuffs,
                    DatabaseAPI.GetArchetypeByClassName(className),
                    preserveEvaluatedMagnitudes: true);
            }
            PowerMath.ApplySelfBuffAccuracyPreview(
                new[] { math }, new[] { buffed }, selfBuffs, oldAccuracy, oldToHit,
                DatabaseAPI.GetArchetypeByClassName(className));
        }
        // Totals are assembled separately from the enabled sources; do not merge these
        // per-power adjustments into the actor's buckets a second time.
    }

    public static ActorCalculationContext CreateAggregationContext(
        string className,
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers,
        IEnumerable<IPower> externalPowers,
        IReadOnlyList<IPower>? includedMathPowers = null,
        IReadOnlyList<IPower>? includedBuffedPowers = null,
        IReadOnlyList<IPower>? supplementalEnhancementSourcePowers = null,
        IReadOnlyCollection<int>? supplementalEnhancementExcludedIndexes = null)
    {
        var externalPowerList = externalPowers.ToArray();

        return new ActorCalculationContext
        {
            ClassName = className,
            Archetype = DatabaseAPI.GetArchetypeByClassName(className),
            CombatLevelZeroBased = BuildEvaluationScope.Current?.MathLevel ?? MidsContext.MathLevelBase,
            MathPowers = mathPowers,
            BuffedPowers = buffedPowers,
            IncludedMathPowers = includedMathPowers,
            IncludedBuffedPowers = includedBuffedPowers,
            EnhancementExternalPowers = externalPowerList,
            SelfBuffExternalPowers = externalPowerList,
            SupplementalEnhancementSourcePowers = supplementalEnhancementSourcePowers ?? Array.Empty<IPower>(),
            SupplementalSelfBuffSourcePowers = Array.Empty<IPower>(),
            SupplementalEnhancementExcludedIndexes = supplementalEnhancementExcludedIndexes ?? Array.Empty<int>(),
            BuildChanceModifierCatalog = false,
            ApplyPvpDiminishingReturns = false
        };
    }

    public static ActorPowerAssemblyResult Assemble(
        string className,
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers,
        IPower? setBonusPower)
    {
        return Assemble(
            className,
            mathPowers,
            buffedPowers,
            setBonusPower == null ? Array.Empty<IPower>() : new[] { setBonusPower },
            includedMathPowers: null,
            includedBuffedPowers: null);
    }

    public static ActorPowerAssemblyResult Assemble(
        string className,
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers,
        IEnumerable<IPower> externalPowers,
        IReadOnlyList<IPower>? includedMathPowers = null,
        IReadOnlyList<IPower>? includedBuffedPowers = null)
    {
        return PlannerActorAggregationPhase.Assemble(
            CreateAggregationContext(
                className,
                mathPowers,
                buffedPowers,
                externalPowers,
                includedMathPowers,
                includedBuffedPowers)).ActorAssembly;
    }

    public static PlannerActorAggregationResult Finalize(
        string className,
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers,
        IEnumerable<IPower> externalPowers,
        IReadOnlyList<IPower>? includedMathPowers = null,
        IReadOnlyList<IPower>? includedBuffedPowers = null,
        IReadOnlyList<IPower>? supplementalEnhancementSourcePowers = null,
        IReadOnlyCollection<int>? supplementalEnhancementExcludedIndexes = null)
    {
        return PlannerActorAggregationPhase.Finalize(
            CreateAggregationContext(
                className,
                mathPowers,
                buffedPowers,
                externalPowers,
                includedMathPowers,
                includedBuffedPowers,
                supplementalEnhancementSourcePowers,
                supplementalEnhancementExcludedIndexes));
    }

    public static ActorTotalsSnapshot Calculate(ActorPowerAssemblyResult assemblyResult)
    {
        return ActorPowerAssembly.CalculateTotals(assemblyResult, applyPvpDiminishingReturns: false);
    }

    public static ActorTotalsSnapshot Calculate(
        string className,
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers,
        IPower? setBonusPower)
    {
        return Calculate(Assemble(className, mathPowers, buffedPowers, setBonusPower));
    }

    public static ActorTotalsSnapshot Calculate(
        string className,
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers,
        IEnumerable<IPower> externalPowers)
    {
        return Calculate(Assemble(className, mathPowers, buffedPowers, externalPowers));
    }
}
