using Mids_Reborn.Core;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

/// <summary>
/// Player-facing color vocabulary used throughout the Data View.  These hues
/// follow the City of Heroes enhancement/combat vocabulary while preserving
/// enough luminance for every built-in dark Mids theme.
/// </summary>
internal enum DataViewSemanticColorRole
{
    Neutral,
    Damage,
    Healing,
    Absorb,
    Endurance,
    Defense,
    DefenseDebuff,
    Resistance,
    ResistanceDebuff,
    ToHit,
    ToHitDebuff,
    Recharge,
    Range,
    ControlHold,
    ControlImmobilize,
    ControlFear,
    ControlConfuse,
    ControlSleep,
    ControlStun,
    ControlKnock,
    Control,
    Movement,
    Summon,
    Revive,
    Buff,
    Debuff
}

internal enum EnhancementDiversificationBand
{
    None,
    StageOne,
    StageTwo,
    StageThree
}

internal static class DataViewSemanticColors
{
    internal static Color HealingBase => Color.FromArgb(46, 139, 71);
    internal static Color HealingEnhanced => Color.FromArgb(114, 217, 75);
    internal static Color HealingProc => Color.FromArgb(183, 239, 53);
    internal static Color AbsorbComposition => Color.White;

    internal static Color Resolve(DataViewSemanticColorRole role, DataViewTheme theme) => role switch
    {
        // CoH combat feedback: outgoing damage is orange/red and healing is green.
        DataViewSemanticColorRole.Damage => Color.FromArgb(244, 111, 74),
        DataViewSemanticColorRole.Healing => Color.FromArgb(99, 221, 145),
        // CoH renders absorb as a gray health-bar overlay with white grant text;
        // use the light neutral family rather than generic MMO shield blue.
        DataViewSemanticColorRole.Absorb => Color.Gainsboro,

        // CoH stat/enhancement families: endurance blue/cyan, defense/resistance
        // lavender, to-hit sand/bronze, recharge ash, and range moss.
        DataViewSemanticColorRole.Endurance => Color.FromArgb(92, 178, 245),
        DataViewSemanticColorRole.Defense => Color.FromArgb(191, 163, 246),
        DataViewSemanticColorRole.DefenseDebuff => Color.FromArgb(158, 106, 220),
        DataViewSemanticColorRole.Resistance => Color.FromArgb(210, 184, 246),
        DataViewSemanticColorRole.ResistanceDebuff => Color.FromArgb(205, 116, 180),
        DataViewSemanticColorRole.ToHit => Color.FromArgb(239, 211, 128),
        DataViewSemanticColorRole.ToHitDebuff => Color.FromArgb(210, 151, 68),
        DataViewSemanticColorRole.Recharge => Color.FromArgb(199, 170, 143),
        DataViewSemanticColorRole.Range => Color.FromArgb(165, 207, 116),

        // CoH control enhancement families retain their familiar separate hues.
        DataViewSemanticColorRole.ControlHold => Color.FromArgb(246, 164, 78),
        DataViewSemanticColorRole.ControlImmobilize => Color.FromArgb(224, 181, 68),
        DataViewSemanticColorRole.ControlFear => Color.FromArgb(211, 108, 139),
        DataViewSemanticColorRole.ControlConfuse => Color.FromArgb(183, 126, 231),
        DataViewSemanticColorRole.ControlSleep => Color.FromArgb(199, 207, 218),
        DataViewSemanticColorRole.ControlStun => Color.FromArgb(147, 170, 195),
        DataViewSemanticColorRole.ControlKnock => Color.FromArgb(164, 173, 187),
        DataViewSemanticColorRole.Control => Color.FromArgb(195, 139, 233),

        DataViewSemanticColorRole.Movement => Color.FromArgb(92, 207, 213),
        DataViewSemanticColorRole.Summon => Color.FromArgb(83, 207, 185),
        DataViewSemanticColorRole.Revive => Color.FromArgb(247, 215, 107),
        DataViewSemanticColorRole.Buff => Color.FromArgb(121, 213, 125),
        DataViewSemanticColorRole.Debuff => Color.FromArgb(239, 111, 132),
        _ => ResolveThemeColor(theme.ValueText, theme.Text, Color.WhiteSmoke)
    };

    internal static Color ResolveEdBand(EnhancementDiversificationBand band, DataViewTheme theme) => band switch
    {
        EnhancementDiversificationBand.StageOne => Color.FromArgb(103, 211, 123),
        EnhancementDiversificationBand.StageTwo => Color.FromArgb(245, 201, 76),
        EnhancementDiversificationBand.StageThree => Color.FromArgb(237, 91, 91),
        _ => ResolveThemeColor(theme.Text, theme.ValueText, Color.WhiteSmoke)
    };

