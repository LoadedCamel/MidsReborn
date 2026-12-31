using System.Globalization;
using System.Text.RegularExpressions;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

internal sealed class PowerCalculator
{
    private readonly Build _currentBuild;
    private readonly Archetype? _archetype;
    private readonly PlannerBuildRecipientContext? _recipient;
    private readonly IReadOnlyList<IPower> _recipientExternalPowers;
    private readonly bool _hasRecipientExternalPowerOverride;
    private readonly CalculationInputSnapshot? _calculationInput;
    private readonly PlannerPowerAssemblyCache? _previousAssemblyCache;
    private bool[]? _assemblyReuseMap;
    private PlannerPowerAssemblyCache? _currentAssemblyCache;
    private CalculationContributionSnapshot _enhancementContributions = CalculationContributionSnapshot.Empty;
    private bool _hasEnhancementBuckets;
    private Dictionary<string, float> _chanceModifierCatalog = new(StringComparer.OrdinalIgnoreCase);
    private bool _sourceAttributeRecalculation;

    private struct FxIdShort
    {
        public Enums.eEffectType EffectType;
        public Enums.eMez MezType;
        public Enums.eEffectType ETModifies;
    }

    public PowerCalculator(
        Build currentBuild,
        Archetype? archetype,
        PlannerBuildRecipientContext? recipient = null,
        IReadOnlyList<IPower>? recipientExternalPowers = null,
        CalculationInputSnapshot? calculationInput = null,
        PlannerPowerAssemblyCache? previousAssemblyCache = null)
    {
        _currentBuild = currentBuild;
        _archetype = archetype;
        _recipient = recipient;
        _recipientExternalPowers = recipientExternalPowers ?? Array.Empty<IPower>();
        _hasRecipientExternalPowerOverride = recipientExternalPowers != null;
        _calculationInput = calculationInput;
        _previousAssemblyCache = previousAssemblyCache;
        Result = new PowerCalculationResult();
    }

    public PowerCalculationResult Result { get; }

    public void ExecuteAssemblyPhase()
    {
        _currentAssemblyCache = null;
        Result.SelfBuffBuckets.Reset();
        Result.SelfEnhanceBuckets.Reset();
        Result.ActorAssembly = null;
        _enhancementContributions = CalculationContributionSnapshot.Empty;
        _hasEnhancementBuckets = false;
        _chanceModifierCatalog = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        Result.CombatContext = PlannerCombatContext.Default;
        Result.BasePowers = new IPower?[_currentBuild.Powers.Count];
        Result.AssembledBasePowers = new IPower?[_currentBuild.Powers.Count];
        Result.BuffedPowers = new IPower?[_currentBuild.Powers.Count];
        Result.MathPowers = new IPower?[_currentBuild.Powers.Count];
        Result.PreBuffPowers = new IPower?[_currentBuild.Powers.Count];
        _assemblyReuseMap = _recipient == null && !_sourceAttributeRecalculation &&
                            _previousAssemblyCache != null &&
                            _calculationInput != null && !HasRecastOverlapInput()
            ? PlannerPowerAssemblyCache.CreateReuseMap(
                _previousAssemblyCache,
                _calculationInput,
                _currentBuild.Powers.Count)
            : null;
        if (!_sourceAttributeRecalculation)
        {
            Result.ReusedAssemblyPowerCount = _assemblyReuseMap?.Count(reuse => reuse) ?? 0;
        }
        GBPA_Pass0_InitializePowerArray();
        if (_recipient == null && _calculationInput != null && !_sourceAttributeRecalculation)
        {
            _currentAssemblyCache = new PlannerPowerAssemblyCache(
                _calculationInput,
                Result.BasePowers.ToArray(),
                Result.AssembledBasePowers.ToArray());
            Result.PowerAssemblyCache = _currentAssemblyCache;
        }

        if (_recipient == null)
        {
            _chanceModifierCatalog = BuildChanceModifierCatalog(
                CreateActorAggregationContext(buildChanceModifierCatalog: true));
        }

        Result.CalculationSnapshot = null;
    }

    public void ExecuteEnhancementBucketPhase()
    {
        var context = CreateActorAggregationContext(buildChanceModifierCatalog: false);
        var enhancementAssembly = ActorPowerAssembly.BuildEnhancementBuckets(context);
        Result.SelfEnhanceBuckets = enhancementAssembly.Buckets;
        _enhancementContributions = enhancementAssembly.Contributions;
        _hasEnhancementBuckets = true;
        Result.CalculationSnapshot = null;
    }

    public void ExecutePerPowerEnhancementMathPhase()
    {
        Parallel.For(0, Result.MathPowers.Length, hIDX =>
        {
            if (Result.MathPowers[hIDX] == null)
            {
                return;
            }

            // Preserve the assembly-stage template retained by the revision cache.
            // The enhancement passes below mutate the power in place.
            if (_currentAssemblyCache != null)
            {
                if (Result.BuffedPowers[hIDX] == null)
                {
                    Result.BuffedPowers[hIDX] = new Power(Result.MathPowers[hIDX]!);
                    Result.BuffedPowers[hIDX]!.SetMathMag();
                }

                Result.MathPowers[hIDX] = new Power(Result.MathPowers[hIDX]!);
            }

            GBPA_Pass1_EnhancePreED(ref Result.MathPowers[hIDX], hIDX);
            PowerMath.ApplyEnhancementDiversification(Result.MathPowers[hIDX]!);
            GBPA_Pass3_EnhancePostED(ref Result.MathPowers[hIDX], hIDX);
            GBPA_Pass4_Add(ref Result.MathPowers[hIDX]);
            GBPA_Pass5_MultiplyPreBuff(ref Result.MathPowers[hIDX], ref Result.BuffedPowers[hIDX]);
        });

        for (var index = 0; index < Result.MathPowers.Length; index++)
        {
            RemoveExactDuplicateAbsorbedEffects(ref Result.MathPowers[index]);
            RemoveExactDuplicateAbsorbedEffects(ref Result.BuffedPowers[index]);
            Result.PreBuffPowers[index] = Result.BuffedPowers[index] == null ? null : new Power(Result.BuffedPowers[index]);
        }

        Result.CalculationSnapshot = null;
    }

    public void ExecuteSelfBuffBucketPhase()
    {
        Result.ActorAssembly = BuildActorAggregation(CreateActorAggregationContext(buildChanceModifierCatalog: false)).ActorAssembly;
        RecalculateSourceMaxHitPointExpressions();
        Result.SelfBuffBuckets = Result.ActorAssembly.SelfBuffBuckets;
        Result.CombatContext = DatabaseAPI.GetPlannerRuleset()
            .ResolveStaticCombatContext(MidsContext.Config);
        Result.CalculationSnapshot = null;
    }

    private bool HasRecastOverlapInput() => _currentBuild.Powers.Any(entry =>
        PowerEntry.TryGetRecastOverlapInput(entry?.Power, out _, out _, out _, out _));

    private void RecalculateSourceMaxHitPointExpressions()
    {
        if (_recipient != null ||
            Result.ActorAssembly == null ||
            !HasSourceMaxHitPointExpression())
        {
            return;
        }

        var provisionalTotals = ActorPowerAssembly.CalculateTotals(
            Result.ActorAssembly,
            applyPvpDiminishingReturns: true);
        var sourceMaxHitPoints = provisionalTotals.Totals.HPMax;
        if (sourceMaxHitPoints <= float.Epsilon)
        {
            return;
        }

        var previousOverride = Expressions.SourceMaxHitPointsOverride;
        try
        {
            Expressions.SourceMaxHitPointsOverride = sourceMaxHitPoints;
            _sourceAttributeRecalculation = true;
            ExecuteAssemblyPhase();
            ExecuteEnhancementBucketPhase();
            ExecutePerPowerEnhancementMathPhase();
            Result.ActorAssembly = BuildActorAggregation(
                CreateActorAggregationContext(buildChanceModifierCatalog: false)).ActorAssembly;
        }
        finally
        {
            _sourceAttributeRecalculation = false;
            Expressions.SourceMaxHitPointsOverride = previousOverride;
        }
    }

