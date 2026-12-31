using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

internal enum ContributionCategory
{
    Unknown,
    Enhancement,
    SelfBuff,
    SetBonus,
    Proc,
    ComputedState,
    GrantChild,
    ExecuteChild,
    PseudoPetFlattened,
    DeliveryChild,
    OwnerInheritedPetBonus,
    CapAdjustment
}

internal enum CalculationActorKind
{
    Player,
    Pet
}

internal sealed record ContributionRecord(
    ContributionKey? Key,
    double Value,
    ContributionChannel Channel,
    ContributionCategory Category,
    ContributionSource Source,
    string MetricName,
    Enums.eEffectType? EffectType,
    Enums.eEffectType? ETModifies,
    Enums.eDamage? DamageType,
    Enums.eMez? MezType,
    Enums.eAspect? Aspect);

internal sealed class CalculationContributionSnapshot
{
    private readonly IReadOnlyList<ContributionRecord> _records;
    private readonly IReadOnlyDictionary<ContributionKey, IReadOnlyList<ContributionRecord>> _recordsByKey;
    private readonly IReadOnlyDictionary<ContributionKey,
        IReadOnlyList<(ContributionSource Source, ContributionChannel Channel, double Total)>> _summedByKey;

    public static CalculationContributionSnapshot Empty { get; } = new(Array.Empty<ContributionRecord>());

    public CalculationContributionSnapshot(IEnumerable<ContributionRecord> records)
    {
        _records = Array.AsReadOnly(records.ToArray());
        var keyedGroups = _records
            .Where(record => record.Key.HasValue)
            .GroupBy(record => record.Key!.Value)
            .ToArray();
        _recordsByKey = keyedGroups.ToDictionary(
            group => group.Key,
            group => (IReadOnlyList<ContributionRecord>)Array.AsReadOnly(group.ToArray()));
        _summedByKey = keyedGroups.ToDictionary(
            group => group.Key,
            group => (IReadOnlyList<(ContributionSource Source, ContributionChannel Channel, double Total)>)Array.AsReadOnly(group
                .GroupBy(record => (record.Source, record.Channel))
                .Select(sourceGroup => (
                    sourceGroup.Key.Source,
                    sourceGroup.Key.Channel,
                    sourceGroup.Sum(record => record.Value)))
                .ToArray()));
    }

    public IReadOnlyList<ContributionRecord> Records => _records;

    public IReadOnlyList<ContributionRecord> GetBucketRecords(ContributionBucket bucket, int index)
    {
        return _recordsByKey.TryGetValue(new ContributionKey(bucket, index), out var records)
            ? records
            : Array.Empty<ContributionRecord>();
    }

    public IEnumerable<(ContributionSource Source, ContributionChannel Channel, double Total)> GetSummed(
        ContributionBucket bucket,
        int index)
    {
        return _summedByKey.TryGetValue(new ContributionKey(bucket, index), out var totals)
            ? totals
            : Array.Empty<(ContributionSource Source, ContributionChannel Channel, double Total)>();
    }

    public static CalculationContributionSnapshot Merge(params CalculationContributionSnapshot?[] snapshots)
    {
        return new CalculationContributionSnapshot(
            snapshots
                .Where(snapshot => snapshot != null)
                .SelectMany(snapshot => snapshot!.Records));
    }
}

internal sealed class PowerCalculationSnapshot
{
    private Lazy<PowerOutcomeReceipt> _outcomeReceipt =
        new(() => PowerOutcomeReceipt.Empty, LazyThreadSafetyMode.ExecutionAndPublication);
    private IPower? _basePower;
    private IPower? _assembledBasePower;
    private IPower? _mathPower;
    private IPower? _preBuffPower;
    private IPower? _buffedPower;

    public int HistoryIndex { get; init; }
    // A snapshot is shared by the HUD, pet preview, and diagnostics. Its stages
    // are captured when the pipeline publishes the result. Return a separate
    // calculation copy only for stages a consumer actually reads.
    public IPower? BasePower { get => Copy(_basePower); init => _basePower = value; }
    public IPower? AssembledBasePower { get => Copy(_assembledBasePower); init => _assembledBasePower = value; }
    public IPower? MathPower { get => Copy(_mathPower); init => _mathPower = value; }
    public IPower? PreBuffPower { get => Copy(_preBuffPower); init => _preBuffPower = value; }
    public IPower? BuffedPower { get => Copy(_buffedPower); init => _buffedPower = value; }
    public PowerOutcomeReceipt OutcomeReceipt => _outcomeReceipt.Value;

