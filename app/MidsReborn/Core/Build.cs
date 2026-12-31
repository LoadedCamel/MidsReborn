using System.Text.RegularExpressions;
using FastDeepCloner;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.UI.Forms.Controls;
using MidsReborn.Data;

namespace Mids_Reborn.Core
{
    public class Build
    {
        public readonly List<PowerEntry?> Powers;
        public readonly List<I9SetData> SetBonuses;
        // These selections belong to the build. Character exposes forwarding properties
        // while older UI and file-loading code is migrated to the build aggregate.
        public Archetype? Archetype { get; set; }
        public Enums.Alignment Alignment { get; set; } = Enums.Alignment.Hero;
        public int Origin { get; set; }
        public IPowerset?[] Powersets { get; set; } = new IPowerset?[8];
        public int RequestedLevel { get; set; } = -1;
        public int ExplicitBuildLevel { get; set; } = -1;
        public IReadOnlyList<PowerChoiceRepair> LastPowerChoiceRepairs { get; internal set; } = [];
        public BuildCombatContextState CombatContextState { get; set; }
        // These are derived from this build's chosen and active powers. Keep them
        // with the build so an evaluation copy cannot borrow another character's
        // current planner modes or source-mode gates.
        internal HashSet<PlannerMode> ActivePlannerModes { get; } = [];
        internal HashSet<string> ActiveSourceModes { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Enums.eModeFlags ActiveSourceModeFlags { get; set; } = Enums.eModeFlags.None;
        internal Dictionary<string, int> PlannerStateStacks { get; } = new(StringComparer.OrdinalIgnoreCase);
        public const int MaxLevel = 49;

        private int _levelCache = -1;

        public int Level
        {
            get
            {
                if (_levelCache > -1) return _levelCache;

                int level;
                if (MidsContext.Config.BuildMode is Enums.dmModes.Normal or Enums.dmModes.Respec)
                {
                    level = GetEffectiveStaticBuildLevel();
                }
                else
                {
                    var powerLevel = GetFirstAvailablePowerLevel();
                    var slotLevel = GetFirstAvailableSlotLevel();
                    level = Math.Min(powerLevel < 0 ? MaxLevel : powerLevel,
                        slotLevel < 0 ? MaxLevel : slotLevel);
                }

                _levelCache = level < 0 ? MaxLevel : level;
                return _levelCache;
            }
        }

        private IPower? _setBonusVirtualPower;
        private readonly Dictionary<string, IPower> _setBonusVirtualPowersByRecipient = new(StringComparer.OrdinalIgnoreCase);

        private bool _isInitializingSetBonusPowers;
        private List<IPower> _setBonusPowers = new();

        public int LastPower;
        public EnhancementSet? MySet;

        internal void CopySelectionsFrom(Build previous)
        {
            Archetype = previous.Archetype;
            Alignment = previous.Alignment;
            Origin = previous.Origin;
            Powersets = (IPowerset?[])previous.Powersets.Clone();
        }

        /// <summary>
        /// Makes an independent, short-lived build for calculation and preview. Catalog
        /// definitions remain shared; all player choices and derived set data are copied.
        /// </summary>
        internal Build CloneForEvaluation()
        {
            var clone = new Build(DatabaseAPI.Database.Levels);
            clone.CopySelectionsFrom(this);
            clone.RequestedLevel = RequestedLevel;
            clone.ExplicitBuildLevel = ExplicitBuildLevel;
            clone._levelCache = _levelCache;
            clone.CombatContextState = global::Mids_Reborn.Core.CombatContextState.Clone(CombatContextState);
            clone.ActivePlannerModes.UnionWith(ActivePlannerModes);
            clone.ActiveSourceModes.UnionWith(ActiveSourceModes);
            clone.ActiveSourceModeFlags = ActiveSourceModeFlags;
            foreach (var (powerName, stacks) in PlannerStateStacks)
                clone.PlannerStateStacks.Add(powerName, stacks);
            clone.LastPower = LastPower;
            clone.MySet = MySet;
            clone.LastPowerChoiceRepairs = LastPowerChoiceRepairs.ToArray();
            clone.Powers.Clear();
            clone.Powers.AddRange(Powers.Select(entry => entry == null ? null : (PowerEntry)entry.Clone()));
            clone.SetBonuses.AddRange(SetBonuses.Select(set => new I9SetData(set)));
            return clone;
        }

        public Build(IList<LevelMap> iLevels)
        {
            CombatContextState = global::Mids_Reborn.Core.CombatContextState.CreateDefault();
            Powers = new List<PowerEntry?>
            {
                new PowerEntry(0, null, true)
            };
            SetBonuses = new List<I9SetData>();
            LastPower = 0;
            for (var iLevel = 0; iLevel < iLevels.Count; ++iLevel)
            {
                for (var index = 0; index < iLevels[iLevel].Powers; ++index)
                {
                    Powers.Add(new PowerEntry(iLevel, null, true));
                    ++LastPower;
                }
            }
        }

        public void ResetLevel() => _levelCache = -1;

        public void SetExplicitBuildLevel(int level)
        {
            ExplicitBuildLevel = Math.Clamp(level, 0, MaxLevel);
            RequestedLevel = Math.Clamp(RequestedLevel, -1, ExplicitBuildLevel);
            ResetLevel();
        }

        public void ClearExplicitBuildLevel()
        {
            ExplicitBuildLevel = -1;
            ResetLevel();
        }

        public int GetEffectiveStaticBuildLevel()
        {
            if (ExplicitBuildLevel < 0)
            {
                SetExplicitBuildLevel(MaxLevel);
            }

            return ExplicitBuildLevel;
        }

        public void SetLevelTo(int level)
        {
            if (MidsContext.Config.BuildMode is Enums.dmModes.Normal or Enums.dmModes.Respec)
            {
                RequestedLevel = Math.Clamp(level, -1, MaxLevel);
                ResetLevel();
                return;
            }

            _levelCache = level;
        }

        private int GetFirstAvailablePowerLevel()
        {
            var ceiling = Math.Min(Powers.Count, LastPower + 1);
            for (var index = 0; index < ceiling; index++)
            {
                if (Powers[index] is { NIDPowerset: < 0, Level: >= 0 } entry)
                {
                    return entry.Level;
                }
            }

            return -1;
        }

        public int GetFirstAvailableSlotLevel(int minimumLevel = 0)
        {
            var respec = ConfigData.NormalizePlannerBuildMode(MidsContext.Config.BuildMode) == Enums.dmModes.Respec;
            var policy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
            var provider = DatabaseAPI.GetDataProviderId();
            for (var level = Math.Max(minimumLevel, 0); level < DatabaseAPI.Database.Levels.Length; level++)
            {
                var occupied = SlotsPlacedAtLevel(level);
                if (respec)
                {
                    occupied += AutoBaseSlotsPlacedAtLevel(Powers, level);
                }

                if (policy.GetSlotPlacementPositionCountAtLevel(level, respec, provider) > occupied)
                {
                    return level;
                }
            }

            return -1;
        }

        public IPower? SetBonusVirtualPower => _setBonusVirtualPower ??= GetSetBonusVirtualPower(OmniPowerRouting.CreatePlayerRecipient());

        public List<IPower> SetBonusPowers
        {
            get
            {
                if (_setBonusPowers.Any() || _isInitializingSetBonusPowers) return _setBonusPowers;
                _isInitializingSetBonusPowers = true;
                _setBonusPowers = GetSetBonusPowers(OmniPowerRouting.CreatePlayerRecipient());
                _isInitializingSetBonusPowers = false;

                return _setBonusPowers;
            }
        }

        public int PowersPlaced
        {
            get
            {
                var pplaced = 0;
                foreach (var power in Powers.Where(p => p != null))
                {
                    if (power.Chosen && power.Power != null)
                    {
                        ++pplaced;
                    }
                }

                return pplaced;
            }
        }

        public int SlotsPlaced
        {
            get
            {
                var placed = 0;
                foreach (var power in Powers.Where(p => p != null))
                {
                    if (power.Slots.Length > 1)
                    {
                        placed += power.Slots.Length - 1;
                    }
                }

                return placed;
            }
        }

        /// <summary>
        /// The provider's full, globally assignable purchased-slot budget.
        /// Viewing a Normal or Respec build at an earlier level does not invalidate or remove
        /// slots that unlock later; Level-Up chronology is enforced by the level schedule.
        /// </summary>
        public static int PurchasedSlotsAvailable
        {
            get
            {
                var policy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
                return policy.GetPurchasedSlotBudgetAtLevel(policy.MaxCharacterLevel);
            }
        }

        /// <summary>
        /// Returns the portion of the purchased-slot budget unlocked at a particular level.
        /// This is for level-specific presentation and chronology, not whole-build validity.
        /// </summary>
        public static int GetPurchasedSlotsAvailableAtLevel(int zeroBasedLevel)
        {
            var policy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
            return policy.GetPurchasedSlotBudgetAtLevel(zeroBasedLevel);
        }

        [Obsolete("Use PurchasedSlotsAvailable. Fixed provider slots are not globally assignable.")]
        public static int TotalSlotsAvailable => PurchasedSlotsAvailable;

        public int BoughtSlotsPlaced =>
            Powers.Where(power => power != null)
                .Sum(power => power!.Slots.Count(slot => slot.Source == SlotSourceKind.Bought));

        public int GrantedSlotsPlaced =>
            Powers.Where(power => power != null)
                .Sum(power => power!.Slots.Count(slot => slot.Source == SlotSourceKind.Granted));

        public PowerEntry AddPower(IPower? power, int specialLevel = -1)
        {
            var powerEntry = GetPowerEntry(power);
            if (powerEntry == null)
            {
                powerEntry = new PowerEntry(specialLevel, power);
                Powers.Add(powerEntry);
            }

            powerEntry.ValidateSlots();
            return powerEntry;
        }

        public void RemovePower(IPower? powerToRemove)
        {
            foreach (var powerEntry in Powers.Where(powerEntry => powerToRemove != null && powerEntry is { Power: not null } && powerEntry.Power.PowerIndex == powerToRemove.PowerIndex))
            {
                powerEntry?.Reset();
                break;
            }
        }

        private PowerEntry? GetPowerEntry(IPower? power)
        {
            return Powers.FirstOrDefault(powerEntry => power != null && powerEntry is { Power: not null } && powerEntry.Power.PowerIndex.Equals(power.PowerIndex));
        }

        public async Task RemoveSlotFromPowerEntry(int powerIdx, int slotIdx)
        {
            if (powerIdx < 0 || slotIdx <= 0)
            {
                return;
            }

            var power = Powers.FirstOrDefault(x => x != null && x.IDXPower == powerIdx);
            if (power == null)
            {
                return;
            }

            if (slotIdx >= power.Slots.Length)
            {
                return;
            }

            // Fixed slots are provider progression, not user-owned layout entries.  Keep the
            // invariant in the model as well as the UI so import, migration, and future callers
            // cannot bypass PowerEntry.CanRemoveSlot and silently delete one.
            if (!power.CanRemoveSlot(slotIdx, out _))
            {
                return;
            }

            var slots = power.Slots.ToList();
            slots.RemoveAt(slotIdx);
            power.Slots = slots.ToArray();

            await Task.CompletedTask;
        }

        public void RemoveSlotFromPower(int powerIdx, int slotIdx)
        {
            if (powerIdx < 0 || powerIdx > Powers.Count - 1 || slotIdx < 0)
            {
                return;
            }
            var powerEntry = Powers[powerIdx];
            if (powerEntry == null || slotIdx > powerEntry.Slots.Length - 1) return;

            if (!powerEntry.CanRemoveSlot(slotIdx, out _))
            {
                return;
            }


            var index1 = -1;
            var slotEntryArray = new SlotEntry[powerEntry.Slots.Length - 1];
            for (var i = 0; i <= powerEntry.Slots.Length - 1; ++i)
            {
                if (i == slotIdx)
                {
                    continue;
                }

                ++index1;
                slotEntryArray[index1].Assign(powerEntry.Slots[i]);
            }

            powerEntry.Slots = new SlotEntry[slotEntryArray.Length];
            for (var index2 = 0; index2 <= powerEntry.Slots.Length - 1; ++index2)
            {
                powerEntry.Slots[index2].Assign(slotEntryArray[index2]);
            }
        }

        private void FillMissingSubPowers()
        {
            foreach (var power in Powers.Where(power => power != null))
            {
                if (power.Power == null || power.Power.NIDSubPower.Length <= 0)
                    continue;
                if (power.SubPowers.Length != power.Power.NIDSubPower.Length)
                    power.SubPowers = new PowerSubEntry[power.Power.NIDSubPower.Length];
                for (var index = 0; index <= power.Power.NIDSubPower.Length - 1; ++index)
                {
                    if (power.SubPowers[index]?.nIDPower == power.Power.NIDSubPower[index])
                        continue;
                    power.SubPowers[index] = new PowerSubEntry
                    {
                        nIDPower = power.Power.NIDSubPower[index]
                    };
                    if (power.Power.NIDSubPower[index] > -1)
                    {
                        power.SubPowers[index].Powerset =
                            DatabaseAPI.Database.Power[power.Power.NIDSubPower[index]].PowerSetID;
                        power.SubPowers[index].Power =
                            DatabaseAPI.Database.Power[power.Power.NIDSubPower[index]].PowerSetIndex;
                    }
                    else
                    {
                        power.SubPowers[index].Powerset = -1;
                        power.SubPowers[index].Power = -1;
                    }
                }
            }
        }

        private void ValidateEnhancements()
        {
            foreach (var power in Powers.Where(p => p != null))
            {
                foreach (var slot in power.Slots)
                {
                    if (slot.Enhancement.Enh > -1)
                    {
                        if (DatabaseAPI.Database.Enhancements[slot.Enhancement.Enh].TypeID == Enums.eType.Normal && (slot.Enhancement.Grade <= Enums.eEnhGrade.None) | (slot.Enhancement.Grade > Enums.eEnhGrade.SingleO))
                        {
                            slot.Enhancement.Grade = Enums.eEnhGrade.SingleO;
                        }

                        if ((DatabaseAPI.Database.Enhancements[slot.Enhancement.Enh].TypeID == Enums.eType.Normal) | (DatabaseAPI.Database.Enhancements[slot.Enhancement.Enh].TypeID == Enums.eType.SpecialO) && (slot.Enhancement.RelativeLevel < Enums.eEnhRelative.None) | (slot.Enhancement.RelativeLevel > Enums.eEnhRelative.PlusFive))
                        {
                            slot.Enhancement.RelativeLevel = MidsContext.Config.CalcEnhLevel;
                        }
                    }

                    if (slot.FlippedEnhancement.Enh <= -1)
                    {
                        continue;
                    }

                    if (DatabaseAPI.Database.Enhancements[slot.FlippedEnhancement.Enh].TypeID == Enums.eType.Normal && (slot.FlippedEnhancement.Grade <= Enums.eEnhGrade.None) | (slot.FlippedEnhancement.Grade > Enums.eEnhGrade.SingleO))
                    {
                        slot.FlippedEnhancement.Grade = Enums.eEnhGrade.SingleO;
                    }

                    if ((DatabaseAPI.Database.Enhancements[slot.FlippedEnhancement.Enh].TypeID == Enums.eType.Normal) | (DatabaseAPI.Database.Enhancements[slot.FlippedEnhancement.Enh].TypeID == Enums.eType.SpecialO) && (slot.FlippedEnhancement.RelativeLevel < Enums.eEnhRelative.None) | (slot.FlippedEnhancement.RelativeLevel > Enums.eEnhRelative.PlusFive))
                    {
                        slot.FlippedEnhancement.RelativeLevel = MidsContext.Config.CalcEnhLevel;
                    }
                }
            }
        }

        public bool SetEnhGrades(Enums.eEnhGrade newVal)
        {
            var origin = newVal switch
            {
                Enums.eEnhGrade.TrainingO => "Training Origin",
                Enums.eEnhGrade.DualO => "Dual Origin",
                Enums.eEnhGrade.SingleO => "Single Origin",
                _ => throw new ArgumentOutOfRangeException(nameof(newVal))
            };
            if (TopMostMessageBox($"Set {GetBulkEnhancementCounts().Grades} active regular enhancement(s) to {origin}?\r\nInventions, special enhancements and alternate slotting are unchanged.",
                    "Change Regular Enhancements", MessageBoxButtons.YesNo) != DialogResult.Yes)
                return false;
            return ApplyEnhGrades(newVal);
        }

        internal bool ApplyEnhGrades(Enums.eEnhGrade newVal)
        {
            if (newVal is not (Enums.eEnhGrade.TrainingO or Enums.eEnhGrade.DualO or Enums.eEnhGrade.SingleO))
                throw new ArgumentOutOfRangeException(nameof(newVal));
            var changed = false;
            foreach (var power in Powers)
            foreach (var slot in power?.Slots ?? [])
            {
                var placed = slot.Enhancement;
                if (placed.Enh < 0 || placed.Enh >= DatabaseAPI.Database.Enhancements.Length ||
                    DatabaseAPI.Database.Enhancements[placed.Enh].TypeID != Enums.eType.Normal ||
                    placed.Grade == newVal) continue;
                placed.Grade = newVal;
                placed.Obtained = false;
                changed = true;
            }
            return changed;
        }

        public bool SetIOLevels(int newVal, bool iSetMin, bool iSetMax)
        {
            var level = iSetMin ? "their minimum allowed levels" : iSetMax ? "their maximum allowed levels" : $"level {newVal + 1} (within each enhancement's allowed range)";
            if (TopMostMessageBox($"Set {GetBulkEnhancementCounts().Levels} active, crafted IO(s) to {level}?\r\nRegular, special and attuned enhancements and alternate slotting are unchanged.",
                    "Change Invention Levels", MessageBoxButtons.YesNo) != DialogResult.Yes)
                return false;
            return ApplyIOLevels(newVal, iSetMin, iSetMax);
        }

        internal bool ApplyIOLevels(int newVal, bool iSetMin, bool iSetMax)
        {
            var changed = false;
            foreach (var power in Powers)
            foreach (var slot in power?.Slots ?? [])
            {
                var placed = slot.Enhancement;
                var id = placed.Enh;
                if (id < 0 || id >= DatabaseAPI.Database.Enhancements.Length) continue;
                var enhancement = DatabaseAPI.Database.Enhancements[id];
                if (!DatabaseAPI.CanSetEnhancementLevel(id)) continue;

                // Bounds are zero-based package values, as in the picker; never change variant or boosting.
                var minimum = Math.Max(0, enhancement.LevelMin);
                var maximum = Math.Min(enhancement.LevelMax, DatabaseAPI.Database.MultIO.Length - 1);
                if (maximum < minimum) continue;
                var level = iSetMin ? minimum : iSetMax ? maximum : Math.Clamp(newVal, minimum, maximum);
                if (enhancement.TypeID == Enums.eType.InventO)
                    level = Enhancement.GranularLevelZb(level, minimum, maximum);
                if (placed.IOLevel == level) continue;
                placed.IOLevel = level;
                placed.Obtained = false;
                changed = true;
            }
            return changed;
        }

        public HistoryMap[] BuildHistoryMap(bool enhNames, bool ioLevel = true)
        {
            var historyMapList = new List<HistoryMap>();
            for (var lvlIdx = 0; lvlIdx < DatabaseAPI.Database.Levels.Length; lvlIdx++)
            {
                for (var powerIdx = 0; powerIdx < Powers.Count; powerIdx++)
                {
                    var power = Powers[powerIdx];
                    if (!power.Chosen && power.SubPowers.Length != 0 && power.SlotCount != 0 || power.Level != lvlIdx ||
                        power.Power == null)
                    {
                        continue;
                    }

                    var historyMap = new HistoryMap
                    {
                        Level = lvlIdx,
                        HID = powerIdx
                    };

                    var appendText = string.Empty;
                    var choiceText = power.Chosen ? "Added" : "Received";
                    if (power.Slots.Length > 0)
                    {
                        historyMap.SID = 0;
                        if (power.Slots[0].Enhancement.Enh > -1)
                        {
                            if (enhNames)
                            {
                                appendText = $" [{DatabaseAPI.GetEnhancementNameShortWSet(power.Slots[0].Enhancement.Enh)}";
                            }

                            if (ioLevel && DatabaseAPI.Database.Enhancements[power.Slots[0].Enhancement.Enh].TypeID is Enums.eType.InventO or Enums.eType.SetO)
                            {
                                appendText = $"{appendText}-{power.Slots[0].Enhancement.IOLevel + 1}";
                            }

                            appendText += "]";
                        }
                        else if (enhNames)
                        {
                            appendText = " [Empty]";
                        }
                    }

                    historyMap.Text = $"Level {lvlIdx + 1}: {choiceText} {power.Power.DisplayName} ({Enum.GetName(DatabaseAPI.Database.Powersets[power.NIDPowerset].SetType.GetType(), DatabaseAPI.Database.Powersets[power.NIDPowerset].SetType)}){appendText}";
                    historyMapList.Add(historyMap);
                }

                for (var powerIdx = 0; powerIdx < Powers.Count; powerIdx++)
                {
                    var power = Powers[powerIdx];
                    for (var slotIdx = 1; slotIdx < power.Slots.Length; slotIdx++)
                    {
                        if (power.Slots[slotIdx].Level != lvlIdx)
                        {
                            continue;
                        }

                        var historyMap = new HistoryMap
                        {
                            Level = lvlIdx,
                            HID = powerIdx,
                            SID = slotIdx
                        };

                        var str = string.Empty;
                        if (power.Slots[slotIdx].Enhancement.Enh > -1)
                        {
                            if (enhNames)
                            {
                                str = $" [{DatabaseAPI.GetEnhancementNameShortWSet(power.Slots[slotIdx].Enhancement.Enh)}";
                            }

                            if (ioLevel &&
                                DatabaseAPI.Database.Enhancements[power.Slots[slotIdx].Enhancement.Enh].TypeID is Enums.eType.InventO or Enums.eType.SetO)
                            {
                                str = $"{str}-{power.Slots[slotIdx].Enhancement.IOLevel + 1}";
                            }

                            str += "]";
                        }
                        else if (enhNames)
                        {
                            str = " [Empty]";
                        }

                        var slotAction = power.Slots[slotIdx].Source == SlotSourceKind.Granted
                            ? "Fixed Slot to"
                            : "Added Slot to";
                        historyMap.Text = $"Level {lvlIdx + 1}: {slotAction} {power.Power.DisplayName}{str}";
                        historyMapList.Add(historyMap);
                    }
                }
            }

            return historyMapList.ToArray();
        }

        private int SlotsAtLevel(int powerEntryId, int iLevel)
        {
            if (powerEntryId < 0) return 0;
            var powerEntry = Powers[powerEntryId];
            return powerEntry == null ? 0 : powerEntry.Slots.Count(slot => slot.Level <= iLevel);
        }

        public int SlotsPlacedAtLevel(int level)
        {
            var slotsPlacedAtLevel = 0;
            foreach (var powerIdx in Powers.Where(p => p != null))
            {
                if (powerIdx == null) continue;
                for (var slotIdx = 0; slotIdx < powerIdx.Slots.Length; ++slotIdx)
                {
                    if (powerIdx.Slots[slotIdx].Source == SlotSourceKind.Bought &&
                        powerIdx.Slots[slotIdx].Level == level)
                    {
                        ++slotsPlacedAtLevel;
                    }
                }
            }

            return slotsPlacedAtLevel;
        }

        public static int AutoBaseSlotsPlacedAtLevel(IEnumerable<PowerEntry?> powers, int level) =>
            powers.Where(power => power != null)
                .Sum(power => power!.Slots.Count(slot =>
                    slot.Source == SlotSourceKind.AutoBase && slot.Level == level));

        public PopUp.PopupData GetRespecHelper(bool longFormat, int iLevel = 49)
        {
            var popupData = new PopUp.PopupData();
            var historyMapArray = BuildHistoryMap(true);
            var index1 = popupData.Add();
            popupData.Sections[index1].Add("Respec to level: " + (iLevel + 1), PopUp.Colors.Effect, 1.25f);
            foreach (var historyMap in historyMapArray)
            {
                if (historyMap.HID <= -1 || DatabaseAPI.Database.Levels[historyMap.Level].Powers <= 0 ||
                    historyMap.Level > iLevel)
                    continue;
                var power = Powers[historyMap.HID];
                if (power.Slots.Length <= 0)
                    continue;
                var index2 = popupData.Add();
                string iText1;
                if (power.Power != null)
                    iText1 = "Level " + (historyMap.Level + 1) + ": " + power.Power.DisplayName;
                else
                    iText1 = "Level " + (historyMap.Level + 1) + ": [Empty]";
                popupData.Sections[index2].Add(iText1, PopUp.Colors.Text);
                var slots = SlotsAtLevel(historyMap.HID, iLevel);
                if (slots <= 0)
                    continue;
                popupData.Sections[index2].Add("Slots: " + slots, PopUp.Colors.Text, 1f, FontStyle.Regular, 1);
                if (!longFormat)
                    continue;
                for (var slotIdx = 0; slotIdx <= slots - 1; ++slotIdx)
                {
                    var str = slotIdx != 0 ? "(" + (power.Slots[slotIdx].Level + 1) + ") " : "(A) ";
                    string iText2;
                    if (power.Slots[slotIdx].Enhancement.Enh > -1)
                    {
                        iText2 = str + DatabaseAPI.GetEnhancementNameShortWSet(power.Slots[slotIdx].Enhancement.Enh);
                        if (DatabaseAPI.Database.Enhancements[power.Slots[slotIdx].Enhancement.Enh].TypeID ==
                            Enums.eType.InventO ||
                            DatabaseAPI.Database.Enhancements[power.Slots[slotIdx].Enhancement.Enh].TypeID ==
                            Enums.eType.SetO)
                            iText2 = iText2 + "-" + (power.Slots[slotIdx].Enhancement.IOLevel + 1);
                    }
                    else
                    {
                        iText2 = str + "[Empty]";
                    }

                    popupData.Sections[index2].Add(iText2, PopUp.Colors.Invention, 1f, FontStyle.Regular, 2);
                }
            }

            return popupData;
        }

        public PopUp.PopupData GetRespecHelper2(bool longFormat, int iLevel = 49)
        {
            var popupData = new PopUp.PopupData();
            var historyMapArray = BuildHistoryMap(true);
            var index = popupData.Add();
            popupData.Sections[index].Add($"Respec to level: {iLevel + 1}", PopUp.Colors.Effect, 1.25f);
            var histLvl = 0;
            foreach (var historyMap in historyMapArray)
            {
                if (histLvl != historyMap.Level)
                {
                    index = popupData.Add();
                }

                histLvl = historyMap.Level;
                if (historyMap.HID < 0)
                {
                    continue;
                }

                var power = Powers[historyMap.HID];
                if (DatabaseAPI.Database.Levels[historyMap.Level].Powers > 0 & historyMap.Level <= iLevel)
                {
                    if (power.Slots.Length <= 0)
                    {
                        continue;
                    }

                    var iText1 = power.Power != null
                        ? $"Level {historyMap.Level + 1}: {power.Power.DisplayName}"
                        : $"Level {historyMap.Level + 1}: [Empty]";
                    popupData.Sections[index].Add(iText1, PopUp.Colors.Text);
                    if (!longFormat)
                    {
                        continue;
                    }

                    var iText2 = RespecEnhancementLabel(power.Slots[historyMap.SID].Enhancement);

                    popupData.Sections[index].Add(iText2, PopUp.Colors.Invention, 1f, FontStyle.Regular, 1);
                }
                else if (DatabaseAPI.Database.Levels[historyMap.Level].Slots > 0 & historyMap.Level <= iLevel && historyMap.SID > -1)
                {
                    var slotSource = power.Slots[historyMap.SID].Source;
                    var str = slotSource switch
                    {
                        SlotSourceKind.Granted => $"Level {historyMap.Level + 1}: Fixed Slot To ",
                        SlotSourceKind.AutoBase => $"Level {historyMap.Level + 1}: Received Slot - ",
                        _ => $"Level {historyMap.Level + 1}: Added Slot To "
                    };
                    var iText1 = power.Power == null
                        ? $"{str}[Empty]"
                        : $"{str}{power.Power.DisplayName}";
                    popupData.Sections[index].Add(iText1, PopUp.Colors.Effect);
                    if (!longFormat)
                    {
                        continue;
                    }

                    var iText2 = RespecEnhancementLabel(power.Slots[historyMap.SID].Enhancement);

                    popupData.Sections[index].Add(iText2, PopUp.Colors.Invention, 1f, FontStyle.Regular, 1);
                }
            }

            return popupData;
        }

        internal static string RespecEnhancementLabel(I9Slot slot)
        {
            if (slot.Enh < 0 || slot.Enh >= DatabaseAPI.Database.Enhancements.Length) return "[Empty]";
            var enhancement = DatabaseAPI.Database.Enhancements[slot.Enh];
            var label = enhancement.ShortName;
            if (enhancement.TypeID == Enums.eType.SetO && enhancement.nIDSet >= 0 &&
                enhancement.nIDSet < DatabaseAPI.Database.EnhancementSets.Count)
            {
                var setName = DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].DisplayName;
                if (!label.StartsWith(setName + ":", StringComparison.OrdinalIgnoreCase)) label = setName + ": " + label;
            }
            if (enhancement.TypeID == Enums.eType.SetO)
                label += " — " + (DatabaseAPI.GetSetVariantKind(slot.Enh) switch
                {
                    SetVariantKind.Attuned => "Attuned",
                    SetVariantKind.SuperiorAttuned => "Superior Attuned",
                    SetVariantKind.Superior => "Superior",
                    _ => "Crafted"
                });
            else if (enhancement.TypeID == Enums.eType.InventO) label += " — Crafted";
            else label += $" — {slot.Grade}";
            if (DatabaseAPI.CanSetEnhancementLevel(slot.Enh)) label += $" • Level {slot.IOLevel + 1}";
            if (DatabaseAPI.CanBoostEnhancement(slot.Enh))
            {
                var boosts = BuildSalvageSummary.GetBoosters(slot);
                if (boosts > 0) label += $" • +{boosts}";
            }
            return label;
        }

