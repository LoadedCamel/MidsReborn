using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class BuildTranslationIssueService
{
    private string _runId = string.Empty;
    private IReadOnlyList<BuildTranslationIssue> _issues = [];

    public bool HasRun(string runId) => _runId.Equals(runId, StringComparison.OrdinalIgnoreCase);

    public PagedResult<BuildTranslationIssue> Query(ProviderRunSnapshot run, ProviderPackage? package,
        string search, string kind, int offset, int limit)
    {
        if (!_runId.Equals(run.RunId, StringComparison.OrdinalIgnoreCase))
        {
            _issues = Detect(run.Provider, package ?? throw new InvalidOperationException("The provider package is required for issue detection."));
            _runId = run.RunId;
        }
        IEnumerable<BuildTranslationIssue> matches = _issues;
        if (!string.IsNullOrWhiteSpace(kind) && !kind.Equals("All", StringComparison.OrdinalIgnoreCase))
            matches = matches.Where(item => item.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search))
            matches = matches.Where(item =>
                (item.LegacyUid + " " + item.DisplayName + " " + item.CurrentDisplayName + " " +
                 item.SourceId + " " + item.Code + " " + item.StaticIndex).Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));
        var filtered = matches.ToArray();
        return new PagedResult<BuildTranslationIssue>
        {
            Offset = Math.Max(0, offset), Limit = Math.Clamp(limit, 1, 200),
            Total = filtered.Length,
            Rows = filtered.Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 200)).ToList()
        };
    }

    internal static IReadOnlyList<BuildTranslationIssue> Detect(ProviderId provider, ProviderPackage package)
        => DetectIdentities(HistoricalTranslationCatalog.ReadIdentities(provider), package);

    internal static IReadOnlyList<BuildTranslationIssue> DetectIdentities(
        IEnumerable<HistoricalTranslationIdentity> identities, ProviderPackage package)
    {
        var current = package.Records.Where(record => record.Kind is RecordKind.Power or RecordKind.Enhancement)
            .ToDictionary(record => record.Key, DataKeyComparer.Instance);
        var byName = package.Records.Where(record => record.Kind is RecordKind.Power or RecordKind.Enhancement)
            .GroupBy(record => $"{record.Kind}|{record.DisplayName}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Take(5).ToArray(), StringComparer.OrdinalIgnoreCase);
        var indexMeanings = new Dictionary<string, (string Uid, string Display)>(StringComparer.OrdinalIgnoreCase);
        var displayMeanings = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var firstDisplayIdentity = new Dictionary<string, HistoricalTranslationIdentity>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<BuildTranslationIssue>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reviewed = package.LegacyCompatibility.ScopedTranslations.Rules
            .SelectMany(rule => new[] { rule.SourceId }.Concat(rule.CoveredSources.Select(source => source.SourceId))
                .Select(sourceId => $"{sourceId}|{rule.Kind}|{rule.ReferenceType}|{rule.StaticIndex}|{rule.LegacyUid}|{rule.LegacyDisplayName}"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var old in identities)
        {
            if (old.Kind is not ("Power" or "Enhancement")) continue;
            var recordKind = old.Kind == "Power" ? RecordKind.Power : RecordKind.Enhancement;
            var oldKey = $"{old.Kind.ToLowerInvariant()}:{old.Uid}";
            current.TryGetValue(oldKey, out var sameUid);
            var meaning = $"{old.Kind}|{old.StaticIndex}";
            var indexConflict = indexMeanings.TryGetValue(meaning, out var earlier) &&
                (!earlier.Uid.Equals(old.Uid, StringComparison.OrdinalIgnoreCase) ||
                 !earlier.Display.Equals(old.DisplayName, StringComparison.OrdinalIgnoreCase));
            indexMeanings.TryAdd(meaning, (old.Uid, old.DisplayName));
            if (old.Kind == "Enhancement")
            {
                var displayKey = $"{old.Source.Id}|{old.DisplayName}";
                if (!displayMeanings.TryGetValue(displayKey, out var uids))
                    displayMeanings[displayKey] = uids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                uids.Add(old.Uid);
                firstDisplayIdentity.TryAdd(displayKey, old);
            }
            var changed = sameUid is not null && !sameUid.DisplayName.Equals(old.DisplayName, StringComparison.OrdinalIgnoreCase);
            if (!indexConflict && !changed && sameUid is not null) continue;
            var issueId = $"{old.Source.Id}|{old.Kind}|{old.StaticIndex}|{old.Uid}|{old.DisplayName}";
            if (!seen.Add(issueId)) continue;
            var code = sameUid is null ? "MissingTarget" : changed ? "ChangedMeaning" : "IndexConflict";
            var suggestions = new List<string>();
            if (sameUid is not null) suggestions.Add(sameUid.Key);
            if (byName.TryGetValue($"{recordKind}|{old.DisplayName}", out var sameNames))
                suggestions.AddRange(sameNames.Select(record => record.Key));
            rows.Add(new BuildTranslationIssue
            {
                Id = issueId, Code = code, Kind = old.Kind,
                SourceId = old.Source.Id, SourceHash = old.Source.Hash,
                ApplicationVersion = old.Source.ApplicationVersion,
                DatabaseVersion = old.Source.DatabaseVersion,
                SourceKind = old.Source.SourceKind,
                PairingProven = old.Source.PairingProven,
                PowerMhdHash = old.Source.PowerMhdHash,
                EnhancementMhdHash = old.Source.EnhancementMhdHash,
                StaticIndex = old.StaticIndex, LegacyUid = old.Uid,
                DisplayName = old.DisplayName,
                CurrentDataKey = sameUid?.Key ?? string.Empty,
                CurrentDisplayName = sameUid?.DisplayName ?? string.Empty,
                Suggestions = suggestions.Distinct(DataKeyComparer.Instance).Take(5).ToArray(),
                Reviewed = reviewed.Contains($"{old.Source.Id}|{old.Kind}|Index|{old.StaticIndex}|{old.Uid}|{old.DisplayName}") ||
                           reviewed.Contains($"{old.Source.Id}|{old.Kind}|Uid||{old.Uid}|{old.DisplayName}")
            });
        }
        // A display-only enhancement is unresolvable without additional saved
        // context when one source snapshot contains multiple matching UIDs.
        foreach (var (key, uids) in displayMeanings.Where(item => item.Value.Count > 1))
        {
            var split = key.IndexOf('|');
            var sourceId = key[..split];
            var display = key[(split + 1)..];
            foreach (var issue in rows.Where(item => item.Kind == "Enhancement" && item.SourceId == sourceId &&
                                                   item.DisplayName.Equals(display, StringComparison.OrdinalIgnoreCase)))
                issue.AmbiguousDisplay = true;
            if (rows.Any(item => item.Kind == "Enhancement" && item.SourceId == sourceId &&
                                 item.DisplayName.Equals(display, StringComparison.OrdinalIgnoreCase))) continue;
            var old = firstDisplayIdentity[key];
            rows.Add(new BuildTranslationIssue
            {
                Id = $"{old.Source.Id}|Enhancement|display|{old.DisplayName}",
                Code = "AmbiguousDisplay", Kind = "Enhancement", SourceId = old.Source.Id,
                SourceHash = old.Source.Hash, ApplicationVersion = old.Source.ApplicationVersion,
                DatabaseVersion = old.Source.DatabaseVersion, SourceKind = old.Source.SourceKind,
                PairingProven = old.Source.PairingProven, PowerMhdHash = old.Source.PowerMhdHash,
                EnhancementMhdHash = old.Source.EnhancementMhdHash, StaticIndex = old.StaticIndex,
                LegacyUid = old.Uid, DisplayName = old.DisplayName, AmbiguousDisplay = true
            });
        }
        return rows.OrderBy(item => item.SourceId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.StaticIndex).ToArray();
    }
}

internal sealed class BuildTranslationIssueQuery
{
    public string RunId { get; set; } = string.Empty;
    public string Search { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Limit { get; set; } = 100;
}

internal sealed class BuildTranslationSourceRangeQuery
{
    public string RunId { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public int StaticIndex { get; set; }
    public string LegacyUid { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
}

internal sealed class BuildTranslationIssue
{
    public string Id { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public string ApplicationVersion { get; init; } = string.Empty;
    public string DatabaseVersion { get; init; } = string.Empty;
    public string SourceKind { get; init; } = string.Empty;
    public bool PairingProven { get; init; }
    public string PowerMhdHash { get; init; } = string.Empty;
    public string EnhancementMhdHash { get; init; } = string.Empty;
    public int StaticIndex { get; init; }
    public string LegacyUid { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string CurrentDataKey { get; init; } = string.Empty;
    public string CurrentDisplayName { get; init; } = string.Empty;
    public IReadOnlyList<string> Suggestions { get; init; } = [];
    public bool Reviewed { get; init; }
    public bool AmbiguousDisplay { get; set; }
}
