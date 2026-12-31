using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Design.Extensions;
using MRBResourceLib;
using Mids_Reborn.UI.Theming;
using Mids_Reborn.Core.Utils;

namespace Mids_Reborn.UI.Forms.WindowMenuItems
{
    public partial class frmSetViewer : Form
    {
        protected override void WndProc(ref Message message)
        {
            if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
        }


        #region OverlayText sub-class
        private static class OverlayText
        {
            public static string Vector(Build.FXIdentifierKey idk, bool shortText=false)
            {
                var v = (idk.EffectType == Enums.eEffectType.Enhancement & idk.MezType == Enums.eMez.None & idk.TargetEffectType != Enums.eEffectType.SpeedRunning
                        ? idk.TargetEffectType
                        : idk.EffectType)
                    .ToString();
                if (!shortText) return $"{v}{(idk.EffectType == Enums.eEffectType.Enhancement ? ":" : "")}";

                v = v
                    .Replace("Resistance", "Res")
                    .Replace("Defense", "Def")
                    .Replace("EnduranceDiscount", "End. Discount")
                    .Replace("MezResist", "MezRes")
                    .Replace("Enhancement", "Enh.");
                return Regex.Replace(v, @"Endurance\b", "Max End");
            }

            public static string MezType(Build.FXIdentifierKey idk, bool shortText=false)
            {
                var m = "";
                if (shortText)
                {
                    m = idk.MezType == Enums.eMez.None
                        ? ""
                        : idk.MezType switch
                        {
                            Enums.eMez.Held => "Hold",
                            Enums.eMez.Stunned => "Stun",
                            Enums.eMez.Immobilized => "Immob.",
                            Enums.eMez.Knockback => "KB",
                            Enums.eMez.Terrorized => "Fear",
                            Enums.eMez.Teleport => "TP",
                            _ => idk.MezType.ToString()
                        };
                }
                else
                {
                    m = idk.MezType == Enums.eMez.None ? "" : idk.MezType.ToString();
                }

                if (idk.EffectType == Enums.eEffectType.Enhancement)
                {
                    if (shortText)
                    {
                        m = idk.MezType == Enums.eMez.None
                            ? ""
                            : (idk.EffectType == Enums.eEffectType.Enhancement ? " " : ": ") + idk.MezType switch
                            {
                                Enums.eMez.Held => "Hold",
                                Enums.eMez.Stunned => "Stun",
                                Enums.eMez.Immobilized => "Immob.",
                                Enums.eMez.Knockback => "KB",
                                Enums.eMez.Confused => "Confuse",
                                Enums.eMez.Terrorized => "Fear",
                                Enums.eMez.Teleport => "TP",
                                _ => idk.MezType.ToString()
                            };
                    }
                    else
                    {
                        m = idk.MezType == Enums.eMez.None
                            ? ""
                            : (idk.EffectType == Enums.eEffectType.Enhancement ? " " : ": ") + idk.MezType switch
                            {
                                Enums.eMez.Held => "Hold",
                                Enums.eMez.Stunned => "Stun",
                                Enums.eMez.Immobilized => "Immobilization",
                                Enums.eMez.Confused => "Confusion",
                                Enums.eMez.Terrorized => "Fear",
                                Enums.eMez.Teleport => "Teleportation",
                                _ => idk.MezType.ToString()
                            };
                    }
                }
                else if (m != "")
                {
                    m = $"({m})";
                }

                return m;
            }

            public static string TargetEffect(Build.FXIdentifierKey idk, bool shortText=false)
            {
                if (idk.EffectType == Enums.eEffectType.ResEffect |
                    (idk.EffectType == Enums.eEffectType.Enhancement & 
                     idk.TargetEffectType != Enums.eEffectType.None &
                     idk.TargetEffectType != Enums.eEffectType.EnduranceDiscount &
                     idk.TargetEffectType != Enums.eEffectType.Heal &
                     idk.TargetEffectType != Enums.eEffectType.Accuracy &
                     idk.TargetEffectType != Enums.eEffectType.RechargeTime))
                {
                    if (idk.EffectType == Enums.eEffectType.Enhancement & idk.TargetEffectType == Enums.eEffectType.SpeedRunning)
                    {
                        return "Slow";
                    }

                    return shortText
                        ? idk.TargetEffectType.ToString().Replace("SpeedRunning", "Run")
                        : idk.TargetEffectType.ToString();
                }

                return "";
            }

            public static string DamageType(Build.FXIdentifierKey idk, bool shortText=false)
            {
                if (!(idk.EffectType == Enums.eEffectType.Resistance | idk.EffectType == Enums.eEffectType.Defense) |
                    idk.DamageType == Enums.eDamage.None)
                {
                    return "";
                }

                return shortText
                    ? idk.DamageType switch
                    {
                        Enums.eDamage.Smashing => "S/L",
                        Enums.eDamage.Fire => "Fire/Cold",
                        Enums.eDamage.Energy => "Energy/Neg",
                        _ => idk.DamageType.ToString()
                    }
                    : idk.DamageType switch
                    {
                        Enums.eDamage.Smashing => "Smash/Lethal",
                        Enums.eDamage.Fire => "Fire/Cold",
                        Enums.eDamage.Energy => "Energy/Negative",
                        _ => idk.DamageType.ToString()
                    };
            }

            public static bool HasPercentage(Build.FXIdentifierKey idk)
            {
                return idk.EffectType != Enums.eEffectType.HitPoints & idk.EffectType != Enums.eEffectType.Endurance;
            }

            public static bool HasPlusSign(Build.FXIdentifierKey idk)
            {
                return idk.EffectType == Enums.eEffectType.SpeedRunning ||
                       idk.EffectType == Enums.eEffectType.SpeedJumping ||
                       idk.EffectType == Enums.eEffectType.SpeedFlying;
            }

            public static string ShortLabel(Build.FXIdentifierKey idk)
            {
                var overlayVector = Vector(idk, true);
                var overlayMezType = MezType(idk, true);
                var overlayTargetEffect = TargetEffect(idk, true);
                var overlayDmgType = DamageType(idk, true);
                var overlayValuePercent = HasPercentage(idk);

                //overlayDmgType = overlayDmgType != "" ? $"{overlayDmgType} " : "";
                overlayTargetEffect = overlayTargetEffect switch
                {
                    "" => "",
                    "Slow" => " Slow",
                    _ => $"({overlayTargetEffect})"
                };

                return $"{(overlayDmgType != "" ? overlayDmgType + " " : "")}{overlayVector}{overlayMezType}{overlayTargetEffect}:";
            }
        }
        #endregion

