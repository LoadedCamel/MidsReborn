export type ProviderId = "Homecoming" | "Rebirth" | "Thunderspy";
export type Severity = "Information" | "Warning" | "Error";
export type ViewId =
  | "overview"
  | "diagnostics"
  | "changes"
  | "rules"
  | "translations"
  | "catalog-coverage"
  | "package";
export type WorkspacePathField =
  | "sourceRoot"
  | "outputDirectory"
  | "rulesDirectory"
  | "catalogDirectory"
  | "metadataDirectory"
  | "midsExecutablePath";

export interface WorkspaceSettings {
  workspaceMode: "Ide" | "Standalone";
  midsProjectPath: string;
  midsExecutablePath: string;
  sourceRoot: string;
  outputDirectory: string;
  rulesDirectory: string;
  catalogDirectory: string;
  metadataDirectory: string;
  configurationOrigin: string;
}

export interface WorkspaceFieldValidation {
  status: "Ready" | "Warning" | "Invalid";
  message: string;
  blocking: boolean;
}

export interface WorkspaceValidation {
  isValid: boolean;
  fields: Partial<Record<keyof WorkspaceSettings, WorkspaceFieldValidation>>;
}

export type DashboardOperationKind = "Build" | "StructuralCheck" | "RuntimeVerification" | "Signing" | "Launch";
export type DashboardOperationStatus = "Running" | "Cancelling" | "Succeeded" | "Failed" | "Cancelled";
export type DashboardProgressMode = "None" | "Indeterminate" | "Determinate";

export interface DashboardOperationState {
  operationId: string;
  requestId: string;
  kind: DashboardOperationKind;
  status: DashboardOperationStatus;
  title: string;
  stage: string;
  detail: string;
  providers: ProviderId[];
  currentProvider?: ProviderId;
  providerIndex: number;
  progressMode: DashboardProgressMode;
  progress?: number;
  startedAtUtc: string;
  updatedAtUtc: string;
  canCancel: boolean;
}

export function operationIsBusy(operation?: DashboardOperationState | null): boolean {
  return operation?.status === "Running" || operation?.status === "Cancelling";
}

const requiredWorkspaceFields: Array<keyof WorkspaceSettings> = [
  "sourceRoot",
  "outputDirectory",
  "rulesDirectory",
  "catalogDirectory",
  "metadataDirectory",
  "midsExecutablePath",
];

export function workspaceValidationReady(validation: WorkspaceValidation): boolean {
  if (validation.isValid) return true;
  if (!requiredWorkspaceFields.every(field => validation.fields[field])) return false;
  return Object.values(validation.fields).every(field => !field?.blocking);
}

export interface BuildCounters {
  filesDiscovered: number;
  filesRead: number;
  imported: number;
  equivalentDuplicates: number;
  conflictingDuplicates: number;
  inserted: number;
  replaced: number;
  unchanged: number;
  removed: number;
  retained: number;
  pruned: number;
  playerPowers: number;
  hiddenDependencies: number;
  petEntities: number;
  excludedEntities: number;
  errors: number;
  warnings: number;
  waivers: number;
  unsupportedExpressions: number;
  legacyMappings: number;
  resolvedLegacyMappings: number;
  intentionallyUnmappedLegacyMappings: number;
  unresolvedLegacyMappings: number;
  compatibilityOnlyRecords: number;
}

export interface PackageResult {
  path: string;
  sha256: string;
  length: number;
  packageVersion: string;
  sourceRevision: string;
  schemaVersion: number;
  developmentPackage: boolean;
}

export type DatabaseBuildOperation = "BuildUnsigned" | "SignCurrent" | "BuildAndSign";

export interface ReleaseArtifactDescriptor {
  provider: ProviderId;
  version: string;
  canonicalPath: string;
  archiveSha256: string;
  runtimeFingerprint: string;
}

export type ProviderPackageSigningStatus = "Ready" | "Missing" | "Stale" | "Invalid";
export interface ProviderPackageSigningState {
  provider: ProviderId;
  canonicalPath: string;
  status: ProviderPackageSigningStatus;
  canPromote: boolean;
  canTest: boolean;
  isRelease: boolean;
  packageVersion: string;
  packageSize: number;
  message: string;
}