        // https://stackoverflow.com/a/65888392
        // The active planner owns floating-window visibility; this path is unreachable.
        private DialogResult TopMostMessageBox(string msg, string title, MessageBoxButtons buttons = MessageBoxButtons.OK)
        {
            using var form = new Form { TopMost = true };
            var ret = MessageBox.Show(form, msg, title, buttons);
            form.Dispose();

            return ret;
        }

        public bool SetEnhRelativeLevels(Enums.eEnhRelative newVal, bool inventions = false)
        {
            var scope = inventions ? "boostable invention enhancements" : "regular and special enhancements";
            var level = (int)newVal - (int)Enums.eEnhRelative.Even;
            var counts = GetBulkEnhancementCounts();
            if (TopMostMessageBox($"Change {(inventions ? counts.Boosting : counts.Relative)} active {scope} to {level:+0;-0;0}?\r\nOther enhancement types and alternate slotting are unchanged.",
                    inventions ? "Set Invention Boosting" : "Set Regular / Special Relative Level",
                    MessageBoxButtons.YesNo) != DialogResult.Yes) return false;
            return ApplyEnhRelativeLevels(newVal, inventions);
        }

        internal bool ApplyEnhRelativeLevels(Enums.eEnhRelative newVal, bool inventions)
        {
            var changed = false;
            foreach (var power in Powers)
            foreach (var slot in power?.Slots ?? [])
            {
                var placed = slot.Enhancement;
                var id = placed.Enh;
                if (id < 0 || id >= DatabaseAPI.Database.Enhancements.Length) continue;
                if (!(inventions ? DatabaseAPI.CanBoostEnhancement(id) : DatabaseAPI.CanSetEnhancementRelativeLevel(id))) continue;
                var relative = DatabaseAPI.NormalizeEnhancementRelativeLevel(id, newVal);
                if (placed.RelativeLevel == relative) continue;
                placed.RelativeLevel = relative;
                placed.Obtained = false;
                changed = true;
            }
            return changed;
        }

