using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mids_Reborn.Core.BuildFile;

public sealed class BuildFilePersistenceService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static BuildFilePersistenceService Instance { get; } = new();

    public string BackupRoot { get; }

    public BuildFilePersistenceService(string? backupRoot = null)
    {
        BackupRoot = Path.GetFullPath(backupRoot ?? AppDataPaths.BuildBackupsRoot);
    }

    public BuildFilePersistenceResult Save(
        string targetPath,
        ReadOnlyMemory<byte> content,
        BuildFileFormat format,
        BuildFileSaveContext context,
        BuildStorageSettings settings,
        bool saveWithoutRequiredBackup = false)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || content.IsEmpty)
        {
            return new BuildFilePersistenceResult
            {
                Status = BuildFilePersistenceStatus.InvalidInput,
                TargetPath = targetPath ?? string.Empty,
                Error = "The target path and serialized build content are required."
            };
        }

        settings ??= new BuildStorageSettings();
        settings.Normalize();
        var canonicalTarget = Path.GetFullPath(targetPath);
        BuildBackupEntry? before = null;

        if (settings.AutomaticBackupsEnabled && File.Exists(canonicalTarget))
        {
            try
            {
                before = StoreSnapshot(canonicalTarget, File.ReadAllBytes(canonicalTarget), format, context, false);
            }
            catch (Exception ex)
            {
                if (!saveWithoutRequiredBackup)
                {
                    return new BuildFilePersistenceResult
                    {
                        Status = BuildFilePersistenceStatus.BackupRequiredFailed,
                        TargetPath = canonicalTarget,
                        Error = ex.Message
                    };
                }

                // The caller explicitly accepted this one-operation risk. The target
                // remains untouched until the transactional promotion below succeeds.
            }
        }

        var directory = Path.GetDirectoryName(canonicalTarget)!;
        var temporary = Path.Combine(directory, $".{Path.GetFileName(canonicalTarget)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536,
                       FileOptions.WriteThrough))
            {
                stream.Write(content.Span);
                stream.Flush(true);
            }

            if (File.Exists(canonicalTarget))
            {
                File.Replace(temporary, canonicalTarget, null, true);
            }
            else
            {
                File.Move(temporary, canonicalTarget);
            }
        }
        catch (Exception ex)
        {
            TryDelete(temporary);
            if (before != null)
            {
                TryMarkRecoveryOnly(before);
            }

            return new BuildFilePersistenceResult
            {
                Status = BuildFilePersistenceStatus.SaveFailed,
                TargetPath = canonicalTarget,
                Error = ex.Message,
                PreOverwriteBackup = before
            };
        }

        BuildBackupEntry? saved = null;
        string? warning = null;
        if (settings.AutomaticBackupsEnabled)
        {
            try
            {
                saved = StoreSnapshot(canonicalTarget, content.ToArray(), format, context, false);
                Prune(canonicalTarget, settings.BackupRetentionCount);
            }
            catch (Exception ex)
            {
                warning = $"The build was saved, but its newest backup snapshot or retention cleanup failed: {ex.Message}";
            }
        }

        return new BuildFilePersistenceResult
        {
            Status = BuildFilePersistenceStatus.Success,
            TargetPath = canonicalTarget,
            Warning = warning,
            PreOverwriteBackup = before,
            SavedSnapshot = saved
        };
    }

    public BuildBackupCatalog GetCatalog()
    {
        var entries = new List<BuildBackupEntry>();
        var errors = new List<string>();
        if (!Directory.Exists(BackupRoot))
        {
            return new BuildBackupCatalog();
        }

        foreach (var metadataPath in Directory.EnumerateFiles(BackupRoot, "*.json", SearchOption.AllDirectories))
        {
            try
            {
                var metadata = JsonSerializer.Deserialize<BuildBackupMetadata>(File.ReadAllText(metadataPath), JsonOptions);
                if (metadata?.Schema != BuildBackupMetadata.CurrentSchema || metadata.BackupId == Guid.Empty)
                {
                    throw new InvalidDataException("Unsupported or incomplete backup metadata.");
                }

                var snapshotPath = Path.ChangeExtension(metadataPath, ".snapshot");
                if (!File.Exists(snapshotPath))
                {
                    throw new FileNotFoundException("Snapshot data is missing.", snapshotPath);
                }

                entries.Add(new BuildBackupEntry
                {
                    Metadata = metadata,
                    MetadataPath = metadataPath,
                    SnapshotPath = snapshotPath,
                    Size = new FileInfo(snapshotPath).Length
                });
            }
            catch (Exception ex)
            {
                errors.Add($"{metadataPath}: {ex.Message}");
            }
        }

        return new BuildBackupCatalog
        {
            Entries = entries.OrderByDescending(entry => entry.Metadata.CreatedAtUtc).ToArray(),
            Errors = errors
        };
    }

    public bool Validate(BuildBackupEntry entry, out string error)
    {
        try
        {
            var bytes = File.ReadAllBytes(entry.SnapshotPath);
            var actual = Sha256(bytes);
            if (!string.Equals(actual, entry.Metadata.ContentSha256, StringComparison.OrdinalIgnoreCase))
            {
                error = "The snapshot hash does not match its metadata.";
                return false;
            }

            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public BuildFilePersistenceResult Restore(
        BuildBackupEntry entry,
        string destination,
        BuildStorageSettings settings,
        bool saveWithoutRequiredBackup = false)
    {
        if (!Validate(entry, out var validationError))
        {
            return new BuildFilePersistenceResult
            {
                Status = BuildFilePersistenceStatus.InvalidInput,
                TargetPath = destination,
                Error = validationError
            };
        }

        var context = new BuildFileSaveContext
        {
            CharacterName = entry.Metadata.CharacterName,
            Archetype = entry.Metadata.Archetype,
            BuildIdentity = entry.Metadata.BuildIdentity,
            DatabaseId = entry.Metadata.DatabaseId,
            DatabaseDisplayName = entry.Metadata.DatabaseDisplayName,
            DatabaseProvider = entry.Metadata.DatabaseProvider,
            DatabaseVersion = entry.Metadata.DatabaseVersion,
            ApplicationVersion = entry.Metadata.ApplicationVersion
        };
        return Save(destination, File.ReadAllBytes(entry.SnapshotPath), entry.Metadata.Format, context, settings,
            saveWithoutRequiredBackup);
    }

    public void PruneAll(int retentionCount)
    {
        retentionCount = Math.Clamp(retentionCount, 1, 100);
        foreach (var originalPath in GetCatalog().Entries
                     .Select(entry => entry.Metadata.OriginalPath)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Prune(originalPath, retentionCount);
        }
    }

    private BuildBackupEntry StoreSnapshot(
        string originalPath,
        byte[] bytes,
        BuildFileFormat format,
        BuildFileSaveContext context,
        bool recoveryOnly)
    {
        var canonical = Path.GetFullPath(originalPath);
        var series = Path.Combine(BackupRoot, Sha256(System.Text.Encoding.UTF8.GetBytes(canonical.ToUpperInvariant())));
        Directory.CreateDirectory(series);
        var contentHash = Sha256(bytes);
        var existing = GetSeriesEntries(series).FirstOrDefault(entry =>
            string.Equals(entry.Metadata.ContentSha256, contentHash, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            return existing;
        }

        var metadata = new BuildBackupMetadata
        {
            OriginalPath = canonical,
            OriginalName = Path.GetFileName(canonical),
            Format = format,
            CreatedAtUtc = DateTime.UtcNow,
            ContentSha256 = contentHash,
            CharacterName = context.CharacterName,
            Archetype = context.Archetype,
            BuildIdentity = context.BuildIdentity,
            DatabaseId = context.DatabaseId,
            DatabaseDisplayName = context.DatabaseDisplayName,
            DatabaseProvider = context.DatabaseProvider,
            DatabaseVersion = context.DatabaseVersion,
            ApplicationVersion = context.ApplicationVersion,
            RecoveryOnly = recoveryOnly
        };
        var stem = $"{metadata.CreatedAtUtc:yyyyMMddTHHmmssfffffffZ}-{metadata.BackupId:N}";
        var snapshotPath = Path.Combine(series, stem + ".snapshot");
        var metadataPath = Path.Combine(series, stem + ".json");
        var tempSnapshot = snapshotPath + ".tmp";
        var tempMetadata = metadataPath + ".tmp";
        try
        {
            File.WriteAllBytes(tempSnapshot, bytes);
            File.WriteAllText(tempMetadata, JsonSerializer.Serialize(metadata, JsonOptions));
            File.Move(tempSnapshot, snapshotPath);
            File.Move(tempMetadata, metadataPath);
        }
        catch
        {
            TryDelete(tempSnapshot);
            TryDelete(tempMetadata);
            TryDelete(snapshotPath);
            TryDelete(metadataPath);
            throw;
        }

        return new BuildBackupEntry
        {
            Metadata = metadata,
            MetadataPath = metadataPath,
            SnapshotPath = snapshotPath,
            Size = bytes.LongLength
        };
    }

    private IEnumerable<BuildBackupEntry> GetSeriesEntries(string series)
    {
        if (!Directory.Exists(series)) yield break;
        foreach (var path in Directory.EnumerateFiles(series, "*.json", SearchOption.TopDirectoryOnly))
        {
            BuildBackupMetadata? metadata = null;
            try
            {
                metadata = JsonSerializer.Deserialize<BuildBackupMetadata>(File.ReadAllText(path), JsonOptions);
            }
            catch
            {
                // Corrupt metadata is isolated and remains available for manual recovery.
            }

            var snapshot = Path.ChangeExtension(path, ".snapshot");
            if (metadata != null && File.Exists(snapshot))
            {
                yield return new BuildBackupEntry
                {
                    Metadata = metadata,
                    MetadataPath = path,
                    SnapshotPath = snapshot,
                    Size = new FileInfo(snapshot).Length
                };
            }
        }
    }

    private void Prune(string originalPath, int retentionCount)
    {
        var canonical = Path.GetFullPath(originalPath);
        var series = Path.Combine(BackupRoot, Sha256(System.Text.Encoding.UTF8.GetBytes(canonical.ToUpperInvariant())));
        var entries = GetSeriesEntries(series)
            .Where(entry => !entry.Metadata.RecoveryOnly)
            .OrderByDescending(entry => entry.Metadata.CreatedAtUtc)
            .Skip(Math.Clamp(retentionCount, 1, 100));
        foreach (var entry in entries)
        {
            File.Delete(entry.SnapshotPath);
            File.Delete(entry.MetadataPath);
        }
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static void TryMarkRecoveryOnly(BuildBackupEntry entry)
    {
        try
        {
            entry.Metadata.RecoveryOnly = true;
            File.WriteAllText(entry.MetadataPath, JsonSerializer.Serialize(entry.Metadata, JsonOptions));
        }
        catch
        {
            // The existing snapshot remains usable even when the marker cannot be updated.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best effort cleanup only.
        }
    }
}
