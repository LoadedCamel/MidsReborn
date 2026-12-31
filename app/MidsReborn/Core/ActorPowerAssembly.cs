using System;
using System.Collections.Generic;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

// One context carries the inputs through enhancement buckets, actor assembly, and
// totals. Keeping the inputs together avoids a second set of mutable references
// and a manual copy between calculation phases.
internal sealed class ActorCalculationContext
{
    public string ClassName { get; init; } = string.Empty;
    public Archetype? Archetype { get; init; }
    public required int CombatLevelZeroBased { get; init; }
    public IReadOnlyList<IPower> MathPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> BuffedPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower>? IncludedMathPowers { get; init; }
    public IReadOnlyList<IPower>? IncludedBuffedPowers { get; init; }
    public IReadOnlyList<IPower>? IncludedSelfBuffPowers { get; init; }
    public IReadOnlyList<IPower> EnhancementExternalPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> SelfBuffExternalPowers { get; init; } = Array.Empty<IPower>();
    public Enums.BuffsX? PrecomputedSelfEnhanceBuckets { get; init; }
    public CalculationContributionSnapshot? PrecomputedEnhancementContributions { get; init; }
    public float ComputedDefianceMagnitude { get; init; }
    public KheldianTeamState KheldianTeamState { get; init; } = new();
    public IPower? ChanceModifierSetBonusPower { get; init; }
    public IReadOnlyList<IPower> SupplementalChanceModifierPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyDictionary<string, float>? SupplementalChanceModifierCatalog { get; init; }
    public bool BuildChanceModifierCatalog { get; init; } = true;
    public IReadOnlyList<IPower> SupplementalEnhancementSourcePowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> SupplementalSelfBuffSourcePowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyCollection<int> SupplementalEnhancementExcludedIndexes { get; init; } = Array.Empty<int>();
    public bool ApplyPvpDiminishingReturns { get; init; }
}

internal sealed class ActorPowerAssemblyResult
{
    public string ClassName { get; init; } = string.Empty;
    public Archetype? Archetype { get; init; }
    public required int CombatLevelZeroBased { get; init; }
    public IReadOnlyList<IPower> MathPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> BuffedPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> IncludedMathPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> IncludedBuffedPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> IncludedSelfBuffPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> EnhancementExternalPowers { get; init; } = Array.Empty<IPower>();
    public IReadOnlyList<IPower> SelfBuffExternalPowers { get; init; } = Array.Empty<IPower>();
    public Enums.BuffsX SelfEnhanceBuckets { get; init; }
    public Enums.BuffsX SelfBuffBuckets { get; init; }
    public Dictionary<string, float> ChanceModifierCatalog { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public CalculationContributionSnapshot Contributions { get; init; } = CalculationContributionSnapshot.Empty;
}

internal static class ActorPowerAssembly
{
    public static (Enums.BuffsX Buckets, CalculationContributionSnapshot Contributions)
        BuildEnhancementBuckets(ActorCalculationContext context)
    {
        var ruleset = DatabaseAPI.GetPlannerRuleset();
        var mathPowers = Materialize(context.MathPowers);
        var includedMathPowers = context.IncludedMathPowers == null
            ? mathPowers
            : Materialize(context.IncludedMathPowers);
        var enhancementExternalPowers = Materialize(context.EnhancementExternalPowers);
        var selfEnhance = new Enums.BuffsX();
        selfEnhance.Reset();
        var collector = new PlannerContributionCollector();

        foreach (var power in includedMathPowers)
        {
            ContributionCapture.AccumulateBuckets(
                ruleset,
                power,
                ref selfEnhance,
                PlannerBucketPass.Enhancement,
                collector);
        }

        foreach (var power in enhancementExternalPowers)
        {
            ContributionCapture.AccumulateBuckets(
                ruleset,
                power,
                ref selfEnhance,
                PlannerBucketPass.Enhancement,
                collector);
        }

        return (selfEnhance, collector.ToSnapshot());
    }

