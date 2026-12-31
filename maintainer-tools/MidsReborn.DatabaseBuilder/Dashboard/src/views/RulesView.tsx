import { useEffect, useRef, useState } from "react";
import { dashboardClient } from "../DashboardClient";
import type {
  LegacyCompatibilityEntry,
  LegacyReviewBatch,
  LegacySummary,
  PagedResult,
  PowerCorrectionInspection,
  ProviderId,
  RuleAuditEntry,
  RunSelection,
} from "../protocol";
import { EmptyState } from "./DiagnosticsView";
import { StatusBadge, ViewHeading } from "./OverviewView";

export function RulesView({
  selection,
  providerScope,
  runByProvider,
  sessionId,
  running,
  latestRunIds,
  initialTab = "rules",
}: {
  selection: RunSelection;
  providerScope: ProviderId | "All";
  runByProvider: Partial<Record<ProviderId, string>>;
  sessionId: string;
  running: boolean;
  latestRunIds: string[];
  initialTab?: "rules" | "legacy";
}) {
  const [tab, setTab] = useState<"rules" | "legacy" | "corrections">(initialTab);
  useEffect(() => setTab(initialTab), [initialTab]);
  const homecomingRun = runByProvider.Homecoming ?? "";
  return (
    <section className="view">
      <ViewHeading
        eyebrow="Reviewed behavior"
        title="Provider rule audit"
        description="Audit provider facts, planner rules, and Homecoming character-build translation metadata."
        actions={
          <div className="segmented">
            <button
              className={tab === "rules" ? "active" : ""}
              onClick={() => setTab("rules")}
            >
              Rules
            </button>
            <button
              className={tab === "legacy" ? "active" : ""}
              onClick={() => setTab("legacy")}
            >
              Build-file translations
            </button>
            <button
              className={tab === "corrections" ? "active" : ""}
              onClick={() => setTab("corrections")}
            >
              Power corrections
            </button>
          </div>
        }
      />
      {tab === "rules" ? (
        <RuleAudit
          selection={selection}
          providerScope={providerScope}
          runByProvider={runByProvider}
          latestRunIds={latestRunIds}
        />
      ) : tab === "corrections" ? (
        <PowerCorrections
          providerScope={providerScope}
          runByProvider={runByProvider}
          sessionId={sessionId}
          running={running}
          latestRunIds={latestRunIds}
        />
      ) : (
        <LegacyAudit
          runId={homecomingRun}
          sessionId={sessionId}
          running={running}
          readOnly={!latestRunIds.includes(homecomingRun)}
        />
      )}
    </section>
  );
}

