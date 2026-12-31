using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Utils;
using Newtonsoft.Json;

namespace Mids_Reborn.Core.Base.Data_Classes
{
    public sealed class Database : IDatabase
    {
        public static Database Instance => LocalDatabaseEditorContext.Current?.EditableDatabase as Database
                                           ?? DatabaseSessionManager.Instance.Current.RuntimeDatabase;

        private string _updateManifest = string.Empty;
        public string UpdateManifest
        {
            get => _updateManifest;
            set { ThrowIfPublishedCatalog(); _updateManifest = value; }
        }

        private Version _version = new(0, 0);
        public Version Version
        {
            get => _version;
            set { ThrowIfPublishedCatalog(); _version = value; }
        }

        private int _issue;
        public int Issue
        {
            get => _issue;
            set { ThrowIfPublishedCatalog(); _issue = value; }
        }

        private int _pageVol;
        public int PageVol
        {
            get => _pageVol;
            set { ThrowIfPublishedCatalog(); _pageVol = value; }
        }

        private string _pageVolText = string.Empty;
        public string PageVolText
        {
            get => _pageVolText;
            set { ThrowIfPublishedCatalog(); _pageVolText = value; }
        }

        private DateTime _date;
        public DateTime Date
        {
            get => _date;
            set { ThrowIfPublishedCatalog(); _date = value; }
        }

        private IPower?[] _power = [];
        public IPower?[] Power
        {
            get => IsPublishedRuntimeCatalog ? (IPower?[])_power.Clone() : _power;
            set { ThrowIfPublishedCatalog(); _power = value; }
        }

        // Hot planner lookups read a single frozen definition without copying the
        // whole legacy array. Public array access remains a defensive snapshot.
        internal IPower? GetPowerDefinition(int index) =>
            index >= 0 && index < _power.Length ? _power[index] : null;

        private Enums.VersionData _powerVersion = new();
        public Enums.VersionData PowerVersion
        {
            get => IsPublishedRuntimeCatalog ? CopyVersionData(_powerVersion) : _powerVersion;
            set { ThrowIfPublishedCatalog(); _powerVersion = value; }
        }

        private Enums.VersionData _powerEffectVersion = new();
        public Enums.VersionData PowerEffectVersion
        {
            get => IsPublishedRuntimeCatalog ? CopyVersionData(_powerEffectVersion) : _powerEffectVersion;
            set { ThrowIfPublishedCatalog(); _powerEffectVersion = value; }
        }

        private Enums.VersionData _powerLevelVersion = new();
        public Enums.VersionData PowerLevelVersion
        {
            get => IsPublishedRuntimeCatalog ? CopyVersionData(_powerLevelVersion) : _powerLevelVersion;
            set { ThrowIfPublishedCatalog(); _powerLevelVersion = value; }
        }

        private IPowerset?[] _powersets = [];
        public IPowerset?[] Powersets
        {
            get => IsPublishedRuntimeCatalog ? (IPowerset?[])_powersets.Clone() : _powersets;
            set { ThrowIfPublishedCatalog(); _powersets = value; }
        }

        private Enums.VersionData _powersetVersion = new();
        public Enums.VersionData PowersetVersion
        {
            get => IsPublishedRuntimeCatalog ? CopyVersionData(_powersetVersion) : _powersetVersion;
            set { ThrowIfPublishedCatalog(); _powersetVersion = value; }
        }

        private Archetype?[] _classes = [];
        public Archetype?[] Classes
        {
            get => IsPublishedRuntimeCatalog ? (Archetype?[])_classes.Clone() : _classes;
            set { ThrowIfPublishedCatalog(); _classes = value; }
        }

        private Enums.VersionData _archetypeVersion = new();
        public Enums.VersionData ArchetypeVersion
        {
            get => IsPublishedRuntimeCatalog ? CopyVersionData(_archetypeVersion) : _archetypeVersion;
            set { ThrowIfPublishedCatalog(); _archetypeVersion = value; }
        }

        private IEnhancement[] _enhancements = [];
        public IEnhancement[] Enhancements
        {
            get => IsPublishedRuntimeCatalog ? (IEnhancement[])_enhancements.Clone() : _enhancements;
            set { ThrowIfPublishedCatalog(); _enhancements = value; }
        }