export interface ProviderRunSummary {
  runId: string;
  provider: ProviderId;
  succeeded: boolean;
  cancelled: boolean;
  completedAtUtc: string;
  duration: string;
  counters: BuildCounters;
  package?: PackageResult;
  diagnosticCount: number;
  catalogCoverageCount: number;
  catalogCoverage?: CatalogCoverageSummary;
  releaseReadiness?: ReleaseReadinessSummary;
  releaseRequirements?: ReleaseRequirement[];
  databaseOutput?: DatabaseOutputSummary;
  differenceCounts: Record<string, number>;
}

export type DatabaseOutputOperation = "Created" | "Updated" | "Unchanged" | "Failed" | "Cancelled";
export interface DatabaseOutputSummary {
  operation: DatabaseOutputOperation;
  path: string;
  sha256: string;
  size: number;
  provider: ProviderId;
  packageVersion: string;
  issue: number;
  contentUnit: "Page" | "Volume";
  contentUnitNumber: number;
  databaseDate: string;
  sourceRevision: string;
  records: number;
  projections: number;
  added: number;
  changed: number;
  removed: number;
  developmentValidationPassed: boolean;
}

export interface ProviderDatabaseIdentityState {
  provider: ProviderId;
  issue: number;
  contentUnit?: "Page" | "Volume";
  contentUnitNumber: number;
  databaseVersion: string;
  databaseDate: string;
  proposedVersion: string;
  proposedDate: string;
  isComplete: boolean;
  validationMessage: string;
}

export interface ReleaseRequirement {
  id: string;
  title: string;
  explanation: string;
  resolutionLabel: string;
  resolutionRoute: "Overview" | "Diagnostics" | "Changes" | "Rules" | "CatalogCoverage" | "DatabaseOutput" | "BuildTranslations";
  blockingRelease: boolean;
  owner?: "Maintainer" | "CI";
}

export type ReleaseGateStatus =
  "Ready" | "Warning" | "Blocked" | "NotVerified" | "NotApplicable";

export interface ReleaseReadinessGate {
  status: ReleaseGateStatus;
  findings: number;
  message: string;
  ready: boolean;
}

export interface ReleaseReadinessSummary {
  playableData: ReleaseReadinessGate;
  sourceQuality: ReleaseReadinessGate;
  legacyCompatibility: ReleaseReadinessGate;
  catalogCoverage: ReleaseReadinessGate;
  packageRuntimeValidation: ReleaseReadinessGate;
  releaseReady: boolean;
}

export interface BuildSessionSummary {
  sessionId: string;
  parentSessionId: string;
  trigger: string;
  startedAtUtc: string;
  completedAtUtc?: string;
  selectedProviders: ProviderId[];
  providerRuns: ProviderRunSummary[];
}

export interface RunSelection {
  runIds: string[];
}

export interface BuildDiagnostic {
  severity: Severity;
  code: string;
  title: string;
  groupKey: string;
  fingerprint: string;
  message: string;
  provider: ProviderId;
  recordKey: string;
  sourcePath: string;
  sourceField: string;
  ruleId?: string;
  expectedSourceHash?: string;
  actualSourceHash?: string;
  contentCategory: string;
  dependencyPath: string;
  playableReachable: boolean;
  waived: boolean;
  waiverReason: string;
  suggestedResolution: string;
  impact:
    | "UnresolvedSourceAssociation"
    | "PlayableCalculation"
    | "PlayablePresentation"
    | "HiddenDependency"
    | "OutsideRetainedScope";
}

export interface DiagnosticSummary {
  total: number;
  matchingFilter: number;
  blockers: number;
  releaseGatesBlocked: number;
  releaseRequirementsRemaining?: number;
  warnings: number;
  information: number;
  waived: number;
  playableImpact: number;
  new: number;
  providersWithoutBaseline: number;
}