function PowerCorrections({
  providerScope,
  runByProvider,
  sessionId,
  running,
  latestRunIds,
}: {
  providerScope: ProviderId | "All";
  runByProvider: Partial<Record<ProviderId, string>>;
  sessionId: string;
  running: boolean;
  latestRunIds: string[];
}) {
  const available = Object.keys(runByProvider).filter(
    (provider) => !!runByProvider[provider as ProviderId],
  ) as ProviderId[];
  const [chosenProvider, setChosenProvider] = useState<ProviderId>("Homecoming");
  const provider = providerScope !== "All" && runByProvider[providerScope]
    ? providerScope
    : available.includes(chosenProvider) ? chosenProvider : available[0];
  const runId = provider ? runByProvider[provider] ?? "" : "";
  const readOnly = !runId || !latestRunIds.includes(runId);
  const [key, setKey] = useState("");
  const [inspection, setInspection] = useState<PowerCorrectionInspection | null>(null);
  const [kind, setKind] = useState<"click-buff" | "effect-applicability" | "planner-input">("click-buff");
  const [selector, setSelector] = useState("");
  const [isPvp, setIsPvp] = useState("EITHER");
  const [clickBuff, setClickBuff] = useState(true);
  const [inputKey, setInputKey] = useState("");
  const [inputLabel, setInputLabel] = useState("");
  const [inputMinimum, setInputMinimum] = useState(0);
  const [inputMaximum, setInputMaximum] = useState(0);
  const [inputDefault, setInputDefault] = useState(0);
  const [bindingSelectors, setBindingSelectors] = useState<string[]>([]);
  const [reason, setReason] = useState("");
  const request = useRef("");
  useEffect(() => dashboardClient.subscribe((envelope) => {
    if (envelope.type !== "powerCorrectionInspection" || envelope.requestId !== request.current) return;
    const inspected = envelope.payload as PowerCorrectionInspection;
    setInspection(inspected);
    setClickBuff(!inspected.generatedClickBuff);
    setSelector(inspected.effectGroups[0]?.selector ?? "");
    setIsPvp(inspected.effectGroups[0]?.sourceIsPvp === "EITHER" ? "PVE_ONLY" : "EITHER");
    selectInput(inspected.plannerInputs?.[0]);
    setReason("");
  }), []);
  useEffect(() => { setInspection(null); }, [provider, runId]);
  const group = inspection?.effectGroups.find((item) => item.selector === selector);
  const input = inspection?.plannerInputs?.find((item) => item.key === inputKey);
  const inputChanged = !!input && (inputLabel !== input.source.label ||
    inputMinimum !== input.source.minimum || inputMaximum !== input.source.maximum ||
    inputDefault !== input.source.defaultValue ||
    bindingSelectors.some((binding, index) => binding !== input.source.bindings[index]?.sourceSelector));
  const inputValid = !!input && !!inputLabel.trim() && inputMinimum >= 0 &&
    inputMaximum >= inputMinimum && inputDefault >= inputMinimum && inputDefault <= inputMaximum &&
    bindingSelectors.length === input.source.bindings.length && bindingSelectors.every((value) => !!value.trim());
  function selectInput(selected: PowerCorrectionInspection["plannerInputs"][number] | undefined) {
    setInputKey(selected?.key ?? "");
    setInputLabel(selected?.compiled.label ?? "");
    setInputMinimum(selected?.compiled.minimum ?? 0);
    setInputMaximum(selected?.compiled.maximum ?? 0);
    setInputDefault(selected?.compiled.defaultValue ?? 0);
    setBindingSelectors(selected?.compiled.bindings.map((binding) => binding.sourceSelector) ?? []);
  }
  function inspect() {
    if (!provider || !runId || !key.trim() || running || readOnly) return;
    setInspection(null);
    request.current = dashboardClient.send("inspectPowerCorrection", {
      provider, runId, key: key.trim(),
    });
  }
  function prepare() {
    if (!inspection || !reason.trim() || running || readOnly) return;
    if (kind === "effect-applicability" && (!group || isPvp === group.sourceIsPvp)) return;
    if (kind === "planner-input" && (!inputValid || !inputChanged || !input)) return;
    dashboardClient.send("prepareRuleChange", {
      sessionId, runId, provider: inspection.provider, key: inspection.key,
      operation: kind, expectedSourceHash: inspection.sourceHash,
      sourceSelector: kind === "click-buff" ? "planner_click_buff" :
        kind === "planner-input" ? `planner_inputs[${inputKey}]` : selector,
      expectedClickBuff: kind === "click-buff" ? inspection.generatedClickBuff : undefined,
      clickBuff: kind === "click-buff" ? clickBuff : undefined,
      expectedIsPvp: kind === "effect-applicability" ? group?.sourceIsPvp : undefined,
      isPvp: kind === "effect-applicability" ? isPvp : undefined,
      plannerInput: kind === "planner-input" && input ? {
        inputKey,
        expected: input.source,
        corrected: {
          ...input.compiled,
          label: inputLabel,
          minimum: inputMinimum,
          maximum: inputMaximum,
          defaultValue: inputDefault,
          bindings: input.compiled.bindings.map((binding, index) => ({
            ...binding, sourceSelector: bindingSelectors[index],
          })),
        },
      } : undefined,
      reason: reason.trim(),
    });
  }
  return <section className="panel compact-panel">
    <div className="section-heading"><div><p className="eyebrow">Reviewed source correction</p><h2>Inspect a power</h2></div></div>
    <p className="muted-copy">Enter an exact power key. The Builder checks the current Omni source, shows the generated value and any existing correction, then previews a typed rule before approval and rebuild.</p>
    {available.length === 0 ? <EmptyState title="No completed provider result" text="Build a provider before reviewing power corrections." compact /> : <>
      <div className="filter-bar compact">
        <label>Provider<select value={provider} onChange={(event) => setChosenProvider(event.target.value as ProviderId)} disabled={providerScope !== "All"}>{available.map((item) => <option key={item}>{item}</option>)}</select></label>
        <label className="search-field">Power stable key<input value={key} onChange={(event) => { setKey(event.target.value); setInspection(null); }} placeholder="power:Category.Set.Power" /></label>
        <button className="button secondary" disabled={running || readOnly || !key.trim()} onClick={inspect}>Inspect source</button>
      </div>
      {readOnly && <p className="notice-line">Select the latest provider result to draft a correction.</p>}
      {inspection && <div className="detail-pane">
        <h3>{inspection.displayName}</h3>
        <Definition label="Stable key" value={inspection.key} />
        <Definition label="Omni source" value={inspection.sourcePath} />
        <Definition label="Source SHA-256" value={inspection.sourceHash} />
        <label>Correction<select value={kind} onChange={(event) => setKind(event.target.value as typeof kind)}><option value="click-buff">Click-buff switch</option><option value="effect-applicability">Effect PvE/PvP applicability</option><option value="planner-input">Power-local slider</option></select></label>
        {kind === "click-buff" ? <>
          <Definition label="Generated original" value={String(inspection.generatedClickBuff)} />
          <Definition label="Current compiled value" value={String(inspection.compiledClickBuff)} />
          {inspection.clickBuffRuleId && <Definition label="Existing reviewed rule" value={inspection.clickBuffRuleId} />}
          <label>Corrected click-buff value<select value={String(clickBuff)} onChange={(event) => setClickBuff(event.target.value === "true")}><option value="true">Yes, show active buff switch</option><option value="false">No active buff switch</option></select></label>
        </> : kind === "effect-applicability" ? <>
          <label>Exact effect group<select value={selector} onChange={(event) => { const next = inspection.effectGroups.find((item) => item.selector === event.target.value); setSelector(event.target.value); setIsPvp(next?.sourceIsPvp === "EITHER" ? "PVE_ONLY" : "EITHER"); }}>{inspection.effectGroups.map((item) => <option key={item.selector} value={item.selector}>{item.selector} · {item.templateCount} templates · source {item.sourceIsPvp}</option>)}</select></label>
          {group && <><Definition label="Original applicability" value={group.sourceIsPvp} /><Definition label="Current compiled value" value={group.compiledIsPvp} />{group.ruleId && <Definition label="Existing reviewed rule" value={group.ruleId} />}</>}
          <label>Corrected applicability<select value={isPvp} onChange={(event) => setIsPvp(event.target.value)}><option value="EITHER">PvE and PvP</option><option value="PVE_ONLY">PvE only</option><option value="PVP_ONLY">PvP only</option></select></label>
        </> : <>
          <p className="muted-copy">Edit one existing power-local slider. Each binding must point to an exact authored effect; review the YAML before approval.</p>
          {inspection.plannerInputs.length === 0 ? <p className="notice-line">This power has no generated local sliders to correct.</p> : <>
            <label>Existing slider<select value={inputKey} onChange={(event) => selectInput(inspection.plannerInputs.find((item) => item.key === event.target.value))}>{inspection.plannerInputs.map((item) => <option key={item.key} value={item.key}>{item.key} · {item.kind}</option>)}</select></label>
            {input && <>
              <Definition label="Generated original" value={`${input.source.label}: ${input.source.minimum}–${input.source.maximum}, default ${input.source.defaultValue}`} />
              <Definition label="Current compiled value" value={`${input.compiled.label}: ${input.compiled.minimum}–${input.compiled.maximum}, default ${input.compiled.defaultValue}`} />
              {input.ruleId && <Definition label="Existing reviewed rule" value={input.ruleId} />}
              <label>Slider label<input value={inputLabel} onChange={(event) => setInputLabel(event.target.value)} /></label>
              <label>Minimum<input type="number" value={inputMinimum} onChange={(event) => setInputMinimum(Number(event.target.value))} /></label>
              <label>Maximum<input type="number" value={inputMaximum} onChange={(event) => setInputMaximum(Number(event.target.value))} /></label>
              <label>Default<input type="number" value={inputDefault} onChange={(event) => setInputDefault(Number(event.target.value))} /></label>
              {input.compiled.bindings.map((binding, index) => <div key={`${binding.kind}:${binding.powerKey}:${index}`}>
                <Definition label={`Binding ${index + 1}`} value={`${binding.kind} · ${binding.powerKey}`} />
                <Definition label="Generated source selector" value={input.source.bindings[index]?.sourceSelector ?? "Missing"} />
                <label>Effect selector<input value={bindingSelectors[index] ?? ""} onChange={(event) => setBindingSelectors((current) => current.map((value, position) => position === index ? event.target.value : value))} /></label>
              </div>)}
            </>}
          </>}
        </>}
        <label>Evidence and reason<textarea value={reason} onChange={(event) => setReason(event.target.value)} placeholder="Explain the exact source or game evidence for this correction." /></label>
        <button className="button primary" disabled={running || readOnly || !reason.trim() || (kind === "click-buff" ? clickBuff === inspection.generatedClickBuff : kind === "planner-input" ? !inputValid || !inputChanged : !group || isPvp === group.sourceIsPvp)} onClick={prepare}>Preview correction YAML</button>
      </div>}
    </>}
  </section>;
}

