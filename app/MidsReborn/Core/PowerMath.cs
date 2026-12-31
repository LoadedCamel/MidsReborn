using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

internal static class PowerMath
{
    private const float HalfPi = (float)(Math.PI / 2d);

    public static float ApplyCombinedStrength(float baseValue, float localFactor, float externalStrength)
    {
        return baseValue * (localFactor + externalStrength);
    }

    public static float ApplyCombinedDivisor(float baseValue, float localFactor, float externalStrength)
    {
        var divisor = localFactor + externalStrength;
        return divisor > float.Epsilon ? baseValue / divisor : baseValue;
    }

    public static float ResolveProcRechargeDuration(IPower power)
    {
        if (power is Power { ProcRechargeDuration: { } activationDuration })
            return activationDuration;

        if (power.BaseRechargeTime <= float.Epsilon)
            return 0f;

        // A raw catalog power has no evaluation state or external buffs.
        return power.RechargeTime > float.Epsilon
            ? power.RechargeTime
            : power.BaseRechargeTime;
    }

    public static float CalculateAccuracy(
        float basePowerAccuracy,
        float localAccuracyStrength,
        float externalAccuracyStrength,
        float baseToHit,
        float toHitModifier,
        float combatAccuracyScale = 1f,
        Archetype? archetype = null)
    {
        var innerChance = Math.Clamp(baseToHit + toHitModifier, 0.05f, 0.95f);
        var strength = ClampStrengthFactor(
            1f + localAccuracyStrength + externalAccuracyStrength,
            archetype,
            "accuracy",
            0f,
            float.MaxValue);
        return Math.Clamp(
            basePowerAccuracy * combatAccuracyScale * strength * innerChance,
            0.05f,
            0.95f);
    }

    public static float CalculateContextualBaseAccuracy(float basePowerAccuracy)
    {
        var context = DatabaseAPI.GetPlannerRuleset().ResolveStaticCombatContext(MidsContext.Config);
        return CalculateAccuracy(
            basePowerAccuracy,
            0f,
            0f,
            context.ToHitScale,
            0f,
            context.AccuracyScale);
    }

    public static float CalculateAccuracyContribution(
        float basePowerAccuracy,
        float localAccuracyStrength,
        float externalAccuracyStrength,
        float baseToHit,
        float toHitModifier,
        float sourceAccuracyStrength,
        float sourceToHitModifier,
        float combatAccuracyScale = 1f,
        Archetype? archetype = null)
    {
        var fullValue = CalculateAccuracy(
            basePowerAccuracy,
            localAccuracyStrength,
            externalAccuracyStrength,
            baseToHit,
            toHitModifier,
            combatAccuracyScale,
            archetype);
        var valueWithoutSource = CalculateAccuracy(
            basePowerAccuracy,
            localAccuracyStrength,
            externalAccuracyStrength - sourceAccuracyStrength,
            baseToHit,
            toHitModifier - sourceToHitModifier,
            combatAccuracyScale,
            archetype);
        return fullValue - valueWithoutSource;
    }

    public static float ClampStrengthFactor(
        float value,
        Archetype? archetype,
        string attribute,
        float fallbackMinimum,
        float fallbackMaximum)
    {
        var className = DatabaseAPI.ResolveClassName(archetype);
        var minimum = DatabaseAPI.TryGetClassAttributeStrengthMin(className, attribute, out var sourceMinimum)
            ? sourceMinimum
            : fallbackMinimum;
        var maximum = DatabaseAPI.TryGetClassAttributeStrengthMax(
            className,
            attribute,
            BuildEvaluationScope.Current?.MathLevel ?? MidsContext.MathLevelBase,
            out var sourceMaximum)
            ? sourceMaximum
            : fallbackMaximum;
        return Math.Clamp(value, minimum, Math.Max(minimum, maximum));
    }

    public static void ApplyCombatModifiers(IPower power, PlannerCombatContext context)
    {
        if (power == null || context == null ||
            Math.Abs(context.MagnitudeScale - 1f) <= float.Epsilon &&
            Math.Abs(context.DurationScale - 1f) <= float.Epsilon)
        {
            return;
        }

        foreach (var effect in power.Effects)
        {
            // Server combat modifiers are resolved for the actual recipient.
            // Mids can safely project them only when this effect has an exact
            // enemy recipient; self, ally, pet, and mixed-recipient effects
            // retain their intrinsic values.
            if (effect.ResolveCohort(power) != TargetingExtensions.Cohort.Foe)
            {
                continue;
            }

            if (effect.UseCombatModMagnitude)
            {
                effect.Math_Mag = effect.BuffedMag * context.MagnitudeScale;
            }

            if (effect.UseCombatModDuration)
            {
                effect.Math_Duration = effect.Duration * context.DurationScale;
            }
        }
    }

