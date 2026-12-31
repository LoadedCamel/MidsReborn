using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Forms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;
using Path = System.IO.Path;
using Rectangle = System.Drawing.Rectangle;

namespace Mids_Reborn.Core
{
    public enum CombatTargetOpportunityState
    {
        None = 0,
        Offensive = 1,
        Defensive = 2
    }

    public static class TeamContextDefaults
    {
        public const int MaxTeammates = 7;
        public const string UnknownArchetype = "Unknown";
    }

    public interface ISerialize
    {
        string Extension { get; }
        string Serialize(object o);
        T Deserialize<T>(string x);
    }

    /// <summary>
    /// Hardened, lazy-initialized, JSON-backed application config.
    /// - Auto-initializes on first access (thread-safe).
    /// - Loads from JSON when present; otherwise uses defaults and saves atomically.
    /// - Preserves existing public API & data model to avoid breaking callers.
    /// </summary>
    public sealed class ConfigData
    {
        public const int CurrentSettingsSchemaVersion = 1;
        private const int MaxAcknowledgedBuildConversionNotices = 512;

        #region Enums

        public enum EDamageMath { Minimum, Average, Max }
        public enum EDamageReturn { Numeric, DPS, DPA }
        public enum AutoUpdType { None, Disabled, Delay, Startup }
        public enum Modes { User, DbAdmin, AppAdmin }

        #endregion

        #region Constants & static

        // The single, canonical instance (lazy, thread-safe).
        private static readonly Lazy<ConfigData> _lazy =
            new(() => CreateOrLoad(), LazyThreadSafetyMode.ExecutionAndPublication);

        // Backward-compatible lock for one-time Initialize() entry.
        private static readonly object _initSync = new();

        /// <summary>
        /// Public, non-nullable entry used throughout the app, e.g. via MidsContext.Config.
        /// Auto-initializes if not already done.
        /// </summary>
        internal static ConfigData Current => _lazy.Value;

        public static void Initialize()
        {
            lock (_initSync)
            {
                if (_lazy.IsValueCreated) return;
                _ = _lazy.Value; 
            }
        }

        // Centralized locations/utilities for config files
        private static string JsonConfigPath => AppDataPaths.JsonConfig;

        #endregion

        #region Constructor & factory

        public ConfigData()
        {
            SettingsSchemaVersion = CurrentSettingsSchemaVersion;
            AutomaticUpdates = new AutoUpdate(AutoUpdType.Delay);
            DamageMath.Calculate = EDamageMath.Average;
            DamageMath.ReturnValue = EDamageReturn.Numeric;
            I9.DefaultIOLevel = 49;
            RtFont.SetDefault();
            Tips = new Tips();
            Export = new ExportConfig();
            CompOverride = Array.Empty<Enums.CompOverride>();
            TeamMembers = new Dictionary<string, int>();
            TeamRoster = [];
            WarnOnOldDbMbd = false;
            PowerListsWordwrapMode = Enums.WordwrapMode.Legacy;
            Mode = Modes.User;
            CombatContextSettings = new CombatContext();
            BuildStorage = new BuildStorageSettings();
        }

        private static ConfigData CreateOrLoad()
        {
            return LoadFromStorage(
                JsonConfigPath,
                AppDataPaths.JsonConfigBackup,
                AppDataPaths.LegacyJsonConfig);
        }

        internal static ConfigData LoadFromStorage(
            string canonicalPath,
            string backupPath,
            string legacyPath)
        {
            if (!File.Exists(canonicalPath))
            {
                if (TryLoadLegacySettings(legacyPath, out var migrated))
                {
                    if (migrated.SettingsSchemaVersion > CurrentSettingsSchemaVersion)
                    {
                        throw new InvalidDataException(
                            $"Legacy settings schema {migrated.SettingsSchemaVersion} is newer than the supported schema {CurrentSettingsSchemaVersion}.");
                    }

                    migrated.FirstRun = false;
                    migrated.SettingsSchemaVersion = CurrentSettingsSchemaVersion;
                    migrated.FinishSetupAndEnsurePaths();
                    migrated.SaveConfigChecked(canonicalPath, backupPath);
                    return migrated;
                }

                var fresh = new ConfigData
                {
                    FirstRun = true
                };
                fresh.FinishSetupAndEnsurePaths();
                fresh.SaveConfigChecked(canonicalPath, backupPath);
                return fresh;
            }

            if (TryDeserializeSettings(File.ReadAllText(canonicalPath), out var loaded))
            {
                var needsMigration = loaded.SettingsSchemaVersion < CurrentSettingsSchemaVersion;
                if (loaded.SettingsSchemaVersion > CurrentSettingsSchemaVersion)
                {
                    throw new InvalidDataException(
                        $"Settings schema {loaded.SettingsSchemaVersion} is newer than the supported schema {CurrentSettingsSchemaVersion}.");
                }

                loaded.SettingsSchemaVersion = CurrentSettingsSchemaVersion;
                loaded.FinishSetupAndEnsurePaths();
                loaded.FirstRun = false;
                if (needsMigration)
                {
                    loaded.SaveConfigChecked(canonicalPath, backupPath);
                }

                return loaded;
            }

            var preservedPath = PreserveCorruptSettings(canonicalPath);
            if (File.Exists(backupPath) &&
                TryDeserializeSettings(File.ReadAllText(backupPath), out var recovered))
            {
                if (recovered.SettingsSchemaVersion > CurrentSettingsSchemaVersion)
                {
                    throw new InvalidDataException(
                        $"Settings backup schema {recovered.SettingsSchemaVersion} is newer than the supported schema {CurrentSettingsSchemaVersion}.");
                }

                recovered.SettingsSchemaVersion = CurrentSettingsSchemaVersion;
                recovered.FirstRun = false;
                recovered.FinishSetupAndEnsurePaths();
                recovered.StartupConfigurationNotice =
                    $"Application settings were recovered from the backup. The unreadable file was preserved at {preservedPath}.";
                recovered.SaveConfigChecked(canonicalPath, backupPath);
                return recovered;
            }

            var fallback = new ConfigData { FirstRun = true };
            fallback.FinishSetupAndEnsurePaths();
            fallback.StartupConfigurationNotice =
                $"Application settings could not be read, so safe defaults were created. The unreadable file was preserved at {preservedPath}.";
            fallback.SaveConfigChecked(canonicalPath, backupPath);
            return fallback;
        }

