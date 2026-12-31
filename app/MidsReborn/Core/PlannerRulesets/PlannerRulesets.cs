using System;
using System.Collections.Generic;
using System.IO;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Omni;

namespace Mids_Reborn.Core.PlannerRulesets;

internal sealed class PlannerRuleset : IPlannerRuleset
{
    internal PlannerRuleset(PlannerRulesetId id)
    {
        Id = id;
    }

    private static readonly Enums.eDamage[] SupportedDefenseVectors =
    [
        Enums.eDamage.Smashing,
        Enums.eDamage.Lethal,
        Enums.eDamage.Fire,
        Enums.eDamage.Cold,
        Enums.eDamage.Energy,
        Enums.eDamage.Negative,
        Enums.eDamage.Psionic,
        Enums.eDamage.Melee,
        Enums.eDamage.Ranged,
        Enums.eDamage.AoE
    ];

    private static readonly Enums.eDamage[] SupportedDefenseVectorsWithToxic =
    [
        Enums.eDamage.Smashing,
        Enums.eDamage.Lethal,
        Enums.eDamage.Fire,
        Enums.eDamage.Cold,
        Enums.eDamage.Energy,
        Enums.eDamage.Negative,
        Enums.eDamage.Psionic,
        Enums.eDamage.Toxic,
        Enums.eDamage.Melee,
        Enums.eDamage.Ranged,
        Enums.eDamage.AoE
    ];

    public PlannerRulesetId Id { get; }
    public bool UsesCanonicalPlannerMath => Id != PlannerRulesetId.Legacy;
    public bool UsesToxicDefense => Id == PlannerRulesetId.Homecoming;
    public bool AllowLegacyCrossPowerIncarnatePasses => Id == PlannerRulesetId.Legacy;
    public bool AllowRedirectSelectionInAssembly => true;
    public bool AllowPseudoPetAbsorptionInAssembly => true;
    public bool AllowGrantPowerExpansionInAssembly => true;
    public bool AllowExecutePowerExpansionInAssembly => true;
    public bool AllowSubPowerEffectsInAssembly => true;

    public PlannerEffectResolutionContext CreateDefaultResolutionContext()
    {
        return new PlannerEffectResolutionContext(useRulesetDefaults: false)
        {
            ApplyRedirects = AllowRedirectSelectionInAssembly,
            AbsorbPetEffects = AllowPseudoPetAbsorptionInAssembly,
            ExpandGrantPowers = AllowGrantPowerExpansionInAssembly,
            ExpandExecutePowers = AllowExecutePowerExpansionInAssembly
        };
    }

    public PlannerEffectResolutionContext CreateAssemblyExpansionContext(int historyIndex, int stackingOverride)
    {
        return new PlannerEffectResolutionContext(useRulesetDefaults: false)
        {
            HistoryIndex = historyIndex,
            StackingOverride = stackingOverride,
            ApplyRedirects = false,
            AbsorbPetEffects = false,
            ExpandGrantPowers = AllowGrantPowerExpansionInAssembly,
            ExpandExecutePowers = AllowExecutePowerExpansionInAssembly
        };
    }

