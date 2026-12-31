using System.Collections.Generic;
using System.Linq;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;

namespace Mids_Reborn.Core;

internal sealed class ActorTotalsCalculationRequest
{
    public string ClassName { get; init; } = string.Empty;
    public Archetype? Archetype { get; init; }
    public required int CombatLevelZeroBased { get; init; }
    public Enums.BuffsX SelfEnhance { get; init; }
    public Enums.BuffsX SelfBuffs { get; init; }
    public IReadOnlyCollection<IPower> IncludedBuffedPowers { get; init; } = Array.Empty<IPower>();
    public bool ApplyPvpDiminishingReturns { get; init; }
}

internal static class ActorTotalsCalculator
{
    public static ActorTotalsSnapshot Calculate(ActorTotalsCalculationRequest request)
    {
        var ruleset = DatabaseAPI.GetPlannerRuleset();
        var totals = new Character.TotalStatistics();
        var totalsCapped = new Character.TotalStatistics();
        totals.Init();
        totalsCapped.Init();
        var movement = Statistics.ResolveMovementProfile(
            request.Archetype,
            request.ClassName,
            request.CombatLevelZeroBased);

        var buffedPowers = request.IncludedBuffedPowers
            .Where(power => power != null)
            .ToArray();

        var canFly = buffedPowers
            .SelectMany(power => power.Effects)
            .Any(effect => effect.EffectType == Enums.eEffectType.Fly && effect.Mag > 0);

        foreach (var power in buffedPowers.Where(power => power.PowerType == Enums.ePowerType.Toggle))
        {
            totals.EndUse += power.ToggleCost;
        }

        var defense = request.SelfBuffs.Defense == null
            ? Array.Empty<float>()
            : (float[])request.SelfBuffs.Defense.Clone();

        if (defense.Length > 0 && Math.Abs(defense[0]) > float.Epsilon)
        {
            for (var index = 1; index < defense.Length; index++)
            {
                defense[index] += defense[0];
            }
        }

        for (var index = 0; index < request.SelfBuffs.Defense.Length; index++)
        {
            totals.Def[index] = defense[index];
            totals.Res[index] = request.SelfBuffs.Resistance[index];
            totals.Elusivity[index] = request.SelfBuffs.Elusivity[index];
            totals.DefenseDebuffRes[index] = request.SelfBuffs.DefenseDebuffResistance[index] * 100f;
        }

        for (var index = 0; index < request.SelfBuffs.StatusProtection.Length; index++)
        {
            totals.Mez[index] = request.SelfBuffs.StatusProtection[index];
            totals.MezRes[index] = request.SelfBuffs.StatusResistance[index] * 100f;
        }

        for (var index = 0; index < request.SelfBuffs.DebuffResistance.Length; index++)
        {
            totals.DebuffRes[index] = request.SelfBuffs.DebuffResistance[index] * 100f;
        }

        totals.EndMax = request.SelfBuffs.MaxEnd;
        totals.BuffAcc = request.SelfEnhance.Effect[(int)Enums.eStatType.BuffAcc] + request.SelfBuffs.Effect[(int)Enums.eStatType.BuffAcc];
        totals.BuffEndRdx = request.SelfEnhance.Effect[(int)Enums.eStatType.BuffEndRdx] +
                            request.SelfBuffs.Effect[(int)Enums.eStatType.BuffEndRdx];
        totals.BuffHaste = request.SelfEnhance.Effect[(int)Enums.eStatType.Haste] + request.SelfBuffs.Effect[(int)Enums.eStatType.Haste];
        totals.BuffToHit = request.SelfBuffs.Effect[(int)Enums.eStatType.ToHit];
        totals.Perception = movement.BasePerception * (1 + request.SelfBuffs.Effect[(int)Enums.eStatType.Perception]);
        totals.StealthPvE = request.SelfBuffs.Effect[(int)Enums.eStatType.StealthPvE];
        totals.StealthPvP = request.SelfBuffs.Effect[(int)Enums.eStatType.StealthPvP];
        totals.ThreatLevel = request.SelfBuffs.Effect[(int)Enums.eStatType.ThreatLevel];
        totals.HPRegen = request.SelfBuffs.Effect[(int)Enums.eStatType.HPRegen];
        totals.EndRec = request.SelfBuffs.Effect[(int)Enums.eStatType.EndRec];
        totals.Absorb = request.SelfBuffs.Effect[(int)Enums.eStatType.Absorb];
        totals.BuffRange = request.SelfBuffs.Effect[(int)Enums.eStatType.Range];

        totals.FlySpd = (1 + Math.Max(request.SelfBuffs.Effect[(int)Enums.eStatType.FlySpeed], -0.9f)) * movement.BaseFlySpeed;
        totals.RunSpd = (1 + Math.Max(request.SelfBuffs.Effect[(int)Enums.eStatType.RunSpeed], -0.9f)) * movement.BaseRunSpeed;
        totals.JumpSpd = (1 + Math.Max(request.SelfBuffs.Effect[(int)Enums.eStatType.JumpSpeed], -0.9f)) * movement.BaseJumpSpeed;
        totals.JumpHeight = (1 + Math.Max(request.SelfBuffs.Effect[(int)Enums.eStatType.JumpHeight], -0.9f)) * movement.BaseJumpHeight;

        totals.MaxFlySpd = movement.MaxFlySpeed + request.SelfBuffs.Effect[(int)Enums.eStatType.MaxFlySpeed] * movement.BaseFlySpeed;
        totals.MaxRunSpd = movement.MaxRunSpeed + request.SelfBuffs.Effect[(int)Enums.eStatType.MaxRunSpeed] * movement.BaseRunSpeed;
        totals.MaxJumpSpd = movement.MaxJumpSpeed + request.SelfBuffs.Effect[(int)Enums.eStatType.MaxJumpSpeed] * movement.BaseJumpSpeed;

        totals.FlySpd = Math.Min(totals.FlySpd, movement.MaxMaxFlySpeed);
        totals.RunSpd = Math.Min(totals.RunSpd, movement.MaxMaxRunSpeed);
        totals.JumpSpd = Math.Min(totals.JumpSpd, movement.MaxMaxJumpSpeed);

        var archetype = request.Archetype ?? DatabaseAPI.GetArchetypeByClassName(request.ClassName);
        totals.HPMax = request.SelfBuffs.Effect[(int)Enums.eStatType.HPMax] +
                       DatabaseAPI.GetClassHitPoints(request.ClassName, request.CombatLevelZeroBased);
        if (!canFly)
        {
            totals.FlySpd = 0;
        }

        var damageBuffSamples = new List<float>();
        var damageSampleLimit = Math.Min(
            (int)Enums.eDamage.Psionic + 1,
            Math.Min(request.SelfEnhance.Damage.Length, request.SelfBuffs.Damage.Length));
        for (var index = (int)Enums.eDamage.Smashing; index < damageSampleLimit; index++)
        {
            damageBuffSamples.Add(request.SelfEnhance.Damage[index] + request.SelfBuffs.Damage[index]);
        }

        if (damageBuffSamples.Count > 0)
        {
            var maxDmgBuff = damageBuffSamples.Max();
            var minDmgBuff = damageBuffSamples.Min();
            var avgDmgBuff = damageBuffSamples.Average();

            if (maxDmgBuff - avgDmgBuff < avgDmgBuff - minDmgBuff)
            {
                totals.BuffDam = maxDmgBuff;
            }
            else if (maxDmgBuff - avgDmgBuff > avgDmgBuff - minDmgBuff && minDmgBuff > 0)
            {
                totals.BuffDam = minDmgBuff;
            }
            else
            {
                totals.BuffDam = maxDmgBuff;
            }
        }

        if (request.ApplyPvpDiminishingReturns &&
            (BuildEvaluationScope.Current?.IsPvp ?? MidsContext.Config.Inc.DisablePvE))
        {
            ruleset.ApplyPvpDiminishingReturns(archetype, totals);
        }

        totalsCapped.Assign(totals);
        if (archetype != null)
        {
            ruleset.ApplyFinalCaps(archetype, totals, totalsCapped, request.CombatLevelZeroBased);
        }

        return new ActorTotalsSnapshot(request.ClassName, totals, totalsCapped);
    }
}