        private static bool TryLoadLegacySettings(string legacyPath, out ConfigData config)
        {
            config = null!;
            if (!File.Exists(legacyPath))
            {
                return false;
            }

            var contents = File.ReadAllText(legacyPath);
            if (IsEmptySettingsPlaceholder(contents))
            {
                return false;
            }

            return TryDeserializeSettings(contents, out config);
        }

        private static bool IsEmptySettingsPlaceholder(string contents)
        {
            if (string.IsNullOrWhiteSpace(contents))
            {
                return true;
            }

            try
            {
                return JObject.Parse(contents).Count == 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryDeserializeSettings(string contents, out ConfigData config)
        {
            config = null!;
            try
            {
                var root = JObject.Parse(contents);
                var loaded = Serializer.GetSerializer().Deserialize<ConfigData>(contents);
                if (loaded == null)
                {
                    return false;
                }

                if (!root.TryGetValue(nameof(SettingsSchemaVersion), StringComparison.OrdinalIgnoreCase, out _))
                {
                    loaded.SettingsSchemaVersion = 0;
                }

                if (!root.TryGetValue(nameof(DefaultEnemyRelativeLevel), StringComparison.OrdinalIgnoreCase, out _) &&
                    root.TryGetValue(nameof(EnemyRelativeLevel), StringComparison.OrdinalIgnoreCase, out var legacyRelativeLevel) &&
                    legacyRelativeLevel.Type == JTokenType.Integer)
                {
                    loaded.DefaultEnemyRelativeLevel = ClampEnemyRelativeLevel(legacyRelativeLevel.Value<int>());
                }

                config = loaded;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string PreserveCorruptSettings(string canonicalPath)
        {
            var directory = Path.GetDirectoryName(canonicalPath) ?? ".";
            Directory.CreateDirectory(directory);
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture);
            var preservedPath = Path.Combine(directory, $"appSettings.corrupt-{stamp}.json");
            File.Move(canonicalPath, preservedPath);
            return preservedPath;
        }

        #endregion

        #region Initialization helpers

        private void FinishSetupAndEnsurePaths()
        {
            NormalizeRecentBuilds();
            NormalizeAcknowledgedBuildConversionNotices();
            // 1) Ensure DataPath
            if (string.IsNullOrWhiteSpace(DataPath))
                DataPath = AppDataPaths.DefaultPath;

            TryEnsureDir(AsDirectoryPath(DataPath));

            // 2) Ensure SavePath (defaults to DataPath)
            if (SavePath is null) SavePath = AsDirectoryPath(DataPath);
            if (!string.Equals(SavePath, DataPath, StringComparison.OrdinalIgnoreCase))
            {
                // User-provided SavePath different from DataPath ? ensure it exists
                TryEnsureDir(SavePath);
            }
            else
            {
                // If equal or creation failed, force to DataPath
                SavePath = AsDirectoryPath(DataPath);
            }

            // 3) Ensure BuildsPath (setter creates the directory)
            try
            {
                BuildsPath = string.IsNullOrWhiteSpace(BuildsPath)
                    ? AppDataPaths.DefaultBuildsPath
                    : BuildsPath;
            }
            catch
            {
                try { BuildsPath = AppDataPaths.DefaultBuildsPath; } catch { /* ignore */ }
            }

            // Comparison overrides are ordinary user settings and are serialized in appSettings.json.
            CompOverride ??= Array.Empty<Enums.CompOverride>();

            DefaultEnemyRelativeLevel = ClampEnemyRelativeLevel(DefaultEnemyRelativeLevel);
            EnemyRelativeLevel = NormalizeEnemyRelativeLevel(EnemyRelativeLevel, ScalingToHit);
            ScalingToHit = GetLegacyScalingToHitForRelativeLevel(EnemyRelativeLevel);
            BuildMode = NormalizePlannerBuildMode(BuildMode);
            NormalizeCombatContextSettings();
            NormalizeTeamContext();
            AutomaticUpdates ??= new AutoUpdate(AutoUpdType.Delay);
            AutomaticUpdates.Deferrals ??= new UpdateDeferralState();
            BuildStorage ??= new BuildStorageSettings();
            BuildStorage.Normalize();
            Tips ??= new Tips();

            IsInitialized = true;
        }

        private void NormalizeCombatContextSettings()
        {
            _combatContextSettings = CombatContextState.CloneCombatContext(_combatContextSettings);
        }

        private void NormalizeTeamContext()
        {
            var snapshot = new BuildCombatContextState
            {
                EnemyRelativeLevel = _enemyRelativeLevel,
                TeamMembers = CombatContextState.CloneTeamMembers(_teamMembers),
                TeamRoster = CombatContextState.CloneTeamRoster(_teamRoster),
                CombatContextSettings = CombatContextState.CloneCombatContext(_combatContextSettings)
            };

            CombatContextState.Normalize(snapshot);

            _enemyRelativeLevel = snapshot.EnemyRelativeLevel;
            _teamMembers = snapshot.TeamMembers;
            _teamRoster = snapshot.TeamRoster;
            _combatContextSettings = snapshot.CombatContextSettings;
            _teamSize = CombatContextState.GetDerivedTeamSize(snapshot);
        }

        public void RebuildLegacyTeamMembersFromRoster()
        {
            if (TryGetBuildScopedCombatState(out var state))
            {
                CombatContextState.Normalize(state);
            }
            else
            {
                _teamMembers = CombatContextState.BuildTeamMembersFromRoster(_teamRoster, inRangeOnly: false);
                _teamSize = 1 + _teamRoster.Count;
            }
        }

        public void SynchronizeTeamRosterFromTeamMembers()
        {
            if (TryGetBuildScopedCombatState(out var state))
            {
                state.TeamRoster = CombatContextState.DeriveRosterFromCounts(state.TeamMembers, state.TeamRoster);
                CombatContextState.Normalize(state);
                return;
            }

            _teamRoster = CombatContextState.DeriveRosterFromCounts(_teamMembers, _teamRoster);
            NormalizeTeamContext();
        }

        public static string NormalizeTeammateArchetype(string? archetype)
        {
            return string.IsNullOrWhiteSpace(archetype)
                ? string.Empty
                : archetype.Trim();
        }

        internal static Enums.dmModes NormalizePlannerBuildMode(Enums.dmModes buildMode)
        {
            return buildMode switch
            {
                Enums.dmModes.Normal => Enums.dmModes.Respec,
                Enums.dmModes.None => Enums.dmModes.LevelUp,
                _ => buildMode
            };
        }

        private static void TryEnsureDir(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                if (!Directory.Exists(path))
                    Directory.CreateDirectory(path);
            }
            catch { /* non-fatal */ }
        }

        private static string? AsDirectoryPath(string? path) =>
            string.IsNullOrWhiteSpace(path) || !Path.GetExtension(path).Equals(".mrbdb", StringComparison.OrdinalIgnoreCase)
                ? path
                : Path.GetDirectoryName(path);

        public static (int Min, int Max) GetEnemyRelativeLevelBounds(string? databaseName = null)
        {
            var profile = DatabaseAPI.StaticPlannerProfile;
            return (profile.MinimumEnemyRelativeLevel, profile.MaximumEnemyRelativeLevel);
        }

        public static int ClampEnemyRelativeLevel(int relativeLevel)
        {
            var (min, max) = GetEnemyRelativeLevelBounds();
            return Math.Max(min, Math.Min(max, relativeLevel));
        }

        public static int FindNearestEnemyRelativeLevel(float scalingToHit)
        {
            var nearestRelativeLevel = 0;
            var nearestDistance = float.MaxValue;
            foreach (var (relativeLevel, scale) in EnumerateStaticRelativeToHitScales())
            {
                var distance = Math.Abs(scale - scalingToHit);
                if (!(distance < nearestDistance))
                {
                    continue;
                }

                nearestRelativeLevel = relativeLevel;
                nearestDistance = distance;
            }

            return nearestRelativeLevel;
        }

        public static int NormalizeEnemyRelativeLevel(int storedRelativeLevel, float scalingToHit)
        {
            return storedRelativeLevel == int.MinValue
                ? FindNearestEnemyRelativeLevel(scalingToHit)
                : ClampEnemyRelativeLevel(storedRelativeLevel);
        }

        public static float GetStaticRelativeLevelToHit(int relativeLevel)
        {
            var profile = DatabaseAPI.StaticPlannerProfile;
            return profile.TryGetBaseToHit(ClampEnemyRelativeLevel(relativeLevel), out var value)
                ? (float)value
                : DatabaseAPI.GetClassBaseToHit();
        }

        public static float GetLegacyScalingToHitForRelativeLevel(int relativeLevel) =>
            GetStaticRelativeLevelToHit(relativeLevel);

        private static IEnumerable<KeyValuePair<int, float>> EnumerateStaticRelativeToHitScales()
        {
            foreach (var point in DatabaseAPI.StaticPlannerProfile.RelativeLevelToHitCurve.OrderBy(point => point.RelativeLevel))
            {
                yield return new KeyValuePair<int, float>(point.RelativeLevel, (float)point.BaseToHit);
            }
        }

        #endregion

        #region Public data

        [Newtonsoft.Json.JsonIgnore]
        public bool MasterMode => Mode is Modes.DbAdmin or Modes.AppAdmin;

        public int SettingsSchemaVersion { get; set; }
        [Newtonsoft.Json.JsonIgnore]
        public bool FirstRun { get; private set; }
        [Newtonsoft.Json.JsonIgnore]
        public string StartupConfigurationNotice { get; private set; } = string.Empty;
        public AutoUpdate AutomaticUpdates { get; set; }
        public BuildStorageSettings BuildStorage { get; set; }

        public readonly short[] DragDropScenarioAction =
        [
            3, 0, 5, 0, 3, 5, 0, 0, 5, 0, 2, 3, 0, 2, 2, 0, 0, 0, 0, 0
        ];

        public Enums.eSpeedMeasure SpeedFormat = Enums.eSpeedMeasure.MilesPerHour;
        public bool CoDEffectFormat = false;

        [Newtonsoft.Json.JsonIgnore]
        internal List<KeyValuePair<string, int>> RelativeLevels => GetRelativeLevels(
            string.IsNullOrWhiteSpace(DataPath) ? null : new DirectoryInfo(DataPath).Name);

        public static List<KeyValuePair<string, int>> GetRelativeLevels(string? databaseName = null)
        {
            var (min, max) = GetEnemyRelativeLevelBounds(databaseName);
            var levels = new List<KeyValuePair<string, int>>();
            for (var relativeLevel = min; relativeLevel <= max; relativeLevel++)
            {
                levels.Add(new KeyValuePair<string, int>(
                    relativeLevel == 0
                        ? "Enemy Relative Level: Default"
                        : $"Enemy Relative Level: {(relativeLevel > 0 ? "+" : string.Empty)}{relativeLevel}",
                    relativeLevel));
            }

            return levels;
        }

        public SDamageMath DamageMath { get; } = new();
        public IncludeExclude Inc { get; } = new();
        public Si9 I9 { get; } = new();
        public FontSettings RtFont { get; } = new();
        private Dictionary<string, int> _teamMembers = new(StringComparer.OrdinalIgnoreCase);
        private List<TeammateSlot> _teamRoster = [];
        private int _enemyRelativeLevel = int.MinValue;
        private int _teamSize = 1;
        private Enums.eSuppress _suppression = Enums.eSuppress.None;
        private CombatContext _combatContextSettings = new();

        public Dictionary<string, int> TeamMembers
        {
            get => TryGetBuildScopedCombatState(out var state) ? state.TeamMembers : _teamMembers;
            set
            {
                var normalized = CombatContextState.CloneTeamMembers(value);
                if (TryGetBuildScopedCombatState(out var state))
                {
                    state.TeamMembers = normalized;
                    // Explicit legacy count assignment is an import, never an ordinary normalization.
                    state.TeamRoster = CombatContextState.DeriveRosterFromCounts(normalized, state.TeamRoster);
                    CombatContextState.Normalize(state);
                    return;
                }

                _teamMembers = normalized;
                _teamRoster = CombatContextState.DeriveRosterFromCounts(normalized, _teamRoster);
                _teamSize = 1 + _teamRoster.Count;
            }
        }

        public List<TeammateSlot> TeamRoster
        {
            get => TryGetBuildScopedCombatState(out var state) ? state.TeamRoster : _teamRoster;
            set
            {
                var cloned = CombatContextState.CloneTeamRoster(value);
                if (TryGetBuildScopedCombatState(out var state))
                {
                    state.TeamRoster = cloned;
                    state.TeamMembers = CombatContextState.BuildTeamMembersFromRoster(cloned, inRangeOnly: false);
                    CombatContextState.Normalize(state);
                    return;
                }

                _teamRoster = cloned;
                NormalizeTeamContext();
            }
        }

        public string SelectedTheme { get; set; } = "Hero";
        public bool AdvancedTotalsKeepOnTop { get; set; } = true;
        public int DefaultEnemyRelativeLevel { get; set; }
        public bool DefaultInCombat { get; set; } = true;
        public string? WindowState { get; set; }
        public Rectangle Bounds { get; set; }
        public int EnemyRelativeLevel
        {
            get => TryGetBuildScopedCombatState(out var state) ? state.EnemyRelativeLevel : _enemyRelativeLevel;
            set
            {
                var normalized = NormalizeEnemyRelativeLevel(value, ScalingToHit);
                if (TryGetBuildScopedCombatState(out var state))
                {
                    state.EnemyRelativeLevel = normalized;
                    return;
                }

                _enemyRelativeLevel = normalized;
            }
        }
        public float ScalingToHit { get; set; } = DatabaseAPI.GetClassBaseToHit();
        public int ExempHigh { get; set; } = 50;
        public int TeamSize
        {
            get => TryGetBuildScopedCombatState(out var state) ? CombatContextState.GetDerivedTeamSize(state) : _teamSize;
            set => _teamSize = Math.Max(1, value);
        }
        public int ExempLow { get; set; } = 30;
        public int ForceLevel { get; set; } = 50;
        public int ExportScheme { get; set; } = 1;
        public int ExportTarget { get; set; } = 1;
        public bool DisableVillainColors { get; set; }
        [Newtonsoft.Json.JsonIgnore]
        public bool IsInitialized { get; private set; }
        public int Columns { get; set; } = 3;
        public Enums.eColumnStacking ColumnStackingMode { get; set; } = Enums.eColumnStacking.None;
        public bool DisableLoadLastFileOnStart { get; set; }
        public string? LastFileName { get; set; } = string.Empty;

        public List<string> RecentBuilds { get; set; } = [];

        public List<string> AcknowledgedBuildConversionNotices { get; set; } = [];

        internal bool HasAcknowledgedBuildConversionNotice(string receiptKey) =>
            !string.IsNullOrWhiteSpace(receiptKey) &&
            (AcknowledgedBuildConversionNotices ?? []).Contains(receiptKey, StringComparer.Ordinal);

        internal void AcknowledgeBuildConversionNotice(string receiptKey)
        {
            if (string.IsNullOrWhiteSpace(receiptKey)) return;
            AcknowledgedBuildConversionNotices ??= [];
            AcknowledgedBuildConversionNotices.RemoveAll(existing =>
                string.Equals(existing, receiptKey, StringComparison.Ordinal));
            AcknowledgedBuildConversionNotices.Insert(0, receiptKey);
            NormalizeAcknowledgedBuildConversionNotices();
        }

        internal void RememberBuild(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                var fullPath = Path.GetFullPath(path);
                if (Path.GetExtension(fullPath).ToLowerInvariant() is not (".mbd" or ".mxd" or ".txt")) return;
                RecentBuilds ??= [];
                RecentBuilds.Insert(0, fullPath);
                NormalizeRecentBuilds();
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }

        private void NormalizeRecentBuilds()
        {
            var normalized = new List<string>();
            foreach (var path in RecentBuilds ?? [])
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                try
                {
                    var fullPath = Path.GetFullPath(path);
                    if (Path.GetExtension(fullPath).ToLowerInvariant() is not (".mbd" or ".mxd" or ".txt") ||
                        normalized.Contains(fullPath, StringComparer.OrdinalIgnoreCase)) continue;
                    normalized.Add(fullPath);
                    if (normalized.Count == 10) break;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
            }
            RecentBuilds = normalized;
        }

        private void NormalizeAcknowledgedBuildConversionNotices()
        {
            AcknowledgedBuildConversionNotices = (AcknowledgedBuildConversionNotices ?? [])
                .Where(receipt => !string.IsNullOrWhiteSpace(receipt))
                .Distinct(StringComparer.Ordinal)
                .Take(MaxAcknowledgedBuildConversionNotices)
                .ToList();
        }
        public Enums.eEnhGrade CalcEnhOrigin { get; set; } = Enums.eEnhGrade.SingleO;
        public Enums.eEnhRelative CalcEnhLevel { get; set; } = Enums.eEnhRelative.Even;
        public Enums.GraphStyle StatGraphStyle { get; set; } = Enums.GraphStyle.Stacked;
        public Enums.CompOverride[] CompOverride { get; set; }
        public bool ShowSlotsRemaining { get; set; } = true;
        public bool DisableDesaturateInherent { get; set; }
        public Enums.dmModes BuildMode { get; set; } = Enums.dmModes.LevelUp;
        public Enums.dmItem BuildOption { get; set; } = Enums.dmItem.Slot;
        public bool DisableShowPopup { get; set; }
        public bool DisableAlphaPopup { get; set; }
        public bool DisableRepeatOnMiddleClick { get; set; }
        public bool ExportBonusTotals { get; set; }
        public bool ExportBonusList { get; set; }
        public Enums.eVisibleSize DvState { get; set; }
        public Enums.eSuppress Suppression
        {
            get => TryGetBuildScopedCombatState(out var state) ? state.Suppression : _suppression;
            set
            {
                if (TryGetBuildScopedCombatState(out var state))
                {
                    state.Suppression = value;
                    return;
                }

                _suppression = value;
            }
        }
        public ExportConfig Export { get; }
        public ShareConfig ShareConfig { get; set; } = new();
        public bool SaveFolderChecked { get; set; }
        public bool ShowSlotLevels { get; set; }
        public bool ShowEnhRel { get; set; }
        public bool ShowRelSymbols { get; set; }
        public bool ShowSoLevels { get; set; }
        public bool EnhanceVisibility { get; set; }
        public Tips Tips { get; set; }
        public bool PopupRecipes { get; set; }
        public bool ShoppingListIncludesRecipes { get; set; }
        public bool LongExport { get; set; }
        public Point? RotationHelperLocation { get; set; }
        public Point? MessageBoxLocation { get; set; }
        public Enums.WordwrapMode PowerListsWordwrapMode { get; set; }
        public CombatContext CombatContextSettings
        {
            get => TryGetBuildScopedCombatState(out var state) ? state.CombatContextSettings : _combatContextSettings;
            set
            {
                var cloned = CombatContextState.CloneCombatContext(value);
                if (TryGetBuildScopedCombatState(out var state))
                {
                    state.CombatContextSettings = cloned;
                    CombatContextState.Normalize(state);
                    return;
                }

                _combatContextSettings = cloned;
            }
        }
        public Modes Mode { get; set; }
        public bool ShrinkFrmSets { get; set; }
        public bool WarnOnOldDbMbd { get; set; }

        private string _buildsPath = AppDataPaths.DefaultBuildsPath;
        public string BuildsPath
        {
            get => _buildsPath;
            set
            {
                TryEnsureDir(value);
                _buildsPath = value;
            }
        }

        public string? DataPath { get; set; }
        public string ActiveDatabaseId { get; set; } = string.Empty;

        private string? _savePath = AsDirectoryPath(AppDataPaths.DefaultPath);
        public string? SavePath
        {
            get => _savePath;
            set
            {
                var directory = AsDirectoryPath(value);
                TryEnsureDir(directory);
                _savePath = directory;
            }
        }

        public string? UpdatePath { get; private set; }
        public Enums.RewardCurrency PreferredCurrency = Enums.RewardCurrency.RewardMerit;
        public Point? EntityDetailsLocation { get; set; }
        public Point? PetActorDetailsLocation { get; set; }
        public Size? PetActorDetailsSize { get; set; }
        public bool DisableTips { get; set; } = false;

        private bool TryGetBuildScopedCombatState(out BuildCombatContextState state)
        {
            state = null!;

            if (!_lazy.IsValueCreated || !ReferenceEquals(this, _lazy.Value))
            {
                return false;
            }

            state = CombatContextState.TryGetActiveBuildState()!;
            return state != null;
        }

        #endregion

        #region Public helpers

        public void ResetBuildsPath() => BuildsPath = AppDataPaths.DefaultBuildsPath;

        public static Dictionary<string, string> GetCombatSettings() => new()
        {
            { "cfg.player.hp", "Player HP %" },
            { "cfg.player.isAlive", "Player is Alive/Dead" },
            { "cfg.target.hp", "Target HP %" },
            { "cfg.target.end", "Target Endurance %" },
            { "cfg.target.profileid", "Target Profile" },
            { "cfg.target.held", "Target Held" },
            { "cfg.target.immobilized", "Target Immobilized" },
            { "cfg.target.stunned", "Target Stunned" },
            { "cfg.target.terrorized", "Target Terrorized" },
            { "cfg.target.sleptrecently", "Target Slept Recently" },
            { "cfg.target.vulnerabilityactive", "Target Vulnerability Active" }
        };

        public static string? GetCombatSettingName(string param, Dictionary<string, string> table) =>
            (from k in table where string.Equals(param, k.Key, StringComparison.InvariantCultureIgnoreCase) select k.Value)
            .FirstOrDefault();

        public Color GetStreamColor(BinaryReader br, Enums.eColorSetting clSetting, bool autoFix = true)
        {
            var cl = br.ReadRGB();
            if (autoFix & cl.R == 0 & cl.G == 0 & cl.B == 0)
                return RtFont.GetDefaultColorSetting(clSetting);
            return cl;
        }

        public float GetStreamFontSize(BinaryReader br, Enums.eFontSizeSetting fntSetting, bool autoFix = true)
        {
            var fntSize = br.ReadSingle();
            if (autoFix & !RtFont.ValidFontSize(fntSize))
                return RtFont.GetDefaultFontSizeSetting(fntSetting);
            return fntSize;
        }

        #endregion

        #region Saving & loading

        /// <summary>
        /// Persist current config atomically. Keeps your existing serializer abstraction.
        /// </summary>
        public void SaveConfig()
        {
            try
            {
                SaveConfigChecked();
            }
            catch
            {
                // Shutdown and background persistence are intentionally best effort.
            }
        }

        internal void SaveConfigChecked()
        {
            SaveConfigChecked(JsonConfigPath, AppDataPaths.JsonConfigBackup);
        }

        internal void SaveConfigChecked(string canonicalPath, string backupPath)
        {
            SettingsSchemaVersion = CurrentSettingsSchemaVersion;
            try
            {
                WriteConfigurationAtomically(
                    Serializer.GetSerializer().Serialize(this),
                    canonicalPath,
                    backupPath);
            }
            catch (Exception ex)
            {
                throw new IOException(
                    $"Application settings could not be saved to {canonicalPath}.",
                    ex);
            }
        }

        internal string ConsumeStartupConfigurationNotice()
        {
            var notice = StartupConfigurationNotice;
            StartupConfigurationNotice = string.Empty;
            return notice;
        }

        private static void WriteConfigurationAtomically(string contents, string canonicalPath, string backupPath)
        {
            var directory = Path.GetDirectoryName(canonicalPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new IOException("The settings path has no containing directory.");
            }

            Directory.CreateDirectory(directory);
            var tempPath = Path.Combine(directory, $"appSettings.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = new FileStream(
                           tempPath,
                           FileMode.CreateNew,
                           FileAccess.Write,
                           FileShare.None,
                           4096,
                           FileOptions.WriteThrough))
                using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
                {
                    writer.Write(contents);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(canonicalPath))
                {
                    var backupDirectory = Path.GetDirectoryName(backupPath);
                    if (!string.Equals(directory, backupDirectory, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException("The settings backup must be in the same directory as the settings file.");
                    }

                    File.Replace(tempPath, canonicalPath, backupPath, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, canonicalPath);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        private RawSaveResult? SaveRaw(ISerialize serializer, string filename) =>
            SaveRawMhd(serializer, this, filename, null);

        private RawSaveResult? Save(ISerialize serializer, string filename) =>
            SaveRaw(serializer, filename);

        public static RawSaveResult? SaveRawMhd(ISerialize serializer, object o, string fn, RawSaveResult? lastSaveInfo)
        {
            // Real target path is "<basename>.<serializer.Extension>"
            var rootDir = Path.GetDirectoryName(fn);
            var targetFile = Path.Combine(rootDir ?? ".", $"{Path.GetFileNameWithoutExtension(fn)}.{serializer.Extension}");

            if (!Directory.Exists(rootDir)) Directory.CreateDirectory(rootDir!);
            if (!File.Exists(targetFile)) File.WriteAllText(targetFile, string.Empty); // harmless; will be replaced

            // Use a strong temp name, then Replace/Move for atomicity.
            var rng = RandomNumberGenerator.Create();
            var randomBytes = new byte[8];
            rng.GetNonZeroBytes(randomBytes);
            var randomIdCode = BitConverter.ToString(randomBytes).Replace("-", "").ToLowerInvariant();
            var tempFile = Path.Combine(rootDir ?? ".", $"{Path.GetFileNameWithoutExtension(fn)}_{randomIdCode}.tmp");

            var fileHash = File.ReadAllText(targetFile).GetHashCode();
            var newContent = "";
            var newContentHash = 0;

            try
            {
                using (var writer = new StreamWriter(File.Open(tempFile, FileMode.Create, FileAccess.Write, FileShare.None)))
                {
                    writer.Write(newContent = serializer.Serialize(o));
                }

                newContentHash = newContent.GetHashCode();
                if (newContentHash != fileHash)
                {
                    if (File.Exists(targetFile))
                        File.Replace(tempFile, targetFile, destinationBackupFileName: null);
                    else
                        File.Move(tempFile, targetFile);
                }
                else
                {
                    File.Delete(tempFile);
                }
            }
            catch (Exception ex)
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);

                MessageBox.Show(
                    $"Failed to save to {serializer.Extension.ToUpperInvariant()}: {ex.Message}\r\n\r\nFile: {targetFile}\r\nTemp file: {tempFile}",
                    "Whoops", MessageBoxButtons.OK, MessageBoxIcon.Error);

                return null;
            }

            return new RawSaveResult(newContent.Length, newContentHash);
        }

        #endregion

        #region Nested types

        public class AutoUpdate
        {
            public bool Enabled => AutomaticUpdatesEnabled;
            public bool AutomaticUpdatesEnabled { get; set; }
            public AutoUpdType Type
            {
                get => AutomaticUpdatesEnabled ? AutoUpdType.Startup : AutoUpdType.Disabled;
                set
                {
                    AutomaticUpdatesEnabled = value is AutoUpdType.Delay or AutoUpdType.Startup;
                }
            }
            public int Delay { get; set; }
            public DateTime? LastChecked
            {
                get => LastCheckedUtc?.UtcDateTime;
                set { if (value.HasValue) LastCheckedUtc = new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)); }
            }
            public DateTimeOffset? LastCheckedUtc { get; set; }
            public UpdateDeferralState Deferrals { get; set; } = new();

            public AutoUpdate(AutoUpdType type, int delay = 3)
            {
                AutomaticUpdatesEnabled = type is AutoUpdType.Delay or AutoUpdType.Startup;
                Delay = delay;
            }
        }

