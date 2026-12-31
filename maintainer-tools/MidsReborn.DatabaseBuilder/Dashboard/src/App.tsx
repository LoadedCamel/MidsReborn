import {
  useEffect,
  useMemo,
  useReducer,
  useRef,
  useState,
  type ReactElement,
} from "react";
import { AppShell } from "./AppShell";
import { dashboardClient } from "./DashboardClient";
import { dashboardReducer, initialDashboardState } from "./DashboardReducer";
import { workspaceValidationReady } from "./protocol";
import type {
  BuildSessionSummary,
  BuilderEvent,
  DiagnosticDetail,
  DashboardCommandError,
  DashboardOperationState,
  Envelope,
  ProviderId,
  ProviderPackageSigningState,
  ProviderResult,
  DatabaseBuildOperation,
  ReleaseArtifactDescriptor,
  RuleDraft,
  RunSelection,
  ViewId,
  WorkspacePathField,
  WorkspaceSettings,
  WorkspaceValidation,
} from "./protocol";
import { ChangesView } from "./views/ChangesView";
import { DiagnosticsView } from "./views/DiagnosticsView";
import { CatalogCoverageView } from "./views/CatalogCoverageView";
import { OverviewView } from "./views/OverviewView";
import { PackageView } from "./views/PackageView";
import { RulesView } from "./views/RulesView";
import { BuildTranslationsView } from "./views/BuildTranslationsView";

interface ReleaseDraft {
  providers: ProviderId[];
  operation: Exclude<DatabaseBuildOperation, "BuildUnsigned">;
  seedHomecomingFrom38: boolean;
}