    public void AccumulateBuckets(IPower power, ref Enums.BuffsX buckets, PlannerBucketPass pass)
    {
        if (power.PowerType == Enums.ePowerType.GlobalBoost)
        {
            return;
        }

        var enhancementPass = pass == PlannerBucketPass.Enhancement;

        static bool TargetsSelfOrAll(IEffect fx) =>
            fx.ToWho == Enums.eToWho.Self || fx.ToWho == Enums.eToWho.All;

        static bool IsMaxSpeedCap(IEffect fx, Enums.eEffectType mod) =>
            fx.EffectType != Enums.eEffectType.ResEffect && fx.ETModifies == mod && fx.Aspect == Enums.eAspect.Max;

        static bool IsSpeedScalar(Enums.eEffectType mod) =>
            mod == Enums.eEffectType.SpeedRunning || mod == Enums.eEffectType.SpeedFlying ||
            mod == Enums.eEffectType.SpeedJumping || mod == Enums.eEffectType.JumpHeight;

        static bool IsDamageBuffOrEnhancement(IEffect fx) =>
            fx.EffectType == Enums.eEffectType.DamageBuff || fx.EffectType == Enums.eEffectType.Enhancement;

        static bool IsSelfOrAllProcContribution(IEffect fx) =>
            fx.isEnhancementEffect &&
            fx.IsFromProc &&
            !PlannerProcSupport.IsAssumedActiveProcEffect(fx) &&
            (fx.ToWho == Enums.eToWho.Self || fx.ToWho == Enums.eToWho.All);

        static float GetEnhancementPassDamageBuffMagnitude(IEffect fx)
        {
            var magnitudeFactor = Math.Abs(fx.Math_Mag) > float.Epsilon
                ? fx.Math_Mag
                : 1f;
            var magnitude = fx.Mag * magnitudeFactor;
            var tickCopies = PlannerStackRules.GetPlannerVisibleCopyCount(fx, fx.Ticks);
            if (tickCopies > 1)
            {
                magnitude *= tickCopies;
            }

            return magnitude;
        }

        static bool IsGlobalAccuracySource(IPower src) =>
            ReferenceEquals(src, (BuildEvaluationScope.Current?.Build ?? MidsContext.Character?.CurrentBuild)?.SetBonusVirtualPower) ||
            string.Equals(src.FullName, "Mids.SetBonus.Virtual", StringComparison.OrdinalIgnoreCase) ||
            src.PowerType == Enums.ePowerType.GlobalBoost;

        static bool IsSemanticGlobalAccuracySource(IPower src, IEffect fx)
        {
            var semanticSource = GlobalBoostPlannerSemantics.ResolveSemanticSourcePower(src, fx);
            return ReferenceEquals(semanticSource, (BuildEvaluationScope.Current?.Build ?? MidsContext.Character?.CurrentBuild)?.SetBonusVirtualPower) ||
                   string.Equals(semanticSource.FullName, "Mids.SetBonus.Virtual", StringComparison.OrdinalIgnoreCase) ||
                   semanticSource.PowerType == Enums.ePowerType.GlobalBoost;
        }

        var supportedDefenseVectors = UsesToxicDefense
            ? SupportedDefenseVectorsWithToxic
            : SupportedDefenseVectors;

        void ApplyAcrossDefenseVectors(float[] bucket, float value)
        {
            foreach (var damageType in supportedDefenseVectors)
            {
                bucket[(int)damageType] += value;
            }
        }

        var shortFx = new Enums.ShortFX();
        var shortFxSelf = new Enums.ShortFX();

        for (var effectIndex = 0; effectIndex < buckets.Effect.Length; effectIndex++)
        {
            var effectType = (Enums.eEffectType)effectIndex;
            if (effectType == Enums.eEffectType.Damage)
            {
                continue;
            }

            if (enhancementPass && effectType != Enums.eEffectType.DamageBuff)
            {
                shortFx.Assign(power.GetEnhancementMagSum(effectType, -1));
            }
            else
            {
                switch (effectType)
                {
                    case Enums.eEffectType.MaxRunSpeed:
                        shortFx.Assign(power.GetEffectMagSum(Enums.eEffectType.SpeedRunning, false, false, false, true));
                        shortFxSelf.Assign(power.GetEffectMagSum(Enums.eEffectType.MaxRunSpeed, false, true));
                        buckets.Effect[(int)Enums.eStatType.MaxRunSpeed] += shortFxSelf.Sum;
                        break;

                    case Enums.eEffectType.MaxJumpSpeed:
                        shortFx.Assign(power.GetEffectMagSum(Enums.eEffectType.SpeedJumping, false, false, false, true));
                        shortFxSelf.Assign(power.GetEffectMagSum(Enums.eEffectType.MaxJumpSpeed, false, true));
                        buckets.Effect[(int)Enums.eStatType.MaxJumpSpeed] += shortFxSelf.Sum;
                        break;

                    case Enums.eEffectType.MaxFlySpeed:
                        shortFx.Assign(power.GetEffectMagSum(Enums.eEffectType.SpeedFlying, false, false, false, true));
                        shortFxSelf.Assign(power.GetEffectMagSum(Enums.eEffectType.MaxFlySpeed, false, true));
                        buckets.Effect[(int)Enums.eStatType.MaxFlySpeed] += shortFxSelf.Sum;
                        break;

                    default:
                        shortFx.Assign(power.GetEffectMagSum(effectType));
                        break;
                }
            }

            for (var shortFxIndex = 0; shortFxIndex < shortFx.Value.Length; shortFxIndex++)
            {
                var effect = power.Effects[shortFx.Index[shortFxIndex]];
                if (!TargetsSelfOrAll(effect))
                {
                    continue;
                }

                if (IsSelfOrAllProcContribution(effect))
                {
                    continue;
                }

                if (GlobalBoostPlannerSemantics.IsCanonicalCrossPowerEnhancementCarrierEffect(power, effect) &&
                    !PlannerProcSupport.IsAssumedActiveProcEffect(effect))
                {
                    continue;
                }

                var value = shortFx.Value[shortFxIndex];
                if (enhancementPass && effectType == Enums.eEffectType.DamageBuff)
                {
                    value = GetEnhancementPassDamageBuffMagnitude(effect);
                }

                if (!enhancementPass && effect.EffectType == Enums.eEffectType.Enhancement &&
                    effect.ETModifies == Enums.eEffectType.Range)
                {
                    buckets.Effect[(int)Enums.eEffectType.Range] += value;
                }

                if (effect.Absorbed_PowerType == Enums.ePowerType.GlobalBoost &&
                    !PlannerProcSupport.IsAssumedActiveProcEffect(effect))
                {
                    continue;
                }

                // Older packages can carry resistance-aspect modifiers under
                // the direct attribute type. They resist changes to that
                // attribute; they must not become the attribute itself.
                if (!enhancementPass && effect.Aspect == Enums.eAspect.Res &&
                    effect.EffectType is Enums.eEffectType.EnduranceDiscount or Enums.eEffectType.Heal)
                {
                    buckets.DebuffResistance[(int)effect.EffectType] += value;
                    continue;
                }

                if (!enhancementPass)
                {
                    switch (effect.EffectType)
                    {
                        case Enums.eEffectType.MezProtect:
                            if (effect.Aspect == Enums.eAspect.Res)
                                buckets.StatusResistance[(int)effect.MezType] += value;
                            else
                                buckets.StatusProtection[(int)effect.MezType] += value;
                            break;
                        case Enums.eEffectType.MezResist:
                            buckets.StatusResistance[(int)effect.MezType] += value;
                            break;
                        case Enums.eEffectType.ResEffect:
                            if (effect.ETModifies == Enums.eEffectType.Defense &&
                                effect.DamageType != Enums.eDamage.None)
                                buckets.DefenseDebuffResistance[(int)effect.DamageType] += value;
                            else
                                buckets.DebuffResistance[(int)effect.ETModifies] += value;
                            break;
                    }
                }

                if (enhancementPass && IsDamageBuffOrEnhancement(effect))
                {
                    switch (effect.ETModifies)
                    {
                        case Enums.eEffectType.Mez:
                            buckets.Mez[(int)effect.MezType] += value;
                            continue;

                        case Enums.eEffectType.Defense:
                            if (effect.DamageType != Enums.eDamage.None)
                            {
                                buckets.Defense[(int)effect.DamageType] += value;
                            }
                            else
                            {
                                ApplyAcrossDefenseVectors(buckets.Defense, value);
                            }
                            continue;

                        case Enums.eEffectType.Resistance:
                            if (effect.DamageType != Enums.eDamage.None)
                            {
                                buckets.Resistance[(int)effect.DamageType] += value;
                            }
                            else
                            {
                                buckets.Effect[effectIndex] += value;
                            }
                            continue;

                        case Enums.eEffectType.Elusivity:
                            if (effect.DamageType != Enums.eDamage.None)
                            {
                                buckets.Elusivity[(int)effect.DamageType] += value;
                            }
                            else
                            {
                                ApplyAcrossDefenseVectors(buckets.Elusivity, value);
                            }
                            continue;

                        default:
                            if (effectType == Enums.eEffectType.DamageBuff)
                            {
                                var damageBuffFlavor = GlobalBoostPlannerSemantics.ClassifyActorDamageBuffFlavor(power, effect);
                                if (damageBuffFlavor == GlobalBoostDamageFlavor.Resistance)
                                {
                                    if (effect.DamageType != Enums.eDamage.None)
                                    {
                                        buckets.Resistance[(int)effect.DamageType] += value;
                                    }
                                    else
                                    {
                                        buckets.Effect[(int)Enums.eEffectType.Resistance] += value;
                                    }

                                    continue;
                                }

                                if (DefiancePlanner.IsComputedCurrentBuffEffect(effect))
                                {
                                    foreach (var damageType in DefiancePlanner.ComputedBuffDamageTypes)
                                    {
                                        buckets.Damage[(int)damageType] += value;
                                    }

                                    continue;
                                }

                                var isDefiance =
                                    DefiancePlanner.IsModernContributorEffect(effect) ||
                                    (effect.isEnhancementEffect && effect.EffectClass == Enums.eEffectClass.Tertiary) ||
                                    effect.ValidateConditional("Active", "Defiance");

                                if (!isDefiance)
                                {
                                    buckets.Damage[(int)effect.DamageType] += value;
                                }

                                continue;
                            }

                            if (effect.ETModifies == Enums.eEffectType.Accuracy)
                            {
                                buckets.Effect[(int)Enums.eEffectType.Accuracy] += value;
                                continue;
                            }

                            if (IsSpeedScalar(effect.ETModifies))
                            {
                                if (effect.buffMode != Enums.eBuffMode.Debuff)
                                {
                                    buckets.Effect[(int)effect.ETModifies] += value;
                                }
                                else
                                {
                                    buckets.EffectAux[(int)effect.ETModifies] += value;
                                }

                                continue;
                            }

                            buckets.Effect[effectIndex] += value;
                            continue;
                    }
                }

                if (effect.EffectType == Enums.eEffectType.Endurance && effect.Aspect == Enums.eAspect.Max)
                {
                    buckets.MaxEnd += value;
                    continue;
                }

                if (!enhancementPass && effect.EffectType != Enums.eEffectType.ResEffect &&
                    effect.ETModifies == Enums.eEffectType.Mez)
                {
                    buckets.Mez[(int)effect.MezType] += value;
                    continue;
                }

                if (!enhancementPass && effect.EffectType != Enums.eEffectType.ResEffect &&
                    effect.ETModifies == Enums.eEffectType.MezResist)
                {
                    buckets.MezRes[(int)effect.MezType] += value;
                    continue;
                }

                if (!enhancementPass && effectType == Enums.eEffectType.Defense && effect.DamageType != Enums.eDamage.None)
                {
                    buckets.Defense[(int)effect.DamageType] += value;
                    continue;
                }

                if (!enhancementPass && effectType == Enums.eEffectType.Accuracy)
                {
                    buckets.Effect[(int)Enums.eStatType.BuffAcc] += value;
                    continue;
                }

                // A negative Current mez magnitude on the player is protection:
                // it offsets incoming positive mez magnitude. This is how
                // source-backed global IOs such as Steadfast's -4 KB/KU are
                // represented, distinct from a hostile positive mez effect.
                if (!enhancementPass && effectType == Enums.eEffectType.Mez &&
                    effect.Aspect == Enums.eAspect.Cur && value < 0f)
                {
                    buckets.StatusProtection[(int)effect.MezType] -= value;
                    continue;
                }

                if (!enhancementPass && effectType == Enums.eEffectType.Mez && value > 0f)
                {
                    buckets.Mez[(int)effect.MezType] += value;
                    continue;
                }

                if (!enhancementPass && effectType == Enums.eEffectType.Defense)
                {
                    ApplyAcrossDefenseVectors(buckets.Defense, value);
                    continue;
                }

                if (!enhancementPass && effectType == Enums.eEffectType.Resistance && effect.DamageType != Enums.eDamage.None)
                {
                    buckets.Resistance[(int)effect.DamageType] += value;
                    continue;
                }

                if (!enhancementPass && effectType == Enums.eEffectType.Elusivity && effect.DamageType != Enums.eDamage.None)
                {
                    buckets.Elusivity[(int)effect.DamageType] += value;
                    continue;
                }

                if (!enhancementPass && effectType == Enums.eEffectType.Elusivity)
                {
                    ApplyAcrossDefenseVectors(buckets.Elusivity, value);
                    continue;
                }

                if (!enhancementPass && effect.EffectType != Enums.eEffectType.ResEffect &&
                    effect.ETModifies == Enums.eEffectType.Accuracy)
                {
                    if (IsSemanticGlobalAccuracySource(power, effect) || IsGlobalAccuracySource(power))
                    {
                        buckets.Effect[(int)Enums.eStatType.BuffAcc] += value;
                    }
                    else
                    {
                        buckets.Effect[(int)Enums.eStatType.ToHit] += value;
                    }

                    continue;
                }

                if (!enhancementPass && IsMaxSpeedCap(effect, Enums.eEffectType.SpeedRunning))
                {
                    buckets.Effect[(int)Enums.eStatType.MaxRunSpeed] += value;
                    continue;
                }

                if (!enhancementPass && IsMaxSpeedCap(effect, Enums.eEffectType.SpeedFlying))
                {
                    buckets.Effect[(int)Enums.eStatType.MaxFlySpeed] += value;
                    continue;
                }

                if (!enhancementPass && IsMaxSpeedCap(effect, Enums.eEffectType.SpeedJumping))
                {
                    buckets.Effect[(int)Enums.eStatType.MaxJumpSpeed] += value;
                    continue;
                }

                if (!enhancementPass && effectType == Enums.eEffectType.ToHit)
                {
                    if (!(effect.isEnhancementEffect && effect.EffectClass == Enums.eEffectClass.Tertiary))
                    {
                        buckets.Effect[effectIndex] += value;
                    }

                    continue;
                }

                if (!enhancementPass)
                {
                    if (effectIndex == (int)Enums.eStatType.Absorb && effect.DisplayPercentage)
                    {
                        var evaluatedCharacter = BuildEvaluationScope.Current is { } scope
                            ? scope.Character
                            : MidsContext.Character;
                        value *= evaluatedCharacter?.Totals?.HPMax ?? 0f;
                    }

                    buckets.Effect[effectIndex] += value;

                    if (IsClickPower(effect.GetPower()) && !effect.BuildEffectString().Contains("From Enh"))
                    {
                        buckets.Effect[effectIndex] -= effect.Mag;
                    }
                }
            }
        }
    }