    public static ActorPowerAssemblyResult Build(ActorCalculationContext context)
    {
        var ruleset = DatabaseAPI.GetPlannerRuleset();
        var mathPowers = Materialize(context.MathPowers);
        var buffedPowers = Materialize(context.BuffedPowers);
        var includedMathPowers = context.IncludedMathPowers == null
            ? mathPowers
            : Materialize(context.IncludedMathPowers);
        var includedBuffedPowers = context.IncludedBuffedPowers == null
            ? buffedPowers
            : Materialize(context.IncludedBuffedPowers);
        var includedSelfBuffPowers = context.IncludedSelfBuffPowers == null
            ? includedBuffedPowers
            : Materialize(context.IncludedSelfBuffPowers);
        var enhancementExternalPowers = Materialize(context.EnhancementExternalPowers);
        var selfBuffExternalPowers = Materialize(context.SelfBuffExternalPowers);

        var selfEnhance = context.PrecomputedSelfEnhanceBuckets.HasValue
            ? CalculationSnapshotFactory.CloneBuckets(context.PrecomputedSelfEnhanceBuckets.Value)
            : new Enums.BuffsX();
        var selfBuffs = new Enums.BuffsX();
        if (!context.PrecomputedSelfEnhanceBuckets.HasValue)
        {
            selfEnhance.Reset();
        }
        selfBuffs.Reset();
        var contributionCollector = new PlannerContributionCollector();

        if (!context.PrecomputedSelfEnhanceBuckets.HasValue)
        {
            foreach (var power in includedMathPowers)
            {
                ContributionCapture.AccumulateBuckets(ruleset, power, ref selfEnhance, PlannerBucketPass.Enhancement, contributionCollector);
            }

            foreach (var power in enhancementExternalPowers)
            {
                ContributionCapture.AccumulateBuckets(ruleset, power, ref selfEnhance, PlannerBucketPass.Enhancement, contributionCollector);
            }
        }

        foreach (var power in includedSelfBuffPowers)
        {
            ContributionCapture.AccumulateBuckets(ruleset, power, ref selfBuffs, PlannerBucketPass.SelfBuff, contributionCollector);
        }

        foreach (var power in selfBuffExternalPowers)
        {
            ContributionCapture.AccumulateBuckets(ruleset, power, ref selfBuffs, PlannerBucketPass.SelfBuff, contributionCollector);
        }

        void AddComputedBucketDelta(
            ContributionBucket bucket,
            int index,
            double value,
            string sourceName,
            string sourceFullName,
            string metricName)
        {
            contributionCollector.AddSyntheticBucketDelta(
                bucket,
                index,
                value,
                sourceName,
                sourceFullName,
                ContributionCategory.ComputedState,
                metricName);
        }

        if (context.ComputedDefianceMagnitude > float.Epsilon)
        {
            foreach (var damageType in DefiancePlanner.ComputedBuffDamageTypes)
            {
                selfBuffs.Damage[(int)damageType] += context.ComputedDefianceMagnitude;
                AddComputedBucketDelta(
                    ContributionBucket.Damage,
                    (int)damageType,
                    context.ComputedDefianceMagnitude,
                    "Defiance",
                    "Planner.Computed.Defiance",
                    $"Damage[{(int)damageType}]");
            }
        }

        var kheldian = context.KheldianTeamState;
        if (kheldian.Kind != KheldianInherentKind.None)
        {
            void AddKheldianDelta(ContributionBucket bucket, int index, float magnitude, string metricName) =>
                AddComputedBucketDelta(bucket, index, magnitude, kheldian.DisplayName,
                    kheldian.ContributionKey, metricName);

            if (kheldian.DamageMagnitude > float.Epsilon)
            {
                foreach (var damageType in kheldian.DamageTypes)
                {
                    selfBuffs.Damage[(int)damageType] += kheldian.DamageMagnitude;
                    AddKheldianDelta(ContributionBucket.Damage, (int)damageType,
                        kheldian.DamageMagnitude, $"Damage[{(int)damageType}]");
                }
            }

            if (kheldian.ResistanceMagnitude > float.Epsilon)
            {
                foreach (var damageType in KheldianTeamPlanner.ResistanceTypes)
                {
                    selfBuffs.Resistance[(int)damageType] += kheldian.ResistanceMagnitude;
                    AddKheldianDelta(ContributionBucket.Resistance, (int)damageType,
                        kheldian.ResistanceMagnitude, $"Resistance[{(int)damageType}]");
                }
            }

            if (kheldian.MezProtectionMagnitude > float.Epsilon)
            {
                foreach (var mezType in KheldianTeamPlanner.MezTypes)
                {
                    selfBuffs.StatusProtection[(int)mezType] += kheldian.MezProtectionMagnitude;
                    AddKheldianDelta(ContributionBucket.StatusProtection, (int)mezType,
                        kheldian.MezProtectionMagnitude, $"StatusProtection[{(int)mezType}]");
                }
            }

            if (kheldian.MezResistanceMagnitude > float.Epsilon)
            {
                foreach (var mezType in KheldianTeamPlanner.MezTypes)
                {
                    selfBuffs.StatusResistance[(int)mezType] += kheldian.MezResistanceMagnitude;
                    AddKheldianDelta(ContributionBucket.StatusResistance, (int)mezType,
                        kheldian.MezResistanceMagnitude, $"StatusResistance[{(int)mezType}]");
                }
            }

            if (kheldian.RechargeSlowResistanceMagnitude > float.Epsilon)
            {
                selfBuffs.DebuffResistance[(int)Enums.eEffectType.RechargeTime] +=
                    kheldian.RechargeSlowResistanceMagnitude;
                AddKheldianDelta(ContributionBucket.DebuffResistance,
                    (int)Enums.eEffectType.RechargeTime, kheldian.RechargeSlowResistanceMagnitude,
                    $"DebuffResistance[{(int)Enums.eEffectType.RechargeTime}]");
            }
        }

        var chanceModifierCatalog = context.BuildChanceModifierCatalog
            ? ChanceModifierCatalogBuilder.Build(
                includedSelfBuffPowers.Cast<IPower?>().ToArray(),
                context.ChanceModifierSetBonusPower,
                context.SupplementalChanceModifierPowers,
                requireActive: false)
            : new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        MergeChanceModifierCatalog(chanceModifierCatalog, context.SupplementalChanceModifierCatalog);
        CaptureChanceModifierContributions(
            includedSelfBuffPowers,
            PlannerBucketPass.SelfBuff,
            contributionCollector,
            requireActive: false);
        if (context.ChanceModifierSetBonusPower != null)
        {
            CaptureChanceModifierContributions([context.ChanceModifierSetBonusPower], PlannerBucketPass.SelfBuff, contributionCollector);
        }

        CaptureChanceModifierContributions(
            context.SupplementalChanceModifierPowers,
            PlannerBucketPass.SelfBuff,
            contributionCollector);

        return new ActorPowerAssemblyResult
        {
            ClassName = context.ClassName,
            Archetype = context.Archetype,
            CombatLevelZeroBased = context.CombatLevelZeroBased,
            MathPowers = mathPowers,
            BuffedPowers = buffedPowers,
            IncludedMathPowers = includedMathPowers,
            IncludedBuffedPowers = includedBuffedPowers,
            IncludedSelfBuffPowers = includedSelfBuffPowers,
            EnhancementExternalPowers = enhancementExternalPowers,
            SelfBuffExternalPowers = selfBuffExternalPowers,
            SelfEnhanceBuckets = selfEnhance,
            SelfBuffBuckets = selfBuffs,
            Contributions = CalculationContributionSnapshot.Merge(
                context.PrecomputedEnhancementContributions,
                contributionCollector.ToSnapshot()),
            ChanceModifierCatalog = chanceModifierCatalog
        };
    }

