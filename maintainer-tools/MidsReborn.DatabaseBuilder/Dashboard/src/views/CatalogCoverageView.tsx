import { useEffect, useMemo, useRef, useState } from "react";
import { useVirtualizer } from "@tanstack/react-virtual";
import { dashboardClient } from "../DashboardClient";
import type {
  CatalogAudience,
  CatalogCoverageGroup,
  CatalogCoverageRow,
  CatalogCoverageState,
  CatalogCoverageSummary,
  CatalogEvidence, EditableCatalogDisposition,
  CatalogReviewBatch,
  ImportedPowerCategory,
  ImportedPowerChoice,
  PagedResult,
  PlannerSurface,
  ProviderId
} from "../protocol";
import { EmptyState } from "./DiagnosticsView";
import { ViewHeading } from "./OverviewView";

const emptySummary: CatalogCoverageSummary = {
  reviewStatus: "Draft", total: 0, catalogedSelectable: 0, catalogedDisplayOnly: 0,
  catalogedUnsupported: 0, reviewedExcluded: 0, historicalSelectable: 0, hiddenDependencies: 0,
  legacyCompatibilityOnly: 0, discoveredProviderCandidates: 0,
  automaticallyPlayable: 0, disabledProviderContent: 0, plannerIrrelevant: 0,
  classifiedInternal: 0, outsidePlayerScope: 0, catalogOrphans: 0,
  unresolvedCandidates: 0, releaseBlockers: 0
};

const surfaces: PlannerSurface[] = ["Accolade", "Prestige", "Temporary", "DayJob", "Incarnate", "Inherent", "NormalPowerset", "FormState", "Pet", "Class", "Power"];
const evidenceKinds: CatalogEvidence["kind"][] = ["ServerSource", "OfficialProviderDocumentation", "RecordedLiveVerification", "HistoricalMhd", "OldMxd", "OmniClient", "MaintainerAnalysis"];

interface DecisionEditor {
  disposition: EditableCatalogDisposition;
  historicalTargetKey: string;
  replacementTargetKey: string;
  surface: PlannerSurface;
  audience: CatalogAudience;
  displayGroup: string;
  order: number;
  reason: string;
  evidenceKind: CatalogEvidence["kind"];
  evidenceReference: string;
  evidenceRevision: string;
  evidenceLocator: string;
  evidenceNote: string;
}