    public bool IncludePvpResistanceBonusInBuckets(PlannerBucketPass pass)
    {
        return BuildEvaluationScope.Current?.IsPvp ?? MidsContext.Config.Inc.DisablePvE;
    }

    public bool ShouldProcessExecutesInDamageHelpers(IPower power)
    {
        return Id != PlannerRulesetId.Homecoming && !power.AppliedExecutes;
    }

    public bool ShouldAbsorbPseudoPetEffectsForDamage(IPower power, bool absorbRequested)
    {
        return absorbRequested && !power.HasAbsorbedEffects;
    }

    public bool EffectMatchesCurrentMode(IEffect effect)
    {
        var evaluation = BuildEvaluationScope.Current;
        var archetype = evaluation is null ? MidsContext.Archetype : evaluation.Archetype;
        var isPvp = evaluation?.IsPvp ?? MidsContext.Config.Inc.DisablePvE;
        return archetype == null ||
               (effect.PvMode != Enums.ePvX.PvP && !isPvp ||
                effect.PvMode != Enums.ePvX.PvE && isPvp) &&
               (effect.nIDClassName == -1 || effect.nIDClassName == archetype.Idx);
    }

    public bool SupportsPowerLocalChanceMods => Id != PlannerRulesetId.Legacy;
    public PlannerCombatContext ResolveStaticCombatContext(ConfigData? config)
    {
        var evaluation = BuildEvaluationScope.Current;
        var state = evaluation?.CombatState ?? CombatContextState.TryGetActiveBuildState();
        var requestedRelativeLevel = ConfigData.NormalizeEnemyRelativeLevel(
            state?.EnemyRelativeLevel ?? config?.EnemyRelativeLevel ?? int.MinValue,
            evaluation?.BaseToHitScale ?? config?.ScalingToHit ?? DatabaseAPI.GetClassBaseToHit());
        var isPvp = evaluation?.IsPvp ?? config?.Inc.DisablePvE == true;
        var levelShiftRules = state?.LevelShiftRules ?? CombatContextState.NoLevelShiftRules;
        if (levelShiftRules == int.MinValue)
        {
            levelShiftRules = requestedRelativeLevel >
                              DatabaseAPI.GetLevelShiftEnemyRelativeMaximum(CombatContextState.NoLevelShiftRules)
                ? CombatContextState.IncarnateLevelShiftRules
                : CombatContextState.NoLevelShiftRules;
        }
        levelShiftRules = Math.Clamp(
            levelShiftRules,
            CombatContextState.NoLevelShiftRules,
            CombatContextState.IncarnateLevelShiftRules);
        var selectedRelativeLevel = isPvp
            ? ConfigData.ClampEnemyRelativeLevel(requestedRelativeLevel)
            : CombatContextState.ClampEnemyRelativeLevelForRules(requestedRelativeLevel, levelShiftRules);
        var selectedShifts = DatabaseSessionManager.Instance.Current.RuntimePlannerState
            .GetSelectedLevelShifts(evaluation?.Build ?? MidsContext.Character?.CurrentBuild);
        var appliedLevelShift = isPvp
            ? 0
            : levelShiftRules switch
            {
                CombatContextState.AlphaEligibleLevelShiftRules => selectedShifts.Alpha,
                CombatContextState.IncarnateLevelShiftRules =>
                    selectedShifts.Alpha + selectedShifts.Lore + selectedShifts.Destiny,
                _ => 0
            };
        var effectiveRelativeLevel = isPvp
            ? 0
            : ConfigData.ClampEnemyRelativeLevel(selectedRelativeLevel - appliedLevelShift);
        var teamSize = evaluation == null
            ? Math.Clamp(1 + (config?.TeamRoster.Count ?? 0), 1, 8)
            : CombatContextState.GetDerivedTeamSize(state);
        var combatLevel = Math.Clamp(evaluation?.MathLevel + 1 ?? config?.ForceLevel ??
                                     (MidsContext.Character?.Level + 1 ?? 50), 1, 69);
        var hasProviderCombat = DatabaseAPI.HasCombatModifierTables();
        var beginnerToHit = hasProviderCombat ? DatabaseAPI.GetPlayerLevelToHitModifier(combatLevel) : 0f;
        var levelToHitFactor = hasProviderCombat && !isPvp
            ? DatabaseAPI.GetPlayerCombatModifier("to_hit", effectiveRelativeLevel, teamSize)
            : 1f;
        var pvpToHit = hasProviderCombat && isPvp ? DatabaseAPI.GetCombatScalar("pvp_to_hit_mod") : 0f;
        var classBaseToHit = DatabaseAPI.GetClassBaseToHit(evaluation?.Archetype);
        var toHitScale = hasProviderCombat
            ? classBaseToHit + levelToHitFactor - 1f + beginnerToHit + pvpToHit
            : isPvp
                ? classBaseToHit
                : ConfigData.GetStaticRelativeLevelToHit(effectiveRelativeLevel);

        return new PlannerCombatContext
        {
            SelectedEnemyRelativeLevel = selectedRelativeLevel,
            EffectiveEnemyRelativeLevel = effectiveRelativeLevel,
            LevelShiftRules = levelShiftRules,
            AlphaLevelShift = selectedShifts.Alpha,
            LoreLevelShift = selectedShifts.Lore,
            DestinyLevelShift = selectedShifts.Destiny,
            AppliedLevelShift = appliedLevelShift,
            ToHitScale = toHitScale,
            AccuracyScale = DatabaseAPI.GetPlayerCombatModifier("accuracy", effectiveRelativeLevel, teamSize),
            // The server bypasses magnitude and duration combat modifiers for
            // player-versus-player recipients. Effect-level flags and recipient
            // direction are enforced when the contextual result is produced.
            MagnitudeScale = isPvp
                ? 1f
                : DatabaseAPI.GetPlayerCombatModifier("magnitude", effectiveRelativeLevel, teamSize),
            DurationScale = isPvp
                ? 1f
                : DatabaseAPI.GetPlayerCombatModifier("duration", effectiveRelativeLevel, teamSize),
            BeginnerToHitModifier = beginnerToHit,
            TeamSize = teamSize,
            ProfileId = DatabaseAPI.StaticPlannerProfile.ProfileId
        };
    }

