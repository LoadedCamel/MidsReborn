using System;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Omni;

namespace Mids_Reborn.Core;

internal static class PetActorBonusAnalyzer
{
    public static IReadOnlyList<PetAppliedBonusEntry> Build(
        Toon toon,
        RealPetActorRosterItem rosterItem,
        PlannerBuildRecipientContext recipient,
        ActorTotalsSnapshot finalTotals,
        IReadOnlyList<ResolvedPetPower> resolvedPowers,
        IReadOnlyList<PetUpgradeOverlay> availableUpgrades,
        PetActorPreviewState previewState,
        IReadOnlyList<IPower> allMathPowers,
        IReadOnlyList<IPower> allBuffedPowers)
    {
        var entries = new List<PetAppliedBonusEntry>();
        var includedIndexes = resolvedPowers
            .Select((resolvedPower, index) => new { resolvedPower, index })
            .Where(entry => PetActorPowerResolver.ShouldIncludeInTotals(entry.resolvedPower, previewState))
            .Select(entry => entry.index)
            .ToArray();

        var ownerExternalPowers = GetOwnerExternalSources(toon, rosterItem, recipient, availableUpgrades, previewState)
            .SelectMany(source => source.Powers)
            .ToArray();
        var setBonusPower = toon.CurrentBuild.GetSetBonusVirtualPower(recipient);
        var calculationExternalPowers = setBonusPower == null
            ? ownerExternalPowers
            : ownerExternalPowers.Concat(new[] { setBonusPower }).ToArray();

        foreach (var overlay in availableUpgrades.Where(overlay => previewState.IsUpgradeApplied(overlay.UpgradePowerFullName)))
        {
            var previewWithoutOverlay = previewState.Clone();
            previewWithoutOverlay.AppliedUpgradePowerFullNames.Remove(overlay.UpgradePowerFullName);
            var withoutOverlay = toon.GeneratePetActorTotalsForAnalysis(rosterItem, previewWithoutOverlay)
                                 ?? CalculateSubsetTotals(recipient.ClassName, includedIndexes, allMathPowers, allBuffedPowers, calculationExternalPowers);
            var entry = CreateEntry(
                $"Upgrade: {overlay.UpgradePowerDisplayName}",
                overlay.UpgradePowerFullName,
                PetAppliedBonusSourceType.UpgradeOverlay,
                finalTotals,
                withoutOverlay);
            if (entry != null)
            {
                entries.Add(entry);
            }
        }

        foreach (var pair in resolvedPowers.Select((resolvedPower, index) => new { resolvedPower, index }))
        {
            if (!includedIndexes.Contains(pair.index))
            {
                continue;
            }

            if (pair.resolvedPower.GrantKind == PetGrantKind.Baseline &&
                pair.resolvedPower.Power.PowerType is not (Enums.ePowerType.Auto_ or Enums.ePowerType.Toggle) &&
                !pair.resolvedPower.IsSelfClickBuff)
            {
                continue;
            }

            PetAppliedBonusSourceType? sourceType = pair.resolvedPower.Power.PowerType switch
            {
                Enums.ePowerType.Auto_ or Enums.ePowerType.Toggle => PetAppliedBonusSourceType.PetAutoToggle,
                Enums.ePowerType.Click when pair.resolvedPower.IsSelfClickBuff => PetAppliedBonusSourceType.PetClickBuff,
                _ => null
            };

            if (sourceType == null)
            {
                continue;
            }

            var withoutPreview = previewState.Clone();
            if (pair.resolvedPower.IncludeInTotalsByDefault)
                withoutPreview.ExcludedPetAutoToggleFullNames.Add(pair.resolvedPower.Power.FullName);
            else
                withoutPreview.IncludedPetSelfClickFullNames.Remove(pair.resolvedPower.Power.FullName);
            var withoutPower = toon.GeneratePetActorTotalsForAnalysis(rosterItem, withoutPreview)
                ?? CalculateSubsetTotals(recipient.ClassName, includedIndexes.Where(index => index != pair.index), allMathPowers, allBuffedPowers, calculationExternalPowers);
            var entry = CreateEntry(
                $"{pair.resolvedPower.Power.DisplayName}",
                pair.resolvedPower.Power.FullName,
                sourceType.Value,
                finalTotals,
                withoutPower);
            if (entry != null)
            {
                entries.Add(entry);
            }
        }

        var directExternalBaseline = PetActorMath.Calculate(recipient.ClassName, Array.Empty<IPower>(), Array.Empty<IPower>(), Array.Empty<IPower>());

        foreach (var setBonusSource in toon.CurrentBuild.GetSetBonusPowers(recipient)
                     .GroupBy(power => power.FullName, StringComparer.OrdinalIgnoreCase)
                     .Select(group => new
                     {
                         SourceName = $"Set Bonus: {group.First().DisplayName}",
                         SourceFullName = group.Key,
                         Powers = group.ToArray()
                     }))
        {
            var withSource = PetActorMath.Calculate(recipient.ClassName, Array.Empty<IPower>(), Array.Empty<IPower>(), setBonusSource.Powers);
            var entry = CreateEntry(setBonusSource.SourceName, setBonusSource.SourceFullName, PetAppliedBonusSourceType.SetBonus, withSource, directExternalBaseline);
            if (entry != null)
            {
                entries.Add(entry);
            }
        }

        foreach (var ownerSource in GetOwnerExternalSources(toon, rosterItem, recipient, availableUpgrades, previewState))
        {
            var withSource = PetActorMath.Calculate(recipient.ClassName, Array.Empty<IPower>(), Array.Empty<IPower>(), ownerSource.Powers);
            var entry = CreateEntry(ownerSource.SourceName, ownerSource.SourceFullName, PetAppliedBonusSourceType.OwnerAuraOrBuff, withSource, directExternalBaseline);
            if (entry != null)
            {
                entries.Add(entry);
            }
        }

        return entries
            .OrderBy(entry => entry.SourceType)
            .ThenBy(entry => entry.SourceName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static ActorTotalsSnapshot CalculateSubsetTotals(
        string className,
        IEnumerable<int> includedIndexes,
        IReadOnlyList<IPower> allMathPowers,
        IReadOnlyList<IPower> allBuffedPowers,
        IEnumerable<IPower> externalPowers)
    {
        var selectedIndexes = includedIndexes.ToArray();
        var includedMathPowers = selectedIndexes
            .Select(index => PetActorMath.CreateEnhancementSourcePower(allBuffedPowers[index]))
            .ToArray();
        var includedBuffedPowers = selectedIndexes
            .Select(index => allBuffedPowers[index])
            .ToArray();
        return PetActorMath.Finalize(
            className,
            allMathPowers,
            allBuffedPowers,
            externalPowers,
            includedMathPowers,
            includedBuffedPowers).Totals!;
    }

    private static IEnumerable<(string SourceName, string SourceFullName, IReadOnlyList<IPower> Powers)> GetOwnerExternalSources(
        Toon toon,
        RealPetActorRosterItem rosterItem,
        PlannerBuildRecipientContext recipient,
        IReadOnlyList<PetUpgradeOverlay> availableUpgrades,
        PetActorPreviewState previewState)
    {
        foreach (var source in PetActorExternalPowerResolver.GetOwnerExternalSources(
                     toon,
                     rosterItem,
                     recipient,
                     availableUpgrades,
                     previewState))
        {
            yield return (source.SourceName, source.SourceFullName, source.Powers);
        }
    }

    private static PetAppliedBonusEntry? CreateEntry(
        string sourceName,
        string sourceFullName,
        PetAppliedBonusSourceType sourceType,
        ActorTotalsSnapshot withSource,
        ActorTotalsSnapshot withoutSource)
    {
        var deltas = BuildDeltaList(withSource, withoutSource)
            .Where(delta => Math.Abs(delta.Delta) > 0.01f)
            .ToArray();
        if (deltas.Length == 0)
        {
            return null;
        }

        var summary = string.Join(", ", deltas.Take(3).Select(delta => delta.ToDisplayString()));
        var tooltip = string.Join("\r\n", deltas.Select(delta => delta.ToDisplayString()));

        return new PetAppliedBonusEntry
        {
            SourceName = sourceName,
            SourceFullName = sourceFullName,
            SourceType = sourceType,
            StatDeltas = deltas,
            Summary = summary,
            Tooltip = tooltip
        };
    }

    private static IReadOnlyList<PetAppliedBonusStatDelta> BuildDeltaList(ActorTotalsSnapshot withSource, ActorTotalsSnapshot withoutSource)
    {
        var deltas = new List<PetAppliedBonusStatDelta>();
        void Add(string name, float value, string suffix, Enums.eEffectType effectType = Enums.eEffectType.None)
        {
            if (Math.Abs(value) <= 0.01f)
            {
                return;
            }

            deltas.Add(new PetAppliedBonusStatDelta
            {
                StatName = name,
                EffectType = effectType,
                Delta = value,
                Suffix = suffix
            });
        }

        var withDisplay = withSource.DisplayStats;
        var withoutDisplay = withoutSource.DisplayStats;
        var withTotals = withSource.Totals;
        var withoutTotals = withoutSource.Totals;

        Add("Hit Points", withDisplay.HealthHitpointsNumeric(false) - withoutDisplay.HealthHitpointsNumeric(false), string.Empty, Enums.eEffectType.HitPoints);
        Add("Regen", withDisplay.HealthRegenHPPerSec(false) - withoutDisplay.HealthRegenHPPerSec(false), " HP/s", Enums.eEffectType.Regeneration);
        Add("Recovery", withDisplay.GetEnduranceRecoveryNumeric(false) - withoutDisplay.GetEnduranceRecoveryNumeric(false), " End/s", Enums.eEffectType.Recovery);
        Add("Absorb", withTotals.Absorb - withoutTotals.Absorb, string.Empty, Enums.eEffectType.Absorb);
        Add("ToHit", withDisplay.BuffToHit - withoutDisplay.BuffToHit, "%", Enums.eEffectType.ToHit);
        Add("Accuracy", withDisplay.BuffAccuracy - withoutDisplay.BuffAccuracy, "%", Enums.eEffectType.Accuracy);
        Add("Damage", (withTotals.BuffDam - withoutTotals.BuffDam) * 100f, "%", Enums.eEffectType.DamageBuff);
        Add("EndRdx", withDisplay.BuffEndRdx - withoutDisplay.BuffEndRdx, "%", Enums.eEffectType.EnduranceDiscount);
        Add("Recharge", (withTotals.BuffHaste - withoutTotals.BuffHaste) * 100f, "%", Enums.eEffectType.RechargeTime);
        Add("Range", withDisplay.RangePercent - withoutDisplay.RangePercent, "%", Enums.eEffectType.Range);
        Add("Threat", withDisplay.ThreatLevel - withoutDisplay.ThreatLevel, "%");

        foreach (var damageType in new[]
                 {
                     (Label: "Smashing", DamageType: Enums.eDamage.Smashing),
                     (Label: "Lethal", DamageType: Enums.eDamage.Lethal),
                     (Label: "Fire", DamageType: Enums.eDamage.Fire),
                     (Label: "Cold", DamageType: Enums.eDamage.Cold),
                     (Label: "Energy", DamageType: Enums.eDamage.Energy),
                     (Label: "Negative", DamageType: Enums.eDamage.Negative),
                     (Label: "Toxic", DamageType: Enums.eDamage.Toxic),
                     (Label: "Psionic", DamageType: Enums.eDamage.Psionic)
                 })
        {
            Add($"{damageType.Label} Def", withDisplay.Defense((int)damageType.DamageType) - withoutDisplay.Defense((int)damageType.DamageType), "%", Enums.eEffectType.Defense);
            Add($"{damageType.Label} Res", withDisplay.DamageResistance((int)damageType.DamageType, false) - withoutDisplay.DamageResistance((int)damageType.DamageType, false), "%", Enums.eEffectType.Resistance);
        }

        Add("Run Speed", withTotals.RunSpd - withoutTotals.RunSpd, " ft/s", Enums.eEffectType.SpeedRunning);
        Add("Fly Speed", withTotals.FlySpd - withoutTotals.FlySpd, " ft/s", Enums.eEffectType.SpeedFlying);
        Add("Jump Speed", withTotals.JumpSpd - withoutTotals.JumpSpd, " ft/s", Enums.eEffectType.SpeedJumping);
        Add("Jump Height", withTotals.JumpHeight - withoutTotals.JumpHeight, " ft", Enums.eEffectType.JumpHeight);
        Add("Perception", withTotals.Perception - withoutTotals.Perception, " ft");

        return deltas;
    }
}