        private EnhancementSetCollection _enhancementSets = new();
        public EnhancementSetCollection EnhancementSets
        {
            get => IsPublishedRuntimeCatalog ? CopyEnhancementSets(_enhancementSets) : _enhancementSets;
            set { ThrowIfPublishedCatalog(); _enhancementSets = value; }
        }

        private Enums.sEnhClass[] _enhancementClasses = [];
        public Enums.sEnhClass[] EnhancementClasses
        {
            get => IsPublishedRuntimeCatalog ? (Enums.sEnhClass[])_enhancementClasses.Clone() : _enhancementClasses;
            set { ThrowIfPublishedCatalog(); _enhancementClasses = value; }
        }

        public Recipe[] Recipes { get; set; }

        public DateTime RecipeRevisionDate { get; set; }

        public string RecipeSource1 { get; set; }

        public string RecipeSource2 { get; set; }

        public Salvage[] Salvage { get; set; }

        public PowersReplTable ReplTable { get; set; }

        public CrypticReplTable? CrypticReplTable { get; set; }

        private List<Origin> _origins = [];
        public List<Origin> Origins
        {
            get => IsPublishedRuntimeCatalog ? CopyOrigins(_origins) : _origins;
            set { ThrowIfPublishedCatalog(); _origins = value; }
        }

        private IDictionary<string, PowersetGroup> _powersetGroups = new Dictionary<string, PowersetGroup>(StringComparer.OrdinalIgnoreCase);
        public IDictionary<string, PowersetGroup> PowersetGroups
        {
            get => _powersetGroups;
            set { ThrowIfPublishedCatalog(); _powersetGroups = value; }
        }

        public bool Loading { get; set; }

        public object I9 { get; set; }

        private Enums.VersionData _ioAssignmentVersion = new();
        public Enums.VersionData IOAssignmentVersion
        {
            get => IsPublishedRuntimeCatalog ? CopyVersionData(_ioAssignmentVersion) : _ioAssignmentVersion;
            set { ThrowIfPublishedCatalog(); _ioAssignmentVersion = value; }
        }

        private SummonedEntity[] _entities = [];
        public SummonedEntity[] Entities
        {
            get => IsPublishedRuntimeCatalog ? (SummonedEntity[])_entities.Clone() : _entities;
            set { ThrowIfPublishedCatalog(); _entities = value; }
        }

        private OmniDatabaseImportSource _omniImportSource;
        public OmniDatabaseImportSource OmniImportSource
        {
            get => _omniImportSource;
            set { ThrowIfPublishedCatalog(); _omniImportSource = value; }
        }

        private OmniDataProviderId _dataProviderId;
        public OmniDataProviderId DataProviderId
        {
            get => _dataProviderId;
            set { ThrowIfPublishedCatalog(); _dataProviderId = value; }
        }

        private PlannerRulesetId _plannerRulesetId;
        public PlannerRulesetId PlannerRulesetId
        {
            get => _plannerRulesetId;
            set { ThrowIfPublishedCatalog(); _plannerRulesetId = value; }
        }

        private int _plannerRulesetVersion;
        public int PlannerRulesetVersion
        {
            get => _plannerRulesetVersion;
            set { ThrowIfPublishedCatalog(); _plannerRulesetVersion = value; }
        }

        private bool _hasCanonicalOmniPlannerMath;
        public bool HasCanonicalOmniPlannerMath
        {
            get => _hasCanonicalOmniPlannerMath;
            set { ThrowIfPublishedCatalog(); _hasCanonicalOmniPlannerMath = value; }
        }

        private Dictionary<string, OmniClassAttributeTable> _classAttributes = new(StringComparer.OrdinalIgnoreCase);
        private ImmutableDictionary<string, ClassAttributeProfile>? _publishedClassAttributes;

        internal bool IsPublishedRuntimeCatalog { get; private set; }

