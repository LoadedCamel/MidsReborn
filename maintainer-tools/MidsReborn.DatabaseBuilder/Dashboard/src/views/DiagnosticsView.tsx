import { useEffect, useMemo, useRef, useState } from "react";
import { useVirtualizer } from "@tanstack/react-virtual";
import { dashboardClient } from "../DashboardClient";
import type {
  BuildDiagnostic,
  DiagnosticDetail,
  DiagnosticGroupRow,
  DiagnosticSummary,
  PagedResult,
  ProviderId,
  ProviderRunSummary,
  ReleaseRequirement,
  RunSelection,
  Severity,
  ViewId,
} from "../protocol";
import { ViewHeading } from "./OverviewView";

type SeverityChoice = "Work queue" | "All" | Severity;
type StatusChoice = "Unresolved" | "Waived" | "All";
type ReachChoice = "All" | "Playable" | "Unreachable";

export function DiagnosticsView({
  selection,
  providerScope,
  initialSeverity,
  running,
  runByProvider,
  runs,
  sessionId,
  onPrepareRule,
  onNavigate,
}: {
  selection: RunSelection;
  providerScope: ProviderId | "All";
  initialSeverity?: "Error" | "Warning" | "All";
  running: boolean;
  runByProvider: Partial<Record<ProviderId, string>>;
  runs: ProviderRunSummary[];
  sessionId: string;
  onPrepareRule: (
    detail: DiagnosticDetail,
    operation: "hide" | "expose" | "waive",
  ) => void;
  onNavigate?: (target: ViewId, section?: "legacy") => void;
}) {
  const [grouped, setGrouped] = useState(true);
  const [severity, setSeverity] = useState<SeverityChoice>(
    initialSeverity ?? "Work queue",
  );
  const [status, setStatus] = useState<StatusChoice>("Unresolved");
  const [reachability, setReachability] = useState<ReachChoice>("All");
  const [category, setCategory] = useState("");
  const [code, setCode] = useState("");
  const [recordType, setRecordType] = useState("");
  const [search, setSearch] = useState("");
  const [onlyNew, setOnlyNew] = useState(false);
  const [summary, setSummary] = useState<DiagnosticSummary>({
    total: 0,
    matchingFilter: 0,
    blockers: 0,
    releaseGatesBlocked: 0,
    warnings: 0,
    information: 0,
    waived: 0,
    playableImpact: 0,
    new: 0,
    providersWithoutBaseline: 0,
  });
  const [groups, setGroups] = useState<DiagnosticGroupRow[]>([]);
  const [diagnostics, setDiagnostics] = useState<BuildDiagnostic[]>([]);
  const [total, setTotal] = useState(0);
  const [selectedGroup, setSelectedGroup] = useState<DiagnosticGroupRow | null>(
    null,
  );
  const [affected, setAffected] = useState<BuildDiagnostic[]>([]);
  const [affectedTotal, setAffectedTotal] = useState(0);
  const [detail, setDetail] = useState<DiagnosticDetail | null>(null);
  const [detailTab, setDetailTab] = useState<
    "summary" | "source" | "dependencies" | "changes" | "rules"
  >("summary");
  const listRequest = useRef("");
  const summaryRequest = useRef("");
  const groupMembersRequest = useRef("");
  const loadingAffected = useRef(false);
  const detailRequest = useRef("");
  const loadingMore = useRef(false);
  const listRef = useRef<HTMLDivElement>(null);
  const releaseRequirementsRef = useRef<HTMLElement>(null);
  const releaseRequirements = useMemo(
    () => runs.flatMap((run) =>
      (run.releaseRequirements ?? [])
        .filter(isMaintainerReleaseRequirement)
        .map((requirement) => ({ provider: run.provider, requirement }))),
    [runs],
  );
  const releaseRequirementRoutes = useMemo(
    () => [...new Set(releaseRequirements.map(({ requirement }) => routeForRequirement(requirement)))],
    [releaseRequirements],
  );

  function openReleaseRequirements() {
    if (releaseRequirementRoutes.length === 1) {
      onNavigate?.(releaseRequirementRoutes[0]);
      return;
    }
    releaseRequirementsRef.current?.scrollIntoView({ behavior: "smooth", block: "nearest" });
  }

  useEffect(
    () =>
      dashboardClient.subscribe((envelope) => {
        if (
          envelope.type === "diagnosticSummary" &&
          envelope.requestId === summaryRequest.current
        )
          setSummary(envelope.payload as DiagnosticSummary);
        if (
          (envelope.type === "diagnosticGroupsPage" ||
            envelope.type === "diagnosticsPage") &&
          envelope.requestId === listRequest.current
        ) {
          const page = envelope.payload as PagedResult<
            DiagnosticGroupRow | BuildDiagnostic
          >;
          if (envelope.type === "diagnosticGroupsPage")
            setGroups((current) =>
              page.offset === 0
                ? (page.rows as DiagnosticGroupRow[])
                : dedupeGroups([
                    ...current,
                    ...(page.rows as DiagnosticGroupRow[]),
                  ]),
            );
          else
            setDiagnostics((current) =>
              page.offset === 0
                ? (page.rows as BuildDiagnostic[])
                : dedupeDiagnostics([
                    ...current,
                    ...(page.rows as BuildDiagnostic[]),
                  ]),
            );
          setTotal(page.total);
          loadingMore.current = false;
        }
        if (
          envelope.type === "diagnosticsPage" &&
          envelope.requestId === groupMembersRequest.current
        ) {
          const page = envelope.payload as PagedResult<BuildDiagnostic>;
          setAffected((current) =>
            page.offset === 0
              ? page.rows
              : dedupeDiagnostics([...current, ...page.rows]),
          );
          setAffectedTotal(page.total);
          loadingAffected.current = false;
        }
        if (
          envelope.type === "diagnosticInspected" &&
          envelope.requestId === detailRequest.current
        ) {
          setDetail(envelope.payload as DiagnosticDetail);
          setDetailTab("summary");
        }
      }),
    [],
  );

  useEffect(() => {
    if (initialSeverity) setSeverity(initialSeverity);
  }, [initialSeverity]);

  const requestPayload = useMemo(
    () => ({
      runIds: selection.runIds,
      provider: providerScope === "All" ? null : providerScope,
      severities: severitiesFor(severity),
      waived: status === "All" ? null : status === "Waived",
      playableReachable:
        reachability === "All" ? null : reachability === "Playable",
      contentCategory: category,
      code,
      recordType,
      search,
      onlyNew,
      offset: 0,
      limit: 200,
    }),
    [
      selection.runIds.join("|"),
      providerScope,
      severity,
      status,
      reachability,
      category,
      code,
      recordType,
      search,
      onlyNew,
    ],
  );

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setGroups([]);
      setDiagnostics([]);
      setTotal(0);
      setSelectedGroup(null);
      setAffected([]);
      setAffectedTotal(0);
      setDetail(null);
      if (!selection.runIds.length) return;
      summaryRequest.current = dashboardClient.send(
        "queryDiagnosticSummary",
        requestPayload,
      );
      listRequest.current = dashboardClient.send(
        grouped ? "queryDiagnosticGroups" : "queryDiagnostics",
        requestPayload,
      );
    }, 220);
    return () => window.clearTimeout(timer);
  }, [requestPayload, grouped]);

  const rows = grouped ? groups : diagnostics;
  const virtualizer = useVirtualizer({
    count: rows.length,
    getScrollElement: () => listRef.current,
    estimateSize: () => 62,
    overscan: 12,
  });

  function loadMore() {
    if (loadingMore.current || rows.length >= total || !selection.runIds.length)
      return;
    loadingMore.current = true;
    listRequest.current = dashboardClient.send(
      grouped ? "queryDiagnosticGroups" : "queryDiagnostics",
      { ...requestPayload, offset: rows.length },
    );
  }

  function selectGroup(row: DiagnosticGroupRow) {
    setSelectedGroup(row);
    setDetail(null);
    setAffected([]);
    setAffectedTotal(0);
    loadingAffected.current = false;
    groupMembersRequest.current = dashboardClient.send("queryDiagnostics", {
      ...requestPayload,
      groupId: row.groupId,
      offset: 0,
      limit: 200,
    });
  }

  function loadMoreAffected() {
    if (
      !selectedGroup ||
      loadingAffected.current ||
      affected.length >= affectedTotal
    )
      return;
    loadingAffected.current = true;
    groupMembersRequest.current = dashboardClient.send("queryDiagnostics", {
      ...requestPayload,
      groupId: selectedGroup.groupId,
      offset: affected.length,
      limit: 200,
    });
  }

  function inspect(row: BuildDiagnostic) {
    const runId = runByProvider[row.provider];
    if (!runId) return;
    detailRequest.current = dashboardClient.send("inspectDiagnostic", {
      runId,
      fingerprint: row.fingerprint,
    });
  }

  return (
    <section className="view diagnostics-view">
      <ViewHeading
        eyebrow="Investigation"
        title="Diagnostics"
        description="Review release blockers, warnings, and provider evidence without losing your place."
        actions={
          <div className="segmented">
            <button
              className={grouped ? "active" : ""}
              onClick={() => setGrouped(true)}
            >
              Grouped
            </button>
            <button
              className={!grouped ? "active" : ""}
              onClick={() => setGrouped(false)}
            >
              Individual
            </button>
          </div>
        }
      />
      <div className="diagnostic-summary">
        <SummaryChip
          label="Build errors"
          value={summary.blockers}
          tone="error"
          onClick={() => {
            setSeverity("Error");
            setStatus("Unresolved");
          }}
        />
        <SummaryChip
          label="Release requirements remaining"
          value={summary.releaseRequirementsRemaining ?? summary.releaseGatesBlocked}
          tone="error"
          onClick={openReleaseRequirements}
        />
        <SummaryChip
          label="New findings"
          value={summary.new}
          tone="blue"
          onClick={() => setOnlyNew(true)}
        />
        <SummaryChip
          label="Warnings"
          value={summary.warnings}
          tone="warning"
          onClick={() => {
            setSeverity("Warning");
            setStatus("Unresolved");
          }}
        />
        <SummaryChip
          label="Playable impact"
          value={summary.playableImpact}
          tone="blue"
          onClick={() => setReachability("Playable")}
        />
        <SummaryChip
          label="Waived"
          value={summary.waived}
          tone="muted"
          onClick={() => setStatus("Waived")}
        />
        <SummaryChip
          label="Audit information"
          value={summary.information}
          tone="muted"
          onClick={() => {
            setSeverity("Information");
            setStatus("All");
          }}
        />
      </div>
      {releaseRequirements.length > 0 && <section className="panel release-requirements diagnostic-release-requirements" ref={releaseRequirementsRef}>
        <div className="section-heading"><div><p className="eyebrow">Publication readiness</p><h2>Release requirements—not diagnostic findings</h2><p>These items do not come from the informational rows below. Resolve them in the work area named on each item.</p></div></div>
        {releaseRequirements.map(({ provider, requirement }) => <article key={`${provider}:${requirement.id}`}>
          <div><strong>{provider}: {requirement.title}</strong><p>{requirement.explanation}</p></div>
          <button className="button secondary" onClick={() => onNavigate?.(routeForRequirement(requirement))}>{requirement.resolutionLabel}</button>
        </article>)}
      </section>}
      <p className="filter-result-count">
        {summary.matchingFilter.toLocaleString()} of{" "}
        {summary.total.toLocaleString()} findings match the current filters.
        Summary chips always describe the complete provider selection.
      </p>
      <div className="filter-bar">
        <label>
          Severity
          <select
            value={severity}
            onChange={(event) =>
              setSeverity(event.target.value as SeverityChoice)
            }
          >
            <option>Work queue</option>
            <option>Error</option>
            <option>Warning</option>
            <option>Information</option>
            <option>All</option>
          </select>
        </label>
        <label>
          Status
          <select
            value={status}
            onChange={(event) => setStatus(event.target.value as StatusChoice)}
          >
            <option>Unresolved</option>
            <option>Waived</option>
            <option>All</option>
          </select>
        </label>
        <label>
          Playable impact
          <select
            value={reachability}
            onChange={(event) =>
              setReachability(event.target.value as ReachChoice)
            }
          >
            <option>All</option>
            <option>Playable</option>
            <option>Unreachable</option>
          </select>
        </label>
        <label className="search-field">
          Search
          <input
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Code, record, source path, or message"
          />
        </label>
        <details className="more-filters">
          <summary>More filters</summary>
          <div>
            <label>
              Category
              <input
                value={category}
                onChange={(event) => setCategory(event.target.value)}
              />
            </label>
            <label>
              Code
              <input
                value={code}
                onChange={(event) => setCode(event.target.value)}
              />
            </label>
            <label>
              Record type
              <input
                value={recordType}
                onChange={(event) => setRecordType(event.target.value)}
                placeholder="power"
              />
            </label>
            <label className="check-row">
              <input
                type="checkbox"
                checked={onlyNew}
                onChange={(event) => setOnlyNew(event.target.checked)}
              />{" "}
              New only
            </label>
          </div>
        </details>
      </div>

      {!selection.runIds.length ? (
        <EmptyState
          title="No provider results selected"
          text="Run a build or choose a saved build session to review its diagnostics."
        />
      ) : (
        <div
          className={`diagnostic-workspace ${selectedGroup || detail ? "with-detail" : ""}`}
        >
          <section className="data-panel diagnostic-list-panel">
            <div
              className={`data-header ${grouped ? "group-columns" : "diagnostic-columns"}`}
            >
              {grouped ? (
                <>
                  <span>Severity</span>
                  <span>Provider / code</span>
                  <span>Issue</span>
                  <span>Impact</span>
                  <span>Status</span>
                  <span>Count</span>
                </>
              ) : (
                <>
                  <span>Severity</span>
                  <span>Provider / code</span>
                  <span>Record and issue</span>
                  <span>Impact</span>
                  <span>Status</span>
                </>
              )}
            </div>
            <div
              className="virtual-scroll"
              ref={listRef}
              onScroll={(event) => {
                const target = event.currentTarget;
                if (
                  target.scrollTop + target.clientHeight >=
                  target.scrollHeight - 320
                )
                  loadMore();
              }}
            >
              {rows.length === 0 && (
                <EmptyState
                  title="No matching findings"
                  text="Change the filters or build a provider to populate this work queue."
                  compact
                />
              )}
              <div
                className="virtual-space"
                style={{ height: virtualizer.getTotalSize() }}
              >
                {virtualizer
                  .getVirtualItems()
                  .map((item) =>
                    grouped ? (
                      <GroupRow
                        key={(rows[item.index] as DiagnosticGroupRow).groupId}
                        row={rows[item.index] as DiagnosticGroupRow}
                        selected={
                          selectedGroup?.groupId ===
                          (rows[item.index] as DiagnosticGroupRow).groupId
                        }
                        top={item.start}
                        height={item.size}
                        onClick={selectGroup}
                      />
                    ) : (
                      <DiagnosticRow
                        key={(rows[item.index] as BuildDiagnostic).fingerprint}
                        row={rows[item.index] as BuildDiagnostic}
                        selected={
                          detail?.diagnostic.fingerprint ===
                          (rows[item.index] as BuildDiagnostic).fingerprint
                        }
                        top={item.start}
                        height={item.size}
                        onClick={inspect}
                      />
                    ),
                  )}
              </div>
            </div>
            <footer className="data-footer">
              Showing {rows.length.toLocaleString()} of {total.toLocaleString()}{" "}
              {grouped ? "groups" : "findings"}
              {rows.length < total ? " · more load automatically" : ""}
            </footer>
          </section>
          {(selectedGroup || detail) && (
            <DiagnosticDetailPane
              group={selectedGroup}
              affected={affected}
              affectedTotal={affectedTotal}
              detail={detail}
              tab={detailTab}
              running={running}
              onTab={setDetailTab}
              onInspect={inspect}
              onLoadMoreAffected={loadMoreAffected}
              onClose={() => {
                setSelectedGroup(null);
                setDetail(null);
              }}
              onAction={(operation) =>
                detail && onPrepareRule(detail, operation)
              }
              onNavigate={(target, section) => onNavigate?.(target, section)}
              sessionId={sessionId}
            />
          )}
        </div>
      )}
    </section>
  );
}

