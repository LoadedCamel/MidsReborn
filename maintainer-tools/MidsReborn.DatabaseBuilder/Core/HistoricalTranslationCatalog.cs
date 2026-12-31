using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

// The full MHD-derived inventory stays in the Builder process. Only reviewed
// scoped decisions are compiled into a provider package.
internal static class HistoricalTranslationCatalog
{
    private const string ResourceRoot = "MidsReborn.DatabaseBuilder.Core.Inputs.Historical.";
    private const string SavedBuildResourceHash = "199d400e25cfecca6960f9e1e81ec77fd91918e1478d975d2d6f76a315fd4d0f";
    private static readonly Lazy<IReadOnlyList<HistoricalTranslationSource>> Sources = new(ReadSources);

    internal static IReadOnlyList<HistoricalTranslationSource> GetSources(ProviderId provider) =>
        Sources.Value.Where(source => source.Provider == provider).ToArray();

    internal static HistoricalTranslationSource RequireSource(ProviderId provider, string sourceId, string sourceHash)
    {
        var source = GetSources(provider).SingleOrDefault(item => item.Id.Equals(sourceId, StringComparison.OrdinalIgnoreCase));
        if (source is null || !source.Hash.Equals(sourceHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Historical source '{sourceId}' is missing or its MHD evidence hash changed.");
        return source;
    }

    internal static IReadOnlyList<HistoricalTranslationSource> GetUnchangedRange(
        ProviderId provider, string anchorSourceId, string kind, int staticIndex, string uid, string displayName)
    {
        return FindUnchangedRange(GetSources(provider), ReadIdentities(provider), anchorSourceId, kind, staticIndex, uid, displayName);
    }

    internal static IReadOnlyList<HistoricalTranslationSource> FindUnchangedRange(
        IEnumerable<HistoricalTranslationSource> sources, IEnumerable<HistoricalTranslationIdentity> observations,
        string anchorSourceId, string kind, int staticIndex, string uid, string displayName)
    {
        var ordered = sources.OrderBy(source => source.ApplicationVersion, HistoricalVersionStringComparer.Instance)
            .ThenBy(source => source.DatabaseVersion, StringComparer.OrdinalIgnoreCase)
            .ThenBy(source => source.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        var anchorPosition = Array.FindIndex(ordered, source => source.Id.Equals(anchorSourceId, StringComparison.OrdinalIgnoreCase));
        if (anchorPosition < 0) throw new InvalidDataException($"Historical source '{anchorSourceId}' is missing.");
        var identities = observations
            .Where(item => item.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) && item.StaticIndex == staticIndex)
            .GroupBy(item => item.Source.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
        bool Matches(HistoricalTranslationSource source) => source.PairingProven &&
            identities.TryGetValue(source.Id, out var rows) && rows.Length == 1 &&
            rows[0].Uid.Equals(uid, StringComparison.OrdinalIgnoreCase) &&
            rows[0].DisplayName.Equals(displayName, StringComparison.OrdinalIgnoreCase);
        if (!Matches(ordered[anchorPosition]))
            return [ordered[anchorPosition]]; // Exact unproven source, never an inferred range.
        var start = anchorPosition;
        var end = anchorPosition;
        while (start > 0 && Matches(ordered[start - 1])) start--;
        while (end + 1 < ordered.Length && Matches(ordered[end + 1])) end++;
        return ordered[start..(end + 1)];
    }

    internal static IEnumerable<HistoricalTranslationIdentity> ReadIdentities(ProviderId provider)
    {
        using var resource = Open("identities.csv.gz");
        using var gzip = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        if (reader.ReadLine() != "Mids Version,Database,Type,Database Version,Static Index,Full Name,Display Name")
            throw new InvalidDataException("The committed historical identity inventory has an unknown header.");
        var sourceLookup = GetSources(provider).GroupBy(source =>
                $"{source.ApplicationVersion}|{source.DatabaseVersion}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var fields = ParseCsv(line);
            if (fields.Length != 7 || !fields[1].Equals(provider.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(fields[4], out var index) || index < 0) continue;
            if (!sourceLookup.TryGetValue($"{fields[0]}|{fields[3]}", out var observations)) continue;
            foreach (var source in observations)
                yield return new HistoricalTranslationIdentity(source, fields[2], index, fields[5], fields[6]);
        }
        if (provider == ProviderId.Homecoming)
        {
            var embedded = EmbeddedHistoricalIndexLayoutSource.Load(provider);
            var baseline = embedded.Single(epoch => epoch.CoversEarlierVersions);
            var baselineSource = GetSources(provider).Single(source => source.SourceKind == "earlier_build_baseline");
            foreach (var identity in baseline.Powers)
                yield return new HistoricalTranslationIdentity(baselineSource, "Power", identity.StaticIndex, identity.LegacyUid, identity.DisplayName);
            foreach (var identity in baseline.Enhancements)
                yield return new HistoricalTranslationIdentity(baselineSource, "Enhancement", identity.StaticIndex, identity.LegacyUid, identity.DisplayName);
            var release2607 = embedded.Single(epoch => epoch.BuildVersions.Contains("2.6.0.7"));
            var source2607 = GetSources(provider).Single(source => source.SourceKind == "tagged_2607");
            foreach (var identity in release2607.Powers)
                yield return new HistoricalTranslationIdentity(source2607, "Power", identity.StaticIndex, identity.LegacyUid, identity.DisplayName);
            foreach (var identity in release2607.Enhancements)
                yield return new HistoricalTranslationIdentity(source2607, "Enhancement", identity.StaticIndex, identity.LegacyUid, identity.DisplayName);
            using var artifact = Open("Homecoming.index-layout-2603.json.gz");
            using var compressed = new GZipStream(artifact, CompressionMode.Decompress);
            using var document = JsonDocument.Parse(compressed);
            var root = document.RootElement;
            var backupSource = GetSources(provider).Single(source => source.SourceKind == "distinct_backup");
            foreach (var (kind, property) in new[] { ("Power", "powers"), ("Enhancement", "enhancements") })
                foreach (var identity in root.GetProperty(property).EnumerateArray())
                    yield return new HistoricalTranslationIdentity(backupSource, kind,
                        identity.GetProperty("staticIndex").GetInt32(),
                        identity.GetProperty("uid").GetString() ?? string.Empty,
                        identity.GetProperty("displayName").GetString() ?? string.Empty);
            // The supplied 3.7.5.21 MBD identifies database 2024.8.865. Its exact
            // I12/EnhDB pair survives at Git commit 89249ad4f, outside the release inventory.
            using var savedBuildArtifact = OpenSavedBuildEvidence();
            using var savedBuildCompressed = new GZipStream(savedBuildArtifact, CompressionMode.Decompress);
            using var savedBuildDocument = JsonDocument.Parse(savedBuildCompressed);
            var savedBuildSource = GetSources(provider).Single(source => source.SourceKind == "saved_build_proven");
            foreach (var (kind, property) in new[] { ("Power", "powers"), ("Enhancement", "enhancements") })
                foreach (var identity in savedBuildDocument.RootElement.GetProperty(property).EnumerateArray())
                    yield return new HistoricalTranslationIdentity(savedBuildSource, kind,
                        identity.GetProperty("staticIndex").GetInt32(),
                        identity.GetProperty("uid").GetString() ?? string.Empty,
                        identity.GetProperty("displayName").GetString() ?? string.Empty);
        }
    }

    internal static string HashEvidence(string powerHash, string enhancementHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{powerHash.ToLowerInvariant()}\n{enhancementHash.ToLowerInvariant()}"))).ToLowerInvariant();

    private static IReadOnlyList<HistoricalTranslationSource> ReadSources()
    {
        using var resource = Open("release-sources.csv");
        using var reader = new StreamReader(resource, Encoding.UTF8);
        if (reader.ReadLine() != "release,source_revision,provider,database_version,source_kind,power_count,enhancement_count,i12_sha256,enhdb_sha256,power_layout_digest,enhancement_layout_digest")
            throw new InvalidDataException("The committed historical source inventory has an unknown header.");
        var result = new List<HistoricalTranslationSource>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var fields = ParseCsv(line);
            if (fields.Length != 11 || !Enum.TryParse<ProviderId>(fields[2], true, out var provider) || provider == ProviderId.Unknown)
                continue;
            var hash = HashEvidence(fields[7], fields[8]);
            var id = $"{fields[2].ToLowerInvariant()}:{fields[0]}:{fields[3]}:{hash[..16]}";
            result.Add(new HistoricalTranslationSource(id, provider, fields[0], fields[1], fields[3],
                fields[4], fields[7], fields[8], hash,
                !fields[4].Contains("unconfirmed", StringComparison.OrdinalIgnoreCase)));
        }
        var baseline = EmbeddedHistoricalIndexLayoutSource.Load(ProviderId.Homecoming).Single(epoch => epoch.CoversEarlierVersions);
        var baselineEvidence = baseline.Evidence.Single();
        var baselineHash = HashEvidence(baselineEvidence.I12Sha256, baselineEvidence.EnhDbSha256);
        result.Add(new HistoricalTranslationSource($"homecoming:1.9.2.0:unrecorded:{baselineHash[..16]}",
            ProviderId.Homecoming, "1.9.2.0", baselineEvidence.SourceRevision, "unrecorded",
            "earlier_build_baseline", baselineEvidence.I12Sha256, baselineEvidence.EnhDbSha256, baselineHash, false));
        var release2607 = EmbeddedHistoricalIndexLayoutSource.Load(ProviderId.Homecoming)
            .Single(epoch => epoch.BuildVersions.Contains("2.6.0.7"));
        var evidence2607 = release2607.Evidence.Single(item => item.BuildVersion == "2.6.0.7");
        var hash2607 = HashEvidence(evidence2607.I12Sha256, evidence2607.EnhDbSha256);
        result.Add(new HistoricalTranslationSource($"homecoming:2.6.0.7:19.1021:{hash2607[..16]}",
            ProviderId.Homecoming, "2.6.0.7", evidence2607.SourceRevision, "19.1021", "tagged_2607",
            evidence2607.I12Sha256, evidence2607.EnhDbSha256, hash2607, true));
        using var backup = Open("Homecoming.index-layout-2603.json.gz");
        using var backupGzip = new GZipStream(backup, CompressionMode.Decompress);
        using var backupDoc = JsonDocument.Parse(backupGzip);
        var backupRoot = backupDoc.RootElement;
        var powerHash = backupRoot.GetProperty("i12Sha256").GetString() ?? string.Empty;
        var enhancementHash = backupRoot.GetProperty("enhDbSha256").GetString() ?? string.Empty;
        var backupHash = HashEvidence(powerHash, enhancementHash);
        result.Add(new HistoricalTranslationSource($"homecoming:2.6.0.3:25:{backupHash[..16]}",
            ProviderId.Homecoming, "2.6.0.3", "MRB2603-backup", "25", "distinct_backup",
            powerHash, enhancementHash, backupHash, true));
        using var savedBuild = OpenSavedBuildEvidence();
        using var savedBuildGzip = new GZipStream(savedBuild, CompressionMode.Decompress);
        using var savedBuildDoc = JsonDocument.Parse(savedBuildGzip);
        var savedBuildRoot = savedBuildDoc.RootElement;
        var savedPowerHash = savedBuildRoot.GetProperty("i12Sha256").GetString() ?? string.Empty;
        var savedEnhancementHash = savedBuildRoot.GetProperty("enhDbSha256").GetString() ?? string.Empty;
        var savedBuildHash = HashEvidence(savedPowerHash, savedEnhancementHash);
        result.Add(new HistoricalTranslationSource($"homecoming:3.7.5.21:2024.8.865:{savedBuildHash[..16]}",
            ProviderId.Homecoming, "3.7.5.21", "89249ad4f", "2024.8.865", "saved_build_proven",
            savedPowerHash, savedEnhancementHash, savedBuildHash, true));
        return result;
    }

    private static Stream Open(string resourceName) =>
        typeof(HistoricalTranslationCatalog).Assembly.GetManifestResourceStream(ResourceRoot + resourceName)
        ?? throw new InvalidDataException($"Builder historical resource '{resourceName}' is missing.");

    private static Stream OpenSavedBuildEvidence()
    {
        using var resource = Open("Homecoming.index-layout-2024-8-865.json.gz");
        using var content = new MemoryStream();
        resource.CopyTo(content);
        var bytes = content.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!hash.Equals(SavedBuildResourceHash, StringComparison.Ordinal))
            throw new InvalidDataException("The reviewed 2024.8.865 MHD identity evidence changed.");
        return new MemoryStream(bytes, writable: false);
    }

    // The inventory is RFC-4180-style CSV; display names may contain commas.
    private static string[] ParseCsv(string line)
    {
        var fields = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var character = line[i];
            if (character == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (character == ',' && !quoted) { fields.Add(value.ToString()); value.Clear(); }
            else value.Append(character);
        }
        fields.Add(value.ToString());
        return fields.ToArray();
    }
}

internal sealed record HistoricalTranslationSource(
    string Id, ProviderId Provider, string ApplicationVersion, string SourceRevision,
    string DatabaseVersion, string SourceKind, string PowerMhdHash, string EnhancementMhdHash,
    string Hash, bool PairingProven);

internal sealed record HistoricalTranslationIdentity(
    HistoricalTranslationSource Source, string Kind, int StaticIndex,
    string Uid, string DisplayName);