        // The mutable records are the schema-compatible import/editor representation.
        // Published profiles are derived snapshots for planner calculations.
        public Dictionary<string, OmniClassAttributeTable> ClassAttributes
        {
            get => IsPublishedRuntimeCatalog ? CopyClassAttributes(_classAttributes) : _classAttributes;
            set
            {
                ThrowIfPublishedCatalog();
                _classAttributes = value;
                InvalidateClassAttributeProfiles();
            }
        }

        internal void PublishClassAttributeProfiles()
        {
            var profiles = ClassAttributes.ToImmutableDictionary(
                item => item.Key,
                item => ClassAttributeProfile.FromOmniTable(item.Value),
                StringComparer.OrdinalIgnoreCase);
            foreach (var archetype in Classes ?? [])
            {
                if (archetype == null) continue;
                archetype.BindAttributeProfile(profiles.TryGetValue(archetype.ClassName, out var profile)
                    ? profile
                    : null);
            }
            Volatile.Write(ref _publishedClassAttributes, profiles);
        }

        /// <summary>
        /// Marks the finalized runtime's legacy power/effect objects as definitions. Their
        /// transient build and math fields may only be changed on calculation or editor copies.
        /// The import/editor database remains mutable until this publication boundary.
        /// </summary>
        internal void PublishRuntimePowerDefinitions()
        {
            // The import path can retain its original arrays and mutable containers. Copy
            // them before publication so those old references cannot edit the live graph.
            _power = (IPower?[])_power.Clone();
            _powersets = (IPowerset?[])_powersets.Clone();
            _classes = (Archetype?[])_classes.Clone();
            _enhancements = (IEnhancement[])_enhancements.Clone();
            _entities = (SummonedEntity[])_entities.Clone();
            _enhancementSets = CopyEnhancementSets(_enhancementSets);
            _powersetGroups = new ReadOnlyDictionary<string, PowersetGroup>(
                new Dictionary<string, PowersetGroup>(_powersetGroups, StringComparer.OrdinalIgnoreCase));
            _classAttributes = CopyClassAttributes(_classAttributes);
            _buildProgressionMetadata = CopyMetadata(_buildProgressionMetadata);
            _enhancementImportMetadata = CopyMetadata(_enhancementImportMetadata);
            _levels = (LevelMap[])_levels.Clone();
            _levelsMainPowers = (int[])_levelsMainPowers.Clone();
            _effectIds = _effectIds.ToList();
            _enhancementClasses = (Enums.sEnhClass[])_enhancementClasses.Clone();
            _origins = CopyOrigins(_origins);
            _multED = CloneMatrix(_multED);
            _multTO = CloneMatrix(_multTO);
            _multDO = CloneMatrix(_multDO);
            _multSO = CloneMatrix(_multSO);
            _multHO = CloneMatrix(_multHO);
            _multIO = CloneMatrix(_multIO);
            _setTypes = _setTypes.ToList();
            _enhancementGrades = _enhancementGrades.ToList();
            _specialEnhancements = _specialEnhancements.ToList();
            _setTypeStringLong = (string[])_setTypeStringLong.Clone();
            _setTypeStringShort = (string[])_setTypeStringShort.Clone();
            _enhGradeStringLong = (string[])_enhGradeStringLong.Clone();
            _enhGradeStringShort = (string[])_enhGradeStringShort.Clone();
            _specialEnhStringLong = (string[])_specialEnhStringLong.Clone();
            _specialEnhStringShort = (string[])_specialEnhStringShort.Clone();
            _mutexList = (string[])_mutexList.Clone();
            _powerVersion = CopyVersionData(_powerVersion);
            _powerEffectVersion = CopyVersionData(_powerEffectVersion);
            _powerLevelVersion = CopyVersionData(_powerLevelVersion);
            _powersetVersion = CopyVersionData(_powersetVersion);
            _archetypeVersion = CopyVersionData(_archetypeVersion);
            _ioAssignmentVersion = CopyVersionData(_ioAssignmentVersion);
            foreach (var power in (Power ?? []).OfType<Power>())
                power.PublishAsRuntimeDefinition();
            foreach (var powerset in (Powersets ?? []).OfType<Powerset>())
                powerset.PublishAsRuntimeDefinition();
            foreach (var archetype in Classes ?? [])
                archetype?.PublishAsRuntimeDefinition();
            foreach (var entity in Entities ?? [])
                entity.PublishAsRuntimeDefinition();
            foreach (var set in EnhancementSets ?? [])
                set.PublishAsRuntimeDefinition();
            foreach (var group in PowersetGroups?.Values ?? [])
                group.PublishAsRuntimeDefinition();
            IsPublishedRuntimeCatalog = true;
        }