export interface DiagnosticGroupRow {
  groupId: string;
  provider: ProviderId;
  severity: Severity;
  code: string;
  groupKey: string;
  title: string;
  message: string;
  contentCategory: string;
  count: number;
  playableCount: number;
  newCount: number;
  waivedCount: number;
  unresolvedCount: number;
  sampleRecordKey: string;
}

export interface RecordDifference {
  key: string;
  recordKind: string;
  difference: "Added" | "Changed" | "Removed" | "Unchanged";
  summary: string;
}

export interface RuleAuditEntry {
  ruleId: string;
  kind:
    | "ProviderFact"
    | "SharedPlannerOverride"
    | "ProviderPlannerOverride"
    | "DiagnosticWaiver"
    | "PlannerStateFamily"
    | "LegacyPowersetAlias"
    | "LegacyMappingOverride"
    | "LegacyBuildTranslation"
    | "ImportRule"
    | "TransformRule"
    | "CompatibilityRule"
    | "ExclusionRule"
    | "StaticProjectionRule";
  status: "Applied" | "SupersededByOmni" | "Unused" | "Blocked" | "Incomplete";
  provider: ProviderId;
  scope: string;
  targetKey: string;
  ruleFile: string;
  sourcePath: string;
  expectedSourceHash: string;
  reason: string;
  diagnosticMessage?: string;
  semanticReference: string;
  temporaryFallback: boolean;
  recordsChanged: string[];
  affectedRecordCount?: number | null;
}

export type PlannerSurface =
  | "Unspecified"
  | "NormalPowerset"
  | "Inherent"
  | "Accolade"
  | "Prestige"
  | "Temporary"
  | "DayJob"
  | "Incarnate"
  | "FormState"
  | "Pet"
  | "Class"
  | "Power";

export type CatalogCoverageState =
  | "CatalogedSelectable"
  | "CatalogedDisplayOnly"
  | "CatalogedUnsupported"
  | "ReviewedExcluded"
  | "HiddenDependency"
  | "ClassifiedInternal"
  | "OutsidePlayerScope"
  | "CatalogOrphan"
  | "UnresolvedCandidate"
  | "AutomaticallyPlayable"
  | "DisabledProviderContent"
  | "PlannerIrrelevant"
  | "HistoricalSelectable"
  | "DiscoveredProviderCandidate"
  | "LegacyCompatibilityOnly";

export type CatalogClassificationReason =
  | "None" | "PlayablePlacement" | "CatalogSelection" | "CatalogFamilyPolicy"
  | "MechanicalDependency" | "DisabledIncarnateBranch" | "IncarnateStructural"
  | "PlannerIrrelevantReward" | "PlannerIrrelevantCostume" | "TestOrDevelopmentRecord" | "Placeholder"
  | "OutsidePlayerScope" | "UnresolvedPlayerCandidate" | "CatalogOrphan"
  | "HistoricalPickerPlacement" | "NotHistoricallySurfaced" | "NewSinceCoverageBaseline" | "LegacyCompatibility";

export type CatalogDisposition =
  | "None"
  | "Selectable"
  | "DisplayOnly"
  | "Unsupported"
  | "IntentionallyExcluded"
  | "DependencyOnly";
export type EditableCatalogDisposition = Exclude<
  CatalogDisposition,
  "None" | "DependencyOnly"
>;
export type CatalogAudience = "All" | "HeroSide" | "VillainSide";

export interface CatalogEvidence {
  kind:
    | "ServerSource"
    | "OfficialProviderDocumentation"
    | "RecordedLiveVerification"
    | "HistoricalMhd"
    | "OldMxd"
    | "OmniClient"
    | "MaintainerAnalysis";
  reference: string;
  revision: string;
  locator: string;
  note: string;
  isAcquisitionAuthoritative: boolean;
}

export interface CatalogCoverageRow {
  provider: ProviderId;
  key: string;
  recordKind: string;
  category: string;
  displayName: string;
  description: string;
  shortHelp: string;
  mechanicsSummary: string;
  groupKey: string;
  catalogEntryId: string;
  catalogFamilyId: string;
  reason: string;
  state: CatalogCoverageState;
  classificationReason: CatalogClassificationReason;
  disposition: CatalogDisposition;
  surface: PlannerSurface;
  audience: CatalogAudience;
  displayGroup?: string;
  order?: number;
  plannerCapability: string;
  sourcePath: string;
  sourceHash: string;
  dependencyPath: string;
  heuristicSignals: string[];
  contradictions: string[];
  evidence: CatalogEvidence[];
  releaseBlocking: boolean;
  releaseBlockingReason: string;
  retained: boolean;
}

