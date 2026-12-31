using System.Text.Json;
using System.Diagnostics;
using System.Collections.Concurrent;
using Microsoft.Web.WebView2.WinForms;
using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class DashboardBridge
{
    private readonly WebView2 _webView;
    private readonly ProviderBuildCoordinator _coordinator;
    private readonly BuildRunStore _runs;
    private readonly PlannerRuleDraftService _drafts;
    private readonly CatalogReviewBatchService _catalogReviews;
    private readonly LegacyReviewBatchService _legacyReviews;
    private readonly BuildTranslationDraftService _buildTranslations;
    private readonly BuildTranslationIssueService _translationIssues = new();
    private readonly BuildRunHistoryRepository _history;
    private readonly IProgress<BuilderEvent> _eventProgress;
    private readonly LocalDatabaseInstallService _localInstaller = new();
    private readonly DashboardOperationTracker _operations;
    private readonly ConcurrentDictionary<string, string> _buildOperationBySession = new(StringComparer.Ordinal);
    private WorkspaceSettings _settings;
    private int _installationActive;

    public DashboardBridge(
        WebView2 webView,
        ProviderBuildCoordinator coordinator,
        BuildRunStore runs,
        PlannerRuleDraftService drafts,
        CatalogReviewBatchService catalogReviews,
        LegacyReviewBatchService legacyReviews,
        BuildTranslationDraftService buildTranslations,
        BuildRunHistoryRepository history,
        IProgress<BuilderEvent> eventProgress)
    {
        _webView = webView;
        _coordinator = coordinator;
        _runs = runs;
        _drafts = drafts;
        _catalogReviews = catalogReviews;
        _legacyReviews = legacyReviews;
        _buildTranslations = buildTranslations;
        _history = history;
        _eventProgress = eventProgress;
        _settings = WorkspaceSettings.Load();
        _operations = new DashboardOperationTracker(state =>
            PostAsync("operationChanged", state, state.RequestId, state.CurrentProvider,
                sessionId: state.OperationId, cancellationToken: CancellationToken.None));
    }

    public async Task HandleAsync(string json, CancellationToken cancellationToken)
    {
        DashboardCommand command;
        try
        {
            command = JsonSerializer.Deserialize<DashboardCommand>(json, DashboardProtocol.JsonOptions)
                      ?? throw new JsonException("Dashboard command was empty.");
            if (command.ProtocolVersion != DashboardProtocol.Version)
            {
                throw new InvalidOperationException($"Dashboard protocol {command.ProtocolVersion} is not supported.");
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            await PostCommandErrorAsync(null, ex, cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            switch (command.Type)
            {
                case "initialize":
                    await PostAsync("initialized", new
                    {
                        settings = _settings,
                        // The dashboard's default build selection is Homecoming. Validate that same
                        // scope during initialization so unfinished metadata for another provider
                        // cannot temporarily (or, after a response race, permanently) disable it.
                        settingsValidation = ValidateWorkspaceSettings(_settings, new[] { ProviderId.Homecoming }),
                        providers = new[] { ProviderId.Homecoming, ProviderId.Rebirth, ProviderId.Thunderspy },
                        running = _coordinator.IsRunning,
                        sessions = _runs.ListSessions(),
                        latestSelection = _runs.GetLatestProviderRuns(),
                        historyWarning = _history.Warning,
                        activeOperation = _operations.Current
                    }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "cancelActiveOperation":
                    if (!await _operations.RequestCancelAsync().ConfigureAwait(false))
                        throw new InvalidOperationException("The current operation cannot be cancelled safely.");
                    await PostAsync("commandAccepted", new { command = command.Type }, command.RequestId,
                        cancellationToken: CancellationToken.None).ConfigureAwait(false);
                    break;

                case "validateWorkspace":
                    var validationRequest = DeserializePayload<WorkspaceRequest>(command);
                    IEnumerable<ProviderId> validationProviders = validationRequest.Providers.Count == 0
                        ? new[] { ProviderId.Homecoming, ProviderId.Rebirth, ProviderId.Thunderspy }
                        : validationRequest.Providers;
                    await PostAsync("workspaceValidated", ValidateWorkspaceSettings(validationRequest, validationProviders), command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryProviderPackageSigningStates":
                    var signingStateRequest = DeserializePayload<WorkspaceRequest>(command);
                    var signingStateProviders = signingStateRequest.Providers.Count == 0
                        ? new[] { ProviderId.Homecoming, ProviderId.Rebirth, ProviderId.Thunderspy }
                        : signingStateRequest.Providers.Distinct().Where(provider => provider != ProviderId.Unknown).ToArray();
                    var signingStateService = new ProviderPackageSigningStateService();
                    var signingStates = new List<ProviderPackageSigningState>();
                    foreach (var provider in signingStateProviders)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        signingStates.Add(await signingStateService.EvaluateAsync(
                            CreatePromotionRequest(signingStateRequest, provider), cancellationToken).ConfigureAwait(false));
                    }
                    await PostAsync("providerPackageSigningStates", signingStates, command.RequestId,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "saveWorkspaceSettings":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Workspace settings cannot be changed while a build is running.");
                    var savedWorkspace = DeserializePayload<WorkspaceRequest>(command);
                    var savedValidation = ValidateWorkspaceSettings(savedWorkspace, savedWorkspace.Providers);
                    if (!savedValidation.IsValid) throw new InvalidOperationException("Correct the invalid workspace fields before saving.");
                    _settings = CreateSettings(savedWorkspace);
                    _settings.ConfigurationOrigin = "User selected";
                    _settings.Save();
                    await PostAsync("workspaceSaved", new { settings = _settings, validation = savedValidation }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "autoDetectWorkspace":
                case "resetWorkspaceDefaults":
                    if (_coordinator.IsRunning)
                        throw new InvalidOperationException("Workspace settings cannot be reset while a build is running.");
                    var ideSettings = WorkspaceSettings.ResetToIdeDefaults();
                    var ideValidation = ValidateWorkspaceSettings(
                        ideSettings,
                        new[] { ProviderId.Homecoming });
                    await PostAsync("workspaceDefaultsDetected", new
                    {
                        settings = ideSettings,
                        validation = ideValidation
                    }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "startBuild":
                    if (_operations.IsBusy || Volatile.Read(ref _installationActive) != 0)
                        throw new InvalidOperationException("Wait for the active database validation, launch, or release operation to finish.");
                    var workspace = DeserializePayload<WorkspaceRequest>(command);
                    var startValidation = ValidateWorkspaceSettings(workspace, workspace.Providers);
                    if (!startValidation.IsValid) throw new InvalidOperationException("The workspace contains blocking validation errors.");
                    workspace.SessionId = string.IsNullOrWhiteSpace(workspace.SessionId) ? Guid.NewGuid().ToString("N") : workspace.SessionId;
                    workspace.Trigger = string.IsNullOrWhiteSpace(workspace.Trigger) ? "Manual" : workspace.Trigger;
                    _settings = CreateSettings(workspace);
                    ApplyResolvedWorkspace(workspace, _settings);
                    _settings.Save();
                    _ = RunBuildAsync(workspace, command.RequestId, cancellationToken);
                    await PostAsync("sessionStarted", new { workspace.SessionId, workspace.ParentSessionId, workspace.Trigger, providers = workspace.Providers }, command.RequestId, sessionId: workspace.SessionId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "startReleaseBuild":
                    if (_operations.IsBusy || _coordinator.IsRunning || Volatile.Read(ref _installationActive) != 0)
                        throw new InvalidOperationException("Wait for the active build or database operation to finish before preparing a release.");
                    var release = DeserializePayload<ReleaseBuildRequest>(command);
                    if (release.Operation == DatabaseBuildOperation.BuildUnsigned)
                        throw new InvalidOperationException("Use Build Database for a development build.");
                    ReleaseBuildResources? releaseResources = null;
                    var releaseStarted = false;
                    var releaseCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    var releaseTitle = release.Operation == DatabaseBuildOperation.BuildAndSign
                        ? "Build Release Database"
                        : "Prepare Current Database for Release";
                    string? releaseOperationId = null;
                    try
                    {
                        releaseOperationId = await _operations.BeginAsync(
                            DashboardOperationKind.Signing,
                            command.RequestId,
                            release.Providers,
                            releaseTitle,
                            "Checking current database and source inputs",
                            "Validating the workspace before preparing release packages.",
                            DashboardProgressMode.Indeterminate,
                            canCancel: true,
                            cancel: () =>
                            {
                                _coordinator.Cancel();
                                releaseCancellation.Cancel();
                            }).ConfigureAwait(false);
                        var releaseValidation = ValidateWorkspaceSettings(release, release.Providers);
                        if (!releaseValidation.IsValid) throw new InvalidOperationException("The workspace contains blocking validation errors.");
                        if (release.Providers.Count == 0 || release.Providers.Any(provider => provider == ProviderId.Unknown))
                            throw new InvalidOperationException("Select at least one supported provider for this release.");
                        if (release.Operation == DatabaseBuildOperation.SignCurrent)
                        {
                            var releaseSigningStateService = new ProviderPackageSigningStateService();
                            var providerIndex = 0;
                            foreach (var provider in release.Providers.Distinct())
                            {
                                await _operations.ReportAsync(releaseOperationId, "Checking current database and source inputs",
                                    $"{provider}: checking the package and hashing exported JSON, catalogs and rules.",
                                    DashboardProgressMode.Indeterminate, currentProvider: provider,
                                    providerIndex: ++providerIndex, canCancel: true).ConfigureAwait(false);
                                var promotionRequest = CreatePromotionRequest(release, provider);
                                var state = await Task.Run(() => releaseSigningStateService.EvaluateAsync(
                                    promotionRequest, releaseCancellation.Token), releaseCancellation.Token).ConfigureAwait(false);
                                if (!state.CanPromote) throw new InvalidOperationException(state.Message);
                            }
                        }
                        releaseCancellation.Token.ThrowIfCancellationRequested();
                        releaseResources = await ReleaseBuildPreflight.PrepareAsync(
                            release,
                            _localInstaller,
                            releaseCancellation.Token,
                            progress => ReportMaintenanceProgressAsync(
                                releaseOperationId,
                                release.Providers.FirstOrDefault(),
                                progress)).ConfigureAwait(false);
                        releaseCancellation.Token.ThrowIfCancellationRequested();
                        release.SessionId = string.IsNullOrWhiteSpace(release.SessionId)
                            ? Guid.NewGuid().ToString("N")
                            : release.SessionId;
                        release.Trigger = release.Operation == DatabaseBuildOperation.BuildAndSign
                            ? "BuildAndSign"
                            : "SignCurrent";
                        _settings = CreateSettings(release);
                        ApplyResolvedWorkspace(release, _settings);
                        _settings.Save();
                        _ = RunReleaseOperationAsync(release, releaseResources, command.RequestId,
                            releaseOperationId, releaseCancellation);
                        releaseStarted = true;
                        await PostAsync("sessionStarted", new
                        {
                            release.SessionId,
                            release.ParentSessionId,
                            release.Trigger,
                            providers = release.Providers,
                            release = true
                        }, command.RequestId, sessionId: release.SessionId, cancellationToken: releaseCancellation.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        if (releaseOperationId is not null)
                            await _operations.CancelledAsync(releaseOperationId, "The release operation was cancelled safely.").ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        if (releaseOperationId is not null)
                            await _operations.FailAsync(releaseOperationId, "Release preflight failed", ex.Message).ConfigureAwait(false);
                        throw;
                    }
                    finally
                    {
                        if (!releaseStarted)
                        {
                            releaseResources?.Dispose();
                            releaseCancellation.Dispose();
                        }
                    }
                    break;

                case "cancelBuild":
                    if (!await _operations.RequestCancelAsync().ConfigureAwait(false))
                        _coordinator.Cancel();
                    await PostAsync("commandAccepted", new { command = command.Type }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "browsePath":
                    if (_coordinator.IsRunning)
                    {
                        throw new InvalidOperationException("Paths cannot be changed while a provider build is running.");
                    }
                    var browseRequest = DeserializePayload<BrowsePathRequest>(command);
                    var selectedPath = await RunDeferredModalActionAsync(
                        () => BrowseWorkspacePath(browseRequest),
                        cancellationToken);
                    if (!string.IsNullOrWhiteSpace(selectedPath))
                    {
                        if (browseRequest.Field.Equals("midsExecutablePath", StringComparison.OrdinalIgnoreCase))
                            selectedPath = BuilderWorkspaceResolver.RequireExecutable(selectedPath);
                        await PostAsync("pathSelected", new
                        {
                            field = browseRequest.Field,
                            path = selectedPath
                        }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    }
                    break;

                case "queryProviderDatabaseIdentity":
                    var identityQuery = DeserializePayload<ProviderDatabaseIdentityRequest>(command);
                    var identityProvider = identityQuery.Provider;
                    await PostAsync("providerDatabaseIdentity", GetProviderDatabaseIdentity(identityProvider, identityQuery.MetadataDirectory),
                        command.RequestId, identityProvider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "saveProviderContentIdentity":
                    if (_coordinator.IsRunning)
                        throw new InvalidOperationException("Provider database identity cannot be changed while a build is running.");
                    var identityRequest = DeserializePayload<ProviderDatabaseIdentityRequest>(command);
                    ProviderDatabaseMetadataStore.SaveContentIdentity(
                        ResolveMetadataDirectory(identityRequest.MetadataDirectory),
                        identityRequest.Provider,
                        identityRequest.Issue,
                        identityRequest.ContentUnit,
                        identityRequest.ContentUnitNumber);
                    await PostAsync("providerDatabaseIdentity", GetProviderDatabaseIdentity(identityRequest.Provider, identityRequest.MetadataDirectory),
                        command.RequestId, identityRequest.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "prepareProviderDatabaseVersion":
                    if (_coordinator.IsRunning)
                        throw new InvalidOperationException("A database version cannot be prepared while a build is running.");
                    var versionRequest = DeserializePayload<ProviderDatabaseIdentityRequest>(command);
                    var versionProvider = versionRequest.Provider;
                    ProviderDatabaseMetadataStore.PrepareNextVersion(
                        ResolveMetadataDirectory(versionRequest.MetadataDirectory),
                        versionProvider,
                        DateOnly.FromDateTime(DateTime.Now),
                        versionRequest.ExpectedVersion,
                        versionRequest.ExpectedDate);
                    await PostAsync("providerDatabaseIdentity", GetProviderDatabaseIdentity(versionProvider, versionRequest.MetadataDirectory),
                        command.RequestId, versionProvider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryBuildSessions":
                    await PostAsync("buildSessions", new
                    {
                        sessions = _runs.ListSessions(),
                        latestSelection = _runs.GetLatestProviderRuns()
                    }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryDiagnosticSummary":
                    var summaryRequest = DeserializePayload<DiagnosticsRequest>(command);
                    var summary = _runs.QueryDiagnosticSummary(new RunSelection { RunIds = summaryRequest.RunIds }, CreateDiagnosticFilter(summaryRequest));
                    await PostAsync("diagnosticSummary", summary, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryDiagnosticGroups":
                    var groupRequest = DeserializePayload<DiagnosticsRequest>(command);
                    var groups = _runs.QueryDiagnosticGroups(new RunSelection { RunIds = groupRequest.RunIds }, CreateDiagnosticFilter(groupRequest));
                    await PostAsync("diagnosticGroupsPage", groups, command.RequestId, groupRequest.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryDiagnostics":
                    var queryRequest = DeserializePayload<DiagnosticsRequest>(command);
                    var diagnosticsPage = _runs.QueryDiagnostics(
                        new RunSelection { RunIds = queryRequest.RunIds },
                        CreateDiagnosticFilter(queryRequest),
                        queryRequest.GroupId);
                    await PostAsync("diagnosticsPage", diagnosticsPage, command.RequestId, queryRequest.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "inspectDiagnostic":
                    var detailRequest = DeserializePayload<DiagnosticDetailRequest>(command);
                    var detail = _runs.GetDiagnosticDetail(detailRequest.RunId, detailRequest.Fingerprint)
                                 ?? throw new InvalidOperationException("The selected diagnostic is no longer available in run history.");
                    var enrichedDetail = await EnrichDiagnosticAsync(detail, cancellationToken).ConfigureAwait(false);
                    await PostAsync("diagnosticInspected", enrichedDetail, command.RequestId, detail.Diagnostic.Provider, detail.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryDifferences":
                    var differenceRequest = DeserializePayload<DifferenceRequest>(command);
                    var differencePage = _runs.QueryDifferences(new RunSelection { RunIds = differenceRequest.RunIds }, new DifferenceFilter
                    {
                        Provider = differenceRequest.Provider,
                        Difference = differenceRequest.Difference,
                        RecordKind = ParseRecordKindFilter(differenceRequest.RecordKind),
                        Search = differenceRequest.Search,
                        Offset = differenceRequest.Offset,
                        Limit = differenceRequest.Limit
                    });
                    await PostAsync("differencesPage", differencePage, command.RequestId, differenceRequest.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryRuleAudits":
                    var auditRequest = DeserializePayload<RuleAuditRequest>(command);
                    var auditRows = auditRequest.RunIds
                        .Select(runId => _runs.TryGetSnapshot(runId, out var snapshot) ? snapshot : null)
                        .Where(snapshot => snapshot is not null)
                        .SelectMany(snapshot => snapshot!.RuleAudits)
                        .Where(audit => auditRequest.Provider is null || audit.Provider == auditRequest.Provider)
                        .Where(audit => auditRequest.Kind is null || audit.Kind == auditRequest.Kind)
                        .Where(audit => auditRequest.Status is null || audit.Status == auditRequest.Status)
                        .Where(audit => auditRequest.TemporaryFallback is null || audit.TemporaryFallback == auditRequest.TemporaryFallback)
                        .Where(audit => string.IsNullOrWhiteSpace(auditRequest.Search) || audit.RuleId.Contains(auditRequest.Search, StringComparison.OrdinalIgnoreCase) || audit.TargetKey.Contains(auditRequest.Search, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(audit => audit.Provider).ThenBy(audit => audit.Kind).ThenBy(audit => audit.RuleId, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    var auditPage = Page(auditRows, auditRequest.Offset, auditRequest.Limit);
                    await PostAsync("ruleAuditsPage", auditPage, command.RequestId, auditRequest.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryCatalogCoverageSummary":
                    var catalogSummaryRequest = DeserializePayload<CatalogCoverageRequest>(command);
                    await PostAsync("catalogCoverageSummary", _runs.QueryCatalogCoverageSummary(catalogSummaryRequest.RunId), command.RequestId,
                        catalogSummaryRequest.Provider, catalogSummaryRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryCatalogCoverageGroups":
                    var catalogGroupsRequest = DeserializePayload<CatalogCoverageRequest>(command);
                    var catalogGroups = _runs.QueryCatalogCoverageGroups(catalogGroupsRequest.RunId, CreateCatalogFilter(catalogGroupsRequest));
                    await PostAsync("catalogCoverageGroupsPage", catalogGroups, command.RequestId,
                        catalogGroupsRequest.Provider, catalogGroupsRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryCatalogCoverageItems":
                    var catalogItemsRequest = DeserializePayload<CatalogCoverageRequest>(command);
                    var catalogItems = _runs.QueryCatalogCoverageItems(catalogItemsRequest.RunId, catalogItemsRequest.GroupKey, CreateCatalogFilter(catalogItemsRequest));
                    await PostAsync("catalogCoverageItemsPage", catalogItems, command.RequestId,
                        catalogItemsRequest.Provider, catalogItemsRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryImportedPowerCategories":
                    var importedCategoriesRequest = DeserializePayload<ImportedPowerRequest>(command);
                    var importedCategories = _runs.QueryImportedPowerCategories(importedCategoriesRequest.RunId);
                    await PostAsync("importedPowerCategories", importedCategories, command.RequestId,
                        importedCategoriesRequest.Provider, importedCategoriesRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryImportedPowers":
                    var importedPowersRequest = DeserializePayload<ImportedPowerRequest>(command);
                    var importedPowers = _runs.QueryImportedPowers(
                        importedPowersRequest.RunId,
                        importedPowersRequest.SourceCategory,
                        importedPowersRequest.Search,
                        importedPowersRequest.Offset,
                        importedPowersRequest.Limit);
                    await PostAsync("importedPowersPage", importedPowers, command.RequestId,
                        importedPowersRequest.Provider, importedPowersRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryCatalogAudits":
                    var catalogAuditRequest = DeserializePayload<CatalogAuditRequest>(command);
                    var catalogAudits = _runs.QueryCatalogAudits(catalogAuditRequest.RunId, new CatalogAuditFilter
                    {
                        Status = catalogAuditRequest.Status,
                        Disposition = catalogAuditRequest.Disposition,
                        FamilyPolicy = catalogAuditRequest.FamilyPolicy,
                        Search = catalogAuditRequest.Search,
                        Offset = catalogAuditRequest.Offset,
                        Limit = catalogAuditRequest.Limit
                    });
                    await PostAsync("catalogAuditsPage", catalogAudits, command.RequestId,
                        catalogAuditRequest.Provider, catalogAuditRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryCatalogReviewBatch":
                    var catalogBatchRequest = DeserializePayload<CatalogCoverageRequest>(command);
                    var catalogBatchRun = RequireRun(catalogBatchRequest.RunId, requireLatest: false);
                    await PostAsync("catalogReviewBatch", _catalogReviews.Get(catalogBatchRun, _settings), command.RequestId,
                        catalogBatchRun.Provider, catalogBatchRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "stageCatalogDecision":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Catalog decisions cannot be changed while a build is running.");
                    var stageRequest = DeserializePayload<CatalogDecisionRequest>(command);
                    var stageRun = RequireRun(stageRequest.RunId, requireLatest: true);
                    var staged = _catalogReviews.Stage(stageRun, _settings, stageRequest);
                    await PostAsync("catalogReviewBatch", staged, command.RequestId, stageRun.Provider, stageRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "stageCatalogDecisions":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Catalog decisions cannot be changed while a build is running.");
                    var stageBatchRequest = DeserializePayload<CatalogDecisionBatchRequest>(command);
                    var stageBatchRun = RequireRun(stageBatchRequest.RunId, requireLatest: true);
                    if (stageBatchRequest.Decisions.Any(decision =>
                            !decision.GroupKey.Equals(stageBatchRequest.GroupKey, StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("Every staged decision must belong to the selected catalog category.");
                    var stagedBatch = _catalogReviews.StageMany(stageBatchRun, _settings, stageBatchRequest.Decisions);
                    await PostAsync("catalogReviewBatch", stagedBatch, command.RequestId, stageBatchRun.Provider,
                        stageBatchRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "undoCatalogDecision":
                    var undoRequest = DeserializePayload<CatalogDecisionRequest>(command);
                    var undoRun = RequireRun(undoRequest.RunId, requireLatest: true);
                    var undone = _catalogReviews.Undo(undoRun, _settings, undoRequest.TargetKey, undoRequest.ItemOverride);
                    await PostAsync("catalogReviewBatch", undone, command.RequestId, undoRun.Provider, undoRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "discardCatalogReviewBatch":
                    var discardBatchRequest = DeserializePayload<CatalogCoverageRequest>(command);
                    var discardBatchRun = RequireRun(discardBatchRequest.RunId, requireLatest: true);
                    var discardedBatch = _catalogReviews.Discard(discardBatchRun, _settings);
                    await PostAsync("catalogReviewBatch", discardedBatch, command.RequestId, discardBatchRun.Provider, discardBatchRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "prepareCatalogReviewBatch":
                    var prepareBatchRequest = DeserializePayload<CatalogCoverageRequest>(command);
                    var prepareBatchRun = RequireRun(prepareBatchRequest.RunId, requireLatest: true);
                    var catalogDraft = _catalogReviews.Prepare(prepareBatchRun, _settings);
                    await PostAsync("ruleDraftCreated", catalogDraft, command.RequestId, prepareBatchRun.Provider,
                        prepareBatchRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "approveCatalogReviewBatch":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Wait for the active build to finish before applying provider-catalog changes.");
                    var approveBatchId = DeserializePayload<DraftRequest>(command).DraftId;
                    var approveProvider = _catalogReviews.GetDraftProvider(approveBatchId);
                    var latestProviderRun = _runs.GetLatestProviderRuns().RunIds
                        .Select(runId => _runs.TryGetSnapshot(runId, out var candidate) ? candidate : null)
                        .FirstOrDefault(candidate => candidate?.Provider == approveProvider);
                    if (latestProviderRun is null) throw new InvalidOperationException("The latest provider run is unavailable for this catalog review draft.");
                    var appliedBatch = _catalogReviews.Approve(approveBatchId, latestProviderRun, _settings);
                    await PostAsync("ruleDraftApplied", appliedBatch, command.RequestId, appliedBatch.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    var catalogRebuild = CreateProviderRebuild(_settings, appliedBatch.Provider, appliedBatch.SourceSessionId, "CatalogReviewBatch");
                    await PostAsync("sessionStarted", new { catalogRebuild.SessionId, catalogRebuild.ParentSessionId, catalogRebuild.Trigger, providers = catalogRebuild.Providers },
                        command.RequestId, sessionId: catalogRebuild.SessionId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    _ = RunBuildAsync(catalogRebuild, command.RequestId, CancellationToken.None);
                    break;

                case "discardCatalogReviewDraft":
                    _catalogReviews.DiscardDraft(DeserializePayload<DraftRequest>(command).DraftId);
                    await PostAsync("ruleDraftDiscarded", new { }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryLegacyCompatibility":
                    var legacyRequest = DeserializePayload<LegacyCompatibilityRequest>(command);
                    var legacyRows = _runs.QueryLegacyCompatibility(legacyRequest.RunId, new LegacyCompatibilityFilter
                    {
                        Status = legacyRequest.Status,
                        Kind = legacyRequest.Kind,
                        Method = legacyRequest.Method,
                        Applicability = legacyRequest.Applicability,
                        Search = legacyRequest.Search,
                        Offset = legacyRequest.Offset,
                        Limit = legacyRequest.Limit
                    });
                    var legacyRun = RequireRun(legacyRequest.RunId, requireLatest: false);
                    await PostAsync("legacyCompatibilityPage", legacyRows, command.RequestId, legacyRun.Provider,
                        legacyRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryLegacySummary":
                    var legacySummaryRequest = DeserializePayload<LegacyCompatibilityRequest>(command);
                    var legacySummaryRun = RequireRun(legacySummaryRequest.RunId, requireLatest: false);
                    var legacySummaryRows = legacySummaryRun.LegacyCompatibility;
                    await PostAsync("legacySummary", new
                    {
                        total = legacySummaryRows.Count,
                        retired = legacySummaryRows.Count(row => row.Status == LegacyResolutionStatus.IntentionallyUnmapped),
                        resolved = legacySummaryRows.Count(row => row.Status == LegacyResolutionStatus.Resolved),
                        exact = legacySummaryRows.Count(row => row.ResolutionMethod is LegacyResolutionMethod.ExactStableKey or
                            LegacyResolutionMethod.ExactLegacyFullName or LegacyResolutionMethod.ExactCanonicalIdentity),
                        reviewedCorrections = legacySummaryRows.Count(row => row.ResolutionMethod is LegacyResolutionMethod.ReviewedOverride or
                            LegacyResolutionMethod.ReviewedProviderAlias or LegacyResolutionMethod.ProviderBuildTranslation),
                        unavailable = legacySummaryRows.Count(row => row.Status == LegacyResolutionStatus.Unresolved)
                    }, command.RequestId, legacySummaryRun.Provider, legacySummaryRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryBuildTranslationTargets":
                    var translationTargetRequest = DeserializePayload<BuildTranslationTargetRequest>(command);
                    var translationTargetRun = RequireRun(translationTargetRequest.RunId, requireLatest: false);
                    var translationTargets = await QueryBuildTranslationTargetsAsync(translationTargetRun, translationTargetRequest, cancellationToken).ConfigureAwait(false);
                    await PostAsync("buildTranslationTargets", translationTargets, command.RequestId, translationTargetRun.Provider,
                        translationTargetRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryBuildTranslationTargetCategories":
                    var translationCategoryRequest = DeserializePayload<BuildTranslationTargetRequest>(command);
                    var translationCategoryRun = RequireRun(translationCategoryRequest.RunId, requireLatest: false);
                    var translationCategories = await QueryBuildTranslationTargetCategoriesAsync(translationCategoryRun, translationCategoryRequest, cancellationToken).ConfigureAwait(false);
                    await PostAsync("buildTranslationTargetCategories", translationCategories, command.RequestId, translationCategoryRun.Provider,
                        translationCategoryRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryBuildTranslationBatch":
                    var queryTranslationBatchRequest = DeserializePayload<BuildTranslationBatchRequest>(command);
                    var queryTranslationBatchRun = RequireRun(queryTranslationBatchRequest.RunId, requireLatest: false);
                    await PostAsync("buildTranslationBatch", _buildTranslations.GetBatch(queryTranslationBatchRun, _settings),
                        command.RequestId, queryTranslationBatchRun.Provider, queryTranslationBatchRun.RunId,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryBuildTranslationIssues":
                    var issueRequest = DeserializePayload<BuildTranslationIssueQuery>(command);
                    var issueRun = RequireRun(issueRequest.RunId, requireLatest: false);
                    ProviderPackage? issuePackage = null;
                    if (!_translationIssues.HasRun(issueRun.RunId))
                    {
                        if (issueRun.Package is null || !File.Exists(issueRun.Package.Path))
                            throw new FileNotFoundException("Build this provider before inspecting historical translation issues.");
                        issuePackage = await new ProviderPackageReader().ReadAsync(issueRun.Package.Path, cancellationToken).ConfigureAwait(false);
                    }
                    await PostAsync("buildTranslationIssues", _translationIssues.Query(issueRun, issuePackage,
                        issueRequest.Search, issueRequest.Kind, issueRequest.Offset, issueRequest.Limit),
                        command.RequestId, issueRun.Provider, issueRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryBuildTranslationSourceRange":
                    var rangeRequest = DeserializePayload<BuildTranslationSourceRangeQuery>(command);
                    var rangeRun = RequireRun(rangeRequest.RunId, requireLatest: false);
                    var unchanged = await Task.Run(() => HistoricalTranslationCatalog.GetUnchangedRange(rangeRun.Provider,
                        rangeRequest.SourceId, rangeRequest.Kind, rangeRequest.StaticIndex,
                        rangeRequest.LegacyUid, rangeRequest.DisplayName), cancellationToken).ConfigureAwait(false);
                    await PostAsync("buildTranslationSourceRange", unchanged.Select(source => new
                    {
                        source.Id, source.ApplicationVersion, source.DatabaseVersion, source.PairingProven
                    }).ToArray(), command.RequestId, rangeRun.Provider, rangeRun.RunId,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryScopedBuildTranslations":
                    var scopedRequest = DeserializePayload<BuildTranslationBatchRequest>(command);
                    var scopedRun = RequireRun(scopedRequest.RunId, requireLatest: false);
                    if (scopedRun.Package is null || !File.Exists(scopedRun.Package.Path))
                        throw new FileNotFoundException("The selected provider database is unavailable.");
                    var scopedPackage = await new ProviderPackageReader().ReadAsync(scopedRun.Package.Path, cancellationToken).ConfigureAwait(false);
                    await PostAsync("scopedBuildTranslations", scopedPackage.LegacyCompatibility.ScopedTranslations.Rules,
                        command.RequestId, scopedRun.Provider, scopedRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryHistoricalTranslationSummary":
                    var historicalSummaryRequest = DeserializePayload<BuildTranslationBatchRequest>(command);
                    var historicalSummaryRun = RequireRun(historicalSummaryRequest.RunId, requireLatest: false);
                    if (historicalSummaryRun.Package is null ||
                        string.IsNullOrWhiteSpace(historicalSummaryRun.Package.Path) ||
                        !File.Exists(historicalSummaryRun.Package.Path))
                        throw new FileNotFoundException("The selected run's database is no longer available for historical translation inspection.");
                    var historicalSummaryPackage = await new ProviderPackageReader()
                        .ReadAsync(historicalSummaryRun.Package.Path, cancellationToken)
                        .ConfigureAwait(false);
                    var historicalEpochs = historicalSummaryPackage.LegacyCompatibility.GetHistoricalEpochs();
                    var historicalOrdered = historicalEpochs
                        .OrderBy(epoch => epoch.SortVersion, HistoricalVersionStringComparer.Instance)
                        .ToArray();
                    await PostAsync("historicalTranslationSummary", new
                    {
                        provider = historicalSummaryRun.Provider,
                        epochCount = historicalEpochs.Count,
                        sourceObservationCount = historicalEpochs.SelectMany(epoch => epoch.Evidence)
                            .Select(item => $"{item.BuildVersion}|{item.SourceRevision}")
                            .Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                        buildVersionAliasCount = historicalEpochs.SelectMany(epoch => epoch.BuildVersions)
                            .Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                        earliestVersion = historicalOrdered.FirstOrDefault()?.SortVersion ?? string.Empty,
                        latestVersion = historicalOrdered.LastOrDefault()?.SortVersion ?? string.Empty,
                        coversEarlierVersions = historicalEpochs.Any(epoch => epoch.CoversEarlierVersions)
                    }, command.RequestId, historicalSummaryRun.Provider, historicalSummaryRun.RunId,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "stageBuildTranslation":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Build translations cannot be staged while a build is running.");
                    var stageTranslationRequest = DeserializePayload<BuildTranslationDecisionRequest>(command);
                    var stageTranslationRun = RequireRun(stageTranslationRequest.RunId, requireLatest: true);
                    await PostAsync("buildTranslationBatch", _buildTranslations.Stage(stageTranslationRun, _settings, stageTranslationRequest),
                        command.RequestId, stageTranslationRun.Provider, stageTranslationRun.RunId,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "removeStagedBuildTranslation":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Build translations cannot be changed while a build is running.");
                    var removeTranslationRequest = DeserializePayload<BuildTranslationBatchRequest>(command);
                    var removeTranslationRun = RequireRun(removeTranslationRequest.RunId, requireLatest: true);
                    await PostAsync("buildTranslationBatch", _buildTranslations.RemoveStaged(removeTranslationRun, _settings, removeTranslationRequest.ProvisionalId),
                        command.RequestId, removeTranslationRun.Provider, removeTranslationRun.RunId,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "discardBuildTranslationBatch":
                    var discardTranslationBatchRequest = DeserializePayload<BuildTranslationBatchRequest>(command);
                    _buildTranslations.DiscardBatch(discardTranslationBatchRequest.Provider);
                    var discardTranslationBatchRun = RequireRun(discardTranslationBatchRequest.RunId, requireLatest: false);
                    await PostAsync("buildTranslationBatch", BuildTranslationBatchSnapshot.Empty(discardTranslationBatchRun),
                        command.RequestId, discardTranslationBatchRun.Provider, discardTranslationBatchRun.RunId,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "prepareBuildTranslationBatch":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Wait for the active build before reviewing build translations.");
                    var prepareTranslationBatchRequest = DeserializePayload<BuildTranslationBatchRequest>(command);
                    var prepareTranslationBatchRun = RequireRun(prepareTranslationBatchRequest.RunId, requireLatest: true);
                    var translationBatchDraft = _buildTranslations.PrepareStaged(prepareTranslationBatchRun, _settings);
                    await PostAsync("ruleDraftCreated", translationBatchDraft, command.RequestId, prepareTranslationBatchRun.Provider,
                        prepareTranslationBatchRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "prepareBuildTranslation":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Build translations cannot be changed while a build is running.");
                    var translationRequest = DeserializePayload<BuildTranslationDecisionRequest>(command);
                    var translationRun = RequireRun(translationRequest.RunId, requireLatest: true);
                    var translationDraft = _buildTranslations.Prepare(translationRun, _settings, translationRequest);
                    await PostAsync("ruleDraftCreated", translationDraft, command.RequestId, translationRun.Provider,
                        translationRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "approveBuildTranslation":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Wait for the active build before applying a build translation.");
                    var translationDraftId = DeserializePayload<DraftRequest>(command).DraftId;
                    var translationProvider = _buildTranslations.GetDraftProvider(translationDraftId);
                    var latestTranslationRun = _runs.GetLatestProviderRuns().RunIds
                        .Select(runId => _runs.TryGetSnapshot(runId, out var candidate) ? candidate : null)
                        .FirstOrDefault(candidate => candidate?.Provider == translationProvider)
                        ?? throw new InvalidOperationException($"The latest {translationProvider} run is unavailable.");
                    var appliedTranslation = _buildTranslations.Approve(translationDraftId, latestTranslationRun, _settings);
                    await PostAsync("ruleDraftApplied", appliedTranslation, command.RequestId, translationProvider,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    var translationRebuild = CreateProviderRebuild(_settings, translationProvider, appliedTranslation.SourceSessionId, "BuildTranslation");
                    await PostAsync("sessionStarted", new { translationRebuild.SessionId, translationRebuild.ParentSessionId, translationRebuild.Trigger, providers = translationRebuild.Providers },
                        command.RequestId, sessionId: translationRebuild.SessionId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    _ = RunBuildAsync(translationRebuild, command.RequestId, CancellationToken.None);
                    break;

                case "discardBuildTranslationDraft":
                    _buildTranslations.Discard(DeserializePayload<DraftRequest>(command).DraftId);
                    await PostAsync("ruleDraftDiscarded", new { }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "queryLegacyReviewBatch":
                    var legacyBatchRequest = DeserializePayload<LegacyCompatibilityRequest>(command);
                    var legacyBatchRun = RequireRun(legacyBatchRequest.RunId, requireLatest: false);
                    await PostAsync("legacyReviewBatch", _legacyReviews.Get(legacyBatchRun, _settings), command.RequestId,
                        ProviderId.Homecoming, legacyBatchRequest.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "stageLegacyDecision":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Legacy decisions cannot be changed while a build is running.");
                    var stageLegacyRequest = DeserializePayload<LegacyReviewDecisionRequest>(command);
                    var stageLegacyRun = RequireRun(stageLegacyRequest.RunId, requireLatest: true);
                    await PostAsync("legacyReviewBatch", _legacyReviews.Stage(stageLegacyRun, _settings, stageLegacyRequest),
                        command.RequestId, ProviderId.Homecoming, stageLegacyRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "undoLegacyDecision":
                    var undoLegacyRequest = DeserializePayload<LegacyReviewDecisionRequest>(command);
                    var undoLegacyRun = RequireRun(undoLegacyRequest.RunId, requireLatest: true);
                    await PostAsync("legacyReviewBatch", _legacyReviews.Undo(undoLegacyRun, _settings, undoLegacyRequest),
                        command.RequestId, ProviderId.Homecoming, undoLegacyRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "discardLegacyReviewBatch":
                    var discardLegacyRequest = DeserializePayload<LegacyCompatibilityRequest>(command);
                    var discardLegacyRun = RequireRun(discardLegacyRequest.RunId, requireLatest: true);
                    await PostAsync("legacyReviewBatch", _legacyReviews.Discard(discardLegacyRun, _settings), command.RequestId,
                        ProviderId.Homecoming, discardLegacyRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "prepareLegacyReviewBatch":
                    var prepareLegacyRequest = DeserializePayload<LegacyCompatibilityRequest>(command);
                    var prepareLegacyRun = RequireRun(prepareLegacyRequest.RunId, requireLatest: true);
                    var legacyDraft = _legacyReviews.Prepare(prepareLegacyRun, _settings);
                    await PostAsync("ruleDraftCreated", legacyDraft, command.RequestId, ProviderId.Homecoming,
                        prepareLegacyRun.RunId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "approveLegacyReviewBatch":
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Wait for the active build before applying legacy decisions.");
                    var legacyDraftId = DeserializePayload<DraftRequest>(command).DraftId;
                    _ = _legacyReviews.GetDraftProvider(legacyDraftId);
                    var latestHomecomingRun = _runs.GetLatestProviderRuns().RunIds
                        .Select(runId => _runs.TryGetSnapshot(runId, out var candidate) ? candidate : null)
                        .FirstOrDefault(candidate => candidate?.Provider == ProviderId.Homecoming)
                        ?? throw new InvalidOperationException("The latest Homecoming run is unavailable.");
                    var appliedLegacy = _legacyReviews.Approve(legacyDraftId, latestHomecomingRun, _settings);
                    await PostAsync("ruleDraftApplied", appliedLegacy, command.RequestId, ProviderId.Homecoming,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    var legacyRebuild = CreateProviderRebuild(_settings, ProviderId.Homecoming, appliedLegacy.SourceSessionId, "LegacyReviewBatch");
                    await PostAsync("sessionStarted", new { legacyRebuild.SessionId, legacyRebuild.ParentSessionId, legacyRebuild.Trigger, providers = legacyRebuild.Providers },
                        command.RequestId, sessionId: legacyRebuild.SessionId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    _ = RunBuildAsync(legacyRebuild, command.RequestId, CancellationToken.None);
                    break;

                case "discardLegacyReviewDraft":
                    _legacyReviews.DiscardDraft(DeserializePayload<DraftRequest>(command).DraftId);
                    await PostAsync("ruleDraftDiscarded", new { }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "inspectPackage":
                {
                    var inspectPath = DeserializePayload<PathRequest>(command).Path;
                    try
                    {
                        EnsureKnownPackagePath(inspectPath);
                    }
                    catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException)
                    {
                        await PostAsync("packageUnavailable", new { path = inspectPath, message = ex.Message }, command.RequestId,
                            cancellationToken: cancellationToken).ConfigureAwait(false);
                        break;
                    }
                    using var inspectCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    var inspectOperationId = await _operations.BeginAsync(
                        DashboardOperationKind.StructuralCheck,
                        command.RequestId,
                        [],
                        "Recheck Database Structure",
                        "Reading package archive",
                        "Opening the selected canonical package.",
                        DashboardProgressMode.Indeterminate,
                        canCancel: true,
                        cancel: inspectCancellation.Cancel).ConfigureAwait(false);
                    ProviderPackage inspected;
                    try
                    {
                        inspected = await new ProviderPackageReader().ReadAsync(inspectPath, inspectCancellation.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        await _operations.CancelledAsync(inspectOperationId, "The structural check was cancelled safely.").ConfigureAwait(false);
                        break;
                    }
                    catch (Exception ex) when (ex is InvalidDataException or UnsupportedPackageSchemaException)
                    {
                        await _operations.FailAsync(inspectOperationId, "Package could not be read", ex.Message).ConfigureAwait(false);
                        await PostAsync("packageNeedsRebuild", new
                        {
                            path = inspectPath,
                            message = $"This database was generated by an older Builder. Build the provider again to replace it with a current schema-{ProviderManifest.CurrentSchemaVersion} database.",
                            technicalMessage = ex.Message
                        }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                        break;
                    }
                    catch (Exception ex)
                    {
                        await _operations.FailAsync(inspectOperationId, "Package could not be read", ex.Message).ConfigureAwait(false);
                        throw;
                    }
                    try
                    {
                        await _operations.ReportAsync(inspectOperationId, "Validating schema and references",
                            "Checking the provider manifest, required sections, hashes, and database references.",
                            DashboardProgressMode.Indeterminate, currentProvider: inspected.Manifest.Provider,
                            providerIndex: 1, canCancel: true).ConfigureAwait(false);
                        var packageValidation = ProviderPackageValidator.Validate(inspected,
                            inspected.Manifest.DevelopmentPackage ? PackageValidationOptions.Development : PackageValidationOptions.Release);
                        await _operations.ReportAsync(inspectOperationId, "Calculating archive hash",
                            "Calculating the SHA-256 for the exact canonical archive.",
                            DashboardProgressMode.Determinate, .82, inspected.Manifest.Provider, 1, true).ConfigureAwait(false);
                        var packageInfo = new FileInfo(inspectPath);
                        var packageHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                            await File.ReadAllBytesAsync(inspectPath, inspectCancellation.Token).ConfigureAwait(false))).ToLowerInvariant();
                        await PostAsync("packageInspected", new
                        {
                            path = inspectPath,
                            inspected.Manifest,
                            length = packageInfo.Length,
                            sha256 = packageHash,
                            valid = packageValidation.IsValid,
                            validationDiagnostics = packageValidation.Diagnostics,
                            indexOrigin = inspected.Runtime.IndexOrigin,
                            staticPlannerProfile = inspected.StaticPlannerProfile,
                            recordCounts = inspected.Records.GroupBy(r => r.Kind).ToDictionary(g => g.Key.ToString(), g => g.Count()),
                            enhancementIntegrity = new
                            {
                                enhancements = inspected.EnhancementCatalog.Enhancements.Count,
                                sets = inspected.EnhancementCatalog.Sets.Count,
                                setMembers = inspected.EnhancementCatalog.Sets.Sum(item => item.MemberKeys.Count),
                                effects = inspected.EnhancementCatalog.Enhancements.Sum(item => item.Effects.Count),
                                uniqueItems = inspected.EnhancementCatalog.Enhancements.Count(item => item.Unique),
                                mutexRestrictions = inspected.EnhancementCatalog.Enhancements.Count(item => item.Mutex != EnhancementMutexKind.None),
                                boostLinks = inspected.EnhancementCatalog.Enhancements.Count(item => !string.IsNullOrWhiteSpace(item.BoostPowerKey)),
                                setBonusLinks = inspected.EnhancementCatalog.Sets.SelectMany(item => item.Bonuses.Concat(item.SpecialBonuses)).Sum(item => item.PowerKeys.Count),
                                unresolvedRelationships = packageValidation.Diagnostics.Count(item => item.Code.StartsWith("MRBDB2", StringComparison.Ordinal))
                            },
                            projections = inspected.Projections.Count,
                            selectableProjections = inspected.Projections.Count(projection => projection.Selectable),
                            multiPlacementPowers = inspected.Projections.GroupBy(projection => projection.PowerKey, DataKeyComparer.Instance)
                                .Count(group => group.Count() > 1),
                            projectionBreakdown = inspected.Projections.GroupBy(projection => projection.Surface)
                                .OrderBy(group => group.Key)
                                .ToDictionary(group => group.Key.ToString(), group => new
                                {
                                    total = group.Count(),
                                    selectable = group.Count(projection => projection.Selectable),
                                    displayOrStructural = group.Count(projection => !projection.Selectable)
                                }),
                            aliases = inspected.Aliases.Count,
                            legacyMappings = inspected.LegacyCompatibility.Entries.Count,
                            historicalTranslationEpochs = inspected.LegacyCompatibility.GetHistoricalEpochs().Count,
                            historicalTranslationVersionAliases = inspected.LegacyCompatibility.GetHistoricalEpochs()
                                .SelectMany(epoch => epoch.BuildVersions).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                        }, command.RequestId, inspected.Manifest.Provider, cancellationToken: inspectCancellation.Token).ConfigureAwait(false);
                        if (packageValidation.IsValid)
                            await _operations.CompleteAsync(inspectOperationId, "Structural check complete",
                                "The canonical package passed structural validation.").ConfigureAwait(false);
                        else
                            await _operations.FailAsync(inspectOperationId, "Structural check found errors",
                                "The package was read successfully but did not pass structural validation.").ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        await _operations.CancelledAsync(inspectOperationId, "The structural check was cancelled safely.").ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        await FailAtCurrentStageAsync(inspectOperationId, "Structural check", ex.Message).ConfigureAwait(false);
                        throw;
                    }
                    break;
                }

                case "openDatabaseOutputFolder":
                    var openRequest = DeserializePayload<LocalDatabaseInstallRequest>(command);
                    var openRun = string.IsNullOrWhiteSpace(openRequest.RunId)
                        ? null
                        : RequireRun(openRequest.RunId, requireLatest: false);
                    var openOutputPath = openRun?.DatabaseOutput.Path ??
                                         ProviderStorageLayout.GetPackagePath(_settings.OutputDirectory, openRequest.Provider);
                    if (string.IsNullOrWhiteSpace(openOutputPath) || !File.Exists(openOutputPath))
                        throw new FileNotFoundException("The selected database output no longer exists.");
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{openOutputPath}\"") { UseShellExecute = true });
                    await PostAsync("commandAccepted", new { command = command.Type }, command.RequestId,
                        openRequest.Provider, openRun?.RunId ?? string.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "verifyCurrentDatabase":
                {
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Wait for the active build to finish before validating a database.");
                    var runtimeRequest = DeserializePayload<LocalDatabaseInstallRequest>(command);
                    using var runtimeCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    var runtimeOperationId = await _operations.BeginAsync(
                        DashboardOperationKind.RuntimeVerification,
                        command.RequestId,
                        [runtimeRequest.Provider],
                        "Verify Current Database",
                        "Resolving canonical package",
                        $"Preparing to verify {runtimeRequest.Provider}.",
                        DashboardProgressMode.Indeterminate,
                        canCancel: true,
                        cancel: runtimeCancellation.Cancel).ConfigureAwait(false);
                    if (Interlocked.CompareExchange(ref _installationActive, 1, 0) != 0)
                    {
                        await _operations.FailAsync(runtimeOperationId, "Runtime verification could not start",
                            "A local database operation is already running.").ConfigureAwait(false);
                        throw new InvalidOperationException("A local database operation is already running.");
                    }
                    try
                    {
                        var runtimeTarget = await ResolveCanonicalPackageTargetAsync(
                            runtimeRequest, requireLatestRun: true, runtimeCancellation.Token).ConfigureAwait(false);
                        var runtimeResult = await _localInstaller.ValidateRuntimeAsync(
                            runtimeTarget.PackagePath, runtimeTarget.Sha256, runtimeTarget.Provider,
                            runtimeTarget.PackageVersion, _settings.MidsExecutablePath,
                            runtimeCancellation.Token,
                            progress => ReportMaintenanceProgressAsync(runtimeOperationId, runtimeTarget.Provider, progress)).ConfigureAwait(false);
                        if (!runtimeResult.Valid)
                            throw new InvalidDataException($"The configured Mids runtime rejected the database: {runtimeResult.Message}");
                        if (runtimeTarget.Run is not null &&
                            !_runs.MarkRuntimeVerified(runtimeTarget.Run.RunId, runtimeResult.Message, runtimeResult.RuntimeFingerprint))
                            throw new InvalidOperationException("The runtime validation result could not be attached to the selected build.");
                        try
                        {
                            await _operations.ReportAsync(runtimeOperationId, "Saving verification history",
                                "Recording the successful runtime fingerprint in Builder history.",
                                DashboardProgressMode.Determinate, .96, runtimeTarget.Provider, 1, true).ConfigureAwait(false);
                            await _history.SaveAsync(_runs.ExportSessions(), CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                        {
                            await PostAsync("historyWarning", new { message = $"Runtime validation passed, but dashboard history could not be saved: {ex.Message}" },
                                command.RequestId, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                        }
                        await PostAsync("databaseRuntimeValidated", new
                        {
                            message = "The exact canonical provider database passed strict Mids runtime validation.",
                            runtimeResult.RuntimeFingerprint,
                            sessions = _runs.ListSessions(),
                            latestSelection = _runs.GetLatestProviderRuns()
                        }, command.RequestId, runtimeTarget.Provider, runtimeTarget.Run?.RunId ?? string.Empty,
                            cancellationToken: runtimeCancellation.Token).ConfigureAwait(false);
                        await _operations.CompleteAsync(runtimeOperationId, "Runtime verification complete",
                            $"The exact canonical {runtimeTarget.Provider} database passed strict Mids runtime validation.").ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        await _operations.CancelledAsync(runtimeOperationId, "Runtime verification was cancelled safely.").ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        await FailAtCurrentStageAsync(runtimeOperationId, "Runtime verification", ex.Message).ConfigureAwait(false);
                        throw;
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _installationActive, 0);
                    }
                    break;
                }

                case "launchCurrentDatabase":
                {
                    if (_coordinator.IsRunning) throw new InvalidOperationException("Wait for the active build to finish before launching Mids.");
                    var launchRequest = DeserializePayload<LocalDatabaseInstallRequest>(command);
                    using var launchCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    var launchOperationId = await _operations.BeginAsync(
                        DashboardOperationKind.Launch,
                        command.RequestId,
                        [launchRequest.Provider],
                        "Launch Current Database in Mids",
                        "Resolving canonical package",
                        $"Preparing to validate and launch {launchRequest.Provider}.",
                        DashboardProgressMode.Indeterminate,
                        canCancel: true,
                        cancel: launchCancellation.Cancel).ConfigureAwait(false);
                    if (Interlocked.CompareExchange(ref _installationActive, 1, 0) != 0)
                    {
                        await _operations.FailAsync(launchOperationId, "Mids launch could not start",
                            "A local database operation is already running.").ConfigureAwait(false);
                        throw new InvalidOperationException("A local database operation is already running.");
                    }
                    try
                    {
                        var launchTarget = await ResolveCanonicalPackageTargetAsync(
                            launchRequest, requireLatestRun: true, launchCancellation.Token).ConfigureAwait(false);
                        var launchResult = await _localInstaller.LaunchAsync(
                            launchTarget.PackagePath, launchTarget.Sha256, launchTarget.Provider,
                            launchTarget.PackageVersion,
                            _settings.MidsExecutablePath, launchCancellation.Token,
                            progress => ReportMaintenanceProgressAsync(launchOperationId, launchTarget.Provider, progress)).ConfigureAwait(false);
                        await PostAsync("localMidsLaunched", launchResult, command.RequestId,
                            launchTarget.Provider, launchTarget.Run?.RunId ?? string.Empty, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                        await _operations.CompleteAsync(launchOperationId, "Mids started",
                            $"Mids started with the exact canonical {launchTarget.Provider} database.").ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        await _operations.CancelledAsync(launchOperationId, "The launch operation was cancelled before Mids started.").ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        await FailAtCurrentStageAsync(launchOperationId, "Mids launch", ex.Message).ConfigureAwait(false);
                        throw;
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _installationActive, 0);
                    }
                    break;
                }

                case "comparePackages":
                    var compare = DeserializePayload<CompareRequest>(command);
                    EnsureKnownPackagePath(compare.OldPath);
                    EnsureKnownPackagePath(compare.NewPath);
                    var reader = new ProviderPackageReader();
                    var oldPackage = await reader.ReadAsync(compare.OldPath, cancellationToken).ConfigureAwait(false);
                    var newPackage = await reader.ReadAsync(compare.NewPath, cancellationToken).ConfigureAwait(false);
                    var differences = PackageDiffer.Compare(oldPackage, newPackage);
                    await PostAsync("packagesCompared", new
                    {
                        summary = differences.GroupBy(d => d.Difference).ToDictionary(g => g.Key.ToString(), g => g.Count()),
                        differences = differences.Where(d => d.Difference != RecordDifferenceKind.Unchanged).Take(500)
                    }, command.RequestId, newPackage.Manifest.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "inspectPowerCorrection":
                    var inspectionRequest = DeserializePayload<RuleDraftRequest>(command);
                    var inspectionRun = RequireRun(inspectionRequest.RunId, requireLatest: true);
                    if (inspectionRun.Provider != inspectionRequest.Provider || inspectionRun.Package is null ||
                        !File.Exists(inspectionRun.Package.Path))
                        throw new InvalidOperationException("The latest provider package is unavailable for power inspection.");
                    var inspection = await _drafts.InspectPowerAsync(inspectionRequest.Provider,
                        inspectionRequest.Key, inspectionRun.Package.Path, _settings, cancellationToken).ConfigureAwait(false);
                    await PostAsync("powerCorrectionInspection", inspection, command.RequestId,
                        inspectionRequest.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "prepareRuleChange":
                    var draftRequest = DeserializePayload<RuleDraftRequest>(command);
                    if (draftRequest.Operation is "click-buff" or "effect-applicability" or "planner-input")
                    {
                        var latestPowerRun = RequireRun(draftRequest.RunId, requireLatest: true);
                        if (latestPowerRun.Provider != draftRequest.Provider)
                            throw new InvalidOperationException("Power corrections require the latest matching provider run.");
                    }
                    if (draftRequest.Operation is "legacy_map" or "legacy_unmapped")
                    {
                        var latestLegacyRun = RequireRun(draftRequest.RunId, requireLatest: true);
                        if (latestLegacyRun.Provider != ProviderId.Homecoming)
                            throw new InvalidOperationException("Legacy compatibility decisions apply only to the latest Homecoming run.");
                    }
                    var draft = await _drafts.PrepareAsync(draftRequest, _settings, cancellationToken).ConfigureAwait(false);
                    await PostAsync("ruleDraftCreated", draft, command.RequestId, draft.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                case "approveRuleChange":
                    var approvedId = DeserializePayload<DraftRequest>(command).DraftId;
                    var approved = _drafts.Approve(approvedId, _settings);
                    await PostAsync("ruleDraftApplied", approved, command.RequestId, approved.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
                    var rebuildWorkspace = CreateProviderRebuild(_settings, approved.Provider, approved.SourceSessionId, "RuleApproval");
                    await PostAsync("sessionStarted", new { rebuildWorkspace.SessionId, rebuildWorkspace.ParentSessionId, rebuildWorkspace.Trigger, providers = rebuildWorkspace.Providers }, command.RequestId, sessionId: rebuildWorkspace.SessionId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    _ = RunBuildAsync(rebuildWorkspace, command.RequestId, CancellationToken.None);
                    break;

                case "discardRuleChange":
                    var discardedId = DeserializePayload<DraftRequest>(command).DraftId;
                    await PostAsync("ruleDraftDiscarded", new { draftId = discardedId, discarded = _drafts.Discard(discardedId) }, command.RequestId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;

                default:
                    throw new InvalidOperationException($"Unknown dashboard command '{command.Type}'.");
            }
        }
        catch (Exception ex)
        {
            await PostCommandErrorAsync(command, ex, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task PostBuilderEventsAsync(IReadOnlyList<BuilderEvent> events)
    {
        foreach (var buildEvent in events)
        {
            if (string.IsNullOrWhiteSpace(buildEvent.CorrelationId) ||
                !_buildOperationBySession.TryGetValue(buildEvent.CorrelationId, out var operationId))
                continue;

            var current = _operations.Current;
            if (current?.OperationId != operationId) continue;
            var providerIndex = FindProviderIndex(current.Providers, buildEvent.Provider);
            switch (buildEvent.Type)
            {
                case BuilderEventType.RunStarted:
                    await _operations.ReportAsync(operationId, "Initializing",
                        $"Preparing {buildEvent.Provider} ({providerIndex} of {current.Providers.Count}).",
                        DashboardProgressMode.Determinate, 0, buildEvent.Provider, providerIndex, true).ConfigureAwait(false);
                    break;
                case BuilderEventType.StageStarted:
                    await _operations.ReportAsync(operationId, FormatStage(buildEvent.Stage),
                        StageDetail(buildEvent), DashboardProgressMode.Indeterminate, null,
                        buildEvent.Provider, providerIndex, true).ConfigureAwait(false);
                    break;
                case BuilderEventType.ProgressChanged:
                case BuilderEventType.DependencyClosureUpdated:
                    await _operations.ReportAsync(operationId, FormatStage(buildEvent.Stage),
                        StageDetail(buildEvent), DashboardProgressMode.Determinate,
                        buildEvent.Progress, buildEvent.Provider, providerIndex, true).ConfigureAwait(false);
                    break;
                case BuilderEventType.StageCompleted:
                    await _operations.ReportAsync(operationId, FormatStage(buildEvent.Stage),
                        StageDetail(buildEvent), DashboardProgressMode.Determinate, 1,
                        buildEvent.Provider, providerIndex, true).ConfigureAwait(false);
                    break;
            }
        }

        await PostAsync("builderEvents", events,
            sessionId: events.FirstOrDefault()?.CorrelationId ?? string.Empty,
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
    }

    public Task ReportUnhandledErrorAsync(Exception exception) =>
        PostCommandErrorAsync(null, exception, CancellationToken.None);

    private async Task RunBuildAsync(
        WorkspaceRequest workspace,
        string requestId,
        CancellationToken cancellationToken,
        string commandType = "startBuild",
        bool publishSessionCompletion = true,
        bool handleFailure = true,
        string? operationId = null,
        bool completeOperation = true)
    {
        operationId ??= await _operations.BeginAsync(
            DashboardOperationKind.Build,
            requestId,
            workspace.Providers,
            "Build Database",
            "Preparing build",
            $"Preparing {workspace.Providers.Count} provider{(workspace.Providers.Count == 1 ? string.Empty : "s")}.",
            DashboardProgressMode.Indeterminate,
            canCancel: true,
            cancel: _coordinator.Cancel).ConfigureAwait(false);
        _buildOperationBySession[workspace.SessionId] = operationId;
        try
        {
            var results = await _coordinator
                .BuildAsync(workspace, _eventProgress, cancellationToken)
                .ConfigureAwait(false);
            foreach (var result in results)
            {
                // This is intentionally called for every build. A failed linked
                // rebuild can be retried manually; the next successful result must
                // still verify the catalog decisions before their batch is cleared.
                _catalogReviews.MarkBuildResult(result);
                if (workspace.Trigger.Equals("LegacyReviewBatch", StringComparison.OrdinalIgnoreCase) && result.Provider == ProviderId.Homecoming)
                    _legacyReviews.MarkBuildResult(result.Succeeded);
                await PostAsync("providerResult", new
                {
                    result.SessionId,
                    result.Trigger,
                    result.RunId,
                    result.Provider,
                    result.Succeeded,
                    result.Cancelled,
                    result.Duration,
                    result.Counters,
                    outputPath = result.OutputPath,
                    package = result.Package is null ? null : new
                    {
                        result.Package.Sha256,
                        result.Package.Length,
                        result.Package.Path,
                        result.Package.Manifest.PackageVersion,
                        result.Package.Manifest.SourceRevision,
                        result.Package.Manifest.SchemaVersion,
                        result.Package.Manifest.DevelopmentPackage
                    },
                    diagnosticCount = result.Diagnostics.Count,
                    differenceCounts = result.Differences.GroupBy(d => d.Difference).ToDictionary(g => g.Key.ToString(), g => g.Count()),
                    ruleAudits = result.RuleAudits,
                    catalogCoverageCount = result.CatalogCoverageRows.Count,
                    result.CatalogCoverage,
                    result.DatabaseOutput,
                    result.ReleaseRequirements,
                    result.ReleaseReadiness,
                    result.StartedAtUtc,
                    result.CompletedAtUtc
                }, requestId, result.Provider, result.RunId, sessionId: result.SessionId, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            }
            try
            {
                await _history.SaveAsync(_runs.ExportSessions(), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                await PostAsync("historyWarning", new { message = $"The build completed, but dashboard history could not be saved: {ex.Message}" }, requestId, sessionId: workspace.SessionId, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            }
            if (completeOperation)
            {
                if (results.Any(result => result.Cancelled))
                    await _operations.CancelledAsync(operationId, "The provider build was cancelled safely.").ConfigureAwait(false);
                else if (results.Any(result => !result.Succeeded))
                    await _operations.FailAsync(operationId, "Build needs attention", "One or more providers did not build successfully.").ConfigureAwait(false);
                else
                    await _operations.CompleteAsync(operationId, "Build complete", $"Built {results.Count} provider{(results.Count == 1 ? string.Empty : "s")} successfully.").ConfigureAwait(false);
            }
            // Publish the terminal operation before the session-completed notification.
            // The output page may inspect the result as soon as completion reaches WebView.
            // Nested release rebuilds deliberately retain their enclosing operation lock.
            if (publishSessionCompletion)
            {
                await PostAsync("sessionCompleted", new
                {
                    workspace.SessionId,
                    sessions = _runs.ListSessions(),
                    latestSelection = _runs.GetLatestProviderRuns()
                }, requestId, sessionId: workspace.SessionId, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            if (completeOperation)
                await _operations.CancelledAsync(operationId, "The provider build was cancelled safely.").ConfigureAwait(false);
            if (!handleFailure) throw;
        }
        catch (Exception ex)
        {
            if (workspace.Trigger.Equals("CatalogReviewBatch", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var provider in workspace.Providers.Where(provider => provider != ProviderId.Unknown))
                    _catalogReviews.MarkBuildFailure(provider);
            }
            if (completeOperation)
                await _operations.FailAsync(operationId, "Build failed", ex.Message).ConfigureAwait(false);
            if (!handleFailure) throw;
            await PostCommandErrorAsync(new DashboardCommand
                {
                    ProtocolVersion = DashboardProtocol.Version,
                    Type = commandType,
                    RequestId = requestId
                }, ex, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _buildOperationBySession.TryRemove(workspace.SessionId, out _);
        }
    }

    private static int FindProviderIndex(IReadOnlyList<ProviderId> providers, ProviderId provider)
    {
        for (var index = 0; index < providers.Count; index++)
        {
            if (providers[index] == provider) return index + 1;
        }
        return 0;
    }

    private static string FormatStage(BuilderStage? stage) => stage switch
    {
        BuilderStage.SelectingScope => "Selecting provider scope",
        BuilderStage.ResolvingReferences => "Resolving references",
        BuilderStage.ApplyingRules => "Applying planner rules",
        BuilderStage.Validating => "Validating database",
        BuilderStage.Comparing => "Comparing database",
        BuilderStage.Writing => "Writing canonical package",
        null => "Working",
        _ => stage.Value.ToString()
    };

    private static string StageDetail(BuilderEvent buildEvent) =>
        string.IsNullOrWhiteSpace(buildEvent.Message) ||
        string.Equals(buildEvent.Message, buildEvent.Stage?.ToString(), StringComparison.Ordinal)
            ? $"Working on {buildEvent.Provider}."
            : buildEvent.Message;

    private Task ReportMaintenanceProgressAsync(
        string operationId,
        ProviderId provider,
        DatabaseMaintenanceProgress progress) =>
        _operations.ReportAsync(operationId, progress.Stage, progress.Detail, progress.ProgressMode,
            progress.Progress, provider, 1, progress.CanCancel);

    private Task ReportPromotionProgressAsync(
        string operationId,
        ProviderId provider,
        int providerIndex,
        ProviderPackagePromotionProgress progress) =>
        _operations.ReportAsync(operationId, progress.Stage, progress.Detail, progress.ProgressMode,
            progress.Progress, provider, providerIndex, progress.CanCancel);

    private Task FailAtCurrentStageAsync(string operationId, string fallback, string detail)
    {
        var current = _operations.Current;
        var stage = current?.OperationId == operationId && !string.IsNullOrWhiteSpace(current.Stage)
            ? current.Stage
            : fallback;
        return _operations.FailAsync(operationId, $"{stage} failed", detail);
    }

    private async Task RunReleaseOperationAsync(
        ReleaseBuildRequest release,
        ReleaseBuildResources resources,
        string requestId,
        string operationId,
        CancellationTokenSource cancellation)
    {
        if (Interlocked.CompareExchange(ref _installationActive, 1, 0) != 0)
        {
            resources.Dispose();
            await _operations.FailAsync(operationId, "Release preparation could not start",
                "Another database validation, launch, or release operation is already running.").ConfigureAwait(false);
            cancellation.Dispose();
            return;
        }
        var cancellationToken = cancellation.Token;
        try
        {
            using (resources)
            {
                if (release.Operation == DatabaseBuildOperation.BuildAndSign)
                {
                    await RunBuildAsync(
                            release,
                            requestId,
                            cancellationToken,
                            "startReleaseBuild",
                            publishSessionCompletion: false,
                            handleFailure: false,
                            operationId: operationId,
                            completeOperation: false)
                        .ConfigureAwait(false);
                }

                var artifacts = new List<ReleaseArtifactDescriptor>();
                var releaseProviders = release.Providers.Distinct().Where(provider => provider != ProviderId.Unknown).ToArray();
                for (var providerOffset = 0; providerOffset < releaseProviders.Length; providerOffset++)
                {
                    var provider = releaseProviders[providerOffset];
                    cancellationToken.ThrowIfCancellationRequested();
                    var run = release.Operation == DatabaseBuildOperation.BuildAndSign
                        ? RequirePromotableRun(provider, release.SessionId)
                        : FindCurrentPromotableRun(provider);
                    var service = new ProviderPackagePromotionService();
                    var descriptor = await service.PromoteAsync(
                        CreatePromotionRequest(release, provider),
                        resources.RuntimeVerifier,
                        OfficialPackageReleaseHistory.Load(release.MetadataDirectory),
                        progress => ReportPromotionProgressAsync(operationId, provider, providerOffset + 1, progress),
                        cancellationToken).ConfigureAwait(false);
                    if (run is not null && !_runs.MarkPromoted(run.RunId, descriptor))
                        throw new InvalidOperationException($"The {provider} release result could not be attached to its build record.");
                    artifacts.Add(descriptor);
                    await PostAsync("releaseArtifactCreated", descriptor, requestId, provider, run?.RunId ?? string.Empty,
                        run?.SessionId ?? release.SessionId, CancellationToken.None).ConfigureAwait(false);
                }

                await _history.SaveAsync(_runs.ExportSessions(), CancellationToken.None).ConfigureAwait(false);
                await PostAsync("releaseCompleted", new
                {
                    operation = release.Operation,
                    artifacts,
                    sessions = _runs.ListSessions(),
                    latestSelection = _runs.GetLatestProviderRuns()
                }, requestId, sessionId: release.SessionId, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                await _operations.CompleteAsync(operationId, "Release operation complete",
                    $"Created {artifacts.Count} verified official release artifact{(artifacts.Count == 1 ? string.Empty : "s")}.").ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            await _operations.CancelledAsync(operationId, "The release operation was cancelled safely.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await FailAtCurrentStageAsync(operationId, "Release operation", ex.Message).ConfigureAwait(false);
            await PostCommandErrorAsync(new DashboardCommand
            {
                ProtocolVersion = DashboardProtocol.Version,
                Type = "startReleaseBuild",
                RequestId = requestId
            }, ex, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _installationActive, 0);
            cancellation.Dispose();
        }
    }

    private static ProviderPackagePromotionRequest CreatePromotionRequest(WorkspaceRequest workspace, ProviderId provider)
    {
        var providerFolder = ProviderStorageLayout.GetProviderFolderName(provider);
        var source = Path.Combine(workspace.SourceRoot, providerFolder, "current");
        if (!Directory.Exists(source)) source = Path.Combine(workspace.SourceRoot, provider.ToString(), "current");
        return new ProviderPackagePromotionRequest(
            provider,
            workspace.OutputDirectory,
            source,
            workspace.RulesDirectory,
            workspace.CatalogDirectory,
            workspace.MetadataDirectory);
    }

    private ProviderRunSnapshot RequirePromotableRun(ProviderId provider, string? requiredSessionId)
    {
        var runIds = string.IsNullOrWhiteSpace(requiredSessionId)
            ? _runs.GetLatestProviderRuns().RunIds
            : _runs.GetSessionSelection(requiredSessionId).RunIds;
        var run = runIds
            .Select(runId => _runs.TryGetSnapshot(runId, out var snapshot) ? snapshot : null)
            .FirstOrDefault(snapshot => snapshot?.Provider == provider)
            ?? throw new InvalidOperationException(
                $"No current {provider} build result is available. Build Database before preparing a release.");
        if (!run.Succeeded || run.Package is null)
            throw new InvalidOperationException($"The current {provider} build did not produce a signable database.");
        var canonical = ProviderStorageLayout.GetPackagePath(_settings.OutputDirectory, provider);
        if (!Path.GetFullPath(run.Package.Path).Equals(canonical, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(canonical))
        {
            throw new InvalidOperationException(
                $"The current {provider} build result does not identify the canonical provider package. Build Database again.");
        }
        var blockers = run.ReleaseRequirements.Where(requirement =>
            requirement.BlockingRelease &&
            requirement.Owner != ReleaseRequirementOwner.CI &&
            !requirement.Id.Equals("runtime-verification", StringComparison.OrdinalIgnoreCase) &&
            !requirement.Id.Equals("release-promotion", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (blockers.Length > 0)
            throw new InvalidOperationException(
                $"The current {provider} database is not release-ready: {string.Join("; ", blockers.Select(item => item.Title))}");
        return run;
    }

    private ProviderRunSnapshot? FindCurrentPromotableRun(ProviderId provider)
    {
        var run = _runs.GetLatestProviderRuns().RunIds
            .Select(runId => _runs.TryGetSnapshot(runId, out var snapshot) ? snapshot : null)
            .FirstOrDefault(snapshot => snapshot?.Provider == provider);
        if (run is null)
        {
            // Release preparation operates on the canonical provider package,
            // not dashboard history. The promotion service performs the full
            // structural, freshness, release, and runtime checks below.
            return null;
        }

        if (!run.Succeeded || run.Package is null)
            return null;
        var canonical = ProviderStorageLayout.GetPackagePath(_settings.OutputDirectory, provider);
        if (!Path.GetFullPath(run.Package.Path).Equals(canonical, StringComparison.OrdinalIgnoreCase))
            return null;
        var blockers = run.ReleaseRequirements.Where(requirement =>
            requirement.BlockingRelease &&
            requirement.Owner != ReleaseRequirementOwner.CI &&
            !requirement.Id.Equals("runtime-verification", StringComparison.OrdinalIgnoreCase) &&
            !requirement.Id.Equals("release-promotion", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (blockers.Length > 0)
            throw new InvalidOperationException(
                $"The current {provider} database is not release-ready: {string.Join("; ", blockers.Select(item => item.Title))}");
        return run;
    }

    private Task PostAsync(
        string type,
        object? payload,
        string requestId = "",
        ProviderId? provider = null,
        string runId = "",
        string sessionId = "",
        CancellationToken cancellationToken = default)
    {
        var envelope = new DashboardEnvelope
        {
            Type = type,
            RequestId = requestId,
            Provider = provider,
            RunId = runId,
            SessionId = sessionId,
            Payload = payload
        };
        var json = JsonSerializer.Serialize(envelope, DashboardProtocol.JsonOptions);
        return InvokeOnUiAsync(() => _webView.CoreWebView2?.PostWebMessageAsJson(json), cancellationToken);
    }

    private async Task PostCommandErrorAsync(
        DashboardCommand? command,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var commandType = command?.Type ?? "invalidEnvelope";
        var requestId = command?.RequestId ?? string.Empty;
        var logPath = WriteDashboardErrorLog(commandType, requestId, exception);
        var userMessage = exception switch
        {
            JsonException => "The dashboard and .NET host disagreed about the command data. Reopen the view and try again; technical details were logged.",
            FileNotFoundException => FirstLine(exception.Message),
            UnauthorizedAccessException => "The requested file operation was denied. Check the selected folder permissions.",
            _ => FirstLine(exception.Message)
        };
        await PostAsync("commandError", new DashboardCommandError
        {
            Code = exception is JsonException ? "MRBUIJSON001" : "MRBUICMD001",
            CommandType = commandType,
            RequestId = requestId,
            UserMessage = userMessage,
            TechnicalMessage = exception.ToString(),
            LogPath = logPath
        }, requestId, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static string FirstLine(string message) =>
        message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? "The dashboard command failed.";

    private static string WriteDashboardErrorLog(string commandType, string requestId, Exception exception)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MidsReborn", "DatabaseBuilder", "Logs");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"dashboard-{DateTime.UtcNow:yyyyMMdd}.log");
            File.AppendAllText(path,
                $"[{DateTimeOffset.UtcNow:O}] command={commandType} request={requestId}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
            return path;
        }
        catch
        {
            return string.Empty;
        }
    }

    private Task InvokeOnUiAsync(Action action, CancellationToken cancellationToken)
    {
        if (_webView.IsDisposed) return Task.CompletedTask;
        if (!_webView.InvokeRequired)
        {
            action();
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _webView.BeginInvoke(new Action(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                completion.TrySetCanceled(cancellationToken);
                return;
            }
            try { action(); completion.TrySetResult(); }
            catch (Exception ex) { completion.TrySetException(ex); }
        }));
        return completion.Task;
    }

    private static T DeserializePayload<T>(DashboardCommand command) where T : new() =>
        command.Payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? new T()
            : command.Payload.Deserialize<T>(DashboardProtocol.JsonOptions) ?? new T();

    internal static RecordKind? ParseRecordKindFilter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("All", StringComparison.OrdinalIgnoreCase))
            return null;
        if (Enum.TryParse<RecordKind>(value.Trim(), true, out var parsed) && parsed != RecordKind.Unknown)
            return parsed;
        throw new ArgumentException($"'{value}' is not a recognized database record kind.");
    }

    private static DiagnosticFilter CreateDiagnosticFilter(DiagnosticsRequest request) => new()
    {
        Provider = request.Provider,
        Severities = request.Severities,
        Code = request.Code,
        ContentCategory = request.ContentCategory,
        RecordType = request.RecordType,
        PlayableReachable = request.PlayableReachable,
        Search = request.Search,
        Waived = request.Waived,
        OnlyNew = request.OnlyNew,
        Offset = request.Offset,
        Limit = request.Limit
    };

    private static CatalogCoverageFilter CreateCatalogFilter(CatalogCoverageRequest request) => new()
    {
        Category = request.Category,
        State = request.State,
        ReleaseBlocking = request.ReleaseBlocking,
        Search = request.Search,
        Offset = request.Offset,
        Limit = request.Limit
    };

    private ProviderRunSnapshot RequireRun(string runId, bool requireLatest)
    {
        if (!_runs.TryGetSnapshot(runId, out var run))
            throw new InvalidOperationException("The selected provider run is no longer available.");
        if (requireLatest && !_runs.GetLatestProviderRuns().RunIds.Contains(runId, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Historical catalog reviews are read-only. Select the latest provider result.");
        return run;
    }

    private async Task<CanonicalPackageTarget> ResolveCanonicalPackageTargetAsync(
        LocalDatabaseInstallRequest request,
        bool requireLatestRun,
        CancellationToken cancellationToken)
    {
        if (request.Provider == ProviderId.Unknown)
            throw new InvalidOperationException("Select an official provider database.");

        ProviderRunSnapshot? run = null;
        string packagePath;
        string expectedHash;
        string packageVersion;
        if (!string.IsNullOrWhiteSpace(request.RunId))
        {
            run = RequireRun(request.RunId, requireLatestRun);
            if (run.Provider != request.Provider)
                throw new InvalidOperationException("The selected run and provider do not match.");
            if (run.Package is null || run.DatabaseOutput.Operation is DatabaseOutputOperation.Failed or DatabaseOutputOperation.Cancelled)
                throw new InvalidOperationException("The selected run did not create a valid canonical database.");
            packagePath = run.Package.Path;
            expectedHash = run.Package.Sha256;
            packageVersion = run.DatabaseOutput.PackageVersion;
        }
        else
        {
            packagePath = ProviderStorageLayout.GetPackagePath(_settings.OutputDirectory, request.Provider);
            if (!File.Exists(packagePath))
                throw new FileNotFoundException($"The canonical {request.Provider} database does not exist.", packagePath);
            var package = await new ProviderPackageReader().ReadAsync(packagePath, cancellationToken).ConfigureAwait(false);
            if (package.Manifest.Provider != request.Provider)
                throw new InvalidDataException($"The canonical database identifies {package.Manifest.Provider}, not {request.Provider}.");
            await using var stream = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
            expectedHash = Convert.ToHexString(
                    await System.Security.Cryptography.SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false))
                .ToLowerInvariant();
            packageVersion = package.Manifest.PackageVersion;
        }

        return new CanonicalPackageTarget(
            request.Provider,
            packagePath,
            expectedHash,
            packageVersion,
            run);
    }

    private sealed record CanonicalPackageTarget(
        ProviderId Provider,
        string PackagePath,
        string Sha256,
        string PackageVersion,
        ProviderRunSnapshot? Run);

    private void EnsureKnownPackagePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("No package path was supplied.");
        var candidate = Path.GetFullPath(path);
        var outputRoot = Path.GetFullPath(_settings.OutputDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var storedPaths = _runs.ExportSessions().SelectMany(session => session.ProviderRuns)
            .Select(run => run.Package?.Path)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Path.GetFullPath(value!));
        if (!candidate.StartsWith(outputRoot, StringComparison.OrdinalIgnoreCase) &&
            !storedPaths.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Package inspection is restricted to stored build results and the configured package output folder.");
        if (!File.Exists(candidate)) throw new FileNotFoundException("The historical package is no longer available.", candidate);
    }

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

    private static async Task<PagedResult<BuildTranslationTarget>> QueryBuildTranslationTargetsAsync(
        ProviderRunSnapshot run,
        BuildTranslationTargetRequest request,
        CancellationToken cancellationToken)
    {
        if (run.Package is null || !File.Exists(run.Package.Path))
            throw new InvalidOperationException("The selected provider database is unavailable. Build that provider before choosing translation targets.");
        if (!Enum.TryParse<LegacyRecordKind>(request.Kind, true, out var kind) || kind == LegacyRecordKind.Unknown)
            throw new ArgumentException("Choose Power, Enhancement, or Enhancement Set.");
        var recordKind = kind switch
        {
            LegacyRecordKind.Power => RecordKind.Power,
            LegacyRecordKind.Enhancement => RecordKind.Enhancement,
            LegacyRecordKind.EnhancementSet => RecordKind.EnhancementSet,
            _ => RecordKind.Unknown
        };
        var package = await new ProviderPackageReader().ReadAsync(run.Package.Path, cancellationToken).ConfigureAwait(false);
        var search = request.Search.Trim();
        var projections = package.Projections
            .GroupBy(item => item.PowerKey, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.ToArray(), DataKeyComparer.Instance);
        var metadataResolver = new BuildTranslationTargetMetadataResolver(package);
        var rows = package.Records
            .Where(record => record.Kind == recordKind)
            .Where(record => string.IsNullOrWhiteSpace(request.Category) ||
                             TranslationCategory(record.Key).Equals(request.Category, StringComparison.OrdinalIgnoreCase))
            .Select(record =>
            {
                projections.TryGetValue(record.Key, out var placements);
                var metadata = metadataResolver.Resolve(record, placements);
                return new BuildTranslationTarget
                {
                    Key = record.Key,
                    Kind = kind.ToString(),
                    DisplayName = string.IsNullOrWhiteSpace(record.DisplayName) ? record.InternalName : record.DisplayName,
                    InternalName = record.InternalName,
                    ContainerKey = placements?.FirstOrDefault()?.ContainerKey ?? string.Empty,
                    Visibility = record.Visibility.ToString(),
                    Selectable = placements?.Any(item => item.Selectable) == true,
                    SourcePath = record.SourcePath,
                    Category = TranslationCategory(record.Key),
                    ClassName = metadata.ClassName,
                    ContainerName = metadata.ContainerName,
                    Variant = metadata.Variant,
                    TypeLabel = metadata.TypeLabel,
                    SetName = metadata.SetName
                };
            })
            .Where(target => string.IsNullOrWhiteSpace(search) ||
                             target.Key.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                             target.InternalName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                             target.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                             target.ClassName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                             target.ContainerName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                             target.Variant.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                             target.TypeLabel.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                             target.SetName.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(target => target.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(target => target.ClassName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(target => target.ContainerName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(target => target.Variant, StringComparer.OrdinalIgnoreCase)
            .ThenBy(target => target.Key, DataKeyComparer.Instance)
            .ToArray();
        return Page(rows, request.Offset, request.Limit);
    }

    private static async Task<IReadOnlyList<BuildTranslationTargetCategory>> QueryBuildTranslationTargetCategoriesAsync(
        ProviderRunSnapshot run,
        BuildTranslationTargetRequest request,
        CancellationToken cancellationToken)
    {
        if (run.Package is null || !File.Exists(run.Package.Path))
            throw new InvalidOperationException("The selected provider database is unavailable.");
        if (!Enum.TryParse<LegacyRecordKind>(request.Kind, true, out var kind) || kind == LegacyRecordKind.Unknown)
            throw new ArgumentException("Choose Power, Enhancement, or Enhancement Set.");
        var recordKind = kind switch
        {
            LegacyRecordKind.Power => RecordKind.Power,
            LegacyRecordKind.Enhancement => RecordKind.Enhancement,
            LegacyRecordKind.EnhancementSet => RecordKind.EnhancementSet,
            _ => RecordKind.Unknown
        };
        var package = await new ProviderPackageReader().ReadAsync(run.Package.Path, cancellationToken).ConfigureAwait(false);
        return package.Records.Where(record => record.Kind == recordKind)
            .GroupBy(record => TranslationCategory(record.Key), StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new BuildTranslationTargetCategory { Key = group.Key, DisplayName = group.Key, Count = group.Count() })
            .ToArray();
    }

    private static string TranslationCategory(string key)
    {
        if (!DataKey.TryParse(key, out var parsed)) return "Other";
        var separator = parsed.Identity.IndexOf('.');
        return separator <= 0 ? "Other" : parsed.Identity[..separator];
    }

    private async Task<object> EnrichDiagnosticAsync(DiagnosticDetail detail, CancellationToken cancellationToken)
    {
        _runs.TryGetSnapshot(detail.RunId, out var run);
        var latest = _runs.GetLatestProviderRuns().RunIds.Contains(detail.RunId, StringComparer.OrdinalIgnoreCase);
        PackageRecord? record = null;
        var packageAvailable = run?.Package is not null && File.Exists(run.Package.Path);
        if (packageAvailable)
        {
            var package = await new ProviderPackageReader().ReadAsync(run!.Package!.Path, cancellationToken).ConfigureAwait(false);
            record = package.Records.FirstOrDefault(item => DataKeyComparer.Instance.Equals(item.Key, detail.Diagnostic.RecordKey));
        }

        var sourceEvidence = await ReadSourceEvidenceAsync(detail.Diagnostic.Provider, detail.Diagnostic.SourcePath, cancellationToken).ConfigureAwait(false);
        var sourceHash = record?.SourceHash ?? sourceEvidence.Hash;
        var sourceGuardAvailable = !string.IsNullOrWhiteSpace(sourceHash);
        var commonReason = _coordinator.IsRunning
            ? "Rule actions are disabled while a build is running."
            : !latest
                ? "Historical diagnostics are read-only. Review the latest provider run before changing rules."
                : !packageAvailable
                    ? "The package used by this run is no longer available for source verification."
                    : !sourceGuardAvailable
                        ? "The record does not provide a source hash for a guarded rule."
                        : string.Empty;
        var commonAllowed = string.IsNullOrEmpty(commonReason);
        var structural = detail.Diagnostic.Code.StartsWith("MRBDB", StringComparison.OrdinalIgnoreCase) ||
                         detail.Diagnostic.Code.StartsWith("MRBFACT", StringComparison.OrdinalIgnoreCase);
        var recordSpecific = !string.IsNullOrWhiteSpace(detail.Diagnostic.RecordKey);
        var navigation = DiagnosticNavigation(detail.Diagnostic.Code);

        return new
        {
            detail.RunId,
            detail.Diagnostic,
            detail.Difference,
            detail.Rules,
            normalizedRecord = record is null ? null : new
            {
                record.Key,
                record.Kind,
                record.InternalName,
                record.DisplayName,
                record.Visibility,
                record.Playable,
                record.Reachable,
                record.PlannerOnly,
                record.SourcePath,
                record.SourceHash,
                references = record.References.Take(100),
                requirementCount = record.Requirements.Count,
                conditionCount = record.Conditions.Count,
                propertyNames = record.Properties.Select(property => property.Name).Take(100)
            },
            sourceExcerpt = sourceEvidence.Excerpt,
            sourceHash,
            sourceAvailable = !string.IsNullOrWhiteSpace(sourceEvidence.Excerpt),
            sourceComparison = CompareReviewedRuleSource(detail.Diagnostic, _settings.SourceRoot),
            packageAvailable,
            latest,
            navigation,
            actions = new
            {
                hide = new { visible = false, allowed = false, reason = "Player-facing visibility belongs in Provider Catalogs." },
                expose = new { visible = false, allowed = false, reason = "Player-facing visibility belongs in Provider Catalogs." },
                waive = new
                {
                    visible = recordSpecific && !structural,
                    allowed = recordSpecific && commonAllowed && !detail.Diagnostic.Waived && !structural,
                    reason = commonAllowed && detail.Diagnostic.Waived
                        ? "This diagnostic is already waived."
                        : commonAllowed && structural
                            ? "Structural database and provider-fact errors cannot be waived."
                            : commonReason
                }
            }
        };
    }

    private static object DiagnosticNavigation(string code)
    {
        if (code.StartsWith("MRBCATALOG", StringComparison.OrdinalIgnoreCase))
            return new { visible = true, label = "Open Catalog Coverage", view = "catalog-coverage" };
        if (code.StartsWith("MRBLEGACY", StringComparison.OrdinalIgnoreCase))
            return new { visible = true, label = "Open Legacy Compatibility", view = "rules", section = "legacy" };
        if (code.StartsWith("MRBTRANSLATION", StringComparison.OrdinalIgnoreCase))
            return new { visible = true, label = "Open Build Translations", view = "translations" };
        if (code.Equals("MRBDIFF001", StringComparison.OrdinalIgnoreCase))
            return new { visible = true, label = "Open Changes", view = "changes" };
        if (code is "MRBDB118" or "MRBDB119" or "MRBDB120" or "MRBDB121" or "MRBDB122" or "MRBDB123" or "MRBDB124")
            return new { visible = true, label = "Open Planner Profile", view = "package" };
        return new { visible = false, label = string.Empty, view = string.Empty };
    }

    private async Task<SourceEvidence> ReadSourceEvidenceAsync(ProviderId provider, string sourcePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return SourceEvidence.Empty;
        try
        {
            var providerFolder = provider == ProviderId.Thunderspy ? "ThunderSpy" : provider.ToString();
            var sourceRoot = Path.GetFullPath(Path.Combine(_settings.SourceRoot, providerFolder, "current"));
            var relativePath = sourcePath.Split('#')[0];
            var candidate = Path.IsPathRooted(relativePath)
                ? Path.GetFullPath(relativePath)
                : Path.GetFullPath(Path.Combine(sourceRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            var guardedRoot = sourceRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(guardedRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate)) return SourceEvidence.Empty;

            const int maximumCharacters = 64 * 1024;
            var buffer = new char[maximumCharacters];
            await using var stream = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, FileOptions.Asynchronous);
            using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            var count = await reader.ReadBlockAsync(buffer.AsMemory(0, maximumCharacters), cancellationToken).ConfigureAwait(false);
            return new SourceEvidence(
                new string(buffer, 0, count),
                OmniSourceGuard.ComputeHash(sourceRoot, sourcePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return SourceEvidence.Empty;
        }
    }

    private sealed record SourceEvidence(string Excerpt, string Hash)
    {
        public static SourceEvidence Empty { get; } = new(string.Empty, string.Empty);
    }

    private static object? CompareReviewedRuleSource(BuildDiagnostic diagnostic, string sourceRoot)
    {
        if (diagnostic.Code != "MRBRULE001" ||
            string.IsNullOrWhiteSpace(diagnostic.ExpectedSourceHash) ||
            string.IsNullOrWhiteSpace(diagnostic.ActualSourceHash) ||
            string.IsNullOrWhiteSpace(diagnostic.SourcePath))
            return null;
        if (diagnostic.ExpectedSourceHash.Length != 64 ||
            diagnostic.ExpectedSourceHash.Any(character => !Uri.IsHexDigit(character)))
            return new { available = false, message = "The rule has no valid reviewed SHA-256 source hash to compare." };

        var providerFolder = diagnostic.Provider == ProviderId.Thunderspy ? "ThunderSpy" : diagnostic.Provider.ToString();
        var providerRoot = Path.GetFullPath(Path.Combine(sourceRoot, providerFolder));
        var currentDirectory = Path.Combine(providerRoot, "current");
        string currentHash;
        try
        {
            currentHash = OmniSourceGuard.ComputeHash(currentDirectory, diagnostic.SourcePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          JsonException or ArgumentException or NotSupportedException)
        {
            return new { available = false, message = "The current export record cannot be read. Restore it and rebuild before comparing source records." };
        }
        if (!currentHash.Equals(diagnostic.ActualSourceHash, StringComparison.OrdinalIgnoreCase))
            return new { available = false, message = "The current export changed after this failed run. Rebuild before comparing source records." };

        var archiveRoot = Path.Combine(providerRoot, "archive");
        var cachedReview = OmniSourceGuard.ReviewedSourceArchiveDirectory(
            diagnostic.Provider, diagnostic.ExpectedSourceHash);
        IEnumerable<string> candidates = Directory.Exists(providerRoot)
            ? Directory.EnumerateDirectories(providerRoot)
                .Where(path => !Path.GetFileName(path).Equals("current", StringComparison.OrdinalIgnoreCase) &&
                               !Path.GetFileName(path).Equals("archive", StringComparison.OrdinalIgnoreCase))
                .Concat(Directory.Exists(archiveRoot) ? Directory.EnumerateDirectories(archiveRoot) : Enumerable.Empty<string>())
                .Prepend(cachedReview)
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
            : Enumerable.Empty<string>();
        foreach (var candidate in candidates)
        {
            try
            {
                if (!OmniSourceGuard.ComputeHash(candidate, diagnostic.SourcePath)
                        .Equals(diagnostic.ExpectedSourceHash, StringComparison.OrdinalIgnoreCase))
                    continue;

                var reviewed = ReadGuardedJson(candidate, diagnostic.SourcePath);
                var current = ReadGuardedJson(currentDirectory, diagnostic.SourcePath);
                var changes = new List<(string Path, string Reviewed, string Current)>();
                CompareJson(reviewed, current, "$", changes);
                return new
                {
                    available = true,
                    message = "Every changed JSON field is shown below. This comparison does not approve or update the rule.",
                    reviewedDirectory = candidate,
                    reviewedHash = diagnostic.ExpectedSourceHash,
                    currentHash,
                    changes = changes.Select(change => new
                    {
                        path = change.Path,
                        reviewed = change.Reviewed,
                        current = change.Current
                    }).ToArray()
                };
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              JsonException or ArgumentException or NotSupportedException)
            {
                // One damaged archive must not prevent inspection of another exact-hash export.
            }
        }
        return new
        {
            available = false,
            message = "No sibling or archived provider export contains the reviewed record hash. Keep the reviewed export beside 'current' to compare this rule; a hash alone cannot reconstruct its old source."
        };
    }

    private static JsonElement ReadGuardedJson(string directory, string sourcePath)
    {
        var parts = sourcePath.Split('#', 2);
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, parts[0].Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A reviewed source path escaped its export directory.");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
            MaxDepth = 256
        });
        if (parts.Length == 1) return document.RootElement.Clone();
        if (document.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var item in document.RootElement.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("name", out var name) &&
                    name.GetString()?.Equals(parts[1], StringComparison.OrdinalIgnoreCase) == true)
                    return item.Clone();
        throw new InvalidDataException($"Reviewed source fragment '{sourcePath}' was not found.");
    }

    private static void CompareJson(JsonElement reviewed, JsonElement current, string path,
        List<(string Path, string Reviewed, string Current)> changes)
    {
        if (reviewed.ValueKind == JsonValueKind.Object && current.ValueKind == JsonValueKind.Object)
        {
            var names = reviewed.EnumerateObject().Select(property => property.Name)
                .Concat(current.EnumerateObject().Select(property => property.Name))
                .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal);
            foreach (var name in names)
            {
                reviewed.TryGetProperty(name, out var before);
                current.TryGetProperty(name, out var after);
                CompareJson(before, after, $"{path}.{name}", changes);
            }
            return;
        }
        if (reviewed.ValueKind == JsonValueKind.Array && current.ValueKind == JsonValueKind.Array)
        {
            for (var index = 0; index < Math.Max(reviewed.GetArrayLength(), current.GetArrayLength()); index++)
            {
                var before = index < reviewed.GetArrayLength() ? reviewed[index] : default;
                var after = index < current.GetArrayLength() ? current[index] : default;
                CompareJson(before, after, $"{path}[{index}]", changes);
            }
            return;
        }
        var oldValue = reviewed.ValueKind == JsonValueKind.Undefined ? "<missing>" : reviewed.GetRawText();
        var newValue = current.ValueKind == JsonValueKind.Undefined ? "<missing>" : current.GetRawText();
        if (!oldValue.Equals(newValue, StringComparison.Ordinal))
            changes.Add((path, oldValue, newValue));
    }

    private WorkspaceSettings CreateSettings(WorkspaceRequest workspace)
    {
        var resolved = ResolveWorkspaceDestination(workspace);
        return new WorkspaceSettings
        {
            WorkspaceMode = resolved.Mode,
            MidsProjectPath = resolved.Project?.ProjectPath ?? string.Empty,
            MidsExecutablePath = resolved.MidsExecutablePath,
            SourceRoot = Path.GetFullPath(workspace.SourceRoot),
            OutputDirectory = resolved.OutputDirectory,
            RulesDirectory = Path.GetFullPath(workspace.RulesDirectory),
            CatalogDirectory = Path.GetFullPath(workspace.CatalogDirectory),
            MetadataDirectory = Path.GetFullPath(workspace.MetadataDirectory),
            LocalMidsApplicationFolder = Path.GetDirectoryName(resolved.MidsExecutablePath) ?? string.Empty,
            ConfigurationOrigin = resolved.Mode == BuilderWorkspaceMode.Ide
                ? "Auto-detected"
                : "Standalone"
        };
    }

    private static BuilderWorkspaceResolution ResolveWorkspaceDestination(WorkspaceRequest workspace)
    {
        if (workspace.WorkspaceMode == BuilderWorkspaceMode.Ide)
        {
            var development = DevelopmentWorkspaceSettings.TryLoad()
                              ?? throw new InvalidOperationException(
                                  "The IDE workspace descriptor is unavailable. Rebuild DatabaseBuilder from Visual Studio.");
            return BuilderWorkspaceResolver.ResolveIde(development);
        }

        var resolution = BuilderWorkspaceResolver.ResolveStandalone(workspace.MidsExecutablePath);
        if (string.IsNullOrWhiteSpace(resolution.MidsExecutablePath))
            throw new InvalidOperationException("Choose the exact MidsReborn.exe for this standalone workspace.");
        return resolution;
    }

    private static void ApplyResolvedWorkspace(WorkspaceRequest request, WorkspaceSettings settings)
    {
        request.WorkspaceMode = settings.WorkspaceMode;
        request.MidsProjectPath = settings.MidsProjectPath;
        request.MidsExecutablePath = settings.MidsExecutablePath;
        request.OutputDirectory = settings.OutputDirectory;
    }

    private static WorkspaceRequest CreateProviderRebuild(WorkspaceSettings settings, ProviderId provider, string parentSessionId, string trigger) => new()
    {
        WorkspaceMode = settings.WorkspaceMode,
        MidsProjectPath = settings.MidsProjectPath,
        MidsExecutablePath = settings.MidsExecutablePath,
        SessionId = Guid.NewGuid().ToString("N"),
        ParentSessionId = parentSessionId,
        Trigger = trigger,
        SourceRoot = settings.SourceRoot,
        OutputDirectory = settings.OutputDirectory,
        RulesDirectory = settings.RulesDirectory,
        CatalogDirectory = settings.CatalogDirectory,
        MetadataDirectory = settings.MetadataDirectory,
        ConfigurationOrigin = settings.ConfigurationOrigin,
        Providers = [provider]
    };

    private WorkspaceValidationResult ValidateWorkspaceSettings(WorkspaceSettings settings, IEnumerable<ProviderId> providers) =>
        ValidateWorkspaceSettings(new WorkspaceRequest
        {
            WorkspaceMode = settings.WorkspaceMode,
            MidsProjectPath = settings.MidsProjectPath,
            MidsExecutablePath = settings.MidsExecutablePath,
            SourceRoot = settings.SourceRoot,
            OutputDirectory = settings.OutputDirectory,
            RulesDirectory = settings.RulesDirectory,
            CatalogDirectory = settings.CatalogDirectory,
            MetadataDirectory = settings.MetadataDirectory,
            ConfigurationOrigin = settings.ConfigurationOrigin,
            Providers = providers.ToList()
        }, providers);

    private WorkspaceValidationResult ValidateWorkspaceSettings(WorkspaceRequest workspace, IEnumerable<ProviderId> providers)
    {
        var result = new WorkspaceValidationResult();
        var providerList = providers.Where(provider => provider != ProviderId.Unknown).Distinct().ToArray();
        if (providerList.Length == 0) providerList = [ProviderId.Homecoming, ProviderId.Rebirth, ProviderId.Thunderspy];

        try
        {
            var sourceRoot = Path.GetFullPath(workspace.SourceRoot);
            var missing = providerList.Where(provider =>
            {
                var folder = provider == ProviderId.Thunderspy ? "ThunderSpy" : provider.ToString();
                return !Directory.Exists(Path.Combine(sourceRoot, folder, "current")) && !Directory.Exists(Path.Combine(sourceRoot, provider.ToString(), "current"));
            }).ToArray();
            SetValidation(result, "sourceRoot", missing.Length == 0 ? "Ready" : "Invalid",
                missing.Length == 0 ? "Selected provider export folders were found." : $"Missing current export folder for: {string.Join(", ", missing)}.", missing.Length > 0);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            SetValidation(result, "sourceRoot", "Invalid", ex.Message, true);
        }

        try
        {
            var resolved = ResolveWorkspaceDestination(workspace);
            var output = resolved.OutputDirectory;
            var existed = Directory.Exists(output);
            Directory.CreateDirectory(output);
            var probe = Path.Combine(output, $".mrb-builder-write-test-{Guid.NewGuid():N}.tmp");
            try
            {
                using (File.Create(probe)) { }
            }
            finally
            {
                if (File.Exists(probe)) File.Delete(probe);
            }
            SetValidation(result, "outputDirectory", existed ? "Ready" : "Warning",
                existed
                    ? $"Provider bundles will be written under '{output}'."
                    : $"The writable Builder output folder '{output}' was created for provider bundles.", false);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            SetValidation(result, "outputDirectory", "Invalid", ex.Message, true);
        }

        try
        {
            if (string.IsNullOrWhiteSpace(workspace.RulesDirectory)) throw new ArgumentException("Choose the planner rules folder.");
            var rules = Path.GetFullPath(workspace.RulesDirectory);
            var expected = new[] { "shared.yaml" }.Concat(providerList.Select(provider => $"{provider.ToString().ToLowerInvariant()}.yaml"));
            var missingRules = expected.Where(file => !File.Exists(Path.Combine(rules, file))).ToArray();
            SetValidation(result, "rulesDirectory", missingRules.Length == 0 ? "Ready" : "Invalid",
                missingRules.Length == 0 ? "Shared and selected provider rule files were found." : $"Missing rule files: {string.Join(", ", missingRules)}.", missingRules.Length > 0);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            SetValidation(result, "rulesDirectory", "Invalid", ex.Message, true);
        }

        try
        {
            if (string.IsNullOrWhiteSpace(workspace.CatalogDirectory)) throw new ArgumentException("Choose the provider catalog folder.");
            var catalogs = Path.GetFullPath(workspace.CatalogDirectory);
            WorkspaceSettings.EnsureDurableCatalogDirectory(catalogs);
            var expected = providerList.Select(provider => $"{provider.ToString().ToLowerInvariant()}.yaml");
            var missingCatalogs = expected.Where(file => !File.Exists(Path.Combine(catalogs, file))).ToArray();
            if (missingCatalogs.Length > 0)
            {
                SetValidation(result, "catalogDirectory", "Invalid", $"Missing provider catalog files: {string.Join(", ", missingCatalogs)}.", true);
            }
            else
            {
                foreach (var provider in providerList) _ = ProviderCatalog.Load(catalogs, provider);
                SetValidation(result, "catalogDirectory", "Ready", "Selected provider planner catalogs are present and valid.", false);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException or PathTooLongException)
        {
            SetValidation(result, "catalogDirectory", "Invalid", ex.Message, true);
        }

        var localMids = _localInstaller.ValidateExecutable(workspace.MidsExecutablePath);
        result.Fields["midsExecutablePath"] = CreateMidsExecutableValidation(
            localMids,
            workspace.MidsExecutablePath);

        try
        {
            if (string.IsNullOrWhiteSpace(workspace.MetadataDirectory))
                throw new InvalidDataException("Choose the provider database metadata folder.");
            foreach (var provider in providerList)
            {
                try
                {
                    _ = ProviderDatabaseMetadataStore.Load(workspace.MetadataDirectory, provider);
                }
                catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException or PathTooLongException)
                {
                    throw new InvalidDataException($"{provider}: {ex.Message}", ex);
                }
            }
            SetValidation(result, "metadataDirectory", "Ready",
                "Selected providers have complete Issue, Page/Volume, database version, and database date metadata.", false);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            SetValidation(result, "metadataDirectory", "Invalid", ex.Message, true);
        }
        result.IsValid = result.Fields.Values.All(field => !field.Blocking);
        return result;
    }

    private static void SetValidation(WorkspaceValidationResult result, string field, string status, string message, bool blocking) =>
        result.Fields[field] = new WorkspaceFieldValidation { Status = status, Message = message, Blocking = blocking };

    internal static WorkspaceFieldValidation CreateMidsExecutableValidation(
        LocalMidsValidation validation,
        string executablePath) => new()
    {
        Status = validation.Valid ? "Ready" : "Invalid",
        Message = validation.Valid
            ? validation.Message
            : string.IsNullOrWhiteSpace(executablePath)
                ? "Choose MidsReborn.exe to launch a database or perform strict release runtime verification."
                : validation.Message,
        Blocking = false
    };

    private ProviderDatabaseIdentityState GetProviderDatabaseIdentity(ProviderId provider, string? requestedDirectory)
    {
        var metadataDirectory = ResolveMetadataDirectory(requestedDirectory);
        var draft = ProviderDatabaseMetadataStore.ReadForEditing(metadataDirectory, provider);
        var today = DateOnly.FromDateTime(DateTime.Now);
        Version? current = null;
        if (!string.IsNullOrWhiteSpace(draft.DatabaseVersion)) Version.TryParse(draft.DatabaseVersion, out current);
        Version? proposed = null;
        var complete = false;
        var message = "Ready.";
        try
        {
            proposed = ProviderDatabaseVersioner.GetNextVersion(current, today);
        }
        catch (InvalidOperationException exception)
        {
            message = exception.Message;
        }
        try
        {
            _ = ProviderDatabaseMetadataStore.Load(metadataDirectory, provider);
            complete = proposed is not null;
        }
        catch (InvalidDataException exception)
        {
            message = exception.Message;
        }

        return new ProviderDatabaseIdentityState
        {
            Provider = provider,
            Issue = draft.Issue,
            ContentUnit = draft.ContentUnit,
            ContentUnitNumber = draft.ContentUnitNumber,
            DatabaseVersion = draft.DatabaseVersion,
            DatabaseDate = draft.DatabaseDate,
            ProposedVersion = proposed?.ToString() ?? string.Empty,
            ProposedDate = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            IsComplete = complete,
            ValidationMessage = message
        };
    }

    private string ResolveMetadataDirectory(string? requestedDirectory) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(requestedDirectory)
            ? _settings.MetadataDirectory
            : requestedDirectory);

    private string? BrowseWorkspacePath(BrowsePathRequest request)
    {
        var owner = _webView.FindForm();
        return request.Field switch
        {
            "sourceRoot" => BrowseForDirectory(
                owner,
                "Select the Omni export root (the folder containing each provider folder)",
                request.CurrentPath),
            "rulesDirectory" => BrowseForDirectory(
                owner,
                "Select the folder containing shared and provider planner-rule YAML files",
                request.CurrentPath),
            "catalogDirectory" => BrowseForDirectory(
                owner,
                "Select the folder containing the provider planner-catalog YAML files",
                request.CurrentPath),
            "metadataDirectory" => BrowseForDirectory(
                owner,
                "Select the folder containing provider database identity YAML files",
                request.CurrentPath),
            "midsExecutablePath" => BrowseForMidsExecutable(owner, request.CurrentPath),
            _ => throw new ArgumentException($"Unknown workspace path field '{request.Field}'.")
        };
    }

    internal static async Task<T> RunDeferredModalActionAsync<T>(
        Func<T> action,
        CancellationToken cancellationToken,
        Control? owner = null)
    {
        // WebView2 can fail inside EmbeddedBrowserWebView.dll when a native modal
        // shell dialog is opened synchronously from WebMessageReceived. Yielding
        // returns control to WebView2 before FolderBrowserDialog starts its nested
        // message loop, while retaining the WinForms UI synchronization context.
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        if (owner is not null)
        {
            if (owner.IsDisposed || !owner.IsHandleCreated)
                throw new OperationCanceledException("The dialog owner is no longer available.", cancellationToken);
            if (owner.InvokeRequired)
            {
                var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
                owner.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        completion.TrySetResult(action());
                    }
                    catch (OperationCanceledException) { completion.TrySetCanceled(cancellationToken); }
                    catch (Exception exception) { completion.TrySetException(exception); }
                }));
                return await completion.Task.ConfigureAwait(false);
            }
        }
        return action();
    }

    private static string? BrowseForDirectory(IWin32Window? owner, string description, string currentPath)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = description,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            InitialDirectory = FindExistingDirectory(currentPath)
        };
        return dialog.ShowDialog(owner) == DialogResult.OK
            ? Path.GetFullPath(dialog.SelectedPath)
            : null;
    }

    private static string? BrowseForMidsExecutable(IWin32Window? owner, string currentPath)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select MidsReborn.exe",
            Filter = "Mids Reborn (MidsReborn.exe)|MidsReborn.exe",
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false,
            InitialDirectory = FindExistingDirectory(currentPath)
        };
        return dialog.ShowDialog(owner) == DialogResult.OK
            ? BuilderWorkspaceResolver.RequireExecutable(dialog.FileName)
            : null;
    }

    private static string RequireMidsApplicationDirectory(string selectedPath)
    {
        var fullPath = Path.GetFullPath(selectedPath);
        if (!File.Exists(Path.Combine(fullPath, "MidsReborn.exe")))
            throw new InvalidDataException(
                "The selected folder does not contain MidsReborn.exe. Choose the target-framework folder beneath MidsReborn\\bin\\x64.");
        return fullPath;
    }

    private static string FindExistingDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        try
        {
            var candidate = Environment.ExpandEnvironmentVariables(path.Trim());
            if (File.Exists(candidate))
            {
                candidate = Path.GetDirectoryName(Path.GetFullPath(candidate)) ?? string.Empty;
            }
            else
            {
                candidate = Path.GetFullPath(candidate);
            }

            while (!string.IsNullOrWhiteSpace(candidate) && !Directory.Exists(candidate))
            {
                var parent = Path.GetDirectoryName(candidate);
                if (string.IsNullOrWhiteSpace(parent) || parent.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                candidate = parent;
            }

            return Directory.Exists(candidate)
                ? candidate
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }
    }

    private sealed class PathRequest
    {
        public string Path { get; set; } = string.Empty;
    }

    private sealed class CompareRequest
    {
        public string OldPath { get; set; } = string.Empty;
        public string NewPath { get; set; } = string.Empty;
    }

    private sealed class DraftRequest
    {
        public string DraftId { get; set; } = string.Empty;
    }
}