        private readonly MainWindow2 myParent;
        private MidsSettingsButton btnClose;
        private CheckBox chkOnTop;
        private ColumnHeader ColumnHeader1;
        private ColumnHeader ColumnHeader2;
        private ColumnHeader ColumnHeader3;
        private ImageList ilSet;
        private Label Label1;

        private ListView lstSets;
        private RichTextBox rtApplied;
        private RichTextBox rtxtFX;
        private RichTextBox rtxtInfo;

        private Dictionary<string, Build.FXIdentifierKey> BarsFX;
        private readonly List<BarSettings> EffectListOrder;


        public frmSetViewer(MainWindow2 iParent)
        {
            Move += frmSetViewer_Move;
            FormClosed += frmSetViewer_FormClosed;
            Load += frmSetViewer_Load;
            InitializeComponent();
            //var componentResourceManager = new ComponentResourceManager(typeof(frmSetViewer));
            Icon = Resources.MRB_Icon_Concept;
            Name = nameof(frmSetViewer);
            myParent = iParent;
            BarsFX = new Dictionary<string, Build.FXIdentifierKey>();



            #region Bar settings
            EffectListOrder = new List<BarSettings>
            {
                new BarSettings (Enums.eEffectType.DamageBuff, Color.Red, Color.FromArgb(204, 0, 0)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eEffectType.Accuracy, Color.Yellow, Color.FromArgb(204, 204, 0)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eEffectType.RechargeTime, Color.FromArgb(255, 128, 0), Color.FromArgb(204, 102, 0)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eEffectType.Range, Color.FromArgb(170, 168, 179), Color.FromArgb(121, 120, 128)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eEffectType.Heal, Color.FromArgb(116, 255, 116), Color.FromArgb(92, 204, 92)),

                new BarSettings (Enums.eEffectType.Regeneration, Color.FromArgb(64, 255, 64), Color.FromArgb(51, 204, 51)),
                new BarSettings (Enums.eEffectType.HitPoints, Color.FromArgb(44, 180, 44), Color.FromArgb(31, 130, 31)),
                new BarSettings (Enums.eEffectType.Recovery, Color.DodgerBlue, Color.FromArgb(24, 114, 204)),
                new BarSettings (Enums.eEffectType.Endurance, Color.FromArgb(59, 158, 255), Color.FromArgb(47, 125, 204)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eEffectType.EnduranceDiscount, Color.RoyalBlue, Color.FromArgb(50, 81, 173)),

                new BarSettings (Enums.eEffectType.Resistance, Enums.eDamage.Smashing, Color.FromArgb(0, 192, 192), Color.FromArgb(0, 140, 140)),
                new BarSettings (Enums.eEffectType.Resistance, Enums.eDamage.Fire, Color.FromArgb(0, 192, 192), Color.FromArgb(0, 140, 140)),
                new BarSettings (Enums.eEffectType.Resistance, Enums.eDamage.Energy, Color.FromArgb(0, 192, 192), Color.FromArgb(0, 140, 140)),
                new BarSettings (Enums.eEffectType.Resistance, Enums.eDamage.Toxic, Color.FromArgb(0, 192, 192), Color.FromArgb(0, 140, 140)),
                new BarSettings (Enums.eEffectType.Resistance, Enums.eDamage.Psionic, Color.FromArgb(0, 192, 192), Color.FromArgb(0, 140, 140)),

                new BarSettings (Enums.eEffectType.Defense, Enums.eDamage.Smashing, Color.Magenta, Color.FromArgb(204, 0, 204)),
                new BarSettings (Enums.eEffectType.Defense, Enums.eDamage.Fire, Color.Magenta, Color.FromArgb(204, 0, 204)),
                new BarSettings (Enums.eEffectType.Defense, Enums.eDamage.Energy, Color.Magenta, Color.FromArgb(204, 0, 204)),
                new BarSettings (Enums.eEffectType.Defense, Enums.eDamage.Psionic, Color.Magenta, Color.FromArgb(204, 0, 204)),
                new BarSettings (Enums.eEffectType.Defense, Enums.eDamage.Melee, Color.Magenta, Color.FromArgb(204, 0, 204)),
                new BarSettings (Enums.eEffectType.Defense, Enums.eDamage.Ranged, Color.Magenta, Color.FromArgb(204, 0, 204)),
                new BarSettings (Enums.eEffectType.Defense, Enums.eDamage.AoE, Color.Magenta, Color.FromArgb(204, 0, 204)),
                new BarSettings (Enums.eEffectType.Elusivity, Color.FromArgb(163, 1, 231), Color.FromArgb(127, 1, 181)),

                new BarSettings (Enums.eEffectType.Enhancement, Enums.eMez.Held, Color.FromArgb(100, 70, 85), Color.FromArgb(48, 34, 41)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eMez.Stunned, Color.FromArgb(100, 70, 85), Color.FromArgb(48, 34, 41)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eMez.Sleep, Color.FromArgb(100, 70, 85), Color.FromArgb(48, 34, 41)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eMez.Immobilized, Color.FromArgb(100, 70, 85), Color.FromArgb(48, 34, 41)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eMez.Knockback, Color.FromArgb(100, 70, 85), Color.FromArgb(48, 34, 41)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eMez.Confused, Color.FromArgb(100, 70, 85), Color.FromArgb(48, 34, 41)),
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eMez.Terrorized, Color.FromArgb(100, 70, 85), Color.FromArgb(48, 34, 41)),

                new BarSettings (Enums.eEffectType.MezResist, Enums.eMez.Held, Color.FromArgb(90, 90, 120), Color.FromArgb(52, 52, 69)),
                new BarSettings (Enums.eEffectType.MezResist, Enums.eMez.Stunned, Color.FromArgb(90, 90, 120), Color.FromArgb(52, 52, 69)),
                new BarSettings (Enums.eEffectType.MezResist, Enums.eMez.Sleep, Color.FromArgb(90, 90, 120), Color.FromArgb(52, 52, 69)),
                new BarSettings (Enums.eEffectType.MezResist, Enums.eMez.Immobilized, Color.FromArgb(90, 90, 120), Color.FromArgb(52, 52, 69)),
                new BarSettings (Enums.eEffectType.MezResist, Enums.eMez.Knockback, Color.FromArgb(90, 90, 120), Color.FromArgb(52, 52, 69)),
                new BarSettings (Enums.eEffectType.MezResist, Enums.eMez.Confused, Color.FromArgb(90, 90, 120), Color.FromArgb(52, 52, 69)),
                new BarSettings (Enums.eEffectType.MezResist, Enums.eMez.Terrorized, Color.FromArgb(90, 90, 120), Color.FromArgb(52, 52, 69)),
                new BarSettings (Enums.eEffectType.MezResist, Enums.eMez.Teleport, Color.FromArgb(90, 90, 120), Color.FromArgb(52, 52, 69)),

                new BarSettings (Enums.eEffectType.SpeedRunning, Color.FromArgb(0, 192, 128), Color.FromArgb(0, 140, 94)),
                //new BarSettings (Enums.eEffectType.MaxRunSpeed, Color.FromArgb(0, 192, 128), Color.FromArgb(0, 140, 94)),
                new BarSettings (Enums.eEffectType.SpeedJumping, Color.FromArgb(0, 192, 128), Color.FromArgb(0, 140, 94)),
                //new BarSettings (Enums.eEffectType.JumpHeight, Color.FromArgb(0, 192, 128), Color.FromArgb(0, 140, 94)),
                //new BarSettings (Enums.eEffectType.MaxJumpSpeed, Color.FromArgb(0, 192, 128), Color.FromArgb(0, 140, 94)),
                new BarSettings (Enums.eEffectType.SpeedFlying, Color.FromArgb(0, 192, 128), Color.FromArgb(0, 140, 94)),
                //new BarSettings (Enums.eEffectType.MaxFlySpeed, Color.FromArgb(0, 192, 128), Color.FromArgb(0, 140, 94)),
                new BarSettings (Enums.eEffectType.ResEffect, Enums.eEffectType.SpeedRunning, Color.FromArgb(90, 120, 110), Color.FromArgb(52, 69, 63)),
                // Enhancement (slow)
                new BarSettings (Enums.eEffectType.Enhancement, Enums.eEffectType.SpeedRunning, Color.FromArgb(90, 120, 110), Color.FromArgb(52, 69, 63)),

                new BarSettings (Enums.eEffectType.StealthRadius, Color.FromArgb(106, 121, 136), Color.FromArgb(84, 95, 107)),
                new BarSettings (Enums.eEffectType.StealthRadiusPlayer, Color.FromArgb(106, 121, 136), Color.FromArgb(84, 95, 107)),
                new BarSettings (Enums.eEffectType.PerceptionRadius, Color.FromArgb(106, 121, 136), Color.FromArgb(84, 95, 107))
            };