function RuleAudit({
  selection,
  providerScope,
  runByProvider,
  latestRunIds,
}: {
  selection: RunSelection;
  providerScope: ProviderId | "All";
  runByProvider: Partial<Record<ProviderId, string>>;
  latestRunIds: string[];
}) {
  const [status, setStatus] = useState("All");
  const [kind, setKind] = useState("All");
  const [search, setSearch] = useState("");
  const [rows, setRows] = useState<RuleAuditEntry[]>([]);
  const [total, setTotal] = useState(0);
  const [selected, setSelected] = useState<RuleAuditEntry | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [loading, setLoading] = useState(false);
  const request = useRef("");
  const loadingMore = useRef(false);
  const effectiveRunIds =
    providerScope === "All"
      ? selection.runIds.length
        ? selection.runIds
        : latestRunIds
      : runByProvider[providerScope]
        ? [runByProvider[providerScope]!]
        : latestRunIds;
  const query = {
    runIds: effectiveRunIds,
    provider: providerScope === "All" ? null : providerScope,
    kind: kind === "All" ? null : kind,
    status: status === "All" ? null : status,
    search,
    offset: 0,
    limit: 200,
  };
  useEffect(
    () =>
      dashboardClient.subscribe((envelope) => {
        if (
          envelope.type !== "ruleAuditsPage" ||
          envelope.requestId !== request.current
        )
          return;
        const page = envelope.payload as PagedResult<RuleAuditEntry>;
        setRows((current) =>
          page.offset === 0
            ? page.rows
            : dedupeRules([...current, ...page.rows]),
        );
        setTotal(page.total);
        setLoaded(true);
        setLoading(false);
        loadingMore.current = false;
        if (page.offset === 0)
          setSelected((current) =>
            current && page.rows.some((row) => row.ruleId === current.ruleId)
              ? current
              : null,
          );
      }),
    [],
  );
  useEffect(() => {
    if (!effectiveRunIds.length) {
      setLoaded(false);
      setLoading(false);
      return;
    }
    setLoading(true);
    loadingMore.current = true;
    const timer = window.setTimeout(
      () => (request.current = dashboardClient.send("queryRuleAudits", query)),
      200,
    );
    return () => clearTimeout(timer);
  }, [effectiveRunIds.join("|"), providerScope, kind, status, search]);
  function more() {
    if (loadingMore.current || rows.length >= total) return;
    loadingMore.current = true;
    request.current = dashboardClient.send("queryRuleAudits", {
      ...query,
      offset: rows.length,
    });
  }
  return (
    <>
      <div className="filter-bar compact">
        <label>
          Rule kind
          <select
            value={kind}
            onChange={(event) => setKind(event.target.value)}
          >
            <option>All</option>
            <option>ProviderFact</option>
            <option>SharedPlannerOverride</option>
            <option>ProviderPlannerOverride</option>
            <option>DiagnosticWaiver</option>
            <option>PlannerStateFamily</option>
            <option>ImportRule</option>
            <option>TransformRule</option>
            <option>CompatibilityRule</option>
            <option>ExclusionRule</option>
            <option>StaticProjectionRule</option>
            <option>LegacyPowersetAlias</option>
            <option>LegacyMappingOverride</option>
            <option>LegacyBuildTranslation</option>
          </select>
        </label>
        <label>
          Status
          <select
            value={status}
            onChange={(event) => setStatus(event.target.value)}
          >
            <option>All</option>
            <option>Applied</option>
            <option>SupersededByOmni</option>
            <option>Unused</option>
            <option>Blocked</option>
            <option>Incomplete</option>
          </select>
        </label>
        <label className="search-field">
          Search
          <input
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Rule ID or target key"
          />
        </label>
      </div>
      <div className={`two-pane-list ${selected ? "with-detail" : ""}`}>
        <section className="data-panel">
          <div className="data-header rule-columns">
            <span>Provider</span>
            <span>Kind / status</span>
            <span>Rule and target</span>
            <span>Records</span>
          </div>
          <div
            className="plain-scroll"
            onScroll={(event) => {
              const target = event.currentTarget;
              if (
                target.scrollTop + target.clientHeight >=
                target.scrollHeight - 240
              )
                more();
            }}
          >
            {rows.length ? (
              rows.map((row) => (
                <button
                  className={`plain-row rule-columns ${selected?.ruleId === row.ruleId ? "selected" : ""}`}
                  key={`${row.provider}:${row.ruleId}`}
                  onClick={() => setSelected(row)}
                >
                  <strong>{row.provider}</strong>
                  <span>
                    <strong>{row.kind}</strong>
                    <small>
                      {row.status}
                      {row.temporaryFallback ? " · temporary" : ""}
                    </small>
                  </span>
                  <span>
                    <strong>{row.ruleId}</strong>
                    <small>{row.targetKey || "No record target"}</small>
                  </span>
                  <strong>
                    {(row.affectedRecordCount ?? row.recordsChanged.length).toLocaleString()}
                  </strong>
                </button>
              ))
            ) : !effectiveRunIds.length ? (
              <EmptyState
                title="No completed provider result"
                text="Build the selected provider or select a completed build session to inspect its rule audit."
                compact
              />
            ) : loading || !loaded ? (
              <EmptyState
                title="Loading provider rules"
                text="The previous audit remains available until this completed run returns."
                compact
              />
            ) : (
              <EmptyState
                title="No authored rules in this selection"
                text="This build did not declare any provider facts, planner overrides, waivers, planner-state families, or compatibility rules."
                compact
              />
            )}
          </div>
          <footer className="data-footer">
            {loading ? "Loading latest completed audit… · " : ""}Showing{" "}
            {rows.length.toLocaleString()} of {total.toLocaleString()} rule entries
          </footer>
        </section>
        {selected && (
          <RuleDetail selected={selected} onClose={() => setSelected(null)} />
        )}
      </div>
    </>
  );
}