    public int ResolveEffectiveCombatDelta(ConfigData? config)
    {
        return ResolveStaticCombatContext(config).EffectiveEnemyRelativeLevel;
    }

    public float GetStaticRelativeLevelToHit(PlannerCombatContext context)
    {
        return context?.ToHitScale ?? DatabaseAPI.GetClassBaseToHit();
    }

    public float GetMinProcChance(float procsPerMinute)
    {
        return procsPerMinute > 0 ? procsPerMinute * 0.015f + 0.05f : 0.05f;
    }

    public float GetMaxProcChance(float procsPerMinute)
    {
        return 0.9f;
    }

    public float CalculateProcProbability(IPower power, IEffect procEffect, float procsPerMinute, float baseProbability)
    {
        if (procsPerMinute <= 0 || power == null)
        {
            return baseProbability;
        }

        var areaFactor = PlannerProcSupport.ResolveProcAreaFactor(power, procEffect, UseHomecomingChainProcAreaFactor);
        var probability = procsPerMinute;

        if (power.PowerType == Enums.ePowerType.Click)
        {
            probability *= PowerMath.ResolveProcRechargeDuration(power) + Math.Max(0f, power.CastTimeReal);
        }
        else
        {
            probability *= PlannerProcSupport.ResolveProcSourceActivatePeriod(power, procEffect);
        }

        probability /= 60f * areaFactor;

        return Math.Max(GetMinProcChance(procsPerMinute), Math.Min(GetMaxProcChance(procsPerMinute), probability));
    }

