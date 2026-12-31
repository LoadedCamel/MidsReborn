using System.IO.Compression;
using System.Text.Json;

namespace MidsReborn.Data;

public sealed record HistoricalEpochBundleData(
    ProviderId Provider,
    IReadOnlyList<HistoricalDatabaseEpoch> Epochs);

public static class HistoricalEpochBundleCodec
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static HistoricalEpochBundleData DecodeGzip(ReadOnlySpan<byte> compressed)
    {
        if (compressed.IsEmpty)
            return new HistoricalEpochBundleData(ProviderId.Unknown, []);

        using var source = new MemoryStream(compressed.ToArray(), writable: false);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        var bundle = JsonSerializer.Deserialize<BundleDto>(gzip, JsonOptions)
                     ?? throw new InvalidDataException("The historical index-layout bundle is empty.");
        if (bundle.SchemaVersion != 1 ||
            !Enum.TryParse<ProviderId>(bundle.Provider, true, out var provider) ||
            provider == ProviderId.Unknown ||
            bundle.Epochs.Count == 0)
            throw new InvalidDataException("The historical index-layout bundle has an unsupported or incomplete schema.");

        foreach (var epoch in bundle.Epochs)
            epoch.Canonicalize();
        return new HistoricalEpochBundleData(provider, bundle.Epochs);
    }

    private sealed class BundleDto
    {
        public int SchemaVersion { get; set; }
        public string Provider { get; set; } = string.Empty;
        public List<HistoricalDatabaseEpoch> Epochs { get; set; } = [];
    }
}
