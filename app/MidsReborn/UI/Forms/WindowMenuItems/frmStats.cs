using System.Diagnostics;
using FastDeepCloner;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Forms.Controls;
using MRBResourceLib;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.WindowMenuItems
{
    public partial class frmStats : Form
    {
        protected override void WndProc(ref Message message)
        {
            if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
        }

        private enum DisplayMode
        {
            Accuracy,
            Damage,
            DPA,
            DPS,
            DPE,
            EndUse,
            EndPerSec,
            Healing,
            HPS,
            HPE,
            EffectDuration,
            Range,
            RechargeTime,
            Regeneration
        }
        
        private readonly MainWindow2 myParent;

        private IPower[] BaseArray;

        private ComboBox cbSet;

        private ComboBox cbStyle;

        private ComboBox cbValues;

        private IPower[] EnhArray;
        private CtlMultiGraph Graph;
        private float GraphMax;
        private Label lblKey1;
        private Label lblKey2;
        private Label lblKeyColor1;
        private Label lblKeyColor2;
        private Label lblScale;
        private bool Loaded;

        private MidsTrackBar tbScaleX;
        private ToolTip tTip;
        private DisplayMode StatDisplayed;

        public frmStats(ref MainWindow2 iParent)
        {
            FormClosed += frmStats_FormClosed;
            Load += frmStats_Load;
            Move += frmStats_Move;
            Resize += frmStats_Resize;
            //VisibleChanged += frmStats_VisibleChanged;
            BaseArray = Array.Empty<IPower?>();
            EnhArray = Array.Empty<IPower?>();
            GraphMax = 1;
            Loaded = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            InitializeComponent();
            btnClose.Click += btnClose_Click;
            chkOnTop.Click += chkOnTop_Click;
            Name = nameof(frmStats);
            //var componentResourceManager = new ComponentResourceManager(typeof(frmStats));
            Icon = Resources.MRB_Icon_Concept;
            myParent = iParent;
            ThemeManager.ThemeChanged += UpdateColorTheme;
            UpdateColorTheme();
        }

        private void btnClose_Click(object? sender, EventArgs e)
        {
            Close();
        }

        private void cbSet_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (!Loaded)
            {
                return;
            }

            GetPowerArray();
            DisplayGraph();
        }

        private void cbStyle_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (!Loaded)
            {
                return;
            }

            SetGraphType();
            DisplayGraph();
        }

        private void cbValues_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (!Loaded)
            {
                return;
            }

            DisplayGraph();
        }

        private void chkOnTop_Click(object? sender, EventArgs e)
        {
            TopMost = chkOnTop.Checked;
        }

        private void DisplayGraph()
        {
            if (MainModule.MidsController.Toon?.CurrentBuild == null)
            {
                return;
            }

            Graph.BeginUpdate();
            Graph.Clear();
            if (cbValues.SelectedIndex > -1)
            {
                StatDisplayed = (DisplayMode) cbValues.SelectedIndex;
                ConfigData.EDamageReturn returnValue;
                switch (StatDisplayed)
                {
                    case DisplayMode.Accuracy:
                        Graph.ColorFadeEnd = Color.FromArgb(192, 192, 0);
                        SetGraphValues((b, e) =>
                            {
                                var baseAccuracy = b.Accuracy;
                                return PowerMath.CalculateContextualBaseAccuracy(baseAccuracy) * 100;
                            },

                            (b, e) =>
                            {
                                var baseAccuracy = b.Accuracy;
                                var enhAccuracy = e.Accuracy;
                                if (Math.Abs(e.Accuracy - baseAccuracy) < float.Epsilon)
                                {
                                    enhAccuracy = PowerMath.CalculateContextualBaseAccuracy(baseAccuracy);
                                }

                                return enhAccuracy * 100;
                            },
                            (b, e) =>
                            {
                                if (Math.Abs(b.Accuracy) < float.Epsilon)
                                {
                                    return false;
                                }

                                return b.EntitiesAutoHit == Enums.eEntity.None | b.Range > 20 &
                                    b.I9FXPresentP(Enums.eEffectType.Mez, Enums.eMez.Taunt);
                            },
                            DisplayMode.Accuracy);
                        break;
                    case DisplayMode.Damage:
                        Graph.ColorFadeEnd = Color.DarkRed;
                        SetGraphValues((b, e) => b.FXGetDamageValue(),
                            (b, e) => e.FXGetDamageValue(),
                            (b, e) => Math.Abs(b.FXGetDamageValue()) >= float.Epsilon | Math.Abs(e.FXGetDamageValue()) >= float.Epsilon,
                            DisplayMode.Damage, "");
                        break;
                    case DisplayMode.DPA:
                        Graph.ColorFadeEnd = Color.DarkRed;
                        returnValue = MidsContext.Config.DamageMath.ReturnValue;
                        MidsContext.Config.DamageMath.ReturnValue = ConfigData.EDamageReturn.DPA;
                        SetGraphValues((b, e) => b.FXGetDamageValue(),
                            (b, e) => e.FXGetDamageValue(),
                            (b, e) => Math.Abs(b.FXGetDamageValue()) >= float.Epsilon | Math.Abs(e.FXGetDamageValue()) >= float.Epsilon,
                            DisplayMode.DPA, "");
                        MidsContext.Config.DamageMath.ReturnValue = returnValue;
                        break;
                    case DisplayMode.DPS:
                        Graph.ColorFadeEnd = Color.DarkRed;
                        returnValue = MidsContext.Config.DamageMath.ReturnValue;
                        MidsContext.Config.DamageMath.ReturnValue = ConfigData.EDamageReturn.DPS;
                        SetGraphValues((b, e) => b.FXGetDamageValue(),
                            (b, e) => e.FXGetDamageValue(),
                            (b, e) => Math.Abs(b.FXGetDamageValue()) >= float.Epsilon | Math.Abs(e.FXGetDamageValue()) >= float.Epsilon,
                            DisplayMode.DPS, "");
                        MidsContext.Config.DamageMath.ReturnValue = returnValue;
                        break;
                    case DisplayMode.DPE:
                        Graph.ColorFadeEnd = Color.DarkRed;
                        returnValue = MidsContext.Config.DamageMath.ReturnValue;
                        MidsContext.Config.DamageMath.ReturnValue = ConfigData.EDamageReturn.Numeric;
                        SetGraphValues((b, e) => b.FXGetDamageValue(),
                            (b, e) => e.FXGetDamageValue(),
                            (b, e) => Math.Abs(b.FXGetDamageValue()) >= float.Epsilon | Math.Abs(e.FXGetDamageValue()) >= float.Epsilon,
                            DisplayMode.DPE, "");
                        MidsContext.Config.DamageMath.ReturnValue = returnValue;
                        break;
                    case DisplayMode.EndUse:
                        Graph.ColorFadeEnd = Color.FromArgb(192, 192, 255);
                        SetGraphValues((b, e) => b.EndCost,
                            (b, e) => e.EndCost,
                            (b, e) => b.EndCost >= float.Epsilon,
                            DisplayMode.EndUse, " End");
                        break;
                    case DisplayMode.EndPerSec:
                        Graph.ColorFadeEnd = Color.FromArgb(192, 192, 255);
                        SetGraphValues((b, e) =>
                            {
                                var nBase = b.EndCost;
                                switch (b.PowerType)
                                {
                                    case Enums.ePowerType.Click when e.RechargeTime + e.CastTime + e.InterruptTime > 0:
                                        nBase = b.EndCost / (b.RechargeTime + b.CastTime + b.InterruptTime);
                                        break;
                                    case Enums.ePowerType.Toggle:
                                        nBase = b.EndCost / b.ActivatePeriod;
                                        break;
                                }

                                return nBase;
                            },
                            (b, e) =>
                            {
                                var nEnh = e.EndCost;
                                switch (b.PowerType)
                                {
                                    case Enums.ePowerType.Click when e.RechargeTime + e.CastTime + e.InterruptTime > 0:
                                        nEnh = e.EndCost / (e.RechargeTime + e.CastTime + e.InterruptTime);
                                        break;
                                    case Enums.ePowerType.Toggle:
                                        nEnh = e.EndCost / e.ActivatePeriod;
                                        break;
                                }

                                return nEnh;
                            },
                            (b, e) => Math.Abs(b.EndCost) >= float.Epsilon,
                            DisplayMode.EndPerSec, "/s");
                        break;
                    case DisplayMode.Healing:
                        Graph.ColorFadeEnd = Color.FromArgb(96, 255, 96);
                        SetGraphValues((b, e) => b.GetEffectMagSum(Enums.eEffectType.Heal).Sum,
                            (b, e) => e.GetEffectMagSum(Enums.eEffectType.Heal).Sum,
                            (b, e) => Math.Abs(b.GetEffectMagSum(Enums.eEffectType.Heal).Sum) >= float.Epsilon | Math.Abs(e.GetEffectMagSum(Enums.eEffectType.Heal).Sum) >= float.Epsilon,
                            DisplayMode.Healing);
                        break;
                    case DisplayMode.HPS:
                        Graph.ColorFadeEnd = Color.FromArgb(96, 255, 96);
                        SetGraphValues((b, e) =>
                            {
                                var nBase = b.GetEffectMagSum(Enums.eEffectType.Heal).Sum;
                                switch (b.PowerType)
                                {
                                    case Enums.ePowerType.Click when e.RechargeTime + e.CastTime + e.InterruptTime > 0:
                                        nBase /= b.RechargeTime + b.CastTime + b.InterruptTime;
                                        break;
                                    case Enums.ePowerType.Toggle:
                                        nBase /= b.ActivatePeriod;
                                        break;
                                }

                                return nBase;
                            },
                            (b, e) =>
                            {
                                var nEnh = e.GetEffectMagSum(Enums.eEffectType.Heal).Sum;
                                switch (b.PowerType)
                                {
                                    case Enums.ePowerType.Click when e.RechargeTime + e.CastTime + e.InterruptTime > 0:
                                        nEnh /= e.RechargeTime + e.CastTime + e.InterruptTime;
                                        break;
                                    case Enums.ePowerType.Toggle:
                                        nEnh /= e.ActivatePeriod;
                                        break;
                                }

                                return nEnh;
                            },
                            (b, e) => Math.Abs(b.GetEffectMagSum(Enums.eEffectType.Heal).Sum) >= float.Epsilon | Math.Abs(e.GetEffectMagSum(Enums.eEffectType.Heal).Sum) >= float.Epsilon,
                            DisplayMode.HPS);
                        break;
                    case DisplayMode.HPE:
                        Graph.ColorFadeEnd = Color.FromArgb(96, 255, 96);
                        SetGraphValues((b, e) => b.GetEffectMagSum(Enums.eEffectType.Heal).Sum / (e.EndCost > 0 ? b.EndCost : 1),
                            (b, e) => e.GetEffectMagSum(Enums.eEffectType.Heal).Sum / (e.EndCost > 0 ? e.EndCost : 1),
                            (b, e) => Math.Abs(b.GetEffectMagSum(Enums.eEffectType.Heal).Sum) >= float.Epsilon | Math.Abs(e.GetEffectMagSum(Enums.eEffectType.Heal).Sum) >= float.Epsilon,
                            DisplayMode.HPE);
                        break;
                    case DisplayMode.EffectDuration:
                        Graph.ColorFadeEnd = Color.FromArgb(128, 0, 255);
                        SetGraphValues((b, e) =>
                            {
                                var durationEffectId = b.GetDurationEffectID();
                                
                                return b.Effects[durationEffectId].Duration;
                            },
                            (b, e) =>
                            {
                                var durationEffectId = b.GetDurationEffectID();

                                return e.Effects[durationEffectId].Duration;
                            },
                            (b, e) =>
                            {
                                var durationEffectId = b.GetDurationEffectID();
                                
                                return durationEffectId >= 0;
                            },
                            DisplayMode.EffectDuration, "s");
                        break;
                    case DisplayMode.Range:
                        Graph.ColorFadeEnd = Color.FromArgb(64, 128, 96);
                        SetGraphValues((b, e) =>
                            {
                                var nBase = 0f;
                                if (b.Range > 0)
                                {
                                    nBase = b.Range;
                                }
                                else if (b.Radius > 0)
                                {
                                    nBase = b.Radius;
                                }

                                return nBase;
                            },
                            (b, e) =>
                            {
                                var nEnh = 0f;
                                if (b.Range > 0)
                                {
                                    nEnh = e.Range;
                                }
                                else if (b.Radius > 0)
                                {
                                    nEnh = e.Radius;
                                }

                                return nEnh;
                            },
                            (b, e) =>
                            {
                                var nBase = 0f;
                                if (b.Range > 0)
                                {
                                    nBase = b.Range;
                                }
                                else if (b.Radius > 0)
                                {
                                    nBase = b.Radius;
                                }

                                return Math.Abs(nBase) >= float.Epsilon;
                            },
                            DisplayMode.Range, "ft");
                        break;
                    case DisplayMode.RechargeTime:
                        Graph.ColorFadeEnd = Color.FromArgb(255, 192, 128);
                        SetGraphValues((b, e) => b.RechargeTime,
                            (b, e) => e.RechargeTime,
                            (b, e) => Math.Abs(b.RechargeTime) >= float.Epsilon,
                            DisplayMode.RechargeTime, "s");
                        break;
                    case DisplayMode.Regeneration:
                        Graph.ColorFadeEnd = Color.FromArgb(96, 192, 96);
                        SetGraphValues((b, e) => b.GetEffectMagSum(Enums.eEffectType.Regeneration).Sum,
                            (b, e) => e.GetEffectMagSum(Enums.eEffectType.Regeneration).Sum,
                            (b, e) => Math.Abs(b.GetEffectMagSum(Enums.eEffectType.Regeneration).Sum) >= float.Epsilon | Math.Abs(e.GetEffectMagSum(Enums.eEffectType.Regeneration).Sum) >= float.Epsilon,
                            DisplayMode.Regeneration, "%/s");
                        break;
                }
            }

            graphMetric.Text = cbValues.Text + (cbValues.SelectedIndex is 0 or 1 ? " per target" : "");
            Graph.Max = GraphMax;
            Graph.ColorFadeStart = Graph.ColorFadeEnd = Graph.BackColor;
            tbScaleX.Value = Graph.ScaleIndex;
            SetScaleLabel();
            SetGraphMetrics();
            Graph.EndUpdate();
            Graph.Height = Math.Max(Graph.Parent?.ClientSize.Height ?? 0, Graph.ContentHeight);
            Graph.Draw();
        }

        private void FillComboBoxes()
        {
            NewSets();
            cbValues.BeginUpdate();
            var items1 = cbValues.Items;
            items1.Clear();
            items1.Add("Accuracy");
            items1.Add("Damage");
            items1.Add("Damage / Anim");
            items1.Add("Damage / Sec");
            items1.Add("Damage / End");
            items1.Add("End Use");
            items1.Add("End / Sec");
            items1.Add("Healing");
            items1.Add("Heal / Sec");
            items1.Add("Heal / End");
            items1.Add("Effect Duration");
            items1.Add("Range");
            items1.Add("Recharge Time");
            items1.Add("Regeneration");
            cbValues.SelectedIndex = 1;
            cbValues.EndUpdate();
            cbStyle.BeginUpdate();
            var items2 = cbStyle.Items;
            items2.Clear();
            items2.Add("Side by side — Base / Enhanced");
            items2.Add("Overlay — Base / Enhanced");
            items2.Add("Base Only");
            items2.Add("Enhanced Only");
            if (MidsContext.Config.StatGraphStyle > (Enums.GraphStyle) (cbStyle.Items.Count - 1))
            {
                MidsContext.Config.StatGraphStyle = Enums.GraphStyle.Stacked;
            }

            cbStyle.SelectedIndex = (int) MidsContext.Config.StatGraphStyle;
            cbStyle.EndUpdate();
        }

        private void frmStats_FormClosed(object? sender, FormClosedEventArgs e)
        {
            myParent.FloatStatGraph(false);
        }

        private void frmStats_Load(object? sender, EventArgs e)
        {
            FillComboBoxes();
            Loaded = true;
            tbScaleX.Minimum = 0;
            tbScaleX.Maximum = Graph.ScaleCount - 1;
            chkOnTop.Checked = TopMost;

            UpdateColorTheme();
            UpdateData(false);
        }

        public void UpdateColorTheme()
        {
            if (IsDisposed) return;
            ThemeManager.ApplyToolColors(this);
            Graph.ColorBase = Color.DodgerBlue;
            Graph.ColorEnh = Color.Gold;
            lblKeyColor1.BackColor = Graph.ColorBase;
            lblKeyColor2.BackColor = Graph.ColorEnh;
            Graph.Draw();
        }

        public void UpdateColorTheme(Enums.Alignment alignment) => UpdateColorTheme();

        private void frmStats_Move(object? sender, EventArgs e)
        {
            StoreLocation();
        }

        private void frmStats_Resize(object? sender, EventArgs e) => StoreLocation();

        private void GetPowerArray()
        {
            if (MainModule.MidsController.Toon?.CurrentBuild == null)
            {
                return;
            }

            // Powers in build
            var powers = new Dictionary<int, KeyValuePair<IPower, IPower>>();
            for (var i = 0; i < MidsContext.Character.CurrentBuild.Powers.Count; i++)
            {
                var pBase = MainModule.MidsController.Toon.GetBasePower(i);
                var pEnh = MainModule.MidsController.Toon.GetEnhancedPower(i);

                if (pBase == null)
                {
                    continue;
                }

                powers.Add(i, new KeyValuePair<IPower, IPower>(pBase, pEnh ?? pBase));
            }

            // Base/enhanced identity must not depend on damage ordering. The selected metric filters eligibility.
            // basePower FullName -> index
            var powersDict = powers
                .Select(e => new KeyValuePair<IPower, int>(e.Value.Key, e.Key))
                .GroupBy(e => e.Key.FullName).ToDictionary(group => group.Key, group => group.First().Value);

            // Selected powersets in build
            var powersets = MainModule.MidsController.Toon.Powersets
                .Where(e => e != null)
                .ToList();

            // Root Powers
            var rootPowers = new Dictionary<string, string>();
            foreach (var p in powers)
            {
                var basePower = p.Value.Key;
                var enhancedPower = p.Value.Value;
                var rootPowerName = Power.GetRootPowerName(basePower, enhancedPower);

                if (!string.IsNullOrEmpty(rootPowerName))
                {
                    rootPowers.TryAdd(rootPowerName, basePower.FullName);
                }
            }

            var rootPowersNames = rootPowers
                .Select(e => e.Key)
                .ToList();

            // Powers from powersets (use build base + enhanced if available)
            var powersetsPowers = new Dictionary<int, KeyValuePair<IPower, IPower>>();
            var k = 0;
            foreach (var ps in powersets)
            {
                foreach (var p in ps.Powers)
                {
                    if (powersDict.TryGetValue(p.FullName, out var idx1))
                    {
                        powersetsPowers.Add(k++, new KeyValuePair<IPower, IPower>(powers[idx1].Key.Clone(), powers[idx1].Value.Clone()));
                    }
                    else if (rootPowersNames.Contains(p.FullName))
                    {
                        var idx2 = powersDict[rootPowers[p.FullName]];
                        powersetsPowers.Add(k++, new KeyValuePair<IPower, IPower>(powers[idx2].Key.Clone(), powers[idx2].Value.Clone()));
                    }
                    else
                    {
                        var pClone = p.Clone();
                        var pBase = pClone == null
                            ? null
                            : PlannerEffectResolver.ResolvePower(pClone, new PlannerEffectResolutionContext
                            {
                                AbsorbPetEffects = true
                            }).ResolvedPower;
                        powersetsPowers.Add(k++, new KeyValuePair<IPower, IPower>(pBase, pBase));
                    }
                }
            }

            // Apply selection filter
            powers = cbSet.SelectedIndex switch
            {
                // Primary/Secondary
                1 => powersetsPowers
                    .Where(e => e.Value.Key.FullName.StartsWith("Redirects.") | e.Value.Key.GetPowerSet()?.SetType is Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary)
                    .ToDictionary(e => e.Key, e => e.Value),
                
                // Primary
                2 => powersetsPowers
                    .Where(e => e.Value.Key.FullName.StartsWith("Redirects.") | e.Value.Key.GetPowerSet()?.SetType == Enums.ePowerSetType.Primary)
                    .ToDictionary(e => e.Key, e => e.Value),
                
                // Secondary
                3 => powersetsPowers
                    .Where(e => e.Value.Key.FullName.StartsWith("Redirects.") | e.Value.Key.GetPowerSet()?.SetType == Enums.ePowerSetType.Secondary)
                    .ToDictionary(e => e.Key, e => e.Value),
                
                // Epic/Ancillary
                4 => powersetsPowers
                    .Where(e => e.Value.Key.FullName.StartsWith("Redirects.") | e.Value.Key.GetPowerSet()?.SetType == Enums.ePowerSetType.Ancillary)
                    .ToDictionary(e => e.Key, e => e.Value),
                
                // Pools
                5 => powersetsPowers
                    .Where(e => e.Value.Key.FullName.StartsWith("Redirects.") | e.Value.Key.GetPowerSet()?.SetType == Enums.ePowerSetType.Pool)
                    .ToDictionary(e => e.Key, e => e.Value),
                
                // Powers taken
                6 => powers,
                
                // All toggles
                7 => powers
                    .Where(e => e.Value.Key.PowerType == Enums.ePowerType.Toggle)
                    .ToDictionary(e => e.Key, e => e.Value),

                // All clicks
                8 => powersetsPowers
                    .Where(e => e.Value.Key.PowerType == Enums.ePowerType.Click)
                    .ToDictionary(e => e.Key, e => e.Value),

                _ => powersetsPowers
            };

            // Filter inherents, prestige, etc
            var dbPowers = powers
                .Select(e => DatabaseAPI.GetPowerByFullName(e.Value.Key.FullName))
                .Where(e => e is not null);

            // Valid Archetype, valid power requirements
            dbPowers = dbPowers
                .Where(e => e.AllowedForClass(MidsContext.Character.Archetype.Idx) &&
                            MidsContext.Character.CurrentBuild.MeetsRequirement(e, MidsContext.Character.CurrentBuild.GetMaxLevel()));

            // If temp/prestige/accolade, check if they are actually active in build
            dbPowers = dbPowers
                .Where(e => e.InherentType is not (Enums.eGridType.Temp or Enums.eGridType.Prestige or Enums.eGridType.Accolade) || MidsContext.Character.CurrentBuild.FindInToonHistory(DatabaseAPI.Database.Power.TryFindIndex(f => f != null && f.StaticIndex == e.StaticIndex)) >= 0);

            var validPowersNames = dbPowers.Select(e => e.FullName);
            powers = powers
                .Where(e => validPowersNames.Contains(e.Value.Key.FullName))
                .ToDictionary(e => e.Key, e => e.Value);

            // Reorder by powerset type, then powerset name, then power static index
            powers = powers.OrderBy(e => (int?)e.Value.Key.GetPowerSet()?.SetType)
                .ThenBy(e => e.Value.Key.GetPowerSet()?.SetName)
                .ThenBy(e => e.Value.Key.StaticIndex)
                .ToDictionary(e => e.Key, e => e.Value);

            BaseArray = powers.Select(e => e.Value.Key).ToArray();
            EnhArray = powers.Select(e => e.Value.Value).ToArray();
        }

        /// <summary>
        /// Fill graph with values according to viewed stat.
        /// </summary>
        /// <param name="getBaseValue">Lambda function of type f(basePower:IPower?, enhancedPower:IPower?): float to get base value of each element</param>
        /// <param name="getEnhValue">Lambda function of type f(basePower:IPower?, enhancedPower:IPower?): float to get enhanced value of each element</param>
        /// <param name="filterPower">Lambda function of type f(basePower:IPower?, enhancedPower:IPower?): bool to filter each element. If it returns false, element will be ignored.</param>
        /// <param name="statDisplayed">Stat displayed, one of display stat type (<see cref="DisplayMode"/>)</param>
        /// <param name="valueSuffix">Value suffix or unit to use in tooltips.</param>
        private void SetGraphValues(Func<IPower?, IPower?, float> getBaseValue, Func<IPower?, IPower?, float> getEnhValue,
            Func<IPower?, IPower?, bool> filterPower, DisplayMode statDisplayed, string valueSuffix = "%")
        {
            var maximum = 1f;
            var unit = statDisplayed switch
            {
                DisplayMode.Healing => " HP",
                DisplayMode.HPS => " HP/s",
                DisplayMode.HPE => " HP/End",
                DisplayMode.DPA or DisplayMode.DPS => " dmg/s",
                DisplayMode.DPE => " dmg/End",
                _ => valueSuffix
            };
            for (var index = 0; index < BaseArray.Length; index++)
            {
                var basis = BaseArray[index];
                var enhanced = EnhArray[index];
                if (!filterPower(basis, enhanced)) continue;
                var baseValue = getBaseValue(basis, enhanced);
                var enhancedValue = getEnhValue(basis, enhanced);
                if (!float.IsFinite(baseValue) || !float.IsFinite(enhancedValue)) continue;
                maximum = Math.Max(maximum, Math.Max(baseValue, enhancedValue));
                var tip = $"{basis.DisplayName}\nBase: {baseValue:0.##}{unit}\nEnhanced: {enhancedValue:0.##}{unit}";
                if (basis.PowerType == Enums.ePowerType.Toggle && statDisplayed == DisplayMode.EndUse)
                    tip += $"\nEndurance per activation period ({basis.ActivatePeriod:0.##} s).";
                Graph.AddItem(basis.DisplayName, baseValue, enhancedValue, tip);
            }
            GraphMax = maximum * 1.025f;
        }

        [DebuggerStepThrough]
        private void NewSets()
        {
            var selected = cbSet.SelectedIndex;
            var wasLoaded = Loaded;
            Loaded = false;
            cbSet.BeginUpdate();
            var items = cbSet.Items;
            items.Clear();
            items.Add("All Sets");
            items.Add("Primary & Secondary");
            items.Add($"Primary ({MidsContext.Character.Powersets[0]?.DisplayName})");
            items.Add($"Secondary ({MidsContext.Character.Powersets[1]?.DisplayName})");
            items.Add("Ancillary");
            items.Add("Pools");
            items.Add("Powers Taken");
            items.Add("All Toggles");
            items.Add("All Clicks");
            cbSet.SelectedIndex = selected >= 0 ? Math.Min(selected, cbSet.Items.Count - 1) : 1;
            cbSet.EndUpdate();
            Loaded = wasLoaded;
        }

        private void SetGraphMetrics()
        {
            // Keep labels and both series readable; the existing viewport scrolls long lists.
            Graph.ItemHeight = Graph.Style == Enums.GraphStyle.Twin ? 36 : 26;
            Graph.PaddingY = 10;
        }

        private void SetGraphType()
        {
            Graph.Style = (Enums.GraphStyle)Math.Clamp(cbStyle.SelectedIndex, 0, 3);
            MidsContext.Config.StatGraphStyle = Graph.Style;
            lblKey1.Text = "Base";
            lblKey2.Text = "Enhanced";
        }

        public void SetLocation()
        {
            var rectangle = new Rectangle
            {
                X = MainModule.MidsController.SzFrmStats.X,
                Y = MainModule.MidsController.SzFrmStats.Y,
                Width = MainModule.MidsController.SzFrmStats.Width,
                Height = MainModule.MidsController.SzFrmStats.Height
            };
            
            if (rectangle.Width < 1)
            {
                rectangle.Width = Width;
            }

            if (rectangle.Height < 1)
            {
                rectangle.Height = Height;
            }

            if (rectangle.Width < MinimumSize.Width)
            {
                rectangle.Width = MinimumSize.Width;
            }

            if (rectangle.Height < MinimumSize.Height)
            {
                rectangle.Height = MinimumSize.Height;
            }

            if (rectangle.X < 1)
            {
                rectangle.X = (int) Math.Round((Screen.PrimaryScreen.Bounds.Width - Width) / 2.0);
            }

            if (rectangle.Y < 32)
            {
                rectangle.Y = (int) Math.Round((Screen.PrimaryScreen.Bounds.Height - Height) / 2.0);
            }

            Top = rectangle.Y;
            Left = rectangle.X;
            Height = rectangle.Height;
            Width = rectangle.Width;
        }

        private void SetScaleLabel()
        {
            lblScale.Text = $"Scale: 0 - {Graph.ScaleValue}";
        }

        private void StoreLocation()
        {
            if (!MainModule.MidsController.IsAppInitialized)
            {
                return;
            }

            MainModule.MidsController.SzFrmStats.X = Left;
            MainModule.MidsController.SzFrmStats.Y = Top;
            MainModule.MidsController.SzFrmStats.Width = Width;
            MainModule.MidsController.SzFrmStats.Height = Height;
        }

        private void tbScaleX_Scroll(object? sender, EventArgs e)
        {
            Graph.ScaleIndex = tbScaleX.Value;
            Graph.Draw();
            SetScaleLabel();
        }

        public void UpdateData(bool NewData)
        {
            StatDisplayed = (DisplayMode) cbValues.SelectedIndex;
            UpdateColorTheme();
            graphContext.Text = ThemeManager.ToolBuildContext();
            if (NewData)
            {
                NewSets();
            }

            SetGraphType();
            GetPowerArray();
            DisplayGraph();
        }
    }
}