    private static IPower? Copy(IPower? source) => source == null ? null : new Power(source);

    internal Func<PowerOutcomeReceipt> OutcomeReceiptFactory
    {
        init => _outcomeReceipt = new Lazy<PowerOutcomeReceipt>(
            value,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }
}

internal sealed class ActorCalculationSnapshot
{
    private Enums.BuffsX _selfEnhanceBuckets;
    private Enums.BuffsX _selfBuffBuckets;

    public CalculationActorKind Kind { get; init; }
    public string ClassName { get; init; } = string.Empty;
    public Archetype? Archetype { get; init; }
    public IReadOnlyList<PowerCalculationSnapshot> PowerSnapshots { get; init; } = Array.Empty<PowerCalculationSnapshot>();
    // PowerSnapshots is the only owned power collection in a published actor
    // evaluation. These legacy read views cannot drift from its evaluated rows.
    public IReadOnlyList<IPower> MathPowers => PowerSnapshots
        .Select(snapshot => snapshot.MathPower).OfType<IPower>().ToArray();
    public IReadOnlyList<IPower> BuffedPowers => PowerSnapshots
        .Select(snapshot => snapshot.BuffedPower).OfType<IPower>().ToArray();
    // BuffsX is a struct containing writable arrays. Copy both on publication
    // and read so a totals/HUD consumer cannot edit the cached actor result.
    public Enums.BuffsX SelfEnhanceBuckets
    {
        get => CalculationSnapshotFactory.CloneBuckets(_selfEnhanceBuckets);
        init => _selfEnhanceBuckets = CalculationSnapshotFactory.CloneBuckets(value);
    }

    public Enums.BuffsX SelfBuffBuckets
    {
        get => CalculationSnapshotFactory.CloneBuckets(_selfBuffBuckets);
        init => _selfBuffBuckets = CalculationSnapshotFactory.CloneBuckets(value);
    }
    public ActorTotalsSnapshot Totals { get; init; } = null!;
    public IReadOnlyDictionary<string, float> ChanceModifierCatalog { get; init; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, float>(
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase));
    public CalculationContributionSnapshot Contributions { get; init; } = CalculationContributionSnapshot.Empty;
    public SourceEligibilityStageDiagnostics SourceEligibility { get; init; } =
        new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
}

internal sealed class BuildCalculationSnapshot
{
    public PlannerCombatContext CombatContext { get; init; } = PlannerCombatContext.Default;
    public ActorCalculationSnapshot PlayerActorSnapshot { get; init; } = null!;
    public IReadOnlyList<PowerCalculationSnapshot> PowerSnapshots => PlayerActorSnapshot.PowerSnapshots;
    public int ActorAggregationBuildCount { get; init; }
    public int ReusedAssemblyPowerCount { get; init; }
}

internal sealed class PlannerContributionCollector
{
    private readonly List<ContributionRecord> _records = [];

    public void AddBucketDelta(
        ContributionBucket bucket,
        int index,
        double value,
        IPower sourcePower,
        PlannerBucketPass pass,
        ContributionCategory category,
        string metricName)
    {
        if (Math.Abs(value) < 1e-12)
        {
            return;
        }

        var source = BuildSource(sourcePower);
        _records.Add(new ContributionRecord(
            new ContributionKey(bucket, index),
            value,
            pass == PlannerBucketPass.Enhancement ? ContributionChannel.Enhancements : ContributionChannel.Buffs,
            category,
            source,
            metricName,
            null,
            null,
            null,
            null,
            null));
    }

    public void AddCapAdjustment(string metricName, double value)
    {
        if (Math.Abs(value) < 1e-12)
        {
            return;
        }

        _records.Add(new ContributionRecord(
            null,
            value,
            ContributionChannel.Buffs,
            ContributionCategory.CapAdjustment,
            new ContributionSource("Final Caps", "FinalCaps", Enums.ePowerType.Auto_, true, false, false, false),
            metricName,
            null,
            null,
            null,
            null,
            null));
    }

