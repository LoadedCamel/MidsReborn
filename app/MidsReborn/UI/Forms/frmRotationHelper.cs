using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Forms.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms
{
    public partial class frmRotationHelper : Form, IMessageFilter
    {
        protected override void WndProc(ref Message message)
        {
            if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
        }

        protected struct FxIdentifierShort
        {
            public Enums.eEffectType EffectType;
            public Enums.eEffectType ETModifies;
            public Enums.eDamage DamageType;
            public Enums.eToWho ToWho;
            public bool DisplayPercentage;
        }

        private readonly MainWindow2 myParent;
        private frmTimelineColorRefTable? fTimelineColorRefTable;
        private Stopwatch Stopwatch;
        private CalculationKey? lastRefreshKey;

        private List<Enums.eEffectType> AllowedEffectsCursor = new()
        {
            Enums.eEffectType.Absorb,
            Enums.eEffectType.Regeneration,
            Enums.eEffectType.Recovery,
            Enums.eEffectType.HitPoints,
            Enums.eEffectType.Resistance,
            Enums.eEffectType.Defense,
            Enums.eEffectType.ToHit,
            Enums.eEffectType.Accuracy,
            Enums.eEffectType.SpeedRunning,
            Enums.eEffectType.SpeedFlying,
            Enums.eEffectType.SpeedJumping,
            Enums.eEffectType.DamageBuff,
            Enums.eEffectType.ResEffect,
            Enums.eEffectType.EnduranceDiscount,
        };

        private List<Enums.eEffectType> AllowedEnhancementEffectsCursor = new()
        {
            Enums.eEffectType.RechargeTime,
            Enums.eEffectType.Heal
        };

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point pt);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, IntPtr lp);

        public frmRotationHelper(MainWindow2 parent)
        {
            myParent = parent;
            InitializeComponent();
            Application.AddMessageFilter(this);
            Icon = MRBResourceLib.Resources.MRB_Icon_Concept;
            ctlCombatTimeline1.UseArcanaTime = true;
            ctlCombatTimeline1.Powers = new List<ctlCombatTimeline.BuildPowerSlot>();
            ctlCombatTimeline1.UserBoosts = new List<IPower>();
            ThemeManager.ThemeChanged += UpdateColorTheme;
            UpdateColorTheme();
        }

        // https://stackoverflow.com/a/10006877
        public bool PreFilterMessage(ref Message m)
        {
            const int WM_MOUSEWHEEL = 0x20a;
            if (m.Msg != WM_MOUSEWHEEL)
            {
                return false;
            }

            // Find the control at screen position m.LParam
            var pos = new Point(m.LParam.ToInt32() & 0xffff, m.LParam.ToInt32() >> 16);
            var hWnd = WindowFromPoint(pos);
            if (hWnd == IntPtr.Zero || hWnd == m.HWnd || FromHandle(hWnd) == null)
            {
                return false;
            }

            SendMessage(hWnd, m.Msg, m.WParam, m.LParam);

            return true;
        }

        private void frmRotationHelper_Load(object? sender, EventArgs e)
        {
            UpdateData();
            UpdateColorTheme();


            cbViewProfile.SelectedIndex = 0;

            label4.Visible = false;
            progressBarEx1.Visible = false;

            lblDamage.Text = "";
            lblDps.Text = "";

            imageButtonEx2.Checked = TopMost;
            chkCastTimeReal.Checked = ctlCombatTimeline1.UseArcanaTime;

            var area = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
                Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        }

        private void frmRotationHelper_Move(object? sender, EventArgs e)
        {
            MidsContext.Config.RotationHelperLocation = Location;
        }

        public void UpdateData()
        {
            SetDataSources();
            var key = CalculationInputSnapshot.Capture(MidsContext.Character, default, BuildMutationKind.None).Key;
            if (key == lastRefreshKey) return;

            // Reconcile by identity, not list position. Repeated casts retain their order.
            var powers = listBox1.Items.Cast<KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot>>()
                .Select(item => item.Value).GroupBy(slot => slot.BasePower!.FullName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            ctlCombatTimeline1.Powers = ctlCombatTimeline1.Powers
                .Where(slot => slot.BasePower != null && powers.ContainsKey(slot.BasePower.FullName))
                .Select(slot => powers[slot.BasePower!.FullName])
                .Select(slot => new ctlCombatTimeline.BuildPowerSlot(slot.BasePower, slot.HistoryIdx)).ToList();
            var boosts = listBox2.Items.Cast<KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot>>()
                .Select(item => item.Value.BasePower!).GroupBy(power => power.FullName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            ctlCombatTimeline1.UserBoosts = ctlCombatTimeline1.UserBoosts
                .Where(power => boosts.ContainsKey(power.FullName)).Select(power => boosts[power.FullName]).ToList();
            lastRefreshKey = key;
            InvalidateTimeline();
        }

        private void SetDataSources()
        {
            var available = MidsContext.Character.CurrentBuild.Powers.Select((entry, index) => (entry, index))
                .Where(item => item.entry?.Power != null)
                .Where(item => item.entry.Power.PowerType is not (Enums.ePowerType.Auto_ or Enums.ePowerType.GlobalBoost or Enums.ePowerType.Boost or Enums.ePowerType.Toggle))
                .Select(item => new KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot>(
                    $"{item.entry.Power.DisplayName} [{item.entry.Power.GetPowerSet()?.DisplayName}]",
                    new ctlCombatTimeline.BuildPowerSlot(item.entry.Power, item.index))).ToList();
            foreach (var list in new[] { listBox1, listBox2 })
            {
                var selectedName = list.SelectedItem is KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot> selected
                    ? selected.Value.BasePower?.FullName : null;
                var items = list == listBox1 ? available : available.Where(item => item.Value.BasePower!.ClickBuff).ToList();
                list.DisplayMember = "Key";
                list.DataSource = items;
                var index = items.FindIndex(item => string.Equals(item.Value.BasePower?.FullName, selectedName, StringComparison.OrdinalIgnoreCase));
                list.SelectedIndex = index >= 0 ? index : items.Count > 0 ? 0 : -1;
            }
        }

        private void DrawPowerRow(object? sender, DrawItemEventArgs e)
        {
            if (sender is not ListBox list || e.Index < 0 || e.Index >= list.Items.Count ||
                list.Items[e.Index] is not KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot> item) return;
            var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView;
            var selected = (e.State & DrawItemState.Selected) != 0;
            using Brush background = selected
                ? new System.Drawing.Drawing2D.LinearGradientBrush(e.Bounds, palette.TabActiveTop, palette.TabActiveBottom, System.Drawing.Drawing2D.LinearGradientMode.Vertical)
                : new SolidBrush(e.Index % 2 == 0 ? palette.Background : palette.GridRowOdd);
            using var border = new Pen(palette.Border);
            e.Graphics.FillRectangle(background, e.Bounds);
            var split = e.Bounds.Left + (int)(e.Bounds.Width * 0.57f);
            e.Graphics.DrawLine(border, split, e.Bounds.Top, split, e.Bounds.Bottom);
            e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, item.Value.BasePower?.DisplayName, list.Font,
                new Rectangle(e.Bounds.Left + 4, e.Bounds.Top, split - e.Bounds.Left - 8, e.Bounds.Height), palette.Text, flags);
            TextRenderer.DrawText(e.Graphics, item.Value.BasePower?.GetPowerSet()?.DisplayName, list.Font,
                new Rectangle(split + 4, e.Bounds.Top, e.Bounds.Right - split - 8, e.Bounds.Height), palette.Text, flags);
            e.DrawFocusRectangle();
        }

        private void InvalidateTimeline()
        {
            ctlCombatTimeline1.ClearResults();
            lblDamage.Text = "";
            lblDps.Text = "";
            timelineCursorZoom1.SetData([], new Interval(1));
            UpdatePowersText();
            UpdateBoostsText();
        }

        private void UpdateBoostsText()
        {
            if (ctlCombatTimeline1?.UserBoosts == null) return;
            lblBoosts.Text = "Selected: " + (ctlCombatTimeline1.UserBoosts.Count == 0 ? "None" :
                string.Join(", ", ctlCombatTimeline1.UserBoosts.Select(e => e.DisplayName).OrderBy(e => e)));
            var selected = listBox2.SelectedItem is KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot> item ? item.Value.BasePower : null;
            btnAddBoost.Enabled = selected != null;
            btnAddBoost.Text = selected != null && ctlCombatTimeline1.UserBoosts.Any(power => power.FullName == selected.FullName)
                ? "Remove" : "Add selected";
            toolTip1.SetToolTip(btnAddBoost, btnAddBoost.Text == "Remove"
                ? "Remove the selected boost from this rotation." : "Add the selected boost to this rotation.");
        }

        private void UpdatePowersText(bool useTimeData = false)
        {
            lblRotation.Rows.Clear();
            // Start times remain available on each row without narrowing the mock's three-column table.
            lblRotation.Columns[3].Visible = false;
            if (useTimeData)
                foreach (var item in ctlCombatTimeline1.Timeline)
                    lblRotation.Rows.Add(lblRotation.Rows.Count + 1, item.PowerSlot.BasePower?.DisplayName,
                        item.PowerSlot.BasePower?.GetPowerSet()?.DisplayName, item.Time.ToString("0.##"));
            else
                foreach (var item in ctlCombatTimeline1.Powers)
                    lblRotation.Rows.Add(lblRotation.Rows.Count + 1, item.BasePower?.DisplayName,
                        item.BasePower?.GetPowerSet()?.DisplayName, "—");
            lblRotation.ClearSelection();
            if (useTimeData)
                foreach (DataGridViewRow row in lblRotation.Rows)
                    foreach (DataGridViewCell cell in row.Cells)
                        cell.ToolTipText = $"Starts at {row.Cells[3].Value} s";
        }

        private void btnAddPower_Click(object? sender, EventArgs e)
        {
            if (listBox1.SelectedIndex < 0)
            {
                return;
            }

            var item = (KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot>)listBox1.SelectedValue;
            ctlCombatTimeline1.Powers.Add(new ctlCombatTimeline.BuildPowerSlot(item.Value.BasePower, item.Value.HistoryIdx));
            InvalidateTimeline();
        }

        private void btnAddBoost_Click(object? sender, EventArgs e)
        {
            if (listBox2.SelectedIndex < 0) return;
            var item = (KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot>)listBox2.SelectedValue;
            if (ctlCombatTimeline1.UserBoosts.Contains(item.Value.BasePower))
            {
                ctlCombatTimeline1.UserBoosts = ctlCombatTimeline1.UserBoosts.Where(e => !e.Equals(item.Value.BasePower)).ToList();
            }
            else
            {
                ctlCombatTimeline1.UserBoosts.Add(item.Value.BasePower);
            }

            InvalidateTimeline();
        }

        private void listBox1_DoubleClick(object? sender, EventArgs e)
        {
            btnAddPower_Click(sender, e);
        }

        private void listBox2_DoubleClick(object? sender, EventArgs e)
        {
            btnAddBoost_Click(sender, e);
        }

        private void btnAddAllBoosts_Click(object? sender, EventArgs e)
        {
            var items = listBox2.Items.Cast<KeyValuePair<string, ctlCombatTimeline.BuildPowerSlot>>().ToList();
            foreach (var item in items)
            {
                if (ctlCombatTimeline1.UserBoosts.Contains(item.Value.BasePower))
                {
                    continue;
                }

                ctlCombatTimeline1.UserBoosts.Add(item.Value.BasePower);
            }

            InvalidateTimeline();
        }

        private void btnClearPowers_Click(object? sender, EventArgs e)
        {
            ctlCombatTimeline1.Powers = new List<ctlCombatTimeline.BuildPowerSlot>();
            InvalidateTimeline();
        }

        private void btnClearBoosts_Click(object? sender, EventArgs e)
        {
            ctlCombatTimeline1.UserBoosts = new List<IPower>();
            InvalidateTimeline();
        }

        private void btnCalcTimeline_Click(object? sender, EventArgs e)
        {
            if (ctlCombatTimeline1.Powers.Count <= 0)
            {
                return;
            }

            label4.Visible = true;
            progressBarEx1.Value = 0;
            progressBarEx1.Visible = true;
            Stopwatch = Stopwatch.StartNew();
            ctlCombatTimeline1.PlacePowers(false);
        }

        private void ctlCombatTimeline1_CalcEnhancedProgress(object sender, float value)
        {
            if (value >= 100 - float.Epsilon)
            {
                label4.Visible = false;
                progressBarEx1.Visible = false;
                Stopwatch.Stop();
                Debug.WriteLine($"Place powers on timeline: {Stopwatch.ElapsedMilliseconds} ms");
                UpdatePowersText(true);
                ctlCombatTimeline1.Invalidate();

                timelineCursorZoom1.SetData(ctlCombatTimeline1.Timeline.Select(e => e.Time).Distinct().ToList(), new Interval(ctlCombatTimeline1.DisplayDuration));
                ibxZoomIn.Enabled = !ctlCombatTimeline1.MaxZoomIn();
                ibxZoomOut.Enabled = !ctlCombatTimeline1.MaxZoomOut();

                var totalDamage = ctlCombatTimeline1.GetTotalDamage();
                lblDamage.Text = $"Damage: {totalDamage:#####0.##}\r\nTotal time: {ctlCombatTimeline1.MaxTime:####0.##} s.";
                lblDps.Text = ctlCombatTimeline1.MaxTime <= float.Epsilon
                    ? "N/A"
                    : $"Estimated DPS: {totalDamage / ctlCombatTimeline1.MaxTime:####0.##} dmg/s.";

                return;
            }

            progressBarEx1.Value = (int)Math.Round(value);
        }

        private void cbViewProfile_SelectedIndexChanged(object? sender, EventArgs e)
        {
            ctlCombatTimeline1.Profile = cbViewProfile.SelectedIndex switch
            {
                1 => ctlCombatTimeline.ViewProfileType.Healing,
                2 => ctlCombatTimeline.ViewProfileType.Survival,
                3 => ctlCombatTimeline.ViewProfileType.Debuff,
                _ => ctlCombatTimeline.ViewProfileType.Damage
            };
        }

        private void imageButtonEx1_Click(object? sender, EventArgs e)
        {
            Close();
        }

        private void imageButtonEx2_Click(object? sender, EventArgs e)
        {
            TopMost = imageButtonEx2.Checked;
        }

        private void btnCopyRotation_Click(object? sender, EventArgs e)
        {
            if (lblRotation.Rows.Count > 0)
            {
                var lines = lblRotation.Rows.Cast<DataGridViewRow>().Select(row => string.Join(" · ",
                    row.Cells.Cast<DataGridViewCell>().Where(cell => cell.OwningColumn.Visible).Select(cell => cell.Value)));
                Clipboard.SetText($"{string.Join(Environment.NewLine, lines)}\r\n\r\n{lblDamage.Text}\r\n{lblDps.Text}");
            }
        }

        private void chkCastTimeReal_CheckedChanged(object? sender, EventArgs e)
        {
            ctlCombatTimeline1.UseArcanaTime = chkCastTimeReal.Checked;
            InvalidateTimeline();
        }

        private void btnClearLastPower_Click(object? sender, EventArgs e)
        {
            if (ctlCombatTimeline1.Powers.Count <= 0)
            {
                return;
            }

            ctlCombatTimeline1.Powers = ctlCombatTimeline1.Powers
                .Take(ctlCombatTimeline1.Powers.Count - 1)
                .ToList();

            InvalidateTimeline();
        }

        private void btnColorsRef_Click(object? sender, EventArgs e)
        {
            if (fTimelineColorRefTable != null)
            {
                return;
            }

            fTimelineColorRefTable = new frmTimelineColorRefTable(this);
            fTimelineColorRefTable.Show(this);
            fTimelineColorRefTable.Activate();
            fTimelineColorRefTable.Closing += fTimelineColorRefTable_Closing;
        }

        private void fTimelineColorRefTable_Closing(object? sender, EventArgs e)
        {
            if (fTimelineColorRefTable == null)
            {
                return;
            }

            fTimelineColorRefTable.Hide();
            fTimelineColorRefTable.Closing -= fTimelineColorRefTable_Closing;
            fTimelineColorRefTable.Dispose();

            fTimelineColorRefTable = null;
        }

        public void UpdateColorTheme(Enums.Alignment alignment) => UpdateColorTheme();

        private void UpdateColorTheme()
        {
            if (IsDisposed) return;
            ThemeManager.ApplyToolColors(this);
            ctlCombatTimeline1.Invalidate();
            timelineCursorZoom1.Invalidate();
        }

        private void timelineCursorZoom1_ViewIntervalChanged(Interval? viewInterval)
        {
            ctlCombatTimeline1.SetView(viewInterval);
        }

        private void ibxZoomOut_Click(object? sender, EventArgs e)
        {
            if (ctlCombatTimeline1.MaxZoomOut())
            {
                return;
            }

            ctlCombatTimeline1.ZoomOut();
            ibxZoomIn.Enabled = !ctlCombatTimeline1.MaxZoomIn();
            ibxZoomOut.Enabled = !ctlCombatTimeline1.MaxZoomOut();
        }

        private void ibxZoomIn_Click(object? sender, EventArgs e)
        {
            if (ctlCombatTimeline1.MaxZoomIn())
            {
                return;
            }

            ctlCombatTimeline1.ZoomIn();
            ibxZoomIn.Enabled = !ctlCombatTimeline1.MaxZoomIn();
            ibxZoomOut.Enabled = !ctlCombatTimeline1.MaxZoomOut();
        }

        private void ctlCombatTimeline1_SetZoom(object sender, Interval? viewInterval)
        {
            timelineCursorZoom1.SetView(viewInterval);
        }

        private void timelineCursorZoom1_HoveredPosChanged(float? time, int? pixelValue)
        {
            if (time == null | pixelValue == null)
            {
                return;
            }

            var currentEffects = new Dictionary<FxIdentifierShort, float>();
            foreach (var ev in ctlCombatTimeline1.Timeline)
            {
                if (ev.PowerSlot.EnhancedPower is null & ev.PowerSlot.BasePower is null)
                {
                    continue;
                }

                var power = ev.PowerSlot.EnhancedPower ?? ev.PowerSlot.BasePower;
                // Too far in the future
                if (ev.Time > time)
                {
                    continue;
                }

                foreach (var fx in power.Effects)
                {
                    if (fx.EffectType == Enums.eEffectType.Enhancement)
                    {
                        if (!AllowedEnhancementEffectsCursor.Contains(fx.ETModifies))
                        {
                            continue;
                        }
                    }
                    else
                    {
                        if (!AllowedEffectsCursor.Contains(fx.EffectType))
                        {
                            continue;
                        }
                    }

                    // Too far in the past
                    if (ev.Time + fx.Duration < time)
                    {
                        continue;
                    }

                    // Extract value/percentage from BuildEffectString() (simple mode)
                    var fxString = fx.BuildEffectString(true).Trim();
                    var m = Regex.Match(fxString, @"^([0-9\.,\-\+\%]+)");
                    var fxValueString = m.Groups[1].Value;
                    var fxValueF = float.TryParse(fxValueString
                        .Replace("+", "")
                        .Replace(",", ".")
                        .Replace("%", ""), out var fxValue);

                    fxValue = fxValueF ? fxValue : 0;
                    if (Math.Abs(fxValue) < float.Epsilon)
                    {
                        continue;
                    }

                    var fxKey = new FxIdentifierShort
                    {
                        EffectType = fx.EffectType,
                        ETModifies = fx.ETModifies,
                        DamageType = fx.DamageType,
                        ToWho = fx.ToWho,
                        DisplayPercentage = fxValueString.Contains('%')
                    };

                    if (!currentEffects.TryAdd(fxKey, fxValue))
                    {
                        currentEffects[fxKey] += fxValue;
                    }
                }
            }

            var selfEffects = string.Join("\r\n", currentEffects
                .Where(e => e.Key.ToWho == Enums.eToWho.Self)
                .Select(e => $"{e.Value:####0.##}{(e.Key.DisplayPercentage ? "%" : "")} {(e.Key.EffectType == Enums.eEffectType.Enhancement ? $"{e.Key.EffectType}({e.Key.ETModifies})" : $"{e.Key.EffectType}")}{(e.Key.DamageType != Enums.eDamage.None ? $" ({e.Key.DamageType})" : "")} to {e.Key.ToWho}"));

            var targetEffects = string.Join("\r\n", currentEffects
                .Where(e => e.Key.ToWho == Enums.eToWho.Target)
                .Select(e => $"{e.Value:####0.##}{(e.Key.DisplayPercentage ? "%" : "")} {(e.Key.EffectType == Enums.eEffectType.Enhancement ? $"{e.Key.EffectType}({e.Key.ETModifies})" : $"{e.Key.EffectType}")}{(e.Key.DamageType != Enums.eDamage.None ? $" ({e.Key.DamageType})" : "")} to {e.Key.ToWho}"));

            var tTip = $"T = {time:####0.##}s{(!string.IsNullOrWhiteSpace(selfEffects) | !string.IsNullOrWhiteSpace(targetEffects)? "\r\n" : "")}{selfEffects}{(!string.IsNullOrWhiteSpace(selfEffects) & !string.IsNullOrWhiteSpace(targetEffects) ? "\r\n============================\r\n" : "")}{targetEffects}";

            toolTip1.SetToolTip(timelineCursorZoom1 == null ? this : timelineCursorZoom1, tTip);
        }
    }
}
