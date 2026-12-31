import { useEffect, useState, type ReactNode } from "react";
import { workspaceValidationReady, type BuildSessionSummary, type ProviderId, type ViewId, type WorkspacePathField, type WorkspaceSettings, type WorkspaceValidation } from "./protocol";
import type { DashboardState } from "./DashboardReducer";

const navigation: Array<{ id: ViewId; icon: string; label: string }> = [
  { id: "overview", icon: "OV", label: "Overview" },
  { id: "diagnostics", icon: "!", label: "Diagnostics" },
  { id: "changes", icon: "Δ", label: "Changes" },
  { id: "rules", icon: "R", label: "Rules" },
  { id: "translations", icon: "BT", label: "Build Translations" },
  { id: "catalog-coverage", icon: "CC", label: "Catalog Coverage" },
  { id: "package", icon: "DB", label: "Database Output" }
];

interface Props {
  state: DashboardState;
  children: ReactNode;
  onNavigate: (view: ViewId) => void;
  onScope: (provider: ProviderId | "All") => void;
  onSession: (sessionId: string) => void;
  onToggleBuild: () => void;
  onToggleSettings: () => void;
  onCancel: () => void;
  onDismissOperation: () => void;
  onBuild: (seedHomecomingFrom38: boolean) => void;
  onBuildProvider?: (provider: ProviderId) => void;
  onOpenRelease: (operation: "SignCurrent" | "BuildAndSign", seedHomecomingFrom38: boolean) => void;
  onBuildProviders: (providers: ProviderId[]) => void;
  onSettings: (settings: WorkspaceSettings) => void;
  onSaveSettings: () => void;
  onBrowse: (field: WorkspacePathField) => void;
  onDetectWorkspace: () => void;
}

export function AppShell({ state, children, onNavigate, onScope, onSession, onToggleBuild, onToggleSettings, onCancel, onDismissOperation, onBuild, onBuildProvider, onOpenRelease, onBuildProviders, onSettings, onSaveSettings, onBrowse, onDetectWorkspace }: Props) {
  const workspaceReady = workspaceValidationReady(state.validation);
  const primaryProvider: ProviderId = state.providerScope === "All" ? "Homecoming" : state.providerScope;
  useEffect(() => {
    const saved = Number(window.localStorage.getItem("mrb-builder-ui-zoom"));
    const zoom = Number.isFinite(saved) && saved >= 90 && saved <= 150 ? saved : 100;
    document.documentElement.style.setProperty("--ui-scale", String(zoom / 100));
  }, []);
  return <div className="app-shell">
    <aside className="nav-rail">
      <div className="brand"><span className="brand-mark">MR</span><span><strong>Mids Reborn</strong><small>Database Builder</small></span></div>
      <nav aria-label="Builder work areas">
        {navigation.map(item => <button key={item.id} className={state.view === item.id ? "active" : ""} onClick={() => onNavigate(item.id)} title={item.label}>
          <span className="nav-icon">{item.icon}</span><span className="nav-label">{item.label}</span>
        </button>)}
      </nav>
      <div className={`workspace-health ${workspaceReady ? "ready" : "invalid"}`}>
        <span /> <div><strong>{workspaceReady ? "Workspace ready" : "Setup required"}</strong><small>{workspaceReady ? "Inputs validated" : "Open settings to continue"}</small></div>
      </div>
    </aside>

    <div className="workspace-shell">
      <header className="top-bar">
        <div className="top-context">
          <label>Reviewing
            <select value={state.activeSessionId} onChange={event => onSession(event.target.value)}>
              <option value="latest">Latest provider results</option>
              {state.sessions.map(session => <option key={session.sessionId} value={session.sessionId}>{formatSession(session)}</option>)}
            </select>
          </label>
          <label>Provider
            <select value={state.providerScope} onChange={event => onScope(event.target.value as ProviderId | "All")}>
              <option>All</option><option>Homecoming</option><option>Rebirth</option><option>Thunderspy</option>
            </select>
          </label>
        </div>
        <div className="top-status">
          <button className="button primary" disabled={state.running || !workspaceReady} onClick={() => onBuildProvider ? onBuildProvider(primaryProvider) : onBuild(false)} title={workspaceReady ? `Build the current ${primaryProvider} database` : "Open Workspace Settings to resolve the input paths"}>Build {primaryProvider}</button>
          <div className="popover-anchor">
            <button className="button secondary" disabled={state.running} onClick={onToggleBuild}>Build / Release</button>
            {state.buildMenuOpen && <BuildMenu state={state} selected={state.buildProviders} onChange={onBuildProviders} onBuild={onBuild} onOpenRelease={onOpenRelease} validation={state.validation} />}
          </div>
          <button className="icon-button" onClick={onToggleSettings} aria-label="Workspace settings" title="Workspace settings">⚙</button>
        </div>
      </header>
      <OperationActivityStrip state={state} onCancel={onCancel} onDismiss={onDismissOperation} />
      <main className="view-host">{children}</main>
    </div>

    {state.settingsOpen && <WorkspaceSettingsDrawer
      settings={state.settings}
      validation={state.validation}
      running={state.running}
      onChange={onSettings}
      onSave={onSaveSettings}
      onBrowse={onBrowse}
      onDetectWorkspace={onDetectWorkspace}
      onClose={onToggleSettings}
    />}
  </div>;
}