    private bool UseHomecomingChainProcAreaFactor => Id == PlannerRulesetId.Homecoming;

    public float ApplyChanceModifiers(Character? character, IPower? ownerPower, IEffect procEffect, float probability)
    {
        return ChanceModifierSupport.ApplyChanceModifiers(
            character,
            ownerPower,
            procEffect,
            probability,
            SupportsPowerLocalChanceMods);
    }

    public void ApplyPvpDiminishingReturns(Archetype? archetype, Character.TotalStatistics totals)
    {
        if (totals == null)
        {
            return;
        }

        if (Id == PlannerRulesetId.Homecoming)
        {
            if (archetype == null)
                return;

            // Published classes carry their bound profile. An unpublished editor
            // draft reads the same class table through DatabaseAPI's snapshot.
            var profile = archetype.AttributeProfile ??
                          (DatabaseAPI.TryGetClassAttributeProfile(archetype.ClassName, out var draftProfile)
                              ? draftProfile
                              : throw new InvalidDataException($"Missing PvP curve profile for {archetype.ClassName}."));

            for (var index = 0; index < totals.Def.Length; index++)
            {
                var channel = (Enums.eDamage)index;
                var defenseAttribute = PvpDefenseAttribute(channel);
                if (defenseAttribute != null)
                {
                    totals.Def[index] = ApplyPvpCurve(totals.Def[index], defenseAttribute,
                        profile.DiminishingCurrent, profile.DiminishingCurrentOuter);
                    totals.DefenseDebuffRes[index] = 100f * ApplyPvpCurve(
                        totals.DefenseDebuffRes[index] / 100f, defenseAttribute,
                        profile.DiminishingResistance, profile.DiminishingResistanceOuter);
                }

                var resistanceAttribute = PvpDamageResistanceAttribute(channel);
                if (resistanceAttribute != null)
                    totals.Res[index] = ApplyPvpCurve(totals.Res[index], resistanceAttribute,
                        profile.DiminishingResistance, profile.DiminishingResistanceOuter);
            }

            for (var index = 0; index < totals.DebuffRes.Length; index++)
            {
                var attribute = PvpDebuffResistanceAttribute((Enums.eEffectType)index);
                if (attribute != null)
                    totals.DebuffRes[index] = 100f * ApplyPvpCurve(totals.DebuffRes[index] / 100f,
                        attribute, profile.DiminishingResistance, profile.DiminishingResistanceOuter);
            }

            for (var index = 0; index < totals.MezRes.Length; index++)
            {
                var attribute = PvpMezResistanceAttribute((Enums.eMez)index);
                if (attribute != null)
                    totals.MezRes[index] = 100f * ApplyPvpCurve(totals.MezRes[index] / 100f,
                        attribute, profile.DiminishingResistance, profile.DiminishingResistanceOuter);
            }

            return;
        }

        // Preserve the existing behavior for providers whose PvP curves have
        // not been reviewed against Homecoming's Issue 28 rules.
        for (var index = 0; index < totals.Def.Length; index++)
        {
            totals.Def[index] = PowerMath.Diminish(totals.Def[index], 1.2f, 1f);
        }
    }