        public class SDamageMath
        {
            public SDamageMath() { }
            public SDamageMath(EDamageMath dmgMath, EDamageReturn dmgRet)
            { Calculate = dmgMath; ReturnValue = dmgRet; }

            public EDamageMath Calculate { get; set; }
            public EDamageReturn ReturnValue { get; set; }
        }

        public class IncludeExclude { public bool DisablePvE { get; set; } }

        public class Si9
        {
            public int DefaultIOLevel { get; set; }
            public bool HideIOLevels { get; set; }
            public bool IgnoreEnhFX { get; set; }
            public bool IgnoreSetBonusFX { get; set; }
            public bool ExportIOLevels { get; set; }
            public bool ExportStripSetNames { get; set; }
            public bool ExportStripEnh { get; set; }
            public bool DisableExportDataChunk { get; set; }
            public bool DisableExportCompress { get; set; }
            public bool ExportExtraSep { get; set; }
        }

        public class CombatContext
        {
            public static string GetConfigChunkName(string condChunk) => condChunk.ToLowerInvariant() switch
            {
                "player" => "PlayerSettings",
                "target" => "TargetSettings",
                "hp" => "HpPercent",
                "end" => "EndPercent",
                "profileid" => "ProfileId",
                "held" => "Held",
                "immobilized" => "Immobilized",
                "stunned" => "Stunned",
                "terrorized" => "Terrorized",
                "sleptrecently" => "SleptRecently",
                "vulnerabilityactive" => "VulnerabilityActive",
                "disintegrating" => "Disintegrating",
                "opportunitystate" => "OpportunityState",
                "isalive" => "IsAlive",
                "nearground" => "NearGround",
                _ => ""
            };