function LegacyAudit({
  runId,
  sessionId,
  running,
  readOnly,
}: {
  runId: string;
  sessionId: string;
  running: boolean;
  readOnly: boolean;
}) {
  const [status, setStatus] = useState("Resolved");
  const [kind, setKind] = useState("All");
  const [method, setMethod] = useState("All");
  const [search, setSearch] = useState("");
  const [rows, setRows] = useState<LegacyCompatibilityEntry[]>([]);
  const [total, setTotal] = useState(0);
  const [selected, setSelected] = useState<LegacyCompatibilityEntry | null>(
    null,
  );
  const [summary, setSummary] = useState<LegacySummary | null>(null);
  const [targetKey, setTargetKey] = useState("");
  const [reason, setReason] = useState("");
  const [batch, setBatch] = useState<LegacyReviewBatch | null>(null);
  const request = useRef("");
  const summaryRequest = useRef("");
  const batchRequest = useRef("");
  const loading = useRef(false);
  const query = {
    runId,
    status: status === "All" ? null : status,
    kind: kind === "All" ? null : kind,
    method: method === "All" ? null : method,
    search,
    offset: 0,
    limit: 200,
  };
  useEffect(
    () =>
      dashboardClient.subscribe((envelope) => {
        if (
          envelope.type === "legacyCompatibilityPage" &&
          envelope.requestId === request.current
        ) {
          const page =
            envelope.payload as PagedResult<LegacyCompatibilityEntry>;
          setRows((current) =>
            page.offset === 0
              ? page.rows
              : dedupeLegacy([...current, ...page.rows]),
          );
          setTotal(page.total);
          loading.current = false;
        }
        if (
          envelope.type === "legacySummary" &&
          envelope.requestId === summaryRequest.current
        )
          setSummary(envelope.payload as LegacySummary);
        if (
          envelope.type === "legacyReviewBatch" &&
          envelope.requestId === batchRequest.current
        )
          setBatch(envelope.payload as LegacyReviewBatch);
      }),
    [],
  );
  useEffect(() => {
    setRows([]);
    setTotal(0);
    setSelected(null);
    if (!runId) return;
    batchRequest.current = dashboardClient.send("queryLegacyReviewBatch", {
      runId,
    });
    summaryRequest.current = dashboardClient.send("queryLegacySummary", { runId });
    const timer = window.setTimeout(
      () =>
        (request.current = dashboardClient.send(
          "queryLegacyCompatibility",
          query,
        )),
      200,
    );
    return () => clearTimeout(timer);
  }, [runId, status, kind, method, search]);
  function more() {
    if (loading.current || rows.length >= total) return;
    loading.current = true;
    request.current = dashboardClient.send("queryLegacyCompatibility", {
      ...query,
      offset: rows.length,
    });
  }
  function choose(row: LegacyCompatibilityEntry) {
    setSelected(row);
    setTargetKey(row.targetDataKey);
    setReason("");
  }
  function stage(intentionallyUnmapped: boolean) {
    if (!selected || running || readOnly) return;
    batchRequest.current = dashboardClient.send("stageLegacyDecision", {
      runId,
      kind: selected.kind,
      staticIndex: selected.staticIndex,
      legacyName: selected.legacyName,
      legacyFullName: selected.legacyFullName,
      targetKey: intentionallyUnmapped ? "" : targetKey,
      intentionallyUnmapped,
      reason,
    });
  }
  if (!runId)
    return (
      <EmptyState
        title="No Homecoming result selected"
        text="Character-build translations are Homecoming-specific. Select or build Homecoming to inspect the old-build lookup map."
      />
    );
  // Historical evidence remains fully inspectable, but its decision controls are disabled.
  running = running || readOnly;
  const staged = selected
    ? batch?.decisions.find(
        (item) =>
          item.kind === selected.kind &&
          item.staticIndex === selected.staticIndex &&
          item.legacyName === selected.legacyName &&
          item.legacyFullName === selected.legacyFullName,
      )
    : undefined;
  return (
    <>
      <section className="panel compact-panel">
        <div className="section-heading">
          <div>
            <p className="eyebrow">Optional build-file translation corrections</p>
            <h2>
              {batch?.dirtyCount ?? 0} pending change
              {batch?.dirtyCount === 1 ? "" : "s"}
            </h2>
          </div>
          <StatusBadge
            value={batch?.stale ? "stale" : (batch?.status ?? "clean")}
          />
        </div>
        <p className="muted-copy">
          This is not a database-content review. Add a correction only when an
          actual imported character build reports that an old index or exact name
          no longer resolves. Staged corrections do not change YAML or rebuild
          until the combined diff is approved.
        </p>
        {batch?.message && <p className="notice-line">{batch.message}</p>}
        <div className="detail-actions">
          <button
            className="button secondary"
            disabled={running || !batch?.dirtyCount}
            onClick={() =>
              (batchRequest.current = dashboardClient.send(
                "discardLegacyReviewBatch",
                { runId },
              ))
            }
          >
            Discard staged
          </button>
          <button
            className="button primary"
            disabled={running || !batch?.dirtyCount || batch?.stale}
            onClick={() =>
              dashboardClient.send("prepareLegacyReviewBatch", { runId })
            }
          >
            Review combined YAML and rebuild once
          </button>
        </div>
      </section>
      {summary && (
        <div className="legacy-summary-grid" aria-label="Character-build translation summary">
          <button onClick={() => { setStatus("All"); setMethod("All"); }}><strong>{summary.total.toLocaleString()}</strong><span>Lookup rows</span></button>
          <button onClick={() => { setStatus("Resolved"); setMethod("All"); }}><strong>{summary.resolved.toLocaleString()}</strong><span>Current targets</span></button>
          <button onClick={() => { setStatus("Resolved"); setMethod("ExactStableKey"); }}><strong>{summary.exact.toLocaleString()}</strong><span>Exact matches</span></button>
          <button onClick={() => { setStatus("Resolved"); setMethod("ReviewedOverride"); }}><strong>{summary.reviewedCorrections.toLocaleString()}</strong><span>Reviewed renames</span></button>
          <button onClick={() => { setStatus("Unresolved"); setMethod("All"); }}><strong>{summary.unavailable.toLocaleString()}</strong><span>No current target</span></button>
          <button onClick={() => { setStatus("IntentionallyUnmapped"); setMethod("All"); }}><strong>{summary.retired.toLocaleString()}</strong><span>Retired</span></button>
        </div>
      )}
      <div className="filter-bar compact legacy-filters">
        <label>
          Status
          <select
            value={status}
            onChange={(event) => setStatus(event.target.value)}
          >
            <option>All</option>
            <option>Resolved</option>
            <option>IntentionallyUnmapped</option>
            <option>Unresolved</option>
          </select>
        </label>
        <label>
          Record kind
          <select
            value={kind}
            onChange={(event) => setKind(event.target.value)}
          >
            <option>All</option>
            <option>Power</option>
            <option>Enhancement</option>
            <option>EnhancementSet</option>
          </select>
        </label>
        <label>
          Resolution
          <select
            value={method}
            onChange={(event) => setMethod(event.target.value)}
          >
            <option>All</option>
            <option>ReviewedOverride</option>
            <option>ReviewedProviderAlias</option>
            <option>ExactStableKey</option>
            <option>ExactLegacyFullName</option>
            <option>None</option>
          </select>
        </label>
        <label className="search-field">
          Search
          <input
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Legacy name, old target, new stable key, or reason"
          />
        </label>
      </div>
      <div className={`two-pane-list ${selected ? "with-detail" : ""}`}>
        <section className="data-panel">
          <div className="data-header legacy-columns">
            <span>Status</span>
            <span>Kind / index</span>
            <span>Legacy identity</span>
            <span>Resolution</span>
          </div>
          <div
            className="plain-scroll"
            onScroll={(event) => {
              const target = event.currentTarget;
              if (
                target.scrollTop + target.clientHeight >=
                target.scrollHeight - 240
              )
                more();
            }}
          >
            {rows.map((row) => (
              <button
                className={`plain-row legacy-columns ${selected === row ? "selected" : ""}`}
                key={`${row.kind}:${row.staticIndex ?? "set"}:${row.legacyFullName}`}
                onClick={() => choose(row)}
              >
                <StatusBadge value={row.status} />
                <span>
                  <strong>{row.kind}</strong>
                  <small>{row.staticIndex ?? "No numeric index"}</small>
                </span>
                <span>
                  <strong>{row.legacyName || row.legacyFullName}</strong>
                  <small>{row.legacyFullName}</small>
                </span>
                <span>
                  <strong>{row.resolutionMethod}</strong>
                  <small>{row.targetDataKey || "No current target"}</small>
                </span>
              </button>
            ))}
          </div>
          <footer className="data-footer">
            Showing {rows.length.toLocaleString()} of {total.toLocaleString()}{" "}
            character-build translation rows
          </footer>
        </section>
        {selected && (
          <aside className="detail-pane">
            <div className="detail-heading">
              <div>
                <p className="eyebrow">
                  Line {selected.sourceLine} · {selected.kind}
                </p>
                <h2>{selected.legacyName || selected.legacyFullName}</h2>
              </div>
              <button
                className="icon-button"
                aria-label="Close legacy details"
                onClick={() => setSelected(null)}
              >
                ×
              </button>
            </div>
            <StatusBadge value={staged ? "staged" : selected.status} />
            <Definition
              label="Legacy full name"
              value={selected.legacyFullName}
            />
            <Definition
              label="Original snapshot target"
              value={selected.originalTarget || "Blank"}
            />
            <Definition
              label="Resolved stable key"
              value={
                staged?.targetKey ||
                selected.targetDataKey ||
                "No current target"
              }
            />
            <Definition
              label="Resolution method"
              value={
                staged
                  ? staged.intentionallyUnmapped
                    ? "Staged intentionally unmapped"
                    : "Staged exact mapping"
                  : selected.resolutionMethod
              }
            />
            <Definition
              label="How this row is used"
              value={selected.applicabilityEvidence}
            />
            <Definition
              label="Evidence / reason"
              value={staged?.reason || selected.reason}
            />
            <Definition
              label="Snapshot SHA-256"
              value={selected.snapshotHash}
            />
            {selected.status === "Unresolved" && (
              <section className="legacy-resolution">
                <h3>Correction for a confirmed build-load failure</h3>
                <p className="empty-copy">
                  Do not resolve this merely because the row is listed. If an actual
                  character build uses this old reference, enter its exact current
                  stable key or document that the historical selection was retired.
                  The host accepts only a target already present in the current
                  planner database. Staging does not write rules or start a build.
                </p>
                <label>
                  Exact target stable key
                  <input
                    value={targetKey}
                    onChange={(event) => setTargetKey(event.target.value)}
                    placeholder="power:Category.Set.Power"
                  />
                </label>
                <label>
                  Review reason
                  <textarea
                    value={reason}
                    onChange={(event) => setReason(event.target.value)}
                    placeholder="Explain the provider/source evidence for this decision."
                  />
                </label>
                <div className="detail-actions">
                  {staged && (
                    <button
                      className="button secondary"
                      disabled={running}
                      onClick={() =>
                        (batchRequest.current = dashboardClient.send(
                          "undoLegacyDecision",
                          {
                            runId,
                            kind: selected.kind,
                            staticIndex: selected.staticIndex,
                            legacyName: selected.legacyName,
                            legacyFullName: selected.legacyFullName,
                          },
                        ))
                      }
                    >
                      Undo staged choice
                    </button>
                  )}
                  <button
                    className="button secondary"
                    disabled={running || !reason.trim()}
                    onClick={() => stage(true)}
                  >
                    Stage intentionally unmapped
                  </button>
                  <button
                    className="button primary"
                    disabled={running || !reason.trim() || !targetKey.trim()}
                    onClick={() => stage(false)}
                  >
                    Stage exact target
                  </button>
                </div>
              </section>
            )}
          </aside>
        )}
      </div>
    </>
  );
}