function isMaintainerReleaseRequirement(requirement: ReleaseRequirement) {
  return requirement.blockingRelease && requirement.owner !== "CI" && requirement.id !== "release-promotion";
}

function DiagnosticDetailPane({
  group,
  affected,
  affectedTotal,
  detail,
  tab,
  onTab,
  onInspect,
  onLoadMoreAffected,
  onClose,
  onAction,
  onNavigate,
}: {
  group: DiagnosticGroupRow | null;
  affected: BuildDiagnostic[];
  affectedTotal: number;
  detail: DiagnosticDetail | null;
  tab: "summary" | "source" | "dependencies" | "changes" | "rules";
  running: boolean;
  onTab: (
    tab: "summary" | "source" | "dependencies" | "changes" | "rules",
  ) => void;
  onInspect: (row: BuildDiagnostic) => void;
  onLoadMoreAffected: () => void;
  onClose: () => void;
  onAction: (operation: "hide" | "expose" | "waive") => void;
  onNavigate: (target: ViewId, section?: "legacy") => void;
  sessionId: string;
}) {
  if (!detail)
    return (
      <aside className="detail-pane">
        <div className="detail-heading">
          <div>
            <p className="eyebrow">Diagnostic group</p>
            <h2>{group?.title}</h2>
          </div>
          <button
            className="icon-button"
            aria-label="Close diagnostic details"
            onClick={onClose}
          >
            ×
          </button>
        </div>
        <p className="detail-message">{group?.message}</p>
        <div className="mini-stats">
          <span>
            <strong>{group?.count}</strong>Total
          </span>
          <span>
            <strong>{group?.playableCount}</strong>Playable
          </span>
          <span>
            <strong>{group?.newCount}</strong>New
          </span>
        </div>
        <h3>Affected records</h3>
        <div
          className="affected-list"
          onScroll={(event) => {
            const target = event.currentTarget;
            if (
              target.scrollTop + target.clientHeight >=
              target.scrollHeight - 160
            )
              onLoadMoreAffected();
          }}
        >
          {affected.map((row) => (
            <button key={row.fingerprint} onClick={() => onInspect(row)}>
              <code>{row.recordKey || "Provider export"}</code>
              <span>{row.message}</span>
            </button>
          ))}
        </div>
        <p className="filter-result-count">
          Showing {affected.length.toLocaleString()} of{" "}
          {affectedTotal.toLocaleString()} affected records
          {affected.length < affectedTotal ? "; more load automatically." : "."}
        </p>
      </aside>
    );
  const diagnostic = detail.diagnostic;
  return (
    <aside className="detail-pane">
      <div className="detail-heading">
        <div>
          <p className="eyebrow">
            {diagnostic.provider} · {diagnostic.code}
          </p>
          <h2>{diagnostic.title}</h2>
        </div>
        <button
          className="icon-button"
          aria-label="Close diagnostic details"
          onClick={onClose}
        >
          ×
        </button>
      </div>
      <p className="detail-message">{diagnostic.message}</p>
      <div className="detail-tabs">
        {(
          ["summary", "source", "dependencies", "changes", "rules"] as const
        ).map((item) => (
          <button
            key={item}
            className={tab === item ? "active" : ""}
            onClick={() => onTab(item)}
          >
            {item}
          </button>
        ))}
      </div>
      <div className="detail-body">
        {tab === "summary" && (
          <>
            <Definition
              label="Severity"
              value={`${diagnostic.severity}${diagnostic.waived ? " · waived" : " · unresolved"}`}
            />
            <Definition
              label="Impact classification"
              value={impactLabel(diagnostic.impact)}
            />
            <Definition
              label="Suggested next step"
              value={
                diagnostic.suggestedResolution ||
                "Review the provider evidence before changing a planner rule."
              }
            />
            {diagnostic.waiverReason && (
              <Definition
                label="Waiver reason"
                value={diagnostic.waiverReason}
              />
            )}
          </>
        )}
        {tab === "source" && (
          <>
            <Definition
              label="Source file"
              value={diagnostic.sourcePath || "No source path supplied"}
            />
            <Definition
              label="Source field"
              value={diagnostic.sourceField || "No individual field supplied"}
            />
            {detail.sourceHash && (
              <Definition label="Source guard" value={detail.sourceHash} />
            )}
            {detail.sourceComparison && (
              <section className="rule-source-comparison">
                <h3>Reviewed source versus current export</h3>
                <p>{detail.sourceComparison.message}</p>
                {detail.sourceComparison.available && <>
                  <Definition label="Reviewed export" value={detail.sourceComparison.reviewedDirectory ?? ""} />
                  <Definition label="Reviewed SHA-256" value={detail.sourceComparison.reviewedHash ?? ""} />
                  <Definition label="Current SHA-256" value={detail.sourceComparison.currentHash ?? ""} />
                  <p>{detail.sourceComparison.changes?.length ?? 0} changed fields</p>
                  {detail.sourceComparison.changes?.map((change) => (
                    <div className="rule-source-change" key={change.path}>
                      <code>{change.path}</code>
                      <div className="diff-grid">
                        <div><strong>Reviewed</strong><pre>{change.reviewed}</pre></div>
                        <div><strong>Current</strong><pre>{change.current}</pre></div>
                      </div>
                    </div>
                  ))}
                </>}
              </section>
            )}
            {detail.sourceAvailable ? (
              <pre className="source-preview">{detail.sourceExcerpt}</pre>
            ) : (
              <p className="empty-copy">
                The source excerpt is unavailable or no longer matches the
                configured export workspace.
              </p>
            )}
          </>
        )}
        {tab === "dependencies" && (
          <>
            <Definition
              label="Why it was retained"
              value={
                diagnostic.dependencyPath ||
                "No playable dependency path was recorded."
              }
            />
            {detail.normalizedRecord?.references.map((reference) => (
              <div
                className="reference-row"
                key={`${reference.relation}:${reference.targetKey}`}
              >
                <span>{reference.relation}</span>
                <code>{reference.targetKey}</code>
              </div>
            ))}
          </>
        )}
        {tab === "changes" &&
          (detail.difference ? (
            <>
              <Definition label="Change" value={detail.difference.difference} />
              <Definition label="Record" value={detail.difference.key} />
              <Definition label="Summary" value={detail.difference.summary} />
            </>
          ) : (
            <p className="empty-copy">
              No matching package difference was recorded.
            </p>
          ))}
        {tab === "rules" &&
          (detail.rules.length ? (
            detail.rules.map((rule) => (
              <article className="rule-mini" key={rule.ruleId}>
                <strong>{rule.ruleId}</strong>
                <span>
                  {rule.kind} · {rule.status}
                </span>
                <p>{rule.reason}</p>
              </article>
            ))
          ) : (
            <p className="empty-copy">
              No rule in this run directly affected this record.
            </p>
          ))}
      </div>
      <div className="detail-actions">
        {detail.navigation.visible && detail.navigation.view && (
          <button
            className="button primary"
            onClick={() =>
              onNavigate(
                detail.navigation.view as ViewId,
                detail.navigation.section,
              )
            }
          >
            {detail.navigation.label}
          </button>
        )}
        <ActionButton
          label="Hide"
          eligibility={detail.actions.hide}
          onClick={() => onAction("hide")}
        />
        <ActionButton
          label="Waive"
          eligibility={detail.actions.waive}
          onClick={() => onAction("waive")}
        />
        <ActionButton
          label="Expose"
          eligibility={detail.actions.expose}
          primary
          onClick={() => onAction("expose")}
        />
      </div>
    </aside>
  );
}

