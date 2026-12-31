using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public static class HistoricalIndexLayoutCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static void Bundle(string sourceDirectory, string outputPath, ProviderId provider, bool overwrite)
    {
        var source = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException(source);
        var artifacts = Directory.EnumerateFiles(source, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select(ReadArtifact)
            .Where(item => ParseProvider(item.Provider) == provider)
            .ToArray();
        if (artifacts.Length == 0)
            throw new InvalidDataException($"No {provider} historical layout artifacts were found in '{source}'.");

        var epochs = artifacts
            // Old layout digests omit display names. A UID/index reuse with a
            // different displayed meaning must remain a distinct observation.
            .GroupBy(item => $"{item.PowerLayoutDigest}|{item.EnhancementLayoutDigest}|{DisplayDigest(item)}", StringComparer.OrdinalIgnoreCase)
            .Select(group => CreateEpoch(provider, group.ToArray()))
            .OrderBy(epoch => epoch.SortVersion, HistoricalVersionStringComparer.Instance)
            .ThenBy(epoch => epoch.EpochId, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var bundle = new HistoricalLayoutBundle
        {
            SchemaVersion = 1,
            Provider = provider.ToString().ToLowerInvariant(),
            Epochs = epochs
        };
        WriteAtomic(outputPath, bundle, overwrite);
    }

    public static IReadOnlyList<HistoricalDatabaseEpoch> ReadBundle(Stream stream, bool compressed)
    {
        using var payload = compressed ? new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true) : null;
        var bundle = JsonSerializer.Deserialize<HistoricalLayoutBundle>(payload ?? stream, JsonOptions)
                     ?? throw new InvalidDataException("Historical index-layout bundle is empty.");
        if (bundle.SchemaVersion != 1 || string.IsNullOrWhiteSpace(bundle.Provider) || bundle.Epochs.Count == 0)
            throw new InvalidDataException("Historical index-layout bundle has an unsupported or incomplete schema.");
        foreach (var epoch in bundle.Epochs) epoch.Canonicalize();
        return bundle.Epochs;
    }

    private static HistoricalDatabaseEpoch CreateEpoch(ProviderId provider, IReadOnlyList<HistoricalLayoutArtifact> artifacts)
    {
        var first = artifacts.OrderBy(item => item.Release, HistoricalVersionStringComparer.Instance).First();
        foreach (var artifact in artifacts.Skip(1))
        {
            if (!EntriesEqual(first.Powers, artifact.Powers) || !EntriesEqual(first.Enhancements, artifact.Enhancements))
                throw new InvalidDataException("Two historical artifacts claim the same layout digests but contain different identities.");
        }

        var versions = artifacts.SelectMany(BuildVersionAliases)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, HistoricalVersionStringComparer.Instance)
            .ToList();
        var sortVersion = artifacts.Select(item => HistoricalVersion.Normalize(item.Release))
            .OrderBy(value => value, HistoricalVersionStringComparer.Instance)
            .First();
        var epoch = new HistoricalDatabaseEpoch
        {
            EpochId = $"{provider.ToString().ToLowerInvariant()}:{sortVersion}:{first.PowerLayoutDigest[..12]}:{first.EnhancementLayoutDigest[..12]}",
            SortVersion = sortVersion,
            BuildVersions = versions,
            CoversEarlierVersions = artifacts.Any(item => item.CoversEarlierReleases),
            PowerLayoutDigest = first.PowerLayoutDigest,
            EnhancementLayoutDigest = first.EnhancementLayoutDigest,
            Powers = first.Powers.Select(ToIdentity).ToList(),
            Enhancements = first.Enhancements.Select(ToIdentity).ToList(),
            Evidence = artifacts.Select(item => new HistoricalEpochEvidence
            {
                BuildVersion = HistoricalVersion.Normalize(item.Release),
                SourceRevision = item.SourceRevision,
                I12Sha256 = item.I12Sha256,
                EnhDbSha256 = item.EnhDbSha256
            }).ToList()
        };
        epoch.Canonicalize();
        return epoch;
    }

    private static IEnumerable<string> BuildVersionAliases(HistoricalLayoutArtifact artifact)
    {
        if (HistoricalVersion.TryParse(artifact.Release, out var release))
        {
            yield return HistoricalVersion.Normalize(artifact.Release);
            yield return $"{release.Major}.{release.Minor}.{Math.Max(0, release.Build)}.0";
        }
        if (HistoricalVersion.TryParse(artifact.SourceRevision, out _))
            yield return HistoricalVersion.Normalize(artifact.SourceRevision);
    }

    private static bool EntriesEqual(IReadOnlyList<HistoricalArtifactEntry> left, IReadOnlyList<HistoricalArtifactEntry> right) =>
        left.Count == right.Count && left.OrderBy(item => item.StaticIndex).ThenBy(item => item.Uid, StringComparer.OrdinalIgnoreCase)
            .Zip(right.OrderBy(item => item.StaticIndex).ThenBy(item => item.Uid, StringComparer.OrdinalIgnoreCase))
            .All(pair => pair.First.StaticIndex == pair.Second.StaticIndex &&
                         pair.First.Uid.Equals(pair.Second.Uid, StringComparison.OrdinalIgnoreCase) &&
                         pair.First.DisplayName.Equals(pair.Second.DisplayName, StringComparison.OrdinalIgnoreCase));

    private static string DisplayDigest(HistoricalLayoutArtifact artifact)
    {
        var text = new StringBuilder();
        foreach (var entry in artifact.Powers.OrderBy(item => item.StaticIndex).ThenBy(item => item.Uid, StringComparer.OrdinalIgnoreCase))
            text.Append("P|").Append(entry.StaticIndex).Append('|').Append(entry.Uid).Append('|').Append(entry.DisplayName).Append('\n');
        foreach (var entry in artifact.Enhancements.OrderBy(item => item.StaticIndex).ThenBy(item => item.Uid, StringComparer.OrdinalIgnoreCase))
            text.Append("E|").Append(entry.StaticIndex).Append('|').Append(entry.Uid).Append('|').Append(entry.DisplayName).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static HistoricalIndexIdentity ToIdentity(HistoricalArtifactEntry entry) => new()
    {
        StaticIndex = entry.StaticIndex,
        LegacyUid = entry.Uid,
        DisplayName = entry.DisplayName
    };

    private static HistoricalLayoutArtifact ReadArtifact(string path)
    {
        using var stream = File.OpenRead(path);
        var artifact = JsonSerializer.Deserialize<HistoricalLayoutArtifact>(stream, JsonOptions)
                       ?? throw new InvalidDataException($"Historical layout artifact '{path}' is empty.");
        if (artifact.SchemaVersion != 1 || artifact.Powers.Count == 0 || artifact.Enhancements.Count == 0)
            throw new InvalidDataException($"Historical layout artifact '{path}' is incomplete.");
        return artifact;
    }

    private static ProviderId ParseProvider(string value) =>
        Enum.TryParse<ProviderId>(value, true, out var provider) ? provider : ProviderId.Unknown;

    private static void WriteAtomic(string outputPath, HistoricalLayoutBundle bundle, bool overwrite)
    {
        var fullPath = Path.GetFullPath(outputPath);
        if (File.Exists(fullPath) && !overwrite)
            throw new IOException($"'{fullPath}' already exists. Pass --overwrite to replace it.");
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporaryPath = Path.Combine(Path.GetDirectoryName(fullPath)!, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = File.Create(temporaryPath))
            {
                Stream target = file;
                if (fullPath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
                    target = new GZipStream(file, CompressionLevel.SmallestSize, leaveOpen: false);
                using (target)
                    JsonSerializer.Serialize(target, bundle, JsonOptions);
            }
            File.Move(temporaryPath, fullPath, overwrite);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private sealed class HistoricalLayoutBundle
    {
        public int SchemaVersion { get; set; }
        public string Provider { get; set; } = string.Empty;
        public List<HistoricalDatabaseEpoch> Epochs { get; set; } = [];
    }

    private sealed class HistoricalLayoutArtifact
    {
        public int SchemaVersion { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string Release { get; set; } = string.Empty;
        public string SourceRevision { get; set; } = string.Empty;
        public bool CoversEarlierReleases { get; set; }
        public string I12Sha256 { get; set; } = string.Empty;
        public string EnhDbSha256 { get; set; } = string.Empty;
        public string PowerLayoutDigest { get; set; } = string.Empty;
        public string EnhancementLayoutDigest { get; set; } = string.Empty;
        public List<HistoricalArtifactEntry> Powers { get; set; } = [];
        public List<HistoricalArtifactEntry> Enhancements { get; set; } = [];
    }

    private sealed class HistoricalArtifactEntry
    {
        public int StaticIndex { get; set; }
        public string Uid { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
    }
}
