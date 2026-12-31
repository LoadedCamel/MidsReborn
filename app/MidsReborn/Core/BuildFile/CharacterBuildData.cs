using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.BuildFile.DataModels;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.Utils;
using MidsReborn.Data;
using Newtonsoft.Json;

namespace Mids_Reborn.Core.BuildFile
{
    public class CharacterBuildData
    {
        public const int CurrentBuildFormatVersion = 2;

        private readonly IBuildNotifier _notifier = new BuildNotifier();
        private static CharacterBuildData? _instance;
        private static readonly object InstanceLock = new();
        [JsonIgnore]
        public static CharacterBuildData Instance
        {
            get
            {
                if (_instance is not null) return _instance;
                lock (InstanceLock)
                {
                    _instance = new CharacterBuildData();
                }
                return _instance;
            }
        }

        [JsonIgnore]
        public string? Id { get; set; }

        // Package schema versions describe database files, not character builds.
        // An absent value identifies a build written before build format versioning.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? BuildFormatVersion { get; set; }

        [JsonIgnore]
        public int EffectiveBuildFormatVersion => BuildFormatVersion ?? 1;

        public void StampCurrentBuildFormat() => BuildFormatVersion = CurrentBuildFormatVersion;

        [JsonProperty]
        public MetaData? BuiltWith { get; set; }

        [JsonProperty]
        public string Level { get; set; } = string.Empty;

        [Required]
        [JsonProperty]
        public string Class { get; set; } = string.Empty;

        [JsonProperty]
        public string ClassKey { get; set; } = string.Empty;

        [Required]
        [JsonProperty]
        public string Origin { get; set; } = string.Empty;

        [Required]
        [JsonProperty]
        public string Alignment { get; set; } = string.Empty;

        [JsonProperty]
        public string Name { get; set; } = string.Empty;

        [JsonProperty]
        public string? Comment { get; set; }

        [Required]
        [JsonProperty]
        public List<string> PowerSets { get; set; } = new();

        [JsonProperty]
        public List<string> PowerSetKeys { get; set; } = new();

        [JsonProperty]
        public List<ProviderAliasUsageData> ProviderAliasesUsed { get; set; } = new();

        [Required]
        [JsonProperty]
        public int LastPower { get; set; }

        [Required]
        [JsonProperty]
        public List<PowerData?> PowerEntries { get; set; } = new();

        [JsonProperty]
        public List<PlannerControlStateData> PlannerControls { get; set; } = new();

        [JsonProperty]
        public BuildCombatContextState? CombatContext { get; set; }