export default function App() {
  const [state, dispatch] = useReducer(dashboardReducer, initialDashboardState);
  const [diagnosticLandingSeverity, setDiagnosticLandingSeverity] = useState<
    "Error" | "Warning" | "All" | undefined
  >();
  const [rulesLandingTab, setRulesLandingTab] = useState<"rules" | "legacy">(
    "rules",
  );
  const [commandError, setCommandError] = useState<DashboardCommandError | null>(null);
  const [releaseOpen, setReleaseOpen] = useState(false);
  const [releasePending, setReleasePending] = useState(false);
  const releaseRequest = useRef("");
  const [releaseDraft, setReleaseDraft] = useState<ReleaseDraft>({
    providers: [],
    operation: "SignCurrent",
    seedHomecomingFrom38: false,
  });
  const latestWorkspaceValidationRequest = useRef("");
  const latestSigningStateRequest = useRef<Partial<Record<ProviderId, string>>>({});

  useEffect(() => {
    const unsubscribe = dashboardClient.subscribe(handleEnvelope);
    dashboardClient.send("initialize");
    const hashListener = () => {
      const route = window.location.hash.replace(/^#\//, "");
      const view = (
        route === "optional-content" ? "catalog-coverage" : route
      ) as ViewId;
      if (
        [
          "overview",
          "diagnostics",
          "changes",
          "rules",
          "translations",
          "catalog-coverage",
          "package",
        ].includes(view)
      )
        dispatch({ type: "navigate", view });
    };
    window.addEventListener("hashchange", hashListener);
    return () => {
      unsubscribe();
      window.removeEventListener("hashchange", hashListener);
    };
  }, []);

  useEffect(() => {
    if (!state.initialized || state.running) return;
    const timer = window.setTimeout(
      () => {
        latestWorkspaceValidationRequest.current = dashboardClient.send("validateWorkspace", {
          ...state.settings,
          providers: state.buildProviders,
        });
      },
      250,
    );
    return () => window.clearTimeout(timer);
  }, [
    state.initialized,
    state.running,
    state.settings,
    state.buildProviders.join("|"),
  ]);

  function handleEnvelope(envelope: Envelope) {
    switch (envelope.type) {
      case "initialized": {
        const payload = envelope.payload as {
          settings: WorkspaceSettings;
          settingsValidation: WorkspaceValidation;
          sessions: BuildSessionSummary[];
          latestSelection: RunSelection;
          running: boolean;
          activeOperation?: DashboardOperationState | null;
          historyWarning: string;
        };
        dispatch({
          type: "initialized",
          settings: payload.settings,
          validation: payload.settingsValidation,
          sessions: payload.sessions,
          latestSelection: payload.latestSelection,
          running: payload.running,
          activeOperation: payload.activeOperation,
          warning: payload.historyWarning,
        });
        break;
      }
      case "workspaceValidated":
        if (latestWorkspaceValidationRequest.current &&
            envelope.requestId !== latestWorkspaceValidationRequest.current) break;
        dispatch({
          type: "validationChanged",
          validation: envelope.payload as WorkspaceValidation,
        });
        break;
      case "providerPackageSigningStates":
        {
          const currentStates = (envelope.payload as ProviderPackageSigningState[])
            .filter(item => latestSigningStateRequest.current[item.provider] === envelope.requestId);
          if (currentStates.length > 0)
            dispatch({ type: "packageSigningStates", states: currentStates });
        }
        break;
      case "operationChanged": {
        const operation = envelope.payload as DashboardOperationState;
        if (operation.kind === "Signing" && operation.requestId === releaseRequest.current)
          closeRelease(); // The shared activity strip owns progress and cancellation now.
        dispatch({
          type: "operationChanged",
          operation,
        });
        break;
      }
      case "workspaceSaved": {
        const payload = envelope.payload as {
          settings: WorkspaceSettings;
          validation: WorkspaceValidation;
        };
        dispatch({ type: "settingsChanged", settings: payload.settings });
        dispatch({ type: "validationChanged", validation: payload.validation });
        dispatch({ type: "toggleSettings", open: false });
        dispatch({ type: "notice", notice: "Workspace settings saved" });
        break;
      }
      case "workspaceDefaultsDetected": {
        const payload = envelope.payload as {
          settings: WorkspaceSettings;
          validation: WorkspaceValidation;
        };
        dispatch({ type: "settingsChanged", settings: payload.settings });
        dispatch({ type: "validationChanged", validation: payload.validation });
        dispatch({ type: "notice", notice: "IDE workspace defaults detected; review and save them." });
        break;
      }
      case "pathSelected": {
        const payload = envelope.payload as {
          field: WorkspacePathField;
          path: string;
        };
        dispatch({
          type: "pathSelected",
          field: payload.field,
          path: payload.path,
        });
        break;
      }
      case "sessionStarted": {
        const payload = envelope.payload as {
          sessionId: string;
          providers: ProviderId[];
          release?: boolean;
        };
        for (const provider of payload.providers) delete latestSigningStateRequest.current[provider];
        dispatch({
          type: "sessionStarted",
          sessionId: payload.sessionId,
          providers: payload.providers,
        });
        if (payload.release) closeRelease();
        break;
      }
      case "builderEvents":
        dispatch({
          type: "builderEvents",
          events: envelope.payload as BuilderEvent[],
        });
        break;
      case "providerResult": {
        const result = envelope.payload as ProviderResult;
        dispatch({ type: "providerResult", result });
        if (!result.cancelled && result.counters.errors > 0) {
          setDiagnosticLandingSeverity("Error");
          dispatch({ type: "providerScope", provider: result.provider });
          dispatch({ type: "navigate", view: "diagnostics" });
        }
        break;
      }
      case "sessionCompleted": {
        const payload = envelope.payload as {
          sessions: BuildSessionSummary[];
          latestSelection: RunSelection;
        };
        dispatch({
          type: "sessionsChanged",
          sessions: payload.sessions,
          latestSelection: payload.latestSelection,
        });
        break;
      }
      case "releaseCompleted": {
        const payload = envelope.payload as {
          operation: DatabaseBuildOperation;
          artifacts: ReleaseArtifactDescriptor[];
          sessions: BuildSessionSummary[];
          latestSelection: RunSelection;
        };
        dispatch({ type: "sessionsChanged", sessions: payload.sessions, latestSelection: payload.latestSelection });
        dispatch({ type: "notice", notice: `${payload.artifacts.length} release database${payload.artifacts.length === 1 ? "" : "s"} validated and prepared.` });
        break;
      }
      case "releaseArtifactCreated": {
        const artifact = envelope.payload as ReleaseArtifactDescriptor;
        dispatch({ type: "notice", notice: `${artifact.provider} ${artifact.version} prepared in place · ${artifact.archiveSha256.slice(0, 12)}` });
        break;
      }
      case "databaseRuntimeValidated": {
        const payload = envelope.payload as {
          message: string;
          sessions: BuildSessionSummary[];
          latestSelection: RunSelection;
        };
        dispatch({ type: "sessionsChanged", sessions: payload.sessions, latestSelection: payload.latestSelection });
        dispatch({ type: "notice", notice: payload.message });
        break;
      }
      case "ruleDraftCreated":
        dispatch({ type: "draft", draft: envelope.payload as RuleDraft });
        break;
      case "ruleDraftApplied":
        dispatch({ type: "draft", draft: null });
        break;
      case "ruleDraftDiscarded":
        dispatch({ type: "draft", draft: null });
        break;
      case "commandError":
        if ((envelope.payload as DashboardCommandError).requestId === releaseRequest.current) {
          releaseRequest.current = "";
          setReleasePending(false);
        }
        setCommandError(envelope.payload as DashboardCommandError);
        dispatch({
          type: "notice",
          notice: (envelope.payload as DashboardCommandError).userMessage,
        });
        break;
      case "historyWarning":
        dispatch({
          type: "notice",
          notice: (envelope.payload as { message: string }).message,
        });
        break;
    }
  }

  const selectedRuns = useMemo(() => {
    const stored = state.sessions.flatMap((session) => session.providerRuns);
    const live = Object.values(state.live).flatMap((item) =>
      item.result ? [item.result] : [],
    );
    const byId = new Map([...stored, ...live].map((run) => [run.runId, run]));
    return state.selection.runIds
      .map((runId) => byId.get(runId))
      .filter((run): run is NonNullable<typeof run> => Boolean(run));
  }, [state.sessions, state.selection.runIds.join("|"), state.live]);

  const runByProvider = useMemo(
    () =>
      Object.fromEntries(
        selectedRuns.map((run) => [run.provider, run.runId]),
      ) as Partial<Record<ProviderId, string>>,
    [selectedRuns],
  );

  useEffect(() => {
    if (!state.initialized || state.running || (!state.buildMenuOpen && state.view !== "package")) return;
    const packageProvider: ProviderId = state.providerScope === "All"
      ? selectedRuns[0]?.provider ?? "Homecoming"
      : state.providerScope;
    const providers = state.buildMenuOpen ? state.buildProviders : [packageProvider];
    if (providers.length === 0) return;
    const requestId = dashboardClient.send("queryProviderPackageSigningStates", {
      ...state.settings,
      providers,
    });
    for (const provider of providers) latestSigningStateRequest.current[provider] = requestId;
  }, [
    state.initialized,
    state.running,
    state.buildMenuOpen,
    state.view,
    state.providerScope,
    state.buildProviders.join("|"),
    state.latestSelection.runIds.join("|"),
    state.settings.sourceRoot,
    state.settings.outputDirectory,
    state.settings.rulesDirectory,
    state.settings.catalogDirectory,
    state.settings.metadataDirectory,
    selectedRuns,
  ]);

  function selectSession(sessionId: string) {
    if (sessionId === "latest")
      dispatch({
        type: "selectSession",
        sessionId,
        selection: state.latestSelection,
      });
    else {
      const session = state.sessions.find(
        (item) => item.sessionId === sessionId,
      );
      dispatch({
        type: "selectSession",
        sessionId,
        selection: {
          runIds: session?.providerRuns.map((run) => run.runId) ?? [],
        },
      });
    }
  }

  function build(seedHomecomingFrom38 = false) {
    dashboardClient.send("startBuild", {
      ...state.settings,
      providers: state.buildProviders,
      seedHomecomingFrom38,
    });
  }
  function toggleBuildMenu() {
    dispatch({ type: "toggleBuildMenu" });
  }
  function buildProvider(provider: ProviderId, seedHomecomingFrom38 = false) {
    dashboardClient.send("startBuild", {
      ...state.settings,
      providers: [provider],
      seedHomecomingFrom38,
    });
  }
  function openRelease(operation: "SignCurrent" | "BuildAndSign" = "SignCurrent", seedHomecomingFrom38 = false) {
    dispatch({ type: "toggleBuildMenu", open: false });
    setReleaseDraft({
      providers: state.buildProviders.length > 0 ? [...state.buildProviders] : ["Homecoming"],
      operation,
      seedHomecomingFrom38,
    });
    setReleaseOpen(true);
  }
  function closeRelease() {
    releaseRequest.current = "";
    setReleasePending(false);
    setReleaseOpen(false);
    setReleaseDraft({ providers: [], operation: "SignCurrent", seedHomecomingFrom38: false });
  }
  function createRelease() {
    if (releaseRequest.current || state.running) return;
    setReleasePending(true);
    releaseRequest.current = dashboardClient.send("startReleaseBuild", {
      ...state.settings,
      providers: releaseDraft.providers,
      operation: releaseDraft.operation,
      seedHomecomingFrom38: releaseDraft.seedHomecomingFrom38,
    });
  }
  function cancel() {
    dashboardClient.send("cancelActiveOperation");
    dispatch({
      type: "notice",
      notice:
        "Cancellation requested; the current atomic boundary will finish safely.",
    });
  }
  function saveSettings() {
    dashboardClient.send("saveWorkspaceSettings", {
      ...state.settings,
      providers: state.buildProviders,
    });
  }
  function browse(field: WorkspacePathField) {
    dashboardClient.send("browsePath", {
      field,
      currentPath: state.settings[field],
    });
  }

  function openDiagnostics(severity: "Error" | "Warning" | "All") {
    setDiagnosticLandingSeverity(severity);
    dispatch({ type: "navigate", view: "diagnostics" });
  }

  function prepareDiagnosticRule(
    detail: DiagnosticDetail,
    operation: "hide" | "expose" | "waive",
  ) {
    dashboardClient.send("prepareRuleChange", {
      sessionId: state.activeSessionId,
      provider: detail.diagnostic.provider,
      operation,
      key: detail.diagnostic.recordKey,
      diagnosticCode: detail.diagnostic.code,
      sourcePath: detail.diagnostic.sourcePath,
      expectedSourceHash:
        detail.normalizedRecord?.sourceHash ?? detail.sourceHash ?? "",
      impact: detail.diagnostic.playableReachable
        ? "Reviewed playable-impact behavior and confirmed the waiver is calculation-irrelevant."
        : "Not reachable from a playable character or pet.",
      reason:
        operation === "waive"
          ? `Reviewed as calculation-irrelevant: ${detail.diagnostic.message}`
          : `Resolve ${detail.diagnostic.code}: ${detail.diagnostic.message}`,
    });
  }

  let view: ReactElement;
  switch (state.view) {
    case "diagnostics":
      view = (
        <DiagnosticsView
          selection={state.selection}
          providerScope={state.providerScope}
          initialSeverity={diagnosticLandingSeverity}
          running={state.running}
          runByProvider={runByProvider}
          runs={selectedRuns}
          sessionId={state.activeSessionId}
          onPrepareRule={prepareDiagnosticRule}
          onNavigate={(target, section) => {
            if (target === "rules")
              setRulesLandingTab(section === "legacy" ? "legacy" : "rules");
            dispatch({ type: "navigate", view: target });
          }}
        />
      );
      break;
    case "changes":
      view = (
        <ChangesView
          selection={state.selection}
          providerScope={state.providerScope}
          runs={selectedRuns}
        />
      );
      break;
    case "rules":
      view = (
        <RulesView
          selection={state.selection}
          providerScope={state.providerScope}
          runByProvider={runByProvider}
          sessionId={state.activeSessionId}
          running={state.running}
          latestRunIds={state.latestSelection.runIds}
          initialTab={rulesLandingTab}
        />
      );
      break;
    case "translations":
      view = (
        <BuildTranslationsView
          providerScope={state.providerScope}
          runByProvider={runByProvider}
          running={state.running}
          latestRunIds={state.latestSelection.runIds}
          onScope={(provider) => dispatch({ type: "providerScope", provider })}
        />
      );
      break;
    case "catalog-coverage":
      view = (
        <CatalogCoverageView
          providerScope={state.providerScope}
          runByProvider={runByProvider}
          running={state.running}
          latestRunIds={state.latestSelection.runIds}
          onScope={(provider) => dispatch({ type: "providerScope", provider })}
        />
      );
      break;
    case "package":
      view = (
        <PackageView
          providerScope={state.providerScope}
          runs={selectedRuns}
          running={state.running}
          validation={state.validation}
          workspace={state.settings}
          buildProviders={state.buildProviders}
          latestRunIds={state.latestSelection.runIds}
          signingState={state.packageSigningStates[state.providerScope === "All" ? selectedRuns[0]?.provider ?? "Homecoming" : state.providerScope]}
          activeOperation={state.activeOperation}
          onScope={(provider) => dispatch({ type: "providerScope", provider })}
          onNavigate={(target) => dispatch({ type: "navigate", view: target })}
          onBuildProvider={buildProvider}
          onCreateRelease={() => openRelease("SignCurrent")}
        />
      );
      break;
    default:
      view = (
        <OverviewView
          runs={selectedRuns}
          selection={state.selection}
          live={state.live}
          validation={state.validation}
          running={state.running}
          onSeedHomecoming={() => buildProvider("Homecoming", true)}
          onProvider={(provider) => {
            dispatch({ type: "providerScope", provider });
            dispatch({ type: "navigate", view: "diagnostics" });
          }}
          onDiagnostics={openDiagnostics}
          onReleaseRequirements={() => dispatch({ type: "navigate", view: "package" })}
        />
      );
  }

  return (
    <>
      <AppShell
        state={state}
        onNavigate={(viewId) => {
          if (viewId === "rules") setRulesLandingTab("rules");
          dispatch({ type: "navigate", view: viewId });
        }}
        onScope={(provider) => dispatch({ type: "providerScope", provider })}
        onSession={selectSession}
        onToggleBuild={toggleBuildMenu}
        onToggleSettings={() => dispatch({ type: "toggleSettings" })}
        onCancel={cancel}
        onDismissOperation={() => dispatch({ type: "dismissOperation" })}
        onBuild={build}
        onBuildProvider={buildProvider}
        onOpenRelease={openRelease}
        onBuildProviders={(providers) =>
          dispatch({ type: "buildProvidersChanged", providers })
        }
        onSettings={(settings) =>
          dispatch({ type: "settingsChanged", settings })
        }
        onSaveSettings={saveSettings}
        onBrowse={browse}
        onDetectWorkspace={() => dashboardClient.send("autoDetectWorkspace")}
      >
        {view}
      </AppShell>
      {state.draft && (
        <RuleDraftModal
          draft={state.draft}
          onDiscard={() => {
            dashboardClient.send(
              state.draft?.draftKind === "CatalogReviewBatch"
                ? "discardCatalogReviewDraft"
                : state.draft?.draftKind === "LegacyReviewBatch"
                  ? "discardLegacyReviewDraft"
                : state.draft?.draftKind === "BuildTranslation"
                  ? "discardBuildTranslationDraft"
                  : "discardRuleChange",
              { draftId: state.draft?.id },
            );
            dispatch({ type: "draft", draft: null });
          }}
          onApprove={() =>
            dashboardClient.send(
              state.draft?.draftKind === "CatalogReviewBatch"
                ? "approveCatalogReviewBatch"
                : state.draft?.draftKind === "LegacyReviewBatch"
                  ? "approveLegacyReviewBatch"
                : state.draft?.draftKind === "BuildTranslation"
                  ? "approveBuildTranslation"
                  : "approveRuleChange",
              { draftId: state.draft?.id },
            )
          }
        />
      )}
      {releaseOpen && (
        <ReleaseBuildModal
          draft={releaseDraft}
          validation={state.validation}
          running={state.running}
          pending={releasePending}
          onChange={setReleaseDraft}
          onClose={closeRelease}
          onCreate={createRelease}
        />
      )}
      {commandError && <CommandErrorPanel error={commandError} onClose={() => setCommandError(null)} />}
    </>
  );
}

function ReleaseBuildModal({ draft, validation, running, pending, onChange, onClose, onCreate }: {
  draft: ReleaseDraft;
  validation: WorkspaceValidation;
  running: boolean;
  pending: boolean;
  onChange: (draft: ReleaseDraft) => void;
  onClose: () => void;
  onCreate: () => void;
}) {
  const providers: ProviderId[] = ["Homecoming", "Rebirth", "Thunderspy"];
  const localMidsReady = validation.fields.midsExecutablePath?.status === "Ready";
  const workspaceReady = workspaceValidationReady(validation);
  const ready = workspaceReady && localMidsReady && draft.providers.length > 0 && !running && !pending;
  useEffect(() => {
    const listener = (event: KeyboardEvent) => event.key === "Escape" && !pending && onClose();
    window.addEventListener("keydown", listener);
    return () => window.removeEventListener("keydown", listener);
  }, [onClose, pending]);
  return <div className="modal-layer" onMouseDown={event => !pending && event.currentTarget === event.target && onClose()}>
    <section className="modal panel release-modal" role="dialog" aria-modal="true" aria-labelledby="release-title">
      <p className="eyebrow">Provider release databases</p>
      <h2 id="release-title">{draft.operation === "BuildAndSign" ? "Build Release Database" : "Prepare Current Database for Release"}</h2>
      <p className="release-warning">{draft.operation === "BuildAndSign" ? "Each provider is built once, then its exact output is validated against the matching Mids runtime and prepared for packaging." : "The current databases are validated and prepared for packaging. No source data is rebuilt or re-imported."}</p>
      <div className="field-block">
        <label>Providers</label>
        {providers.map(provider => <label className="check-row" key={provider}>
          <input type="checkbox" disabled={pending} checked={draft.providers.includes(provider)} onChange={event => onChange({
            ...draft,
            providers: event.target.checked ? [...draft.providers, provider] : draft.providers.filter(item => item !== provider),
          })} />
          <span>{provider}<small>{draft.operation === "BuildAndSign" ? "Builds once, then validates the exact output." : "Validates its current database without rebuilding."}</small></span>
        </label>)}
      </div>
      {draft.operation === "BuildAndSign" && draft.providers.includes("Homecoming") &&
        <label className="check-row"><input type="checkbox" disabled={pending}
          checked={draft.seedHomecomingFrom38}
          onChange={event => onChange({ ...draft, seedHomecomingFrom38: event.target.checked })} />
          <span>Seed Homecoming from 3.8 once<small>Use only to replace an older Homecoming database. Later builds use the newly built database.</small></span>
        </label>}
      {!localMidsReady && <div className="notice-banner error">Select the matching MidsReborn.exe in Workspace Settings before preparing a release.</div>}
      {!workspaceReady && <div className="notice-banner error">Resolve the blocking workspace validation errors before preparing a release.</div>}
      {pending && <p role="status">Starting release checks… Progress and cancellation will appear above the dashboard.</p>}
      <div className="modal-actions"><button className="button secondary" disabled={pending} onClick={onClose}>Cancel</button><button className="button primary" disabled={!ready} onClick={onCreate}>{pending ? "Starting…" : draft.operation === "BuildAndSign" ? "Build and prepare release" : "Prepare current release"}</button></div>
    </section>
  </div>;
}

function RuleDraftModal({
  draft,
  onDiscard,
  onApprove,
}: {
  draft: RuleDraft;
  onDiscard: () => void;
  onApprove: () => void;
}) {
  const [approvalPending, setApprovalPending] = useState(false);
  useEffect(() => {
    const listener = (event: KeyboardEvent) =>
      event.key === "Escape" && onDiscard();
    window.addEventListener("keydown", listener);
    return () => window.removeEventListener("keydown", listener);
  }, [onDiscard]);
  function approveOnce() {
    if (approvalPending) return;
    setApprovalPending(true);
    onApprove();
  }
  return (
    <div className="modal-layer">
      <section
        className="modal panel"
        role="dialog"
        aria-modal="true"
        aria-labelledby="draft-title"
      >
        <p className="eyebrow">
          {draft.draftKind === "CatalogReviewBatch"
            ? "Provider catalog review batch"
            : draft.draftKind === "LegacyReviewBatch"
              ? "Homecoming legacy review batch"
            : draft.draftKind === "BuildTranslation"
              ? `${draft.provider} character-build translation batch`
              : "Reviewed planner rule"}
        </p>
        <h2 id="draft-title">Confirm source-controlled change</h2>
        <p className="target-path">{draft.targetFile}</p>
        <div className="diff-grid">
          <div>
            <h3>Before</h3>
            <pre>{draft.before}</pre>
          </div>
          <div>
            <h3>Proposed YAML</h3>
            <pre>{draft.after}</pre>
          </div>
        </div>
        <div className="modal-actions">
          <button
            className="button secondary"
            disabled={approvalPending}
            onClick={onDiscard}
          >
            Discard
          </button>
          <button
            className="button primary"
            disabled={approvalPending}
            onClick={approveOnce}
          >
            {approvalPending
              ? "Approval submitted"
              : `Approve ${draft.draftKind === "CatalogReviewBatch" ? "catalog batch" : draft.draftKind === "LegacyReviewBatch" ? "legacy batch" : draft.draftKind === "BuildTranslation" ? "translation batch" : "rule"} and rebuild once`}
          </button>
        </div>
      </section>
    </div>
  );
}

function CommandErrorPanel({ error, onClose }: { error: DashboardCommandError; onClose: () => void }) {
  return <aside className="command-error-panel" role="alert">
    <div><strong>{error.userMessage}</strong><button className="icon-button" onClick={onClose} aria-label="Dismiss error">×</button></div>
    <details><summary>Technical details</summary><code>{error.code} · {error.commandType}</code><pre>{error.technicalMessage}</pre>{error.logPath && <p>Full log: {error.logPath}</p>}</details>
  </aside>;
}