function GroupRow({
  row,
  selected,
  top,
  height,
  onClick,
}: {
  row: DiagnosticGroupRow;
  selected: boolean;
  top: number;
  height: number;
  onClick: (row: DiagnosticGroupRow) => void;
}) {
  return (
    <button
      className={`data-row group-columns ${selected ? "selected" : ""}`}
      style={{ transform: `translateY(${top}px)`, height }}
      onClick={() => onClick(row)}
    >
      <SeverityCell severity={row.severity} />
      <span>
        <strong>{row.provider}</strong>
        <small>{row.code}</small>
      </span>
      <span>
        <strong>{row.title}</strong>
        <small>{row.contentCategory || row.message}</small>
      </span>
      <span>
        {row.playableCount
          ? `${row.playableCount} playable`
          : "No playable path"}
      </span>
      <span>{row.waivedCount === row.count ? "Waived" : "Unresolved"}</span>
      <strong>{row.count.toLocaleString()}</strong>
    </button>
  );
}
function DiagnosticRow({
  row,
  selected,
  top,
  height,
  onClick,
}: {
  row: BuildDiagnostic;
  selected: boolean;
  top: number;
  height: number;
  onClick: (row: BuildDiagnostic) => void;
}) {
  return (
    <button
      className={`data-row diagnostic-columns ${selected ? "selected" : ""}`}
      style={{ transform: `translateY(${top}px)`, height }}
      onClick={() => onClick(row)}
    >
      <SeverityCell severity={row.severity} />
      <span>
        <strong>{row.provider}</strong>
        <small>{row.code}</small>
      </span>
      <span>
        <strong>{row.recordKey || "Provider export"}</strong>
        <small>{row.title}</small>
      </span>
      <span>{impactShortLabel(row.impact)}</span>
      <span>{row.waived ? "Waived" : "Unresolved"}</span>
    </button>
  );
}
function SeverityCell({ severity }: { severity: Severity }) {
  return (
    <span className="severity-cell">
      <i className={severity.toLowerCase()} />
      {severity}
    </span>
  );
}
function SummaryChip({
  label,
  value,
  tone,
  onClick,
}: {
  label: string;
  value: number;
  tone: string;
  onClick: () => void;
}) {
  return (
    <button className={`summary-chip ${tone}`} onClick={onClick}>
      <span>{label}</span>
      <strong>{value.toLocaleString()}</strong>
    </button>
  );
}
function routeForRequirement(requirement: ReleaseRequirement): ViewId {
  switch (requirement.resolutionRoute) {
    case "BuildTranslations": return "translations";
    case "CatalogCoverage": return "catalog-coverage";
    case "DatabaseOutput": return "package";
    case "Overview": return "overview";
    case "Changes": return "changes";
    case "Rules": return "rules";
    default: return "diagnostics";
  }
}
function Definition({ label, value }: { label: string; value: string }) {
  return (
    <div className="definition">
      <span>{label}</span>
      <p>{value}</p>
    </div>
  );
}
function ActionButton({
  label,
  eligibility,
  primary,
  onClick,
}: {
  label: string;
  eligibility: { visible: boolean; allowed: boolean; reason: string };
  primary?: boolean;
  onClick: () => void;
}) {
  return eligibility.visible ? (
    <button
      className={`button ${primary ? "primary" : "secondary"}`}
      disabled={!eligibility.allowed}
      title={eligibility.reason}
      onClick={onClick}
    >
      {label}
    </button>
  ) : null;
}
export function EmptyState({
  title,
  text,
  compact = false,
}: {
  title: string;
  text: string;
  compact?: boolean;
}) {
  return (
    <div className={`empty-state ${compact ? "compact" : ""}`}>
      <strong>{title}</strong>
      <span>{text}</span>
    </div>
  );
}
function severitiesFor(choice: SeverityChoice): Severity[] {
  if (choice === "Work queue") return ["Error", "Warning"];
  if (choice === "All") return [];
  return [choice];
}
function dedupeGroups(rows: DiagnosticGroupRow[]) {
  return [...new Map(rows.map((row) => [row.groupId, row])).values()];
}
function dedupeDiagnostics(rows: BuildDiagnostic[]) {
  return [...new Map(rows.map((row) => [row.fingerprint, row])).values()];
}
function impactShortLabel(impact: BuildDiagnostic["impact"]) {
  if (impact === "PlayableCalculation") return "Playable calculation";
  if (impact === "PlayablePresentation") return "Playable text/UI";
  if (impact === "HiddenDependency") return "Hidden dependency";
  if (impact === "OutsideRetainedScope") return "Outside scope";
  return "Source unresolved";
}
function impactLabel(impact: BuildDiagnostic["impact"]) {
  if (impact === "PlayableCalculation")
    return "Can affect a playable calculation.";
  if (impact === "PlayablePresentation")
    return "Affects player-facing text or presentation, but not calculations.";
  if (impact === "HiddenDependency")
    return "Affects hidden data retained by a playable dependency.";
  if (impact === "OutsideRetainedScope")
    return "The affected source record is outside this database's retained scope.";
  return "The source finding could not yet be associated with a normalized record.";
}
