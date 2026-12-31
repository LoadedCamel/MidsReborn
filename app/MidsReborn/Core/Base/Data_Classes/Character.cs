using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using FastDeepCloner;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core.Base.Data_Classes
{
    public sealed record PowerChoiceRepair(string PreservedPower, string RemovedPower, int RemovedAtLevel);
    internal sealed record PersistedPlannerControlState(
        string PowerKey,
        string PowerName,
        bool StatInclude,
        int VariableValue);

    public class Character
    {
        private bool? _completeCache;
        public event EventHandler<Enums.Alignment>? AlignmentChanged;

        internal Character()
        {
            Name = string.Empty;
            Comment = string.Empty;
            _currentBuild = new Build(DatabaseAPI.Database.Levels);
            Powersets = new IPowerset?[8];
            PoolLocked = new bool[5];
            Totals = new TotalStatistics();
            TotalsCapped = new TotalStatistics();
            DisplayStats = new Statistics(this);
            PEnhancementsList = new List<string>();
            Reset();
        }

        public List<string> PEnhancementsList { get; set; }

        public string? setName { get; set; }

        public string Name { get; set; }

        public string Comment { get; set; }

        public int Level => CurrentBuild.Level;

        public static int MaxLevel => Build.MaxLevel;

        public int RequestedLevel
        {
            get => _currentBuild.RequestedLevel;
            set => _currentBuild.RequestedLevel = value;
        }

        private int ExplicitBuildLevel
        {
            get => _currentBuild.ExplicitBuildLevel;
            set => _currentBuild.ExplicitBuildLevel = value;
        }

        private Build _currentBuild;

        public Build CurrentBuild => _currentBuild;

        public Archetype? Archetype
        {
            get => _currentBuild.Archetype;
            set => _currentBuild.Archetype = value;
        }

        public Enums.Alignment Alignment
        {
            get => _currentBuild.Alignment;
            set
            {
                _currentBuild.Alignment = value;
                AlignmentChanged?.Invoke(this, value);
            }
        }

        public int Origin
        {
            get => _currentBuild.Origin;
            set => _currentBuild.Origin = value;
        }

        public IPowerset?[] Powersets
        {
            get => _currentBuild.Powersets;
            set => _currentBuild.Powersets = value;
        }

        public bool[] PoolLocked { get; private set; }

        public bool Locked { get; set; }

        public bool Complete
        {
            get
            {
                if (_completeCache.HasValue) return _completeCache.Value;

                int slotsLeft = 0;
                int powersLeft = 0;

                if (CurrentBuild is not null)
                {
                    if (MidsContext.Config.BuildMode is Enums.dmModes.Normal or Enums.dmModes.Respec)
                    {
                        var policy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
                        var level = GetEffectiveStaticBuildLevel();
                        slotsLeft = Build.PurchasedSlotsAvailable - CurrentBuild.BoughtSlotsPlaced;
                        powersLeft = policy.GetNormalPowerPickCountAtLevel(level) - CurrentBuild.PowersPlaced;
                    }
                    else
                    {
                        slotsLeft = Build.PurchasedSlotsAvailable - CurrentBuild.BoughtSlotsPlaced;
                        powersLeft = CurrentBuild.LastPower + 1 - CurrentBuild.PowersPlaced;
                    }
                }

                _completeCache = slotsLeft < 1 && powersLeft < 1;
                return _completeCache.Value;
            }
            set => _completeCache = value ? true : null;
        }

        public int ActiveComboLevel => ActiveModeLevel(
            PlannerMode.ComboLevel1, PlannerMode.ComboLevel2, PlannerMode.ComboLevel3);

        public int ActivePerfectionLevel =>
            HasAnyPlannerMode(PlannerMode.PerfectionLevel3, PlannerMode.PerfectionOfBody3,
                PlannerMode.PerfectionOfMind3, PlannerMode.PerfectionOfSoul3) ? 3 :
            HasAnyPlannerMode(PlannerMode.PerfectionLevel2, PlannerMode.PerfectionOfBody2,
                PlannerMode.PerfectionOfMind2, PlannerMode.PerfectionOfSoul2) ? 2 :
            HasAnyPlannerMode(PlannerMode.PerfectionLevel1, PlannerMode.PerfectionOfBody1,
                PlannerMode.PerfectionOfMind1, PlannerMode.PerfectionOfSoul1) ? 1 : 0;

        private IReadOnlyList<PersistedPlannerControlState> _pendingPlannerControls = [];
        public IReadOnlyCollection<PlannerMode> ActivePlannerModes => CurrentBuild.ActivePlannerModes;
        public IReadOnlyCollection<string> ActiveSourceModes => CurrentBuild.ActiveSourceModes;
        public Enums.eModeFlags ActiveSourceModeFlags => CurrentBuild.ActiveSourceModeFlags;
        public IReadOnlyDictionary<string, int> PlannerStateStacks => CurrentBuild.PlannerStateStacks;

        public int PerfectionOfBodyLevel => IsStalker || PerfectionType == "body" ? ActivePerfectionLevel : 0;

        public int PerfectionOfMindLevel => !IsStalker && PerfectionType == "mind" ? ActivePerfectionLevel : 0;

        public int PerfectionOfSoulLevel => !IsStalker && PerfectionType == "soul" ? ActivePerfectionLevel : 0;

        public string PerfectionType =>
            HasAnyPlannerMode(PlannerMode.PerfectionOfBody, PlannerMode.PerfectionOfBody1,
                PlannerMode.PerfectionOfBody2, PlannerMode.PerfectionOfBody3) ? "body" :
            HasAnyPlannerMode(PlannerMode.PerfectionOfMind, PlannerMode.PerfectionOfMind1,
                PlannerMode.PerfectionOfMind2, PlannerMode.PerfectionOfMind3) ? "mind" :
            HasAnyPlannerMode(PlannerMode.PerfectionOfSoul, PlannerMode.PerfectionOfSoul1,
                PlannerMode.PerfectionOfSoul2, PlannerMode.PerfectionOfSoul3) ? "soul" : string.Empty;

        private bool HasAnyPlannerMode(PlannerMode first, PlannerMode second,
            PlannerMode third, PlannerMode fourth) =>
            CurrentBuild.ActivePlannerModes.Contains(first) ||
            CurrentBuild.ActivePlannerModes.Contains(second) ||
            CurrentBuild.ActivePlannerModes.Contains(third) ||
            CurrentBuild.ActivePlannerModes.Contains(fourth);

        private int ActiveModeLevel(PlannerMode level1, PlannerMode level2, PlannerMode level3) =>
            CurrentBuild.ActivePlannerModes.Contains(level3) ? 3 :
            CurrentBuild.ActivePlannerModes.Contains(level2) ? 2 :
            CurrentBuild.ActivePlannerModes.Contains(level1) ? 1 : 0;

        public bool Assassination => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.Assassination);

        public bool Domination => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.Domination);

        public bool Containment => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.Containment);

        public bool Scourge => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.Scourge);

        public bool CriticalHits => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.CriticalHit);

        public bool FastModeActive => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.FastMode);

        public bool Insight => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.Insight);

        public bool Exhausted => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.Exhausted);

        public bool Defiance => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.Defiance);

        public bool DefensiveAdaptation => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.DefensiveAdaptation);

        public bool EfficientAdaptation => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.EfficientAdaptation);

        public bool OffensiveAdaptation => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.OffensiveAdaptation);

        public bool NotDefensiveAdaptation => !DefensiveAdaptation;

        public bool NotDefensiveNorOffensiveAdaptation => !DefensiveAdaptation && !OffensiveAdaptation;

        // Mastermind team conditions derive from the build and combat context.
        public bool PackMentality => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.PackMentality);
        public bool NotPackMentality => !PackMentality;

        //Sniper Attacks
        public bool FastSnipe => CurrentBuild.ActivePlannerModes.Contains(PlannerMode.FastSnipe);
        public bool NotFastSnipe => !FastSnipe;

        public Dictionary<string, float>? ModifyEffects { get; protected set; }

        public TotalStatistics Totals { get; }

        public TotalStatistics TotalsCapped { get; }

        public Statistics DisplayStats { get; }

        public int displayIndex { get; set; }
        public List<InherentDisplayItem>? InherentDisplayList { get; set; }
        internal InherentLayoutMap InherentLayout { get; private set; } = InherentLayoutMap.Empty;
        internal GridNormalizationResult? LastGridNormalizationResult { get; set; }
        public IReadOnlyList<PowerChoiceRepair> LastPowerChoiceRepairs
        {
            get => _currentBuild.LastPowerChoiceRepairs;
            internal set => _currentBuild.LastPowerChoiceRepairs = value;
        }
        internal bool GridNormalizationPendingSave { get; set; }
        internal IReadOnlyList<BuildReferenceDiagnostic> LastUnresolvedBuildReferences { get; private set; } =
            Array.Empty<BuildReferenceDiagnostic>();
        public int SlotsRemaining
        {
            get
            {
                var num = Build.PurchasedSlotsAvailable - CurrentBuild.BoughtSlotsPlaced;
                return num;
            }
        }

        public bool HasExplicitBuildLevel => ExplicitBuildLevel > -1;

        public int GetEffectiveStaticBuildLevel() => CurrentBuild.GetEffectiveStaticBuildLevel();

        internal int GetBuildFileLevel()
        {
            return HasExplicitBuildLevel
                ? ExplicitBuildLevel
                : Level;
        }

        public int InferStaticBuildLevelFromCurrentBuild()
        {
            return TryInferStaticBuildLevelFromCurrentBuild(out var inferred)
                ? inferred
                : MaxLevel;
        }

        internal bool TryInferStaticBuildLevelFromCurrentBuild(out int inferred)
        {
            if (CurrentBuild == null)
            {
                inferred = MaxLevel;
                return false;
            }

            inferred = -1;
            var hasPlacedContent = false;

            foreach (var power in CurrentBuild.Powers.Where(power => power != null))
            {
                if (power == null)
                {
                    continue;
                }

                if (power.Chosen && power.Power != null)
                {
                    inferred = Math.Max(inferred, power.Level);
                    hasPlacedContent = true;
                }

                var boughtSlots = power.Slots
                    .Skip(1)
                    .Where(slot => slot.Source == SlotSourceKind.Bought)
                    .ToArray();
                if (boughtSlots.Length > 0)
                {
                    // Provider-fixed slots are materialized for the whole build, including while
                    // viewing a level below their unlock.  They therefore cannot be evidence of
                    // the build's intended level when loading an older file with no stored level.
                    inferred = Math.Max(inferred, boughtSlots.Max(slot => slot.Level));
                    hasPlacedContent = true;
                }
            }

            if (!hasPlacedContent)
            {
                inferred = MaxLevel;
                return false;
            }

            if (inferred < 0)
            {
                inferred = MaxLevel;
            }

            inferred = Math.Clamp(inferred, 0, MaxLevel);
            return true;
        }

        internal bool InitializeStaticBuildLevelFromLoadedBuild()
        {
            if (HasExplicitBuildLevel)
            {
                return false;
            }

            return ReconcileStaticBuildLevelWithCurrentBuild();
        }

        internal bool ReconcileStaticBuildLevelWithCurrentBuild()
        {
            var hasRequiredLevel = TryInferStaticBuildLevelFromCurrentBuild(out var requiredLevel);
            if (CurrentBuild is { BoughtSlotsPlaced: > 0 })
            {
                var policy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
                requiredLevel = Math.Max(
                    requiredLevel,
                    policy.GetMinimumCharacterLevelForPurchasedSlotCount(CurrentBuild.BoughtSlotsPlaced));
                hasRequiredLevel = true;
            }

            if (!hasRequiredLevel ||
                HasExplicitBuildLevel && ExplicitBuildLevel >= requiredLevel)
            {
                return false;
            }

            SetExplicitBuildLevel(requiredLevel);
            return true;
        }

        public bool CanPlaceSlot
        {
            get
            {
                // Normal/Respec: rely on totals (not the level schedule).
                if (MidsContext.Config.BuildMode is Enums.dmModes.Normal or Enums.dmModes.Respec)
                {
                    var boughtSlotsRemaining = Build.PurchasedSlotsAvailable - CurrentBuild.BoughtSlotsPlaced;
                    if (boughtSlotsRemaining > 0 &&
                        MidsContext.Config.BuildOption != Enums.dmItem.Power)
                        return true;
                }
                else
                {
                    // Level-gated slotting: respect per-level schedule.
                    if (Level > -1 && Level < DatabaseAPI.Database.Levels.Length)
                    {
                        // A) normal slot grants at this level
                        if (DatabaseAPI.Database.Levels[Level].LevelType() == Enums.dmItem.Slot &&
                            SlotsRemaining > 0)
                            return true;

                    }
                }

                return false;
            }
        }

        private static bool AtNameEquals(Archetype? at, string name) =>
            at is not null &&
            !string.IsNullOrEmpty(at.DisplayName) &&
            string.Equals(at.DisplayName, name, StringComparison.OrdinalIgnoreCase);

        public bool IsHero => Alignment is Enums.Alignment.Hero or Enums.Alignment.Vigilante;
        public bool IsVillain => Alignment is Enums.Alignment.Rogue or Enums.Alignment.Villain;

        public bool IsBlaster => AtNameEquals(Archetype, "Blaster");
        public bool IsController => AtNameEquals(Archetype, "Controller");
        public bool IsDefender => AtNameEquals(Archetype, "Defender");
        public bool IsScrapper => AtNameEquals(Archetype, "Scrapper");
        public bool IsTanker => AtNameEquals(Archetype, "Tank") || AtNameEquals(Archetype, "Tanker");
        public bool IsBrute => AtNameEquals(Archetype, "Brute");
        public bool IsCorruptor => AtNameEquals(Archetype, "Corruptor");
        public bool IsDominator => AtNameEquals(Archetype, "Dominator");
        public bool IsMastermind => AtNameEquals(Archetype, "Mastermind");
        public bool IsStalker => AtNameEquals(Archetype, "Stalker");

        public bool IsKheldian => Archetype?.ClassType == Enums.eClassType.HeroEpic;
        public bool IsArachnos => Archetype?.ClassType == Enums.eClassType.VillainEpic;

        public void ResetLevel()
        {
            CurrentBuild.ResetLevel();
        }

        public void SetExplicitBuildLevel(int level)
        {
            CurrentBuild.SetExplicitBuildLevel(level);
        }

        public void ClearExplicitBuildLevel()
        {
            CurrentBuild.ClearExplicitBuildLevel();
        }

        public void SetLevelTo(int Level)
        {
            CurrentBuild.SetLevelTo(Level);
        }

        public void Lock()
        {
            var powersPlaced = CurrentBuild.PowersPlaced;
            var requiredSecondaryStarterPower = GetRequiredSecondaryStarterPower();
            if ((powersPlaced == 1) && (requiredSecondaryStarterPower != null) &&
                CurrentBuild.PowerUsed(requiredSecondaryStarterPower))
            {
                Locked = false;
                ResetLevel();
            }
            else if (powersPlaced > 0)
            {
                Locked = true;
            }
            else
            {
                if (powersPlaced != 0)
                    return;
                Locked = false;
                ResetLevel();
            }
        }

        public int GetPowersByLevel(int Level)
        {
            var levels = DatabaseAPI.Database?.Levels;
            if (levels == null || levels.Length == 0)
            {
                int[] fallbackPowerPickedLevels =
                    {0, 1, 3, 5, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31, 34, 37, 40, 43, 46, 48};

                return fallbackPowerPickedLevels.Count(e => e <= Level);
            }

            var clampedLevel = Math.Clamp(Level, 0, levels.Length - 1);
            var powersAvailable = 0;
            for (var level = 0; level <= clampedLevel; ++level)
            {
                powersAvailable += levels[level].Powers;
            }

            return powersAvailable;
        }

        public bool PoolTaken(int poolId)
        {
            return Powersets[poolId] != null && poolId >= 3 && poolId <= 7 && PoolLocked[poolId - 3];
        }

        // There are 2 versions of this method distributed.
        // Combining the logic bit by bit to see if there are substantial differences
        // returns the last thing it tried to read from, for inclusion in the error message
        public void LoadPowersetsByName2(IList<string> names, ref string blameName)
        {
            Powersets = new IPowerset?[8];
            var m = 0;
            var k = 3;
            foreach (var e in names)
            {
                if (string.IsNullOrWhiteSpace(e)) continue;
                if (e.IndexOf("Epic.", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    Powersets[7] = DatabaseAPI.GetPowersetByName(e);
                    if (Powersets[7] == null) blameName = e;
                }
                else if (e.IndexOf("Pool.", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    Powersets[k] = DatabaseAPI.GetPowersetByName(e);
                    if (Powersets[k] == null) blameName = e;
                    k++;
                }
                else
                {
                    Powersets[m] = DatabaseAPI.GetPowersetByName(e);
                    if (Powersets[m] == null) blameName = e;
                    m++;
                }
            }

            NormalizeSelectablePowerSets();
        }

        public IEnumerable<(int, string)> LoadPowersetsByName(IList<string> names)
        {
            Powersets = names.Select(n =>
            {
                if (string.IsNullOrEmpty(n))
                {
                    return null;
                }
                else
                {
                    return DatabaseAPI.GetPowersetByName(n);
                }
            }).ToArray();
            var unresolved = Powersets
                .Select((ps, i) => new { I = i, Ps = ps?.FullName, N = names[i] })
                .Where(x => !string.IsNullOrWhiteSpace(x.N) && x.Ps == null)
                .Select(x => (x.I, x.N))
                .ToArray();
            LastUnresolvedBuildReferences = unresolved
                .Select(item => new BuildReferenceDiagnostic(item.I, item.N))
                .ToArray();
            NormalizeSelectablePowerSets();
            return unresolved;
        }

        public IReadOnlyList<(int Slot, string Name)> LoadPowerSetsByName(IEnumerable<string> sets)
        {
            var requestedSets = sets
                .Take(8)
                .ToList();

            while (requestedSets.Count < 8)
            {
                requestedSets.Add(string.Empty);
            }

            Powersets = requestedSets
                .Select(name => string.IsNullOrWhiteSpace(name)
                    ? null
                    : DatabaseAPI.GetPowersetByFullname(name))
                .ToArray();

            var unresolved = requestedSets
                .Select((name, slot) => (Slot: slot, Name: name, Resolved: Powersets[slot] != null))
                .Where(item => !string.IsNullOrWhiteSpace(item.Name) && !item.Resolved)
                .Select(item => (item.Slot, item.Name))
                .ToArray();
            LastUnresolvedBuildReferences = unresolved
                .Select(item => new BuildReferenceDiagnostic(item.Slot, item.Name))
                .ToArray();
            NormalizeSelectablePowerSets();
            return unresolved;
        }

        public void Reset(Archetype? iArchetype = null, int iOrigin = 0)
        {
            Name = string.Empty;
            if (iArchetype is null)
            {
                Alignment = Enums.Alignment.Hero;
            }

            var flag1 = Archetype != null && iArchetype != null && Archetype.Idx == iArchetype.Idx;
            Archetype = iArchetype ?? ArchetypeSelectionOrder.GetDefault(DatabaseAPI.Database.Classes);
            MidsContext.Archetype = Archetype;
            Origin = iOrigin > Archetype.Origin.Length - 1 ? Archetype.Origin.Length - 1 : iOrigin;
            if (flag1)
            {
                var flag2 = Powersets[0] != null && Powersets[0].nArchetype == Archetype.Idx;
                if (!flag2)
                    Powersets[0] = GetSafePowerset(Archetype, Enums.ePowerSetType.Primary, Powersets[0]);
                var flag3 = Powersets[1] != null && Powersets[1].nArchetype == Archetype.Idx;
                if (!flag3)
                    Powersets[1] = GetSafePowerset(Archetype, Enums.ePowerSetType.Secondary, Powersets[1]);
            }
            else
            {
                Powersets[0] = GetSafePowerset(Archetype, Enums.ePowerSetType.Primary, Powersets[0]);
                Powersets[1] = GetSafePowerset(Archetype, Enums.ePowerSetType.Secondary, Powersets[1]);
            }

            var powersetIndexes1 = DatabaseAPI.GetPowersetIndexes(Archetype, Enums.ePowerSetType.Pool);
            var index = 0;
            Powersets[3] = GetSafePowerset(powersetIndexes1, index, Powersets[3]);
            if (powersetIndexes1.Length - 1 > index)
                ++index;
            Powersets[4] = GetSafePowerset(powersetIndexes1, index, Powersets[4]);
            if (powersetIndexes1.Length - 1 > index)
                ++index;
            Powersets[5] = GetSafePowerset(powersetIndexes1, index, Powersets[5]);
            if (powersetIndexes1.Length - 1 > index)
                ++index;
            Powersets[6] = GetSafePowerset(powersetIndexes1, index, Powersets[6]);
            var powersetIndexes2 = DatabaseAPI.GetPowersetIndexes(Archetype, Enums.ePowerSetType.Ancillary);
            Powersets[7] = powersetIndexes2.Length <= 0 ? null : powersetIndexes2[0];
            ModifyEffects = new Dictionary<string, float>();
            PoolLocked = new bool[5];
            NewBuild();
            Locked = false;
            ResetLevel();
        }

        private static IPowerset? GetSafePowerset(Archetype archetype, Enums.ePowerSetType setType, IPowerset? fallback)
        {
            return GetSafePowerset(DatabaseAPI.GetPowersetIndexes(archetype, setType), 0, fallback);
        }

        private static IPowerset? GetSafePowerset(IPowerset?[] powersets, int index, IPowerset? fallback)
        {
            if (powersets.Length == 0)
            {
                return fallback;
            }

            if (index >= 0 && index < powersets.Length)
            {
                return powersets[index];
            }

            if (fallback != null)
            {
                var match = powersets.FirstOrDefault(p => p?.nID == fallback.nID);
                if (match != null)
                {
                    return match;
                }
            }

            return powersets[0];
        }

        protected void NewBuild()
        {
            var nextBuild = new Build(DatabaseAPI.Database.Levels);
            nextBuild.CopySelectionsFrom(_currentBuild);
            _currentBuild = nextBuild;
            LastGridNormalizationResult = null;
            GridNormalizationPendingSave = false;
            LastUnresolvedBuildReferences = Array.Empty<BuildReferenceDiagnostic>();
            InherentLayout = InherentLayoutMap.Empty;
            Totals.Init();
            TotalsCapped.Init();
            RequestedLevel = -1;
            ExplicitBuildLevel = -1;
            PEnhancementsList = new List<string>();
            CurrentBuild.ActivePlannerModes.Clear();
            CurrentBuild.PlannerStateStacks.Clear();
            SeedDefaultPlannerModes();
        }

        public void ClearInvalidInherentSlots()
        {
            if (CurrentBuild?.Powers == null) return;
            CurrentBuild.ReconcileFixedSlots();
        }

        internal bool IsPlannerToggleLocked(IPower? power)
        {
            return DatabaseSessionManager.Instance.Current.RuntimePlannerState
                .IsControlForced(power, CurrentBuild);
        }

        private void SeedDefaultPlannerModes()
        {
            ApplyPlannerMode(CurrentBuild?.CombatContextState?.InCombat == true
                ? PlannerMode.Engaged
                : PlannerMode.OutOfCombat, true);
        }

        private void ApplyDerivedPlannerModeCompatibility()
        {
            if (CurrentBuild.ActivePlannerModes.Contains(PlannerMode.Engaged))
            {
                ApplyPlannerMode(PlannerMode.FastSnipe, true);
            }
        }

        /// <summary>
        /// Call this function when a power is enabled/disabled, added, or removed, including when the archetype is changed.
        /// </summary>
        private void RefreshActiveSpecial()
        {
            CurrentBuild.ActivePlannerModes.Clear();
            CurrentBuild.ActiveSourceModes.Clear();
            CurrentBuild.ActiveSourceModeFlags = Enums.eModeFlags.None;
            CurrentBuild.PlannerStateStacks.Clear();
            SeedDefaultPlannerModes();
            InherentDisplayList = new List<InherentDisplayItem>();
            PEnhancementsList = new List<string>();
            if (CurrentBuild?.Powers == null) return;

            AssassinationPlanner.Synchronize(CurrentBuild, MidsContext.Config?.CombatContextSettings.Assassination);
            OpportunityPlanner.Synchronize(CurrentBuild, MidsContext.Config?.CombatContextSettings.Opportunity);
            var runtimePlannerState = DatabaseSessionManager.Instance.Current.RuntimePlannerState;

            foreach (var power in CurrentBuild.Powers)
            {
                if (power?.Power == null)
                {
                    continue;
                }

                if (runtimePlannerState.IsExcludedPower(power.Power.FullName))
                {
                    power.StatInclude = false;
                    power.Active = false;
                    continue;
                }

                if (PowerEntry.ShouldForceAutoIncluded(power.Power))
                {
                    power.StatInclude = true;
                }

                for (var slotIndex = 0; slotIndex < power.SlotCount; slotIndex++)
                {
                    var pSlotEnh = power.Slots[slotIndex].Enhancement.Enh;
                    if (pSlotEnh == -1) continue;
                    var enhancement = DatabaseAPI.Database.Enhancements[pSlotEnh];
                    if (!PEnhancementsList.Contains(enhancement.UID))
                    {
                        PEnhancementsList.Add(enhancement.UID);
                    }
                }
            }

            RebuildActiveSourceModesAndPowerState();

            foreach (var power in CurrentBuild.Powers)
            {
                if (power?.Power == null ||
                    runtimePlannerState.IsExcludedPower(power.Power.FullName) ||
                    !power.Active) continue;

                if (power.Power.VariableEnabled)
                {
                    SyncPlannerVariableTargets(power);
                    if (power.VariableValue > 0)
                    {
                        CurrentBuild.PlannerStateStacks[power.Power.FullName] = power.VariableValue;
                    }
                    if (runtimePlannerState.TryGetActiveMode(power.Power, power.VariableValue, out var variableMode))
                    {
                        ApplyPlannerMode(variableMode, true);
                    }
                }

                foreach (var effect in power.Power.Effects ?? [])
                {
                    ApplyPlannerModeEffect(effect);
                }

                if (power.Power.ShowStatToggle &&
                    (!runtimePlannerState.IsVariablePlannerPower(power.Power.FullName) ||
                     power.VariableValue > power.Power.VariableMin) &&
                    (PlannerModeMapper.TryGetPlannerMode(power.Power.PowerName, out var plannerMode) ||
                     PlannerModeMapper.TryGetPlannerMode(power.Power.FullName?.Split('.').LastOrDefault(), out plannerMode)))
                {
                    ApplyPlannerMode(plannerMode, true);
                }
            }

            var impliedPlannerModes = CurrentBuild.Powers
                .Where(power => power?.Power is not null &&
                                power.Active &&
                                !runtimePlannerState.ContainsPayload(power.Power))
                .SelectMany(power =>
                    (power!.Power as Power)?.PlannerStateMetadata.ImpliedModes ?? [])
                .Distinct()
                .ToArray();

            foreach (var impliedMode in impliedPlannerModes)
            {
                ApplyPlannerMode(impliedMode, true);
            }

            ApplyDerivedPlannerModeCompatibility();
            SyncForcedPlannerStateValues();

            var inherentPowersList = CurrentBuild?.Powers
                .Where(p => p is { Chosen: false, Power: not null } &&
                            !runtimePlannerState.IsExcludedPower(p.Power.FullName) &&
                            !runtimePlannerState.IsCombatMeterSyncTarget(p.Power.FullName) &&
                            CurrentBuild.PowerUsed(p.Power))
                .Select(p => p.Power)
                .ToList();

            if (inherentPowersList != null)
            {
                foreach (var inherent in inherentPowersList)
                {
                    if (inherent == null)
                    {
                        continue;
                    }

                    if (inherent.InherentType == Enums.eGridType.None)
                    {
                        continue;
                    }

                    var priority = (int)Enum.Parse(typeof(Enums.eInherentOrder), inherent.InherentType.ToString());
                    InherentDisplayList.Add(new InherentDisplayItem(priority, inherent));
                }

                InherentDisplayList = new List<InherentDisplayItem>(InherentDisplayList
                    .OrderBy(x => InherentPowerOrder.IsArchetypeInherent(x.Power) ? 0 : 1)
                    .ThenBy(x => x.Priority)
                    .ThenBy(x => InherentPowerOrder.GetNamedRank(x.Power))
                    .ThenBy(x => x.Power.Level)
                    .ThenBy(x => x.Power.GetPowerSet()?.nID ?? int.MaxValue)
                    .ThenBy(x => x.Power.PowerSetIndex));
            }

            InherentLayout = InherentLayoutMap.Create(InherentDisplayList.Select(item => item.Power));
        }

        internal int GetInherentDisplayLocation(IPower? power)
        {
            return InherentLayout.GetLocation(power);
        }

        private void RebuildActiveSourceModesAndPowerState()
        {
            if (CurrentBuild?.Powers == null)
            {
                CurrentBuild.ActiveSourceModes.Clear();
                CurrentBuild.ActiveSourceModeFlags = Enums.eModeFlags.None;
                return;
            }

            const int maxPasses = 8;
            var maxLevel = CurrentBuild.GetMaxLevel();
            var runtimePlannerState = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            var sourceModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sourceModeFlags = Enums.eModeFlags.None;

            for (var pass = 0; pass < maxPasses; pass++)
            {
                var snapshot = BuildConditionSnapshot.Create(CurrentBuild, sourceModes, sourceModeFlags);
                var nextActiveStates = new Dictionary<int, bool>();
                foreach (var powerEntry in CurrentBuild.Powers.Where(powerEntry => powerEntry?.Power != null))
                {
                    var power = powerEntry!.Power;
                    var included = powerEntry.StatInclude ||
                                   runtimePlannerState.IsControlForced(power, CurrentBuild);
                    var isActive = runtimePlannerState.ContainsPayload(power)
                        ? included && runtimePlannerState.IsPayloadActive(power, CurrentBuild)
                        : included &&
                          CurrentBuild.MeetsActivationRequirement(power, maxLevel, snapshot) &&
                          SourceModesAllowPower(power, sourceModes, sourceModeFlags);
                    nextActiveStates[power.StaticIndex] = isActive;
                }

                var nextSourceModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var nextSourceModeFlags = Enums.eModeFlags.None;
                foreach (var powerEntry in CurrentBuild.Powers.Where(powerEntry => powerEntry?.Power != null))
                {
                    if (!nextActiveStates.TryGetValue(powerEntry!.Power.StaticIndex, out var isActive) || !isActive)
                    {
                        continue;
                    }

                    if (runtimePlannerState.ContainsControl(powerEntry.Power) ||
                        runtimePlannerState.ContainsPayload(powerEntry.Power))
                    {
                        continue;
                    }

                    foreach (var effect in powerEntry.Power.Effects ?? [])
                    {
                        ApplySourceModeEffect(effect, nextSourceModes, ref nextSourceModeFlags);
                    }
                }

                var activeChanged = false;
                foreach (var powerEntry in CurrentBuild.Powers.Where(powerEntry => powerEntry?.Power != null))
                {
                    var isActive = nextActiveStates.TryGetValue(powerEntry!.Power.StaticIndex, out var nextActive) && nextActive;
                    if (powerEntry.Active != isActive)
                    {
                        activeChanged = true;
                    }

                    powerEntry.Active = isActive;
                }

                var sourceChanged = sourceModeFlags != nextSourceModeFlags ||
                                    !sourceModes.SetEquals(nextSourceModes);
                sourceModes = nextSourceModes;
                sourceModeFlags = nextSourceModeFlags;

                if (!activeChanged && !sourceChanged)
                {
                    break;
                }
            }

            CurrentBuild.ActiveSourceModes.Clear();
            foreach (var mode in sourceModes.OrderBy(mode => mode, StringComparer.OrdinalIgnoreCase))
            {
                CurrentBuild.ActiveSourceModes.Add(mode);
            }

            CurrentBuild.ActiveSourceModeFlags = sourceModeFlags;
        }

        private static bool SourceModesAllowPower(
            IPower power,
            IReadOnlyCollection<string> activeSourceModes,
            Enums.eModeFlags activeSourceModeFlags)
        {
            GetPowerModeRequirements(
                power,
                out var requiredModes,
                out var disallowedModes,
                out var suspendedModes,
                out var requiredFlags,
                out var disallowedFlags);

            var allowed = requiredModes.Length == 0 && requiredFlags == Enums.eModeFlags.None;
            if (!allowed)
            {
                allowed = requiredModes.Any(mode => OmniModeMapper.ModeMatches(mode, activeSourceModes, activeSourceModeFlags)) ||
                          (requiredFlags != Enums.eModeFlags.None && (activeSourceModeFlags & requiredFlags) != Enums.eModeFlags.None);
            }

            if (!allowed)
            {
                return false;
            }

            if (suspendedModes.Any(mode =>
                    OmniModeMapper.ModeMatches(mode, activeSourceModes, activeSourceModeFlags)))
            {
                return false;
            }

            var disallowedByMode = disallowedModes.Any(mode => OmniModeMapper.ModeMatches(mode, activeSourceModes, activeSourceModeFlags));
            if (disallowedByMode)
            {
                return false;
            }

            return disallowedFlags == Enums.eModeFlags.None ||
                   (activeSourceModeFlags & disallowedFlags) == Enums.eModeFlags.None;
        }

        internal string GetSourceModeGateReason(IPower? power)
        {
            if (power == null)
            {
                return string.Empty;
            }

            GetPowerModeRequirements(
                power,
                out var requiredModes,
                out var disallowedModes,
                out var suspendedModes,
                out var requiredFlags,
                out var disallowedFlags);

            if ((requiredModes.Length > 0 || requiredFlags != Enums.eModeFlags.None) &&
                !requiredModes.Any(mode => OmniModeMapper.ModeMatches(mode, CurrentBuild.ActiveSourceModes, CurrentBuild.ActiveSourceModeFlags)) &&
                (requiredFlags == Enums.eModeFlags.None || (CurrentBuild.ActiveSourceModeFlags & requiredFlags) == Enums.eModeFlags.None))
            {
                var requirementText = requiredModes.Length > 0
                    ? string.Join(", ", requiredModes)
                    : requiredFlags.ToString();
                return $"Requires source mode: {requirementText}";
            }

            var suspendedMode = suspendedModes.FirstOrDefault(mode =>
                OmniModeMapper.ModeMatches(mode, CurrentBuild.ActiveSourceModes, CurrentBuild.ActiveSourceModeFlags));
            if (!string.IsNullOrWhiteSpace(suspendedMode))
            {
                return $"Suspended by source mode: {suspendedMode}";
            }

            var blockedMode = disallowedModes.FirstOrDefault(mode => OmniModeMapper.ModeMatches(mode, CurrentBuild.ActiveSourceModes, CurrentBuild.ActiveSourceModeFlags));
            if (!string.IsNullOrWhiteSpace(blockedMode))
            {
                return $"Blocked by source mode: {blockedMode}";
            }

            if (disallowedFlags != Enums.eModeFlags.None)
            {
                var matchedFlags = CurrentBuild.ActiveSourceModeFlags & disallowedFlags;
                if (matchedFlags != Enums.eModeFlags.None)
                {
                    return $"Blocked by source mode: {matchedFlags}";
                }
            }

            return string.Empty;
        }

        private static void GetPowerModeRequirements(
            IPower power,
            out string[] requiredModes,
            out string[] disallowedModes,
            out string[] suspendedModes,
            out Enums.eModeFlags requiredFlags,
            out Enums.eModeFlags disallowedFlags)
        {
            requiredModes = power is Power concretePower && concretePower.OmniRequiredModesRaw.Length > 0
                ? concretePower.OmniRequiredModesRaw
                : [];
            disallowedModes = power is Power disallowedPower && disallowedPower.OmniDisallowedModesRaw.Length > 0
                ? disallowedPower.OmniDisallowedModesRaw
                : [];
            suspendedModes = power is Power suspendedPower && suspendedPower.OmniSuspendedModesRaw.Length > 0
                ? suspendedPower.OmniSuspendedModesRaw
                : [];
            requiredFlags = power.ModesRequired;
            disallowedFlags = power.ModesDisallowed;
        }

        private static void ApplySourceModeEffect(
            IEffect? effect,
            HashSet<string> activeSourceModes,
            ref Enums.eModeFlags activeSourceModeFlags)
        {
            if (effect?.EffectType is not (Enums.eEffectType.SetMode or Enums.eEffectType.UnsetMode))
            {
                return;
            }

            if (!TryResolveSourceMode(effect, out var modeName, out var modeFlag))
            {
                return;
            }

            var enabled = effect.EffectType == Enums.eEffectType.SetMode;
            ApplySourceMode(modeName, modeFlag, enabled, activeSourceModes, ref activeSourceModeFlags);
        }

        private static bool TryResolveSourceMode(IEffect effect, out string modeName, out Enums.eModeFlags modeFlag)
        {
            modeName = string.Empty;
            modeFlag = effect.ModeFlag;

            if (!string.IsNullOrWhiteSpace(effect.ModeName))
            {
                var normalized = OmniModeMapper.Normalize(effect.ModeName);
                if (OmniModeMapper.IsPlannerOnlyMode(normalized))
                {
                    return false;
                }

                modeName = normalized;
                if (OmniModeMapper.TryToFlag(normalized, out var resolvedFlag))
                {
                    modeFlag = resolvedFlag;
                }
            }

            if (string.IsNullOrWhiteSpace(modeName) && modeFlag != Enums.eModeFlags.None)
            {
                modeName = OmniModeMapper.PrimaryNameForFlag(modeFlag);
            }

            return !string.IsNullOrWhiteSpace(modeName) || modeFlag != Enums.eModeFlags.None;
        }

        private static void ApplySourceMode(
            string modeName,
            Enums.eModeFlags modeFlag,
            bool enabled,
            HashSet<string> activeSourceModes,
            ref Enums.eModeFlags activeSourceModeFlags)
        {
            if (!string.IsNullOrWhiteSpace(modeName))
            {
                if (enabled)
                {
                    activeSourceModes.Add(modeName);
                }
                else
                {
                    activeSourceModes.Remove(modeName);
                }
            }

            if (modeFlag == Enums.eModeFlags.None)
            {
                return;
            }

            if (enabled)
            {
                activeSourceModeFlags |= modeFlag;
            }
            else
            {
                activeSourceModeFlags &= ~modeFlag;
            }
        }

        protected void ReadMetadata(string buildText)
        {
            var tags = new List<string> { "comment", "enhobtained" };

            var metadata = MidsCharacterFileFormat.ReadMetadata(tags, buildText);

            foreach (var tag in tags)
            {
                if (!metadata.ContainsKey(tag))
                {
                    continue;
                }

                switch (tag)
                {
                    case "comment":
                        Comment = metadata[tag];
                        break;

                    case "enhobtained":
                        var obtainedSlots = metadata[tag];
                        var n = obtainedSlots.Length;
                        var k = 0;

                        for (var i = 0; i < CurrentBuild.Powers.Count; i++)
                        {
                            if (CurrentBuild.Powers[i].Power == null)
                            {
                                continue;
                            }

                            for (var j = 0; j < CurrentBuild.Powers[i].Slots.Length; j++)
                            {
                                if (k < n)
                                {
                                    var obtained = obtainedSlots[k] == '1';
                                    CurrentBuild.Powers[i].Slots[j].Enhancement.Obtained = obtained;
                                    CurrentBuild.Powers[i].Slots[j].FlippedEnhancement.Obtained = obtained;

                                    k++;
                                }
                                else
                                {
                                    CurrentBuild.Powers[i].Slots[j].Enhancement.Obtained = false;
                                    CurrentBuild.Powers[i].Slots[j].FlippedEnhancement.Obtained = false;
                                }
                            }
                        }

                        break;
                }
            }
        }

        public void Validate()
        {
            NormalizeSelectablePowerSets();
            CurrentBuild?.Validate();
            CurrentBuild?.GenerateSetBonusData();
            RefreshActiveSpecial();
        }

        internal void RefreshPlannerState()
        {
            RefreshActiveSpecial();
        }

        internal void RefreshPlannerState(IPower? changedControl)
        {
            var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            var changedEntry = CurrentBuild?.Powers?.FirstOrDefault(entry =>
                entry?.Power?.StaticIndex == changedControl?.StaticIndex);
            if (changedEntry != null)
            {
                SyncPlannerVariableTargets(changedEntry);
            }
            if (runtime.TryRefreshAffectedFamily(CurrentBuild, changedControl))
                return;
            RefreshActiveSpecial();
        }

        internal void QueuePersistedPlannerControls(IEnumerable<PersistedPlannerControlState> controls)
        {
            _pendingPlannerControls = controls.ToArray();
        }

        internal void ApplyPendingPlannerControls()
        {
            if (CurrentBuild == null || _pendingPlannerControls.Count == 0)
            {
                _pendingPlannerControls = [];
                return;
            }

            var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            foreach (var state in _pendingPlannerControls)
            {
                var control = runtime.Controls.FirstOrDefault(candidate =>
                    (!string.IsNullOrWhiteSpace(state.PowerKey) &&
                     candidate.Definition.PowerKey.Equals(state.PowerKey, StringComparison.OrdinalIgnoreCase)) ||
                    candidate.Power.FullName.Equals(state.PowerName, StringComparison.OrdinalIgnoreCase));
                if (control == null)
                {
                    continue;
                }

                var entry = CurrentBuild.Powers.FirstOrDefault(candidate =>
                    candidate?.Power?.StaticIndex == control.Power.StaticIndex);
                if (entry == null)
                {
                    continue;
                }

                entry.StatInclude = state.StatInclude;
                entry.VariableValue = state.VariableValue;
            }

            _pendingPlannerControls = [];
            RefreshActiveSpecial();
        }

        /// <summary>
        /// Returns true if there is a clash between two chosen powersets.
        /// </summary>
        /// <param name="nIDPower"></param>
        /// <returns></returns>
        protected bool PowersetMutexClash(int nIDPower)
        {
            //Returns true if there's a clash.
            var powerSetId = DatabaseAPI.Database.Power[nIDPower].PowerSetID;

            Enums.PowersetType powersetType;

            //Only check the one set (ie, if power is in primary, we check secondary)
            switch (DatabaseAPI.Database.Powersets[powerSetId].SetType)
            {
                case Enums.ePowerSetType.Primary:
                    powersetType = Enums.PowersetType.Secondary;
                    break;
                case Enums.ePowerSetType.Secondary:
                    powersetType = Enums.PowersetType.Primary;
                    break;
                case Enums.ePowerSetType.Ancillary:
                    powersetType = Enums.PowersetType.Ancillary;
                    break;
                default:
                    return false;
            }

            var psID = Powersets[(int)powersetType] == null ? -1 : Powersets[(int)powersetType].nID;

            if (powersetType == Enums.PowersetType.None)
                return false;
            if (DatabaseAPI.Database.Powersets[powerSetId].nIDMutexSets.Any(t => t == psID))
            {
                // Powerset combination is denied
                return true;
            }

            if (Powersets[(int)powersetType] == null)
                return false;

            return Powersets[(int)powersetType].nIDMutexSets
                .Where(t => Powersets[(int)powersetType] != null).Any(t => t == powerSetId);
        }

        private void CheckAncillaryPowerSet()
        {
            var powersetIndexes = DatabaseAPI.GetPowersetIndexes(Archetype, Enums.ePowerSetType.Ancillary);
            if (powersetIndexes.Length == 0)
            {
                Powersets[7] = null;
            }
            else
            {
                Powersets[7] = powersetIndexes.FirstOrDefault(candidate =>
                                   candidate?.nID == Powersets[7]?.nID) ??
                               powersetIndexes[0];
            }
        }

        internal void NormalizeSelectablePowerSets()
        {
            if (Powersets.Length < 8)
            {
                var resizedPowersets = Powersets;
                Array.Resize(ref resizedPowersets, 8);
                Powersets = resizedPowersets;
            }

            var poolCandidates = DatabaseAPI
                .GetPowersetIndexes(Archetype, Enums.ePowerSetType.Pool)
                .Where(candidate => candidate != null)
                .GroupBy(candidate => candidate.nID)
                .Select(group => group.First())
                .ToArray();
            var assignedPoolIds = new HashSet<int>();

            for (var slot = 3; slot <= 6; slot++)
            {
                var current = Powersets[slot];
                var canonicalCurrent = current == null
                    ? null
                    : poolCandidates.FirstOrDefault(candidate => candidate.nID == current.nID);
                if (canonicalCurrent != null && assignedPoolIds.Add(canonicalCurrent.nID))
                {
                    Powersets[slot] = canonicalCurrent;
                    continue;
                }

                var replacement = poolCandidates.FirstOrDefault(candidate =>
                    !assignedPoolIds.Contains(candidate.nID));
                Powersets[slot] = replacement;
                if (replacement != null)
                {
                    assignedPoolIds.Add(replacement.nID);
                }
            }

            CheckAncillaryPowerSet();
        }

        private IEnumerable<int> PoolGetAvailable(int iPool)
        {
            var powersetIndexes = DatabaseAPI.GetPowersetIndexes(Archetype, Enums.ePowerSetType.Pool);
            var intList = new List<int>();
            foreach (var index1 in powersetIndexes)
            {
                var available = false;
                for (var index2 = 3; index2 <= 6; ++index2)
                {
                    if (index2 == iPool || !(PoolLocked[index2 - 3] && index1.nID == Powersets[index2].nID))
                    {
                        available = true;
                    }
                }

                if (available)
                {
                    intList.Add(index1.nID);
                }
            }

            return intList;
        }

        public int PoolToComboID(int iPool, int index)
        {
            var available = PoolGetAvailable(iPool);
            var num1 = -1;
            foreach (var num2 in available)
            {
                ++num1;
                if (num2 == index)
                {
                    return num1;
                }
            }

            return 0;
        }

        public IReadOnlyList<int> GetAvailablePools(int poolSlot)
        {
            // A pool can occupy only one serialized slot. The UI may still add
            // the current slot's loaded identity while synchronizing a build.
            var selectedElsewhere = new HashSet<int>(
                from slot in Enumerable.Range(3, 4)
                where slot != poolSlot && Powersets[slot] != null
                select Powersets[slot]!.nID
            );

            return DatabaseAPI
                .GetPowersetIndexes(Archetype, Enums.ePowerSetType.Pool)
                .Where(candidate => !selectedElsewhere.Contains(candidate.nID))
                .Select(candidate => candidate.nID)
                .ToArray();
        }

        public int PoolToDropDownIndex(int poolSlot, int powersetId)
        {
            int index = 0;
            foreach (int id in GetAvailablePools(poolSlot))
            {
                if (id == powersetId)
                    return index;
                index++;
            }
            return 0;
        }

        public static PopUp.PopupData PopEnhInfo(I9Slot iSlot, int iLevel = -1, PowerEntry? powerEntry = null)
        {
            var popupData1 = new PopUp.PopupData { Compact = true, EnhancementIcon = iSlot.Enh >= 0 ? iSlot.Enh : null };
            var index1 = popupData1.Add();
            var matchingSlotIndex = powerEntry == null
                ? -1
                : Array.FindIndex(powerEntry.Slots, slot => ReferenceEquals(slot.Enhancement, iSlot));
            var isFixedSlot = matchingSlotIndex >= 0 &&
                              powerEntry!.Slots[matchingSlotIndex].Source == SlotSourceKind.Granted;
            if (iSlot.Enh < 0)
            {
                popupData1.Sections[index1].Add("Empty Slot", PopUp.Colors.Disabled, 1.25f);
                if (iLevel > -1)
                {
                    popupData1.Sections[index1].Add($"Slot placed at level: {iLevel + 1}", PopUp.Colors.Text);
                    if (isFixedSlot)
                    {
                        popupData1.Sections[index1].Add(
                            $"Provider-granted fixed slot ({DatabaseAPI.GetDataProviderId()}). It does not use the purchased-slot budget and cannot be moved or removed.",
                            PopUp.Colors.Effect);
                    }
                }

                var index2 = popupData1.Add();
                popupData1.Sections[index2].Add("Right-Click to place an enhancement.", PopUp.Colors.Disabled, 1f, FontStyle.Bold | FontStyle.Italic);
                if (!isFixedSlot)
                {
                    popupData1.Sections[index2].Add("Shift-Click to move this slot.", PopUp.Colors.Disabled, 1f, FontStyle.Bold | FontStyle.Italic);
                }

                return popupData1;
            }

            var enhancement = DatabaseAPI.Database.Enhancements[iSlot.Enh];
            switch (enhancement.TypeID)
            {
                case Enums.eType.Normal:
                    popupData1.Sections[index1].Add(DatabaseAPI.GetEnhancementDisplayName(iSlot, includeFlavor: true), PopUp.Colors.Title, 1.25f);
                    break;
                case Enums.eType.SpecialO:
                    popupData1.Sections[index1].Add(enhancement.Name, PopUp.Colors.Title, 1.25f);
                    break;
                case Enums.eType.InventO:
                    popupData1.Sections[index1].Add($"Invention: {enhancement.Name}", PopUp.Colors.Title, 1.25f);
                    break;
                case Enums.eType.SetO:
                    var iColor = PopUp.Colors.Title;
                    if (DatabaseAPI.TryGetEnhancementResolvedRarity(iSlot.Enh, out var enhancementRarity))
                    {
                        iColor = GetPopupRarityColor(enhancementRarity);
                    }

                    popupData1.Sections[index1].Add(BuildSetEnhancementPopupTitle(enhancement), iColor, 1.25f);
                    break;
            }

            switch (enhancement.TypeID)
            {
                case Enums.eType.Normal:
                    popupData1.Sections[index1].Add(iSlot.GetEnhancementString(), Color.FromArgb(0, 255, 0));
                    break;
                case Enums.eType.InventO when EnhancementLevelPolicy.UsesEarnedLevel(enhancement):
                case Enums.eType.SetO when EnhancementLevelPolicy.UsesEarnedLevel(enhancement):
                    var effectiveLevel = EnhancementLevelPolicy.ResolveIoLevel(
                        enhancement,
                        iSlot.IOLevel,
                        PlannerLevelContext.Current,
                        DatabaseAPI.Database.MultIO.Length) + 1;
                    popupData1.Sections[index1].Add(
                        $"Attuned • Effective enhancement level {effectiveLevel} at the current planner level; scales with earned level",
                        PopUp.Colors.Invention);
                    break;
                case Enums.eType.InventO:
                    popupData1.Sections[index1].Add($"Invention Level: {iSlot.IOLevel + 1}{iSlot.GetRelativeString(false)} - {iSlot.GetEnhancementString()}", PopUp.Colors.Invention);
                    break;
                case Enums.eType.SpecialO:
                    popupData1.Sections[index1].Add(iSlot.GetEnhancementString(), Color.Yellow);
                    break;
                case Enums.eType.SetO:
                    popupData1.Sections[index1].Add($"Crafted • Invention Level: {iSlot.IOLevel + 1}{iSlot.GetRelativeString(false)}", PopUp.Colors.Invention);
                    break;
            }

            if (iLevel > -1)
            {
                popupData1.Sections[index1].Add($"Slot placed at level: {iLevel + 1}", PopUp.Colors.Text);
            }
            if (isFixedSlot)
            {
                popupData1.Sections[index1].Add(
                    $"Provider-granted fixed slot ({DatabaseAPI.GetDataProviderId()}). It does not use the purchased-slot budget and cannot be moved or removed.",
                    PopUp.Colors.Effect);
            }

            var resolvedDescription = iSlot.GetResolvedEnhancementDescription();
            index1 = popupData1.Add(new PopUp.Section { Heading = "DETAILS" });
            if (enhancement.Unique && !ContainsUniqueRestrictionText(resolvedDescription))
            {
                popupData1.Sections[index1].Add("This enhancement is Unique. No more than one enhancement of this type can be slotted by a character.", PopUp.Colors.Text, 0.9f);
            }

            if (!string.IsNullOrWhiteSpace(resolvedDescription))
            {
                popupData1.Sections[index1].Add(resolvedDescription, PopUp.Colors.Title);
            }

            var enhStringLong = iSlot.GetEnhancementStringLong();
            if (enhancement.UID.Contains("Assassins_Mark"))
            {
                enhStringLong = Regex.Replace(enhStringLong, @"(([\s]*)([0-9\.\%]+) RechargePower([0-9a-zA-Z\%\.\(\) ]+)[\r\n]*)+", "\r\n$2RechargePower(Stalker's Build Ups)\r\n");
            }

            if (!string.IsNullOrWhiteSpace(enhStringLong))
            {
                var index4 = popupData1.Add(new PopUp.Section { Heading = "ENHANCEMENT EFFECTS" });
                var strArray3 = enhStringLong.Replace("\r\n", "\n").Split('\n');
                foreach (var s in strArray3.Where(line => !string.IsNullOrWhiteSpace(line)))
                {
                    var strArray2 = !enhancement.HasPowerEffect
                        ? BreakByBracket(s)
                        : [s, string.Empty];

                    popupData1.Sections[index4].Add(strArray2[0], Color.FromArgb(0, 255, 0), strArray2[1], Color.FromArgb(0, 255, 0), 0.9f);
                }
            }

            if (!MidsContext.Config.PopupRecipes)
            {
                if (enhancement.TypeID != Enums.eType.SetO)
                {
                    return popupData1;
                }

                var index3 = popupData1.Add();
                popupData1.Sections[index3].Add($"Set Type: {DatabaseAPI.GetSetTypeByIndex(DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].SetType).Name}", PopUp.Colors.Invention);
                //popupData1.Sections[index3].Add("Set Type: " + DatabaseAPI.Database.SetTypeStringLong[DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].SetType], PopUp.Colors.Invention);
                var levelMin = DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].LevelMin + 1;
                var levelMax = DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].LevelMax + 1;
                popupData1.Sections[index3]
                    .Add(
                        levelMin == levelMax
                            ? $"Set Level: {levelMin}"
                            : $"Set Level Range: {levelMin} to {levelMax}",
                        PopUp.Colors.Text);
                var pieces = PopSetEnhList(enhancement.nIDSet, powerEntry)!;
                popupData1.Add(new PopUp.Section
                {
                    Heading = pieces.Heading,
                    PiecesSlotted = pieces.PiecesSlotted,
                    PieceCount = pieces.PieceCount,
                    Content = [new PopUp.StringValue { Text = string.Empty }]
                });
                AppendPopupSetBonuses(ref popupData1, enhancement.nIDSet, powerEntry);
                // Keep the compact bonus preview first. Full source descriptions and the piece checklist
                // flow after it (into the adjacent column when needed), never disappear behind an ellipsis.
                var details = popupData1.Sections.Where(s => s.Heading == "DETAILS").ToArray();
                popupData1.Sections = popupData1.Sections.Where(s => s.Heading != "DETAILS").ToArray();
                if (!enhancement.HasEnhEffect && popupData1.Sections.Any(s => s.Heading == "GLOBALS"))
                    popupData1.Sections = popupData1.Sections.Where(s => s.Heading != "ENHANCEMENT EFFECTS").ToArray();
                foreach (var section in details) popupData1.Add(section);
                pieces.Heading = "SET PIECES";
                pieces.PiecesSlotted = null;
                popupData1.Add(pieces);
            }
            else if (enhancement.TypeID is Enums.eType.SetO or Enums.eType.InventO)
            {
                popupData1.Add(PopRecipeInfo(enhancement.RecipeIDX, iSlot.IOLevel, iSlot.RelativeLevel));
            }

            return popupData1;
        }

        public int GetFirstAvailablePowerIndex(int iLevel = 0)
        {
            for (var index = 0; index < Math.Min(CurrentBuild.Powers.Count, CurrentBuild.LastPower + 1); index++)
            {
                if (CurrentBuild.Powers[index].NIDPowerset < 0 && CurrentBuild.Powers[index].Level >= iLevel)
                {
                    return index;
                }
            }

            return -1;
        }

        public int SlotCheck(PowerEntry power)
        {
            if (power.Power == null || !CanPlaceSlot || power.SlotCount > 5)
                return -1;
            if (!DatabaseAPI.Database.Power[power.NIDPower].Slottable)
            {
                return -1;
            }

            var iLevel = power.Level;
            if (DatabaseAPI.Database.Power[power.NIDPower].AllowFrontLoading)
            {
                iLevel = 0;
            }

            var firstAvailable = CurrentBuild.GetFirstAvailableSlotLevel(iLevel);

            return firstAvailable;
        }

        public int[] GetSlotCounts()
        {
            if (MidsContext.Config.BuildMode is Enums.dmModes.Normal or Enums.dmModes.Respec)
            {
                return
                [
                    Build.PurchasedSlotsAvailable - CurrentBuild.BoughtSlotsPlaced,
                    CurrentBuild.BoughtSlotsPlaced
                ];
            }

            var numArray = new int[2];
            for (var level = 0; level < DatabaseAPI.Database.Levels.Length; ++level)
            {
                if (DatabaseAPI.Database.Levels[level].Slots <= 0)
                    continue;
                var num = CurrentBuild.SlotsPlacedAtLevel(level);
                numArray[0] += DatabaseAPI.Database.Levels[level].Slots - num;
                numArray[1] += num;
            }

            return numArray;
        }

        public int[] GetSlotCounts(int level)
        {
            if (MidsContext.Config.BuildMode is Enums.dmModes.Normal or Enums.dmModes.Respec)
            {
                return
                [
                    Build.PurchasedSlotsAvailable - CurrentBuild.BoughtSlotsPlaced,
                    CurrentBuild.BoughtSlotsPlaced
                ];
            }

            var numArray = new int[2];

            var numTaken = SlotLevelQueue.GetNumSlotsBeforeLevel(level) + CurrentBuild.SlotsPlacedAtLevel(level);
            var numTotal = DatabaseAPI.Database.Levels.Sum(e => e.Slots);

            numArray[0] = numTotal - numTaken;
            numArray[1] = numTaken;

            return numArray;
        }

        private static string[] BreakByNewLine(string iString)
        {
            iString = iString.Replace('\n', '^');
            return iString.Split('^');
        }

        private static string[] BreakByBracket(string iString)
        {
            string[] strArray1 = { iString, string.Empty };
            if (ShouldKeepEffectVectorInline(iString) || !ShouldSplitByBracket(iString))
            {
                return strArray1;
            }

            var length = iString.IndexOf(" (", StringComparison.Ordinal);
            string[] strArray2;
            if (length < 0)
            {
                strArray2 = strArray1;
            }
            else
            {
                strArray1[0] = iString.Substring(0, length) + ":";
                if (iString.Length - (length + 1) > 0)
                {
                    strArray1[1] = iString.Substring(length + 1).Replace("(", "").Replace(")", "");
                }

                strArray2 = strArray1;
            }

            return strArray2;
        }

        private static string BuildSetEnhancementPopupTitle(IEnhancement enhancement)
        {
            var setName = DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].DisplayName;
            if (enhancement.Name.StartsWith($"{setName}:", StringComparison.OrdinalIgnoreCase))
            {
                return enhancement.Name;
            }

            return $"{setName}: {enhancement.Name}";
        }

        private static Color GetPopupRarityColor(Recipe.RecipeRarity rarity)
        {
            return rarity switch
            {
                Recipe.RecipeRarity.Common => PopUp.Colors.Common,
                Recipe.RecipeRarity.Uncommon => PopUp.Colors.Uncommon,
                Recipe.RecipeRarity.Rare => PopUp.Colors.Rare,
                Recipe.RecipeRarity.UltraRare => PopUp.Colors.UltraRare,
                _ => PopUp.Colors.Title
            };
        }

        private static bool ContainsUniqueRestrictionText(string? description)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                return false;
            }

            return description.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) ||
                   description.Contains("No more than 1 enhancement of this type", StringComparison.OrdinalIgnoreCase) ||
                   description.Contains("No more than one enhancement of this type", StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyPlannerModeEffect(IEffect effect)
        {
            if (effect.EffectType is not (Enums.eEffectType.SetMode or Enums.eEffectType.UnsetMode))
            {
                return;
            }

            if (!PlannerModeMapper.TryGetPlannerMode(effect.ModeName, out var mode) &&
                !PlannerModeMapper.TryGetPlannerMode(effect.ModeFlag.ToString(), out mode))
            {
                return;
            }

            ApplyPlannerMode(mode, effect.EffectType == Enums.eEffectType.SetMode);
        }

        private void ApplyPlannerMode(PlannerMode mode, bool enabled)
        {
            if (enabled)
            {
                ClearExclusivePlannerModeFamily(mode);
            }

            if (enabled)
            {
                CurrentBuild.ActivePlannerModes.Add(mode);
            }
            else
            {
                CurrentBuild.ActivePlannerModes.Remove(mode);
            }

            // Domination has two historical names for the same active state. The other
            // mode-derived levels and form are read directly from the owning Build.
            var pairedMode = mode switch
            {
                PlannerMode.Domination => PlannerMode.DominationActive,
                PlannerMode.DominationActive => PlannerMode.Domination,
                _ => PlannerMode.None
            };
            if (pairedMode != PlannerMode.None)
            {
                if (enabled)
                    CurrentBuild.ActivePlannerModes.Add(pairedMode);
                else
                    CurrentBuild.ActivePlannerModes.Remove(pairedMode);
            }
        }

        private void SyncForcedPlannerStateValues()
        {
            var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            foreach (var state in runtime.EvaluateVariableStates(
                         CurrentBuild,
                         mode => CurrentBuild.ActivePlannerModes.Contains(mode)))
                CurrentBuild.PlannerStateStacks[state.Key] = state.Value;
        }

        private void SyncPlannerVariableTargets(PowerEntry powerEntry)
        {
            if (CurrentBuild?.Powers == null || powerEntry?.Power == null)
            {
                return;
            }
            var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            if (!runtime.TryGetVariableSyncTargets(powerEntry.Power.FullName, out var syncTargets))
                return;

            foreach (var targetFullName in syncTargets)
            {
                var targetEntry = CurrentBuild.Powers.FirstOrDefault(entry =>
                    entry?.Power?.FullName.Equals(targetFullName, StringComparison.OrdinalIgnoreCase) == true);

                if (targetEntry?.Power == null)
                {
                    continue;
                }

                targetEntry.VariableValue = powerEntry.VariableValue;
                targetEntry.StatInclude = powerEntry.VariableValue > 0 || targetEntry.Power.AlwaysToggle;
                CurrentBuild.PlannerStateStacks[targetEntry.Power.FullName] = powerEntry.VariableValue;
            }

        }

        private void ClearExclusivePlannerModeFamily(PlannerMode activeMode)
        {
            if (!DatabaseSessionManager.Instance.Current.RuntimePlannerState.TryGetExclusiveModeFamily(
                    activeMode,
                    out var familyModes))
            {
                return;
            }

            foreach (var siblingMode in familyModes)
            {
                if (siblingMode != activeMode)
                {
                    CurrentBuild.ActivePlannerModes.Remove(siblingMode);
                }
            }
        }

        private static bool ShouldKeepEffectVectorInline(string value)
        {
            return value.Contains("DamageBuff (", StringComparison.Ordinal) ||
                   value.Contains("Damage Buff (", StringComparison.Ordinal) ||
                   value.Contains("Damage (", StringComparison.Ordinal);
        }

        private static bool ShouldSplitByBracket(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            if (!Regex.IsMatch(value, @"^[^(]+\([^()]+\)$"))
            {
                return false;
            }

            return value.Contains(" enhancement (Sched.", StringComparison.Ordinal) ||
                   Regex.IsMatch(value, @"^[^:]+ \((?:Mag|PPM|Chance|[\d\.]+%|Sched\.)", RegexOptions.IgnoreCase);
        }

        internal static void AppendPopupSetBonuses(ref PopUp.PopupData data, int sIdx, PowerEntry? power, bool earnedOnly = false)
        {
            if (sIdx < 0 || sIdx >= DatabaseAPI.Database.EnhancementSets.Count) return;
            var set = DatabaseAPI.Database.EnhancementSets[sIdx];
            var used = (power?.Slots ?? []).Select(s => s.Enhancement.Enh)
                .Where(i => i >= 0 && i < DatabaseAPI.Database.Enhancements.Length && DatabaseAPI.Database.Enhancements[i].nIDSet == sIdx).ToArray();
            var pieceCount = DatabaseAPI.CountDistinctVisibleSetPieces(sIdx, used);
            var eligibleOwner = power != null && power.Level <= MidsContext.Config.ForceLevel;
            var pvp = MidsContext.Config.Inc.DisablePvE;
            var counts = GetPopupBonusSourceCounts(MidsContext.Character?.CurrentBuild);
            var ordinary = new PopUp.Section { Heading = "SET BONUSES", Caption = "Rule of Five" };
            var pvpOnly = new PopUp.Section { Heading = "PVP SET BONUSES", Caption = pvp ? "Rule of Five" : "Inactive in PvE" };
            var globals = new PopUp.Section { Heading = "GLOBALS" };
            if (earnedOnly)
            {
                ordinary.Add($"{set.DisplayName} • {pieceCount}/{DatabaseAPI.GetVisibleSetPieceCount(sIdx)}", PopUp.Colors.Title);
            }

            void AddBonus(PopUp.Section section, int nid, string prefix, bool active, bool track)
            {
                var text = EnhancementSet.GetPopupPowerEffectString(nid);
                if (string.IsNullOrWhiteSpace(text)) return;
                if (earnedOnly && ReferenceEquals(section, globals) && section.Content is not { Length: > 0 })
                    section.Add($"{set.DisplayName} • {pieceCount}/{DatabaseAPI.GetVisibleSetPieceCount(sIdx)}", PopUp.Colors.Title);
                section.Add($"{prefix} {text}", active ? PopUp.Colors.Effect : PopUp.Colors.Disabled, 1f, FontStyle.Regular);
                if (active && track && power != null)
                {
                    section.Content![^1].BonusSources = counts.GetValueOrDefault(nid);
                    section.Content[^1].BonusLimit = 5;
                }
            }

            for (var i = 0; i < set.Bonus.Length; i++)
            {
                var bonus = set.Bonus[i];
                var earned = pieceCount >= bonus.Slotted;
                if (earnedOnly && !earned) continue;
                var mode = set.GetEffectiveBonusPvMode(i, false);
                var active = eligibleOwner && earned && set.BonusAppliesInContext(i, false, pvp) && !MidsContext.Config.I9.IgnoreSetBonusFX;
                foreach (var nid in (bonus.Index ?? []).Where(n => n >= 0 && n < DatabaseAPI.Database.Power.Length).Distinct())
                {
                    var group = EnhancementSet.GetPopupBonusGroup(nid, mode);
                    var section = group == Enums.ePvX.PvP ? pvpOnly : ordinary;
                    if (group == Enums.ePvX.Any && mode == Enums.ePvX.PvP && !pvp)
                        section.Caption = "Package: PvP-only";
                    AddBonus(section, nid, $"({bonus.Slotted})", active, true);
                }
                // Preserve authored custom descriptions when no linked source is available; no guessed counter.
                if (!(bonus.Index ?? []).Any(n => n >= 0) && !string.IsNullOrWhiteSpace(bonus.AltString))
                    (mode == Enums.ePvX.PvP ? pvpOnly : ordinary).Add($"({bonus.Slotted}) {bonus.AltString}", active ? PopUp.Colors.Effect : PopUp.Colors.Disabled);
            }

            var seenGlobals = new HashSet<int>();
            foreach (var piece in DatabaseAPI.GetEnhancementSetProjection(sIdx).VisiblePieces)
            {
                var raw = DatabaseAPI.GetSpecialRawMemberPositionForSetPiece(sIdx, piece.PieceIndex);
                if (raw < 0 || raw >= set.SpecialBonus.Length) continue;
                var owned = used.Any(e => DatabaseAPI.TryGetSetPieceIndexForEnhancement(e, out _, out var p) && p == piece.PieceIndex);
                if (earnedOnly && !owned) continue;
                foreach (var nid in (set.SpecialBonus[raw].Index ?? []).Where(n => n >= 0 && n < DatabaseAPI.Database.Power.Length))
                {
                    // Filter each linked payload, not the whole enhancement: Shield Wall has BOTH a proc and a global.
                    var linked = DatabaseAPI.Database.Power[nid];
                    if (EnhancementProcRules.HasToggleableProcEffect(linked) || !seenGlobals.Add(nid)) continue;
                    var active = eligibleOwner && owned && set.BonusAppliesInContext(raw, true, pvp) && !MidsContext.Config.I9.IgnoreSetBonusFX;
                    AddBonus(globals, nid, "(Global)", active, linked.NumAllowed != 1);
                }
            }
            if (ordinary.Content is { Length: > 0 } && (!earnedOnly || ordinary.Content.Length > 1)) data.Add(ordinary);
            if (pvpOnly.Content is { Length: > 0 }) data.Add(pvpOnly);
            if (globals.Content is { Length: > 0 }) data.Add(globals);
        }

        internal static Dictionary<int, int> GetPopupBonusSourceCounts(Build? build)
        {
            var counts = new Dictionary<int, int>();
            if (build == null || MidsContext.Config.I9.IgnoreSetBonusFX) return counts;
            var signatures = new Dictionary<int, string>();
            var signatureCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Add(int nid)
            {
                if (nid < 0 || nid >= DatabaseAPI.Database.Power.Length) return;
                var linkedPower = DatabaseAPI.Database.Power[nid];
                if (linkedPower == null) return;
                var signature = EnhancementSet.GetPopupPowerEffectString(nid)?.Trim() ?? string.Empty;
                if (signature.Length == 0)
                    signature = linkedPower.FullName;
                signatures[nid] = signature;
                signatureCounts[signature] = signatureCounts.GetValueOrDefault(signature) + 1;
            }
            foreach (var entry in build.Powers.Where(p => p != null && p.Level <= MidsContext.Config.ForceLevel))
            foreach (var group in entry.Slots.Select(s => s.Enhancement.Enh)
                         .Where(e => e >= 0 && e < DatabaseAPI.Database.Enhancements.Length)
                         .GroupBy(e => DatabaseAPI.Database.Enhancements[e].nIDSet).Where(g => g.Key >= 0 && g.Key < DatabaseAPI.Database.EnhancementSets.Count))
            {
                var set = DatabaseAPI.Database.EnhancementSets[group.Key];
                var pieces = DatabaseAPI.CountDistinctVisibleSetPieces(group.Key, group);
                for (var i = 0; i < set.Bonus.Length; i++)
                    if (pieces >= set.Bonus[i].Slotted && set.BonusAppliesInContext(i, false, MidsContext.Config.Inc.DisablePvE))
                        foreach (var nid in (set.Bonus[i].Index ?? []).Distinct()) Add(nid);
                var globals = new HashSet<int>();
                foreach (var enh in group)
                {
                    if (!DatabaseAPI.TryGetSetRawMemberPositionForEnhancement(enh, out _, out var raw) || raw < 0 || raw >= set.SpecialBonus.Length ||
                        !set.BonusAppliesInContext(raw, true, MidsContext.Config.Inc.DisablePvE)) continue;
                    foreach (var nid in (set.SpecialBonus[raw].Index ?? []).Where(n => n >= 0 && n < DatabaseAPI.Database.Power.Length))
                        if (!EnhancementProcRules.HasToggleableProcEffect(DatabaseAPI.Database.Power[nid]) && globals.Add(nid)) Add(nid);
                }
            }
            foreach (var (nid, signature) in signatures)
                counts[nid] = signatureCounts[signature];
            return counts;
        }

        private static void GetSalvageCostOuter(ref Dictionary<Enums.RewardCurrency, int> costList, Salvage s, int amount)
        {
            var sCost = clsRewardCurrency.GetSalvageCost(s, MidsContext.Config.PreferredCurrency, amount);
            if (sCost != null)
            {
                costList[MidsContext.Config.PreferredCurrency] += (int)sCost;
            }
            else
            {
                var sCost2 = clsRewardCurrency.GetSalvageCost(s, Enums.RewardCurrency.RewardMerit, amount);
                if (sCost2 != null)
                {
                    costList[Enums.RewardCurrency.RewardMerit] += (int)sCost2;
                }
            }
        }

        public static PopUp.Section? PopRecipeInfo(int rIdx, int iLevel, Enums.eEnhRelative relLevel = Enums.eEnhRelative.Even)
        {
            var section1 = new PopUp.Section();
            if (rIdx < 0) return section1;

            var recipe = DatabaseAPI.Database.Recipes[rIdx];
            var index1 = -1;
            var lvlUbound = 52;
            var lvlLbound = 0;

            for (var i = 0; i < recipe.Item.Length; i++)
            {
                if (recipe.Item[i].Level > lvlLbound) lvlLbound = recipe.Item[i].Level;
                if (recipe.Item[i].Level < lvlUbound) lvlUbound = recipe.Item[i].Level;
                if (recipe.Item[i].Level == iLevel) index1 = i;
            }

            // If the requested level was not found, fall back to the closest entry
            if (index1 < 0)
            {
                for (var i = 0; i < recipe.Item.Length; i++)
                {
                    if (recipe.Item[i].Level == iLevel) { index1 = i; break; }
                }
            }

            if (index1 < 0) return section1;

            var recipeEntry = recipe.Item[index1];

            // FIX: bitwise '&' -> logical '&&'
            if (recipe.EnhIdx > -1 && !recipe.IsGeneric && !recipe.InternalName.StartsWith("G_", StringComparison.Ordinal))
                section1.Add($"Recipe - {DatabaseAPI.Database.Enhancements[recipe.EnhIdx].LongName}", PopUp.Colors.Title);
            else
                section1.Add("Materials:", PopUp.Colors.Title);

            if (recipeEntry.BuyCost > 0)
                section1.Add("Buy Cost:", PopUp.Colors.Invention, $"{recipeEntry.BuyCost:###,###,##0}", PopUp.Colors.Invention, 0.9f, FontStyle.Bold, 1);

            if (recipeEntry.CraftCost > 0)
                section1.Add("Craft Cost:", PopUp.Colors.Invention, $"{recipeEntry.CraftCost:###,###,##0}", PopUp.Colors.Invention, 0.9f, FontStyle.Bold, 1);

            var subRecipesCost = Enum.GetValues(typeof(Enums.RewardCurrency))
                .Cast<Enums.RewardCurrency>()
                .ToDictionary(c => c, _ => 0);

            for (var index2 = 0;
                index2 < recipeEntry.Salvage.Length &&
                (index2 == 0 || recipeEntry.SalvageIdx[index2] != recipeEntry.SalvageIdx[0]);
                index2++)
            {
                if (recipeEntry.SalvageIdx[index2] < 0) continue;

                var iColor = DatabaseAPI.Database.Salvage[recipeEntry.SalvageIdx[index2]].Rarity switch
                {
                    Recipe.RecipeRarity.Uncommon => PopUp.Colors.Uncommon,
                    Recipe.RecipeRarity.Rare => PopUp.Colors.Rare,
                    Recipe.RecipeRarity.UltraRare => PopUp.Colors.UltraRare,
                    _ => PopUp.Colors.Common
                };

                if (recipeEntry.Count[index2] <= 0) continue;

                section1.Add(DatabaseAPI.Database.Salvage[recipeEntry.SalvageIdx[index2]].ExternalName,
                    iColor, recipeEntry.Count[index2].ToString(CultureInfo.InvariantCulture), PopUp.Colors.Title,
                    0.9f, FontStyle.Bold, 1);
                GetSalvageCostOuter(ref subRecipesCost, DatabaseAPI.Database.Salvage[recipeEntry.SalvageIdx[index2]],
                    recipeEntry.Count[index2]);
            }

            var numBoosters = relLevel switch
            {
                Enums.eEnhRelative.PlusOne => 1,
                Enums.eEnhRelative.PlusTwo => 2,
                Enums.eEnhRelative.PlusThree => 3,
                Enums.eEnhRelative.PlusFour => 4,
                Enums.eEnhRelative.PlusFive => 5,
                _ => 0
            };

            if (numBoosters > 0)
            {
                //section1.Add("", PopUp.Colors.Title);
                section1.Add("Enhancement Booster",
                    PopUp.Colors.Rare, numBoosters.ToString(CultureInfo.InvariantCulture), PopUp.Colors.Title,
                    0.9f, FontStyle.Bold, 1);
                var boosterSalvage = DatabaseAPI.Database.Salvage.FirstOrDefault(s => s.ExternalName == "Enhancement Booster");
                if (boosterSalvage != null)
                    GetSalvageCostOuter(ref subRecipesCost, boosterSalvage, numBoosters);
                else
                    section1.Add("Booster cost unavailable — cost totals are incomplete.", PopUp.Colors.Title);
            }

            var subCostTotal = subRecipesCost.Count <= 0 ? 0 : subRecipesCost.Sum(e => e.Value);
            if (!(subRecipesCost.Count > 0 & subCostTotal > 0))
            {
                return section1;
            }

            section1.Add("", PopUp.Colors.Title);
            section1.Add("Salvage detailed cost:", PopUp.Colors.Title);
            foreach (var c in subRecipesCost)
            {
                if (c.Value <= 0) continue;
                var cAmt = c.Key == Enums.RewardCurrency.Influence
                    ? $"{c.Value:###,###,##0}"
                    : $"{c.Value}";
                section1.Add(clsRewardCurrency.GetCurrencyName(c.Key),
                    clsRewardCurrency.GetCurrencyRarityColor(c.Key), cAmt, PopUp.Colors.Title,
                    0.9f, FontStyle.Bold, 1);
            }

            return section1;
        }

        public static PopUp.PopupData PopSetInfo(int sIdx, PowerEntry? powerEntry = null)
        {
            if (sIdx < 0)
            {
                return new PopUp.PopupData();
            }

            var enhancementSet = DatabaseAPI.Database.EnhancementSets[sIdx];
            var iColor = DatabaseAPI.TryGetEnhancementSetResolvedRarity(sIdx, out var setRarity)
                ? GetPopupRarityColor(setRarity)
                : PopUp.Colors.Title;

            var popupData1 = new PopUp.PopupData { Compact = true, SetIcon = sIdx };
            var index1 = popupData1.Add();
            popupData1.Sections[index1].Add(enhancementSet.DisplayName, iColor, 1.25f);
            popupData1.Sections[index1].Add($"Set Type: {DatabaseAPI.GetSetTypeByIndex(enhancementSet.SetType).Name}", PopUp.Colors.Invention);
            var lvlRange = enhancementSet.LevelMin != enhancementSet.LevelMax ? $"{enhancementSet.LevelMin + 1} to {enhancementSet.LevelMax + 1}" : $"{enhancementSet.LevelMin + 1}";

            popupData1.Sections[index1].Add($"Level Range: {lvlRange}", PopUp.Colors.Text);
            popupData1.Add(PopSetEnhList(sIdx, powerEntry));
            AppendPopupSetBonuses(ref popupData1, sIdx, powerEntry);

            return popupData1;
        }

        private static PopUp.Section? PopSetEnhList(int sIdx, PowerEntry? powerEntry)
        {
            if (sIdx < 0 || sIdx >= DatabaseAPI.Database.EnhancementSets.Count)
                return new PopUp.Section();

            var enhancementSet = DatabaseAPI.Database.EnhancementSets[sIdx];
            var setEnhUsed = new HashSet<int>();
            var setEnhObtained = new HashSet<int>();

            if (powerEntry != null)
            {
                foreach (var slot in powerEntry.Slots)
                {
                    if (slot.Enhancement.Enh < 0) continue;
                    if (DatabaseAPI.Database.Enhancements[slot.Enhancement.Enh].nIDSet != sIdx) continue;

                    if (DatabaseAPI.TryGetSetPieceIndexForEnhancement(slot.Enhancement.Enh, out _, out var pieceIndex))
                    {
                        setEnhUsed.Add(pieceIndex);
                        if (slot.Enhancement.Obtained)
                        {
                            setEnhObtained.Add(pieceIndex);
                        }
                    }
                }
            }

            var section1 = new PopUp.Section();
            var projection = DatabaseAPI.GetEnhancementSetProjection(sIdx);
            section1.Heading = enhancementSet.DisplayName;
            section1.PiecesSlotted = setEnhUsed.Count;
            section1.PieceCount = projection.VisiblePieces.Count;

            // FIX: explicit ToDictionary key/value selectors (was .ToDictionary() → runtime exception)
            var setEnhancements = projection.VisiblePieces;

            foreach (var piece in setEnhancements)
            {
                var enhUsed = setEnhUsed.Contains(piece.PieceIndex) || powerEntry == null;

                // FIX: bitwise '&' → logical '&&'
                var color = true switch
                {
                    _ when !MidsContext.EnhCheckMode && enhUsed => PopUp.Colors.Invention,
                    _ when MidsContext.EnhCheckMode && enhUsed && setEnhObtained.Contains(piece.PieceIndex) => PopUp.Colors.Invention,
                    _ when MidsContext.EnhCheckMode && enhUsed => PopUp.Colors.UltraRare,
                    _ => PopUp.Colors.Disabled
                };

                section1.Add(piece.DisplayLabel, color);
            }

            return section1;
        }

        protected int[] GetUsedPoolOrder()
        {
            return Powersets[3..7]
                .Where(powerset => powerset != null && PowersetUsed(powerset))
                .Select(powerset => powerset!.nID)
                .Distinct()
                .ToArray();
        }

        public void PoolShuffle() => PoolShuffle(null);

        protected void PoolShuffle(IReadOnlyList<int>? previouslyUsedPoolIds)
        {
            for (var i = 3; i < 7; i++)
            {
                if (Powersets[i]?.SetName == "Leadership_beta")
                {
                    Powersets[i] = DatabaseAPI.GetPowersetByName("Leadership");
                }
            }

            var usedPoolIds = GetUsedPoolOrder();
            if (previouslyUsedPoolIds != null && !previouslyUsedPoolIds.SequenceEqual(usedPoolIds))
            {
                // Powerset slots 3-6 are saved with the build. Keep the order in
                // which occupied pools were first used, then retain unused choices.
                var selections = Powersets[3..7];
                var ordered = new List<IPowerset>(4);
                var assignedIds = new HashSet<int>();

                void addPool(IPowerset? powerset)
                {
                    if (powerset != null && assignedIds.Add(powerset.nID))
                    {
                        ordered.Add(powerset);
                    }
                }

                foreach (var id in previouslyUsedPoolIds.Concat(usedPoolIds).Distinct())
                {
                    if (usedPoolIds.Contains(id))
                    {
                        addPool(selections.FirstOrDefault(powerset => powerset?.nID == id));
                    }
                }

                foreach (var powerset in selections)
                {
                    addPool(powerset);
                }

                if (ordered.Count < 4)
                {
                    foreach (var powerset in DatabaseAPI.GetPowersetIndexes(Archetype, Enums.ePowerSetType.Pool))
                    {
                        addPool(powerset);
                        if (ordered.Count == 4)
                        {
                            break;
                        }
                    }
                }

                for (var slot = 3; slot <= 6; slot++)
                {
                    Powersets[slot] = slot - 3 < ordered.Count ? ordered[slot - 3] : null;
                }
            }

            RefreshPoolLocks();
        }

        public void RefreshPoolLocks()
        {
            // HACK: this assumes at least 8 powersets exist, but the database is fully editable.
            PoolLocked[0] = PowersetUsed(Powersets[3]);
            PoolLocked[1] = PowersetUsed(Powersets[4]);
            PoolLocked[2] = PowersetUsed(Powersets[5]);
            PoolLocked[3] = PowersetUsed(Powersets[6]);
            PoolLocked[4] = PowersetUsed(Powersets[7]);
        }

        private bool PowersetUsed(IPowerset? powerset)
        {
            if (powerset is null || CurrentBuild is null) return false;
            return CurrentBuild.Powers.Any(t => t is not null &&
                                                t.NIDPowerset == powerset.nID &&
                                                t.IDXPower > -1);
        }

        protected bool CanRemovePower(int index, bool allowSecondary, out string message)
        {
            message = string.Empty;
            var power = CurrentBuild.Powers[index];
            if (!power.Chosen)
            {
                message = "You can't remove inherent powers.\nIf the power is a Kheldian form power, you can remove it by removing the shapeshift power which grants it.";

                return false;
            }

            if (!(IsRequiredSecondaryStarterPower(power.NIDPower) & !allowSecondary))
            {
                return power.NIDPowerset >= 0;
            }

            if (CurrentBuild.PowersPlaced <= 1)
            {
                return true;
            }

            message = "The first power from your secondary set is non-optional and can't be removed.";

            return false;
        }

        protected IPowerset? ResolveSelectedSecondaryPowersetOrDefault()
        {
            if (Powersets[1] != null && Powersets[1].nID >= 0)
            {
                return Powersets[1];
            }

            var availableSecondaries = DatabaseAPI.GetPowersetIndexes(Archetype, Enums.ePowerSetType.Secondary);
            return availableSecondaries.FirstOrDefault(powerset => powerset != null);
        }

        protected IPower? GetRequiredSecondaryStarterPower(IPowerset? secondaryPowerset = null)
        {
            secondaryPowerset ??= ResolveSelectedSecondaryPowersetOrDefault();
            if (secondaryPowerset == null || secondaryPowerset.nID < 0)
            {
                return null;
            }

            var starterPowerIds = DatabaseAPI.NidPowersAtLevelBranch(0, secondaryPowerset.nID);
            return starterPowerIds.Length == 0
                ? null
                : DatabaseAPI.Database.Power[starterPowerIds[0]];
        }

        protected bool IsRequiredSecondaryStarterPower(int nIdPower, IPowerset? secondaryPowerset = null)
        {
            return nIdPower >= 0 &&
                   GetRequiredSecondaryStarterPower(secondaryPowerset)?.PowerIndex == nIdPower;
        }

        public void SwitchSets(IPowerset? newPowerset, IPowerset? oldPowerset)
        {
            if (newPowerset is null || oldPowerset is null) return;

            int oldTrunk = oldPowerset.nIDTrunkSet > -1 ? oldPowerset.nIDTrunkSet : oldPowerset.nID;
            int oldBranch = oldPowerset.nIDTrunkSet > -1 ? oldPowerset.nID : -1;

            int newTrunk = newPowerset.nIDTrunkSet > -1 ? newPowerset.nIDTrunkSet : newPowerset.nID;
            int newBranch = newPowerset.nIDTrunkSet > -1 ? newPowerset.nID : -1;

            for (var index4 = 0; index4 < Powersets.Length; index4++)
            {
                if (Powersets[index4] != null && Powersets[index4].nID == oldPowerset.nID)
                {
                    Powersets[index4] = newPowerset;
                }
            }

            foreach (var power in CurrentBuild.Powers)
            {
                if (power.NIDPowerset < 0)
                {
                    continue;
                }

                var powerIndex = CurrentBuild.Powers.IndexOf(power);
                var idxPower = power.IDXPower;
                if (power.NIDPowerset == oldTrunk)
                {
                    for (var index4 = 0;
                        index4 < DatabaseAPI.Database.Powersets[oldTrunk].Power.Length &&
                        DatabaseAPI.Database.Powersets[oldTrunk].Powers[index4].Level == 0;
                        ++index4)
                    {
                        --idxPower;
                    }

                    for (var index4 = 0;
                         index4 < DatabaseAPI.Database.Powersets[newTrunk].Power.Length &&
                         DatabaseAPI.Database.Powersets[newTrunk].Powers[index4].Level == 0;
                         ++index4)
                    {
                        ++idxPower;
                    }

                    if (newTrunk < 0)
                    {
                        power.Reset();
                    }
                    else if (idxPower > DatabaseAPI.Database.Powersets[newTrunk].Power.Length - 1 || idxPower < 0)
                    {
                        power.Reset();
                    }
                    else
                    {
                        power.NIDPowerset = newTrunk;
                        power.NIDPower = DatabaseAPI.Database.Powersets[newTrunk].Power[idxPower];
                        power.IDXPower = idxPower;
                    }
                }
                else if (power.NIDPowerset == oldBranch)
                {
                    for (var index4 = 0;
                        index4 < DatabaseAPI.Database.Powersets[oldTrunk].Power.Length &&
                        DatabaseAPI.Database.Powersets[oldTrunk].Powers[index4].Level == 0;
                        ++index4)
                    {
                        --idxPower;
                    }

                    for (var index4 = 0;
                         index4 < DatabaseAPI.Database.Powersets[newTrunk].Power.Length &&
                         DatabaseAPI.Database.Powersets[newTrunk].Powers[index4].Level == 0;
                         ++index4)
                    {
                        ++idxPower;
                    }

                    if (newBranch < 0 || idxPower > DatabaseAPI.Database.Powersets[newBranch].Power.Length - 1)
                    {
                        power.Reset();
                    }
                    else
                    {
                        power.NIDPowerset = newBranch;
                        power.NIDPower = DatabaseAPI.Database.Powersets[newBranch].Power[idxPower];
                        power.IDXPower = idxPower;
                    }
                }

                if (power.Power is not { Slottable: true })
                {
                    power.Slots = Array.Empty<SlotEntry>();
                }
                else if (power.Slots.Length == 0)
                {
                    power.Slots = new[]
                    {
                        new SlotEntry
                        {
                            Enhancement = new I9Slot(),
                            FlippedEnhancement = new I9Slot(),
                            Level = power.Level
                        }
                    };
                }
                else if (idxPower > -1)
                {
                    for (var index4 = 0; index4 < power.SlotCount; index4++)
                    {
                        if (!DatabaseAPI.ValidateEnhancementSlot(CurrentBuild, powerIndex, index4, power.Slots[index4].Enhancement.Enh).IsValid)
                        {
                            power.Slots[index4].Enhancement = new I9Slot();
                        }
                    }
                }
            }

            CurrentBuild.FullMutexCheck();
        }

        public class TotalStatistics
        {
            internal TotalStatistics()
            {
                // do not set values to the value they default to in a constructor
                Init(false);
            }

            public float[] Def { get; private set; }
            public float[] Res { get; private set; }
            public float[] Mez { get; private set; }
            public float[] MezRes { get; private set; }
            public float[] DebuffRes { get; private set; }
            public float[] DefenseDebuffRes { get; private set; }
            public float[] Elusivity { get; set; }
            public float ElusivityMax => Elusivity.Max();
            public float HPRegen { get; set; }
            public float HPMax { get; set; }
            public float Absorb { get; set; }
            public float EndRec { get; set; }
            public float EndUse { get; set; }
            public float EndMax { get; set; }
            public float RunSpd { get; set; }
            public float MaxRunSpd { get; set; }
            public float JumpSpd { get; set; }
            public float MaxJumpSpd { get; set; }
            public float FlySpd { get; set; }
            public float MaxFlySpd { get; set; }
            public float JumpHeight { get; set; }
            public float StealthPvE { get; set; }
            public float StealthPvP { get; set; }
            public float ThreatLevel { get; set; }
            public float Perception { get; set; }
            public float BuffHaste { get; set; }
            public float BuffAcc { get; set; }
            public float BuffToHit { get; set; }
            public float BuffDam { get; set; }
            public float BuffEndRdx { get; set; }
            public float BuffRange { get; set; }

            public void Init(bool fullReset = true)
            {
                Def = new float[Enum.GetValues<Enums.eDamage>().Length];
                Res = new float[Enum.GetValues<Enums.eDamage>().Length];
                Mez = new float[Enum.GetValues<Enums.eMez>().Length];
                MezRes = new float[Enum.GetValues<Enums.eMez>().Length];
                DebuffRes = new float[Enum.GetValues<Enums.eEffectType>().Length];
                DefenseDebuffRes = new float[Enum.GetValues<Enums.eDamage>().Length];
                Elusivity = new float[Enum.GetValues<Enums.eDamage>().Length];
                if (!fullReset) return;
                HPRegen = 0;
                HPMax = 0;
                Absorb = 0;
                EndRec = 0;
                EndUse = 0;
                EndMax = 0;
                RunSpd = 0;
                JumpSpd = 0;
                FlySpd = 0;
                JumpHeight = 0;
                StealthPvE = 0;
                StealthPvP = 0;
                ThreatLevel = 0;
                Perception = 0;
                BuffHaste = 0;
                BuffAcc = 0;
                BuffToHit = 0;
                BuffDam = 0;
                BuffEndRdx = 0;
                BuffRange = 0;
            }

            public void Assign(TotalStatistics iSt)
            {
                Def = (float[])iSt.Def.Clone();
                Res = (float[])iSt.Res.Clone();
                Mez = (float[])iSt.Mez.Clone();
                MezRes = (float[])iSt.MezRes.Clone();
                DebuffRes = (float[])iSt.DebuffRes.Clone();
                DefenseDebuffRes = (float[])iSt.DefenseDebuffRes.Clone();
                Elusivity = (float[])iSt.Elusivity.Clone();
                HPRegen = iSt.HPRegen;
                HPMax = iSt.HPMax;
                Absorb = iSt.Absorb;
                EndRec = iSt.EndRec;
                EndUse = iSt.EndUse;
                EndMax = iSt.EndMax;
                RunSpd = iSt.RunSpd;
                MaxRunSpd = iSt.MaxRunSpd;
                JumpSpd = iSt.JumpSpd;
                MaxJumpSpd = iSt.MaxJumpSpd;
                FlySpd = iSt.FlySpd;
                MaxFlySpd = iSt.MaxFlySpd;
                JumpHeight = iSt.JumpHeight;
                StealthPvE = iSt.StealthPvE;
                StealthPvP = iSt.StealthPvP;
                ThreatLevel = iSt.ThreatLevel;
                Perception = iSt.Perception;
                BuffHaste = iSt.BuffHaste;
                BuffAcc = iSt.BuffAcc;
                BuffToHit = iSt.BuffToHit;
                BuffDam = iSt.BuffDam;
                BuffEndRdx = iSt.BuffEndRdx;
                BuffRange = iSt.BuffRange;
            }
        }
    }
}
