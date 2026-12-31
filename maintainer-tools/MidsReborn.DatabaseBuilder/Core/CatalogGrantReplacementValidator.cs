using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Verifies a reviewed player-facing replacement for a one-time provider grant
/// token. Both source records are pinned, and the old token must revoke itself
/// and grant exactly the selected current power. This prevents a catalog edit
/// from silently turning a hidden Inherent helper into a build choice again.
/// </summary>
internal static class CatalogGrantReplacementValidator
{
    internal static void Validate(
        StagedProviderGraph graph,
        ProviderCatalog catalog,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        foreach (var entry in catalog.Entries.Where(entry =>
                     !string.IsNullOrWhiteSpace(entry.ExpectedHistoricalSourceHash)))
        {
            if (graph.TryGet(entry.HistoricalTargetKey, out var historical) &&
                graph.TryGet(entry.TargetKey, out var current) &&
                historical.Kind == RecordKind.Power && current.Kind == RecordKind.Power &&
                historical.SourceHash.Equals(entry.ExpectedHistoricalSourceHash, StringComparison.OrdinalIgnoreCase) &&
                current.SourceHash.Equals(entry.ExpectedSourceHash, StringComparison.OrdinalIgnoreCase) &&
                IsExactGrantToken(historical, entry.TargetKey) &&
                IsPlayerFacingPower(current))
                continue;

            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBCATALOGGRANT001",
                Title = "Reviewed grant replacement changed",
                GroupKey = "catalog:stale-grant-replacement",
                Provider = provider,
                RecordKey = entry.TargetKey,
                SourcePath = catalog.SourcePath,
                Message = $"Catalog entry '{entry.Id}' must map exact one-time grant token '{entry.HistoricalTargetKey}' to player-facing power '{entry.TargetKey}' with both reviewed source hashes and grant shape unchanged.",
                SuggestedResolution = "Review both current Omni power records and the grant target before updating the catalog hashes or identities."
            });
        }
    }

    internal static bool IsExactGrantToken(PackageRecord historical, string currentKey)
    {
        if (!IsString(historical, "type", "Auto") ||
            !IsString(historical, "requires", "0") ||
            !IsString(historical, "show_in_inventory", "Never") ||
            !IsEmptyList(historical, "activation_effects") ||
            !IsEmptyList(historical, "redirect") ||
            !historical.TryGetProperty("effects", out var effects) ||
            effects.Kind != DataValueKind.List || effects.Items.Count != 1)
            return false;

        var group = effects.Items[0];
        if (group.Kind != DataValueKind.Object ||
            group.FindObjectProperty("child_effects") is { Kind: DataValueKind.List } children && children.Items.Count != 0 ||
            group.FindObjectProperty("templates") is not { Kind: DataValueKind.List } templates ||
            templates.Items.Count != 2)
            return false;

        return templates.Items.Count(template => MatchesPowerLink(template, "Revoke_Power", historical.Key)) == 1 &&
               templates.Items.Count(template => MatchesPowerLink(template, "Grant_Power", currentKey)) == 1;
    }

    private static bool IsPlayerFacingPower(PackageRecord current) =>
        IsString(current, "show_in_inventory", "Show") &&
        IsString(current, "requires", "") &&
        (IsString(current, "type", "Toggle") || IsString(current, "type", "Click")) &&
        current.TryGetProperty("effects", out var effects) &&
        effects.Kind == DataValueKind.List && effects.Items.Count > 0;

    private static bool MatchesPowerLink(DataValue template, string attribute, string targetKey)
    {
        if (template.Kind != DataValueKind.Object ||
            template.FindObjectProperty("attribs") is not { Kind: DataValueKind.List } attributes ||
            attributes.Items.Count != 1 ||
            !attributes.Items[0].StringOrEmpty().Equals(attribute, StringComparison.OrdinalIgnoreCase) ||
            template.FindObjectProperty("params") is not { Kind: DataValueKind.Object } parameters ||
            !string.Equals(parameters.FindObjectProperty("type")?.StringOrEmpty(), "Power", StringComparison.OrdinalIgnoreCase) ||
            parameters.FindObjectProperty("power_names") is not { Kind: DataValueKind.List } names ||
            names.Items.Count != 1)
            return false;

        var sourceName = names.Items[0].StringOrEmpty();
        return DataKeyComparer.Instance.Equals(new DataKey("power", sourceName).Value, targetKey);
    }

    private static bool IsString(PackageRecord record, string property, string expected) =>
        record.TryGetProperty(property, out var value) &&
        value.StringOrEmpty().Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static bool IsEmptyList(PackageRecord record, string property) =>
        !record.TryGetProperty(property, out var value) ||
        value.Kind == DataValueKind.Null ||
        value.Kind == DataValueKind.List && value.Items.Count == 0;
}