    private static float ApplyPvpCurve(float value, string attribute,
        IReadOnlyDictionary<string, float> inner, IReadOnlyDictionary<string, float> outer)
    {
        if (Math.Abs(value) <= float.Epsilon)
            return value;
        if (!inner.TryGetValue(attribute, out var innerScale) ||
            !outer.TryGetValue(attribute, out var outerScale) ||
            !float.IsFinite(innerScale) || !float.IsFinite(outerScale) ||
            innerScale < 0f || outerScale < 0f)
            throw new InvalidDataException($"Missing or invalid PvP diminishing-return curve for {attribute}.");
        return innerScale > 0f && outerScale > 0f
            ? PowerMath.Diminish(value, innerScale, outerScale)
            : value;
    }

    private static string? PvpDamageResistanceAttribute(Enums.eDamage channel) => channel switch
    {
        Enums.eDamage.Smashing or Enums.eDamage.Lethal or Enums.eDamage.Fire or
            Enums.eDamage.Cold or Enums.eDamage.Energy or Enums.eDamage.Negative or
            Enums.eDamage.Toxic or Enums.eDamage.Psionic or Enums.eDamage.Special or
            Enums.eDamage.Unique1 or Enums.eDamage.Unique2 or Enums.eDamage.Unique3 =>
            DatabaseAPI.DamageTypeAttribute(channel),
        _ => null
    };