export function CatalogCoverageView({ providerScope, runByProvider, running, latestRunIds, onScope }: {
  providerScope: ProviderId | "All";
  runByProvider: Partial<Record<ProviderId, string>>;
  running: boolean;
  latestRunIds: string[];
  onScope: (provider: ProviderId) => void;
}) {
  const provider: ProviderId = providerScope === "All" ? (Object.keys(runByProvider)[0] as ProviderId ?? "Homecoming") : providerScope;
  const runId = runByProvider[provider] ?? "";
  const [groups, setGroups] = useState<CatalogCoverageGroup[]>([]);
  const [total, setTotal] = useState(0);
  const [summary, setSummary] = useState<CatalogCoverageSummary>(emptySummary);
  const [batch, setBatch] = useState<CatalogReviewBatch | null>(null);
  const [selected, setSelected] = useState<CatalogCoverageGroup | null>(null);
  const [items, setItems] = useState<CatalogCoverageRow[]>([]);
  const [itemTotal, setItemTotal] = useState(0);
  const [selectedItem, setSelectedItem] = useState<CatalogCoverageRow | null>(null);
  const [category, setCategory] = useState("All");
  const [coverage, setCoverage] = useState<"All" | "ReviewRequired" | CatalogCoverageState>("ReviewRequired");
  const [search, setSearch] = useState("");
  const [editor, setEditor] = useState<DecisionEditor>(() => newEditor());
  const [localChoices, setLocalChoices] = useState<Map<string, DecisionEditor>>(() => new Map());
  const [categoryStaging, setCategoryStaging] = useState(false);
  const [directStaging, setDirectStaging] = useState(false);
  const [directStageError, setDirectStageError] = useState("");
  const [categoryStageError, setCategoryStageError] = useState("");
  const groupRequest = useRef(""); const summaryRequest = useRef(""); const batchRequest = useRef(""); const itemRequest = useRef("");
  const categoryStageRequest = useRef(""); const categoryStageKeys = useRef<string[]>([]);
  const directStageRequest = useRef(""); const directStageKey = useRef("");
  const groupLoading = useRef(false); const itemLoading = useRef(false);
  const listRef = useRef<HTMLDivElement>(null); const itemListRef = useRef<HTMLDivElement>(null);

  useEffect(() => dashboardClient.subscribe(envelope => {
    if (envelope.type === "catalogCoverageGroupsPage" && envelope.requestId === groupRequest.current) {
      const page = envelope.payload as PagedResult<CatalogCoverageGroup>;
      setGroups(current => page.offset === 0 ? page.rows : dedupeGroups([...current, ...page.rows]));
      setTotal(page.total); groupLoading.current = false;
    }
    if (envelope.type === "catalogCoverageSummary" && envelope.requestId === summaryRequest.current) setSummary(envelope.payload as CatalogCoverageSummary);
    if (envelope.type === "catalogReviewBatch" && (!envelope.runId || envelope.runId === runId)) {
      setBatch(envelope.payload as CatalogReviewBatch);
      if (envelope.requestId === categoryStageRequest.current) {
        const stagedKeys = new Set(categoryStageKeys.current);
        setLocalChoices(current => new Map([...current].filter(([key]) => !stagedKeys.has(key))));
        setCategoryStaging(false);
        setCategoryStageError("");
        categoryStageRequest.current = ""; categoryStageKeys.current = [];
      }
      if (envelope.requestId === directStageRequest.current) {
        const stagedKey = directStageKey.current;
        setLocalChoices(current => { const next = new Map(current); next.delete(stagedKey); return next; });
        setDirectStaging(false);
        directStageRequest.current = ""; directStageKey.current = "";
        dashboardClient.send("prepareCatalogReviewBatch", { runId, provider });
      }
    }
    if (envelope.type === "commandError" && envelope.requestId === categoryStageRequest.current) {
      const payload = envelope.payload as { userMessage?: string; message?: string };
      setCategoryStaging(false);
      setCategoryStageError(payload.userMessage || payload.message || "The category choices could not be staged.");
      categoryStageRequest.current = ""; categoryStageKeys.current = [];
    }
    if (envelope.type === "commandError" && envelope.requestId === directStageRequest.current) {
      const payload = envelope.payload as { userMessage?: string; message?: string };
      setDirectStageError(payload.userMessage || payload.message || "The power decision could not be staged.");
      setDirectStaging(false);
      directStageRequest.current = ""; directStageKey.current = "";
    }
    if (envelope.type === "catalogCoverageItemsPage" && envelope.requestId === itemRequest.current) {
      const page = envelope.payload as PagedResult<CatalogCoverageRow>;
      setItems(current => page.offset === 0 ? page.rows : dedupeItems([...current, ...page.rows]));
      setItemTotal(page.total); itemLoading.current = false;
    }
  }), [runId]);

  const query = useMemo(() => ({
    runId,
    provider,
    category: category === "All" ? "" : category,
    state: coverage === "All" || coverage === "ReviewRequired" ? null : coverage,
    releaseBlocking: coverage === "ReviewRequired" ? true : null,
    search,
    offset: 0,
    limit: 200
  }), [runId, provider, category, coverage, search]);
  useEffect(() => {
    setLocalChoices(new Map());
    setCategoryStaging(false);
    setDirectStaging(false);
    setDirectStageError("");
    setCategoryStageError("");
    categoryStageRequest.current = ""; categoryStageKeys.current = [];
    directStageRequest.current = ""; directStageKey.current = "";
  }, [runId, provider]);
  useEffect(() => {
    setGroups([]); setTotal(0); setSelected(null); setSelectedItem(null); setItems([]);
    if (!runId) return;
    const timer = window.setTimeout(() => {
      groupRequest.current = dashboardClient.send("queryCatalogCoverageGroups", query);
    }, 220);
    return () => window.clearTimeout(timer);
  }, [query]);
  useEffect(() => {
    setBatch(null); setSummary(emptySummary);
    if (!runId) return;
    const timer = window.setTimeout(() => {
      summaryRequest.current = dashboardClient.send("queryCatalogCoverageSummary", { runId, provider });
      batchRequest.current = dashboardClient.send("queryCatalogReviewBatch", { runId, provider });
    }, 220);
    return () => window.clearTimeout(timer);
  }, [runId, provider]);

  const virtualizer = useVirtualizer({ count: groups.length, getScrollElement: () => listRef.current, estimateSize: () => 82, overscan: 10 });
  const itemVirtualizer = useVirtualizer({ count: items.length, getScrollElement: () => itemListRef.current, estimateSize: () => 96, overscan: 8 });
  const staged = useMemo(() => new Map(batch?.decisions.map(row => [`${row.itemOverride ? "item" : "group"}|${row.historicalTargetKey || row.targetKey}`, row]) ?? []), [batch]);
  const historical = Boolean(runId) && !latestRunIds.includes(runId);
  const blocked = running || directStaging || !runId || historical || Boolean(batch?.stale);
  const canDiscardStale = !running && Boolean(runId) && !historical && Boolean(batch?.dirtyCount);

  function loadMoreGroups() {
    if (groupLoading.current || groups.length >= total) return;
    groupLoading.current = true;
    groupRequest.current = dashboardClient.send("queryCatalogCoverageGroups", { ...query, offset: groups.length });
  }
  function loadMoreItems() {
    if (!selected || itemLoading.current || items.length >= itemTotal) return;
    itemLoading.current = true;
    itemRequest.current = dashboardClient.send("queryCatalogCoverageItems", { runId, provider, groupKey: selected.groupKey, state: coverage === "All" || coverage === "ReviewRequired" ? null : coverage, releaseBlocking: coverage === "ReviewRequired" ? true : null, search, offset: items.length, limit: 200 });
  }
  function selectGroup(row: CatalogCoverageGroup) {
    setSelected(row); setSelectedItem(null); setItems([]); setItemTotal(0); setEditor(newEditor(row));
    setCategoryStageError("");
    itemRequest.current = dashboardClient.send("queryCatalogCoverageItems", { runId, provider, groupKey: row.groupKey, state: coverage === "All" || coverage === "ReviewRequired" ? null : coverage, releaseBlocking: coverage === "ReviewRequired" ? true : null, search, offset: 0, limit: 200 });
  }
  function selectItem(row: CatalogCoverageRow) {
    setSelectedItem(row);
    setDirectStageError("");
    const stagedDecision = staged.get(`item|${row.key}`);
    setEditor(localChoices.get(row.key) ?? (stagedDecision ? editorFromDecision(stagedDecision, row) : newEditor(row)));
  }
  function chooseItem(row: CatalogCoverageRow, disposition: "Selectable" | "IntentionallyExcluded") {
    const next = applyDisposition(localChoices.get(row.key) ?? newEditor(row), disposition, row);
    setLocalChoices(current => new Map(current).set(row.key, next));
    if (selectedItem?.key === row.key) setEditor(next);
  }
  function updateSelectedEditor(next: DecisionEditor) {
    setEditor(next);
    if (selectedItem && localChoices.has(selectedItem.key))
      setLocalChoices(current => new Map(current).set(selectedItem.key, next));
  }
  function stageCategory() {
    if (!selected) return;
    const keys = new Set(selected.itemKeys);
    const rows = new Map(items.map(row => [row.key, row]));
    const choices = [...localChoices].filter(([key, choice]) => keys.has(key) && isChoiceReady(choice, rows.get(key)));
    if (choices.length === 0) return;
    const decisions = choices.map(([key, choice]) => decisionPayload(runId, selected.groupKey, key, choice, rows.get(key)));
    categoryStageKeys.current = choices.map(([key]) => key);
    setCategoryStaging(true);
    setCategoryStageError("");
    categoryStageRequest.current = dashboardClient.send("stageCatalogDecisions", { runId, groupKey: selected.groupKey, decisions });
  }
  function reviewSelectedChoice() {
    if (!selected || !selectedItem || !localChoices.has(selectedItem.key) || blocked || directStaging) return;
    if (!isChoiceReady(editor, selectedItem)) return;
    setCategoryStageError("");
    setDirectStageError("");
    setDirectStaging(true);
    directStageKey.current = selectedItem.key;
    directStageRequest.current = dashboardClient.send("stageCatalogDecision", decisionPayload(runId, selected.groupKey, selectedItem.key, editor, selectedItem));
  }
  const decisionTarget = selectedItem;
  const editableTarget = Boolean(selectedItem && isEditable(selectedItem.state));
  const selectedKeys = useMemo(() => new Set(selected?.itemKeys ?? []), [selected]);
  const categoryChoiceCount = useMemo(() => [...localChoices].filter(([key, choice]) => selectedKeys.has(key) && isChoiceReady(choice, items.find(row => row.key === key))).length, [localChoices, selectedKeys, items]);
  const coverageFindingCount = summary.unresolvedCandidates + summary.catalogOrphans;
  return <section className="view catalog-review-view">
    <ViewHeading eyebrow="Provider intent" title="Catalog coverage" description="Inspect provider scope and make optional catalog corrections. Build errors appear in Diagnostics." />
    <div className="notice-banner">Catalog findings are informational. Build the database normally; correct a catalog entry only when it affects the content you want in Mids.</div>
    {historical && <div className="notice-banner">Historical catalog coverage is read-only. Select Latest provider results to stage decisions.</div>}
    <div className="review-status panel">
      <div><p className="eyebrow">Provider</p><select value={provider} onChange={event => onScope(event.target.value as ProviderId)}><option>Homecoming</option><option>Rebirth</option><option>Thunderspy</option></select></div>
      <div><strong>{summary.total.toLocaleString()}</strong><span>Exported powers checked</span></div>
      <div><strong>{batch?.stale ? "—" : coverageFindingCount.toLocaleString()}</strong><span>{batch?.stale ? "Rebuild required" : "Coverage suggestions"}</span></div>
      <div><strong>{batch?.stale ? "—" : (batch?.dirtyCount ?? 0).toLocaleString()}</strong><span>Staged changes</span></div>
      <div className="review-actions"><button className="button secondary" disabled={!canDiscardStale} onClick={() => dashboardClient.send("discardCatalogReviewBatch", { runId, provider })}>Discard staged</button><button className="button primary" disabled={blocked || !batch?.dirtyCount} title={batch?.stale ? batch.message : "Preview and apply one combined provider-catalog update, then rebuild once."} onClick={() => dashboardClient.send("prepareCatalogReviewBatch", { runId, provider })}>Apply staged catalog changes</button></div>
    </div>
    {batch?.status === "Staged" && batch.dirtyCount > 0 && <div className="notice-banner">
      {batch.dirtyCount.toLocaleString()} choice{batch.dirtyCount === 1 ? " is" : "s are"} staged locally, but not yet written to the provider catalog. Review and apply the combined change before rebuilding.
    </div>}
    {batch?.status === "AppliedAwaitingBuild" && <div className="notice-banner">{batch.message || "The catalog was updated. The linked rebuild is verifying every staged decision."}</div>}
    {batch?.status === "AppliedBuildFailed" && <div className="notice-banner error">{batch.message || "The catalog change was written, but the rebuilt result did not confirm every staged decision."}</div>}
    {coverageFindingCount > 0 && <p className="muted-copy">{coverageFindingCount.toLocaleString()} optional catalog coverage suggestion{coverageFindingCount === 1 ? "" : "s"} can be inspected below.</p>}
    {batch?.stale && batch.status !== "AppliedBuildFailed" && <div className="notice-banner error">{batch.message}</div>}
    {batch?.stale ? <div className="empty-state compact"><strong>Current catalog counts are unavailable</strong><p>Rebuild this provider. Counts from the incompatible older run are intentionally hidden.</p></div> : <details className="catalog-coverage-details"><summary>Full coverage breakdown ({summary.total.toLocaleString()} powers)</summary><div className="diagnostic-summary catalog-summary">
      <Summary label="Automatically playable" value={summary.automaticallyPlayable} />
      <Summary label="Historical selections" value={summary.historicalSelectable} />
      <Summary label="Provider additions" value={summary.catalogedSelectable} />
      <Summary label="Hidden dependencies" value={summary.hiddenDependencies} />
      <Summary label="New discoveries" value={summary.discoveredProviderCandidates} />
      <Summary label="Disabled provider content" value={summary.disabledProviderContent} />
      <Summary label="Structural / internal" value={summary.classifiedInternal} />
      <Summary label="Planner-irrelevant" value={summary.plannerIrrelevant} />
      <Summary label="Outside scope" value={summary.outsidePlayerScope} />
      <Summary label="Genuine unresolved" value={summary.unresolvedCandidates + summary.catalogOrphans} error={false} />
    </div></details>}
    <div className="filter-bar compact"><label>Category<input value={category === "All" ? "" : category} onChange={event => setCategory(event.target.value || "All")} placeholder="All categories" /></label><label>Coverage<select value={coverage} onChange={event => setCoverage(event.target.value as typeof coverage)}><option value="ReviewRequired">Unresolved choices</option><option value="All">All records</option><option value="UnresolvedCandidate">Unresolved candidates</option><option value="CatalogOrphan">Missing catalog targets</option><option value="HistoricalSelectable">Historical selections</option><option value="DiscoveredProviderCandidate">New provider powers</option><option value="AutomaticallyPlayable">Automatically playable</option><option value="CatalogedSelectable">Cataloged selectable</option><option value="CatalogedDisplayOnly">Cataloged display only</option><option value="CatalogedUnsupported">Cataloged unsupported</option><option value="ReviewedExcluded">Reviewed exclusions</option><option value="HiddenDependency">Hidden dependencies</option><option value="LegacyCompatibilityOnly">Legacy compatibility only</option><option value="DisabledProviderContent">Disabled provider content</option><option value="ClassifiedInternal">Structural / internal</option><option value="PlannerIrrelevant">Planner irrelevant</option><option value="OutsidePlayerScope">Outside scope</option></select></label><label className="search-field">Search<input value={search} onChange={event => setSearch(event.target.value)} placeholder="Power name or identity" /></label></div>
    {!runId ? <EmptyState title="No provider build selected" text="Build this provider or select a saved result before reviewing catalog coverage." /> : <div className={`two-pane-list ${selected ? "with-detail" : ""}`}>
      <section className="data-panel"><div className="data-header catalog-group-columns"><span>Category</span><span>Power family</span><span>Review</span><span>Powers</span></div><div className="virtual-scroll" ref={listRef} onScroll={event => { const target = event.currentTarget; if (target.scrollTop + target.clientHeight >= target.scrollHeight - 280) loadMoreGroups(); }}><div className="virtual-space" style={{ height: virtualizer.getTotalSize() }}>{virtualizer.getVirtualItems().map(item => { const row = groups[item.index]; const stagedDecision = staged.get(`group|${row.groupKey}`); const needsReview = row.releaseBlocking; return <button className={`data-row catalog-group-columns ${selected?.groupKey === row.groupKey ? "selected" : ""}`} style={{ transform: `translateY(${item.start}px)`, height: item.size }} key={row.groupKey} onClick={() => selectGroup(row)}><span><strong>{row.category}</strong><small>{row.catalogedCount.toLocaleString()} cataloged</small></span><span><strong>{row.displayName || row.groupKey}</strong><small>{row.groupKey}</small></span><span className={`decision-badge ${needsReview ? "pending" : "include"}`}>{needsReview ? "Open" : "Clear"}{stagedDecision ? " · staged" : ""}</span><span>{row.itemKeys.length.toLocaleString()}<small>{row.hiddenDependencyCount.toLocaleString()} hidden dependency</small></span></button>; })}</div>{groups.length === 0 && <EmptyState title={coverage === "ReviewRequired" ? "No catalog suggestions" : "No matching power families"} text={coverage === "ReviewRequired" ? "No catalog coverage suggestions are available." : "Change the filters or build this provider."} compact />}</div><footer className="data-footer">Showing {groups.length.toLocaleString()} of {total.toLocaleString()} catalog families</footer></section>
      {selected && <aside className="detail-pane catalog-detail">
        <div className="detail-heading"><div><p className="eyebrow">{selected.provider} · {selected.category}</p><h2>{selected.displayName || selected.groupKey}</h2></div><button className="icon-button" onClick={() => setSelected(null)} aria-label="Close catalog details">×</button></div>
        <code className="block-code">{selected.groupKey}</code>
        <Definition label="Coverage" value={`${selected.catalogedCount} cataloged, ${selected.orphanCount} orphaned, ${selected.unresolvedCount} unresolved`} />
        <Definition label="Automatic handling" value={`${selected.automaticallyPlayableCount} automatically playable, ${selected.hiddenDependencyCount} hidden dependencies, ${selected.disabledProviderContentCount} disabled, ${selected.internalCount} structural/internal, ${selected.plannerIrrelevantCount} planner-irrelevant, ${selected.outsideScopeCount} outside scope`} />
        <h3>Exact records</h3>
        <div className="catalog-item-list" ref={itemListRef} onScroll={event => { const target = event.currentTarget; if (target.scrollTop + target.clientHeight >= target.scrollHeight - 220) loadMoreItems(); }}>
          <div className="virtual-space" style={{ height: itemVirtualizer.getTotalSize() }}>{itemVirtualizer.getVirtualItems().map(item => {
            const row = items[item.index]; const isSelected = selectedItem?.key === row.key;
            const localChoice = localChoices.get(row.key);
            const stagedDecision = staged.get(`item|${row.key}`);
            const choice = localChoice?.disposition ?? stagedDecision?.disposition ?? "";
            return <div className={`catalog-item-row ${isSelected ? "selected" : ""}`} style={{ transform: `translateY(${item.start}px)`, height: item.size }} key={row.key}>
              <button className="catalog-record-button" onClick={() => selectItem(row)}><div><strong>{row.displayName || row.key}</strong><small className="power-summary-line">{row.shortHelp || row.description || "No exported description"}</small>{(row.releaseBlockingReason) && <small className="review-reason" title={row.releaseBlockingReason}>Coverage suggestion: {row.releaseBlockingReason}</small>}<code>{row.key}</code><small>{friendlyState(row.state)}{row.releaseBlocking ? " · catalog suggestion" : ""}</small></div></button>
              {isEditable(row.state) ? <label className="catalog-item-choice"><span>{row.state === "DiscoveredProviderCandidate" ? "Provider addition" : row.state === "CatalogOrphan" ? "Historical decision" : "Decision"}</span><select aria-label={`Decision for ${row.displayName || row.key}`} disabled={blocked} value={choice} onChange={event => chooseItem(row, event.target.value as "Selectable" | "IntentionallyExcluded")}><option value="" disabled>Choose…</option><option value="Selectable">{row.state === "DiscoveredProviderCandidate" ? "Add to catalog" : row.state === "CatalogOrphan" ? "Map to current power" : "Include"}</option>{row.state !== "DiscoveredProviderCandidate" && <option value="IntentionallyExcluded">{row.state === "CatalogOrphan" ? "Retire historical selection" : "Exclude"}</option>}</select><small>{localChoice ? isChoiceReady(localChoice, row) ? "Ready to stage" : "Finish details below" : stagedDecision ? "Staged" : "Not chosen"}</small></label> : <span className="decision-badge">{friendlyState(row.state)}</span>}
            </div>;
          })}</div>
        </div>
        <footer className="data-footer">Showing {items.length.toLocaleString()} of {itemTotal.toLocaleString()} family records</footer>
        <div className="category-staging-bar"><div><strong>{categoryChoiceCount.toLocaleString()} category choice{categoryChoiceCount === 1 ? "" : "s"} ready</strong><span>Choose Include or Exclude for the powers you reviewed, then stage this category once. This does not write YAML or rebuild.</span>{categoryStageError && <span className="stage-error">{categoryStageError} Your choices are still here.</span>}</div><button className="button primary" disabled={blocked || categoryChoiceCount === 0 || categoryStaging} onClick={stageCategory}>{categoryStaging ? "Staging category..." : "Stage category choices"}</button></div>
        {selectedItem && <CatalogEvidencePanel row={selectedItem} />}
        {decisionTarget && editableTarget && <DecisionForm runId={runId} provider={provider} target={decisionTarget} editor={editor} setEditor={updateSelectedEditor} blocked={blocked || directStaging} error={directStageError} chosen={localChoices.has(decisionTarget.key)} onChoice={next => { setEditor(next); setLocalChoices(current => new Map(current).set(decisionTarget.key, next)); }} onReview={reviewSelectedChoice} />}
      </aside>}
    </div>}
  </section>;
}

