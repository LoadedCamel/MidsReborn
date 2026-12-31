using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Controls.Test;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

/// <summary>Actor-scoped totals, using the same display vocabulary as the character Data View.</summary>
internal static class PetActorTotalsPresentation
{
    internal static float ResistanceCap(string className)
    {
        var cap = DatabaseAPI.GetClassResistanceCap(className);
        return Math.Abs(cap) <= 1.5f ? cap * 100f : cap;
    }

    internal static IReadOnlyList<TotalsValueMetric> BuildMoreTotals(PetActorSnapshot snapshot, DataViewTheme theme)
    {
        var result = new List<TotalsValueMetric>();
        var stats = snapshot.Totals.DisplayStats;
        var totals = snapshot.Totals.Totals;
        var powers = snapshot.BuffedPowers;
        var effects = powers.SelectMany(power => power.Effects).ToArray();
        bool Has(params Enums.eEffectType[] types) => effects.Any(effect => types.Contains(effect.EffectType));
        void Add(string label, float value, string unit, DataViewSemanticColorRole role,
            MidsTotalsGlyph glyph, string tooltip, bool signed = false)
        {
            if (!float.IsFinite(value)) return;
            var text = (signed && value > 0 ? "+" : string.Empty) + DisplayValueFormatter.FormatNumber(value) + unit;
            result.Add(new TotalsValueMetric(label, text, tooltip, glyph,
                role == DataViewSemanticColorRole.Neutral ? theme.Text : DataViewSemanticColors.Resolve(role, theme)));
        }

        Add("Hit Points", stats.HealthHitpointsNumeric(false), "", DataViewSemanticColorRole.Healing,
            MidsTotalsGlyph.QuickRegen, "Maximum hit points of one pet, including the current preview settings.");
        Add("Regen", stats.HealthRegenHPPerSec(false), " HP/s", DataViewSemanticColorRole.Healing,
            MidsTotalsGlyph.QuickRegen, "Health regenerated per second by one pet.");
        if (stats.Absorb != 0 || Has(Enums.eEffectType.Absorb))
            Add("Absorb", stats.Absorb, " HP", DataViewSemanticColorRole.Absorb, MidsTotalsGlyph.SectionDefense,
                "Damage absorption currently granted to this pet.");

        // Keep meaningful zero modifiers visible for powers that can use them.
        if (powers.Any(power => power.Accuracy > 0 && !power.IgnoreStrength))
        {
            Add("To Hit", stats.BuffToHit, "%", DataViewSemanticColorRole.ToHit, MidsTotalsGlyph.StatToHit,
                "To-hit modifier for this pet's powers.", true);
            Add("Accuracy", stats.BuffAccuracy, "%", DataViewSemanticColorRole.ToHit, MidsTotalsGlyph.StatAccuracy,
                "Accuracy modifier for this pet's powers.", true);
        }
        if (Has(Enums.eEffectType.Damage))
        {
            Add("Damage Buff", stats.BuffDamage(false) - 100f, "%", DataViewSemanticColorRole.Damage,
                MidsTotalsGlyph.StatDamage, "Outgoing damage modifier for this pet's attacks.", true);
            Add("Threat", stats.ThreatLevel, "%", DataViewSemanticColorRole.Neutral, MidsTotalsGlyph.StatThreat,
                "Threat scale of this pet, including its class base threat.");
        }
        if (powers.Any(power => power.EndCost > 0) || stats.EnduranceUsage != 0)
        {
            Add("Endurance", stats.EnduranceMaxEnd, " End", DataViewSemanticColorRole.Endurance,
                MidsTotalsGlyph.QuickRecovery, "Maximum endurance of one pet.");
            Add("Recovery", stats.GetEnduranceRecoveryNumeric(false), " End/s", DataViewSemanticColorRole.Endurance,
                MidsTotalsGlyph.QuickRecovery, "Endurance recovered per second by this pet.");
            Add("End Drain", stats.EnduranceUsage, " End/s", DataViewSemanticColorRole.Endurance,
                MidsTotalsGlyph.QuickEndDrain, "Endurance use of powers included in this pet's totals; not an estimated attack rotation.");
            Add("Net End", stats.GetEnduranceRecoveryNet(false), " End/s", DataViewSemanticColorRole.Endurance,
                MidsTotalsGlyph.QuickRecovery, "Recovery minus the endurance use of included powers.", true);
            Add("End Reduct", stats.BuffEndRdx, "%", DataViewSemanticColorRole.Endurance,
                MidsTotalsGlyph.StatEndRdx, "Endurance cost reduction for this pet's powers.");
        }
        // IgnoreBuff's legacy name is inverted: true means this axis accepts buffs.
        var rechargeable = powers.Where(power => power.RechargeTime > 0 &&
            power.PowerType == Enums.ePowerType.Click && !power.IgnoreStrength &&
            power.IgnoreBuff(Enums.eEnhance.RechargeTime)).ToArray();
        if (rechargeable.Length > 0)
            Add("Recharge", stats.BuffHaste(false) - 100f, "%", DataViewSemanticColorRole.Recharge,
                MidsTotalsGlyph.QuickRecharge,
                "Applies to: " + string.Join(", ", rechargeable.Select(power => power.DisplayName).Distinct()) +
                ". Powers that ignore recharge modifiers are excluded.", true);
        if (powers.Any(power => power.Range > 0 && !power.IgnoreStrength && power.IgnoreBuff(Enums.eEnhance.Range)))
            Add("Range", stats.RangePercent, "%", DataViewSemanticColorRole.Range, MidsTotalsGlyph.StatRange,
                "Range modifier for this pet's powers that accept range buffs.", true);

        var measure = MidsContext.Config?.SpeedFormat ?? Enums.eSpeedMeasure.FeetPerSecond;
        var speedUnit = measure switch
        {
            Enums.eSpeedMeasure.MetersPerSecond => " m/s",
            Enums.eSpeedMeasure.MilesPerHour => " mph",
            Enums.eSpeedMeasure.KilometersPerHour => " km/h",
            _ => " ft/s"
        };
        var distanceUnit = measure is Enums.eSpeedMeasure.MetersPerSecond or Enums.eSpeedMeasure.KilometersPerHour ? " m" : " ft";
        if (totals.RunSpd != 0 || Has(Enums.eEffectType.SpeedRunning))
            Add("Run Speed", stats.MovementRunSpeed(measure, false), speedUnit, DataViewSemanticColorRole.Movement,
                MidsTotalsGlyph.StatRange, "This pet's running speed.");
        // Every actor has a base flying speed in the math table, including pets that cannot fly.
        if (effects.Any(effect => effect.EffectType == Enums.eEffectType.Fly && effect.Mag > 0))
            Add("Fly Speed", stats.MovementFlySpeed(measure, false), speedUnit, DataViewSemanticColorRole.Movement,
                MidsTotalsGlyph.StatRange, "This pet's flying speed.");
        if (totals.JumpSpd != 0 || Has(Enums.eEffectType.SpeedJumping))
            Add("Jump Speed", stats.MovementJumpSpeed(measure, false), speedUnit, DataViewSemanticColorRole.Movement,
                MidsTotalsGlyph.StatRange, "This pet's jumping speed.");
        if (totals.JumpHeight != 0 || Has(Enums.eEffectType.JumpHeight))
            Add("Jump Height", stats.MovementJumpHeight(measure), distanceUnit, DataViewSemanticColorRole.Movement,
                MidsTotalsGlyph.StatRange, "This pet's jump height.");

        foreach (var mez in Enum.GetValues<Enums.eMez>().Where(value => value != Enums.eMez.None))
        {
            var index = (int)mez;
            if (index < totals.Mez.Length && (totals.Mez[index] != 0 ||
                effects.Any(effect => effect.EffectType == Enums.eEffectType.MezProtect && effect.MezType == mez)))
                Add(MezSemantics.GetStatusProtectionLabel(mez), Math.Abs(totals.Mez[index]), " mag",
                    DataViewSemanticColorRole.Resistance, MidsTotalsGlyph.SectionResistance,
                    "Status protection currently applied to this pet.");
            if (index < totals.MezRes.Length && (totals.MezRes[index] != 0 ||
                effects.Any(effect => effect.EffectType == Enums.eEffectType.MezResist && effect.MezType == mez)))
                Add(MezSemantics.GetStatusResistanceLabel(mez), totals.MezRes[index], "%",
                    DataViewSemanticColorRole.Resistance, MidsTotalsGlyph.SectionResistance,
                    "Status resistance currently applied to this pet.");
        }
        return result;
    }
}
