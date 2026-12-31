using MidsReborn.Data;
using System.Text.Json;

namespace MidsReborn.DatabaseBuilder.Core;

internal static class LegacyMapImporter
{
    private const int ExpectedHomecomingSnapshotEntries = 6_785;

    public static LegacyImportResult Import(
        BuildRequest request,
        StagedProviderGraph graph,
        OmniSourceIndex sourceIndex,
        ProviderCatalog catalog,
        PlannerRuleSet rules,
        BuildCounters counters,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var imported = request.Provider == ProviderId.Homecoming
            ? ImportHomecoming(request, graph, sourceIndex, catalog, rules, counters, diagnostics)
            : LegacyImportResult.Empty;
        var entries = imported.Entries.ToList();
        var audits = imported.Audits.ToList();
        var historicalEpochBundle = EmbeddedHistoricalIndexLayoutSource.LoadCompressed(request.Provider);
        AuditUnscopedTranslationMeanings(request.Provider, rules.LegacyCompatibility, diagnostics);
        ApplyProviderBuildTranslations(request, graph, rules.LegacyCompatibility, entries, audits, diagnostics);
        var scoped = CompileScopedTranslations(request, graph, rules.LegacyCompatibility, diagnostics);
        AddRetiredPlannerCompatibility(request.Provider, entries, audits);
        UpdateCounters(entries, counters);
        return new LegacyImportResult(entries, audits, historicalEpochBundle) { ScopedTranslations = scoped };
    }

    private static void AuditUnscopedTranslationMeanings(ProviderId provider, LegacyCompatibilityRules rules,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var unscoped = rules.BuildTranslations.Where(rule => string.IsNullOrWhiteSpace(rule.SourceId) &&
            !string.IsNullOrWhiteSpace(rule.LegacyUid)).ToArray();
        if (unscoped.Length == 0) return;
        var byUid = unscoped.GroupBy(rule => $"{rule.Kind}|{rule.LegacyUid}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
        var observed = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var identity in HistoricalTranslationCatalog.ReadIdentities(provider))
        {
            var key = $"{identity.Kind}|{identity.Uid}";
            if (!byUid.ContainsKey(key)) continue;
            if (!observed.TryGetValue(key, out var meanings)) observed[key] = meanings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            meanings.Add($"#{identity.StaticIndex} {identity.DisplayName}");
        }
        foreach (var (key, translations) in byUid)
        {
            if (!observed.TryGetValue(key, out var meanings) || meanings.Count < 2) continue;
            foreach (var rule in translations)
                diagnostics.Add(new BuildDiagnostic
                {
                    Provider = provider, Severity = DiagnosticSeverity.Warning, Code = "MRBTRANSLATION008",
                    Title = "Unscoped translation spans different historical meanings",
                    GroupKey = "build-translation:unscoped-conflict", SourcePath = rules.RuleFile,
                    RecordKey = rule.TargetKey,
                    Message = $"Unscoped rule '{rule.Id}' for '{rule.LegacyUid}' spans {meanings.Count} observed index/display meanings ({string.Join("; ", meanings.Take(3))}). Review exact historical sources before broadening it.",
                    SuggestedResolution = "Open Build Translations; review the conflicting old identities and stage source-scoped decisions."
                });
        }
    }

    private static void AddRetiredPlannerCompatibility(
        ProviderId provider,
        ICollection<LegacyCompatibilityEntry> entries,
        ICollection<LegacyCompatibilityAuditEntry> audits)
    {
        if (provider != ProviderId.Homecoming || entries.Any(entry =>
                entry.Kind == LegacyRecordKind.Power &&
                entry.LegacyFullName.Equals("Inherent.Inherent.Exhausted", StringComparison.OrdinalIgnoreCase)))
            return;

        var entry = new LegacyCompatibilityEntry
        {
            Kind = LegacyRecordKind.Power,
            StaticIndex = 5_476,
            LegacyName = "Exhausted",
            LegacyFullName = "Inherent.Inherent.Exhausted",
            OriginalTarget = "power:Inherent.Inherent.Exhausted",
            Status = LegacyResolutionStatus.IntentionallyUnmapped,
            ResolutionMethod = LegacyResolutionMethod.PlannerIrrelevantOmission,
            Applicability = LegacyCompatibilityApplicability.PlannerSynthetic,
            Reason = "Retired 4.0 development-only Savage Melee control; Exhausted is a hidden runtime dependency, not a user scenario control.",
            Provenance = new PackageProvenance
            {
                SourcePath = "MidsReborn.DatabaseBuilder/Core/LegacyMapImporter.cs",
                SourceField = "retired-planner-control:Inherent.Inherent.Exhausted",
                SemanticReference = "planner-state-family:homecoming:savage_exhausted",
                Reason = "Preserves deterministic loading of prior 4.0 development builds without retaining the retired control."
            }
        };
        entries.Add(entry);
        audits.Add(ToAudit(entry, provider, string.Empty));
    }