export interface CatalogCoverageGroup {
  provider: ProviderId;
  groupKey: string;
  category: string;
  displayName: string;
  itemKeys: string[];
  catalogedCount: number;
  historicalSelectableCount: number;
  automaticallyPlayableCount: number;
  hiddenDependencyCount: number;
  legacyCompatibilityOnlyCount: number;
  discoveredProviderCandidateCount: number;
  disabledProviderContentCount: number;
  internalCount: number;
  plannerIrrelevantCount: number;
  outsideScopeCount: number;
  orphanCount: number;
  unresolvedCount: number;
  releaseBlocking: boolean;
}

export interface CatalogCoverageSummary {
  reviewStatus: "Draft" | "Complete";
  total: number;
  catalogedSelectable: number;
  catalogedDisplayOnly: number;
  catalogedUnsupported: number;
  reviewedExcluded: number;
  historicalSelectable: number;
  automaticallyPlayable: number;
  hiddenDependencies: number;
  legacyCompatibilityOnly: number;
  discoveredProviderCandidates: number;
  disabledProviderContent: number;
  classifiedInternal: number;
  plannerIrrelevant: number;
  outsidePlayerScope: number;
  catalogOrphans: number;
  unresolvedCandidates: number;
  releaseBlockers: number;
}

export interface ImportedPowerCategory {
  key: string;
  displayName: string;
  powersetCount: number;
  powerCount: number;
}

export interface ImportedPowerChoice {
  provider: ProviderId;
  key: string;
  sourceCategory: string;
  powersetKey: string;
  powersetName: string;
  displayName: string;
  internalName: string;
  sourcePath: string;
  sourceHash: string;
}

export interface CatalogDecisionEntry {
  targetKey: string;
  historicalTargetKey: string;
  groupKey: string;
  itemOverride: boolean;
  disposition: EditableCatalogDisposition;
  surface: PlannerSurface;
  audience: CatalogAudience;
  displayGroup?: string;
  order?: number;
  reason: string;
  evidence: CatalogEvidence[];
  stagedAtUtc: string;
}

export interface CatalogReviewBatch {
  batchId: string;
  provider: ProviderId;
  baseRunId: string;
  sourceRevision: string;
  status:
    | "Clean"
    | "Staged"
    | "AppliedAwaitingBuild"
    | "Applied"
    | "AppliedBuildFailed";
  dirtyCount: number;
  unresolvedCount: number;
  stale: boolean;
  message: string;
  decisions: CatalogDecisionEntry[];
}

export interface LegacyCompatibilityEntry {
  provider: ProviderId;
  kind: "Power" | "Enhancement" | "EnhancementSet";
  staticIndex?: number;
  legacyName: string;
  legacyFullName: string;
  originalTarget: string;
  status: "Resolved" | "IntentionallyUnmapped" | "Unresolved" | "NotApplicable";
  applicability:
    | "Unknown"
    | "BuildSerialized"
    | "PlannerSynthetic"
    | "DependencyOnlyNotSerialized"
    | "BuildReferenceTranslation";
  applicabilityEvidence: string;
  resolutionMethod:
    | "None"
    | "ReviewedOverride"
    | "ExactStableKey"
    | "ExactLegacyFullName"
    | "ReviewedProviderAlias"
    | "ExactCanonicalIdentity"
    | "PlannerIrrelevantOmission"
    | "ProviderBuildTranslation";
  targetDataKey: string;
  reason: string;
  sourceLine: number;
  snapshotHash: string;
}

export interface LegacySummary {
  total: number;
  retired: number;
  resolved: number;
  exact: number;
  reviewedCorrections: number;
  unavailable: number;
}

