import { operationIsBusy, type BuildSessionSummary, type BuilderEvent, type DashboardOperationState, type ProviderId, type ProviderPackageSigningState, type ProviderResult, type RuleDraft, type RunSelection, type ViewId, type WorkspaceSettings, type WorkspaceValidation } from "./protocol";

export interface LiveProviderState {
  status: "idle" | "queued" | "running" | "success" | "failed" | "cancelled";
  stage: string;
  progress: number;
  detail: string;
  progressMode: "indeterminate" | "determinate";
  updatedAtUtc: string;
  runId: string;
  result?: ProviderResult;
}

export interface DashboardState {
  initialized: boolean;
  view: ViewId;
  settings: WorkspaceSettings;
  validation: WorkspaceValidation;
  settingsOpen: boolean;
  buildMenuOpen: boolean;
  buildProviders: ProviderId[];
  running: boolean;
  activeOperation: DashboardOperationState | null;
  activeSessionId: string;
  selection: RunSelection;
  latestSelection: RunSelection;
  providerScope: ProviderId | "All";
  sessions: BuildSessionSummary[];
  packageSigningStates: Partial<Record<ProviderId, ProviderPackageSigningState>>;
  live: Record<ProviderId, LiveProviderState>;
  notice: string;
  draft: RuleDraft | null;
}

const emptySettings: WorkspaceSettings = {
  workspaceMode: "Standalone",
  midsProjectPath: "",
  midsExecutablePath: "",
  sourceRoot: "L:\\Test-Omni",
  outputDirectory: "",
  rulesDirectory: "",
  catalogDirectory: "",
  metadataDirectory: "",
  configurationOrigin: "Application default"
};

const emptyValidation: WorkspaceValidation = { isValid: false, fields: {} };
const providers: ProviderId[] = ["Homecoming", "Rebirth", "Thunderspy"];

export const initialDashboardState: DashboardState = {
  initialized: false,
  view: readView(),
  settings: emptySettings,
  validation: emptyValidation,
  settingsOpen: false,
  buildMenuOpen: false,
  buildProviders: ["Homecoming"],
  running: false,
  activeOperation: null,
  activeSessionId: "latest",
  selection: { runIds: [] },
  latestSelection: { runIds: [] },
  providerScope: "All",
  sessions: [],
  packageSigningStates: {},
  live: Object.fromEntries(providers.map(provider => [provider, { status: "idle", stage: "Waiting", progress: 0, detail: "", progressMode: "determinate", updatedAtUtc: "", runId: "" }])) as Record<ProviderId, LiveProviderState>,
  notice: "Connecting to the builder host…",
  draft: null
};

export type DashboardAction =
  | { type: "initialized"; settings: WorkspaceSettings; validation: WorkspaceValidation; sessions: BuildSessionSummary[]; latestSelection: RunSelection; running: boolean; activeOperation?: DashboardOperationState | null; warning?: string }
  | { type: "navigate"; view: ViewId }
  | { type: "toggleSettings"; open?: boolean }
  | { type: "toggleBuildMenu"; open?: boolean }
  | { type: "settingsChanged"; settings: WorkspaceSettings }
  | { type: "pathSelected"; field: keyof WorkspaceSettings; path: string }
  | { type: "validationChanged"; validation: WorkspaceValidation }
  | { type: "buildProvidersChanged"; providers: ProviderId[] }
  | { type: "sessionStarted"; sessionId: string; providers: ProviderId[] }
  | { type: "builderEvents"; events: BuilderEvent[] }
  | { type: "providerResult"; result: ProviderResult }
  | { type: "sessionsChanged"; sessions: BuildSessionSummary[]; latestSelection: RunSelection }
  | { type: "packageSigningStates"; states: ProviderPackageSigningState[] }
  | { type: "selectSession"; sessionId: string; selection: RunSelection }
  | { type: "providerScope"; provider: ProviderId | "All" }
  | { type: "running"; running: boolean }
  | { type: "operationChanged"; operation: DashboardOperationState }
  | { type: "dismissOperation" }
  | { type: "notice"; notice: string }
  | { type: "draft"; draft: RuleDraft | null };