function BuildMenu({ state, selected, onChange, onBuild, onOpenRelease, validation }: { state: DashboardState; selected: ProviderId[]; onChange: (providers: ProviderId[]) => void; onBuild: (seedHomecomingFrom38: boolean) => void; onOpenRelease: (operation: "SignCurrent" | "BuildAndSign", seedHomecomingFrom38: boolean) => void; validation: WorkspaceValidation }) {
  const [seedHomecomingFrom38, setSeedHomecomingFrom38] = useState(false);
  const providers: ProviderId[] = ["Homecoming", "Rebirth", "Thunderspy"];
  const blockers = Object.entries(validation.fields).filter(([, value]) => value?.blocking);
  const workspaceReady = workspaceValidationReady(validation);
  const signCurrent = signCurrentAvailability(state, selected);
  return <section className="popover build-menu" aria-label="Build or release provider databases">
    <p className="eyebrow">Provider packages</p><h3>Build / Release</h3>
    {providers.map(provider => <label className="check-row" key={provider}><input type="checkbox" checked={selected.includes(provider)} onChange={event => onChange(event.target.checked ? [...selected, provider] : selected.filter(item => item !== provider))} /> <span>{provider}<small>Uses Databases\{provider === "Thunderspy" ? "ThunderSpy" : provider}\{provider.toLowerCase()}.mrbdb</small></span></label>)}
    {selected.includes("Homecoming") && <label className="check-row"><input type="checkbox" checked={seedHomecomingFrom38} onChange={event => setSeedHomecomingFrom38(event.target.checked)} /> <span>Use 3.8 indexes for first Homecoming build<small>Seeds power and enhancement indexes, not outdated game values. Later builds use the resulting database.</small></span></label>}
    {!workspaceReady && selected.length > 0 && <div className="notice-banner"><strong>The selected build cannot start:</strong><ul>{blockers.map(([field, value]) => <li key={field}>{value.message}</li>)}</ul></div>}
    <div className="build-operation-list">
      <button className="button primary wide" disabled={!workspaceReady || selected.length === 0} onClick={() => onBuild(seedHomecomingFrom38)}>Build Database</button>
      <button className="button secondary wide" disabled={!workspaceReady || !signCurrent.ready} title={signCurrent.message} onClick={() => onOpenRelease("SignCurrent", false)}>Prepare Current Database for Release</button>
      <button className="button secondary wide" disabled={!workspaceReady || selected.length === 0} onClick={() => onOpenRelease("BuildAndSign", seedHomecomingFrom38)}>Build Release Database</button>
    </div>
    {workspaceReady && selected.length > 0 && !signCurrent.ready && <p className="muted-copy">{signCurrent.message}</p>}
  </section>;
}

function signCurrentAvailability(state: DashboardState, selected: ProviderId[]): { ready: boolean; message: string } {
  if (selected.length === 0) return { ready: false, message: "Select at least one provider." };
  const latestRunIds = new Set(state.latestSelection.runIds);
  const latestRuns = state.sessions.flatMap(session => session.providerRuns)
    .filter(run => latestRunIds.has(run.runId));
  for (const provider of selected) {
    const signingState = state.packageSigningStates[provider];
    if (!signingState) {
      return { ready: false, message: `Checking the canonical ${provider} database…` };
    }
    if (!signingState.canPromote) {
      return { ready: false, message: signingState.message };
    }
    const run = latestRuns.find(candidate => candidate.provider === provider);
    const blockers = (run?.releaseRequirements ?? []).filter(requirement =>
      requirement.blockingRelease && requirement.owner !== "CI" &&
      requirement.id !== "runtime-verification" && requirement.id !== "release-promotion");
    if (blockers.length > 0) {
      return { ready: false, message: `${provider} is not release-ready: ${blockers.map(item => item.title).join("; ")}.` };
    }
  }
  return { ready: true, message: "Prepare the exact current database without rebuilding it." };
}