        internal (int Grades, int Levels, int Relative, int Boosting) GetBulkEnhancementCounts()
        {
            var counts = (Grades: 0, Levels: 0, Relative: 0, Boosting: 0);
            foreach (var power in Powers)
            foreach (var slot in power?.Slots ?? [])
            {
                var id = slot.Enhancement.Enh;
                if (id < 0 || id >= DatabaseAPI.Database.Enhancements.Length) continue;
                if (DatabaseAPI.Database.Enhancements[id].TypeID == Enums.eType.Normal) counts.Grades++;
                if (DatabaseAPI.CanSetEnhancementLevel(id)) counts.Levels++;
                if (DatabaseAPI.CanSetEnhancementRelativeLevel(id)) counts.Relative++;
                if (DatabaseAPI.CanBoostEnhancement(id)) counts.Boosting++;
            }
            return counts;
        }

        private void CheckAndFixAllEnhancements()
        {
            var primaryAssignments = new List<(PowerEntry power, int powerIndex, int slotIndex, I9Slot slot)>();
            for (var powerIndex = 0; powerIndex < Powers.Count; powerIndex++)
            {
                var power = Powers[powerIndex];
                if (power == null)
                {
                    continue;
                }

                for (var slotIndex = 0; slotIndex < power.Slots.Length; slotIndex++)
                {
                    if (power.Power == null)
                    {
                        power.Slots[slotIndex].Enhancement = new I9Slot();
                        power.Slots[slotIndex].FlippedEnhancement = new I9Slot();
                        continue;
                    }

                    if (power.Slots[slotIndex].Enhancement.Enh > -1)
                    {
                        primaryAssignments.Add((power, powerIndex, slotIndex, (I9Slot)power.Slots[slotIndex].Enhancement.Clone()!));
                        power.Slots[slotIndex].Enhancement = new I9Slot();
                    }
                }
            }

            foreach (var assignment in primaryAssignments)
            {
                if (!DatabaseAPI.ValidateEnhancementSlot(this, assignment.powerIndex, assignment.slotIndex, assignment.slot.Enh).IsValid)
                {
                    continue;
                }

                assignment.power.Slots[assignment.slotIndex].Enhancement = assignment.slot;
                NormalizeEnhancementLevel(assignment.power.Slots[assignment.slotIndex].Enhancement);
            }

            foreach (var power in Powers.Where(p => p != null))
            {
                for (var slotIndex = 0; slotIndex < power.Slots.Length; slotIndex++)
                {
                    var slot = power.Slots[slotIndex];
                    if (power.Power == null)
                    {
                        power.Slots[slotIndex].FlippedEnhancement = new I9Slot();
                        continue;
                    }

                    if (slot.FlippedEnhancement.Enh <= -1)
                    {
                        continue;
                    }

                    if (!DatabaseAPI.ValidateEnhancementForPower(power.Power, slot.FlippedEnhancement.Enh).IsValid)
                    {
                        power.Slots[slotIndex].FlippedEnhancement = new I9Slot();
                    }
                    else
                    {
                        NormalizeEnhancementLevel(power.Slots[slotIndex].FlippedEnhancement);
                    }
                }
            }

            ValidateEnhancements();
        }

        private static void NormalizeEnhancementLevel(I9Slot slot)
        {
            if (slot.Enh <= -1)
            {
                return;
            }

            var enh = DatabaseAPI.Database.Enhancements[slot.Enh];
            if (enh.TypeID is Enums.eType.SpecialO)
            {
                slot.IOLevel = enh.GetFixedSpecialLevel(slot.IOLevel);
            }
            else
            {
                slot.IOLevel = enh.CheckAndFixIOLevel(slot.IOLevel);
            }
        }

        private void CheckAllVariableBounds()
        {
            for (var index = 0; index <= Powers.Count - 1; ++index)
                Powers[index]?.CheckVariableBounds();
        }

        public void ReconcileFixedSlots()
        {
            var policy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);

            foreach (var power in Powers.Where(power => power?.Power != null))
            {
                if (power?.Power == null)
                {
                    continue;
                }

                if (power.Slots.Length > 6)
                {
                    throw new InvalidOperationException(
                        $"Power '{power.Power.FullName}' has {power.Slots.Length} slots. Fixed-slot migration cannot exceed the six-slot power cap, and no slot or enhancement was removed.");
                }

                if (power.Slots.Length > 0)
                {
                    var automaticSlot = power.Slots[0];
                    automaticSlot.Source = SlotSourceKind.AutoBase;
                    automaticSlot.GrantedRuleId = null;
                    power.Slots[0] = automaticSlot;
                }

                var configuredGrants = policy.GetActiveGrantedSlotsForPower(power.Power.FullName, policy.MaxCharacterLevel)
                    .Select(grant => new
                    {
                        grant.RuleId,
                        Level = Math.Max(power.Level, grant.UnlockLevel - 1)
                    })
                    .OrderBy(grant => grant.Level)
                    .ToList();

                var grantedIndices = power.Slots
                    .Select((slot, index) => new { slot, index })
                    .Where(entry => entry.index > 0 && entry.slot.Source == SlotSourceKind.Granted)
                    .Select(entry => entry.index)
                    .OrderBy(index => index)
                    .ToList();

                var assignedCount = Math.Min(grantedIndices.Count, configuredGrants.Count);
                for (var grantIndex = 0; grantIndex < assignedCount; grantIndex++)
                {
                    var slot = power.Slots[grantedIndices[grantIndex]];
                    slot.Source = SlotSourceKind.Granted;
                    slot.GrantedRuleId = configuredGrants[grantIndex].RuleId;
                    slot.Level = configuredGrants[grantIndex].Level;
                    power.Slots[grantedIndices[grantIndex]] = slot;
                }

                foreach (var extraIndex in grantedIndices.Skip(configuredGrants.Count))
                {
                    var slot = power.Slots[extraIndex];
                    slot.Source = SlotSourceKind.Bought;
                    slot.GrantedRuleId = null;
                    power.Slots[extraIndex] = slot;
                }

                for (var grantIndex = assignedCount; grantIndex < configuredGrants.Count; grantIndex++)
                {
                    var grant = configuredGrants[grantIndex];
                    var candidate = power.Slots
                        .Select((slot, index) => new { slot, index })
                        .Where(entry => entry.index > 0 && entry.slot.Source == SlotSourceKind.Bought)
                        .OrderBy(entry => entry.slot.Level == grant.Level ? 0 : 1)
                        .ThenBy(entry => Math.Abs(entry.slot.Level - grant.Level))
                        .ThenBy(entry => entry.index)
                        .FirstOrDefault();
                    if (candidate != null)
                    {
                        var slot = power.Slots[candidate.index];
                        slot.Source = SlotSourceKind.Granted;
                        slot.GrantedRuleId = grant.RuleId;
                        slot.Level = grant.Level;
                        power.Slots[candidate.index] = slot;
                    }
                    else
                    {
                        if (power.AddSlot(grant.Level, SlotSourceKind.Granted, grant.RuleId) < 0)
                        {
                            throw new InvalidOperationException(
                                $"Cannot add fixed slot '{grant.RuleId}' to '{power.Power.FullName}' without exceeding the power's slot cap. No slot or enhancement was removed.");
                        }
                    }
                }

                power.InherentSlotsUsed = power.Slots.Count(slot => slot.Source == SlotSourceKind.Granted);
            }
        }

        internal void Validate()
        {
            ClearInvisibleSlots();
            RepairMutuallyExclusivePowerChoices();
            ScanAndCleanAutomaticallyGrantedPowers();
            AddAutomaticGrantedPowers();
            FillMissingSubPowers();
            ReconcileFixedSlots();
            CheckAndFixAllEnhancements();
            CheckAllVariableBounds();
        }

        private void RepairMutuallyExclusivePowerChoices()
        {
            var chosen = Powers
                .Select((entry, index) => (Entry: entry, Index: index))
                .Where(item => item.Entry is { Chosen: true, Power: not null })
                .OrderBy(item => item.Entry!.Level)
                .ThenBy(item => item.Index)
                .ToArray();
            var removed = new HashSet<int>();
            var repairs = new List<PowerChoiceRepair>();
            for (var laterIndex = 0; laterIndex < chosen.Length; laterIndex++)
            {
                var later = chosen[laterIndex];
                if (removed.Contains(later.Index))
                    continue;
                for (var earlierIndex = 0; earlierIndex < laterIndex; earlierIndex++)
                {
                    var earlier = chosen[earlierIndex];
                    if (removed.Contains(earlier.Index) ||
                        !MutuallyExclude(earlier.Entry!.Power, later.Entry!.Power))
                    {
                        continue;
                    }

                    repairs.Add(new PowerChoiceRepair(
                        earlier.Entry.Power.FullName,
                        later.Entry.Power.FullName,
                        later.Entry.Level));
                    later.Entry.Reset();
                    later.Entry.Level = -1;
                    later.Entry.Slots = [];
                    removed.Add(later.Index);
                    break;
                }
            }

            LastPowerChoiceRepairs = repairs;
        }

        private static bool MutuallyExclude(IPower left, IPower right) =>
            SameCompiledChoiceGroup(left, right) ||
            Excludes(left, right.FullName) && Excludes(right, left.FullName);