export interface LegacyReviewDecision {
  kind: "Power" | "Enhancement" | "EnhancementSet";
  staticIndex?: number;
  legacyName: string;
  legacyFullName: string;
  targetKey: string;
  intentionallyUnmapped: boolean;
  reason: string;
  stagedAtUtc: string;
}

export interface LegacyReviewBatch {
  batchId: string;
  provider: "Homecoming";
  baseRunId: string;
  status: "Clean" | "Staged" | "AppliedAwaitingBuild" | "AppliedBuildFailed";
  dirtyCount: number;
  unresolvedCount: number;
  stale: boolean;
  message: string;
  decisions: LegacyReviewDecision[];
}

export interface BuilderEvent {
  type: string;
  runId: string;
  correlationId: string;
  provider: ProviderId;
  timestamp?: string;
  stage?: string;
  progress?: number;
  message?: string;
  counters?: BuildCounters;
}

export interface ProviderResult extends ProviderRunSummary {
  sessionId: string;
  trigger: string;
  outputPath: string;
  startedAtUtc: string;
}

export interface ActionEligibility {
  visible: boolean;
  allowed: boolean;
  reason: string;
}

export interface DiagnosticDetail {
  runId: string;
  diagnostic: BuildDiagnostic;
  difference?: RecordDifference;
  rules: RuleAuditEntry[];
  normalizedRecord?: {
    key: string;
    kind: string;
    internalName: string;
    displayName: string;
    visibility: string;
    playable: boolean;
    reachable: boolean;
    plannerOnly: boolean;
    sourcePath: string;
    sourceHash: string;
    references: Array<{
      relation: string;
      targetKey: string;
      required: boolean;
    }>;
    requirementCount: number;
    conditionCount: number;
    propertyNames: string[];
  };
  sourceExcerpt: string;
  sourceHash: string;
  sourceAvailable: boolean;
  sourceComparison?: {
    available: boolean;
    message: string;
    reviewedDirectory?: string;
    reviewedHash?: string;
    currentHash?: string;
    changes?: Array<{ path: string; reviewed: string; current: string }>;
  } | null;
  packageAvailable: boolean;
  latest: boolean;
  actions: {
    hide: ActionEligibility;
    expose: ActionEligibility;
    waive: ActionEligibility;
  };
  navigation: {
    visible: boolean;
    label: string;
    view: ViewId | "";
    section?: "legacy";
  };
}

export interface PagedResult<T> {
  offset: number;
  limit: number;
  total: number;
  rows: T[];
}

export interface RuleDraft {
  id: string;
  sourceSessionId: string;
  provider: ProviderId;
  targetFile: string;
  before: string;
  after: string;
  draftKind?: "CatalogReviewBatch" | "LegacyReviewBatch" | "BuildTranslation";
}

export interface PowerCorrectionInspection {
  provider: ProviderId;
  key: string;
  displayName: string;
  sourcePath: string;
  sourceHash: string;
  generatedClickBuff: boolean;
  compiledClickBuff: boolean;
  clickBuffRuleId: string;
  plannerInputs: Array<{
    key: string;
    kind: string;
    source: PlannerInputRuleSnapshot;
    compiled: PlannerInputRuleSnapshot;
    ruleId: string;
  }>;
  effectGroups: Array<{
    selector: string;
    sourceIsPvp: string;
    compiledIsPvp: string;
    templateCount: number;
    ruleId: string;
  }>;
}

export interface PlannerInputRuleSnapshot {
  label: string;
  minimum: number;
  maximum: number;
  defaultValue: number;
  bindings: Array<{ kind: string; powerKey: string; sourceSelector: string }>;
}

export interface BuildTranslationTargetCategory {
  key: string;
  displayName: string;
  count: number;
}

export interface BuildTranslationTarget {
  key: string;
  kind: "Power" | "Enhancement" | "EnhancementSet";
  displayName: string;
  internalName: string;
  containerKey: string;
  visibility: string;
  selectable: boolean;
  sourcePath: string;
  category: string;
  className: string;
  containerName: string;
  variant: string;
  typeLabel: string;
  setName: string;
}

