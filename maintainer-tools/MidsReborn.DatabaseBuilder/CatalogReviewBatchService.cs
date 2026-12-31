using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class CatalogReviewBatchService
{
    // v3 intentionally does not load pre-scope-remediation review decisions. Those
    // batches were created from namespace-driven candidate lists and cannot be
    // safely applied to the exact-root catalog model.
    private const int SchemaVersion = 3;
    private readonly Dictionary<ProviderId, CatalogReviewBatch> _batches = [];
    private readonly Dictionary<string, CatalogReviewBatchDraft> _drafts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ISerializer _serializer = new SerializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .WithEnumNamingConvention(UnderscoredNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections)
        .Build();
    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .WithEnumNamingConvention(UnderscoredNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();
    private readonly string _storagePath;

    public CatalogReviewBatchService(string? storagePath = null)
    {
        _storagePath = string.IsNullOrWhiteSpace(storagePath) ? DefaultStoragePath : Path.GetFullPath(storagePath);
        Load();
    }

    public CatalogReviewBatchView Get(ProviderRunSnapshot run, WorkspaceSettings workspace) =>
        CreateView(GetOrCreate(run, workspace), run, workspace);

    public CatalogReviewBatchView Stage(
        ProviderRunSnapshot run,
        WorkspaceSettings workspace,
        CatalogDecisionRequest request) => StageMany(run, workspace, [request]);

    public CatalogReviewBatchView StageMany(
        ProviderRunSnapshot run,
        WorkspaceSettings workspace,
        IReadOnlyCollection<CatalogDecisionRequest> requests)
    {
        var batch = GetOrCreate(run, workspace);
        EnsureCurrent(batch, run, workspace);
        if (requests.Count == 0) throw new ArgumentException("Choose at least one catalog record before staging this category.");

        var normalized = new List<(string Key, CatalogReviewDecisionEntry Entry)>(requests.Count);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var request in requests)
        {
            if (!request.RunId.Equals(run.RunId, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Every category decision must belong to the selected provider run.");
            ValidateDecision(run, request);
            var decisionIdentity = string.IsNullOrWhiteSpace(request.HistoricalTargetKey)
                ? request.TargetKey
                : request.HistoricalTargetKey;
            var key = $"{(request.ItemOverride ? "item" : "group")}|{decisionIdentity}";
            if (!keys.Add(key)) throw new ArgumentException($"Catalog record '{request.TargetKey}' appears more than once in this category staging request.");
            normalized.Add((key, CreateDecisionEntry(run, request)));
        }

        // Validation and evidence normalization complete before the persisted batch
        // is mutated. A bad record therefore cannot partially stage a category.
        foreach (var decision in normalized) batch.Decisions[decision.Key] = decision.Entry;
        batch.Status = CatalogReviewBatchStatus.Staged;
        Save();
        return CreateView(batch, run, workspace);
    }

    private static CatalogReviewDecisionEntry CreateDecisionEntry(
        ProviderRunSnapshot run,
        CatalogDecisionRequest request)
    {
        var targetKey = request.ItemOverride ? DataKey.Parse(request.TargetKey).Value : request.TargetKey.Trim();
        var source = run.ImportedPowerChoices.FirstOrDefault(choice =>
            DataKeyComparer.Instance.Equals(choice.Key, targetKey));
        return new CatalogReviewDecisionEntry
        {
            TargetKey = targetKey,
            HistoricalTargetKey = string.IsNullOrWhiteSpace(request.HistoricalTargetKey)
                ? string.Empty
                : DataKey.Parse(request.HistoricalTargetKey).Value,
            GroupKey = request.GroupKey.Trim(),
            ItemOverride = request.ItemOverride,
            Disposition = request.Disposition,
            Surface = request.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly
                ? request.Surface
                : PlannerSurface.Unspecified,
            Audience = request.Audience,
            DisplayGroup = request.DisplayGroup.Trim(),
            Order = request.Order,
            Reason = request.Reason.Trim(),
            SourcePath = source?.SourcePath ?? string.Empty,
            SourceHash = source?.SourceHash ?? string.Empty,
            Evidence = NormalizeDecisionEvidence(run, request),
            StagedAtUtc = DateTimeOffset.UtcNow
        };
    }

    public CatalogReviewBatchView Undo(ProviderRunSnapshot run, WorkspaceSettings workspace, string targetKey, bool itemOverride)
    {
        var batch = GetOrCreate(run, workspace);
        EnsureCurrent(batch, run, workspace);
        batch.Decisions.Remove($"{(itemOverride ? "item" : "group")}|{targetKey}");
        batch.Status = batch.Decisions.Count == 0 ? CatalogReviewBatchStatus.Clean : CatalogReviewBatchStatus.Staged;
        Save();
        return CreateView(batch, run, workspace);
    }

    public CatalogReviewBatchView Discard(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        _batches.Remove(run.Provider);
        Save();
        return Get(run, workspace);
    }

    public CatalogReviewBatchDraft Prepare(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        var batch = GetOrCreate(run, workspace);
        EnsureCurrent(batch, run, workspace);
        if (batch.Decisions.Count == 0) throw new InvalidOperationException("Stage at least one catalog decision before preparing a change.");
        var expandedDecisions = ExpandDecisions(run, batch);
        ValidateSourceGuards(expandedDecisions, run.Provider, workspace);

        var target = ProviderCatalogPath(workspace, run.Provider);
        var before = File.Exists(target) ? File.ReadAllText(target) : string.Empty;
        var file = ReadCatalogFile(target, run.Provider);
        var decisions = expandedDecisions;
        foreach (var decision in decisions.OrderBy(row => row.TargetKey, DataKeyComparer.Instance))
        {
            var entry = file.Entries.FirstOrDefault(candidate =>
                DataKeyComparer.Instance.Equals(candidate.TargetKey, decision.TargetKey) &&
                DataKeyComparer.Instance.Equals(candidate.HistoricalTargetKey, decision.HistoricalTargetKey));
            if (entry is null)
            {
                entry = new ProviderCatalogEntry
                {
                    Id = CreateCatalogId(run.Provider, decision.TargetKey, decision.HistoricalTargetKey),
                    TargetKey = decision.TargetKey,
                    HistoricalTargetKey = decision.HistoricalTargetKey
                };
                file.Entries.Add(entry);
            }

            entry.Disposition = decision.Disposition;
            entry.ExpectedSourceHash = decision.SourceHash;
            entry.HistoricalTargetKey = decision.HistoricalTargetKey;
            entry.Surface = decision.Surface;
            entry.Audience = decision.Audience;
            entry.DisplayGroup = decision.DisplayGroup;
            entry.Order = decision.Order;
            entry.Reason = decision.Reason;
            entry.Evidence = decision.Evidence.Select(CloneEvidence).ToList();
        }

        file.Entries = file.Entries.OrderBy(row => row.TargetKey, DataKeyComparer.Instance).ToList();
        file.Families = file.Families.OrderBy(row => row.PowersetKey, DataKeyComparer.Instance).ToList();
        file.CatalogRevision = checked(Math.Max(0, file.CatalogRevision) + 1);
        // Catalog edits and final release approval are intentionally separate.
        // Applying ordinary decisions always returns the catalog to Draft; the
        // explicit completion workflow records who approved the finished review.
        file.Review = new CatalogReview { Status = CatalogReviewStatus.Draft };

        var id = $"catalog:{Guid.NewGuid():N}";
        var draft = new CatalogReviewBatchDraft
        {
            Id = id,
            BatchId = batch.BatchId,
            SourceSessionId = run.SessionId,
            Provider = run.Provider,
            TargetFile = target,
            Before = before,
            After = _serializer.Serialize(file),
            DecisionDigest = HashDecisions(decisions)
        };
        _drafts[id] = draft;
        return draft;
    }

    public CatalogReviewBatchDraft Approve(string draftId, ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        if (!_drafts.Remove(draftId, out var draft)) throw new InvalidOperationException("The catalog review draft no longer exists.");
        if (!_batches.TryGetValue(draft.Provider, out var batch) || !batch.BatchId.Equals(draft.BatchId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The catalog review batch changed after this draft was prepared.");
        EnsureCurrent(batch, run, workspace);
        var currentDecisionDigest = HashDecisions(ExpandDecisions(run, batch));
        if (!StringComparer.OrdinalIgnoreCase.Equals(draft.DecisionDigest, currentDecisionDigest))
            throw new InvalidOperationException("The staged catalog decisions changed after this preview was prepared. Prepare and review a new preview.");
        ValidateSourceGuards(ExpandDecisions(run, batch), run.Provider, workspace);

        var target = Path.GetFullPath(draft.TargetFile);
        var catalogRoot = RootWithSeparator(workspace.CatalogDirectory);
        if (!target.StartsWith(catalogRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The catalog review target is outside the configured provider-catalog workspace.");
        if (!StringComparer.OrdinalIgnoreCase.Equals(HashFileOrEmpty(target), batch.CatalogHash))
            throw new InvalidOperationException("The provider catalog changed after this batch was staged. Rebuild before applying it.");

        var appliedDecisions = ExpandDecisions(run, batch).ToList();
        WriteCatalogAtomically(target, draft.After, draft.Provider);

        batch.Status = CatalogReviewBatchStatus.AppliedAwaitingBuild;
        batch.CatalogHash = HashFileOrEmpty(target);
        batch.AppliedDecisions = appliedDecisions;
        batch.OutcomeMessage = $"{appliedDecisions.Count:N0} catalog decision(s) were written. Waiting for the linked rebuild to verify each result.";
        Save();
        return draft;
    }

    public ProviderId GetDraftProvider(string draftId) => _drafts.TryGetValue(draftId, out var draft)
        ? draft.Provider
        : throw new InvalidOperationException("The catalog review draft no longer exists.");

    public void DiscardDraft(string draftId) => _drafts.Remove(draftId);

    public void MarkBuildResult(BuildResult result)
    {
        if (!_batches.TryGetValue(result.Provider, out var batch) ||
            batch.Status is not (CatalogReviewBatchStatus.AppliedAwaitingBuild or CatalogReviewBatchStatus.AppliedBuildFailed)) return;

        if (!result.Succeeded)
        {
            batch.Status = CatalogReviewBatchStatus.AppliedBuildFailed;
            batch.OutcomeMessage = "The catalog YAML was applied, but the linked provider rebuild failed. The staged decisions were retained so they can be verified by the next successful rebuild.";
            Save();
            return;
        }

        var failures = VerifyAppliedOutcome(batch, result);
        if (failures.Count == 0)
        {
            _batches.Remove(result.Provider);
            Save();
            return;
        }

        // Rebase the retained review state onto the result that proved the change
        // ineffective. This keeps the exact failed decisions visible and editable
        // instead of mislabelling the batch as generically stale.
        batch.BaseRunId = result.RunId;
        batch.BaseSessionId = result.SessionId;
        batch.SourceRevision = result.SourceRevision;
        batch.Status = CatalogReviewBatchStatus.AppliedBuildFailed;
        batch.OutcomeMessage = $"The catalog YAML was applied and the database rebuilt, but {failures.Count:N0} staged decision(s) did not take effect: {string.Join("; ", failures.Take(5))}";
        Save();
    }

    public void MarkBuildFailure(ProviderId provider)
    {
        if (!_batches.TryGetValue(provider, out var batch) ||
            batch.Status is not (CatalogReviewBatchStatus.AppliedAwaitingBuild or CatalogReviewBatchStatus.AppliedBuildFailed)) return;
        batch.Status = CatalogReviewBatchStatus.AppliedBuildFailed;
        batch.OutcomeMessage = "The catalog YAML was applied, but the linked provider rebuild did not complete. The staged decisions were retained.";
        Save();
    }

    private static IReadOnlyList<string> VerifyAppliedOutcome(CatalogReviewBatch batch, BuildResult result)
    {
        var failures = new List<string>();
        foreach (var decision in batch.AppliedDecisions)
        {
            var audit = result.CatalogAudits.FirstOrDefault(candidate =>
                DataKeyComparer.Instance.Equals(candidate.TargetKey, decision.TargetKey) &&
                candidate.Disposition == decision.Disposition);
            if (audit is null || audit.Status is CatalogAuditStatus.Orphan or CatalogAuditStatus.Blocked)
            {
                failures.Add($"{decision.TargetKey} was not applied by the rebuilt catalog");
                continue;
            }

            var historicalKey = string.IsNullOrWhiteSpace(decision.HistoricalTargetKey)
                ? decision.TargetKey
                : decision.HistoricalTargetKey;
            if (result.CatalogCoverageRows.Any(row =>
                    DataKeyComparer.Instance.Equals(row.Key, historicalKey) &&
                    row.State is CatalogCoverageState.CatalogOrphan or CatalogCoverageState.UnresolvedCandidate))
            {
                failures.Add($"{historicalKey} remains unresolved after the rebuild");
                continue;
            }

            var expectedStates = decision.Disposition switch
            {
                CatalogDisposition.Selectable => new[]
                {
                    CatalogCoverageState.CatalogedSelectable,
                    CatalogCoverageState.HistoricalSelectable,
                    CatalogCoverageState.AutomaticallyPlayable
                },
                CatalogDisposition.DisplayOnly => [CatalogCoverageState.CatalogedDisplayOnly],
                CatalogDisposition.Unsupported => [CatalogCoverageState.CatalogedUnsupported, CatalogCoverageState.ReviewedExcluded],
                CatalogDisposition.IntentionallyExcluded => [CatalogCoverageState.ReviewedExcluded],
                _ => Array.Empty<CatalogCoverageState>()
            };
            if (expectedStates.Length > 0 && !result.CatalogCoverageRows.Any(row =>
                    (DataKeyComparer.Instance.Equals(row.Key, decision.TargetKey) ||
                     DataKeyComparer.Instance.Equals(row.Key, historicalKey)) &&
                    expectedStates.Contains(row.State)))
                failures.Add($"{historicalKey} did not reach the requested {decision.Disposition} state");
        }
        return failures;
    }

    private CatalogReviewBatch GetOrCreate(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        if (_batches.TryGetValue(run.Provider, out var existing))
        {
            var cleanButObsolete = existing.Decisions.Count == 0 &&
                                    (!existing.BaseRunId.Equals(run.RunId, StringComparison.OrdinalIgnoreCase) ||
                                     !existing.SourceRevision.Equals(SourceRevision(run), StringComparison.OrdinalIgnoreCase) ||
                                     !StringComparer.OrdinalIgnoreCase.Equals(existing.CatalogHash, HashFileOrEmpty(ProviderCatalogPath(workspace, run.Provider))) ||
                                     !StringComparer.OrdinalIgnoreCase.Equals(existing.RulesHash, HashRules(workspace, run.Provider)));
            if (!cleanButObsolete) return existing;
            _batches.Remove(run.Provider);
        }
        var batch = new CatalogReviewBatch
        {
            BatchId = Guid.NewGuid().ToString("N"), Provider = run.Provider,
            BaseRunId = run.RunId, BaseSessionId = run.SessionId,
            SourceRevision = SourceRevision(run),
            CatalogHash = HashFileOrEmpty(ProviderCatalogPath(workspace, run.Provider)),
            RulesHash = HashRules(workspace, run.Provider),
            Status = CatalogReviewBatchStatus.Clean
        };
        _batches[run.Provider] = batch;
        Save();
        return batch;
    }

    private static void EnsureCurrent(CatalogReviewBatch batch, ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        if (string.IsNullOrWhiteSpace(run.CatalogDigest) ||
            !StringComparer.OrdinalIgnoreCase.Equals(run.CatalogDigest, CurrentCatalogDigest(workspace, run.Provider)))
            throw new InvalidOperationException("This build result used older catalog or coverage evidence. Rebuild this provider before reviewing it.");
        if (!batch.BaseRunId.Equals(run.RunId, StringComparison.OrdinalIgnoreCase) ||
            !batch.SourceRevision.Equals(SourceRevision(run), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This catalog review batch belongs to an older provider source/run. Discard it and review the latest build.");
        if (!StringComparer.OrdinalIgnoreCase.Equals(batch.CatalogHash, HashFileOrEmpty(ProviderCatalogPath(workspace, run.Provider))))
            throw new InvalidOperationException("The provider catalog changed after this batch was created. Rebuild before continuing.");
        if (!StringComparer.OrdinalIgnoreCase.Equals(batch.RulesHash, HashRules(workspace, run.Provider)))
            throw new InvalidOperationException("The provider rules changed after this batch was created. Rebuild before continuing.");
        var currentSourceRevision = OmniSourceGuard.ReadSourceRevision(ProviderSourceDirectory(workspace, run.Provider));
        if (string.IsNullOrWhiteSpace(currentSourceRevision) ||
            !batch.SourceRevision.Equals(currentSourceRevision, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The Omni provider source changed or is unavailable after this batch was created. Rebuild before continuing.");
    }

    private static CatalogReviewBatchView CreateView(CatalogReviewBatch batch, ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        var catalogStale = !StringComparer.OrdinalIgnoreCase.Equals(batch.CatalogHash, HashFileOrEmpty(ProviderCatalogPath(workspace, run.Provider)));
        var rulesStale = !StringComparer.OrdinalIgnoreCase.Equals(batch.RulesHash, HashRules(workspace, run.Provider));
        var runStale = !batch.BaseRunId.Equals(run.RunId, StringComparison.OrdinalIgnoreCase) ||
                       !batch.SourceRevision.Equals(SourceRevision(run), StringComparison.OrdinalIgnoreCase);
        var currentSourceRevision = OmniSourceGuard.ReadSourceRevision(ProviderSourceDirectory(workspace, run.Provider));
        var sourceStale = string.IsNullOrWhiteSpace(currentSourceRevision) ||
                          !batch.SourceRevision.Equals(currentSourceRevision, StringComparison.OrdinalIgnoreCase);
        var currentCatalogDigest = CurrentCatalogDigest(workspace, run.Provider);
        var runCatalogStale = string.IsNullOrWhiteSpace(run.CatalogDigest) ||
                              !StringComparer.OrdinalIgnoreCase.Equals(run.CatalogDigest, currentCatalogDigest);
        var stale = catalogStale || rulesStale || runStale || sourceStale || runCatalogStale;
        var resolvedKeys = stale
            ? new HashSet<string>(DataKeyComparer.Instance)
            : ExpandDecisions(run, batch).Select(row => row.TargetKey).ToHashSet(DataKeyComparer.Instance);
        var unresolved = run.CatalogCoverageRows.Count(row => row.State == CatalogCoverageState.UnresolvedCandidate && !resolvedKeys.Contains(row.Key));
        return new CatalogReviewBatchView
        {
            BatchId = batch.BatchId, Provider = batch.Provider, BaseRunId = batch.BaseRunId,
            SourceRevision = batch.SourceRevision, Status = batch.Status,
            DirtyCount = batch.Decisions.Count, UnresolvedCount = unresolved,
            Stale = stale,
            Message = !string.IsNullOrWhiteSpace(batch.OutcomeMessage) ? batch.OutcomeMessage
                : runCatalogStale ? "This build result used older catalog or coverage evidence. Rebuild this provider; its old counts are hidden."
                : catalogStale ? "The provider catalog changed after this batch was created."
                : rulesStale ? "Provider rules changed after this batch was created."
                : runStale ? "This batch belongs to an older provider source/run."
                : sourceStale ? "The Omni provider source changed or is unavailable after this batch was created." : string.Empty,
            Decisions = stale ? [] : batch.Decisions.Values.OrderBy(row => row.TargetKey, StringComparer.OrdinalIgnoreCase).ToArray()
        };
    }

    private static string CurrentCatalogDigest(WorkspaceSettings workspace, ProviderId provider)
    {
        try
        {
            return ProviderCatalog.Load(workspace.CatalogDirectory, provider).Digest;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static IReadOnlyList<CatalogReviewDecisionEntry> ExpandDecisions(ProviderRunSnapshot run, CatalogReviewBatch batch)
    {
        var result = new Dictionary<string, CatalogReviewDecisionEntry>(DataKeyComparer.Instance);
        foreach (var decision in batch.Decisions.Values.Where(row => !row.ItemOverride))
        {
            // A family approval expands only the currently unresolved children. Existing exact
            // catalog entries remain authoritative unless the maintainer edits that item directly.
            foreach (var row in run.CatalogCoverageRows.Where(row =>
                         row.GroupKey.Equals(decision.GroupKey, StringComparison.OrdinalIgnoreCase) &&
                         row.State == CatalogCoverageState.UnresolvedCandidate))
                result[row.Key] = decision with
                {
                    TargetKey = row.Key,
                    SourcePath = row.SourcePath,
                    SourceHash = row.SourceHash
                };
        }
        foreach (var decision in batch.Decisions.Values.Where(row => row.ItemOverride))
        {
            var reviewKey = string.IsNullOrWhiteSpace(decision.HistoricalTargetKey)
                ? decision.TargetKey
                : decision.HistoricalTargetKey;
            var row = run.CatalogCoverageRows.FirstOrDefault(candidate =>
                DataKeyComparer.Instance.Equals(candidate.Key, reviewKey));
            var usesReplacement = !string.IsNullOrWhiteSpace(decision.HistoricalTargetKey) &&
                                  !DataKeyComparer.Instance.Equals(decision.TargetKey, decision.HistoricalTargetKey);
            var sourceRow = usesReplacement
                ? run.CatalogCoverageRows.FirstOrDefault(candidate => DataKeyComparer.Instance.Equals(candidate.Key, decision.TargetKey))
                : row;
            var importedSource = usesReplacement
                ? run.ImportedPowerChoices.FirstOrDefault(candidate => DataKeyComparer.Instance.Equals(candidate.Key, decision.TargetKey))
                : null;
            result[reviewKey] = sourceRow is not null
                ? decision with { SourcePath = sourceRow.SourcePath, SourceHash = sourceRow.SourceHash }
                : importedSource is not null
                    ? decision with { SourcePath = importedSource.SourcePath, SourceHash = importedSource.SourceHash }
                    : decision;
        }
        return result.Values.ToArray();
    }

    private static void ValidateSourceGuards(
        IEnumerable<CatalogReviewDecisionEntry> decisions,
        ProviderId provider,
        WorkspaceSettings workspace)
    {
        var sourceDirectory = ProviderSourceDirectory(workspace, provider);
        foreach (var decision in decisions)
        {
            if (!string.IsNullOrWhiteSpace(decision.HistoricalTargetKey) &&
                DataKeyComparer.Instance.Equals(decision.TargetKey, decision.HistoricalTargetKey))
                continue;
            if (string.IsNullOrWhiteSpace(decision.SourcePath) || string.IsNullOrWhiteSpace(decision.SourceHash))
                throw new InvalidOperationException($"Catalog decision '{decision.TargetKey}' has no Omni source guard. Rebuild before continuing.");
            var currentHash = OmniSourceGuard.ComputeHash(sourceDirectory, decision.SourcePath);
            if (!StringComparer.OrdinalIgnoreCase.Equals(currentHash, decision.SourceHash))
                throw new InvalidOperationException($"Omni source for '{decision.TargetKey}' changed after this review began. Rebuild before applying the catalog change.");
        }
    }

    private static void ValidateDecision(ProviderRunSnapshot run, CatalogDecisionRequest request)
    {
        if (request.Disposition is not (CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly or CatalogDisposition.Unsupported or CatalogDisposition.IntentionallyExcluded or CatalogDisposition.DependencyOnly))
            throw new ArgumentException("Choose Selectable, Display Only, Unsupported, Intentionally Excluded, or Dependency Only.");
        if ((request.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly) == (request.Surface == PlannerSurface.Unspecified))
            throw new ArgumentException("A planner surface is required exactly for Selectable and Display Only decisions.");
        if (string.IsNullOrWhiteSpace(request.Reason)) throw new ArgumentException("Explain why this catalog treatment is correct.");
        // Supporting historical/Omni evidence is sufficient to stage a draft decision.
        // Release completion remains strict: Prepare keeps the catalog in Draft until
        // every player-facing decision has acquisition-authoritative evidence.

        if (request.ItemOverride)
        {
            var reviewKey = string.IsNullOrWhiteSpace(request.HistoricalTargetKey)
                ? request.TargetKey
                : request.HistoricalTargetKey;
            var row = run.CatalogCoverageRows.FirstOrDefault(candidate => DataKeyComparer.Instance.Equals(candidate.Key, reviewKey))
                      ?? throw new ArgumentException("The selected catalog record is no longer part of this provider run.");
            if (!IsEditable(row.State)) throw new ArgumentException($"{row.State} records are evidence-only and cannot be made player-facing from this view.");
            if (row.State == CatalogCoverageState.CatalogOrphan)
            {
                if (string.IsNullOrWhiteSpace(request.HistoricalTargetKey) ||
                    !DataKeyComparer.Instance.Equals(request.HistoricalTargetKey, row.Key))
                    throw new ArgumentException("Historical parity decisions must preserve the exact old master identity.");
                var authoritative = request.Evidence.Any(item => item.IsAcquisitionAuthoritative &&
                                                                  !string.IsNullOrWhiteSpace(item.Reference) &&
                                                                  !string.IsNullOrWhiteSpace(item.Note));
                if (!authoritative)
                    throw new ArgumentException("Mapping or retiring a legacy selection requires server-source, official-provider, or recorded-live evidence.");
                if (request.Disposition is CatalogDisposition.IntentionallyExcluded or CatalogDisposition.Unsupported)
                {
                    if (!DataKeyComparer.Instance.Equals(request.TargetKey, row.Key))
                        throw new ArgumentException("A historical retirement must retain the old identity as its catalog target.");
                }
                else
                {
                    if (request.Disposition is not (CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly) ||
                        DataKeyComparer.Instance.Equals(request.TargetKey, row.Key))
                        throw new ArgumentException("Enter a different exact current power key for the historical replacement.");
                    var replacement = run.ImportedPowerChoices.FirstOrDefault(candidate =>
                        DataKeyComparer.Instance.Equals(candidate.Key, request.TargetKey));
                    if (replacement is null)
                        throw new ArgumentException($"Replacement target '{request.TargetKey}' is not an exact current provider power in this build.");
                }
            }
            if (row.State == CatalogCoverageState.DiscoveredProviderCandidate)
            {
                if (request.Disposition is not (CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly))
                    throw new ArgumentException("A new provider discovery is omitted by default. It can only be promoted as Selectable or Display Only.");
                if (!request.Evidence.Any(item => item.IsAcquisitionAuthoritative &&
                                                  !string.IsNullOrWhiteSpace(item.Reference) &&
                                                  !string.IsNullOrWhiteSpace(item.Note)))
                    throw new ArgumentException("Adding a provider discovery requires server-source, official-provider, or recorded-live evidence with a reference and note.");
            }
            if ((row.State is CatalogCoverageState.OutsidePlayerScope or CatalogCoverageState.HiddenDependency) &&
                (request.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly) &&
                !request.Evidence.Any(item => item.IsAcquisitionAuthoritative &&
                                              !string.IsNullOrWhiteSpace(item.Reference) &&
                                              !string.IsNullOrWhiteSpace(item.Note)))
                throw new ArgumentException(
                    "Making an outside-scope or dependency-only power player-facing requires server-source, official-provider, or recorded-live acquisition evidence with a reference and note.");
        }
        else if (!run.CatalogCoverageRows.Any(row =>
                     row.GroupKey.Equals(request.GroupKey, StringComparison.OrdinalIgnoreCase) &&
                     row.State == CatalogCoverageState.UnresolvedCandidate))
        {
            throw new ArgumentException("The selected catalog family has no unresolved records to review. Edit an existing catalog entry individually instead.");
        }
    }

    private static List<CatalogEvidence> NormalizeDecisionEvidence(
        ProviderRunSnapshot run,
        CatalogDecisionRequest request)
    {
        var supplied = request.Evidence
            .Where(item => !string.IsNullOrWhiteSpace(item.Reference) || !string.IsNullOrWhiteSpace(item.Note))
            .ToArray();
        if (supplied.Any(item => string.IsNullOrWhiteSpace(item.Reference) || string.IsNullOrWhiteSpace(item.Note)))
            throw new ArgumentException("An evidence entry must contain both a reference and a note, or be left empty.");
        if (supplied.Length > 0) return supplied.Select(CloneEvidence).ToList();

        var reviewKey = string.IsNullOrWhiteSpace(request.HistoricalTargetKey)
            ? request.TargetKey
            : request.HistoricalTargetKey;
        var row = request.ItemOverride
            ? run.CatalogCoverageRows.FirstOrDefault(candidate =>
                DataKeyComparer.Instance.Equals(candidate.Key, reviewKey))
            : null;
        if (row is not null && !string.IsNullOrWhiteSpace(row.SourcePath))
        {
            return
            [
                new CatalogEvidence
                {
                    Kind = CatalogEvidenceKind.OmniClient,
                    Reference = row.SourcePath,
                    Revision = SourceRevision(run),
                    Locator = row.Key,
                    Note = "The current Omni export confirms this exact mechanics record. Acquisition evidence has not yet been reviewed."
                }
            ];
        }

        return
        [
            new CatalogEvidence
            {
                Kind = CatalogEvidenceKind.MaintainerAnalysis,
                Reference = $"mids://catalog-review/{run.Provider.ToString().ToLowerInvariant()}/{run.RunId}",
                Revision = SourceRevision(run),
                Locator = request.TargetKey,
                Note = "Maintainer staged a planner presentation decision. Acquisition evidence has not yet been reviewed."
            }
        ];
    }

    private ProviderCatalogFile ReadCatalogFile(string path, ProviderId provider)
    {
        if (!File.Exists(path)) return new ProviderCatalogFile { Provider = provider.ToString().ToLowerInvariant(), CatalogRevision = 1 };
        using var reader = File.OpenText(path);
        var file = _deserializer.Deserialize<ProviderCatalogFile>(reader) ?? new ProviderCatalogFile();
        if (!file.Provider.Equals(provider.ToString(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Provider catalog declares '{file.Provider}', expected {provider}.");
        return file;
    }

    private static bool IsEditable(CatalogCoverageState state) => state is CatalogCoverageState.UnresolvedCandidate or
        CatalogCoverageState.DiscoveredProviderCandidate or
        CatalogCoverageState.OutsidePlayerScope or
        CatalogCoverageState.HiddenDependency or
        CatalogCoverageState.CatalogedSelectable or CatalogCoverageState.CatalogedDisplayOnly or
        CatalogCoverageState.CatalogedUnsupported or CatalogCoverageState.ReviewedExcluded or
        CatalogCoverageState.CatalogOrphan;

    private static string CreateCatalogId(ProviderId provider, string targetKey, string historicalTargetKey) =>
        string.IsNullOrWhiteSpace(historicalTargetKey) || DataKeyComparer.Instance.Equals(targetKey, historicalTargetKey)
            ? $"catalog:{provider.ToString().ToLowerInvariant()}:{DataKey.Parse(targetKey).Identity}"
            : $"catalog:{provider.ToString().ToLowerInvariant()}:replacement:{DataKey.Parse(historicalTargetKey).Identity}:{DataKey.Parse(targetKey).Identity}";

    private static CatalogEvidence CloneEvidence(CatalogEvidence evidence) => new()
    {
        Kind = evidence.Kind, Reference = evidence.Reference.Trim(), Revision = evidence.Revision.Trim(),
        Locator = evidence.Locator.Trim(), Note = evidence.Note.Trim()
    };

    private static string HashDecisions(IEnumerable<CatalogReviewDecisionEntry> decisions)
    {
        var canonical = decisions
            .OrderBy(decision => decision.TargetKey, DataKeyComparer.Instance)
            .Select(decision => new
            {
                decision.TargetKey,
                decision.HistoricalTargetKey,
                decision.GroupKey,
                decision.ItemOverride,
                decision.Disposition,
                decision.Surface,
                decision.Audience,
                decision.DisplayGroup,
                decision.Order,
                decision.Reason,
                decision.SourcePath,
                decision.SourceHash,
                Evidence = decision.Evidence.Select(evidence => new
                {
                    evidence.Kind,
                    evidence.Reference,
                    evidence.Revision,
                    evidence.Locator,
                    evidence.Note
                }).ToArray()
            })
            .ToArray();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(canonical, DashboardProtocol.JsonOptions);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static void WriteCatalogAtomically(string target, string yaml, ProviderId provider)
    {
        WorkspaceSettings.EnsureDurableCatalogDirectory(Path.GetDirectoryName(target)!);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, yaml);
            ValidateCatalogText(yaml, provider, Path.GetDirectoryName(target));
            File.Move(temporary, target, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void ValidateCatalogText(string yaml, ProviderId provider, string? evidenceSourceDirectory = null)
    {
        var validationDirectory = Path.Combine(Path.GetTempPath(), $"mrb-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(validationDirectory);
        try
        {
            if (!string.IsNullOrWhiteSpace(evidenceSourceDirectory))
            {
                CopyEvidenceDirectory(Path.Combine(evidenceSourceDirectory, "Evidence"), Path.Combine(validationDirectory, "Evidence"));
                CopyEvidenceDirectory(Path.Combine(evidenceSourceDirectory, "Baselines"), Path.Combine(validationDirectory, "Baselines"));
            }
            File.WriteAllText(Path.Combine(validationDirectory, $"{provider.ToString().ToLowerInvariant()}.yaml"), yaml);
            _ = ProviderCatalog.Load(validationDirectory, provider);
        }
        finally
        {
            if (Directory.Exists(validationDirectory)) Directory.Delete(validationDirectory, true);
        }
    }

    private static void CopyEvidenceDirectory(string source, string destination)
    {
        if (!Directory.Exists(source)) return;
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.TopDirectoryOnly))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
    }

    private static string SourceRevision(ProviderRunSnapshot run) => run.SourceRevision;
    private static string ProviderSourceDirectory(WorkspaceSettings workspace, ProviderId provider)
    {
        var providerFolder = provider == ProviderId.Thunderspy ? "ThunderSpy" : provider.ToString();
        var source = Path.Combine(Path.GetFullPath(workspace.SourceRoot), providerFolder, "current");
        return Directory.Exists(source)
            ? source
            : Path.Combine(Path.GetFullPath(workspace.SourceRoot), provider.ToString(), "current");
    }
    private static string ProviderCatalogPath(WorkspaceSettings workspace, ProviderId provider) => Path.Combine(Path.GetFullPath(workspace.CatalogDirectory), $"{provider.ToString().ToLowerInvariant()}.yaml");
    private static string ProviderRulePath(WorkspaceSettings workspace, ProviderId provider) => Path.Combine(Path.GetFullPath(workspace.RulesDirectory), $"{provider.ToString().ToLowerInvariant()}.yaml");
    private static string RootWithSeparator(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    private static string HashFileOrEmpty(string path) => File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() : string.Empty;
    private static string HashRules(WorkspaceSettings workspace, ProviderId provider)
    {
        var shared = Path.Combine(Path.GetFullPath(workspace.RulesDirectory), "shared.yaml");
        var providerRule = ProviderRulePath(workspace, provider);
        var input = $"shared:{HashFileOrEmpty(shared)}\nprovider:{HashFileOrEmpty(providerRule)}";
        return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
    }
    private static string DefaultStoragePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MidsReborn", "DatabaseBuilder", "PendingReviews", "v3", "catalog-review-batches.json.gz");

    private void Load()
    {
        try
        {
            if (!File.Exists(_storagePath)) return;
            using var file = File.OpenRead(_storagePath);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            var state = JsonSerializer.Deserialize<CatalogReviewBatchState>(gzip, DashboardProtocol.JsonOptions);
            if (state?.SchemaVersion != SchemaVersion) return;
            foreach (var batch in state.Batches)
            {
                batch.Decisions = new Dictionary<string, CatalogReviewDecisionEntry>(batch.Decisions, StringComparer.OrdinalIgnoreCase);
                _batches[batch.Provider] = batch;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            _batches.Clear();
        }
    }

    private void Save()
    {
        var directory = Path.GetDirectoryName(_storagePath)!;
        Directory.CreateDirectory(directory);
        var temporary = $"{_storagePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var gzip = new GZipStream(file, CompressionLevel.SmallestSize))
                JsonSerializer.Serialize(gzip, new CatalogReviewBatchState { Batches = _batches.Values.ToList() }, DashboardProtocol.JsonOptions);
            File.Move(temporary, _storagePath, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

internal enum CatalogReviewBatchStatus { Clean, Staged, AppliedAwaitingBuild, Applied, AppliedBuildFailed }

internal sealed class CatalogReviewBatch
{
    public string BatchId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
    public string BaseRunId { get; set; } = string.Empty;
    public string BaseSessionId { get; set; } = string.Empty;
    public string SourceRevision { get; set; } = string.Empty;
    public string CatalogHash { get; set; } = string.Empty;
    public string RulesHash { get; set; } = string.Empty;
    public CatalogReviewBatchStatus Status { get; set; }
    public Dictionary<string, CatalogReviewDecisionEntry> Decisions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<CatalogReviewDecisionEntry> AppliedDecisions { get; set; } = [];
    public string OutcomeMessage { get; set; } = string.Empty;
}

internal sealed record CatalogReviewDecisionEntry
{
    public string TargetKey { get; init; } = string.Empty;
    public string HistoricalTargetKey { get; init; } = string.Empty;
    public string GroupKey { get; init; } = string.Empty;
    public bool ItemOverride { get; init; }
    public CatalogDisposition Disposition { get; init; }
    public PlannerSurface Surface { get; init; }
    public CatalogAudience Audience { get; init; }
    public string DisplayGroup { get; init; } = string.Empty;
    public int Order { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public List<CatalogEvidence> Evidence { get; init; } = [];
    public DateTimeOffset StagedAtUtc { get; init; }
}

internal sealed class CatalogReviewBatchView
{
    public string BatchId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
    public string BaseRunId { get; set; } = string.Empty;
    public string SourceRevision { get; set; } = string.Empty;
    public CatalogReviewBatchStatus Status { get; set; }
    public int DirtyCount { get; set; }
    public int UnresolvedCount { get; set; }
    public bool Stale { get; set; }
    public string Message { get; set; } = string.Empty;
    public IReadOnlyList<CatalogReviewDecisionEntry> Decisions { get; set; } = [];
}

internal sealed class CatalogReviewBatchDraft
{
    public string Id { get; set; } = string.Empty;
    public string BatchId { get; set; } = string.Empty;
    public string SourceSessionId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
    public string TargetFile { get; set; } = string.Empty;
    public string Before { get; set; } = string.Empty;
    public string After { get; set; } = string.Empty;
    public string DecisionDigest { get; set; } = string.Empty;
    public string DraftKind { get; set; } = "CatalogReviewBatch";
}

internal sealed class CatalogReviewBatchState
{
    public int SchemaVersion { get; set; } = SchemaVersionValue;
    public List<CatalogReviewBatch> Batches { get; set; } = [];
    private const int SchemaVersionValue = 3;
}
