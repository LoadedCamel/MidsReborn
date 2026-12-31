namespace MidsReborn.Data;

public enum HistoricalIndexResolutionStatus
{
    NotFound = 0,
    Resolved = 1,
    Ambiguous = 2
}

public sealed record HistoricalIndexResolution(
    HistoricalIndexResolutionStatus Status,
    HistoricalIndexIdentity? Identity,
    IReadOnlyList<HistoricalIndexIdentity> Candidates,
    IReadOnlyList<string> MatchingEpochIds,
    string Explanation)
{
    public static HistoricalIndexResolution NotFound(string explanation) =>
        new(HistoricalIndexResolutionStatus.NotFound, null, [], [], explanation);
}

public static class HistoricalEpochSelector
{
    public static HistoricalIndexResolution Resolve(
        IReadOnlyList<HistoricalDatabaseEpoch> epochs,
        LegacyRecordKind kind,
        int staticIndex,
        string? legacyTag)
    {
        if (kind is not (LegacyRecordKind.Power or LegacyRecordKind.Enhancement))
            return HistoricalIndexResolution.NotFound($"Historical static indexes are not supported for {kind} records.");
        if (staticIndex < 0 || epochs.Count == 0)
            return HistoricalIndexResolution.NotFound("No historical index layouts are available.");

        var selected = SelectEpochs(epochs, legacyTag);
        if (selected.Count == 0)
            return HistoricalIndexResolution.NotFound($"No historical layout applies to build version '{legacyTag}'.");

        var identities = selected
            .SelectMany(epoch => kind == LegacyRecordKind.Power ? epoch.Powers : epoch.Enhancements)
            .Where(entry => entry.StaticIndex == staticIndex && !string.IsNullOrWhiteSpace(entry.LegacyUid))
            .GroupBy(entry => entry.LegacyUid, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(entry => entry.LegacyUid, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var epochIds = selected.Select(epoch => epoch.EpochId).ToArray();

        if (identities.Length == 0)
        {
            return new HistoricalIndexResolution(
                HistoricalIndexResolutionStatus.NotFound,
                null,
                [],
                epochIds,
                $"Static index {staticIndex} is absent from the historical layout(s) applicable to '{legacyTag}'.");
        }

        if (identities.Length == 1)
        {
            return new HistoricalIndexResolution(
                HistoricalIndexResolutionStatus.Resolved,
                identities[0],
                identities,
                epochIds,
                $"Static index {staticIndex} consistently identifies '{identities[0].LegacyUid}' for '{legacyTag}'.");
        }

        return new HistoricalIndexResolution(
            HistoricalIndexResolutionStatus.Ambiguous,
            null,
            identities,
            epochIds,
            $"Static index {staticIndex} identifies more than one historical record for '{legacyTag}': " +
            string.Join(", ", identities.Select(entry => entry.LegacyUid)));
    }

    public static IReadOnlyList<HistoricalDatabaseEpoch> SelectEpochs(
        IReadOnlyList<HistoricalDatabaseEpoch> epochs,
        string? legacyTag)
    {
        var ordered = epochs
            .OrderBy(epoch => epoch.SortVersion, HistoricalVersionStringComparer.Instance)
            .ThenBy(epoch => epoch.EpochId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (ordered.Length == 0)
            return [];

        if (!HistoricalVersion.TryParse(legacyTag, out var requested))
            return ordered;

        var normalized = HistoricalVersion.Normalize(legacyTag!);
        var exact = ordered
            .Where(epoch => epoch.BuildVersions.Any(version =>
                StringComparer.OrdinalIgnoreCase.Equals(HistoricalVersion.Normalize(version), normalized)))
            .ToArray();
        if (exact.Length > 0)
            return exact;

        var parsed = ordered
            .Select(epoch => new
            {
                Epoch = epoch,
                Parsed = HistoricalVersion.TryParse(epoch.SortVersion, out var version),
                Version = version
            })
            .Where(item => item.Parsed)
            .ToArray();
        if (parsed.Length == 0)
            return ordered;

        var earlierBaselines = parsed
            .Where(item => item.Epoch.CoversEarlierVersions && requested < item.Version)
            .Select(item => item.Epoch)
            .ToArray();
        if (earlierBaselines.Length > 0)
            return earlierBaselines;

        var applicableVersion = parsed
            .Where(item => item.Version <= requested)
            .Select(item => item.Version)
            .DefaultIfEmpty(parsed.Min(item => item.Version))
            .Max();
        return parsed
            .Where(item => item.Version == applicableVersion)
            .Select(item => item.Epoch)
            .ToArray();
    }
}