        private void ThrowIfPublishedCatalog()
        {
            if (IsPublishedRuntimeCatalog)
                throw new InvalidOperationException(
                    "Published catalog collections cannot be replaced. Use a private database editor draft.");
        }

        internal void InvalidateClassAttributeProfiles()
        {
            foreach (var archetype in Classes ?? [])
                archetype?.BindAttributeProfile(null);
            Volatile.Write(ref _publishedClassAttributes, null);
        }

        internal bool TryGetPublishedClassAttributeProfile(
            string className,
            out ClassAttributeProfile profile)
        {
            profile = null!;
            var published = Volatile.Read(ref _publishedClassAttributes);
            return published != null && published.TryGetValue(className, out profile);
        }

        internal IEnumerable<ClassAttributeProfile> GetPublishedClassAttributeProfiles() =>
            Volatile.Read(ref _publishedClassAttributes)?.Values ?? [];

        internal bool TryGetClassAttributeTableSnapshot(string className, out OmniClassAttributeTable table)
        {
            table = null!;
            if (!_classAttributes.TryGetValue(className, out var source)) return false;
            table = IsPublishedRuntimeCatalog ? CopyClassAttributeTable(source) : source;
            return true;
        }

        private BuildProgressionMetadata _buildProgressionMetadata = new();
        public BuildProgressionMetadata BuildProgressionMetadata
        {
            get => IsPublishedRuntimeCatalog ? CopyMetadata(_buildProgressionMetadata) : _buildProgressionMetadata;
            set { ThrowIfPublishedCatalog(); _buildProgressionMetadata = value; }
        }

        private EnhancementImportMetadata _enhancementImportMetadata = new();
        public EnhancementImportMetadata EnhancementImportMetadata
        {
            get => IsPublishedRuntimeCatalog ? CopyMetadata(_enhancementImportMetadata) : _enhancementImportMetadata;
            set { ThrowIfPublishedCatalog(); _enhancementImportMetadata = value; }
        }

        internal BuildProgressionMetadata RuntimeBuildProgressionMetadata => _buildProgressionMetadata;
        internal EnhancementImportMetadata RuntimeEnhancementImportMetadata => _enhancementImportMetadata;

        private LevelMap[] _levels = [];
        public LevelMap[] Levels
        {
            get => IsPublishedRuntimeCatalog ? (LevelMap[])_levels.Clone() : _levels;
            set { ThrowIfPublishedCatalog(); _levels = value; }
        }

        private int[] _levelsMainPowers = [];
        public int[] Levels_MainPowers
        {
            get => IsPublishedRuntimeCatalog ? (int[])_levelsMainPowers.Clone() : _levelsMainPowers;
            set { ThrowIfPublishedCatalog(); _levelsMainPowers = value; }
        }

        private List<string> _effectIds = [];
        public List<string> EffectIds
        {
            get => IsPublishedRuntimeCatalog ? _effectIds.ToList() : _effectIds;
            set { ThrowIfPublishedCatalog(); _effectIds = value; }
        }

        private float _versionEnhDb;
        public float VersionEnhDb
        {
            get => _versionEnhDb;
            set { ThrowIfPublishedCatalog(); _versionEnhDb = value; }
        }

        private float[][] _multED = [];
        public float[][] MultED
        {
            get => IsPublishedRuntimeCatalog ? CloneMatrix(_multED) : _multED;
            set { ThrowIfPublishedCatalog(); _multED = value; }
        }

        private float[][] _multTO = [];
        public float[][] MultTO
        {
            get => IsPublishedRuntimeCatalog ? CloneMatrix(_multTO) : _multTO;
            set { ThrowIfPublishedCatalog(); _multTO = value; }
        }