function DecisionForm({ runId, provider, target, editor, setEditor, blocked, error, chosen, onChoice, onReview }: { runId: string; provider: ProviderId; target: CatalogCoverageRow; editor: DecisionEditor; setEditor: (value: DecisionEditor) => void; blocked: boolean; error: string; chosen: boolean; onChoice: (value: DecisionEditor) => void; onReview: () => void }) {
  const [advanced, setAdvanced] = useState(false);
  const discovery = target.state === "DiscoveredProviderCandidate";
  const historical = target.state === "CatalogOrphan";
  const promotingExcluded = ["OutsidePlayerScope", "HiddenDependency"].includes(target.state) && needsSurface(editor.disposition);
  const evidenceRequired = discovery || historical || promotingExcluded;
  const choose = (disposition: EditableCatalogDisposition) => onChoice(applyDisposition(editor, disposition, target));
  return <section className="catalog-decision">
    <h3>{historical ? "Resolve this historical selection" : discovery ? "Add this new provider power" : "Choose how Mids should handle this power"}</h3>
    <code className="block-code">{target.key}</code>
    <div className="catalog-choice-buttons">
      <button className={`button ${chosen && editor.disposition === "Selectable" ? "primary" : "secondary"}`} disabled={blocked} onClick={() => choose("Selectable")}>{historical ? "Map to current power" : discovery ? "Add to provider catalog" : "Include in Mids"}</button>
      {!discovery && <button className={`button ${chosen && editor.disposition === "IntentionallyExcluded" ? "danger" : "secondary"}`} disabled={blocked} onClick={() => choose("IntentionallyExcluded")}>{historical ? "Retire historical selection" : "Do not include"}</button>}
    </div>
    {historical && needsSurface(editor.disposition) && <ImportedPowerSelector runId={runId} provider={provider} historicalKey={target.key} value={editor.replacementTargetKey} disabled={blocked} onChange={replacementTargetKey => setEditor({ ...editor, replacementTargetKey })} />}
    {needsSurface(editor.disposition) && <label className="catalog-simple-field">Show it under<select disabled={blocked} value={editor.surface} onChange={event => setEditor({ ...editor, surface: event.target.value as PlannerSurface })}>{surfaces.map(surface => <option key={surface}>{surface}</option>)}</select></label>}
    <label className="catalog-simple-field">Decision note<textarea disabled={blocked} value={editor.reason} onChange={event => setEditor({ ...editor, reason: event.target.value })} placeholder="Explain how players acquire this power, or why it should remain out of the planner." /></label>
    {!historical && !evidenceRequired && <button className="link-button" onClick={() => setAdvanced(value => !value)}>{advanced ? "Hide evidence details" : "Evidence details (optional for staging)"}</button>}
    {discovery && <strong>Required provider evidence</strong>}
    {(advanced || evidenceRequired) && <div className="catalog-form">
      <label>Decision type<select disabled={blocked} value={editor.disposition} onChange={event => setEditor({ ...editor, disposition: event.target.value as EditableCatalogDisposition })}><option value="Selectable">Include</option><option value="DisplayOnly">Display only</option>{!discovery && <><option value="Unsupported">Unsupported by Mids</option><option value="IntentionallyExcluded">Do not include</option></>}</select></label>
      <label>Audience<select disabled={blocked} value={editor.audience} onChange={event => setEditor({ ...editor, audience: event.target.value as CatalogAudience })}><option>All</option><option>HeroSide</option><option>VillainSide</option></select></label>
      <label>Evidence type<select disabled={blocked} value={editor.evidenceKind} onChange={event => setEditor({ ...editor, evidenceKind: event.target.value as CatalogEvidence["kind"] })}>{evidenceKinds.map(kind => <option key={kind}>{kind}</option>)}</select></label>
      <label className="wide">Evidence reference<input disabled={blocked} value={editor.evidenceReference} onChange={event => setEditor({ ...editor, evidenceReference: event.target.value })} placeholder="Historical inventory, official page, source, or live check" /></label>
      <label className="wide">Evidence note<input disabled={blocked} value={editor.evidenceNote} onChange={event => setEditor({ ...editor, evidenceNote: event.target.value })} /></label>
      <label>Revision<input disabled={blocked} value={editor.evidenceRevision} onChange={event => setEditor({ ...editor, evidenceRevision: event.target.value })} /></label>
      <label>Locator<input disabled={blocked} value={editor.evidenceLocator} onChange={event => setEditor({ ...editor, evidenceLocator: event.target.value })} /></label>
    </div>}
    {evidenceRequired && (!isAuthoritative(editor.evidenceKind) || !editor.evidenceReference.trim() || !editor.evidenceNote.trim()) && <p className="field-help">Use a server-source, official-provider, or recorded-live reference and explain what it establishes. Supporting maintainer notes alone cannot clear this requirement.</p>}
    <div className={`choice-state ${chosen ? "ready" : ""}`}>{chosen ? "Choice saved locally. Review it now, or stage several category choices together." : "Choose Include or Do not include. Nothing is staged yet."}</div>
    <button className="button primary" disabled={blocked || !chosen || !isChoiceReady(editor, target)} onClick={onReview}>Stage this change</button>
    {error && <p className="stage-error">{error}</p>}
  </section>;
}