            public static string ConfigChunkType(string condChunk) => condChunk.ToLowerInvariant() switch
            {
                "held" => "bool",
                "immobilized" => "bool",
                "stunned" => "bool",
                "terrorized" => "bool",
                "sleptrecently" => "bool",
                "vulnerabilityactive" => "bool",
                "disintegrating" => "bool",
                "isalive" => "bool",
                "nearground" => "bool",
                _ => "int"
            };

            public static string FormatSettingName(string setting) =>
                CultureInfo.InvariantCulture.TextInfo
                    .ToTitleCase(setting.ToLowerInvariant()
                        .Replace("cfg.", "")
                        .Replace("settings", "")
                        .Replace("percent", "%")
                        .Replace('.', ' '))
                    .Replace("Isalive", "IsAlive")
                    .Replace("Profileid", "ProfileId")
                    .Replace("Sleptrecently", "SleptRecently")
                    .Replace("Vulnerabilityactive", "VulnerabilityActive")
                    .Replace("Opportunitystate", "OpportunityState");

            public static List<string> EnumerateFields(object obj, string prefix = "cfg")
            {
                var objType = obj.GetType();
                var properties = objType.GetProperties();
                var settings = new List<string>();

                foreach (var prop in properties)
                {
                    if (prop.PropertyType.Assembly == objType.Assembly)
                        settings.AddRange(EnumerateFields(prop.GetValue(obj, null), $"{prefix}.{prop.Name}"));
                    else
                        settings.Add($"{prefix}.{prop.Name.ToLowerInvariant()}");
                }

                return settings;
            }

