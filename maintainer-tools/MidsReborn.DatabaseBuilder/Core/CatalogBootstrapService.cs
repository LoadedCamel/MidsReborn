using System.Text.Json;
using System.Text.Json.Serialization;
using MidsReborn.Data;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MidsReborn.DatabaseBuilder.Core;

public sealed class HistoricalPickerEntry
{
    public string LegacyIdentity { get; init; } = string.Empty;
    public string TargetKey { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public PlannerSurface Surface { get; init; }
    public CatalogAudience Audience { get; init; } = CatalogAudience.All;
    public int Order { get; init; }
}

public sealed class HistoricalPickerInventory
{
    public int SchemaVersion { get; init; } = 1;
    public ProviderId Provider { get; init; }
    public string SourcePath { get; init; } = string.Empty;
    public string SourceSha256 { get; init; } = string.Empty;
    public string SourceBranch { get; init; } = string.Empty;
    public string SourceRevision { get; init; } = string.Empty;
    public IReadOnlyList<HistoricalPickerEntry> Entries { get; init; } = [];
}

public sealed class CatalogBootstrapRequest
{
    public required ProviderId Provider { get; init; }
    public required HistoricalPickerInventory Inventory { get; init; }
    public required IReadOnlySet<string> CurrentPowerKeys { get; init; }
    public int CatalogRevision { get; init; } = 1;
}

public sealed class CatalogBootstrapResult
{
    public required string CatalogYaml { get; init; }
    public required string ParityLedgerJson { get; init; }
    public int Matched { get; init; }
    public int Unresolved { get; init; }
}

public static class CatalogBootstrapper
{
    public static CatalogBootstrapResult Create(CatalogBootstrapRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Provider == ProviderId.Unknown) throw new ArgumentException("A provider is required.", nameof(request));
        ValidateInventory(request.Inventory, request.Provider);

        var ids = new HashSet<string>(DataKeyComparer.Instance);
        var catalogEntries = new List<ProviderCatalogEntry>();
        var ledger = new List<CatalogBootstrapLedgerEntry>();
        foreach (var item in request.Inventory.Entries.OrderBy(item => item.LegacyIdentity, StringComparer.OrdinalIgnoreCase))
        {
            if (item.Surface == PlannerSurface.Unspecified)
                throw new InvalidDataException($"Historical picker entry '{item.LegacyIdentity}' has no planner surface.");
            var exact = DataKey.TryParse(item.TargetKey, out var key) && key.Kind.Equals("power", StringComparison.OrdinalIgnoreCase) &&
                        request.CurrentPowerKeys.Contains(key.Value);
            var id = CreateCatalogId(request.Provider, item, ids);
            if (exact)
            {
                catalogEntries.Add(new ProviderCatalogEntry
                {
                    Id = id,
                    TargetKey = key.Value,
                    Disposition = CatalogDisposition.Selectable,
                    Surface = item.Surface,
                    Audience = item.Audience,
                    DisplayGroup = item.Surface.ToString(),
                    Order = item.Order,
                    Reason = "Draft migration from historical Mids picker placement; provider acquisition evidence is still required.",
                    Evidence =
                    [
                        new CatalogEvidence
                        {
                            Kind = CatalogEvidenceKind.HistoricalMhd,
                            Reference = request.Inventory.SourcePath,
                            Revision = request.Inventory.SourceRevision,
                            Locator = item.LegacyIdentity,
                            Note = $"Historical picker evidence from branch '{request.Inventory.SourceBranch}' with SHA-256 '{request.Inventory.SourceSha256}'; this does not prove current provider acquisition."
                        }
                    ]
                });
            }
            ledger.Add(new CatalogBootstrapLedgerEntry
            {
                LegacyIdentity = item.LegacyIdentity,
                ProposedTargetKey = item.TargetKey,
                Surface = item.Surface,
                Order = item.Order,
                Status = exact ? "matched_exact" : "unresolved",
                Reason = exact ? "Exact current stable key exists." : "No exact current stable key; fuzzy matching is prohibited."
            });
        }

