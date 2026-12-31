using System.Collections.Concurrent;
using System.Security.Cryptography;
using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class PlannerRuleDraftService
{
    private readonly ConcurrentDictionary<string, PlannerRuleDraft> _drafts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ProviderPackageReader _reader = new();
    private readonly ISerializer _serializer = new SerializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections)
        .Build();
    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    public async Task<PowerCorrectionInspection> InspectPowerAsync(ProviderId provider, string key,
        string packagePath, WorkspaceSettings workspace, CancellationToken cancellationToken)
    {
        if (!DataKey.TryParse(key, out var parsed) || parsed.Kind != "power")
            throw new ArgumentException("Enter an exact power: stable key.");
        var package = await _reader.ReadAsync(packagePath, cancellationToken).ConfigureAwait(false);
        var records = package.Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);
        if (!records.TryGetValue(parsed.Value, out var power) || power.Kind != RecordKind.Power)
            throw new InvalidOperationException($"Power '{parsed.Value}' is absent from the selected provider package.");
        var providerFolder = provider == ProviderId.Thunderspy ? "ThunderSpy" : provider.ToString();
        var sourceDirectory = Path.Combine(workspace.SourceRoot, providerFolder, "current");
        var actualHash = OmniSourceGuard.ComputeHash(sourceDirectory, power.SourcePath);
        if (string.IsNullOrWhiteSpace(actualHash) ||
            !actualHash.Equals(power.SourceHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The provider export changed since this package was built. Rebuild before drafting a correction.");

        var groups = new List<EffectGroupInspection>();
        if (power.TryGetProperty("effects", out var effects) && effects.Kind == DataValueKind.List)
            for (var index = 0; index < effects.Items.Count; index++)
            {
                var group = effects.Items[index];
                if (group.Kind != DataValueKind.Object) continue;
                var sourceFlag = group.FindObjectProperty("planner_source_is_pvp")?.StringOrEmpty() ??
                                 group.FindObjectProperty("is_pvp")?.StringOrEmpty() ?? string.Empty;
                groups.Add(new EffectGroupInspection
                {
                    Selector = $"effects[{index}]",
                    SourceIsPvp = sourceFlag,
                    CompiledIsPvp = group.FindObjectProperty("is_pvp")?.StringOrEmpty() ?? string.Empty,
                    TemplateCount = group.FindObjectProperty("templates")?.Items.Count ?? 0
                });
            }

        var rules = ReadRuleFile(ResolveProviderRulePath(workspace.RulesDirectory, provider));
        var inputContract = package.PlannerInputs.Powers
            .SingleOrDefault(item => DataKeyComparer.Instance.Equals(item.PowerKey, power.Key));
        var plannerInputs = inputContract?.Definitions.Select(definition =>
            {
                var selector = $"planner_inputs[{definition.Key}]";
                var existing = FindCorrection(rules, power.Key, "planner-input", selector);
                var compiled = PlannerRuleSet.ReadPlannerInput(inputContract, definition.Key);
                return new PlannerInputInspection
                {
                    Key = definition.Key,
                    Kind = definition.Kind,
                    Source = existing?.PlannerInput?.Expected ?? compiled,
                    Compiled = compiled,
                    RuleId = existing?.Id ?? string.Empty
                };
            }).ToList() ?? [];
        return new PowerCorrectionInspection
        {
            Provider = provider,
            Key = power.Key,
            DisplayName = power.DisplayName,
            SourcePath = power.SourcePath,
            SourceHash = power.SourceHash,
            GeneratedClickBuff = PowerContentClassifier.EvaluatePlannerClickBuff(power, records, provider),
            CompiledClickBuff = power.TryGetProperty("planner_click_buff", out var clickBuff) &&
                                clickBuff.Kind == DataValueKind.Boolean && clickBuff.BooleanValue,
            ClickBuffRuleId = FindCorrection(rules, power.Key, "click-buff", "planner_click_buff")?.Id ?? string.Empty,
            PlannerInputs = plannerInputs,
            EffectGroups = groups.Select(group =>
            {
                group.RuleId = FindCorrection(rules, power.Key, "effect-applicability", group.Selector)?.Id ?? string.Empty;
                return group;
            }).ToList()
        };
    }

    public async Task<PlannerRuleDraft> PrepareAsync(RuleDraftRequest request, WorkspaceSettings workspace, CancellationToken cancellationToken)
    {
        if (request.Provider == ProviderId.Unknown) throw new ArgumentException("A provider is required.");
        if (string.IsNullOrWhiteSpace(request.Operation)) throw new ArgumentException("An operation is required.");
        var action = request.Operation.Trim().ToLowerInvariant();
        if (action is "include" or "exclude" or "complete_optional_review" or "hide" or "expose")
            throw new ArgumentException("Player-facing visibility and review completion belong in the provider catalog. Use Catalog Coverage.");
        if (string.IsNullOrWhiteSpace(request.Key) && action is not ("waive" or "legacy_unmapped"))
            throw new ArgumentException("A stable record key is required.");
        if (action is "legacy_map" or "legacy_unmapped" && request.Provider != ProviderId.Homecoming)
            throw new ArgumentException("Legacy compatibility review is Homecoming-specific.");
        if (action == "patch" &&
            (request.PropertyName.Equals("planner_click_buff", StringComparison.OrdinalIgnoreCase) ||
             request.PropertyName.Equals("effects", StringComparison.OrdinalIgnoreCase) ||
             request.PropertyName is "planner_inputs" or "planner_input_bindings"))
            throw new ArgumentException("Use a typed power correction for click-buff, effect applicability, or planner input changes.");

        var typedPowerCorrection = action is "click-buff" or "effect-applicability" or "planner-input";
        PowerCorrectionInspection? inspection = null;
        PlannerRuleOperation? replaced = null;
        var targetFile = ResolveProviderRulePath(workspace.RulesDirectory, request.Provider);
        var rulesHash = HashFile(targetFile);
        if (typedPowerCorrection)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
                throw new ArgumentException("Explain the game or source evidence for this correction.");
            if (string.IsNullOrWhiteSpace(request.RunId))
                throw new ArgumentException("A current provider run is required for a power correction.");
            var packageForInspection = ProviderStorageLayout.GetPackagePath(workspace.OutputDirectory, request.Provider);
            inspection = await InspectPowerAsync(request.Provider, request.Key, packageForInspection, workspace,
                cancellationToken).ConfigureAwait(false);
            if (!StringComparer.OrdinalIgnoreCase.Equals(request.ExpectedSourceHash, inspection.SourceHash))
                throw new InvalidOperationException("The selected power changed after inspection. Inspect the current source again.");
            if (action == "click-buff")
            {
                if (request.SourceSelector != "planner_click_buff" ||
                    request.ExpectedClickBuff is null || request.ClickBuff is null ||
                    request.ExpectedClickBuff == request.ClickBuff ||
                    request.ExpectedClickBuff != inspection.GeneratedClickBuff)
                    throw new ArgumentException("Click-buff correction requires the generated original Boolean, a different replacement, and its exact selector.");
            }
            else if (action == "effect-applicability")
            {
                var group = inspection.EffectGroups.SingleOrDefault(item => item.Selector == request.SourceSelector);
                if (group == null || !StringComparer.OrdinalIgnoreCase.Equals(group.SourceIsPvp, request.ExpectedIsPvp) ||
                    request.IsPvp is not ("PVE_ONLY" or "PVP_ONLY" or "EITHER") ||
                    string.Equals(request.ExpectedIsPvp, request.IsPvp, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Choose an exact effect group, its original applicability, and a different supported value.");
            }
            else
            {
                var correction = request.PlannerInput;
                var input = inspection.PlannerInputs.SingleOrDefault(item =>
                    item.Key == correction?.InputKey && request.SourceSelector == $"planner_inputs[{item.Key}]");
                if (correction == null || input == null || correction.Expected == null || correction.Corrected == null ||
                    !PlannerRuleSet.SnapshotsEqual(input.Source, correction.Expected) ||
                    PlannerRuleSet.SnapshotsEqual(correction.Expected, correction.Corrected) ||
                    correction.Expected.Bindings.Count != correction.Corrected.Bindings.Count ||
                    string.IsNullOrWhiteSpace(correction.Corrected.Label) ||
                    correction.Corrected.Minimum < 0 || correction.Corrected.Maximum < correction.Corrected.Minimum ||
                    correction.Corrected.DefaultValue < correction.Corrected.Minimum ||
                    correction.Corrected.DefaultValue > correction.Corrected.Maximum)
                    throw new ArgumentException("Planner input correction requires one inspected input, its original generated values, and valid changed values.");
                var records = (await _reader.ReadAsync(packageForInspection, cancellationToken).ConfigureAwait(false))
                    .Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);
                foreach (var (expected, corrected) in correction.Expected.Bindings.Zip(correction.Corrected.Bindings))
                    if (expected.Kind != corrected.Kind ||
                        !DataKeyComparer.Instance.Equals(expected.PowerKey, corrected.PowerKey) ||
                        !records.TryGetValue(corrected.PowerKey, out var bindingPower) ||
                        !PlannerRuleSet.IsAuthoredEffectTemplate(bindingPower, corrected.SourceSelector))
                        throw new ArgumentException("A corrected binding must select an authored effect object on the original binding power; binding kind and power cannot change.");
            }
            replaced = FindCorrection(ReadRuleFile(targetFile), inspection.Key, action, request.SourceSelector);
        }

        var packagePath = ProviderStorageLayout.GetPackagePath(workspace.OutputDirectory, request.Provider);
        PackageRecord? existing = null;
        if (File.Exists(packagePath))
        {
            var package = await _reader.ReadAsync(packagePath, cancellationToken).ConfigureAwait(false);
            existing = package.Records.FirstOrDefault(r => DataKeyComparer.Instance.Equals(r.Key, request.Key));
        }

        var operation = action is "waive" or "fixed_slot_grant" ? null : new PlannerRuleOperation
        {
            Id = replaced?.Id ?? (typedPowerCorrection || string.IsNullOrWhiteSpace(request.RuleId)
                ? $"override:{request.Provider.ToString().ToLowerInvariant()}:{Guid.NewGuid():N}"
                : request.RuleId),
            Operation = request.Operation,
            Key = DataKey.Parse(request.Key).Value,
            Kind = request.Kind,
            InternalName = request.InternalName,
            DisplayName = request.DisplayName,
            Visibility = request.Visibility,
            ExpectedSourceHash = existing?.SourceHash ?? request.ExpectedSourceHash,
            SourceSelector = request.SourceSelector,
            ExpectedIsPvp = request.ExpectedIsPvp,
            IsPvp = request.IsPvp,
            ExpectedClickBuff = request.ExpectedClickBuff,
            ClickBuff = request.ClickBuff,
            PlannerInput = request.PlannerInput,
            ProjectionKey = request.ProjectionKey,
            ContainerKey = request.ContainerKey,
            DisplayGroup = request.DisplayGroup,
            Surface = request.Surface,
            Order = request.Order,
            Selectable = request.Selectable,
            SourceProvider = request.SourceProvider,
            TargetProvider = request.TargetProvider,
            TargetKey = request.TargetKey,
            Reason = request.Reason
        };
        if (operation != null && !typedPowerCorrection && !string.IsNullOrWhiteSpace(request.PropertyName))
        {
            operation.Properties[request.PropertyName] = request.PropertyValue;
        }

        var fixedSlotFact = action == "fixed_slot_grant"
            ? new FixedPowerSlotGrantFact
            {
                Id = DataKey.Parse(request.RuleId).Value,
                TargetPower = DataKey.Parse(request.Key).Value,
                LevelBasis = request.LevelBasis,
                GrantLevels = request.GrantLevels.OrderBy(level => level).ToList(),
                TemporaryUntilOmniField = request.TemporaryUntilOmniField,
                Reason = request.Reason,
                Evidence = new ProviderFactEvidence
                {
                    OmniSourcePath = request.OmniSourcePath,
                    ExpectedSourceHash = existing?.SourceHash ?? request.ExpectedSourceHash,
                    ServerSemanticReference = request.ServerSemanticReference
                }
            }
            : null;
        var waiver = action == "waive"
            ? new DiagnosticWaiver
            {
                Code = string.IsNullOrWhiteSpace(request.DiagnosticCode)
                    ? throw new ArgumentException("A diagnostic code is required for a waiver.")
                    : request.DiagnosticCode,
                RecordKey = request.Key,
                SourcePath = request.SourcePath,
                ExpectedSourceHash = existing?.SourceHash ?? request.ExpectedSourceHash,
                Reason = string.IsNullOrWhiteSpace(request.Reason)
                    ? throw new ArgumentException("A calculation-impact explanation is required for a waiver.")
                    : request.Reason,
                Impact = request.Impact,
                ApprovedBy = request.ApprovedBy,
                ApprovedAtUtc = request.ApprovedAtUtc
            }
            : null;
        var legacyMapping = action is "legacy_map" or "legacy_unmapped"
            ? new LegacyMappingOverrideRule
            {
                Kind = request.LegacyKind,
                StaticIndex = request.LegacyStaticIndex,
                LegacyName = request.LegacyName,
                LegacyFullName = request.LegacyFullName,
                TargetKey = action == "legacy_map" ? DataKey.Parse(request.Key).Value : string.Empty,
                IntentionallyUnmapped = action == "legacy_unmapped",
                Reason = string.IsNullOrWhiteSpace(request.Reason)
                    ? throw new ArgumentException("A review reason is required for every legacy compatibility decision.")
                    : request.Reason
            }
            : null;
        var previewFile = new PlannerRuleFile { Scope = request.Provider.ToString().ToLowerInvariant() };
        if (operation != null) previewFile.PlannerOverrides.Add(operation);
        if (waiver != null) previewFile.Waivers.Add(waiver);
        if (fixedSlotFact != null) previewFile.ProviderFacts.FixedPowerSlotGrants.Add(fixedSlotFact);
        if (legacyMapping != null)
        {
            if (string.IsNullOrWhiteSpace(request.SnapshotHash)) throw new ArgumentException("The legacy snapshot hash is required.");
            previewFile.LegacyCompatibility.ExpectedSnapshotHash = request.SnapshotHash;
            previewFile.LegacyCompatibility.Mappings.Add(legacyMapping);
        }
        var id = Guid.NewGuid().ToString("N");
        var draft = new PlannerRuleDraft
        {
            Id = id,
            SourceSessionId = request.SessionId,
            Provider = request.Provider,
            TargetFile = targetFile,
            Operation = operation,
            Waiver = waiver,
            FixedSlotFact = fixedSlotFact,
            LegacyMapping = legacyMapping,
            ExpectedLegacySnapshotHash = legacyMapping == null ? string.Empty : request.SnapshotHash,
            ExpectedSourcePath = existing?.SourcePath ?? string.Empty,
            ExpectedSourceHash = existing?.SourceHash ?? request.ExpectedSourceHash,
            ExpectedRulesHash = rulesHash,
            ExpectedPackageHash = typedPowerCorrection ? HashFile(packagePath) : string.Empty,
            ReplacedRuleId = replaced?.Id ?? string.Empty,
            Before = legacyMapping != null
                ? $"Legacy {legacyMapping.Kind} {legacyMapping.StaticIndex?.ToString() ?? "(set)"}: {legacyMapping.LegacyFullName}\nSnapshot SHA-256: {request.SnapshotHash}"
                : inspection != null
                ? action == "planner-input"
                    ? $"{inspection.Key}\nSource: {inspection.SourcePath}\nSHA-256: {inspection.SourceHash}\nSelector: {request.SourceSelector}\nOriginal: {_serializer.Serialize(request.PlannerInput?.Expected)}\nCompiled: {_serializer.Serialize(inspection.PlannerInputs.Single(item => item.Key == request.PlannerInput?.InputKey).Compiled)}\nExisting rule: {replaced?.Id ?? "none"}"
                    : $"{inspection.Key}\nSource: {inspection.SourcePath}\nSHA-256: {inspection.SourceHash}\nSelector: {request.SourceSelector}\nOriginal: {(action == "click-buff" ? request.ExpectedClickBuff.ToString() : request.ExpectedIsPvp)}\nCompiled: {(action == "click-buff" ? inspection.CompiledClickBuff.ToString() : inspection.EffectGroups.Single(group => group.Selector == request.SourceSelector).CompiledIsPvp)}\nExisting rule: {replaced?.Id ?? "none"}"
                : existing is null
                ? "The stable key does not currently exist in the compiled package."
                : $"{existing.Key}\nDisplay: {existing.DisplayName}\nVisibility: {existing.Visibility}\nSource hash: {existing.SourceHash}",
            After = _serializer.Serialize(previewFile)
        };
        _drafts[id] = draft;
        return draft;
    }

    public PlannerRuleDraft Approve(string draftId, WorkspaceSettings workspace)
    {
        if (!_drafts.TryRemove(draftId, out var draft))
        {
            throw new InvalidOperationException($"Rule draft '{draftId}' does not exist or was already handled.");
        }

        ValidateDraftSource(draft, workspace);
        var root = Path.GetFullPath(workspace.RulesDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(draft.TargetFile);
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The rule draft target is outside the configured rule workspace.");
        }
        if (!StringComparer.OrdinalIgnoreCase.Equals(HashFile(target), draft.ExpectedRulesHash))
            throw new InvalidOperationException("Provider rules changed after this draft was prepared. Inspect and draft the correction again.");
        if (!string.IsNullOrWhiteSpace(draft.ExpectedPackageHash) &&
            !StringComparer.OrdinalIgnoreCase.Equals(HashFile(ProviderStorageLayout.GetPackagePath(
                workspace.OutputDirectory, draft.Provider)), draft.ExpectedPackageHash))
            throw new InvalidOperationException("The compiled provider package changed after this draft was prepared. Rebuild and inspect the power again.");

        Directory.CreateDirectory(root);
        PlannerRuleFile file;
        if (File.Exists(target))
        {
            using var reader = File.OpenText(target);
            file = _deserializer.Deserialize<PlannerRuleFile>(reader) ?? new PlannerRuleFile();
        }
        else
        {
            file = new PlannerRuleFile { Scope = draft.Provider.ToString().ToLowerInvariant() };
        }

        if (draft.Operation != null)
        {
            if (!string.IsNullOrWhiteSpace(draft.ReplacedRuleId))
                file.PlannerOverrides.RemoveAll(operation =>
                    operation.Id.Equals(draft.ReplacedRuleId, StringComparison.OrdinalIgnoreCase));
            file.PlannerOverrides.Add(draft.Operation);
        }
        if (draft.Waiver != null) file.Waivers.Add(draft.Waiver);
        if (draft.FixedSlotFact != null) file.ProviderFacts.FixedPowerSlotGrants.Add(draft.FixedSlotFact);
        if (draft.LegacyMapping != null)
        {
            if (string.IsNullOrWhiteSpace(file.LegacyCompatibility.ExpectedSnapshotHash))
                file.LegacyCompatibility.ExpectedSnapshotHash = draft.ExpectedLegacySnapshotHash;
            if (!file.LegacyCompatibility.ExpectedSnapshotHash.Equals(draft.ExpectedLegacySnapshotHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The provider rules are guarded by a different legacy snapshot. Rebuild and review the current snapshot.");
            file.LegacyCompatibility.Mappings.RemoveAll(mapping =>
                mapping.Kind.Equals(draft.LegacyMapping.Kind, StringComparison.OrdinalIgnoreCase) &&
                mapping.StaticIndex == draft.LegacyMapping.StaticIndex &&
                mapping.LegacyName.Equals(draft.LegacyMapping.LegacyName, StringComparison.OrdinalIgnoreCase) &&
                mapping.LegacyFullName.Equals(draft.LegacyMapping.LegacyFullName, StringComparison.OrdinalIgnoreCase));
            file.LegacyCompatibility.Mappings.Add(draft.LegacyMapping);
            file.LegacyCompatibility.Mappings = file.LegacyCompatibility.Mappings
                .OrderBy(mapping => mapping.Kind, StringComparer.OrdinalIgnoreCase)
                .ThenBy(mapping => mapping.StaticIndex ?? int.MaxValue)
                .ThenBy(mapping => mapping.LegacyFullName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        var yaml = _serializer.Serialize(file);
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, yaml);
        File.Move(temporary, target, true);
        return draft;
    }

    private static void ValidateDraftSource(PlannerRuleDraft draft, WorkspaceSettings workspace)
    {
        if (!string.IsNullOrWhiteSpace(draft.ExpectedLegacySnapshotHash))
        {
            var actual = EmbeddedHomecomingLegacyMapSource.Instance.Sha256;
            if (!actual.Equals(draft.ExpectedLegacySnapshotHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The Homecoming legacy snapshot changed after this decision was prepared. Rebuild and review the current row.");
        }
        if (string.IsNullOrWhiteSpace(draft.ExpectedSourcePath) || string.IsNullOrWhiteSpace(draft.ExpectedSourceHash))
            return;
        var providerFolder = draft.Provider == ProviderId.Thunderspy ? "ThunderSpy" : draft.Provider.ToString();
        var sourceDirectory = Path.Combine(workspace.SourceRoot, providerFolder, "current");
        var currentHash = OmniSourceGuard.ComputeHash(sourceDirectory, draft.ExpectedSourcePath);
        if (string.IsNullOrWhiteSpace(currentHash))
            throw new InvalidOperationException("The guarded Omni source record no longer exists or is outside the configured provider export.");
        if (!StringComparer.OrdinalIgnoreCase.Equals(currentHash, draft.ExpectedSourceHash))
            throw new InvalidOperationException("The Omni source changed after this draft was prepared. Discard the stale draft, rebuild, and review the new values.");
    }

    public bool Discard(string draftId) => _drafts.TryRemove(draftId, out _);

    private PlannerRuleFile ReadRuleFile(string path)
    {
        if (!File.Exists(path)) return new PlannerRuleFile();
        using var reader = File.OpenText(path);
        return _deserializer.Deserialize<PlannerRuleFile>(reader) ?? new PlannerRuleFile();
    }

    private static PlannerRuleOperation? FindCorrection(PlannerRuleFile rules, string key,
        string action, string selector)
    {
        var matches = rules.PlannerOverrides.Where(operation =>
            DataKeyComparer.Instance.Equals(operation.Key, key) &&
            (action == "click-buff"
                ? operation.Operation.Equals("click-buff", StringComparison.OrdinalIgnoreCase) ||
                  operation.Operation.Equals("patch", StringComparison.OrdinalIgnoreCase) &&
                  operation.Properties.ContainsKey("planner_click_buff")
                : operation.Operation.Equals(action, StringComparison.OrdinalIgnoreCase) &&
                  operation.SourceSelector == selector ||
                  action == "planner-input" && operation.Operation.Equals("patch", StringComparison.OrdinalIgnoreCase) &&
                  operation.Properties.Keys.Any(name => name is "planner_inputs" or "planner_input_bindings"))).ToArray();
        if (matches.Length == 1 && action == "planner-input" &&
            matches[0].Operation.Equals("patch", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Power '{key}' has a whole-list planner input patch. Split that rule before editing one input.");
        if (matches.Length == 1 && action == "click-buff" &&
            matches[0].Operation.Equals("patch", StringComparison.OrdinalIgnoreCase) &&
            matches[0].Properties.Count != 1)
            throw new InvalidOperationException($"Power '{key}' has a combined patch rule. Split that rule before replacing its click-buff decision.");
        return matches.Length switch
        {
            0 => null,
            1 => matches[0],
            _ => throw new InvalidOperationException($"Power '{key}' has multiple reviewed corrections for '{selector}'. Resolve the duplicate rules first.")
        };
    }

    private static string HashFile(string path) => File.Exists(path)
        ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()
        : string.Empty;

    private static string ResolveProviderRulePath(string rulesDirectory, ProviderId provider) =>
        Path.Combine(Path.GetFullPath(rulesDirectory), $"{provider.ToString().ToLowerInvariant()}.yaml");
}

internal sealed class RuleDraftRequest
{
    public string SessionId { get; set; } = string.Empty;

    public string RunId { get; set; } = string.Empty;

    public ProviderId Provider { get; set; }

    public string Operation { get; set; } = string.Empty;

    public string RuleId { get; set; } = string.Empty;

    public string Key { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string InternalName { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string Visibility { get; set; } = string.Empty;

    public string ExpectedSourceHash { get; set; } = string.Empty;
    public string SourceSelector { get; set; } = string.Empty;
    public string ExpectedIsPvp { get; set; } = string.Empty;
    public string IsPvp { get; set; } = string.Empty;
    public bool? ExpectedClickBuff { get; set; }
    public bool? ClickBuff { get; set; }
    public PlannerInputRuleCorrection? PlannerInput { get; set; }

    public string Pattern { get; set; } = string.Empty;

    public bool IncludeChildren { get; set; }

    public string DiagnosticCode { get; set; } = string.Empty;

    public string SourcePath { get; set; } = string.Empty;

    public string PropertyName { get; set; } = string.Empty;

    public string PropertyValue { get; set; } = string.Empty;

    public string ProjectionKey { get; set; } = string.Empty;

    public string ContainerKey { get; set; } = string.Empty;

    public string DisplayGroup { get; set; } = string.Empty;

    public string Surface { get; set; } = string.Empty;

    public int Order { get; set; }

    public bool Selectable { get; set; }

    public ProviderId TargetProvider { get; set; }

    public ProviderId SourceProvider { get; set; }

    public string TargetKey { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;

    public string Impact { get; set; } = string.Empty;

    public string ApprovedBy { get; set; } = string.Empty;

    public string ApprovedAtUtc { get; set; } = string.Empty;

    public string LevelBasis { get; set; } = "character_level";

    public List<int> GrantLevels { get; set; } = [];

    public string TemporaryUntilOmniField { get; set; } = string.Empty;

    public string OmniSourcePath { get; set; } = string.Empty;

    public string ServerSemanticReference { get; set; } = string.Empty;

    public string LegacyKind { get; set; } = string.Empty;

    public int? LegacyStaticIndex { get; set; }

    public string LegacyName { get; set; } = string.Empty;

    public string LegacyFullName { get; set; } = string.Empty;

    public string SnapshotHash { get; set; } = string.Empty;
}

internal sealed class PlannerRuleDraft
{
    public string Id { get; init; } = string.Empty;

    public string SourceSessionId { get; init; } = string.Empty;

    public ProviderId Provider { get; init; }

    public string TargetFile { get; init; } = string.Empty;

    public PlannerRuleOperation? Operation { get; init; }

    public DiagnosticWaiver? Waiver { get; init; }

    public FixedPowerSlotGrantFact? FixedSlotFact { get; init; }

    public LegacyMappingOverrideRule? LegacyMapping { get; init; }

    public string ExpectedLegacySnapshotHash { get; init; } = string.Empty;

    public string ExpectedSourcePath { get; init; } = string.Empty;

    public string ExpectedSourceHash { get; init; } = string.Empty;
    public string ExpectedRulesHash { get; init; } = string.Empty;
    public string ExpectedPackageHash { get; init; } = string.Empty;
    public string ReplacedRuleId { get; init; } = string.Empty;

    public string Before { get; init; } = string.Empty;

    public string After { get; init; } = string.Empty;
}

internal sealed class PowerCorrectionInspection
{
    public ProviderId Provider { get; init; }
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public bool GeneratedClickBuff { get; init; }
    public bool CompiledClickBuff { get; init; }
    public string ClickBuffRuleId { get; init; } = string.Empty;
    public List<PlannerInputInspection> PlannerInputs { get; init; } = [];
    public List<EffectGroupInspection> EffectGroups { get; init; } = [];
}

internal sealed class PlannerInputInspection
{
    public string Key { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public PlannerInputRuleSnapshot Source { get; init; } = new();
    public PlannerInputRuleSnapshot Compiled { get; init; } = new();
    public string RuleId { get; init; } = string.Empty;
}

internal sealed class EffectGroupInspection
{
    public string Selector { get; init; } = string.Empty;
    public string SourceIsPvp { get; init; } = string.Empty;
    public string CompiledIsPvp { get; init; } = string.Empty;
    public int TemplateCount { get; init; }
    public string RuleId { get; set; } = string.Empty;
}
