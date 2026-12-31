using System.Text.Json;
using System.Text.Json.Serialization;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public static class CatalogDiscoveryReportSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    public static CatalogDiscoveryReport Create(BuildResult result) => new()
    {
        SchemaVersion = 1,
        Provider = result.Provider,
        SourceRevision = result.SourceRevision,
        InputDigest = result.InputDigest,
        CatalogRevision = result.CatalogRevision,
        CatalogDigest = result.CatalogDigest,
        Summary = result.CatalogCoverage,
        Candidates = result.CatalogCoverageRows
            .Where(row => row.State == CatalogCoverageState.DiscoveredProviderCandidate)
            .OrderBy(row => row.Key, DataKeyComparer.Instance)
            .ToArray()
    };

    public static string Serialize(BuildResult result) => JsonSerializer.Serialize(Create(result), Options);

    internal static async Task WriteAsync(
        string path,
        ProviderId provider,
        string sourceRevision,
        string inputDigest,
        ProviderCatalog catalog,
        CatalogCoverageAnalysis coverage,
        CancellationToken cancellationToken)
    {
        var report = new CatalogDiscoveryReport
        {
            SchemaVersion = 1,
            Provider = provider,
            SourceRevision = sourceRevision,
            InputDigest = inputDigest,
            CatalogRevision = catalog.CatalogRevision,
            CatalogDigest = catalog.Digest,
            Summary = coverage.Summary,
            Candidates = coverage.Rows
                .Where(row => row.State == CatalogCoverageState.DiscoveredProviderCandidate)
                .OrderBy(row => row.Key, DataKeyComparer.Instance)
                .ToArray()
        };
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                await JsonSerializer.SerializeAsync(stream, report, Options, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

}

public sealed class CatalogDiscoveryReport
{
    public int SchemaVersion { get; init; }
    public ProviderId Provider { get; init; }
    public string SourceRevision { get; init; } = string.Empty;
    public string InputDigest { get; init; } = string.Empty;
    public int CatalogRevision { get; init; }
    public string CatalogDigest { get; init; } = string.Empty;
    public CatalogCoverageSummary Summary { get; init; } = new();
    public IReadOnlyList<CatalogCoverageRow> Candidates { get; init; } = [];
}