    internal static Color EdApplied => Color.FromArgb(103, 211, 123);
    internal static Color EdLost => Color.FromArgb(210, 69, 73);

    internal static DataViewSemanticColorRole ForEffect(
        Enums.eEffectType effectType,
        Enums.eEffectType modifies,
        Enums.eMez mezType,
        int direction)
    {
        if (effectType is Enums.eEffectType.Enhancement or Enums.eEffectType.ResEffect &&
            modifies != Enums.eEffectType.None)
        {
            return ForEffect(modifies, Enums.eEffectType.None, mezType, direction);
        }

        return effectType switch
        {
            Enums.eEffectType.Damage or Enums.eEffectType.DamageBuff =>
                direction < 0 && effectType == Enums.eEffectType.DamageBuff
                    ? DataViewSemanticColorRole.Debuff
                    : DataViewSemanticColorRole.Damage,
            Enums.eEffectType.Heal or Enums.eEffectType.HitPoints or Enums.eEffectType.Regeneration =>
                direction < 0 ? DataViewSemanticColorRole.Debuff : DataViewSemanticColorRole.Healing,
            Enums.eEffectType.Absorb =>
                direction < 0 ? DataViewSemanticColorRole.Debuff : DataViewSemanticColorRole.Absorb,
            Enums.eEffectType.Endurance or Enums.eEffectType.EnduranceDiscount or Enums.eEffectType.Recovery =>
                direction < 0 ? DataViewSemanticColorRole.Debuff : DataViewSemanticColorRole.Endurance,
            Enums.eEffectType.Defense or Enums.eEffectType.Elusivity =>
                direction < 0 ? DataViewSemanticColorRole.DefenseDebuff : DataViewSemanticColorRole.Defense,
            Enums.eEffectType.Resistance or Enums.eEffectType.MezProtect or Enums.eEffectType.MezResist =>
                direction < 0 ? DataViewSemanticColorRole.ResistanceDebuff : DataViewSemanticColorRole.Resistance,
            Enums.eEffectType.ToHit or Enums.eEffectType.Accuracy =>
                direction < 0 ? DataViewSemanticColorRole.ToHitDebuff : DataViewSemanticColorRole.ToHit,
            Enums.eEffectType.RechargeTime or Enums.eEffectType.RechargePower => DataViewSemanticColorRole.Recharge,
            Enums.eEffectType.Range => DataViewSemanticColorRole.Range,
            Enums.eEffectType.Mez => ForMez(mezType),
            Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedFlying or Enums.eEffectType.SpeedJumping or
                Enums.eEffectType.JumpHeight or Enums.eEffectType.Fly or Enums.eEffectType.Slow or
                Enums.eEffectType.MovementControl or Enums.eEffectType.MovementFriction or
                Enums.eEffectType.MaxRunSpeed or Enums.eEffectType.MaxFlySpeed or Enums.eEffectType.MaxJumpSpeed =>
                DataViewSemanticColorRole.Movement,
            Enums.eEffectType.EntCreate or Enums.eEffectType.EntCreate_x or Enums.eEffectType.GrantPower or
                Enums.eEffectType.ExecutePower or Enums.eEffectType.RevokePower => DataViewSemanticColorRole.Summon,
            _ => direction < 0 ? DataViewSemanticColorRole.Debuff :
                direction > 0 ? DataViewSemanticColorRole.Buff : DataViewSemanticColorRole.Neutral
        };
    }