    private static string? PvpDefenseAttribute(Enums.eDamage channel) => channel switch
    {
        Enums.eDamage.None => "defense",
        Enums.eDamage.Melee => "defense_type.melee_attack",
        Enums.eDamage.Ranged => "defense_type.ranged_attack",
        Enums.eDamage.AoE => "defense_type.aoe_attack",
        Enums.eDamage.Smashing or Enums.eDamage.Lethal or Enums.eDamage.Fire or
            Enums.eDamage.Cold or Enums.eDamage.Energy or Enums.eDamage.Negative or
            Enums.eDamage.Toxic or Enums.eDamage.Psionic =>
            $"defense_type.{DatabaseAPI.DamageTypeAttribute(channel)["damage_type.".Length..]}_attack",
        _ => null
    };

    private static string? PvpDebuffResistanceAttribute(Enums.eEffectType effectType) => effectType switch
    {
        Enums.eEffectType.Accuracy => "accuracy",
        Enums.eEffectType.Defense => "defense",
        Enums.eEffectType.Endurance => "endurance",
        Enums.eEffectType.EnduranceDiscount => "endurance_discount",
        Enums.eEffectType.Fly => "fly",
        Enums.eEffectType.HitPoints => "hit_points",
        Enums.eEffectType.InterruptTime => "interrupt_time",
        Enums.eEffectType.JumpHeight => "jump_height",
        Enums.eEffectType.MovementControl => "movement_control",
        Enums.eEffectType.MovementFriction => "movement_friction",
        Enums.eEffectType.PerceptionRadius => "perception_radius",
        Enums.eEffectType.Range => "range",
        Enums.eEffectType.RechargeTime => "recharge_time",
        Enums.eEffectType.Recovery => "recovery",
        Enums.eEffectType.Regeneration => "regeneration",
        Enums.eEffectType.SpeedFlying => "speed_flying",
        Enums.eEffectType.SpeedJumping => "speed_jumping",
        Enums.eEffectType.SpeedRunning => "speed_running",
        Enums.eEffectType.StealthRadius => "stealth_radius",
        Enums.eEffectType.StealthRadiusPlayer => "stealth_radius_player",
        Enums.eEffectType.ThreatLevel => "threat_level",
        Enums.eEffectType.ToHit => "to_hit",
        _ => null
    };