function WorkspaceSettingsDrawer({ settings, validation, running, onChange, onSave, onBrowse, onDetectWorkspace, onClose }: {
  settings: WorkspaceSettings;
  validation: WorkspaceValidation;
  running: boolean;
  onChange: (settings: WorkspaceSettings) => void;
  onSave: () => void;
  onBrowse: (field: WorkspacePathField) => void;
  onDetectWorkspace: () => void;
  onClose: () => void;
}) {
  const workspaceReady = workspaceValidationReady(validation);
  const blockingFields = Object.values(validation.fields).filter(field => field?.blocking);
  const blockingMessage = blockingFields[0]?.message;
  const [zoom, setZoom] = useState(() => {
    const saved = Number(window.localStorage.getItem("mrb-builder-ui-zoom"));
    return Number.isFinite(saved) && saved >= 90 && saved <= 150 ? saved : 100;
  });
  useEffect(() => {
    document.documentElement.style.setProperty("--ui-scale", String(zoom / 100));
    window.localStorage.setItem("mrb-builder-ui-zoom", String(zoom));
  }, [zoom]);
  return <div className="drawer-layer" onMouseDown={event => event.currentTarget === event.target && onClose()}>
    <aside className="settings-drawer">
      <div className="drawer-heading"><div><p className="eyebrow">Workspace</p><h2>Build inputs</h2></div><button className="icon-button" onClick={onClose} aria-label="Close settings">×</button></div>
      <p className="intro">These paths are used by the maintainer tool only. Omni exports are read, never modified.</p>
      <div className="field-block workspace-origin">
        <label>Configuration source</label>
        <p className="field-status ready"><span /> <strong>{settings.configurationOrigin || "Application default"}</strong></p>
        {settings.workspaceMode === "Ide" && <button className="button secondary" disabled={running} onClick={onDetectWorkspace}>Reload IDE workspace</button>}
        <details><summary>What is this?</summary><p>{settings.workspaceMode === "Ide" ? "Visual Studio recorded the exact MidsReborn project, its Databases directory, and the matching Mids executable." : "Standalone mode derives the Databases directory from the selected MidsReborn.exe and never searches for a project file."}</p></details>
      </div>
      <SettingsField field="sourceRoot" label="Omni export root" help="Parent folder containing each provider's current export folder." settings={settings} validation={validation} running={running} onChange={onChange} onBrowse={onBrowse} />
      <SettingsField field="outputDirectory" readOnly label="Mids Databases root" help="Derived from the MidsReborn project in IDE mode or from the selected executable in standalone mode. Each package is written beneath its provider folder." settings={settings} validation={validation} running={running} onChange={onChange} onBrowse={onBrowse} />
      <SettingsField field="rulesDirectory" label="Planner rules folder" help="Contains shared.yaml and the provider-specific YAML files." settings={settings} validation={validation} running={running} onChange={onChange} onBrowse={onBrowse} />
      <SettingsField field="catalogDirectory" label="Provider catalogs folder" help="Contains one provider-specific YAML catalog for Homecoming, Rebirth, and ThunderSpy. Catalogs decide which verified powers appear on Mids planner surfaces; they never contain Omni mechanics." settings={settings} validation={validation} running={running} onChange={onChange} onBrowse={onBrowse} />
      <SettingsField field="metadataDirectory" label="Provider database metadata folder" help="Contains required provider Issue, Page/Volume, and builder-managed database identities. IDE builds select the repository folder automatically." settings={settings} validation={validation} running={running} onChange={onChange} onBrowse={onBrowse} />
      <SettingsField field="midsExecutablePath" readOnly={settings.workspaceMode === "Ide"} label="Mids executable" help="Select the matching MidsReborn.exe for runtime verification, direct testing, and release preparation. IDE mode supplies the active configuration automatically." settings={settings} validation={validation} running={running} onChange={onChange} onBrowse={onBrowse} />
      <div className="field-block">
        <label htmlFor="dashboardZoom">Dashboard text size: {zoom}%</label>
        <input id="dashboardZoom" type="range" min="90" max="150" step="10" value={zoom} onChange={event => setZoom(Number(event.target.value))} />
        <p className="field-status ready"><span />Saved for this maintainer account. Use 120–150% on high-resolution displays.</p>
      </div>
      <div className="drawer-footer"><span className={workspaceReady ? "drawer-save-status ready" : "drawer-save-status invalid"}>{running ? "A Builder operation is currently running." : workspaceReady ? "All workspace inputs are ready." : blockingFields.length ? `${blockingFields.length} workspace input${blockingFields.length === 1 ? "" : "s"} need attention.` : "Waiting for workspace validation."}</span><button className="button secondary" onClick={onClose}>Close</button><button className="button primary" disabled={running || !workspaceReady} title={running ? "Wait for the active operation to finish." : workspaceReady ? "Save these workspace paths." : blockingMessage || "Workspace validation is not complete."} onClick={onSave}>Save workspace</button></div>
    </aside>
  </div>;
}