    public static float Diminish(float value, float innerScale, float outerScale)
    {
        if (Math.Abs(value) <= float.Epsilon)
        {
            return value;
        }

        var magnitude = Math.Abs(value);
        var diminished = magnitude -
                         (float)(Math.Atan(magnitude * innerScale) * outerScale * magnitude / HalfPi);
        return MathF.CopySign(diminished, value);
    }

    public static void ApplyEnhancementDiversification(IPower powerMath)
    {
        powerMath.Accuracy = Enhancement.ApplyED(Enums.eEnhance.Accuracy, powerMath.Accuracy);
        powerMath.EndCost = Enhancement.ApplyED(Enums.eEnhance.EnduranceDiscount, powerMath.EndCost);
        powerMath.InterruptTime = Enhancement.ApplyED(Enums.eEnhance.Interrupt, powerMath.InterruptTime);
        powerMath.Range = Enhancement.ApplyED(Enums.eEnhance.Range, powerMath.Range);
        powerMath.RechargeTime = Enhancement.ApplyED(Enums.eEnhance.RechargeTime, powerMath.RechargeTime);
        foreach (var effect in powerMath.Effects)
        {
            if (effect.isEnhancementEffect)
            {
                continue;
            }

            for (var index = 0; index < Enum.GetValues<Enums.eEffectType>().Length; index++)
            {
                if (effect.EffectType != (Enums.eEffectType)index)
                {
                    continue;
                }

                var enhanceType = Enums.eEnhance.None;
                var effectType = (Enums.eEffectType)index;
                var isMapped = Enums.IsEnumValue(Enum.GetName(effectType.GetType(), effectType), enhanceType);
                var specialAccuracy = false;
                if (!isMapped)
                {
                    if (effect.EffectType == Enums.eEffectType.Enhancement &&
                        effect.ETModifies == Enums.eEffectType.Accuracy)
                    {
                        isMapped = true;
                        specialAccuracy = true;
                    }
                    else if (effect.EffectType == Enums.eEffectType.ResEffect &&
                             effect.ETModifies == Enums.eEffectType.Defense)
                    {
                        isMapped = true;
                    }
                }

                if (!isMapped)
                {
                    continue;
                }

                var scheduleEnhance = !specialAccuracy
                    ? effectType switch
                    {
                        Enums.eEffectType.MezProtect => Enums.eEnhance.Mez,
                        Enums.eEffectType.MezResist => Enums.eEnhance.Mez,
                        _ => (Enums.eEnhance)Enums.StringToFlaggedEnum(
                            Enum.GetName(effectType.GetType(), effectType),
                            enhanceType)
                    }
                    : Enums.eEnhance.Accuracy;
                var diversificationMode = effect.buffMode switch
                {
                    Enums.eBuffMode.Buff => Enums.eBuffDebuff.BuffOnly,
                    Enums.eBuffMode.Debuff => Enums.eBuffDebuff.DeBuffOnly,
                    _ => Enums.eBuffDebuff.Any
                };

                if (effectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect)
                {
                    effect.Math_Mag = Enhancement.ApplyED(
                        scheduleEnhance,
                        effect.Math_Mag,
                        diversificationMode,
                        (int)effect.MezType);
                    effect.Math_Duration = Enhancement.ApplyED(
                        scheduleEnhance,
                        effect.Math_Duration,
                        diversificationMode,
                        (int)effect.MezType);
                }
                else
                {
                    effect.Math_Mag = effectType != Enums.eEffectType.ResEffect ||
                                      effect.ETModifies != Enums.eEffectType.Defense
                        ? Enhancement.ApplyED(scheduleEnhance, effect.Math_Mag, diversificationMode)
                        : Enhancement.ApplyED(Enums.eEnhance.Defense, effect.Math_Mag, diversificationMode);
                }
            }
        }
    }