        internal void Update(Character? characterData)
        {
            lock (InstanceLock)
            {
                if (characterData == null) throw new ArgumentNullException(nameof(characterData));
                if (characterData.Archetype == null) throw new NullReferenceException(nameof(characterData.Archetype));
                if (characterData.CurrentBuild == null) throw new ArgumentException(nameof(characterData.CurrentBuild));
                StampCurrentBuildFormat();
                BuiltWith = new MetaData(MidsContext.AppName, MidsContext.AppFileVersion,
                    DatabaseAPI.DatabaseName, DatabaseAPI.Database.Version, DatabaseAPI.GetDataProviderId().ToString());
                var session = DatabaseSessionManager.Instance.Current;
                Class = characterData.Archetype.ClassName;
                ClassKey = DatabaseBuildSnapshotService.ResolveStableKey(session, RecordKind.Archetype, Class);
                Origin = characterData.Archetype.Origin[characterData.Origin];
                Alignment = characterData.Alignment.ToString();
                Name = characterData.Name;
                Level = characterData.GetBuildFileLevel().ToString();
                Comment = characterData.Comment;
                PowerSets = new List<string>();
                PowerSetKeys = new List<string>();
                PowerEntries = new List<PowerData?>();
                PlannerControls = new List<PlannerControlStateData>();
                CombatContext = CombatContextState.Clone(characterData.CurrentBuild.CombatContextState);

                foreach (var powerSet in characterData.Powersets)
                {
                    PowerSets.Add(powerSet == null ? string.Empty : powerSet.FullName);
                    PowerSetKeys.Add(powerSet == null
                        ? string.Empty
                        : DatabaseBuildSnapshotService.ResolveStableKey(session, RecordKind.Powerset, powerSet.FullName));
                }

                LastPower = characterData.CurrentBuild.LastPower + 1;

                foreach (var powerEntry in characterData.CurrentBuild.Powers)
                {
                    if (powerEntry == null) continue;

                    var powerData = new PowerData();
                    if (powerEntry.Power != null &&
                        session.RuntimePlannerState.ContainsControl(powerEntry.Power) &&
                        !session.RuntimePlannerState.IsCombatStateControl(powerEntry.Power))
                    {
                        PlannerControls.Add(new PlannerControlStateData
                        {
                            PowerKey = DatabaseBuildSnapshotService.ResolveStablePowerKey(session, powerEntry.Power),
                            PowerName = powerEntry.Power.FullName,
                            StatInclude = powerEntry.StatInclude,
                            VariableValue = powerEntry.VariableValue
                        });
                    }

                    if (powerEntry.Power != null &&
                        session.RuntimePlannerState.ContainsPayload(powerEntry.Power))
                    {
                        // Keep the positional placeholder, but never persist a derived payload
                        // identity or state. Package controls are the build-file contract; the
                        // matching payload is reconstructed from the active resolution on load.
                        PowerEntries.Add(powerData);
                        continue;
                    }

                    if (powerEntry.NIDPower < 0)
                    {
                        PowerEntries.Add(powerData);
                    }
                    else
                    {
                        if (powerEntry.Power == null) continue;
                        powerData.PowerName = powerEntry.Power.FullName;
                        powerData.PowerKey = DatabaseBuildSnapshotService.ResolveStablePowerKey(
                            session,
                            powerEntry.Power);
                        powerData.Level = powerEntry.Level + 1;
                        powerData.StatInclude = powerEntry.StatInclude;
                        powerData.ProcInclude = powerEntry.ProcInclude;
                        powerData.VariableValue = powerEntry.VariableValue;
                        powerData.PlannerInputs = new Dictionary<string, int>(powerEntry.PlannerInputs, StringComparer.Ordinal);
                        powerData.InherentSlotsUsed = powerEntry.InherentSlotsUsed;

                        PowerEntries.Add(powerData);

                        foreach (var subPowerEntry in powerEntry.SubPowers)
                        {
                            var subPowerData = new SubPowerData();
                            if (subPowerEntry.nIDPower > 1)
                            {
                                var subPower = DatabaseAPI.Database.Power[subPowerEntry.nIDPower];
                                subPowerData.PowerName = subPower.FullName;
                                subPowerData.PowerKey = DatabaseBuildSnapshotService.ResolveStablePowerKey(
                                    session,
                                    subPower);
                            }

                            subPowerData.StatInclude = subPowerEntry.StatInclude;
                            PowerEntries[^1]?.SubPowerEntries.Add(subPowerData);
                        }

                        foreach (var slot in powerEntry.Slots)
                        {
                            var slotData = new SlotData
                            {
                                Level = slot.Level + 1,
                                IsInherent = slot.IsInherent,
                                SlotSource = slot.Source.ToString(),
                                GrantedRuleId = slot.GrantedRuleId
                            };
                            WriteSlotData(ref slotData, slot.Enhancement);
                            WriteAltSlotData(ref slotData, slot.FlippedEnhancement);
                            PowerEntries[^1]?.SlotEntries.Add(slotData);
                        }
                    }
                }
            }
        }

        private static void WriteSlotData(ref SlotData slotData, I9Slot slot)
        {
            if (slot.Enh < 0)
            {
                slotData.Enhancement = null;
            }
            else
            {
                slotData.Enhancement = new EnhancementData
                {
                    EnhancementKey = DatabaseBuildSnapshotService.ResolveStableKey(
                        DatabaseSessionManager.Instance.Current,
                        RecordKind.Enhancement,
                        DatabaseAPI.Database.Enhancements[slot.Enh].UID,
                        "canonical_id",
                        "name"),
                    Uid = DatabaseAPI.Database.Enhancements[slot.Enh].UID,
                    Obtained = slot.Obtained,
                    AcquisitionRoute = slot.AcquisitionRoute,
                    AcquisitionRecipeLevel = slot.AcquisitionRecipeLevel
                };

                if (DatabaseAPI.Database.Enhancements[slot.Enh].TypeID == Enums.eType.Normal | DatabaseAPI.Database.Enhancements[slot.Enh].TypeID == Enums.eType.SpecialO)
                {
                    slotData.Enhancement.RelativeLevel = slot.RelativeLevel.ToString();
                    slotData.Enhancement.Grade = slot.Grade.ToString();
                }
                else if (DatabaseAPI.Database.Enhancements[slot.Enh].TypeID == Enums.eType.InventO | DatabaseAPI.Database.Enhancements[slot.Enh].TypeID == Enums.eType.SetO)
                {
                    slotData.Enhancement.IoLevel = slot.IOLevel;
                    slotData.Enhancement.RelativeLevel = slot.RelativeLevel.ToString();
                }
            }
        }