        var file = new ProviderCatalogFile
        {
            SchemaVersion = ProviderCatalog.CurrentSchemaVersion,
            Provider = request.Provider.ToString().ToLowerInvariant(),
            CatalogRevision = Math.Max(1, request.CatalogRevision),
            Review = new CatalogReview
            {
                Status = CatalogReviewStatus.Draft,
                ReviewedSourceRevision = request.Inventory.SourceRevision,
                Notes = "Bootstrapped from historical MHD picker evidence; acquisition review is incomplete."
            },
            Entries = catalogEntries,
            Families = []
        };
        var serializer = new SerializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithEnumNamingConvention(UnderscoredNamingConvention.Instance)
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
            .Build();
        var jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
        };
        return new CatalogBootstrapResult
        {
            CatalogYaml = serializer.Serialize(file),
            ParityLedgerJson = JsonSerializer.Serialize(ledger, jsonOptions),
            Matched = ledger.Count(item => item.Status == "matched_exact"),
            Unresolved = ledger.Count(item => item.Status == "unresolved")
        };
    }

    public static HistoricalPickerInventory LoadInventory(string path)
    {
        using var stream = File.OpenRead(path);
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
        };
        return JsonSerializer.Deserialize<HistoricalPickerInventory>(stream, options)
               ?? throw new InvalidDataException($"Historical picker inventory '{path}' is empty.");
    }

    public static async Task WriteAsync(
        CatalogBootstrapResult result,
        string catalogPath,
        string parityLedgerPath,
        bool overwrite,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!overwrite && (File.Exists(catalogPath) || File.Exists(parityLedgerPath)))
            throw new IOException("Bootstrap output already exists. Explicit overwrite approval is required.");
        await WriteAtomicAsync(catalogPath, result.CatalogYaml, cancellationToken).ConfigureAwait(false);
        await WriteAtomicAsync(parityLedgerPath, result.ParityLedgerJson, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteAtomicAsync(string path, string content, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, content, new System.Text.UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static string CreateCatalogId(ProviderId provider, HistoricalPickerEntry item, ISet<string> existing)
    {
        var leaf = DataKey.TryParse(item.TargetKey, out var target)
            ? target.Identity.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "entry"
            : item.LegacyIdentity;
        var slug = new string(leaf.ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray()).Trim('-');
        if (string.IsNullOrWhiteSpace(slug)) slug = "entry";
        var identity = $"{provider.ToString().ToLowerInvariant()}:{item.Surface.ToString().ToLowerInvariant()}:{slug}";
        var candidate = new DataKey("catalog", identity).Value;
        var suffix = 2;
        while (!existing.Add(candidate)) candidate = new DataKey("catalog", $"{identity}-{suffix++}").Value;
        return candidate;
    }

    private static void ValidateInventory(HistoricalPickerInventory inventory, ProviderId expectedProvider)
    {
        if (inventory.SchemaVersion != 1) throw new InvalidDataException($"Historical picker inventory schema {inventory.SchemaVersion} is unsupported.");
        if (inventory.Provider != expectedProvider) throw new InvalidDataException($"Historical picker inventory is for {inventory.Provider}, not {expectedProvider}.");
        if (string.IsNullOrWhiteSpace(inventory.SourcePath) || string.IsNullOrWhiteSpace(inventory.SourceBranch) ||
            string.IsNullOrWhiteSpace(inventory.SourceRevision) || inventory.SourceSha256.Length != 64 ||
            inventory.SourceSha256.Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidDataException("Historical picker inventory requires source path, SHA-256, branch, and revision provenance.");
        if (inventory.Entries.Count == 0) throw new InvalidDataException("Historical picker inventory has no entries.");
        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in inventory.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.LegacyIdentity) || !identities.Add(entry.LegacyIdentity))
                throw new InvalidDataException($"Historical picker inventory contains a blank or duplicate identity '{entry.LegacyIdentity}'.");
        }
    }

    private sealed class CatalogBootstrapLedgerEntry
    {
        public string LegacyIdentity { get; init; } = string.Empty;
        public string ProposedTargetKey { get; init; } = string.Empty;
        public PlannerSurface Surface { get; init; }
        public int Order { get; init; }
        public string Status { get; init; } = string.Empty;
        public string Reason { get; init; } = string.Empty;
    }
}


[Obsolete("Use CatalogBootstrapper.")]
public static class CatalogBootstrapService
{
    public static CatalogBootstrapResult Create(CatalogBootstrapRequest request) => CatalogBootstrapper.Create(request);

    public static Task WriteAsync(
        CatalogBootstrapResult result,
        string catalogPath,
        string parityLedgerPath,
        bool overwrite,
        CancellationToken cancellationToken = default) =>
        CatalogBootstrapper.WriteAsync(result, catalogPath, parityLedgerPath, overwrite, cancellationToken);
}