    public void AddSyntheticBucketDelta(
        ContributionBucket bucket,
        int index,
        double value,
        string sourceName,
        string sourceFullName,
        ContributionCategory category,
        string metricName)
    {
        if (Math.Abs(value) < 1e-12)
        {
            return;
        }

        _records.Add(new ContributionRecord(
            new ContributionKey(bucket, index),
            value,
            ContributionChannel.Buffs,
            category,
            new ContributionSource(sourceName, sourceFullName, Enums.ePowerType.Auto_, true, false, false, false),
            metricName,
            null,
            null,
            null,
            null,
            null));
    }

    public void AddChanceModifierDelta(
        string chanceTag,
        double value,
        IPower sourcePower,
        PlannerBucketPass pass,
        ContributionCategory category)
    {
        if (string.IsNullOrWhiteSpace(chanceTag) || Math.Abs(value) < 1e-12)
        {
            return;
        }

        var source = BuildSource(sourcePower);
        _records.Add(new ContributionRecord(
            null,
            value,
            pass == PlannerBucketPass.Enhancement ? ContributionChannel.Enhancements : ContributionChannel.Buffs,
            category,
            source,
            $"ChanceModifier[{chanceTag}]",
            Enums.eEffectType.GlobalChanceMod,
            null,
            null,
            null,
            null));
    }

    public CalculationContributionSnapshot ToSnapshot()
    {
        return _records.Count == 0
            ? CalculationContributionSnapshot.Empty
            : new CalculationContributionSnapshot(_records);
    }

    private static ContributionSource BuildSource(IPower sourcePower)
    {
        var friendlyName = string.IsNullOrWhiteSpace(sourcePower.DisplayName)
            ? sourcePower.FullName
            : sourcePower.DisplayName;
        if (sourcePower.GetPowerSet()?.SetType is Enums.ePowerSetType.Incarnate &&
            !string.IsNullOrWhiteSpace(sourcePower.SetName))
        {
            friendlyName = $"({sourcePower.SetName}) {friendlyName}";
        }

        var isSetBonusVirtual = string.Equals(sourcePower.FullName, "Mids.SetBonus.Virtual", StringComparison.OrdinalIgnoreCase);
        var isPvpResist = string.Equals(sourcePower.FullName, "Temporary_Powers.Temporary_Powers.PVP_Resist_Bonus", StringComparison.OrdinalIgnoreCase);
        return new ContributionSource(
            friendlyName,
            sourcePower.FullName ?? string.Empty,
            sourcePower.PowerType,
            true,
            isSetBonusVirtual,
            isPvpResist,
            sourcePower.GetPowerSet()?.SetType is Enums.ePowerSetType.Incarnate);
    }
}

internal static class CalculationSnapshotFactory
{
    public static BuildCalculationSnapshot CreateBuildSnapshot(
        PlannerCombatContext combatContext,
        ActorCalculationSnapshot playerActorSnapshot,
        int actorAggregationBuildCount,
        int reusedAssemblyPowerCount)
    {
        return new BuildCalculationSnapshot
        {
            CombatContext = combatContext ?? PlannerCombatContext.Default,
            PlayerActorSnapshot = playerActorSnapshot,
            ActorAggregationBuildCount = actorAggregationBuildCount,
            ReusedAssemblyPowerCount = reusedAssemblyPowerCount
        };
    }

    public static ActorCalculationSnapshot CreateActorSnapshot(
        CalculationActorKind kind,
        string className,
        Archetype? archetype,
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers,
        Enums.BuffsX selfEnhance,
        Enums.BuffsX selfBuffs,
        ActorTotalsSnapshot totals,
        Dictionary<string, float>? chanceModifierCatalog,
        CalculationContributionSnapshot? contributions,
        IReadOnlyList<PowerCalculationSnapshot>? powerSnapshots = null,
        ActorPowerAssemblyResult? actorAssembly = null)
    {
        var actorPowerSnapshots =
            powerSnapshots ?? CreateActorPowerSnapshots(mathPowers, buffedPowers);
        return new ActorCalculationSnapshot
        {
            Kind = kind,
            ClassName = className,
            Archetype = archetype,
            PowerSnapshots = Array.AsReadOnly(actorPowerSnapshots.ToArray()),
            SelfEnhanceBuckets = selfEnhance,
            SelfBuffBuckets = selfBuffs,
            Totals = totals,
            ChanceModifierCatalog = new System.Collections.ObjectModel.ReadOnlyDictionary<string, float>(
                chanceModifierCatalog == null
                    ? new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, float>(chanceModifierCatalog, StringComparer.OrdinalIgnoreCase)),
            Contributions = contributions ?? CalculationContributionSnapshot.Empty,
            SourceEligibility = actorAssembly == null
                ? new SourceEligibilityStageDiagnostics(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>())
                : SourceEligibilityStageDiagnostics.Capture(actorAssembly)
        };
    }