export function dashboardReducer(state: DashboardState, action: DashboardAction): DashboardState {
  switch (action.type) {
    case "initialized":
      return {
        ...state,
        initialized: true,
        settings: action.settings,
        validation: action.validation,
        sessions: action.sessions,
        latestSelection: action.latestSelection,
        selection: action.latestSelection,
        running: action.activeOperation
          ? action.activeOperation.status === "Running" || action.activeOperation.status === "Cancelling"
          : action.running,
        activeOperation: action.activeOperation ?? null,
        notice: action.warning || "Ready"
      };
    case "navigate":
      window.location.hash = `#/${action.view}`;
      return { ...state, view: action.view };
    case "toggleSettings": return { ...state, settingsOpen: action.open ?? !state.settingsOpen, buildMenuOpen: false };
    case "toggleBuildMenu": return { ...state, buildMenuOpen: action.open ?? !state.buildMenuOpen, settingsOpen: false };
    case "settingsChanged": return { ...state, settings: action.settings };
    case "pathSelected": return { ...state, settings: { ...state.settings, [action.field]: action.path } };
    case "validationChanged": return { ...state, validation: action.validation };
    case "buildProvidersChanged": return { ...state, buildProviders: action.providers };
    case "sessionStarted": {
      const live = { ...state.live };
      const packageSigningStates = { ...state.packageSigningStates };
      for (const provider of providers) {
        live[provider] = action.providers.includes(provider)
          ? { status: "queued", stage: "Queued", progress: 0, detail: "Waiting for the provider build to start.", progressMode: "indeterminate", updatedAtUtc: new Date().toISOString(), runId: "" }
          : { ...live[provider], status: "idle" };
      }
      for (const provider of action.providers) delete packageSigningStates[provider];
      return { ...state, activeSessionId: action.sessionId, selection: { runIds: [] }, running: true, buildMenuOpen: false, live, packageSigningStates, notice: `Queued ${action.providers.join(", ")}` };
    }
    case "builderEvents": {
      const live = { ...state.live };
      for (const event of action.events) {
        const current = live[event.provider];
        if (!current) continue;
        const updatedAtUtc = event.timestamp ?? new Date().toISOString();
        if (event.type === "RunStarted") live[event.provider] = { ...current, status: "running", stage: "Initializing", detail: event.message ?? "Preparing provider build.", progressMode: "determinate", updatedAtUtc, runId: event.runId, progress: 0 };
        else if (event.type === "StageStarted") live[event.provider] = { ...current, status: "running", stage: event.stage ?? "Working", detail: event.message ?? "", progress: 0, progressMode: "indeterminate", updatedAtUtc, runId: event.runId };
        else if (event.type === "ProgressChanged" || event.type === "DependencyClosureUpdated") live[event.provider] = { ...current, stage: event.stage ?? current.stage, detail: event.message ?? current.detail, progress: event.progress ?? current.progress, progressMode: "determinate", updatedAtUtc };
        else if (event.type === "StageCompleted") live[event.provider] = { ...current, stage: event.stage ?? current.stage, detail: event.message ?? current.detail, progress: 1, progressMode: "determinate", updatedAtUtc };
        else if (event.type === "RunCancelled") live[event.provider] = { ...current, status: "cancelled", stage: "Cancelled", detail: event.message ?? "The provider build was cancelled.", progressMode: "determinate", updatedAtUtc };
        else if (event.type === "RunFailed") live[event.provider] = { ...current, status: "failed", stage: "Failed", detail: event.message ?? "The provider build failed.", progressMode: "determinate", updatedAtUtc };
      }
      return { ...state, live };
    }
    case "providerResult": {
      const status = action.result.cancelled ? "cancelled" : action.result.succeeded ? "success" : "failed";
      return {
        ...state,
        selection: { runIds: [...new Set([...state.selection.runIds, action.result.runId])] },
        live: { ...state.live, [action.result.provider]: { status, stage: action.result.succeeded ? "Complete" : "Needs attention", detail: action.result.succeeded ? "Provider build completed." : "Review the provider diagnostics.", progress: 1, progressMode: "determinate", updatedAtUtc: new Date().toISOString(), runId: action.result.runId, result: action.result } }
      };
    }
    case "sessionsChanged": return {
      ...state,
      sessions: action.sessions,
      latestSelection: action.latestSelection,
      running: operationIsBusy(state.activeOperation),
      // Persisted session summaries are authoritative after completion or a
      // post-build validation. Dropping the transient result prevents an old
      // release-requirement list from masking the freshly updated run.
      live: Object.fromEntries(Object.entries(state.live).map(([provider, value]) =>
        [provider, { ...value, result: undefined }])) as Record<ProviderId, LiveProviderState>,
      notice: "Build session complete"
    };
    case "packageSigningStates": return {
      ...state,
      packageSigningStates: {
        ...state.packageSigningStates,
        ...Object.fromEntries(action.states.map(item => [item.provider, item]))
      }
    };
    case "selectSession": return { ...state, activeSessionId: action.sessionId, selection: action.selection, providerScope: "All" };
    case "providerScope": return { ...state, providerScope: action.provider };
    case "running": return { ...state, running: action.running };
    case "operationChanged": {
      const activeIsBusy = state.activeOperation?.status === "Running" || state.activeOperation?.status === "Cancelling";
      if (activeIsBusy && state.activeOperation &&
          (state.activeOperation.operationId !== action.operation.operationId ||
           state.activeOperation.requestId !== action.operation.requestId)) return state;
      return {
        ...state,
        activeOperation: action.operation,
        running: action.operation.status === "Running" || action.operation.status === "Cancelling"
      };
    }
    case "dismissOperation": return state.activeOperation &&
      (state.activeOperation.status === "Running" || state.activeOperation.status === "Cancelling")
      ? state
      : { ...state, activeOperation: null };
    case "notice": return { ...state, notice: action.notice };
    case "draft": return { ...state, draft: action.draft };
  }
}

function readView(): ViewId {
  const route = window.location.hash.replace(/^#\//, "");
  if (route === "optional-content") {
    window.history.replaceState(window.history.state, "", "#/catalog-coverage");
    return "catalog-coverage";
  }
  const candidate = (route === "optional-content" ? "catalog-coverage" : route) as ViewId;
  return ["overview", "diagnostics", "changes", "rules", "translations", "catalog-coverage", "package"].includes(candidate) ? candidate : "overview";
}