    private static string? PvpMezResistanceAttribute(Enums.eMez mezType) => mezType switch
    {
        Enums.eMez.Afraid => "afraid",
        Enums.eMez.Confused => "confused",
        Enums.eMez.Held => "held",
        Enums.eMez.Immobilized => "immobilized",
        Enums.eMez.Intangible => "intangible",
        Enums.eMez.Knockback => "knockback",
        Enums.eMez.Knockup => "knockup",
        Enums.eMez.OnlyAffectsSelf => "only_affects_self",
        Enums.eMez.Placate => "placate",
        Enums.eMez.Repel => "repel",
        Enums.eMez.Sleep => "sleep",
        Enums.eMez.Stunned => "stunned",
        Enums.eMez.Taunt => "taunt",
        Enums.eMez.Teleport => "teleport",
        Enums.eMez.Terrorized => "terrorized",
        Enums.eMez.Untouchable => "untouchable",
        _ => null
    };

    public void ApplyFinalCaps(Archetype? archetype, Character.TotalStatistics totals,
        Character.TotalStatistics totalsCapped, int? zeroBasedLevel = null)
    {
        if (totals == null || totalsCapped == null)
        {
            return;
        }

        var hitPointCap = DatabaseAPI.GetClassHitPointCap(archetype, zeroBasedLevel);
        var damageCap = DatabaseAPI.GetClassDamageCap(archetype, zeroBasedLevel);
        var rechargeCap = DatabaseAPI.GetClassRechargeCap(archetype, zeroBasedLevel);
        var regenCap = DatabaseAPI.GetClassRegenCap(archetype, zeroBasedLevel);
        var recoveryCap = DatabaseAPI.GetClassRecoveryCap(archetype, zeroBasedLevel);
        var perceptionCap = DatabaseAPI.GetClassPerceptionCap(archetype, zeroBasedLevel);

        totalsCapped.BuffDam = Math.Min(totalsCapped.BuffDam, damageCap - 1);
        totalsCapped.BuffHaste = Math.Min(totalsCapped.BuffHaste, rechargeCap - 1);
        totalsCapped.HPRegen = Math.Min(totalsCapped.HPRegen, regenCap - 1);
        totalsCapped.EndRec = Math.Min(totalsCapped.EndRec, recoveryCap - 1);
        for (var index = 0; index < totalsCapped.Res.Length; index++)
        {
            var channelCap = DatabaseAPI.GetClassResistanceCap(archetype, (Enums.eDamage)index, zeroBasedLevel);
            totalsCapped.Res[index] = Math.Min(totalsCapped.Res[index], channelCap);
        }

        if (hitPointCap > 0)
        {
            totalsCapped.HPMax = Math.Min(totalsCapped.HPMax, hitPointCap);
            totalsCapped.Absorb = Math.Min(totalsCapped.Absorb, totalsCapped.HPMax);
        }

        totalsCapped.RunSpd = Math.Min(totalsCapped.RunSpd, totals.MaxRunSpd);
        totalsCapped.JumpSpd = Math.Min(totalsCapped.JumpSpd, totals.MaxJumpSpd);
        totalsCapped.FlySpd = Math.Min(totalsCapped.FlySpd, totals.MaxFlySpd);
        totalsCapped.JumpHeight = Math.Min(
            totalsCapped.JumpHeight,
            Statistics.ResolveMovementProfile(archetype, zeroBasedLevel: zeroBasedLevel).MaxJumpHeight);
        totalsCapped.Perception = Math.Min(totalsCapped.Perception, perceptionCap);
    }

    public float GetDisplayedBuffHastePercent(Archetype? archetype, Character.TotalStatistics totals,
        Character.TotalStatistics totalsCapped, bool uncapped, int? zeroBasedLevel = null)
    {
        if (uncapped)
        {
            return (totals.BuffHaste + 1) * 100f;
        }

        var rechargeCap = DatabaseAPI.GetClassRechargeCap(archetype, zeroBasedLevel) * 100f;
        return Math.Min(rechargeCap, (totalsCapped.BuffHaste + 1) * 100f);
    }

    public float GetDisplayedBuffDamagePercent(Archetype? archetype, Character.TotalStatistics totals,
        Character.TotalStatistics totalsCapped, bool uncapped, int? zeroBasedLevel = null)
    {
        if (uncapped)
        {
            return (totals.BuffDam + 1) * 100f;
        }

        var damageCap = DatabaseAPI.GetClassDamageCap(archetype, zeroBasedLevel) * 100f;
        return Math.Min(damageCap, (totalsCapped.BuffDam + 1) * 100f);
    }

    private static bool IsClickPower(IPower power)
    {
        return power is { PowerType: Enums.ePowerType.Click, ClickBuff: false };
    }
}