        private float[][] _multDO = [];
        public float[][] MultDO
        {
            get => IsPublishedRuntimeCatalog ? CloneMatrix(_multDO) : _multDO;
            set { ThrowIfPublishedCatalog(); _multDO = value; }
        }

        private float[][] _multSO = [];
        public float[][] MultSO
        {
            get => IsPublishedRuntimeCatalog ? CloneMatrix(_multSO) : _multSO;
            set { ThrowIfPublishedCatalog(); _multSO = value; }
        }

        private float[][] _multHO = [];
        public float[][] MultHO
        {
            get => IsPublishedRuntimeCatalog ? CloneMatrix(_multHO) : _multHO;
            set { ThrowIfPublishedCatalog(); _multHO = value; }
        }

        private float[][] _multIO = [];
        public float[][] MultIO
        {
            get => IsPublishedRuntimeCatalog ? CloneMatrix(_multIO) : _multIO;
            set { ThrowIfPublishedCatalog(); _multIO = value; }
        }

        internal float[][] RuntimeMultED => _multED;
        internal float[][] RuntimeMultTO => _multTO;
        internal float[][] RuntimeMultDO => _multDO;
        internal float[][] RuntimeMultSO => _multSO;
        internal float[][] RuntimeMultHO => _multHO;
        internal float[][] RuntimeMultIO => _multIO;

        private List<TypeGrade> _setTypes = [];
        public List<TypeGrade> SetTypes
        {
            get => IsPublishedRuntimeCatalog ? _setTypes.ToList() : _setTypes;
            set { ThrowIfPublishedCatalog(); _setTypes = value; }
        }

        private List<TypeGrade> _enhancementGrades = [];
        public List<TypeGrade> EnhancementGrades
        {
            get => IsPublishedRuntimeCatalog ? _enhancementGrades.ToList() : _enhancementGrades;
            set { ThrowIfPublishedCatalog(); _enhancementGrades = value; }
        }

        private List<TypeGrade> _specialEnhancements = [];
        public List<TypeGrade> SpecialEnhancements
        {
            get => IsPublishedRuntimeCatalog ? _specialEnhancements.ToList() : _specialEnhancements;
            set { ThrowIfPublishedCatalog(); _specialEnhancements = value; }
        }

        private string[] _setTypeStringLong = [];
        public string[] SetTypeStringLong
        {
            get => IsPublishedRuntimeCatalog ? (string[])_setTypeStringLong.Clone() : _setTypeStringLong;
            set { ThrowIfPublishedCatalog(); _setTypeStringLong = value; }
        }

        private string[] _setTypeStringShort = [];
        public string[] SetTypeStringShort
        {
            get => IsPublishedRuntimeCatalog ? (string[])_setTypeStringShort.Clone() : _setTypeStringShort;
            set { ThrowIfPublishedCatalog(); _setTypeStringShort = value; }
        }

        private string[] _enhGradeStringLong = [];
        public string[] EnhGradeStringLong
        {
            get => IsPublishedRuntimeCatalog ? (string[])_enhGradeStringLong.Clone() : _enhGradeStringLong;
            set { ThrowIfPublishedCatalog(); _enhGradeStringLong = value; }
        }

        private string[] _enhGradeStringShort = [];
        public string[] EnhGradeStringShort
        {
            get => IsPublishedRuntimeCatalog ? (string[])_enhGradeStringShort.Clone() : _enhGradeStringShort;
            set { ThrowIfPublishedCatalog(); _enhGradeStringShort = value; }
        }

        private string[] _specialEnhStringLong = [];
        public string[] SpecialEnhStringLong
        {
            get => IsPublishedRuntimeCatalog ? (string[])_specialEnhStringLong.Clone() : _specialEnhStringLong;
            set { ThrowIfPublishedCatalog(); _specialEnhStringLong = value; }
        }

        private string[] _specialEnhStringShort = [];
        public string[] SpecialEnhStringShort
        {
            get => IsPublishedRuntimeCatalog ? (string[])_specialEnhStringShort.Clone() : _specialEnhStringShort;
            set { ThrowIfPublishedCatalog(); _specialEnhStringShort = value; }
        }