        private static void WriteAltSlotData(ref SlotData slotData, I9Slot slot)
        {
            if (slot.Enh < 0)
            {
                slotData.FlippedEnhancement = null;
            }
            else
            {
                slotData.FlippedEnhancement = new EnhancementData
                {
                    EnhancementKey = DatabaseBuildSnapshotService.ResolveStableKey(
                        DatabaseSessionManager.Instance.Current,
                        RecordKind.Enhancement,
                        DatabaseAPI.Database.Enhancements[slot.Enh].UID,
                        "canonical_id",
                        "name"),
                    Uid = DatabaseAPI.Database.Enhancements[slot.Enh].UID,
                    Obtained = slot.Obtained,
                    AcquisitionRoute = slot.AcquisitionRoute,
                    AcquisitionRecipeLevel = slot.AcquisitionRecipeLevel
                };

                if (DatabaseAPI.Database.Enhancements[slot.Enh].TypeID == Enums.eType.Normal | DatabaseAPI.Database.Enhancements[slot.Enh].TypeID == Enums.eType.SpecialO)
                {
                    slotData.FlippedEnhancement.RelativeLevel = slot.RelativeLevel.ToString();
                    slotData.FlippedEnhancement.Grade = slot.Grade.ToString();
                }
                else if (DatabaseAPI.Database.Enhancements[slot.Enh].TypeID == Enums.eType.InventO | DatabaseAPI.Database.Enhancements[slot.Enh].TypeID == Enums.eType.SetO)
                {
                    slotData.FlippedEnhancement.IoLevel = slot.IOLevel;
                    slotData.FlippedEnhancement.RelativeLevel = slot.RelativeLevel.ToString();
                }
            }
        }

        private static IEnumerable<PowerEntry> SortGridPowers(List<PowerEntry> powerList, Enums.eGridType iType)
        {
            var tList = powerList.FindAll(x => x.Power != null && x.Power.InherentType == iType);
            if (tList.Count == 0)
            {
                return [];
            }

            if (iType == Enums.eGridType.Accolade)
            {
                foreach (var power in tList)
                {
                    power.Level = 49;
                }
            }

            if (iType != Enums.eGridType.Inherent)
            {
                return tList;
            }

            return InherentPowerOrder.OrderEntries(tList);
        }

        internal void ApplyPersistedProviderAliases(DatabaseSession session)
        {
            ArgumentNullException.ThrowIfNull(session);
            ClassKey = ResolvePersistedAliasKey(session, RecordKind.Archetype, ClassKey);
            if (!string.IsNullOrWhiteSpace(ClassKey))
            {
                Class = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                    session, RecordKind.Archetype, ClassKey, Class);
            }

            PowerSetKeys ??= [];
            while (PowerSetKeys.Count < PowerSets.Count) PowerSetKeys.Add(string.Empty);
            for (var index = 0; index < PowerSets.Count; index++)
            {
                PowerSetKeys[index] = ResolvePersistedAliasKey(
                    session, RecordKind.Powerset, PowerSetKeys[index]);
                if (!string.IsNullOrWhiteSpace(PowerSetKeys[index]))
                {
                    PowerSets[index] = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                        session, RecordKind.Powerset, PowerSetKeys[index], PowerSets[index]);
                }
            }