function ImportedPowerSelector({ runId, provider, historicalKey, value, disabled, onChange }: {
  runId: string;
  provider: ProviderId;
  historicalKey: string;
  value: string;
  disabled: boolean;
  onChange: (key: string) => void;
}) {
  const suggestedCategory = powerCategory(value || historicalKey);
  const suggestedSearch = value ? powerLeaf(value) : historicalPowerSearch(historicalKey);
  const [categories, setCategories] = useState<ImportedPowerCategory[]>([]);
  const [sourceCategory, setSourceCategory] = useState(suggestedCategory);
  const [powerSearch, setPowerSearch] = useState(suggestedSearch);
  const [powers, setPowers] = useState<ImportedPowerChoice[]>([]);
  const [powerTotal, setPowerTotal] = useState(0);
  const [loadingCategories, setLoadingCategories] = useState(false);
  const [loadingPowers, setLoadingPowers] = useState(false);
  const categoryRequest = useRef("");
  const powerRequest = useRef("");

  useEffect(() => dashboardClient.subscribe(envelope => {
    if (envelope.type === "importedPowerCategories" && envelope.requestId === categoryRequest.current) {
      setCategories(envelope.payload as ImportedPowerCategory[]);
      setLoadingCategories(false);
    }
    if (envelope.type === "importedPowersPage" && envelope.requestId === powerRequest.current) {
      const page = envelope.payload as PagedResult<ImportedPowerChoice>;
      setPowers(page.rows);
      setPowerTotal(page.total);
      setLoadingPowers(false);
    }
  }), []);

  useEffect(() => {
    const nextCategory = powerCategory(value || historicalKey);
    setSourceCategory(nextCategory);
    if (value) setPowerSearch(powerLeaf(value));
  }, [historicalKey, value]);

  useEffect(() => {
    if (!runId) return;
    setLoadingCategories(true);
    categoryRequest.current = dashboardClient.send("queryImportedPowerCategories", { runId, provider });
  }, [runId, provider]);

  useEffect(() => {
    setPowers([]);
    setPowerTotal(0);
    if (!runId || !sourceCategory) return;
    setLoadingPowers(true);
    const timer = window.setTimeout(() => {
      powerRequest.current = dashboardClient.send("queryImportedPowers", {
        runId,
        provider,
        sourceCategory,
        search: powerSearch,
        offset: 0,
        limit: 500
      });
    }, 180);
    return () => window.clearTimeout(timer);
  }, [runId, provider, sourceCategory, powerSearch]);

  const selectedChoice = powers.find(power => power.key === value);
  return <section className="imported-power-selector" aria-label="Imported power selector">
    <p className="field-help">Choose the replacement from the exact powers indexed by this provider build. The stable identity and source guard are recorded automatically.</p>
    <label className="catalog-simple-field">Power category
      <select disabled={disabled || loadingCategories} value={sourceCategory} onChange={event => {
        setSourceCategory(event.target.value);
        setPowerSearch("");
        onChange("");
      }}>
        <option value="">Choose a category…</option>
        {categories.map(category => <option key={category.key} value={category.key}>{category.displayName} ({category.powerCount.toLocaleString()} powers)</option>)}
      </select>
    </label>
    {!loadingCategories && categories.length === 0 && <p className="field-help">No imported power index is stored with this run. Rebuild this provider with the current Database Builder, then return to this historical decision.</p>}
    <label className="catalog-simple-field">Find a power
      <input disabled={disabled || !sourceCategory} value={powerSearch} onChange={event => setPowerSearch(event.target.value)} placeholder="Name or powerset" />
    </label>
    <label className="catalog-simple-field">Current imported power
      <select disabled={disabled || !sourceCategory || loadingPowers} value={value} onChange={event => onChange(event.target.value)}>
        <option value="">{loadingPowers ? "Loading imported powers…" : "Choose a power…"}</option>
        {value && !selectedChoice && <option value={value}>{value}</option>}
        {powers.map(power => <option key={power.key} value={power.key}>{power.powersetName} — {power.displayName}{power.internalName !== power.displayName ? ` [${power.internalName}]` : ""}</option>)}
      </select>
    </label>
    {powerTotal > powers.length && <p className="field-help">Showing the first {powers.length.toLocaleString()} of {powerTotal.toLocaleString()} matches. Refine “Find a power” to narrow the imported list.</p>}
    {selectedChoice && <div className="selected-imported-power"><strong>{selectedChoice.displayName}</strong><span>{selectedChoice.powersetName}</span><small>{selectedChoice.sourcePath}</small><details><summary>Stable identity</summary><code>{selectedChoice.key}</code></details></div>}
  </section>;
}