function RuleDetail({
  selected,
  onClose,
}: {
  selected: RuleAuditEntry;
  onClose: () => void;
}) {
  return (
    <aside className="detail-pane">
      <div className="detail-heading">
        <div>
          <p className="eyebrow">
            {selected.provider} · {selected.kind}
          </p>
          <h2>{selected.ruleId}</h2>
        </div>
        <button
          className="icon-button"
          aria-label="Close rule details"
          onClick={onClose}
        >
          ×
        </button>
      </div>
      <StatusBadge value={selected.status} />
      <p className="detail-message">{selected.reason}</p>
      {selected.diagnosticMessage &&
        selected.diagnosticMessage !== selected.reason && (
          <p className="notice-line">{selected.diagnosticMessage}</p>
        )}
      <Definition
        label="Target"
        value={selected.targetKey || "No record target"}
      />
      <Definition label="Rule file" value={selected.ruleFile} />
      <Definition
        label="Source"
        value={selected.sourcePath || "No source record"}
      />
      <Definition
        label="Expected hash"
        value={selected.expectedSourceHash || "Not applicable"}
      />
      <Definition
        label="Server reference"
        value={selected.semanticReference || "Not supplied"}
      />
      <h3>Affected records or sections</h3>
      <p className="muted-copy">
        {(selected.affectedRecordCount ?? selected.recordsChanged.length).toLocaleString()} affected
      </p>
      <div className="code-list">
        {selected.recordsChanged.map((key) => (
          <code key={key}>{key}</code>
        ))}
      </div>
    </aside>
  );
}
function Definition({ label, value }: { label: string; value: string }) {
  return (
    <div className="definition">
      <span>{label}</span>
      <p>{value}</p>
    </div>
  );
}
function dedupeRules(rows: RuleAuditEntry[]) {
  return [
    ...new Map(
      rows.map((row) => [`${row.provider}:${row.ruleId}`, row]),
    ).values(),
  ];
}
function dedupeLegacy(rows: LegacyCompatibilityEntry[]) {
  return [
    ...new Map(
      rows.map((row) => [
        `${row.kind}:${row.staticIndex ?? "set"}:${row.legacyFullName}:${row.legacyName}`,
        row,
      ]),
    ).values(),
  ];
}