        private string[] _mutexList = [];
        public string[] MutexList
        {
            get => IsPublishedRuntimeCatalog ? (string[])_mutexList.Clone() : _mutexList;
            set { ThrowIfPublishedCatalog(); _mutexList = value; }
        }

        /// <summary>
        /// Creates an isolated shell for the package-native database editor.  The editable
        /// record collections are populated from a stable-keyed binary snapshot immediately
        /// afterwards; the remaining provider metadata is immutable while the editor is open.
        /// This avoids recompiling every Omni package record just to open an editor window.
        /// </summary>
        internal Database CreateLocalEditorShell()
        {
            var clone = (Database)MemberwiseClone();
            clone.IsPublishedRuntimeCatalog = false;
            clone.Power = [];
            clone.Powersets = [];
            clone.Classes = [];
            clone.Enhancements = [];
            clone.EnhancementSets = new EnhancementSetCollection();
            clone.Recipes = [];
            clone.Salvage = [];
            clone.Entities = [];
            clone.PowersetGroups = new Dictionary<string, PowersetGroup>(StringComparer.OrdinalIgnoreCase);
            clone.EffectIds = EffectIds.ToList();
            clone.MultED = CloneMatrix(MultED);
            clone.MultTO = CloneMatrix(MultTO);
            clone.MultDO = CloneMatrix(MultDO);
            clone.MultSO = CloneMatrix(MultSO);
            clone.MultHO = CloneMatrix(MultHO);
            clone.MultIO = CloneMatrix(MultIO);
            clone.SetTypes = SetTypes.ToList();
            clone.EnhancementGrades = EnhancementGrades.ToList();
            clone.SpecialEnhancements = SpecialEnhancements.ToList();
            clone.SetTypeStringLong = (string[])SetTypeStringLong.Clone();
            clone.SetTypeStringShort = (string[])SetTypeStringShort.Clone();
            clone.EnhGradeStringLong = (string[])EnhGradeStringLong.Clone();
            clone.EnhGradeStringShort = (string[])EnhGradeStringShort.Clone();
            clone.SpecialEnhStringLong = (string[])SpecialEnhStringLong.Clone();
            clone.SpecialEnhStringShort = (string[])SpecialEnhStringShort.Clone();
            clone.MutexList = (string[])MutexList.Clone();
            clone._classAttributes = CopyClassAttributes(_classAttributes);
            clone._buildProgressionMetadata = CopyMetadata(_buildProgressionMetadata);
            clone._enhancementImportMetadata = CopyMetadata(_enhancementImportMetadata);
            clone._powerVersion = CopyVersionData(_powerVersion);
            clone._powerEffectVersion = CopyVersionData(_powerEffectVersion);
            clone._powerLevelVersion = CopyVersionData(_powerLevelVersion);
            clone._powersetVersion = CopyVersionData(_powersetVersion);
            clone._archetypeVersion = CopyVersionData(_archetypeVersion);
            clone._ioAssignmentVersion = CopyVersionData(_ioAssignmentVersion);
            clone.InvalidateClassAttributeProfiles();
            clone.Loading = true;
            return clone;
        }

        private static float[][] CloneMatrix(float[][] source) =>
            source.Select(row => (float[])row.Clone()).ToArray();

        private static List<Origin> CopyOrigins(IEnumerable<Origin> source) =>
            source.Select(origin =>
            {
                var grades = origin.Grades;
                var copy = new Origin(origin.Name, grades.ElementAtOrDefault(1), grades.ElementAtOrDefault(2));
                Array.Copy(grades, copy.Grades, Math.Min(grades.Length, copy.Grades.Length));
                return copy;
            }).ToList();

        private static EnhancementSetCollection CopyEnhancementSets(IEnumerable<EnhancementSet> source)
        {
            var copy = new EnhancementSetCollection();
            copy.AddRange(source);
            return copy;
        }

        private static Dictionary<string, OmniClassAttributeTable> CopyClassAttributes(
            IReadOnlyDictionary<string, OmniClassAttributeTable> source) =>
            source.ToDictionary(
                pair => pair.Key,
                pair => CopyClassAttributeTable(pair.Value),
                StringComparer.OrdinalIgnoreCase);

