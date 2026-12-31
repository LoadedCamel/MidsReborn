using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Mids_Reborn.Core.Base;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.IO_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Forms.Controls;
using MidsReborn.Data;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Mids_Reborn.Core
{
    public static partial class DatabaseAPI
    {
        //Naming Conventions:
        //   UID     =   Unique name in the form of [[[string].[string]].[string]]
        //   PowerIndex     =   Numeric index within a given array which is matched to a UID
        //   IDX     =   Special Case: Index of Power within a Powerset's Power array

        //Every UID find function should have a corresponding PowerIndex find function

        //Find functions.
        //The nID_From_UID and UID_From_nID functions are for initial matching
        //UIDs() Array functions perform Text-UID searches and are for database editing. They are slow.
        //nIDs() Array functions perform Index lookup and are for fast lookup by regular code. They are faster.

        //Matching functions
        //nID_From_UID_
        //   Class
        //   Group
        //   Set
        //   Power

        //UID_From_nID_
        //   Class
        //   Group
        //   Set
        //   Power

        //All the nIDs functions expect the full matching Lookup-on-Load process to have been run
        //The UIDs functions can run without Lookup-on-Load as they do their own matching

        //nIDs_Sets(nIDGroup, nIDClass ,nType)   -   Expects numeric arguments
        //nIDs_Sets(UIDGroup, UIDClass, nType)   -   Performs nID_From_UID on arguments and passes to the PowerIndex version - Slow
        //UIDs_Sets(UIDGroup, UIDClass, nType)   -   Text-UID lookup only (for database editor)

        //nIDs_Powers(nIDSet)    -   Expects numeric arguments
        //nIDs_Powers(UIDSet)    -   Performs nID_From_UID on arguments and passes to the PowerIndex version - Slow
        //UIDPowers(UIDSet)    -   Text-UID lookup only (for database editor)

        public const int HeroAccolades = 3257;
        public const int VillainAccolades = 3258;
        public const int TempPowers = 3259;

        private const string RecipeName = "Mids Reborn Recipe Database";
        private const string SalvageName = "Mids Reborn Salvage Database";
        private const string EnhancementDbName = "Mids Reborn Enhancement Database";
        private const string MissingBuildProgressionMetadataMessage =
            "The selected database does not contain progression schedule metadata. Re-import or regenerate the database from Omni data before loading it.";

        private static readonly IDictionary<string, int> Classes = new Dictionary<string, int>();

        private static string[] WinterEventEnhancements = Array.Empty<string>();
        private static string[] MovieEnhUIDList = Array.Empty<string>();
        private static string[] PurpleSetsEnhUIDList = Array.Empty<string>();
        private static List<string> _archetypeEnhancements = new();
        
        public static IEnumerable<string> GetATOEnhancements => GetArchetypeEnhancements();
        public static IDatabase Database => Base.Data_Classes.Database.Instance;

        internal static IPower? GetPowerDefinition(int index) =>
            Base.Data_Classes.Database.Instance.GetPowerDefinition(index);

        internal static EnhancementImportMetadata RuntimeEnhancementImportMetadata =>
            Base.Data_Classes.Database.Instance.RuntimeEnhancementImportMetadata;

        internal static float[][] RuntimeMultED => Base.Data_Classes.Database.Instance.RuntimeMultED;
        internal static float[][] RuntimeMultTO => Base.Data_Classes.Database.Instance.RuntimeMultTO;
        internal static float[][] RuntimeMultDO => Base.Data_Classes.Database.Instance.RuntimeMultDO;
        internal static float[][] RuntimeMultSO => Base.Data_Classes.Database.Instance.RuntimeMultSO;
        internal static float[][] RuntimeMultHO => Base.Data_Classes.Database.Instance.RuntimeMultHO;
        internal static float[][] RuntimeMultIO => Base.Data_Classes.Database.Instance.RuntimeMultIO;
        public static ServerData ServerData
        {
            get
            {
                if (LocalDatabaseEditorContext.Current is { } editor)
                    return editor.EditableServerData;
                var session = DatabaseSessionManager.Instance.Current;
                return session.Provider == ProviderId.Unknown
                    ? global::Mids_Reborn.Core.ServerData.Instance
                    : session.RuntimeServerData;
            }
        }

        internal static ServerData CalculationServerData
        {
            get
            {
                if (LocalDatabaseEditorContext.Current is { } editor)
                    return editor.EditableServerData;
                var session = DatabaseSessionManager.Instance.Current;
                return session.Provider == ProviderId.Unknown
                    ? global::Mids_Reborn.Core.ServerData.Instance
                    : session.RuntimeServerDataForEvaluation;
            }
        }

        public static StaticPlannerProfile StaticPlannerProfile =>
            DatabaseSessionManager.Instance.Current.StaticPlannerProfile;

        private static Dictionary<string, string> EnhTranslationTable = new()
        {
            {"Artillery", "Shrapnel"},
            {"Crafted_Cupids_Crush", "Attuned_Cupids_Crush"}
        };

        private static void ClearLookups()
        {
            Classes.Clear();
            ClearSetProjectionCache();
        }

        internal static void ResetForDatabaseSession()
        {
            ClearLookups();
            WinterEventEnhancements = Array.Empty<string>();
            MovieEnhUIDList = Array.Empty<string>();
            PurpleSetsEnhUIDList = Array.Empty<string>();
            _archetypeEnhancements = new List<string>();
        }

        public static IReadOnlyList<string> GetModifierTableNames()
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Database is Base.Data_Classes.Database { IsPublishedRuntimeCatalog: true } published)
            {
                foreach (var profile in published.GetPublishedClassAttributeProfiles())
                    foreach (var tableName in profile.NamedTables.Keys)
                        if (!string.IsNullOrWhiteSpace(tableName)) names.Add(tableName);
            }
            else if (Database.ClassAttributes != null)
            {
                foreach (var classAttributes in Database.ClassAttributes.Values)
                {
                    foreach (var tableName in classAttributes.NamedTables.Keys)
                    {
                        if (!string.IsNullOrWhiteSpace(tableName))
                        {
                            names.Add(tableName);
                        }
                    }
                }
            }

            return names.ToArray();
        }

        public static bool ModifierTableExists(string tableName, IDatabase? database = null)
        {
            if (string.IsNullOrWhiteSpace(tableName))
            {
                return false;
            }

            var canonicalName = NormalizeModifierTableName(tableName);
            var target = database ?? Database;
            if (target is Base.Data_Classes.Database { IsPublishedRuntimeCatalog: true } published)
                return IsKnownServerFallbackModifierTable(canonicalName) ||
                       published.GetPublishedClassAttributeProfiles()
                           .Any(profile => profile.NamedTables.ContainsKey(canonicalName));
            return IsKnownServerFallbackModifierTable(canonicalName) ||
                   (target.ClassAttributes?.Values.Any(c => c.NamedTables.ContainsKey(canonicalName)) ?? false);
        }

        public static bool HasCanonicalModifierTables(IDatabase? database = null)
        {
            var target = database ?? Database;
            if (target is Base.Data_Classes.Database { IsPublishedRuntimeCatalog: true } published)
                return published.GetPublishedClassAttributeProfiles()
                    .Any(profile => profile.NamedTables.Count > 0);
            return target.ClassAttributes?.Count > 0 &&
                   target.ClassAttributes.Values.Any(c => c.NamedTables.Count > 0);
        }

        public static void EnsureCanonicalModifierTablesLoaded(IDatabase? database = null)
        {
            var target = database ?? Database;
            if (HasCanonicalModifierTables(target))
            {
                return;
            }

            var databaseName = ReferenceEquals(target, Database) ? DatabaseName : "selected";
            throw new InvalidOperationException(
                $"Database '{databaseName}' does not contain canonical class attribute tables. Legacy AttribMods are no longer supported; re-import or rebuild this database with canonical class attributes.");
        }

        public static bool TryGetClassModifier(string className, string tableName, int zeroBasedLevel, out float value)
        {
            value = 1.0f;
            if (string.IsNullOrWhiteSpace(tableName))
            {
                return false;
            }

            var canonicalName = NormalizeModifierTableName(tableName);
            if (!TryGetClassAttributeProfile(className, out var profile))
            {
                return true;
            }

            if (!profile.TryGetNamedTableValue(canonicalName, zeroBasedLevel, out var tableValue))
            {
                return true;
            }

            value = tableValue;
            return true;
        }

        public static bool TryGetClassAttributeTable(string className, out OmniClassAttributeTable classAttributes)
        {
            classAttributes = null!;
            if (string.IsNullOrWhiteSpace(className)) return false;
            if (Database is Base.Data_Classes.Database concrete)
                return concrete.TryGetClassAttributeTableSnapshot(className, out classAttributes);
            var tables = Database.ClassAttributes;
            return !string.IsNullOrWhiteSpace(className) &&
                   tables != null &&
                   tables.TryGetValue(className, out classAttributes);
        }

        /// <summary>
        /// Read the published runtime profile, or a defensive snapshot of an unpublished
        /// import/editor record. Editor mutations invalidate the published profile.
        /// </summary>
        public static bool TryGetClassAttributeProfile(string className, out ClassAttributeProfile profile) =>
            TryGetClassAttributeProfile(Database, className, out profile);

        internal static bool TryGetClassAttributeProfile(
            IDatabase database,
            string className,
            out ClassAttributeProfile profile)
        {
            profile = null!;
            if (string.IsNullOrWhiteSpace(className))
                return false;

            if (database is Base.Data_Classes.Database concrete &&
                concrete.TryGetPublishedClassAttributeProfile(className, out profile))
                return true;

            if (database.ClassAttributes == null ||
                !database.ClassAttributes.TryGetValue(className, out var source))
                return false;

            profile = ClassAttributeProfile.FromOmniTable(source);
            return true;
        }

        public static OmniDataProviderId GetDataProviderId()
        {
            return Database?.DataProviderId ?? OmniDataProviderId.Unknown;
        }

        public static PlannerRulesetId GetPlannerRulesetId()
        {
            return Database?.PlannerRulesetId ?? PlannerRulesetId.Legacy;
        }

        public static ServerRulesProfile GetServerRulesProfile()
        {
            return ServerRulesProfileResolver.Resolve(GetDataProviderId(), GetPlannerRulesetId());
        }

        public static BuildProgressionMetadata GetBuildProgressionMetadata(string? dataPath = null)
        {
            var metadata = Database.BuildProgressionMetadata;
            if (metadata == null || !metadata.HasCharacterLevels)
            {
                throw new InvalidDataException(MissingBuildProgressionMetadataMessage);
            }

            metadata.GrantedSlotRules ??= [];
            return metadata;
        }

        public static BuildProgressionPolicy GetBuildProgressionPolicy(string? dataPath = null)
        {
            return new BuildProgressionPolicy(GetBuildProgressionMetadata(dataPath));
        }

        internal static EnhancementMathPolicy GetEnhancementMathPolicy()
        {
            return GetServerRulesProfile().GetEnhancementMathPolicy(RuntimeEnhancementImportMetadata);
        }

        internal static ProcRulesPolicy GetProcRulesPolicy()
        {
            return GetServerRulesProfile().ProcRulesPolicy;
        }

        internal static SlottingRulesPolicy GetSlottingRulesPolicy()
        {
            return GetServerRulesProfile().SlottingRulesPolicy;
        }

        internal static SlottingValidationResult ValidateEnhancementForPower(IPower? power, int enhancementId)
        {
            return GetServerRulesProfile().ValidateEnhancementForPower(power, enhancementId);
        }

        internal static SlottingValidationResult ValidateEnhancementSlot(Build? build, int powerIndex, int slotIndex, int enhancementId)
        {
            return GetServerRulesProfile().ValidateEnhancementSlot(build, powerIndex, slotIndex, enhancementId);
        }

        public static IPlannerRuleset GetPlannerRuleset()
        {
            return GetServerRulesProfile().Ruleset;
        }

        public static bool UsesCanonicalPlannerMath()
        {
            return GetServerRulesProfile().UsesCanonicalPlannerMath;
        }

        public static bool UsesCanonicalOmniPlannerMath()
        {
            return UsesCanonicalPlannerMath();
        }

        public static bool TryGetClassAttributeBase(string className, string attribute, out float value)
        {
            value = 0;
            return TryGetClassAttributeProfile(className, out var profile) &&
                   profile.Base.TryGetValue(attribute, out value);
        }

        public static bool TryGetClassAttributeMin(string className, string attribute, out float value)
        {
            value = 0;
            return TryGetClassAttributeProfile(className, out var profile) &&
                   profile.Min.TryGetValue(attribute, out value);
        }

        public static bool TryGetClassAttributeStrengthMin(string className, string attribute, out float value)
        {
            value = 0;
            return TryGetClassAttributeProfile(className, out var profile) &&
                   profile.StrengthMin.TryGetValue(attribute, out value);
        }

        public static bool TryGetClassAttributeResistanceMin(string className, string attribute, out float value)
        {
            value = 0;
            return TryGetClassAttributeProfile(className, out var profile) &&
                   profile.ResistanceMin.TryGetValue(attribute, out value);
        }

        public static bool TryGetClassAttributeDiminishingStrength(string className, string attribute, out float value)
        {
            value = 0;
            return TryGetClassAttributeProfile(className, out var profile) &&
                   profile.DiminishingStrength.TryGetValue(attribute, out value);
        }

        public static bool TryGetClassAttributeDiminishingCurrent(string className, string attribute, out float value)
        {
            value = 0;
            return TryGetClassAttributeProfile(className, out var profile) &&
                   profile.DiminishingCurrent.TryGetValue(attribute, out value);
        }

        public static bool TryGetClassAttributeMax(string className, string attribute, int zeroBasedLevel, out float value)
        {
            return TryGetClassLeveledAttribute(className, attribute, zeroBasedLevel, AttributeTableKind.Max, out value);
        }

        public static bool TryGetClassAttributeMaxMax(string className, string attribute, int zeroBasedLevel, out float value)
        {
            return TryGetClassLeveledAttribute(className, attribute, zeroBasedLevel, AttributeTableKind.MaxMax, out value);
        }

        public static bool TryGetClassAttributeStrengthMax(string className, string attribute, int zeroBasedLevel, out float value)
        {
            return TryGetClassLeveledAttribute(className, attribute, zeroBasedLevel, AttributeTableKind.StrengthMax, out value);
        }

        public static bool TryGetClassAttributeResistanceMax(string className, string attribute, int zeroBasedLevel, out float value)
        {
            return TryGetClassLeveledAttribute(className, attribute, zeroBasedLevel, AttributeTableKind.ResistanceMax, out value);
        }

        private static bool TryGetClassLeveledAttribute(string className, string attribute, int zeroBasedLevel, AttributeTableKind tableKind, out float value)
        {
            value = 0;
            if (!TryGetClassAttributeProfile(className, out var profile))
            {
                return false;
            }

            return tableKind switch
            {
                AttributeTableKind.Max => profile.TryGetMax(attribute, zeroBasedLevel, out value),
                AttributeTableKind.MaxMax => profile.TryGetMaxMax(attribute, zeroBasedLevel, out value),
                AttributeTableKind.StrengthMax => profile.TryGetStrengthMax(attribute, zeroBasedLevel, out value),
                AttributeTableKind.ResistanceMax => profile.TryGetResistanceMax(attribute, zeroBasedLevel, out value),
                _ => false
            };
        }

        public static string ResolveClassName(Archetype? archetype = null)
        {
            return ResolveClassArchetype(archetype)?.ClassName ?? string.Empty;
        }

        private static Archetype? ResolveClassArchetype(Archetype? archetype) =>
            archetype ?? BuildEvaluationScope.Current?.Archetype ??
            MidsContext.Character?.Archetype ?? MidsContext.Archetype;

        private static int ResolveClassCombatLevel(int? zeroBasedLevel) =>
            zeroBasedLevel ?? BuildEvaluationScope.Current?.MathLevel ?? MidsContext.MathLevelBase;

        public static int GetClassHitPoints(Archetype? archetype = null, int? zeroBasedLevel = null)
        {
            var fallback = ResolveClassArchetype(archetype)?.Hitpoints ?? 0;
            return (int)Math.Round(GetClassMaxAttribute(archetype, "hit_points", fallback, zeroBasedLevel));
        }

        public static float GetClassHitPointCap(Archetype? archetype = null, int? zeroBasedLevel = null)
        {
            var resolvedArchetype = ResolveClassArchetype(archetype);
            var fallback = resolvedArchetype?.HPCap ?? 0;
            return GetClassLeveledAttributeOrLegacy(
                resolvedArchetype?.ClassName ?? string.Empty, "hit_points", AttributeTableKind.MaxMax,
                ResolveClassCombatLevel(zeroBasedLevel), fallback, resolvedArchetype?.AttributeProfile,
                allowGlobalLookup: archetype == null);
        }

        public static float GetClassDamageCap(Archetype? archetype = null, int? zeroBasedLevel = null)
        {
            return GetClassDamageCap(archetype, Enums.eDamage.Smashing, zeroBasedLevel);
        }

        public static float GetClassDamageCap(Archetype? archetype, Enums.eDamage damageType, int? zeroBasedLevel = null)
        {
            var resolvedArchetype = ResolveClassArchetype(archetype);
            var className = resolvedArchetype?.ClassName ?? string.Empty;
            var level = ResolveClassCombatLevel(zeroBasedLevel);
            if (TryGetArchetypeAttributeProfile(resolvedArchetype, archetype == null, out var profile))
            {
                var attribute = DamageTypeAttribute(damageType);
                if (profile.TryGetStrengthMax(attribute, level, out var namedCap))
                    return namedCap;
                throw new InvalidDataException($"Class '{className}' is missing strength cap '{attribute}'.");
            }

            return GetClassMaxAttribute(archetype, "damage", resolvedArchetype?.DamageCap ?? 0, level);
        }

        public static float GetClassRechargeCap(Archetype? archetype = null, int? zeroBasedLevel = null)
        {
            return GetClassMaxAttribute(archetype, "recharge_time", ResolveClassArchetype(archetype)?.RechargeCap ?? 0, zeroBasedLevel);
        }

        public static float GetClassRegenCap(Archetype? archetype = null, int? zeroBasedLevel = null)
        {
            return GetClassMaxAttribute(archetype, "regeneration", ResolveClassArchetype(archetype)?.RegenCap ?? 0, zeroBasedLevel);
        }

        public static float GetClassRecoveryCap(Archetype? archetype = null, int? zeroBasedLevel = null)
        {
            return GetClassMaxAttribute(archetype, "recovery", ResolveClassArchetype(archetype)?.RecoveryCap ?? 0, zeroBasedLevel);
        }

        public static float GetClassResistanceCap(Archetype? archetype = null, int? zeroBasedLevel = null)
        {
            return GetClassResistanceCap(archetype, Enums.eDamage.Smashing, zeroBasedLevel);
        }

        public static float GetClassResistanceCap(Archetype? archetype, Enums.eDamage damageType, int? zeroBasedLevel = null)
        {
            var resolvedArchetype = ResolveClassArchetype(archetype);
            var className = resolvedArchetype?.ClassName ?? string.Empty;
            var level = ResolveClassCombatLevel(zeroBasedLevel);
            var fallback = resolvedArchetype?.ResCap ?? 0;
            return GetClassResistanceCapOrLegacy(
                className, damageType, level, fallback, resolvedArchetype?.AttributeProfile,
                allowGlobalLookup: archetype == null);
        }

        private static float GetClassResistanceCapOrLegacy(
            string className, Enums.eDamage damageType, int zeroBasedLevel, float legacyFallback,
            ClassAttributeProfile? boundProfile = null, bool allowGlobalLookup = true)
        {
            var profile = ResolveClassAttributeProfile(className, boundProfile, allowGlobalLookup);
            if (profile != null)
            {
                var attribute = DamageTypeAttribute(damageType);
                if (profile.TryGetResistanceMax(attribute, zeroBasedLevel, out var namedCap))
                    return namedCap;
                throw new InvalidDataException($"Class '{className}' is missing resistance cap '{attribute}'.");
            }

            // Old binary databases have only a scalar cap; their historical percent
            // representation is normalized here at the compatibility boundary.
            return legacyFallback > 1f ? legacyFallback / 100f : legacyFallback;
        }

        internal static string DamageTypeAttribute(Enums.eDamage damageType) => damageType switch
        {
            Enums.eDamage.Lethal => "damage_type.lethal",
            Enums.eDamage.Fire => "damage_type.fire",
            Enums.eDamage.Cold => "damage_type.cold",
            Enums.eDamage.Energy => "damage_type.energy",
            Enums.eDamage.Negative => "damage_type.negative_energy",
            Enums.eDamage.Toxic => "damage_type.toxic",
            Enums.eDamage.Psionic => "damage_type.psionic",
            Enums.eDamage.Special => "damage_type.special",
            Enums.eDamage.Unique1 => "damage_type.unique1",
            Enums.eDamage.Unique2 => "damage_type.unique2",
            Enums.eDamage.Unique3 => "damage_type.unique3",
            _ => "damage_type.smashing"
        };

        public static float GetClassPerceptionCap(Archetype? archetype = null, int? zeroBasedLevel = null)
        {
            var resolvedArchetype = ResolveClassArchetype(archetype);
            var fallback = resolvedArchetype?.PerceptionCap ?? 0;
            return GetClassLeveledAttributeOrLegacy(
                resolvedArchetype?.ClassName ?? string.Empty, "perception_radius", AttributeTableKind.MaxMax,
                ResolveClassCombatLevel(zeroBasedLevel), fallback, resolvedArchetype?.AttributeProfile,
                allowGlobalLookup: archetype == null);
        }

        public static float GetClassBaseRecovery(Archetype? archetype = null)
        {
            return GetClassBaseAttribute(archetype, "recovery", ResolveClassArchetype(archetype)?.BaseRecovery ?? 1.67f);
        }

        public static float GetClassBaseRegen(Archetype? archetype = null)
        {
            return GetClassBaseAttribute(archetype, "regeneration", ResolveClassArchetype(archetype)?.BaseRegen ?? 1f);
        }

        public static float GetClassBaseThreat(Archetype? archetype = null)
        {
            return GetClassBaseAttribute(archetype, "threat_level", ResolveClassArchetype(archetype)?.BaseThreat ?? 1f);
        }

        public static float GetClassBaseToHit(Archetype? archetype = null)
        {
            return GetClassBaseAttribute(archetype, "to_hit", CalculationServerData.BaseToHit);
        }

        public static float GetPlayerCombatModifier(string metric, int relativeLevel, int teamSize)
        {
            var block = DatabaseSessionManager.Instance.Current.RuntimeParameterContract.Blocks.FirstOrDefault(candidate =>
                candidate.Category == RuntimeParameterCategory.CombatModifierTables && candidate.Complete);
            if (block == null) return 1f;
            var bands = block.Tables.FirstOrDefault(table =>
                table.Name.Equals("player_team_bands", StringComparison.OrdinalIgnoreCase));
            if (bands == null || bands.Columns != 2) return 1f;
            var clampedTeamSize = Math.Clamp(teamSize, 1, 8);
            var row = Enumerable.Range(0, bands.Rows).FirstOrDefault(index =>
                clampedTeamSize >= bands.Values[index * 2] && clampedTeamSize <= bands.Values[index * 2 + 1]);
            return ReadCombatModifier(block, "player", metric, relativeLevel, row);
        }

        public static bool HasCombatModifierTables() =>
            DatabaseSessionManager.Instance.Current.RuntimeParameterContract.Blocks.Any(candidate =>
                candidate.Category == RuntimeParameterCategory.CombatModifierTables && candidate.Complete);

        public static float GetVillainCombatModifier(string metric, int relativeLevel)
        {
            var block = DatabaseSessionManager.Instance.Current.RuntimeParameterContract.Blocks.FirstOrDefault(candidate =>
                candidate.Category == RuntimeParameterCategory.CombatModifierTables && candidate.Complete);
            return block == null ? 1f : ReadCombatModifier(block, "villain", metric, relativeLevel, 0);
        }

        public static float GetPlayerLevelToHitModifier(int combatLevel)
        {
            var block = DatabaseSessionManager.Instance.Current.RuntimeParameterContract.Blocks.FirstOrDefault(candidate =>
                candidate.Category == RuntimeParameterCategory.CombatLevelBounds && candidate.Complete);
            var table = block?.Tables.FirstOrDefault(candidate =>
                candidate.Name.Equals("player_to_hit_level_mod", StringComparison.OrdinalIgnoreCase));
            if (table == null || table.Values.Count == 0) return 0f;
            var index = Math.Clamp(combatLevel, 1, table.Columns) - 1;
            return checked((float)table.Values[index]);
        }

        public static float GetCombatScalar(string name, float fallback = 0f)
        {
            var block = DatabaseSessionManager.Instance.Current.RuntimeParameterContract.Blocks.FirstOrDefault(candidate =>
                candidate.Category == RuntimeParameterCategory.CombatLevelBounds && candidate.Complete);
            var value = block?.Numbers.FirstOrDefault(candidate =>
                candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return value == null ? fallback : checked((float)value.Value);
        }

        public static int GetLevelShiftEnemyRelativeMaximum(int levelShiftRules)
        {
            var (name, fallback) = levelShiftRules switch
            {
                CombatContextState.AlphaEligibleLevelShiftRules =>
                    ("alpha_eligible_max_enemy_relative_level", 5),
                CombatContextState.IncarnateLevelShiftRules =>
                    ("incarnate_max_enemy_relative_level", 7),
                _ => ("no_shifts_max_enemy_relative_level", 5)
            };
            var block = DatabaseSessionManager.Instance.Current.RuntimeParameterContract.Blocks.FirstOrDefault(candidate =>
                candidate.Category == RuntimeParameterCategory.IncarnateBranches && candidate.Complete);
            var declared = block?.Integers.FirstOrDefault(candidate =>
                candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? fallback;
            var bounded = Math.Clamp(declared, int.MinValue, int.MaxValue);
            var profile = DatabaseSessionManager.Instance.Current.RuntimeStaticPlannerProfile;
            return Math.Clamp((int)bounded,
                profile.MinimumEnemyRelativeLevel,
                profile.MaximumEnemyRelativeLevel);
        }

        private static float ReadCombatModifier(
            RuntimeParameterBlock block,
            string owner,
            string metric,
            int relativeLevel,
            int row)
        {
            var direction = relativeLevel > 0 ? "higher" : "lower";
            var table = block.Tables.FirstOrDefault(candidate =>
                candidate.Name.Equals($"{owner}_{direction}_{metric}", StringComparison.OrdinalIgnoreCase));
            if (table == null || table.Rows <= row || table.Columns <= 0) return 1f;
            var column = Math.Min(Math.Abs(relativeLevel), table.Columns - 1);
            return checked((float)table.Values[row * table.Columns + column]);
        }

        private static float GetClassMaxAttribute(Archetype? archetype, string attribute, float fallback, int? zeroBasedLevel)
        {
            var resolvedArchetype = ResolveClassArchetype(archetype);
            return GetClassLeveledAttributeOrLegacy(
                resolvedArchetype?.ClassName ?? string.Empty, attribute, AttributeTableKind.Max,
                ResolveClassCombatLevel(zeroBasedLevel), fallback, resolvedArchetype?.AttributeProfile,
                allowGlobalLookup: archetype == null);
        }

        private static float GetClassBaseAttribute(Archetype? archetype, string attribute, float fallback)
        {
            var resolvedArchetype = ResolveClassArchetype(archetype);
            return GetClassBaseAttributeOrLegacy(
                resolvedArchetype?.ClassName ?? string.Empty, attribute, fallback, resolvedArchetype?.AttributeProfile,
                allowGlobalLookup: archetype == null);
        }

        private static bool TryGetArchetypeAttributeProfile(
            Archetype? archetype, bool allowGlobalLookup, out ClassAttributeProfile profile)
        {
            if (archetype?.AttributeProfile is { } boundProfile)
            {
                profile = boundProfile;
                return true;
            }

            // An explicit unbound archetype may be a legacy/editor draft from
            // another provider. Its scalar summary is safer than borrowing the
            // active session's profile for a class with the same name.
            if (allowGlobalLookup)
                return TryGetClassAttributeProfile(archetype?.ClassName ?? string.Empty, out profile);
            profile = null!;
            return false;
        }

        private static ClassAttributeProfile? ResolveClassAttributeProfile(
            string className, ClassAttributeProfile? boundProfile, bool allowGlobalLookup) =>
            boundProfile ?? (allowGlobalLookup && TryGetClassAttributeProfile(className, out var catalogProfile)
                ? catalogProfile
                : null);

        private static float GetClassBaseAttributeOrLegacy(
            string className, string attribute, float fallback, ClassAttributeProfile? boundProfile = null,
            bool allowGlobalLookup = true)
        {
            var profile = ResolveClassAttributeProfile(className, boundProfile, allowGlobalLookup);
            if (profile == null) return fallback;
            return profile.Base.TryGetValue(attribute, out var value)
                ? value
                : throw new InvalidDataException($"Class '{className}' is missing base attribute '{attribute}'.");
        }

        private static float GetClassLeveledAttributeOrLegacy(
            string className, string attribute, AttributeTableKind tableKind, int zeroBasedLevel,
            float legacyFallback, ClassAttributeProfile? boundProfile = null, bool allowGlobalLookup = true)
        {
            // Archetype's scalar values are retained for old databases without class tables.
            // Once a class table exists its named, level-specific profile is the only authority.
            var profile = ResolveClassAttributeProfile(className, boundProfile, allowGlobalLookup);
            if (profile == null) return legacyFallback;
            var found = tableKind switch
            {
                AttributeTableKind.Max => profile.TryGetMax(attribute, zeroBasedLevel, out var max) ? max : (float?)null,
                AttributeTableKind.MaxMax => profile.TryGetMaxMax(attribute, zeroBasedLevel, out var maxMax) ? maxMax : null,
                _ => throw new ArgumentOutOfRangeException(nameof(tableKind))
            };
            if (found.HasValue) return found.Value;
            throw new InvalidDataException(
                $"Class '{className}' is missing {tableKind} attribute '{attribute}' at combat level {zeroBasedLevel + 1}.");
        }

        private enum AttributeTableKind
        {
            Max,
            MaxMax,
            StrengthMax,
            ResistanceMax
        }

        public static string NormalizeModifierTableName(string tableName)
        {
            if (string.IsNullOrWhiteSpace(tableName))
            {
                return string.Empty;
            }

            return tableName.Trim();
        }

        public static bool IsKnownServerFallbackModifierTable(string tableName)
        {
            if (string.IsNullOrWhiteSpace(tableName))
            {
                return false;
            }

            // The game source's class_GetNamedTableValue returns 1.0f when an
            // exact named table is absent. These names appear in the export as
            // missing table references, so preserve the source name while using
            // the same constant fallback the server would use.
            return tableName.Trim().ToLowerInvariant() switch
            {
                "ones" => true,
                "melee_one" => true,
                "ranged_one" => true,
                "area_one" => true,
                "melee_levels" => true,
                "ranged_levels" => true,
                "area_levels" => true,
                _ => false
            };
        }

        //Class/Archetype
        public static int NidFromUidClass(string uidClass)
        {
            if (string.IsNullOrEmpty(uidClass))
                return -1;
            if (Classes.ContainsKey(uidClass))
                return Classes[uidClass];
            var index = Database.Classes.TryFindIndex(cls =>
                string.Equals(uidClass, cls.ClassName, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                Classes.Add(uidClass, index);
            return index;
        }

        public static string UidFromNidClass(int nIDClass)
        {
            return nIDClass < 0 || nIDClass > Database.Classes.Length ? string.Empty : Database.Classes[nIDClass].ClassName;
        }

        public static int NidFromUidOrigin(string uidOrigin, int nIDClass)
        {
            if (nIDClass < 0)
                return -1;
            return Database.Classes[nIDClass].Origin
                .TryFindIndex(o => string.Equals(o, uidOrigin, StringComparison.OrdinalIgnoreCase));
        }

        //Powerset Groups
        public static void FillGroupArray()
        {
            CreateCatalogGraphLinker().FillGroupArray();
        }

        //Powersets
        public static int NidFromUidPowerset(string uidPowerset)
        {
            return GetPowersetByName(uidPowerset)?.nID ?? -1;
        }

        public static int NidFromStaticIndexPower(int sidPower)
        {
            if (sidPower < 0)
            {
                return -1;
            }

            return Database.Power.TryFindIndex(p => p.StaticIndex == sidPower);
        }

        public static int NidFromUidPower(string name)
        {
            var normalizedName = NormalizePowerLookupUid(name);
            if (string.IsNullOrWhiteSpace(normalizedName))
            {
                return -1;
            }

            return Database.Power.TryFindIndex(
                power => string.Equals(power?.FullName, normalizedName, StringComparison.OrdinalIgnoreCase));
        }

        public static int PiDFromUidPower(string name)
        {
            return NidFromUidPower(name);
        }

        public static int NidFromUidEntity(string uidEntity)
        {
            return Database.Entities.TryFindIndex(
                se => string.Equals(se.UID, uidEntity, StringComparison.OrdinalIgnoreCase));
        }

        private static int[] NidSets(PowersetGroup? group, int nIDClass, Enums.ePowerSetType nType)
        {
            if ((nType == Enums.ePowerSetType.Inherent || nType == Enums.ePowerSetType.Pool) && nIDClass > -1 && !Database.Classes[nIDClass].Playable)
                return Array.Empty<int>();


            var powersetArray = Database.Powersets;
            if (group != null) powersetArray = group.Powersets.Select(powerset => powerset.Value).ToArray();

            var intList = new List<int>();
            var checkType = nType != Enums.ePowerSetType.None;
            var checkClass = nIDClass > -1;
            foreach (var powerset in powersetArray)
            {
                var isOk = !checkType || powerset.SetType == nType;
                if (checkClass & isOk)
                {
                    if ((powerset.SetType == Enums.ePowerSetType.Primary ||
                         powerset.SetType == Enums.ePowerSetType.Secondary) &&
                        (powerset.nArchetype != nIDClass) & (powerset.nArchetype > -1))
                        isOk = false;
                    if (powerset.Powers.Length > 0 && isOk && powerset.SetType != Enums.ePowerSetType.Inherent &&
                        powerset.SetType != Enums.ePowerSetType.Accolade && powerset.SetType != Enums.ePowerSetType.Temp &&
                        !powerset.Powers[0].AllowedForClass(nIDClass))
                        isOk = false;
                }

                if (isOk)
                    intList.Add(powerset.nID);
            }

            return intList.ToArray();
        }

        public static int[] NidSets(string uidGroup, string uidClass, Enums.ePowerSetType nType)
        {
            return NidSets(Database.PowersetGroups.ContainsKey(uidGroup) ? Database.PowersetGroups[uidGroup] : null,
                NidFromUidClass(uidClass), nType);
        }

        public static int[] NidPowers(int nIDPowerset, int nIDClass = -1)
        {
            //Returns indexes from the POWER array, Not the index within the powerset
            if (nIDPowerset < 0 || nIDPowerset > Database.Powersets.Length - 1)
            {
                return Database.Power
                    .Where(power => power != null && IsVisiblePowerListEntry(power))
                    .Select(power => power!.PowerIndex)
                    .ToArray();
            }

            var powerset = Database.Powersets[nIDPowerset];
            if (nIDClass < 0)
            {
                return powerset.Powers
                    .Where(IsVisiblePowerListEntry)
                    .Select(power => power.PowerIndex)
                    .ToArray();
            }

            return powerset.Powers.FindIndexes(pow => IsVisiblePowerListEntry(pow) && pow.AllowedForClass(nIDClass))
                .Select(idx => powerset.Power[idx])
                .ToArray();
        }

        public static int[] NidPowers(string uidPowerset, string uidClass = "")
        {
            return NidPowers(NidFromUidPowerset(uidPowerset), NidFromUidClass(uidClass));
        }

        public static string[] UidPowers(string uidPowerset, string uidClass = "")
        {
            if (!string.IsNullOrEmpty(uidPowerset))
            {
                var powerset = GetPowersetByName(uidPowerset);
                if (powerset == null)
                {
                    return Array.Empty<string>();
                }

                // A powerset's relationship array is normalized to acquisition
                // level by MatchAllIDs. The global power array has a different
                // identity-oriented order and must not drive editor presentation.
                var filtered = powerset.Powers
                    .Where(IsVisiblePowerListEntry);
                if (!string.IsNullOrWhiteSpace(uidClass))
                {
                    filtered = filtered.Where(pow => pow.AdvancedRequirements.AllowsClass(uidClass));
                }

                return filtered.Select(pow => pow.FullName).ToArray();
            }
            var array = new string[Database.Power.Length];
            for (var index = 0; index < Database.Power.Length; ++index)
                array[index] = Database.Power[index].FullName;
            return array;
        }

        private static int[] NidPowersAtLevel(int iLevel, int nIDPowerset)
        {
            //Accepts a zero-based level and a powerset PowerIndex, and returns an array of indexes
            //with the powerset's power array
            return nIDPowerset < 0 ? Array.Empty<int>() : Database.Powersets[nIDPowerset].Powers.Where(pow => pow.Level - 1 == iLevel).Select(pow => pow.PowerIndex).ToArray();
        }

        public static int[] NidPowersAtLevelBranch(int iLevel, int nIDPowerset)
        {
            //ZERO-based level
            if (nIDPowerset < 0)
            {
                return Array.Empty<int>();
            }

            if (Database.Powersets[nIDPowerset].nIDTrunkSet < 0)
            {
                //Regular set
                return NidPowersAtLevel(iLevel, nIDPowerset);
            }
            //Branching powerset
            var powerset1 = NidPowersAtLevel(iLevel, nIDPowerset);
            var powerset2 = NidPowersAtLevel(iLevel, Database.Powersets[nIDPowerset].nIDTrunkSet);
            return powerset2.Concat(powerset1).ToArray();
        }

        public static void SaveJsonDatabase(ISerialize serializer, bool msgOnCompletion = true)
        {
            EnsureCanonicalModifierTablesLoaded();
            //var jsonSerializer = new JsonSerializer();

            var zipContent = new MemoryStream();
            var archive = new ZipArchive(zipContent, ZipArchiveMode.Create);
            AddZipFileEntry("Database.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database)), archive);
            AddZipFileEntry("Archetypes.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Classes)), archive);
            AddZipFileEntry("Enhancement.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Enhancements)), archive);
            AddZipFileEntry("EnhancementClasses.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.EnhancementClasses)), archive);
            AddZipFileEntry("Entities.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Entities)), archive);
            AddZipFileEntry("Levels.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Levels)), archive);
            AddZipFileEntry("Powers.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Power)), archive);
            AddZipFileEntry("PowerSets.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Powersets)), archive);
            AddZipFileEntry("PowerSetGroups.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.PowersetGroups)), archive);
            AddZipFileEntry("Recipes.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Recipes)), archive);
            AddZipFileEntry("Salvage.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Salvage)), archive);
            archive.Dispose();
            File.WriteAllBytes(Path.Combine(Application.StartupPath, @"Data\Mids.zip"), zipContent.ToArray());

            if (msgOnCompletion)
            {
                MessageBox.Show("Export completed.");
            }
        }

        public static void SaveJsonDatabaseProgress(ISerialize serializer, IntPtr frmProgressHandle, IWin32Window parent, bool msgOnCompletion = false)
        {
            EnsureCanonicalModifierTablesLoaded();
            //var jsonSerializer = new JsonSerializer();

            Form prg = (Form)Control.FromHandle(frmProgressHandle);
            if (prg == null)
            {
                SaveJsonDatabase(serializer, msgOnCompletion);
                return;
            }

            //prg.BeginInvoke(new Action(() => prg.ShowDialog()));

            var zipContent = new MemoryStream();
            prg.Text = "|0|Creating Zip archive...";
            var archive = new ZipArchive(zipContent, ZipArchiveMode.Create);

            prg.Text = "|8|Exporting Main database...";
            AddZipFileEntry("Database.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database)), archive);

            prg.Text = "|15|Exporting Archetypes...";
            AddZipFileEntry("Archetypes.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Classes)), archive);

            prg.Text = "|23|Exporting Enhancements database...";
            AddZipFileEntry("Enhancement.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Enhancements)), archive);

            prg.Text = "|31|Exporting Enhancement Classes...";
            AddZipFileEntry("EnhancementClasses.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.EnhancementClasses)), archive);

            prg.Text = "|38|Exporting Entities database...";
            AddZipFileEntry("Entities.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Entities)), archive);

            prg.Text = "|46|Exporting Levels database...";
            AddZipFileEntry("Levels.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Levels)), archive);

            prg.Text = "|54|Exporting Powers...";
            AddZipFileEntry("Powers.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Power)), archive);

            prg.Text = "|62|Exporting Powersets...";
            AddZipFileEntry("PowerSets.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Powersets)), archive);

            prg.Text = "|69|Exporting Powersets groups...";
            AddZipFileEntry("PowerSetGroups.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.PowersetGroups)), archive);

            prg.Text = "|77|Exporting Recipes database...";
            AddZipFileEntry("Recipes.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Recipes)), archive);

            prg.Text = "|85|Exporting Salvage database...";
            AddZipFileEntry("Salvage.json", Encoding.UTF8.GetBytes(serializer.Serialize(Database.Salvage)), archive);
            archive.Dispose();

            prg.Text = "|92|Writing Zip archive to disk...";
            File.WriteAllBytes(Path.Combine(Application.StartupPath, @"Data\Mids.zip"), zipContent.ToArray());

            prg.Text = "|100|";

            if (msgOnCompletion)
            {
                MessageBox.Show("Export completed.");
            }
        }

        private static void AddZipFileEntry(string fileName, byte[] fileContent, ZipArchive archive)
        {
            var entry = archive.CreateEntry(fileName);
            using var stream = entry.Open();
            stream.Write(fileContent, 0, fileContent.Length);
        }

        public static string[] UidMutexAll()
        {
            var items = new List<string>();
            items = Database.Power.SelectMany(pow => pow.GroupMembership).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            items.Sort();
            return items.ToArray();
        }

        public static IPowerset? GetPowersetByName(string iName)
        {
            //Returns the index of the named set belonging to a named archetype (IE. Invulnerability, Tanker, or Invulnerability, Scrapper)
            var strArray = iName.Split('.');
            switch (strArray.Length)
            {
                case < 2:
                    return null;
                case > 2:
                    iName = $"{strArray[0]}.{strArray[1]}";
                    break;
            }

            var key = strArray[0];
            if (!Database.PowersetGroups.ContainsKey(key))
                return null;
            var powersetGroup = Database.PowersetGroups[key];
            return powersetGroup.Powersets.ContainsKey(iName) ? powersetGroup.Powersets[iName] : null;
        }

        public static IPowerset? GetPowersetByName(string iName, string iArchetype)
        {
            var idx = GetArchetypeByName(iArchetype)?.Idx;
            if (idx == null) return null;
            foreach (var powerset1 in Database.Powersets)
            {
                if (powerset1 != null && (idx != powerset1.nArchetype && powerset1.nArchetype != -1 ||
                                          !string.Equals(iName, powerset1.DisplayName, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (powerset1 != null && powerset1.SetType != Enums.ePowerSetType.Ancillary)
                {
                    return powerset1;
                }

                if (powerset1 != null && powerset1.Power.Length > 0 && powerset1.Powers[0].AllowedForClass((int)idx))
                {
                    return powerset1;
                }
            }

            return null;
        }

        public static IPowerset? GetPowersetByName(string iName, string iArchetype, bool restrictGroups)
        {
            var idx = GetArchetypeByName(iArchetype)?.Idx;
            if (idx == null) return null;
            foreach (var powerset1 in Database.Powersets)
            {
                if (idx != powerset1?.nArchetype && powerset1?.nArchetype != -1 ||
                    !string.Equals(iName, powerset1?.DisplayName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (restrictGroups & powerset1?.SetType != Enums.ePowerSetType.Primary &
                    powerset1?.SetType != Enums.ePowerSetType.Secondary & powerset1?.SetType != Enums.ePowerSetType.Pool &
                    powerset1?.SetType != Enums.ePowerSetType.Ancillary)
                {
                    continue;
                }

                if (powerset1?.SetType != Enums.ePowerSetType.Ancillary)
                {
                    return powerset1;
                }

                if (powerset1.Power.Length > 0 && powerset1.Powers[0].AllowedForClass((int)idx))
                {
                    return powerset1;
                }
            }

            return null;
        }

        public static IPowerset? GetPowersetByIndex(int idx)
        {
            try
            {
                return Database.Powersets[idx];
            }
            catch (Exception)
            {
                return null;
            }
        }

        //Pine
        public static IPowerset? GetPowersetByName(string iName, Enums.ePowerSetType iSet)
        {
            //Returns the index of the named set of a given type
            //(IE, you can request Invulnerability from Primary (type 0), which is a tank set
            // or you can request Secondary (Type 1) which is the scrapper version)
            return Database.Powersets.FirstOrDefault(powerset =>
                iSet == powerset?.SetType && string.Equals(iName, powerset.DisplayName, StringComparison.OrdinalIgnoreCase));
        }

        public static IPowerset? GetPowersetByID(string iName, Enums.ePowerSetType iSet)
        {
            //Returns a powerset by its SetName property, not the DisplayName property.
            //(IE, you can request Invulnerability from Primary (type 0), which is a tank set
            // or you can request Secondary (Type 1) which is the scrapper version)
            return Database.Powersets.FirstOrDefault(ps =>
                iSet == ps?.SetType && string.Equals(iName, ps.SetName, StringComparison.OrdinalIgnoreCase));
        }

        public static IPowerset? GetPowersetByFullname(string name)
        {
            return Database.Powersets.FirstOrDefault(x => x != null && x.FullName.Equals(name));
        }

        public static IPowerset? GetInherentPowerset()
        {
            return Database.Powersets.FirstOrDefault(ps => ps.SetType == Enums.ePowerSetType.Inherent);
        }

        public static Archetype? GetArchetypeByName(string iArchetype)
        {
            return Database.Classes.FirstOrDefault(cls =>
                string.Equals(iArchetype, cls?.DisplayName, StringComparison.OrdinalIgnoreCase));
        }

        public static Archetype? GetArchetypeByClassName(string iArchetype)
        {
            return Database.Classes.FirstOrDefault(cls =>
                string.Equals(iArchetype, cls?.ClassName, StringComparison.OrdinalIgnoreCase));
        }

        public static int GetOriginByName(Archetype? archetype, string iOrigin)
        {
            for (var index = 0; index < archetype?.Origin.Length; ++index)
                if (string.Equals(iOrigin, archetype.Origin[index], StringComparison.OrdinalIgnoreCase))
                    return index;
            return 0;
        }

        public static int GetPowerIndexByDisplayName(string iName, int iArchetype)
        {
            var pw = Database.Power.DefaultIfEmpty(null).FirstOrDefault(p => p != null && p.DisplayName == iName && p.GetPowerSet()?.nArchetype == iArchetype | p.GetPowerSet()?.nArchetype == -1);
            if (pw == null)
            {
                return -1;
            }

            return Array.IndexOf(Database.Power, pw);
        }

        public static IPower? GetPowerByDisplayName(string iName, int iArchetype)
        {
            return Database.Power
                .DefaultIfEmpty(null)
                .FirstOrDefault(p => p != null &&
                                     p.DisplayName == iName &&
                                     p.FullName.StartsWith("Inherent") | p.FullName.StartsWith("Temporary_Powers") |
                                     p.FullName.StartsWith("Incarnate") | p.GetPowerSet().nArchetype == iArchetype |
                                     p.GetPowerSet().nArchetype == -1 &&
                                     !p.FullName.StartsWith("Incarnate.Ion_Judgement") &&
                                     !p.FullName.StartsWith("Incarnate.Lore_Pet_"));
        }

        public static IPower? GetPowerByDisplayName(string iName, int iArchetype, IList<string> listPowersets)
        {
            return Database.Power
                .DefaultIfEmpty(null)
                .FirstOrDefault(p => p != null &&
                                     p.DisplayName == iName &&
                                     p.FullName.StartsWith("Inherent") | p.FullName.StartsWith("Temporary_Powers") |
                                     p.FullName.StartsWith("Incarnate") | 
                                     (listPowersets.Contains(p.GetPowerSet().FullName) &&
                                      p.GetPowerSet().nArchetype == iArchetype | p.GetPowerSet().nArchetype == -1) &&
                                     !p.FullName.StartsWith("Incarnate.Ion_Judgement") &&
                                     !p.FullName.StartsWith("Incarnate.Lore_Pet_"));
        }


        public static IPower? GetPowerByFullName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            var index = NidFromUidPower(name);
            return index >= 0 && index < Database.Power.Length
                ? Database.Power[index]
                : null;
        }

        public static string[] GetPowersetNames(int iAT, Enums.ePowerSetType iSet)
        {
            var stringList = new List<string>();
            if (iSet != Enums.ePowerSetType.Pool && iSet != Enums.ePowerSetType.Inherent)
            {
                var numArray = iSet switch
                {
                    Enums.ePowerSetType.Primary => Database.Classes[iAT].Primary,
                    Enums.ePowerSetType.Secondary => Database.Classes[iAT].Secondary,
                    Enums.ePowerSetType.Ancillary => Database.Classes[iAT].Ancillary,
                    _ => Array.Empty<int>()
                };

                stringList.AddRange(numArray.Select(index => Database.Powersets[index].DisplayName));
            }
            else
            {
                stringList.AddRange(from powerset in Database.Powersets
                    where powerset.SetType == iSet
                    select powerset.DisplayName);
            }

            stringList.Sort();
            return stringList.Count > 0 ? stringList.ToArray() : new[] {"No " + Enum.GetName(iSet.GetType(), iSet)};
        }

        private static int[] GetPowersetIndexesByGroup(PowersetGroup group)
        {
            return group.Powersets.Select(powerset => powerset.Value.nID).ToArray();
        }

        public static int[] GetPowersetIndexesByGroupName(string name)
        {
            return !string.IsNullOrEmpty(name) && Database.PowersetGroups.ContainsKey(name)
                ? GetPowersetIndexesByGroup(Database.PowersetGroups[name])
                : new int[1];
        }

        public static IPowerset?[] GetPowersetIndexes(Archetype? at, Enums.ePowerSetType iSet)
        {
            return GetPowersetIndexes(at.Idx, iSet);
        }

        public static IPowerset?[] GetPowersetIndexes(int iAt, Enums.ePowerSetType iSet)
        {
            var powersetList = new List<IPowerset?>();
            if (iSet is Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary &&
                iAt >= 0 && iAt < Database.Classes.Length)
            {
                // Group routing is the authoritative provider contract. A powerset may
                // carry a representative ATClass for legacy identity purposes, so
                // filtering only by nArchetype can incorrectly hide shared sets.
                var routedIndexes = iSet == Enums.ePowerSetType.Primary
                    ? Database.Classes[iAt].Primary
                    : Database.Classes[iAt].Secondary;
                foreach (var powersetIndex in routedIndexes)
                {
                    if (powersetIndex >= 0 && powersetIndex < Database.Powersets.Length)
                        powersetList.Add(Database.Powersets[powersetIndex]);
                }
            }
            else if ((iSet != Enums.ePowerSetType.Pool) & (iSet != Enums.ePowerSetType.Inherent))
            {
                foreach (var ps in Database.Powersets)
                {
                    if ((ps.nArchetype == iAt) & (ps.SetType == iSet))
                    {
                        powersetList.Add(ps);
                    }
                    else if ((iSet == Enums.ePowerSetType.Ancillary) & (ps.SetType == iSet) && ps.ClassOk(iAt))
                    {
                        powersetList.Add(ps);
                    }
                }
            }
            else
            {
                for (var index = 0; index <= Database.Powersets.Length - 1; ++index)
                {
                    if (Database.Powersets[index]?.SetType == iSet)
                    {
                        powersetList.Add(Database.Powersets[index]);
                    }
                }
            }

            powersetList.Sort();
            if (iSet is Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary)
            {
                // A branched set augments its starter set. Keep the starter first so
                // a fresh Arachnos character begins with the actual initial track.
                powersetList = powersetList
                    .OrderBy(powerset => powerset?.nIDTrunkSet >= 0 ? 1 : 0)
                    .ToList();
            }
            return powersetList.ToArray();
        }

        // public static List<IPowerset> GetPowersetsByGroup(string group)
        // {
        //     return new List<IPowerset>();
        // }

        public static int ToDisplayIndex(IPowerset? iPowerset, IPowerset?[] iIndexes)
        {
            for (var index = 0; index < iIndexes.Length; index++)
            {
                if (iIndexes[index].nID == (iPowerset?.nID ?? -1))
                {
                    return index;
                }
            }

            return iIndexes.Length > 0 ? 0 : -1;
        }

        public static bool EnhIsATO(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            var enhData = Database.Enhancements[enhIdx];
            if (enhData.nIDSet == -1) return false;

            var enhSetData = Database.EnhancementSets[enhData.nIDSet];

            return GetSetTypeByIndex(enhSetData.SetType).Name.Contains("Archetype");
        }

        public static bool EnhIsWinterEventE(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            var enhData = Database.Enhancements[enhIdx];
            if (enhData.nIDSet == -1) return false;

            var enhSetData = Database.EnhancementSets[enhData.nIDSet];

            return enhSetData.DisplayName.IndexOf("Avalanche", StringComparison.OrdinalIgnoreCase) > -1 ||
                   enhSetData.DisplayName.IndexOf("Blistering Cold", StringComparison.OrdinalIgnoreCase) > -1 ||
                   enhSetData.DisplayName.IndexOf("Entomb", StringComparison.OrdinalIgnoreCase) > -1 ||
                   enhSetData.DisplayName.IndexOf("Frozen Blast", StringComparison.OrdinalIgnoreCase) > -1 ||
                   enhSetData.DisplayName.IndexOf("Winter's Bite", StringComparison.OrdinalIgnoreCase) > -1;
        }

        public static bool EnhIsMovieE(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            var enhData = Database.Enhancements[enhIdx];
            if (enhData.nIDSet == -1) return false;

            var enhSetData = Database.EnhancementSets[enhData.nIDSet];

            return enhSetData.DisplayName.IndexOf("Overwhelming Force", StringComparison.OrdinalIgnoreCase) > -1;
        }

        public static bool EnhIsIO(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            var enhData = Database.Enhancements[enhIdx];

            return enhData.TypeID is Enums.eType.InventO or Enums.eType.SetO &&
                   !EnhIsNaturallyAttuned(enhIdx);
        }

        // Enh for which a catalyst can be used on OR has been used on already
        // All ATOs, Winter Event sets, all IOs but regular (white grade) ones
        public static bool EnhCanReceiveCatalyst(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            var enhData = Database.Enhancements[enhIdx];

            return EnhIsATO(enhIdx) || EnhIsWinterEventE(enhIdx) || enhData.TypeID == Enums.eType.SetO;
        }

        // Purple grade IOs + Superior ATOs + Superior Winter Event enhancements
        public static bool EnhIsSuperior(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            var enhData = Database.Enhancements[enhIdx];
            if (enhData.RecipeIDX == -1) return false;

            var enhRecipe = Database.Recipes[enhData.RecipeIDX];

            return enhRecipe.Rarity == Recipe.RecipeRarity.UltraRare;
        }

        // Purple grade IOs only
        public static bool EnhIsSuperiorIO(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            var enhData = Database.Enhancements[enhIdx];
            if (enhData.RecipeIDX == -1) return false;

            var enhRecipe = Database.Recipes[enhData.RecipeIDX];

            return enhRecipe.Rarity == Recipe.RecipeRarity.UltraRare && !EnhIsATO(enhIdx) && !EnhIsWinterEventE(enhIdx);
        }

        public static bool EnhIsNaturallyAttuned(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            return EnhIsATO(enhIdx) || EnhIsWinterEventE(enhIdx) || EnhIsMovieE(enhIdx);
        }

        // Enh + catalyst = Superior Enh
        // Basic ATOs, Basic Winter Event sets or purple grade sets
        // For Reference: Attuned_Overwhelming_Force_A
        public static bool CanCatalystUpgradeSuperior(int enhIdx)
        {
            if (enhIdx == -1) return false;
            if (enhIdx >= Database.Enhancements.Length) return false;

            var enhData = Database.Enhancements[enhIdx];
            Recipe.RecipeRarity enhRarity;
            if (enhData.RecipeIDX == -1) enhRarity = Recipe.RecipeRarity.Common;

            var enhRecipe = Database.Recipes[enhData.RecipeIDX];
            enhRarity = enhRecipe.Rarity;

            return EnhIsATO(enhIdx) || EnhIsWinterEventE(enhIdx) || enhRarity == Recipe.RecipeRarity.Rare &&
                enhData.LongName.IndexOf("Superior", StringComparison.OrdinalIgnoreCase) == -1;
        }

        private static string[] GetPurpleSetsEnhUIDList()
        {
            if (PurpleSetsEnhUIDList.Length != 0) return PurpleSetsEnhUIDList;
            
            /*var enh = Database.Enhancements.Where(e =>
                e.nIDSet > -1 &&
                e.RecipeIDX > -1 &&
                Database.Recipes[e.RecipeIDX].Rarity == Recipe.RecipeRarity.UltraRare &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Arachnos &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Blaster &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Brute &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Controller &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Corruptor &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Defender &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Dominator &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Kheldian &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Mastermind &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Scrapper &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Sentinel &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Stalker &&
                Database.EnhancementSets[e.nIDSet].SetType != Enums.eSetType.Tanker
            );*/

            var enhancementSets = Database.EnhancementSets;
            var enh = Database.Enhancements.Where(item =>
                item.nIDSet > -1 &&
                item.RecipeIDX > 1 &&
                Database.Recipes[item.RecipeIDX].Rarity == Recipe.RecipeRarity.UltraRare &&
                !GetSetTypeByIndex(enhancementSets[item.nIDSet].SetType).Name.Contains("Archetype")
            );
                
            PurpleSetsEnhUIDList = enh.Select(e => e.UID).ToArray();

            return PurpleSetsEnhUIDList;
        }

        public static EnhancementSet? GetEnhancementSetFromEnhUid(string uid)
        {
            return Database.EnhancementSets.FirstOrDefault(x => x.Uid == uid);
        }

        public static List<string>? GetEnhancementsInSet(int niDSet)
        {
            return niDSet <= -1 ? null : Database.EnhancementSets[niDSet].Enhancements.Select(enh => Database.Enhancements[enh].UID).ToList();
        }

        private static IEnumerable<string> GetArchetypeEnhancements()
        {
            if (_archetypeEnhancements.Any())
            {
                return _archetypeEnhancements;
            }

            var enhancementSets = Database.EnhancementSets;
            _archetypeEnhancements = Database.Enhancements
                .Where(e => e.nIDSet > -1 &&
                            !string.IsNullOrWhiteSpace(GetSetTypeByIndex(enhancementSets[e.nIDSet].SetType).Name) &&
                            GetSetTypeByIndex(enhancementSets[e.nIDSet].SetType).Name.Contains("Archetype"))
                .Select(e => e.UID)
                .ToList();
            return _archetypeEnhancements;
        }

        private static string[] GetWinterEventEnhUIDList()
        {
            if (WinterEventEnhancements.Length != 0) return WinterEventEnhancements;

            var enhSets = Database.EnhancementSets.Where(e =>
                e.Uid.IndexOf("Avalanche", StringComparison.OrdinalIgnoreCase) > -1 ||
                e.Uid.IndexOf("Blistering_Cold", StringComparison.OrdinalIgnoreCase) > -1 ||
                e.Uid.IndexOf("Entomb", StringComparison.OrdinalIgnoreCase) > -1 ||
                e.Uid.IndexOf("Frozen_Blast", StringComparison.OrdinalIgnoreCase) > -1 ||
                e.Uid.IndexOf("Winters_Bite", StringComparison.OrdinalIgnoreCase) > -1
            );

            WinterEventEnhancements = (from set in enhSets from e in set.Enhancements select Database.Enhancements[e].UID).ToArray();

            return WinterEventEnhancements;
        }

        private static string[] GetMovieEnhUIDList()
        {
            if (MovieEnhUIDList.Length != 0) return MovieEnhUIDList;

            var enhSets = Database.EnhancementSets.Where(e =>
                e.Uid.IndexOf("Overwhelming_Force", StringComparison.OrdinalIgnoreCase) > -1);

            MovieEnhUIDList = (from set in enhSets from e in set.Enhancements select Database.Enhancements[e].UID).ToArray();

            return MovieEnhUIDList;
        }

        public static string GetEnhancementBaseUIDName(string iName)
        {
            var purpleSetsEnh = GetPurpleSetsEnhUIDList();
            var atoSetsEnh = GetArchetypeEnhancements();
            var winterEventEnh = GetWinterEventEnhUIDList();
            var movieEnh = GetMovieEnhUIDList();

            // Purple IOs / Superior ATOs
            if (purpleSetsEnh.Any(e => e.Contains(iName.Replace("Superior_Attuned_", ""))))
            {
                return winterEventEnh.Any(e => e.Contains(iName)) | movieEnh.Any(e => e.Contains(iName))
                    ? iName
                    : iName.Replace("Superior_Attuned_", "Crafted_");
            }

            if (atoSetsEnh.Any(e => e.Contains(iName)) ||
                winterEventEnh.Any(e => e.Contains(iName)) ||
                movieEnh.Any(e => e.Contains(iName)))
            {
                return iName;
            }

            // IOs + SpecialOs
            return iName
                .Replace("Synthetic_", "")
                .Replace("Attuned_", "Crafted_")
                .Replace("Science_", "Magic_")
                .Replace("Mutation_", "Magic_")
                .Replace("Natural__", "Magic_")
                .Replace("Mutation_", "Magic_");
        }

        public static bool EnhHasCatalyst(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return false;

            var baseUidIndex = GetEnhancementByUIDName(GetEnhancementBaseUIDName(uid));
            if (baseUidIndex < 0) return false;

            if (Database.Enhancements[baseUidIndex].TypeID == Enums.eType.InventO) return false;
            var setName = Regex.Replace(uid, @"(Attuned_|Superior_|Crafted_)", string.Empty);

            return Database.EnhancementSets.Count(x => x.Uid.Contains(setName.Remove(setName.Length - 2))) > 1;
        }

        /*public static Dictionary<Enums.eSetType, List<IPower>> SlottablePowers()
        {
            var ret = new Dictionary<Enums.eSetType, List<IPower>>();
            foreach (var power in Database.Power)
            {
                var powerset = power.GetPowerSet();
                if (powerset.SetType != Enums.ePowerSetType.Primary &&
                    powerset.SetType != Enums.ePowerSetType.Secondary &&
                    powerset.SetType != Enums.ePowerSetType.Pool &&
                    powerset.SetType != Enums.ePowerSetType.Ancillary &&
                    powerset.SetType != Enums.ePowerSetType.Inherent) continue;

                var setTypes = power.SetTypes.ToList();
                foreach (var t in setTypes)
                {
                    if (!ret.ContainsKey(t)) ret[t] = new List<IPower>();
                    ret[t].Add(power);
                }
            }

            return ret;
        }*/

        public static List<IPower?> SlottablePowersSetType(int enhSetType)
        {
            var retList = new List<IPower?>();
            foreach (var power in Database.Power)
            {
                var powerset = power.GetPowerSet();
                if (powerset?.SetType != Enums.ePowerSetType.Primary &&
                    powerset?.SetType != Enums.ePowerSetType.Secondary &&
                    powerset?.SetType != Enums.ePowerSetType.Pool &&
                    powerset?.SetType != Enums.ePowerSetType.Ancillary &&
                    powerset?.SetType != Enums.ePowerSetType.Inherent) continue;
                var setTypes = power.SetTypes.ToList();
                var containsType = setTypes.Any(x => x == enhSetType);
                if (containsType)
                {
                    retList.Add(power);
                }
            }

            return retList;
        }

        public static List<IPowerset?> GetEpicPowersets(Archetype atClass)
        {
            if (atClass.DisplayName != "Peacebringer" && atClass.DisplayName != "Warshade")
            {
                return atClass.Ancillary
                    .Select(t => Database.Powersets.FirstOrDefault(p => p.SetType == Enums.ePowerSetType.Ancillary && p.nID.Equals(t)))
                    .ToList();
            }

            return new List<IPowerset?>();
        }

        public static List<IPowerset?> GetEpicPowersets(string atClass)
        {
            if (string.IsNullOrWhiteSpace(atClass) | atClass == "Class_Peacebringer" | atClass == "Class_Warshade")
            {
                return new List<IPowerset?>();
            }

            var archetype = GetArchetypeByClassName(atClass);
            if (archetype == null) return new List<IPowerset?>();

            return archetype.Ancillary
                .Select(t => Database.Powersets.FirstOrDefault(p => p.SetType == Enums.ePowerSetType.Ancillary && p.nID.Equals(t)))
                .ToList();
        }

        public static int GetEnhancementByBoostName(string iName)
        {
            var enhUid = Regex.Replace(iName, ".*(.*)\\.", "");
            
            return Database.Enhancements.TryFindIndex(enh => enh.UID.Contains(enhUid));
        }

        public static EnhancementSet? GetEnhancementSetByBoostName(string name)
        {
            return Database.Enhancements.FirstOrDefault(e => e.UID.Contains(name))?.GetEnhancementSet();
        }

        public static int GetEnhancementByShortName(string iName)
        {
            if (string.IsNullOrWhiteSpace(iName))
            {
                return -1;
            }

            iName = Regex.Replace(iName, @"(.+)\([A0-9]\)$", "$1");
            var typeId = iName.EndsWith("-I") ? Enums.eType.InventO : Enums.eType.Normal;
            // For inventions: remove -I suffix
            iName = Regex.Replace(iName, @"(.+)\-I$", "$1");

            // Display-name-only builds can contain names where one complete
            // set piece is a prefix of another (for example, "Defense" and
            // "Defense/Endurance"). An exact match must win before the classic
            // abbreviated-name compatibility fallback performs a Contains search.
            var fullNameMatch = SelectLegacyNamedEnhancement(
                Database.Enhancements
                    .Select((enhancement, index) => (enhancement, index))
                    .Where(item =>
                        string.Equals(item.enhancement.ShortName, iName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(item.enhancement.Name, iName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(item.enhancement.LongName, iName, StringComparison.OrdinalIgnoreCase))
                    .Select(item => item.index),
                typeId);
            if (fullNameMatch >= 0)
            {
                return fullNameMatch;
            }

            if (!iName.Contains("-"))
            {
                return typeId == Enums.eType.Normal
                    ? Database.Enhancements.TryFindIndex(enh => enh.ShortName.Contains(iName))
                    : Database.Enhancements.TryFindIndex(enh => enh.ShortName.Contains(iName) && enh.TypeID == typeId);
            }

            // Merge double dashes (E.g. Gaussian's set)
            var chunks = iName.Replace("--", "-").Split('-');
            var enhShortName = string.Join("-", chunks[1..]).Trim('-');

            // Notes:
            // - Gaussian's set short name is GssSynFr-
            // - Ann short name matches Annoyance and Annihilation
            // - Sudden Acceleration special is -KB/+KD
            //
            // Attempt to find a matching set ID based on its name trimmed from dashes, that contain
            // an enhancement which dash-trimmed short name matches
            var enhSet = Database.EnhancementSets
                .Select((e, i) => new KeyValuePair<int, EnhancementSet>(i, e))
                .Where(e => e.Value.ShortName.Trim('-') == chunks[0])
                .DefaultIfEmpty(new KeyValuePair<int, EnhancementSet>(-1, new EnhancementSet())) // Dummy default value, only the integer will be used
                .FirstOrDefault(e => e.Value.Enhancements.Select(e => Database.Enhancements[e].ShortName).Any(e => e.Trim('-') == enhShortName))
                .Key;
            
            if (enhSet < 0)
            {
                return -1;
            }

            // Crafted and attuned pieces legitimately share display/short names.
            // The previous ToDictionary call treated those names as unique and
            // threw before a legacy named build could be translated.  Old named
            // MBD data did not preserve crafted-vs-attuned identity, so retain
            // Mids' historical preference for the crafted piece. Exact UIDs are
            // resolved before this compatibility fallback is reached.
            var setEnhancementIndexes = Database.EnhancementSets[enhSet].Enhancements
                .Where(index => index >= 0 && index < Database.Enhancements.Length)
                .Distinct()
                .ToArray();
            var exactMatches = setEnhancementIndexes
                .Where(index => string.Equals(
                    Database.Enhancements[index].ShortName,
                    enhShortName,
                    StringComparison.OrdinalIgnoreCase));
            var exactMatch = SelectLegacyNamedEnhancement(exactMatches, typeId);
            if (exactMatch >= 0)
            {
                return exactMatch;
            }

            // Fetch enhancements with ShortName containing dashes, e.g. SuddAcc--KB/+KD.
            var dashedMatches = setEnhancementIndexes.Where(index =>
                Regex.IsMatch(
                    Database.Enhancements[index].ShortName,
                    $@"^(\-*){Regex.Escape(enhShortName)}(\-*)$",
                    RegexOptions.IgnoreCase));
            var dashedMatch = SelectLegacyNamedEnhancement(dashedMatches, typeId);
            if (dashedMatch >= 0)
            {
                return dashedMatch;
            }

            return -1;
        }

        private static int SelectLegacyNamedEnhancement(
            IEnumerable<int> candidates,
            Enums.eType requestedType)
        {
            var matches = candidates
                .Where(index => index >= 0 && index < Database.Enhancements.Length)
                .Distinct()
                .ToArray();
            if (matches.Length == 0)
            {
                return -1;
            }

            if (requestedType == Enums.eType.InventO)
            {
                var inventionMatch = matches.FirstOrDefault(index =>
                    Database.Enhancements[index].TypeID == Enums.eType.InventO,
                    -1);
                if (inventionMatch >= 0)
                {
                    return inventionMatch;
                }
            }

            var craftedMatch = matches.FirstOrDefault(index =>
                Database.Enhancements[index].UID.StartsWith("Crafted_", StringComparison.OrdinalIgnoreCase),
                -1);
            if (craftedMatch >= 0)
            {
                return craftedMatch;
            }

            return matches[0];
        }

        public static int GetEnhancementFromUid(string? uid)
        {
            if (string.IsNullOrWhiteSpace(uid)) return -1;
            var enhancement = Database.Enhancements.FirstOrDefault(x => x.UID.Equals(uid));
            if (enhancement is null) return -1;
            return enhancement.StaticIndex;
        }

        public static string GetEnhancementUid(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            var enhancementIndex = SelectLegacyNamedEnhancement(
                Database.Enhancements
                    .Select((enhancement, index) => (enhancement, index))
                    .Where(item =>
                        string.Equals(item.enhancement.UID, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(item.enhancement.ShortName, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(item.enhancement.Name, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(item.enhancement.LongName, name, StringComparison.OrdinalIgnoreCase))
                    .Select(item => item.index),
                Enums.eType.Normal);
            return enhancementIndex >= 0
                ? Database.Enhancements[enhancementIndex].UID
                : string.Empty;
        }

        private static string EnhancementUidTranslation(string uidName)
        {
            foreach (var e in EnhTranslationTable)
            {
                if (uidName.Contains(e.Key))
                {
                    return uidName.Replace(e.Key, e.Value);
                }
            }

            return uidName;
        }

        private static string ResolveCanonicalImportedEnhancementUid(string uidName)
        {
            var metadata = RuntimeEnhancementImportMetadata;
            if (metadata?.ClassicEnhancementCanonicalByName == null)
            {
                return uidName;
            }

            return metadata.ClassicEnhancementCanonicalByName.TryGetValue(uidName, out var canonicalName) &&
                   !string.IsNullOrWhiteSpace(canonicalName)
                ? canonicalName
                : uidName;
        }

        public static bool ShouldSuppressImportedEnhancement(IEnhancement? enhancement)
        {
            if (enhancement == null || enhancement.TypeID == Enums.eType.None)
            {
                return true;
            }

            if (string.Equals(enhancement.Name, "OmniHack", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enhancement.UID, "Yins_Omni", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enhancement.ShortName, "Yins_Omni", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var metadata = RuntimeEnhancementImportMetadata;
            return metadata?.ClassicEnhancementCanonicalByName != null &&
                   metadata.ClassicEnhancementCanonicalByName.TryGetValue(enhancement.UID ?? string.Empty, out var canonicalName) &&
                   !string.IsNullOrWhiteSpace(canonicalName) &&
                   !string.Equals(canonicalName, enhancement.UID, StringComparison.OrdinalIgnoreCase);
        }

        public static IReadOnlyList<ClassicEnhancementSourceVariantMetadata> GetClassicEnhancementSourceVariants(string? canonicalUid)
        {
            if (string.IsNullOrWhiteSpace(canonicalUid))
            {
                return Array.Empty<ClassicEnhancementSourceVariantMetadata>();
            }

            var metadata = Database?.EnhancementImportMetadata;
            if (metadata?.ClassicEnhancementSourceNamesByCanonicalName == null ||
                metadata.ClassicEnhancementSourcesByName == null ||
                !metadata.ClassicEnhancementSourceNamesByCanonicalName.TryGetValue(canonicalUid, out var sourceNames))
            {
                return Array.Empty<ClassicEnhancementSourceVariantMetadata>();
            }

            return sourceNames
                .Select(sourceName => metadata.ClassicEnhancementSourcesByName.TryGetValue(sourceName, out var variant) ? variant : null)
                .Where(variant => variant != null)
                .OrderBy(variant => GetClassicTierRank(variant!.Tier))
                .ThenBy(variant => variant!.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Cast<ClassicEnhancementSourceVariantMetadata>()
                .ToArray();
        }

        public static IReadOnlyList<ClassicEnhancementVariantView> GetClassicEnhancementVariants(string? canonicalUid, int enhancementIndex = -1)
        {
            var variants = GetClassicEnhancementSourceVariants(canonicalUid);
            if (variants.Count == 0)
            {
                return Array.Empty<ClassicEnhancementVariantView>();
            }

            return variants
                .Select(variant => ClassicEnhancementVariantResolver.CreateView(canonicalUid ?? string.Empty, enhancementIndex, variant))
                .OrderBy(variant => GetClassicTierRank(variant.Tier))
                .ThenBy(variant => variant.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public static ClassicEnhancementVariantView? ResolveClassicEnhancementVariant(
            int enhancementIndex,
            Enums.eEnhGrade grade,
            int? buildOriginIndex = null,
            string? preferredVariantName = null)
        {
            if (enhancementIndex < 0 || enhancementIndex >= Database.Enhancements.Length)
            {
                return null;
            }

            var enhancement = Database.Enhancements[enhancementIndex];
            if (enhancement?.TypeID != Enums.eType.Normal)
            {
                return null;
            }

            var variants = GetClassicEnhancementVariants(enhancement.UID, enhancementIndex);
            if (variants.Count <= 1)
            {
                return null;
            }

            var originName = GetOriginNameByIndex(buildOriginIndex ?? MidsContext.Character?.Origin ?? AssetManager.OriginIndex);
            return ClassicEnhancementVariantResolver.ResolvePreferredVariant(variants, grade, originName, preferredVariantName);
        }

        public static ClassicEnhancementVariantView? ResolveClassicEnhancementVariant(
            I9Slot slot,
            int? buildOriginIndex = null,
            string? preferredVariantName = null)
        {
            if (slot == null || slot.Enh < 0)
            {
                return null;
            }

            return ResolveClassicEnhancementVariant(slot.Enh, slot.Grade, buildOriginIndex, preferredVariantName);
        }

        public static string GetEnhancementDisplayName(
            int enhancementIndex,
            Enums.eType typeId,
            Enums.eEnhGrade grade,
            int? buildOriginIndex = null,
            bool includeFlavor = true)
        {
            if (enhancementIndex < 0 || enhancementIndex >= Database.Enhancements.Length)
            {
                return string.Empty;
            }

            var enhancement = Database.Enhancements[enhancementIndex];
            return enhancement.LongName ?? enhancement.Name ?? string.Empty;
        }

        public static string GetEnhancementDisplayName(I9Slot slot, int? buildOriginIndex = null, bool includeFlavor = true)
        {
            if (slot == null || slot.Enh < 0 || slot.Enh >= Database.Enhancements.Length)
            {
                return string.Empty;
            }

            var enhancement = Database.Enhancements[slot.Enh];
            return GetEnhancementDisplayName(slot.Enh, enhancement.TypeID, slot.Grade, buildOriginIndex, includeFlavor);
        }

        public static string GetClassicEnhancementProvenance(string? canonicalUid, string separator = " | ")
        {
            var variants = GetClassicEnhancementSourceVariants(canonicalUid);
            if (variants.Count <= 1)
            {
                return string.Empty;
            }

            return "Classic source variants: " + string.Join(separator, variants.Select(variant =>
            {
                var flavor = string.IsNullOrWhiteSpace(variant.Flavor) ? string.Empty : $" [{variant.Flavor}]";
                var icon = string.IsNullOrWhiteSpace(variant.Icon) ? string.Empty : $" <{variant.Icon}>";
                var tier = ClassicEnhancementVariantResolver.NormalizeTier(string.IsNullOrWhiteSpace(variant.NormalizedTier) ? variant.Tier : variant.NormalizedTier);
                return $"{tier}: {variant.DisplayName}{flavor}{icon}";
            }));
        }

        private static int GetClassicTierRank(string? tier)
        {
            return tier?.ToUpperInvariant() switch
            {
                "TO" => 0,
                "TR" => 0,
                "DO" => 1,
                "SO" => 2,
                _ => 3
            };
        }

        public static string GetOriginNameByIndex(int originIndex)
        {
            if (Database?.Origins == null || originIndex < 0 || originIndex >= Database.Origins.Count)
            {
                return string.Empty;
            }

            return Database.Origins[originIndex].Name ?? string.Empty;
        }

        public static int GetEnhancementByUIDName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return -1;
            }

            var exactUidMatch = Database.Enhancements.TryFindIndex(enh =>
                string.Equals(enh.UID, name, StringComparison.OrdinalIgnoreCase));
            if (exactUidMatch >= 0)
            {
                return exactUidMatch;
            }

            name = EnhancementUidTranslation(name);
            name = ResolveCanonicalImportedEnhancementUid(name);

            var e = Database.Enhancements.TryFindIndex(enh => enh.UID.Contains(name));
            if (e >= 0)
            {
                return e;
            }

            // CaltoArm-+Def(Pets) through build recovery
            name = name.Replace("[", "(").Replace("]", ")");
            name = ResolveCanonicalImportedEnhancementUid(name);
            e = Database.Enhancements.TryFindIndex(enh => enh.UID.Contains(name));

            return e >= 0
                ? e
                : GetEnhancementByShortName(name);
        }

        public static int GetEnhancementByName(string iName)
        {
            //takes the ShortName (example: ResDam) and returns the index in the enhancement array
            return Database.Enhancements.TryFindIndex(enh =>
                string.Equals(enh.ShortName, iName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enh.Name, iName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enh.LongName, iName, StringComparison.OrdinalIgnoreCase));
        }

        public static int GetEnhancementByName(string iName, Enums.eType iType)
        {
            //takes the ShortName (example: ResDam) and returns the index in the enhancement array
            return Database.Enhancements.TryFindIndex(enh =>
                enh.TypeID == iType && string.Equals(enh.ShortName, iName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enh.Name, iName, StringComparison.OrdinalIgnoreCase));
        }

        public static int GetEnhancementByName(string iName, string iSet)
        {
            //takes the ShortName (example: ResDam) and returns the index in the enhancement array
            foreach (var enhancementSet in Database.EnhancementSets)
            {
                if (!string.Equals(enhancementSet.ShortName, iSet, StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (var enhancement in enhancementSet.Enhancements)
                    if (string.Equals(Database.Enhancements[enhancementSet.Enhancements[enhancement]].ShortName, iName,
                        StringComparison.OrdinalIgnoreCase))
                        return enhancementSet.Enhancements[enhancement];
            }

            return -1;
        }

        public static int FindEnhancement(string setName, string enhName, int iType, int fallBack)
        {
            for (var index = 0; index < Database.Enhancements.Length; ++index)
            {
                if (Database.Enhancements[index].TypeID != (Enums.eType) iType || !string.Equals(
                    Database.Enhancements[index].ShortName, enhName,
                    StringComparison.OrdinalIgnoreCase))
                    continue;
                int num;
                if (Database.Enhancements[index].TypeID != Enums.eType.SetO)
                    num = index;
                else if (Database.EnhancementSets[Database.Enhancements[index].nIDSet].DisplayName
                    .Equals(setName, StringComparison.OrdinalIgnoreCase))
                    num = index;
                else
                    continue;
                return num;
            }

            if ((fallBack > -1) & (fallBack < Database.Enhancements.Length))
                return fallBack;
            return -1;
        }

        //Pine
        private static int GetRecipeIdxByName(string iName)
        {
            for (var index = 0; index < Database.Recipes.Length; index++)
                if (string.Equals(Database.Recipes[index].InternalName, iName, StringComparison.OrdinalIgnoreCase))
                    return index;
            return -1;
        }

        public static Recipe? GetRecipeByName(string iName)
        {
            return Database.Recipes.FirstOrDefault(recipe =>
                string.Equals(recipe.InternalName, iName, StringComparison.OrdinalIgnoreCase));
        }

        public static string[] UidReferencingPowerFix(string uidPower, string uidNew = "")
        {
            var array = Array.Empty<string>();
            foreach (var p in Database.Power)
            {
                if (p.AdvancedRequirements.RewritePowerReferences(uidPower, uidNew))
                {
                    Array.Resize(ref array, array.Length + 1);
                    array[^1] = p.FullName + " (Requirement)";
                }

                foreach (var fx in p.Effects)
                {
                    if (fx.Summon != uidPower)
                        continue;
                    fx.Summon = uidNew;
                    Array.Resize(ref array, array.Length + 1);
                    array[^1] = p.FullName + " (GrantPower)";
                }
            }

            return array;
        }

        public static int NidFromStaticIndexEnh(int sidEnh)
        {
            int num;
            if (sidEnh < 0)
            {
                num = -1;
            }
            else
            {
                var enhancements = Database.Enhancements;
                for (var index = 0; index < enhancements.Length; ++index)
                    if (enhancements[index].StaticIndex == sidEnh)
                        return index;
                num = -1;
            }

            return num;
        }

        public static int NidFromUidioSet(string uidSet)
        {
            for (var index = 0; index < Database.EnhancementSets.Count; ++index)
                if (string.Equals(Database.EnhancementSets[index].Uid, uidSet, StringComparison.OrdinalIgnoreCase))
                    return index;
            return -1;
        }

        public static int NidFromUidRecipe(string uidRecipe, ref int subIndex)
        {
            //Returns recipe index, and sets SubIndex for the extra int value
            var isSub = (subIndex > -1) & uidRecipe.Contains("_");
            subIndex = -1;
            var uid = isSub ? uidRecipe.Substring(0, uidRecipe.LastIndexOf("_", StringComparison.Ordinal)) : uidRecipe;
            for (var recipeIdx = 0; recipeIdx < Database.Recipes.Length; ++recipeIdx)
            {
                if (!string.Equals(Database.Recipes[recipeIdx].InternalName, uid, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!isSub)
                    return recipeIdx;
                var startIndex = uidRecipe.LastIndexOf("_", StringComparison.Ordinal) + 1;
                if (startIndex < 0 || startIndex > uidRecipe.Length - 1)
                    return -1;
                uid = uidRecipe.Substring(startIndex);
                for (var index2 = 0; index2 < Database.Recipes[recipeIdx].Item.Length; ++index2)
                {
                    if (Database.Recipes[recipeIdx].Item[index2].Level != startIndex)
                        continue;
                    subIndex = index2;
                    return recipeIdx;
                }
            }

            return -1;
        }

        public static int NidFromUidEnh(string uidEnh)
        {
            for (var index = 0; index < Database.Enhancements.Length; ++index)
                if (string.Equals(Database.Enhancements[index].UID, uidEnh, StringComparison.OrdinalIgnoreCase))
                    return index;

            uidEnh = ResolveCanonicalImportedEnhancementUid(EnhancementUidTranslation(uidEnh));
            for (var index = 0; index < Database.Enhancements.Length; ++index)
                if (string.Equals(Database.Enhancements[index].UID, uidEnh, StringComparison.OrdinalIgnoreCase))
                    return index;
            return -1;
        }

        /// <summary>
        /// Fully qualified name is Group.Set.Name. Group is always 'Boosts'. Set is always the same as Name.
        /// </summary>
        /// <param name="uidEnh"></param>
        /// <returns></returns>
        public static int NidFromUidEnhExtended(string uidEnh)
        {
            if (!uidEnh.StartsWith("BOOSTS", true, CultureInfo.CurrentCulture))
                return NidFromUidEnh(uidEnh);
            var boostUid = Regex.Replace(uidEnh, @"^BOOSTS\.(.+?)\..*$", "$1", RegexOptions.IgnoreCase);
            boostUid = ResolveCanonicalImportedEnhancementUid(EnhancementUidTranslation(boostUid));
            for (var index = 0; index < Database.Enhancements.Length; ++index)
                if (string.Equals("BOOSTS." + Database.Enhancements[index].UID + "." + Database.Enhancements[index].UID,
                    uidEnh, StringComparison.OrdinalIgnoreCase))
                    return index;
            return NidFromUidEnh(boostUid);
        }

        public static string DatabaseName
        {
            get
            {
                var provider = DatabaseSessionManager.Instance.Current.Provider;
                if (provider != MidsReborn.Data.ProviderId.Unknown)
                {
                    var localName = DatabaseSessionManager.Instance.Current.Manifest.LocalDatabase.DisplayName;
                    return string.IsNullOrWhiteSpace(localName) ? provider.ToString() : localName;
                }

                return (MidsContext.Config == null
                    ? Path.GetFileNameWithoutExtension(AppDataPaths.DefaultPath)
                    : Path.GetFileNameWithoutExtension(MidsContext.Config.DataPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))) ?? string.Empty;
            }
        }

        private static void CheckEhcBoosts()
        {
            foreach (var power in Database.Power)
            {
                var powerset = power?.GetPowerSet();
                if (powerset?.SetType is Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary or Enums.ePowerSetType.Pool or Enums.ePowerSetType.Ancillary)
                {
                    var boosts = new List<string>();
                    if (power.BoostsAllowed.Length <= 0 && power.Enhancements.Length > 0)
                    {
                        foreach (var enh in power.Enhancements)
                        {
                            boosts.Add(Enum.GetName(typeof(Enums.eBoosts), enh));
                        }

                        power.BoostsAllowed = boosts.ToArray();
                    }
                }
            }
        }

        public static bool RealmUsesToxicDef() => RealmUsesToxicDefense;

        public static bool RealmUsesToxicDefense
        {
            get
            {
                return GetServerRulesProfile().UsesToxicDefense;
            }
        }

        public static void SaveServerData(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileSave(AppDataPaths.ServerDataFile, iPath);
            ServerData.Save(path);
        }
        
        public static bool LoadServerData(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.ServerDataFile, iPath);
            return !File.Exists(path) ? ProformaServerData(iPath) : ServerData.Load(path);
        }

        private static bool ProformaServerData(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileSd, iPath);

            FileStream fileStream;
            BinaryReader reader;
            try
            {
                fileStream = new FileStream(path, FileMode.Open, FileAccess.Read);
                reader = new BinaryReader(fileStream);
            }
            catch
            {
                return false;
            }

            try
            {
                // Historical MHD inventory export reads legacy SData into its own
                // process-wide record. An active provider session returns a detached
                // server-data view, so repeated writes through DatabaseAPI.ServerData
                // would silently update throwaway copies.
                var historicalServerData = global::Mids_Reborn.Core.ServerData.Instance;
                var headerFound = true;
                var header = reader.ReadString();
                if (header != AppDataPaths.Headers.ServerData.Start)
                {
                    headerFound = false;
                }

                if (!headerFound)
                {
                    MessageBox.Show(@"Expected MRB header, got something else!", @"Error Reading Server Data");
                    return false;
                }

                historicalServerData.ManifestUri = reader.ReadString();
                historicalServerData.MaxSlots = reader.ReadInt32();
                historicalServerData.BaseFlySpeed = reader.ReadSingle();
                historicalServerData.BaseJumpHeight = reader.ReadSingle();
                historicalServerData.BaseJumpSpeed = reader.ReadSingle();
                historicalServerData.BasePerception = reader.ReadSingle();
                historicalServerData.BaseRunSpeed = reader.ReadSingle();
                historicalServerData.BaseToHit = reader.ReadSingle();
                historicalServerData.MaxFlySpeed = reader.ReadSingle();
                historicalServerData.MaxJumpSpeed = reader.ReadSingle();
                historicalServerData.MaxRunSpeed = reader.ReadSingle();
                historicalServerData.EnableInherentSlotting = reader.ReadBoolean();
                historicalServerData.HealthSlots = reader.ReadInt32();
                historicalServerData.HealthSlot1Level = reader.ReadInt32();
                historicalServerData.HealthSlot2Level = reader.ReadInt32();
                historicalServerData.StaminaSlots = reader.ReadInt32();
                historicalServerData.StaminaSlot1Level = reader.ReadInt32();
                historicalServerData.StaminaSlot2Level = reader.ReadInt32();
                reader.Close();
                fileStream.Close();
            }
            catch (Exception e)
            {
                reader.Close();
                fileStream.Close();
                MessageBox.Show($@"{e.Message}\r\n{e.StackTrace}");
                return false;
            }

            return true;
        }

        public static void SaveMainDatabase(ISerialize serializer, string? iPath)
        {
            EnsureCanonicalModifierTablesLoaded();
            CheckEhcBoosts();
            var path = AppDataPaths.SelectDataFileSave(AppDataPaths.FileDb, iPath);
            try
            {
                SaveBinaryDatabase(path, writer =>
                {
                    StampDatabasePackageVersion();

                    writer.Write(AppDataPaths.Headers.Db.Start);
                    writer.Write(Database.Version.ToString());
                    writer.Write(-1);
                    writer.Write(Database.Date.ToBinary());
                    writer.Write(Database.Issue);
                    writer.Write(Database.PageVol);
                    writer.Write(Database.PageVolText);
                    writer.Write(AppDataPaths.Headers.Db.Archetypes);
                    writer.Write(Database.Classes.Length - 1);
                    for (var index = 0; index <= Database.Classes.Length - 1; ++index)
                    {
                        Database.Classes[index].StoreTo(ref writer);
                    }

                    writer.Write(AppDataPaths.Headers.Db.Powersets);
                    writer.Write(Database.Powersets.Length - 1);
                    for (var index = 0; index <= Database.Powersets.Length - 1; ++index)
                    {
                        Database.Powersets[index].StoreTo(ref writer);
                    }

                    writer.Write(AppDataPaths.Headers.Db.Powers);
                    writer.Write(Database.Power.Length - 1);
                    for (var index = 0; index <= Database.Power.Length - 1; ++index)
                    {
                        try
                        {
                            Database.Power[index].StoreTo(ref writer);
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine(ex.StackTrace);
                        }
                    }

                    writer.Write(AppDataPaths.Headers.Db.Summons);
                    Database.StoreEntities(writer);
                    Database.StoreOmniMetadata(writer);
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(@"Main database save failed: " + ex.Message);
                return;
            }
        }

        public static Version StampDatabasePackageVersion(DateTime? timestamp = null)
        {
            var effectiveTimestamp = timestamp ?? DateTime.Now;
            Database.Date = effectiveTimestamp;
            Database.Version = ProviderDatabaseVersioner.GetNextVersion(
                Database.Version, DateOnly.FromDateTime(effectiveTimestamp));
            return Database.Version;
        }

        private static void saveEnts()
        {
            var serialized = JsonConvert.SerializeObject(Database.Entities, Formatting.Indented);
            File.WriteAllText($@"{Application.StartupPath}\\data\\Ents.json", serialized);
        }

        public static bool LoadMainDatabase(string iPath, ref IDatabase database)
        {
            ClearLookups();
            var path = $"{iPath.TrimEnd('/', '\\')}{Path.DirectorySeparatorChar}{Path.GetFileName(AppDataPaths.SelectDataFileLoad(AppDataPaths.FileDb, iPath))}";

            FileStream fileStream;
            BinaryReader reader;
            try
            {
                fileStream = new FileStream(path, FileMode.Open, FileAccess.Read);
                reader = new BinaryReader(fileStream);
            }
            catch
            {
                return false;
            }

            try
            {
                var headerFound = true;
                var header = reader.ReadString();
                if (header != AppDataPaths.Headers.Db.Start)
                {
                    headerFound = false;
                }

                if (!headerFound)
                {
                    MessageBox.Show(@"Expected MRB header, got something else!", @"Error Reading Database");
                    return false;
                }

                database = new Database();
                database.Version = Version.Parse(reader.ReadString());
                var year = reader.ReadInt32();
                if (year > 0)
                {
                    var month = reader.ReadInt32();
                    var day = reader.ReadInt32();
                    database.Date = new DateTime(year, month, day);
                }
                else
                {
                    database.Date = DateTime.FromBinary(reader.ReadInt64());
                }

                database.Issue = reader.ReadInt32();
                database.PageVol = reader.ReadInt32();
                database.PageVolText = reader.ReadString();

                if (reader.ReadString() != AppDataPaths.Headers.Db.Archetypes)
                {
                    MessageBox.Show(@"Expected Archetype Data, got something else!", @"Eeeeee!");
                    reader.Close();
                    fileStream.Close();
                    
                    return false;
                }

                database.Classes = new Archetype?[reader.ReadInt32() + 1];
                for (var index = 0; index < database.Classes.Length; index++)
                {
                    database.Classes[index] = new Archetype(reader)
                    {
                        Idx = index
                    };
                }

                if (reader.ReadString() != AppDataPaths.Headers.Db.Powersets)
                {
                    MessageBox.Show("Expected Powerset Data, got something else!", "Eeeeee!");
                    reader.Close();
                    fileStream.Close();
                    
                    return false;
                }

                var num3 = 0;
                database.Powersets = new IPowerset?[reader.ReadInt32() + 1];
                for (var index = 0; index < database.Powersets.Length; index++)
                {
                    database.Powersets[index] = new Powerset(reader)
                    {
                        nID = index
                    };
                    
                    if (++num3 <= 10)
                    {
                        continue;
                    }

                    num3 = 0;
                    //Application.DoEvents();
                }

                if (reader.ReadString() != AppDataPaths.Headers.Db.Powers)
                {
                    MessageBox.Show("Expected Power Data, got something else!", "Eeeeee!");
                    reader.Close();
                    fileStream.Close();
                    
                    return false;
                }

                database.Power = new IPower[reader.ReadInt32() + 1];
                for (var index = 0; index < database.Power.Length; index++)
                {
                    database.Power[index] = new Power(reader);
                    if (++num3 <= 50)
                    {
                        continue;
                    }

                    num3 = 0;
                    //Application.DoEvents();
                }

                if (reader.ReadString() != AppDataPaths.Headers.Db.Summons)
                {
                    MessageBox.Show("Expected Summon Data, got something else!", "Eeeeee!");
                    reader.Close();
                    fileStream.Close();
                    
                    return false;
                }

                database.LoadEntities(reader);
                database.LoadOmniMetadata(reader);
                reader.Close();
                fileStream.Close();
            }
            catch (Exception e)
            {
                reader.Close();
                fileStream.Close();
                MessageBox.Show($@"{e.Message}\r\n{e.StackTrace}");
                
                return false;
            }

            try
            {
                EnsureCanonicalModifierTablesLoaded(database);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, @"Unsupported Database", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            NormalizeSetTypeTaxonomy(Database);
            return true;
        }

        public static bool LoadMainDatabase(string? iPath)
        {
            ClearLookups();
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileDb, iPath);

            FileStream fileStream;
            BinaryReader reader;
            try
            {
                fileStream = new FileStream(path, FileMode.Open, FileAccess.Read);
                reader = new BinaryReader(fileStream);
            }
            catch
            {
                return false;
            }

            try
            {
                var headerFound = true;
                var header = reader.ReadString();
                if (header != AppDataPaths.Headers.Db.Start)
                {
                    headerFound = false;
                }

                if (!headerFound)
                {
                    MessageBox.Show(@"Expected MRB header, got something else!", @"Error Reading Database");
                    return false;
                }


                Database.Version = Version.Parse(reader.ReadString());
                var year = reader.ReadInt32();
                if (year > 0)
                {
                    var month = reader.ReadInt32();
                    var day = reader.ReadInt32();
                    Database.Date = new DateTime(year, month, day);
                }
                else
                {
                    Database.Date = DateTime.FromBinary(reader.ReadInt64());
                }

                Database.Issue = reader.ReadInt32();
                Database.PageVol = reader.ReadInt32();
                Database.PageVolText = reader.ReadString();

                if (reader.ReadString() != AppDataPaths.Headers.Db.Archetypes)
                {
                    MessageBox.Show(@"Expected Archetype Data, got something else!", @"Eeeeee!");
                    reader.Close();
                    fileStream.Close();
                    return false;
                }

                Database.Classes = new Archetype?[reader.ReadInt32() + 1];
                for (var index = 0; index < Database.Classes.Length; ++index)
                {
                    Database.Classes[index] = new Archetype(reader)
                    {
                        Idx = index
                    };
                }

                if (reader.ReadString() != AppDataPaths.Headers.Db.Powersets)
                {
                    MessageBox.Show("Expected Powerset Data, got something else!", "Eeeeee!");
                    reader.Close();
                    fileStream.Close();
                    return false;
                }

                var num3 = 0;
                Database.Powersets = new IPowerset?[reader.ReadInt32() + 1];
                for (var index = 0; index < Database.Powersets.Length; ++index)
                {
                    Database.Powersets[index] = new Powerset(reader)
                    {
                        nID = index
                    };
                    ++num3;
                    if (num3 <= 10)
                        continue;
                    num3 = 0;
                    Application.DoEvents();
                }

                if (reader.ReadString() != AppDataPaths.Headers.Db.Powers)
                {
                    MessageBox.Show("Expected Power Data, got something else!", "Eeeeee!");
                    reader.Close();
                    fileStream.Close();
                    return false;
                }

                Database.Power = new IPower[reader.ReadInt32() + 1];
                for (var index = 0; index < Database.Power.Length; index++)
                {
                    Database.Power[index] = new Power(reader);
                    ++num3;
                    if (num3 <= 50)
                        continue;
                    num3 = 0;
                    Application.DoEvents();
                }

                if (reader.ReadString() != AppDataPaths.Headers.Db.Summons)
                {
                    MessageBox.Show("Expected Summon Data, got something else!", "Eeeeee!");
                    reader.Close();
                    fileStream.Close();
                    return false;
                }

                Database.LoadEntities(reader);
                Database.LoadOmniMetadata(reader);
                reader.Close();
                fileStream.Close();
            }
            catch (Exception e)
            {
                reader.Close();
                fileStream.Close();
                MessageBox.Show($@"{e.Message}\r\n{e.StackTrace}");
                return false;
            }

            try
            {
                EnsureCanonicalModifierTablesLoaded();
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, @"Unsupported Database", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            return true;
        }

        public static void LoadDatabaseVersion(string? iPath)
        {
            var target = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileDb, iPath);
            Database.Version = GetDatabaseVersion(target);
        }

        private static Version GetDatabaseVersion(string fp)
        {
            var version = new Version();
            if (!File.Exists(fp))
            {
                throw new FileNotFoundException(@"Database file missing, please re-download the application.");
            }
            else
            {
                using var fileStream = new FileStream(fp, FileMode.Open, FileAccess.Read);
                using (var binaryReader = new BinaryReader(fileStream))
                {
                    try
                    {
                        if (binaryReader.ReadString() != AppDataPaths.Headers.Db.Start)
                        {
                            MessageBox.Show(@"Expected MRB header, got something else!");
                        }

                        version = Version.Parse(binaryReader.ReadString());
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Message: {ex.Message}\r\nTrace: {ex.StackTrace}");
                    }

                    binaryReader.Close();
                }

                fileStream.Close();
            }

            return version;
        }

        public static bool LoadEffectIdsDatabase(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileEffectIds, iPath);
            if (File.Exists(path))
            {
                Database.EffectIds.Clear();
                FileStream fileStream;
                BinaryReader reader;
                try
                {
                    fileStream = new FileStream(path, FileMode.Open, FileAccess.Read);
                    reader = new BinaryReader(fileStream);
                }
                catch
                {
                    return false;
                }

                try
                {
                    var efIdCount = reader.ReadInt32();
                    for (var index = 0; index < efIdCount; index++)
                    {
                        Database.EffectIds.Add(reader.ReadString());
                    }

                    reader.Close();
                    fileStream.Close();
                }
                catch
                {
                    reader.Close();
                    fileStream.Close();
                    return false;
                }

                return true;
            }

            return true;
        }

        public static void SaveEffectIdsDatabase(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileSave(AppDataPaths.FileEffectIds, iPath);

            try
            {
                SaveBinaryDatabase(path, writer =>
                {
                    writer.Write(Database.EffectIds.Count);
                    foreach (var effectId in Database.EffectIds)
                    {
                        writer.Write(effectId);
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(@"Failed to save the EffectIds DB: " + ex.Message);
                return;
            }
        }

        public static bool LoadLevelsDatabase(string? iPath)
        {
            Database.Levels = Array.Empty<LevelMap>();
            try
            {
                var policy = GetBuildProgressionPolicy(iPath);
                Database.Levels = policy.CreateChronologyLevels();
                Database.Levels_MainPowers = policy.CreateMainPowerLevels(Database.Levels);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Unable to Load Progression Data", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            return true;
        }

        public static void LoadOrigins(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileOrigins, iPath);

            Database.Origins = new List<Origin>();
            StreamReader streamReader;
            try
            {
                streamReader = new StreamReader(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Message: {ex.Message}\r\nTrace: {ex.StackTrace}", "Error!");
                return;
            }

            try
            {
                if (string.IsNullOrEmpty(FileIO.IOSeekReturn(streamReader, "Version:")))
                    throw new EndOfStreamException("Unable to load Enhancement Class data, version header not found!");
                if (!FileIO.IOSeek(streamReader, "Origin"))
                    throw new EndOfStreamException("Unable to load Origin data, section header not found!");
                string[] strArray;
                do
                {
                    strArray = FileIO.IOGrab(streamReader);
                    if (strArray[0] != "End")
                        Database.Origins.Add(new Origin(strArray[0], strArray[1], strArray[2]));
                    else
                        break;
                } while (strArray[0] != "End");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Message: {ex.Message}\r\nTrace: {ex.StackTrace}");
                streamReader.Close();
                return;
            }

            streamReader.Close();
        }

        public static int GetOriginIDByName(string iOrigin)
        {
            for (var index = 0; index <= Database.Origins.Count - 1; ++index)
                if (string.Equals(iOrigin, Database.Origins[index].Name, StringComparison.OrdinalIgnoreCase))
                    return index;
            return 0;
        }

        public static int IsSpecialEnh(int enhID)
        {
            if (TryGetSetRawMemberPositionForEnhancement(enhID, out var setId, out var rawMemberPosition) &&
                setId >= 0 &&
                setId < Database.EnhancementSets.Count &&
                rawMemberPosition >= 0 &&
                rawMemberPosition < Database.EnhancementSets[setId].SpecialBonus.Length &&
                Database.EnhancementSets[setId].SpecialBonus[rawMemberPosition].Index.Length > 0)
            {
                return rawMemberPosition;
            }

            return -1;
        }

        public static string GetEnhancementNameShortWSet(int iEnh)
        {
            string str;
            if (iEnh < 0 || iEnh > Database.Enhancements.Length - 1)
                str = string.Empty;
            else
                str = Database.Enhancements[iEnh].TypeID switch
                {
                    Enums.eType.Normal => Database.Enhancements[iEnh].ShortName,
                    Enums.eType.SpecialO => Database.Enhancements[iEnh].ShortName,
                    Enums.eType.InventO => "Invention: " + Database.Enhancements[iEnh].ShortName,
                    Enums.eType.SetO => Database.EnhancementSets[Database.Enhancements[iEnh].nIDSet].DisplayName + ": " +
                                        Database.Enhancements[iEnh].ShortName,
                    _ => string.Empty
                };
            return str;
        }

        public static int GetFirstValidEnhancement(int iClass)
        {
            for (var index1 = 0; index1 <= Database.Enhancements.Length - 1; ++index1)
            for (var index2 = 0; index2 <= Database.Enhancements[index1].ClassID.Length - 1; ++index2)
                if (Database.EnhancementClasses[Database.Enhancements[index1].ClassID[index2]].ID == iClass)
                    return index1;
            return -1;
        }

        public static void GuessRecipes()
        {
            foreach (var enhancement in Database.Enhancements)
            {
                if (enhancement.TypeID != Enums.eType.InventO && enhancement.TypeID != Enums.eType.SetO)
                    continue;
                var recipeIdxByName = GetRecipeIdxByName(enhancement.UID);
                if (recipeIdxByName <= -1)
                    continue;
                enhancement.RecipeIDX = recipeIdxByName;
                enhancement.RecipeName = Database.Recipes[recipeIdxByName].InternalName;
            }
        }

        public static void AssignRecipeSalvageIDs()
        {
            var numArray = new int[7];
            var strArray = new string[7];
            foreach (var recipe in Database.Recipes)
            {
                foreach (var recipeEntry in recipe.Item)
                {
                    for (var index1 = 0; index1 <= recipeEntry.Salvage.Length - 1; ++index1)
                    {
                        if (recipeEntry.Salvage[index1] == strArray[index1])
                        {
                            recipeEntry.SalvageIdx[index1] = numArray[index1];
                        }
                        else
                        {
                            recipeEntry.SalvageIdx[index1] = -1;
                            var a = recipeEntry.Salvage[index1];
                            for (var index2 = 0; index2 <= Database.Salvage.Length - 1; ++index2)
                            {
                                if (!string.Equals(a, Database.Salvage[index2].InternalName, StringComparison.OrdinalIgnoreCase))
                                    continue;
                                recipeEntry.SalvageIdx[index1] = index2;
                                numArray[index1] = index2;
                                strArray[index1] = recipeEntry.Salvage[index1];
                                break;
                            }
                        }
                    }
                }
            }
        }

        public static void AssignRecipeIDs()
        {
            foreach (var recipe in Database.Recipes)
            {
                recipe.Enhancement = string.Empty;
                recipe.EnhIdx = -1;
            }

            for (var index1 = 0; index1 <= Database.Enhancements.Length - 1; ++index1)
            {
                if (string.IsNullOrEmpty(Database.Enhancements[index1].RecipeName))
                    continue;
                Database.Enhancements[index1].RecipeIDX = -1;
                var recipeName = Database.Enhancements[index1].RecipeName;
                for (var index2 = 0; index2 <= Database.Recipes.Length - 1; ++index2)
                {
                    if (!recipeName.Equals(Database.Recipes[index2].InternalName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    Database.Recipes[index2].Enhancement = Database.Enhancements[index1].UID;
                    Database.Recipes[index2].EnhIdx = index1;
                    Database.Enhancements[index1].RecipeIDX = index2;
                    break;
                }
            }
        }

        public static void LoadRecipes(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileRecipe, iPath);

            Database.Recipes = Array.Empty<Recipe>();
            FileStream fileStream;
            BinaryReader reader;
            try
            {
                fileStream = new FileStream(path, FileMode.Open, FileAccess.Read);
                reader = new BinaryReader(fileStream);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message + "\n\nRecipe database couldn't be loaded.");
                return;
            }

            var headerFound = true;
            var header = reader.ReadString();
            if (header != AppDataPaths.Headers.Recipe.Start)
            {
                headerFound = false;
            }

            if (!headerFound)
            {
                MessageBox.Show(@"Expected recipe header, got something else!", @"Error Reading Database");
                reader.Close();
                fileStream.Close();
                return;
            }

            Database.RecipeSource1 = reader.ReadString();
            Database.RecipeSource2 = reader.ReadString();
            Database.RecipeRevisionDate = DateTime.FromBinary(reader.ReadInt64());
            var num = 0;
            Database.Recipes = new Recipe[reader.ReadInt32() + 1];
            for (var index = 0; index < Database.Recipes.Length; ++index)
            {
                Database.Recipes[index] = new Recipe(reader);
                ++num;
                if (num <= 100)
                    continue;
                num = 0;
                Application.DoEvents();
            }
            reader.Close();
            fileStream.Close();
        }

        private static void SaveRecipesRaw(ISerialize serializer, string fn, string name)
        {
            var toSerialize = new
            {
                name,
                Database.RecipeSource1,
                Database.RecipeSource2,
                Database.RecipeRevisionDate,
                Database.Recipes
            };
            ConfigData.SaveRawMhd(serializer, toSerialize, fn, null);
        }

        public static void SaveRecipes(ISerialize serializer, string? iPath)
        {
            var path = AppDataPaths.SelectDataFileSave(AppDataPaths.FileRecipe, iPath);

            //SaveRecipesRaw(serializer, path, RecipeName);
            try
            {
                SaveBinaryDatabase(path, writer =>
                {
                    writer.Write(AppDataPaths.Headers.Recipe.Start);
                    writer.Write(Database.RecipeSource1);
                    writer.Write(Database.RecipeSource2);
                    writer.Write(Database.RecipeRevisionDate.ToBinary());
                    writer.Write(Database.Recipes.Length - 1);
                    for (var index = 0; index <= Database.Recipes.Length - 1; ++index)
                    {
                        Database.Recipes[index].StoreTo(writer);
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Message: {ex.Message}\r\nTrace: {ex.StackTrace}");
                return;
            }
        }

        public static void LoadSalvage(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileSalvage, iPath);

            Database.Salvage = Array.Empty<Salvage>();
            FileStream fileStream;
            BinaryReader reader;
            try
            {
                fileStream = new FileStream(path, FileMode.Open, FileAccess.Read);
                reader = new BinaryReader(fileStream);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message + "\n\nSalvage database couldn't be loaded.");
                return;
            }

            try
            {

                var headerFound = true;
                var header = reader.ReadString();

                if (header != AppDataPaths.Headers.Salvage.Start)
                {
                    headerFound = false;
                }

                if (!headerFound)
                {
                    MessageBox.Show(@"Expected recipe header, got something else!", @"Error Reading Database");
                    reader.Close();
                    fileStream.Close();
                    return;
                }

                Database.Salvage = new Salvage[reader.ReadInt32() + 1];
                for (var index = 0; index < Database.Salvage.Length; ++index)
                {
                    Database.Salvage[index] = new Salvage(reader);
                }
                reader.Close();
                fileStream.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Salvage Database file isn't how it should be (" + ex.Message + ")\nNo salvage loaded.");
                Database.Salvage = Array.Empty<Salvage>();
                reader.Close();
                fileStream.Close();
            }
        }

        private static void SaveSalvageRaw(ISerialize serializer, string fn, string name)
        {
            var toSerialize = new
            {
                name,
                Database.Salvage
            };
            ConfigData.SaveRawMhd(serializer, toSerialize, fn, null);
        }

        public static void SaveSalvage(ISerialize serializer, string? iPath)
        {
            var path = AppDataPaths.SelectDataFileSave(AppDataPaths.FileSalvage, iPath);

            //SaveSalvageRaw(serializer, path, SalvageName);
            try
            {
                SaveBinaryDatabase(path, writer =>
                {
                    writer.Write(AppDataPaths.Headers.Salvage.Start);
                    writer.Write(Database.Salvage.Length - 1);
                    for (var index = 0; index <= Database.Salvage.Length - 1; ++index)
                    {
                        Database.Salvage[index].StoreTo(writer);
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Message: {ex.Message}\r\nTrace: {ex.StackTrace}");
                return;
            }
        }

        public static void LoadReplacementTable()
        {
            try
            {
                PowersReplTable.Initialize();
                Database.ReplTable = PowersReplTable.Current;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"An error occurred loading the automatic powers replacement table.\r\nOld powers will now be converted and may appear blank\r\nwhen loading builds.\r\n\r\n{ex.Message}",
                    "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public static void LoadCrypticReplacementTable()
        {
            if (!File.Exists(AppDataPaths.CrypticPowersRepl))
            {
                Database.CrypticReplTable = null;
            }

            try
            {
                CrypticReplTable.Initialize();
                Database.CrypticReplTable = CrypticReplTable.Current;
            }
            catch (Exception)
            {
                Database.CrypticReplTable = null;
            }
        }

        private static void SaveEnhancementDbRaw(ISerialize serializer, string filename, string name)
        {
            var toSerialize = new
            {
                name,
                Database.VersionEnhDb,
                Database.Enhancements,
                Database.EnhancementSets
            };
            ConfigData.SaveRawMhd(serializer, toSerialize, filename, null);
        }

        public static void SaveEnhancementDb(ISerialize serializer, string? iPath)
        {
            var path = AppDataPaths.SelectDataFileSave(AppDataPaths.FileEnhDb, iPath);

            //SaveEnhancementDbRaw(serializer, path, EnhancementDbName);
            try
            {
                SaveBinaryDatabase(path, writer =>
                {
                    writer.Write(AppDataPaths.Headers.EnhDb.Start);
                    writer.Write(Database.VersionEnhDb);
                    writer.Write(Database.Enhancements.Length - 1);

                    for (var index = 0; index <= Database.Enhancements.Length - 1; ++index)
                    {
                        Database.Enhancements[index].StoreTo(writer);
                    }

                    writer.Write(Database.EnhancementSets.Count - 1);
                    for (var index = 0; index <= Database.EnhancementSets.Count - 1; ++index)
                    {
                        Database.EnhancementSets[index].StoreTo(writer);
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Message: {ex.Message}\r\n\nTrace: {ex.StackTrace}");
            }
        }

        private static void SaveBinaryDatabase(string path, Action<BinaryWriter> writeAction)
        {
            var rootDir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(rootDir) && !Directory.Exists(rootDir))
            {
                Directory.CreateDirectory(rootDir);
            }

            var tempFile = Path.Combine(rootDir ?? ".", $"{Path.GetFileNameWithoutExtension(path)}_{Guid.NewGuid():N}.tmp");
            var tempFileReady = false;

            try
            {
                using (var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(fileStream, Encoding.UTF8))
                {
                    writeAction(writer);
                    writer.Flush();
                    fileStream.Flush(true);
                }

                tempFileReady = true;
                ReplaceBinaryDatabase(path, tempFile);
            }
            catch when (!tempFileReady)
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }

                throw;
            }
            catch (Exception ex)
            {
                throw new IOException(
                    $"Unable to replace '{path}' after writing a temporary save. The temporary file was kept at '{tempFile}'.",
                    ex);
            }
        }

        private static void ReplaceBinaryDatabase(string targetFile, string tempFile)
        {
            IOException? lastError = null;

            for (var attempt = 1; attempt <= 8; attempt++)
            {
                try
                {
                    if (File.Exists(targetFile))
                    {
                        File.Replace(tempFile, targetFile, destinationBackupFileName: null);
                    }
                    else
                    {
                        File.Move(tempFile, targetFile);
                    }

                    return;
                }
                catch (IOException ex) when (attempt < 8)
                {
                    lastError = ex;
                    Thread.Sleep(125 * attempt);
                }
            }

            throw lastError ?? new IOException($"Unable to replace '{targetFile}' with temporary save '{tempFile}'.");
        }

        public static void LoadEnhancementDb(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileEnhDb, iPath);

            Database.Enhancements = Array.Empty<IEnhancement>();
            FileStream fileStream;
            BinaryReader reader;
            try
            {
                fileStream = new FileStream(path, FileMode.Open, FileAccess.Read);
                reader = new BinaryReader(fileStream);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message + "\n\nNo Enhancements have been loaded.", "EnhDB Load Failed");
                return;
            }

            try
            {

                var headerFound = true;
                var header = reader.ReadString();

                if (header != AppDataPaths.Headers.EnhDb.Start)
                {
                    headerFound = false;
                }

                if (!headerFound)
                {
                    MessageBox.Show(@"Expected recipe header, got something else!", @"Error Reading Database");
                    reader.Close();
                    fileStream.Close();
                    return;
                }

                reader.ReadSingle();
                var versionEnhDb = Database.VersionEnhDb;
                var num1 = 0;
                Database.Enhancements = new IEnhancement[reader.ReadInt32() + 1];
                for (var index = 0; index < Database.Enhancements.Length; ++index)
                {

                    Database.Enhancements[index] = new Enhancement(reader);
                    ++num1;
                    if (num1 <= 5)
                        continue;
                    num1 = 0;
                    Application.DoEvents();
                }

                Database.EnhancementSets = new EnhancementSetCollection();
                var num2 = reader.ReadInt32() + 1;
                for (var index = 0; index < num2; ++index)
                {
                    Database.EnhancementSets.Add(new EnhancementSet(reader));
                    ++num1;
                    if (num1 <= 5)
                        continue;
                    num1 = 0;
                    Application.DoEvents();
                }

                NormalizeSetTypeTaxonomy(Database);
                reader.Close();
                fileStream.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Enhancement Database file isn't how it should be (" + ex.Message + "\r\n" + ex.StackTrace + ")\nNo Enhancements have been loaded.", "Huh...");
                Database.Enhancements = Array.Empty<IEnhancement>();
                reader.Close();
                fileStream.Close();
            }
        }

        public static bool LoadEnhancementClasses(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileEClasses, iPath);

            using var streamReader = new StreamReader(path);
            Database.EnhancementClasses = Array.Empty<Enums.sEnhClass>();
            try
            {
                if (string.IsNullOrEmpty(FileIO.IOSeekReturn(streamReader, AppDataPaths.Headers.VersionComment)))
                    throw new EndOfStreamException("Unable to load Enhancement Class data, version header not found!");
                if (!FileIO.IOSeek(streamReader, "Index"))
                    throw new EndOfStreamException("Unable to load Enhancement Class data, section header not found!");
                var enhancementClasses = Database.EnhancementClasses;
                string[] strArray;
                do
                {
                    strArray = FileIO.IOGrab(streamReader);
                    if (strArray[0] != "End")
                    {
                        Array.Resize(ref enhancementClasses, enhancementClasses.Length + 1);
                        enhancementClasses[^1].ID = int.Parse(strArray[0]);
                        enhancementClasses[^1].Name = strArray[1];
                        enhancementClasses[^1].ShortName = strArray[2];
                        enhancementClasses[^1].ClassID = strArray[3];
                        enhancementClasses[^1].Desc = strArray[4];
                    }
                    else
                    {
                        break;
                    }
                } while (strArray[0] != "End");

                Database.EnhancementClasses = enhancementClasses;
                Application.DoEvents();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Message: {ex.Message}\r\nTrace: {ex.StackTrace}");
                streamReader.Close();
                return false;
            }

            streamReader.Close();

            return true;
        }

        public static void LoadTypeGrades(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.JsonFileTypeGrades, iPath);
            var jsonData = File.ReadAllText(path);
            var parsedData = JObject.Parse(jsonData);

            var headerResult = parsedData["Name"]?.ToObject<string>();
            if (headerResult != AppDataPaths.Headers.TypeGrade.Start)
            {
                MessageBox.Show(@"Invalid header detected!", @"Error Reading TypeGrades", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var setTypeResults = parsedData["SetTypes"]?.Children().ToList();
            Database.SetTypes = new List<TypeGrade>();
            if (setTypeResults != null)
            {
                foreach (var result in setTypeResults)
                {
                    var setType = result.ToObject<TypeGrade>();
                    setType.Index = Database.SetTypes.Count;
                    Database.SetTypes.Add(setType);
                }
            }

            var enhGradeResults = parsedData["EnhancementGrades"]?.Children().ToList();
            Database.EnhancementGrades = new List<TypeGrade>();
            if (enhGradeResults != null)
            {
                foreach (var result in enhGradeResults)
                {
                    var enhGrade = result.ToObject<TypeGrade>();
                    enhGrade.Index = Database.EnhancementGrades.Count;
                    Database.EnhancementGrades.Add(enhGrade);
                }
            }

            var specEnhResults = parsedData["SpecialEnhancementTypes"]?.Children().ToList();
            Database.SpecialEnhancements = new List<TypeGrade>();
            if (specEnhResults != null)
            {
                foreach (var result in specEnhResults)
                {
                    var specEnh = result.ToObject<TypeGrade>();
                    specEnh.Index = Database.SpecialEnhancements.Count;
                    Database.SpecialEnhancements.Add(specEnh);
                }
            }

            Database.EnhGradeStringLong = new string[4];
            Database.EnhGradeStringShort = new string[4];
            Database.EnhGradeStringLong[0] = "None";
            Database.EnhGradeStringLong[1] = "Training Origin";
            Database.EnhGradeStringLong[2] = "Dual Origin";
            Database.EnhGradeStringLong[3] = "Single Origin";
            Database.EnhGradeStringShort[0] = "None";
            Database.EnhGradeStringShort[1] = "TO";
            Database.EnhGradeStringShort[2] = "DO";
            Database.EnhGradeStringShort[3] = "SO";
            NormalizeSetTypeTaxonomy(Database);
        }

        public static TypeGrade GetSetTypeByName(string name)
        {
            return TryResolveSetType(Database, name, out var setType)
                ? setType
                : default;
        }

        public static TypeGrade GetSetTypeByShortName(string shortName)
        {
            return TryResolveSetType(Database, shortName, out var setType)
                ? setType
                : default;
        }

        public static TypeGrade GetSetTypeByIndex(int index)
        {
            var normalizedIndex = DatabaseSessionManager.Instance.Current.Provider == ProviderId.Unknown
                ? NormalizeSetTypeIndex(index)
                : index;
            return Database.SetTypes.FirstOrDefault(x => x.Index == normalizedIndex);
        }

        public static TypeGrade GetSpecialEnhByIndex(int index)
        {
            return Database.SpecialEnhancements.FirstOrDefault(x => x.Index == index);
        }

        public static TypeGrade GetSpecialEnhByName(string name)
        {
            return Database.SpecialEnhancements.FirstOrDefault(x => x.Name == name);
        }

        /*public static void LoadSetTypeStrings(string iPath)
        {
            var path = Files.SelectDataFileLoad(Files.MxdbFileSetTypes, iPath);

            Database.SetTypeStringLong = Array.Empty<string>();
            Database.SetTypeStringShort = Array.Empty<string>();
            StreamReader streamReader;
            try
            {
                streamReader = new StreamReader(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Message: {ex.Message}\r\nTrace: {ex.StackTrace}");
                return;
            }

            try
            {
                if (string.IsNullOrEmpty(FileIO.IOSeekReturn(streamReader, Files.Headers.VersionComment)))
                    throw new EndOfStreamException("Unable to load SetType data, version header not found!");
                if (!FileIO.IOSeek(streamReader, "SetID"))
                    throw new EndOfStreamException("Unable to load SetType data, section header not found!");
                var setTypeStringLong = Database.SetTypeStringLong;
                var setTypeStringShort = Database.SetTypeStringShort;
                string[] strArray;
                do
                {
                    strArray = FileIO.IOGrab(streamReader);
                    if (strArray[0] != "End")
                    {
                        Array.Resize(ref setTypeStringLong, setTypeStringLong.Length + 1);
                        Array.Resize(ref setTypeStringShort, setTypeStringShort.Length + 1);
                        setTypeStringShort[setTypeStringShort.Length - 1] = strArray[1];
                        setTypeStringLong[setTypeStringLong.Length - 1] = strArray[2];
                    }
                    else
                    {
                        break;
                    }
                } while (strArray[0] != "End");

                Database.SetTypeStringLong = setTypeStringLong;
                Database.SetTypeStringShort = setTypeStringShort;
                Database.EnhGradeStringLong = new string[4];
                Database.EnhGradeStringShort = new string[4];
                Database.EnhGradeStringLong[0] = "None";
                Database.EnhGradeStringLong[1] = "Training Origin";
                Database.EnhGradeStringLong[2] = "Dual Origin";
                Database.EnhGradeStringLong[3] = "Single Origin";
                Database.EnhGradeStringShort[0] = "None";
                Database.EnhGradeStringShort[1] = "TO";
                Database.EnhGradeStringShort[2] = "DO";
                Database.EnhGradeStringShort[3] = "SO";
                Database.SpecialEnhStringLong = new string[7];
                Database.SpecialEnhStringShort = new string[7];
                Database.SpecialEnhStringLong[0] = "None";
                Database.SpecialEnhStringLong[1] = "Hamidon Origin";
                Database.SpecialEnhStringLong[2] = "Hydra Origin";
                Database.SpecialEnhStringLong[3] = "Titan Origin";
                Database.SpecialEnhStringLong[4] = "D-Sync Origin";
                Database.SpecialEnhStringLong[5] = "Synthetic Hamidon Origin";
                Database.SpecialEnhStringLong[6] = "Yin's Talisman";
                Database.SpecialEnhStringShort[0] = "None";
                Database.SpecialEnhStringShort[1] = "HO";
                Database.SpecialEnhStringShort[2] = "HyO";
                Database.SpecialEnhStringShort[3] = "TnO";
                Database.SpecialEnhStringShort[4] = "DSyncO";
                Database.SpecialEnhStringShort[5] = "SynHO";
                Database.SpecialEnhStringShort[6] = "Yin";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Message: {ex.Message}\r\nTrace: {ex.StackTrace}");
                streamReader.Close();
                return;
            }

            streamReader.Close();
        }*/

        private static void InitializeMaths()
        {
            Database.MultED = new float[4][];
            for (var index = 0; index < 4; ++index)
            {
                Database.MultED[index] = new float[3];
            }

            for (var index1 = 0; index1 <= 2; ++index1)
            {
                for (var index2 = 0; index2 < 4; ++index2)
                {
                    Database.MultED[index2][index1] = 1;
                }
            }

            Database.MultTO = new float[1][];
            Database.MultDO = new float[1][];
            Database.MultSO = new float[1][];
            Database.MultHO = new float[1][];

            Database.MultTO[0] = new float[4];
            for (var index = 0; index < 4; ++index)
            {
                Database.MultTO[0][index] = 1;
            }

            Database.MultDO[0] = new float[4];
            for (var index = 0; index < 4; ++index)
            {
                Database.MultDO[0][index] = 1;
            }

            Database.MultSO[0] = new float[4];
            for (var index = 0; index < 4; ++index)
            {
                Database.MultSO[0][index] = 1;
            }

            Database.MultHO[0] = new float[4];
            for (var index = 0; index < 4; ++index)
            {
                Database.MultHO[0][index] = 1;
            }

            Database.MultIO = new float[53][];
            for (var index1 = 0; index1 < 53; ++index1)
            {
                Database.MultIO[index1] = new float[4];
                for (var index2 = 0; index2 < 4; ++index2)
                {
                    Database.MultIO[index1][index2] = 1;
                }
            }
        }

        public static bool LoadMaths(string? iPath)
        {
            var path = AppDataPaths.SelectDataFileLoad(AppDataPaths.FileMaths, iPath);

            StreamReader streamReader;
            try
            {
                streamReader = new StreamReader(path);
            }
            catch (Exception ex)
            {
                var m = new MessageBoxEx("Error loading enhancement Maths",
                    $"Message: {ex.Message}\r\nTrace: {ex.StackTrace}", MessageBoxEx.MessageBoxExButtons.Ok,
                    MessageBoxEx.MessageBoxExIcon.Error);
                m.ShowDialog();

                return false;
            }

            var loadErrorDetectedPass = -1;

            try
            {
                if (string.IsNullOrEmpty(FileIO.IOSeekReturn(streamReader, AppDataPaths.Headers.VersionComment)))
                {
                    streamReader.Close();
                    var m = new MessageBoxEx("Unable to load Enhancement Maths data, version header not found!", MessageBoxEx.MessageBoxExButtons.Ok, MessageBoxEx.MessageBoxExIcon.Error);
                    m.ShowDialog();

                    return false;
                }

                if (!FileIO.IOSeek(streamReader, "EDRT"))
                {
                    streamReader.Close();
                    var m = new MessageBoxEx("Unable to load Maths data, section header not found!", MessageBoxEx.MessageBoxExButtons.Ok, MessageBoxEx.MessageBoxExIcon.Error);
                    m.ShowDialog();

                    return false;
                }

                InitializeMaths();

                for (var index1 = 0; index1 <= 2; ++index1)
                {
                    var strArray = FileIO.IOGrab(streamReader);
                    for (var index2 = 0; index2 < 4; ++index2)
                    {
                        var ret = float.TryParse(strArray[index2 + 1], out Database.MultED[index2][index1]);
                        if (ret)
                        {
                            continue;
                        }

                        loadErrorDetectedPass = 1;
                    }
                }

                if (!FileIO.IOSeek(streamReader, "EGE"))
                {
                    streamReader.Close();
                    var m = new MessageBoxEx("Unable to load Maths data, section header not found!", MessageBoxEx.MessageBoxExButtons.Ok, MessageBoxEx.MessageBoxExIcon.Error);
                    m.ShowDialog();

                    return false;
                }

                var strArray1 = FileIO.IOGrab(streamReader);
                for (var index = 0; index < 4; ++index)
                {
                    var ret = float.TryParse(strArray1[index + 1], out Database.MultTO[0][index]);
                    if (ret)
                    {
                        continue;
                    }

                    loadErrorDetectedPass = 2;
                }

                var strArray2 = FileIO.IOGrab(streamReader);
                for (var index = 0; index < 4; ++index)
                {
                    var ret = float.TryParse(strArray2[index + 1], out Database.MultDO[0][index]);
                    if (ret)
                    {
                        continue;
                    }

                    loadErrorDetectedPass = 3;
                }

                var strArray3 = FileIO.IOGrab(streamReader);
                for (var index = 0; index < 4; ++index)
                {
                    var ret = float.TryParse(strArray3[index + 1], out Database.MultSO[0][index]);
                    if (ret)
                    {
                        continue;
                    }

                    loadErrorDetectedPass = 4;
                }

                var strArray4 = FileIO.IOGrab(streamReader);
                for (var index = 0; index < 4; ++index)
                {
                    var ret = float.TryParse(strArray4[index + 1], out Database.MultHO[0][index]);
                    if (ret)
                    {
                        continue;
                    }

                    loadErrorDetectedPass = 5;
                }

                if (!FileIO.IOSeek(streamReader, "LBIOE"))
                {
                    streamReader.Close();
                    var m = new MessageBoxEx("Unable to load Maths data, section header not found!", MessageBoxEx.MessageBoxExButtons.Ok, MessageBoxEx.MessageBoxExIcon.Error);
                    m.ShowDialog();

                    return false;
                }

                for (var index1 = 0; index1 < 53; ++index1)
                {
                    var strArray5 = FileIO.IOGrab(streamReader);
                    for (var index2 = 0; index2 < 4; ++index2)
                    {
                        var ret = float.TryParse(strArray5[index2 + 1], out Database.MultIO[index1][index2]);
                        if (ret)
                        {
                            continue;
                        }

                        loadErrorDetectedPass = 6;
                    }
                }
            }
            catch (Exception ex)
            {
                var m = new MessageBoxEx("Error loading enhancement Maths",
                    $"Message: {ex.Message}\r\nTrace: {ex.StackTrace}", MessageBoxEx.MessageBoxExButtons.Ok,
                    MessageBoxEx.MessageBoxExIcon.Error);
                m.ShowDialog();
                streamReader.Close();
                
                return false;
            }

            streamReader.Close();

            if (loadErrorDetectedPass == -1)
            {
                return true;
            }

            // Bug: will trigger high cpu usage from frmInitializing, then app will close by itself after about 30 sec
            // Do not use throw exception or MessageBox as they will go below frmInitializing.
            var mbe = new MessageBoxEx("Error loading " + loadErrorDetectedPass switch
                {
                    1 => "ED",
                    2 => "TO",
                    3 => "DO",
                    4 => "SO",
                    5 => "HO",
                    6 => "IO",
                    _ => "Other"
                } + $" multipliers in {path}.\r\nFaulty multipliers have been defaulted to 1.",
                MessageBoxEx.MessageBoxExButtons.Ok, MessageBoxEx.MessageBoxExIcon.Error, true);
            mbe.ShowDialog();

            return false;
        }

        public static void AssignSetBonusIndexes()
        {
            CreateCatalogGraphLinker().AssignSetBonusIndexes();
        }

        public static float GetModifier(IEffect iEffect)
        {
            EnsureCanonicalModifierTablesLoaded();
            if (string.IsNullOrWhiteSpace(iEffect.ModifierTable))
            {
                return 1.0f;
            }

            var iLevel = BuildEvaluationScope.Current?.MathLevel ?? MidsContext.MathLevelBase;
            var className = ResolveModifierClassName(iEffect);
            return TryGetClassModifier(className, iEffect.ModifierTable, iLevel, out var canonicalModifier)
                ? canonicalModifier
                : 1.0f;
        }

        public static string ResolveModifierClassName(IEffect iEffect)
        {
            var effPower = iEffect.GetPower();
            if (!string.IsNullOrWhiteSpace(effPower?.ForcedClass))
            {
                return effPower.ForcedClass;
            }

            if (effPower is Power concretePower && !string.IsNullOrWhiteSpace(concretePower.OmniDisplayClassName))
            {
                return concretePower.OmniDisplayClassName;
            }

            if (iEffect.Absorbed_Class_nID > -1)
            {
                return UidFromNidClass(iEffect.Absorbed_Class_nID);
            }

            if (BuildEvaluationScope.Current is { } evaluation)
            {
                return evaluation.Archetype?.ClassName ?? string.Empty;
            }

            return MidsContext.Archetype?.ClassName ??
                   MidsContext.Character?.Archetype?.ClassName ??
                   string.Empty;
        }

        public static float GetModifier(string tableName)
        {
            EnsureCanonicalModifierTablesLoaded();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                return 1.0f;
            }

            var evaluation = BuildEvaluationScope.Current;
            var className = evaluation is null
                ? MidsContext.Character?.Archetype?.ClassName ?? MidsContext.Archetype?.ClassName ?? string.Empty
                : evaluation.Archetype?.ClassName ?? string.Empty;
            var level = evaluation?.MathLevel ?? MidsContext.MathLevelBase;
            return TryGetClassModifier(className, tableName, level, out var canonicalModifier)
                ? canonicalModifier
                : 1.0f;
        }

        public static void MatchAllIDs(IMessenger? messenger = null)
        {
            CreateCatalogGraphLinker().Link(messenger);
        }

        public static void MatchIds()
        {
            CreateCatalogGraphLinker().Link();
        }

        private static CatalogGraphLinker CreateCatalogGraphLinker() =>
            new(Database, NormalizePowerLookupUid);

        private static string NormalizePowerLookupUid(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            return DatabaseSessionManager.Instance.Current.RuntimePlannerState.ResolveLegacyPowerName(name);
        }

        private static bool IsVisiblePowerListEntry(IPower? power)
        {
            return power != null &&
                   !DatabaseSessionManager.Instance.Current.RuntimePlannerState.IsExcludedPower(power.FullName);
        }

        public static void MatchArchetypeIDs() =>
            CreateCatalogGraphLinker().MatchArchetypeIDs();

        public static void MatchPowersetIDs() =>
            CreateCatalogGraphLinker().MatchPowersetIDs();

        public static void MatchPowerIDs() =>
            CreateCatalogGraphLinker().MatchPowerIDs();

        public static void SetPowersetsFromGroups() =>
            CreateCatalogGraphLinker().SetPowersetsFromGroups();

        public static void MatchEnhancementIDs() =>
            CreateCatalogGraphLinker().MatchEnhancementIDs();

        public static void MatchSummonIDs() =>
            CreateCatalogGraphLinker().MatchSummonIDs();
        public static void AssignStaticIndexValues(ISerialize serializer, bool save)
        {
            var lastStaticPowerIdx = -2;
            foreach (var p in Database.Power)
            {
                if (p.StaticIndex > -1 && p.StaticIndex > lastStaticPowerIdx)
                {
                    lastStaticPowerIdx = p.StaticIndex;
                }
            }

            if (lastStaticPowerIdx < -1)
            {
                lastStaticPowerIdx = -1;
            }

            foreach (var p in Database.Power)
            {
                if (p.StaticIndex >= 0)
                {
                    continue;
                }

                ++lastStaticPowerIdx;
                p.StaticIndex = lastStaticPowerIdx;
            }

            var lastStaticEnhIdx = -2;
            for (var index = 1; index < Database.Enhancements.Length; index++)
            {
                if (Database.Enhancements[index].StaticIndex > -1 &&
                    Database.Enhancements[index].StaticIndex > lastStaticEnhIdx)
                {
                    lastStaticEnhIdx = Database.Enhancements[index].StaticIndex;
                }
            }

            if (lastStaticEnhIdx < -1)
            {
                lastStaticEnhIdx = -1;
            }

            for (var index = 1; index < Database.Enhancements.Length; index++)
            {
                if (Database.Enhancements[index].StaticIndex >= 1)
                {
                    continue;
                }

                ++lastStaticEnhIdx;
                Database.Enhancements[index].StaticIndex = lastStaticEnhIdx;
            }

            if (!save)
            {
                return;
            }

            SaveMainDatabase(serializer, MidsContext.Config.SavePath);
            SaveEnhancementDb(serializer, MidsContext.Config.SavePath);
        }

        public static Dictionary<string, string> GetInstalledDatabases()
        {
            return new Dictionary<string, string>(
                ProviderPackageLocator.FindInstalled(AppDataPaths.BaseDataPath),
                StringComparer.OrdinalIgnoreCase);
        }
    }

    public class AbstractConverter<TReal, TAbstract> : JsonConverter where TReal : TAbstract
    {
        public override bool CanConvert(Type objectType)
            => objectType == typeof(TAbstract);

        public override object? ReadJson(JsonReader reader, Type type, object? value, JsonSerializer jser)
            => jser.Deserialize<TReal>(reader);

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer jser)
            => jser.Serialize(writer, value);
    }
}