    public static Enums.BuffsX CloneBuckets(Enums.BuffsX source)
    {
        return new Enums.BuffsX
        {
            MaxEnd = source.MaxEnd,
            Effect = CloneArray(source.Effect),
            EffectAux = CloneArray(source.EffectAux),
            Mez = CloneArray(source.Mez),
            MezRes = CloneArray(source.MezRes),
            Damage = CloneArray(source.Damage),
            Defense = CloneArray(source.Defense),
            Resistance = CloneArray(source.Resistance),
            Elusivity = CloneArray(source.Elusivity),
            StatusProtection = CloneArray(source.StatusProtection),
            StatusResistance = CloneArray(source.StatusResistance),
            DebuffResistance = CloneArray(source.DebuffResistance),
            DefenseDebuffResistance = CloneArray(source.DefenseDebuffResistance)
        };
    }

    public static IReadOnlyList<PowerCalculationSnapshot> CreatePowerSnapshots(
        IReadOnlyList<IPower?> basePowers,
        IReadOnlyList<IPower?> assembledBasePowers,
        IReadOnlyList<IPower?> mathPowers,
        IReadOnlyList<IPower?> preBuffPowers,
        IReadOnlyList<IPower?> buffedPowers,
        CalculationContributionSnapshot? contributions = null,
        PlannerCombatContext? combatContext = null)
    {
        var count = new[] { basePowers.Count, assembledBasePowers.Count, mathPowers.Count, preBuffPowers.Count, buffedPowers.Count }.Max();
        var snapshots = new List<PowerCalculationSnapshot>(count);
        for (var index = 0; index < count; index++)
        {
            // The receipt already needs detached stage powers for deferred HUD
            // math. Store those same copies in the published row instead of
            // retaining mutable pipeline references or cloning twice here.
            var basePower = GetPower(basePowers, index);
            var assembledBasePower = GetPower(assembledBasePowers, index);
            var mathPower = GetPower(mathPowers, index);
            var preBuffPower = GetPower(preBuffPowers, index);
            var buffedPower = GetPower(buffedPowers, index);
            var stages = CapturePowerStages(
                basePower,
                assembledBasePower,
                mathPower,
                preBuffPower,
                buffedPower);
            snapshots.Add(new PowerCalculationSnapshot
            {
                HistoryIndex = index,
                BasePower = stages.BasePower,
                AssembledBasePower = stages.AssembledBasePower,
                MathPower = stages.MathPower,
                PreBuffPower = stages.PreBuffPower,
                BuffedPower = stages.BuffedPower,
                OutcomeReceiptFactory = () => PowerOutcomeReceiptBuilder.Build(
                    stages.BasePower,
                    stages.AssembledBasePower,
                    stages.MathPower,
                    stages.PreBuffPower,
                    stages.BuffedPower,
                    contributions,
                    combatContext)
            });
        }

        return snapshots.AsReadOnly();
    }

    public static IReadOnlyList<PowerCalculationSnapshot> CreateActorPowerSnapshots(
        IReadOnlyList<IPower> mathPowers,
        IReadOnlyList<IPower> buffedPowers)
    {
        return CreatePowerSnapshots(
            Array.Empty<IPower?>(),
            Array.Empty<IPower?>(),
            mathPowers.Cast<IPower?>().ToArray(),
            mathPowers.Cast<IPower?>().ToArray(),
            buffedPowers.Cast<IPower?>().ToArray());
    }

    public static Func<PowerOutcomeReceipt> CaptureOutcomeReceiptFactory(
        IPower? basePower,
        IPower? assembledBasePower,
        IPower? mathPower,
        IPower? preBuffPower,
        IPower? buffedPower,
        CalculationContributionSnapshot? contributions,
        PlannerCombatContext? combatContext)
    {
        var stages = CapturePowerStages(
            basePower,
            assembledBasePower,
            mathPower,
            preBuffPower,
            buffedPower);
        return () => PowerOutcomeReceiptBuilder.Build(
            stages.BasePower,
            stages.AssembledBasePower,
            stages.MathPower,
            stages.PreBuffPower,
            stages.BuffedPower,
            contributions,
            combatContext);
    }

