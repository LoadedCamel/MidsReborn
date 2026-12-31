using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public sealed class DatabaseBuildEngine : IDatabaseBuildEngine
{
    private readonly ProviderPackageReader _reader = new();
    private readonly ProviderPackageWriter _writer = new();

    public async Task<BuildResult> BuildAsync(
        BuildRequest request,
        IProgress<BuilderEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var runId = Guid.NewGuid().ToString("N");
        var sessionId = string.IsNullOrWhiteSpace(request.SessionId) ? runId : request.SessionId;
        var startedAtUtc = DateTimeOffset.UtcNow;
        var outputExistedBeforeBuild = request.Operation == BuilderOperation.PackageBuild && File.Exists(request.OutputPath);
        var outputHashBeforeBuild = outputExistedBeforeBuild ? TryComputeFileSha256(request.OutputPath) : string.Empty;
        if (progress is not null) progress = new CorrelatedProgress(progress, sessionId);
        var stopwatch = Stopwatch.StartNew();
        var counters = new BuildCounters();
        var diagnostics = new List<BuildDiagnostic>();
        var differences = Array.Empty<RecordDifference>();
        IReadOnlyList<RuleAuditEntry> ruleAudits = [];
        var catalogCoverage = new CatalogCoverageSummary();
        IReadOnlyList<CatalogCoverageRow> catalogCoverageRows = [];
        IReadOnlyList<CatalogCoverageGroup> catalogCoverageGroups = [];
        IReadOnlyList<CatalogAuditEntry> catalogAudits = [];
        IReadOnlyList<ImportedPowerChoice> importedPowerChoices = [];
        IReadOnlyList<LegacyCompatibilityAuditEntry> legacyCompatibility = [];
        var sourceRevision = string.Empty;
        var inputDigest = string.Empty;
        var discoveryReportPath = string.Empty;
        ProviderCatalog? catalog = null;
        PlannerRuleSet? rules = null;
        ProviderDatabaseMetadata? databaseMetadata = request.DatabaseMetadata;
        PackageWriteResult? writeResult = null;
        var outputRecordCount = 0;
        var outputProjectionCount = 0;

        Report(progress, runId, request.Provider, BuilderEventType.RunStarted, message: $"Building {request.Provider}.");
        try
        {
            ValidateRequest(request);
            databaseMetadata ??= ProviderDatabaseMetadataStore.Load(request.MetadataDirectory, request.Provider);
            rules = PlannerRuleSet.Load(request.RulesDirectory, request.Provider);
            catalog = ProviderCatalog.Load(request.CatalogDirectory, request.Provider);
            var graph = new StagedProviderGraph();
            var schemaAudit = new OmniSchemaAudit();
            var normalizer = new OmniRecordNormalizer(schemaAudit);
            var normalizedInputs = new List<(string Path, string Hash)>();

            StartStage(progress, runId, request.Provider, BuilderStage.Discovering);
            var files = OmniSourceFileDiscovery.EnumerateRecords(request.SourceDirectory);
            counters.FilesDiscovered = files.Count;
            var sourceIndex = await OmniSourceIndex.BuildAsync(
                request.Provider,
                request.SourceDirectory,
                files,
                cancellationToken).ConfigureAwait(false);
            counters.IndexedSourceRecords = sourceIndex.Locations.Count;
            counters.EquivalentDuplicates += sourceIndex.Duplicates.Count(duplicate => duplicate.Equivalent);
            counters.ConflictingDuplicates += sourceIndex.Duplicates.Count(duplicate => !duplicate.Equivalent);
            foreach (var duplicate in sourceIndex.Duplicates.Where(duplicate => !duplicate.Equivalent))
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBUPSERT001",
                    Title = "Two source records claim the same stable key",
                    GroupKey = "upsert:conflicting-source-identity",
                    Message = $"'{duplicate.Key}' is supplied by both '{duplicate.FirstRelativePath}' and '{duplicate.DuplicateRelativePath}' with different content.",
                    Provider = request.Provider,
                    RecordKey = duplicate.Key,
                    SourcePath = duplicate.DuplicateRelativePath,
                    SuggestedResolution = "Correct the Omni identity or add a reviewed source correction; clean builds never use last-file-wins replacement."
                });
            }
            normalizedInputs.AddRange(sourceIndex.Locations.Select(location => (location.RelativePath, location.SourceHash)));
            CompleteStage(progress, runId, request.Provider, BuilderStage.Discovering, counters);

            // Omni message-store diagnostics are intentionally outside this remediation.
            // Their raw diagnostics.json file remains available for a later source-quality pass.

            StartStage(progress, runId, request.Provider, BuilderStage.Importing);
            for (var i = 0; i < files.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = files[i];
                if (Path.GetFileName(path).Equals("diagnostics.json", StringComparison.OrdinalIgnoreCase))
                {
                    counters.FilesRead++;
                    continue;
                }

                // Power, powerset and entity bodies are indexed but not eagerly
                // normalized. Exact roots/dependencies load them below.
                if (sourceIndex.IsIndexedPath(path))
                {
                    counters.FilesRead++;
                    continue;
                }

                try
                {
                    var normalizedRecords = await normalizer.ReadAsync(request.SourceDirectory, path, cancellationToken).ConfigureAwait(false);
                    counters.FilesRead++;
                    foreach (var normalized in normalizedRecords)
                    {
                        normalizedInputs.Add((normalized.Record.SourcePath, normalized.Record.SourceHash));
                        counters.Imported++;
                        switch (graph.AddRecord(normalized.Record))
                        {
                            case AddRecordOutcome.Imported:
                                break;
                            case AddRecordOutcome.EquivalentDuplicate:
                                counters.EquivalentDuplicates++;
                                break;
                            case AddRecordOutcome.ConflictingDuplicate:
                                counters.ConflictingDuplicates++;
                                graph.TryGet(normalized.Record.Key, out var first);
                                diagnostics.Add(new BuildDiagnostic
                                {
                                    Severity = DiagnosticSeverity.Error,
                                    Code = "MRBUPSERT001",
                                    Title = "Two source records claim the same stable key",
                                    GroupKey = "upsert:conflicting-source-identity",
                                    Message = $"'{normalized.Record.Key}' is supplied by both '{first?.SourcePath}' and '{normalized.Record.SourcePath}' with different content.",
                                    Provider = request.Provider,
                                    RecordKey = normalized.Record.Key,
                                    SourcePath = normalized.Record.SourcePath,
                                    SuggestedResolution = "Correct the Omni identity or add a reviewed source correction; clean builds never use last-file-wins replacement."
                                });
                                break;
                        }
                    }
                }
                catch (JsonException ex)
                {
                    diagnostics.Add(new BuildDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = "MRBJSON001",
                        Message = ex.Message,
                        Provider = request.Provider,
                        SourcePath = Path.GetRelativePath(request.SourceDirectory, path).Replace('\\', '/')
                    });
                }

                if (i % 100 == 0 || i == files.Count - 1)
                {
                    Report(progress, runId, request.Provider, BuilderEventType.ProgressChanged,
                        BuilderStage.Importing, files.Count == 0 ? 1 : (i + 1d) / files.Count,
                        $"Read {i + 1:N0} of {files.Count:N0} files.", counters);
                }
            }
            diagnostics.AddRange(schemaAudit.CreateDiagnostics(request.Provider));
            CompleteStage(progress, runId, request.Provider, BuilderStage.Importing, counters);

            normalizedInputs.AddRange(ProviderRuntimeParameterCompiler.GetCombatModifierInputIdentities(request.SourceDirectory));
            sourceRevision = OmniRecordNormalizer.ReadSourceRevision(request.SourceDirectory);
            inputDigest = ProviderBuildInputDigest.Compute(normalizedInputs, sourceRevision, catalog.Digest, rules.Digest, databaseMetadata.Digest);

            var materializer = new ProviderGraphMaterializer(
                    graph,
                    sourceIndex,
                    catalog,
                    rules,
                    request.Provider,
                    diagnostics);
            var materialization = await materializer.MaterializeAsync(cancellationToken).ConfigureAwait(false);
            counters.MaterializedSourceRecords = materialization.LoadedRecordCount;
            counters.Imported += materialization.LoadedRecordCount;

            ProviderOriginCompiler.Compile(graph, request.Provider, diagnostics);

            StartStage(progress, runId, request.Provider, BuilderStage.ApplyingRules);
            rules.ApplyProviderFacts(graph, request.Provider, diagnostics, rules.PendingFixedPowerSlotFacts);
            rules.ApplyPlannerOverrides(graph, request.Provider, diagnostics);
            rules.ValidatePlayableArchetypeCaps(graph, request.Provider, diagnostics);
            CosmeticDependencyPruner.Prune(graph, request.Provider, diagnostics);
            // Omni exports Boosts payloads as flat power JSON files without the
            // owning powerset index records Mids needs for membership, editor
            // browsing, and enhancement-link integrity.  Recreate only those
            // exact structural containers; they do not become planner roots.
            EnhancementPowerContainerCompiler.Compile(graph);
            CompleteStage(progress, runId, request.Provider, BuilderStage.ApplyingRules, counters);

            StartStage(progress, runId, request.Provider, BuilderStage.ResolvingReferences);
            var dependencyOnlyPowersets = catalog.Families
                .Where(family => family.Disposition == CatalogDisposition.DependencyOnly)
                .Select(family => family.PowersetKey)
                .ToHashSet(DataKeyComparer.Instance);
            var referenceResolver = new OmniReferenceResolver(
                graph,
                request.Provider,
                diagnostics,
                sourceIndex,
                dependencyOnlyPowersets);
            referenceResolver.ResolveAll();
            HomecomingReviewedScopeExclusions.Validate(graph, request.Provider, diagnostics);
            CatalogGrantReplacementValidator.Validate(graph, catalog, request.Provider, diagnostics);
            PlannerStateCompiler.Compile(graph, rules, request.Provider, diagnostics);
            PowerContentClassifier.CompilePlannerClickBuffMetadata(graph, diagnostics, request.Provider);
            PowerContentClassifier.CompileFieryAuraConsumeScenarioMetadata(graph, diagnostics, request.Provider);
            PowerContentClassifier.CompileExecutedPayloadScenarioMetadata(graph, diagnostics, request.Provider);
            PowerContentClassifier.CompileIncarnateLevelShiftMetadata(graph, diagnostics, request.Provider);
            PowerContentClassifier.CompileComputedTeamInherentMetadata(graph, request.Provider, diagnostics);
            CompleteStage(progress, runId, request.Provider, BuilderStage.ResolvingReferences, counters);

            StartStage(progress, runId, request.Provider, BuilderStage.SelectingScope);
            var preScopeCount = graph.Records.Count;
            var preScopeEntities = graph.Records.Count(r => r.Kind == RecordKind.Entity);
            ReportScopeMilestone(progress, runId, request.Provider, 0.05, "Selecting provider records.", counters);
            var scope = new ProviderScopeSelector(graph, catalog, request.Provider, diagnostics).Select();
            HomecomingReviewedScopeExclusions.ValidateScope(graph, scope, request.Provider, diagnostics);
            // Scope selection establishes the authoritative player-facing
            // visibility. Compile optional scenario controls only after that
            // boundary so hidden NPC/dependency powers never acquire UI inputs.
            PowerContentClassifier.CompileMeaningfulVariableEffectScenarioMetadata(
                graph, diagnostics, request.Provider);
            rules.ApplyFinalPlannerOverrides(graph, request.Provider, diagnostics);
            PowerContentClassifier.ReportUnreviewedTimedSelfStackCandidates(
                graph, diagnostics, request.Provider);
            ReportScopeMilestone(progress, runId, request.Provider, 0.18, "Finalizing engagement and references.", counters);
            PlannerStateCompiler.FinalizeEngagementEligibility(graph, request.Provider, diagnostics);
            referenceResolver.ReportUnresolved(scope.Retained);
            AddUnsupportedExpressionDiagnostics(graph, scope, request.Provider, diagnostics);
            AttributeSourceDiagnostics(graph, scope, diagnostics, request.Provider);
            ReportScopeMilestone(progress, runId, request.Provider, 0.34, "Analyzing catalog coverage.", counters);
            var coverage = CatalogCoverageAnalyzer.Analyze(graph, catalog, request.Provider, scope, diagnostics, sourceIndex);
            ReportScopeMilestone(progress, runId, request.Provider, 0.48, "Auditing canonical identities.", counters);
            CanonicalPowerIdentityAuditor.Audit(graph, catalog, request.Provider, diagnostics);
            catalogCoverage = coverage.Summary;
            catalogCoverageRows = coverage.Rows;
            catalogCoverageGroups = coverage.Groups;
            catalogAudits = coverage.Audits;
            importedPowerChoices = CreateImportedPowerChoices(request.Provider, sourceIndex, coverage.Rows);
            ReportScopeMilestone(progress, runId, request.Provider, 0.60, "Pruning excluded records.", counters);
            foreach (var diagnostic in diagnostics.Where(d => !string.IsNullOrWhiteSpace(d.RecordKey) && !scope.Retained.Contains(d.RecordKey)))
            {
                diagnostic.Impact = DiagnosticImpactKind.OutsideRetainedScope;
                diagnostic.PlayableReachable = false;
                if (diagnostic.Code.StartsWith("OPP", StringComparison.OrdinalIgnoreCase))
                    diagnostic.Severity = DiagnosticSeverity.Information;
            }

            foreach (var record in graph.Records.Where(r => scope.Retained.Contains(r.Key)))
            {
                record.References.RemoveAll(reference =>
                {
                    if (scope.Retained.Contains(reference.TargetKey)) return false;
                    if (scope.HardExcluded.Contains(reference.TargetKey)) return true;
                    // Optional source relationships may legitimately name provider records
                    // which are absent from a reduced/test export. Required links have already
                    // been reported by the reference resolver and must remain for validation.
                    // Enhancement and set-bonus completeness is additionally enforced by the
                    // strict runtime compiler after their exact payload powers are materialized.
                    return !reference.Required;
                });
            }

            foreach (var key in scope.Retained)
            {
                if (!graph.TryGet(key, out var retainedRecord)) continue;
                SetRecordProperty(retainedRecord, "retention_path",
                    DataValue.From(scope.RetentionReasons.GetValueOrDefault(key, "Verified provider root.")));
            }
            counters.Pruned = graph.RetainOnly(scope.Retained);
            PowerContentClassifier.CompileAssassinsFocusProbability(graph, diagnostics, request.Provider);
            ReportScopeMilestone(progress, runId, request.Provider, 0.73, "Compiling placements and power choices.", counters);
            RelationalPowerPlacementCompiler.Compile(graph);
            PowerChoiceGroupCompiler.Compile(graph);
            // LegacyLoadMap is a character-build translation dictionary. Compile
            // it only after final package scope is known, and never let its rows
            // Compile enhancements while every exact Boost, Set Bonus, recipe, salvage,
            // proc and pet dependency retained by scope is still available.  Mids consumes
            // this typed section directly and never reconstructs enhancement semantics.
            ReportScopeMilestone(progress, runId, request.Provider, 0.84, "Compiling enhancement data.", counters);
            graph.EnhancementCatalog = EnhancementCatalogCompiler.Compile(graph, request.Provider, diagnostics);

            // materialize or retain database content.
            ReportScopeMilestone(progress, runId, request.Provider, 0.93, "Compiling legacy translations.", counters);
            var legacyImport = LegacyMapImporter.Import(request, graph, sourceIndex, catalog, rules, counters, diagnostics);
            graph.LegacyCompatibility.AddRange(legacyImport.Entries);
            graph.ScopedBuildTranslations.AddRange(legacyImport.ScopedTranslations);
            graph.HistoricalCompatibilityEpochBundleGzip = legacyImport.HistoricalEpochBundleGzip;
            legacyCompatibility = legacyImport.Audits;
            ReportScopeMilestone(progress, runId, request.Provider, 0.98, "Finalizing retained-record counters.", counters);
            var serializableRecords = graph.Records.Where(record => record.Kind != RecordKind.Progression).ToArray();
            counters.Retained = serializableRecords.Length;
            counters.PlayerPowers = serializableRecords.Count(r => r.Kind == RecordKind.Power && r.Visibility == RecordVisibility.Selectable);
            counters.CompatibilityOnlyRecords = 0;
            counters.HiddenDependencies = serializableRecords.Count(r => r.Visibility == RecordVisibility.HiddenDependency);
            counters.PetEntities = serializableRecords.Count(r => r.Kind == RecordKind.Entity);
            counters.ExcludedEntities = preScopeEntities - counters.PetEntities;
            Report(progress, runId, request.Provider, BuilderEventType.DependencyClosureUpdated,
                BuilderStage.SelectingScope, 1,
                $"Retained {counters.Retained:N0} planner records from {preScopeCount:N0} materialized source records. The legacy build map did not seed package content.",
                counters);
            CompleteStage(progress, runId, request.Provider, BuilderStage.SelectingScope, counters);

            var manifest = new ProviderManifest
            {
                Provider = request.Provider,
                PackageVersion = databaseMetadata.DatabaseVersion,
                SourceRevision = sourceRevision,
                MinimumApplicationVersion = request.MinimumApplicationVersion,
                BuildTimestampUtc = string.Empty,
                DatabaseIdentity = new ProviderDatabaseIdentity
                {
                    Issue = databaseMetadata.Identity.Issue,
                    ContentUnit = databaseMetadata.Identity.ContentUnit,
                    ContentUnitNumber = databaseMetadata.Identity.ContentUnitNumber,
                    DatabaseDate = databaseMetadata.Identity.DatabaseDate
                },
                DevelopmentPackage = request.DevelopmentPackage,
                BuilderVersion = ReadBuilderVersion(),
                CatalogRevision = catalog.CatalogRevision,
                CatalogSha256 = catalog.Digest,
                RulesSha256 = rules.Digest,
                InputDigestSha256 = inputDigest,
                RuntimeProfileId = $"{request.Provider.ToString().ToLowerInvariant()}-runtime-v2",
                CatalogReviewStatus = catalogCoverage.ReviewStatus == CatalogReviewStatus.Complete
                    ? CatalogReviewReadinessStatus.Complete
                    : CatalogReviewReadinessStatus.Draft,
                CatalogEntryCount = catalog.Entries.Count + catalog.Families.Count + catalog.IncarnateBranches.All.Count(),
                CatalogCoverageCount = catalogCoverage.Total,
                CatalogOrphanCount = catalogCoverage.CatalogOrphans,
                CatalogUnresolvedCount = catalogCoverage.UnresolvedCandidates,
                LocalDatabase = new LocalDatabaseMetadata
                {
                    DatabaseId = request.DevelopmentPackage
                        ? $"development:{request.Provider.ToString().ToLowerInvariant()}"
                        : $"official:{request.Provider.ToString().ToLowerInvariant()}",
                    DisplayName = request.Provider.ToString(),
                    BaseProvider = request.Provider
                },
                Statistics = CreateStatistics(counters)
            };
            var progression = ProviderProgressionCompiler.Compile(graph, rules, request.Provider, diagnostics);
            var runtimeParameters = ProviderRuntimeParameterCompiler.Compile(
                graph, request.Provider, catalog, rules, request.DevelopmentPackage, diagnostics,
                request.SourceDirectory);
            var package = graph.ToPackage(manifest, progression, runtimeParameters);
            // Builder rules and scope use the complete export. The deliverable keeps
            // gameplay, presentation and provenance, without source-only server UI
            // fields or pet costume variants that the planner cannot evaluate.
            OmniSourceFieldPolicy.ProjectPackage(package);
            if (runtimeParameters.Blocks.Any(block =>
                    block.Category == RuntimeParameterCategory.CombatModifierTables && block.Complete))
            {
                package.StaticPlannerProfile = ProviderRuntimeParameterCompiler.CompileStaticPlannerProfile(runtimeParameters);
            }
            // Provider images are curated and installed alongside the database,
            // never embedded in the data-only package.
            package.Assets.Clear();
            diagnostics.AddRange(BuildTranslationFixtureGate.Evaluate(package).Select(finding =>
            {
                if (!request.DevelopmentPackage) finding.Severity = DiagnosticSeverity.Error;
                return finding;
            }));
            outputRecordCount = package.Records.Count;
            outputProjectionCount = package.Projections.Count;

            StartStage(progress, runId, request.Provider, BuilderStage.Validating);
            Report(progress, runId, request.Provider, BuilderEventType.PackageValidationStarted, BuilderStage.Validating);
            var validation = ProviderPackageValidator.Validate(package, request.DevelopmentPackage
                ? PackageValidationOptions.Development
                : PackageValidationOptions.ReleaseCandidate);
            diagnostics.AddRange(validation.Diagnostics.Select(d => new BuildDiagnostic
            {
                Severity = d.Severity,
                Code = d.Code,
                Message = d.Message,
                Provider = request.Provider,
                RecordKey = d.RecordKey,
                SourcePath = d.SourcePath,
                SourceField = d.SourceField,
                PlayableReachable = true
            }));
            Report(progress, runId, request.Provider, BuilderEventType.PackageValidationCompleted, BuilderStage.Validating,
                message: validation.IsValid ? "Package validation succeeded." : "Package validation failed.");
            CompleteStage(progress, runId, request.Provider, BuilderStage.Validating, counters);

            rules.ApplyWaivers(diagnostics, counters, graph, request.SourceDirectory);
            ruleAudits = rules.CreateAuditEntries(graph, request.Provider, diagnostics);
            NormalizeDiagnostics(diagnostics);
            UpdateDiagnosticCounters(counters, diagnostics);
            EmitDiagnostics(progress, runId, request.Provider, diagnostics);

            StartStage(progress, runId, request.Provider, BuilderStage.Comparing);
            ProviderPackage? previous = null;
            if (request.Operation == BuilderOperation.PackageBuild &&
                !string.IsNullOrWhiteSpace(request.PreviousPackagePath) && File.Exists(request.PreviousPackagePath))
            {
                try
                {
                    previous = await _reader.ReadAsync(request.PreviousPackagePath, cancellationToken).ConfigureAwait(false);
                }
                catch (UnsupportedPackageSchemaException ex) when (
                    ex.ActualSchemaVersion > 0 && ex.ActualSchemaVersion < ProviderManifest.CurrentSchemaVersion)
                {
                    var diagnostic = new BuildDiagnostic
                    {
                        Severity = DiagnosticSeverity.Information,
                        Code = "MRBDIFF001",
                        Title = "Comparison baseline reset after package schema upgrade",
                        GroupKey = "package:baseline-schema-reset",
                        Message = $"The schema-{ex.ActualSchemaVersion} experimental package is not compared with schema {ProviderManifest.CurrentSchemaVersion}. This successful package becomes the new comparison baseline.",
                        Provider = request.Provider,
                        SourcePath = request.PreviousPackagePath,
                        Impact = DiagnosticImpactKind.OutsideRetainedScope,
                        SuggestedResolution = "No correction is required. Rebuild once to establish the new baseline."
                    };
                    diagnostics.Add(diagnostic);
                    Report(progress, runId, request.Provider, BuilderEventType.DiagnosticAdded, diagnostic: diagnostic, message: diagnostic.Message);
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or ProtoBuf.ProtoException)
                {
                    var reason = ex.Message.ReplaceLineEndings(" ");
                    if (reason.Length > 400)
                    {
                        reason = $"{reason[..400]}…";
                    }
                    var diagnostic = new BuildDiagnostic
                    {
                        Severity = DiagnosticSeverity.Warning,
                        Code = "MRBDIFF001",
                        Title = "Previous package is unavailable for comparison",
                        GroupKey = "package:previous-invalid",
                        Message = $"The previous experimental package could not be validated and was not used for comparison: {reason}",
                        Provider = request.Provider,
                        SourcePath = request.PreviousPackagePath,
                        SuggestedResolution = "Rebuild once to replace the obsolete experimental package."
                    };
                    diagnostics.Add(diagnostic);
                    UpdateDiagnosticCounters(counters, diagnostics);
                    Report(progress, runId, request.Provider, BuilderEventType.DiagnosticAdded, diagnostic: diagnostic, message: diagnostic.Message);
                }
            }

            if (!request.DevelopmentPackage && previous is not null && !previous.Manifest.DevelopmentPackage &&
                Version.TryParse(previous.Manifest.PackageVersion, out var previousVersion) &&
                Version.TryParse(package.Manifest.PackageVersion, out var preparedVersion) &&
                preparedVersion <= previousVersion)
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBMETA001",
                    Title = "A new database version must be prepared",
                    GroupKey = "database-identity:version-not-advanced",
                    Message = $"Release version {preparedVersion} is not newer than the previously packaged {previousVersion} database.",
                    Provider = request.Provider,
                    SourcePath = databaseMetadata.SourcePath,
                    SuggestedResolution = "Use Create next database version, then rebuild the release candidate."
                });
            }

            differences = PackageDiffer.Compare(previous, package).ToArray();
            counters.Added = differences.Count(difference => difference.Difference == RecordDifferenceKind.Added);
            counters.Changed = differences.Count(difference => difference.Difference == RecordDifferenceKind.Changed);
            counters.Unchanged = differences.Count(difference => difference.Difference == RecordDifferenceKind.Unchanged);
            counters.Removed = differences.Count(d => d.Difference == RecordDifferenceKind.Removed);
            ReportDifferenceBatches(progress, runId, request.Provider, differences);
            CompleteStage(progress, runId, request.Provider, BuilderStage.Comparing, counters);

            var hasUnwaivedErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && !d.Waived);
            // Structural/source errors are never publishable. Catalog coverage
            // findings are informational; they do not turn a valid graph into a
            // failed package. FailOnSourceErrors remains
            // read-compatible for older callers and intentionally has no bypass
            // effect.
            if (request.Operation == BuilderOperation.PackageBuild && !hasUnwaivedErrors)
            {
                StartStage(progress, runId, request.Provider, BuilderStage.Writing);
                writeResult = await _writer.WriteAtomicAsync(
                        package,
                        request.OutputPath,
                        cancellationToken,
                        request.RuntimeVerifier)
                    .ConfigureAwait(false);
                try
                {
                    foreach (var operation in rules.PlannerOverrides)
                    {
                        if (!graph.TryGet(operation.Key, out var reviewed)) continue;
                        var expectedHash = operation.Shared
                            ? operation.ExpectedSourceHashes.GetValueOrDefault(
                                request.Provider.ToString().ToLowerInvariant(), string.Empty)
                            : operation.ExpectedSourceHash;
                        if (expectedHash.Length != 64 ||
                            !expectedHash.Equals(reviewed.SourceHash, StringComparison.OrdinalIgnoreCase)) continue;
                        OmniSourceGuard.ArchiveReviewedSource(request.Provider, request.SourceDirectory,
                            reviewed.SourcePath, expectedHash);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                  JsonException or ArgumentException or NotSupportedException)
                {
                    diagnostics.Add(new BuildDiagnostic
                    {
                        Severity = DiagnosticSeverity.Warning,
                        Code = "MRBREVIEW001",
                        Message = $"The package was written, but reviewed source evidence could not be archived: {exception.Message}",
                        Provider = request.Provider,
                        SuggestedResolution = "Keep a copy of the reviewed export beside 'current' so future stale rules can still show a source diff."
                    });
                }
                CompleteStage(progress, runId, request.Provider, BuilderStage.Writing, counters);
            }

            if (request.Operation == BuilderOperation.Discovery &&
                !string.IsNullOrWhiteSpace(request.DiscoveryReportPath))
            {
                discoveryReportPath = request.DiscoveryReportPath;
                await CatalogDiscoveryReportSerializer.WriteAsync(discoveryReportPath, request.Provider, sourceRevision, inputDigest, catalog, coverage, cancellationToken).ConfigureAwait(false);
            }

            stopwatch.Stop();
            var result = CreateResult(sessionId, runId, request, databaseMetadata, counters, diagnostics, differences, ruleAudits, catalogCoverage, catalogCoverageRows, catalogCoverageGroups, catalogAudits, importedPowerChoices, legacyCompatibility, writeResult, sourceRevision, catalog.CatalogRevision, catalog.Digest, rules.Digest, inputDigest, discoveryReportPath, stopwatch.Elapsed, startedAtUtc, false, outputExistedBeforeBuild, outputHashBeforeBuild, outputRecordCount, outputProjectionCount);
            if (request.Operation == BuilderOperation.PackageBuild &&
                !string.IsNullOrWhiteSpace(request.ReportPath))
                await WriteReportAsync(result, request.ReportPath, cancellationToken).ConfigureAwait(false);
            Report(progress, runId, request.Provider, BuilderEventType.RunCompleted, BuilderStage.Completed, 1,
                result.Succeeded ? "Build completed." : "Build completed with blocking diagnostics.", counters);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            NormalizeDiagnostics(diagnostics);
            UpdateDiagnosticCounters(counters, diagnostics);
            var result = CreateResult(sessionId, runId, request, databaseMetadata, counters, diagnostics, differences, ruleAudits, catalogCoverage, catalogCoverageRows, catalogCoverageGroups, catalogAudits, importedPowerChoices, legacyCompatibility, null, sourceRevision, catalog?.CatalogRevision ?? 0, catalog?.Digest ?? string.Empty, rules?.Digest ?? string.Empty, inputDigest, discoveryReportPath, stopwatch.Elapsed, startedAtUtc, true, outputExistedBeforeBuild, outputHashBeforeBuild, outputRecordCount, outputProjectionCount);
            Report(progress, runId, request.Provider, BuilderEventType.RunCancelled, message: "Build cancelled safely.", counters: counters);
            return result;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBBUILD001",
                Message = ex.ToString(),
                Provider = request.Provider
            });
            NormalizeDiagnostics(diagnostics);
            UpdateDiagnosticCounters(counters, diagnostics);
            var result = CreateResult(sessionId, runId, request, databaseMetadata, counters, diagnostics, differences, ruleAudits, catalogCoverage, catalogCoverageRows, catalogCoverageGroups, catalogAudits, importedPowerChoices, legacyCompatibility, null, sourceRevision, catalog?.CatalogRevision ?? 0, catalog?.Digest ?? string.Empty, rules?.Digest ?? string.Empty, inputDigest, discoveryReportPath, stopwatch.Elapsed, startedAtUtc, false, outputExistedBeforeBuild, outputHashBeforeBuild, outputRecordCount, outputProjectionCount);
            Report(progress, runId, request.Provider, BuilderEventType.RunFailed, message: ex.Message, counters: counters);
            return result;
        }
    }

    private static void ValidateRequest(BuildRequest request)
    {
        if (request.Provider == ProviderId.Unknown) throw new ArgumentException("A provider must be selected.", nameof(request));
        if (!Directory.Exists(request.SourceDirectory)) throw new DirectoryNotFoundException(request.SourceDirectory);
        if (string.IsNullOrWhiteSpace(request.OutputPath)) throw new ArgumentException("An output package path is required.", nameof(request));
        if (request.Operation == BuilderOperation.PackageBuild && !request.DevelopmentPackage && request.RuntimeVerifier is null)
        {
            throw new ArgumentException(
                "A non-development package build requires a strict Mids runtime verifier. " +
                "Use Prepare Current Database for Release with a matching local Mids executable.",
                nameof(request));
        }
    }

    private static void ReadSourceDiagnostics(BuildRequest request, List<BuildDiagnostic> diagnostics)
    {
        var path = Path.Combine(request.SourceDirectory, "diagnostics.json");
        if (!File.Exists(path)) return;
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        if (document.RootElement.ValueKind != JsonValueKind.Array) return;

        foreach (var item in document.RootElement.EnumerateArray())
        {
            var severityValue = item.TryGetProperty("severity", out var severityElement) && severityElement.TryGetInt32(out var parsed) ? parsed : 0;
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = severityValue >= 2 ? DiagnosticSeverity.Error : severityValue == 1 ? DiagnosticSeverity.Warning : DiagnosticSeverity.Information,
                Code = item.TryGetProperty("code", out var code) ? code.GetString() ?? "OMNI" : "OMNI",
                Message = item.TryGetProperty("message", out var message) ? message.GetString() ?? string.Empty : string.Empty,
                Provider = request.Provider,
                SourcePath = item.TryGetProperty("source", out var source) ? source.GetString() ?? path : path,
                ContentCategory = "Omni source quality",
                GroupKey = $"source:{(item.TryGetProperty("code", out var groupCode) ? groupCode.GetString() ?? "OMNI" : "OMNI")}",
                Impact = DiagnosticImpactKind.UnresolvedSourceAssociation,
                SuggestedResolution = "Review the OmniParser diagnostic and add a fingerprinted provider waiver only when it cannot affect planner calculations."
            });
        }
    }

    private static void AttributeSourceDiagnostics(
        StagedProviderGraph graph,
        ScopeResult scope,
        List<BuildDiagnostic> diagnostics,
        ProviderId provider)
    {
        var sourceDiagnostics = diagnostics.Where(diagnostic => diagnostic.Code.StartsWith("OPP", StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var sourceDiagnostic in sourceDiagnostics)
        {
            var tokens = Regex.Matches(sourceDiagnostic.Message, @"\bP\d+\b", RegexOptions.CultureInvariant)
                .Select(match => match.Value)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var matches = graph.Records
                .Select(record => new { Record = record, Field = FindTokenField(record.Properties, tokens) })
                .Where(match => !string.IsNullOrWhiteSpace(match.Field))
                .ToArray();
            if (matches.Length == 0)
            {
                if (sourceDiagnostic.Code is "OPP7447" or "OPP7457")
                {
                    sourceDiagnostic.Severity = DiagnosticSeverity.Information;
                    sourceDiagnostic.Impact = DiagnosticImpactKind.OutsideRetainedScope;
                    sourceDiagnostic.ContentCategory = "NPC source outside retained scope";
                    sourceDiagnostic.Title = "NPC message text is missing outside the playable package";
                    sourceDiagnostic.GroupKey = "source:npc-outside-scope";
                    sourceDiagnostic.SuggestedResolution = "No planner action is required unless a retained player pet later references one of these records.";
                }
                continue;
            }

            diagnostics.Remove(sourceDiagnostic);
            foreach (var match in matches)
            {
                var retained = scope.Retained.Contains(match.Record.Key);
                var compatibilityOnly = scope.CompatibilityOnly.Contains(match.Record.Key);
                var playablePresentation = retained && !compatibilityOnly &&
                                           (match.Record.Playable || match.Record.Visibility is RecordVisibility.Selectable or RecordVisibility.DisplayOnly || match.Record.Kind == RecordKind.Archetype);
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = retained ? sourceDiagnostic.Severity : DiagnosticSeverity.Information,
                    Code = sourceDiagnostic.Code,
                    Title = playablePresentation ? "Playable display text is missing from the provider message store" : "Provider display text is missing outside playable scope",
                    GroupKey = playablePresentation ? "source:playable-presentation" : "source:outside-scope",
                    Message = sourceDiagnostic.Message,
                    Provider = provider,
                    RecordKey = match.Record.Key,
                    SourcePath = match.Record.SourcePath,
                    SourceField = match.Field,
                    ContentCategory = playablePresentation ? "Playable presentation" : "Source quality outside retained scope",
                    DependencyPath = compatibilityOnly ? "Retained only for hidden build compatibility." : retained ? "Retained by provider playable/dependency scope." : "Source record was pruned.",
                    PlayableReachable = playablePresentation,
                    Impact = playablePresentation
                        ? DiagnosticImpactKind.PlayablePresentation
                        : compatibilityOnly || retained ? DiagnosticImpactKind.HiddenDependency : DiagnosticImpactKind.OutsideRetainedScope,
                    SuggestedResolution = playablePresentation
                        ? "Recover the authoritative provider message text; do not guess or waive a player-visible missing description."
                        : "No planner action is required unless this record becomes playable-reachable."
                });
            }
        }
    }

    private static string FindTokenField(IEnumerable<DataProperty> properties, IReadOnlyCollection<string> tokens, string prefix = "")
    {
        if (tokens.Count == 0) return string.Empty;
        foreach (var property in properties)
        {
            var path = string.IsNullOrWhiteSpace(prefix) ? property.Name : $"{prefix}.{property.Name}";
            if (ContainsToken(property.Value, tokens)) return path;
        }
        return string.Empty;
    }

    private static bool ContainsToken(DataValue value, IReadOnlyCollection<string> tokens) => value.Kind switch
    {
        DataValueKind.String => tokens.Contains(value.StringValue, StringComparer.Ordinal),
        DataValueKind.List => value.Items.Any(item => ContainsToken(item, tokens)),
        DataValueKind.Object => value.Properties.Any(property => ContainsToken(property.Value, tokens)),
        _ => false
    };

    private static void AddUnsupportedExpressionDiagnostics(
        StagedProviderGraph graph,
        ScopeResult scope,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        foreach (var record in graph.Records.Where(record => scope.Retained.Contains(record.Key)))
        foreach (var condition in record.Requirements.Concat(record.Conditions)
                     .Where(condition => condition.EvaluationMode == EvaluationMode.Unsupported))
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBEXPR001",
                Title = "Playable dependency contains an unsupported expression",
                GroupKey = "expression:unsupported-reachable",
                Message = $"'{record.Key}' has an unsupported '{condition.Context}' expression: {condition.Explanation}",
                Provider = provider,
                RecordKey = record.Key,
                SourcePath = record.SourcePath,
                SourceField = condition.Context,
                DependencyPath = scope.RetentionReasons.GetValueOrDefault(record.Key, string.Empty),
                PlayableReachable = !scope.CompatibilityOnly.Contains(record.Key),
                Impact = scope.CompatibilityOnly.Contains(record.Key)
                    ? DiagnosticImpactKind.HiddenDependency
                    : DiagnosticImpactKind.PlayableCalculation,
                SuggestedResolution = "Implement the expression node or add an exact, source-guarded waiver only when it cannot affect calculations."
            });
        }
    }

    private static string ReadManagedTimestamp(string sourceDirectory)
    {
        var marker = Path.Combine(sourceDirectory, ".omniparser-managed");
        if (!File.Exists(marker)) return DateTimeOffset.UnixEpoch.ToString("O");
        var line = File.ReadLines(marker).FirstOrDefault(l => l.StartsWith("updatedAtUtc=", StringComparison.OrdinalIgnoreCase));
        return line is null ? DateTimeOffset.UnixEpoch.ToString("O") : line[(line.IndexOf('=') + 1)..].Trim();
    }

    private static string ReadBuilderVersion()
    {
        var version = typeof(DatabaseBuildEngine).Assembly.GetName().Version;
        return version is null
            ? "0.0.0"
            : $"{Math.Max(0, version.Major)}.{Math.Max(0, version.Minor)}.{Math.Max(0, version.Build)}";
    }

    private static List<PackageStatistic> CreateStatistics(BuildCounters counters) =>
    [
        // "records" is the physical package inventory used by package
        // validation. BuildCounters.Retained separately represents current
        // planner scope so legacy-only closure cannot inflate dashboard counts.
        new() { Name = "records", Value = counters.Retained + counters.CompatibilityOnlyRecords },
        new() { Name = "player-powers", Value = counters.PlayerPowers },
        new() { Name = "hidden-dependencies", Value = counters.HiddenDependencies },
        new() { Name = "pet-entities", Value = counters.PetEntities },
        new() { Name = "pruned", Value = counters.Pruned },
        new() { Name = "legacy-mappings", Value = counters.LegacyMappings },
        new() { Name = "compatibility-only-records", Value = counters.CompatibilityOnlyRecords }
    ];

    private static IReadOnlyList<ImportedPowerChoice> CreateImportedPowerChoices(
        ProviderId provider,
        OmniSourceIndex sourceIndex,
        IReadOnlyCollection<CatalogCoverageRow> coverageRows)
    {
        // Rename/replacement choices come only from provider player-content
        // categories represented by this build. Dependency-only NPC/pet folders
        // remain indexable for graph resolution but are not offered as historical
        // picker replacements.
        var selectableCategories = coverageRows
            .Where(row => row.RecordKind == RecordKind.Power && row.State is
                CatalogCoverageState.AutomaticallyPlayable or
                CatalogCoverageState.HistoricalSelectable or
                CatalogCoverageState.CatalogedSelectable or
                CatalogCoverageState.CatalogedDisplayOnly or
                CatalogCoverageState.CatalogedUnsupported or
                CatalogCoverageState.ReviewedExcluded or
                CatalogCoverageState.UnresolvedCandidate or
                CatalogCoverageState.DiscoveredProviderCandidate or
                CatalogCoverageState.DisabledProviderContent or
                CatalogCoverageState.CatalogOrphan)
            .Select(row => DataKey.TryParse(row.Key, out var parsed)
                ? parsed.Identity.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty
                : string.Empty)
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return sourceIndex.Locations
        .Where(location => location.Kind == RecordKind.Power && selectableCategories.Contains(location.SourceCategory))
        .Select(location =>
        {
            var identity = DataKey.Parse(location.Key).Identity;
            var segments = identity.Split('.', StringSplitOptions.RemoveEmptyEntries);
            var powersetName = !string.IsNullOrWhiteSpace(location.PowersetIdentity)
                ? location.PowersetIdentity
                : string.Join('.', segments.Take(Math.Min(2, segments.Length)));
            var internalName = segments.LastOrDefault() ?? identity;
            return new ImportedPowerChoice
            {
                Provider = provider,
                Key = location.Key,
                SourceCategory = string.IsNullOrWhiteSpace(location.SourceCategory)
                    ? segments.FirstOrDefault() ?? "Uncategorized"
                    : location.SourceCategory,
                PowersetKey = string.IsNullOrWhiteSpace(powersetName)
                    ? string.Empty
                    : new DataKey("powerset", powersetName).Value,
                PowersetName = powersetName,
                DisplayName = string.IsNullOrWhiteSpace(location.DisplayName) ? internalName : location.DisplayName,
                InternalName = internalName,
                SourcePath = location.RelativePath,
                SourceHash = location.SourceHash
            };
        })
        .OrderBy(choice => choice.SourceCategory, StringComparer.OrdinalIgnoreCase)
        .ThenBy(choice => choice.PowersetName, StringComparer.OrdinalIgnoreCase)
        .ThenBy(choice => choice.DisplayName, StringComparer.OrdinalIgnoreCase)
        .ThenBy(choice => choice.Key, DataKeyComparer.Instance)
        .ToArray();
    }

    private static BuildResult CreateResult(
        string sessionId,
        string runId,
        BuildRequest request,
        ProviderDatabaseMetadata? databaseMetadata,
        BuildCounters counters,
        IReadOnlyList<BuildDiagnostic> diagnostics,
        IReadOnlyList<RecordDifference> differences,
        IReadOnlyList<RuleAuditEntry> ruleAudits,
        CatalogCoverageSummary catalogCoverage,
        IReadOnlyList<CatalogCoverageRow> catalogCoverageRows,
        IReadOnlyList<CatalogCoverageGroup> catalogCoverageGroups,
        IReadOnlyList<CatalogAuditEntry> catalogAudits,
        IReadOnlyList<ImportedPowerChoice> importedPowerChoices,
        IReadOnlyList<LegacyCompatibilityAuditEntry> legacyCompatibility,
        PackageWriteResult? package,
        string sourceRevision,
        int catalogRevision,
        string catalogDigest,
        string rulesDigest,
        string inputDigest,
        string discoveryReportPath,
        TimeSpan duration,
        DateTimeOffset startedAtUtc,
        bool cancelled,
        bool outputExistedBeforeBuild,
        string outputHashBeforeBuild,
        int outputRecordCount,
        int outputProjectionCount) => new()
    {
        SessionId = sessionId,
        ParentSessionId = request.ParentSessionId,
        Trigger = request.Trigger,
        RunId = runId,
        Provider = request.Provider,
        OutputPath = request.OutputPath,
        SourceRevision = sourceRevision,
        CatalogRevision = catalogRevision,
        CatalogDigest = catalogDigest,
        RulesDigest = rulesDigest,
        InputDigest = inputDigest,
        Counters = counters,
        Diagnostics = diagnostics,
        Differences = differences,
        RuleAudits = ruleAudits,
        Operation = request.Operation,
        CatalogCoverage = catalogCoverage,
        CatalogCoverageRows = catalogCoverageRows,
        CatalogCoverageGroups = catalogCoverageGroups,
        CatalogAudits = catalogAudits,
        ImportedPowerChoices = importedPowerChoices,
        DiscoveryReportPath = discoveryReportPath,
        LegacyCompatibility = legacyCompatibility,
        ReleaseReadiness = CreateReleaseReadiness(
            request, diagnostics, counters, package),
        ReleaseRequirements = CreateReleaseRequirements(request, diagnostics, package),
        DatabaseOutput = CreateDatabaseOutput(
            request, databaseMetadata, counters, package, sourceRevision, cancelled, outputExistedBeforeBuild,
            outputHashBeforeBuild, outputRecordCount, outputProjectionCount),
        Package = package,
        Duration = duration,
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow,
        Cancelled = cancelled
    };

    private static DatabaseOutputSummary CreateDatabaseOutput(
        BuildRequest request,
        ProviderDatabaseMetadata? databaseMetadata,
        BuildCounters counters,
        PackageWriteResult? package,
        string sourceRevision,
        bool cancelled,
        bool outputExistedBeforeBuild,
        string outputHashBeforeBuild,
        int records,
        int projections)
    {
        var operation = cancelled
            ? DatabaseOutputOperation.Cancelled
            : package is null
                ? DatabaseOutputOperation.Failed
                : !outputExistedBeforeBuild
                    ? DatabaseOutputOperation.Created
                    : package.Sha256.Equals(outputHashBeforeBuild, StringComparison.OrdinalIgnoreCase)
                        ? DatabaseOutputOperation.Unchanged
                        : DatabaseOutputOperation.Updated;
        var producedOutput = package is not null;
        return new DatabaseOutputSummary
        {
            Operation = operation,
            Path = package?.Path ?? request.OutputPath,
            Sha256 = package?.Sha256 ?? outputHashBeforeBuild,
            Size = package?.Length ?? TryGetFileLength(request.OutputPath),
            Provider = request.Provider,
            PackageVersion = package?.Manifest.PackageVersion ?? databaseMetadata?.DatabaseVersion ?? string.Empty,
            Issue = package?.Manifest.DatabaseIdentity.Issue ?? databaseMetadata?.Identity.Issue ?? 0,
            ContentUnit = package?.Manifest.DatabaseIdentity.ContentUnit ?? databaseMetadata?.Identity.ContentUnit ?? default,
            ContentUnitNumber = package?.Manifest.DatabaseIdentity.ContentUnitNumber ?? databaseMetadata?.Identity.ContentUnitNumber ?? 0,
            DatabaseDate = package?.Manifest.DatabaseIdentity.DatabaseDate ?? databaseMetadata?.Identity.DatabaseDate ?? string.Empty,
            SourceRevision = package?.Manifest.SourceRevision ?? sourceRevision,
            Records = producedOutput ? records : 0,
            Projections = producedOutput ? projections : 0,
            Added = producedOutput ? counters.Added : 0,
            Changed = producedOutput ? counters.Changed : 0,
            Removed = producedOutput ? counters.Removed : 0,
            DevelopmentValidationPassed = producedOutput && request.DevelopmentPackage
        };
    }

    private static string TryComputeFileSha256(string path)
    {
        try { return ComputeFileSha256(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static long TryGetFileLength(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static ReleaseReadinessSummary CreateReleaseReadiness(
        BuildRequest request,
        IReadOnlyList<BuildDiagnostic> diagnostics,
        BuildCounters counters,
        PackageWriteResult? package)
    {
        var active = diagnostics.Where(diagnostic => !diagnostic.Waived).ToArray();
        var source = active.Where(diagnostic =>
            diagnostic.Code.StartsWith("OP", StringComparison.OrdinalIgnoreCase) ||
            diagnostic.Code.StartsWith("MRBJSON", StringComparison.OrdinalIgnoreCase) ||
            diagnostic.Code.StartsWith("MRBSCHEMA", StringComparison.OrdinalIgnoreCase)).ToArray();
        var legacy = active.Where(diagnostic =>
            diagnostic.Code.StartsWith("MRBLEGACY", StringComparison.OrdinalIgnoreCase) ||
            diagnostic.Code.StartsWith("MRBTRANSLATION", StringComparison.OrdinalIgnoreCase)).ToArray();
        var catalog = active.Where(diagnostic => diagnostic.Code.StartsWith("MRBCATALOG", StringComparison.OrdinalIgnoreCase)).ToArray();
        var packageRuntime = active.Where(diagnostic =>
            diagnostic.Code.StartsWith("MRBDB", StringComparison.OrdinalIgnoreCase) ||
            diagnostic.Code.StartsWith("MRBRUNTIME", StringComparison.OrdinalIgnoreCase) ||
            diagnostic.Code.StartsWith("MRBORIGIN", StringComparison.OrdinalIgnoreCase)).ToArray();
        var classified = source.Concat(legacy).Concat(catalog).Concat(packageRuntime).ToHashSet();
        var playable = active.Where(diagnostic => !classified.Contains(diagnostic)).ToArray();

        return new ReleaseReadinessSummary
        {
            PlayableData = DiagnosticGate(playable, "Playable graph and calculations have no findings."),
            SourceQuality = DiagnosticGate(source, "Typed Omni source contracts have no findings."),
            LegacyCompatibility = request.Provider != ProviderId.Homecoming && legacy.Length == 0
                ? new ReleaseReadinessGate { Status = ReleaseGateStatus.NotApplicable, Message = "No provider-specific historical translation findings." }
                : legacy.Any(diagnostic => diagnostic.Code.StartsWith("MRBTRANSLATIONFIXTURE", StringComparison.OrdinalIgnoreCase))
                    ? new ReleaseReadinessGate
                    {
                        Status = ReleaseGateStatus.Blocked,
                        Findings = legacy.Count(diagnostic => diagnostic.Code.StartsWith("MRBTRANSLATIONFIXTURE", StringComparison.OrdinalIgnoreCase)),
                        Message = "Proven serialized build references lack source evidence or reviewed scoped translations. Review Build Translations before release."
                    }
                    : legacy.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                        ? DiagnosticGate(legacy, "The provider character-build translation map is valid.")
                    : new ReleaseReadinessGate
                    {
                        Status = ReleaseGateStatus.Ready,
                        Findings = 0,
                        Message = counters.UnresolvedLegacyMappings == 0
                            ? $"The provider character-build translation map is valid. {counters.NotApplicableLegacyMappings:N0} database-only/history rows are retained for audit and do not require a target."
                            : $"The provider character-build translation map is valid for current database creation. {counters.UnresolvedLegacyMappings:N0} actionable historical build translation(s) still have no current target; {counters.NotApplicableLegacyMappings:N0} database-only/history rows require no action."
                    },
            CatalogCoverage = DiagnosticGate(catalog, "Provider catalog coverage is complete."),
            PackageRuntimeValidation = package is null
                ? new ReleaseReadinessGate
                {
                    Status = request.Operation == BuilderOperation.PackageBuild ? ReleaseGateStatus.Blocked : ReleaseGateStatus.NotApplicable,
                    Findings = packageRuntime.Length,
                    Message = request.Operation == BuilderOperation.PackageBuild
                        ? "No package was published."
                        : "This read-only operation does not publish or runtime-compile a package."
                }
                : request.DevelopmentPackage
                    ? new ReleaseReadinessGate
                    {
                        Status = ReleaseGateStatus.NotVerified,
                        Findings = packageRuntime.Length,
                        Message = packageRuntime.Length == 0
                            ? "Development package structure passed; strict isolated Mids runtime compilation was not requested."
                            : $"Development package structure passed with {packageRuntime.Length:N0} package/runtime finding(s); strict isolated Mids runtime compilation was not requested."
                    }
                : packageRuntime.Length > 0
                    ? new ReleaseReadinessGate
                    {
                        Status = ReleaseGateStatus.Blocked,
                        Findings = packageRuntime.Length,
                        Message = $"{packageRuntime.Length:N0} package/runtime finding(s) prevent release validation."
                    }
                    : package.RuntimeVerification is { IsValid: true } runtimeVerification
                        ? new ReleaseReadinessGate
                        {
                            Status = ReleaseGateStatus.Ready,
                            Message = string.IsNullOrWhiteSpace(runtimeVerification.RuntimeFingerprint)
                                ? "Package structure and strict isolated Mids runtime compilation passed."
                                : $"Package structure and strict isolated Mids runtime compilation passed ({runtimeVerification.RuntimeFingerprint})."
                        }
                        : new ReleaseReadinessGate
                        {
                            Status = ReleaseGateStatus.NotVerified,
                            Message = "The release package was published without a strict runtime-verification result."
                        }
        };
    }

    private static IReadOnlyList<ReleaseRequirement> CreateReleaseRequirements(
        BuildRequest request,
        IReadOnlyList<BuildDiagnostic> diagnostics,
        PackageWriteResult? package)
    {
        var requirements = new List<ReleaseRequirement>();
        var active = diagnostics.Where(diagnostic => !diagnostic.Waived).ToArray();
        var fixtureFindings = active.Where(diagnostic => diagnostic.Code.StartsWith("MRBTRANSLATIONFIXTURE", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (fixtureFindings.Length > 0)
            requirements.Add(new ReleaseRequirement
            {
                Id = "serialized-build-translations",
                Title = "Historical build references need reviewed translations",
                Explanation = $"{fixtureFindings.Length:N0} reference(s) proven in saved builds lack source evidence or an approved scoped target. See the Build Translations issue queue and diagnostics.",
                ResolutionLabel = "Open Build Translations",
                ResolutionRoute = DashboardRoute.BuildTranslations
            });
        if (active.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                                     !diagnostic.Code.StartsWith("MRBCATALOG", StringComparison.OrdinalIgnoreCase) &&
                                     !diagnostic.Code.StartsWith("MRBLEGACY", StringComparison.OrdinalIgnoreCase)))
        {
            requirements.Add(new ReleaseRequirement
            {
                Id = "playable-data-validation",
                Title = "Playable database errors must be corrected",
                Explanation = "The generated provider graph contains one or more structural or calculation errors.",
                ResolutionLabel = "Review build errors",
                ResolutionRoute = DashboardRoute.Diagnostics
            });
        }

        if (package is null && request.Operation == BuilderOperation.PackageBuild)
        {
            requirements.Add(new ReleaseRequirement
            {
                Id = "database-validation",
                Title = "No valid database output was created",
                Explanation = "Correct the build errors and build the provider again.",
                ResolutionLabel = "Review build errors",
                ResolutionRoute = DashboardRoute.Diagnostics
            });
        }
        else if (package is not null && package.RuntimeVerification?.IsValid != true)
        {
            requirements.Add(new ReleaseRequirement
            {
                Id = "runtime-verification",
                Title = "Provider runtime verification not run",
                Explanation = "The development database passed structural validation, but the selected Mids runtime has not strictly compiled it for release.",
                ResolutionLabel = "Verify current database",
                ResolutionRoute = DashboardRoute.DatabaseOutput
            });
        }

        if (package is not null && package.Manifest.DevelopmentPackage)
        {
            requirements.Add(new ReleaseRequirement
            {
                Id = "release-promotion",
                Title = "Prepare official release database",
                Explanation = "Promote the current database to official identity after full release validation and strict verification by the configured Mids executable.",
                ResolutionLabel = "Prepare current database",
                ResolutionRoute = DashboardRoute.DatabaseOutput,
                Owner = ReleaseRequirementOwner.Maintainer
            });
        }

        return requirements;
    }

    private static ReleaseReadinessGate DiagnosticGate(
        IReadOnlyCollection<BuildDiagnostic> diagnostics,
        string readyMessage)
    {
        var errors = diagnostics.Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var warnings = diagnostics.Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning);
        return errors > 0
            ? new ReleaseReadinessGate
            {
                Status = ReleaseGateStatus.Blocked,
                Findings = errors + warnings,
                Message = $"{errors:N0} blocking error(s) and {warnings:N0} warning(s)."
            }
            : warnings > 0
                ? new ReleaseReadinessGate
                {
                    Status = ReleaseGateStatus.Warning,
                    Findings = warnings,
                    Message = $"{warnings:N0} non-blocking warning(s)."
                }
                : new ReleaseReadinessGate { Status = ReleaseGateStatus.Ready, Message = readyMessage };
    }

    private static string ComputeFileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void SetRecordProperty(PackageRecord record, string name, DataValue value)
    {
        var property = record.Properties.FirstOrDefault(item => item.Name.Equals(name, StringComparison.Ordinal));
        if (property is null) record.Properties.Add(new DataProperty { Name = name, Value = value });
        else property.Value = value;
    }

    private static async Task WriteReportAsync(BuildResult result, string reportPath, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
        Directory.CreateDirectory(directory);
        await BuildReportWriter.WriteAsync(result, reportPath, cancellationToken).ConfigureAwait(false);
    }

    private static void UpdateDiagnosticCounters(BuildCounters counters, IEnumerable<BuildDiagnostic> diagnostics)
    {
        counters.Errors = diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error && !d.Waived);
        counters.Warnings = diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning && !d.Waived);
        counters.UnsupportedExpressions = diagnostics.Count(d => d.Code.StartsWith("MRBEXPR", StringComparison.OrdinalIgnoreCase));
    }

    private static void NormalizeDiagnostics(IEnumerable<BuildDiagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics) BuildDiagnosticIdentity.Normalize(diagnostic);
    }

    private static void EmitDiagnostics(IProgress<BuilderEvent>? progress, string runId, ProviderId provider, IEnumerable<BuildDiagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            Report(progress, runId, provider, BuilderEventType.DiagnosticAdded, message: diagnostic.Message, diagnostic: diagnostic);
        }
    }

    private static void ReportDifferenceBatches(IProgress<BuilderEvent>? progress, string runId, ProviderId provider, IReadOnlyList<RecordDifference> differences)
    {
        const int batchSize = 250;
        for (var offset = 0; offset < differences.Count; offset += batchSize)
        {
            Report(progress, runId, provider, BuilderEventType.RecordDifferenceBatch,
                differences: differences.Skip(offset).Take(batchSize).ToArray());
        }
    }

    private static void StartStage(IProgress<BuilderEvent>? progress, string runId, ProviderId provider, BuilderStage stage) =>
        Report(progress, runId, provider, BuilderEventType.StageStarted, stage, message: stage.ToString());

    private static void CompleteStage(IProgress<BuilderEvent>? progress, string runId, ProviderId provider, BuilderStage stage, BuildCounters counters) =>
        Report(progress, runId, provider, BuilderEventType.StageCompleted, stage, 1, stage.ToString(), counters);

    private static void ReportScopeMilestone(
        IProgress<BuilderEvent>? progress,
        string runId,
        ProviderId provider,
        double fraction,
        string message,
        BuildCounters counters) =>
        Report(progress, runId, provider, BuilderEventType.ProgressChanged,
            BuilderStage.SelectingScope, fraction, message, counters);

    private static void Report(
        IProgress<BuilderEvent>? progress,
        string runId,
        ProviderId provider,
        BuilderEventType type,
        BuilderStage? stage = null,
        double? fraction = null,
        string message = "",
        BuildCounters? counters = null,
        BuildDiagnostic? diagnostic = null,
        IReadOnlyList<RecordDifference>? differences = null)
    {
        progress?.Report(new BuilderEvent
        {
            Type = type,
            RunId = runId,
            Provider = provider,
            Stage = stage,
            Progress = fraction,
            Message = message,
            Counters = counters?.Snapshot(),
            Diagnostic = diagnostic,
            Differences = differences
        });
    }

    private sealed class CorrelatedProgress(IProgress<BuilderEvent> inner, string sessionId) : IProgress<BuilderEvent>
    {
        public void Report(BuilderEvent value) => inner.Report(new BuilderEvent
        {
            ProtocolVersion = value.ProtocolVersion,
            Type = value.Type,
            RunId = value.RunId,
            CorrelationId = sessionId,
            Provider = value.Provider,
            Timestamp = value.Timestamp,
            Stage = value.Stage,
            Progress = value.Progress,
            Message = value.Message,
            Counters = value.Counters,
            Diagnostic = value.Diagnostic,
            Differences = value.Differences
        });
    }
}