function powerCategory(key: string) {
  const identity = key.replace(/^power:/i, "");
  return identity.split(".", 1)[0] ?? "";
}

function powerLeaf(key: string) {
  const identity = key.replace(/^power:/i, "");
  const segments = identity.split(".");
  return segments[segments.length - 1] ?? "";
}

function historicalPowerSearch(key: string) {
  const words = powerLeaf(key).split(/[_\s-]+/).filter(word => word.length > 2);
  return words[words.length - 1] ?? "";
}

function CatalogEvidencePanel({ row }: { row: CatalogCoverageRow }) {
  return <section className="catalog-evidence">
    <div className="power-explanation">
      <h3>What this power does</h3>
      <p className="power-description">{row.description || "No plain-language description was exported for this power."}</p>
      <Definition label="Short game help" value={row.shortHelp || "No short help was exported."} />
      <Definition label="Exported mechanics" value={row.mechanicsSummary || row.plannerCapability || "Not assessed"} />
    </div>
    <h3>How Mids classified it</h3>
    <Definition label="Current classification" value={`${row.category} · ${friendlyState(row.state)}`} />
    <Definition label="Why Mids classified it this way" value={classificationExplanation(row)} />
    {row.reason && <Definition label="Reviewed catalog decision" value={row.reason} />}
    <Definition label="Planner capability" value={row.plannerCapability || "Not assessed"} />
    <Definition label="Dependency path" value={row.dependencyPath || "Not retained through a dependency"} />
    <Definition label="Can this be changed here?" value={isEditable(row.state)
      ? "Yes. Choose a treatment below and record the reason. Including an omitted power needs evidence that a player can acquire it."
      : "This classification comes from automatic placement or the source-scope policy. Review the source or policy rule before changing it."} />
    {row.releaseBlocking && <Definition label="Catalog suggestion" value={row.releaseBlockingReason || "Catalog correction is optional."} />}
    <details className="technical-evidence">
      <summary>Technical source and discovery evidence</summary>
      <div className="detail-body">
        <Definition label="Source" value={row.sourcePath || "No source path recorded"} />
        <Definition label="Classification rule" value={row.classificationReason} />
        <Definition label="Discovery signals" value={row.heuristicSignals.length ? row.heuristicSignals.join("; ") : "No heuristic signals"} />
        <Definition label="Contradictions" value={row.contradictions.length ? row.contradictions.join("; ") : "None recorded"} />
        {row.evidence.length > 0 && <div className="code-list">{row.evidence.map((evidence, index) => <article className="rule-mini" key={`${evidence.kind}:${evidence.reference}:${index}`}><strong>{evidence.kind}{evidence.isAcquisitionAuthoritative ? " · acquisition-authoritative" : " · supporting"}</strong><span>{evidence.reference}{evidence.revision ? ` @ ${evidence.revision}` : ""}</span><p>{evidence.note}</p></article>)}</div>}
      </div>
    </details>
  </section>;
}