        private static bool SameCompiledChoiceGroup(IPower left, IPower right)
        {
            if (left is not Power leftPower || right is not Power rightPower ||
                string.IsNullOrWhiteSpace(leftPower.CompiledChoiceGroup))
                return false;

            return leftPower.CompiledChoiceGroup.Equals(
                rightPower.CompiledChoiceGroup, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Excludes(IPower power, string otherPowerName) =>
            power.AdvancedRequirements?.Rows.Any(row =>
                row.Negated &&
                row.Kind is AdvancedConditionKind.PowerTaken or AdvancedConditionKind.PowerRequirementGroup &&
                (row.Subject.Equals(otherPowerName, StringComparison.OrdinalIgnoreCase) ||
                 row.Value.Equals(otherPowerName, StringComparison.OrdinalIgnoreCase))) == true;

        public int GetMaxLevel()
        {
            var maxLevel = 0;
            foreach (var power in Powers)
            {
                if (power != null && power.Level > maxLevel)
                    maxLevel = power.Level;
                if (power != null)
                    maxLevel = power.Slots
                        .Where(slot => slot.Source == SlotSourceKind.Bought)
                        .Select(slot => slot.Level)
                        .Concat(new[]
                        {
                            maxLevel
                        })
                        .Max();
            }

            return maxLevel;
        }

        private void ClearInvisibleSlots()
        {
            foreach (var power in Powers) power?.ClearInvisibleSlots();
        }

        private void ScanAndCleanAutomaticallyGrantedPowers()
        {
            var flag = false;
            var currentGrantLevel = GetCurrentAutomaticGrantLevel();
            foreach (var power in Powers)
            {
                if (power?.Power == null)
                {
                    continue;
                }

                var runtimePlannerState = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
                if (runtimePlannerState.IsExcludedPower(power.Power.FullName))
                {
                    power.Tag = true;
                    flag = true;
                    continue;
                }

                var isCatalogedPlannerPower = runtimePlannerState.ContainsControl(power.Power) ||
                                              runtimePlannerState.ContainsPayload(power.Power);
                var isPackagePolicyPower = power.Power is Power
                {
                    Acquisition.HasPlannerGrantRule: true
                };
                if (power.Chosen ||
                    !isCatalogedPlannerPower && !isPackagePolicyPower &&
                    power.PowerSet.SetType != Enums.ePowerSetType.Inherent &&
                    power.PowerSet.SetType != Enums.ePowerSetType.Primary &&
                    power.PowerSet.SetType != Enums.ePowerSetType.Secondary &&
                    power.PowerSet.SetType != Enums.ePowerSetType.Pool)
                {
                    continue;
                }

                if (!IsAutomaticGrantedPowerCandidate(power.PowerSet, power.Power) ||
                    power.Power.Level > currentGrantLevel + 1 || !MeetsAutomaticGrantRequirement(power.PowerSet, power.Power, currentGrantLevel) ||
                    !ShouldIncludeAutomaticGrantedPower(power.PowerSet, power.Power) ||
                    ShouldDelayHiddenSetGrantUntilPrimaryOrSecondaryPowerTaken(power.PowerSet, power.Power))
                {
                    power.Tag = true;
                    flag = true;
                }

                if (power.Power.Level > power.Level + 1)
                {
                    power.Level = power.Power.Level - 1;
                }
            }

            if (!flag)
            {
                return;
            }

            for (var powerIdx = 0; powerIdx < Powers.Count; powerIdx++)
            {
                if (Powers[powerIdx] == null)
                {
                    continue;
                }

                if (Powers[powerIdx].Tag)
                {
                    Powers[powerIdx].Reset();
                    if (Powers[powerIdx].Chosen)
                    {
                        continue;
                    }

                    Powers[powerIdx].Level = -1;
                    Powers[powerIdx].Slots = Array.Empty<SlotEntry>();
                }
            }
        }

        public bool MeetsRequirement(IPower? power, int nLevel, int skipIdx = -1)
        {
            return AdvancedConditionEvaluator.EvaluatePowerRequirements(
                power,
                nLevel,
                skipIdx,
                this);
        }

        internal bool MeetsActivationRequirement(
            IPower? power,
            int nLevel,
            BuildConditionSnapshot? snapshot = null,
            int skipIdx = -1)
        {
            if (nLevel < 0 || power == null)
            {
                return false;
            }

            return AdvancedConditionEvaluator.EvaluatePowerRequirements(
                power,
                nLevel,
                skipIdx,
                this,
                snapshot,
                includeSourceModes: true);
        }

        public int FindInToonHistory(int nIDPower)
        {
            for (var powerIdx = 0; powerIdx <= Powers.Count - 1; ++powerIdx)
            {
                if (Powers[powerIdx]?.Power != null && Powers[powerIdx]?.Power?.PowerIndex == nIDPower)
                {
                    return powerIdx;
                }
            }

            return -1;
        }

        public bool PowerUsed(IPower? power)
        {
            return FindInToonHistory(power.PowerIndex) > -1;
        }

        public bool OwnsPowerByFullName(string? powerFullName)
        {
            if (string.IsNullOrWhiteSpace(powerFullName))
            {
                return false;
            }

            var resolvedPower = DatabaseAPI.GetPowerByFullName(powerFullName);
            if (resolvedPower != null && PowerUsed(resolvedPower))
            {
                return true;
            }

            return SetBonusPowers.Any(power =>
                string.Equals(power.FullName, powerFullName, StringComparison.OrdinalIgnoreCase));
        }

        public int CountOwnedPowersByFullNamePrefix(string? powerNamePrefix)
        {
            var prefix = (powerNamePrefix ?? string.Empty).Trim().Trim('.');
            if (string.IsNullOrWhiteSpace(prefix))
            {
                return 0;
            }

            var ownedFullNames = Powers
                .Where(entry => entry?.Power != null)
                .Select(entry => entry!.Power!.FullName)
                .Concat(SetBonusPowers.Select(power => power.FullName))
                .Where(fullName => !string.IsNullOrWhiteSpace(fullName))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            return ownedFullNames.Count(fullName =>
                fullName.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                fullName.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase));
        }

        public bool PowerActive(IPower power)
        {
            for (var powerIdx = 0; powerIdx <= Powers.Count - 1; ++powerIdx)
            {
                if (Powers[powerIdx] != null && Powers[powerIdx].Power != null && Powers[powerIdx].Power.PowerIndex == power.PowerIndex)
                {
                    return Powers[powerIdx].Active;
                }
            }
            return false;
        }

        private void AddAutomaticGrantedPowers()
        {
            var currentGrantLevel = GetCurrentAutomaticGrantLevel();
            var runtimePlannerState = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            var powersetList = new List<IPowerset?>();
            powersetList.AddRange(Powersets);
            foreach (var powerset in DatabaseAPI.Database.Powersets)
            {
                if ((powerset.SetType == Enums.ePowerSetType.Inherent ||
                     HasPowersetGrantedStatePowers(powerset) ||
                     HasPackageAutoGrantedPowers(powerset) ||
                     runtimePlannerState.HasAutoGrantedPowers(powerset)) &&
                    !powersetList.Contains(powerset))
                {
                    powersetList.Add(powerset);
                }
            }

            // Server-issued prerequisites can grant another Inherent. Add owning-set
            // grants first, then their exact dependent powers, independent of source order.
            for (var grantPass = 0; grantPass < 2; grantPass++)
            foreach (var powerset in powersetList)
            {
                if (powerset == null)
                {
                    continue;
                }

                foreach (var power in powerset.Powers)
                {
                    var val2 = 0;
                    if ((power is Power { Acquisition.PlannerAutoGrantPolicy: ImportedAutoGrantPolicy.AfterRequiredPower }) !=
                        (grantPass == 1))
                        continue;
                    if (!IsAutomaticGrantedPowerCandidate(powerset, power) ||
                        power.Level > currentGrantLevel + 1 || PowerUsed(power) ||
                        !ShouldIncludeAutomaticGrantedPower(powerset, power) ||
                        ShouldDelayHiddenSetGrantUntilPrimaryOrSecondaryPowerTaken(powerset, power) ||
                        !MeetsAutomaticGrantRequirement(powerset, power, currentGrantLevel) ||
                        power.InherentType == Enums.eGridType.Prestige &&
                        power is not Power { Acquisition.HasPlannerGrantRule: true })
                    {
                        continue;
                    }

                    var anchorPowerName = power.AdvancedRequirements?.GetFirstPositiveReferencedPower();
                    if (!string.IsNullOrWhiteSpace(anchorPowerName))
                    {
                        var anchorPower = DatabaseAPI.GetPowerByFullName(anchorPowerName);
                        if (anchorPower != null)
                        {
                            var inToonHistory = FindInToonHistory(anchorPower.PowerIndex);
                            if (inToonHistory > -1)
                            {
                                val2 = Powers[inToonHistory].Level;
                            }
                        }
                    }

                    AddPower(power, Math.Max(power.Level - 1, val2));
                }
            }
        }

        private int GetCurrentAutomaticGrantLevel()
        {
            return MidsContext.Config.BuildMode == Enums.dmModes.LevelUp
                ? Level
                : GetEffectiveStaticBuildLevel();
        }

        private bool MeetsAutomaticGrantRequirement(IPowerset powerset, IPower power, int level)
        {
            var session = DatabaseSessionManager.Instance.Current;
            if (power is Power { Acquisition.ServerAutoIssue: true } &&
                session.Provider != MidsReborn.Data.ProviderId.Unknown)
            {
                // Package projections decide where a server-issued power is shown; they do
                // not erase its ownership prerequisites. Archetype restrictions always gate
                // the grant. Other requirements on the universal Inherent set are commonly
                // effect/legacy gates (for example inherent Fitness replacement checks), so
                // only non-Inherent auto-issued powers use the complete source requirement.
                if (power.AdvancedRequirements?.AllowsClass(Archetype?.ClassName) == false)
                {
                    return false;
                }

                if (powerset.SetType == Enums.ePowerSetType.Inherent)
                {
                    return true;
                }
            }

            // Hidden planner payloads must remain materialized while their owning mechanic is
            // available. Their advanced requirements are activation gates (stance + stack level),
            // not ownership gates; evaluating them here creates a circular dependency in which
            // the payload cannot become active because it was never added to the build.
            return DatabaseSessionManager.Instance.Current.RuntimePlannerState.ContainsPayload(power) ||
                   MeetsRequirement(power, level);
        }

        private bool ShouldDelayHiddenSetGrantUntilPrimaryOrSecondaryPowerTaken(IPowerset powerset, IPower power)
        {
            if (power is Power importedPower &&
                (importedPower.Acquisition.ServerAutoIssue.HasValue ||
                 DatabaseSessionManager.Instance.Current.Provider != MidsReborn.Data.ProviderId.Unknown))
            {
                if (importedPower.Acquisition.ServerAutoIssue != true ||
                    powerset.SetType is not (Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary))
                {
                    return false;
                }

                return !Powers.Any(entry =>
                    entry is { Chosen: true, Power: not null } &&
                    entry.NIDPowerset == powerset.nID);
            }

            if (!power.HiddenPower || !power.IncludeFlag ||
                powerset.SetType is not (Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary))
            {
                return false;
            }

            var primarySetId = Powersets[0]?.nID ?? -1;
            var secondarySetId = Powersets[1]?.nID ?? -1;
            if (powerset.nID != primarySetId && powerset.nID != secondarySetId)
            {
                return false;
            }

            return !Powers.Any(entry =>
                entry is { Chosen: true, Power: not null } &&
                (entry.NIDPowerset == primarySetId || entry.NIDPowerset == secondarySetId));
        }

        private static bool IsAutomaticGrantedPowerCandidate(IPowerset? powerset, IPower power)
        {
            if (DatabaseSessionManager.Instance.Current.RuntimePlannerState.IsExcludedPower(power.FullName))
            {
                return false;
            }

            var runtimePlannerState = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            if (runtimePlannerState.ContainsControl(power) || runtimePlannerState.ContainsPayload(power))
            {
                // Planner-state declarations are themselves the package's build-presentation
                // contract; ordinary projection records are not required for these controls.
                return true;
            }

            if (power is Power { Acquisition.HasPlannerGrantRule: true })
            {
                var session = DatabaseSessionManager.Instance.Current;
                return session.Provider != MidsReborn.Data.ProviderId.Unknown &&
                       session.RuntimeProjections.HasProjection(power);
            }

            if (IsPowersetGrantedStatePower(power))
            {
                var session = DatabaseSessionManager.Instance.Current;
                if (session.Provider == MidsReborn.Data.ProviderId.Unknown ||
                    session.RuntimeProjections.HasProjection(power) ||
                    session.RuntimePlannerState.ContainsPayload(power))
                {
                    return true;
                }

                return false;
            }

            if (power is Power importedPower &&
                (importedPower.Acquisition.ServerAutoIssue.HasValue ||
                 DatabaseSessionManager.Instance.Current.Provider != MidsReborn.Data.ProviderId.Unknown))
            {
                if (importedPower.Acquisition.ServerAutoIssue != true)
                {
                    return false;
                }

                // In provider packages, auto_issue is server ownership metadata;
                // it is not planner-presentation authority. Internal state powers
                // are often auto-issued but must not become visible build entries.
                // A package projection is the explicit contract that the power
                // belongs in a Mids build. Preserve the transitional MHD behavior
                // only when no provider package session is active.
                return DatabaseSessionManager.Instance.Current.Provider == MidsReborn.Data.ProviderId.Unknown ||
                       DatabaseSessionManager.Instance.Current.RuntimeProjections.HasProjection(power);
            }

            return powerset != null &&
                   power.IncludeFlag &&
                   (powerset.SetType == Enums.ePowerSetType.Inherent || power.HiddenPower);
        }

        private static bool HasPowersetGrantedStatePowers(IPowerset powerset)
        {
            return powerset.Powers.Any(IsPowersetGrantedStatePower);
        }

        private static bool HasPackageAutoGrantedPowers(IPowerset powerset)
        {
            return powerset.Powers.Any(power => power is Power
            {
                Acquisition.HasPlannerGrantRule: true
            });
        }

        private static bool IsPowersetGrantedStatePower(IPower? power)
        {
            return power is { HiddenPower: true, IncludeFlag: true, InherentType: Enums.eGridType.Powerset } &&
                   power.FullName.StartsWith("Temporary_Powers.Temporary_Powers.", StringComparison.OrdinalIgnoreCase);
        }

        private bool ShouldIncludeAutomaticGrantedPower(IPowerset powerset, IPower power)
        {
            if (power is Power { Acquisition.PlannerAutoGrantPolicy: ImportedAutoGrantPolicy.AfterRequiredPowersetChoice } setGrant)
            {
                return Powersets.Any(selected => selected != null &&
                    !string.IsNullOrWhiteSpace(selected.FullName) &&
                    setGrant.Acquisition.PlannerAutoGrantRequirementKeys.Contains(
                        new MidsReborn.Data.DataKey("powerset", selected.FullName).Value,
                        MidsReborn.Data.DataKeyComparer.Instance));
            }

            if (power is Power { Acquisition.PlannerAutoGrantPolicy: ImportedAutoGrantPolicy.AfterRequiredPower } powerGrant)
            {
                return Powers.Any(entry => entry is
                    { Power: Power { Acquisition.PlannerAutoGrantPolicy: ImportedAutoGrantPolicy.AfterRequiredPowersetChoice } parent } &&
                    powerGrant.Acquisition.PlannerAutoGrantRequirementKeys.Contains(
                        parent.StableKey,
                        MidsReborn.Data.DataKeyComparer.Instance) &&
                    ShouldIncludeAutomaticGrantedPower(entry.PowerSet, parent));
            }

            if (power is Power { Acquisition.PlannerAutoGrantPolicy: ImportedAutoGrantPolicy.Always })
            {
                return true;
            }

            if (power is Power { Acquisition.PlannerAutoGrantPolicy: ImportedAutoGrantPolicy.AfterAnyPrimaryChoice })
            {
                var primarySetId = Powersets[0]?.nID ?? -1;
                return Powers.Any(entry =>
                    entry is { Chosen: true, Power: not null } &&
                    entry.NIDPowerset == primarySetId);
            }

            var runtimePlannerState = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            if (runtimePlannerState.ContainsControl(power) || runtimePlannerState.ContainsPayload(power))
            {
                return runtimePlannerState.ShouldAutoGrantPower(this, power);
            }

            if (IsPowersetGrantedStatePower(power))
            {
                return ShouldIncludePowersetGrantedStatePower(power);
            }

            return powerset.SetType == Enums.ePowerSetType.Inherent ||
                   Powersets.Any(characterPowerset =>
                       characterPowerset != null && characterPowerset.nID == powerset.nID);
        }

        private bool ShouldIncludePowersetGrantedStatePower(IPower power)
        {
            if (!IsPowersetGrantedStatePower(power))
            {
                return true;
            }

            var statePowerName = NormalizePowersetStateName(power.PowerName);
            if (string.IsNullOrEmpty(statePowerName))
            {
                return false;
            }

            return Powersets
                .Where(powerset => powerset != null)
                .Any(powerset =>
                {
                    var setName = NormalizePowersetStateName(powerset!.SetName);
                    return !string.IsNullOrEmpty(setName) &&
                           statePowerName.StartsWith(setName, StringComparison.OrdinalIgnoreCase);
                });
        }

        private static string NormalizePowersetStateName(string value)
        {
            return Regex.Replace(value ?? string.Empty, "[^A-Za-z0-9]", string.Empty).ToLowerInvariant();
        }

        public bool EnhancementTest(int iSlotID, int hIdx, int iEnh, bool silent = false)
        {
            if (iEnh < 0 || iSlotID < 0 || hIdx < 0 || hIdx >= Powers.Count)
            {
                return false;
            }

            var result = DatabaseAPI.ValidateEnhancementSlot(this, hIdx, iSlotID, iEnh);
            if (result.IsValid)
            {
                return true;
            }

            if (!silent)
            {
                ShowEnhancementValidationMessage(iEnh, result);
            }

            return false;
        }

        private static void ShowEnhancementValidationMessage(int enhancementId, SlottingValidationResult result)
        {
            if (enhancementId < 0 || enhancementId >= DatabaseAPI.Database.Enhancements.Length)
            {
                return;
            }

            var enhancement = DatabaseAPI.Database.Enhancements[enhancementId];
            switch (result.Reason)
            {
                case SlottingValidationReason.UniqueConflict:
                    using (var msgBox = new MessageBoxEx(
                               $@"{enhancement.LongName} is a unique enhancement. You can only slot one of these across your entire build.",
                               MessageBoxEx.MessageBoxExButtons.Ok,
                               MessageBoxEx.MessageBoxExIcon.Warning))
                    {
                        msgBox.ShowDialog();
                    }

                    break;

                case SlottingValidationReason.MutexConflict:
                    if (result.ConflictingEnhancementId < 0 ||
                        result.ConflictingEnhancementId >= DatabaseAPI.Database.Enhancements.Length)
                    {
                        return;
                    }

                    var conflictingEnhancement = DatabaseAPI.Database.Enhancements[result.ConflictingEnhancementId];
                    var conflictType = enhancement.MutExID == Enums.eEnhMutex.Stealth ||
                                       conflictingEnhancement.MutExID == Enums.eEnhMutex.Stealth
                        ? 1
                        : 0;
                    MessageBox.Show(
                        conflictType == 0
                            ? @$"{enhancement.LongName} is mutually exclusive with {conflictingEnhancement.LongName}. You can only slot one type of this enhancement across your entire build."
                            : @$"{enhancement.LongName} is mutually exclusive with {conflictingEnhancement.LongName}. You can only slot one stealth proc across your entire build.",
                        @"Unable To Slot Enhancement");
                    break;

                case SlottingValidationReason.DuplicateSetPiece:
                    MessageBox.Show(@$"{enhancement.LongName} is already slotted in this power. You can only slot one of each enhancement from the set in a given power.", @"Unable To Slot Enhancement");
                    break;
            }
        }

        /// <summary>
        /// Builds a power containing active special enhancement effects from the source power
        /// </summary>
        /// <param name="pName">Source power (full name) from current build</param>
        /// <returns>Power with active set bonuses effects attached. Flattens effects list returned from <see cref="PowerActiveSpecialSetBonuses"/></returns>
        public Power BuildVirtualSetBonusesPower(string pName)
        {
            var power = new Power
            {
                StaticIndex = -1,
                Effects = PowerActiveSpecialSetBonuses(pName).SelectMany(e => e.Effects).ToArray()
            };

            return power;
        }

        /// <summary>
        /// Builds a list of powers from active special effects on the source power
        /// </summary>
        /// <param name="pName">Source power (full name) from current build</param>
        /// <returns>List of powers matching the active special enhancement effects</returns>
        public List<IPower> PowerActiveSpecialSetBonuses(string pName)
        {
            var pe = Powers
                .DefaultIfEmpty(null)
                .FirstOrDefault(e => e.Power != null && e.Power.FullName == pName);

            var seenPieces = new HashSet<(int SetId, int PieceIndex)>();
            var activeSetBonuses = pe == null
                ? new List<IPower>()
                : pe.Slots
                    .Select(slot => slot.Enhancement.Enh)
                    .Where(enhancementId =>
                        DatabaseAPI.TryGetSetPieceIndexForEnhancement(enhancementId, out var setId, out var pieceIndex) &&
                        seenPieces.Add((setId, pieceIndex)))
                    .SelectMany(enhancementId =>
                    {
                        var setId = DatabaseAPI.Database.Enhancements[enhancementId].nIDSet;
                        var pieceIndex = DatabaseAPI.TryGetSetPieceIndexForEnhancement(enhancementId, out _, out var resolvedPieceIndex)
                            ? resolvedPieceIndex
                            : -1;
                        var rawMemberPosition = DatabaseAPI.GetSpecialRawMemberPositionForSetPiece(setId, pieceIndex);
                        return rawMemberPosition < 0
                            ? Enumerable.Empty<IPower>()
                            : DatabaseAPI.Database.EnhancementSets[setId].SpecialBonus[rawMemberPosition].Index
                                .Select(powerIndex => DatabaseAPI.Database.Power[powerIndex]?.Clone())
                                .OfType<IPower>();
                    })
                    .ToList();

            // Mark all effects as from enhancement
            foreach (var s in activeSetBonuses)
            {
                foreach (var fx in s.Effects)
                {
                    fx.isEnhancementEffect = true;
                }
            }

            return activeSetBonuses;
        }

        public void GenerateSetBonusData()
        {
            SetBonuses.Clear();
            var combatLevel = BuildEvaluationScope.Current?.MathLevel + 1 ??
                              Math.Min(Level + 1, MidsContext.Config.ForceLevel);
            var isPvp = BuildEvaluationScope.Current?.IsPvp ?? MidsContext.Config.Inc.DisablePvE;
            for (var index1 = 0; index1 < Powers.Count; ++index1)
            {
                var i9SetData = new I9SetData
                {
                    PowerIndex = index1
                };
                if (Powers[index1] != null && Powers[index1].Level < combatLevel)
                {
                    for (var index2 = 0; index2 < Powers[index1].SlotCount; ++index2)
                    {
                        i9SetData.Add(ref Powers[index1].Slots[index2].Enhancement);

                    }
                }

                i9SetData.BuildEffects(isPvp ? Enums.ePvX.PvP : Enums.ePvX.PvE);
                if (!i9SetData.Empty)
                {
                    SetBonuses.Add(i9SetData);
                }
            }

            _setBonusVirtualPower = null;
            _setBonusVirtualPowersByRecipient.Clear();
            _setBonusPowers = new List<IPower>();
        }

        /*private IPower GetSetBonusVirtualPower()
        {
            IPower power1 = new Power();
            if (MidsContext.Config.I9.IgnoreSetBonusFX)
            {
                return power1;
            }

            var nidPowers = DatabaseAPI.NidPowers("set_bonus");
            // Initialize setCount with 0's using LINQ, more concise.
            var setCount = new int[nidPowers.Length];

            var skipEffects = false;
            var effectList = new List<IEffect>();

            foreach (var setBonus in SetBonuses)
            {
                foreach (var setInfo in setBonus.SetInfo)
                {
                    foreach (var power in setInfo.Powers.Where(x => x > -1))
                    {
                        if (power >= setCount.Length)
                        {
                            throw new IndexOutOfRangeException("Power index exceeds setCount bounds.");
                        }

                        ++setCount[power];

                        // Refactor the bitwise comparison to method call or direct comparison
                        var powerInfo = DatabaseAPI.Database.Power[power];
                        if (powerInfo != null && ShouldSkipEffects(powerInfo))
                        {
                            continue;
                        }

                        if (setCount[power] < 6)
                        {
                            if (powerInfo != null)
                            {
                                effectList.AddRange(powerInfo.Effects.Select(t => (IEffect)t.Clone()));
                            }
                        }
                    }
                }
            }

            power1.Effects = effectList.ToArray();
            return power1;
        }*/

        public IPower GetSetBonusVirtualPower(PlannerBuildRecipientContext recipient)
        {
            var cacheKey = CreateRecipientCacheKey(recipient);
            if (_setBonusVirtualPowersByRecipient.TryGetValue(cacheKey, out var cachedPower))
            {
                return cachedPower;
            }

            var createdPower = CreateSetBonusVirtualPower(recipient);
            _setBonusVirtualPowersByRecipient[cacheKey] = createdPower;
            return createdPower;
        }

        private IPower CreateSetBonusVirtualPower(PlannerBuildRecipientContext recipient)
        {
            var virtualPower = new Power();
            if (MidsContext.Config.I9.IgnoreSetBonusFX)
                return virtualPower;

            virtualPower.FullName = "Mids.SetBonus.Virtual";
            virtualPower.DisplayName = "Set Bonus Effects";

            var setBonusNids = DatabaseAPI.NidPowers("set_bonus");
            if (setBonusNids == null || setBonusNids.Length == 0)
                return virtualPower;

            var nidToIndex = BuildNidIndexMap(setBonusNids);
            var seenCounts = new int[setBonusNids.Length]; // kept for diagnostics; not used for capping
            var effects = new List<IEffect>(128);

            foreach (var setBonus in SetBonuses)
            {
                if (setBonus?.SetInfo == null) continue;

                foreach (var setInfo in setBonus.SetInfo)
                {
                    if (setInfo.Powers.Length == 0) continue;

                    foreach (var nid in setInfo.Powers)
                    {
                        if (nid < 0) continue; // skip placeholders

                        // Only count powers that are actually in the set_bonus class
                        if (!nidToIndex.TryGetValue(nid, out var idx))
                            continue;

                        seenCounts[idx]++;

                        var dbPower = DatabaseAPI.Database.Power[nid];
                        if (dbPower == null) continue;

                        var routedPower = OmniPowerRouting.CreatePlannerPower(dbPower, recipient);
                        if (routedPower == null)
                        {
                            continue;
                        }

                        // No stacking cap here. We'll enforce the Law of Fives upon assignment to the container.
                        var src = routedPower.Effects;
                        if (src == null || src.Length == 0) continue;

                        for (int i = 0; i < src.Length; i++)
                        {
                            var fx = src[i];
                            if (fx == null) continue;
                            effects.Add((IEffect)fx.Clone());
                        }
                    }
                }
            }

            virtualPower.Effects = effects.ToArray();
            return virtualPower;
        }

        public List<IPower> GetSetBonusPowers(PlannerBuildRecipientContext recipient)
        {
            var powerList = new List<IPower>();
            if (MidsContext.Config == null || MidsContext.Config.I9.IgnoreSetBonusFX)
            {
                return powerList;
            }

            var setBonusNids = DatabaseAPI.NidPowers("set_bonus");
            if (setBonusNids == null || setBonusNids.Length == 0)
            {
                return powerList;
            }

            // SetInfo.Powers stores database power NIDs, not zero-based indexes into the set_bonus list.
            var nidToIndex = BuildNidIndexMap(setBonusNids);
            var setCount = new int[setBonusNids.Length];

            foreach (var setBonus in SetBonuses)
            {
                if (setBonus?.SetInfo == null) continue;

                foreach (var info in setBonus.SetInfo)
                {
                    if (info.Powers.Length == 0) continue;

                    foreach (var powerNid in info.Powers)
                    {
                        if (powerNid < 0)
                        {
                            continue;
                        }

                        if (!nidToIndex.TryGetValue(powerNid, out var powerIndex))
                        {
                            continue;
                        }

                        ++setCount[powerIndex];

                        if (setCount[powerIndex] >= 6) continue;

                        var power = DatabaseAPI.Database.Power[powerNid];
                        if (power == null)
                        {
                            continue;
                        }

                          var routedPower = OmniPowerRouting.CreatePlannerPower(power, recipient);
                          if (routedPower != null)
                          {
                              powerList.Add(routedPower);
                          }
                      }
                }
            }

            return powerList;
        }

        private static Dictionary<int, int> BuildNidIndexMap(int[] nids)
        {
            var map = new Dictionary<int, int>(nids.Length);
            for (int i = 0; i < nids.Length; i++)
                map[nids[i]] = i;
            return map;
        }

        private static bool ShouldSkipEffects(IPower p)
        {
            // Keep Self/All; skip truly pet-only bonuses.
            var self = Enums.eEntity.Caster;
            var pet = Enums.eEntity.MyPet;

            bool affectsSelf = p.Target.HasFlag(self) || p.EntitiesAffected.HasFlag(self);
            bool affectsPets = p.Target.HasFlag(pet) || p.EntitiesAffected.HasFlag(pet);

            return affectsPets && !affectsSelf;
        }

        public IReadOnlyList<RealPetActorRosterItem> GetRealPetActorRoster()
        {
            var roster = new Dictionary<string, RealPetActorRosterItem>(StringComparer.OrdinalIgnoreCase);

            for (var historyIndex = 0; historyIndex < Powers.Count; historyIndex++)
            {
                var powerEntry = Powers[historyIndex];
                if (powerEntry?.Power == null || powerEntry.NIDPower < 0)
                {
                    continue;
                }

                foreach (var effect in powerEntry.Power.Effects.Where(effect =>
                             effect.EffectType == Enums.eEffectType.EntCreate &&
                             effect.Probability > 0))
                {
                    var summonIndex = effect.nSummon > -1
                        ? effect.nSummon
                        : DatabaseAPI.NidFromUidEntity(effect.Summon);
                    if (summonIndex < 0 || summonIndex >= DatabaseAPI.Database.Entities.Length)
                    {
                        continue;
                    }

                    var entity = DatabaseAPI.Database.Entities[summonIndex];
                    if (entity == null || !entity.IsRealPet)
                    {
                        continue;
                    }

                    var rosterKey = $"{entity.UID}|{historyIndex}";
                    if (roster.TryGetValue(rosterKey, out var existingItem))
                    {
                        existingItem.Count++;
                        continue;
                    }

                    roster[rosterKey] = new RealPetActorRosterItem
                    {
                        EntityUid = entity.UID,
                        EntityDisplayName = entity.DisplayName,
                        EntityClassName = entity.ClassName,
                        SourceHistoryIndex = historyIndex,
                        SourcePowerFullName = powerEntry.Power.FullName,
                        SourcePowerDisplayName = powerEntry.Power.DisplayName,
                        Count = 1
                    };
                }
            }

            return roster.Values
                .OrderBy(item => item.SourceHistoryIndex)
                .ThenBy(item => item.EntityDisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string CreateRecipientCacheKey(PlannerBuildRecipientContext recipient)
        {
            return recipient.Kind switch
            {
                PlannerBuildRecipientKind.Player => "player",
                _ => $"{recipient.Kind}:{recipient.Entity?.UID}:{recipient.ActorSourceHistoryIndex}"
            };
        }

        public List<IEffect> GetCumulativeSetBonuses()
        {
            var bonusVirtualPower = SetBonusVirtualPower;
            var fxList = new List<IEffect>();
            if (bonusVirtualPower == null) return fxList;
            foreach (var effIdx in bonusVirtualPower.Effects)
            {
                if (effIdx.EffectType == Enums.eEffectType.None && string.IsNullOrEmpty(effIdx.Special))
                {
                    continue;
                }

                var index2 = FindMatchingEffectIndex(fxList.ToArray(), effIdx);
                if (index2 < 0)
                {
                    var fx = (IEffect)effIdx.Clone();
                    fx.Math_Mag = effIdx.Mag;
                    fxList = fxList.Append(fx).ToList();
                }
                else
                {
                    fxList[index2].Math_Mag += effIdx.Mag;
                }
            }

            return fxList;
        }


        private static int FindMatchingEffectIndex(IReadOnlyList<IEffect> fxList, IEffect testFx)
        {
            var index = fxList
                .Select((effect, idx) => new { effect, idx })
                .FirstOrDefault(item =>
                    IsEffectMatch(item.effect, testFx) &&
                    IsSpecialMatch(item.effect, testFx) ||
                    IsFallbackMatch(item.effect, testFx)
                )?.idx;

            return index ?? -1;
        }

        private static bool IsEffectMatch(IEffect effect, IEffect testFx)
        {
            var isSameType = effect.EffectType == testFx.EffectType;
            var hasValidMagnitude = effect.Mag > 0 == testFx.Mag > 0 || effect.Mag < 0 == testFx.Mag < 0;
            var isWithinThreshold = Math.Abs(effect.Mag - (testFx.Mag > 0 ? 1 : 0)) < 0.001;

            return isSameType && (hasValidMagnitude || isWithinThreshold);
        }

        private static bool IsSpecialMatch(IEffect effect, IEffect testFx)
        {
            return effect.EffectType switch
            {
                Enums.eEffectType.Mez or Enums.eEffectType.MezProtect or Enums.eEffectType.MezResist when effect.MezType == testFx.MezType => true,
                Enums.eEffectType.Damage or Enums.eEffectType.Defense or Enums.eEffectType.Resistance or Enums.eEffectType.DamageBuff when effect.DamageType == testFx.DamageType => true,
                Enums.eEffectType.Enhancement when effect.ETModifies == testFx.ETModifies && effect.DamageType == testFx.DamageType && effect.MezType == testFx.MezType => true,
                Enums.eEffectType.ResEffect when effect.ETModifies == testFx.ETModifies => true,
                Enums.eEffectType.None when testFx.Special == effect.Special && testFx.Special.IndexOf("DEBT", StringComparison.OrdinalIgnoreCase) > -1 => true,
                _ => false
            };
        }

        private static bool IsFallbackMatch(IEffect effect, IEffect testFx)
        {
            return effect.EffectType == testFx.EffectType && !new[]
            {
                Enums.eEffectType.Mez,
                Enums.eEffectType.MezProtect,
                Enums.eEffectType.MezResist,
                Enums.eEffectType.Damage,
                Enums.eEffectType.Defense,
                Enums.eEffectType.Resistance,
                Enums.eEffectType.DamageBuff,
                Enums.eEffectType.Enhancement,
                Enums.eEffectType.ResEffect
            }.Contains(testFx.EffectType);
        }


        public Enums.eMutex MutexV2(int hIdx, bool silent = false, bool doDetoggle = false)
        {
            Enums.eMutex eMutex;
            if (hIdx < 0 || hIdx > Powers.Count || Powers[hIdx].Power == null)
            {
                eMutex = Enums.eMutex.NoGroup;
            }
            else
            {
                var power1 = Powers[hIdx].Power;
                if (power1.MutexIgnore)
                {
                    eMutex = Enums.eMutex.NoGroup;
                }
                else
                {
                    var powerEntryList = new List<PowerEntry?>();
                    var mutexAuto = false;
                    var index1 = -1;
                    for (var index2 = 0; index2 < DatabaseAPI.Database.MutexList.Length; index2++)
                    {
                        if (!string.Equals(DatabaseAPI.Database.MutexList[index2], "KHELDIAN_GROUP",
                            StringComparison.OrdinalIgnoreCase))
                            continue;
                        index1 = index2;
                        break;
                    }

                    var flag2 = power1.HasMutexID(index1);
                    var isKheldianShapeshift = new List<string>
                    {
                        "Peacebringer_Offensive.Luminous_Blast.Bright_Nova",
                        "Peacebringer_Defensive.Luminous_Aura.White_Dwarf",
                        "Warshade_Offensive.Umbral_Blast.Dark_Nova",
                        "Warshade_Defensive.Umbral_Aura.Black_Dwarf"
                    }.Contains(power1.FullName);
                    foreach (var power2 in Powers)
                    {
                        if (power2.Power == null || power2.Power.PowerIndex == power1.PowerIndex) continue;
                        var power3 = power2.Power;
                        if (!power2.StatInclude || power3.MutexIgnore) continue;

                        if (isKheldianShapeshift & (power2.Power.FullName.StartsWith("Temporary_Powers.Accolades.") | power2.Power.FullName.StartsWith("Incarnate.")))
                        {
                            continue;
                        }

                        if (flag2 || (power3.PowerType != Enums.ePowerType.Click || power3.PowerName == "Light_Form") && power3.HasMutexID(index1))
                        {
                            powerEntryList.Add(power2);
                            if (power3.MutexAuto)
                            {
                                mutexAuto = true;
                            }
                        }
                        else
                        {
                            foreach (var num1 in power1.NGroupMembership)
                            {
                                foreach (var num2 in power3.NGroupMembership)
                                {
                                    if (num1 != num2) continue;
                                    powerEntryList.Add(power2);
                                    if (power3.MutexAuto) mutexAuto = true;
                                }
                            }
                        }
                    }

                    if (power1.MutexAuto)
                    {
                        doDetoggle = true;
                        silent = true;
                    }

                    if (doDetoggle && power1.MutexAuto)
                    {
                        foreach (var powerEntry in powerEntryList)
                        {
                            powerEntry.StatInclude = false;
                        }

                        eMutex = Enums.eMutex.NoConflict;
                    }
                    else
                    {
                        if (doDetoggle && mutexAuto && Powers[hIdx].StatInclude)
                        {
                            Powers[hIdx].StatInclude = false;
                        }

                        if (!silent && powerEntryList.Count > 0)
                        {
                            var str1 = $"{power1.DisplayName} is mutually exclusive and can't be used at the same time as the following powers:\n{string.Join(", ", powerEntryList.Select(e => e.Power.DisplayName).ToArray())}";
                            MessageBox.Show(
                                !doDetoggle || !power1.MutexAuto || !Powers[hIdx].StatInclude
                                    ? str1 + "\n\nYou should turn off the powers listed before turning this one on."
                                    : str1 + "\n\nThe listed powers have been turned off.", @"Power Conflict");
                        }

                        eMutex = powerEntryList.Count > 0
                            ? !power1.MutexAuto
                                ? !mutexAuto ? Enums.eMutex.MutexFound : Enums.eMutex.DetoggleSlave
                                : Enums.eMutex.DetoggleMaster
                            : Enums.eMutex.NoConflict;
                    }
                }
            }

            return eMutex;
        }

        public void FullMutexCheck()
        {
            for (var hIdx = Powers.Count - 1; hIdx >= 0; hIdx += -1) MutexV2(hIdx, true, true);
        }

        public Dictionary<FXIdentifierKey, List<FXSourceData>> GetEffectSources()
        {
            var ret = new Dictionary<FXIdentifierKey, List<FXSourceData>>();

            foreach (var s in SetBonuses)
            {
                for (var i = 0; i < s.SetInfo.Length; i++)
                {
                    if (s.SetInfo[i].Powers.Length <= 0) continue;

                    var enhancementSet = DatabaseAPI.Database.EnhancementSets[s.SetInfo[i].SetIDX];
                    var sourcePower = DatabaseAPI.Database
                        .Powersets[Powers[s.PowerIndex].NIDPowerset]
                        .Powers[Powers[s.PowerIndex].IDXPower];
                    var powerName = sourcePower.DisplayName;

                    for (var j = 0; j < enhancementSet.Bonus.Length; j++)
                    {
                        var pvMode = enhancementSet.GetEffectiveBonusPvMode(j, false);
                        if (!((s.SetInfo[i].SlottedCount >= enhancementSet.Bonus[j].Slotted) &
                              enhancementSet.BonusAppliesInContext(j, false, MidsContext.Config.Inc.DisablePvE)))
                            continue;

                        var setEffectsData = enhancementSet.GetEffectDetailedData2(j, false);
                        var setLinkedPowers = enhancementSet.GetEnhancementSetLinkedPowers(j, false);

                        foreach (var e in setEffectsData)
                        {
                            var p = setLinkedPowers.First(pw => pw.FullName == e.Key);
                            foreach (var fx in e.Value)
                            {
                                var identKey = new FXIdentifierKey
                                {
                                    EffectType = fx.EffectType,
                                    MezType = fx.MezType,
                                    DamageType = fx.DamageType,
                                    TargetEffectType = fx.ETModifies,
                                };

                                if (!ret.ContainsKey(identKey))
                                {
                                    ret.Add(identKey, new List<FXSourceData>());
                                }

                                ret[identKey].Add(new FXSourceData
                                {
                                    Fx = fx,
                                    Mag = fx.Mag,
                                    EnhSet = enhancementSet.DisplayName,
                                    Power = powerName,
                                    PvMode = pvMode,
                                    IsFromEnh = false,
                                    AffectedEntity = p.EntitiesAffected,
                                    EntitiesAutoHit = p.EntitiesAutoHit
                                });
                            }
                        }
                    }

                    foreach (var pieceIndex in (s.SetInfo[i].PieceIndexes ?? Array.Empty<int>()).Where(index => index >= 0).Distinct())
                    {
                        var specialEnhIdx = DatabaseAPI.GetSpecialRawMemberPositionForSetPiece(s.SetInfo[i].SetIDX, pieceIndex);
                        if (specialEnhIdx <= -1) continue;

                        var representativeEnhancement = (s.SetInfo[i].EnhIndexes ?? Array.Empty<int>())
                            .Zip(s.SetInfo[i].PieceIndexes ?? Array.Empty<int>(), (enhancementId, slottedPieceIndex) => new { enhancementId, slottedPieceIndex })
                            .FirstOrDefault(entry => entry.slottedPieceIndex == pieceIndex)?.enhancementId ?? -1;
                        if (representativeEnhancement < 0) continue;

                        var enhEffectsData = enhancementSet.GetEffectDetailedData2(specialEnhIdx, true);
                        var setLinkedPowers = enhancementSet.GetEnhancementSetLinkedPowers(specialEnhIdx, true);
                        foreach (var e in enhEffectsData)
                        {
                            var p = setLinkedPowers.First(pw => pw.FullName == e.Key);
                            foreach (var fx in e.Value)
                            {
                                var identKey = new FXIdentifierKey
                                {
                                    EffectType = fx.EffectType,
                                    MezType = fx.MezType,
                                    DamageType = fx.DamageType,
                                    TargetEffectType = fx.ETModifies
                                };

                                if (!ret.ContainsKey(identKey)) ret.Add(identKey, new List<FXSourceData>());
                                ret[identKey].Add(new FXSourceData
                                {
                                    Fx = fx,
                                    Mag = fx.Mag,
                                    EnhSet = enhancementSet.DisplayName,
                                    Power = powerName,
                                    PvMode = Enums.ePvX.Any,
                                    IsFromEnh = true,
                                    AffectedEntity = p.EntitiesAffected,
                                    EntitiesAutoHit = p.EntitiesAutoHit,
                                    Enhancement = DatabaseAPI.Database.Enhancements[representativeEnhancement]
                                });
                            }
                        }
                    }
                }
            }

            foreach (var fxListSub in ret)
            {
                // Sort each type of buff, biggest one first
                fxListSub.Value.Sort((a, b) => -a.Mag.CompareTo(b.Mag));
            }

            // Sort groups by effect type, mez type, damage type and target effect type (e.g. for enhancement(something) )
            ret = ret
                .OrderBy(pair =>
                    $"{pair.Key.EffectType}{(int)pair.Key.MezType:0:000}{(int)pair.Key.DamageType:0:000}{(int)pair.Key.TargetEffectType:0:000}")
                .ToDictionary(x => x.Key, x => x.Value);

            return ret;
        }

        #region EDFigures sub-class

        public static class EDFigures
        {
            // Imperted and improved from DataView.cs
            public enum EDStrength
            {
                None,
                Light,
                Medium,
                Strong
            }

            public struct EDWeightedItem
            {
                public string StatName;
                public float Value;
                public Enums.eSchedule Schedule;
                public EDStrength EDStrength;
                public float PostEDValue;
                public EDValueSettings EDSettings;
            }

            public struct EDFiguresGroups
            {
                public List<EDWeightedItem> Buffs;
                public List<EDWeightedItem> Debuffs;
                public List<EDWeightedItem> BuffDebuffs;
                public List<EDWeightedItem> Mez;
            }

            public struct EDValueSettings
            {
                public EDStrength EDStrength;
                public string PreEDValue;
                public string PostEDValue;
                public string ShortText;
                public string TooltipText;
                public bool Valid;
            }

            private static EDValueSettings BuildEDItem(
                float value,
                Enums.eSchedule schedule,
                string name,
                float afterED,
                Enums.eEnhance enhanceType = Enums.eEnhance.None,
                int subType = -1,
                Enums.eBuffDebuff buffMode = Enums.eBuffDebuff.Any,
                bool useRtf = false)
            {
                var edInfo = Enhancement.GetDiversificationInfo(schedule, value, enhanceType, subType, buffMode);
                var flag1 = value > edInfo.FirstThreshold;
                var flag2 = value > edInfo.SecondThreshold;
                var specialCase = value > edInfo.ThirdThreshold;

                var ret = new EDValueSettings
                {
                    EDStrength = EDStrength.None,
                    PreEDValue = "",
                    PostEDValue = "",
                    ShortText = "",
                    TooltipText = "",
                    Valid = true
                };

                if (value <= 0)
                {
                    ret.Valid = false;

                    return ret;
                }

                var valuePercent = value * 100;
                var valuePercentAfterED = edInfo.AppliedValue * 100;
                var postEDValue = valuePercentAfterED + afterED * 100;
                var valueDiff = (float)Math.Round(valuePercent - valuePercentAfterED, 3);
                var preEDValue = valuePercent + afterED * 100;

                var totalEffectStr = $"Total Effect: {preEDValue:P2}\r\nWith ED Applied: {postEDValue:P2}\r\n\r\n";
                var infoText = "";
                var tooltipText = "";
                var edStrength = EDStrength.None;
                if (valueDiff > 0)
                {
                    infoText = $"{postEDValue:P2} (Pre-ED: {preEDValue:P2})";
                    if (afterED > 0)
                    {
                        totalEffectStr += $"Amount from pre-ED sources: {valuePercent:P2}\r\n";
                    }

                    tooltipText = $"{totalEffectStr} ED reduction: {valueDiff:P2} ({valueDiff / valuePercent * 100:P2} of total)\r\n";


                    if (specialCase)
                    {
                        tooltipText += $" The highest level of ED reduction is being applied.\r\nThreshold: {edInfo.ThirdThreshold * 100:P2}\r\n";
                        edStrength = EDStrength.Strong;
                    }
                    else if (flag2)
                    {
                        tooltipText += $" The middle level of ED reduction is being applied.\r\nThreshold: {(edInfo.SecondThreshold * 100):P2}\r\n";
                        edStrength = EDStrength.Medium;
                    }
                    else if (flag1)
                    {
                        tooltipText += $" The lowest level of ED reduction is being applied.\r\nThreshold: {(edInfo.FirstThreshold * 100):P2}\r\n";
                        edStrength = EDStrength.Light;
                    }

                    if (afterED > 0)
                    {
                        tooltipText += $" Amount from post-ED sources: {Convert.ToDecimal(afterED * 100):P2}\r\n";
                    }
                }
                else
                {
                    infoText = $"{postEDValue:P2}";
                    if (afterED > 0)
                    {
                        totalEffectStr += $" Amount from post-ED sources: {Convert.ToDecimal(afterED * 100):P2}\r\n";
                    }

                    tooltipText = $"{totalEffectStr}This effect has not been affected by ED.\r\n";
                }

                return useRtf
                    ? new EDValueSettings
                    {
                        PreEDValue = $"{valuePercent + afterED * 100:P2}",
                        PostEDValue = $"{postEDValue:P2}",
                        EDStrength = edStrength,
                        ShortText = edStrength switch
                        {
                            EDStrength.Light => RTF.Color(RTF.ElementID.Enhancement), // Green
                            EDStrength.Medium => RTF.Color(RTF.ElementID.Alert), // Yellow
                            EDStrength.Strong => RTF.Color(RTF.ElementID.Warning), // Red
                            _ => RTF.Color(RTF.ElementID.Text)
                        } + $"{RTF.Bold(name)}: {infoText}{RTF.Color(RTF.ElementID.Text)}",
                        TooltipText = tooltipText,
                        Valid = true
                    }
                    : new EDValueSettings
                    {
                        PreEDValue = $"{valuePercent + afterED * 100:P2}",
                        PostEDValue = $"{postEDValue:P2}",
                        EDStrength = edStrength,
                        ShortText = $"{name}: {infoText}",
                        TooltipText = tooltipText,
                        Valid = true
                    };
            }

            public static EDFiguresGroups GetBuffsForBuildPower(int historyIdx = -1)
            {
                var ret = new EDFiguresGroups
                {
                    Buffs = new List<EDWeightedItem>(),
                    Debuffs = new List<EDWeightedItem>(),
                    BuffDebuffs = new List<EDWeightedItem>(),
                    Mez = new List<EDWeightedItem>()
                };

                if (MidsContext.Character == null)
                {
                    return ret;
                }

                if (MidsContext.Character.CurrentBuild == null)
                {
                    return ret;
                }

                if (MidsContext.Character.CurrentBuild.Powers == null)
                {
                    return ret;
                }

                if (historyIdx < 0 | historyIdx > MidsContext.Character.CurrentBuild.Powers.Count)
                {
                    return ret;
                }

                if (MidsContext.Character.CurrentBuild.Powers[historyIdx] == null)
                {
                    return ret;
                }

                var eEnhs = Enum.GetValues(typeof(Enums.eEnhance)).Length;
                var eMezzes = Enum.GetValues(typeof(Enums.eMez)).Length;

                var buffValues = new List<float>(eEnhs);
                var buffSchedules = new List<Enums.eSchedule>(eEnhs);
                var buffValuesAfterED = new List<float>(eEnhs);

                var debuffValues = new List<float>(eEnhs);
                var debuffSchedules = new List<Enums.eSchedule>(eEnhs);
                var debuffValuesAfterED = new List<float>(eEnhs);

                var buffDebuffValues = new List<float>(eEnhs);
                var buffDebuffSchedules = new List<Enums.eSchedule>(eEnhs);
                var buffDebuffValuesAfterED = new List<float>(eEnhs);

                var mezValues = new List<float>(eMezzes);
                var mezSchedules = new List<Enums.eSchedule>(eEnhs);
                var mezValuesAfterED = new List<float>(eEnhs);

                for (var i = 0; i < eEnhs; i++)
                {
                    buffValues[i] = 0;
                    debuffValues[i] = 0;
                    buffDebuffValues[i] = 0;
                    buffSchedules[i] = Enhancement.GetSchedule((Enums.eEnhance)i);
                    debuffSchedules[i] = buffSchedules[i];
                    buffDebuffSchedules[i] = buffSchedules[i];
                }

                debuffSchedules[(int)Enums.eEnhance.Defense] = Enums.eSchedule.A; // 3
                for (var tSub = 0; tSub < eMezzes; tSub++)
                {
                    mezValues[tSub] = 0;
                    mezSchedules[tSub] = Enhancement.GetSchedule(Enums.eEnhance.Mez, tSub);
                }

                var refPower = MidsContext.Character.CurrentBuild.Powers[historyIdx];
                for (var index1 = 0; index1 < refPower.SlotCount; index1++)
                {
                    var slot = refPower.Slots[index1];
                    if (slot.Enhancement.Enh <= -1) continue;

                    var enh = DatabaseAPI.Database.Enhancements[slot.Enhancement.Enh];
                    for (var index2 = 0; index2 < enh.Effect.Length; index2++)
                    {
                        var effects = DatabaseAPI.Database.Enhancements[slot.Enhancement.Enh].Effect;
                        if (effects[index2].Mode != Enums.eEffMode.Enhancement)
                        {
                            continue;
                        }

                        if (effects[index2].Enhance.ID == (int)Enums.eEnhance.Mez) // 12
                        {
                            mezValues[effects[index2].Enhance.SubID] += slot.Enhancement.GetEnhancementEffect(Enums.eEnhance.Mez, effects[index2].Enhance.SubID, 1);
                        }
                        else
                        {
                            switch (enh.Effect[index2].BuffMode)
                            {
                                case Enums.eBuffDebuff.BuffOnly:
                                    buffValues[effects[index2].Enhance.ID] += slot.Enhancement.GetEnhancementEffect((Enums.eEnhance)effects[index2].Enhance.ID, -1, 1);
                                    break;
                                case Enums.eBuffDebuff.DeBuffOnly:
                                    if ((effects[index2].Enhance.ID != (int)Enums.eEnhance.SpeedFlying) &
                                        (effects[index2].Enhance.ID != (int)Enums.eEnhance.SpeedRunning) &
                                        (effects[index2].Enhance.ID != (int)Enums.eEnhance.SpeedJumping)) // 6, 19, 11
                                    {
                                        debuffValues[effects[index2].Enhance.ID] += slot.Enhancement.GetEnhancementEffect((Enums.eEnhance)effects[index2].Enhance.ID, -1, -1);
                                    }

                                    break;
                                default:
                                    buffDebuffValues[effects[index2].Enhance.ID] += slot.Enhancement.GetEnhancementEffect((Enums.eEnhance)effects[index2].Enhance.ID, -1, 1f);
                                    break;
                            }
                        }
                    }
                }

                foreach (var powerEntry in MidsContext.Character.CurrentBuild.Powers)
                {
                    if (powerEntry.Power == null || !powerEntry.StatInclude)
                    {
                        continue;
                    }

                    IPower power1 = PlannerEffectResolver.ResolvePower(new Power(powerEntry.Power), new PlannerEffectResolutionContext
                    {
                        AbsorbPetEffects = true
                    }).ResolvedPower;
                    foreach (var effect in power1.Effects)
                    {
                        if ((power1.PowerType != Enums.ePowerType.GlobalBoost) & (!effect.Absorbed_Effect | (effect.Absorbed_PowerType != Enums.ePowerType.GlobalBoost)))
                        {
                            continue;
                        }

                        // var power2 = power1;
                        var power2 = effect.Absorbed_Effect & (effect.Absorbed_Power_nID > -1)
                            ? DatabaseAPI.Database.Power[effect.Absorbed_Power_nID]
                            : new Power(powerEntry.Power);

                        var eBuffDebuff = Enums.eBuffDebuff.Any;
                        var buffDebuffFound = false;
                        foreach (var str1 in MidsContext.Character.CurrentBuild.Powers[historyIdx].Power.BoostsAllowed)
                        {
                            if (power2.BoostsAllowed.All(str2 => str1 != str2)) continue;

                            if (str1.Contains("Buff"))
                            {
                                eBuffDebuff = Enums.eBuffDebuff.BuffOnly;
                            }

                            if (str1.Contains("Debuff"))
                            {
                                eBuffDebuff = Enums.eBuffDebuff.DeBuffOnly;
                            }

                            buffDebuffFound = true;
                            break;

                            //if (buffDebuffFound)
                            //    break;
                        }

                        if (!buffDebuffFound)
                        {
                            continue;
                        }

                        if (effect.EffectType == Enums.eEffectType.Enhancement)
                        {
                            switch (effect.ETModifies)
                            {
                                case Enums.eEffectType.Defense:
                                    if (effect.DamageType == Enums.eDamage.Smashing)
                                    {
                                        if (effect.IgnoreED)
                                        {
                                            switch (eBuffDebuff)
                                            {
                                                case Enums.eBuffDebuff.BuffOnly:
                                                    buffValuesAfterED[(int)Enums.eEnhance.Defense] += effect.BuffedMag; // 3
                                                    break;
                                                case Enums.eBuffDebuff.DeBuffOnly:
                                                    debuffValuesAfterED[(int)Enums.eEnhance.Defense] += effect.BuffedMag; // 3
                                                    break;
                                                default:
                                                    buffDebuffValuesAfterED[(int)Enums.eEnhance.Defense] += effect.BuffedMag; // 3
                                                    break;
                                            }
                                        }
                                        else
                                        {
                                            switch (eBuffDebuff)
                                            {
                                                case Enums.eBuffDebuff.BuffOnly:
                                                    buffValues[(int)Enums.eEnhance.Defense] += effect.BuffedMag; // 3
                                                    break;
                                                case Enums.eBuffDebuff.DeBuffOnly:
                                                    debuffValues[(int)Enums.eEnhance.Defense] += effect.BuffedMag; // 3
                                                    break;
                                                default:
                                                    buffDebuffValues[(int)Enums.eEnhance.Defense] += effect.BuffedMag; // 3
                                                    break;
                                            }
                                        }
                                    }

                                    break;
                                case Enums.eEffectType.Mez:
                                case Enums.eEffectType.MezProtect:
                                    if (effect.IgnoreED)
                                    {
                                        mezValuesAfterED[(int)effect.MezType] += effect.BuffedMag;
                                        break;
                                    }

                                    mezValues[(int)effect.MezType] += effect.BuffedMag;
                                    break;
                                default:
                                    var index2 = effect.ETModifies != Enums.eEffectType.RechargeTime
                                        ? Convert.ToInt32(Enum.Parse(typeof(Enums.eEnhance), effect.ETModifies.ToString()))
                                        : (int)Enums.eEnhance.RechargeTime; // 14
                                    if (effect.IgnoreED)
                                    {
                                        buffDebuffValuesAfterED[index2] += effect.BuffedMag;
                                        break;
                                    }

                                    buffDebuffValues[index2] += effect.BuffedMag;
                                    break;
                            }
                        }
                        else if ((effect.EffectType == Enums.eEffectType.DamageBuff) & (effect.DamageType == Enums.eDamage.Smashing))
                        {
                            if (effect.IgnoreED)
                            {
                                foreach (var str in power2.BoostsAllowed)
                                {
                                    if (str.StartsWith("Res_Damage"))
                                    {
                                        buffDebuffValuesAfterED[(int)Enums.eEnhance.Resistance] += effect.BuffedMag; // 18
                                        break;
                                    }

                                    if (!str.StartsWith("Damage"))
                                    {
                                        continue;
                                    }

                                    buffDebuffValuesAfterED[(int)Enums.eEnhance.Damage] += effect.BuffedMag; // 2
                                    break;
                                }
                            }
                            else
                            {
                                foreach (var str in power2.BoostsAllowed)
                                {
                                    if (str.StartsWith("Res_Damage"))
                                    {
                                        buffDebuffValues[(int)Enums.eEnhance.Resistance] += effect.BuffedMag; // 18
                                        break;
                                    }

                                    if (!str.StartsWith("Damage"))
                                    {
                                        continue;
                                    }

                                    buffDebuffValues[(int)Enums.eEnhance.Damage] += effect.BuffedMag; // 2
                                    break;
                                }
                            }
                        }
                    }
                }

                buffValues[(int)Enums.eEnhance.HitPoints] = 0; // 8
                debuffValues[(int)Enums.eEnhance.HitPoints] = 0; // 8
                buffDebuffValues[(int)Enums.eEnhance.HitPoints] = 0; // 8

                buffValues[(int)Enums.eEnhance.Regeneration] = 0; // 17
                debuffValues[(int)Enums.eEnhance.Regeneration] = 0; // 17
                buffDebuffValues[(int)Enums.eEnhance.Regeneration] = 0; // 17

                buffValues[(int)Enums.eEnhance.Recovery] = 0; // 16
                debuffValues[(int)Enums.eEnhance.Recovery] = 0; // 16
                buffDebuffValues[(int)Enums.eEnhance.Recovery] = 0; // 16

                var statNames = Enum.GetNames(typeof(Enums.eEnhance));
                for (var i = 0; i < eEnhs; i++)
                {
                    if (Math.Abs(buffValues[i]) > float.Epsilon)
                    {
                        var edSettings = BuildEDItem(
                            buffValues[i],
                            buffSchedules[i],
                            statNames[i],
                            buffValuesAfterED[i],
                            (Enums.eEnhance)i,
                            -1,
                            Enums.eBuffDebuff.BuffOnly);
                        ret.Buffs.Add(new EDWeightedItem
                        {
                            StatName = statNames[i],
                            Value = buffValues[i],
                            Schedule = buffSchedules[i],
                            PostEDValue = buffValuesAfterED[i],
                            EDStrength = edSettings.EDStrength,
                            EDSettings = edSettings
                        });
                    }

                    if (Math.Abs(debuffValues[i]) > float.Epsilon)
                    {
                        var edSettings = BuildEDItem(
                            debuffValues[i],
                            debuffSchedules[i],
                            statNames[i],
                            debuffValuesAfterED[i],
                            (Enums.eEnhance)i,
                            -1,
                            Enums.eBuffDebuff.DeBuffOnly);
                        ret.Debuffs.Add(new EDWeightedItem
                        {
                            StatName = statNames[i],
                            Value = debuffValues[i],
                            Schedule = debuffSchedules[i],
                            PostEDValue = debuffValuesAfterED[i],
                            EDStrength = edSettings.EDStrength,
                            EDSettings = edSettings
                        });
                    }

                    if (Math.Abs(buffDebuffValues[i]) > float.Epsilon)
                    {
                        var edSettings = BuildEDItem(
                            buffDebuffValues[i],
                            buffDebuffSchedules[i],
                            statNames[i],
                            buffDebuffValuesAfterED[i],
                            (Enums.eEnhance)i);
                        ret.BuffDebuffs.Add(new EDWeightedItem
                        {
                            StatName = statNames[i],
                            Value = buffDebuffValues[i],
                            Schedule = buffDebuffSchedules[i],
                            PostEDValue = buffDebuffValuesAfterED[i],
                            EDStrength = edSettings.EDStrength,
                            EDSettings = edSettings
                        });
                    }
                }

                statNames = Enum.GetNames(typeof(Enums.eMez));
                for (var i = 0; i < eMezzes; i++)
                {
                    if (Math.Abs(mezValues[i]) > float.Epsilon)
                    {
                        var edSettings = BuildEDItem(
                            mezValues[i],
                            mezSchedules[i],
                            statNames[i],
                            mezValuesAfterED[i],
                            Enums.eEnhance.Mez,
                            i);
                        ret.Mez.Add(new EDWeightedItem
                        {
                            StatName = statNames[i],
                            Value = mezValues[i],
                            Schedule = mezSchedules[i],
                            PostEDValue = mezValuesAfterED[i],
                            EDStrength = edSettings.EDStrength,
                            EDSettings = edSettings
                        });
                    }
                }

                return ret;
            }
        }

        #endregion

        #region FXIdentifierKey sub-class
        public class FXIdentifierKey
        {
            public Enums.eEffectType EffectType { get; set; }
            public Enums.eMez MezType { get; set; }
            public Enums.eDamage DamageType { get; set; }
            public Enums.eEffectType TargetEffectType { get; set; }

            public Enums.eFXGroup L1Group
            {
                get
                {
                    if (EffectType == Enums.eEffectType.Damage |
                        EffectType == Enums.eEffectType.DamageBuff |
                        EffectType == Enums.eEffectType.Accuracy |
                        EffectType == Enums.eEffectType.ToHit |
                        EffectType == Enums.eEffectType.RechargeTime |
                        EffectType == Enums.eEffectType.Range |
                        EffectType == Enums.eEffectType.Enhancement &
                        (TargetEffectType == Enums.eEffectType.RechargeTime |
                         TargetEffectType == Enums.eEffectType.Accuracy))
                    {
                        return Enums.eFXGroup.Offense;
                    }

                    if (EffectType == Enums.eEffectType.Regeneration |
                        EffectType == Enums.eEffectType.HitPoints |
                        EffectType == Enums.eEffectType.Absorb |
                        EffectType == Enums.eEffectType.Recovery |
                        EffectType == Enums.eEffectType.Endurance |
                        EffectType == Enums.eEffectType.EnduranceDiscount)
                    {
                        return Enums.eFXGroup.Survival;
                    }

                    if (EffectType == Enums.eEffectType.Mez |
                        EffectType == Enums.eEffectType.MezProtect |
                        EffectType == Enums.eEffectType.MezResist |
                        EffectType == Enums.eEffectType.Slow |
                        EffectType == Enums.eEffectType.ResEffect |
                        (EffectType == Enums.eEffectType.Enhancement & TargetEffectType == Enums.eEffectType.None & MezType != Enums.eMez.None))
                    {
                        return Enums.eFXGroup.StatusEffects;
                    }

                    if (EffectType == Enums.eEffectType.SpeedRunning |
                        EffectType == Enums.eEffectType.MaxRunSpeed |
                        EffectType == Enums.eEffectType.SpeedJumping |
                        EffectType == Enums.eEffectType.JumpHeight |
                        EffectType == Enums.eEffectType.MaxJumpSpeed |
                        EffectType == Enums.eEffectType.SpeedFlying |
                        EffectType == Enums.eEffectType.MaxFlySpeed)
                    {
                        return Enums.eFXGroup.Movement;
                    }

                    if (EffectType == Enums.eEffectType.StealthRadius |
                        EffectType == Enums.eEffectType.StealthRadiusPlayer |
                        EffectType == Enums.eEffectType.PerceptionRadius)
                    {
                        return Enums.eFXGroup.Perception;
                    }

                    if (EffectType == Enums.eEffectType.Resistance |
                        EffectType == Enums.eEffectType.Defense |
                        EffectType == Enums.eEffectType.Elusivity)
                    {
                        return Enums.eFXGroup.Defense;
                    }

                    return Enums.eFXGroup.Misc;
                }
            }

            public Enums.eFXSubGroup L2Group
            {
                get
                {
                    if (EffectType == Enums.eEffectType.DamageBuff)
                    {
                        return Enums.eFXSubGroup.DamageAll;
                    }

                    if (EffectType == Enums.eEffectType.MezResist &
                        (MezType == Enums.eMez.Sleep |
                         MezType == Enums.eMez.Stunned |
                         MezType == Enums.eMez.Held |
                         MezType == Enums.eMez.Immobilized |
                         MezType == Enums.eMez.Confused |
                         MezType == Enums.eMez.Terrorized))
                    {
                        return Enums.eFXSubGroup.MezResistAll;
                    }

                    if (EffectType == Enums.eEffectType.Defense &
                        (DamageType == Enums.eDamage.Smashing | DamageType == Enums.eDamage.Lethal))
                    {
                        return Enums.eFXSubGroup.SmashLethalDefense;
                    }

                    if (EffectType == Enums.eEffectType.Defense &
                        (DamageType == Enums.eDamage.Fire | DamageType == Enums.eDamage.Cold))
                    {
                        return Enums.eFXSubGroup.FireColdDefense;
                    }

                    if (EffectType == Enums.eEffectType.Defense &
                        (DamageType == Enums.eDamage.Energy | DamageType == Enums.eDamage.Negative))
                    {
                        return Enums.eFXSubGroup.EnergyNegativeDefense;
                    }

                    if (EffectType == Enums.eEffectType.Resistance &
                        (DamageType == Enums.eDamage.Smashing | DamageType == Enums.eDamage.Lethal))
                    {
                        return Enums.eFXSubGroup.SmashLethalResistance;
                    }

                    if (EffectType == Enums.eEffectType.Resistance &
                        (DamageType == Enums.eDamage.Fire | DamageType == Enums.eDamage.Cold))
                    {
                        return Enums.eFXSubGroup.FireColdResistance;
                    }

                    if (EffectType == Enums.eEffectType.Resistance &
                        (DamageType == Enums.eDamage.Energy | DamageType == Enums.eDamage.Negative))
                    {
                        return Enums.eFXSubGroup.EnergyNegativeResistance;
                    }

                    if (EffectType == Enums.eEffectType.MezResist &
                        (TargetEffectType == Enums.eEffectType.SpeedRunning |
                         TargetEffectType == Enums.eEffectType.SpeedJumping |
                         TargetEffectType == Enums.eEffectType.SpeedFlying |
                         TargetEffectType == Enums.eEffectType.RechargeTime))
                    {
                        return Enums.eFXSubGroup.SlowResistance;
                    }

                    if (EffectType == Enums.eEffectType.Enhancement & TargetEffectType == Enums.eEffectType.Slow) // ???
                    {
                        return Enums.eFXSubGroup.SlowBuffs;
                    }

                    if (EffectType == Enums.eEffectType.MezProtect &
                        (MezType == Enums.eMez.Knockback | MezType == Enums.eMez.Knockup))
                    {
                        return Enums.eFXSubGroup.KnockProtection;
                    }

                    if (EffectType == Enums.eEffectType.MezResist &
                        (MezType == Enums.eMez.Knockback | MezType == Enums.eMez.Knockup))
                    {
                        return Enums.eFXSubGroup.KnockResistance;
                    }

                    return Enums.eFXSubGroup.NoGroup;
                }
            }

            public string L2GroupText()
            {
                return L2Group switch
                {
                    Enums.eFXSubGroup.DamageAll => "Damage(All)",
                    Enums.eFXSubGroup.MezResistAll => "MezResist(All)",
                    Enums.eFXSubGroup.SmashLethalDefense => "S/L Defense",
                    Enums.eFXSubGroup.FireColdDefense => "Fire/Cold Defense",
                    Enums.eFXSubGroup.EnergyNegativeDefense => "Energy/Negative Defense",
                    Enums.eFXSubGroup.SmashLethalResistance => "S/L Resistance",
                    Enums.eFXSubGroup.FireColdResistance => "Fire/Cold Resistance",
                    Enums.eFXSubGroup.EnergyNegativeResistance => "Energy/Negative Resistance",
                    Enums.eFXSubGroup.SlowResistance => "Slow Resistance",
                    Enums.eFXSubGroup.SlowBuffs => "Slows",
                    Enums.eFXSubGroup.KnockProtection => "Knock Protection",
                    Enums.eFXSubGroup.KnockResistance => "Knock Resistance",
                    Enums.eFXSubGroup.Jump => "Jump",
                    _ => "No group"
                };
            }

            public override bool Equals(object? obj)
            {
                if (obj is FXIdentifierKey o)
                {
                    return (EffectType == o.EffectType &
                            MezType == o.MezType &
                            DamageType == o.DamageType &
                            TargetEffectType == o.TargetEffectType);
                }

                return false;
            }

            public override int GetHashCode()
            {
                return EffectType.GetHashCode() ^ MezType.GetHashCode() ^ DamageType.GetHashCode() ^ TargetEffectType.GetHashCode();
            }
        }
        #endregion

        #region FXSourceData sub-class

        public class FXSourceData
        {
            private IEffect _fx;
            public IEffect Fx
            {
                get => _fx;
                set => _fx = (IEffect)value.Clone();
            }
            public float Mag { get; set; }
            public string EnhSet { get; set; }
            public string Power { get; set; }
            public Enums.ePvX PvMode { get; set; }
            public bool IsFromEnh { get; set; }
            public Enums.eEntity AffectedEntity { get; set; }
            public Enums.eEntity EntitiesAutoHit { get; set; }
            public IEnhancement Enhancement { get; set; }
        }
        #endregion
    }
}