            EffectListOrder = EffectListOrder
                .AsEnumerable()
                .OrderBy(e => (int)new Build.FXIdentifierKey
                {
                    EffectType = e.EffectType,
                    TargetEffectType = e.TargetEffectType,
                    DamageType = e.DamageType,
                    MezType = e.MezType
                }.L1Group)
                .ToList();
            #endregion
            ThemeManager.ThemeChanged += ApplyTheme;
            HandleCreated += (_, _) => WinApi.SetDarkMode(Handle, true);
            KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
            ApplyTheme();
            ShowBonusView();
        }

        private void btnClose_Click()
        {
            Close();
        }

        private void chkOnTop_CheckedChanged()
        {
            TopMost = chkOnTop.Checked;
        }

        private void DisplayList()
        {
            var selectedKey = lstSets.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.Name;
            var topKey = lstSets.TopItem?.Name;
            var items = new string[3];
            lstSets.BeginUpdate();
            lstSets.Items.Clear();
            var imageIndex = -1;
            FillImageList();
            foreach (var s in MidsContext.Character.CurrentBuild.SetBonuses)
            {
                for (var i = 0; i < s.SetInfo.Length; i++)
                {
                    var setInfo = s.SetInfo;

                    items[0] = DatabaseAPI.Database.EnhancementSets[setInfo[i].SetIDX].DisplayName;
                    var power = MidsContext.Character.CurrentBuild.Powers[s.PowerIndex].Power;
                    items[1] = power?.DisplayName ?? "";
                    items[2] = $"{setInfo[i].SlottedCount}/{DatabaseAPI.GetEnhancementSetProjection(setInfo[i].SetIDX).VisiblePieces.Count}";
                    imageIndex++;
                    lstSets.Items.Add(new ListViewItem(items, imageIndex));
                    lstSets.Items[^1].Tag = setInfo[i].SetIDX;
                    lstSets.Items[^1].Name = $"{power?.FullName}\u001f{DatabaseAPI.Database.EnhancementSets[setInfo[i].SetIDX].Uid}";
                }
            }

            lstSets.EndUpdate();
            if (lstSets.Items.Count > 0)
            {
                var selected = lstSets.Items.Cast<ListViewItem>().FirstOrDefault(item =>
                    string.Equals(item.Name, selectedKey, StringComparison.OrdinalIgnoreCase)) ?? lstSets.Items[0];
                selected.Selected = true;
                var top = lstSets.Items.Cast<ListViewItem>().FirstOrDefault(item =>
                    string.Equals(item.Name, topKey, StringComparison.OrdinalIgnoreCase));
                if (top != null) lstSets.TopItem = top;
            }
            else
            {
                rtxtInfo.Clear(); selectedSetBonuses.Rows.Clear(); selectedSetTitle.Text = "Choose a set";
                selectedSetIcon.Image?.Dispose(); selectedSetIcon.Image = null;
                while (selectedEnhancements.Controls.Count > 0) selectedEnhancements.Controls[0].Dispose();
            }

            FillEffectView(bonusViews.SelectedIndex == 1);
        }