            foreach (var power in PowerEntries.Where(item => item != null).Cast<PowerData>())
            {
                power.PowerKey = ResolvePersistedAliasKey(session, RecordKind.Power, power.PowerKey);
                if (!string.IsNullOrWhiteSpace(power.PowerKey))
                {
                    power.PowerName = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                        session, RecordKind.Power, power.PowerKey, power.PowerName);
                }
                foreach (var subPower in power.SubPowerEntries)
                {
                    subPower.PowerKey = ResolvePersistedAliasKey(session, RecordKind.Power, subPower.PowerKey);
                    if (!string.IsNullOrWhiteSpace(subPower.PowerKey))
                    {
                        subPower.PowerName = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                            session, RecordKind.Power, subPower.PowerKey, subPower.PowerName);
                    }
                }
                foreach (var enhancement in power.SlotEntries.SelectMany(slot =>
                             new[] { slot.Enhancement, slot.FlippedEnhancement }).Where(item => item != null))
                {
                    enhancement!.EnhancementKey = ResolvePersistedAliasKey(
                        session, RecordKind.Enhancement, enhancement.EnhancementKey);
                    if (!string.IsNullOrWhiteSpace(enhancement.EnhancementKey))
                    {
                        enhancement.Uid = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                            session,
                            RecordKind.Enhancement,
                            enhancement.EnhancementKey,
                            enhancement.Uid,
                            "canonical_id",
                            "name");
                    }
                }
            }
        }

        internal bool LoadBuild(BuildCombatContextState? loadFallbackCombatContext = null)
        {
            var character = MidsContext.Character;
            if (character == null)
            {
                _notifier.ShowError("Cannot load the build because no character is available.");
                return false;
            }

            var preservedCombatContext = ResolveCombatContextForLoad(CombatContext, loadFallbackCombatContext);

            var session = DatabaseSessionManager.Instance.Current;
            MigrateLegacyCombatState(session, preservedCombatContext);
            ClassKey = ResolvePersistedAliasKey(session, RecordKind.Archetype, ClassKey);
            Class = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                session,
                RecordKind.Archetype,
                ClassKey,
                Class);
            if (PowerSetKeys.Count > 0)
            {
                for (var index = 0; index < Math.Min(PowerSets.Count, PowerSetKeys.Count); index++)
                {
                    PowerSetKeys[index] = ResolvePersistedAliasKey(
                        session,
                        RecordKind.Powerset,
                        PowerSetKeys[index]);
                    PowerSets[index] = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                        session,
                        RecordKind.Powerset,
                        PowerSetKeys[index],
                        PowerSets[index]);
                }
            }

            var atNiD = DatabaseAPI.NidFromUidClass(Class);
            if (atNiD < 0 || atNiD >= DatabaseAPI.Database.Classes.Length)
            {
                _notifier.ShowError($"Cannot load the build because its archetype '{Class}' is unavailable in the current database.");
                return false;
            }

            var archetype = DatabaseAPI.Database.Classes[atNiD];
            var atOrigin = DatabaseAPI.NidFromUidOrigin(Origin, atNiD);
            if (atOrigin < 0 || atOrigin >= archetype.Origin.Length)
            {
                _notifier.ShowError($"Cannot load the build because its origin '{Origin}' is unavailable for {archetype.DisplayName}.");
                return false;
            }

            if (!Enum.TryParse<Enums.Alignment>(Alignment, out var alignment) || !Enum.IsDefined(alignment))
            {
                _notifier.ShowError($"Cannot load the build because its alignment '{Alignment}' is invalid.");
                return false;
            }

            var inherentPowers = new List<PowerEntry>();
            character.Reset(archetype, atOrigin);
            character.Alignment = alignment;
            character.Name = Name;
            character.Comment = Comment ?? string.Empty;
            var storedBuildLevel = ParseStoredBuildLevel(Level);
            if (storedBuildLevel > -1)
            {
                character.SetExplicitBuildLevel(storedBuildLevel);
            }
            else
            {
                character.ClearExplicitBuildLevel();
            }
            _ = character.LoadPowerSetsByName(PowerSets);

            character.CurrentBuild!.LastPower = Math.Clamp(
                LastPower - 1,
                0,
                Math.Max(0, DatabaseAPI.Database.Levels_MainPowers.Length - 1));
            character.CurrentBuild.CombatContextState = preservedCombatContext;

            try
            {
                for (var powerIndex = 0; powerIndex < PowerEntries.Count; powerIndex++)
                {
                    var powerEntryData = PowerEntries[powerIndex];

                    var powerId = -1;

                    if (powerEntryData != null)
                    {
                        powerEntryData.PowerKey = ResolvePersistedAliasKey(
                            session,
                            RecordKind.Power,
                            powerEntryData.PowerKey);
                        powerEntryData.PowerName = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                            session,
                            RecordKind.Power,
                            powerEntryData.PowerKey,
                            powerEntryData.PowerName);
                        if (!string.IsNullOrWhiteSpace(powerEntryData.PowerName))
                        {
                            powerId = DatabaseAPI.PiDFromUidPower(powerEntryData.PowerName);
                        }
                    }

                    var flagged = false;
                    PowerEntry? powerEntry;

                    if (powerIndex < character.CurrentBuild.Powers.Count)
                    {
                        powerEntry = character.CurrentBuild.Powers[powerIndex];
                    }
                    else
                    {
                        powerEntry = new PowerEntry();
                        flagged = true;
                    }

                    if (powerEntry == null) continue;
                    if (powerEntryData == null) continue;
                    if (powerId > -1 && session.RuntimePlannerState.IsCombatStateControl(
                            DatabaseAPI.Database.Power[powerId]))
                    {
                        continue;
                    }

                    if (powerId > -1)
                    {
                        powerEntry.Level = powerEntryData.Level - 1;
                        powerEntry.StatInclude = powerEntryData.StatInclude;
                        powerEntry.ProcInclude = powerEntryData.ProcInclude;
                        powerEntry.VariableValue = powerEntryData.VariableValue;
                        powerEntry.PlannerInputs = new Dictionary<string, int>(powerEntryData.PlannerInputs ?? new(), StringComparer.Ordinal);
                        powerEntry.InherentSlotsUsed = powerEntryData.InherentSlotsUsed;

                        if (powerEntryData.SubPowerEntries.Any())
                        {
                            powerEntry.SubPowers = new PowerSubEntry[powerEntryData.SubPowerEntries.Count + 1];
                            for (var subPowerIndex = 0; subPowerIndex < powerEntryData.SubPowerEntries.Count; subPowerIndex++)
                            {
                                var subEntry = powerEntryData.SubPowerEntries[subPowerIndex];
                                var powerSubEntry = new PowerSubEntry();
                                powerEntry.SubPowers[subPowerIndex] = powerSubEntry;

                                subEntry.PowerKey = ResolvePersistedAliasKey(
                                    session,
                                    RecordKind.Power,
                                    subEntry.PowerKey);
                                subEntry.PowerName = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                                    session,
                                    RecordKind.Power,
                                    subEntry.PowerKey,
                                    subEntry.PowerName);
                                powerSubEntry.nIDPower = DatabaseAPI.PiDFromUidPower(subEntry.PowerName);
                                if (powerSubEntry.nIDPower < 0)
                                {
                                    continue;
                                }
                                var subPower = DatabaseAPI.Database.Power[powerSubEntry.nIDPower];

                                if (powerSubEntry.nIDPower > -1)
                                {
                                    powerSubEntry.Powerset = subPower.PowerSetID;
                                    powerSubEntry.Power = subPower.PowerSetIndex;
                                }

                                powerSubEntry.StatInclude = subEntry.StatInclude;
                                if (!(powerSubEntry.nIDPower > -1 & powerSubEntry.StatInclude)) continue;

                                var powerEntry2 = new PowerEntry(subPower)
                                {
                                    StatInclude = true
                                };

                                character.CurrentBuild.Powers.Add(powerEntry2);
                            }
                        }
                    }

                    if (powerId < 0 && powerIndex < DatabaseAPI.Database.Levels_MainPowers.Length)
                    {
                        powerEntry.Level = DatabaseAPI.Database.Levels_MainPowers[powerIndex];
                    }

                    powerEntry.Slots = new SlotEntry[powerEntryData.SlotEntries.Count];
                    for (var slotIndex = 0; slotIndex < powerEntry.Slots.Length; slotIndex++)
                    {
                        var slotEntry = powerEntryData.SlotEntries[slotIndex];
                        var i9Enhancement = new I9Slot();
                        LoadEnhancementData(ref i9Enhancement, slotEntry.Enhancement);

                        var i9Flipped = new I9Slot();
                        LoadEnhancementData(ref i9Flipped, slotEntry.FlippedEnhancement);

                        powerEntry.Slots[slotIndex] = new SlotEntry
                        {
                            Level = slotEntry.Level - 1,
                            Source = ResolveSlotSource(slotEntry, slotIndex),
                            GrantedRuleId = slotEntry.GrantedRuleId,
                            Enhancement = i9Enhancement,
                            FlippedEnhancement = i9Flipped
                        };
                    }

                    if (powerEntry.SubPowers.Length > 0)
                    {
                        powerId = -1;
                    }

                    if (powerId <= -1) continue;

                    powerEntry.NIDPower = powerId;
                    var power = DatabaseAPI.Database.Power[powerId];

                    powerEntry.NIDPowerset = power.PowerSetID;
                    powerEntry.IDXPower = power.PowerSetIndex;

                    var powerSet = powerEntry.Power?.GetPowerSet();
                    if (powerIndex < character.CurrentBuild.Powers.Count)
                    {
                        var cPower = character.CurrentBuild.Powers[powerIndex];
                        if (cPower == null) continue;
                        if (powerEntry.Power != null && !(!cPower.Chosen & (powerSet is { nArchetype: > -1 } || powerEntry.Power.GroupName == "Pool")))
                        {
                            flagged = !cPower.Chosen;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    if (flagged)
                    {
                        if (powerEntry.Power != null && powerEntry.Power.InherentType != Enums.eGridType.None)
                        {
                            inherentPowers.Add(powerEntry);
                        }
                    }
                    else if (powerEntry.Power != null && (powerSet is { nArchetype: > -1 } || powerEntry.Power.GroupName == "Pool"))
                    {
                        character.CurrentBuild.Powers[powerIndex] = powerEntry;
                    }
                }

                var newPowerList = new List<PowerEntry>();
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Class));
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Inherent));
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Powerset));
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Power));
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Prestige));
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Incarnate));
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Accolade));
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Pet));
                newPowerList.AddRange(SortGridPowers(inherentPowers, Enums.eGridType.Temp));
                foreach (var entry in newPowerList)
                {
                    character.CurrentBuild.Powers.Add(entry);
                }

                QueuePersistedPlannerControls(session, character);

                // Loading is also the provider-switch migration boundary.  Reconcile while the
                // candidate database is isolated so Rebirth grants are relabelled/added and
                // grants from a previous provider become bought slots before the switch commits.
                character.CurrentBuild.ReconcileFixedSlots();

            }
            catch (Exception ex)
            {
                _notifier.ShowError($"An error occurred while attempting to read the build data.\r\n{ex.Message}\r\n{ex.StackTrace}");
                return false;
            }
            if (ReferenceEquals(MidsContext.Character, character))
            {
                MidsContext.Archetype = character.Archetype;
            }
            return true;
        }

        private void QueuePersistedPlannerControls(DatabaseSession session, Character character)
        {
            var pending = new List<PersistedPlannerControlState>();
            foreach (var state in PlannerControls ?? [])
            {
                state.PowerKey = ResolvePersistedAliasKey(session, RecordKind.Power, state.PowerKey);
                state.PowerName = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                    session,
                    RecordKind.Power,
                    state.PowerKey,
                    state.PowerName);
                if (string.IsNullOrWhiteSpace(state.PowerName))
                {
                    continue;
                }

                var controlPower = DatabaseAPI.GetPowerByFullName(state.PowerName);
                if (session.RuntimePlannerState.IsCombatStateControl(controlPower))
                {
                    continue;
                }

                pending.Add(new PersistedPlannerControlState(
                    state.PowerKey,
                    state.PowerName,
                    state.StatInclude,
                    state.VariableValue));
            }

            character.QueuePersistedPlannerControls(pending);
        }

        private void MigrateLegacyCombatState(
            DatabaseSession session,
            BuildCombatContextState preservedCombatContext)
        {
            if (preservedCombatContext.HasExplicitCombatState)
            {
                return;
            }

            bool IsCombatStateControl(string powerKey, string powerName)
            {
                var key = ResolvePersistedAliasKey(session, RecordKind.Power, powerKey);
                var name = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                    session,
                    RecordKind.Power,
                    key,
                    powerName);
                return session.RuntimePlannerState.IsCombatStateControl(
                    DatabaseAPI.GetPowerByFullName(name));
            }

            var legacyState = (PlannerControls ?? []).FirstOrDefault(state =>
                IsCombatStateControl(state.PowerKey, state.PowerName));
            var legacyPower = PowerEntries.FirstOrDefault(state =>
                state != null && IsCombatStateControl(state.PowerKey, state.PowerName));

            preservedCombatContext.SetInCombat(
                legacyState?.StatInclude ?? legacyPower?.StatInclude ?? false,
                explicitValue: true);
        }

        private static BuildCombatContextState ResolveCombatContextForLoad(
            BuildCombatContextState? importedContext,
            BuildCombatContextState? loadFallbackCombatContext)
        {
            if (importedContext != null)
            {
                return CombatContextState.Clone(importedContext);
            }

            if (loadFallbackCombatContext != null)
            {
                return CombatContextState.Clone(loadFallbackCombatContext);
            }

            return CombatContextState.CreateLegacyDefault();
        }

        internal static int ParseStoredBuildLevel(string? storedLevel)
        {
            if (!int.TryParse(storedLevel, out var parsedLevel))
            {
                return -1;
            }

            if (parsedLevel == Character.MaxLevel + 1)
            {
                parsedLevel = Character.MaxLevel;
            }

            return parsedLevel >= 0 && parsedLevel <= Character.MaxLevel
                ? parsedLevel
                : -1;
        }

        private static SlotSourceKind ResolveSlotSource(SlotData slotEntry, int slotIndex)
        {
            if (!string.IsNullOrWhiteSpace(slotEntry.SlotSource) &&
                Enum.TryParse<SlotSourceKind>(slotEntry.SlotSource, ignoreCase: true, out var parsed))
            {
                return parsed;
            }

            if (slotEntry.IsInherent)
            {
                return SlotSourceKind.Granted;
            }

            return slotIndex == 0 ? SlotSourceKind.AutoBase : SlotSourceKind.Bought;
        }

        private void LoadEnhancementData(ref I9Slot i9Enhancement, EnhancementData? enhData)
        {
            if (enhData == null)
            {
                return;
            }
            var enh = -1; // Default to an invalid index
            i9Enhancement.IOLevel = enhData.IoLevel;
            i9Enhancement.Obtained = enhData.Obtained;
            i9Enhancement.AcquisitionRoute = enhData.AcquisitionRoute;
            i9Enhancement.AcquisitionRecipeLevel = enhData.AcquisitionRecipeLevel;

            if (!string.IsNullOrEmpty(enhData.Uid))
            {
                enhData.EnhancementKey = ResolvePersistedAliasKey(
                    DatabaseSessionManager.Instance.Current,
                    RecordKind.Enhancement,
                    enhData.EnhancementKey);
                enhData.Uid = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
                    DatabaseSessionManager.Instance.Current,
                    RecordKind.Enhancement,
                    enhData.EnhancementKey,
                    enhData.Uid,
                    "canonical_id",
                    "name");
                enh = DatabaseAPI.GetEnhancementByUIDName(enhData.Uid);
            }

            if (enh >= 0) // Ensure that a valid enhancement was found
            {
                i9Enhancement.Enh = enh;
            
                if (!string.IsNullOrWhiteSpace(enhData.Grade))
                {
                    i9Enhancement.Grade = Enum.Parse<Enums.eEnhGrade>(enhData.Grade);
                }
            
                if (!string.IsNullOrWhiteSpace(enhData.RelativeLevel))
                {
                    i9Enhancement.RelativeLevel = Enum.Parse<Enums.eEnhRelative>(enhData.RelativeLevel);
                }
            }
        }

        private string ResolvePersistedAliasKey(
            DatabaseSession session,
            RecordKind kind,
            string? stableKey)
        {
            if (string.IsNullOrWhiteSpace(stableKey) ||
                DatabaseBuildSnapshotService.ContainsStableKey(session, kind, stableKey))
            {
                return stableKey ?? string.Empty;
            }

            var matches = (ProviderAliasesUsed ?? [])
                .Where(alias => DataKeyComparer.Instance.Equals(alias.SourceKey, stableKey))
                .Select(alias => alias.TargetKey)
                .Where(target => !string.IsNullOrWhiteSpace(target))
                .Distinct(DataKeyComparer.Instance)
                .ToArray();
            if (matches.Length > 1)
            {
                throw new InvalidDataException(
                    $"Build alias '{stableKey}' has more than one persisted target and cannot be applied safely.");
            }
            if (matches.Length == 0 ||
                !DataKey.TryParse(matches[0], out var parsed) ||
                !DatabaseBuildSnapshotService.ContainsStableKey(session, kind, parsed.Value))
            {
                return stableKey;
            }

            return parsed.Value;
        }
        
        public string GenerateChunkData()
        {
            Update(MidsContext.Character);
            var serialized = JsonConvert.SerializeObject(this, Formatting.None);
            var iBytes = Encoding.UTF8.GetBytes(serialized);
            var compressionResult = Compression.CompressToBase64(iBytes);
            var output = ModernZlib.BreakString(compressionResult.OutString, 67, true);

            return $"|MBD;{compressionResult.UncompressedSize};{compressionResult.CompressedSize};{compressionResult.EncodedSize};BASE64;|\r\n{output}";
        }

    }
}