    public static void ApplyExternalStrength(
        IPower powerMath,
        IPower powerBuffed,
        Enums.BuffsX selfBuffs,
        Archetype? archetype = null)
    {
        for (var index = 0; index < powerMath.Effects.Length && index < powerBuffed.Effects.Length; index++)
        {
            var mathEffect = powerMath.Effects[index];
            var buffedEffect = powerBuffed.Effects[index];
            if (mathEffect.EffectType != Enums.eEffectType.Damage)
            {
                continue;
            }

            var damageIndex = (int)mathEffect.DamageType;
            var externalStrength = powerMath.IgnoreBuff(Enums.eEnhance.Damage) &&
                                   !IgnoresStrength(mathEffect) &&
                                   damageIndex >= 0 && damageIndex < selfBuffs.Damage.Length
                ? selfBuffs.Damage[damageIndex]
                : 0f;
            var localFactor = mathEffect.Math_Mag;
            var evaluatedBase = Math.Abs(localFactor) > float.Epsilon
                ? buffedEffect.Math_Mag / localFactor
                : buffedEffect.Mag;
            var damageAttribute = DatabaseAPI.DamageTypeAttribute(mathEffect.DamageType);
            var damageMaximum = DatabaseAPI.GetClassDamageCap(archetype, mathEffect.DamageType);
            var combinedStrength = ClampStrengthFactor(
                localFactor + externalStrength,
                archetype,
                damageAttribute,
                0.1f,
                damageMaximum > 0f ? damageMaximum : float.MaxValue);
            buffedEffect.Math_Mag = evaluatedBase * combinedStrength;
        }

        for (var index = 0; index < powerMath.Effects.Length && index < powerBuffed.Effects.Length; index++)
        {
            var mathEffect = powerMath.Effects[index];
            var buffedEffect = powerBuffed.Effects[index];
            if (mathEffect.EffectType is not (Enums.eEffectType.Mez or Enums.eEffectType.MezProtect))
            {
                continue;
            }

            var mezIndex = (int)mathEffect.MezType;
            var externalStrength = !IgnoresStrength(mathEffect) &&
                                   mezIndex >= 0 && mezIndex < selfBuffs.Mez.Length
                ? selfBuffs.Mez[mezIndex]
                : 0f;
            var attribute = ResolveMezStrengthAttribute(mathEffect.MezType);

            if (mathEffect.AttribType == Enums.eAttribType.Duration)
            {
                var localFactor = mathEffect.Math_Duration;
                var evaluatedBase = Math.Abs(localFactor) > float.Epsilon
                    ? buffedEffect.Math_Duration / localFactor
                    : buffedEffect.Duration;
                var combinedStrength = string.IsNullOrEmpty(attribute)
                    ? localFactor + externalStrength
                    : ClampStrengthFactor(localFactor + externalStrength, archetype, attribute, 0.1f, float.MaxValue);
                buffedEffect.Math_Duration = evaluatedBase * combinedStrength;
            }
            else
            {
                var localFactor = mathEffect.Math_Mag;
                var evaluatedBase = Math.Abs(localFactor) > float.Epsilon
                    ? buffedEffect.Math_Mag / localFactor
                    : buffedEffect.Mag;
                var combinedStrength = string.IsNullOrEmpty(attribute)
                    ? localFactor + externalStrength
                    : ClampStrengthFactor(localFactor + externalStrength, archetype, attribute, 0.1f, float.MaxValue);
                buffedEffect.Math_Mag = evaluatedBase * combinedStrength;
            }
        }

        if (powerMath.EndCost > float.Epsilon)
        {
            var externalStrength = powerMath.IgnoreBuff(Enums.eEnhance.EnduranceDiscount)
                ? selfBuffs.Effect[(int)Enums.eStatType.BuffEndRdx]
                : 0f;
            var baseEnduranceCost = powerBuffed.EndCost * powerMath.EndCost;
            var combinedStrength = ClampStrengthFactor(
                powerMath.EndCost + externalStrength,
                archetype,
                "endurance_discount",
                0.0001f,
                float.MaxValue);
            powerBuffed.EndCost = combinedStrength > float.Epsilon
                ? baseEnduranceCost / combinedStrength
                : baseEnduranceCost;
        }

        if (powerMath.RechargeTime > float.Epsilon)
        {
            var externalStrength = powerMath.IgnoreBuff(Enums.eEnhance.RechargeTime)
                ? selfBuffs.Effect[(int)Enums.eStatType.Haste]
                : 0f;
            var baseRechargeTime = powerBuffed.RechargeTime * powerMath.RechargeTime;
            var rechargeMaximum = DatabaseAPI.GetClassRechargeCap(archetype);
            if (powerBuffed is Power calculatedPower)
            {
                var localStrength = ClampStrengthFactor(
                    powerMath.RechargeTime,
                    archetype,
                    "recharge_time",
                    0.25f,
                    rechargeMaximum > 0f ? rechargeMaximum : float.MaxValue);
                calculatedPower.ProcRechargeDuration = powerBuffed.BaseRechargeTime <= float.Epsilon
                    ? 0f
                    : powerBuffed.IgnoreStrength
                        ? Math.Max(0f, powerBuffed.RechargeTime)
                        : baseRechargeTime / localStrength;
            }
            var combinedStrength = ClampStrengthFactor(
                powerMath.RechargeTime + externalStrength,
                archetype,
                "recharge_time",
                0.25f,
                rechargeMaximum > 0f ? rechargeMaximum : float.MaxValue);
            powerBuffed.RechargeTime = combinedStrength > float.Epsilon
                ? baseRechargeTime / combinedStrength
                : baseRechargeTime;
        }
    }

