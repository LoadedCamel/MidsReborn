using System.Text;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public static class BuildReportWriter
{
    public static async Task WriteAsync(BuildResult result, string path, CancellationToken cancellationToken = default)
    {
        var text = Create(result);
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
    }

    public static string Create(BuildResult result)
    {
        var c = result.Counters;
        var builder = new StringBuilder();
        builder.AppendLine($"# {result.Provider} database build");
        builder.AppendLine();
        builder.AppendLine($"- Run: `{result.RunId}`");
        builder.AppendLine($"- Result: {(result.Succeeded ? "Succeeded" : result.Cancelled ? "Cancelled" : "Failed")}");
        builder.AppendLine($"- Output: `{result.OutputPath}`");
        builder.AppendLine($"- Duration: {result.Duration}");
        builder.AppendLine($"- Database version: `{result.DatabaseOutput.PackageVersion}`");
        builder.AppendLine($"- Database date: `{result.DatabaseOutput.DatabaseDate}`");
        builder.AppendLine($"- Provider content: Issue {result.DatabaseOutput.Issue}, {result.DatabaseOutput.ContentUnit} {result.DatabaseOutput.ContentUnitNumber}");
        builder.AppendLine($"- Omni source revision: `{result.DatabaseOutput.SourceRevision}`");
        builder.AppendLine($"- Input digest: `{result.InputDigest}`");
        if (result.Package is not null)
        {
            builder.AppendLine($"- SHA-256: `{result.Package.Sha256}`");
            builder.AppendLine($"- Size: {result.Package.Length:N0} bytes");
        }

        builder.AppendLine();
        builder.AppendLine("## Counts");
        builder.AppendLine();
        builder.AppendLine("| Metric | Count |");
        builder.AppendLine("|---|---:|");
        foreach (var pair in new (string Name, int Value)[]
                 {
                     ("Files discovered", c.FilesDiscovered), ("Files read", c.FilesRead),
                     ("Imported records", c.Imported), ("Equivalent source duplicates", c.EquivalentDuplicates),
                     ("Conflicting source duplicates", c.ConflictingDuplicates), ("Added since previous package", c.Added),
                     ("Changed since previous package", c.Changed), ("Unchanged", c.Unchanged),
                     ("Removed", c.Removed), ("Planner-scope records", c.Retained),
                     ("Pruned", c.Pruned), ("Player powers", c.PlayerPowers),
                     ("Hidden dependencies", c.HiddenDependencies), ("Pet entities", c.PetEntities),
                     ("Gameplay records added by build translations (must be zero)", c.CompatibilityOnlyRecords),
                     ("Character-build translation rows", c.LegacyMappings), ("Translations with current targets", c.ResolvedLegacyMappings),
                     ("Retired build references", c.IntentionallyUnmappedLegacyMappings),
                     ("Database-only/history rows (not applicable)", c.NotApplicableLegacyMappings),
                     ("Actionable unresolved build translations", c.UnresolvedLegacyMappings), ("Errors", c.Errors),
                     ("Warnings", c.Warnings), ("Waivers", c.Waivers)
                 })
        {
            builder.AppendLine($"| {pair.Name} | {pair.Value:N0} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Release-readiness areas");
        builder.AppendLine();
        AppendGate("Playable data", result.ReleaseReadiness.PlayableData);
        AppendGate("Source quality", result.ReleaseReadiness.SourceQuality);
        AppendGate("Old-build translations", result.ReleaseReadiness.LegacyCompatibility);
        AppendGate("Catalog coverage", result.ReleaseReadiness.CatalogCoverage);
        AppendGate("Package/runtime validation", result.ReleaseReadiness.PackageRuntimeValidation);

        builder.AppendLine();
        builder.AppendLine("## Diagnostics");
        builder.AppendLine();
        foreach (var diagnostic in result.Diagnostics.OrderByDescending(d => d.Severity).ThenBy(d => d.Code).ThenBy(d => d.RecordKey))
        {
            var waiver = diagnostic.Waived ? $" — waived: {diagnostic.WaiverReason}" : string.Empty;
            builder.AppendLine($"- **{diagnostic.Severity} {diagnostic.Code}** `{diagnostic.RecordKey}` ({diagnostic.Impact}): {diagnostic.Message}{waiver}");
        }

        builder.AppendLine();
        builder.AppendLine("## Provider catalog coverage");
        builder.AppendLine();
        builder.AppendLine($"- Reviewed/discovered records accounted for: {result.CatalogCoverageRows.Count:N0} across {result.CatalogCoverageGroups.Count:N0} group(s).");
        foreach (var group in result.CatalogCoverageRows.GroupBy(row => row.State).OrderBy(group => group.Key))
            builder.AppendLine($"- {group.Key}: {group.Count():N0}");

        builder.AppendLine();
        builder.AppendLine("## Character-build translations");
        builder.AppendLine();
        foreach (var group in result.LegacyCompatibility.GroupBy(row => new { row.Status, row.ResolutionMethod }).OrderBy(group => group.Key.Status).ThenBy(group => group.Key.ResolutionMethod))
            builder.AppendLine($"- {group.Key.Status} / {group.Key.ResolutionMethod}: {group.Count():N0}");

        builder.AppendLine();
        builder.AppendLine("## Rule audit");
        builder.AppendLine();
        if (result.RuleAudits.Count == 0)
        {
            builder.AppendLine("No authored provider rules were declared for this build.");
        }
        else
        {
            builder.AppendLine("| Kind | Status | Rule | Target | Records | Source hash |");
            builder.AppendLine("|---|---|---|---|---:|---|");
            foreach (var audit in result.RuleAudits.OrderBy(audit => audit.Kind).ThenBy(audit => audit.RuleId, StringComparer.OrdinalIgnoreCase))
            {
                var hash = string.IsNullOrWhiteSpace(audit.ExpectedSourceHash) ? "n/a" : $"`{audit.ExpectedSourceHash}`";
                builder.AppendLine($"| {audit.Kind} | {audit.Status} | `{audit.RuleId}` | `{audit.TargetKey}` | {audit.AffectedRecordCount ?? audit.RecordsChanged.Count:N0} | {hash} |");
                builder.AppendLine($"<!-- {audit.Reason.Replace("--", "- -", StringComparison.Ordinal)} -->");
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Record differences");
        builder.AppendLine();
        foreach (var group in result.Differences.GroupBy(d => d.Difference).OrderBy(g => g.Key))
            builder.AppendLine($"- {group.Key}: {group.Count():N0}");

        return builder.ToString();

        void AppendGate(string name, ReleaseReadinessGate gate) =>
            builder.AppendLine($"- {name}: {gate.Status} ({gate.Findings:N0} finding(s)) — {gate.Message}");
    }
}
