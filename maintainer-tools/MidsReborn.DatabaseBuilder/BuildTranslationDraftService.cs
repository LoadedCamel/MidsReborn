using System.Security.Cryptography;
using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class BuildTranslationDraftService
{
    private readonly Dictionary<string, BuildTranslationDraft> _drafts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ProviderId, BuildTranslationBatchState> _batches = [];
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

    public BuildTranslationDraft Prepare(
        ProviderRunSnapshot run,
        WorkspaceSettings workspace,
        BuildTranslationDecisionRequest request)
    {
        Stage(run, workspace, request);
        return PrepareStaged(run, workspace);
    }

    public BuildTranslationBatchSnapshot GetBatch(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        if (!_batches.TryGetValue(run.Provider, out var batch))
            return BuildTranslationBatchSnapshot.Empty(run);
        return ToSnapshot(batch, run, workspace);
    }

    public BuildTranslationBatchSnapshot Stage(
        ProviderRunSnapshot run,
        WorkspaceSettings workspace,
        BuildTranslationDecisionRequest request)
    {
        var normalized = ValidateAndNormalize(run, request);
        var targetFile = TargetFile(run.Provider, workspace);
        var currentHash = HashFileOrEmpty(targetFile);
        if (_batches.TryGetValue(run.Provider, out var existingBatch) &&
            (existingBatch.SourceRunId != run.RunId || !existingBatch.ExpectedRulesHash.Equals(currentHash, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The provisional translation batch is stale. Discard it before staging against this provider run.");

        var decisions = existingBatch?.Decisions.ToList() ?? [];
        decisions.RemoveAll(candidate => SameIdentity(candidate, normalized) ||
                                         (!string.IsNullOrWhiteSpace(normalized.Id) && CurrentId(candidate) == normalized.Id));
        decisions.Add(normalized);
        _ = CreateProspective(run, workspace, decisions);

        var batch = existingBatch ?? new BuildTranslationBatchState
        {
            SourceSessionId = run.SessionId,
            SourceRunId = run.RunId,
            Provider = run.Provider,
            ExpectedRulesHash = currentHash
        };
        batch.Decisions.Clear();
        batch.Decisions.AddRange(decisions.OrderBy(item => item.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ReferenceType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.StaticIndex ?? int.MaxValue)
            .ThenBy(item => item.LegacyUid, StringComparer.OrdinalIgnoreCase));
        _batches[run.Provider] = batch;
        return ToSnapshot(batch, run, workspace);
    }

    public void DiscardBatch(ProviderId provider) => _batches.Remove(provider);

    public BuildTranslationBatchSnapshot RemoveStaged(
        ProviderRunSnapshot run,
        WorkspaceSettings workspace,
        string provisionalId)
    {
        if (!_batches.TryGetValue(run.Provider, out var batch))
            return BuildTranslationBatchSnapshot.Empty(run);
        if (ToSnapshot(batch, run, workspace).IsStale)
            throw new InvalidOperationException("The provisional translation batch is stale. Discard it before making further changes.");
        batch.Decisions.RemoveAll(item => CurrentId(item).Equals(provisionalId, StringComparison.OrdinalIgnoreCase));
        if (batch.Decisions.Count == 0)
        {
            _batches.Remove(run.Provider);
            return BuildTranslationBatchSnapshot.Empty(run);
        }
        return ToSnapshot(batch, run, workspace);
    }

    public BuildTranslationDraft PrepareStaged(ProviderRunSnapshot run, WorkspaceSettings workspace)
    {
        if (!_batches.TryGetValue(run.Provider, out var batch) || batch.Decisions.Count == 0)
            throw new InvalidOperationException("There are no provisional build translations to review.");
        var snapshot = ToSnapshot(batch, run, workspace);
        if (snapshot.IsStale)
            throw new InvalidOperationException("The provisional translation batch is stale. Discard it and stage the translations against the latest provider output.");

        var prospective = CreateProspective(run, workspace, batch.Decisions);
        var draft = new BuildTranslationDraft
        {
            Id = $"translation:{Guid.NewGuid():N}",
            DraftKind = "BuildTranslation",
            SourceSessionId = run.SessionId,
            SourceRunId = run.RunId,
            Provider = run.Provider,
            TargetFile = prospective.TargetFile,
            Before = prospective.Before,
            After = prospective.After,
            ExpectedRulesHash = prospective.ExpectedRulesHash
        };
        _drafts[draft.Id] = draft;
        return draft;
    }

    private BuildTranslationDecisionRequest ValidateAndNormalize(
        ProviderRunSnapshot run,
        BuildTranslationDecisionRequest request)
    {
        if (run.Provider == ProviderId.Unknown) throw new InvalidOperationException("Select a provider run first.");
        if (request.Provider != run.Provider) throw new InvalidOperationException("The translation provider does not match the selected run.");
        if (!Enum.TryParse<LegacyRecordKind>(request.Kind, true, out var kind) || kind == LegacyRecordKind.Unknown)
            throw new ArgumentException("Choose Power, Enhancement, or Enhancement Set.");
        if (!Enum.TryParse<LegacyBuildReferenceType>(request.ReferenceType, true, out var referenceType) || referenceType == LegacyBuildReferenceType.Unknown)
            throw new ArgumentException("Choose an indexed or UID character-build reference.");
        if (referenceType == LegacyBuildReferenceType.Index && (!request.StaticIndex.HasValue || request.StaticIndex.Value < 0))
            throw new ArgumentException("An indexed translation requires a non-negative old static index.");
        if (referenceType != LegacyBuildReferenceType.Index && request.StaticIndex.HasValue)
            throw new ArgumentException("A UID translation must not contain a static index.");
        if (referenceType != LegacyBuildReferenceType.Display && string.IsNullOrWhiteSpace(request.LegacyUid))
            throw new ArgumentException("Enter the exact old UID stored by the character build.");
        if (referenceType == LegacyBuildReferenceType.Display && string.IsNullOrWhiteSpace(request.SavedReference))
            throw new ArgumentException("Enter the exact enhancement text stored by the character build; it may differ from the historical database display.");
        if (string.IsNullOrWhiteSpace(request.Reason)) throw new ArgumentException("Explain why this character-build translation change is required.");
        // A stale reviewed rule must remain removable even when its historical
        // evidence disappeared. Approval still checks the exact rule identity
        // against the current YAML and validates the entire prospective file.
        if (request.Remove)
            return new BuildTranslationDecisionRequest
            {
                RunId = run.RunId, Provider = run.Provider, Id = request.Id.Trim(),
                Kind = kind.ToString(), ReferenceType = referenceType.ToString(),
                StaticIndex = referenceType == LegacyBuildReferenceType.Index ? request.StaticIndex : null,
                LegacyUid = referenceType == LegacyBuildReferenceType.Display ? string.Empty : request.LegacyUid.Trim(),
                LegacyDisplayName = request.LegacyDisplayName.Trim(),
                SavedReference = referenceType == LegacyBuildReferenceType.Display ? request.SavedReference.Trim() : string.Empty,
                SourceId = request.SourceId.Trim(), Reason = request.Reason.Trim(),
                OverrideExisting = true, Remove = true
            };
        HistoricalTranslationSource? source = null;
        HistoricalTranslationIdentity? historicalIdentity = null;
        if (!string.IsNullOrWhiteSpace(request.SourceId))
        {
            source = HistoricalTranslationCatalog.GetSources(run.Provider)
                .SingleOrDefault(item => item.Id.Equals(request.SourceId, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("Select a source from the historical issue queue.");
            if (string.IsNullOrWhiteSpace(request.LegacyDisplayName))
                throw new ArgumentException("A scoped decision must include the old displayed meaning.");
            if (referenceType == LegacyBuildReferenceType.Display && kind != LegacyRecordKind.Enhancement)
                throw new ArgumentException("Display-only references are supported only for enhancements.");
            if (!string.IsNullOrWhiteSpace(request.SavedContext))
                throw new ArgumentException("Saved-build context is not yet proven for this source and cannot narrow the rule.");
            var matches = HistoricalTranslationCatalog.ReadIdentities(run.Provider)
                .Where(item => item.Source.Id == source.Id && item.Kind.Equals(kind.ToString(), StringComparison.OrdinalIgnoreCase) &&
                               item.DisplayName.Equals(request.LegacyDisplayName, StringComparison.OrdinalIgnoreCase) &&
                               (referenceType == LegacyBuildReferenceType.Display || item.Uid.Equals(request.LegacyUid, StringComparison.OrdinalIgnoreCase)) &&
                               (referenceType != LegacyBuildReferenceType.Index || item.StaticIndex == request.StaticIndex))
                .Take(2).ToArray();
            if (matches.Length == 0)
                throw new ArgumentException("This exact old identity is absent from the selected historical source.");
            if (matches.Length > 1)
                throw new ArgumentException("This historical reference has more than one identity in that source; leave it unresolved.");
            historicalIdentity = matches[0];
        }
        else if (referenceType == LegacyBuildReferenceType.Display || request.IntentionallyRetired)
            throw new ArgumentException("This decision requires an exact historical source.");
        var normalizedTargetKey = string.Empty;
        var targetHash = string.Empty;
        if (!request.Remove)
        {
            if (!request.IntentionallyRetired)
            {
                if (!DataKey.TryParse(request.TargetKey, out var targetKey)) throw new ArgumentException("Select an exact current target from the database.");
                var expectedKind = KindPrefix(kind);
                if (!targetKey.Kind.Equals(expectedKind, StringComparison.Ordinal))
                    throw new ArgumentException($"This translation requires a '{expectedKind}:' target.");
                if (run.Package is null || !File.Exists(run.Package.Path))
                    throw new InvalidOperationException("The selected run's database output is unavailable.");
                var package = new ProviderPackageReader().ReadAsync(run.Package.Path).GetAwaiter().GetResult();
                var target = package.Records.SingleOrDefault(record => DataKeyComparer.Instance.Equals(record.Key, targetKey.Value))
                    ?? throw new ArgumentException("The selected target is not retained in this provider database.");
                normalizedTargetKey = targetKey.Value;
                targetHash = ScopedBuildTranslation.ComputeTargetIdentityHash(target);
            }
        }

        var range = new List<LegacyBuildTranslationSourceScope>();
        if (source is not null)
        {
            var identity = historicalIdentity!;
            range = HistoricalTranslationCatalog.GetUnchangedRange(run.Provider, source.Id, kind.ToString(),
                    identity.StaticIndex, identity.Uid, identity.DisplayName)
                .Where(item => !item.Id.Equals(source.Id, StringComparison.OrdinalIgnoreCase))
                .Select(item => new LegacyBuildTranslationSourceScope
                {
                    SourceId = item.Id, SourceHash = item.Hash, DatabaseVersion = item.DatabaseVersion
                }).ToList();
        }

        return new BuildTranslationDecisionRequest
        {
            RunId = run.RunId,
            Provider = run.Provider,
            Id = request.Id.Trim(),
            Kind = kind.ToString(),
            ReferenceType = referenceType.ToString(),
            StaticIndex = referenceType == LegacyBuildReferenceType.Index ? request.StaticIndex : null,
            LegacyUid = referenceType == LegacyBuildReferenceType.Display ? string.Empty : request.LegacyUid.Trim(),
            LegacyDisplayName = request.LegacyDisplayName.Trim(),
            SavedReference = referenceType == LegacyBuildReferenceType.Display ? request.SavedReference.Trim() : string.Empty,
            SourceId = source?.Id ?? string.Empty,
            SourceHash = source?.Hash ?? string.Empty,
            DatabaseVersion = source?.DatabaseVersion ?? string.Empty,
            Evidence = source is null ? string.Empty : $"{source.SourceKind}; I12 {source.PowerMhdHash}; EnhDB {source.EnhancementMhdHash}; application/database pairing proven: {source.PairingProven}",
            SavedContext = string.Empty,
            TargetIdentityHash = targetHash,
            SourceRange = range,
            IntentionallyRetired = request.IntentionallyRetired,
            TargetKey = normalizedTargetKey,
            Reason = request.Reason.Trim(),
            OverrideExisting = request.OverrideExisting,
            Remove = request.Remove
        };
    }

    private ProspectiveBuildTranslations CreateProspective(
        ProviderRunSnapshot run,
        WorkspaceSettings workspace,
        IReadOnlyCollection<BuildTranslationDecisionRequest> decisions)
    {
        var targetFile = TargetFile(run.Provider, workspace);
        var before = File.Exists(targetFile) ? File.ReadAllText(targetFile) : string.Empty;
        var file = string.IsNullOrWhiteSpace(before)
            ? new PlannerRuleFile { Scope = run.Provider.ToString().ToLowerInvariant() }
            : _deserializer.Deserialize<PlannerRuleFile>(before) ?? throw new InvalidDataException("The provider rules file is empty.");

        foreach (var request in decisions)
            ApplyDecision(file, run.Provider, request);
        file.LegacyCompatibility.BuildTranslations = file.LegacyCompatibility.BuildTranslations
            .OrderBy(item => item.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ReferenceType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.StaticIndex ?? int.MaxValue)
            .ThenBy(item => item.LegacyUid, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var after = _serializer.Serialize(file);
        ValidateProspective(after, run.Provider, workspace);
        return new ProspectiveBuildTranslations(targetFile, before, after, HashFileOrEmpty(targetFile));
    }

    private static void ApplyDecision(PlannerRuleFile file, ProviderId provider, BuildTranslationDecisionRequest request)
    {
        _ = Enum.TryParse<LegacyRecordKind>(request.Kind, true, out var kind);
        _ = Enum.TryParse<LegacyBuildReferenceType>(request.ReferenceType, true, out var referenceType);
        var normalizedUid = request.LegacyUid.Trim();
        var existing = file.LegacyCompatibility.BuildTranslations.Where(item =>
            item.SourceId.Equals(request.SourceId, StringComparison.OrdinalIgnoreCase) &&
            item.Kind.Equals(kind.ToString(), StringComparison.OrdinalIgnoreCase) &&
            item.ReferenceType.Equals(referenceType.ToString(), StringComparison.OrdinalIgnoreCase) &&
            item.StaticIndex == (referenceType == LegacyBuildReferenceType.Index ? request.StaticIndex : null) &&
            item.LegacyUid.Equals(normalizedUid, StringComparison.OrdinalIgnoreCase) &&
            item.LegacyDisplayName.Equals(request.LegacyDisplayName, StringComparison.OrdinalIgnoreCase) &&
            item.SavedReference.Equals(request.SavedReference, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (request.Remove)
        {
            if (existing.Length == 0)
                throw new InvalidOperationException("That provider override no longer exists in the rules file.");
            if (existing.Length > 1)
                throw new InvalidDataException("The provider rules contain duplicate build translations for this identity.");
            file.LegacyCompatibility.BuildTranslations.Remove(existing[0]);
            return;
        }
        if (existing.Length > 0 && !request.OverrideExisting)
            throw new InvalidOperationException("This provider already has that exact build translation. Choose Override existing to replace it.");
        if (existing.Length > 1)
            throw new InvalidDataException("The provider rules contain duplicate build translations for this identity.");

        file.LegacyCompatibility.BuildTranslations.RemoveAll(item => existing.Contains(item));
        file.LegacyCompatibility.BuildTranslations.Add(new LegacyBuildTranslationRule
        {
            Id = string.IsNullOrWhiteSpace(request.Id) ? CreateId(provider, kind, referenceType, request.StaticIndex, normalizedUid, request.SourceId, request.LegacyDisplayName, request.SavedReference) : request.Id.Trim(),
            Kind = kind.ToString(),
            ReferenceType = referenceType.ToString(),
            StaticIndex = referenceType == LegacyBuildReferenceType.Index ? request.StaticIndex : null,
            LegacyUid = normalizedUid,
            LegacyDisplayName = request.LegacyDisplayName,
            SavedReference = request.SavedReference,
            SourceId = request.SourceId,
            SourceHash = request.SourceHash,
            DatabaseVersion = request.DatabaseVersion,
            Evidence = request.Evidence,
            SavedContext = request.SavedContext,
            TargetIdentityHash = request.TargetIdentityHash,
            SourceRange = request.SourceRange,
            IntentionallyRetired = request.IntentionallyRetired,
            TargetKey = request.TargetKey,
            Reason = request.Reason.Trim(),
            OverrideExisting = request.OverrideExisting
        });
    }

    public BuildTranslationDraft Approve(string draftId, ProviderRunSnapshot latestRun, WorkspaceSettings workspace)
    {
        if (!_drafts.Remove(draftId, out var draft)) throw new InvalidOperationException("The build-translation draft no longer exists.");
        if (latestRun.Provider != draft.Provider || !latestRun.RunId.Equals(draft.SourceRunId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A newer provider build exists. Prepare this translation again against the latest output.");
        EnsureUnderRulesRoot(draft.TargetFile, workspace.RulesDirectory);
        if (!HashFileOrEmpty(draft.TargetFile).Equals(draft.ExpectedRulesHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The provider rules changed after this preview was created.");
        ValidateProspective(draft.After, draft.Provider, workspace);
        Directory.CreateDirectory(Path.GetDirectoryName(draft.TargetFile)!);
        var temporary = $"{draft.TargetFile}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, draft.After);
            File.Move(temporary, draft.TargetFile, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        _batches.Remove(draft.Provider);
        return draft;
    }

    public ProviderId GetDraftProvider(string draftId) => _drafts.TryGetValue(draftId, out var draft)
        ? draft.Provider
        : throw new InvalidOperationException("The build-translation draft no longer exists.");

    public void Discard(string draftId) => _drafts.Remove(draftId);

    private static bool SameIdentity(BuildTranslationDecisionRequest left, BuildTranslationDecisionRequest right) =>
        left.Kind.Equals(right.Kind, StringComparison.OrdinalIgnoreCase) &&
        left.ReferenceType.Equals(right.ReferenceType, StringComparison.OrdinalIgnoreCase) &&
        left.StaticIndex == right.StaticIndex &&
        left.LegacyUid.Equals(right.LegacyUid, StringComparison.OrdinalIgnoreCase) &&
        left.SourceId.Equals(right.SourceId, StringComparison.OrdinalIgnoreCase) &&
        left.LegacyDisplayName.Equals(right.LegacyDisplayName, StringComparison.OrdinalIgnoreCase) &&
        left.SavedReference.Equals(right.SavedReference, StringComparison.OrdinalIgnoreCase);

    private static string CurrentId(BuildTranslationDecisionRequest item) => string.IsNullOrWhiteSpace(item.Id)
        ? CreateId(item.Provider, Enum.Parse<LegacyRecordKind>(item.Kind), Enum.Parse<LegacyBuildReferenceType>(item.ReferenceType), item.StaticIndex, item.LegacyUid, item.SourceId, item.LegacyDisplayName, item.SavedReference)
        : item.Id;

    private static string TargetFile(ProviderId provider, WorkspaceSettings workspace)
    {
        var target = Path.GetFullPath(Path.Combine(workspace.RulesDirectory, $"{provider.ToString().ToLowerInvariant()}.yaml"));
        EnsureUnderRulesRoot(target, workspace.RulesDirectory);
        return target;
    }

    private static BuildTranslationBatchSnapshot ToSnapshot(
        BuildTranslationBatchState batch,
        ProviderRunSnapshot run,
        WorkspaceSettings workspace)
    {
        var stale = batch.SourceRunId != run.RunId ||
                    !batch.ExpectedRulesHash.Equals(HashFileOrEmpty(TargetFile(run.Provider, workspace)), StringComparison.OrdinalIgnoreCase);
        return new BuildTranslationBatchSnapshot
        {
            Provider = batch.Provider,
            RunId = batch.SourceRunId,
            IsStale = stale,
            Entries = batch.Decisions.Select(item => new BuildTranslationProvisionalEntry
            {
                Id = CurrentId(item),
                Kind = item.Kind,
                ReferenceType = item.ReferenceType,
                StaticIndex = item.StaticIndex,
                LegacyUid = item.LegacyUid,
                LegacyDisplayName = item.LegacyDisplayName,
                SavedReference = item.SavedReference,
                SourceId = item.SourceId,
                TargetKey = item.TargetKey,
                Reason = item.Reason,
                OverrideExisting = item.OverrideExisting,
                Remove = item.Remove
            }).ToList()
        };
    }

    private void ValidateProspective(string yaml, ProviderId provider, WorkspaceSettings workspace)
    {
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"mrb-translation-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryRoot);
        try
        {
            var shared = Path.Combine(workspace.RulesDirectory, "shared.yaml");
            if (File.Exists(shared)) File.Copy(shared, Path.Combine(temporaryRoot, "shared.yaml"));
            File.WriteAllText(Path.Combine(temporaryRoot, $"{provider.ToString().ToLowerInvariant()}.yaml"), yaml);
            _ = PlannerRuleSet.Load(temporaryRoot, provider);
        }
        finally
        {
            Directory.Delete(temporaryRoot, true);
        }
    }

    private static string KindPrefix(LegacyRecordKind kind) => kind switch
    {
        LegacyRecordKind.Power => "power",
        LegacyRecordKind.Enhancement => "enhancement",
        LegacyRecordKind.EnhancementSet => "enhancement-set",
        _ => string.Empty
    };

    private static string CreateId(ProviderId provider, LegacyRecordKind kind, LegacyBuildReferenceType type, int? index, string uid,
        string sourceId = "", string displayName = "", string savedReference = "")
    {
        var digest = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{sourceId}|{kind}|{type}|{index}|{uid}|{displayName}|{savedReference}"))).ToLowerInvariant()[..12];
        return $"build-translation:{provider.ToString().ToLowerInvariant()}:{digest}";
    }

    private static void EnsureUnderRulesRoot(string target, string rulesDirectory)
    {
        var root = Path.GetFullPath(rulesDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(target).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The translation target is outside the configured rules directory.");
    }

    private static string HashFileOrEmpty(string path) => Convert.ToHexString(SHA256.HashData(File.Exists(path) ? File.ReadAllBytes(path) : [])).ToLowerInvariant();

    private sealed class BuildTranslationBatchState
    {
        public string SourceSessionId { get; init; } = string.Empty;
        public string SourceRunId { get; init; } = string.Empty;
        public ProviderId Provider { get; init; }
        public string ExpectedRulesHash { get; init; } = string.Empty;
        public List<BuildTranslationDecisionRequest> Decisions { get; } = [];
    }

    private sealed record ProspectiveBuildTranslations(string TargetFile, string Before, string After, string ExpectedRulesHash);
}

internal sealed class BuildTranslationDecisionRequest
{
    public string RunId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
    public string Id { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string ReferenceType { get; set; } = string.Empty;
    public int? StaticIndex { get; set; }
    public string LegacyUid { get; set; } = string.Empty;
    public string LegacyDisplayName { get; set; } = string.Empty;
    public string SavedReference { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string SourceHash { get; set; } = string.Empty;
    public string DatabaseVersion { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public string SavedContext { get; set; } = string.Empty;
    public string TargetIdentityHash { get; set; } = string.Empty;
    public List<LegacyBuildTranslationSourceScope> SourceRange { get; set; } = [];
    public bool IntentionallyRetired { get; set; }
    public string TargetKey { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public bool OverrideExisting { get; set; }
    public bool Remove { get; set; }
}

internal sealed class BuildTranslationDraft
{
    public string Id { get; init; } = string.Empty;
    public string DraftKind { get; init; } = "BuildTranslation";
    public string SourceSessionId { get; init; } = string.Empty;
    public string SourceRunId { get; init; } = string.Empty;
    public ProviderId Provider { get; init; }
    public string TargetFile { get; init; } = string.Empty;
    public string Before { get; init; } = string.Empty;
    public string After { get; init; } = string.Empty;
    public string ExpectedRulesHash { get; init; } = string.Empty;
}

internal sealed class BuildTranslationBatchRequest
{
    public string RunId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
    public string ProvisionalId { get; set; } = string.Empty;
}

internal sealed class BuildTranslationBatchSnapshot
{
    public ProviderId Provider { get; init; }
    public string RunId { get; init; } = string.Empty;
    public bool IsStale { get; init; }
    public List<BuildTranslationProvisionalEntry> Entries { get; init; } = [];
    public int StagedCount => Entries.Count;

    public static BuildTranslationBatchSnapshot Empty(ProviderRunSnapshot run) => new()
    {
        Provider = run.Provider,
        RunId = run.RunId
    };
}

internal sealed class BuildTranslationProvisionalEntry
{
    public string Id { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string ReferenceType { get; init; } = string.Empty;
    public int? StaticIndex { get; init; }
    public string LegacyUid { get; init; } = string.Empty;
    public string LegacyDisplayName { get; init; } = string.Empty;
    public string SavedReference { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public string TargetKey { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public bool OverrideExisting { get; init; }
    public bool Remove { get; init; }
}

internal sealed class BuildTranslationTargetRequest
{
    public string RunId { get; set; } = string.Empty;
    public string Kind { get; set; } = "Power";
    public string Search { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Limit { get; set; } = 100;
}

internal sealed class BuildTranslationTarget
{
    public string Key { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string InternalName { get; init; } = string.Empty;
    public string ContainerKey { get; init; } = string.Empty;
    public string Visibility { get; init; } = string.Empty;
    public bool Selectable { get; init; }
    public string SourcePath { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public string ContainerName { get; init; } = string.Empty;
    public string Variant { get; init; } = string.Empty;
    public string TypeLabel { get; init; } = string.Empty;
    public string SetName { get; init; } = string.Empty;
}

internal sealed class BuildTranslationTargetCategory
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public int Count { get; init; }
}
