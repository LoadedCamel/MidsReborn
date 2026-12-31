import { useEffect, useRef, useState } from "react";
import { dashboardClient } from "../DashboardClient";
import { operationIsBusy, type DashboardOperationState, type PackageInspection, type ProviderDatabaseIdentityState, type ProviderId, type ProviderPackageSigningState, type ProviderRunSummary, type ReleaseRequirement, type WorkspaceSettings, type WorkspaceValidation } from "../protocol";
import { EmptyState } from "./DiagnosticsView";
import { StatusBadge, ViewHeading } from "./OverviewView";

export function PackageView({ providerScope, runs, running, validation, workspace, buildProviders, latestRunIds, signingState, activeOperation, onScope, onNavigate, onBuildProvider, onCreateRelease }: {
  providerScope: ProviderId | "All";
  runs: ProviderRunSummary[];
  running: boolean;
  validation: WorkspaceValidation;
  workspace: WorkspaceSettings;
  buildProviders: ProviderId[];
  latestRunIds: string[];
  signingState?: ProviderPackageSigningState;
  activeOperation?: DashboardOperationState | null;
  onScope: (provider: ProviderId) => void;
  onNavigate: (view: "diagnostics" | "changes" | "rules" | "catalog-coverage" | "package" | "translations") => void;
  onBuildProvider: (provider: ProviderId) => void;
  onCreateRelease: () => void;
}) {
  const provider: ProviderId = providerScope === "All" ? runs[0]?.provider ?? "Homecoming" : providerScope;
  const run = runs.find(item => item.provider === provider);
  const [inspection, setInspection] = useState<PackageInspection | null>(null);
  const [unavailable, setUnavailable] = useState("");
  const [inspectionProblem, setInspectionProblem] = useState("");
  const [inspectionPending, setInspectionPending] = useState(false);
  const [launchMessage, setLaunchMessage] = useState("");
  const [runtimeMessage, setRuntimeMessage] = useState("");
  const [identity, setIdentity] = useState<ProviderDatabaseIdentityState | null>(null);
  const [identityDraft, setIdentityDraft] = useState<{ issue: number; contentUnit?: "Page" | "Volume"; contentUnitNumber: number }>({ issue: 0, contentUnitNumber: 0 });
  const [identitySaving, setIdentitySaving] = useState(false);
  const request = useRef("");
  const lastInspectionKey = useRef("");
  const inspectionRequestKey = useRef("");
  const displayedInspectionKey = useRef("");
  const launchRequest = useRef("");
  const runtimeRequest = useRef("");
  const identityRequest = useRef("");
  const workspaceRef = useRef(workspace);
  const buildProvidersRef = useRef(buildProviders);
  workspaceRef.current = workspace;
  buildProvidersRef.current = buildProviders;

  const output = run?.databaseOutput ?? (run?.package ? {
    operation: "Updated" as const, path: run.package.path, sha256: run.package.sha256, size: run.package.length,
    provider, packageVersion: run.package.packageVersion,
    issue: identity?.issue ?? 0, contentUnit: identity?.contentUnit ?? "Page", contentUnitNumber: identity?.contentUnitNumber ?? 0,
    databaseDate: identity?.databaseDate ?? "", sourceRevision: run.package.sourceRevision,
    records: 0, projections: 0, added: run.differenceCounts.Added ?? 0,
    changed: run.differenceCounts.Changed ?? 0, removed: run.differenceCounts.Removed ?? 0,
    developmentValidationPassed: run.succeeded
  } : undefined);
  const maintainerReleaseRequirements = (run?.releaseRequirements ?? []).filter(isMaintainerReleaseRequirement);
  const ciPublicationSteps = (run?.releaseRequirements ?? []).filter(isCiPublicationStep);
  const inspectionPath = output?.path || signingState?.canonicalPath;
  const inspectionKey = JSON.stringify([provider, run?.runId, inspectionPath, output?.sha256,
    Boolean(signingState?.isRelease), identity?.databaseVersion, identity?.databaseDate, identity?.issue,
    identity?.contentUnit, identity?.contentUnitNumber]);
  displayedInspectionKey.current = inspectionKey;
  // Operations are global, including an inspection whose provider is not known yet.
  const hostBusy = running || operationIsBusy(activeOperation);
  const maintenanceBusy = hostBusy || inspectionPending;

  useEffect(() => dashboardClient.subscribe(envelope => {
    if (request.current && envelope.requestId === request.current) {
      if (["packageInspected", "packageUnavailable", "packageNeedsRebuild", "commandError"].includes(envelope.type)) {
        request.current = "";
        setInspectionPending(false);
      }
      // Finish the outstanding request, but never show its result on a different output.
      if (inspectionRequestKey.current !== displayedInspectionKey.current) return;
      if (envelope.type === "packageInspected") setInspection(envelope.payload as PackageInspection);
      if (envelope.type === "packageUnavailable") setUnavailable((envelope.payload as { message: string }).message);
      if (envelope.type === "packageNeedsRebuild") {
        setInspectionProblem((envelope.payload as { message: string }).message);
        setInspection(null);
      }
      if (envelope.type === "commandError")
        setInspectionProblem((envelope.payload as { userMessage?: string }).userMessage || "The structural check failed. Recheck when the Builder is idle.");
    }
    if (envelope.requestId === launchRequest.current) {
      if (envelope.type === "localMidsLaunched") {
        const result = envelope.payload as { message: string };
        setLaunchMessage(result.message);
      }
      if (envelope.type === "commandError") {
        const error = envelope.payload as { userMessage?: string };
        setLaunchMessage(error.userMessage || "Mids could not be launched with the current database.");
      }
    }
    if (envelope.requestId === runtimeRequest.current) {
      if (envelope.type === "databaseRuntimeValidated") {
        setRuntimeMessage((envelope.payload as { message: string }).message);
      }
      if (envelope.type === "commandError") {
        const error = envelope.payload as { userMessage?: string };
        setRuntimeMessage(error.userMessage || "The Mids runtime validation failed.");
      }
    }
    if (envelope.requestId === identityRequest.current) {
      if (envelope.type === "providerDatabaseIdentity") {
        const value = envelope.payload as ProviderDatabaseIdentityState;
        setIdentity(value);
        setIdentityDraft({ issue: value.issue, contentUnit: value.contentUnit, contentUnitNumber: value.contentUnitNumber });
        setIdentitySaving(false);
        dashboardClient.send("validateWorkspace", { ...workspaceRef.current, providers: buildProvidersRef.current });
      }
      if (envelope.type === "commandError") setIdentitySaving(false);
    }
  }), []);

  useEffect(() => {
    setIdentity(null);
    identityRequest.current = dashboardClient.send("queryProviderDatabaseIdentity", { provider, metadataDirectory: workspace.metadataDirectory });
  }, [provider, workspace.metadataDirectory]);

  function inspect() {
    // The ref closes the double-click window before React/host busy updates arrive.
    if (!inspectionPath || hostBusy || request.current) return;
    lastInspectionKey.current = inspectionKey;
    inspectionRequestKey.current = inspectionKey;
    setInspection(null); setUnavailable(""); setInspectionProblem("");
    setInspectionPending(true);
    request.current = dashboardClient.send("inspectPackage", { path: inspectionPath });
  }

  const outputSucceeded = output?.operation === "Created" || output?.operation === "Updated" || output?.operation === "Unchanged";
  const outputIdentityIsCurrent = Boolean(identity?.isComplete && output &&
    output.packageVersion === identity.databaseVersion &&
    output.databaseDate === identity.databaseDate &&
    output.issue === identity.issue &&
    output.contentUnit === identity.contentUnit &&
    output.contentUnitNumber === identity.contentUnitNumber);
  const outputNeedsRebuild = Boolean(outputSucceeded && identity?.isComplete && !outputIdentityIsCurrent);
  const providerBuildInputsReady = Boolean(identity?.isComplete && Object.entries(validation.fields)
    .every(([field, value]) => field === "metadataDirectory" || !value?.blocking));

  useEffect(() => {
    setInspection(null); setInspectionProblem(""); setUnavailable("");
  }, [inspectionKey]);

  useEffect(() => {
    // A cancellation has no package response. Release the local pending latch on
    // the matching terminal operation, without automatically retrying failed work.
    if (!request.current || activeOperation?.requestId !== request.current || operationIsBusy(activeOperation)) return;
    request.current = "";
    setInspectionPending(false);
    if (inspectionRequestKey.current === displayedInspectionKey.current && activeOperation.status !== "Succeeded")
      setInspectionProblem(activeOperation.detail);
  }, [activeOperation]);

  useEffect(() => {
    if (!identity || !output?.path || outputNeedsRebuild || hostBusy || inspectionPending || lastInspectionKey.current === inspectionKey) return;
    inspect();
  }, [inspectionKey, outputNeedsRebuild, hostBusy, inspectionPending]);

  const localMidsReady = validation.fields.midsExecutablePath?.status === "Ready";
  const operationForProvider = activeOperation &&
    (activeOperation.currentProvider === provider || activeOperation.providers.includes(provider))
    ? activeOperation
    : null;
  const operationBusy = operationIsBusy(operationForProvider);
  const launching = operationBusy && operationForProvider?.kind === "Launch";
  const runtimeValidating = operationBusy && operationForProvider?.kind === "RuntimeVerification";
  const inspecting = inspectionPending || operationBusy && operationForProvider?.kind === "StructuralCheck";
  const currentRunCanTest = Boolean(run?.package && latestRunIds.includes(run.runId) && outputIdentityIsCurrent);
  const canonicalCanTest = signingState ? signingState.canTest : currentRunCanTest;
  const canLaunch = Boolean(canonicalCanTest && localMidsReady && !maintenanceBusy);
  const canValidateRuntime = Boolean(canonicalCanTest && localMidsReady && !maintenanceBusy);

  function launchMids() {
    if (!canLaunch || request.current) return;
    setLaunchMessage("");
    launchRequest.current = dashboardClient.send("launchCurrentDatabase", { runId: signingState ? "" : run?.runId ?? "", provider });
  }
  function validateRuntime() {
    if (!canValidateRuntime || request.current) return;
    setRuntimeMessage("");
    runtimeRequest.current = dashboardClient.send("verifyCurrentDatabase", { runId: signingState ? "" : run?.runId ?? "", provider });
  }

  function saveIdentity() {
    if (!identityDraft.contentUnit) return;
    setIdentitySaving(true);
    identityRequest.current = dashboardClient.send("saveProviderContentIdentity", { provider, metadataDirectory: workspace.metadataDirectory, ...identityDraft });
  }

  function prepareVersion() {
    if (!identity || !window.confirm(`Prepare ${identity.proposedVersion} dated ${identity.proposedDate} for ${provider}?\n\nOrdinary rebuilds will continue to use this version and date.`)) return;
    setIdentitySaving(true);
    identityRequest.current = dashboardClient.send("prepareProviderDatabaseVersion", { provider, metadataDirectory: workspace.metadataDirectory, expectedVersion: identity.proposedVersion, expectedDate: identity.proposedDate });
  }

  const validIdentityDraft = identityDraft.issue >= 1 && Boolean(identityDraft.contentUnit) && identityDraft.contentUnitNumber >= 1;
  const identityDirty = Boolean(identity) && (identity!.issue !== identityDraft.issue || identity!.contentUnit !== identityDraft.contentUnit || identity!.contentUnitNumber !== identityDraft.contentUnitNumber);

  return <section className="view"><ViewHeading eyebrow="Canonical provider bundle" title="Database Output" description="Inspect, verify, or launch the exact provider package stored beneath the owning Mids Databases directory. No testing copy is created." actions={<label className="inline-select">Provider<select value={provider} onChange={event => onScope(event.target.value as ProviderId)}><option>Homecoming</option><option>Rebirth</option><option>Thunderspy</option></select></label>} />
    <section className="panel database-identity-panel">
      <div className="section-heading"><div><p className="eyebrow">Prepared identity for the next database build</p><h2>{provider}</h2></div>{identity && <StatusBadge value={identity.isComplete ? "ready" : "warning"} />}</div>
      {!identity ? <p>Reading provider identity…</p> : <>
        <div className="database-identity-fields">
          <label>Issue<input type="number" min="1" value={identityDraft.issue || ""} disabled={maintenanceBusy || identitySaving} onChange={event => setIdentityDraft({ ...identityDraft, issue: Number(event.target.value) })} /></label>
          <label>Content type<select value={identityDraft.contentUnit ?? ""} disabled={maintenanceBusy || identitySaving} onChange={event => setIdentityDraft({ ...identityDraft, contentUnit: event.target.value as "Page" | "Volume" })}><option value="" disabled>Choose Page or Volume</option><option value="Page">Page</option><option value="Volume">Volume</option></select></label>
          <label>{identityDraft.contentUnit ?? "Page / Volume"}<input type="number" min="1" value={identityDraft.contentUnitNumber || ""} disabled={maintenanceBusy || identitySaving} onChange={event => setIdentityDraft({ ...identityDraft, contentUnitNumber: Number(event.target.value) })} /></label>
          <Definition label="Database version" value={identity.databaseVersion || "Not initialized"} />
          <Definition label="Database date" value={identity.databaseDate || "Not initialized"} />
        </div>
        <p className={identity.isComplete ? "success-line" : "notice-banner"}>{identity.validationMessage}</p>
        <div className="database-actions"><button className="button secondary" disabled={!identityDirty || !validIdentityDraft || maintenanceBusy || identitySaving} onClick={saveIdentity}>Save Issue and {identityDraft.contentUnit ?? "Page/Volume"}</button><button className="button primary" disabled={identityDirty || !validIdentityDraft || maintenanceBusy || identitySaving || outputNeedsRebuild} title={outputNeedsRebuild ? "Build the already-prepared database version before preparing another one." : identityDirty ? "Save the provider content identity first." : `Prepare ${identity.proposedVersion} dated ${identity.proposedDate}.`} onClick={prepareVersion}>{identity.databaseVersion ? "Prepare next release version" : "Initialize database version"}</button></div>
      </>}
    </section>
    {!run || !output ? signingState?.canTest
      ? <section className="panel package-hero database-result"><div className="section-heading"><div><p className="eyebrow">{provider}</p><h2>{signingState.isRelease ? "Official release database" : "Development database"}</h2></div><StatusBadge value={signingState.status === "Ready" ? "ready" : "warning"} /></div>
          <p className="database-result-summary">The canonical package is available independently of dashboard build history.</p>
          <p className={signingState.status === "Stale" ? "notice-banner" : "success-line"}>{signingState.message}</p>
          <div className="manifest-grid"><Definition label="Database version" value={signingState.packageVersion || "Not supplied"} /><Definition label="Size" value={formatBytes(signingState.packageSize)} /></div>
          <Definition label="Canonical path" value={signingState.canonicalPath} />
          <Definition label="Mids executable" value={workspace.midsExecutablePath || "Not configured"} />
          <div className="database-actions"><button className="button secondary" onClick={() => dashboardClient.send("openDatabaseOutputFolder", { runId: "", provider })}>Open folder</button><button className="button secondary" disabled={maintenanceBusy} onClick={inspect}>{inspecting ? "Checking structure…" : "Recheck structure"}</button><button className="button primary" disabled={!canValidateRuntime} onClick={validateRuntime}>{runtimeValidating ? "Verifying…" : "Verify Current Database"}</button><button className="button primary" disabled={!canLaunch} onClick={launchMids}>{launching ? "Starting Mids…" : "Launch Current Database in Mids"}</button></div>
          {operationForProvider && <DatabaseOperationSummary operation={operationForProvider} />}
          {inspectionProblem && <p className="notice-banner">{inspectionProblem}</p>}
          {launchMessage && <p className="notice-banner">{launchMessage}</p>}
          {runtimeMessage && <p className="notice-banner">{runtimeMessage}</p>}
        </section>
      : <EmptyState title="No database output is available" text="Build the selected provider to create its canonical database." />
      : unavailable && outputSucceeded ? <EmptyState title="Historical database unavailable" text={unavailable} />
      : <div className="package-layout database-output-layout">
        <section className="panel package-hero database-result"><div className="section-heading"><div><p className="eyebrow">{provider}</p><h2>{outputNeedsRebuild ? `The prepared ${provider} database has not been built yet` : databaseResultTitle(provider, output.operation)}</h2></div><StatusBadge value={outputNeedsRebuild ? "warning" : outputSucceeded && output.developmentValidationPassed ? run.package?.developmentPackage === false ? "ready" : "warning" : "error"} /></div>
          {outputSucceeded
            ? <p className="database-result-summary">{output.records.toLocaleString()} records · {output.added.toLocaleString()} added · {output.changed.toLocaleString()} changed · {output.removed.toLocaleString()} removed</p>
            : <p className="database-result-summary">The preceding database file was preserved and was not replaced by this attempt.</p>}
          {outputNeedsRebuild
            ? <div className="notice-banner"><strong>The displayed file is an earlier database output.</strong><p>Its identity is {formatOutputIdentity(output)}. The next single build will create {formatPreparedIdentity(identity!)}; no preliminary build is required.</p><button className="button primary" disabled={maintenanceBusy || !providerBuildInputsReady} title={!providerBuildInputsReady ? `Complete the required ${provider} inputs before building.` : `Build only the prepared ${provider} database.`} onClick={() => onBuildProvider(provider)}>{running ? "Build running…" : `Build prepared ${provider} database`}</button></div>
            : <p className={output.developmentValidationPassed ? "success-line" : "muted-copy"}>{run.package?.developmentPackage === false ? "Official release database" : output.developmentValidationPassed ? "Development database · structural validation passed" : output.operation === "Cancelled" ? "Build cancelled before publication" : "No new database was published"}</p>}
          {signingState && signingState.status !== "Ready" && <div className={signingState.status === "Stale" ? "notice-banner" : "notice-banner error"}><strong>{signingState.status === "Stale" ? "Canonical database is stale" : "Canonical database is not release-ready"}</strong><p>{signingState.message}</p></div>}
          <div className="manifest-grid"><Definition label="Database version" value={output.packageVersion} /><Definition label="Database date" value={output.databaseDate || "Not supplied"} /><Definition label="Provider content" value={`Issue ${output.issue}, ${output.contentUnit} ${output.contentUnitNumber}`} /><Definition label="Omni source revision" value={output.sourceRevision || "Not supplied"} /><Definition label="Index origin" value={inspection ? inspection.indexOrigin === "homecoming-3.8.0.0" ? "Homecoming 3.8 seed" : inspection.indexOrigin || "Pre-seed database" : "Checking…"} /><Definition label="Size" value={formatBytes(output.size)} /><Definition label="Planner placements" value={inspection ? `${inspection.projections.toLocaleString()} total · ${inspection.selectableProjections.toLocaleString()} selectable` : `${output.projections.toLocaleString()} total`} /></div>
          <p className="muted-copy">A planner placement tells Mids where one canonical power appears. It is not another copy of that power.</p>
          <Definition label="Output path" value={output.path} />
          <Definition label="Mids executable" value={workspace.midsExecutablePath || "Not configured"} />
          <div className="database-actions"><button className="button secondary" onClick={() => dashboardClient.send("openDatabaseOutputFolder", { runId: "", provider })}>Open folder</button><button className="button secondary" disabled={maintenanceBusy} title="Re-read the canonical archive and validate its schema, hashes, references, and required sections." onClick={inspect}>{inspecting ? "Checking structure…" : "Recheck structure"}</button><button className="button primary" disabled={!canValidateRuntime} title={!localMidsReady ? "Choose the exact MidsReborn.exe in Workspace Settings." : "Strictly compile the exact current canonical package with the selected Mids runtime."} onClick={validateRuntime}>{runtimeValidating ? "Verifying…" : "Verify Current Database"}</button><button className="button primary" disabled={!canLaunch} title={!localMidsReady ? "Choose the exact MidsReborn.exe in Workspace Settings." : "Start Mids with --database pointing directly at this canonical provider package."} onClick={launchMids}>{launching ? "Starting Mids…" : "Launch Current Database in Mids"}</button></div>
          {operationForProvider && <DatabaseOperationSummary operation={operationForProvider} />}
          {inspectionProblem && <p className="notice-banner">{inspectionProblem}</p>}
          {launchMessage && <p className="notice-banner">{launchMessage}</p>}
          {runtimeMessage && <p className="notice-banner">{runtimeMessage}</p>}
        </section>

        <section className="panel release-requirements"><div className="section-heading"><div><p className="eyebrow">Publication</p><h2>Release requirements remaining: {maintainerReleaseRequirements.length}</h2></div></div>
          {maintainerReleaseRequirements.length ? maintainerReleaseRequirements.map(requirement => <article key={requirement.id}><div><strong>{requirement.title}</strong><p>{requirement.explanation}</p></div>{requirement.id === "runtime-verification"
            ? <button className="button secondary" disabled={!canValidateRuntime} title={!localMidsReady ? "Choose the exact MidsReborn.exe in Workspace Settings." : "Compile this canonical database with the configured Mids runtime."} onClick={validateRuntime}>{runtimeValidating ? "Validating…" : "Verify Current Database"}</button>
            : requirement.id === "release-promotion"
              ? <button className="button secondary" disabled={maintenanceBusy} onClick={onCreateRelease}>{requirement.resolutionLabel}</button>
            : <button className="button secondary" onClick={() => onNavigate(routeToView(requirement.resolutionRoute))}>{requirement.resolutionLabel}</button>}</article>) : <p className="success-line">All maintainer release requirements are satisfied.</p>}
          {ciPublicationSteps.length > 0 && <div className="ci-publication-steps"><h3>Automatic CI publication step</h3>{ciPublicationSteps.map(requirement => <article key={requirement.id}><div><strong>{requirement.title}</strong><p>{requirement.explanation}</p></div><span className="decision-badge">Automatic in CI</span></article>)}</div>}
          <p className="muted-copy">These requirements affect release preparation and publication. Development databases can still be loaded for testing.</p>
        </section>

        <details className="panel advanced-package-details"><summary>Advanced technical details</summary>
          {!inspection ? <p>{outputSucceeded ? "Reading and validating the Protocol Buffer package…" : "Inspect the preserved output to view its advanced technical details."}</p> : <div className="advanced-package-grid">
            <section><h3>Manifest and archive</h3><Definition label="Schema" value={inspection.manifest.schemaVersion.toString()} /><Definition label="Minimum Mids" value={inspection.manifest.minimumApplicationVersion} /><Definition label="Database type" value={inspection.manifest.developmentPackage ? "Development database" : "Release database"} /><Definition label="SHA-256" value={inspection.sha256} /></section>
            <section><h3>Static planner profile</h3><Definition label="Profile" value={inspection.staticPlannerProfile.profileId} /><Definition label="Enemy range" value={`${signed(inspection.staticPlannerProfile.minimumEnemyRelativeLevel)} through ${signed(inspection.staticPlannerProfile.maximumEnemyRelativeLevel)}`} /><div className="record-count-grid">{inspection.staticPlannerProfile.relativeLevelToHitCurve.map(point => <div key={point.relativeLevel}><span>{signed(point.relativeLevel)}</span><strong>{(point.baseToHit * 100).toFixed(0)}%</strong></div>)}</div></section>
            <section><h3>Record inventory</h3><div className="record-count-grid">{Object.entries(inspection.recordCounts).sort((a,b) => b[1]-a[1]).map(([kind,count]) => <div key={kind}><span>{kind}</span><strong>{count.toLocaleString()}</strong></div>)}</div><div className="package-foot"><span>Aliases <strong>{inspection.aliases.toLocaleString()}</strong></span><span>Old-build translations <strong>{inspection.legacyMappings.toLocaleString()}</strong></span></div></section>
            <section><h3>Enhancement integrity</h3><p className="muted-copy">This is the typed enhancement catalog Mids loads directly. Boost and Set Bonus links are exact stable-key relationships.</p><div className="record-count-grid"><div><span>Enhancements</span><strong>{inspection.enhancementIntegrity.enhancements.toLocaleString()}</strong></div><div><span>Sets</span><strong>{inspection.enhancementIntegrity.sets.toLocaleString()}</strong></div><div><span>Set members</span><strong>{inspection.enhancementIntegrity.setMembers.toLocaleString()}</strong></div><div><span>Effects</span><strong>{inspection.enhancementIntegrity.effects.toLocaleString()}</strong></div><div><span>Unique</span><strong>{inspection.enhancementIntegrity.uniqueItems.toLocaleString()}</strong></div><div><span>Mutex restrictions</span><strong>{inspection.enhancementIntegrity.mutexRestrictions.toLocaleString()}</strong></div><div><span>Boost links</span><strong>{inspection.enhancementIntegrity.boostLinks.toLocaleString()}</strong></div><div><span>Set Bonus links</span><strong>{inspection.enhancementIntegrity.setBonusLinks.toLocaleString()}</strong></div><div><span>Unresolved</span><strong>{inspection.enhancementIntegrity.unresolvedRelationships.toLocaleString()}</strong></div></div></section>
            <section><h3>Planner placement breakdown</h3><p className="muted-copy">Selectable placements appear in a picker or powerset. Display/structural placements support form views and other non-pickable presentation without duplicating mechanics.</p><div className="record-count-grid">{Object.entries(inspection.projectionBreakdown).map(([surface,counts]) => <div key={surface}><span>{surface}</span><strong>{counts.total.toLocaleString()}</strong><small>{counts.selectable.toLocaleString()} selectable · {counts.displayOrStructural.toLocaleString()} display/structural</small></div>)}</div><div className="package-foot"><span>Powers shown in more than one place <strong>{inspection.multiPlacementPowers.toLocaleString()}</strong></span></div></section>
            {inspection.validationDiagnostics.length > 0 && <section className="validation-panel"><h3>Validation diagnostics</h3>{inspection.validationDiagnostics.map(item => <article key={`${item.code}:${item.message}`}><StatusBadge value={item.severity} /><strong>{item.code}</strong><p>{item.message}</p></article>)}</section>}
          </div>}
        </details>
      </div>}
  </section>;
}