            public class Player
            {
                public int HpPercent { get; set; } = 100;
                public int EndPercent { get; set; } = 100;
                public bool IsAlive { get; set; } = true;
                public bool NearGround { get; set; } = true;
            }
            public class Target
            {
                public bool NearGround { get; set; } = true;
                public int HpPercent { get; set; } = 100;
                public int EndPercent { get; set; } = 100;
                public int ProfileId { get; set; } = (int)CombatTargetProfileId.Minion;
                public bool Held { get; set; }
                public bool Immobilized { get; set; }
                public bool Stunned { get; set; }
                public bool Terrorized { get; set; }
                public bool SleptRecently { get; set; }
                public bool VulnerabilityActive { get; set; }
                public bool Disintegrating { get; set; }
                public int OpportunityState { get; set; } = (int)CombatTargetOpportunityState.None;
            }

            public class DefianceContributorSelection
            {
                public string SourcePowerFullName { get; set; } = string.Empty;
                public string ResolvedPowerFullName { get; set; } = string.Empty;
                public int ActiveCount { get; set; }
            }

            public class DefianceSettings
            {
                public List<DefianceContributorSelection> Contributors { get; set; } = [];
            }

            public class OpportunitySettings
            {
                public int MeterPercent { get; set; }
            }

            public class AssassinationSettings
            {
                public int FocusStacks { get; set; }
            }

