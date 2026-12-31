using MidsReborn.Data;
using System.Text.Json;

namespace MidsReborn.DatabaseBuilder.Core;

internal sealed class StagedProviderGraph
{
    private readonly Dictionary<string, PackageRecord> _records = new(DataKeyComparer.Instance);

    public IReadOnlyCollection<PackageRecord> Records => _records.Values;

    public List<PowerProjection> Projections { get; } = [];

    public List<ProviderAlias> Aliases { get; } = [];

    public List<LegacyCompatibilityEntry> LegacyCompatibility { get; } = [];

    public List<ScopedBuildTranslation> ScopedBuildTranslations { get; } = [];

    public byte[] HistoricalCompatibilityEpochBundleGzip { get; set; } = [];

    public PlannerStateSection PlannerState { get; set; } = new();

    public EnhancementCatalogSection EnhancementCatalog { get; set; } = new();

    public bool TryGet(string key, out PackageRecord record) => _records.TryGetValue(key, out record!);

    public bool Contains(string key) => _records.ContainsKey(key);

    public bool Remove(string key) => _records.Remove(key);

    public AddRecordOutcome AddRecord(PackageRecord record)
    {
        if (!_records.TryGetValue(record.Key, out var existing))
        {
            _records.Add(record.Key, record);
            return AddRecordOutcome.Imported;
        }

        if (AreEquivalent(existing, record))
        {
            return AddRecordOutcome.EquivalentDuplicate;
        }

        // A clean staged build has no previous-package ownership to replace. Two different
        // source records claiming one stable identity are ambiguous, so retain the first
        // deterministic source and force the caller to report a blocking conflict.
        return AddRecordOutcome.ConflictingDuplicate;
    }

    public int RetainOnly(IReadOnlySet<string> retained)
    {
        var removed = 0;
        foreach (var key in _records.Keys.Where(key => !retained.Contains(key)).ToList())
        {
            _records.Remove(key);
            removed++;
        }

        // Archetype/powerset and powerset/power links describe planner placement. Once an
        // optional child has been excluded or pruned, retaining the parent's stale source
        // list would both defeat the exclusion and leave a dangling package reference.
        // Mechanical references remain untouched so genuinely missing dependencies still
        // fail package validation.
        foreach (var record in _records.Values)
        {
            record.References.RemoveAll(reference =>
                (reference.Relation.Equals("archetype-powerset", StringComparison.OrdinalIgnoreCase) ||
                 reference.Relation.Equals("power-category-powerset", StringComparison.OrdinalIgnoreCase) ||
                 reference.Relation.Equals("powerset-power", StringComparison.OrdinalIgnoreCase)) &&
                !_records.ContainsKey(reference.TargetKey));
        }

        Projections.RemoveAll(p => !retained.Contains(p.PowerKey));
        return removed;
    }

    public ProviderPackage ToPackage(
        ProviderManifest manifest,
        ProviderProgressionSection progression,
        ProviderRuntimeParametersSection runtimeParameters)
    {
        // Corrections and scope pruning have completed. Project planner semantics
        // exactly once from the reviewed records before packaging either form.
        PlannerState.Powers = PlannerStatePowerMetadata.FromReviewedRecords(_records.Values);
        PlannerState.Canonicalize();
        return new ProviderPackage
        {
            Manifest = manifest,
            Progression = progression,
            RuntimeParameters = runtimeParameters,
            StaticPlannerProfile = StaticPlannerProfile.CreateMidsDefault(),
            PlannerState = PlannerState,
            PlannerInputs = PlannerInputCatalogSection.FromReviewedRecords(_records.Values),
            EnhancementCatalog = EnhancementCatalog,
            Records = _records.Values.Where(record => record.Kind != RecordKind.Progression).ToList(),
            Projections = Projections.ToList(),
            Aliases = Aliases.ToList(),
            LegacyCompatibility = new LegacyCompatibilitySection
            {
                Entries = LegacyCompatibility.ToList(),
                HistoricalEpochBundleGzip = HistoricalCompatibilityEpochBundleGzip,
                ScopedTranslations = new ScopedBuildTranslationSection { Rules = ScopedBuildTranslations.ToList() }
            }
        };
    }

    private static bool AreEquivalent(PackageRecord left, PackageRecord right)
    {
        // Source path and source hash are provenance, not mechanics. Everything else is part
        // of the normalized record identity and must match before duplicate inputs may be
        // coalesced. In particular, equal file hashes do not prove equivalence: one Omni file
        // can contain more than one normalized row with the same (erroneous) stable key.
        return StringComparer.Ordinal.Equals(CanonicalContent(left), CanonicalContent(right));
    }

    private static string CanonicalContent(PackageRecord source)
    {
        var clone = JsonSerializer.Deserialize<PackageRecord>(JsonSerializer.Serialize(source))
                    ?? throw new InvalidDataException($"Could not compare normalized record '{source.Key}'.");
        clone.SourcePath = string.Empty;
        clone.SourceHash = string.Empty;
        clone.Canonicalize();
        return JsonSerializer.Serialize(clone);
    }
}

internal enum AddRecordOutcome
{
    Imported,
    EquivalentDuplicate,
    ConflictingDuplicate
}