    private static string ResolveMezStrengthAttribute(Enums.eMez mezType)
    {
        return mezType switch
        {
            Enums.eMez.Confused => "confused",
            Enums.eMez.Held => "held",
            Enums.eMez.Immobilized => "immobilized",
            Enums.eMez.Knockback => "knockback",
            Enums.eMez.Knockup => "knockup",
            Enums.eMez.OnlyAffectsSelf => "only_affects_self",
            Enums.eMez.Placate => "placate",
            Enums.eMez.Repel => "repel",
            Enums.eMez.Sleep => "sleep",
            Enums.eMez.Stunned => "stunned",
            Enums.eMez.Taunt => "taunt",
            Enums.eMez.Terrorized => "terrorized",
            Enums.eMez.Untouchable => "untouchable",
            Enums.eMez.Teleport => "teleport",
            Enums.eMez.Afraid => "afraid",
            Enums.eMez.Intangible => "intangible",
            _ => string.Empty
        };
    }

    /// <summary>
    /// Server-side BasePower::bIgnoreStrength suppresses character-wide strength modifiers,
    /// but character_AccrueBoosts applies slotted and global boosts afterwards.
    /// </summary>
    public static bool IgnoresStrength(IEffect? effect)
    {
        if (effect == null)
        {
            return false;
        }

        return effect.IgnoreStrength ||
               effect.GetPower()?.IgnoreStrength == true ||
               PlannerProcSupport.IsPlannerProcContributionEffect(effect);
    }

    /// <summary>
    /// Local and global-boost enhancement strength is suppressed only by the AttribMod
    /// template's IgnoreStrength flag (or proc semantics), not by BasePower::bIgnoreStrength.
    /// </summary>
    public static bool IgnoresEnhancementStrength(IEffect? effect)
    {
        if (effect == null)
        {
            return false;
        }

        return effect.IgnoreStrength || PlannerProcSupport.IsPlannerProcContributionEffect(effect);
    }