            public Player PlayerSettings { get; set; } = new();
            public Target TargetSettings { get; set; } = new();
            public DefianceSettings Defiance { get; set; } = new();
            public OpportunitySettings Opportunity { get; set; } = new();
            public AssassinationSettings Assassination { get; set; } = new();
            public MercenaryFocusFireAttack MercenaryFocusFireAttack { get; set; } = MercenaryFocusFireAttack.None;
        }

        public class TeammateSlot
        {
            public string Archetype { get; set; } = string.Empty;
            public bool InRange { get; set; } = true;
            public int HpPercent { get; set; } = 100;
        }

        public class FontSettings
        {
            public int RTFBase { get; set; }
            public bool RTFBold { get; set; }
            public Color ColorBackgroundHero { get; set; }
            public Color ColorBackgroundVillain { get; set; }
            public Color ColorText { get; set; }
            public Color ColorInvention { get; set; }
            public Color ColorInventionInv { get; set; }
            public Color ColorFaded { get; set; }
            public Color ColorEnhancement { get; set; }
            public Color ColorWarning { get; set; }
            public Color ColorPlName { get; set; }
            public Color ColorPlSpecial { get; set; }
            public Color ColorPowerAvailable { get; set; }
            public Color ColorPowerDisabled { get; set; }
            public Color ColorPowerTakenHero { get; set; }
            public Color ColorPowerTakenDarkHero { get; set; }
            public Color ColorPowerHighlightHero { get; set; }
            public Color ColorPowerTakenVillain { get; set; }
            public Color ColorPowerTakenDarkVillain { get; set; }
            public Color ColorPowerHighlightVillain { get; set; }
            public Color ColorDamageBarBase { get; set; }
            public Color ColorDamageBarEnh { get; set; }
            public bool PairedBold { get; set; }
            public float PairedBase { get; set; }
            public bool PowersSelectBold { get; set; }
            public float PowersSelectBase { get; set; }
            public bool PowersBold { get; set; }
            public float PowersBase { get; set; }