export interface BuildTranslationProvisionalEntry {
  id: string;
  kind: "Power" | "Enhancement" | "EnhancementSet";
  referenceType: "Index" | "Uid" | "Display";
  staticIndex?: number;
  legacyUid: string;
  legacyDisplayName: string;
  savedReference: string;
  sourceId: string;
  targetKey: string;
  reason: string;
  overrideExisting: boolean;
  remove: boolean;
}

export interface BuildTranslationIssue {
  id: string;
  code: "MissingTarget" | "ChangedMeaning" | "IndexConflict" | "AmbiguousDisplay" | "SourceGap";
  kind: "Power" | "Enhancement";
  sourceId: string;
  sourceHash: string;
  applicationVersion: string;
  databaseVersion: string;
  sourceKind: string;
  pairingProven: boolean;
  powerMhdHash: string;
  enhancementMhdHash: string;
  staticIndex: number;
  legacyUid: string;
  displayName: string;
  currentDataKey: string;
  currentDisplayName: string;
  suggestions: string[];
  reviewed: boolean;
  ambiguousDisplay: boolean;
}

export interface ScopedBuildTranslation {
  ruleId: string;
  sourceId: string;
  sourceHash: string;
  databaseVersion: string;
  kind: "Power" | "Enhancement";
  referenceType: "Index" | "Uid" | "Display";
  staticIndex?: number;
  legacyUid: string;
  legacyDisplayName: string;
  savedReference: string;
  savedContext: string;
  targetDataKey: string;
  intentionallyRetired: boolean;
  evidence: string;
  reason: string;
  targetIdentityHash: string;
}

export interface BuildTranslationBatchSnapshot {
  provider: ProviderId;
  runId: string;
  isStale: boolean;
  stagedCount: number;
  entries: BuildTranslationProvisionalEntry[];
}

export interface HistoricalTranslationSummary {
  provider: ProviderId;
  epochCount: number;
  sourceObservationCount: number;
  buildVersionAliasCount: number;
  earliestVersion: string;
  latestVersion: string;
  coversEarlierVersions: boolean;
}

export interface DashboardCommandError {
  code: string;
  commandType: string;
  requestId: string;
  userMessage: string;
  technicalMessage: string;
  logPath: string;
}

export interface PackageInspection {
  path: string;
  indexOrigin?: string;
  manifest: {
    schemaVersion: number;
    provider: ProviderId;
    packageVersion: string;
    sourceRevision: string;
    minimumApplicationVersion: string;
    developmentPackage: boolean;
  };
  length: number;
  sha256: string;
  valid: boolean;
  validationDiagnostics: Array<{
    severity: Severity;
    code: string;
    message: string;
  }>;
  staticPlannerProfile: {
    profileId: string;
    minimumEnemyRelativeLevel: number;
    maximumEnemyRelativeLevel: number;
    relativeLevelToHitCurve: Array<{
      relativeLevel: number;
      baseToHit: number;
    }>;
    appliesTargetAccuracyScaling: boolean;
    appliesTargetMagnitudeScaling: boolean;
    appliesTargetDurationScaling: boolean;
    appliesTeamSizeCombatBands: boolean;
  };
  recordCounts: Record<string, number>;
  enhancementIntegrity: {
    enhancements: number;
    sets: number;
    setMembers: number;
    effects: number;
    uniqueItems: number;
    mutexRestrictions: number;
    boostLinks: number;
    setBonusLinks: number;
    unresolvedRelationships: number;
  };
  projections: number;
  selectableProjections: number;
  multiPlacementPowers: number;
  projectionBreakdown: Record<string, { total: number; selectable: number; displayOrStructural: number }>;
  aliases: number;
  legacyMappings: number;
}

export interface Envelope<T = unknown> {
  protocolVersion: number;
  type: string;
  requestId: string;
  sessionId: string;
  runId: string;
  provider?: ProviderId;
  timestamp: string;
  payload: T;
}

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage(message: unknown): void;
        addEventListener(
          type: "message",
          listener: (event: MessageEvent) => void,
        ): void;
        removeEventListener(
          type: "message",
          listener: (event: MessageEvent) => void,
        ): void;
      };
    };
  }
}