        private void FillEffectView(bool getDetails = false)
        {
            appliedSources.Rows.Clear();
            var str1 = "";
            var countDict = new Dictionary<int, int>();

            var hasOvercap = false;
            EnhancementSet enhancementSet = null;
            foreach (var s in MidsContext.Character.CurrentBuild.SetBonuses)
            {
                for (var index2 = 0; index2 < s.SetInfo.Length; index2++)
                {
                    if (s.SetInfo[index2].Powers.Length <= 0) continue;

                    var setInfo = s.SetInfo;
                    enhancementSet = DatabaseAPI.Database.EnhancementSets[setInfo[index2].SetIDX];
                    var str2 = str1 + RTF.Color(RTF.ElementID.Invention) + RTF.Underline(RTF.Bold(enhancementSet.DisplayName));
                    if (MidsContext.Character.CurrentBuild.Powers[s.PowerIndex].NIDPowerset > -1)
                    {
                        str2 += $"{RTF.Crlf()}{RTF.Color(RTF.ElementID.Faded)}({MidsContext.Character.CurrentBuild.Powers[s.PowerIndex].Power?.DisplayName})";
                    }

                    var str3 = $"{str2}{RTF.Crlf()}{RTF.Color(RTF.ElementID.Text)}";
                    var str4 = "";
                    for (var index4 = 0; index4 < enhancementSet.Bonus.Length; index4++)
                    {
                        if (!((setInfo[index2].SlottedCount >= enhancementSet.Bonus[index4].Slotted) &
                              enhancementSet.BonusAppliesInContext(index4, false, MidsContext.Config.Inc.DisablePvE)))
                        {
                            continue;
                        }

                        var localOverCap = false;
                        var str5 = enhancementSet.GetEffectString(index4, false, true, true);
                        if (string.IsNullOrWhiteSpace(str5)) continue;
                        str5 = $"  {str5}";
                        if (str4 != "")
                        {
                            str4 += RTF.Crlf();
                        }

                        foreach (var esb in enhancementSet.Bonus[index4].Index)
                        {
                            if (esb <= -1) continue;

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
                            str5 = $"{RTF.Italic(RTF.Color(RTF.ElementID.Warning))}{str5} >Cap{RTF.Color(RTF.ElementID.Text)}";
                            hasOvercap = true;
                        }

                        str4 += str5;
                    }

                    foreach (var si in s.SetInfo[index2].EnhIndexes)
                    {
                        var index5 = DatabaseAPI.IsSpecialEnh(si);
                        if (index5 <= -1) continue;
                        if (str4 != "")
                        {
                            str4 += RTF.Crlf();
                        }

                        var str5 = $"{str4}{RTF.Color(RTF.ElementID.Enhancement)}";
                        var localOverCap = false;
                        var str6 = "  " + DatabaseAPI.Database.EnhancementSets[s.SetInfo[index2].SetIDX].GetEffectString(index5, true, true, true);
                        foreach (var sb in DatabaseAPI.Database.EnhancementSets[s.SetInfo[index2].SetIDX].SpecialBonus[index5].Index)
                        {
                            if (sb <= -1) continue;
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
                            str6 = $"{RTF.Italic(RTF.Color(RTF.ElementID.Warning))}{str6} >Cap{RTF.Color(RTF.ElementID.Text)}";
                            hasOvercap = true;
                        }

                        str4 = str5 + str6;
                    }

                    str1 = str3 + str4 + RTF.Crlf() + RTF.Crlf();
                }
            }

            var str7 = hasOvercap
                ? RTF.Color(RTF.ElementID.Invention) + RTF.Underline(RTF.Bold("Information:")) + RTF.Crlf() +
                  RTF.Color(RTF.ElementID.Text) +
                  "One or more set bonuses have exceeded the 5 bonus cap, and will not affect your stats. Scroll down this list to find bonuses marked as '" +
                  RTF.Italic(RTF.Color(RTF.ElementID.Warning) + ">Cap") + RTF.Color(RTF.ElementID.Text) + "'" +
                  RTF.Crlf() + RTF.Crlf()
                : "";
            var str8 = RTF.StartRTF(Font) + str7 + str1 + RTF.EndRTF(Font);
            if (rtxtFX.Rtf != str8) rtxtFX.Rtf = str8;
            var iStr = "";
            if (!getDetails)
            {
                var cumulativeSetBonuses = MidsContext.Character.CurrentBuild.GetCumulativeSetBonuses().ToArray();
                Array.Sort(cumulativeSetBonuses);

                foreach (var csb in cumulativeSetBonuses)
                {
                    if (iStr != "") iStr += RTF.Crlf();
                    var str2 = csb.BuildEffectString(true, "", false, false, false, true);
                    if (!str2.StartsWith("+")) str2 = "+" + str2;
                    str2 = Regex.Replace(str2, @"Endurance\b|Max End", "Max Endurance");
                    iStr += RTF.ToRTF(str2);
                }
            }
            else
            {
                var effectSources = MidsContext.Character.CurrentBuild.GetEffectSources();
                var pickedGroups = new Dictionary<Enums.eFXSubGroup, bool>();
                foreach (var fxGroup in effectSources)
                {
                    if (fxGroup.Key.EffectType == Enums.eEffectType.GrantPower |
                        fxGroup.Key.EffectType == Enums.eEffectType.EntCreate |
                        fxGroup.Key.EffectType == Enums.eEffectType.EntCreate_x |
                        fxGroup.Key.EffectType == Enums.eEffectType.Null |
                        fxGroup.Key.EffectType == Enums.eEffectType.NullBool |
                        fxGroup.Key.EffectType == Enums.eEffectType.ExecutePower)
                    {
                        continue;
                    }

                    var l2Group = fxGroup.Key.L2Group;
                    if (l2Group != Enums.eFXSubGroup.NoGroup && pickedGroups.ContainsKey(l2Group))
                    {
                        continue;
                    }

                    if (l2Group != Enums.eFXSubGroup.NoGroup)
                    {
                        pickedGroups.Add(l2Group, true);
                    }

                    var effectName = Enums.GetEffectName(fxGroup.Key.EffectType);
                    if (fxGroup.Key.MezType != Enums.eMez.None)
                    {
                        effectName += $"({Enums.GetMezName(fxGroup.Key.MezType)})";
                    }

                    if (fxGroup.Key.DamageType != Enums.eDamage.None)
                    {
                        effectName += $"({Enums.GetDamageName(fxGroup.Key.DamageType)})";
                    }

                    if (fxGroup.Key.TargetEffectType != Enums.eEffectType.None)
                    {
                        effectName += $"({Enums.GetEffectName(fxGroup.Key.TargetEffectType)})";
                    }

                    if (iStr != "") iStr += RTF.Crlf();
                    var fxTypePercent = fxGroup.Key.EffectType == Enums.eEffectType.Endurance || effectSources[fxGroup.Key].Count > 0 && effectSources[fxGroup.Key].First().Fx.DisplayPercentage;
                    var fxSumMag = effectSources[fxGroup.Key].Count > 0
                        ? effectSources[fxGroup.Key].Sum(e => e.Mag)
                        : 0;

                    var fxBlockStr = "";
                    if (l2Group != Enums.eFXSubGroup.NoGroup)
                    {
                        fxBlockStr += fxGroup.Key.L2GroupText();
                    }
                    else
                    {
                        fxBlockStr += Regex.Replace(fxGroup.Key.EffectType.ToString(), @"Endurance\b|Max End", "Max Endurance");
                        fxBlockStr += fxGroup.Key.MezType != Enums.eMez.None ? $" ({fxGroup.Key.MezType})" : "";
                        fxBlockStr += fxGroup.Key.DamageType != Enums.eDamage.None ? $" ({fxGroup.Key.DamageType})" : "";
                        fxBlockStr += fxGroup.Key.TargetEffectType != Enums.eEffectType.None ? $" ({fxGroup.Key.TargetEffectType})" : "";
                    }
                    var fxTotalText = fxTypePercent
                        ? $"{DisplayValueFormatter.FormatPercentValue(fxSumMag * (fxGroup.Key.EffectType == Enums.eEffectType.Endurance ? 1 : 100), 2)}%"
                        : DisplayValueFormatter.FormatNumber(fxSumMag, 2);
                    var groupRow = appliedSources.Rows[appliedSources.Rows.Add("⌄  " + fxBlockStr, fxTotalText, "")];
                    groupRow.Tag = true;
                    groupRow.DefaultCellStyle.BackColor = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView.HeaderTop;
                    fxBlockStr = RTF.ToRTF($"{fxBlockStr} ({fxTotalText} Total)");
                    foreach (var e in effectSources[fxGroup.Key])
                    {
                        //if ((e.AffectedEntity & Enums.eEntity.Caster) == Enums.eEntity.None) continue;
                        //if (e.EntitiesAutoHit != Enums.eEntity.None & ((e.EntitiesAutoHit & Enums.eEntity.Caster) == Enums.eEntity.None)) continue;
                        fxBlockStr += RTF.Crlf();
                        string effectString;
                        effectString = l2Group != Enums.eFXSubGroup.NoGroup
                            ? e.Fx.BuildEffectString(true, "", false, false, false, true).Replace(effectName, fxGroup.Key.L2GroupText())
                            : e.Fx.BuildEffectString(true, "", false, false, false, true);

                        if (!effectString.StartsWith("+"))
                        {
                            effectString = $"+{effectString}";
                        }

                        effectString = Regex.Replace(effectString, @"Endurance\b|Max End", "Max Endurance");
                        var source = e.IsFromEnh ? e.Enhancement?.LongName : e.EnhSet;
                        var recipient = e.AffectedEntity == Enums.eEntity.Caster ? "Self" : e.AffectedEntity == Enums.eEntity.MyPet ? "Pets" : e.AffectedEntity.ToString();
                        var sourceRow = appliedSources.Rows[appliedSources.Rows.Add("    " + string.Join(" — ", new[] { source, e.Power }.Where(value => !string.IsNullOrWhiteSpace(value))), effectString, recipient)];
                        sourceRow.Tag = groupRow;
                        fxBlockStr += RTF.ToRTF($"    {(e.PvMode == Enums.ePvX.PvP ? "[PVP] " : "")}{effectString}");
                        switch (e.AffectedEntity)
                        {
                            case Enums.eEntity.MyPet:
                                fxBlockStr += @" to Pets";
                                break;
                            case Enums.eEntity.Caster:
                                fxBlockStr += @" to Self";
                                break;
                        }
                        if (e.EnhSet != "" & e.Power != "" & !e.IsFromEnh)
                        {
                            fxBlockStr += $"{RTF.Crlf()}    (From {RTF.Color(RTF.ElementID.Invention)}{RTF.ToRTF(e.EnhSet)}{RTF.Color(RTF.ElementID.Text)} in {RTF.ToRTF(e.Power)})";
                        }
                        else if (e.IsFromEnh)
                        {
                            if (e.Enhancement != null)
                            {
                                fxBlockStr += $"{RTF.Crlf()}    (From {RTF.Color(RTF.ElementID.Enhancement)}{RTF.ToRTF(e.Enhancement.LongName)}{RTF.Color(RTF.ElementID.Text)} in {RTF.ToRTF(e.Power)})";
                            }
                        }
                    }

                    iStr += fxBlockStr;
                }
            }

            var str9 = RTF.StartRTF(Font) + iStr + RTF.EndRTF(Font);
            if (rtApplied.Rtf == str9)
            {
                return;
            }

            rtApplied.Rtf = str9;
        }