            public void Assign(FontSettings iFs)
            {
                RTFBase = iFs.RTFBase; RTFBold = iFs.RTFBold;
                ColorBackgroundHero = iFs.ColorBackgroundHero; ColorBackgroundVillain = iFs.ColorBackgroundVillain;
                ColorText = iFs.ColorText; ColorInvention = iFs.ColorInvention; ColorInventionInv = iFs.ColorInventionInv;
                ColorFaded = iFs.ColorFaded; ColorEnhancement = iFs.ColorEnhancement; ColorWarning = iFs.ColorWarning;
                ColorPlName = iFs.ColorPlName; ColorPlSpecial = iFs.ColorPlSpecial;
                ColorPowerAvailable = iFs.ColorPowerAvailable; ColorPowerDisabled = iFs.ColorPowerDisabled;
                ColorPowerTakenHero = iFs.ColorPowerTakenHero; ColorPowerTakenDarkHero = iFs.ColorPowerTakenDarkHero;
                ColorPowerHighlightHero = iFs.ColorPowerHighlightHero;
                ColorPowerTakenVillain = iFs.ColorPowerTakenVillain; ColorPowerTakenDarkVillain = iFs.ColorPowerTakenDarkVillain;
                ColorPowerHighlightVillain = iFs.ColorPowerHighlightVillain;
                ColorDamageBarBase = iFs.ColorDamageBarBase; ColorDamageBarEnh = iFs.ColorDamageBarEnh;
                PairedBold = iFs.PairedBold; PairedBase = iFs.PairedBase;
                PowersSelectBase = iFs.PowersSelectBase; PowersSelectBold = iFs.PowersSelectBold;
                PowersBase = iFs.PowersBase; PowersBold = iFs.PowersBold;
            }