    private static (IPower? BasePower, IPower? AssembledBasePower, IPower? MathPower,
        IPower? PreBuffPower, IPower? BuffedPower) CapturePowerStages(
        IPower? basePower,
        IPower? assembledBasePower,
        IPower? mathPower,
        IPower? preBuffPower,
        IPower? buffedPower)
    {
        var copies = new Dictionary<IPower, IPower>(ReferenceEqualityComparer.Instance);
        IPower? Copy(IPower? source)
        {
            if (source == null)
                return null;
            if (!copies.TryGetValue(source, out var clone))
            {
                clone = new Power(source);
                copies.Add(source, clone);
            }

            return clone;
        }

        return (Copy(basePower), Copy(assembledBasePower), Copy(mathPower),
            Copy(preBuffPower), Copy(buffedPower));
    }

    private static IPower? GetPower(IReadOnlyList<IPower?> powers, int index)
    {
        if (index < 0 || index >= powers.Count || powers[index] == null)
        {
            return null;
        }

        return powers[index];
    }

    private static float[] CloneArray(float[] source)
    {
        return source == null ? Array.Empty<float>() : (float[])source.Clone();
    }
}

internal static class ContributionCategoryResolver
{
    public static ContributionCategory Resolve(IPower sourcePower, PlannerBucketPass pass)
    {
        if (string.Equals(sourcePower.FullName, "Mids.SetBonus.Virtual", StringComparison.OrdinalIgnoreCase))
        {
            return ContributionCategory.SetBonus;
        }

        if (sourcePower.Effects.Any(effect => effect.IsFromProc))
        {
            return ContributionCategory.Proc;
        }

        if (sourcePower.Effects.Any(effect => effect.HasResolvedEffectKind(PlannerResolvedEffectKind.PseudoPetChild) ||
                                              effect.PseudoPetRecurrence is { IsValid: true }))
        {
            return ContributionCategory.PseudoPetFlattened;
        }

        if (sourcePower.Effects.Any(effect => effect.HasResolvedEffectKind(PlannerResolvedEffectKind.GrantChild)))
        {
            return ContributionCategory.GrantChild;
        }

        if (sourcePower.Effects.Any(effect => effect.HasResolvedEffectKind(PlannerResolvedEffectKind.ExecuteChild)))
        {
            return ContributionCategory.ExecuteChild;
        }

        if (sourcePower.Effects.Any(effect => effect.HasResolvedEffectKind(PlannerResolvedEffectKind.DeliveryChild)))
        {
            return ContributionCategory.DeliveryChild;
        }

        return pass == PlannerBucketPass.Enhancement
            ? ContributionCategory.Enhancement
            : ContributionCategory.SelfBuff;
    }
}

internal static class ContributionCapture
{
    public static void AccumulateBuckets(
        PlannerRulesets.IPlannerRuleset ruleset,
        IPower power,
        ref Enums.BuffsX buckets,
        PlannerBucketPass pass,
        PlannerContributionCollector collector)
    {
        var before = CalculationSnapshotFactory.CloneBuckets(buckets);
        ruleset.AccumulateBuckets(power, ref buckets, pass);
        RecordDelta(before, buckets, power, pass, collector);
    }

    public static void RecordChanceModifierContributions(
        IPower power,
        PlannerBucketPass pass,
        PlannerContributionCollector collector,
        bool requireActive = true)
    {
        if (power == null)
        {
            return;
        }

        var category = ContributionCategoryResolver.Resolve(power, pass);
        var modifiers = requireActive
            ? ChanceModifierCatalogBuilder.EnumerateActiveChanceModifiers(power)
            : ChanceModifierCatalogBuilder.EnumerateIncludedChanceModifiers(power);
        foreach (var (tag, magnitude) in modifiers)
        {
            collector.AddChanceModifierDelta(tag, magnitude, power, pass, category);
        }
    }

