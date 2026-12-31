using ProtoBuf;

namespace MidsReborn.Data;

/// <summary>
/// Package-native local editor overlay. Official builder packages leave this section empty.
/// It contains stable-keyed Mids runtime records only for an explicitly locally modified copy;
/// provider mechanics, projections, aliases, assets and compatibility data remain in their
/// normal sections and are never rewritten by the local editor.
/// </summary>
[ProtoContract]
public sealed class LocalDatabaseEditSection
{
    public const int CurrentFormatVersion = 8;
    public const int MinimumRuntimeFormatVersion = 8;

    public static bool IsSupportedRuntimeFormat(int formatVersion) =>
        formatVersion is >= MinimumRuntimeFormatVersion and <= CurrentFormatVersion;

    [ProtoMember(1)] public int FormatVersion { get; set; } = CurrentFormatVersion;
    [ProtoMember(2)] public List<LocalDatabaseRecordEdit> Records { get; set; } = [];
    [ProtoMember(3)] public string ServerDataJson { get; set; } = string.Empty;
    [ProtoMember(4)] public int Issue { get; set; }
    [ProtoMember(5)] public int PageVolume { get; set; }
    [ProtoMember(6)] public string PageVolumeText { get; set; } = string.Empty;
    [ProtoMember(7)] public List<string> EffectIds { get; set; } = [];
    [ProtoMember(8)] public List<PowerProjection> Projections { get; set; } = [];
    [ProtoMember(9)] public string DatabaseVersion { get; set; } = string.Empty;
    [ProtoMember(10)] public string DatabaseDate { get; set; } = string.Empty;
    [ProtoMember(11)] public List<LocalEnhancementClassEdit> EnhancementClasses { get; set; } = [];
    [ProtoMember(12)] public List<LocalEnhancementSetTypeEdit> EnhancementSetTypes { get; set; } = [];
    [ProtoMember(13)] public byte[] RuntimeMetadata { get; set; } = [];

    public bool HasContent => Records.Count > 0 || Projections.Count > 0 || EnhancementClasses.Count > 0 ||
                              EnhancementSetTypes.Count > 0 ||
                              RuntimeMetadata.Length > 0 ||
                              !string.IsNullOrWhiteSpace(ServerDataJson) ||
                              Issue > 0 || PageVolume > 0 || !string.IsNullOrWhiteSpace(DatabaseVersion) ||
                              !string.IsNullOrWhiteSpace(DatabaseDate);

    /// <summary>
    /// Creates the compact authoring header for a current-schema custom database. The complete typed
    /// records already live in the segmented runtime snapshot and must not be serialized a
    /// second time into the local-edit section.
    /// </summary>
    public LocalDatabaseEditSection CreateMetadataOnly() => new()
    {
        FormatVersion = FormatVersion,
        ServerDataJson = ServerDataJson,
        Issue = Issue,
        PageVolume = PageVolume,
        PageVolumeText = PageVolumeText,
        EffectIds = EffectIds,
        Projections = Projections,
        DatabaseVersion = DatabaseVersion,
        DatabaseDate = DatabaseDate,
        EnhancementClasses = EnhancementClasses,
        EnhancementSetTypes = EnhancementSetTypes,
        RuntimeMetadata = RuntimeMetadata
    };

    public void Canonicalize()
    {
        foreach (var record in Records)
            record.Key = DataKey.Parse(record.Key).Value;
        Records = Records.OrderBy(item => item.Kind)
            .ThenBy(item => item.Key, DataKeyComparer.Instance)
            .ToList();
        foreach (var projection in Projections)
            projection.Canonicalize();
        Projections = Projections
            .OrderBy(item => item.Surface)
            .ThenBy(item => item.Order)
            .ThenBy(item => item.ProjectionKey, DataKeyComparer.Instance)
            .ToList();
        EffectIds = EffectIds.Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        EnhancementSetTypes = EnhancementSetTypes
            .OrderBy(item => item.Index)
            .ToList();
    }
}

/// <summary>
/// Indexed enhancement-set taxonomy used by powers and enhancement sets. The index is
/// session-local but must survive a cached runtime snapshot or local database edit intact.
/// </summary>
[ProtoContract]
public sealed class LocalEnhancementSetTypeEdit
{
    [ProtoMember(1)] public int Index { get; set; }
    [ProtoMember(2)] public string Name { get; set; } = string.Empty;
    [ProtoMember(3)] public string ShortName { get; set; } = string.Empty;
    [ProtoMember(4)] public string Description { get; set; } = string.Empty;
}

/// <summary>
/// Indexed enhancement taxonomy used by Mids runtime enhancement records. The list order is
/// significant because Enhancement.ClassID values address this array directly.
/// </summary>
[ProtoContract]
public sealed class LocalEnhancementClassEdit
{
    [ProtoMember(1)] public int Id { get; set; }
    [ProtoMember(2)] public string Name { get; set; } = string.Empty;
    [ProtoMember(3)] public string ShortName { get; set; } = string.Empty;
    [ProtoMember(4)] public string ClassId { get; set; } = string.Empty;
    [ProtoMember(5)] public string Description { get; set; } = string.Empty;
}

[ProtoContract]
public sealed class LocalDatabaseRecordEdit
{
    [ProtoMember(1)] public string Key { get; set; } = string.Empty;
    [ProtoMember(2)] public RecordKind Kind { get; set; }
    [ProtoMember(3)] public byte[] Payload { get; set; } = [];
    [ProtoMember(4)] public bool LocalAddition { get; set; }
    [ProtoMember(5)] public string PlacementKey { get; set; } = string.Empty;
    [ProtoMember(6)] public bool PayloadCompressed { get; set; }
    [ProtoMember(7)] public int PayloadUncompressedLength { get; set; }
}
