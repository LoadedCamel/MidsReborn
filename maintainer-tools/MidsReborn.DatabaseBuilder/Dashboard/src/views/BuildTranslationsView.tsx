import { useEffect, useRef, useState } from "react";
import { dashboardClient } from "../DashboardClient";
import type {
  BuildTranslationBatchSnapshot,
  BuildTranslationIssue,
  BuildTranslationProvisionalEntry,
  BuildTranslationTarget,
  BuildTranslationTargetCategory,
  HistoricalTranslationSummary,
  LegacyCompatibilityEntry,
  PagedResult,
  ProviderId,
  ScopedBuildTranslation,
} from "../protocol";
import { EmptyState } from "./DiagnosticsView";
import { ViewHeading } from "./OverviewView";

type TranslationKind = "Power" | "Enhancement" | "EnhancementSet";
type ReferenceType = "Index" | "Uid" | "Display";
type SourceRangeEntry = { id: string; applicationVersion: string; databaseVersion: string; pairingProven: boolean };

export function BuildTranslationsView({ providerScope, runByProvider, running, latestRunIds, onScope }: {
  providerScope: ProviderId | "All";
  runByProvider: Partial<Record<ProviderId, string>>;
  running: boolean;
  latestRunIds: string[];
  onScope: (provider: ProviderId) => void;
}) {
  const provider: ProviderId = providerScope === "All" ? (Object.keys(runByProvider)[0] as ProviderId | undefined) ?? "Homecoming" : providerScope;
  const runId = runByProvider[provider] ?? "";
  const latest = latestRunIds.includes(runId);
  const [entries, setEntries] = useState<LegacyCompatibilityEntry[]>([]);
  const [issues, setIssues] = useState<BuildTranslationIssue[]>([]);
  const [scopedEntries, setScopedEntries] = useState<ScopedBuildTranslation[]>([]);
  const [issueTotal, setIssueTotal] = useState(0);
  const [listMode, setListMode] = useState<"Issues" | "Compiled">("Issues");
  const [selectedIssue, setSelectedIssue] = useState<BuildTranslationIssue | null>(null);
  const [sourceRange, setSourceRange] = useState<SourceRangeEntry[]>([]);
  const [advanced, setAdvanced] = useState(false);
  const [sourceId, setSourceId] = useState("");
  const [legacyDisplayName, setLegacyDisplayName] = useState("");
  const [savedReference, setSavedReference] = useState("");
  const [entryTotal, setEntryTotal] = useState(0);
  const [batch, setBatch] = useState<BuildTranslationBatchSnapshot | null>(null);
  const [historicalSummary, setHistoricalSummary] = useState<HistoricalTranslationSummary | null>(null);
  const [showSnapshot, setShowSnapshot] = useState(false);
  const [listKind, setListKind] = useState<"All" | TranslationKind>("All");
  const [listSearch, setListSearch] = useState("");
  const [listOffset, setListOffset] = useState(0);
  const [kind, setKind] = useState<TranslationKind>("Power");
  const [referenceType, setReferenceType] = useState<ReferenceType>("Uid");
  const [staticIndex, setStaticIndex] = useState("");
  const [legacyUid, setLegacyUid] = useState("");
  const [reason, setReason] = useState("");
  const [overrideExisting, setOverrideExisting] = useState(false);
  const [editingId, setEditingId] = useState("");
  const [categories, setCategories] = useState<BuildTranslationTargetCategory[]>([]);
  const [category, setCategory] = useState("");
  const [search, setSearch] = useState("");
  const [targets, setTargets] = useState<BuildTranslationTarget[]>([]);
  const [targetTotal, setTargetTotal] = useState(0);
  const [selectedTarget, setSelectedTarget] = useState<BuildTranslationTarget | null>(null);
  const listRequest = useRef("");
  const issueRequest = useRef("");
  const rangeRequest = useRef("");
  const scopedRequest = useRef("");
  const batchQueryRequest = useRef("");
  const batchStageRequest = useRef("");
  const historicalSummaryRequest = useRef("");
  const categoryRequest = useRef("");
  const targetRequest = useRef("");

  useEffect(() => dashboardClient.subscribe(envelope => {
    if (envelope.type === "legacyCompatibilityPage" && envelope.requestId === listRequest.current) {
      const page = envelope.payload as PagedResult<LegacyCompatibilityEntry>;
      setEntries(page.rows); setEntryTotal(page.total);
    }
    if (envelope.type === "buildTranslationIssues" && envelope.requestId === issueRequest.current) {
      const page = envelope.payload as PagedResult<BuildTranslationIssue>;
      setIssues(page.rows); setIssueTotal(page.total);
    }
    if (envelope.type === "buildTranslationSourceRange" && envelope.requestId === rangeRequest.current)
      setSourceRange(envelope.payload as SourceRangeEntry[]);
    if (envelope.type === "scopedBuildTranslations" && envelope.requestId === scopedRequest.current) {
      setScopedEntries(envelope.payload as ScopedBuildTranslation[]);
    }
    if (envelope.type === "buildTranslationTargetCategories" && envelope.requestId === categoryRequest.current) {
      setCategories(envelope.payload as BuildTranslationTargetCategory[]);
    }
    if (envelope.type === "buildTranslationTargets" && envelope.requestId === targetRequest.current) {
      const page = envelope.payload as PagedResult<BuildTranslationTarget>;
      setTargets(page.rows); setTargetTotal(page.total);
    }
    if (envelope.type === "buildTranslationBatch" &&
        [batchQueryRequest.current, batchStageRequest.current].includes(envelope.requestId)) {
      setBatch(envelope.payload as BuildTranslationBatchSnapshot);
      if (envelope.requestId === batchStageRequest.current) resetEditor();
    }
    if (envelope.type === "historicalTranslationSummary" && envelope.requestId === historicalSummaryRequest.current) {
      setHistoricalSummary(envelope.payload as HistoricalTranslationSummary);
    }
  }), []);

  useEffect(() => {
    if (!runId) { setBatch(null); return; }
    batchQueryRequest.current = dashboardClient.send("queryBuildTranslationBatch", { runId, provider });
    scopedRequest.current = dashboardClient.send("queryScopedBuildTranslations", { runId, provider });
    historicalSummaryRequest.current = dashboardClient.send("queryHistoricalTranslationSummary", { runId, provider });
  }, [runId, provider]);

  useEffect(() => {
    if (!runId) { setEntries([]); setEntryTotal(0); return; }
    const timer = window.setTimeout(() => {
      listRequest.current = dashboardClient.send("queryLegacyCompatibility", {
        runId,
        method: showSnapshot ? null : "ProviderBuildTranslation",
        kind: listKind === "All" ? null : listKind,
        search: listSearch,
        offset: listOffset,
        limit: 200,
      });
    }, 150);
    return () => window.clearTimeout(timer);
  }, [runId, showSnapshot, listKind, listSearch, listOffset]);

  useEffect(() => {
    if (!runId || listMode !== "Issues") { setIssues([]); return; }
    const timer = window.setTimeout(() => {
      issueRequest.current = dashboardClient.send("queryBuildTranslationIssues", {
        runId, kind: listKind, search: listSearch, offset: listOffset, limit: 100,
      });
    }, 180);
    return () => window.clearTimeout(timer);
  }, [runId, listMode, listKind, listSearch, listOffset]);

  useEffect(() => setListOffset(0), [runId, showSnapshot, listKind, listSearch, listMode]);

  useEffect(() => {
    setSourceRange([]);
    if (!selectedIssue || !runId) return;
    rangeRequest.current = dashboardClient.send("queryBuildTranslationSourceRange", {
      runId, sourceId: selectedIssue.sourceId, kind: selectedIssue.kind,
      staticIndex: selectedIssue.staticIndex, legacyUid: selectedIssue.legacyUid,
      displayName: selectedIssue.displayName,
    });
  }, [runId, selectedIssue]);

  function selectIssue(issue: BuildTranslationIssue) {
    setAdvanced(false); setSelectedIssue(issue); setEditingId("");
    setKind(issue.kind); setReferenceType("Index"); setStaticIndex(String(issue.staticIndex));
    setLegacyUid(issue.legacyUid); setLegacyDisplayName(issue.displayName); setSavedReference(issue.displayName);
    setSourceId(issue.sourceId); setReason(""); setSelectedTarget(null);
    setSearch(issue.displayName);
  }

  useEffect(() => {
    setCategory(""); setSelectedTarget(null);
    if (!runId) { setCategories([]); return; }
    categoryRequest.current = dashboardClient.send("queryBuildTranslationTargetCategories", { runId, kind });
  }, [runId, kind]);

  useEffect(() => {
    if (!runId) { setTargets([]); return; }
    const timer = window.setTimeout(() => {
      targetRequest.current = dashboardClient.send("queryBuildTranslationTargets", {
        runId, kind, category, search, offset: 0, limit: 100,
      });
    }, 200);
    return () => window.clearTimeout(timer);
  }, [runId, kind, category, search]);

  function editEntry(entry: LegacyCompatibilityEntry) {
    setAdvanced(true); setSelectedIssue(null); setSourceId(""); setLegacyDisplayName(""); setSavedReference("");
    setEditingId("");
    setKind(entry.kind);
    setReferenceType(entry.staticIndex == null ? "Uid" : "Index");
    setStaticIndex(entry.staticIndex == null ? "" : String(entry.staticIndex));
    setLegacyUid(entry.legacyFullName);
    setReason(entry.reason || "Reviewed provider-specific character-build translation.");
    setOverrideExisting(true);
    setSelectedTarget(entry.targetDataKey ? {
      key: entry.targetDataKey, kind: entry.kind, displayName: entry.targetDataKey,
      internalName: entry.targetDataKey, containerKey: "", visibility: "", selectable: false,
      sourcePath: "", category: "", className: "", containerName: "", variant: "",
      typeLabel: "", setName: "",
    } : null);
  }

  function editScoped(entry: ScopedBuildTranslation) {
    setAdvanced(false); setSelectedIssue(null);
    setEditingId(entry.ruleId); setKind(entry.kind); setReferenceType(entry.referenceType);
    setStaticIndex(entry.staticIndex == null ? "" : String(entry.staticIndex));
    setLegacyUid(entry.legacyUid); setLegacyDisplayName(entry.legacyDisplayName);
    setSavedReference(entry.savedReference ?? "");
    setSourceId(entry.sourceId); setReason(entry.reason); setOverrideExisting(true);
    setSelectedTarget(entry.targetDataKey ? {
      key: entry.targetDataKey, kind: entry.kind, displayName: entry.targetDataKey,
      internalName: entry.targetDataKey, containerKey: "", visibility: "", selectable: false,
      sourcePath: "", category: "", className: "", containerName: "", variant: "",
      typeLabel: "", setName: "",
    } : null);
  }

  function stageScopedRemoval(entry: ScopedBuildTranslation) {
    batchStageRequest.current = dashboardClient.send("stageBuildTranslation", {
      runId, provider, id: entry.ruleId, kind: entry.kind, referenceType: entry.referenceType,
      staticIndex: entry.staticIndex ?? null, legacyUid: entry.legacyUid,
      legacyDisplayName: entry.legacyDisplayName, savedReference: entry.savedReference,
      sourceId: entry.sourceId,
      reason: `Remove reviewed rule ${entry.ruleId}.`, overrideExisting: true, remove: true,
    });
  }

  function editProvisional(entry: BuildTranslationProvisionalEntry) {
    if (entry.remove) return;
    setEditingId(entry.id);
    setAdvanced(!entry.sourceId); setSelectedIssue(null);
    setSourceId(entry.sourceId); setLegacyDisplayName(entry.legacyDisplayName);
    setSavedReference(entry.savedReference ?? "");
    setKind(entry.kind);
    setReferenceType(entry.referenceType);
    setStaticIndex(entry.staticIndex == null ? "" : String(entry.staticIndex));
    setLegacyUid(entry.legacyUid);
    setReason(entry.reason);
    setOverrideExisting(entry.overrideExisting);
    setSelectedTarget({
      key: entry.targetKey, kind: entry.kind, displayName: entry.targetKey,
      internalName: entry.targetKey, containerKey: "", visibility: "", selectable: false,
      sourcePath: "", category: "", className: "", containerName: "", variant: "",
      typeLabel: "", setName: "",
    });
  }

  function resetEditor() {
    setEditingId(""); setStaticIndex(""); setLegacyUid(""); setReason("");
    setSelectedIssue(null); setSourceId(""); setLegacyDisplayName(""); setSavedReference("");
    setOverrideExisting(false); setSelectedTarget(null);
  }

  function stage() {
    if (!selectedTarget) return;
    batchStageRequest.current = dashboardClient.send("stageBuildTranslation", {
      runId, provider, id: editingId, kind, referenceType,
      staticIndex: referenceType === "Index" ? Number(staticIndex) : null,
      legacyUid, legacyDisplayName, savedReference, sourceId,
      targetKey: selectedTarget.key, reason, overrideExisting,
    });
  }

  function stageOverrideRemoval(entry: LegacyCompatibilityEntry) {
    batchStageRequest.current = dashboardClient.send("stageBuildTranslation", {
      runId, provider, kind: entry.kind,
      referenceType: entry.staticIndex == null ? "Uid" : "Index",
      staticIndex: entry.staticIndex ?? null,
      legacyUid: entry.legacyFullName,
      targetKey: "",
      reason: "Remove this provider override from the character-build translation table.",
      overrideExisting: true,
      remove: true,
    });
  }

  const valid = Boolean(runId && latest && !running && (referenceType === "Display" ? savedReference.trim() : legacyUid.trim()) && reason.trim() && selectedTarget &&
    (advanced || sourceId) &&
    (referenceType !== "Index" || /^\d+$/.test(staticIndex)));
  const provisionalEntries = (batch?.entries ?? []).filter(item =>
    (listKind === "All" || item.kind === listKind) &&
    (!listSearch.trim() || [item.legacyUid, item.targetKey, item.reason, item.staticIndex?.toString() ?? ""]
      .some(value => value.toLowerCase().includes(listSearch.trim().toLowerCase()))));
  const compiledEntries = entries.filter(entry => !(batch?.entries ?? []).some(item =>
    item.kind === entry.kind && item.legacyUid.toLowerCase() === entry.legacyFullName.toLowerCase() &&
    (item.referenceType === "Index" ? item.staticIndex === entry.staticIndex : entry.staticIndex == null)));

  return <section className="view translations-view">
    <ViewHeading eyebrow="Character build compatibility" title="Build Translations"
      description="Review historical source evidence, then map a saved-build reference to an exact retained record. Suggestions are never approved automatically." />
    <div className="toolbar panel">
      <label>Provider<select value={provider} onChange={event => onScope(event.target.value as ProviderId)}>
        <option>Homecoming</option><option>Rebirth</option><option>Thunderspy</option>
      </select></label>
      <label className="check-row"><input type="checkbox" checked={showSnapshot} onChange={event => setShowSnapshot(event.target.checked)} />
        <span>Show embedded/history entries<small>Immutable snapshot rows and versioned historical layouts are read-only context.</small></span>
      </label>
    </div>
    {historicalSummary && historicalSummary.epochCount > 0 && <div className="notice-banner historical-translation-summary">
      <strong>Historical index coverage:</strong> {historicalSummary.epochCount.toLocaleString()} distinct database layout{historicalSummary.epochCount === 1 ? "" : "s"}
      {" · "}{historicalSummary.sourceObservationCount.toLocaleString()} release/revision observations
      {" · "}{historicalSummary.buildVersionAliasCount.toLocaleString()} recognized build-version labels
      <small>{historicalSummary.earliestVersion} through {historicalSummary.latestVersion}
        {historicalSummary.coversEarlierVersions ? `; older builds use the ${historicalSummary.earliestVersion} layout only when its index identity is unambiguous.` : "."}</small>
    </div>}
    {!runId ? <EmptyState title="Build this provider first" text="Translations are verified against retained records in the latest provider database." /> :
    <div className="split-workspace translation-split">
      <section className="panel list-pane">
        <div className="section-heading"><div><p className="eyebrow">Historical review</p><h2>{listMode === "Issues" ? `${issueTotal.toLocaleString()} issues` : `${(entryTotal + scopedEntries.length).toLocaleString()} compiled`} · {(batch?.stagedCount ?? 0).toLocaleString()} provisional</h2></div></div>
        {(batch?.stagedCount ?? 0) > 0 && <div className={batch?.isStale ? "translation-batch-banner stale" : "translation-batch-banner"}>
          <div><strong>{batch?.stagedCount} provisional change{batch?.stagedCount === 1 ? "" : "s"}</strong>
            <small>{batch?.isStale ? "This batch is stale and must be discarded." : "Validated in memory only. YAML and the database are unchanged until final approval."}</small></div>
          <div className="inline-actions">
            <button className="button secondary" disabled={running} onClick={() => {
              batchStageRequest.current = dashboardClient.send("discardBuildTranslationBatch", { runId, provider });
            }}>Discard all</button>
            <button className="button primary" disabled={running || batch?.isStale} onClick={() =>
              dashboardClient.send("prepareBuildTranslationBatch", { runId, provider })}>Review combined YAML and rebuild once</button>
          </div>
        </div>}
        <div className="inline-actions translation-list-modes" role="group" aria-label="Translation list">
          <button className={listMode === "Issues" ? "button primary" : "button secondary"} onClick={() => setListMode("Issues")}>Issues to review</button>
          <button className={listMode === "Compiled" ? "button primary" : "button secondary"} onClick={() => setListMode("Compiled")}>Compiled lookup</button>
        </div>
        <div className="form-grid two-column translation-list-filters">
          <label>Record type<select value={listKind} onChange={event => setListKind(event.target.value as "All" | TranslationKind)}>
            <option value="All">All record types</option><option>Power</option><option>Enhancement</option><option value="EnhancementSet">Enhancement Set</option>
          </select></label>
          <label>Find old or current identity<input value={listSearch} onChange={event => setListSearch(event.target.value)} placeholder="UID, display, source, index, or target" /></label>
        </div>
        {listMode === "Issues" ? <div className="translation-table" aria-label="Historical translation issues">
          {issues.length === 0 ? <EmptyState title="No matching issues" text="Try another source or identity. Unproven references remain unresolved." /> :
            issues.map(issue => <button key={issue.id} className={`translation-row translation-issue ${selectedIssue?.id === issue.id ? "selected" : ""}`} onClick={() => selectIssue(issue)}>
              <span><strong>{issue.displayName}</strong><small>{issue.legacyUid}</small>
                <small>{issue.kind} · #{issue.staticIndex} · {issue.code}{issue.ambiguousDisplay ? " · ambiguous display-only" : ""}</small></span>
              <span><strong>{issue.applicationVersion} · DB {issue.databaseVersion}</strong>
                <small>{issue.sourceKind}{issue.pairingProven ? "" : " · pairing unproven"}</small>
                <small>Same UID now: {issue.currentDisplayName || "absent"}{issue.reviewed ? " · reviewed" : ""}</small></span>
            </button>)}
        </div> : <>
        <div className="translation-table">
          {(provisionalEntries.length > 0 || compiledEntries.length > 0) && <div className="translation-table-heading" aria-hidden="true">
            <span>Old build reference</span><span>Snapshot target → current database</span>
          </div>}
          {provisionalEntries.map(entry => <div className="translation-row provisional-translation-row" key={`provisional:${entry.id}`}>
            <span><span className="legacy-reference-heading"><strong>{entry.legacyUid}</strong>
              <span className="reference-badge-group"><small className="reference-badge provisional">Provisional</small>
                <small className={entry.staticIndex == null ? "reference-badge uid" : "reference-badge index"}>
                  {entry.staticIndex == null ? "UID / name" : `Static index #${entry.staticIndex}`}</small></span></span>
              <small>{entry.kind}</small></span>
            <span><strong>{entry.remove ? "Will remove this provider override" : "Will resolve to the selected current record"}</strong>
              <small><b>Current target:</b> {entry.remove ? "Removed after final approval" : entry.targetKey}</small>
              <small>{entry.reason}</small><span className="provisional-actions">
                {!entry.remove && <button className="button secondary" onClick={() => editProvisional(entry)}>Edit</button>}
                <button className="button danger" onClick={() => {
                  batchStageRequest.current = dashboardClient.send("removeStagedBuildTranslation", { runId, provider, provisionalId: entry.id });
                }}>{entry.remove ? "Undo removal" : "Discard provisional"}</button>
              </span></span>
          </div>)}
          {scopedEntries.filter(entry =>
            (listKind === "All" || entry.kind === listKind) &&
            (!listSearch.trim() || `${entry.legacyUid} ${entry.legacyDisplayName} ${entry.sourceId} ${entry.targetDataKey}`.toLowerCase().includes(listSearch.trim().toLowerCase()))
          ).map(entry => <div className="translation-row" key={entry.ruleId}>
            <span><strong>{entry.legacyDisplayName || entry.legacyUid}</strong>
              <small>{entry.referenceType === "Display" ? `Saved as: ${entry.savedReference}` : entry.legacyUid} · {entry.referenceType}{entry.staticIndex == null ? "" : ` #${entry.staticIndex}`}</small>
              <small>{entry.sourceId} · DB {entry.databaseVersion}</small></span>
            <span><strong>{entry.intentionallyRetired ? "Intentionally retired" : entry.targetDataKey}</strong>
              <small>{entry.reason}</small>
              <span className="provisional-actions"><button className="button secondary" onClick={() => editScoped(entry)}>Edit reviewed rule</button>
                <button className="button danger" onClick={() => stageScopedRemoval(entry)}>Remove reviewed rule</button></span></span>
          </div>)}
          {compiledEntries.length === 0 && provisionalEntries.length === 0 ? <EmptyState title="No provider overrides" text="Add an indexed or UID translation using the editor." /> : compiledEntries.map(entry =>
            <div className="translation-row" key={`${entry.kind}|${entry.staticIndex ?? "uid"}|${entry.legacyFullName}`}>
              <span>
                <span className="legacy-reference-heading">
                  <strong>{entry.legacyFullName || entry.legacyName}</strong>
                  <small className={entry.staticIndex == null ? "reference-badge uid" : "reference-badge index"}>
                    {entry.staticIndex == null ? "UID / name" : `Static index #${entry.staticIndex}`}
                  </small>
                </span>
                <small>{entry.kind} · Legacy name: {entry.legacyName || "Not supplied"}</small>
              </span>
              <span>
                <span className="translation-resolution-heading">
                  <strong>{compatibilityStatusLabel(entry)}</strong>
                  <small className={`resolution-badge ${entry.status.toLowerCase()}`}>{entry.status}</small>
                </span>
                <small><b>Snapshot target:</b> {entry.originalTarget || "Not supplied"}</small>
                <small><b>Current target:</b> {entry.targetDataKey || "No current target"}</small>
                {entry.reason && <small className="translation-reason">{entry.reason}</small>}
                {entry.resolutionMethod === "ProviderBuildTranslation" && <span className="provisional-actions">
                  <button className="button secondary" onClick={() => editEntry(entry)}>Edit override</button>
                  <button className="button danger" onClick={() => stageOverrideRemoval(entry)}>Remove override</button>
                </span>}
              </span>
            </div>)}
        </div>
        {entryTotal > 200 && <div className="pager-row">
          <button className="button secondary" disabled={listOffset === 0} onClick={() => setListOffset(Math.max(0, listOffset - 200))}>Previous</button>
          <span>{listOffset + 1}–{Math.min(listOffset + entries.length, entryTotal)} of {entryTotal.toLocaleString()}</span>
          <button className="button secondary" disabled={listOffset + entries.length >= entryTotal} onClick={() => setListOffset(listOffset + 200)}>Next</button>
        </div>}
        </>}
        {listMode === "Issues" && issueTotal > 100 && <div className="pager-row">
          <button className="button secondary" disabled={listOffset === 0} onClick={() => setListOffset(Math.max(0, listOffset - 100))}>Previous</button>
          <span>{listOffset + 1}–{Math.min(listOffset + issues.length, issueTotal)} of {issueTotal.toLocaleString()}</span>
          <button className="button secondary" disabled={listOffset + issues.length >= issueTotal} onClick={() => setListOffset(listOffset + 100)}>Next</button>
        </div>}
      </section>
      <section className="panel detail-pane translation-editor">
        <p className="eyebrow">{editingId ? "Edit provisional translation" : sourceId ? "Review historical issue" : "Advanced evidence entry"}</p>
        {!sourceId && !advanced && <div className="notice-banner">Select an issue on the left to review its exact source and choose a target.
          <button className="button secondary" onClick={() => setAdvanced(true)}>Advanced: edit unscoped override</button></div>}
        {sourceId && <div className="translation-source-evidence">
          <strong>Historical source · {selectedIssue?.applicationVersion ?? sourceId}</strong>
          <small>Database {selectedIssue?.databaseVersion ?? "from selected source"} · {selectedIssue?.sourceKind ?? "reviewed source"}
            {selectedIssue && !selectedIssue.pairingProven ? " · application/database pairing unproven" : ""}</small>
          <small>Old: {legacyUid} · {legacyDisplayName} · index #{staticIndex}</small>
          <small>Current same-UID record: {selectedIssue?.currentDisplayName || "not present"}</small>
          {selectedIssue && <small>Possible targets (not approved): {selectedIssue.suggestions.join("; ") || "none"}</small>}
          {selectedIssue && <small title={`${selectedIssue.powerMhdHash} / ${selectedIssue.enhancementMhdHash}`}>MHD evidence: I12 {selectedIssue.powerMhdHash.slice(0, 16)}… · EnhDB {selectedIssue.enhancementMhdHash.slice(0, 16)}…</small>}
          {selectedIssue && <small>Reviewed scope: {sourceRange.length ? sourceRange.map(item => `${item.applicationVersion} (DB ${item.databaseVersion})`).join(" · ") : "Checking unchanged historical identities…"}</small>}
        </div>}
        <h2>Old build reference</h2>
        <div className="form-grid two-column">
          <label>Record type<select value={kind} disabled={Boolean(sourceId)} onChange={event => setKind(event.target.value as TranslationKind)}>
            <option>Power</option><option>Enhancement</option><option value="EnhancementSet">Enhancement Set</option>
          </select></label>
          <label>Reference stored by old build<select value={referenceType} onChange={event => setReferenceType(event.target.value as ReferenceType)}>
            <option value="Uid">UID / name</option><option value="Index">Static index</option>
            {kind === "Enhancement" && sourceId && <option value="Display">Display-only enhancement</option>}
          </select></label>
          {referenceType === "Index" && <label>Old static index<input type="number" min="0" value={staticIndex} readOnly={Boolean(sourceId)} onChange={event => setStaticIndex(event.target.value)} /></label>}
          {referenceType !== "Display" && <label className={referenceType === "Index" ? "" : "span-two"}>Old exact UID<input value={legacyUid} readOnly={Boolean(sourceId)} onChange={event => setLegacyUid(event.target.value)} placeholder="Pool.Flight.Afterburner" /></label>}
          {referenceType === "Display" && <label className="span-two">Exact enhancement text saved by the build<input value={savedReference} onChange={event => setSavedReference(event.target.value)} placeholder="Invention: Run Speed" />
            <small>The historical database display is shown above; use actual serialized build evidence for this value.</small></label>}
        </div>
        <h2>Current provider target</h2>
        <div className="form-grid two-column">
          <label>Category<select value={category} onChange={event => setCategory(event.target.value)}><option value="">All categories</option>
            {categories.map(item => <option value={item.key} key={item.key}>{item.displayName} ({item.count})</option>)}</select></label>
          <label>Search<input value={search} onChange={event => setSearch(event.target.value)} placeholder="Power, enhancement, set, or stable key" /></label>
        </div>
        {!category && <p className="field-help">Names can repeat across archetypes and enhancement variants. Use the class, powerset or set, and Attuned/Superior labels to choose the exact current record.</p>}
        <div className="target-picker" aria-label="Current provider targets">
          {targets.map(target => <button key={target.key} className={selectedTarget?.key === target.key ? "selected" : ""} onClick={() => setSelectedTarget(target)}>
            <span><strong>{target.displayName}</strong><TargetQualifiers target={target} /><small title={target.internalName}>{target.internalName}</small></span>
            <span><code title={target.key}>{target.key}</code><small>{target.selectable ? "Selectable" : target.visibility}</small></span>
          </button>)}
          {targets.length === 0 && <p className="muted">No retained {kind.toLowerCase()} targets match this filter.</p>}
        </div>
        <p className="muted">Showing {targets.length.toLocaleString()} of {targetTotal.toLocaleString()} matching retained records.</p>
        {selectedTarget && <div className="selected-target"><strong>Selected:</strong> {selectedTarget.displayName}<TargetQualifiers target={selectedTarget} /><code>{selectedTarget.key}</code></div>}
        <label>Why this translation is required<textarea rows={3} value={reason} onChange={event => setReason(event.target.value)} placeholder="Provider rename, replacement, or compatibility reason" /></label>
        <label className="check-row"><input type="checkbox" checked={overrideExisting} onChange={event => setOverrideExisting(event.target.checked)} />
          <span>Override an existing exact entry<small>Required only when replacing the same provider UID/index translation or an embedded Homecoming row.</small></span></label>
        {!latest && <p className="notice-banner">Historical runs are read-only. Select Latest provider results.</p>}
        <button className="button primary wide" disabled={!valid || batch?.isStale} onClick={stage}>{editingId ? "Update provisional translation" : "Stage provisional translation"}</button>
        <p className="muted">Staging validates this mapping and adds it to the provisional lookup. It does not write YAML or rebuild the database.</p>
        <p className="muted">Afterburner slot/power refunds and other behavioral migrations remain Mids runtime behavior; this table only resolves identities.</p>
      </section>
    </div>}
  </section>;
}

function TargetQualifiers({ target }: { target: BuildTranslationTarget }) {
  const labels = [target.className, target.containerName, target.setName, target.variant, target.typeLabel]
    .filter((value, index, all) => Boolean(value) && all.indexOf(value) === index);
  if (labels.length === 0) return null;
  return <span className="target-qualifiers" aria-label="Record qualifiers">
    {labels.map(label => <small className="target-qualifier" key={label}>{label}</small>)}
  </span>;
}

function compatibilityStatusLabel(entry: LegacyCompatibilityEntry) {
  switch (entry.status) {
    case "Resolved": return "Resolved to a current record";
    case "NotApplicable": return "Not serialized by character builds";
    case "IntentionallyUnmapped": return "Retired without a current replacement";
    default: return "Snapshot target is missing from this database";
  }
}