function DatabaseOperationSummary({ operation }: { operation: DashboardOperationState }) {
  const determinate = operation.progressMode === "Determinate";
  return <div className={`database-operation-summary ${operation.status.toLowerCase()}`} role="status">
    <div><strong>{operation.stage}</strong><span>{operation.detail}</span></div>
    {operation.progressMode !== "None" && <div className={`progress ${determinate ? "determinate" : "indeterminate"}`} role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={determinate ? Math.round((operation.progress ?? 0) * 100) : undefined}><span style={determinate ? { width: `${Math.round((operation.progress ?? 0) * 100)}%` } : undefined} /></div>}
  </div>;
}

function isCiPublicationStep(requirement: ReleaseRequirement) {
  return requirement.owner === "CI";
}

function isMaintainerReleaseRequirement(requirement: ReleaseRequirement) {
  return requirement.blockingRelease && !isCiPublicationStep(requirement);
}

function routeToView(route: string): "diagnostics" | "changes" | "rules" | "catalog-coverage" | "package" | "translations" {
  if (route === "BuildTranslations") return "translations";
  if (route === "CatalogCoverage") return "catalog-coverage";
  if (route === "Rules") return "rules";
  if (route === "Changes") return "changes";
  if (route === "DatabaseOutput") return "package";
  return "diagnostics";
}
function databaseResultTitle(provider: string, value: string) {
  if (value === "Created") return `${provider} database created successfully`;
  if (value === "Updated") return `${provider} database updated successfully`;
  if (value === "Unchanged") return `${provider} database verified unchanged`;
  if (value === "Cancelled") return `${provider} database build cancelled`;
  return `${provider} database build failed`;
}
function Definition({ label, value }: { label: string; value: string }) { return <div className="definition"><span>{label}</span><p>{value}</p></div>; }
function formatBytes(value: number) { return value < 1024 * 1024 ? `${(value / 1024).toFixed(1)} KB` : `${(value / 1024 / 1024).toFixed(1)} MB`; }
function signed(value: number) { return value > 0 ? `+${value}` : value.toString(); }
function formatOutputIdentity(output: { packageVersion: string; databaseDate: string; issue: number; contentUnit: string; contentUnitNumber: number }) {
  return `${output.packageVersion || "no version"}, ${output.databaseDate || "no date"}, Issue ${output.issue}, ${output.contentUnit} ${output.contentUnitNumber}`;
}
function formatPreparedIdentity(identity: ProviderDatabaseIdentityState) {
  return `${identity.databaseVersion}, ${identity.databaseDate}, Issue ${identity.issue}, ${identity.contentUnit} ${identity.contentUnitNumber}`;
}
