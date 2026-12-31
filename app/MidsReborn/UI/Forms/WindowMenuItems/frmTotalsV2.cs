using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.WindowMenuItems
{
    public partial class frmTotalsV2 : Form
    {
        private readonly MainWindow2 _myParent;
        private bool _syncKeepOnTop;
        private bool _layingOutCharts;
        private readonly List<Enums.eMez> MezList = new()
        {
            Enums.eMez.Held, Enums.eMez.Stunned, Enums.eMez.Sleep, Enums.eMez.Immobilized,
            Enums.eMez.Knockback, Enums.eMez.Knockup, Enums.eMez.Repel, Enums.eMez.Confused, Enums.eMez.Terrorized,
            Enums.eMez.Taunt, Enums.eMez.Placate, Enums.eMez.Teleport
        };

        private readonly List<Enums.eEffectType> DebuffEffectsList = new()
        {
            Enums.eEffectType.Defense, Enums.eEffectType.Endurance, Enums.eEffectType.Recovery,
            Enums.eEffectType.PerceptionRadius, Enums.eEffectType.ToHit, Enums.eEffectType.RechargeTime,
            Enums.eEffectType.SpeedRunning, Enums.eEffectType.Regeneration
        };


        public frmTotalsV2(ref MainWindow2 parentForm)
        {
            _myParent = parentForm;
            InitializeComponent();
            Icon = Resources.MRB_Icon_Concept;
            TopMost = keepOnTopCheckBox.Checked = MidsContext.Config.AdvancedTotalsKeepOnTop;
            keepOnTopCheckBox.CheckedChanged += KeepOnTopChanged;
            FormClosed += (_, _) => _myParent.FloatTotals(false);
            Load += (_, _) => { SetUnitRadioButtons(); ApplyTheme(); UpdateData(); };
            ThemeManager.ThemeChanged += ApplyTheme;
            ApplyTheme();
            SelectPage(0);
        }

        protected override void WndProc(ref Message message)
        {
            if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
        }

        private void ApplyTheme()
        {
            ThemeManager.ApplyToolColors(this);
            var theme = ThemeManager.CurrentTheme ?? ThemeManager.DesignTime;
            var caption = (TableLayoutPanel)Controls.Find("toolCaption", true).Single();
            var title = (Label)caption.GetControlFromPosition(1, 0)!;
            title.Text = "Advanced Totals";
            title.Font = new Font("Segoe UI", 15, FontStyle.Bold);
            title.Padding = new Padding(3, 0, 0, 0);
            foreach (var band in Controls.Find("toolSectionBand", true).OfType<MidsCardPanel>()
                         .Concat(Controls.Find("modeBadge", true).OfType<MidsCardPanel>()))
            {
                band.CardTopColor = theme.Button.GradientTop;
                band.CardColor = theme.Button.GradientBottom;
            }
            modeLabel.BackColor = Color.Transparent;
            LayoutCharts();
        }

        private void KeepOnTopChanged(object? sender, EventArgs args)
        {
            if (_syncKeepOnTop) return;
            try { CommitKeepOnTop(keepOnTopCheckBox.Checked, MidsContext.Config.SaveConfigChecked); }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Keep on Top could not be saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // The same checked-save transaction is exercised with isolated storage in tests.
        internal void CommitKeepOnTop(bool value, Action save)
        {
            var previous = MidsContext.Config.AdvancedTotalsKeepOnTop;
            _syncKeepOnTop = true;
            try
            {
                MidsContext.Config.AdvancedTotalsKeepOnTop = value;
                TopMost = keepOnTopCheckBox.Checked = value;
                save();
            }
            catch
            {
                MidsContext.Config.AdvancedTotalsKeepOnTop = previous;
                TopMost = keepOnTopCheckBox.Checked = previous;
                throw;
            }
            finally { _syncKeepOnTop = false; }
        }

        private MidsVScrollPanel CreatePage(string name)
        {
            var page = new MidsVScrollPanel { Name = name, Dock = DockStyle.Fill,
                Padding = new Padding(8, 1, 8, 4), Margin = Padding.Empty };
            page.SizeChanged += (_, _) => LayoutCharts();
            page.AvailableClientWidthChanged += (_, _) => LayoutCharts();
            return page;
        }

        private RadioButton CreateUnitsButton(string name, string text)
        {
            var button = new RadioButton { Name = name, Text = text, AutoSize = true, Font = new Font("Segoe UI", 9),
                Margin = new Padding(2, 3, 10, 0) };
            button.CheckedChanged += rbUnits_CheckChanged;
            return button;
        }

        private Panel AddChartSection(MidsVScrollPanel page, string title, params CtlMultiGraph[] graphs)
        {
            var content = new Panel { Name = "chartContent" };
            content.Controls.AddRange(graphs);
            var card = ThemeManager.ToolSection(content, title);
            card.Dock = DockStyle.None;
            card.Margin = new Padding(0, 3, 0, 3);
            page.Controls.Add(card);
            return content;
        }

        private void SelectPage(int index)
        {
            var pages = new[] { panelTab1, panelTab2, panelTab3, panelTab4 };
            for (var i = 0; i < pages.Length; i++) pages[i].Visible = i == index;
            LayoutCharts();
        }

        private void LayoutCharts()
        {
            if (_layingOutCharts || panelTab4 == null) return;
            _layingOutCharts = true;
            try
            {
                var scale = Math.Max(DeviceDpi / 96f, Font.SizeInPoints / 11f);
                int Px(float value) => (int)Math.Round(value * scale);
                foreach (var page in new[] { panelTab1, panelTab2, panelTab3, panelTab4 })
                {
                    page.SuspendLayout();
                    var top = page.Padding.Top;
                    foreach (var card in page.Controls.OfType<MidsCardPanel>())
                    {
                        var rows = (TableLayoutPanel)card.Controls[0];
                        rows.RowStyles[0].Height = Px(26);
                        var content = (Panel)rows.GetControlFromPosition(0, 1)!;
                        var y = Px(2);
                        foreach (Control control in content.Controls)
                        {
                            control.Location = new Point(Px(5), y);
                            if (control is CtlMultiGraph graph)
                            {
                                graph.BackColor = Color.Black;
                                graph.ItemHeight = Px(13);
                                graph.PaddingY = Px(6);
                                graph.TextWidth = Px(187);
                                graph.PaddingX = Px(graph == graphElusivity ? 10 : 4);
                                graph.Height = Math.Max(Px(8), graph.ContentHeight + Px(4));
                            }
                            else control.Height = Px(28);
                            y += control.Height;
                        }
                        card.Height = Px(28) + y;
                        card.Top = top + card.Margin.Top;
                        top += card.Height + card.Margin.Vertical;
                    }
                    // Reserve the existing themed scrollbar's width before sizing the charts.
                    var height = top + page.Padding.Bottom;
                    var width = page.GetAvailableWidthForChildHeight(height) - page.Padding.Horizontal;
                    foreach (var card in page.Controls.OfType<MidsCardPanel>())
                    {
                        card.Left = page.Padding.Left;
                        card.Width = Math.Max(Px(300), width);
                        var rows = (TableLayoutPanel)card.Controls[0];
                        var content = (Panel)rows.GetControlFromPosition(0, 1)!;
                        foreach (Control control in content.Controls)
                        {
                            control.Width = Math.Max(Px(280), card.Width - Px(12));
                            if (control is CtlMultiGraph graph) graph.Draw();
                        }
                    }
                    page.ResumeLayout(true);
                    page.RecalculateLayout();
                }
            }
            finally { _layingOutCharts = false; }
        }

        public static void SetTitle(frmTotalsV2? frm)
        {
            if (frm == null) return;
            var toon = MidsContext.Character;
            var name = string.IsNullOrWhiteSpace(toon?.Name) ? "Unnamed Build" : toon.Name.Trim();
            if (frm.Text != "Advanced Totals") frm.Text = "Advanced Totals";
            frm.buildContextLabel.Text = $"{name} • {toon?.Archetype?.DisplayName} • Level {(toon?.Level ?? 0) + 1}";
            frm.modeLabel.Text = MidsContext.Config.Inc.DisablePvE ? "PvP" : "PvE";
        }

        private static string UcFirst(string s)
        {
            return char.ToUpper(s[0]) + s[1..].ToLower();
        }

        private string FormatVectorType(Type enumType, int vectorTypeIndex)
        {
            var name = UcFirst(Enum.GetName(enumType, vectorTypeIndex) ?? "Unknown");
            var r = new Regex(@"([A-Z])");
            name = r.Replace(name, " " + "$1").TrimStart();

            return name switch
            {
                "Stealth Radius" => "Stealth Radius (PvE)",
                "Stealth Radius Player" => "Stealth Radius (PvP)",
                "Aoe" => "AoE",
                "Held" => "Hold",
                "Terrorized" => "Fear",
                _ => name
            };
        }


        private void SetUnitRadioButtons()
        {
            radioButton1.Checked = MidsContext.Config.SpeedFormat == Enums.eSpeedMeasure.MilesPerHour;
            radioButton2.Checked = MidsContext.Config.SpeedFormat == Enums.eSpeedMeasure.KilometersPerHour;
            radioButton3.Checked = MidsContext.Config.SpeedFormat == Enums.eSpeedMeasure.FeetPerSecond;
            radioButton4.Checked = MidsContext.Config.SpeedFormat == Enums.eSpeedMeasure.MetersPerSecond;
        }


        private void UpdateMovementData()
        {
            const int graphBottomMargin = 8;
            var displayStats = MidsContext.Character.DisplayStats;
            var movementUnitSpeed = clsConvertibleUnitValue.FormatSpeedUnit(MidsContext.Config.SpeedFormat);
            var movementUnitDistance = clsConvertibleUnitValue.FormatDistanceUnit(MidsContext.Config.SpeedFormat);

            graphMovement.Clear();

            var runSpdBase = displayStats.Speed(Statistics.BaseRunSpeed, MidsContext.Config.SpeedFormat);
            var runSpdValue = displayStats.MovementRunSpeed(MidsContext.Config.SpeedFormat, false);
            var runSpdUncapped = displayStats.MovementRunSpeed(MidsContext.Config.SpeedFormat, true);
            graphMovement.AddItemPair("Run Speed",
                $"{runSpdValue:##0.##} {movementUnitSpeed}",
                Math.Max(0, runSpdBase),
                Math.Max(0, runSpdValue),
                Math.Max(0, runSpdUncapped),
                (runSpdUncapped > runSpdValue & runSpdValue > 0
                    ? $"{runSpdUncapped:##0.##} {movementUnitSpeed} Run Speed, capped at {runSpdValue:##0.##} {movementUnitSpeed}"
                    : $"{runSpdValue:##0.##} {movementUnitSpeed} Run Speed"
                ) +
                (runSpdBase > 0
                    ? $"\r\nBase: {runSpdBase:##0.##} {movementUnitSpeed}"
                    : "")

                );

            var jumpSpdBase = displayStats.Speed(Statistics.BaseJumpSpeed, Enums.eSpeedMeasure.FeetPerSecond);
            var jumpSpdValue = displayStats.MovementJumpSpeed(MidsContext.Config.SpeedFormat, false);
            var jumpSpdUncapped = displayStats.MovementJumpSpeed(MidsContext.Config.SpeedFormat, true);
            graphMovement.AddItemPair("Jump Speed",
                $"{jumpSpdValue:##0.##} {movementUnitSpeed}",
                Math.Max(0, jumpSpdBase),
                Math.Max(0, jumpSpdValue),
                Math.Max(0, jumpSpdUncapped),
                (jumpSpdUncapped > jumpSpdValue & jumpSpdValue > 0
                    ? $"{jumpSpdUncapped:##0.##} {movementUnitSpeed} Jump Speed, capped at {jumpSpdValue:##0.##} {movementUnitSpeed}"
                    : $"{jumpSpdValue:##0.##} {movementUnitSpeed} Jump Speed"
                ) +
                (jumpSpdBase > 0
                    ? $"\r\nBase: {jumpSpdBase:##0.##} {movementUnitSpeed}"
                    : "")


                );

            var jumpHeightBase = displayStats.Distance(Statistics.BaseJumpHeight, MidsContext.Config.SpeedFormat);
            var jumpHeightValue = displayStats.MovementJumpHeight(MidsContext.Config.SpeedFormat);
            graphMovement.AddItemPair("Jump Height",
                $"{jumpHeightValue:##0.##} {movementUnitDistance}",
                Math.Max(0, jumpHeightBase),
                Math.Max(0, jumpHeightValue),
                $"{jumpHeightValue:##0.##} {movementUnitDistance} Jump Height" +
                (jumpHeightBase > 0
                    ? $"\r\nBase: {jumpHeightBase:##0.##} {movementUnitDistance}"
                    : "")

                );

            var flySpeedValue = displayStats.MovementFlySpeed(MidsContext.Config.SpeedFormat, false);
            var flySpeedBase = flySpeedValue == 0
                ? 0
                : displayStats.Speed(Statistics.BaseFlySpeed, MidsContext.Config.SpeedFormat);
            var flySpeedUncapped = displayStats.MovementFlySpeed(MidsContext.Config.SpeedFormat, true);
            graphMovement.AddItemPair("Fly Speed",
                $"{flySpeedValue:##0.##} {movementUnitSpeed}",
                Math.Max(0, flySpeedBase),
                Math.Max(0, flySpeedValue),
                Math.Max(0, flySpeedUncapped),
                (flySpeedUncapped > flySpeedValue & flySpeedValue > 0
                    ? $"{flySpeedUncapped:##0.##} {movementUnitSpeed} Fly Speed, capped at {flySpeedValue:##0.##} {movementUnitSpeed}"
                    : $"{flySpeedValue:##0.##} {movementUnitSpeed} Fly Speed"
                ) +
                (flySpeedBase > 0
                    ? $"\r\nBase: {flySpeedBase:##0.##} {movementUnitSpeed}"
                    : ""));

            graphMovement.Size = graphMovement.Size with { Height = graphMovement.ContentHeight + graphBottomMargin };
            graphMovement.Draw();
        }

        private void UpdatePerceptionData()
        {
            const int graphBottomMargin = 8;
            var displayStats = MidsContext.Character.DisplayStats;
            var movementUnitDistance = clsConvertibleUnitValue.FormatDistanceUnit(MidsContext.Config.SpeedFormat);

            graphPerception.Clear();
            graphPerception.AddItemPair("PvE",
                $"{displayStats.Distance(MidsContext.Character.Totals.StealthPvE, MidsContext.Config.SpeedFormat):###0.##} {movementUnitDistance}",
                0,
                displayStats.Distance(MidsContext.Character.Totals.StealthPvE, MidsContext.Config.SpeedFormat),
                GenericDataTooltip3(displayStats.Distance(MidsContext.Character.Totals.StealthPvE, MidsContext.Config.SpeedFormat), 0, displayStats.Distance(MidsContext.Character.Totals.StealthPvE, MidsContext.Config.SpeedFormat), "Stealth (PvE)", "", movementUnitDistance));

            graphPerception.AddItemPair("PvP",
                $"{displayStats.Distance(MidsContext.Character.Totals.StealthPvP, MidsContext.Config.SpeedFormat):###0.##} {movementUnitDistance}",
                0,
                displayStats.Distance(MidsContext.Character.Totals.StealthPvP, MidsContext.Config.SpeedFormat),
                GenericDataTooltip3(displayStats.Distance(MidsContext.Character.Totals.StealthPvP, MidsContext.Config.SpeedFormat), 0, displayStats.Distance(MidsContext.Character.Totals.StealthPvP, MidsContext.Config.SpeedFormat), "Stealth (PvP)", "", movementUnitDistance));

            graphPerception.AddItemPair("Perception",
                $"{displayStats.Distance(displayStats.Perception(false), MidsContext.Config.SpeedFormat):###0.##} {movementUnitDistance}",
                displayStats.Distance(Statistics.BasePerception, MidsContext.Config.SpeedFormat),
                displayStats.Distance(displayStats.Perception(false), MidsContext.Config.SpeedFormat),
                displayStats.Distance(displayStats.Perception(true), MidsContext.Config.SpeedFormat),
                GenericDataTooltip3(displayStats.Distance(displayStats.Perception(false), MidsContext.Config.SpeedFormat), displayStats.Distance(Statistics.BasePerception, MidsContext.Config.SpeedFormat), displayStats.Distance(displayStats.Perception(true), MidsContext.Config.SpeedFormat), "Perception", "", movementUnitDistance)
            );

            graphPerception.Size = graphPerception.Size with { Height = graphPerception.ContentHeight + graphBottomMargin };
            graphPerception.Draw();
        }

        private void rbUnits_CheckChanged(object? sender, EventArgs e)
        {
            if (sender is not RadioButton { Checked: true } target)
            {
                return;
            }

            MidsContext.Config.SpeedFormat = target.Name switch
            {
                "radioButton2" => Enums.eSpeedMeasure.KilometersPerHour,
                "radioButton3" => Enums.eSpeedMeasure.FeetPerSecond,
                "radioButton4" => Enums.eSpeedMeasure.MetersPerSecond,
                _ => Enums.eSpeedMeasure.MilesPerHour
            };

            UpdateMovementData();
            UpdatePerceptionData();
            LayoutCharts();
        }

        private string GenericDataTooltip3(float value, float valueBase, float valueUncapped, string statName, string percentageSign = "%", string movementUnit = "", bool plusSignEnabled = false)
        {
            return (valueUncapped > value
                       ? $"{(plusSignEnabled && valueUncapped > 0 ? "+" : "")}{valueUncapped:##0.##}{percentageSign}{movementUnit} {statName}, capped at {(plusSignEnabled && value > 0 ? "+" : "")}{value:##0.##}{percentageSign}"
                       : $"{(plusSignEnabled && value > 0 ? "+" : "")}{value:##0.##}{percentageSign}{movementUnit} {statName}"
                   ) +
                   (valueBase > 0
                       ? $"\r\nBase: {(plusSignEnabled && valueBase > 0 ? "+" : "")}{valueBase:##0.##}{percentageSign}{movementUnit}"
                       : "") +
                   (statName is "Damage" or "Haste" || valueBase > 0
                       ? $"\r\n(Enh: {value - valueBase:##0.##}{percentageSign})"
                       : "");
        }

        public void UpdateData()
        {
            SetTitle(this);
            //pbClose.Refresh();
            //pbTopMost.Refresh();
            //var uncappedStats = MidsContext.Character.Totals;
            //var cappedStats = MidsContext.Character.TotalsCapped;
            const int graphBottomMargin = 8;
            var displayStats = MidsContext.Character.DisplayStats;
            var atName = MidsContext.Character.Archetype.DisplayName;

            var movementUnitSpeed = clsConvertibleUnitValue.FormatSpeedUnit(MidsContext.Config.SpeedFormat);
            //var movementUnitDistance = clsConvertibleUnitValue.FormatDistanceUnit(MidsContext.Config.SpeedFormat);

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

            graphDef.Clear();
            for (var i = 0; i < damageVectors.Length; i++)
            {
                if (excludedDefVectors.Contains(i))
                {
                    continue;
                }

                graphDef.AddItemPair(damageVectorsNames[i],
                    $"{displayStats.Defense(i):##0.##}%",
                    Math.Max(0, displayStats.Defense(i)),
                    Math.Max(0, displayStats.Defense(i)),
                    $"{displayStats.Defense(i):##0.###}% {FormatVectorType(typeof(Enums.eDamage), i)} defense");
            }

            graphDef.Size = graphDef.Size with {Height = graphDef.ContentHeight + graphBottomMargin};
            graphDef.Draw();

            graphRes.Clear();
            var resistanceCap = DatabaseAPI.GetClassResistanceCap(MidsContext.Character.Archetype);
            for (var i = 0; i < damageVectors.Length; i++)
            {
                if (excludedResVectors.Contains(i))
                {
                    continue;
                }

                var resValue = displayStats.DamageResistance(i, false);
                var resValueUncapped = displayStats.DamageResistance(i, true);
                graphRes.AddItemPair(damageVectorsNames[i], $"{resValue:##0.##}%",
                    Math.Max(0, resValue),
                    Math.Max(0, resValue),
                    Math.Max(0, resValueUncapped),
                    resValueUncapped > resValue & resValue > 0
                        ? $"{resValueUncapped:##0.##}% {FormatVectorType(typeof(Enums.eDamage), i)} resistance (capped at {resistanceCap * 100:##0.##}%)"
                        : $"{resValue:##0.##}% {FormatVectorType(typeof(Enums.eDamage), i)} resistance ({atName} resistance cap: {resistanceCap * 100:##0.##}%)");
            }

            graphRes.Size = graphRes.Size with {Height = graphRes.ContentHeight + graphBottomMargin};
            graphRes.Draw();

            graphHP.Clear();
            var regenValue = displayStats.HealthRegenPercent(false);
            var regenValueUncapped = displayStats.HealthRegenPercent(true);
            const float regenBase = 100;
            graphHP.AddItemPair("Regeneration",
                $"{regenValue:###0.##}%",
                Math.Max(0, regenBase),
                Math.Max(0, regenValue),
                Math.Max(0, regenValueUncapped),
                (regenValueUncapped > regenValue & regenValue > 0
                    ? $"{regenValueUncapped:##0.##}% Regeneration, capped at {regenValue:##0.##}%"
                    : $"{regenValue:##0.##}% Regeneration"
                ) +
                $" ({MidsContext.Character.DisplayStats.HealthRegenHPPerSec:##0.##} HP/s)" +
                (regenBase > 0 ? $"\r\nBase: {regenBase:##0.##}%" : ""));

            var hpValue = displayStats.HealthHitpointsNumeric(false);
            var hpValueUncapped = displayStats.HealthHitpointsNumeric(true);
            var hpBase = DatabaseAPI.GetClassHitPoints(MidsContext.Character.Archetype);
            var hpCap = DatabaseAPI.GetClassHitPointCap(MidsContext.Character.Archetype);
            var absorbValue = Math.Min(displayStats.Absorb, hpBase);
            graphHP.AddItemPair("Max HP", $"{hpValue:###0.##}",
                Math.Max(0, hpBase),
                Math.Max(0, hpValue),
                Math.Max(0, hpValueUncapped),
                Math.Max(0, absorbValue),
                (hpValueUncapped > hpValue & hpValue > 0
                    ? $"{hpValueUncapped:##0.##} HP, capped at {hpCap} HP"
                    : $"{hpValue:##0.##} HP ({atName} HP cap: {hpCap} HP)"

                ) +
                $"\r\nBase: {hpBase:##0.##} HP" +
                (absorbValue > 0
                    ? $"\r\nAbsorb: {absorbValue:##0.##} ({absorbValue / hpBase * 100:##0.##}% of base HP)"
                    : ""));

            graphHP.Size = graphHP.Size with {Height = graphHP.ContentHeight + graphBottomMargin};
            graphHP.Draw();
            
            graphEnd.Clear();
            var endRecValue = displayStats.EnduranceRecoveryNumeric;
            var endRecValueUncapped = displayStats.EnduranceRecoveryNumericUncapped;
            var recoveryCap = DatabaseAPI.GetClassRecoveryCap(MidsContext.Character.Archetype);
            var endRecBase = DatabaseAPI.GetClassBaseRecovery(MidsContext.Character.Archetype) * displayStats.EnduranceMaxEnd / 60f;
            graphEnd.AddItemPair("End Rec", $"{endRecValue:##0.##}/s",
                Math.Max(0, endRecBase),
                Math.Max(0, endRecValue),
                Math.Max(0, endRecValueUncapped),
                (endRecValueUncapped > endRecValue & endRecValue > 0
                    ? $"{endRecValueUncapped:##0.##}/s End. ({displayStats.EnduranceRecoveryPercentage(true):##0.##}%), capped at {recoveryCap * 100:##0.##}%"
                    : $"{endRecValue:##0.##}/s End. ({displayStats.EnduranceRecoveryPercentage(false):##0.##}%) ({atName} End. recovery cap: {recoveryCap * 100:##0.##}%)"
                ) +
                $"\r\nBase: {endRecBase:##0.##}/s");
            
            graphEnd.AddItemPair("End Use",
                $"{displayStats.EnduranceUsage:##0.##}/s",
                0,
                displayStats.EnduranceUsage,
                $"{displayStats.EnduranceUsage:##0.##}/s Endurance use");

            var endNetValue = displayStats.EnduranceRecoveryNet;
            var endNetMagnitude = Math.Abs(endNetValue);
            var netIsGain = endNetValue >= 0;
            graphEnd.BaseBarColors[2] = netIsGain ? Color.FromArgb(43, 128, 201) : Color.FromArgb(50, 79, 108);
            graphEnd.EnhBarColors[2] = netIsGain ? Color.FromArgb(64, 173, 255) : Color.FromArgb(73, 111, 148);
            graphEnd.OvercapColors[2] = netIsGain ? Color.FromArgb(27, 88, 140) : Color.FromArgb(31, 52, 72);
            graphEnd.AddItemPair("Net Gain",
                $"{endNetValue:+0.##;-0.##;0}/s",
                0,
                endNetMagnitude,
                $"{endNetValue:+0.##;-0.##;0}/s net Endurance" +
                $"\r\nRecovery: {endRecValue:##0.##}/s" +
                $"\r\nUse: {displayStats.EnduranceUsage:##0.##}/s");

            const float maxEndBase = 100;
            graphEnd.AddItemPair("Max End",
                $"{displayStats.EnduranceMaxEnd:##0.##}",
                maxEndBase,
                displayStats.EnduranceMaxEnd,
                $"{displayStats.EnduranceMaxEnd:##0.##} Maximum Endurance (base: {maxEndBase:##0.##})");

            graphEnd.Size = graphEnd.Size with {Height = graphEnd.ContentHeight + graphBottomMargin};
            graphEnd.Draw();

            ///////////////////////////////

            UpdateMovementData();

            ///////////////////////////////

            UpdatePerceptionData();

            ///////////////////////////////

            graphHaste.Clear();
            graphHaste.AddItemPair("Haste",
                $"{displayStats.BuffHaste(false):##0.##}%",
                100,
                Math.Max(0, displayStats.BuffHaste(false)),
                Math.Max(0, displayStats.BuffHaste(true)),
                GenericDataTooltip3(displayStats.BuffHaste(false), 100, displayStats.BuffHaste(true), "Haste"));

            graphToHit.Clear();
            graphToHit.AddItemPair("ToHit",
                $"{displayStats.BuffToHit:##0.##}%",
                0,
                Math.Max(0, displayStats.BuffToHit),
                GenericDataTooltip3(displayStats.BuffToHit, 0, displayStats.BuffToHit, "ToHit", "%", "", true));

            graphAccuracy.Clear();
            graphAccuracy.AddItemPair("Accuracy",
                $"{displayStats.BuffAccuracy:##0.##}%",
                0,
                Math.Max(0, displayStats.BuffAccuracy),
                GenericDataTooltip3(displayStats.BuffAccuracy, 0, displayStats.BuffAccuracy, "Accuracy", "%", "", true));

            graphDamage.Clear();
            graphDamage.AddItemPair("Damage",
                $"{displayStats.BuffDamage(false):##0.##}%",
                100,
                Math.Max(0, displayStats.BuffDamage(false)),
                Math.Max(0, displayStats.BuffDamage(true)),
                GenericDataTooltip3(displayStats.BuffDamage(false), 100, displayStats.BuffDamage(true), "Damage")
                );

            graphRange.Clear();
            graphRange.AddItemPair("Range",
                    $"{displayStats.RangePercent:##0.##}%",
                    0,
                    Math.Max(0, displayStats.RangePercent),
                    GenericDataTooltip3(displayStats.RangePercent, 0, displayStats.RangePercent, "Range", "%", "", true)
                );

            graphEndRdx.Clear();
            graphEndRdx.AddItemPair("EndRdx",
                $"{displayStats.BuffEndRdx:##0.##}%",
                0,
                displayStats.BuffEndRdx,
                GenericDataTooltip3(displayStats.BuffEndRdx, 0, displayStats.BuffEndRdx, "EndRdx"));

            graphThreat.Clear();
            var baseThreat = DatabaseAPI.GetClassBaseThreat(MidsContext.Character.Archetype) * 100;
            graphThreat.AddItemPair("Threat",
                $"{displayStats.ThreatLevel:##0.##}",
                baseThreat,
                displayStats.ThreatLevel,
                GenericDataTooltip3(displayStats.ThreatLevel, baseThreat, displayStats.ThreatLevel, "Threat"));

            graphHaste.Draw();
            graphToHit.Draw();
            graphAccuracy.Draw();
            graphDamage.Draw();
            graphRange.Draw();
            graphEndRdx.Draw();
            graphThreat.Draw();
 
            ///////////////////////////////

            graphStatusProt.Clear();
            graphStatusRes.Clear();
            var mezProtections = MidsContext.Character.Totals.Mez
                .Select(Math.Abs)
                .ToArray();
            foreach (var m in MezList)
            {
                // Use Math.Abs() here instead of negative sign to prevent display of "-0"
                graphStatusProt.AddItemPair($"{m}",
                    $"{mezProtections[(int) m]:####0.##}",
                    0,
                    mezProtections[(int) m],
                    $"{mezProtections[(int) m]:####0.##} Status protection to {m}");

                graphStatusRes.AddItemPair($"{m}",
                    $"{MidsContext.Character.Totals.MezRes[(int) m]:####0.##}%",
                    0,
                    MidsContext.Character.Totals.MezRes[(int) m],
                    $"{MidsContext.Character.Totals.MezRes[(int) m]:####0.##}% Status resistance to {m}");
            }

            graphStatusProt.Size = graphStatusProt.Size with { Height = graphStatusProt.ContentHeight + graphBottomMargin};
            graphStatusProt.Draw();

            graphStatusRes.Size = graphStatusRes.Size with { Height = graphStatusRes.ContentHeight + graphBottomMargin};
            graphStatusRes.Draw();

            ///////////////////////////////

            graphDebuffRes.Clear();
            var cappedDebuffRes = DebuffEffectsList.Select(e => Math.Min(
                    e == Enums.eEffectType.Defense
                        ? Statistics.MaxDefenseDebuffRes
                        : Statistics.MaxGenericDebuffRes,
                    MidsContext.Character.Totals.DebuffRes[(int) e]))
                .ToList();

            var uncappedDebuffRes = DebuffEffectsList.Select(e => MidsContext.Character.Totals.DebuffRes[(int) e]).ToList();
            for (var i = 0; i < cappedDebuffRes.Count; i++)
            {
                graphDebuffRes.AddItemPair($"{DebuffEffectsList[i]}",
                    $"{cappedDebuffRes[i]:##0.##}%",
                    0,
                    Math.Max(0, cappedDebuffRes[i]),
                    Math.Max(0, uncappedDebuffRes[i]),
                    GenericDataTooltip3(cappedDebuffRes[i], 0, uncappedDebuffRes[i], $"Debuff resistance to {DebuffEffectsList[i]}")
                );
            }

            // Defense debuff resistance may be supplied per defense vector.
            // The generic Defense row is not the sum of those vectors.
            var vectorRows = Enum.GetValues<Enums.eDamage>()
                .Where(vector => vector != Enums.eDamage.None &&
                                 Math.Abs(MidsContext.Character.Totals.DefenseDebuffRes[(int)vector]) > float.Epsilon)
                .ToArray();
            graphDebuffRes.MaxItems = DebuffEffectsList.Count + vectorRows.Length;
            foreach (var vector in vectorRows)
            {
                var uncapped = MidsContext.Character.Totals.DebuffRes[(int)Enums.eEffectType.Defense] +
                               MidsContext.Character.Totals.DefenseDebuffRes[(int)vector];
                var capped = Math.Min(Statistics.MaxDefenseDebuffRes, uncapped);
                var name = $"{Enums.GetDamageName(vector)} Defense";
                graphDebuffRes.AddItemPair(name,
                    $"{capped:##0.##}%",
                    0,
                    Math.Max(0, capped),
                    Math.Max(0, uncapped),
                    GenericDataTooltip3(capped, 0, uncapped, $"Debuff resistance to {name}")
                );
            }

            graphDebuffRes.Size = graphDebuffRes.Size with { Height = graphDebuffRes.ContentHeight + graphBottomMargin};
            graphDebuffRes.Draw();

            graphElusivity.Clear();
            for (var i = 0; i < damageVectors.Length; i++)
            {
                if (excludedElusivityVectors.Contains(i))
                {
                    continue;
                }

                var damageVector = damageVectorsNames[i] == "None" ? "Untyped" : damageVectorsNames[i];
                var elValue = (MidsContext.Character.Totals.Elusivity[i] + (MidsContext.Config.Inc.DisablePvE ? 0.4f : 0)) * 100;
                graphElusivity.AddItemPair(damageVector,
                    $"{elValue:##0.##}%",
                    0,
                    Math.Max(0, elValue),
                    $"{elValue:##0.##}% Elusivity ({damageVector})");
            }

            graphElusivity.Size = graphElusivity.Size with { Height = graphElusivity.ContentHeight + graphBottomMargin };
            graphElusivity.Draw();
            LayoutCharts();
        }
    }
}
