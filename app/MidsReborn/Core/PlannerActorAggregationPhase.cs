using System.Collections.Generic;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

internal sealed class PlannerActorAggregationResult
{
    public ActorPowerAssemblyResult ActorAssembly { get; init; } = null!;
    public Enums.BuffsX FinalSelfEnhanceBuckets { get; init; }
    public Enums.BuffsX FinalSelfBuffBuckets { get; init; }
    public ActorTotalsSnapshot? Totals { get; init; }
    public CalculationContributionSnapshot Contributions { get; init; } = CalculationContributionSnapshot.Empty;
}

internal static class PlannerActorAggregationPhase
{
    public static PlannerActorAggregationResult Assemble(ActorCalculationContext context)
    {
        var actorAssembly = ActorPowerAssembly.Build(context);

        return new PlannerActorAggregationResult
        {
            ActorAssembly = actorAssembly,
            FinalSelfEnhanceBuckets = CalculationSnapshotFactory.CloneBuckets(actorAssembly.SelfEnhanceBuckets),
            FinalSelfBuffBuckets = CalculationSnapshotFactory.CloneBuckets(actorAssembly.SelfBuffBuckets),
            Contributions = actorAssembly.Contributions
        };
    }

    public static PlannerActorAggregationResult Finalize(ActorCalculationContext context)
    {
        var assembled = Assemble(context);
        return Finalize(context, assembled.ActorAssembly);
    }

    public static PlannerActorAggregationResult Finalize(
        ActorCalculationContext context,
        ActorPowerAssemblyResult actorAssembly)
    {
        var assembled = new PlannerActorAggregationResult
        {
            ActorAssembly = actorAssembly,
            FinalSelfEnhanceBuckets = CalculationSnapshotFactory.CloneBuckets(actorAssembly.SelfEnhanceBuckets),
            FinalSelfBuffBuckets = CalculationSnapshotFactory.CloneBuckets(actorAssembly.SelfBuffBuckets),
            Contributions = actorAssembly.Contributions
        };
        var finalSelfEnhance = CalculationSnapshotFactory.CloneBuckets(assembled.FinalSelfEnhanceBuckets);
        var finalSelfBuff = CalculationSnapshotFactory.CloneBuckets(assembled.FinalSelfBuffBuckets);
        var supplementalEnhance = new Enums.BuffsX();
        var supplementalSelfBuffs = new Enums.BuffsX();
        supplementalEnhance.Reset();
        supplementalSelfBuffs.Reset();
        var collector = new PlannerContributionCollector();
        var plannerRuleset = DatabaseAPI.GetPlannerRuleset();

        foreach (var power in context.SupplementalEnhancementSourcePowers)
        {
            ContributionCapture.AccumulateBuckets(
                plannerRuleset,
                power,
                ref supplementalEnhance,
                PlannerBucketPass.Enhancement,
                collector);
        }

        foreach (var power in context.SupplementalSelfBuffSourcePowers)
        {
            ContributionCapture.AccumulateBuckets(
                plannerRuleset,
                power,
                ref supplementalSelfBuffs,
                PlannerBucketPass.SelfBuff,
                collector);
        }

        if (PowerMath.HasSupplementalEnhancementBuckets(supplementalEnhance) ||
            PowerMath.HasSupplementalEnhancementBuckets(supplementalSelfBuffs))
        {
            var oldBuffAcc = finalSelfBuff.Effect[(int)Enums.eStatType.BuffAcc];
            var oldToHit = finalSelfBuff.Effect[(int)Enums.eStatType.ToHit];
            PowerMath.MergeBuffBuckets(ref finalSelfEnhance, supplementalEnhance);
            PowerMath.MergeBuffBuckets(ref finalSelfBuff, supplementalSelfBuffs);

            if (PowerMath.HasSupplementalEnhancementBuckets(supplementalEnhance))
            {
                var excludedIndexes = context.SupplementalEnhancementExcludedIndexes.Count == 0
                    ? null
                    : context.SupplementalEnhancementExcludedIndexes.ToHashSet();

                for (var index = 0; index < context.MathPowers.Count && index < context.BuffedPowers.Count; index++)
                {
                    if (excludedIndexes?.Contains(index) == true)
                    {
                        continue;
                    }

                    var mathPower = context.MathPowers[index];
                    var buffedPower = context.BuffedPowers[index];
                    IPower? mathRef = mathPower;
                    IPower? buffedRef = buffedPower;
                    PowerMath.ApplySupplementalEnhancementBuckets(
                        ref mathRef,
                        ref buffedRef,
                        supplementalEnhance,
                        finalSelfBuff,
                        context.Archetype);
                }
            }

            PowerMath.ApplySelfBuffAccuracyPreview(
                context.MathPowers.Cast<IPower?>().ToArray(),
                context.BuffedPowers.Cast<IPower?>().ToArray(),
                finalSelfBuff,
                oldBuffAcc,
                oldToHit,
                context.Archetype);
        }

        var totals = ActorTotalsCalculator.Calculate(new ActorTotalsCalculationRequest
        {
            ClassName = context.ClassName,
            Archetype = context.Archetype,
            CombatLevelZeroBased = context.CombatLevelZeroBased,
            SelfEnhance = finalSelfEnhance,
            SelfBuffs = finalSelfBuff,
            IncludedBuffedPowers = assembled.ActorAssembly.IncludedBuffedPowers,
            ApplyPvpDiminishingReturns = context.ApplyPvpDiminishingReturns
        });

        return new PlannerActorAggregationResult
        {
            ActorAssembly = assembled.ActorAssembly,
            FinalSelfEnhanceBuckets = finalSelfEnhance,
            FinalSelfBuffBuckets = finalSelfBuff,
            Totals = totals,
            Contributions = CalculationContributionSnapshot.Merge(
                assembled.Contributions,
                collector.ToSnapshot(),
                ContributionCapture.CreateCapAdjustmentSnapshot(totals))
        };
    }
}