        private static OmniClassAttributeTable CopyClassAttributeTable(OmniClassAttributeTable source) => new()
        {
            ClassName = source.ClassName,
            DisplayName = source.DisplayName,
            PrimaryCategory = source.PrimaryCategory,
            SecondaryCategory = source.SecondaryCategory,
            Playable = source.Playable,
            Base = new Dictionary<string, float>(source.Base, StringComparer.OrdinalIgnoreCase),
            Min = new Dictionary<string, float>(source.Min, StringComparer.OrdinalIgnoreCase),
            Max = CopyClassVectors(source.Max),
            MaxMax = CopyClassVectors(source.MaxMax),
            StrengthMin = new Dictionary<string, float>(source.StrengthMin, StringComparer.OrdinalIgnoreCase),
            StrengthMax = CopyClassVectors(source.StrengthMax),
            ResistanceMin = new Dictionary<string, float>(source.ResistanceMin, StringComparer.OrdinalIgnoreCase),
            ResistanceMax = CopyClassVectors(source.ResistanceMax),
            DiminishingStrength = new Dictionary<string, float>(source.DiminishingStrength, StringComparer.OrdinalIgnoreCase),
            DiminishingStrengthOuter = new Dictionary<string, float>(source.DiminishingStrengthOuter, StringComparer.OrdinalIgnoreCase),
            DiminishingCurrent = new Dictionary<string, float>(source.DiminishingCurrent, StringComparer.OrdinalIgnoreCase),
            DiminishingCurrentOuter = new Dictionary<string, float>(source.DiminishingCurrentOuter, StringComparer.OrdinalIgnoreCase),
            DiminishingResistance = new Dictionary<string, float>(source.DiminishingResistance, StringComparer.OrdinalIgnoreCase),
            DiminishingResistanceOuter = new Dictionary<string, float>(source.DiminishingResistanceOuter, StringComparer.OrdinalIgnoreCase),
            NamedTables = CopyClassVectors(source.NamedTables)
        };

        private static Dictionary<string, float[]> CopyClassVectors(IReadOnlyDictionary<string, float[]> source) =>
            source.ToDictionary(pair => pair.Key, pair => (float[])pair.Value.Clone(), StringComparer.OrdinalIgnoreCase);

        private static T CopyMetadata<T>(T source) where T : class, new() =>
            JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(source)) ?? new T();

        private static Enums.VersionData CopyVersionData(Enums.VersionData source) => new()
        {
            Revision = source.Revision,
            RevisionDate = source.RevisionDate,
            SourceFile = source.SourceFile
        };

        public void LoadEntities(BinaryReader reader)
        {
            Entities = new SummonedEntity[reader.ReadInt32() + 1];
            for (var index = 0; index < Entities.Length; index++)
            {
                Entities[index] = new SummonedEntity(reader);
            }
        }

        public void StoreEntities(BinaryWriter writer)
        {
            writer.Write(Entities.Length - 1);
            foreach (var ent in Entities)
            {
                ent.StoreTo(writer);
            }
        }