        private Bitmap DrawEnhancementSetBitmap(int w, int h, int imgIndex)
        {
            var xb = new ExtendedBitmap(w, h);
            xb.Graphics.Clear(Color.Transparent);
            var graphics = xb.Graphics;
            var destRect = new Rectangle(0, 0, xb.Size.Width, xb.Size.Height);

            AssetManager.DrawEnhancementSet(graphics, destRect, imgIndex);

            return xb.Bitmap ?? new Bitmap(w, h);
        }

        private void FillImageList()
        {
            /*
            AssetManager.LoadSets():
            for (var index = 0; index < retList.Count; index++)
            {
                DatabaseAPI.Database.EnhancementSets[index].ImageIdx = index;
            }
            */

            var imgSets = MidsContext.Character.CurrentBuild.SetBonuses
                .SelectMany(e => e.SetInfo.Where(f => f.SetIDX >= 0))
                .Select(e => DatabaseAPI.Database.EnhancementSets[e.SetIDX].Image)
                .Select(e => DatabaseAPI.Database.EnhancementSets.TryFindIndex(f => f.Image == e))
                .Select(e => DrawEnhancementSetBitmap(ilSet.ImageSize.Width, ilSet.ImageSize.Height, e))
                .ToArray();

            _ = ilSet.Handle;
            ilSet.Images.Clear();
            foreach (var img in imgSets)
            {
                ilSet.Images.Add(img);
                img.Dispose();
            }
        }

        private void Bar_Hover(object sender)
        {
            if (sender is not ctlLayeredBarPb bar)
            {
                return;
            }

            var barData = BarsFX[bar.Name];
            var barValues = bar.GetValues();
            var sEffects = MidsContext.Character.CurrentBuild.GetEffectSources();
            var overlayVector = OverlayText.Vector(barData);
            var overlayDmgType = OverlayText.DamageType(barData);
            var overlayMezType = OverlayText.MezType(barData);
            var overlayTargetEffect = OverlayText.TargetEffect(barData);
            var overlayValuePercent = OverlayText.HasPercentage(barData);
            var plusSignEnabled = OverlayText.HasPlusSign(barData);

            if (barData.EffectType == Enums.eEffectType.Recovery)
            {
                barValues["totalsvalue"] += 100;
            }

            var ttext = $"{(overlayDmgType != "" ? overlayDmgType + " " : "")}{overlayVector}{overlayMezType}{overlayTargetEffect}";
            string FormatOverlayValue(float value) => overlayValuePercent
                ? $"{DisplayValueFormatter.FormatPercentValue(value, 2)}%"
                : DisplayValueFormatter.FormatNumber(value, 2);
            if (barValues["setbuffs"] > 0)
            {
                ttext += $"\r\nFrom Sets: {(plusSignEnabled ? "+" : "")}{FormatOverlayValue(barValues["setbuffs"])}";
            }

            var fxPetMagSum = 0.0;
            var stext = string.Empty;
            var fxValue = sEffects.Where(x => OverlayText.Vector(x.Key) == overlayVector).Select(e => e.Value).FirstOrDefault();
            if (fxValue != null)
            {
                fxPetMagSum = fxValue.Where(v => v.AffectedEntity == Enums.eEntity.MyPet && v.IsFromEnh).Sum(x => x.Mag);
                
                if (fxPetMagSum > 0)
                {
                    stext += $" (Pets: {DisplayValueFormatter.FormatPercentFromScale(fxPetMagSum, 0)}%)";
                }
            }

            if (!string.IsNullOrWhiteSpace(stext))
            {
                ttext += stext;
            }
            
            if (barValues["totalsvalue"] > 0) // & Math.Abs(barValues["setbuffs"] - barValues["totalsvalue"]) > float.Epsilon)
            {
                ttext += $"\r\nTotal: {(plusSignEnabled ? "+" : "")}{FormatOverlayValue(barValues["totalsvalue"])}";
            }

            bar.SetTip(ttext);
        }