    public static bool IsStandaloneCarrierDamageEffect(IEffect? effect)
    {
        if (!PlannerProcSupport.IsDirectProcDamageEffect(effect))
        {
            return false;
        }

        var ownerPower = effect.GetPower();
        if (ownerPower == null)
        {
            return false;
        }

        var semanticSource = GlobalBoostPlannerSemantics.ResolveSemanticSourcePower(ownerPower, effect);
        if (semanticSource?.PowerType != Enums.ePowerType.GlobalBoost ||
            string.Equals(ownerPower.FullName, semanticSource.FullName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rawOwnerPower = DatabaseAPI.GetPowerByFullName(ownerPower.FullName);
        return rawOwnerPower != null && !HasHostileBaseDamage(rawOwnerPower);
    }

    private static bool HasHostileBaseDamage(IPower power)
    {
        return power.Effects.Any(effect =>
            effect.EffectType == Enums.eEffectType.Damage &&
            effect.ToWho is not (Enums.eToWho.Self or Enums.eToWho.All) &&
            effect.EffectClass != Enums.eEffectClass.Ignored &&
            effect.PvXInclude() &&
            effect.CanInclude());
    }

    public static bool HasSupplementalEnhancementBuckets(Enums.BuffsX buckets)
    {
        return buckets.Damage.Any(value => Math.Abs(value) > float.Epsilon) ||
               buckets.Defense.Any(value => Math.Abs(value) > float.Epsilon) ||
               buckets.Resistance.Any(value => Math.Abs(value) > float.Epsilon) ||
               buckets.Mez.Any(value => Math.Abs(value) > float.Epsilon) ||
               buckets.Effect.Any(value => Math.Abs(value) > float.Epsilon) ||
               buckets.EffectAux.Any(value => Math.Abs(value) > float.Epsilon);
    }

    public static void MergeBuffBuckets(ref Enums.BuffsX target, Enums.BuffsX source)
    {
        target.MaxEnd += source.MaxEnd;

        for (var index = 0; index < target.Effect.Length && index < source.Effect.Length; index++)
        {
            target.Effect[index] += source.Effect[index];
        }

        for (var index = 0; index < target.EffectAux.Length && index < source.EffectAux.Length; index++)
        {
            target.EffectAux[index] += source.EffectAux[index];
        }

        for (var index = 0; index < target.Mez.Length && index < source.Mez.Length; index++)
        {
            target.Mez[index] += source.Mez[index];
            target.MezRes[index] += source.MezRes[index];
            target.StatusProtection[index] += source.StatusProtection[index];
            target.StatusResistance[index] += source.StatusResistance[index];
        }

        for (var index = 0; index < target.Damage.Length && index < source.Damage.Length; index++)
        {
            target.Damage[index] += source.Damage[index];
            target.Defense[index] += source.Defense[index];
            target.Resistance[index] += source.Resistance[index];
            target.Elusivity[index] += source.Elusivity[index];
            target.DefenseDebuffResistance[index] += source.DefenseDebuffResistance[index];
        }

        for (var index = 0; index < target.DebuffResistance.Length && index < source.DebuffResistance.Length; index++)
        {
            target.DebuffResistance[index] += source.DebuffResistance[index];
        }
    }

    public static void ApplySelfBuffAccuracyPreview(
        IReadOnlyList<IPower?> mathPowers,
        IReadOnlyList<IPower?> buffedPowers,
        Enums.BuffsX selfBuffs,
        float oldBuffAcc,
        float oldToHit,
        Archetype? archetype = null)
    {
        var newBuffAcc = selfBuffs.Effect[(int)Enums.eStatType.BuffAcc];
        var newToHit = selfBuffs.Effect[(int)Enums.eStatType.ToHit];

        if (Math.Abs(newBuffAcc - oldBuffAcc) < float.Epsilon && Math.Abs(newToHit - oldToHit) < float.Epsilon)
        {
            return;
        }

        var combatContext = DatabaseAPI.GetPlannerRuleset().ResolveStaticCombatContext(MidsContext.Config);
        for (var index = 0; index < mathPowers.Count && index < buffedPowers.Count; index++)
        {
            var powerMath = mathPowers[index];
            var powerBuffed = buffedPowers[index];
            if (powerMath == null || powerBuffed == null)
            {
                continue;
            }

            var effectiveOldToHit = powerMath.IgnoreBuff(Enums.eEnhance.ToHit) ? oldToHit : 0f;
            var effectiveNewToHit = powerMath.IgnoreBuff(Enums.eEnhance.ToHit) ? newToHit : 0f;
            var effectiveOldAcc = powerMath.IgnoreBuff(Enums.eEnhance.Accuracy) ? oldBuffAcc : 0f;
            var effectiveNewAcc = powerMath.IgnoreBuff(Enums.eEnhance.Accuracy) ? newBuffAcc : 0f;

            var basePowerAccuracy = ResolveBasePowerAccuracy(powerMath);
            if (basePowerAccuracy > float.Epsilon)
            {
                powerBuffed.Accuracy = CalculateAccuracy(
                    basePowerAccuracy,
                    powerMath.Accuracy,
                    effectiveNewAcc,
                    combatContext.ToHitScale,
                    effectiveNewToHit,
                    combatContext.AccuracyScale,
                    archetype);
            }
            else
            {
                var oldAccuracyFactor = CalculateAccuracy(
                    1f, powerMath.Accuracy, effectiveOldAcc,
                    combatContext.ToHitScale, effectiveOldToHit,
                    combatContext.AccuracyScale, archetype);
                var newAccuracyFactor = CalculateAccuracy(
                    1f, powerMath.Accuracy, effectiveNewAcc,
                    combatContext.ToHitScale, effectiveNewToHit,
                    combatContext.AccuracyScale, archetype);
                if (Math.Abs(oldAccuracyFactor) > float.Epsilon)
                    powerBuffed.Accuracy = Math.Clamp(
                        powerBuffed.Accuracy * newAccuracyFactor / oldAccuracyFactor,
                        0.05f,
                        0.95f);
            }

            var oldAccuracyMultFactor = ClampStrengthFactor(
                1f + powerMath.Accuracy + effectiveOldAcc,
                archetype,
                "accuracy",
                0f,
                float.MaxValue);
            var newAccuracyMultFactor = ClampStrengthFactor(
                1f + powerMath.Accuracy + effectiveNewAcc,
                archetype,
                "accuracy",
                0f,
                float.MaxValue);
            if (Math.Abs(oldAccuracyMultFactor) < float.Epsilon)
            {
                powerBuffed.AccuracyMult = 0f;
                continue;
            }

            powerBuffed.AccuracyMult *= newAccuracyMultFactor / oldAccuracyMultFactor;
        }
    }

    private static float ResolveBasePowerAccuracy(IPower power)
    {
        if (power.PowerIndex >= 0 &&
            DatabaseAPI.Database.Power != null &&
            power.PowerIndex < DatabaseAPI.Database.Power.Length)
        {
            return DatabaseAPI.Database.Power[power.PowerIndex].Accuracy;
        }

        return 0f;
    }

    public static void ApplySupplementalEnhancementBuckets(
        ref IPower? powerMath,
        ref IPower? powerBuffed,
        Enums.BuffsX supplementalEnhance,
        Enums.BuffsX selfBuffs,
        Archetype? archetype,
        bool preserveEvaluatedMagnitudes = false)
    {
        if (powerMath == null || powerBuffed == null)
        {
            return;
        }

        var oldAccuracy = powerMath.Accuracy;
        var oldEndCost = powerMath.EndCost;
        var oldInterruptTime = powerMath.InterruptTime;
        var oldRange = powerMath.Range;
        var oldRechargeTime = powerMath.RechargeTime;

        var allowAccuracy = powerMath.IgnoreEnhancement(Enums.eEnhance.Accuracy);
        var allowRecharge = powerMath.IgnoreEnhancement(Enums.eEnhance.RechargeTime);
        var allowEnduranceDiscount = powerMath.IgnoreEnhancement(Enums.eEnhance.EnduranceDiscount);

        for (var effectIndex = 0; effectIndex < supplementalEnhance.Effect.Length; effectIndex++)
        {
            var effectType = (Enums.eEffectType)effectIndex;
            switch (effectType)
            {
                case Enums.eEffectType.Accuracy:
                    if (allowAccuracy)
                    {
                        powerMath.Accuracy += supplementalEnhance.Effect[effectIndex];
                    }

                    break;

                case Enums.eEffectType.EnduranceDiscount:
                    if (allowEnduranceDiscount)
                    {
                        powerMath.EndCost += supplementalEnhance.Effect[effectIndex];
                    }

                    break;

                case Enums.eEffectType.InterruptTime:
                    EnhancementPolicyAxes.ApplyInterruptEnhancement(powerMath, supplementalEnhance.Effect[effectIndex]);
                    break;

                case Enums.eEffectType.Range:
                    EnhancementPolicyAxes.ApplyRangeEnhancement(powerMath, supplementalEnhance.Effect[effectIndex]);
                    break;

                case Enums.eEffectType.RechargeTime:
                    if (allowRecharge)
                    {
                        powerMath.RechargeTime += supplementalEnhance.Effect[effectIndex];
                    }

                    break;

                default:
                    for (var powerEffectIndex = 0; powerEffectIndex < powerMath.Effects.Length && powerEffectIndex < powerBuffed.Effects.Length; powerEffectIndex++)
                    {
                        if (!powerMath.Effects[powerEffectIndex].Buffable ||
                            powerMath.Effects[powerEffectIndex].EffectType != effectType ||
                            IgnoresEnhancementStrength(powerMath.Effects[powerEffectIndex]))
                        {
                            continue;
                        }

                        var mathEffect = powerMath.Effects[powerEffectIndex];
                        var buffedEffect = powerBuffed.Effects[powerEffectIndex];
                        var oldMagnitudeFactor = mathEffect.Math_Mag;
                        var oldDurationFactor = mathEffect.Math_Duration;
                        // Pet previews have already left the recipient calculation context.
                        // Recover their evaluated base instead of reading the owner's class tables.
                        var oldExternalMagnitude = effectType switch
                        {
                            Enums.eEffectType.Damage when powerMath.IgnoreBuff(Enums.eEnhance.Damage) &&
                                                               !IgnoresStrength(mathEffect) =>
                                selfBuffs.Damage[(int)mathEffect.DamageType],
                            Enums.eEffectType.Mez or Enums.eEffectType.MezProtect when
                                !IgnoresStrength(mathEffect) && mathEffect.AttribType != Enums.eAttribType.Duration =>
                                selfBuffs.Mez[(int)mathEffect.MezType],
                            _ => 0f
                        };
                        var oldExternalDuration = effectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect &&
                                                  !IgnoresStrength(mathEffect) &&
                                                  mathEffect.AttribType == Enums.eAttribType.Duration
                            ? selfBuffs.Mez[(int)mathEffect.MezType]
                            : 0f;
                        var oldCombinedMagnitude = ResolveCombinedEffectStrength(
                            mathEffect,
                            oldMagnitudeFactor + oldExternalMagnitude,
                            archetype);
                        var oldCombinedDuration = ResolveCombinedEffectStrength(
                            mathEffect,
                            oldDurationFactor + oldExternalDuration,
                            archetype);
                        var baseMagnitude = preserveEvaluatedMagnitudes && Math.Abs(oldCombinedMagnitude) > float.Epsilon
                            ? buffedEffect.Math_Mag / oldCombinedMagnitude
                            : buffedEffect.Mag;
                        var baseDuration = preserveEvaluatedMagnitudes && Math.Abs(oldCombinedDuration) > float.Epsilon
                            ? buffedEffect.Math_Duration / oldCombinedDuration
                            : buffedEffect.Duration;
                        var durationAdjustment = 0f;
                        var magnitudeAdjustment = 0f;

                        switch (effectType)
                        {
                            case Enums.eEffectType.Damage:
                                magnitudeAdjustment = supplementalEnhance.Damage[(int)mathEffect.DamageType];
                                break;

                            case Enums.eEffectType.Defense:
                                magnitudeAdjustment = supplementalEnhance.Defense[(int)mathEffect.DamageType];
                                break;

                            case Enums.eEffectType.Mez:
                            case Enums.eEffectType.MezProtect:
                                if (mathEffect.AttribType == Enums.eAttribType.Duration)
                                {
                                    durationAdjustment = supplementalEnhance.Mez[(int)mathEffect.MezType];
                                }
                                else
                                {
                                    magnitudeAdjustment = supplementalEnhance.Mez[(int)mathEffect.MezType];
                                }

                                break;

                            case Enums.eEffectType.Resistance:
                                magnitudeAdjustment = supplementalEnhance.Resistance[(int)mathEffect.DamageType];
                                break;

                            default:
                                if (mathEffect is
                                    {
                                        EffectType: Enums.eEffectType.Enhancement,
                                        ETModifies: Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedJumping or Enums.eEffectType.JumpHeight or Enums.eEffectType.SpeedFlying
                                    })
                                {
                                    magnitudeAdjustment = buffedEffect.Mag > 0
                                        ? supplementalEnhance.Effect[(int)mathEffect.ETModifies]
                                        : supplementalEnhance.EffectAux[(int)mathEffect.ETModifies];
                                }
                                else if (mathEffect.EffectType is Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedJumping or Enums.eEffectType.JumpHeight or Enums.eEffectType.SpeedFlying)
                                {
                                    magnitudeAdjustment = buffedEffect.Mag > 0
                                        ? supplementalEnhance.Effect[(int)mathEffect.EffectType]
                                        : supplementalEnhance.EffectAux[(int)mathEffect.EffectType];
                                }
                                else
                                {
                                    magnitudeAdjustment = supplementalEnhance.Effect[effectIndex];
                                }

                                break;
                        }

                        mathEffect.Math_Mag += magnitudeAdjustment;
                        mathEffect.Math_Duration += durationAdjustment;
                        buffedEffect.Math_Mag = baseMagnitude * ResolveCombinedEffectStrength(
                            mathEffect,
                            mathEffect.Math_Mag + oldExternalMagnitude,
                            archetype);
                        buffedEffect.Math_Duration = baseDuration * ResolveCombinedEffectStrength(
                            mathEffect,
                            mathEffect.Math_Duration + oldExternalDuration,
                            archetype);
                    }

                    break;
            }
        }

        if (Math.Abs(oldAccuracy + 1f) > float.Epsilon && Math.Abs(powerMath.Accuracy + 1f) > float.Epsilon)
        {
            var combatContext = DatabaseAPI.GetPlannerRuleset().ResolveStaticCombatContext(MidsContext.Config);
            var externalAccuracy = powerMath.IgnoreBuff(Enums.eEnhance.Accuracy)
                ? selfBuffs.Effect[(int)Enums.eStatType.BuffAcc]
                : 0f;
            var externalToHit = powerMath.IgnoreBuff(Enums.eEnhance.ToHit)
                ? selfBuffs.Effect[(int)Enums.eStatType.ToHit]
                : 0f;
            var basePowerAccuracy = ResolveBasePowerAccuracy(powerMath);
            if (basePowerAccuracy > float.Epsilon)
            {
                powerBuffed.Accuracy = CalculateAccuracy(
                    basePowerAccuracy,
                    powerMath.Accuracy,
                    externalAccuracy,
                    combatContext.ToHitScale,
                    externalToHit,
                    combatContext.AccuracyScale,
                    archetype);
            }
            var oldStrength = ClampStrengthFactor(
                1f + oldAccuracy + externalAccuracy,
                archetype,
                "accuracy",
                0f,
                float.MaxValue);
            var newStrength = ClampStrengthFactor(
                1f + powerMath.Accuracy + externalAccuracy,
                archetype,
                "accuracy",
                0f,
                float.MaxValue);
            if (Math.Abs(oldStrength) > float.Epsilon)
                powerBuffed.AccuracyMult *= newStrength / oldStrength;
        }

        if (Math.Abs(oldEndCost) > float.Epsilon && Math.Abs(powerMath.EndCost) > float.Epsilon)
        {
            var external = powerMath.IgnoreBuff(Enums.eEnhance.EnduranceDiscount)
                ? selfBuffs.Effect[(int)Enums.eStatType.BuffEndRdx]
                : 0f;
            var oldCombined = ClampStrengthFactor(
                oldEndCost + external, archetype, "endurance_discount", 0.0001f, float.MaxValue);
            var newCombined = ClampStrengthFactor(
                powerMath.EndCost + external, archetype, "endurance_discount", 0.0001f, float.MaxValue);
            powerBuffed.EndCost *= oldCombined / newCombined;
        }

        if (Math.Abs(oldInterruptTime) > float.Epsilon && Math.Abs(powerMath.InterruptTime) > float.Epsilon)
        {
            powerBuffed.InterruptTime *= oldInterruptTime / powerMath.InterruptTime;
        }

        if (Math.Abs(oldRange) > float.Epsilon)
        {
            powerBuffed.Range *= powerMath.Range / oldRange;
        }

        if (Math.Abs(oldRechargeTime) > float.Epsilon && Math.Abs(powerMath.RechargeTime) > float.Epsilon)
        {
            var external = powerMath.IgnoreBuff(Enums.eEnhance.RechargeTime)
                ? selfBuffs.Effect[(int)Enums.eStatType.Haste]
                : 0f;
            var rechargeMaximum = DatabaseAPI.GetClassRechargeCap(archetype);
            var oldCombined = ClampStrengthFactor(
                oldRechargeTime + external,
                archetype,
                "recharge_time",
                0.25f,
                rechargeMaximum > 0f ? rechargeMaximum : float.MaxValue);
            var newCombined = ClampStrengthFactor(
                powerMath.RechargeTime + external,
                archetype,
                "recharge_time",
                0.25f,
                rechargeMaximum > 0f ? rechargeMaximum : float.MaxValue);
            powerBuffed.RechargeTime *= oldCombined / newCombined;
        }
    }

    private static float ResolveCombinedEffectStrength(
        IEffect effect,
        float value,
        Archetype? archetype)
    {
        if (effect.EffectType == Enums.eEffectType.Damage)
        {
            var damageAttribute = DatabaseAPI.DamageTypeAttribute(effect.DamageType);
            var damageMaximum = DatabaseAPI.GetClassDamageCap(archetype, effect.DamageType);
            return ClampStrengthFactor(
                value,
                archetype,
                damageAttribute,
                0.1f,
                damageMaximum > 0f ? damageMaximum : float.MaxValue);
        }

        if (effect.EffectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect)
        {
            var attribute = ResolveMezStrengthAttribute(effect.MezType);
            if (!string.IsNullOrEmpty(attribute))
                return ClampStrengthFactor(value, archetype, attribute, 0.1f, float.MaxValue);
        }

        return value;
    }
}
