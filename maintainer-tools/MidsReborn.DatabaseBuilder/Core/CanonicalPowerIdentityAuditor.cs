using MidsReborn.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Finds duplicate-looking source representations without ever merging them. The audit is
/// deliberately informational: exact provider evidence or a typed relationship must choose
/// the canonical record. Display names are evidence for review, never identity.
/// </summary>
internal static class CanonicalPowerIdentityAuditor
{
    private static readonly string[] ReviewedRoots = ["Inherent.", "Temporary_Powers.", "Prestige."];
    private static readonly HashSet<string> PresentationProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "name", "short_name", "full_name", "display_name", "display_fullname", "display_help", "display_short_help",
        "icon", "powerset", "source", "source_file", "source_path"
    };
    private static readonly JsonSerializerOptions SignatureJsonOptions = new()
    {
        MaxDepth = 1024,
        ReferenceHandler = ReferenceHandler.IgnoreCycles
    };

    public static void Audit(
        StagedProviderGraph graph,
        ProviderCatalog catalog,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var projectedKeys = graph.Projections.Select(projection => projection.PowerKey).ToHashSet(DataKeyComparer.Instance);
        var powers = graph.Records
            .Where(record => record.Kind == RecordKind.Power && IsReviewedRepresentation(record.Key))
            .Where(record => !string.IsNullOrWhiteSpace(record.DisplayName))
            .GroupBy(record => new CanonicalCandidateKey(
                NormalizeDisplayName(record.DisplayName), MechanicsSignature(record)))
            .Where(group => group.Key.DisplayName.Length > 0 &&
                            group.Any(record => projectedKeys.Contains(record.Key)) &&
                            group.Select(RepresentationRoot).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .OrderBy(group => group.Key.DisplayName, StringComparer.OrdinalIgnoreCase);

        foreach (var group in powers)
        {
            var records = group.OrderBy(record => record.Key, DataKeyComparer.Instance).ToArray();
            if (HasReviewedResolution(records, catalog, graph)) continue;
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Information,
                Code = "MRBCANON001",
                Title = "Duplicate-looking power representations need canonical identity review",
                Provider = provider,
                RecordKey = records[0].Key,
                SourcePath = records[0].SourcePath,
                Message = $"'{records[0].DisplayName}' exists in multiple Inherent, Temporary, or Prestige representations: " +
                          string.Join(", ", records.Select(record => record.Key)) +
                          ". They were not merged. Choose an exact provider-usable canonical record and use projections when one power must appear in multiple planner locations.",
                Impact = DiagnosticImpactKind.OutsideRetainedScope,
                PlayableReachable = false,
                SuggestedResolution = "Compare exact mechanics, provider acquisition evidence, and master picker placement; add a typed projection or exact provider alias only when verified."
            });
        }
    }

    private static bool IsReviewedRepresentation(string key)
    {
        if (!DataKey.TryParse(key, out var parsed) || !parsed.Kind.Equals("power", StringComparison.OrdinalIgnoreCase)) return false;
        return ReviewedRoots.Any(root => parsed.Identity.StartsWith(root, StringComparison.OrdinalIgnoreCase));
    }

    private static string RepresentationRoot(PackageRecord record)
    {
        var identity = DataKey.Parse(record.Key).Identity;
        return ReviewedRoots.First(root => identity.StartsWith(root, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasReviewedResolution(
        IReadOnlyCollection<PackageRecord> records,
        ProviderCatalog catalog,
        StagedProviderGraph graph)
    {
        var keys = records.Select(record => record.Key).ToHashSet(DataKeyComparer.Instance);
        if (records.Count(record => catalog.TryGetEntry(record.Key, out var entry) &&
                                    entry.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly) == 1)
            return true;
        if (records.Any(record => catalog.FindFamily(PowerContentClassifier.OwningPowerset(record)) is not null))
            return true;
        if (graph.Aliases.Any(alias => keys.Contains(alias.SourceKey) && keys.Contains(alias.TargetKey))) return true;
        return graph.Projections.GroupBy(projection => projection.PowerKey, DataKeyComparer.Instance)
            .Any(group => keys.Contains(group.Key) && group.Count() > 1);
    }

    private static string NormalizeDisplayName(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static string MechanicsSignature(PackageRecord record)
    {
        var mechanics = new
        {
            properties = record.Properties
                .Where(property => !PresentationProperties.Contains(property.Name))
                .OrderBy(property => property.Name, StringComparer.Ordinal)
                .ToArray(),
            requirements = record.Requirements.OrderBy(condition => condition.Context, StringComparer.Ordinal)
                .ThenBy(condition => condition.RawExpression, StringComparer.Ordinal).ToArray(),
            conditions = record.Conditions.OrderBy(condition => condition.Context, StringComparer.Ordinal)
                .ThenBy(condition => condition.RawExpression, StringComparer.Ordinal).ToArray()
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(mechanics, SignatureJsonOptions))));
    }

    private sealed record CanonicalCandidateKey(string DisplayName, string MechanicsSignature);
}
