using Mids_Reborn.Core.Base.Master_Classes;
using System.Globalization;
using System.Linq;
using System;
using System.Collections.Generic;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.UI.Controls;

namespace Mids_Reborn.Core
{
    public static class FastItemBuilder
    {
        public static class Str
        {

            public static string ShortStr(float fontSize, string full, string brief)
            {
                // fontSize == info_DataList.Font.Size
                return fontSize <= 100f / full.Length ? full : brief;
            }

            public static string CapString(string str, int capLength)
            {
                return str.Length >= capLength ? str[..capLength] : str;
            }
        }

        public static PairedListEx.Item GetRankedEffect(int[] index, int id, IPower pBase, IPower pEnh)
        {
            if (index == null || id < 0 || id >= index.Length || pBase?.Effects == null)
            {
                return Fi.FastItem("", 0f, 0f, string.Empty);
            }

            var title = string.Empty;
            var shortFxBase = new Enums.ShortFX();
            var shortFxEnh = new Enums.ShortFX();
            var tag2 = new Enums.ShortFX();
            var suffix = string.Empty;
            var enhancedPower = pEnh ?? pBase;
            var effectIndex = index[id];
            var fx = GetEffectAt(effectIndex, pEnh) ?? GetEffectAt(effectIndex, pBase);
            var enhancedFx = GetEffectAt(effectIndex, enhancedPower) ?? fx;

            var fx2 = id <= 0
                ? null
                : GetEffectAt(index[id - 1], pEnh) ?? GetEffectAt(index[id - 1], pBase);

            if (fx == null || enhancedFx == null)
            {
                return Fi.FastItem("", 0f, 0f, string.Empty);
            }

            if (effectIndex > -1)
            {
                var flag = false;
                var onlySelf = fx.ToWho == Enums.eToWho.Self;
                var onlyTarget = fx.ToWho == Enums.eToWho.Target;
                if (id > 0 && fx2 != null)
                {
                    flag = (fx.EffectType == fx2.EffectType) &
                           (fx.ToWho == Enums.eToWho.Self) &
                           (fx2.ToWho == Enums.eToWho.Self) &
                           (fx.ToWho == Enums.eToWho.Target);
                }

                if (fx.DelayedTime > 5)
                {
                    flag = true;
                }

                var names = Enum.GetNames(typeof(Enums.eEffectTypeShort));
                if (fx.EffectType == Enums.eEffectType.Enhancement)
                {
                    title = fx.ETModifies switch
                    {
                        Enums.eEffectType.EnduranceDiscount => "+EndRdx",
                        Enums.eEffectType.RechargeTime => "+Rechg",
                        Enums.eEffectType.Mez => fx.MezType == Enums.eMez.None
                            ? "+Effects"
                            : $"Enh({Enum.GetName(Enums.eMezShort.None.GetType(), fx.MezType)})",
                        Enums.eEffectType.Defense => "Enh(Def)",
                        Enums.eEffectType.Resistance => "Enh(Res)",
                        _ => Str.CapString(Enum.GetName(fx.ETModifies.GetType(), fx.ETModifies), 7)
                    };

                    shortFxBase.Assign(pBase.GetEffectMagSum(fx.EffectType,
                        fx.ETModifies, fx.DamageType,
                        fx.MezType, false, onlySelf, onlyTarget));

                    shortFxEnh.Assign(enhancedPower.GetEffectMagSum(enhancedFx.EffectType,
                        enhancedFx.ETModifies, enhancedFx.DamageType,
                        enhancedFx.MezType, false, onlySelf, onlyTarget));
                }
                else
                {
                    title = fx.EffectType switch
                    {
                        Enums.eEffectType.Mez => Enums.GetMezName((Enums.eMezShort)fx.MezType),
                        Enums.eEffectType.MezProtect => MezSemantics.GetStatusProtectionLabel(fx.MezType, shortForm: true),
                        Enums.eEffectType.MezResist => MezSemantics.GetStatusResistanceLabel(fx.MezType, shortForm: true),
                        _ => (int)fx.EffectType < names.Length ? names[(int)fx.EffectType] : fx.EffectType.ToString()
                    };
                }

                var temp = string.Empty;
                switch (fx.EffectType)
                {
                    case Enums.eEffectType.HitPoints:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.HitPoints, false, onlySelf,
                            onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.HitPoints, false, onlySelf,
                            onlyTarget));
                        tag2.Assign(shortFxBase);
                        var baseHitPoints = DatabaseAPI.GetClassHitPoints(MidsContext.Archetype);
                        shortFxBase.Sum = (float)(shortFxBase.Sum / (double)baseHitPoints * 100);
                        shortFxEnh.Sum = (float)(shortFxEnh.Sum / (double)baseHitPoints * 100);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Heal:
                        if (fx.BuffedMag <= 1)
                        {
                            temp = $"{fx.BuffedMag:P2}";
                            shortFxBase.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            shortFxEnh.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            tag2.Assign(shortFxBase);
                        }
                        else
                        {
                            shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Heal, false, onlySelf,
                                onlyTarget));
                            shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Heal, false, onlySelf,
                                onlyTarget));
                            var healBaseHitPoints = DatabaseAPI.GetClassHitPoints(MidsContext.Archetype);
                            shortFxBase.Sum =
                                (float)(shortFxBase.Sum / (double)healBaseHitPoints * 100);
                            shortFxEnh.Sum = (float)(shortFxEnh.Sum / (double)healBaseHitPoints * 100);
                            tag2.Assign(shortFxBase);
                        }

                        suffix = "%";
                        break;
                    case Enums.eEffectType.Absorb:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Absorb, false, onlySelf,
                            onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Absorb, false, onlySelf,
                            onlyTarget));
                        var absorbPercent = pBase.Effects
                            .Where(e => e.EffectType == Enums.eEffectType.Absorb)
                            .Any(e => e.DisplayPercentage);
                        tag2.Assign(shortFxBase);
                        suffix = absorbPercent ? "%" : "";
                        break;
                    case Enums.eEffectType.Endurance:
                        if (fx.BuffedMag < -0.01 && fx.BuffedMag > -1)
                        {
                            temp = $"{fx.BuffedMag:P2}";
                            shortFxBase.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            shortFxEnh.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            tag2.Assign(shortFxBase);
                        }
                        else
                        {
                            shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Endurance, false, onlySelf,
                                onlyTarget));
                            shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Endurance, false,
                                onlySelf, onlyTarget));
                            tag2.Assign(shortFxBase);
                        }

                        suffix = "%";
                        break;
                    case Enums.eEffectType.Regeneration:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Regeneration, false, onlySelf,
                            onlyTarget));
                        shortFxBase.Sum *= 100f;
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Regeneration, false, onlySelf,
                            onlyTarget));
                        shortFxEnh.Sum *= 100;
                        tag2.Assign(shortFxBase);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Null:
                        if (fx.BuffedMag < 1)
                        {
                            temp = $"{fx.BuffedMag:P2}";
                            shortFxBase.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            shortFxEnh.Add(index[id], Convert.ToSingle(temp.Replace("%", "")));
                            tag2.Assign(shortFxBase);
                        }
                        else
                        {
                            shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Null, false, onlySelf,
                                onlyTarget));
                            shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Null, false, onlySelf,
                                onlyTarget));
                            tag2.Assign(shortFxBase);
                        }

                        suffix = "%";
                        break;
                    case Enums.eEffectType.ToHit:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.ToHit, false, onlySelf, onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.ToHit, false, onlySelf,
                            onlyTarget));
                        shortFxBase.Sum *= 100f;
                        shortFxEnh.Sum *= 100f;
                        tag2.Assign(shortFxBase);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Fly:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Fly, false, onlySelf, onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Fly, false, onlySelf,
                            onlyTarget));
                        shortFxBase.Sum *= 100f;
                        shortFxEnh.Sum *= 100f;
                        tag2.Assign(shortFxBase);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Recovery:
                        shortFxBase.Assign(pBase.GetEffectMagSum(Enums.eEffectType.Recovery, false, onlySelf,
                            onlyTarget));
                        shortFxEnh.Assign(enhancedPower.GetEffectMagSum(Enums.eEffectType.Recovery, false, onlySelf,
                            onlyTarget));
                        shortFxBase.Sum *= 100f;
                        shortFxEnh.Sum *= 100f;
                        tag2.Assign(shortFxBase);
                        suffix = "%";
                        break;
                    case Enums.eEffectType.Mez when fx.MezType is Enums.eMez.Taunt or Enums.eMez.Placate:
                        shortFxBase.Add(effectIndex, fx.Duration);
                        shortFxEnh.Add(effectIndex, enhancedFx.Duration);
                        tag2.Assign(shortFxBase);
                        suffix = "s";
                        break;

                    // Set list of effects below that are treated as percentages
                    // Base and enhanced values will be multiplied by 100
                    case Enums.eEffectType.DamageBuff:
                    case Enums.eEffectType.Defense:
                    case Enums.eEffectType.Resistance:
                    case Enums.eEffectType.ResEffect:
                    case Enums.eEffectType.Enhancement:
                    case Enums.eEffectType.MezProtect:
                    case Enums.eEffectType.MezResist:
                    case Enums.eEffectType.RechargeTime:
                    case Enums.eEffectType.SpeedFlying:
                    case Enums.eEffectType.SpeedRunning:
                    case Enums.eEffectType.SpeedJumping:
                    case Enums.eEffectType.JumpHeight:
                    case Enums.eEffectType.PerceptionRadius:
                    case Enums.eEffectType.Meter:
                    case Enums.eEffectType.Range:
                    case Enums.eEffectType.MaxFlySpeed:
                    case Enums.eEffectType.MaxRunSpeed:
                    case Enums.eEffectType.MaxJumpSpeed:
                    case Enums.eEffectType.Jumppack:
                    case Enums.eEffectType.GlobalChanceMod:
                        if (fx.EffectType != Enums.eEffectType.Enhancement)
                        {
                            shortFxBase.Add(effectIndex, fx.BuffedMag);
                            shortFxEnh.Add(effectIndex, enhancedFx.BuffedMag);
                        }

                        shortFxBase.Multiply();
                        shortFxEnh.Multiply();

                        tag2.Assign(enhancedPower.GetEffectMagSum(fx.EffectType, false, onlySelf, onlyTarget));
                        break;
                    case Enums.eEffectType.SilentKill:
                        shortFxBase.Add(effectIndex, fx.Absorbed_Duration);
                        shortFxEnh.Add(effectIndex, enhancedFx.Absorbed_Duration);
                        tag2.Assign(shortFxBase);
                        break;
                    default:
                        shortFxBase.Add(effectIndex, fx.BuffedMag);
                        shortFxEnh.Add(effectIndex, enhancedFx.BuffedMag);
                        tag2.Assign(shortFxBase);
                        break;
                }

                if (fx.DisplayPercentage)
                {
                    suffix = "%";
                }

                suffix += fx.ToWho switch
                {
                    Enums.eToWho.Target => " (Tgt)",
                    Enums.eToWho.Self => " (Self)",
                    _ => ""
                };

                if (flag)
                {
                    return Fi.FastItem("", 0f, 0f, string.Empty);
                }
            }

            for (var i = 0; i < shortFxEnh.Index.Length; i++)
            {
                var sFxIdx = shortFxEnh.Index[i];
                if (sFxIdx < 0)
                {
                    continue;
                }

                var effect = GetEffectAt(sFxIdx, pBase) ?? GetEffectAt(sFxIdx, pEnh);
                if (effect == null)
                {
                    continue;
                }

                if (!effect.DisplayPercentage)
                {
                    continue;
                }

                if (shortFxEnh.Value[i] > 1)
                {
                    continue;
                }

                switch (effect.EffectType)
                {
                    case Enums.eEffectType.Absorb:
                        //Fixes the Absorb display to correctly show the percentage
                        shortFxEnh.Sum = float.Parse(shortFxEnh.Sum.ToString("P", CultureInfo.InvariantCulture)
                            .Replace("%", ""));
                        break;
                    case Enums.eEffectType.ToHit:
                        //Fixes the ToHit display to correctly show the percentage
                        var tickCopies = PlannerStackRules.GetPlannerVisibleCopyCount(effect, fx.Ticks);
                        if (tickCopies > 1)
                        {
                            var overage = tickCopies * 0.05f;
                            shortFxEnh.Sum -= overage;
                            shortFxEnh.Sum /= 2;
                        }

                        break;
                    default:
                        shortFxEnh.ReSum();
                        break;
                }

                break;
            }

            // shortFxEnh.index.Length == 0 will occur if all effects of the same kind
            // have non validated conditionals.
            // E.g. -Recovery on Kick if Cross Punch has not been picked.
            var tip = shortFxEnh.Index.Length <= 0
                ? ""
                : BuildTooltipForEffectIndex(shortFxEnh.Index[0], pBase, pEnh);

            if (fx.HasConditions)
            {
                return Fi.FastItem(title, shortFxBase, shortFxEnh, suffix, true, false, fx.Probability < 1,
                    fx.HasConditions, tip);
            }

            return Fi.FastItem(title, shortFxBase, shortFxEnh, suffix, true, false, fx.Probability < 1, false, tip);
        }

        private static IEffect? GetEffectAt(int index, IPower? power)
        {
            return power?.Effects != null && index >= 0 && index < power.Effects.Length
                ? power.Effects[index]
                : null;
        }

        private static string BuildTooltipForEffectIndex(int effectIndex, IPower pBase, IPower? pEnh)
        {
            var tooltipPower = GetEffectAt(effectIndex, pEnh) != null ? pEnh : pBase;
            var tooltipEffect = GetEffectAt(effectIndex, tooltipPower);
            return tooltipPower == null || tooltipEffect == null
                ? string.Empty
                : tooltipPower.BuildTooltipStringAllVectorsEffects(
                    tooltipEffect.EffectType,
                    tooltipEffect.ETModifies,
                    tooltipEffect.DamageType,
                    tooltipEffect.MezType);
        }

        // FastItem/ItemPair constructors
        public static class Fi
        {

            public static PairedListEx.Item FastItem(string title, Enums.ShortFX s1, Enums.ShortFX s2, string suffix,
                Enums.ShortFX tag, IPower basePower)
            {
                return FastItem(title, s1, s2, suffix, false, false, false, false, tag, basePower);
            }

            public static PairedListEx.Item FastItem(string title, float s1, float s2, string suffix, string tip)
            {
                return FastItem(title, s1, s2, suffix, false, false, false, false, tip.Trim());
            }

            public static PairedListEx.Item FastItem(string title, Enums.ShortFX s1, Enums.ShortFX s2, string suffix,
                bool skipBase, bool alwaysShow, bool isChance, bool isSpecial, string tip)
            {
                var iValue = DisplayValueFormatter.FormatNumber(s2.Sum) + suffix;
                PairedListEx.Item iItem;
                if ((Math.Abs(s1.Sum) < float.Epsilon) & !alwaysShow)
                {
                    iItem = new PairedListEx.Item(string.Empty, string.Empty, false);
                }
                else if (Math.Abs(s1.Sum) < float.Epsilon)
                {
                    iItem = new PairedListEx.Item($"{title}:", string.Empty, false);
                }
                else
                {
                    var iAlternate = false;
                    if (Math.Abs(s1.Sum - s2.Sum) > float.Epsilon)
                    {
                        if (!skipBase)
                        {
                            var iValue2 = $"({DisplayValueFormatter.FormatNumber(s2.Sum)}{suffix})";
                            iValue += iValue2.Replace("%", "");
                        }

                        iAlternate = true;
                    }

                    iItem = new PairedListEx.Item(title, iValue, iAlternate, isChance, isSpecial, tip.Trim());
                }

                return iItem;
            }

            public static PairedListEx.Item FastItem(string title, Enums.ShortFX s1, Enums.ShortFX s2, string suffix,
                bool skipBase, bool alwaysShow, bool isChance, bool isSpecial, Enums.ShortFX tag, IPower basePower)
            {
                var iValue = DisplayValueFormatter.FormatNumber(s2.Sum) + suffix;
                PairedListEx.Item itemPair;
                if ((Math.Abs(s1.Sum) < float.Epsilon) & !alwaysShow)
                {
                    itemPair = new PairedListEx.Item(string.Empty, string.Empty, false);
                }
                else if (Math.Abs(s1.Sum) < float.Epsilon)
                {
                    itemPair = new PairedListEx.Item($"{title}:", string.Empty, false);
                }
                else
                {
                    var iAlternate = false;
                    if (Math.Abs(s1.Sum - (double) s2.Sum) > float.Epsilon)
                    {
                        if (!skipBase)
                        {
                            iValue += $" ({DisplayValueFormatter.FormatNumber(s1.Sum)})";
                        }

                        iAlternate = true;
                    }

                    var tip = Tooltip.GenerateTipFromEffect(basePower, tag).Trim();
                    itemPair = new PairedListEx.Item(title, iValue, iAlternate, isChance, isSpecial, tip.Trim());
                }

                return itemPair;
            }

            public static PairedListEx.Item FastItem(string title, float s1, float s2, string suffix, bool skipBase,
                bool alwaysShow, bool isChance, bool isSpecial, string tip)
            {
                var iValue = DisplayValueFormatter.FormatNumber(s2) + suffix;
                PairedListEx.Item itemPair;
                if ((Math.Abs(s1) < float.Epsilon) & !alwaysShow)
                {
                    itemPair = new PairedListEx.Item(string.Empty, string.Empty, false);
                }
                else if (Math.Abs(s1) < float.Epsilon)
                {
                    itemPair = new PairedListEx.Item(title, string.Empty, false);
                }
                else
                {
                    var iAlternate = false;
                    if (Math.Abs(s1 - (double) s2) > float.Epsilon)
                    {
                        if (!skipBase)
                        {
                            iValue = $"{iValue} ({DisplayValueFormatter.FormatNumber(s1)}{(iValue.EndsWith("%") ? "%" : "")})";
                        }

                        iAlternate = true;
                    }

                    itemPair = new PairedListEx.Item(title, iValue, iAlternate, isChance, isSpecial, tip.Trim());
                }

                return itemPair;
            }

            public static PairedListEx.Item FastItem(string title, float s1, float s2, string suffix,
                bool skipBase = false, bool alwaysShow = false, bool isChance = false, bool isSpecial = false,
                int tagId = -1, int maxDecimal = -1)
            {
                var iValue = maxDecimal < 0 ? DisplayValueFormatter.FormatNumber(s2) + suffix : DisplayValueFormatter.FormatNumber(s2, maxDecimal) + suffix;
                PairedListEx.Item itemPair;
                if ((Math.Abs(s1) < float.Epsilon) & !alwaysShow)
                {
                    itemPair = new PairedListEx.Item(string.Empty, string.Empty, false);
                }
                else
                {
                    var iAlternate = false;
                    if (Math.Abs(s1 - (double) s2) > float.Epsilon)
                    {
                        if (!skipBase)
                        {
                            iValue = $"{iValue} ({DisplayValueFormatter.FormatNumber(s1)}{(iValue.EndsWith("%") ? "%" : "")})";
                        }

                        iAlternate = true;
                    }

                    itemPair = new PairedListEx.Item(title, iValue, iAlternate, isChance, isSpecial, tagId);
                }

                return itemPair;
            }

            public static PairedListEx.Item FastItem(string title, float s1, float s2, string suffix, string tip, bool skipBase = false, bool alwaysShow = false, bool isChance = false, bool isSpecial = false, int maxDecimal = -1)
            {
                var iValue = maxDecimal < 0 ? DisplayValueFormatter.FormatNumber(s2) + suffix : DisplayValueFormatter.FormatNumber(s2, maxDecimal) + suffix;
                PairedListEx.Item itemPair;
                if ((Math.Abs(s1) < float.Epsilon) & !alwaysShow)
                {
                    itemPair = new PairedListEx.Item(string.Empty, string.Empty, false);
                }
                else
                {
                    var iAlternate = false;
                    if (Math.Abs(s1 - (double) s2) > float.Epsilon)
                    {
                        if (!skipBase)
                        {
                            iValue += $" ({DisplayValueFormatter.FormatNumber(s1)}{(iValue.EndsWith("%") ? "%" : "")})";
                        }

                        iAlternate = true;
                    }

                    itemPair = new PairedListEx.Item(title, iValue, iAlternate, isChance, isSpecial, tip.Trim());
                }

                return itemPair;
            }
        }

        public static class Tooltip
        {
            public static string GenerateTipFromEffect(IPower basePower, IEffect baseFx)
            {
                return (string.Join("\n",
                            basePower.Effects
                                .Select((e, i) => new KeyValuePair<int, IEffect>(i, e))
                                .Where(e =>
                                    e.Value.EffectType == baseFx.EffectType &
                                    e.Value.DamageType == baseFx.DamageType &
                                    e.Value.MezType == baseFx.MezType &
                                    e.Value.ETModifies == baseFx.ETModifies &
                                    e.Value.ToWho == Enums.eToWho.Self &
                                    (e.Value.PvMode != (MidsContext.Config.Inc.DisablePvE
                                        ? Enums.ePvX.PvE
                                        : Enums.ePvX.PvP)) &
                                    !Mids_Reborn.Core.PlannerRulesets.PlannerEffectSourceSupport.IsSuppressedByScenario(e.Value))
                                .Select(e =>
                                    (e.Value.BuildEffectString(false, "", false, false, false, true) +
                                     basePower.GetDifferentAttributesSubPower(e.Key)).Replace(".,", ",")))
                        + "\n\n"
                        + string.Join("\n",
                            basePower.Effects
                                .Select((e, i) => new KeyValuePair<int, IEffect>(i, e))
                                .Where(e =>
                                    e.Value.EffectType == baseFx.EffectType &
                                    e.Value.DamageType == baseFx.DamageType &
                                    e.Value.MezType == baseFx.MezType &
                                    e.Value.ETModifies == baseFx.ETModifies &
                                    e.Value.ToWho == Enums.eToWho.Target &
                                    (e.Value.PvMode != (MidsContext.Config.Inc.DisablePvE
                                        ? Enums.ePvX.PvE
                                        : Enums.ePvX.PvP)) &
                                    !Mids_Reborn.Core.PlannerRulesets.PlannerEffectSourceSupport.IsSuppressedByScenario(e.Value))
                                .Select(e =>
                                    (e.Value.BuildEffectString(false, "", false, false, false, true) +
                                     basePower.GetDifferentAttributesSubPower(e.Key)).Replace(".,", ",")))).Trim();
            }

            public static string GenerateTipFromEffect(IPower basePower, Enums.ShortFX tag)
            {
                var effects = tag.Index.Select(e => basePower.Effects[e]).ToList();
                var effectTypes = effects.Select(e => e.EffectType).ToList();
                var effectDmgTypes = effects.Select(e => e.DamageType).ToList();
                var effectETModifies = effects.Select(e => e.ETModifies).ToList();
                var effectMezTypes = effects.Select(e => e.MezType).ToList();

                return string.Join("\n",
                           basePower.Effects
                               .Select((e, i) => new KeyValuePair<int, IEffect>(i, e))
                               .Where(e =>
                                   effectTypes.Contains(e.Value.EffectType) &
                                   effectDmgTypes.Contains(e.Value.DamageType) &
                                   effectETModifies.Contains(e.Value.ETModifies) &
                                   effectMezTypes.Contains(e.Value.MezType) &
                                   e.Value.ToWho == Enums.eToWho.Self &
                                   (e.Value.PvMode != (MidsContext.Config.Inc.DisablePvE
                                       ? Enums.ePvX.PvE
                                       : Enums.ePvX.PvP)) &
                                   !Mids_Reborn.Core.PlannerRulesets.PlannerEffectSourceSupport.IsSuppressedByScenario(e.Value))
                               .Select(e =>
                                   (e.Value.BuildEffectString(false, "", false, false, false, true) +
                                    basePower.GetDifferentAttributesSubPower(e.Key)).Replace(".,", ",")))
                       + "\n\n"
                       + string.Join("\n",
                           basePower.Effects
                               .Select((e, i) => new KeyValuePair<int, IEffect>(i, e))
                               .Where(e =>
                                   effectTypes.Contains(e.Value.EffectType) &
                                   effectDmgTypes.Contains(e.Value.DamageType) &
                                   effectETModifies.Contains(e.Value.ETModifies) &
                                   effectMezTypes.Contains(e.Value.MezType) &
                                   e.Value.ToWho == Enums.eToWho.Target &
                                   (e.Value.PvMode != (MidsContext.Config.Inc.DisablePvE
                                       ? Enums.ePvX.PvE
                                       : Enums.ePvX.PvP)) &
                                   !Mids_Reborn.Core.PlannerRulesets.PlannerEffectSourceSupport.IsSuppressedByScenario(e.Value))
                               .Select(e =>
                                   (e.Value.BuildEffectString(false, "", false, false, false, true) +
                                    basePower.GetDifferentAttributesSubPower(e.Key)).Replace(".,", ","))).Trim();
            }

            // Def/Res/Elusivity
            public static string GenerateTipFromEffect(IPower basePower, Enums.eEffectType effectType,
                Enums.eDamage dmgType)
            {
                return (string.Join("\n",
                            basePower.Effects
                                .Select((e, i) => new KeyValuePair<int, IEffect>(i, e))
                                .Where(e =>
                                    e.Value.EffectType == effectType &
                                    e.Value.DamageType == dmgType &
                                    e.Value.ToWho == Enums.eToWho.Self &
                                    (e.Value.PvMode != (MidsContext.Config.Inc.DisablePvE
                                        ? Enums.ePvX.PvE
                                        : Enums.ePvX.PvP)) &
                                    !Mids_Reborn.Core.PlannerRulesets.PlannerEffectSourceSupport.IsSuppressedByScenario(e.Value))
                                .Select(e => (e.Value.BuildEffectString(false, "", false, false, false, true) +
                                              basePower.GetDifferentAttributesSubPower(e.Key)).Replace(".,", ",")))
                        + "\n\n"
                        + string.Join("\n",
                            basePower.Effects
                                .Select((e, i) => new KeyValuePair<int, IEffect>(i, e))
                                .Where(e =>
                                    e.Value.EffectType == effectType &
                                    e.Value.DamageType == dmgType &
                                    e.Value.ToWho == Enums.eToWho.Target &
                                    (e.Value.PvMode != (MidsContext.Config.Inc.DisablePvE
                                        ? Enums.ePvX.PvE
                                        : Enums.ePvX.PvP)) &
                                    !Mids_Reborn.Core.PlannerRulesets.PlannerEffectSourceSupport.IsSuppressedByScenario(e.Value))
                                .Select(e => (e.Value.BuildEffectString(false, "", false, false, false, true) +
                                              basePower.GetDifferentAttributesSubPower(e.Key)).Replace(".,", ","))))
                    .Trim();
            }
        }
    }
}