    internal static DataViewSemanticColorRole ForOutcome(
        PowerOutcomeKind kind,
        string title,
        string primaryText)
    {
        var normalized = title ?? string.Empty;
        if (normalized.Contains("DEFENSE", StringComparison.OrdinalIgnoreCase))
        {
            return DataViewDirectionText.IsDebuff(normalized)
                ? DataViewSemanticColorRole.DefenseDebuff
                : DataViewSemanticColorRole.Defense;
        }
        if (normalized.Contains("RESISTANCE", StringComparison.OrdinalIgnoreCase))
        {
            return DataViewDirectionText.IsDebuff(normalized)
                ? DataViewSemanticColorRole.ResistanceDebuff
                : DataViewSemanticColorRole.Resistance;
        }
        if (normalized.Contains("TO HIT", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("ACCURACY", StringComparison.OrdinalIgnoreCase))
        {
            return DataViewDirectionText.IsDebuff(normalized) ||
                   primaryText?.TrimStart().StartsWith("-", StringComparison.Ordinal) == true
                ? DataViewSemanticColorRole.ToHitDebuff
                : DataViewSemanticColorRole.ToHit;
        }
        if (normalized.Contains("RECHARGE", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.Recharge;
        if (normalized.Contains("RANGE", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.Range;
        if (DataViewDirectionText.IsDebuff(normalized) &&
            (normalized.Contains("RECOVERY", StringComparison.OrdinalIgnoreCase) ||
             normalized.Contains("REGENERATION", StringComparison.OrdinalIgnoreCase)))
        {
            return DataViewSemanticColorRole.Debuff;
        }
        if (normalized.Contains("ENDURANCE", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("RECOVERY", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.Endurance;
        if (normalized.Contains("HEAL", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("REGENERATION", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.Healing;
        if (normalized.Contains("RUN", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("FLY", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("JUMP", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.Movement;

        return kind switch
        {
            PowerOutcomeKind.Damage => DataViewSemanticColorRole.Damage,
            PowerOutcomeKind.Healing or PowerOutcomeKind.Recovery => DataViewSemanticColorRole.Healing,
            PowerOutcomeKind.Absorb => DataViewSemanticColorRole.Absorb,
            PowerOutcomeKind.Endurance => DataViewSemanticColorRole.Endurance,
            PowerOutcomeKind.Control => ForControlTitle(normalized),
            PowerOutcomeKind.Summon or PowerOutcomeKind.TemporarySummon or PowerOutcomeKind.PetUpgrade or
                PowerOutcomeKind.Delivery => DataViewSemanticColorRole.Summon,
            PowerOutcomeKind.Revive => DataViewSemanticColorRole.Revive,
            PowerOutcomeKind.Support when normalized.Contains("DAMAGE", StringComparison.OrdinalIgnoreCase) =>
                DataViewDirectionText.IsDebuff(normalized)
                    ? DataViewSemanticColorRole.Debuff
                    : DataViewSemanticColorRole.Damage,
            PowerOutcomeKind.Support => DataViewDirectionText.IsDebuff(normalized) ||
                                        primaryText?.TrimStart().StartsWith("-", StringComparison.Ordinal) == true
                ? DataViewSemanticColorRole.Debuff
                : DataViewSemanticColorRole.Buff,
            _ => DataViewSemanticColorRole.Neutral
        };
    }

    internal static DataViewSemanticColorRole ForGroup(string title) => title switch
    {
        "Damage" => DataViewSemanticColorRole.Damage,
        "Defense / Resistance" => DataViewSemanticColorRole.Defense,
        "Debuff Resistance" or "Effect Resistance" or "Status Resistance" => DataViewSemanticColorRole.Resistance,
        "Status Protection" => DataViewSemanticColorRole.Control,
        "Healing / Endurance" => DataViewSemanticColorRole.Healing,
        "Status / Special" => DataViewSemanticColorRole.Control,
        "Buff / Debuff" or "Buffs / Debuffs" => DataViewSemanticColorRole.ToHit,
        "Movement" => DataViewSemanticColorRole.Movement,
        "Delivered / Summoned" => DataViewSemanticColorRole.Summon,
        _ => DataViewSemanticColorRole.Neutral
    };

    private static DataViewSemanticColorRole ForMez(Enums.eMez mezType) => mezType switch
    {
        Enums.eMez.Held => DataViewSemanticColorRole.ControlHold,
        Enums.eMez.Immobilized => DataViewSemanticColorRole.ControlImmobilize,
        Enums.eMez.Terrorized or Enums.eMez.Afraid => DataViewSemanticColorRole.ControlFear,
        Enums.eMez.Confused => DataViewSemanticColorRole.ControlConfuse,
        Enums.eMez.Sleep => DataViewSemanticColorRole.ControlSleep,
        Enums.eMez.Stunned => DataViewSemanticColorRole.ControlStun,
        Enums.eMez.Knockback or Enums.eMez.Knockup or Enums.eMez.Repel => DataViewSemanticColorRole.ControlKnock,
        _ => DataViewSemanticColorRole.Control
    };

    private static DataViewSemanticColorRole ForControlTitle(string title)
    {
        if (title.Contains("HOLD", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.ControlHold;
        if (title.Contains("IMMOB", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.ControlImmobilize;
        if (title.Contains("FEAR", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("TERROR", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.ControlFear;
        if (title.Contains("CONFUS", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.ControlConfuse;
        if (title.Contains("SLEEP", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.ControlSleep;
        if (title.Contains("STUN", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.ControlStun;
        if (title.Contains("KNOCK", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("REPEL", StringComparison.OrdinalIgnoreCase)) return DataViewSemanticColorRole.ControlKnock;
        return DataViewSemanticColorRole.Control;
    }

    private static Color ResolveThemeColor(Color primary, Color secondary, Color fallback) =>
        !primary.IsEmpty && primary.A > 0 ? primary :
        !secondary.IsEmpty && secondary.A > 0 ? secondary : fallback;
}