function newEditor(source?: CatalogCoverageRow | CatalogCoverageGroup): DecisionEditor {
  const row = source && "state" in source ? source : undefined;
  const needsSpecificReason = row?.state === "OutsidePlayerScope" || row?.state === "HiddenDependency";
  const inheritedEvidence = needsSpecificReason
    ? row?.evidence.find(item => item.isAcquisitionAuthoritative)
    : row?.evidence[0];
  const disposition: EditableCatalogDisposition = row && row.disposition !== "None" && row.disposition !== "DependencyOnly"
    ? row.disposition ?? "Selectable"
    : (row?.state === "CatalogedDisplayOnly" ? "DisplayOnly" : row?.state === "ReviewedExcluded" ? "IntentionallyExcluded" : "Selectable");
  return {
    disposition,
    historicalTargetKey: row?.state === "CatalogOrphan" ? row.key : "",
    replacementTargetKey: "",
    surface: row?.surface && row.surface !== "Unspecified" ? row.surface : suggestedSurface(row),
    audience: row?.audience ?? "All",
    displayGroup: row?.displayGroup ?? (source && "category" in source ? source.category : ""),
    order: row?.order ?? 0,
    reason: row?.reason || (needsSpecificReason ? "" : "Review this exact player-facing power for the static Mids planner."),
    evidenceKind: row?.state === "CatalogOrphan" ? "RecordedLiveVerification" : inheritedEvidence?.kind ?? (needsSpecificReason ? "ServerSource" : "MaintainerAnalysis"),
    evidenceReference: row?.state === "CatalogOrphan" ? "" : inheritedEvidence?.reference ?? "",
    evidenceRevision: inheritedEvidence?.revision ?? "",
    evidenceLocator: inheritedEvidence?.locator ?? row?.key ?? "",
    evidenceNote: row?.state === "CatalogOrphan" ? "" : inheritedEvidence?.note ?? ""
  };
}