        private void frmSetViewer_FormClosed(object? sender, FormClosedEventArgs e)
        {
            myParent.FloatSets(false);
        }

        private void frmSetViewer_Load(object? sender, EventArgs e)
        {
            lstSets.EnableDoubleBuffer();
            panelBars.EnableDoubleBuffer();
        }

        private void frmSetViewer_Move(object? sender, EventArgs e)
        {
            StoreLocation();
        }

        private void lstSets_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (lstSets.SelectedItems.Count < 1) return;
            var item = lstSets.SelectedItems[0];
            var setId = Convert.ToInt32(item.Tag);
            var set = DatabaseAPI.Database.EnhancementSets[setId];
            selectedSetTitle.Text = $"{set.DisplayName}\n{item.SubItems[1].Text} • {item.SubItems[2].Text} pieces";
            selectedSetIcon.Image?.Dispose();
            var bitmap = new Bitmap(48, 48);
            using (var graphics = Graphics.FromImage(bitmap)) AssetManager.DrawEnhancementSet(graphics, new Rectangle(0, 0, 48, 48), setId);
            selectedSetIcon.Image = bitmap;
            while (selectedEnhancements.Controls.Count > 0) selectedEnhancements.Controls[0].Dispose();
            foreach (var id in DatabaseAPI.GetEnhancementSetProjection(setId).VisiblePieces.Select(piece => piece.Variants.Values.FirstOrDefault(-1)).Where(id => id >= 0 && id < DatabaseAPI.Database.Enhancements.Length))
            {
                var enhancement = DatabaseAPI.Database.Enhancements[id];
                var icon = new PictureBox { Name = "setEnhancementIcon", Width = 42, Height = 42, Margin = new Padding(3), AccessibleName = enhancement.LongName };
                icon.Paint += (_, args) => AssetManager.TryDrawNamedEnhancementAt(args.Graphics, icon.ClientRectangle, enhancement, Enums.eEnhGrade.SingleO);
                selectedEnhancements.Controls.Add(icon);
            }
            rtxtInfo.Rtf = RTF.StartRTF(Font) + EnhancementSetCollection.GetSetInfoLongRTF(
                setId, Convert.ToInt32(item.SubItems[2].Text.Split('/')[0])) + RTF.EndRTF(Font);
            selectedSetBonuses.Rows.Clear();
            var count = Convert.ToInt32(item.SubItems[2].Text.Split('/')[0]);
            for (var i = 0; i < set.Bonus.Length; i++)
            {
                var description = set.GetEffectString(i, false, true, true, true);
                if (string.IsNullOrWhiteSpace(description)) continue;
                var active = count >= set.Bonus[i].Slotted && set.BonusAppliesInContext(i, false, MidsContext.Config.Inc.DisablePvE);
                var row = selectedSetBonuses.Rows[selectedSetBonuses.Rows.Add((active ? "✓ " : "") + set.Bonus[i].Slotted, description)];
                row.DefaultCellStyle.ForeColor = active ? Color.LightGreen : Color.Silver;
            }
            selectedSetBonuses.ClearSelection();
        }

        private void ToggleSourceGroup(int index)
        {
            if (index < 0 || index >= appliedSources.Rows.Count || appliedSources.Rows[index].Tag is not bool expanded) return;
            var group = appliedSources.Rows[index];
            group.Tag = !expanded;
            group.Cells[0].Value = (expanded ? "›" : "⌄") + group.Cells[0].Value?.ToString()?[1..];
            foreach (DataGridViewRow row in appliedSources.Rows)
                if (ReferenceEquals(row.Tag, group)) row.Visible = !expanded;
        }

        public void SetLocation()
        {
            var rectangle = new Rectangle
            {
                X = MainModule.MidsController.SzFrmSets.X, Y = MainModule.MidsController.SzFrmSets.Y
            };
            if (rectangle.X < 1)
            {
                rectangle.X = myParent.Left + 8;
            }

            if (rectangle.Y < 32)
            {
                rectangle.Y = myParent.Top + (myParent.Height - myParent.ClientSize.Height);// +myParent.GetPrimaryBottom();
            }

            Top = rectangle.Y;
            Left = rectangle.X;
        }

        private void StoreLocation()
        {
            if (!MainModule.MidsController.IsAppInitialized) return;
            MainModule.MidsController.SzFrmSets.X = Left;
            MainModule.MidsController.SzFrmSets.Y = Top;

        }

        private void ApplyTheme()
        {
            ThemeManager.ApplyToolColors(this);
            foreach (DataGridViewColumn column in appliedSources.Columns)
            {
                column.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                column.DefaultCellStyle.Padding = new Padding(4);
            }
            if (BarsFX != null && panelBars.Visible) DrawBars();
        }

        public void UpdateData()
        {
            if (myParent == null || MidsContext.Character?.CurrentBuild == null) return;
            buildContext.Text = ThemeManager.ToolBuildContext();
            DisplayList();
            ShowBonusView();
        }

        private class BarSettings
        {
            public Enums.eEffectType EffectType;
            public Enums.eEffectType TargetEffectType;
            public Enums.eDamage DamageType;
            public Enums.eMez MezType;
            public Color SetBuffsColor;
            public Color TotalsColor;

            public BarSettings(Enums.eEffectType effectType, Color setBuffsColor, Color totalsColor)
            {
                EffectType = effectType;
                TargetEffectType = Enums.eEffectType.None;
                DamageType = Enums.eDamage.None;
                MezType = Enums.eMez.None;
                SetBuffsColor = setBuffsColor;
                TotalsColor = totalsColor;
            }

            public BarSettings(Enums.eEffectType effectType, Enums.eEffectType targetEffectType, Color setBuffsColor, Color totalsColor)
            {
                EffectType = effectType;
                TargetEffectType = targetEffectType;
                DamageType = Enums.eDamage.None;
                MezType = Enums.eMez.None;
                SetBuffsColor = setBuffsColor;
                TotalsColor = totalsColor;
            }

            public BarSettings(Enums.eEffectType effectType, Enums.eDamage damageType, Color setBuffsColor, Color totalsColor)
            {
                EffectType = effectType;
                TargetEffectType = Enums.eEffectType.None;
                DamageType = damageType;
                MezType = Enums.eMez.None;
                SetBuffsColor = setBuffsColor;
                TotalsColor = totalsColor;
            }

            public BarSettings(Enums.eEffectType effectType, Enums.eMez mezType, Color setBuffsColor, Color totalsColor)
            {
                EffectType = effectType;
                TargetEffectType = Enums.eEffectType.None;
                DamageType = Enums.eDamage.None;
                MezType = mezType;
                SetBuffsColor = setBuffsColor;
                TotalsColor = totalsColor;
            }

            public Build.FXIdentifierKey GetIdentifierKey()
            {
                return new Build.FXIdentifierKey
                {
                    EffectType = EffectType,
                    DamageType = DamageType,
                    MezType = MezType,
                    TargetEffectType = TargetEffectType
                };
            }
        }

        private int GetControlYPosition(int numHeaders, int numBars, int barHeight)
        {
            return (barHeight + 3) * numBars + 20 * numHeaders;
        }

        private float GetMultiScaleMaxValue(float barValue, float[] caps)
        {
            for (var i = 0; i < caps.Length; i++)
            {
                if (barValue < 0.75 * caps[i]) return caps[i];
            }

            return caps[^1];
        }

        private void DrawBars()
        {
            var cumulativeSetBonuses = MidsContext.Character.CurrentBuild.GetCumulativeSetBonuses();
            var displayStats = MidsContext.Character.DisplayStats;
            var l1Group = "";
            var nh = 0; // Nb of headers
            var nb = 0; // Nb of bars
            var yPos = 0;
            var offset = 0;
            const int hBar = 32;
            const int barLabelWidth = 110;
            BarsFX.Clear();
            panelBars.SuspendLayout();
            foreach (Control child in panelBars.Controls.Cast<Control>().ToArray()) child.Dispose();
            foreach (var st in EffectListOrder)
            {
                var fxId = new Build.FXIdentifierKey
                {
                    EffectType = st.EffectType,
                    TargetEffectType = st.TargetEffectType,
                    DamageType = st.DamageType,
                    MezType = st.MezType
                };

                yPos = GetControlYPosition(nh, nb, hBar);
                var fxL1Group = fxId.L1Group;
                var newHeader = false;
                var header = new Label();
                if (fxL1Group.ToString() != l1Group)
                {
                    if (nh > 0) offset += 2;
                    header.Location = new Point(0, yPos + offset);
                    header.ForeColor = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView.Text;
                    header.BackColor = panelBars.BackColor;
                    header.Font = new Font("Segoe UI", 9F, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Point, 0);
                    header.Size = new Size(panelBars.Size.Width - 20, 16);
                    header.Name = $"HeaderLabel{nh + 1}";
                    header.Text = fxL1Group.ToString();

                    newHeader = true;
                }

                var lBuffs = cumulativeSetBonuses.Where(e => e.EffectType == st.EffectType &
                                                             (st.DamageType == Enums.eDamage.None | st.DamageType == e.DamageType) &
                                                             (st.TargetEffectType == Enums.eEffectType.None | st.TargetEffectType == e.ETModifies) &
                                                             (st.MezType == Enums.eMez.None | st.MezType == e.MezType)).ToList();

                if (lBuffs.Count <= 0)
                {
                    //if (newHeader) offset -= 0;
                    continue;
                }

                if (newHeader)
                {
                    nh++;
                    panelBars.Controls.Add(header);
                    l1Group = fxL1Group.ToString();
                }

                yPos = GetControlYPosition(nh, nb, hBar);
                var bar = new ctlLayeredBarPb
                {
                    Location = new Point(barLabelWidth + 8, yPos + offset),
                    Size = new Size(panelBars.Size.Width - barLabelWidth - 28, hBar),
                    Name = $"Bar{nb + 1}",
                    MaximumBarValue = 100,
                    OverlayTextFont = new Font("Segoe UI", 11F, FontStyle.Regular, GraphicsUnit.Pixel, 0),
                    EnableOverlayText = true,
                    EnableOverlayOutline = true,
                    SideBySide = true,
                };
                bar.BarHover += Bar_Hover;

                var barLabel = new Label
                {
                    Location = new Point(2, yPos + offset - 1),
                    Size = new Size(barLabelWidth, hBar + 2),
                    Name = $"BarLabel{nb + 1}",
                    TextAlign = ContentAlignment.TopLeft,
                    Font = new Font("Segoe UI", 13F, FontStyle.Regular, GraphicsUnit.Pixel, 0),
                    ForeColor = Color.WhiteSmoke
                };

                bar.AssignNames(new List<(string name, Color color)>
                {
                    ("setbuffs", Color.DodgerBlue),
                    ("totalsvalue", Color.LightSlateGray)
                });
                
                var totalsValue = st.EffectType switch
                {
                    Enums.eEffectType.Resistance => displayStats.DamageResistance((int) st.DamageType, false),
                    Enums.eEffectType.Defense => displayStats.Defense((int) st.DamageType),
                    Enums.eEffectType.Regeneration => displayStats.HealthRegenPercent(false),
                    Enums.eEffectType.HitPoints => displayStats.HealthHitpointsNumeric(false),
                    Enums.eEffectType.Absorb => Math.Min(displayStats.Absorb, DatabaseAPI.GetClassHitPoints(MidsContext.Character.Archetype)),
                    Enums.eEffectType.Recovery => displayStats.EnduranceRecoveryPercentage(false) - 100,
                    Enums.eEffectType.Endurance => displayStats.EnduranceMaxEnd - 100,
                    Enums.eEffectType.SpeedRunning => displayStats.MovementRunSpeed(Enums.eSpeedMeasure.FeetPerSecond, false),
                    Enums.eEffectType.SpeedJumping => displayStats.MovementJumpSpeed(Enums.eSpeedMeasure.FeetPerSecond, false),
                    Enums.eEffectType.JumpHeight => displayStats.MovementJumpHeight(Enums.eSpeedMeasure.FeetPerSecond),
                    Enums.eEffectType.SpeedFlying => displayStats.MovementFlySpeed(Enums.eSpeedMeasure.MilesPerHour, false),
                    
                    Enums.eEffectType.StealthRadius => MidsContext.Character.Totals.StealthPvE,
                    Enums.eEffectType.StealthRadiusPlayer => MidsContext.Character.Totals.StealthPvP,
                    Enums.eEffectType.PerceptionRadius => displayStats.Perception(false),
                    
                    Enums.eEffectType.RechargeTime => displayStats.BuffHaste(false) - 100,
                    Enums.eEffectType.ToHit => displayStats.BuffToHit,
                    Enums.eEffectType.DamageBuff => displayStats.BuffDamage(false),
                    Enums.eEffectType.Elusivity => MidsContext.Character.Totals.ElusivityMax,
                    Enums.eEffectType.Enhancement => st.TargetEffectType switch
                    {
                        Enums.eEffectType.RechargeTime => displayStats.BuffHaste(false) - 100,
                        Enums.eEffectType.Accuracy => displayStats.BuffAccuracy,
                        Enums.eEffectType.EnduranceDiscount => displayStats.BuffEndRdx,
                        _ => 0
                    },
                    _ => 0
                };

                var fx = lBuffs.First(); 
                var fxMagAdjusted = fx.Mag * st.EffectType switch
                {
                    Enums.eEffectType.DamageBuff => 100,
                    Enums.eEffectType.Enhancement => 100,
                    Enums.eEffectType.Regeneration => 100,
                    Enums.eEffectType.Resistance => 100,
                    Enums.eEffectType.Recovery => 100,
                    Enums.eEffectType.Defense => 100,
                    Enums.eEffectType.SpeedRunning => 100,
                    Enums.eEffectType.SpeedJumping => 100,
                    Enums.eEffectType.JumpHeight => 100,
                    Enums.eEffectType.SpeedFlying => 100,
                    Enums.eEffectType.ResEffect => 100,
                    Enums.eEffectType.MezResist => 100,
                    _ => 1
                };

                totalsValue = st.EffectType switch
                {
                    Enums.eEffectType.SpeedRunning => Math.Max(0, totalsValue / Statistics.BaseRunSpeed * 100 - 100),
                    Enums.eEffectType.SpeedJumping => Math.Max(0, totalsValue / Statistics.BaseJumpSpeed * 100 - 100),
                    Enums.eEffectType.SpeedFlying => Math.Max(0, totalsValue / Statistics.BaseFlySpeed * 100 - 100),
                    Enums.eEffectType.JumpHeight => Math.Max(0, totalsValue / Statistics.BaseJumpHeight * 100 - 100),
                    Enums.eEffectType.MezResist => MidsContext.Character.Totals.MezRes[(int)st.MezType],
                    Enums.eEffectType.Enhancement => st.TargetEffectType == Enums.eEffectType.SpeedRunning ? 0 : totalsValue, 
                    _ => totalsValue
                };

                if (Math.Abs(fxMagAdjusted - totalsValue) < float.Epsilon) totalsValue = 0;

                bar.MaximumBarValue = st.EffectType switch
                {
                    Enums.eEffectType.DamageBuff => DatabaseAPI.GetClassDamageCap(MidsContext.Character.Archetype) * 100 - 100,
                    Enums.eEffectType.Regeneration => DatabaseAPI.GetClassRegenCap(MidsContext.Character.Archetype) * 100,
                    Enums.eEffectType.HitPoints => DatabaseAPI.GetClassHitPointCap(MidsContext.Character.Archetype),
                    Enums.eEffectType.Recovery => GetMultiScaleMaxValue(Math.Max(fxMagAdjusted, totalsValue), new float[] {50, 100, 260, 510, 760}),
                    Enums.eEffectType.Endurance => 50,
                    Enums.eEffectType.SpeedRunning => MidsContext.Character.Totals.MaxRunSpd / Statistics.BaseRunSpeed * 100 + 25,
                    Enums.eEffectType.SpeedJumping => MidsContext.Character.Totals.MaxJumpSpd / Statistics.BaseJumpSpeed * 100 + 25,
                    Enums.eEffectType.SpeedFlying => MidsContext.Character.Totals.MaxFlySpd / Statistics.BaseFlySpeed * 100 + 25,
                    Enums.eEffectType.StealthRadius => 1000,
                    Enums.eEffectType.StealthRadiusPlayer => 1000,
                    Enums.eEffectType.PerceptionRadius => 1000,
                    Enums.eEffectType.MezResist => 500,
                    Enums.eEffectType.Enhancement => st.TargetEffectType switch
                    {
                        Enums.eEffectType.Accuracy => 200,
                        Enums.eEffectType.RechargeTime => 400,
                        _ => 100
                    },
                    _ => 100
                };

                var idk = st.GetIdentifierKey();
                bar.AssignValues(new List<float> {fxMagAdjusted, totalsValue});

                bar.OverlayText = OverlayText.HasPercentage(idk)
                    ? $"{DisplayValueFormatter.FormatPercentValue(fxMagAdjusted, 2)}%"
                    : DisplayValueFormatter.FormatNumber(fxMagAdjusted, 2);

                barLabel.Text = OverlayText.ShortLabel(idk);
                panelBars.Controls.Add(bar);
                panelBars.Controls.Add(barLabel);
                BarsFX.Add(bar.Name, new Build.FXIdentifierKey
                {
                    EffectType = st.EffectType,
                    TargetEffectType = st.TargetEffectType,
                    DamageType = st.DamageType,
                    MezType = st.MezType
                });

                nb++;
            }

            panelBars.ResumeLayout();
            panelBars.RecalculateLayout();
        }

        private void ShowBonusView()
        {
            var graphs = bonusViews.SelectedIndex == 2;
            panelBars.Visible = true;
            bonusRightLayout.RowStyles[2].Height = graphs ? 0 : 60;
            bonusRightLayout.RowStyles[3].Height = graphs ? 100 : 40;
            bonusTextLayout.Visible = !graphs;
            appliedSources.Visible = bonusViews.SelectedIndex == 1;
            rtApplied.Visible = bonusViews.SelectedIndex == 0;
            rtxtFX.Visible = bonusViews.SelectedIndex == 0;
            bonusTextLayout.RowStyles[0].Height = bonusViews.SelectedIndex == 0 ? 55 : 100;
            bonusTextLayout.RowStyles[1].Height = bonusViews.SelectedIndex == 0 ? 45 : 0;
            Label1.Text = graphs ? "Set contributions vs. build totals — hover for details"
                : bonusViews.SelectedIndex == 1 ? "Build effects by source and recipient" : "Set bonus summary and per-set details";
            FillEffectView(bonusViews.SelectedIndex == 1);
            DrawBars();
        }

    }
}