function SettingsField({ field, label, help, readOnly = false, settings, validation, running, onChange, onBrowse }: {
  field: WorkspacePathField;
  label: string;
  help: string;
  readOnly?: boolean;
  settings: WorkspaceSettings;
  validation: WorkspaceValidation;
  running: boolean;
  onChange: (settings: WorkspaceSettings) => void;
  onBrowse: (field: WorkspacePathField) => void;
}) {
  return <div className="field-block"><label htmlFor={field}>{label}</label><div className="path-row"><input id={field} value={settings[field]} disabled={running} readOnly={readOnly} onChange={event => onChange({ ...settings, [field]: event.target.value })} />{!readOnly && <button className="button secondary" disabled={running} onClick={() => onBrowse(field)}>Browse…</button>}</div><FieldStatus validation={validation.fields[field]} /><details><summary>What is this?</summary><p>{help}</p></details></div>;
}

function FieldStatus({ validation }: { validation?: { status: string; message: string } }) {
  if (!validation) return null;
  return <p className={`field-status ${validation.status.toLowerCase()}`}><span /> <strong>{validation.status}</strong> — {validation.message}</p>;
}

export function OperationActivityStrip({ state, onCancel, onDismiss }: {
  state: DashboardState;
  onCancel: () => void;
  onDismiss: () => void;
}) {
  const operation = state.activeOperation;
  const busy = operation?.status === "Running" || operation?.status === "Cancelling";
  const [now, setNow] = useState(Date.now());
  useEffect(() => {
    setNow(Date.now());
    if (!busy) return;
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [busy, operation?.operationId]);

  if (!operation) {
    return <section className="operation-activity idle" role="status" aria-live="polite">
      <span className="operation-state-mark" />
      <div className="operation-copy"><strong>Builder activity</strong><span>{state.notice || "Ready for the next operation."}</span></div>
    </section>;
  }

  const elapsed = Math.max(0, now - new Date(operation.startedAtUtc).getTime());
  const quietFor = Math.max(0, now - new Date(operation.updatedAtUtc).getTime());
  const determinate = operation.progressMode === "Determinate";
  const providerPosition = operation.currentProvider
    ? `${operation.currentProvider}${operation.providers.length > 1 ? ` · ${operation.providerIndex} of ${operation.providers.length}` : ""}`
    : operation.providers.length > 0 ? `${operation.providers.length} provider${operation.providers.length === 1 ? "" : "s"}` : "Database package";
  const tone = operation.status.toLowerCase();
  return <section className={`operation-activity ${tone}`} role="status" aria-live="polite" aria-atomic="true">
    <span className="operation-state-mark" />
    <div className="operation-copy">
      <div className="operation-heading"><strong>{operation.title}</strong><span>{providerPosition}</span><time>{formatElapsed(elapsed)}</time></div>
      <span className="operation-stage">{operation.stage}</span>
      <span className="operation-detail">{quietFor >= 45_000 && busy ? `Still working in this stage · ${operation.detail}` : operation.detail}</span>
      {operation.progressMode !== "None" && <div className={`operation-progress ${determinate ? "determinate" : "indeterminate"}`} role="progressbar" aria-label={`${operation.title}: ${operation.stage}`} aria-valuemin={0} aria-valuemax={100} aria-valuenow={determinate ? Math.round((operation.progress ?? 0) * 100) : undefined}><span style={determinate ? { width: `${Math.round((operation.progress ?? 0) * 100)}%` } : undefined} /></div>}
    </div>
    <div className="operation-actions">
      {busy && operation.canCancel && <button className="button secondary" onClick={onCancel}>Cancel safely</button>}
      {operation.status === "Cancelling" && <button className="button secondary" disabled>Cancelling…</button>}
      {busy && !operation.canCancel && operation.status !== "Cancelling" && <span>Finishing protected step</span>}
      {!busy && <button className="icon-button activity-dismiss" onClick={onDismiss} aria-label="Dismiss activity result" title="Dismiss activity result">×</button>}
    </div>
  </section>;
}

function formatElapsed(milliseconds: number): string {
  const totalSeconds = Math.floor(milliseconds / 1000);
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = totalSeconds % 60;
  return minutes > 0 ? `${minutes}m ${seconds.toString().padStart(2, "0")}s` : `${seconds}s`;
}

function formatSession(session: BuildSessionSummary): string {
  const when = new Date(session.completedAtUtc ?? session.startedAtUtc).toLocaleString();
  return `${when} · ${session.selectedProviders.join(", ")}`;
}