function applyDisposition(
  editor: DecisionEditor,
  disposition: EditableCatalogDisposition,
  row: CatalogCoverageRow
): DecisionEditor {
  return {
    ...editor,
    disposition,
    surface: needsSurface(disposition) && editor.surface === "Unspecified" ? suggestedSurface(row) : editor.surface,
    displayGroup: editor.displayGroup || row.category,
    reason: editor.reason || (["OutsidePlayerScope", "HiddenDependency"].includes(row.state)
      ? ""
      : disposition === "IntentionallyExcluded"
        ? "Reviewed and excluded because this power is not useful in the static Mids planner."
        : "Reviewed for inclusion in the static Mids planner.")
  };
}

function editorFromDecision(
  decision: CatalogReviewBatch["decisions"][number],
  row: CatalogCoverageRow
): DecisionEditor {
  const evidence = decision.evidence[0];
  return {
    disposition: decision.disposition,
    historicalTargetKey: decision.historicalTargetKey || "",
    replacementTargetKey: decision.historicalTargetKey && decision.targetKey !== decision.historicalTargetKey ? decision.targetKey : "",
    surface: decision.surface === "Unspecified" ? suggestedSurface(row) : decision.surface,
    audience: decision.audience,
    displayGroup: decision.displayGroup || row.category,
    order: decision.order ?? 0,
    reason: decision.reason,
    evidenceKind: evidence?.kind ?? "MaintainerAnalysis",
    evidenceReference: evidence?.reference ?? "",
    evidenceRevision: evidence?.revision ?? "",
    evidenceLocator: evidence?.locator ?? row.key,
    evidenceNote: evidence?.note ?? ""
  };
}

