import { useEffect, useRef, useState } from "react";
import { useVirtualizer } from "@tanstack/react-virtual";
import { dashboardClient } from "../DashboardClient";
import type { PagedResult, ProviderId, ProviderRunSummary, RecordDifference, RunSelection } from "../protocol";
import { EmptyState } from "./DiagnosticsView";
import { ViewHeading } from "./OverviewView";

const PageSize = 200;
const recordKinds = ["Archetype", "ClassTable", "Powerset", "Power", "Effect", "Entity", "Enhancement", "EnhancementSet", "Recipe", "Salvage", "Progression", "CalculationRule", "Origin", "EnhancementClass", "GroupMembership", "RechargeGroup", "SetBonus", "Projection", "Alias", "LegacyMap", "Metadata"] as const;
type RecordKindFilter = "All" | typeof recordKinds[number];

export function ChangesView({ selection, providerScope, runs }: { selection: RunSelection; providerScope: ProviderId | "All"; runs: ProviderRunSummary[] }) {
  const [kind, setKind] = useState("All");
  const [recordKind, setRecordKind] = useState<RecordKindFilter>("All");
  const [search, setSearch] = useState("");
  const [rows, setRows] = useState<RecordDifference[]>([]);
  const [total, setTotal] = useState(0);
  const [selected, setSelected] = useState<RecordDifference | null>(null);
  const request = useRef("");
  const loadingMore = useRef(false);
  const listRef = useRef<HTMLDivElement>(null);

  useEffect(() => dashboardClient.subscribe(envelope => {
    if (envelope.type !== "differencesPage" || envelope.requestId !== request.current) return;
    const page = envelope.payload as PagedResult<RecordDifference>;
    setRows(current => page.offset === 0 ? page.rows : dedupe([...current, ...page.rows]));
    setTotal(page.total);
    loadingMore.current = false;
  }), []);

  useEffect(() => {
    setRows([]); setTotal(0); setSelected(null); loadingMore.current = false;
    if (!selection.runIds.length) return;
    const timer = window.setTimeout(() => query(0), 200);
    return () => window.clearTimeout(timer);
  }, [selection.runIds.join("|"), providerScope, kind, recordKind, search]);

  function query(offset: number) {
    request.current = dashboardClient.send("queryDifferences", {
      runIds: selection.runIds,
      provider: providerScope === "All" ? null : providerScope,
      difference: kind === "All" ? null : kind,
      recordKind: recordKind === "All" ? null : recordKind,
      search,
      offset,
      limit: PageSize
    });
  }

  function loadMore() {
    if (loadingMore.current || rows.length >= total) return;
    loadingMore.current = true;
    query(rows.length);
  }

  const virtualizer = useVirtualizer({ count: rows.length, getScrollElement: () => listRef.current, estimateSize: () => 58, overscan: 12 });
  const counts = runs.reduce((all, run) => { for (const [key, value] of Object.entries(run.differenceCounts)) all[key] = (all[key] ?? 0) + value; return all; }, {} as Record<string, number>);
  return <section className="view"><ViewHeading eyebrow="Database comparison" title="Changes" description="Stable-key records added, changed, removed, or retained since the preceding provider database." />
    <div className="diagnostic-summary four"><ChangeChip label="Added" value={counts.Added ?? 0} tone="blue" /><ChangeChip label="Changed" value={counts.Changed ?? 0} tone="warning" /><ChangeChip label="Removed" value={counts.Removed ?? 0} tone="error" /><ChangeChip label="Unchanged" value={counts.Unchanged ?? 0} tone="muted" /></div>
    <div className="filter-bar compact"><label>Change type<select value={kind} onChange={event => setKind(event.target.value)}><option>All</option><option>Added</option><option>Changed</option><option>Removed</option><option>Unchanged</option></select></label><label>Record kind<select value={recordKind} onChange={event => setRecordKind(event.target.value as RecordKindFilter)}><option>All</option>{recordKinds.map(value => <option key={value}>{value}</option>)}</select></label><label className="search-field">Search<input value={search} onChange={event => setSearch(event.target.value)} placeholder="Stable key or summary" /></label></div>
    <div className={`two-pane-list ${selected ? "with-detail" : ""}`}><section className="data-panel"><div className="data-header change-columns"><span>Change</span><span>Kind</span><span>Stable key and summary</span></div><div className="virtual-scroll" ref={listRef} onScroll={event => { const target = event.currentTarget; if (target.scrollTop + target.clientHeight >= target.scrollHeight - 320) loadMore(); }}>{rows.length === 0 && <EmptyState title="No matching changes" text="Choose a build session with a completed provider comparison." compact />}<div className="virtual-space" style={{ height: virtualizer.getTotalSize() }}>{virtualizer.getVirtualItems().map(item => { const row = rows[item.index]; return <button key={`${row.difference}:${row.key}`} className={`data-row change-columns ${selected?.key === row.key ? "selected" : ""}`} style={{ transform: `translateY(${item.start}px)`, height: item.size }} onClick={() => setSelected(row)}><span className={`change-badge ${row.difference.toLowerCase()}`}>{row.difference}</span><span>{row.recordKind}</span><span><strong>{row.key}</strong><small>{row.summary}</small></span></button>; })}</div></div><footer className="data-footer">Showing {rows.length.toLocaleString()} of {total.toLocaleString()} changes{rows.length < total ? " · more load automatically" : ""}</footer></section>{selected && <aside className="detail-pane"><div className="detail-heading"><div><p className="eyebrow">{selected.recordKind} · {selected.difference}</p><h2>{selected.key}</h2></div><button className="icon-button" aria-label="Close change details" onClick={() => setSelected(null)}>×</button></div><p className="detail-message">{selected.summary}</p><div className="definition"><span>Comparison evidence</span><p>This compact history records the key-owned change summary without retaining a complete previous database.</p></div></aside>}</div>
  </section>;
}

function ChangeChip({ label, value, tone }: { label: string; value: number; tone: string }) { return <div className={`summary-chip ${tone}`}><span>{label}</span><strong>{value.toLocaleString()}</strong></div>; }
function dedupe(rows: RecordDifference[]) { return [...new Map(rows.map(row => [`${row.difference}|${row.key}`, row])).values()]; }