        public void LoadOmniMetadata(BinaryReader reader)
        {
            OmniImportSource = OmniDatabaseImportSource.Unknown;
            DataProviderId = OmniDataProviderId.Unknown;
            PlannerRulesetId = PlannerRulesetId.Legacy;
            PlannerRulesetVersion = 0;
            HasCanonicalOmniPlannerMath = false;
            ClassAttributes = new Dictionary<string, OmniClassAttributeTable>(StringComparer.OrdinalIgnoreCase);
            BuildProgressionMetadata = new BuildProgressionMetadata();
            EnhancementImportMetadata = new EnhancementImportMetadata();
            if (reader.BaseStream.Position >= reader.BaseStream.Length)
            {
                return;
            }

            var marker = reader.ReadString();
            if (!string.Equals(marker, "MRB_OMNI_METADATA", StringComparison.Ordinal))
            {
                return;
            }

            var version = reader.ReadInt32();
            if (version is not 1 and not 2 and not 3 and not 4 and not 5 and not 6 and not 7)
            {
                return;
            }

            var json = reader.ReadString();
            switch (version)
            {
                case 1:
                {
                    var legacy = JsonConvert.DeserializeObject<Dictionary<string, OmniClassAttributeTable>>(json);
                    ClassAttributes = legacy == null
                        ? new Dictionary<string, OmniClassAttributeTable>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, OmniClassAttributeTable>(legacy, StringComparer.OrdinalIgnoreCase);
                    if (ClassAttributes.Count > 0)
                    {
                        OmniImportSource = OmniDatabaseImportSource.Omni;
                        DataProviderId = OmniDataProviderId.OmniHomecoming;
                    }

                    break;
                }
                case 2:
                {
                    var metadata = JsonConvert.DeserializeObject<OmniDatabaseMetadata>(json) ?? new OmniDatabaseMetadata();
                    OmniImportSource = metadata.ImportSource;
                    DataProviderId = metadata.DataProviderId == OmniDataProviderId.Unknown &&
                                     metadata.ImportSource == OmniDatabaseImportSource.Omni
                        ? OmniDataProviderId.OmniHomecoming
                        : metadata.DataProviderId;
                    PlannerRulesetId = metadata.HasCanonicalOmniPlannerMath
                        ? PlannerRulesetId.Homecoming
                        : PlannerRulesetId.Legacy;
                    PlannerRulesetVersion = metadata.PlannerRulesetVersion;
                    HasCanonicalOmniPlannerMath = metadata.HasCanonicalOmniPlannerMath;
                    ClassAttributes = metadata.ClassAttributes == null
                        ? new Dictionary<string, OmniClassAttributeTable>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, OmniClassAttributeTable>(metadata.ClassAttributes, StringComparer.OrdinalIgnoreCase);
                    BuildProgressionMetadata = metadata.BuildProgression ?? new BuildProgressionMetadata();
                    break;
                }
                case 3:
                case 4:
                case 5:
                case 6:
                case 7:
                {
                    var metadata = JsonConvert.DeserializeObject<OmniDatabaseMetadata>(json) ?? new OmniDatabaseMetadata();
                    OmniImportSource = metadata.ImportSource;
                    DataProviderId = metadata.DataProviderId;
                    PlannerRulesetId = metadata.PlannerRulesetId;
                    PlannerRulesetVersion = metadata.PlannerRulesetVersion;
                    HasCanonicalOmniPlannerMath = metadata.HasCanonicalOmniPlannerMath;
                    ClassAttributes = metadata.ClassAttributes == null
                        ? new Dictionary<string, OmniClassAttributeTable>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, OmniClassAttributeTable>(metadata.ClassAttributes, StringComparer.OrdinalIgnoreCase);
                    BuildProgressionMetadata = metadata.BuildProgression ?? new BuildProgressionMetadata();
                    EnhancementImportMetadata = metadata.EnhancementImport ?? new EnhancementImportMetadata();
                    break;
                }
            }

            if (PlannerRulesetId == PlannerRulesetId.Legacy && HasCanonicalOmniPlannerMath)
            {
                PlannerRulesetId = PlannerRulesetId.Homecoming;
            }

            PublishClassAttributeProfiles();
        }

        public void StoreOmniMetadata(BinaryWriter writer)
        {
            StoreOmniMetadata(writer, compactRuntime: false);
        }

        internal void StoreOmniMetadata(BinaryWriter writer, bool compactRuntime)
        {
            writer.Write("MRB_OMNI_METADATA");
            writer.Write(7);
            writer.Write(JsonConvert.SerializeObject(new OmniDatabaseMetadata
            {
                ImportSource = OmniImportSource,
                DataProviderId = DataProviderId,
                PlannerRulesetId = PlannerRulesetId,
                PlannerRulesetVersion = PlannerRulesetVersion,
                HasCanonicalOmniPlannerMath = HasCanonicalOmniPlannerMath,
                ClassAttributes = new Dictionary<string, OmniClassAttributeTable>(ClassAttributes, StringComparer.OrdinalIgnoreCase),
                BuildProgression = BuildProgressionMetadata,
                EnhancementImport = compactRuntime
                    ? EnhancementImportMetadata?.CreateCompactRuntimeCopy() ?? new EnhancementImportMetadata()
                    : EnhancementImportMetadata
            }));
        }

    }
}
