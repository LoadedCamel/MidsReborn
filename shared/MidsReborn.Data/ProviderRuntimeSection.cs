using ProtoBuf;

namespace MidsReborn.Data;

/// <summary>
/// Exact typed Mids runtime embedded by the database build pipeline. Canonical provider
/// records remain in their normal sections for validation and authoring, while the application
/// opens this bounded section without hydrating the canonical source graph.
/// </summary>
[ProtoContract]
public sealed class ProviderRuntimeSection
{
    public const int CurrentFormatVersion = 5;
    public const string Homecoming38IndexOrigin = "homecoming-3.8.0.0";
    public const string FreshOmniIndexOrigin = "omni-first-build";

    [ProtoMember(1)] public int FormatVersion { get; set; } = CurrentFormatVersion;
    [ProtoMember(2)] public string RuntimeFingerprint { get; set; } = string.Empty;
    [ProtoMember(3)] public LocalDatabaseEditSection Snapshot { get; set; } = new();
    [ProtoMember(4)] public List<PackageRecord> MetadataRecords { get; set; } = [];
    [ProtoMember(5)] public List<PackageStatistic> Coverage { get; set; } = [];
    // Preserve retired index space across later builds. Older schema-11 packages omit these
    // fields; their currently assigned indexes establish the first incremental baseline.
    [ProtoMember(6)] public int PowerStaticIndexHighWater { get; set; }
    [ProtoMember(7)] public int EnhancementStaticIndexHighWater { get; set; }
    // An empty value identifies packages made before optional first-build seeding existed.
    [ProtoMember(8)] public string IndexOrigin { get; set; } = string.Empty;

    public bool HasContent =>
        FormatVersion == CurrentFormatVersion &&
        RuntimeFingerprint.Length == 64 &&
        LocalDatabaseEditSection.IsSupportedRuntimeFormat(Snapshot.FormatVersion) &&
        Snapshot.HasContent &&
        MetadataRecords.Count > 0;

    public ProviderRuntimeSection CreateHeader() => new()
    {
        FormatVersion = FormatVersion,
        RuntimeFingerprint = RuntimeFingerprint,
        Snapshot = Snapshot.CreateMetadataOnly(),
        MetadataRecords = MetadataRecords,
        Coverage = Coverage,
        PowerStaticIndexHighWater = PowerStaticIndexHighWater,
        EnhancementStaticIndexHighWater = EnhancementStaticIndexHighWater,
        IndexOrigin = IndexOrigin
    };

    public void Canonicalize()
    {
        Snapshot.Canonicalize();
        foreach (var record in MetadataRecords)
            record.Canonicalize();
        MetadataRecords = MetadataRecords
            .OrderBy(record => record.Kind)
            .ThenBy(record => record.Key, DataKeyComparer.Instance)
            .ToList();
        Coverage = Coverage
            .OrderBy(statistic => statistic.Name, StringComparer.Ordinal)
            .ToList();
        RuntimeFingerprint = RuntimeFingerprint.ToLowerInvariant();
    }
}