    private static LegacyImportResult ImportHomecoming(
        BuildRequest request,
        StagedProviderGraph graph,
        OmniSourceIndex sourceIndex,
        ProviderCatalog catalog,
        PlannerRuleSet rules,
        BuildCounters counters,
        ICollection<BuildDiagnostic> diagnostics)
    {

        var source = request.LegacyMapSource ?? EmbeddedHomecomingLegacyMapSource.Instance;
        var sourceName = source.LogicalName;
        var fileHash = source.Sha256;
        var reviewedRules = rules.LegacyCompatibility;
        var reviewedRulesUsable = reviewedRules.PowersetAliases.Count == 0 && reviewedRules.Mappings.Count == 0 ||
                                  StringComparer.OrdinalIgnoreCase.Equals(reviewedRules.ExpectedSnapshotHash, fileHash);
        if (!reviewedRulesUsable)
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Warning,
                Code = "MRBLEGACY005",
                Title = "Legacy compatibility evidence is stale",
                GroupKey = "legacy:stale-snapshot",
                Message = $"Legacy compatibility rules expect snapshot '{reviewedRules.ExpectedSnapshotHash}', but the selected snapshot is '{fileHash}'.",
                Provider = request.Provider,
                SourcePath = reviewedRules.RuleFile,
                ContentCategory = "Legacy compatibility",
                SuggestedResolution = "Review the changed snapshot before updating its guarded compatibility corrections."
            });
        }

        var entries = new List<LegacyCompatibilityEntry>();
        var audits = new List<LegacyCompatibilityAuditEntry>();
        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entryNumber = 0;
        using var sourceStream = source.OpenRead();
        using var document = JsonDocument.Parse(sourceStream);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("schema_version", out var schemaVersion) || schemaVersion.GetInt32() != 1 ||
            !root.TryGetProperty("identity", out var identityValue) ||
            !string.Equals(identityValue.GetString(), "mids-legacy-compatibility-v1", StringComparison.Ordinal) ||
            !root.TryGetProperty("provider", out var providerValue) ||
            !string.Equals(providerValue.GetString(), "homecoming", StringComparison.OrdinalIgnoreCase) ||
            !root.TryGetProperty("entries", out var sourceEntries) || sourceEntries.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException(
                $"Legacy compatibility resource '{sourceName}' is not a supported mids-legacy-compatibility-v1 Homecoming document.");
        }

        foreach (var sourceEntry in sourceEntries.EnumerateArray())
        {
            entryNumber++;
            if (sourceEntry.ValueKind != JsonValueKind.Object ||
                !sourceEntry.TryGetProperty("kind", out var kindValue) ||
                !TryKind(kindValue.GetString() ?? string.Empty, out var kind))
            {
                AddFormatError(diagnostics, request.Provider, sourceName, entryNumber, "MRBLEGACY002", "has an unsupported record kind");
                continue;
            }

            int? staticIndex = null;
            if (sourceEntry.TryGetProperty("static_index", out var staticIndexValue) && staticIndexValue.ValueKind != JsonValueKind.Null)
            {
                if (staticIndexValue.ValueKind != JsonValueKind.Number || !staticIndexValue.TryGetInt32(out var parsedIndex))
                {
                    AddFormatError(diagnostics, request.Provider, sourceName, entryNumber, "MRBLEGACY003", "has an invalid numeric static_index");
                    continue;
                }
                staticIndex = parsedIndex;
            }

            if (kind == LegacyRecordKind.EnhancementSet ? staticIndex.HasValue : !staticIndex.HasValue)
            {
                AddFormatError(diagnostics, request.Provider, sourceName, entryNumber, "MRBLEGACY003", "has an invalid static-index shape for its record kind");
                continue;
            }

            var legacyName = JsonString(sourceEntry, "legacy_name");
            var legacyFullName = JsonString(sourceEntry, "legacy_full_name");
            var originalTarget = JsonString(sourceEntry, "original_target");
            if (string.IsNullOrWhiteSpace(legacyName) || string.IsNullOrWhiteSpace(legacyFullName))
            {
                AddFormatError(diagnostics, request.Provider, sourceName, entryNumber, "MRBLEGACY002", "has a blank required identity field");
                continue;
            }
            var identity = $"{kind}|{staticIndex?.ToString() ?? string.Empty}|{legacyName}|{legacyFullName}";
            if (!identities.Add(identity))
            {
                AddFormatError(diagnostics, request.Provider, sourceName, entryNumber, "MRBLEGACY006", $"duplicates legacy identity '{identity}'");
                continue;
            }

            var resolved = Resolve(graph, reviewedRulesUsable ? reviewedRules : new LegacyCompatibilityRules(), kind, staticIndex, legacyName, legacyFullName, originalTarget);
            if (kind == LegacyRecordKind.Power &&
                TryGetCatalogPlannerOmission(graph, catalog, originalTarget, legacyFullName, out var catalogOmissionReason))
            {
                resolved = new LegacyResolution(
                    LegacyResolutionStatus.IntentionallyUnmapped,
                    LegacyResolutionMethod.PlannerIrrelevantOmission,
                    null,
                    $"Historical non-planner power omitted; {catalogOmissionReason}");
            }
            if (resolved.Status == LegacyResolutionStatus.Unresolved &&
                resolved.Method == LegacyResolutionMethod.None &&
                kind == LegacyRecordKind.Power &&
                !IsHistoricalPlannerIdentity(graph, catalog, legacyFullName, originalTarget) &&
                TryLocateExactSourcePower(sourceIndex, originalTarget, legacyFullName, out var sourceLocation))
            {
                resolved = new LegacyResolution(
                    LegacyResolutionStatus.NotApplicable,
                    LegacyResolutionMethod.ExactSourceIdentityOutsidePlannerScope,
                    null,
                    $"The exact current provider record exists at '{sourceLocation.RelativePath}', but it is outside the player-facing planner scope and is not serialized as a build choice.");
            }
            if (resolved.Status == LegacyResolutionStatus.Unresolved &&
                resolved.Method == LegacyResolutionMethod.None &&
                staticIndex.HasValue &&
                kind is LegacyRecordKind.Power or LegacyRecordKind.Enhancement)
            {
                resolved = new LegacyResolution(
                    LegacyResolutionStatus.NotApplicable,
                    LegacyResolutionMethod.HistoricalEpochLookup,
                    null,
                    $"Static index {staticIndex.Value} is resolved from the old build's version-specific database epoch. The flat LegacyLoadMap row is retained as historical audit context and does not require one current target.");
            }
            var applicability = ClassifyApplicability(graph, kind, legacyFullName, originalTarget, resolved);
            var applicabilityEvidence = applicability == LegacyCompatibilityApplicability.DependencyOnlyNotSerialized
                ? "The exact provider identity is database-only, dependency-only, or outside the current planner scope; character builds do not select it directly."
                : "This snapshot row is a character-build translation lookup. Historical picker and planner-state evidence determine whether it remains actionable.";
            if (resolved.Status == LegacyResolutionStatus.Unresolved &&
                resolved.Method is LegacyResolutionMethod.ReviewedOverride or LegacyResolutionMethod.ReviewedProviderAlias)
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Warning,
                    Code = "MRBLEGACY008",
                    Title = "Reviewed legacy translation is stale",
                    GroupKey = "legacy:stale-reviewed-target",
                    Message = resolved.Reason,
                    Provider = request.Provider,
                    RecordKey = legacyFullName,
                    SourcePath = reviewedRules.RuleFile,
                    ContentCategory = "Legacy compatibility",
                    SuggestedResolution = "Remove the obsolete reviewed mapping or update it if an old player-facing build identity genuinely has a current replacement. This does not block the current database."
                });
            }
            if (resolved.Target is not null &&
                PowerContentClassifier.TryClassifyHardExcluded(resolved.Target, catalog, out _, out var omissionReason))
            {
                resolved = new LegacyResolution(
                    LegacyResolutionStatus.IntentionallyUnmapped,
                    LegacyResolutionMethod.PlannerIrrelevantOmission,
                    null,
                    $"Historical non-planner power omitted; {omissionReason}");
            }
            var entry = new LegacyCompatibilityEntry
            {
                Kind = kind,
                StaticIndex = staticIndex,
                LegacyName = legacyName,
                LegacyFullName = legacyFullName,
                OriginalTarget = originalTarget,
                Status = resolved.Status,
                TargetDataKey = resolved.ResolvedTargetKey,
                Reason = resolved.Reason,
                ResolutionMethod = resolved.Method,
                Applicability = applicability,
                ApplicabilityEvidence = applicabilityEvidence,
                SourceLine = entryNumber,
                Provenance = new PackageProvenance
                {
                    SourcePath = sourceName,
                    SourceHash = fileHash,
                    SourceField = $"entries[{entryNumber - 1}]",
                    SemanticReference = resolved.Method == LegacyResolutionMethod.ReviewedProviderAlias || resolved.Method == LegacyResolutionMethod.ReviewedOverride
                        ? reviewedRules.PackageRulePath
                        : "Exact stable identity resolution",
                    Reason = resolved.Reason
                }
            };
            entries.Add(entry);
            audits.Add(ToAudit(entry, request.Provider, fileHash));
        }

        if (!request.DevelopmentPackage && entries.Count != ExpectedHomecomingSnapshotEntries)
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Warning,
                Code = "MRBLEGACY007",
                Title = "Homecoming legacy snapshot is incomplete",
                GroupKey = "legacy:incomplete-snapshot",
                Message = $"The release build parsed {entries.Count:N0} legacy rows, but the source-backed Homecoming snapshot contains {ExpectedHomecomingSnapshotEntries:N0} rows.",
                Provider = request.Provider,
                SourcePath = sourceName,
                ContentCategory = "Legacy compatibility",
                SuggestedResolution = "Restore the reviewed embedded legacy-load-map-v1.json resource; do not publish from a partial or regenerated compatibility map."
            });
        }
        return new LegacyImportResult(entries, audits, []);
    }

    private static string JsonString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;

    private static IReadOnlyList<ScopedBuildTranslation> CompileScopedTranslations(
        BuildRequest request,
        StagedProviderGraph graph,
        LegacyCompatibilityRules rules,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var reviewed = rules.BuildTranslations.Where(rule => !string.IsNullOrWhiteSpace(rule.SourceId)).ToArray();
        if (reviewed.Length == 0) return [];
        var pending = new Dictionary<string, (LegacyBuildTranslationRule Rule, HistoricalTranslationSource[] Sources)>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in reviewed)
        {
            try
            {
                var source = HistoricalTranslationCatalog.RequireSource(request.Provider, rule.SourceId, rule.SourceHash);
                if (!source.DatabaseVersion.Equals(rule.DatabaseVersion, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The original database version changed.");
                var covered = new List<HistoricalTranslationSource> { source };
                foreach (var entry in rule.SourceRange)
                {
                    var additional = HistoricalTranslationCatalog.RequireSource(request.Provider, entry.SourceId, entry.SourceHash);
                    if (!additional.PairingProven)
                        throw new InvalidDataException($"Covered source '{entry.SourceId}' has an unproven application/database pairing.");
                    if (!additional.DatabaseVersion.Equals(entry.DatabaseVersion, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"The database version of covered source '{entry.SourceId}' changed.");
                    covered.Add(additional);
                }
                if (covered.Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != covered.Count)
                    throw new InvalidDataException("A scoped translation covers the same historical source more than once.");
                pending[rule.Id] = (rule, covered.ToArray());
            }
            catch (InvalidDataException ex)
            {
                AddTranslationError(diagnostics, request.Provider, rules.RuleFile, rule, "MRBTRANSLATION004", ex.Message);
            }
        }

        // One streaming pass verifies exact old identities without keeping the
        // million-row evidence inventory in a compiled package or runtime heap.
        var expected = pending.Values.SelectMany(item => item.Sources.Select(source => (item.Rule, source)))
            .GroupBy(item => item.source.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Rule).ToArray(), StringComparer.OrdinalIgnoreCase);
        var observed = new Dictionary<string, List<HistoricalTranslationIdentity>>(StringComparer.OrdinalIgnoreCase);
        foreach (var identity in HistoricalTranslationCatalog.ReadIdentities(request.Provider))
        {
            if (!expected.TryGetValue(identity.Source.Id, out var relevant)) continue;
            foreach (var rule in relevant)
            {
                if (!rule.Kind.Equals(identity.Kind, StringComparison.OrdinalIgnoreCase) ||
                    (!rule.ReferenceType.Equals("Display", StringComparison.OrdinalIgnoreCase) &&
                     !rule.LegacyUid.Equals(identity.Uid, StringComparison.OrdinalIgnoreCase)) ||
                    !rule.LegacyDisplayName.Equals(identity.DisplayName, StringComparison.OrdinalIgnoreCase)) continue;
                if (rule.ReferenceType.Equals("Index", StringComparison.OrdinalIgnoreCase) && rule.StaticIndex != identity.StaticIndex) continue;
                var key = $"{rule.Id}|{identity.Source.Id}";
                if (!observed.TryGetValue(key, out var rows)) observed[key] = rows = [];
                rows.Add(identity);
            }
        }

        var compiled = new List<ScopedBuildTranslation>();
        foreach (var (rule, sources) in pending.Values)
        {
            var anchorKey = $"{rule.Id}|{rule.SourceId}";
            var anchorFound = observed.TryGetValue(anchorKey, out var anchorRows) && anchorRows.Count == 1;
            var anchor = anchorFound ? anchorRows![0] : null;
            var rangeValid = anchorFound && sources.All(source =>
                observed.TryGetValue($"{rule.Id}|{source.Id}", out var rows) && rows.Count == 1 &&
                rows[0].StaticIndex == anchor!.StaticIndex &&
                rows[0].Uid.Equals(anchor.Uid, StringComparison.OrdinalIgnoreCase) &&
                rows[0].DisplayName.Equals(anchor.DisplayName, StringComparison.OrdinalIgnoreCase));
            if (!rangeValid)
            {
                AddTranslationError(diagnostics, request.Provider, rules.RuleFile, rule, "MRBTRANSLATION005",
                    $"Translation '{rule.Id}' is stale or ambiguous: its exact old index/UID/display is not identical in every covered historical source.");
                continue;
            }
            // A single exact MHD source is a complete, conservative scope on its own.
            // Explicit multi-source ranges must still match the whole unchanged run.
            var currentRange = rule.SourceRange.Count == 0 ? sources :
                HistoricalTranslationCatalog.GetUnchangedRange(request.Provider, rule.SourceId,
                    rule.Kind, anchor!.StaticIndex, anchor.Uid, anchor.DisplayName);
            if (!currentRange.Select(source => source.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    .SetEquals(sources.Select(source => source.Id)))
            {
                AddTranslationError(diagnostics, request.Provider, rules.RuleFile, rule, "MRBTRANSLATION007",
                    $"Translation '{rule.Id}' has a stale source range; review the unchanged index/UID/display observations again.");
                continue;
            }
            if (!rule.IntentionallyRetired &&
                (!graph.TryGet(rule.TargetKey, out var target) ||
                 !MatchesKind(target, Enum.Parse<LegacyRecordKind>(rule.Kind, true)) ||
                 !ScopedBuildTranslation.ComputeTargetIdentityHash(target).Equals(rule.TargetIdentityHash, StringComparison.OrdinalIgnoreCase)))
            {
                AddTranslationError(diagnostics, request.Provider, rules.RuleFile, rule, "MRBTRANSLATION006",
                    $"Translation '{rule.Id}' is stale: its current target is missing, wrong-kind, or its reviewed identity changed.");
                continue;
            }
            compiled.Add(new ScopedBuildTranslation
            {
                RuleId = rule.Id,
                SourceId = rule.SourceId,
                SourceHash = rule.SourceHash,
                DatabaseVersion = rule.DatabaseVersion,
                Kind = Enum.Parse<LegacyRecordKind>(rule.Kind, true),
                ReferenceType = rule.ReferenceType,
                StaticIndex = rule.StaticIndex,
                LegacyUid = rule.LegacyUid,
                LegacyDisplayName = rule.LegacyDisplayName,
                SavedReference = rule.SavedReference,
                SavedContext = rule.SavedContext,
                TargetDataKey = rule.TargetKey,
                IntentionallyRetired = rule.IntentionallyRetired,
                Evidence = rule.Evidence,
                Reason = rule.Reason,
                TargetIdentityHash = rule.TargetIdentityHash,
                CoveredSources = sources.Skip(1).Select(source => new ScopedBuildTranslationSource
                {
                    SourceId = source.Id, SourceHash = source.Hash, DatabaseVersion = source.DatabaseVersion
                }).ToList()
            });
        }
        return compiled;
    }

    private static void ApplyProviderBuildTranslations(
        BuildRequest request,
        StagedProviderGraph graph,
        LegacyCompatibilityRules rules,
        List<LegacyCompatibilityEntry> entries,
        List<LegacyCompatibilityAuditEntry> audits,
        ICollection<BuildDiagnostic> diagnostics)
    {
        foreach (var translation in rules.BuildTranslations.Where(item => string.IsNullOrWhiteSpace(item.SourceId))
                     .OrderBy(item => item.Kind, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(item => item.ReferenceType, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(item => item.StaticIndex ?? int.MaxValue)
                     .ThenBy(item => item.LegacyUid, StringComparer.OrdinalIgnoreCase))
        {
            _ = Enum.TryParse<LegacyRecordKind>(translation.Kind, true, out var kind);
            _ = Enum.TryParse<LegacyBuildReferenceType>(translation.ReferenceType, true, out var referenceType);
            var legacyUid = translation.LegacyUid.Trim();
            var existing = entries.Where(entry => TranslationMatches(entry, kind, referenceType, translation.StaticIndex, legacyUid)).ToArray();
            if (existing.Length > 0 && !translation.OverrideExisting)
            {
                AddTranslationError(
                    diagnostics,
                    request.Provider,
                    rules.RuleFile,
                    translation,
                    "MRBTRANSLATION001",
                    $"Translation '{translation.Id}' matches {existing.Length} existing entry or entries. Enable override_existing only after reviewing the existing mapping.");
                continue;
            }
            if (existing.Length > 1)
            {
                AddTranslationError(
                    diagnostics,
                    request.Provider,
                    rules.RuleFile,
                    translation,
                    "MRBTRANSLATION002",
                    $"Translation '{translation.Id}' is ambiguous because it matches {existing.Length} existing entries.");
                continue;
            }
            if (!graph.TryGet(translation.TargetKey, out var target) || !MatchesKind(target, kind))
            {
                AddTranslationError(
                    diagnostics,
                    request.Provider,
                    rules.RuleFile,
                    translation,
                    "MRBTRANSLATION003",
                    $"Translation '{translation.Id}' targets '{translation.TargetKey}', which is not a retained {kind} record in this provider database.");
                continue;
            }

            LegacyCompatibilityEntry entry;
            if (existing.Length == 1)
            {
                entry = existing[0];
                entries.Remove(entry);
                audits.RemoveAll(audit => AuditIdentityMatches(audit, entry));
            }
            else
            {
                entry = new LegacyCompatibilityEntry
                {
                    Kind = kind,
                    StaticIndex = referenceType == LegacyBuildReferenceType.Index ? translation.StaticIndex : null,
                    LegacyName = LeafName(legacyUid),
                    LegacyFullName = legacyUid,
                    SourceLine = 0
                };
            }

            entry.Status = LegacyResolutionStatus.Resolved;
            entry.TargetDataKey = target.Key;
            entry.OriginalTarget = translation.TargetKey;
            entry.Reason = translation.Reason.Trim();
            entry.ResolutionMethod = LegacyResolutionMethod.ProviderBuildTranslation;
            entry.Applicability = LegacyCompatibilityApplicability.BuildReferenceTranslation;
            entry.ApplicabilityEvidence = "Provider-specific character-build translation maintained by the Database Builder.";
            entry.Provenance = new PackageProvenance
            {
                SourcePath = rules.PackageRulePath,
                SourceHash = string.Empty,
                SourceField = $"legacy_compatibility.build_translations[{translation.Id}]",
                SemanticReference = translation.Id,
                Reason = translation.Reason.Trim()
            };
            entries.Add(entry);
            audits.Add(ToAudit(entry, request.Provider, string.Empty));
        }
    }

    private static bool TranslationMatches(
        LegacyCompatibilityEntry entry,
        LegacyRecordKind kind,
        LegacyBuildReferenceType referenceType,
        int? staticIndex,
        string legacyUid)
    {
        if (entry.Kind != kind) return false;
        if (!entry.LegacyFullName.Equals(legacyUid, StringComparison.OrdinalIgnoreCase)) return false;
        return referenceType == LegacyBuildReferenceType.Index
            ? entry.StaticIndex == staticIndex
            : !entry.StaticIndex.HasValue;
    }

    private static bool AuditIdentityMatches(LegacyCompatibilityAuditEntry audit, LegacyCompatibilityEntry entry) =>
        audit.Kind == entry.Kind && audit.StaticIndex == entry.StaticIndex &&
        audit.LegacyName.Equals(entry.LegacyName, StringComparison.OrdinalIgnoreCase) &&
        audit.LegacyFullName.Equals(entry.LegacyFullName, StringComparison.OrdinalIgnoreCase);

    private static string LeafName(string uid)
    {
        var separator = uid.LastIndexOf('.');
        return separator < 0 || separator == uid.Length - 1 ? uid : uid[(separator + 1)..];
    }

    private static void AddTranslationError(
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider,
        string ruleFile,
        LegacyBuildTranslationRule translation,
        string code,
        string message) => diagnostics.Add(new BuildDiagnostic
    {
        Severity = DiagnosticSeverity.Error,
        Code = code,
        Title = "Provider build translation is invalid",
        GroupKey = "build-translation:invalid",
        Message = message,
        Provider = provider,
        RecordKey = translation.TargetKey,
        SourcePath = ruleFile,
        SourceField = translation.Id,
        ContentCategory = "Build translations",
        SuggestedResolution = "Open Build Translations, select the exact retained target, and review whether this entry intentionally overrides an existing translation."
    });

    private static void UpdateCounters(IReadOnlyCollection<LegacyCompatibilityEntry> entries, BuildCounters counters)
    {
        counters.LegacyMappings = entries.Count;
        counters.ResolvedLegacyMappings = entries.Count(entry => entry.Status == LegacyResolutionStatus.Resolved);
        counters.IntentionallyUnmappedLegacyMappings = entries.Count(entry => entry.Status == LegacyResolutionStatus.IntentionallyUnmapped);
        counters.NotApplicableLegacyMappings = entries.Count(entry => entry.Status == LegacyResolutionStatus.NotApplicable);
        counters.AddressableLegacyMappings = entries.Count(entry => entry.Applicability != LegacyCompatibilityApplicability.DependencyOnlyNotSerialized);
        counters.PlannerSyntheticLegacyMappings = entries.Count(entry => entry.Applicability == LegacyCompatibilityApplicability.PlannerSynthetic);
        counters.UnresolvedLegacyMappings = entries.Count(entry =>
            entry.Status == LegacyResolutionStatus.Unresolved &&
            entry.Applicability != LegacyCompatibilityApplicability.DependencyOnlyNotSerialized);
    }

    private static LegacyResolution Resolve(
        StagedProviderGraph graph,
        LegacyCompatibilityRules rules,
        LegacyRecordKind kind,
        int? staticIndex,
        string legacyName,
        string legacyFullName,
        string originalTarget)
    {
        var stable = FindExactStableTarget(graph, kind, originalTarget);
        if (stable.Count == 1)
            return new LegacyResolution(LegacyResolutionStatus.Resolved, LegacyResolutionMethod.ExactStableKey, stable[0], "The snapshot target exactly matches one current stable identity.");
        if (stable.Count > 1)
            return LegacyResolution.Unresolved($"Snapshot target '{originalTarget}' is ambiguous across {stable.Count} stable identities.");

        var fullName = FindExactFullNameTargets(graph, kind, legacyFullName);
        if (fullName.Count == 1)
            return new LegacyResolution(LegacyResolutionStatus.Resolved, LegacyResolutionMethod.ExactLegacyFullName, fullName[0], "The legacy full name exactly matches one current record.");
        if (fullName.Count > 1)
            return LegacyResolution.Unresolved($"Legacy full name '{legacyFullName}' is ambiguous across {fullName.Count} current records.");

        var externalIdentity = FindExactExternalIdentityTargets(graph, kind, originalTarget);
        if (externalIdentity.Count == 1)
            return new LegacyResolution(LegacyResolutionStatus.Resolved, LegacyResolutionMethod.ExactCanonicalIdentity, externalIdentity[0], "The snapshot target exactly matches one current canonical or storage identity.");
        if (externalIdentity.Count > 1)
            return LegacyResolution.Unresolved($"Snapshot target '{originalTarget}' is ambiguous across {externalIdentity.Count} canonical or storage identities.");

        if (kind == LegacyRecordKind.EnhancementSet)
        {
            var typedSetTargets = FindExactTypedEnhancementSetTargets(graph, originalTarget, legacyFullName);
            if (typedSetTargets.Count == 1)
                return new LegacyResolution(
                    LegacyResolutionStatus.Resolved,
                    LegacyResolutionMethod.ExactCanonicalIdentity,
                    null,
                    "The snapshot target exactly matches one set in the typed enhancement catalog.",
                    typedSetTargets[0]);
            if (typedSetTargets.Count > 1)
                return LegacyResolution.Unresolved($"Enhancement-set identity '{originalTarget}' is ambiguous across {typedSetTargets.Count} typed sets.");
        }

        var mapping = rules.Mappings.FirstOrDefault(candidate =>
            Enum.TryParse<LegacyRecordKind>(candidate.Kind, true, out var candidateKind) && candidateKind == kind &&
            candidate.StaticIndex == staticIndex &&
            candidate.LegacyName.Equals(legacyName, StringComparison.OrdinalIgnoreCase) &&
            candidate.LegacyFullName.Equals(legacyFullName, StringComparison.OrdinalIgnoreCase));
        if (mapping != null)
        {
            if (mapping.IntentionallyUnmapped)
                return new LegacyResolution(LegacyResolutionStatus.IntentionallyUnmapped, LegacyResolutionMethod.ReviewedOverride, null, mapping.Reason);
            if (graph.TryGet(mapping.TargetKey, out var reviewedTarget) && MatchesKind(reviewedTarget, kind))
                return new LegacyResolution(LegacyResolutionStatus.Resolved, LegacyResolutionMethod.ReviewedOverride, reviewedTarget, mapping.Reason);
            return LegacyResolution.UnresolvedReviewed(
                LegacyResolutionMethod.ReviewedOverride,
                $"Reviewed target '{mapping.TargetKey}' does not exist in this provider export.");
        }

        foreach (var alias in rules.PowersetAliases)
        {
            var candidate = ApplyPowersetAlias(originalTarget, alias);
            if (candidate == null) continue;
            var aliasTargets = FindExactStableTarget(graph, kind, candidate)
                .Concat(FindExactFullNameTargets(graph, kind, candidate))
                .Concat(FindExactExternalIdentityTargets(graph, kind, candidate))
                .DistinctBy(record => record.Key, DataKeyComparer.Instance)
                .OrderBy(record => record.Key, DataKeyComparer.Instance)
                .ToArray();
            if (aliasTargets.Length == 1)
                return new LegacyResolution(LegacyResolutionStatus.Resolved, LegacyResolutionMethod.ReviewedProviderAlias, aliasTargets[0], alias.Reason);
            return LegacyResolution.UnresolvedReviewed(
                LegacyResolutionMethod.ReviewedProviderAlias,
                aliasTargets.Length > 1
                    ? $"Reviewed alias target '{candidate}' is ambiguous across {aliasTargets.Length} current records."
                    : $"Reviewed alias target '{candidate}' does not exist in this provider export.");
        }

        return LegacyResolution.Unresolved(string.IsNullOrWhiteSpace(originalTarget)
            ? "The snapshot target is blank and no exact current full-name match exists."
            : $"Snapshot target '{originalTarget}' is absent from the current provider export.");
    }

    private static string? ApplyPowersetAlias(string target, LegacyPowersetAliasRule alias)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var prefix = alias.SourcePowerset.TrimEnd('.') + ".";
        return target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? alias.TargetPowerset.TrimEnd('.') + target[(prefix.Length - 1)..]
            : null;
    }

    private static IReadOnlyList<PackageRecord> FindExactStableTarget(
        StagedProviderGraph graph,
        LegacyRecordKind kind,
        string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        var recordKind = ToRecordKind(kind);
        var prefix = KeyPrefix(kind);
        if (DataKey.TryParse(value, out var parsed))
        {
            if (parsed.Kind.Equals(prefix, StringComparison.OrdinalIgnoreCase) &&
                graph.TryGet(parsed.Value, out var keyed) && keyed.Kind == recordKind)
                return [keyed];
            return [];
        }

        // The historical snapshot predates DataKey prefixes. A fully-qualified
        // identity is still the same exact stable identity once its record kind is
        // supplied; no display-name or fuzzy fallback is involved.
        if (value.Contains('.') && graph.TryGet(new DataKey(prefix, value).Value, out var unprefixed) &&
            unprefixed.Kind == recordKind)
            return [unprefixed];
        return [];
    }

    private static IReadOnlyList<PackageRecord> FindExactFullNameTargets(
        StagedProviderGraph graph,
        LegacyRecordKind kind,
        string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        var recordKind = ToRecordKind(kind);
        return graph.Records.Where(record => record.Kind == recordKind)
            .Where(record =>
                record.InternalName.Equals(value, StringComparison.OrdinalIgnoreCase) ||
                record.Properties.Any(property =>
                    property.Name is "full_name" or "display_fullname" or "internal_name" &&
                    property.Value.Kind == DataValueKind.String &&
                    property.Value.StringValue.Equals(value, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(record => record.Key, DataKeyComparer.Instance)
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .ToArray();
    }

    private static IReadOnlyList<PackageRecord> FindExactExternalIdentityTargets(
        StagedProviderGraph graph,
        LegacyRecordKind kind,
        string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        var recordKind = ToRecordKind(kind);
        return graph.Records.Where(record => record.Kind == recordKind)
            .Where(record =>
                record.Properties.Any(property => property.Value.Kind == DataValueKind.String &&
                    property.Name is "canonical_id" or "record_id" or "storage_key" &&
                    property.Value.StringValue.Equals(value, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(record => record.Key, DataKeyComparer.Instance)
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .ToArray();
    }

    private static IReadOnlyList<string> FindExactTypedEnhancementSetTargets(
        StagedProviderGraph graph,
        params string[] identities)
    {
        var candidates = identities
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => DataKey.TryParse(value, out var parsed) ? parsed.Identity : value.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (candidates.Count == 0) return [];

        return graph.EnhancementCatalog.Sets
            .Where(set => candidates.Contains(DataKey.Parse(set.Key).Identity) ||
                          candidates.Contains(set.Uid) ||
                          candidates.Contains(set.ShortName))
            .Select(set => set.Key)
            .Distinct(DataKeyComparer.Instance)
            .Order(DataKeyComparer.Instance)
            .ToArray();
    }

    private static bool TryLocateExactSourcePower(
        OmniSourceIndex sourceIndex,
        string originalTarget,
        string legacyFullName,
        out OmniSourceLocation location)
    {
        foreach (var identity in new[] { originalTarget, legacyFullName })
        {
            var key = ToPowerKey(identity);
            if (!string.IsNullOrWhiteSpace(key) && sourceIndex.TryLocate(key, out location) && location.Kind == RecordKind.Power)
                return true;
        }

        location = default!;
        return false;
    }

    private static bool IsHistoricalPlannerIdentity(
        StagedProviderGraph graph,
        ProviderCatalog catalog,
        string legacyFullName,
        string originalTarget)
    {
        var keys = new[] { ToPowerKey(originalTarget), ToPowerKey(legacyFullName) }
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(DataKeyComparer.Instance)
            .ToArray();
        if (keys.Length == 0) return false;

        if (graph.PlannerState.Controls.Any(control => keys.Contains(control.PowerKey, DataKeyComparer.Instance)))
            return true;

        return catalog.Entries.Any(entry =>
            entry.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly &&
            (keys.Contains(entry.TargetKey, DataKeyComparer.Instance) ||
             (!string.IsNullOrWhiteSpace(entry.HistoricalTargetKey) &&
              keys.Contains(entry.HistoricalTargetKey, DataKeyComparer.Instance))));
    }

    private static string KeyPrefix(LegacyRecordKind kind) => kind switch
    {
        LegacyRecordKind.Power => "power",
        LegacyRecordKind.Enhancement => "enhancement",
        LegacyRecordKind.EnhancementSet => "enhancement-set",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported legacy record kind.")
    };

    private static bool MatchesKind(PackageRecord record, LegacyRecordKind kind) => record.Kind == ToRecordKind(kind);

    private static LegacyCompatibilityApplicability ClassifyApplicability(
        StagedProviderGraph graph,
        LegacyRecordKind kind,
        string legacyFullName,
        string originalTarget,
        LegacyResolution resolved)
    {
        if (resolved.Status == LegacyResolutionStatus.NotApplicable)
            return LegacyCompatibilityApplicability.DependencyOnlyNotSerialized;

        if (kind != LegacyRecordKind.Power)
            return LegacyCompatibilityApplicability.BuildReferenceTranslation;

        var candidateKey = resolved.Target?.Key ?? ToPowerKey(originalTarget);
        var legacyCandidateKey = ToPowerKey(legacyFullName);

        if (string.IsNullOrWhiteSpace(candidateKey) && string.IsNullOrWhiteSpace(legacyCandidateKey))
            return LegacyCompatibilityApplicability.BuildReferenceTranslation;

        var isPlannerControl = graph.PlannerState.Controls.Any(control =>
            DataKeyComparer.Instance.Equals(control.PowerKey, candidateKey) ||
            DataKeyComparer.Instance.Equals(control.PowerKey, legacyCandidateKey));
        // LegacyLoadMap is an old-build translation snapshot. Current projection,
        // catalog, or visibility state cannot prove that an older save did not store
        // this index. In particular, powers that are hidden today may have been an
        // explicit saved power in the database version that produced the build.
        // Preserve every row as a lookup; only planner controls need a distinct label.
        return isPlannerControl
            ? LegacyCompatibilityApplicability.PlannerSynthetic
            : LegacyCompatibilityApplicability.BuildReferenceTranslation;
    }

    private static string ToPowerKey(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        if (DataKey.TryParse(value, out var parsed))
            return parsed.Kind.Equals("power", StringComparison.OrdinalIgnoreCase) ? parsed.Value : string.Empty;
        return value.Contains('.') ? new DataKey("power", value).Value : string.Empty;
    }

    private static bool TryGetCatalogPlannerOmission(
        StagedProviderGraph graph,
        ProviderCatalog catalog,
        string originalTarget,
        string legacyFullName,
        out string reason)
    {
        foreach (var key in new[] { ToPowerKey(originalTarget), ToPowerKey(legacyFullName) }
                     .Where(key => !string.IsNullOrWhiteSpace(key))
                     .Distinct(DataKeyComparer.Instance))
        {
            if (!graph.TryGet(key, out _) &&
                catalog.TryGetEntry(key, out var entry) &&
                entry.Disposition is CatalogDisposition.IntentionallyExcluded or CatalogDisposition.Unsupported)
            {
                reason = entry.Reason;
                return true;
            }
        }

        reason = string.Empty;
        return false;
    }

    private static RecordKind ToRecordKind(LegacyRecordKind kind) => kind switch
    {
        LegacyRecordKind.Power => RecordKind.Power,
        LegacyRecordKind.Enhancement => RecordKind.Enhancement,
        LegacyRecordKind.EnhancementSet => RecordKind.EnhancementSet,
        _ => RecordKind.Unknown
    };

    private static bool TryKind(string text, out LegacyRecordKind kind) => Enum.TryParse(text.Trim(), true, out kind) && kind != LegacyRecordKind.Unknown;

    private static LegacyCompatibilityAuditEntry ToAudit(LegacyCompatibilityEntry entry, ProviderId provider, string snapshotHash) => new()
    {
        Provider = provider,
        Kind = entry.Kind,
        StaticIndex = entry.StaticIndex,
        LegacyName = entry.LegacyName,
        LegacyFullName = entry.LegacyFullName,
        OriginalTarget = entry.OriginalTarget,
        Status = entry.Status,
        ResolutionMethod = entry.ResolutionMethod,
        TargetDataKey = entry.TargetDataKey,
        Reason = entry.Reason,
        SourceLine = entry.SourceLine,
        SnapshotHash = snapshotHash,
        Applicability = entry.Applicability,
        ApplicabilityEvidence = entry.ApplicabilityEvidence
    };

    private static void AddFormatError(ICollection<BuildDiagnostic> diagnostics, ProviderId provider, string path, int line, string code, string message) =>
        diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Warning,
            Code = code,
            Title = "Legacy compatibility snapshot is malformed",
            GroupKey = "legacy:malformed-snapshot",
            Message = $"Legacy mapping line {line} {message}.",
            Provider = provider,
            SourcePath = path,
            ContentCategory = "Legacy compatibility"
        });

    private sealed record LegacyResolution(
        LegacyResolutionStatus Status,
        LegacyResolutionMethod Method,
        PackageRecord? Target,
        string Reason,
        string ExplicitTargetKey = "")
    {
        public string ResolvedTargetKey => Target?.Key ?? ExplicitTargetKey;
        public static LegacyResolution Unresolved(string reason) => new(LegacyResolutionStatus.Unresolved, LegacyResolutionMethod.None, null, reason);
        public static LegacyResolution UnresolvedReviewed(LegacyResolutionMethod method, string reason) =>
            new(LegacyResolutionStatus.Unresolved, method, null, reason);
    }
}

internal sealed record LegacyImportResult(
    IReadOnlyList<LegacyCompatibilityEntry> Entries,
    IReadOnlyList<LegacyCompatibilityAuditEntry> Audits,
    byte[] HistoricalEpochBundleGzip)
{
    public IReadOnlyList<ScopedBuildTranslation> ScopedTranslations { get; init; } = [];
    public static LegacyImportResult Empty { get; } = new([], [], []);
}