    public static ActorTotalsSnapshot CalculateTotals(ActorPowerAssemblyResult assemblyResult, bool applyPvpDiminishingReturns)
    {
        return ActorTotalsCalculator.Calculate(new ActorTotalsCalculationRequest
        {
            ClassName = assemblyResult.ClassName,
            Archetype = assemblyResult.Archetype,
            CombatLevelZeroBased = assemblyResult.CombatLevelZeroBased,
            SelfEnhance = assemblyResult.SelfEnhanceBuckets,
            SelfBuffs = assemblyResult.SelfBuffBuckets,
            IncludedBuffedPowers = assemblyResult.IncludedBuffedPowers,
            ApplyPvpDiminishingReturns = applyPvpDiminishingReturns
        });
    }

    private static IReadOnlyList<IPower> Materialize(IEnumerable<IPower> powers)
    {
        return powers.ToArray();
    }

    private static void MergeChanceModifierCatalog(
        IDictionary<string, float> target,
        IReadOnlyDictionary<string, float>? supplemental)
    {
        if (supplemental == null)
        {
            return;
        }

        foreach (var (tag, magnitude) in supplemental)
        {
            if (string.IsNullOrWhiteSpace(tag) || Math.Abs(magnitude) <= float.Epsilon)
            {
                continue;
            }

            if (target.TryGetValue(tag, out var existing))
            {
                target[tag] = existing + magnitude;
            }
            else
            {
                target[tag] = magnitude;
            }
        }
    }

    private static void CaptureChanceModifierContributions(
        IEnumerable<IPower> powers,
        PlannerBucketPass pass,
        PlannerContributionCollector collector,
        bool requireActive = true)
    {
        foreach (var power in powers)
        {
            ContributionCapture.RecordChanceModifierContributions(power, pass, collector, requireActive);
        }
    }
}
