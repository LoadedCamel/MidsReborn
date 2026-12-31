import { useEffect, useMemo, useState } from "react";
import { dashboardClient } from "../DashboardClient";
import { workspaceValidationReady, type DiagnosticSummary, type ProviderId, type ProviderRunSummary, type ReleaseReadinessGate, type RunSelection, type WorkspaceValidation } from "../protocol";
import type { LiveProviderState } from "../DashboardReducer";

export function OverviewView({ runs, selection, live, validation, running, onSeedHomecoming, onProvider, onDiagnostics, onReleaseRequirements }: {
  runs: ProviderRunSummary[];
  selection: RunSelection;
  live: Record<ProviderId, LiveProviderState>;
  validation: WorkspaceValidation;
  running: boolean;
  onSeedHomecoming: () => void;
  onProvider: (provider: ProviderId) => void;
  onDiagnostics: (severity: "Error" | "Warning" | "All") => void;
  onReleaseRequirements: () => void;
}) {
  const workspaceReady = workspaceValidationReady(validation);
  const [summary, setSummary] = useState<DiagnosticSummary>({ total: 0, matchingFilter: 0, blockers: 0, releaseGatesBlocked: 0, warnings: 0, information: 0, waived: 0, playableImpact: 0, new: 0, providersWithoutBaseline: 0 });
  useEffect(() => {
    if (!selection.runIds.length) return;
    const requestId = dashboardClient.send("queryDiagnosticSummary", { runIds: selection.runIds, severities: [], offset: 0, limit: 1 });
    return dashboardClient.subscribe(envelope => envelope.type === "diagnosticSummary" && envelope.requestId === requestId && setSummary(envelope.payload as DiagnosticSummary));
  }, [selection.runIds.join("|")]);

  const totals = useMemo(() => runs.reduce((value, run) => ({ retained: value.retained + run.counters.retained, pruned: value.pruned + run.counters.pruned }), { retained: 0, pruned: 0 }), [runs]);
  const providers: ProviderId[] = ["Homecoming", "Rebirth", "Thunderspy"];

  return <section className="view overview-view">
    <ViewHeading eyebrow="Database builds" title="Provider overview" description="The latest database output results, followed separately by work remaining before release." />

    <details className="panel compact-panel one-time-setup" aria-label="First Homecoming database build">
      <summary>One-time setup: start Homecoming with 3.8 indexes</summary>
      <p className="muted-copy">Use this for the first Homecoming database build or to replace a database made before the 3.8 seed. It preserves reviewed 3.8 power and enhancement indexes while current Omni supplies the game definitions. Later builds use the resulting database automatically.</p>
      <button className="button secondary" disabled={!workspaceReady || running} onClick={onSeedHomecoming}>Build Homecoming with 3.8 indexes</button>
    </details>

    <div className="work-queue">
      <QueueCard label="Build errors" value={summary.blockers} tone="error" onClick={() => onDiagnostics("Error")} />
      <QueueCard label="Release requirements remaining" value={summary.releaseRequirementsRemaining ?? summary.releaseGatesBlocked} tone="error" onClick={onReleaseRequirements} />
      <QueueCard label="Warnings" value={summary.warnings} tone="warning" onClick={() => onDiagnostics("Warning")} />
      <QueueCard label="New findings" value={summary.new} tone="blue" onClick={() => onDiagnostics("All")} />
      <QueueCard label="Playable impact" value={summary.playableImpact} tone="blue" onClick={() => onDiagnostics("All")} />
      <QueueCard label="Waived" value={summary.waived} tone="muted" onClick={() => onDiagnostics("All")} />
    </div>

    {summary.providersWithoutBaseline > 0 && <p className="notice-line">No previous successful baseline exists for {summary.providersWithoutBaseline} selected provider{summary.providersWithoutBaseline === 1 ? "" : "s"}; findings are not incorrectly marked new.</p>}

    <div className="provider-overview-grid">
      {providers.map(provider => {
        const run = runs.find(item => item.provider === provider);
        const active = live[provider];
        const readiness = run ? run.releaseReadiness ?? legacyReadiness(run) : undefined;
        return <button className={`provider-summary panel ${run?.succeeded ? "success" : run ? "failed" : "empty"}`} key={provider} onClick={() => onProvider(provider)}>
          <div className="card-heading"><div><span className="provider-dot" /><h2>{provider}</h2></div><StatusBadge value={active.status !== "idle" ? active.status : run?.cancelled ? "cancelled" : run?.succeeded ? "ready" : run ? "failed" : "not built"} /></div>
          {active.status === "running" || active.status === "queued" ? <>
            <p className="stage-label">{active.stage}</p>
            <p className="stage-detail">{active.detail}</p>
            <div className={`progress ${active.progressMode}`} role="progressbar" aria-label={`${provider} ${active.stage}`} aria-valuemin={0} aria-valuemax={100} aria-valuenow={active.progressMode === "determinate" ? Math.round(active.progress * 100) : undefined}><span style={active.progressMode === "determinate" ? { width: `${Math.round(active.progress * 100)}%` } : undefined} /></div>
          </> : run ? <>
            {run.databaseOutput && <p className="database-card-result">{databaseCardResult(run.databaseOutput.operation, run.databaseOutput.developmentValidationPassed)}</p>}
            <div className="provider-metrics"><Metric label="Errors" value={run.counters.errors} tone={run.counters.errors ? "error" : ""} /><Metric label="Warnings" value={run.counters.warnings} /><Metric label="Waivers" value={run.counters.waivers} /><Metric label="Catalog coverage" value={run.catalogCoverageCount} /></div>
            <div className="readiness-gates"><Gate label="Playable data" gate={readiness!.playableData} /><Gate label="Source quality" gate={readiness!.sourceQuality} /><Gate label="Old-build translations" gate={readiness!.legacyCompatibility} /><Gate label="Catalog coverage" gate={readiness!.catalogCoverage} /><Gate label="Database/runtime" gate={readiness!.packageRuntimeValidation} /></div>
            {run.databaseOutput && <div className="database-identity-summary"><span>Issue {run.databaseOutput.issue} · {run.databaseOutput.contentUnit} {run.databaseOutput.contentUnitNumber}</span><span>Database date {run.databaseOutput.databaseDate}</span><span>Omni {run.databaseOutput.sourceRevision}</span></div>}
            <div className="package-line"><span>v{run.package?.packageVersion ?? "—"}</span><span>{run.package ? formatBytes(run.package.length) : "No database output"}</span><code>{run.package?.sha256.slice(0, 12) ?? "No hash"}</code></div>
            <p className="card-foot">Completed {new Date(run.completedAtUtc).toLocaleString()} · {formatDuration(run.duration)}</p>
          </> : <div className="empty-card"><strong>Not included</strong><span>No result is available in this selection.</span></div>}
        </button>;
      })}
    </div>

    <div className="overview-lower">
      <section className="panel compact-panel"><div className="section-heading"><div><p className="eyebrow">Current selection</p><h2>Database scope</h2></div></div><div className="two-metrics"><Metric label="Retained records" value={totals.retained} /><Metric label="Pruned records" value={totals.pruned} /></div><p className="muted-copy">Counts are provider-isolated and are never merged into one database.</p></section>
      <section className="panel compact-panel"><div className="section-heading"><div><p className="eyebrow">Workspace</p><h2>{workspaceReady ? "Ready to build" : "Setup needs attention"}</h2></div><StatusBadge value={workspaceReady ? "ready" : "blocked"} /></div><div className="validation-list">{Object.entries(validation.fields).map(([field, item]) => <span key={field} className={item?.status.toLowerCase()}><i />{friendlyField(field)}: {item?.status}</span>)}</div></section>
    </div>
  </section>;
}

