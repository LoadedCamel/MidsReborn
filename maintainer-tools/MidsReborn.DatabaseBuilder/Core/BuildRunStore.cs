using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public sealed class BuildRunStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, BuildSessionSnapshot> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _capacity;

    public BuildRunStore(int capacity = 20)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    public void BeginSession(
        string sessionId,
        IReadOnlyCollection<ProviderId> providers,
        string trigger = "Manual",
        string parentSessionId = "",
        DateTimeOffset? startedAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) throw new ArgumentException("A session ID is required.", nameof(sessionId));
        lock (_gate)
        {
            _sessions[sessionId] = new BuildSessionSnapshot
            {
                SessionId = sessionId,
                Trigger = trigger,
                ParentSessionId = parentSessionId,
                StartedAtUtc = startedAtUtc ?? DateTimeOffset.UtcNow,
                SelectedProviders = providers.Where(p => p != ProviderId.Unknown).Distinct().ToList()
            };
        }
    }

    public void Add(BuildResult result)
    {
        foreach (var diagnostic in result.Diagnostics) BuildDiagnosticIdentity.Normalize(diagnostic);
        lock (_gate)
        {
            if (!_sessions.TryGetValue(result.SessionId, out var session))
            {
                session = new BuildSessionSnapshot
                {
                    SessionId = result.SessionId,
                    ParentSessionId = result.ParentSessionId,
                    Trigger = result.Trigger,
                    StartedAtUtc = result.StartedAtUtc,
                    SelectedProviders = [result.Provider]
                };
                _sessions[result.SessionId] = session;
            }

            session.ProviderRuns.RemoveAll(run => run.Provider == result.Provider);
            session.ProviderRuns.Add(ProviderRunSnapshot.FromResult(result));
            session.CompletedAtUtc = session.ProviderRuns.Max(run => run.CompletedAtUtc);
            TrimCompletedSessions();
        }
    }

    public void CompleteSession(string sessionId, DateTimeOffset? completedAtUtc = null)
    {
        lock (_gate)
        {
            if (_sessions.TryGetValue(sessionId, out var session))
            {
                session.CompletedAtUtc = completedAtUtc ?? DateTimeOffset.UtcNow;
                TrimCompletedSessions();
            }
        }
    }

    public void Load(IEnumerable<BuildSessionSnapshot> sessions)
    {
        lock (_gate)
        {
            foreach (var session in sessions.Where(session => !string.IsNullOrWhiteSpace(session.SessionId)))
            {
                foreach (var run in session.ProviderRuns)
                {
                    foreach (var diagnostic in run.Diagnostics) BuildDiagnosticIdentity.Normalize(diagnostic);
                }
                _sessions[session.SessionId] = session;
            }
            TrimCompletedSessions();
        }
    }

    public IReadOnlyList<BuildSessionSnapshot> ExportSessions()
    {
        lock (_gate)
        {
            return _sessions.Values
                .OrderByDescending(SessionSortTime)
                .Select(session => session.Clone())
                .ToArray();
        }
    }

    public IReadOnlyList<BuildSessionSummary> ListSessions(int limit = 20)
    {
        lock (_gate)
        {
            return _sessions.Values
                .OrderByDescending(SessionSortTime)
                .Take(Math.Clamp(limit, 1, _capacity))
                .Select(BuildSessionSummary.FromSnapshot)
                .ToArray();
        }
    }

    public RunSelection GetLatestProviderRuns()
    {
        lock (_gate)
        {
            var runIds = _sessions.Values
                .SelectMany(session => session.ProviderRuns)
                .GroupBy(run => run.Provider)
                .Select(group => group.OrderByDescending(run => run.CompletedAtUtc).First().RunId)
                .ToList();
            return new RunSelection { RunIds = runIds };
        }
    }

    public RunSelection GetSessionSelection(string sessionId)
    {
        lock (_gate)
        {
            return _sessions.TryGetValue(sessionId, out var session)
                ? new RunSelection { RunIds = session.ProviderRuns.Select(run => run.RunId).ToList() }
                : new RunSelection();
        }
    }

    public bool TryGet(string runId, out BuildResult result)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            if (run is null)
            {
                result = null!;
                return false;
            }
            result = run.ToResult();
            return true;
        }
    }

    public bool MarkRuntimeVerified(string runId, string verificationMessage, string runtimeFingerprint = "")
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            if (run?.Package is null) return false;

            run.Package.RuntimeVerified = true;
            run.Package.RuntimeVerificationMessage = verificationMessage;
            run.Package.RuntimeFingerprint = runtimeFingerprint;
            run.ReleaseRequirements = run.ReleaseRequirements
                .Where(requirement => !requirement.Id.Equals("runtime-verification", StringComparison.OrdinalIgnoreCase))
                .ToList();
            run.ReleaseReadiness = new ReleaseReadinessSummary
            {
                PlayableData = run.ReleaseReadiness.PlayableData,
                SourceQuality = run.ReleaseReadiness.SourceQuality,
                LegacyCompatibility = run.ReleaseReadiness.LegacyCompatibility,
                CatalogCoverage = run.ReleaseReadiness.CatalogCoverage,
                PackageRuntimeValidation = new ReleaseReadinessGate
                {
                    Status = ReleaseGateStatus.Ready,
                    Message = string.IsNullOrWhiteSpace(runtimeFingerprint)
                        ? verificationMessage
                        : $"Strict Mids runtime compilation passed ({runtimeFingerprint})."
                }
            };
            return true;
        }
    }

    public bool MarkPromoted(string runId, ReleaseArtifactDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            var run = FindRun(runId);
            if (run?.Package is null || run.Provider != descriptor.Provider) return false;
            var info = new FileInfo(descriptor.CanonicalPath);
            run.Package.Path = descriptor.CanonicalPath;
            run.Package.Sha256 = descriptor.ArchiveSha256;
            run.Package.Length = info.Exists ? info.Length : run.Package.Length;
            run.Package.DevelopmentPackage = false;
            run.Package.RuntimeVerified = true;
            run.Package.RuntimeFingerprint = descriptor.RuntimeFingerprint;
            run.Package.RuntimeVerificationMessage = "Release database passed strict Mids runtime compilation.";
            run.ReleaseRequirements = run.ReleaseRequirements
                .Where(requirement =>
                    !requirement.Id.Equals("runtime-verification", StringComparison.OrdinalIgnoreCase) &&
                    !requirement.Id.Equals("release-promotion", StringComparison.OrdinalIgnoreCase))
                .ToList();
            run.ReleaseReadiness = new ReleaseReadinessSummary
            {
                PlayableData = run.ReleaseReadiness.PlayableData,
                SourceQuality = run.ReleaseReadiness.SourceQuality,
                LegacyCompatibility = run.ReleaseReadiness.LegacyCompatibility,
                CatalogCoverage = run.ReleaseReadiness.CatalogCoverage,
                PackageRuntimeValidation = new ReleaseReadinessGate
                {
                    Status = ReleaseGateStatus.Ready,
                    Message = $"Release database passed strict Mids runtime compilation ({descriptor.RuntimeFingerprint})."
                }
            };
            return true;
        }
    }

    public bool TryGetSnapshot(string runId, out ProviderRunSnapshot snapshot)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            snapshot = run!;
            return run is not null;
        }
    }

    public DiagnosticSummary QueryDiagnosticSummary(RunSelection selection, DiagnosticFilter filter)
    {
        lock (_gate)
        {
            var context = CreateDiagnosticContext(selection);
            var providerRows = (filter.Provider is null
                    ? context
                    : context.Where(row => row.Diagnostic.Provider == filter.Provider))
                .ToArray();
            var matching = ApplyDiagnosticFilter(providerRows, filter, applyOnlyNew: true).Count();
            var releaseRequirementsRemaining = selection.RunIds
                .Select(FindRun)
                .Where(run => run is not null && (filter.Provider is null || run.Provider == filter.Provider))
                .Sum(run => run!.ReleaseRequirements.Count > 0
                    ? run.ReleaseRequirements.Count(RequiresMaintainerAction)
                    : EnumerateReleaseGates(run.ReleaseReadiness).Count(gate => gate.Status == ReleaseGateStatus.Blocked));
            return new DiagnosticSummary
            {
                Total = providerRows.Length,
                MatchingFilter = matching,
                Blockers = providerRows.Count(row => row.Diagnostic.Severity == DiagnosticSeverity.Error && !row.Diagnostic.Waived),
                ReleaseGatesBlocked = releaseRequirementsRemaining,
                ReleaseRequirementsRemaining = releaseRequirementsRemaining,
                Warnings = providerRows.Count(row => row.Diagnostic.Severity == DiagnosticSeverity.Warning && !row.Diagnostic.Waived),
                Information = providerRows.Count(row => row.Diagnostic.Severity == DiagnosticSeverity.Information),
                Waived = providerRows.Count(row => row.Diagnostic.Waived),
                PlayableImpact = providerRows.Count(row => IsUnresolvedPlayableImpact(row.Diagnostic)),
                New = providerRows.Count(row => row.IsNew),
                ProvidersWithoutBaseline = providerRows.Where(row => !row.BaselineAvailable).Select(row => row.Diagnostic.Provider).Distinct().Count()
            };
        }
    }

    private static bool RequiresMaintainerAction(ReleaseRequirement requirement) =>
        requirement.BlockingRelease &&
        requirement.Owner != ReleaseRequirementOwner.CI;

    public PagedResult<DiagnosticGroupRow> QueryDiagnosticGroups(RunSelection selection, DiagnosticFilter filter)
    {
        lock (_gate)
        {
            var context = ApplyDiagnosticFilter(CreateDiagnosticContext(selection), filter, applyOnlyNew: true);
            var groups = context
                .GroupBy(row => new
                {
                    row.Diagnostic.Provider,
                    row.Diagnostic.Severity,
                    row.Diagnostic.GroupKey,
                    row.Diagnostic.Waived
                })
                .Select(group => new DiagnosticGroupRow
                {
                    GroupId = CreateGroupId(group.Key.Provider, group.Key.Severity, group.Key.GroupKey, group.Key.Waived),
                    Provider = group.Key.Provider,
                    Severity = group.Key.Severity,
                    Code = group.First().Diagnostic.Code,
                    GroupKey = group.Key.GroupKey,
                    Title = group.First().Diagnostic.Title,
                    Message = group.First().Diagnostic.Message,
                    ContentCategory = group.Select(row => row.Diagnostic.ContentCategory).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty,
                    Count = group.Count(),
                    PlayableCount = group.Count(row => IsUnresolvedPlayableImpact(row.Diagnostic)),
                    NewCount = group.Count(row => row.IsNew),
                    WaivedCount = group.Count(row => row.Diagnostic.Waived),
                    UnresolvedCount = group.Count(row => !row.Diagnostic.Waived),
                    SampleRecordKey = group.Select(row => row.Diagnostic.RecordKey).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty
                });
            var sorted = SortGroups(groups).ToArray();
            return Page(sorted, filter.Offset, filter.Limit);
        }
    }

    private static bool IsUnresolvedPlayableImpact(BuildDiagnostic diagnostic) =>
        !diagnostic.Waived &&
        diagnostic.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning &&
        diagnostic.Impact is DiagnosticImpactKind.PlayableCalculation or DiagnosticImpactKind.PlayablePresentation;

    private static IEnumerable<ReleaseReadinessGate> EnumerateReleaseGates(ReleaseReadinessSummary readiness)
    {
        yield return readiness.PlayableData;
        yield return readiness.SourceQuality;
        yield return readiness.LegacyCompatibility;
        yield return readiness.CatalogCoverage;
        yield return readiness.PackageRuntimeValidation;
    }

    public PagedResult<BuildDiagnostic> QueryDiagnostics(RunSelection selection, DiagnosticFilter filter, string groupId = "")
    {
        lock (_gate)
        {
            var rows = ApplyDiagnosticFilter(CreateDiagnosticContext(selection), filter, applyOnlyNew: true);
            if (!string.IsNullOrWhiteSpace(groupId))
            {
                rows = rows.Where(row => CreateGroupId(
                    row.Diagnostic.Provider,
                    row.Diagnostic.Severity,
                    row.Diagnostic.GroupKey,
                    row.Diagnostic.Waived).Equals(groupId, StringComparison.Ordinal));
            }
            var sorted = SortDiagnostics(rows).Select(row => row.Diagnostic).ToArray();
            return Page(sorted, filter.Offset, filter.Limit);
        }
    }

    public DiagnosticDetail? GetDiagnosticDetail(string runId, string fingerprint)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            var diagnostic = run?.Diagnostics.FirstOrDefault(item => item.Fingerprint.Equals(fingerprint, StringComparison.OrdinalIgnoreCase));
            if (run is null || diagnostic is null) return null;
            var difference = run.Differences.FirstOrDefault(item => DataKeyComparer.Instance.Equals(item.Key, diagnostic.RecordKey));
            var rules = run.RuleAudits.Where(rule =>
                DataKeyComparer.Instance.Equals(rule.TargetKey, diagnostic.RecordKey) ||
                rule.RecordsChanged.Any(key => DataKeyComparer.Instance.Equals(key, diagnostic.RecordKey))).ToArray();
            return new DiagnosticDetail
            {
                RunId = run.RunId,
                Diagnostic = diagnostic,
                Difference = difference,
                Rules = rules
            };
        }
    }

    public PagedResult<RecordDifference> QueryDifferences(RunSelection selection, DifferenceFilter filter)
    {
        lock (_gate)
        {
            IEnumerable<RecordDifference> rows = ResolveRuns(selection).SelectMany(run => run.Differences);
            if (filter.Provider is not null)
            {
                var runIds = ResolveRuns(selection).Where(run => run.Provider == filter.Provider).Select(run => run.RunId).ToHashSet(StringComparer.OrdinalIgnoreCase);
                rows = ResolveRuns(selection).Where(run => runIds.Contains(run.RunId)).SelectMany(run => run.Differences);
            }
            if (filter.Difference is not null) rows = rows.Where(row => row.Difference == filter.Difference);
            if (filter.RecordKind is not null) rows = rows.Where(row => row.RecordKind == filter.RecordKind);
            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                rows = rows.Where(row => row.Key.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) || row.Summary.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
            }
            var sorted = rows.OrderBy(row => row.Difference).ThenBy(row => row.RecordKind).ThenBy(row => row.Key, DataKeyComparer.Instance).ToArray();
            return Page(sorted, filter.Offset, filter.Limit);
        }
    }

    public IReadOnlyList<BuildDiagnostic> QueryDiagnostics(string runId, DiagnosticQuery query, out int total)
    {
        var page = QueryDiagnostics(new RunSelection { RunIds = [runId] }, new DiagnosticFilter
        {
            Provider = query.Provider,
            Severities = query.Severity is null ? [] : [query.Severity.Value],
            Code = query.Code,
            ContentCategory = query.ContentCategory,
            RecordType = query.RecordType,
            PlayableReachable = query.PlayableReachable,
            Search = query.Search,
            Waived = query.Waived,
            Offset = query.Offset,
            Limit = query.Limit
        });
        total = page.Total;
        return page.Rows;
    }

    public CatalogCoverageSummary QueryCatalogCoverageSummary(string runId)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            return run?.CatalogCoverage ?? new CatalogCoverageSummary();
        }
    }

    public PagedResult<CatalogCoverageGroup> QueryCatalogCoverageGroups(string runId, CatalogCoverageFilter filter)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            IEnumerable<CatalogCoverageGroup> rows = run?.CatalogCoverageGroups ?? [];
            if (filter.State is { } state && run is not null)
            {
                var matchingGroups = run.CatalogCoverageRows
                    .Where(row => row.State == state)
                    .Select(row => row.GroupKey)
                    .ToHashSet(DataKeyComparer.Instance);
                rows = rows.Where(row => matchingGroups.Contains(row.GroupKey));
            }
            if (!string.IsNullOrWhiteSpace(filter.Category)) rows = rows.Where(row => row.Category.Equals(filter.Category, StringComparison.OrdinalIgnoreCase));
            if (filter.ReleaseBlocking is not null) rows = rows.Where(row => row.ReleaseBlocking == filter.ReleaseBlocking);
            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var matchingPowers = run?.CatalogCoverageRows.AsEnumerable() ?? [];
                if (filter.State is { } matchingState)
                    matchingPowers = matchingPowers.Where(row => row.State == matchingState);
                if (filter.ReleaseBlocking is not null)
                    matchingPowers = matchingPowers.Where(row => row.ReleaseBlocking == filter.ReleaseBlocking.Value);
                var matchingGroups = matchingPowers
                    .Where(row => row.Key.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                                  row.DisplayName.Contains(filter.Search, StringComparison.OrdinalIgnoreCase))
                    .Select(row => row.GroupKey)
                    .ToHashSet(DataKeyComparer.Instance);
                rows = rows.Where(row =>
                    row.GroupKey.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                    row.DisplayName.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                    matchingGroups.Contains(row.GroupKey));
            }
            return Page(rows.OrderBy(row => row.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.GroupKey, DataKeyComparer.Instance).ToArray(), filter.Offset, filter.Limit);
        }
    }

    public PagedResult<CatalogCoverageRow> QueryCatalogCoverageItems(string runId, string groupKey, CatalogCoverageFilter filter)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            IEnumerable<CatalogCoverageRow> rows = run?.CatalogCoverageRows.Where(row =>
                row.GroupKey.Equals(groupKey, StringComparison.OrdinalIgnoreCase)) ?? [];
            if (filter.State is not null) rows = rows.Where(row => row.State == filter.State);
            if (filter.Disposition is not null) rows = rows.Where(row => row.Disposition == filter.Disposition);
            if (filter.Retained is not null) rows = rows.Where(row => row.Retained == filter.Retained);
            if (filter.ReleaseBlocking is not null) rows = rows.Where(row => row.ReleaseBlocking == filter.ReleaseBlocking);
            if (!string.IsNullOrWhiteSpace(filter.Search) && run is not null &&
                !run.CatalogCoverageGroups.Any(group =>
                    group.GroupKey.Equals(groupKey, StringComparison.OrdinalIgnoreCase) &&
                    (group.GroupKey.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                     group.DisplayName.Contains(filter.Search, StringComparison.OrdinalIgnoreCase))))
                rows = rows.Where(row =>
                    row.Key.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                    row.DisplayName.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                    row.Reason.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
            return Page(rows.OrderBy(row => row.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Key, DataKeyComparer.Instance).ToArray(), filter.Offset, filter.Limit);
        }
    }

    public IReadOnlyList<ImportedPowerCategory> QueryImportedPowerCategories(string runId)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            return (run?.ImportedPowerChoices ?? [])
                .GroupBy(choice => choice.SourceCategory, StringComparer.OrdinalIgnoreCase)
                .Select(group => new ImportedPowerCategory
                {
                    Key = group.Key,
                    DisplayName = HumanizeIdentifier(group.Key),
                    PowersetCount = group.Select(choice => choice.PowersetKey)
                        .Where(key => !string.IsNullOrWhiteSpace(key))
                        .Distinct(DataKeyComparer.Instance)
                        .Count(),
                    PowerCount = group.Count()
                })
                .OrderBy(category => category.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(category => category.Key, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public PagedResult<ImportedPowerChoice> QueryImportedPowers(
        string runId,
        string sourceCategory,
        string search,
        int offset,
        int limit)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            IEnumerable<ImportedPowerChoice> rows = run?.ImportedPowerChoices ?? [];
            if (!string.IsNullOrWhiteSpace(sourceCategory))
                rows = rows.Where(row => row.SourceCategory.Equals(sourceCategory, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(search))
                rows = rows.Where(row =>
                    row.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    row.InternalName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    row.PowersetName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    row.Key.Contains(search, StringComparison.OrdinalIgnoreCase));
            return Page(rows
                .OrderBy(row => row.PowersetName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Key, DataKeyComparer.Instance)
                .ToArray(), offset, limit);
        }
    }

    public PagedResult<CatalogAuditEntry> QueryCatalogAudits(string runId, CatalogAuditFilter filter)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            IEnumerable<CatalogAuditEntry> rows = run?.CatalogAudits ?? [];
            if (filter.Status is not null) rows = rows.Where(row => row.Status == filter.Status);
            if (filter.Disposition is not null) rows = rows.Where(row => row.Disposition == filter.Disposition);
            if (filter.FamilyPolicy is not null) rows = rows.Where(row => row.FamilyPolicy == filter.FamilyPolicy);
            if (!string.IsNullOrWhiteSpace(filter.Search)) rows = rows.Where(row =>
                row.CatalogId.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.TargetKey.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.Reason.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
            return Page(rows.OrderBy(row => row.Status).ThenBy(row => row.CatalogId, DataKeyComparer.Instance).ToArray(), filter.Offset, filter.Limit);
        }
    }

    public PagedResult<LegacyCompatibilityAuditEntry> QueryLegacyCompatibility(string runId, LegacyCompatibilityFilter filter)
    {
        lock (_gate)
        {
            var run = FindRun(runId);
            IEnumerable<LegacyCompatibilityAuditEntry> rows = run?.LegacyCompatibility ?? [];
            if (filter.Status is not null) rows = rows.Where(row => row.Status == filter.Status);
            if (filter.Kind is not null) rows = rows.Where(row => row.Kind == filter.Kind);
            if (filter.Method is not null) rows = rows.Where(row => row.ResolutionMethod == filter.Method);
            if (filter.Applicability is not null) rows = rows.Where(row => row.Applicability == filter.Applicability);
            if (!string.IsNullOrWhiteSpace(filter.Search)) rows = rows.Where(row =>
                row.LegacyName.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.LegacyFullName.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.OriginalTarget.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.TargetDataKey.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.Reason.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
            return Page(rows.OrderBy(row => row.Status)
                .ThenBy(row => row.Kind)
                .ThenBy(row => row.StaticIndex ?? int.MaxValue)
                .ThenBy(row => row.LegacyFullName, StringComparer.OrdinalIgnoreCase).ToArray(), filter.Offset, filter.Limit);
        }
    }

    private IEnumerable<DiagnosticContextRow> CreateDiagnosticContext(RunSelection selection)
    {
        foreach (var run in ResolveRuns(selection))
        {
            var baseline = FindBaseline(run);
            var baselineFingerprints = baseline?.Diagnostics.Select(row => row.Fingerprint).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var diagnostic in run.Diagnostics)
            {
                yield return new DiagnosticContextRow(
                    run.RunId,
                    diagnostic,
                    baseline is not null,
                    baselineFingerprints is not null && !baselineFingerprints.Contains(diagnostic.Fingerprint));
            }
        }
    }

    private IEnumerable<DiagnosticContextRow> ApplyDiagnosticFilter(IEnumerable<DiagnosticContextRow> rows, DiagnosticFilter filter, bool applyOnlyNew)
    {
        if (filter.Provider is not null) rows = rows.Where(row => row.Diagnostic.Provider == filter.Provider);
        if (filter.Severities.Count > 0) rows = rows.Where(row => filter.Severities.Contains(row.Diagnostic.Severity));
        if (!string.IsNullOrWhiteSpace(filter.Code)) rows = rows.Where(row => row.Diagnostic.Code.Contains(filter.Code, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(filter.ContentCategory)) rows = rows.Where(row => row.Diagnostic.ContentCategory.Contains(filter.ContentCategory, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(filter.RecordType)) rows = rows.Where(row => row.Diagnostic.RecordKey.StartsWith($"{filter.RecordType}:", StringComparison.OrdinalIgnoreCase));
        if (filter.PlayableReachable is not null) rows = rows.Where(row => row.Diagnostic.PlayableReachable == filter.PlayableReachable);
        if (filter.Waived is not null) rows = rows.Where(row => row.Diagnostic.Waived == filter.Waived);
        if (applyOnlyNew && filter.OnlyNew) rows = rows.Where(row => row.IsNew);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            rows = rows.Where(row =>
                row.Diagnostic.Title.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.Diagnostic.Message.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.Diagnostic.Code.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.Diagnostic.RecordKey.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                row.Diagnostic.SourcePath.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
        }
        return rows;
    }

    private static IOrderedEnumerable<DiagnosticContextRow> SortDiagnostics(IEnumerable<DiagnosticContextRow> rows) =>
        rows.OrderBy(row => SeverityRank(row.Diagnostic))
            .ThenByDescending(row => row.Diagnostic.PlayableReachable)
            .ThenByDescending(row => row.IsNew)
            .ThenBy(row => row.Diagnostic.Provider)
            .ThenBy(row => row.Diagnostic.Code, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Diagnostic.RecordKey, DataKeyComparer.Instance);

    private static IOrderedEnumerable<DiagnosticGroupRow> SortGroups(IEnumerable<DiagnosticGroupRow> rows) =>
        rows.OrderBy(row => SeverityRank(row.Severity, row.WaivedCount == row.Count))
            .ThenByDescending(row => row.PlayableCount)
            .ThenByDescending(row => row.NewCount)
            .ThenBy(row => row.Provider)
            .ThenBy(row => row.Code, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Title, StringComparer.OrdinalIgnoreCase);

    private ProviderRunSnapshot? FindBaseline(ProviderRunSnapshot run) =>
        _sessions.Values.SelectMany(session => session.ProviderRuns)
            .Where(candidate => candidate.Provider == run.Provider && candidate.Succeeded && candidate.CompletedAtUtc < run.CompletedAtUtc)
            .OrderByDescending(candidate => candidate.CompletedAtUtc)
            .FirstOrDefault();

    private IEnumerable<ProviderRunSnapshot> ResolveRuns(RunSelection selection)
    {
        var ids = selection.RunIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _sessions.Values.SelectMany(session => session.ProviderRuns).Where(run => ids.Contains(run.RunId)).ToArray();
    }

    private ProviderRunSnapshot? FindRun(string runId) =>
        _sessions.Values.SelectMany(session => session.ProviderRuns).FirstOrDefault(run => run.RunId.Equals(runId, StringComparison.OrdinalIgnoreCase));

    private void TrimCompletedSessions()
    {
        var completed = _sessions.Values.Where(session => session.CompletedAtUtc is not null).OrderBy(SessionSortTime).ToArray();
        foreach (var session in completed.Take(Math.Max(0, completed.Length - _capacity))) _sessions.Remove(session.SessionId);
    }

    private static DateTimeOffset SessionSortTime(BuildSessionSnapshot session) => session.CompletedAtUtc ?? session.StartedAtUtc;

    private static int SeverityRank(BuildDiagnostic diagnostic) => SeverityRank(diagnostic.Severity, diagnostic.Waived);

    private static int SeverityRank(DiagnosticSeverity severity, bool waived) =>
        waived ? 3 : severity switch { DiagnosticSeverity.Error => 0, DiagnosticSeverity.Warning => 1, _ => 2 };

    private static string CreateGroupId(ProviderId provider, DiagnosticSeverity severity, string groupKey, bool waived) =>
        $"{provider}|{severity}|{groupKey}|{(waived ? "waived" : "unresolved")}";

    private static string HumanizeIdentifier(string value) =>
        value.Replace('_', ' ').Replace('-', ' ').Trim();

    private static PagedResult<T> Page<T>(IReadOnlyList<T> rows, int offset, int limit)
    {
        var safeOffset = Math.Max(0, offset);
        var safeLimit = Math.Clamp(limit, 1, 500);
        return new PagedResult<T>
        {
            Offset = safeOffset,
            Limit = safeLimit,
            Total = rows.Count,
            Rows = rows.Skip(safeOffset).Take(safeLimit).ToArray()
        };
    }

    private sealed record DiagnosticContextRow(string RunId, BuildDiagnostic Diagnostic, bool BaselineAvailable, bool IsNew);
}

public sealed class BuildSessionSnapshot
{
    public int SchemaVersion { get; set; } = 1;
    public string SessionId { get; set; } = string.Empty;
    public string ParentSessionId { get; set; } = string.Empty;
    public string Trigger { get; set; } = "Manual";
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public List<ProviderId> SelectedProviders { get; set; } = [];
    public List<ProviderRunSnapshot> ProviderRuns { get; set; } = [];

    public BuildSessionSnapshot Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        SessionId = SessionId,
        ParentSessionId = ParentSessionId,
        Trigger = Trigger,
        StartedAtUtc = StartedAtUtc,
        CompletedAtUtc = CompletedAtUtc,
        SelectedProviders = [.. SelectedProviders],
        ProviderRuns = ProviderRuns.Select(run => run.Clone()).ToList()
    };
}

