using System.Text.Json.Serialization;

namespace Mids_Reborn.Core.BuildFile;

public enum BuildFileFormat
{
    Mbd,
    Mxd
}

public sealed class BuildBackupMetadata
{
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;
    public Guid BackupId { get; set; } = Guid.NewGuid();
    public string OriginalPath { get; set; } = string.Empty;
    public string OriginalName { get; set; } = string.Empty;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public BuildFileFormat Format { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string ContentSha256 { get; set; } = string.Empty;
    public string CharacterName { get; set; } = string.Empty;
    public string Archetype { get; set; } = string.Empty;
    public string BuildIdentity { get; set; } = string.Empty;
    public string DatabaseId { get; set; } = string.Empty;
    public string DatabaseDisplayName { get; set; } = string.Empty;
    public string DatabaseProvider { get; set; } = string.Empty;
    public string DatabaseVersion { get; set; } = string.Empty;
    public string ApplicationVersion { get; set; } = string.Empty;
    public bool RecoveryOnly { get; set; }
}

public sealed class BuildBackupEntry
{
    public required string SnapshotPath { get; init; }
    public required string MetadataPath { get; init; }
    public required BuildBackupMetadata Metadata { get; init; }
    public long Size { get; init; }
    public bool OriginalExists => File.Exists(Metadata.OriginalPath);
}

public sealed class BuildBackupCatalog
{
    public IReadOnlyList<BuildBackupEntry> Entries { get; init; } = [];
    public IReadOnlyList<string> Errors { get; init; } = [];
    public int Count => Entries.Count;
    public long TotalBytes => Entries.Sum(entry => entry.Size);
}

public sealed class BuildFileSaveContext
{
    public string CharacterName { get; init; } = string.Empty;
    public string Archetype { get; init; } = string.Empty;
    public string BuildIdentity { get; init; } = string.Empty;
    public string DatabaseId { get; init; } = string.Empty;
    public string DatabaseDisplayName { get; init; } = string.Empty;
    public string DatabaseProvider { get; init; } = string.Empty;
    public string DatabaseVersion { get; init; } = string.Empty;
    public string ApplicationVersion { get; init; } = string.Empty;
}

public enum BuildFilePersistenceStatus
{
    Success,
    BackupRequiredFailed,
    SaveFailed,
    InvalidInput
}

public sealed class BuildFilePersistenceResult
{
    public BuildFilePersistenceStatus Status { get; init; }
    public string TargetPath { get; init; } = string.Empty;
    public string? Error { get; init; }
    public string? Warning { get; init; }
    public BuildBackupEntry? PreOverwriteBackup { get; init; }
    public BuildBackupEntry? SavedSnapshot { get; init; }
    public bool Succeeded => Status == BuildFilePersistenceStatus.Success;
}