function decisionPayload(
  runId: string,
  groupKey: string,
  targetKey: string,
  editor: DecisionEditor,
  row?: CatalogCoverageRow
) {
  const hasEvidence = Boolean(editor.evidenceReference.trim() || editor.evidenceNote.trim());
  const historical = row?.state === "CatalogOrphan";
  const resolvedTargetKey = historical && needsSurface(editor.disposition)
    ? editor.replacementTargetKey.trim()
    : targetKey;
  const evidence = [...(row?.evidence ?? [])];
  if (hasEvidence && !evidence.some(item => item.kind === editor.evidenceKind && item.reference === editor.evidenceReference && item.note === editor.evidenceNote))
    evidence.push({
      kind: editor.evidenceKind,
      reference: editor.evidenceReference,
      revision: editor.evidenceRevision,
      locator: editor.evidenceLocator || targetKey,
      note: editor.evidenceNote,
      isAcquisitionAuthoritative: isAuthoritative(editor.evidenceKind)
    });
  return {
    runId,
    targetKey: resolvedTargetKey,
    historicalTargetKey: historical ? targetKey : "",
    groupKey,
    itemOverride: true,
    disposition: editor.disposition,
    surface: needsSurface(editor.disposition) ? editor.surface : "Unspecified",
    audience: editor.audience,
    displayGroup: editor.displayGroup || row?.category || "",
    order: editor.order,
    reason: editor.reason,
    evidence
  };
}

function suggestedSurface(row?: CatalogCoverageRow): PlannerSurface {
  const category = row?.category.toLowerCase() ?? "";
  if (category.includes("accolade")) return "Accolade";
  if (category.includes("day job")) return "DayJob";
  if (category.includes("prestige")) return "Prestige";
  if (category.includes("incarnate")) return "Incarnate";
  if (category.includes("inherent")) return "Inherent";
  return "Temporary";
}

function needsSurface(disposition: EditableCatalogDisposition) { return disposition === "Selectable" || disposition === "DisplayOnly"; }
function isAuthoritative(kind: CatalogEvidence["kind"]) { return kind === "ServerSource" || kind === "OfficialProviderDocumentation" || kind === "RecordedLiveVerification"; }
function isChoiceReady(editor: DecisionEditor, row?: CatalogCoverageRow) {
  if (!row || !editor.reason.trim()) return false;
  if ((["OutsidePlayerScope", "HiddenDependency", "DiscoveredProviderCandidate"].includes(row.state)) &&
      needsSurface(editor.disposition) &&
      (!isAuthoritative(editor.evidenceKind) || !editor.evidenceReference.trim() || !editor.evidenceNote.trim())) return false;
  if (row.state !== "CatalogOrphan") return true;
  if (!isAuthoritative(editor.evidenceKind) || !editor.evidenceReference.trim() || !editor.evidenceNote.trim()) return false;
  return !needsSurface(editor.disposition) || Boolean(editor.replacementTargetKey.trim());
}
function isEditable(state: CatalogCoverageState) { return ["UnresolvedCandidate", "DiscoveredProviderCandidate", "OutsidePlayerScope", "HiddenDependency", "CatalogedSelectable", "CatalogedDisplayOnly", "CatalogedUnsupported", "ReviewedExcluded", "CatalogOrphan"].includes(state); }
function classificationExplanation(row: CatalogCoverageRow) {
  if (row.releaseBlockingReason) return row.releaseBlockingReason;
  if (row.reason && row.state === "PlannerIrrelevant") return row.reason;
  switch (row.classificationReason) {
    case "NotHistoricallySurfaced": return "The export contains this Temporary power, but it is absent from the reviewed historical picker and has no reviewed player-acquisition decision. It stays outside the planner until a maintainer includes it.";
    case "OutsidePlayerScope": return row.retained
      ? "Mids retains this record to support another power, but it has no independent player selection."
      : "No playable powerset, automatic grant, reviewed catalog decision, or required dependency currently brings this record into Mids.";
    case "MechanicalDependency": return "Another retained power uses this as a payload or helper. It is not independently selectable by default.";
    case "PlayablePlacement": return "A current player powerset or automatic placement already makes this power available in Mids.";
    case "CatalogSelection": return "A reviewed catalog entry sets this power's treatment.";
    case "CatalogFamilyPolicy": return "A reviewed powerset-family policy sets this power's treatment.";
    case "DisabledIncarnateBranch": return "The provider policy marks this Incarnate branch as disabled.";
    case "IncarnateStructural": return "This Incarnate record is a structural or upgrade dependency, not a player power choice.";
    case "LegacyCompatibility": return "This record is retained only to identify an older saved build.";
    case "NewSinceCoverageBaseline": return "The power is new since the reviewed provider catalog baseline and needs an acquisition decision.";
    case "UnresolvedPlayerCandidate": return "The power looks player-facing, but its acquisition has not been reviewed.";
    case "HistoricalPickerPlacement": return "The 3.8 planner included this power; its current identity needs review.";
    case "PlannerIrrelevantReward": return "This reward or inventory action has no static character-build effect.";
    case "PlannerIrrelevantCostume": return "This costume or visual action has no static character-build effect.";
    case "TestOrDevelopmentRecord": return "The source marks this as test or developer content.";
    case "Placeholder": return "This is a provider placeholder with no selectable planner behavior.";
    case "CatalogOrphan": return "The exact power named by a catalog decision is missing from the current export.";
    default: return row.reason || "No specific classification explanation was recorded.";
  }
}
function friendlyState(value: CatalogCoverageState) { return value.replace(/([a-z])([A-Z])/g, "$1 $2"); }
function Summary({ label, value, error = false }: { label: string; value: number; error?: boolean }) { return <div className={`summary-chip ${error ? "error" : ""}`}><span>{label}</span><strong>{value.toLocaleString()}</strong></div>; }
function Definition({ label, value }: { label: string; value: string }) { return <div className="definition"><span>{label}</span><p>{value}</p></div>; }
function dedupeGroups(rows: CatalogCoverageGroup[]) { return [...new Map(rows.map(row => [row.groupKey, row])).values()]; }
function dedupeItems(rows: CatalogCoverageRow[]) { return [...new Map(rows.map(row => [row.key, row])).values()]; }