public sealed class ProviderRunSnapshot
{
    public string SessionId { get; set; } = string.Empty;
    public string RunId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
    public string OutputPath { get; set; } = string.Empty;
    public BuilderOperation Operation { get; set; }
    public string SourceRevision { get; set; } = string.Empty;
    public int CatalogRevision { get; set; }
    public string CatalogDigest { get; set; } = string.Empty;
    public string RulesDigest { get; set; } = string.Empty;
    public string InputDigest { get; set; } = string.Empty;
    public string DiscoveryReportPath { get; set; } = string.Empty;
    public BuildCounters Counters { get; set; } = new();
    public List<BuildDiagnostic> Diagnostics { get; set; } = [];
    public List<RecordDifference> Differences { get; set; } = [];
    public List<RuleAuditEntry> RuleAudits { get; set; } = [];
    public CatalogCoverageSummary CatalogCoverage { get; set; } = new();
    public List<CatalogCoverageRow> CatalogCoverageRows { get; set; } = [];
    public List<CatalogCoverageGroup> CatalogCoverageGroups { get; set; } = [];
    public List<CatalogAuditEntry> CatalogAudits { get; set; } = [];
    public List<ImportedPowerChoice> ImportedPowerChoices { get; set; } = [];
    public List<LegacyCompatibilityAuditEntry> LegacyCompatibility { get; set; } = [];
    public ReleaseReadinessSummary ReleaseReadiness { get; set; } = new();
    public List<ReleaseRequirement> ReleaseRequirements { get; set; } = [];
    public DatabaseOutputSummary DatabaseOutput { get; set; } = new();
    public PackageResultSnapshot? Package { get; set; }
    public TimeSpan Duration { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset CompletedAtUtc { get; set; }
    public bool Cancelled { get; set; }
    public bool Succeeded { get; set; }

    public static ProviderRunSnapshot FromResult(BuildResult result) => new()
    {
        SessionId = result.SessionId,
        RunId = result.RunId,
        Provider = result.Provider,
        OutputPath = result.OutputPath,
        Operation = result.Operation,
        SourceRevision = result.SourceRevision,
        CatalogRevision = result.CatalogRevision,
        CatalogDigest = result.CatalogDigest,
        RulesDigest = result.RulesDigest,
        InputDigest = result.InputDigest,
        DiscoveryReportPath = result.DiscoveryReportPath,
        Counters = result.Counters,
        Diagnostics = result.Diagnostics.ToList(),
        Differences = result.Differences.ToList(),
        RuleAudits = result.RuleAudits.ToList(),
        CatalogCoverage = result.CatalogCoverage,
        CatalogCoverageRows = result.CatalogCoverageRows.ToList(),
        CatalogCoverageGroups = result.CatalogCoverageGroups.ToList(),
        CatalogAudits = result.CatalogAudits.ToList(),
        ImportedPowerChoices = result.ImportedPowerChoices.ToList(),
        LegacyCompatibility = result.LegacyCompatibility.ToList(),
        ReleaseReadiness = result.ReleaseReadiness,
        ReleaseRequirements = result.ReleaseRequirements.ToList(),
        DatabaseOutput = result.DatabaseOutput,
        Package = result.Package is null ? null : PackageResultSnapshot.FromResult(result.Package),
        Duration = result.Duration,
        StartedAtUtc = result.StartedAtUtc,
        CompletedAtUtc = result.CompletedAtUtc,
        Cancelled = result.Cancelled,
        Succeeded = result.Succeeded
    };

    public BuildResult ToResult() => new()
    {
        SessionId = SessionId,
        RunId = RunId,
        Provider = Provider,
        OutputPath = OutputPath,
        Operation = Operation,
        SourceRevision = SourceRevision,
        CatalogRevision = CatalogRevision,
        CatalogDigest = CatalogDigest,
        RulesDigest = RulesDigest,
        InputDigest = InputDigest,
        DiscoveryReportPath = DiscoveryReportPath,
        Counters = Counters,
        Diagnostics = Diagnostics,
        Differences = Differences,
        RuleAudits = RuleAudits,
        CatalogCoverage = CatalogCoverage,
        CatalogCoverageRows = CatalogCoverageRows,
        CatalogCoverageGroups = CatalogCoverageGroups,
        CatalogAudits = CatalogAudits,
        ImportedPowerChoices = ImportedPowerChoices,
        LegacyCompatibility = LegacyCompatibility,
        ReleaseReadiness = ReleaseReadiness,
        ReleaseRequirements = ReleaseRequirements,
        DatabaseOutput = DatabaseOutput,
        Package = Package?.ToResult(Provider),
        Duration = Duration,
        StartedAtUtc = StartedAtUtc,
        CompletedAtUtc = CompletedAtUtc,
        Cancelled = Cancelled
    };

    public ProviderRunSnapshot Clone() => FromResult(ToResult());
}

public sealed class PackageResultSnapshot
{
    public string Path { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long Length { get; set; }
    public string PackageVersion { get; set; } = string.Empty;
    public string SourceRevision { get; set; } = string.Empty;
    public int Issue { get; set; }
    public ProviderContentUnit ContentUnit { get; set; }
    public int ContentUnitNumber { get; set; }
    public string DatabaseDate { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public bool DevelopmentPackage { get; set; }
    public bool RuntimeVerified { get; set; }
    public string RuntimeFingerprint { get; set; } = string.Empty;
    public string RuntimeVerificationMessage { get; set; } = string.Empty;

    public static PackageResultSnapshot FromResult(PackageWriteResult result) => new()
    {
        Path = result.Path,
        Sha256 = result.Sha256,
        Length = result.Length,
        PackageVersion = result.Manifest.PackageVersion,
        SourceRevision = result.Manifest.SourceRevision,
        Issue = result.Manifest.DatabaseIdentity.Issue,
        ContentUnit = result.Manifest.DatabaseIdentity.ContentUnit,
        ContentUnitNumber = result.Manifest.DatabaseIdentity.ContentUnitNumber,
        DatabaseDate = result.Manifest.DatabaseIdentity.DatabaseDate,
        SchemaVersion = result.Manifest.SchemaVersion,
        DevelopmentPackage = result.Manifest.DevelopmentPackage,
        RuntimeVerified = result.RuntimeVerification?.IsValid == true,
        RuntimeFingerprint = result.RuntimeVerification?.RuntimeFingerprint ?? string.Empty,
        RuntimeVerificationMessage = result.RuntimeVerification?.IsValid == true
            ? "Strict Mids runtime compilation passed."
            : string.Empty
    };

    public PackageWriteResult ToResult(ProviderId provider)
    {
        var result = new PackageWriteResult(Path, Sha256, Length, new ProviderManifest
        {
            Provider = provider,
            PackageVersion = PackageVersion,
            SourceRevision = SourceRevision,
            DatabaseIdentity = new ProviderDatabaseIdentity
            {
                Issue = Issue,
                ContentUnit = ContentUnit,
                ContentUnitNumber = ContentUnitNumber,
                DatabaseDate = DatabaseDate
            },
            SchemaVersion = SchemaVersion,
            DevelopmentPackage = DevelopmentPackage
        });
        return RuntimeVerified
            ? result with { RuntimeVerification = PackageRuntimeVerificationResult.Valid(RuntimeFingerprint) }
            : result;
    }
}

public sealed class BuildSessionSummary
{
    public string SessionId { get; init; } = string.Empty;
    public string ParentSessionId { get; init; } = string.Empty;
    public string Trigger { get; init; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; init; }
    public IReadOnlyList<ProviderId> SelectedProviders { get; init; } = [];
    public IReadOnlyList<ProviderRunSummary> ProviderRuns { get; init; } = [];

    public static BuildSessionSummary FromSnapshot(BuildSessionSnapshot session) => new()
    {
        SessionId = session.SessionId,
        ParentSessionId = session.ParentSessionId,
        Trigger = session.Trigger,
        StartedAtUtc = session.StartedAtUtc,
        CompletedAtUtc = session.CompletedAtUtc,
        SelectedProviders = session.SelectedProviders,
        ProviderRuns = session.ProviderRuns.Select(ProviderRunSummary.FromSnapshot).ToArray()
    };
}

public sealed class ProviderRunSummary
{
    public string RunId { get; init; } = string.Empty;
    public ProviderId Provider { get; init; }
    public bool Succeeded { get; init; }
    public bool Cancelled { get; init; }
    public DateTimeOffset CompletedAtUtc { get; init; }
    public TimeSpan Duration { get; init; }
    public BuildCounters Counters { get; init; } = new();
    public PackageResultSnapshot? Package { get; init; }
    public int DiagnosticCount { get; init; }
    public int CatalogCoverageCount { get; init; }
    public CatalogCoverageSummary CatalogCoverage { get; init; } = new();
    public ReleaseReadinessSummary ReleaseReadiness { get; init; } = new();
    public IReadOnlyList<ReleaseRequirement> ReleaseRequirements { get; init; } = [];
    public DatabaseOutputSummary DatabaseOutput { get; init; } = new();
    public IReadOnlyDictionary<string, int> DifferenceCounts { get; init; } = new Dictionary<string, int>();

    public static ProviderRunSummary FromSnapshot(ProviderRunSnapshot run) => new()
    {
        RunId = run.RunId,
        Provider = run.Provider,
        Succeeded = run.Succeeded,
        Cancelled = run.Cancelled,
        CompletedAtUtc = run.CompletedAtUtc,
        Duration = run.Duration,
        Counters = run.Counters,
        Package = run.Package,
        DiagnosticCount = run.Diagnostics.Count,
        CatalogCoverageCount = run.CatalogCoverageRows.Count,
        CatalogCoverage = run.CatalogCoverage,
        ReleaseReadiness = run.ReleaseReadiness,
        ReleaseRequirements = run.ReleaseRequirements,
        DatabaseOutput = run.DatabaseOutput,
        DifferenceCounts = run.Differences.GroupBy(item => item.Difference.ToString()).ToDictionary(group => group.Key, group => group.Count())
    };
}

public sealed class RunSelection
{
    public List<string> RunIds { get; set; } = [];
}

public sealed class DiagnosticFilter
{
    public ProviderId? Provider { get; init; }
    public List<DiagnosticSeverity> Severities { get; init; } = [];
    public string Code { get; init; } = string.Empty;
    public string ContentCategory { get; init; } = string.Empty;
    public string RecordType { get; init; } = string.Empty;
    public bool? PlayableReachable { get; init; }
    public bool? Waived { get; init; }
    public bool OnlyNew { get; init; }
    public string Search { get; init; } = string.Empty;
    public int Offset { get; init; }
    public int Limit { get; init; } = 200;
}

public sealed class DiagnosticSummary
{
    public int Total { get; init; }
    public int MatchingFilter { get; init; }
    public int Blockers { get; init; }
    public int ReleaseGatesBlocked { get; init; }
    public int ReleaseRequirementsRemaining { get; init; }
    public int Warnings { get; init; }
    public int Information { get; init; }
    public int Waived { get; init; }
    public int PlayableImpact { get; init; }
    public int New { get; init; }
    public int ProvidersWithoutBaseline { get; init; }
}

public sealed class CatalogCoverageFilter
{
    public string Category { get; init; } = string.Empty;
    public CatalogCoverageState? State { get; init; }
    public CatalogDisposition? Disposition { get; init; }
    public bool? Retained { get; init; }
    public bool? ReleaseBlocking { get; init; }
    public string Search { get; init; } = string.Empty;
    public int Offset { get; init; }
    public int Limit { get; init; } = 200;
}

public sealed class CatalogAuditFilter
{
    public CatalogAuditStatus? Status { get; init; }
    public CatalogDisposition? Disposition { get; init; }
    public bool? FamilyPolicy { get; init; }
    public string Search { get; init; } = string.Empty;
    public int Offset { get; init; }
    public int Limit { get; init; } = 200;
}

public sealed class LegacyCompatibilityFilter
{
    public LegacyResolutionStatus? Status { get; init; }
    public LegacyRecordKind? Kind { get; init; }
    public LegacyResolutionMethod? Method { get; init; }
    public LegacyCompatibilityApplicability? Applicability { get; init; }
    public string Search { get; init; } = string.Empty;
    public int Offset { get; init; }
    public int Limit { get; init; } = 200;
}

public sealed class DiagnosticGroupRow
{
    public string GroupId { get; init; } = string.Empty;
    public ProviderId Provider { get; init; }
    public DiagnosticSeverity Severity { get; init; }
    public string Code { get; init; } = string.Empty;
    public string GroupKey { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string ContentCategory { get; init; } = string.Empty;
    public int Count { get; init; }
    public int PlayableCount { get; init; }
    public int NewCount { get; init; }
    public int WaivedCount { get; init; }
    public int UnresolvedCount { get; init; }
    public string SampleRecordKey { get; init; } = string.Empty;
}

public sealed class DiagnosticDetail
{
    public string RunId { get; init; } = string.Empty;
    public required BuildDiagnostic Diagnostic { get; init; }
    public RecordDifference? Difference { get; init; }
    public IReadOnlyList<RuleAuditEntry> Rules { get; init; } = [];
}

public sealed class DifferenceFilter
{
    public ProviderId? Provider { get; init; }
    public RecordDifferenceKind? Difference { get; init; }
    public RecordKind? RecordKind { get; init; }
    public string Search { get; init; } = string.Empty;
    public int Offset { get; init; }
    public int Limit { get; init; } = 200;
}

public sealed class PagedResult<T>
{
    public int Offset { get; init; }
    public int Limit { get; init; }
    public int Total { get; init; }
    public IReadOnlyList<T> Rows { get; init; } = [];
}

public sealed class DiagnosticQuery
{
    public ProviderId? Provider { get; init; }
    public DiagnosticSeverity? Severity { get; init; }
    public string Code { get; init; } = string.Empty;
    public string ContentCategory { get; init; } = string.Empty;
    public string RecordType { get; init; } = string.Empty;
    public bool? PlayableReachable { get; init; }
    public string Search { get; init; } = string.Empty;
    public bool? Waived { get; init; }
    public int Offset { get; init; }
    public int Limit { get; init; } = 100;
}