    private bool HasSourceMaxHitPointExpression()
    {
        const string token = "source>Max.kHitPoints";
        return Result.MathPowers
            .OfType<IPower>()
            .SelectMany(power => power.Effects)
            .Any(effect =>
                effect.Expressions.Magnitude.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                effect.Expressions.Duration.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                effect.Expressions.Probability.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    public void ExecutePostBuffMultiplyPhase()
    {
        Parallel.For(0, Result.MathPowers.Length, index =>
        {
            if (Result.MathPowers[index] != null)
            {
                GBPA_Pass6_MultiplyPostBuff(ref Result.MathPowers[index], ref Result.BuffedPowers[index]);
            }
        });

        for (var index = 0; index < Result.BuffedPowers.Length; index++)
        {
            // Keep intrinsic math in Result.MathPowers. The three presentation stages
            // below are target-context projections of the server-authored effect
            // flags and are each adjusted exactly once after build strength math.
            if (Result.AssembledBasePowers[index] != null)
                PowerMath.ApplyCombatModifiers(Result.AssembledBasePowers[index]!, Result.CombatContext);
            if (Result.PreBuffPowers[index] != null)
                PowerMath.ApplyCombatModifiers(Result.PreBuffPowers[index]!, Result.CombatContext);
            if (Result.BuffedPowers[index] != null)
                PowerMath.ApplyCombatModifiers(Result.BuffedPowers[index]!, Result.CombatContext);

            RemoveExactDuplicateAbsorbedEffects(ref Result.BuffedPowers[index]);
            var power = Result.BuffedPowers[index];
            var metadataPower = index < _currentBuild.Powers.Count
                ? _currentBuild.Powers[index]?.Power ?? power
                : power;
            if (power == null || _recipient != null) continue;
            var entry = index < _currentBuild.Powers.Count ? _currentBuild.Powers[index] : null;
            var baseRechargeAdjustment = 0f;
            if (PowerEntry.TryGetAdaptiveRechargeInput(metadataPower, out var inputKey, out _,
                    out var minimum, out var maximum, out var defaultValue, out var secondsPerFoe))
            {
                var declaredCount = Math.Clamp(
                    entry!.PlannerInputs.GetValueOrDefault(inputKey, defaultValue),
                    minimum, maximum);
                baseRechargeAdjustment += declaredCount * secondsPerFoe;
            }

            if (PowerEntry.TryGetSharedStackRecharge(metadataPower, out var stackPowerName,
                    out var maximumConsumed, out var secondsPerStack))
            {
                var evaluation = BuildEvaluationScope.Current;
                var stacks = evaluation != null && ReferenceEquals(evaluation.Build, _currentBuild)
                    ? evaluation.Conditions.GetStacks(stackPowerName)
                    : BuildConditionSnapshot.Create(_currentBuild).GetStacks(stackPowerName);
                baseRechargeAdjustment -= Math.Min(maximumConsumed, stacks) * secondsPerStack;
            }

            var hasSetTimer = PowerEntry.TryGetSetRechargeOnHitInput(metadataPower, out var hitInputKey,
                    out var hitMinimum, out var hitMaximum, out var hitDefault, out var secondsOnHit) &&
                Math.Clamp(entry!.PlannerInputs.GetValueOrDefault(hitInputKey, hitDefault),
                    hitMinimum, hitMaximum) > 0;

            if ((Math.Abs(baseRechargeAdjustment) > float.Epsilon || hasSetTimer) &&
                power is Power { ProcRechargeDuration: null } calculatedPower)
            {
                // Preserve the activation-time basis even when this unusual
                // power did not pass through ordinary recharge strength math.
                calculatedPower.ProcRechargeDuration = PowerMath.ResolveProcRechargeDuration(power);
            }

            if (Math.Abs(baseRechargeAdjustment) > float.Epsilon)
            {
                var baseRecharge = Result.AssembledBasePowers[index]?.RechargeTime ?? 0f;
                if (!float.IsFinite(baseRecharge) || baseRecharge <= 0f)
                    throw new InvalidDataException($"Invalid base recharge for '{metadataPower.FullName}'.");
                // Recharge_Power/AdjustTimer changes the power's base timer.
                // Preserve the already evaluated local and global recharge rate,
                // but apply it to the adjusted base on this calculated power.
                power.RechargeTime *= Math.Max(0f, baseRecharge + baseRechargeAdjustment) / baseRecharge;
            }

            if (hasSetTimer)
            {
                // SetTimer is a separate source operation; do not treat its
                // absolute post-hit timer as an AdjustTimer base offset.
                power.RechargeTime += secondsOnHit;
            }

            // Per-recipient endurance drains are source-authored absolute effects,
            // not enhancement strength on the toggle's ordinary activation cost.
            // Add them after all endurance-discount math so an Endurance Reduction
            // enhancement cannot discount the one-point drain caused by each foe.
            PowerEntry.ApplyPlannerAdditionalEnduranceCost(power, entry);
        }

        Result.CalculationSnapshot = null;
    }

    public void ExecuteFinalizationPhase()
    {
        if (_recipient != null)
        {
            return;
        }

        var finalContext = CreateActorAggregationContext(buildChanceModifierCatalog: true);
        var aggregation = Result.ActorAssembly == null
            ? BuildActorAggregation(finalContext, finalize: true)
            : PlannerActorAggregationPhase.Finalize(finalContext, Result.ActorAssembly);
        Result.ActorAssembly = aggregation.ActorAssembly;
        Result.SelfEnhanceBuckets = aggregation.FinalSelfEnhanceBuckets;
        Result.SelfBuffBuckets = aggregation.FinalSelfBuffBuckets;
        _chanceModifierCatalog = BuildChanceModifierCatalog(finalContext);
        Result.CalculationSnapshot = null;

        var powerSnapshots = CalculationSnapshotFactory.CreatePowerSnapshots(
            Result.BasePowers,
            Result.AssembledBasePowers,
            Result.MathPowers,
            Result.PreBuffPowers,
            Result.BuffedPowers,
            aggregation.Contributions,
            Result.CombatContext);
        var totalsSnapshot = aggregation.Totals!;
        var actorSnapshot = CalculationSnapshotFactory.CreateActorSnapshot(
            CalculationActorKind.Player,
            _archetype?.ClassName ?? DatabaseAPI.ResolveClassName(_archetype),
            _archetype,
            Result.MathPowers.OfType<IPower>().ToArray(),
            Result.BuffedPowers.OfType<IPower>().ToArray(),
            Result.SelfEnhanceBuckets,
            Result.SelfBuffBuckets,
            totalsSnapshot,
            _chanceModifierCatalog,
            aggregation.Contributions,
            powerSnapshots,
            aggregation.ActorAssembly);

        Result.CalculationSnapshot = CalculationSnapshotFactory.CreateBuildSnapshot(
            Result.CombatContext,
            actorSnapshot,
            Result.ActorAggregationBuildCount,
            Result.ReusedAssemblyPowerCount);
    }

    public IPower? AssemblePowerEntry(int nIDPower, int hIDX, int stackingOverride = -1)
    {
        return GBPA_SubPass0_AssemblePowerEntry(nIDPower, hIDX, stackingOverride);
    }

    private bool GBPA_Pass0_InitializePowerArray()
    {
        var plannerRuleset = DatabaseAPI.GetPlannerRuleset();
        Parallel.For(0, _currentBuild.Powers.Count, hIDX =>
        {
            var powerEntry = _currentBuild.Powers[hIDX];
            if (powerEntry == null || powerEntry.NIDPower <= -1)
            {
                return;
            }

            if (_assemblyReuseMap?.ElementAtOrDefault(hIDX) == true &&
                _previousAssemblyCache != null)
            {
                Result.BasePowers[hIDX] = ClonePower(_previousAssemblyCache.BasePowers[hIDX]);
                Result.AssembledBasePowers[hIDX] = ClonePower(_previousAssemblyCache.AssembledBasePowers[hIDX]);
                Result.MathPowers[hIDX] = ClonePower(_previousAssemblyCache.AssembledBasePowers[hIDX]);
                return;
            }

            var definition = DatabaseAPI.Database.Power[powerEntry.NIDPower];
            Result.BasePowers[hIDX] = new Power(definition)
            {
                Active = powerEntry.Active,
                Stacks = powerEntry.GetPlannerStackCount()
            };
            if (_recipient != null && Result.BasePowers[hIDX] is Power basePower)
            {
                basePower.OmniDisplayClassName = _recipient.ClassName;
            }

            var assembledPower = GBPA_SubPass0_AssemblePowerEntry(powerEntry.NIDPower, hIDX);
            if (_recipient != null && assembledPower != null)
            {
                assembledPower = OmniPowerRouting.CreatePlannerPower(
                    assembledPower,
                    _recipient,
                    hIDX == _recipient.ActorSourceHistoryIndex);
            }
            else if (assembledPower != null)
            {
                var targets = TargetingExtensions.ResolveCohorts(assembledPower.EntitiesAffected, assembledPower.EntitiesAutoHit);
                if (!targets.HitsFoes() && (targets.HitsCaster() || targets.HitsFriends() || targets.HitsPets()))
                {
                    var player = OmniPowerRouting.CreatePlayerRecipient();
                    var casterOnly = targets.HitsCaster() && !targets.HitsFriends() && !targets.HitsPets();
                    foreach (var effect in assembledPower.Effects.OfType<Effect>())
                    {
                        // A slotted AnyAffected enhancement in a caster-only host receives the
                        // host's recipient. Deferred power payloads (e.g. global on-hit effects)
                        // retain their own targets; the enclosing power alone is not ownership.
                        if (casterOnly && effect.isEnhancementEffect && effect.ToWho == Enums.eToWho.Target)
                            effect.ToWho = Enums.eToWho.Self;
                        if (effect.ToWho != Enums.eToWho.Self) continue;
                        effect.ScenarioRecipient = player.Kind;
                        effect.ScenarioRecipientContext = player;
                    }
                }
            }

            Result.AssembledBasePowers[hIDX] = assembledPower == null ? null : new Power(assembledPower);
            Result.MathPowers[hIDX] = assembledPower == null ? null : new Power(assembledPower);
        });

        if (plannerRuleset.AllowLegacyCrossPowerIncarnatePasses)
        {
            for (var index1 = 0; index1 < _currentBuild.Powers.Count; index1++)
            {
                if (_currentBuild.Powers[index1] == null ||
                    _currentBuild.Powers[index1]?.NIDPower <= -1)
                {
                    continue;
                }

                for (var index2 = 0; index2 < _currentBuild.Powers.Count; index2++)
                {
                    if (index1 == index2 || !IsStaticAggregationSourcePowerEntry(index2, allowGlobalBoost: true))
                    {
                        continue;
                    }

                    var effectType = Enums.eEffectType.GrantPower;
                    GBPA_ApplyIncarnateEnhancements(ref Result.MathPowers[index1], -1, Result.MathPowers[index2], false, ref effectType);
                }
            }
        }

        Parallel.For(0, _currentBuild.Powers.Count, hIDX =>
        {
            if (_currentBuild.Powers[hIDX] == null || _currentBuild.Powers[hIDX].NIDPower <= -1 || Result.MathPowers[hIDX] == null)
            {
                return;
            }

            GBPA_MultiplyVariable(ref Result.MathPowers[hIDX], hIDX);
            Result.BuffedPowers[hIDX] = new Power(Result.MathPowers[hIDX]);
            Result.BuffedPowers[hIDX]?.SetMathMag();
        });

        if (!plannerRuleset.AllowLegacyCrossPowerIncarnatePasses && plannerRuleset.UsesCanonicalPlannerMath)
        {
            GBPA_ApplyCanonicalCrossPowerGlobalBoostEffects();
        }

        return true;
    }

    private static IPower? ClonePower(IPower? power) => power == null ? null : new Power(power);

    private IPower? GBPA_SubPass0_AssemblePowerEntry(int nIDPower, int hIDX, int stackingOverride = -1)
    {
        if (nIDPower < 0)
        {
            return null;
        }

        IPower power = new Power(DatabaseAPI.Database.Power[nIDPower]);
        if (hIDX >= 0 && hIDX < _currentBuild.Powers.Count && _currentBuild.Powers[hIDX] != null)
        {
            power.Active = _currentBuild.Powers[hIDX]!.Active;
        }

        if (stackingOverride > -1)
        {
            power.Stacks = stackingOverride;
        }
        else if (hIDX >= 0 && hIDX < _currentBuild.Powers.Count && _currentBuild.Powers[hIDX] != null)
        {
            power.Stacks = _currentBuild.Powers[hIDX]!.GetPlannerStackCount();
        }

        return DatabaseAPI.GetPlannerRuleset().UsesCanonicalPlannerMath
            ? AssemblePlannerEffectivePowerEntryOmni(power, hIDX, stackingOverride)
            : AssemblePlannerEffectivePowerEntryLegacy(power, hIDX, stackingOverride);
    }

    private IPower AssemblePlannerEffectivePowerEntryLegacy(IPower power, int hIDX, int stackingOverride)
    {
        power = ApplyRedirectForCurrentBuild(power);
        GBPA_AddEnhFX(ref power, hIDX);
        power = ResolveAssemblyEffects(power, hIDX, stackingOverride,
            allowPseudoPetAbsorption: true,
            allowGrantExpansion: true,
            allowExecuteExpansion: true);
        PowerEntry.ApplyPlannerScenarioMetadata(power, EntryAt(hIDX), _currentBuild);
        PlannerPowerAssembly.AddSubPowerEffects(_currentBuild, ref power, hIDX);

        return power;
    }

    private IPower AssemblePlannerEffectivePowerEntryOmni(IPower power, int hIDX, int stackingOverride)
    {
        if (_recipient == null)
        {
            power = OmniPowerRouting.IncludePlayerActivationEffects(power);
        }

        var plannerRuleset = DatabaseAPI.GetPlannerRuleset();
        if (plannerRuleset.AllowRedirectSelectionInAssembly)
        {
            power = ApplyRedirectForCurrentBuild(power);
            power.AppliedPowersOverride = true;
        }

        GBPA_AddEnhFX(ref power, hIDX);
        if (_recipient == null)
            PowerEntry.PrepareDeclaredSelfGrant(power, EntryAt(hIDX));
        power = ResolveAssemblyEffects(power, hIDX, stackingOverride,
            plannerRuleset.AllowPseudoPetAbsorptionInAssembly,
            plannerRuleset.AllowGrantPowerExpansionInAssembly,
            plannerRuleset.AllowExecutePowerExpansionInAssembly);
        PowerEntry.ApplyPlannerScenarioMetadata(power, EntryAt(hIDX), _currentBuild);

        if (plannerRuleset.AllowSubPowerEffectsInAssembly)
        {
            PlannerPowerAssembly.AddSubPowerEffects(_currentBuild, ref power, hIDX);
        }

        return power;
    }

    private PowerEntry? EntryAt(int historyIndex) => historyIndex >= 0 && historyIndex < _currentBuild.Powers.Count
        ? _currentBuild.Powers[historyIndex]
        : null;

    private IPower ApplyRedirectForCurrentBuild(IPower power) =>
        PlannerEffectResolver.ApplyRedirect(power, context: new PlannerEffectResolutionContext(useRulesetDefaults: false)
        {
            // Picker previews and actor calculations both belong to this calculator's
            // build, which can differ from the character currently selected in the UI.
            ActiveBuild = _currentBuild,
            CombatContext = _currentBuild.CombatContextState.CombatContextSettings
        });

    private IPower ResolveAssemblyEffects(
        IPower power,
        int historyIndex,
        int stackingOverride,
        bool allowPseudoPetAbsorption,
        bool allowGrantExpansion,
        bool allowExecuteExpansion)
    {
        return PlannerEffectResolver.ResolvePower(power, new PlannerEffectResolutionContext(useRulesetDefaults: false)
        {
            HistoryIndex = historyIndex,
            StackingOverride = stackingOverride,
            ApplyRedirects = false,
            AbsorbPetEffects = allowPseudoPetAbsorption,
            ExpandGrantPowers = allowGrantExpansion,
            ExpandExecutePowers = allowExecuteExpansion,
            IncludeTrace = false,
            MaxExpansionDepth = PlannerEffectResolutionContext.DefaultMaxExpansionDepth,
            ActiveBuild = _currentBuild,
            CombatContext = _currentBuild.CombatContextState.CombatContextSettings
        }).ResolvedPower;
    }

    private void GBPA_AddEnhFX(ref IPower? power, int index)
    {
        PlannerPowerAssembly.AddEnhancementEffects(_currentBuild, ref power, index);
    }

    private static void AddClonedEffectToList(ICollection<IEffect> effectsList, IEffect enhancementEffect, bool isProc, bool isEnhancementEffect = true)
    {
        if (enhancementEffect.Clone() is not IEffect clonedEffect)
        {
            return;
        }

        clonedEffect.isEnhancementEffect = isEnhancementEffect;
        clonedEffect.IgnoreScaling = isProc;
        clonedEffect.ToWho = enhancementEffect.ToWho;
        clonedEffect.Absorbed_Effect = true;
        clonedEffect.Ticks = enhancementEffect.Ticks;
        clonedEffect.Buffable = false;
        effectsList.Add(clonedEffect);
    }

    private static void HandleDefaultIncarnateEnh(ref IPower powerMath, IPower sourcePower, IEffect effect, IEffect[] buffedPowerEffects)
    {
        foreach (var targetEffect in powerMath.Effects)
        {
            if (!GlobalBoostPlannerSemantics.MatchesTargetEffect(powerMath, targetEffect, sourcePower, effect))
            {
                continue;
            }

            var duration = 0f;
            var mag = 0f;
            if (targetEffect.EffectType is Enums.eEffectType.Resistance or Enums.eEffectType.Damage &&
                effect.EffectType == Enums.eEffectType.DamageBuff)
            {
                if (targetEffect.DamageType == effect.DamageType)
                {
                    targetEffect.Math_Mag += effect.Mag;
                }
            }
            else if (targetEffect.EffectType == effect.ETModifies)
            {
                switch (effect.ETModifies)
                {
                    case Enums.eEffectType.Damage:
                        if (targetEffect.DamageType == effect.DamageType)
                        {
                            targetEffect.Math_Mag += effect.Mag;
                        }

                        mag = 0;
                        break;

                    case Enums.eEffectType.Defense:
                        if (targetEffect.DamageType == effect.DamageType)
                        {
                            targetEffect.Math_Mag += effect.Mag;
                        }

                        mag = 0;
                        break;

                    case Enums.eEffectType.Mez:
                        if (effect.MezType == targetEffect.MezType)
                        {
                            for (var mezIndex = 0; mezIndex < Enum.GetValues<Enums.eMez>().Length; mezIndex++)
                            {
                                if (targetEffect.AttribType == Enums.eAttribType.Duration)
                                {
                                    if (targetEffect.MezType == (Enums.eMez)mezIndex)
                                    {
                                        targetEffect.Math_Duration += effect.Mag;
                                    }

                                    duration = 0;
                                    mag = 0;
                                }
                                else if (targetEffect.MezType == (Enums.eMez)mezIndex)
                                {
                                    targetEffect.Math_Mag += effect.Mag;
                                    mag = 0;
                                }
                            }
                        }

                        break;

                    default:
                        if (targetEffect is
                            {
                                EffectType: Enums.eEffectType.Enhancement,
                                ETModifies: Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedJumping or Enums.eEffectType.JumpHeight or Enums.eEffectType.SpeedFlying
                            } ||
                            targetEffect.EffectType is Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedJumping or Enums.eEffectType.JumpHeight or Enums.eEffectType.SpeedFlying)
                        {
                            mag = effect.Mag;
                            break;
                        }

                        mag = effect.Mag;
                        break;
                }

                targetEffect.Math_Mag += mag;
                targetEffect.Math_Duration += duration;
            }
        }
    }

    private static void HandleGrantPowerIncarnate(ref IPower powerMath, IEffect effect, IReadOnlyList<IPower?> buffedPowers, int effectIndex, Archetype? archetype, int hIDX)
    {
        var originalLength = powerMath.Effects.Length;
        powerMath.AbsorbEffects(DatabaseAPI.Database.Power[effect.nSummon], effect.Duration, 0, archetype, 1, true, effectIndex);
        StampAbsorbedCrossPowerEffects(powerMath, originalLength);
        for (var index = originalLength; index < powerMath.Effects.Length; index++)
        {
            var fx = powerMath.Effects[index];
            fx.ToWho = Enums.eToWho.Target;
            fx.Absorbed_Effect = true;
            fx.isEnhancementEffect = effect.isEnhancementEffect;
            if (effect.EffectType != Enums.eEffectType.GrantPower)
            {
                fx.BaseProbability *= effect.BaseProbability;
            }

            fx.Ticks = effect.Ticks;
            CopyApplicationPeriod(effect, fx);
        }

        if (hIDX <= -1 || buffedPowers[hIDX] == null)
        {
            return;
        }

        var length = buffedPowers[hIDX]!.Effects.Length;
        buffedPowers[hIDX]!.AbsorbEffects(DatabaseAPI.Database.Power[effect.nSummon], effect.Duration, 0, archetype, 1, true, effectIndex);
        StampAbsorbedCrossPowerEffects(buffedPowers[hIDX]!, length);
        for (var index = length; index < buffedPowers[hIDX]!.Effects.Length; index++)
        {
            buffedPowers[hIDX]!.Effects[index].ToWho = effect.ToWho;
            buffedPowers[hIDX]!.Effects[index].Absorbed_Effect = true;
            buffedPowers[hIDX]!.Effects[index].isEnhancementEffect = effect.isEnhancementEffect;
            buffedPowers[hIDX]!.Effects[index].BaseProbability *= effect.BaseProbability;
            buffedPowers[hIDX]!.Effects[index].Ticks = effect.Ticks;
            CopyApplicationPeriod(effect, buffedPowers[hIDX]!.Effects[index]);
        }
    }

    private static void CopyApplicationPeriod(IEffect source, IEffect target)
    {
        if (source is Effect { ApplicationPeriodSeconds: > 0f } sourceEffect &&
            target is Effect { ApplicationPeriodSeconds: <= 0f } targetEffect)
        {
            targetEffect.ApplicationPeriodSeconds = sourceEffect.ApplicationPeriodSeconds;
        }
    }

    private static void StampAbsorbedCrossPowerEffects(IPower ownerPower, int startIndex)
    {
        if (ownerPower == null || startIndex < 0 || startIndex >= ownerPower.Effects.Length)
        {
            return;
        }

        for (var index = startIndex; index < ownerPower.Effects.Length; index++)
        {
            var effect = ownerPower.Effects[index];
            effect.SetPower(ownerPower);
            PlannerProcSupport.AppendProcEvaluationLineage(effect, ownerPower, forceActivationRoot: true);
        }
    }

    private void GBPA_ApplyCanonicalCrossPowerGlobalBoostEffects()
    {
        var sourcePowers = Result.AssembledBasePowers;
        for (var targetIndex = 0; targetIndex < _currentBuild.Powers.Count; targetIndex++)
        {
            if (_currentBuild.Powers[targetIndex] == null ||
                _currentBuild.Powers[targetIndex]!.NIDPower <= -1 ||
                Result.MathPowers[targetIndex] == null ||
                Result.BuffedPowers[targetIndex] == null ||
                !IsCanonicalCrossPowerGlobalBoostProcHostPower(Result.MathPowers[targetIndex]))
            {
                continue;
            }

            var originalMathCount = Result.MathPowers[targetIndex]!.Effects.Length;
            var originalBuffedCount = Result.BuffedPowers[targetIndex]!.Effects.Length;
            for (var sourceIndex = 0; sourceIndex < _currentBuild.Powers.Count; sourceIndex++)
            {
                if (targetIndex == sourceIndex ||
                    !IsStaticAggregationSourcePowerEntry(sourceIndex, allowGlobalBoost: true) ||
                    sourcePowers[sourceIndex] == null ||
                    !SourceHasCanonicalCrossPowerGlobalBoostEffects(sourcePowers[sourceIndex]))
                {
                    continue;
                }

                var effectType = Enums.eEffectType.GrantPower;
                GBPA_ApplyIncarnateEnhancements(ref Result.MathPowers[targetIndex], targetIndex, sourcePowers[sourceIndex], false, ref effectType);
            }

            if (Result.MathPowers[targetIndex]!.Effects.Length == originalMathCount &&
                Result.BuffedPowers[targetIndex]!.Effects.Length == originalBuffedCount)
            {
                continue;
            }

            Result.MathPowers[targetIndex]!.SetMathMag();
            Result.BuffedPowers[targetIndex]!.SetMathMag();
        }
    }

    private void GBPA_ApplyCanonicalCrossPowerEnhancements(ref IPower powerMath, int hIDX, bool ignoreED)
    {
        var sourcePowers = Result.AssembledBasePowers;
        for (var sourceIndex = 0; sourceIndex < _currentBuild.Powers.Count; sourceIndex++)
        {
            if (sourceIndex == hIDX ||
                !IsStaticAggregationSourcePowerEntry(sourceIndex, allowGlobalBoost: true) ||
                sourcePowers[sourceIndex] == null ||
                !SourceHasCanonicalCrossPowerEnhancementEffects(sourcePowers[sourceIndex], ignoreED))
            {
                continue;
            }

            var effectType = Enums.eEffectType.Enhancement;
            GBPA_ApplyIncarnateEnhancements(
                ref powerMath,
                hIDX,
                sourcePowers[sourceIndex],
                ignoreED,
                ref effectType,
                allowTaggedStandardPowerCarrier: true);
        }
    }

    private static bool SourceHasCanonicalCrossPowerEnhancementEffects(IPower? power, bool ignoreED)
    {
        return power?.Effects.Any(effect =>
            effect.EffectClass != Enums.eEffectClass.Ignored &&
            effect.IgnoreED == ignoreED &&
            effect.EffectType is Enums.eEffectType.Enhancement or Enums.eEffectType.DamageBuff &&
            GlobalBoostPlannerSemantics.IsCanonicalCrossPowerEnhancementCarrierEffect(power, effect)) == true;
    }

    private static bool SourceHasCanonicalCrossPowerGlobalBoostEffects(IPower? power)
    {
        if (power == null)
        {
            return false;
        }

        return power.Effects.Any(effect =>
            effect.EffectClass != Enums.eEffectClass.Ignored &&
            effect.EffectType is not (Enums.eEffectType.Enhancement or Enums.eEffectType.DamageBuff) &&
            TryResolveSemanticGlobalBoostSourcePower(power, effect, out _));
    }

    private static bool TryResolveSemanticGlobalBoostSourcePower(IPower ownerPower, IEffect effect, out IPower? semanticSource)
    {
        semanticSource = null;
        if (ownerPower == null || effect == null)
        {
            return false;
        }

        semanticSource = GlobalBoostPlannerSemantics.ResolveSemanticSourcePower(ownerPower, effect);
        return semanticSource is { PowerType: Enums.ePowerType.GlobalBoost };
    }

    private static void StampSemanticGlobalBoostSource(IEffect effect, IPower semanticSource)
    {
        if (effect == null || semanticSource == null)
        {
            return;
        }

        effect.Absorbed_Effect = true;
        effect.Absorbed_PowerType = semanticSource.PowerType;
        if (semanticSource.PowerIndex > -1)
        {
            effect.Absorbed_Power_nID = semanticSource.PowerIndex;
        }

        if (effect.Absorbed_Class_nID < 0 && semanticSource.GetPowerSet() is { nArchetype: >= 0 } powerset)
        {
            effect.Absorbed_Class_nID = powerset.nArchetype;
        }
    }

    private void GBPA_ApplyIncarnateEnhancements(
        ref IPower powerMath,
        int hIDX,
        IPower? power,
        bool ignoreED,
        ref Enums.eEffectType effectType,
        bool allowTaggedStandardPowerCarrier = false)
    {
        if (powerMath == null || power == null || power.Effects.Length == 0 || !powerMath.Slottable)
        {
            return;
        }

        for (var effectIndex = 0; effectIndex < power.Effects.Length; effectIndex++)
        {
            var effect = power.Effects[effectIndex];
            var hasSemanticGlobalBoostSource = TryResolveSemanticGlobalBoostSourcePower(power, effect, out var semanticSourcePower);
            var disqualified = false;
            if (effect.EffectClass == Enums.eEffectClass.Ignored)
            {
                disqualified = true;
            }
            else
            {
                switch (effectType)
                {
                    case Enums.eEffectType.Enhancement when effect.EffectType != Enums.eEffectType.Enhancement && effect.EffectType != Enums.eEffectType.DamageBuff:
                        disqualified = true;
                        break;
                    case Enums.eEffectType.GrantPower when effect.EffectType is Enums.eEffectType.Enhancement or Enums.eEffectType.DamageBuff:
                        disqualified = true;
                        break;
                    default:
                        if (effect.EffectType is Enums.eEffectType.Enhancement or Enums.eEffectType.DamageBuff &&
                            effect.IgnoreED != ignoreED)
                        {
                            disqualified = true;
                        }
                        else if (!hasSemanticGlobalBoostSource &&
                                 power.PowerType != Enums.ePowerType.GlobalBoost &&
                                 (!allowTaggedStandardPowerCarrier ||
                                  !GlobalBoostPlannerSemantics.IsCanonicalCrossPowerEnhancementCarrierEffect(power, effect)) &&
                                 (!effect.Absorbed_Effect || effect.Absorbed_PowerType != Enums.ePowerType.GlobalBoost))
                        {
                            disqualified = true;
                        }
                        else if (effect is { EffectType: Enums.eEffectType.GrantPower, Absorbed_Effect: true })
                        {
                            disqualified = true;
                        }

                        break;
                }
            }

            if (disqualified)
            {
                continue;
            }

            var sourcePower = hasSemanticGlobalBoostSource
                ? semanticSourcePower!
                : effect.Absorbed_Effect & effect.Absorbed_Power_nID > -1
                    ? DatabaseAPI.Database.Power[effect.Absorbed_Power_nID]
                    : power;
            var isAllowed = GlobalBoostPlannerSemantics.IsSourceEffectAllowedForPower(powerMath, sourcePower, effect);
            if (!isAllowed)
            {
                continue;
            }

            if (effectType == Enums.eEffectType.Enhancement &&
                effect.EffectType is Enums.eEffectType.DamageBuff or Enums.eEffectType.Enhancement)
            {
                var includeAccuracy = powerMath.IgnoreEnhancement(Enums.eEnhance.Accuracy);
                var includeRecharge = powerMath.IgnoreEnhancement(Enums.eEnhance.RechargeTime);
                var includeEndDiscount = powerMath.IgnoreEnhancement(Enums.eEnhance.EnduranceDiscount);
                switch (effect.ETModifies)
                {
                    case Enums.eEffectType.Accuracy when includeAccuracy:
                        powerMath.Accuracy += effect.BuffedMag;
                        continue;

                    case Enums.eEffectType.EnduranceDiscount when includeEndDiscount:
                        powerMath.EndCost += effect.BuffedMag;
                        continue;

                    case Enums.eEffectType.InterruptTime:
                        EnhancementPolicyAxes.ApplyInterruptEnhancement(powerMath, effect.BuffedMag);
                        continue;

                    case Enums.eEffectType.Range:
                        EnhancementPolicyAxes.ApplyRangeEnhancement(powerMath, effect.BuffedMag);
                        continue;

                    case Enums.eEffectType.RechargeTime when includeRecharge:
                        powerMath.RechargeTime += effect.BuffedMag;
                        continue;

                    default:
                        if (hIDX > -1 && hIDX < Result.BuffedPowers.Length && Result.BuffedPowers[hIDX] != null)
                        {
                            HandleDefaultIncarnateEnh(ref powerMath, sourcePower, effect, Result.BuffedPowers[hIDX]!.Effects);
                        }

                        break;
                }
            }
            else if (effect.EffectType == Enums.eEffectType.GrantPower)
            {
                HandleGrantPowerIncarnate(ref powerMath, effect, Result.BuffedPowers, effectIndex, _archetype, hIDX);
            }
            else
            {
                var powerMathLength = powerMath.Effects.Length;
                powerMath.AbsorbEffects(power, effect.Duration, 0, _archetype, 1, true, effectIndex, effectIndex);
                StampAbsorbedCrossPowerEffects(powerMath, powerMathLength);
                if (hasSemanticGlobalBoostSource)
                {
                    for (var index = powerMathLength; index < powerMath.Effects.Length; index++)
                    {
                        StampSemanticGlobalBoostSource(powerMath.Effects[index], semanticSourcePower!);
                    }
                }

                if (hIDX <= -1 || hIDX >= Result.BuffedPowers.Length || Result.BuffedPowers[hIDX] == null)
                {
                    continue;
                }

                var length = Result.BuffedPowers[hIDX]!.Effects.Length;
                Result.BuffedPowers[hIDX]!.AbsorbEffects(power, effect.Duration, 0, _archetype, 1, true, effectIndex, effectIndex);
                StampAbsorbedCrossPowerEffects(Result.BuffedPowers[hIDX]!, length);
                for (var index = length; index < Result.BuffedPowers[hIDX]!.Effects.Length; index++)
                {
                    Result.BuffedPowers[hIDX]!.Effects[index].ToWho = effect.ToWho;
                    Result.BuffedPowers[hIDX]!.Effects[index].Absorbed_Effect = true;
                    Result.BuffedPowers[hIDX]!.Effects[index].isEnhancementEffect = effect.isEnhancementEffect;
                    Result.BuffedPowers[hIDX]!.Effects[index].Ticks = effect.Ticks;
                    CopyApplicationPeriod(effect, Result.BuffedPowers[hIDX]!.Effects[index]);
                    if (hasSemanticGlobalBoostSource)
                    {
                        StampSemanticGlobalBoostSource(Result.BuffedPowers[hIDX]!.Effects[index], semanticSourcePower!);
                    }
                }
            }
        }
    }

    private bool GBPA_MultiplyVariable(ref IPower power, int hIDX)
    {
        if (power == null || hIDX < 0 || !power.VariableEnabled)
        {
            return false;
        }

        foreach (var effect in power.Effects)
        {
            if (effect.VariableModified && !effect.IgnoreScaling)
            {
                effect.Scale *= _currentBuild.Powers[hIDX].VariableValue;
            }
        }

        return true;
    }

    private FxIdShort[]? GetAllowedEffectsFromEnhance(Enums.eEnhance enhanceType)
    {
        return enhanceType switch
        {
            Enums.eEnhance.Defense =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.Defense, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None },
                new FxIdShort { EffectType = Enums.eEffectType.ResEffect, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.Defense }
            ],
            Enums.eEnhance.Heal =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.Heal, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None },
                new FxIdShort { EffectType = Enums.eEffectType.Absorb, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None },
                new FxIdShort { EffectType = Enums.eEffectType.Regeneration, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None },
                new FxIdShort { EffectType = Enums.eEffectType.HitPoints, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None },
                new FxIdShort { EffectType = Enums.eEffectType.ResEffect, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.Regeneration }
            ],
            Enums.eEnhance.Accuracy =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.Accuracy, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.EnduranceDiscount =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.EnduranceDiscount, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.Endurance =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.Endurance, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.SpeedFlying =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.SpeedFlying, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.Interrupt =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.InterruptTime, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.JumpHeight =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.JumpHeight, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.SpeedJumping =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.SpeedJumping, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.Range =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.Range, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.RechargeTime or Enums.eEnhance.X_RechargeTime =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.RechargeTime, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.Recovery =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.Recovery, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.SpeedRunning =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.SpeedRunning, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.ToHit =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.ToHit, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            Enums.eEnhance.Slow =>
            [
                new FxIdShort { EffectType = Enums.eEffectType.SpeedRunning, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None },
                new FxIdShort { EffectType = Enums.eEffectType.SpeedJumping, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None },
                new FxIdShort { EffectType = Enums.eEffectType.SpeedFlying, MezType = Enums.eMez.None, ETModifies = Enums.eEffectType.None }
            ],
            _ => null
        };
    }

    private FxIdShort[]? GetAllowedEffectsFromEnhance(I9Slot enhancement)
    {
        if (enhancement.Enh < 0)
        {
            return null;
        }

        return DatabaseAPI.Database.Enhancements[enhancement.Enh].Effect
            .SelectMany(effect => GetAllowedEffectsFromEnhance((Enums.eEnhance)effect.Enhance.ID) ?? Array.Empty<FxIdShort>())
            .Distinct()
            .ToArray();
    }

    private bool CheckAllowedFromFx(FxIdShort[]? fxIdList, Enums.eEffectType effectType, Enums.eMez mezType = Enums.eMez.None, Enums.eEffectType etModifies = Enums.eEffectType.None)
    {
        if (fxIdList == null)
        {
            return true;
        }

        var fxId = new FxIdShort { EffectType = effectType, MezType = mezType, ETModifies = etModifies };
        return fxIdList.Contains(fxId);
    }

    private bool GBPA_Pass1_EnhancePreED(ref IPower powerMath, int hIDX)
    {
        if (hIDX < 0 || _currentBuild.Powers[hIDX].NIDPowerset < 0)
        {
            return false;
        }

        powerMath.Accuracy = 0;
        powerMath.EndCost = 0;
        powerMath.InterruptTime = 0;
        powerMath.Range = 0;
        powerMath.RechargeTime = 0;
        foreach (var effect in powerMath.Effects)
        {
            effect.Math_Mag = 0;
            effect.Math_Duration = 0;
        }

        var isAccuracy = DatabaseAPI.Database.Power[_currentBuild.Powers[hIDX].NIDPower].IgnoreEnhancement(Enums.eEnhance.Accuracy);
        var isRecharge = DatabaseAPI.Database.Power[_currentBuild.Powers[hIDX].NIDPower].IgnoreEnhancement(Enums.eEnhance.RechargeTime);
        var isEndurance = DatabaseAPI.Database.Power[_currentBuild.Powers[hIDX].NIDPower].IgnoreEnhancement(Enums.eEnhance.EnduranceDiscount);
        var effectTypeCount = Enum.GetValues(typeof(Enums.eEffectType)).Length;

        for (var index = 0; index < _currentBuild.Powers[hIDX].SlotCount; index++)
        {
            if (!(_currentBuild.Powers[hIDX].Slots[index].Enhancement.Enh > -1 &
                  _currentBuild.Powers[hIDX].Slots[index].Level <
                   (BuildEvaluationScope.Current?.MathLevel + 1 ??
                    Math.Min(_currentBuild.Level + 1, MidsContext.Config.ForceLevel))))
            {
                continue;
            }

            var enhancement = _currentBuild.Powers[hIDX].Slots[index].Enhancement;
            if (isAccuracy)
            {
                powerMath.Accuracy += enhancement.GetEnhancementEffect(Enums.eEnhance.Accuracy, -1, 1);
            }

            if (isEndurance)
            {
                powerMath.EndCost += enhancement.GetEnhancementEffect(Enums.eEnhance.EnduranceDiscount, -1, 1);
            }

            EnhancementPolicyAxes.ApplyInterruptEnhancement(
                powerMath,
                enhancement.GetEnhancementEffect(Enums.eEnhance.Interrupt, -1, 1));
            EnhancementPolicyAxes.ApplyRangeEnhancement(
                powerMath,
                enhancement.GetEnhancementEffect(Enums.eEnhance.Range, -1, 1));
            if (isRecharge)
            {
                powerMath.RechargeTime += enhancement.GetEnhancementEffect(Enums.eEnhance.RechargeTime, -1, 1);
            }

            for (var effectIndex = 0; effectIndex < powerMath.Effects.Length; effectIndex++)
            {
                if (!powerMath.Effects[effectIndex].Buffable ||
                    PowerMath.IgnoresEnhancementStrength(powerMath.Effects[effectIndex]))
                {
                    continue;
                }

                for (var effectTypeIndex = 0; effectTypeIndex < effectTypeCount; effectTypeIndex++)
                {
                    if (powerMath.Effects[effectIndex].EffectType != (Enums.eEffectType)effectTypeIndex)
                    {
                        continue;
                    }

                    var duration = 0f;
                    var effectType = (Enums.eEffectType)effectTypeIndex;
                    var isMapped = Enums.IsEnumValue(Enum.GetName(typeof(Enums.eEffectType), effectType), Enums.eEnhance.None);
                    var specialAccuracy = false;
                    if (!isMapped)
                    {
                        if (powerMath.Effects[effectIndex].EffectType == Enums.eEffectType.Enhancement &&
                            powerMath.Effects[effectIndex].ETModifies == Enums.eEffectType.Accuracy)
                        {
                            isMapped = true;
                            specialAccuracy = true;
                        }
                        else if (powerMath.Effects[effectIndex].EffectType == Enums.eEffectType.ResEffect &&
                                 powerMath.Effects[effectIndex].ETModifies == Enums.eEffectType.Defense)
                        {
                            isMapped = true;
                        }
                    }

                    if (!isMapped)
                    {
                        var allowedEffects = GetAllowedEffectsFromEnhance(enhancement);
                        if (allowedEffects == null ||
                            !CheckAllowedFromFx(allowedEffects,
                                powerMath.Effects[effectIndex].EffectType,
                                powerMath.Effects[effectIndex].MezType,
                                powerMath.Effects[effectIndex].ETModifies))
                        {
                            continue;
                        }
                    }

                    var enhanceType = !specialAccuracy
                        ? effectType switch
                        {
                            Enums.eEffectType.MezProtect => Enums.eEnhance.Mez,
                            Enums.eEffectType.MezResist => Enums.eEnhance.Mez,
                            _ => (Enums.eEnhance)Enums.StringToFlaggedEnum(
                                Enum.GetName(typeof(Enums.eEffectType), effectType),
                                Enums.eEnhance.None)
                        }
                        : Enums.eEnhance.Accuracy;

                    var magnitude = effectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect
                        ? enhancement.GetEnhancementEffect(enhanceType, (int)powerMath.Effects[effectIndex].MezType, Result.BuffedPowers[hIDX]!.Effects[effectIndex].Math_Mag)
                        : effectType == Enums.eEffectType.ResEffect && powerMath.Effects[effectIndex].ETModifies is Enums.eEffectType.Defense or Enums.eEffectType.Regeneration
                            ? powerMath.Effects[effectIndex].ETModifies switch
                            {
                                Enums.eEffectType.Defense => enhancement.GetEnhancementEffect(Enums.eEnhance.Defense, -1, Result.BuffedPowers[hIDX]!.Effects[effectIndex].Math_Mag),
                                Enums.eEffectType.Regeneration => enhancement.GetEnhancementEffect(Enums.eEnhance.Heal, -1, Result.BuffedPowers[hIDX]!.Effects[effectIndex].Math_Mag),
                                _ => enhancement.GetEnhancementEffect(enhanceType, -1, Result.BuffedPowers[hIDX]!.Effects[effectIndex].Math_Mag)
                            }
                            : enhancement.GetEnhancementEffect(enhanceType, -1, Result.BuffedPowers[hIDX]!.Effects[effectIndex].Math_Mag);

                    if (effectType == Enums.eEffectType.Damage && powerMath.Effects[effectIndex].DamageType == Enums.eDamage.Special)
                    {
                        magnitude = 0;
                    }
                    else if (effectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect && powerMath.Effects[effectIndex].AttribType == Enums.eAttribType.Duration)
                    {
                        duration = magnitude;
                        magnitude = 0;
                    }

                    powerMath.Effects[effectIndex].Math_Mag += magnitude;
                    powerMath.Effects[effectIndex].Math_Duration += duration;
                }
            }
        }

        if (DatabaseAPI.GetPlannerRuleset().AllowLegacyCrossPowerIncarnatePasses)
        {
            for (var index = 0; index < _currentBuild.Powers.Count; index++)
            {
                if (!IsStaticAggregationSourcePowerEntry(index, allowGlobalBoost: true))
                {
                    continue;
                }

                var effectType = Enums.eEffectType.Enhancement;
                GBPA_ApplyIncarnateEnhancements(ref powerMath, hIDX, Result.MathPowers[index], false, ref effectType);
            }
        }
        else if (DatabaseAPI.GetPlannerRuleset().UsesCanonicalPlannerMath)
        {
            GBPA_ApplyCanonicalCrossPowerEnhancements(ref powerMath, hIDX, false);
        }

        return false;
    }

    private bool GBPA_Pass3_EnhancePostED(ref IPower powerMath, int hIDX)
    {
        var includeAccuracy = DatabaseAPI.Database.Power[_currentBuild.Powers[hIDX].NIDPower].IgnoreEnhancement(Enums.eEnhance.Accuracy);
        var includeRecharge = DatabaseAPI.Database.Power[_currentBuild.Powers[hIDX].NIDPower].IgnoreEnhancement(Enums.eEnhance.RechargeTime);
        var includeEndurance = DatabaseAPI.Database.Power[_currentBuild.Powers[hIDX].NIDPower].IgnoreEnhancement(Enums.eEnhance.EnduranceDiscount);
        for (var effectTypeIndex = 0; effectTypeIndex < Result.SelfEnhanceBuckets.Effect.Length; effectTypeIndex++)
        {
            var effectType = (Enums.eEffectType)effectTypeIndex;
            switch (effectType)
            {
                case Enums.eEffectType.Accuracy:
                    if (includeAccuracy)
                    {
                        powerMath.Accuracy += Result.SelfEnhanceBuckets.Effect[effectTypeIndex];
                    }

                    break;
                case Enums.eEffectType.EnduranceDiscount:
                    if (includeEndurance)
                    {
                        powerMath.EndCost += Result.SelfEnhanceBuckets.Effect[effectTypeIndex];
                    }

                    break;
                case Enums.eEffectType.InterruptTime:
                    EnhancementPolicyAxes.ApplyInterruptEnhancement(powerMath, Result.SelfEnhanceBuckets.Effect[effectTypeIndex]);
                    break;
                case Enums.eEffectType.Range:
                    EnhancementPolicyAxes.ApplyRangeEnhancement(powerMath, Result.SelfEnhanceBuckets.Effect[effectTypeIndex]);
                    break;
                case Enums.eEffectType.RechargeTime:
                    if (includeRecharge)
                    {
                        powerMath.RechargeTime += Result.SelfEnhanceBuckets.Effect[effectTypeIndex];
                    }

                    break;
                default:
                    for (var index = 0; index < powerMath.Effects.Length; index++)
                    {
                        if (!powerMath.Effects[index].Buffable ||
                            powerMath.Effects[index].EffectType != effectType ||
                            PowerMath.IgnoresEnhancementStrength(powerMath.Effects[index]))
                        {
                            continue;
                        }

                        var duration = 0f;
                        var magnitude = 0f;
                        switch (effectType)
                        {
                            case Enums.eEffectType.Damage:
                                if (powerMath.Effects[index].DamageType != Enums.eDamage.None)
                                {
                                    magnitude += Result.SelfEnhanceBuckets.Damage[(int)powerMath.Effects[index].DamageType];
                                }

                                break;
                            case Enums.eEffectType.Defense:
                                if (powerMath.Effects[index].DamageType != Enums.eDamage.None)
                                {
                                    magnitude += Result.SelfEnhanceBuckets.Defense[(int)powerMath.Effects[index].DamageType];
                                }

                                break;
                            case Enums.eEffectType.Mez:
                            case Enums.eEffectType.MezProtect:
                                if (powerMath.Effects[index].AttribType == Enums.eAttribType.Duration)
                                {
                                    duration += Result.SelfEnhanceBuckets.Mez[(int)powerMath.Effects[index].MezType];
                                }
                                else
                                {
                                    magnitude += Result.SelfEnhanceBuckets.Mez[(int)powerMath.Effects[index].MezType];
                                }

                                break;
                            case Enums.eEffectType.Resistance:
                                if (powerMath.Effects[index].DamageType != Enums.eDamage.None)
                                {
                                    magnitude += Result.SelfEnhanceBuckets.Resistance[(int)powerMath.Effects[index].DamageType];
                                }

                                break;
                            default:
                                var effect = powerMath.Effects[index];
                                if (effect is
                                    {
                                        EffectType: Enums.eEffectType.Enhancement,
                                        ETModifies: Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedJumping or Enums.eEffectType.JumpHeight or Enums.eEffectType.SpeedFlying
                                    })
                                {
                                    if (Result.BuffedPowers[hIDX]!.Effects[index].Mag > 0)
                                    {
                                        magnitude = Result.SelfEnhanceBuckets.Effect[(int)effect.ETModifies];
                                    }

                                    if (Result.BuffedPowers[hIDX]!.Effects[index].Mag < 0)
                                    {
                                        magnitude = Result.SelfEnhanceBuckets.EffectAux[(int)effect.ETModifies];
                                    }

                                    break;
                                }

                                if (effect.EffectType is Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedJumping or Enums.eEffectType.JumpHeight or Enums.eEffectType.SpeedFlying)
                                {
                                    if (Result.BuffedPowers[hIDX]!.Effects[index].Mag > 0)
                                    {
                                        magnitude = Result.SelfEnhanceBuckets.Effect[(int)effect.EffectType];
                                    }

                                    if (Result.BuffedPowers[hIDX]!.Effects[index].Mag < 0)
                                    {
                                        magnitude = Result.SelfEnhanceBuckets.EffectAux[(int)effect.EffectType];
                                    }

                                    break;
                                }

                                magnitude = Result.SelfEnhanceBuckets.Effect[effectTypeIndex];
                                break;
                        }

                        powerMath.Effects[index].Math_Mag += magnitude;
                        powerMath.Effects[index].Math_Duration += duration;
                    }

                    break;
            }
        }

        if (DatabaseAPI.GetPlannerRuleset().AllowLegacyCrossPowerIncarnatePasses)
        {
            for (var index = 0; index < _currentBuild.Powers.Count; index++)
            {
                if (!IsStaticAggregationSourcePowerEntry(index, allowGlobalBoost: true))
                {
                    continue;
                }

                var effectType = Enums.eEffectType.Enhancement;
                GBPA_ApplyIncarnateEnhancements(ref powerMath, hIDX, Result.MathPowers[index], true, ref effectType);
            }
        }
        else if (DatabaseAPI.GetPlannerRuleset().UsesCanonicalPlannerMath)
        {
            GBPA_ApplyCanonicalCrossPowerEnhancements(ref powerMath, hIDX, true);
        }

        return true;
    }

    private static bool GBPA_Pass4_Add(ref IPower powerMath)
    {
        ++powerMath.EndCost;
        ++powerMath.InterruptTime;
        ++powerMath.Range;
        ++powerMath.RechargeTime;
        foreach (var effect in powerMath.Effects)
        {
            ++effect.Math_Mag;
            ++effect.Math_Duration;
        }

        return true;
    }

    private static void GBPA_Pass5_ResyncEffects(ref IPower powerMath, ref IPower powerBuffed)
    {
        var length = Math.Min(powerMath.Effects.Length, powerBuffed.Effects.Length);
        var mathEffects = powerMath.Effects.ToList();
        var buffedEffects = powerBuffed.Effects.ToList();
        for (var index = 0; index < length; index++)
        {
            if (mathEffects[index].EffectType == buffedEffects[index].EffectType &&
                mathEffects[index].DamageType == buffedEffects[index].DamageType &&
                mathEffects[index].MezType == buffedEffects[index].MezType &&
                mathEffects[index].ETModifies == buffedEffects[index].ETModifies &&
                mathEffects[index].Summon == buffedEffects[index].Summon)
            {
                continue;
            }

            mathEffects.RemoveAt(index);
        }

        powerMath.Effects = mathEffects.ToArray();
    }

    private static bool GBPA_Pass5_MultiplyPreBuff(ref IPower powerMath, ref IPower powerBuffed)
    {
        if (powerBuffed == null)
        {
            return false;
        }

        powerBuffed.EndCost /= powerMath.EndCost;
        powerBuffed.InterruptTime /= powerMath.InterruptTime;
        powerBuffed.Range *= powerMath.Range;
        powerBuffed.RechargeTime /= powerMath.RechargeTime;
        if (powerBuffed is Power calculatedPower)
        {
            // This stage has local enhancements but no character-wide recharge.
            // Self-buff aggregation reads a copy of it before the final pass.
            calculatedPower.ProcRechargeDuration = powerBuffed.BaseRechargeTime <= float.Epsilon
                ? 0f
                : Math.Max(0f, powerBuffed.RechargeTime);
        }

        if (powerMath.Effects.Length > powerBuffed.Effects.Length)
        {
            GBPA_Pass5_ResyncEffects(ref powerMath, ref powerBuffed);
        }

        for (var index = 0; index < powerMath.Effects.Length; index++)
        {
            powerBuffed.Effects[index].Math_Mag = powerBuffed.Effects[index].Mag * powerMath.Effects[index].Math_Mag;
            powerBuffed.Effects[index].Math_Duration = powerBuffed.Effects[index].Duration * powerMath.Effects[index].Math_Duration;
        }

        return true;
    }

    private bool GBPA_Pass6_MultiplyPostBuff(ref IPower? powerMath, ref IPower? powerBuffed)
    {
        if (powerMath == null || powerBuffed == null || MidsContext.Config is null)
        {
            return false;
        }

        var plannerRuleset = DatabaseAPI.GetPlannerRuleset();
        var toHit = powerMath.IgnoreBuff(Enums.eEnhance.ToHit) ? Result.SelfBuffBuckets.Effect[(int)Enums.eStatType.ToHit] : 0;
        var accuracy = powerMath.IgnoreBuff(Enums.eEnhance.Accuracy) ? Result.SelfBuffBuckets.Effect[(int)Enums.eStatType.BuffAcc] : 0;
        var combatToHitScale = plannerRuleset.GetStaticRelativeLevelToHit(Result.CombatContext);

        PowerMath.ApplyExternalStrength(powerMath, powerBuffed, Result.SelfBuffBuckets, _archetype);

        var accuracyMultiplier = PowerMath.ClampStrengthFactor(
            1 + powerMath.Accuracy + accuracy,
            _archetype,
            "accuracy",
            0f,
            float.MaxValue);
        powerBuffed.Accuracy = PowerMath.CalculateAccuracy(
            powerBuffed.Accuracy,
            powerMath.Accuracy,
            accuracy,
            combatToHitScale,
            toHit,
            Result.CombatContext.AccuracyScale,
            _archetype);
        powerBuffed.AccuracyMult *= accuracyMultiplier;

        return true;
    }

    private PlannerActorAggregationResult BuildActorAggregation(ActorCalculationContext context, bool finalize = false)
    {
        Result.ActorAggregationBuildCount++;
        return finalize
            ? PlannerActorAggregationPhase.Finalize(context)
            : PlannerActorAggregationPhase.Assemble(context);
    }

    private ActorCalculationContext CreateActorAggregationContext(bool buildChanceModifierCatalog)
    {
        var plannerRuleset = DatabaseAPI.GetPlannerRuleset();
        var includedMathPowers = new List<IPower>();
        var includedBuffedPowers = new List<IPower>();
        var includedSelfBuffPowers = new List<IPower>();
        for (var index = 0; index < _currentBuild.Powers.Count; index++)
        {
            var powerEntry = _currentBuild.Powers[index];
            if (powerEntry == null)
            {
                continue;
            }

            if (!IsStaticAggregationSourcePowerEntry(index))
            {
                continue;
            }

            var sourcePower = powerEntry.Power ?? Result.BuffedPowers[index] ?? Result.MathPowers[index];
            var excludeManagedComputedPower = _recipient is null or { Kind: PlannerBuildRecipientKind.Player } &&
                                             (ComputedTeamInherentPlanner.IsManagedComputedPower(sourcePower) ||
                                              KheldianTeamPlanner.IsManagedComputedPower(sourcePower));

            if (!excludeManagedComputedPower && Result.MathPowers[index] != null)
            {
                includedMathPowers.Add(Result.MathPowers[index]!);
            }

            if (!excludeManagedComputedPower && Result.BuffedPowers[index] != null)
            {
                includedBuffedPowers.Add(Result.BuffedPowers[index]!);
            }

            if (!excludeManagedComputedPower)
            {
                var selfBuffSourcePower = Result.PreBuffPowers[index] ?? Result.BuffedPowers[index];
                if (selfBuffSourcePower != null)
                {
                    includedSelfBuffPowers.Add(selfBuffSourcePower);
                }
            }
        }

        var setBonusPower = _recipient == null
            ? _currentBuild.SetBonusVirtualPower
            : _currentBuild.GetSetBonusVirtualPower(_recipient);

        var enhancementExternalPowers = new List<IPower>();
        var selfBuffExternalPowers = new List<IPower>();
        IReadOnlyList<IPower> enabledActorProcPowers = _recipient == null
            ? CreateEnabledActorProcPowers()
            : Array.Empty<IPower>();
        enhancementExternalPowers.AddRange(enabledActorProcPowers);
        selfBuffExternalPowers.AddRange(enabledActorProcPowers);
        var computedDefianceMagnitude = 0f;
        var kheldianTeamState = new KheldianTeamState();
        IReadOnlyDictionary<string, float>? supplementalChanceModifierCatalog = null;
        if (setBonusPower != null)
        {
            enhancementExternalPowers.Add(setBonusPower);
            selfBuffExternalPowers.Add(setBonusPower);
        }

        if (_recipient != null && _recipientExternalPowers.Count > 0)
        {
            enhancementExternalPowers.AddRange(_recipientExternalPowers);
            selfBuffExternalPowers.AddRange(_recipientExternalPowers);
        }

        if (plannerRuleset.IncludePvpResistanceBonusInBuckets(PlannerBucketPass.Enhancement) ||
            plannerRuleset.IncludePvpResistanceBonusInBuckets(PlannerBucketPass.SelfBuff))
        {
            var pvpResistIndex = DatabaseAPI.NidFromUidPower("Temporary_Powers.Temporary_Powers.PVP_Resist_Bonus");
            if (pvpResistIndex > -1)
            {
                IPower pvpResistPower = new Power(DatabaseAPI.Database.Power[pvpResistIndex]);
                if (_recipient != null)
                {
                    pvpResistPower = OmniPowerRouting.CreatePlannerPower(pvpResistPower, _recipient) ?? new Power();
                }

                if (plannerRuleset.IncludePvpResistanceBonusInBuckets(PlannerBucketPass.Enhancement))
                {
                    enhancementExternalPowers.Add(pvpResistPower);
                }

                if (plannerRuleset.IncludePvpResistanceBonusInBuckets(PlannerBucketPass.SelfBuff))
                {
                    selfBuffExternalPowers.Add(pvpResistPower);
                }
            }
        }

        if (_recipient is null or { Kind: PlannerBuildRecipientKind.Player })
        {
            var evaluation = BuildEvaluationScope.Current;
            var teamRoster = evaluation?.CombatState.TeamRoster ?? _currentBuild.CombatContextState.TeamRoster;
            var isPvp = evaluation?.IsPvp ?? MidsContext.Config?.Inc.DisablePvE == true;
            computedDefianceMagnitude = DefiancePlanner.Resolve(
                _currentBuild,
                MidsContext.Config?.CombatContextSettings.Defiance).TotalMagnitude;
            var computedTeamAdjustmentPower = ComputedTeamInherentPlanner.CreateTeamAdjustmentPower(_archetype, teamRoster);
            if (computedTeamAdjustmentPower != null)
            {
                selfBuffExternalPowers.Add(computedTeamAdjustmentPower);
            }
            kheldianTeamState = KheldianTeamPlanner.GetComputedState(_archetype, teamRoster, isPvp);
            supplementalChanceModifierCatalog = AssassinationPlanner.BuildSupplementalChanceModifierCatalog(
                _currentBuild,
                MidsContext.Config?.CombatContextSettings.Assassination);
        }

        return new ActorCalculationContext
        {
            ClassName = _recipient?.ClassName ?? DatabaseAPI.ResolveClassName(_archetype),
            Archetype = _recipient == null ? _archetype : DatabaseAPI.GetArchetypeByClassName(_recipient.ClassName),
            CombatLevelZeroBased = BuildEvaluationScope.Current?.MathLevel ??
                                        PlannerLevelContext.ForPlannerLevels(
                                            _currentBuild.Level,
                                            (MidsContext.Config?.ForceLevel ?? _currentBuild.Level + 1) - 1)
                                        .CombatLevelZeroBased,
            MathPowers = Result.MathPowers.OfType<IPower>().ToArray(),
            BuffedPowers = Result.BuffedPowers.OfType<IPower>().ToArray(),
            IncludedMathPowers = includedMathPowers,
            IncludedBuffedPowers = includedBuffedPowers,
            IncludedSelfBuffPowers = includedSelfBuffPowers,
            EnhancementExternalPowers = enhancementExternalPowers,
            SelfBuffExternalPowers = selfBuffExternalPowers,
            ComputedDefianceMagnitude = computedDefianceMagnitude,
            KheldianTeamState = kheldianTeamState,
            ChanceModifierSetBonusPower = setBonusPower,
            SupplementalChanceModifierPowers = enabledActorProcPowers,
            SupplementalChanceModifierCatalog = supplementalChanceModifierCatalog,
            BuildChanceModifierCatalog = buildChanceModifierCatalog,
            ApplyPvpDiminishingReturns = _recipient == null,
            PrecomputedSelfEnhanceBuckets = _hasEnhancementBuckets
                ? Result.SelfEnhanceBuckets
                : null,
            PrecomputedEnhancementContributions = _hasEnhancementBuckets
                ? _enhancementContributions
                : null
        };
    }

    private static Dictionary<string, float> BuildChanceModifierCatalog(
        ActorCalculationContext context)
    {
        var includedPowers = context.IncludedSelfBuffPowers ??
                             context.BuffedPowers;
        var catalog = ChanceModifierCatalogBuilder.Build(
            includedPowers.Cast<IPower?>().ToArray(),
            context.ChanceModifierSetBonusPower,
            context.SupplementalChanceModifierPowers,
            requireActive: false);
        if (context.SupplementalChanceModifierCatalog == null)
        {
            return catalog;
        }

        foreach (var (tag, magnitude) in context.SupplementalChanceModifierCatalog)
        {
            if (catalog.TryGetValue(tag, out var existing))
            {
                catalog[tag] = existing + magnitude;
            }
            else
            {
                catalog[tag] = magnitude;
            }
        }

        return catalog;
    }

    private IReadOnlyList<IPower> CreateEnabledActorProcPowers()
    {
        var procPowers = new List<IPower>();
        for (var index = 0; index < _currentBuild.Powers.Count; index++)
        {
            var entry = _currentBuild.Powers[index];
            if (entry?.Power == null ||
                !entry.StatInclude ||
                !entry.Active ||
                entry.ProcInclude ||
                IsStaticAggregationSourcePowerEntry(index))
            {
                continue;
            }

            var sourcePower = Result.PreBuffPowers.ElementAtOrDefault(index) ??
                              Result.BuffedPowers.ElementAtOrDefault(index);
            if (sourcePower == null)
            {
                continue;
            }

            var effects = sourcePower.Effects
                .Where(PlannerProcSupport.ContributesAssumedProcToActor)
                .Select(effect => (IEffect)effect.Clone())
                .ToArray();
            if (effects.Length == 0)
            {
                continue;
            }

            var procPower = new Power(sourcePower)
            {
                PowerType = Enums.ePowerType.Auto_,
                Active = true,
                Effects = effects
            };
            foreach (var effect in procPower.Effects)
            {
                effect.SetPower(procPower);
            }

            procPowers.Add(procPower);
        }

        return procPowers;
    }

    private static void RemoveExactDuplicateAbsorbedEffects(ref IPower? power)
    {
        if (power == null || power.Effects.Length <= 1)
        {
            return;
        }

        var absorbedEffects = power.Effects
            .Where(effect => effect.Absorbed_Effect)
            .ToArray();
        if (absorbedEffects.Length <= 1)
        {
            return;
        }

        var reducedAbsorbed = PlannerStackRules.ReducePlannerVisibleCopies(absorbedEffects);
        if (reducedAbsorbed.Count == absorbedEffects.Length)
        {
            return;
        }

        var reducedSet = new HashSet<IEffect>(reducedAbsorbed);
        power.Effects = power.Effects
            .Where(effect => !effect.Absorbed_Effect || reducedSet.Remove(effect))
            .ToArray();
        foreach (var effect in power.Effects)
        {
            effect.SetPower(power);
        }
    }

    private static bool IsCanonicalCrossPowerGlobalBoostProcHostPower(IPower? power)
    {
        return GlobalBoostPlannerSemantics.IsEligibleProcHostPower(power);
    }

    private bool IsStaticAggregationSourcePowerEntry(int historyIndex, bool allowGlobalBoost = false)
    {
        // Pet previews supply the eligible owner buffs explicitly, including proximity filtering.
        // Do not also pull them from the owner build and bypass that filtering or count them twice.
        if (_hasRecipientExternalPowerOverride && _recipient is { Kind: PlannerBuildRecipientKind.OwnedRealPet } &&
            historyIndex != _recipient.ActorSourceHistoryIndex)
        {
            return false;
        }

        if (historyIndex < 0 || historyIndex >= _currentBuild.Powers.Count)
        {
            return false;
        }

        var powerEntry = _currentBuild.Powers[historyIndex];
        if (powerEntry == null || !powerEntry.StatInclude || powerEntry.NIDPower <= -1)
        {
            return false;
        }

        var power = powerEntry.Power ?? Result.AssembledBasePowers[historyIndex] ?? Result.BuffedPowers[historyIndex] ?? Result.MathPowers[historyIndex];
        if (power == null)
        {
            return false;
        }

        if (!powerEntry.Active)
        {
            return false;
        }

        if (!allowGlobalBoost && power.PowerType == Enums.ePowerType.GlobalBoost)
        {
            return false;
        }

        return IsStaticAggregationSourcePower(powerEntry, power);
    }

    private static bool IsStaticAggregationSourcePower(PowerEntry powerEntry, IPower power)
    {
        if (powerEntry == null || power == null)
        {
            return false;
        }

        if (PowerEntry.ShouldForceAutoIncluded(power) ||
            PowerEntry.IsVisiblePlannerModeControl(power))
        {
            return true;
        }

        return power.PowerType switch
        {
            Enums.ePowerType.Auto_ => true,
            Enums.ePowerType.Toggle => true,
            Enums.ePowerType.Click when power.ClickBuff && !PowerEntry.IsPetOnlyClick(power) => true,
            _ => false
        };
    }
}