    public static CalculationContributionSnapshot CreateCapAdjustmentSnapshot(ActorTotalsSnapshot totals)
    {
        var collector = new PlannerContributionCollector();
        var uncapped = totals.Totals;
        var capped = totals.TotalsCapped;
        collector.AddCapAdjustment("Damage Buff", capped.BuffDam - uncapped.BuffDam);
        collector.AddCapAdjustment("Recharge Buff", capped.BuffHaste - uncapped.BuffHaste);
        collector.AddCapAdjustment("Hit Points", capped.HPMax - uncapped.HPMax);
        collector.AddCapAdjustment("Absorb", capped.Absorb - uncapped.Absorb);
        collector.AddCapAdjustment("Regeneration", capped.HPRegen - uncapped.HPRegen);
        collector.AddCapAdjustment("Recovery", capped.EndRec - uncapped.EndRec);
        collector.AddCapAdjustment("Perception", capped.Perception - uncapped.Perception);
        collector.AddCapAdjustment("Run Speed", capped.RunSpd - uncapped.RunSpd);
        collector.AddCapAdjustment("Jump Speed", capped.JumpSpd - uncapped.JumpSpd);
        collector.AddCapAdjustment("Fly Speed", capped.FlySpd - uncapped.FlySpd);
        collector.AddCapAdjustment("Jump Height", capped.JumpHeight - uncapped.JumpHeight);

        for (var index = 0; index < uncapped.Res.Length; index++)
        {
            collector.AddCapAdjustment($"Resistance[{(Enums.eDamage)index}]", capped.Res[index] - uncapped.Res[index]);
        }

        return collector.ToSnapshot();
    }

    private static void RecordDelta(
        Enums.BuffsX before,
        Enums.BuffsX after,
        IPower power,
        PlannerBucketPass pass,
        PlannerContributionCollector collector)
    {
        var category = ContributionCategoryResolver.Resolve(power, pass);
        RecordArrayDelta(before.Effect, after.Effect, ContributionBucket.Effect, "Effect", power, pass, category, collector);
        RecordArrayDelta(before.EffectAux, after.EffectAux, ContributionBucket.EffectAux, "EffectAux", power, pass, category, collector);
        RecordArrayDelta(before.Damage, after.Damage, ContributionBucket.Damage, "Damage", power, pass, category, collector);
        RecordArrayDelta(before.Defense, after.Defense, ContributionBucket.Defense, "Defense", power, pass, category, collector);
        RecordArrayDelta(before.Resistance, after.Resistance, ContributionBucket.Resistance, "Resistance", power, pass, category, collector);
        RecordArrayDelta(before.Elusivity, after.Elusivity, ContributionBucket.Elusivity, "Elusivity", power, pass, category, collector);
        RecordArrayDelta(before.Mez, after.Mez, ContributionBucket.Mez, "Mez", power, pass, category, collector);
        RecordArrayDelta(before.MezRes, after.MezRes, ContributionBucket.MezRes, "MezRes", power, pass, category, collector);
        RecordArrayDelta(before.StatusProtection, after.StatusProtection, ContributionBucket.StatusProtection, "StatusProtection", power, pass, category, collector);
        RecordArrayDelta(before.StatusResistance, after.StatusResistance, ContributionBucket.StatusResistance, "StatusResistance", power, pass, category, collector);
        RecordArrayDelta(before.DebuffResistance, after.DebuffResistance, ContributionBucket.DebuffResistance, "DebuffResistance", power, pass, category, collector);
        RecordArrayDelta(before.DefenseDebuffResistance, after.DefenseDebuffResistance, ContributionBucket.DefenseDebuffResistance, "DefenseDebuffResistance", power, pass, category, collector);

        var maxEndDelta = after.MaxEnd - before.MaxEnd;
        if (Math.Abs(maxEndDelta) > float.Epsilon)
        {
            collector.AddBucketDelta(ContributionBucket.MaxEnd, 0, maxEndDelta, power, pass, category, "MaxEnd");
        }
    }

    private static void RecordArrayDelta(
        IReadOnlyList<float> before,
        IReadOnlyList<float> after,
        ContributionBucket bucket,
        string metricPrefix,
        IPower power,
        PlannerBucketPass pass,
        ContributionCategory category,
        PlannerContributionCollector collector)
    {
        var count = Math.Min(before.Count, after.Count);
        for (var index = 0; index < count; index++)
        {
            var delta = after[index] - before[index];
            if (Math.Abs(delta) <= float.Epsilon)
            {
                continue;
            }

            collector.AddBucketDelta(bucket, index, delta, power, pass, category, $"{metricPrefix}[{index}]");
        }
    }
}
