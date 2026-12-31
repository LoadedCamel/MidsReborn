using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class LegacyReviewBatchService
{
    private const int SchemaVersion = 1;
    private readonly Dictionary<string, LegacyReviewBatchDraft> _drafts = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _storagePath;
    private LegacyReviewBatch? _batch;
    private readonly ISerializer _serializer = new SerializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections)
        .Build();
    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    public LegacyReviewBatchService(string? storagePath = null)
    {
        _storagePath = string.IsNullOrWhiteSpace(storagePath) ? DefaultStoragePath : Path.GetFullPath(storagePath);
        Load();
    }

    public LegacyReviewBatchView Get(ProviderRunSnapshot run, WorkspaceSettings workspace) =>
        CreateView(GetOrCreate(run, workspace), run, workspace);

    public LegacyReviewBatchView Stage(
        ProviderRunSnapshot run,
        WorkspaceSettings workspace,
        LegacyReviewDecisionRequest request)
    {
        EnsureHomecoming(run);
        var batch = GetOrCreate(run, workspace);
        EnsureCurrent(batch, run, workspace);
        var source = FindEntry(run, request);
        if (source.Status != LegacyResolutionStatus.Unresolved)
            throw new InvalidOperationException("Only unresolved compatibility entries need a staged decision.");
        if (source.Applicability == LegacyCompatibilityApplicability.DependencyOnlyNotSerialized)
            throw new InvalidOperationException("This database/dependency row was not serialized as a build choice and needs no mapping decision.");
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new ArgumentException("Explain the evidence for this legacy decision.");
        var normalizedTarget = string.Empty;
        if (!request.IntentionallyUnmapped)
        {
            if (!DataKey.TryParse(request.TargetKey, out var target))
                throw new ArgumentException("An exact stable target key is required for a mapping decision.");
            var expectedKind = source.Kind switch
            {
                LegacyRecordKind.Power => "power",
                LegacyRecordKind.Enhancement => "enhancement",
                LegacyRecordKind.EnhancementSet => "enhancement-set",
                _ => string.Empty
            };
            if (!target.Kind.Equals(expectedKind, StringComparison.Ordinal))
                throw new ArgumentException($"This legacy {source.Kind} row requires a '{expectedKind}:' target key.");
            normalizedTarget = target.Value;
            if (run.Package is null || !File.Exists(run.Package.Path))
                throw new InvalidOperationException("The current provider package is unavailable, so an exact correction cannot be verified.");
            var package = new ProviderPackageReader().ReadAsync(run.Package.Path).GetAwaiter().GetResult();
            if (!package.Records.Any(record => DataKeyComparer.Instance.Equals(record.Key, normalizedTarget)))
                throw new ArgumentException("The target is not present in the current planner package. The legacy lookup table cannot import a database record or make an unrelated power eligible.");
        }

        var identity = Identity(source.Kind, source.StaticIndex, source.LegacyName, source.LegacyFullName);
        batch.Decisions[identity] = new LegacyReviewDecision
        {
            Kind = source.Kind,
            StaticIndex = source.StaticIndex,
            LegacyName = source.LegacyName,
            LegacyFullName = source.LegacyFullName,
            TargetKey = normalizedTarget,
            IntentionallyUnmapped = request.IntentionallyUnmapped,
            Reason = request.Reason.Trim(),
            StagedAtUtc = DateTimeOffset.UtcNow
        };
        batch.Status = LegacyReviewBatchStatus.Staged;
        Save();
        return CreateView(batch, run, workspace);
    }

    public LegacyReviewBatchView Undo(ProviderRunSnapshot run, WorkspaceSettings workspace, LegacyReviewDecisionRequest request)
    {
        var batch = GetOrCreate(run, workspace);
        EnsureCurrent(batch, run, workspace);
        batch.Decisions.Remove(Identity(request.Kind, request.StaticIndex, request.LegacyName, request.LegacyFullName));
        batch.Status = batch.Decisions.Count == 0 ? LegacyReviewBatchStatus.Clean : LegacyReviewBatchStatus.Staged;
        Save();
        return CreateView(batch, run, workspace);
    }

    public LegacyReviewBatchView Discard(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        _batch = null;
        Save();
        return Get(run, workspace);
    }

    public LegacyReviewBatchDraft Prepare(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        var batch = GetOrCreate(run, workspace);
        EnsureCurrent(batch, run, workspace);
        if (batch.Decisions.Count == 0)
            throw new InvalidOperationException("Stage at least one legacy decision before preparing a combined change.");

        var target = ProviderRulePath(workspace);
        var before = File.Exists(target) ? File.ReadAllText(target) : string.Empty;
        var file = ReadRuleFile(target);
        if (string.IsNullOrWhiteSpace(file.Scope)) file.Scope = "homecoming";
        if (!file.Scope.Equals("homecoming", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The Homecoming rule file declares another provider scope.");
        if (string.IsNullOrWhiteSpace(file.LegacyCompatibility.ExpectedSnapshotHash))
            file.LegacyCompatibility.ExpectedSnapshotHash = batch.SnapshotHash;
        if (!file.LegacyCompatibility.ExpectedSnapshotHash.Equals(batch.SnapshotHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The rules target a different LegacyLoadMap snapshot. Rebuild and review the configured snapshot.");

        foreach (var decision in batch.Decisions.Values.OrderBy(DecisionSortKey, StringComparer.OrdinalIgnoreCase))
        {
            file.LegacyCompatibility.Mappings.RemoveAll(mapping =>
                Identity(mapping.Kind, mapping.StaticIndex, mapping.LegacyName, mapping.LegacyFullName)
                    .Equals(Identity(decision.Kind, decision.StaticIndex, decision.LegacyName, decision.LegacyFullName), StringComparison.OrdinalIgnoreCase));
            file.LegacyCompatibility.Mappings.Add(new LegacyMappingOverrideRule
            {
                Kind = decision.Kind.ToString(),
                StaticIndex = decision.StaticIndex,
                LegacyName = decision.LegacyName,
                LegacyFullName = decision.LegacyFullName,
                TargetKey = decision.TargetKey,
                IntentionallyUnmapped = decision.IntentionallyUnmapped,
                Reason = decision.Reason
            });
        }
        file.LegacyCompatibility.Mappings = file.LegacyCompatibility.Mappings
            .OrderBy(mapping => mapping.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(mapping => mapping.StaticIndex ?? int.MaxValue)
            .ThenBy(mapping => mapping.LegacyFullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(mapping => mapping.LegacyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var after = _serializer.Serialize(file);
        ValidateProspectiveRules(after, workspace);
        var draft = new LegacyReviewBatchDraft
        {
            Id = $"legacy:{Guid.NewGuid():N}",
            DraftKind = "LegacyReviewBatch",
            BatchId = batch.BatchId,
            SourceSessionId = run.SessionId,
            Provider = ProviderId.Homecoming,
            TargetFile = target,
            Before = before,
            After = after,
            DecisionDigest = HashDecisions(batch.Decisions.Values)
        };
        _drafts[draft.Id] = draft;
        return draft;
    }

    public LegacyReviewBatchDraft Approve(string draftId, ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        if (!_drafts.Remove(draftId, out var draft))
            throw new InvalidOperationException("The legacy review draft no longer exists.");
        if (_batch is null || !_batch.BatchId.Equals(draft.BatchId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The staged legacy decisions changed after this preview was prepared.");
        EnsureCurrent(_batch, run, workspace);
        if (!draft.DecisionDigest.Equals(HashDecisions(_batch.Decisions.Values), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The staged legacy decisions changed after preview. Prepare a new combined diff.");

        var target = Path.GetFullPath(draft.TargetFile);
        var rulesRoot = RootWithSeparator(workspace.RulesDirectory);
        if (!target.StartsWith(rulesRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The legacy review target is outside the configured rules workspace.");
        if (!HashFileOrEmpty(target).Equals(_batch.RulesHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Homecoming rules changed after this batch was created. Rebuild before applying it.");
        ValidateProspectiveRules(draft.After, workspace);

        Directory.CreateDirectory(rulesRoot);
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, draft.After);
            File.Move(temporary, target, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        _batch.Status = LegacyReviewBatchStatus.AppliedAwaitingBuild;
        _batch.RulesHash = HashFileOrEmpty(target);
        Save();
        return draft;
    }

    public ProviderId GetDraftProvider(string draftId) => _drafts.ContainsKey(draftId)
        ? ProviderId.Homecoming
        : throw new InvalidOperationException("The legacy review draft no longer exists.");

    public void DiscardDraft(string draftId) => _drafts.Remove(draftId);

    public void MarkBuildResult(bool succeeded)
    {
        if (_batch?.Status != LegacyReviewBatchStatus.AppliedAwaitingBuild) return;
        if (succeeded) _batch = null;
        else _batch.Status = LegacyReviewBatchStatus.AppliedBuildFailed;
        Save();
    }

    private LegacyReviewBatch GetOrCreate(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        EnsureHomecoming(run);
        if (_batch is not null) return _batch;
        var snapshotHash = SnapshotHash(run, workspace);
        _batch = new LegacyReviewBatch
        {
            BatchId = Guid.NewGuid().ToString("N"),
            BaseRunId = run.RunId,
            BaseSessionId = run.SessionId,
            SnapshotHash = snapshotHash,
            SourceRevision = run.SourceRevision,
            RulesHash = HashFileOrEmpty(ProviderRulePath(workspace)),
            Status = LegacyReviewBatchStatus.Clean
        };
        Save();
        return _batch;
    }

    private static LegacyReviewBatchView CreateView(LegacyReviewBatch batch, ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        var stale = !batch.BaseRunId.Equals(run.RunId, StringComparison.OrdinalIgnoreCase) ||
                    !batch.SourceRevision.Equals(run.SourceRevision, StringComparison.OrdinalIgnoreCase) ||
                    !batch.SnapshotHash.Equals(SnapshotHash(run, workspace), StringComparison.OrdinalIgnoreCase) ||
                    !batch.RulesHash.Equals(HashFileOrEmpty(ProviderRulePath(workspace)), StringComparison.OrdinalIgnoreCase);
        return new LegacyReviewBatchView
        {
            BatchId = batch.BatchId,
            Provider = ProviderId.Homecoming,
            BaseRunId = batch.BaseRunId,
            Status = batch.Status,
            DirtyCount = batch.Decisions.Count,
            UnresolvedCount = 0,
            Stale = stale,
            Message = stale ? "The run, Omni revision, legacy snapshot, or Homecoming rules changed after this batch was created." : string.Empty,
            Decisions = batch.Decisions.Values.OrderBy(DecisionSortKey, StringComparer.OrdinalIgnoreCase).ToArray()
        };
    }

    private static void EnsureCurrent(LegacyReviewBatch batch, ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        if (CreateView(batch, run, workspace).Stale)
            throw new InvalidOperationException("This legacy review batch is stale. Discard it and review the latest Homecoming build.");
    }

    private static LegacyCompatibilityAuditEntry FindEntry(ProviderRunSnapshot run, LegacyReviewDecisionRequest request) =>
        run.LegacyCompatibility.FirstOrDefault(entry =>
            entry.Kind == request.Kind && entry.StaticIndex == request.StaticIndex &&
            entry.LegacyName.Equals(request.LegacyName, StringComparison.OrdinalIgnoreCase) &&
            entry.LegacyFullName.Equals(request.LegacyFullName, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException("The selected legacy row is no longer part of the latest Homecoming run.");

    private PlannerRuleFile ReadRuleFile(string path)
    {
        if (!File.Exists(path)) return new PlannerRuleFile { Scope = "homecoming" };
        using var reader = File.OpenText(path);
        return _deserializer.Deserialize<PlannerRuleFile>(reader) ?? new PlannerRuleFile { Scope = "homecoming" };
    }

    private static void ValidateProspectiveRules(string yaml, WorkspaceSettings workspace)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"mrb-legacy-rules-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var shared = Path.Combine(Path.GetFullPath(workspace.RulesDirectory), "shared.yaml");
            if (File.Exists(shared)) File.Copy(shared, Path.Combine(directory, "shared.yaml"));
            File.WriteAllText(Path.Combine(directory, "homecoming.yaml"), yaml);
            _ = PlannerRuleSet.Load(directory, ProviderId.Homecoming);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void EnsureHomecoming(ProviderRunSnapshot run)
    {
        if (run.Provider != ProviderId.Homecoming)
            throw new InvalidOperationException("Legacy compatibility review is Homecoming-specific.");
    }

    private static string SnapshotHash(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        var recorded = run.LegacyCompatibility.Select(entry => entry.SnapshotHash)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return !string.IsNullOrWhiteSpace(recorded)
            ? recorded
            : EmbeddedHomecomingLegacyMapSource.Instance.Sha256;
    }

    private static string Identity(LegacyRecordKind kind, int? index, string name, string fullName) =>
        $"{kind}|{index?.ToString() ?? "set"}|{name.Trim()}|{fullName.Trim()}";
    private static string Identity(string kind, int? index, string name, string fullName) =>
        $"{kind.Trim()}|{index?.ToString() ?? "set"}|{name.Trim()}|{fullName.Trim()}";
    private static string DecisionSortKey(LegacyReviewDecision decision) =>
        $"{decision.Kind}|{decision.StaticIndex?.ToString("D10") ?? "9999999999"}|{decision.LegacyFullName}|{decision.LegacyName}";
    private static string HashDecisions(IEnumerable<LegacyReviewDecision> decisions)
    {
        var canonical = decisions.OrderBy(DecisionSortKey, StringComparer.OrdinalIgnoreCase).ToArray();
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical, DashboardProtocol.JsonOptions))).ToLowerInvariant();
    }
    private static string ProviderRulePath(WorkspaceSettings workspace) =>
        Path.Combine(Path.GetFullPath(workspace.RulesDirectory), "homecoming.yaml");
    private static string RootWithSeparator(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    private static string HashFileOrEmpty(string path) => File.Exists(path)
        ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()
        : string.Empty;
    private static string DefaultStoragePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MidsReborn", "DatabaseBuilder", "PendingReviews", "v2", "legacy-review-batches.json.gz");

    private void Load()
    {
        try
        {
            if (!File.Exists(_storagePath)) return;
            using var file = File.OpenRead(_storagePath);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            var state = JsonSerializer.Deserialize<LegacyReviewBatchState>(gzip, DashboardProtocol.JsonOptions);
            if (state?.SchemaVersion == SchemaVersion) _batch = state.Batch;
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidDataException)
        {
            _batch = null;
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
                JsonSerializer.Serialize(gzip, new LegacyReviewBatchState { SchemaVersion = SchemaVersion, Batch = _batch }, DashboardProtocol.JsonOptions);
            File.Move(temporary, _storagePath, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

internal enum LegacyReviewBatchStatus { Clean, Staged, AppliedAwaitingBuild, AppliedBuildFailed }

internal sealed class LegacyReviewBatch
{
    public string BatchId { get; set; } = string.Empty;
    public string BaseRunId { get; set; } = string.Empty;
    public string BaseSessionId { get; set; } = string.Empty;
    public string SnapshotHash { get; set; } = string.Empty;
    public string SourceRevision { get; set; } = string.Empty;
    public string RulesHash { get; set; } = string.Empty;
    public LegacyReviewBatchStatus Status { get; set; }
    public Dictionary<string, LegacyReviewDecision> Decisions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class LegacyReviewDecision
{
    public LegacyRecordKind Kind { get; set; }
    public int? StaticIndex { get; set; }
    public string LegacyName { get; set; } = string.Empty;
    public string LegacyFullName { get; set; } = string.Empty;
    public string TargetKey { get; set; } = string.Empty;
    public bool IntentionallyUnmapped { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset StagedAtUtc { get; set; }
}

internal sealed class LegacyReviewBatchView
{
    public string BatchId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
    public string BaseRunId { get; set; } = string.Empty;
    public LegacyReviewBatchStatus Status { get; set; }
    public int DirtyCount { get; set; }
    public int UnresolvedCount { get; set; }
    public bool Stale { get; set; }
    public string Message { get; set; } = string.Empty;
    public IReadOnlyList<LegacyReviewDecision> Decisions { get; set; } = [];
}

internal sealed class LegacyReviewBatchDraft
{
    public string Id { get; set; } = string.Empty;
    public string DraftKind { get; set; } = "LegacyReviewBatch";
    public string BatchId { get; set; } = string.Empty;
    public string SourceSessionId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
    public string TargetFile { get; set; } = string.Empty;
    public string Before { get; set; } = string.Empty;
    public string After { get; set; } = string.Empty;
    public string DecisionDigest { get; set; } = string.Empty;
}

internal sealed class LegacyReviewBatchState
{
    public int SchemaVersion { get; set; }
    public LegacyReviewBatch? Batch { get; set; }
}

internal sealed class LegacyReviewDecisionRequest
{
    public string RunId { get; set; } = string.Empty;
    public LegacyRecordKind Kind { get; set; }
    public int? StaticIndex { get; set; }
    public string LegacyName { get; set; } = string.Empty;
    public string LegacyFullName { get; set; } = string.Empty;
    public string TargetKey { get; set; } = string.Empty;
    public bool IntentionallyUnmapped { get; set; }
    public string Reason { get; set; } = string.Empty;
}