            public bool ValidFontSize(float fntSize) => fntSize >= 6 & fntSize <= 14;

            public Color GetDefaultColorSetting(Enums.eColorSetting clSetting) => clSetting switch
            {
                Enums.eColorSetting.ColorBackgroundHero => Color.FromArgb(0, 0, 32),
                Enums.eColorSetting.ColorBackgroundVillain => Color.FromArgb(32, 0, 0),
                Enums.eColorSetting.ColorText => Color.White,
                Enums.eColorSetting.ColorInvention => Color.Cyan,
                Enums.eColorSetting.ColorInventionInv => Color.Navy,
                Enums.eColorSetting.ColorFaded => Color.Silver,
                Enums.eColorSetting.ColorEnhancement => Color.Lime,
                Enums.eColorSetting.ColorWarning => Color.Red,
                Enums.eColorSetting.ColorPlName => Color.FromArgb(192, 192, 255),
                Enums.eColorSetting.ColorPlSpecial => Color.FromArgb(128, 128, 255),
                Enums.eColorSetting.ColorPowerAvailable => Color.Gold,
                Enums.eColorSetting.ColorPowerDisabled => Color.LightGray,
                Enums.eColorSetting.ColorPowerTakenHero => Color.FromArgb(116, 168, 234),
                Enums.eColorSetting.ColorPowerTakenDarkHero => Color.DodgerBlue,
                Enums.eColorSetting.ColorPowerHighlightHero => Color.FromArgb(64, 64, 96),
                Enums.eColorSetting.ColorPowerTakenVillain => Color.FromArgb(191, 74, 56),
                Enums.eColorSetting.ColorPowerTakenDarkVillain => Color.Maroon,
                Enums.eColorSetting.ColorPowerHighlightVillain => Color.FromArgb(96, 64, 64),
                Enums.eColorSetting.ColorDamageBarBase => Color.FromArgb(255, 194, 194),
                Enums.eColorSetting.ColorDamageBarEnh => Color.FromArgb(181, 0, 0),
                _ => Color.FromArgb(0, 0, 0)
            };

            public float GetDefaultFontSizeSetting(Enums.eFontSizeSetting fntSetting) => fntSetting switch
            {
                Enums.eFontSizeSetting.PairedBase => 8.25f,
                Enums.eFontSizeSetting.PowersSelectBase => 9.25f,
                Enums.eFontSizeSetting.PowersBase => 9.25f,
                _ => 8.50f
            };

            public void SetDefault()
            {
                RTFBase = 16; RTFBold = true;
                ColorBackgroundHero = GetDefaultColorSetting(Enums.eColorSetting.ColorBackgroundHero);
                ColorBackgroundVillain = GetDefaultColorSetting(Enums.eColorSetting.ColorBackgroundVillain);
                ColorText = GetDefaultColorSetting(Enums.eColorSetting.ColorText);
                ColorInvention = GetDefaultColorSetting(Enums.eColorSetting.ColorInvention);
                ColorInventionInv = GetDefaultColorSetting(Enums.eColorSetting.ColorInventionInv);
                ColorFaded = GetDefaultColorSetting(Enums.eColorSetting.ColorFaded);
                ColorEnhancement = GetDefaultColorSetting(Enums.eColorSetting.ColorEnhancement);
                ColorWarning = GetDefaultColorSetting(Enums.eColorSetting.ColorWarning);
                ColorPlName = GetDefaultColorSetting(Enums.eColorSetting.ColorPlName);
                ColorPlSpecial = GetDefaultColorSetting(Enums.eColorSetting.ColorPlSpecial);
                ColorPowerAvailable = GetDefaultColorSetting(Enums.eColorSetting.ColorPowerAvailable);
                ColorPowerDisabled = GetDefaultColorSetting(Enums.eColorSetting.ColorPowerDisabled);
                ColorPowerTakenHero = GetDefaultColorSetting(Enums.eColorSetting.ColorPowerTakenHero);
                ColorPowerTakenDarkHero = GetDefaultColorSetting(Enums.eColorSetting.ColorPowerTakenDarkHero);
                ColorPowerHighlightHero = GetDefaultColorSetting(Enums.eColorSetting.ColorPowerHighlightHero);
                ColorPowerTakenVillain = GetDefaultColorSetting(Enums.eColorSetting.ColorPowerTakenVillain);
                ColorPowerTakenDarkVillain = GetDefaultColorSetting(Enums.eColorSetting.ColorPowerTakenDarkVillain);
                ColorPowerHighlightVillain = GetDefaultColorSetting(Enums.eColorSetting.ColorPowerHighlightVillain);
                ColorDamageBarBase = GetDefaultColorSetting(Enums.eColorSetting.ColorDamageBarBase);
                ColorDamageBarEnh = GetDefaultColorSetting(Enums.eColorSetting.ColorDamageBarEnh);
                PairedBase = GetDefaultFontSizeSetting(Enums.eFontSizeSetting.PairedBase);
                PairedBold = false;
                PowersSelectBase = GetDefaultFontSizeSetting(Enums.eFontSizeSetting.PowersSelectBase);
                PowersSelectBold = false;
                PowersBase = GetDefaultFontSizeSetting(Enums.eFontSizeSetting.PowersBase);
                PowersBold = true;
            }
        }

        #endregion
    }
}