export function ViewHeading({ eyebrow, title, description, actions }: { eyebrow: string; title: string; description: string; actions?: React.ReactNode }) {
  return <div className="view-heading"><div><p className="eyebrow">{eyebrow}</p><h1>{title}</h1><p>{description}</p></div>{actions}</div>;
}

export function StatusBadge({ value }: { value: string }) { return <span className={`status-badge ${value.replaceAll(" ", "-").toLowerCase()}`}>{value}</span>; }
export function Metric({ label, value, tone = "" }: { label: string; value: number; tone?: string }) { return <div className={`metric ${tone}`}><strong>{value.toLocaleString()}</strong><span>{label}</span></div>; }

function Gate({ label, gate }: { label: string; gate: ReleaseReadinessGate }) {
  const tone = gate.status === "Ready" || gate.status === "NotApplicable"
    ? "ready"
    : gate.status === "Warning" || gate.status === "NotVerified" ? "warning" : "blocked";
  return <span className={tone} title={gate.message}><i />{label}</span>;
}

function legacyReadiness(run: ProviderRunSummary) {
  const gate = (status: ReleaseReadinessGate["status"], message: string, findings = 0): ReleaseReadinessGate => ({ status, message, findings, ready: status === "Ready" || status === "NotApplicable" });
  return {
    playableData: gate(run.counters.errors ? "Blocked" : "Ready", "Historical result does not contain split gate evidence.", run.counters.errors),
    sourceQuality: gate("NotVerified", "Historical result does not contain split source-quality evidence.", run.counters.warnings),
    legacyCompatibility: gate(run.provider !== "Homecoming" ? "NotApplicable" : "Ready", "Character-build translation metadata is validated independently of current database scope.", 0),
    catalogCoverage: gate((run.catalogCoverage?.releaseBlockers ?? 1) ? "Blocked" : "Ready", "Derived from the historical catalog summary.", run.catalogCoverage?.releaseBlockers ?? 1),
    packageRuntimeValidation: gate("NotVerified", "Historical result has no strict runtime-compilation result."),
    releaseReady: false
  };
}

function QueueCard({ label, value, tone, onClick }: { label: string; value: number; tone: string; onClick: () => void }) { return <button className={`queue-card ${tone}`} onClick={onClick}><span>{label}</span><strong>{value.toLocaleString()}</strong><small>Review →</small></button>; }
function formatBytes(value: number) { return value < 1024 * 1024 ? `${(value / 1024).toFixed(1)} KB` : `${(value / 1024 / 1024).toFixed(1)} MB`; }
function formatDuration(value: string) { const match = value.match(/(\d\d:\d\d:\d\d)/); return match?.[1] ?? value; }
function friendlyField(value: string) { return ({ sourceRoot: "Omni", outputDirectory: "Mids Databases", rulesDirectory: "Rules", catalogDirectory: "Catalogs", metadataDirectory: "Database identity", midsExecutablePath: "Mids executable" } as Record<string, string>)[value] ?? value; }
function databaseCardResult(operation: string, validated: boolean) {
  if (operation === "Failed") return "Database build failed; the preceding output was preserved.";
  if (operation === "Cancelled") return "Database build cancelled; the preceding output was preserved.";
  const action = operation === "Unchanged" ? "verified unchanged" : operation.toLowerCase();
  return `Database ${action} successfully · development validation ${validated ? "passed" : "failed"}`;
}
