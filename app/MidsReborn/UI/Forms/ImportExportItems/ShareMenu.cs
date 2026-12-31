using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Extensions;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.BuildFile;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Design.Extensions;

namespace Mids_Reborn.UI.Forms.ImportExportItems
{
    public partial class ShareMenu : Form
    {
        private readonly ShareConfig _share;
        private readonly BuildManager _buildManager;

        public ShareMenu(BuildManager buildManager)
        {
            _buildManager = buildManager;
            _share = MidsContext.Config?.ShareConfig ?? new ShareConfig();
            InitializeComponent();
            Icon = MRBResourceLib.Resources.MRB_Icon_Concept;
            BuildInterface();
        }

        private string ExportData(bool inclAccolade, bool inclIncarnate, bool inclBonusBreakdown,
            ExportFormatType? previewFormat = null)
        {
            var formatType = previewFormat ?? _share.ForumFormat.SelectedFormatCode!.Type;
            var activeTheme = _share.ForumFormat.SelectedTheme!;
            var tg = new TagGenerator(formatType, activeTheme);

            var txt = tg.Header($"{(string.IsNullOrWhiteSpace(MidsContext.Character.Name) ? "" : $"{MidsContext.Character.Name} - ")}{MidsContext.Character.Powersets[0]?.DisplayName} / {MidsContext.Character.Powersets[1]?.DisplayName} {MidsContext.Character.Alignment} {MidsContext.Character.Archetype.DisplayName}");
            var appVersion = MidsContext.DisplayVersion;

            txt += tg.Size(6,
                tg.Bold(tg.Color(activeTheme.Headings,
                    $"{(string.IsNullOrWhiteSpace(MidsContext.Character.Name) ? "" : $"{MidsContext.Character.Name} - ")}{MidsContext.Character.Alignment} {MidsContext.Character.Archetype.DisplayName}")));
            txt += tg.BlankLine();
            if (formatType is ExportFormatType.MarkdownHtml) // or ExportFormatType.Markdown
            {
                txt += tg.BlankLine();
            }

            txt += tg.Size(4, tg.Color(activeTheme.Levels, tg.Italic($"Build plan made with {MidsContext.AppName} v{appVersion}")));
            txt += tg.SeparatorLine();

            txt += tg.List();
            txt += tg.ListItem(tg.Bold(tg.Color(activeTheme.Headings, "Primary powerset: ") + tg.Color(activeTheme.Title, MidsContext.Character.Powersets[0]?.DisplayName)));
            txt += tg.ListItem(tg.Bold(tg.Color(activeTheme.Headings, "Secondary powerset: ") + tg.Color(activeTheme.Title, MidsContext.Character.Powersets[1]?.DisplayName)));

            var k = 1;
            for (var i = 3; i < 7; i++)
            {
                if (MidsContext.Character.Powersets[i] == null)
                {
                    continue;
                }

                txt += tg.ListItem(tg.Bold(tg.Color(activeTheme.Headings, $"Pool powerset (#{k++}): ") + tg.Color(activeTheme.Title, MidsContext.Character.Powersets[i]?.DisplayName)));
            }

            if (MidsContext.Character.Powersets[7] != null)
            {
                txt += tg.ListItem(tg.Bold(tg.Color(activeTheme.Headings, $"{(MidsContext.Character.Alignment is Enums.Alignment.Hero or Enums.Alignment.Vigilante ? "Epic" : "Ancillary")} powerset: ") + tg.Color(activeTheme.Title, MidsContext.Character.Powersets[7]?.DisplayName)));
            }

            txt += tg.List(true);
            txt += tg.BlankLine() + tg.SeparatorLine() + tg.BlankLine();

            txt += tg.Size(6, tg.Color(activeTheme.Headings, tg.Bold("Powers taken:")));
            txt += tg.BlankLine() + tg.BlankLine();
            foreach (var pe in MidsContext.Character.CurrentBuild.Powers)
            {
                if (pe?.Power == null)
                {
                    continue;
                }

                if (pe.Power.InherentType != Enums.eGridType.None)
                {
                    continue;
                }

                if (pe.Power.GetPowerSet()?.FullName.StartsWith("Incarnate.") == true)
                {
                    continue;
                }

                txt += tg.Bold(tg.Color(activeTheme.Levels, $"Level {pe.Level + 1}: ") + tg.Color(activeTheme.Title, pe.Power.DisplayName));
                txt += tg.BlankLine();
                //if (longFormat && pe.Slots.Length > 0)
                if (pe.Slots.Length > 0)
                {
                        txt += tg.List();
                        for (var i = 0; i < pe.Slots.Length; i++)
                        {
                            txt += tg.ListItem(tg.Color(activeTheme.Slots, pe.Slots[i].Enhancement.Enh < 0
                                ? "(Empty)"
                                : $"{tg.Color(activeTheme.Levels, pe.Slots[i].GetDisplayLevelLabel())}: {tg.Color(activeTheme.Slots, DatabaseAPI.Database.Enhancements[pe.Slots[i].Enhancement.Enh].LongName)}"));
                        }

                    txt += tg.List(true);
                }

                txt += tg.BlankLine() + tg.BlankLine();
            }

            txt += tg.SeparatorLine() + tg.BlankLine();

            txt += tg.Size(6, tg.Color(activeTheme.Headings, tg.Bold("Inherents:")));
            txt += tg.BlankLine() + tg.BlankLine();
            foreach (var pe in MidsContext.Character.CurrentBuild.Powers)
            {
                if (pe?.Power == null)
                {
                    continue;
                }

                if (pe.Power.InherentType == Enums.eGridType.None)
                {
                    continue;
                }

                if (pe.Power.GetPowerSet()?.FullName.StartsWith("Incarnate.") == true)
                {
                    continue;
                }

                if (pe.Power.GetPowerSet()?.FullName.StartsWith("Temporary_Powers.Accolades") == true)
                {
                    continue;
                }

                txt += tg.Bold(tg.Color(activeTheme.Levels, $"Level {pe.Level + 1}: ") +
                               tg.Color(activeTheme.Title, pe.Power.DisplayName));
                txt += tg.BlankLine();
                //if (longFormat && pe.Slots.Length > 0)
                if (pe.Slots.Length > 0)
                {
                    txt += tg.List();
                    for (var i = 0; i < pe.Slots.Length; i++)
                    {
                        txt += tg.ListItem(tg.Color(activeTheme.Slots, pe.Slots[i].Enhancement.Enh < 0
                            ? "(Empty)"
                            : $"{tg.Color(activeTheme.Levels, pe.Slots[i].GetDisplayLevelLabel())}: {tg.Color(activeTheme.Slots, DatabaseAPI.Database.Enhancements[pe.Slots[i].Enhancement.Enh].LongName)}"));
                    }

                    txt += tg.List(true);
                }

                txt += tg.BlankLine() + tg.BlankLine();
            }

            if (inclAccolade)
            {
                k = 0;
                foreach (var pe in MidsContext.Character.CurrentBuild.Powers)
                {
                    if (pe?.Power == null)
                    {
                        continue;
                    }

                    if (pe.Power.GetPowerSet()?.FullName.StartsWith("Temporary_Powers.Accolades") != true)
                    {
                        continue;
                    }

                    if (k++ == 0)
                    {
                        txt += tg.SeparatorLine();
                        txt += tg.Size(6, tg.Color(activeTheme.Headings, tg.Bold("Accolades:")));
                        txt += tg.BlankLine() + tg.BlankLine();
                        txt += tg.List();
                    }

                    txt += tg.ListItem(tg.Bold(tg.Color(activeTheme.Title, pe.Power.DisplayName)));
                }

                if (k > 0)
                {
                    txt += tg.List(true) + tg.BlankLine() + tg.BlankLine();
                }
            }

            if (inclIncarnate)
            {
                k = 0;
                foreach (var pe in MidsContext.Character.CurrentBuild.Powers)
                {
                    if (pe?.Power == null)
                    {
                        continue;
                    }

                    if (pe.Power.GetPowerSet()?.FullName.StartsWith("Incarnate.") != true)
                    {
                        continue;
                    }

                    if (k++ == 0)
                    {
                        txt += tg.SeparatorLine();
                        txt += tg.Size(6, tg.Color(activeTheme.Headings, tg.Bold("Incarnates:")));
                        txt += tg.BlankLine() + tg.BlankLine();
                        txt += tg.List();
                    }

                    txt += tg.ListItem(tg.Bold(tg.Color(activeTheme.Title, pe.Power.DisplayName)));
                }

                if (k > 0)
                {
                    txt += tg.List(true) + tg.BlankLine();
                }
            }

            if (inclBonusBreakdown)
            {
                txt += tg.SeparatorLine();
                txt += tg.Size(6, tg.Color(activeTheme.Headings, tg.Bold("Stats Breakdown:")));
                txt += tg.BlankLine() + tg.BlankLine();

                var displayStats = MidsContext.Character.DisplayStats;

                var damageVectors = Enum.GetValues(typeof(Enums.eDamage));
                var damageVectorsNames = Enum.GetNames(typeof(Enums.eDamage));
                var excludedDefVectors = new List<Enums.eDamage>
                {
                    Enums.eDamage.None,
                    DatabaseAPI.RealmUsesToxicDef() ? Enums.eDamage.None : Enums.eDamage.Toxic,
                    Enums.eDamage.Special,
                    Enums.eDamage.Unique1,
                    Enums.eDamage.Unique2,
                    Enums.eDamage.Unique3
                }.Cast<int>().ToList();

                var excludedResVectors = new List<Enums.eDamage>
                {
                    Enums.eDamage.None,
                    Enums.eDamage.Melee,
                    Enums.eDamage.Ranged,
                    Enums.eDamage.AoE,
                    Enums.eDamage.Special,
                    Enums.eDamage.Unique1,
                    Enums.eDamage.Unique2,
                    Enums.eDamage.Unique3
                }.Cast<int>().ToList();

                var excludedElusivityVectors = new List<Enums.eDamage>
                {
                    Enums.eDamage.Special,
                    Enums.eDamage.Unique1,
                    Enums.eDamage.Unique2,
                    Enums.eDamage.Unique3
                }.Cast<int>().ToList();

                var mezList = new List<Enums.eMez>
                {
                    Enums.eMez.Held, Enums.eMez.Stunned, Enums.eMez.Sleep, Enums.eMez.Immobilized,
                    Enums.eMez.Knockback, Enums.eMez.Repel, Enums.eMez.Confused, Enums.eMez.Terrorized,
                    Enums.eMez.Taunt, Enums.eMez.Placate, Enums.eMez.Teleport
                };

                var debuffEffectsList = new List<Enums.eEffectType>
                {
                    Enums.eEffectType.Defense, Enums.eEffectType.Endurance, Enums.eEffectType.Recovery,
                    Enums.eEffectType.PerceptionRadius, Enums.eEffectType.ToHit, Enums.eEffectType.RechargeTime,
                    Enums.eEffectType.SpeedRunning, Enums.eEffectType.Regeneration
                };

                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Defense -"))));
                txt += tg.BlankLine() + tg.BlankLine();
                txt += tg.List(false, 2);

                for (var i = 0; i < damageVectors.Length; i++)
                {
                    if (excludedDefVectors.Contains(i))
                    {
                        continue;
                    }

                    txt += tg.ListItem($"{tg.Bold($"{damageVectorsNames[i]}:")} {tg.Color(activeTheme.Slots, $"{displayStats.Defense(i):##0.##}%")}");
                }

                txt += tg.List(true);

                txt += tg.BlankLine();
                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Resistance -"))));
                txt += tg.BlankLine() + tg.BlankLine();
                txt += tg.List(false, 2);

                for (var i = 0; i < damageVectors.Length; i++)
                {
                    if (excludedResVectors.Contains(i))
                    {
                        continue;
                    }

                    var resValue = displayStats.DamageResistance(i, false);
                    txt += tg.ListItem($"{tg.Bold($"{damageVectorsNames[i]}:")} {tg.Color(activeTheme.Slots, $"{resValue:##0.##}%")}");
                }

                txt += tg.List(true);

                txt += tg.BlankLine();
                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- HP & Endurance -"))));
                txt += tg.BlankLine() + tg.BlankLine();
                txt += tg.List(false, 2);

                var regenValue = displayStats.HealthRegenPercent(false);
                var hpValue = displayStats.HealthHitpointsNumeric(false);
                var hpBase = DatabaseAPI.GetClassHitPoints(MidsContext.Character.Archetype);
                var absorbValue = Math.Min(displayStats.Absorb, hpBase);
                var endRecValue = displayStats.EnduranceRecoveryNumeric;

                txt += tg.ListItem($"{tg.Bold("Regeneration:")} {tg.Color(activeTheme.Slots, $"{regenValue:##0.##}%")}");
                txt += tg.ListItem($"{tg.Bold("Max HP:")} {tg.Color(activeTheme.Slots, $"{hpValue:###0.##}")} | {(absorbValue > 0 ? $" ({tg.Bold("Absorb:")} {tg.Color(activeTheme.Slots, $"{absorbValue:###0.##}")} -- {tg.Color(activeTheme.Slots, $"{absorbValue / hpBase * 100:##0.##}%")} of base HP)" : "")}");
                txt += tg.ListItem($"{tg.Bold("End Recovery:")} {tg.Color(activeTheme.Slots, $"{endRecValue:##0.##}/s")}");
                txt += tg.ListItem($"{tg.Bold("End Use:")} {tg.Color(activeTheme.Slots, $"{displayStats.EnduranceUsage:##0.##}/s End.")} (Net gain: {tg.Color(activeTheme.Slots, $"{displayStats.EnduranceRecoveryNet:##0.##}/s")})");
                txt += tg.ListItem($"{tg.Bold("Max End:")} {tg.Color(activeTheme.Slots, $"{displayStats.EnduranceMaxEnd:##0.##}")}");

                txt += tg.List(true);

                txt += tg.BlankLine();
                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Movement -"))));
                txt += tg.BlankLine() + tg.BlankLine();

                txt += tg.List(false, 2);

                var movementUnitSpeed = clsConvertibleUnitValue.FormatSpeedUnit(MidsContext.Config.SpeedFormat);
                var movementUnitDistance = clsConvertibleUnitValue.FormatDistanceUnit(MidsContext.Config.SpeedFormat);
                var runSpdValue = displayStats.MovementRunSpeed(MidsContext.Config.SpeedFormat, false);
                var jumpSpdValue = displayStats.MovementJumpSpeed(MidsContext.Config.SpeedFormat, false);
                var jumpHeightValue = displayStats.MovementJumpHeight(MidsContext.Config.SpeedFormat);
                var flySpeedValue = displayStats.MovementFlySpeed(MidsContext.Config.SpeedFormat, false);
                txt += tg.ListItem($"{tg.Bold("Run Speed:")} {tg.Color(activeTheme.Slots, $"{runSpdValue:##0.##} {movementUnitSpeed}")}");
                txt += tg.ListItem($"{tg.Bold("Jump Speed:")} {tg.Color(activeTheme.Slots, $"{jumpSpdValue:##0.##} {movementUnitSpeed}")}");
                txt += tg.ListItem($"{tg.Bold("Jump Height:")} {tg.Color(activeTheme.Slots, $"{jumpHeightValue:##0.##} {movementUnitDistance}")}");
                txt += tg.ListItem($"{tg.Bold("Fly Speed:")} {tg.Color(activeTheme.Slots, $"{flySpeedValue:##0.##} {movementUnitSpeed}")}");

                txt += tg.List(true);

                txt += tg.BlankLine();
                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Stealth & Perception -"))));
                txt += tg.BlankLine() + tg.BlankLine();

                txt += tg.List(false, 2);

                txt += tg.ListItem($"{tg.Bold("Stealth (PvE):")} {tg.Color(activeTheme.Slots, $"{displayStats.Distance(MidsContext.Character.Totals.StealthPvE, MidsContext.Config.SpeedFormat):####0.##} {movementUnitDistance}")}");
                txt += tg.ListItem($"{tg.Bold("Stealth (PvP):")} {tg.Color(activeTheme.Slots, $"{displayStats.Distance(MidsContext.Character.Totals.StealthPvP, MidsContext.Config.SpeedFormat):####0.##} {movementUnitDistance}")}");
                txt += tg.ListItem($"{tg.Bold("Perception:")} {tg.Color(activeTheme.Slots, $"{displayStats.Distance(displayStats.Perception(false), MidsContext.Config.SpeedFormat):####0.##} {movementUnitDistance}")}");

                txt += tg.List(true);

                txt += tg.BlankLine();
                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Misc -"))));
                txt += tg.BlankLine() + tg.BlankLine();

                txt += tg.List(false, 2);

                txt += tg.ListItem($"{tg.Bold("Haste:")} {tg.Color(activeTheme.Slots, $"{displayStats.BuffHaste(false):##0.##}%")}");
                txt += tg.ListItem($"{tg.Bold("ToHit:")} {tg.Color(activeTheme.Slots, $"{displayStats.BuffToHit:##0.##}%")}");
                txt += tg.ListItem($"{tg.Bold("Accuracy:")} {tg.Color(activeTheme.Slots, $"{displayStats.BuffAccuracy:##0.##}%")}");
                txt += tg.ListItem($"{tg.Bold("Damage:")} {tg.Color(activeTheme.Slots, $"{displayStats.BuffDamage(false):##0.##}%")}");
                txt += tg.ListItem($"{tg.Bold("End Rdx:")} {tg.Color(activeTheme.Slots, $"{displayStats.BuffEndRdx:##0.##}%")}");
                txt += tg.ListItem($"{tg.Bold("Threat:")} {tg.Color(activeTheme.Slots, $"{displayStats.ThreatLevel:##0.##}")}");

                txt += tg.List(true);

                txt += tg.BlankLine();
                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Status Protection -"))));
                txt += tg.BlankLine() + tg.BlankLine();

                txt += tg.List(false, 2);
                // Use Math.Abs() here instead of negative sign to prevent display of "-0"
                txt = mezList.Aggregate(txt, (current, m) => current + tg.ListItem($"{tg.Bold($"{m}:")} {tg.Color(activeTheme.Slots, $"{Math.Abs(MidsContext.Character.Totals.Mez[(int)m]):####0.##}")}"));
                txt += tg.List(true);

                txt += tg.BlankLine();
                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Status Resistance -"))));
                txt += tg.BlankLine() + tg.BlankLine();

                txt += tg.List(false, 2);
                txt = mezList.Aggregate(txt, (current, m) => current + tg.ListItem($"{tg.Bold($"{m}:")} {tg.Color(activeTheme.Slots, $"{MidsContext.Character.Totals.MezRes[(int)m]:####0.##}%")}"));
                txt += tg.List(true);

                txt += tg.BlankLine();
                txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Debuff Resistance -"))));
                txt += tg.BlankLine() + tg.BlankLine();

                txt += tg.List(false, 2);

                var cappedDebuffRes = debuffEffectsList.Select(e => Math.Min(
                        e == Enums.eEffectType.Defense
                            ? Statistics.MaxDefenseDebuffRes
                            : Statistics.MaxGenericDebuffRes,
                        MidsContext.Character.Totals.DebuffRes[(int)e]))
                    .ToList();

                txt += string.Join("", cappedDebuffRes.Select((v, i) => tg.ListItem($"{tg.Bold($"{debuffEffectsList[i]}:")} {tg.Color(activeTheme.Slots, $"{v:##0.##}%")}")));
                foreach (var vector in Enum.GetValues<Enums.eDamage>())
                {
                    if (vector == Enums.eDamage.None ||
                        Math.Abs(MidsContext.Character.Totals.DefenseDebuffRes[(int)vector]) <= float.Epsilon)
                        continue;

                    var value = Math.Min(Statistics.MaxDefenseDebuffRes,
                        MidsContext.Character.Totals.DebuffRes[(int)Enums.eEffectType.Defense] +
                        MidsContext.Character.Totals.DefenseDebuffRes[(int)vector]);
                    txt += tg.ListItem($"{tg.Bold($"{Enums.GetDamageName(vector)} Defense:")} {tg.Color(activeTheme.Slots, $"{value:##0.##}%")}");
                }
                txt += tg.List(true);

                if (MidsContext.Config.Inc.DisablePvE)
                {
                    txt += tg.BlankLine();
                    txt += tg.Size(4, tg.Color(activeTheme.Headings, tg.Italic(tg.Bold("- Elusivity (PvP) -"))));
                    txt += tg.BlankLine() + tg.BlankLine();

                    txt += tg.List(false, 2);

                    for (var i = 0; i < damageVectors.Length; i++)
                    {
                        if (excludedElusivityVectors.Contains(i))
                        {
                            continue;
                        }

                        var elValue = (MidsContext.Character.Totals.Elusivity[i] + 0.4f) * 100;
                        txt += tg.ListItem($"{tg.Bold($"{damageVectorsNames[i]}:")} {tg.Color(activeTheme.Slots, $"{elValue:##0.##}%")}");
                    }

                    txt += tg.List(true);
                }

                var setsEffects = "";
                var countDict = new Dictionary<int, int>();

                foreach (var s in MidsContext.Character.CurrentBuild.SetBonuses)
                {
                    for (var i = 0; i < s.SetInfo.Length; i++)
                    {
                        if (s.SetInfo[i].Powers.Length <= 0)
                        {
                            continue;
                        }

                        var setInfo = s.SetInfo;
                        var enhancementSet = DatabaseAPI.Database.EnhancementSets[setInfo[i].SetIDX];
                        var str2 = setsEffects + tg.Color(activeTheme.Levels,
                            tg.Underline(tg.Bold(enhancementSet.DisplayName)));
                        if (MidsContext.Character.CurrentBuild.Powers[s.PowerIndex].NIDPowerset > -1)
                        {
                            str2 += $"{tg.BlankLine()}{tg.Color(activeTheme.Slots, $"({DatabaseAPI.Database.Powersets[MidsContext.Character.CurrentBuild.Powers[s.PowerIndex].NIDPowerset].Powers[MidsContext.Character.CurrentBuild.Powers[s.PowerIndex].IDXPower].DisplayName})")}";
                        }

                        str2 += tg.BlankLine();
                        var str4 = tg.List(false, 2);
                        for (var j = 0; j < enhancementSet.Bonus.Length; j++)
                        {
                            if (!((setInfo[i].SlottedCount >= enhancementSet.Bonus[j].Slotted) &
                                  enhancementSet.BonusAppliesInContext(j, false, MidsContext.Config.Inc.DisablePvE)))
                            {
                                continue;
                            }

                            var localOverCap = false;
                            var str5 = enhancementSet.GetEffectString(j, false, true, true);
                            if (string.IsNullOrWhiteSpace(str5))
                            {
                                continue;
                            }

                            foreach (var esb in enhancementSet.Bonus[j].Index)
                            {
                                if (esb <= -1)
                                {
                                    continue;
                                }

                                if (!countDict.ContainsKey(esb))
                                {
                                    countDict.Add(esb, 1);
                                }
                                else
                                {
                                    countDict[esb]++;
                                }

                                if (countDict[esb] > 5)
                                {
                                    localOverCap = true;
                                }
                            }

                            if (localOverCap)
                            {
                                str5 = tg.Italic($"{str5} {tg.Color(activeTheme.Title, ">Cap")}");
                            }

                            str4 += tg.ListItem(str5);
                        }

                        foreach (var si in s.SetInfo[i].EnhIndexes)
                        {
                            var index5 = DatabaseAPI.IsSpecialEnh(si);
                            if (index5 <= -1)
                            {
                                continue;
                            }

                            var localOverCap = false;
                            var str6 = DatabaseAPI.Database.EnhancementSets[s.SetInfo[i].SetIDX].GetEffectString(index5, true, true, true);
                            foreach (var sb in DatabaseAPI.Database.EnhancementSets[s.SetInfo[i].SetIDX].SpecialBonus[index5].Index)
                            {
                                if (sb <= -1)
                                {
                                    continue;
                                }

                                if (!countDict.ContainsKey(sb))
                                {
                                    countDict.Add(sb, 1);
                                }
                                else
                                {
                                    countDict[sb]++;
                                }

                                if (countDict[sb] > 5)
                                {
                                    localOverCap = true;
                                }
                            }

                            if (localOverCap)
                            {
                                str6 = tg.Italic($"{str6} {tg.Color(activeTheme.Title, ">Cap")}");
                            }

                            str4 += tg.ListItem(str6);
                        }

                        str4 += tg.List(true);

                        setsEffects = str2 + str4 + tg.BlankLine();
                    }
                }

                txt += tg.BlankLine() + tg.SeparatorLine() + tg.BlankLine() +
                       tg.Size(6, tg.Color(activeTheme.Headings, tg.Bold("Set Effects Breakdown"))) +
                       tg.BlankLine() + tg.BlankLine() +
                       setsEffects;
            }

            txt += tg.BlankLine() + tg.BlankLine() +
                   tg.Footer();

            return txt;
        }

    }
}
