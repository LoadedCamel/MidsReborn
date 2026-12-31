using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Derives selectable origins from the provider's Omni SO/DO enhancement catalogs.
/// </summary>
internal static class ProviderOriginCompiler
{
    public static void Compile(StagedProviderGraph graph, ProviderId provider, List<BuildDiagnostic> diagnostics)
    {
        var catalogs = graph.Records
            .Where(record => record.Kind == RecordKind.Metadata &&
                             record.Key.StartsWith("metadata:enhancement-catalog.", StringComparison.OrdinalIgnoreCase))
            .Where(record => !string.IsNullOrWhiteSpace(String(record, "name")))
            .ToDictionary(record => String(record, "name"), record => record, StringComparer.OrdinalIgnoreCase);
        if (!catalogs.TryGetValue("SO", out var singleOriginCatalog) ||
            !catalogs.TryGetValue("DO", out var dualOriginCatalog))
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBORIGIN001",
                Message = "Omni did not export both SO and DO enhancement catalogs, so provider origins cannot be derived safely.",
                Provider = provider,
                PlayableReachable = true
            });
            return;
        }

        var origins = EnhancementNames(singleOriginCatalog)
            .Select(EnhancementFamily)
            .Where(family => !string.IsNullOrWhiteSpace(family))
            .Select(family => family.Split('_', 2)[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(origin => origin, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var dualFamilies = EnhancementNames(dualOriginCatalog)
            .Select(EnhancementFamily)
            .Where(family => !string.IsNullOrWhiteSpace(family))
            .Select(family => FindDualFamily(family, origins))
            .Where(family => !string.IsNullOrWhiteSpace(family))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(family => family, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var origin in origins)
        {
            var matchingDualFamilies = dualFamilies
                .Where(family => family.Split('_').Contains(origin, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            if (matchingDualFamilies.Length == 0)
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBORIGIN002",
                    Message = $"Origin '{origin}' has no matching family in Omni's DO enhancement catalog.",
                    Provider = provider,
                    RecordKey = new DataKey("origin", origin).Value,
                    SourcePath = dualOriginCatalog.SourcePath,
                    PlayableReachable = true
                });
                continue;
            }

            graph.AddRecord(new PackageRecord
            {
                Key = new DataKey("origin", origin).Value,
                Kind = RecordKind.Origin,
                InternalName = origin,
                DisplayName = origin,
                SourcePath = singleOriginCatalog.SourcePath,
                SourceHash = singleOriginCatalog.SourceHash,
                Visibility = RecordVisibility.Selectable,
                Reachable = true,
                Properties =
                [
                    new DataProperty { Name = "name", Value = DataValue.From(origin) },
                    new DataProperty { Name = "single_grade", Value = DataValue.From(origin) },
                    // The legacy runtime accepts one icon family. Keep every compatible
                    // exported DO family as data so the reduced view loses no semantics.
                    new DataProperty { Name = "dual_grade", Value = DataValue.From(matchingDualFamilies[0]) },
                    new DataProperty
                    {
                        Name = "dual_grade_families",
                        Value = DataValue.FromList(matchingDualFamilies.Select(DataValue.From))
                    },
                    new DataProperty { Name = "derived_from", Value = DataValue.From("Omni SO/DO enhancement catalogs") }
                ]
            });
        }
    }

    private static IEnumerable<string> EnhancementNames(PackageRecord catalog)
    {
        if (!catalog.TryGetProperty("enhancement_names", out var value) || value.Kind != DataValueKind.List)
            return [];
        return value.Items
            .Where(item => item.Kind == DataValueKind.String)
            .Select(item => item.StringValue)
            .Where(name => !string.IsNullOrWhiteSpace(name));
    }

    private static string EnhancementFamily(string fullName)
    {
        var parts = fullName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? parts[1] : string.Empty;
    }

    private static string FindDualFamily(string enhancementFamily, IReadOnlyList<string> origins)
    {
        foreach (var first in origins)
        foreach (var second in origins)
        {
            if (first.Equals(second, StringComparison.OrdinalIgnoreCase)) continue;
            if (enhancementFamily.StartsWith($"{first}_{second}_", StringComparison.OrdinalIgnoreCase))
                return $"{first}_{second}";
        }
        return string.Empty;
    }

    private static string String(PackageRecord record, string propertyName) =>
        record.TryGetProperty(propertyName, out var value) && value.Kind == DataValueKind.String
            ? value.StringValue
            : string.Empty;
}
