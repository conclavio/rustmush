<script lang="ts">
  // Whole-Project Content Integrity Auditor & Live-World vs. Source Drift Inspector.
  import type { JsonValue } from "$lib/proto";
  import type { CatalogData } from "$lib/content/store";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    evaluateProjectAudit,
    filterAuditDrift,
    filterAuditFindings,
    formatAuditMarkdownReport,
    planLiveWorldDriftSync,
    reconcileStagedDriftVersions,
    type AuditPillarFilter,
  } from "$lib/content/integrity-audit";
  import {
    auditCatalogDomainCoverage,
    buildAuthoringBacklogPlan,
    buildLiveStudioCommandCenter,
    executeLiveStudioOneClickFix,
    type StudioWizardCoverageDomain,
  } from "$lib/content/studio-health-dashboard";
  import HealPreview from "./HealPreview.svelte";
  import { UNOFFERED_WIZARDS } from "$lib/content/studio-wizards";

  let {
    catalog,
    stagedFiles,
    onOpenPack,
    onApplyWorkspaceFixes,
    onLaunchWizard,
  }: {
    catalog: CatalogData | null;
    stagedFiles: readonly StagedWorkspaceFile[];
    onOpenPack: (packId: string) => void;
    onApplyWorkspaceFixes?: (
      updates: Array<{ id: string; nextDoc: JsonValue; preserveHistorical?: boolean }>,
      summary: string,
    ) => boolean | void;
    onLaunchWizard?: (domain: StudioWizardCoverageDomain) => void;
  } = $props();

  let filter = $state<"all" | "error" | "warning" | "drift">("all");
  let pillarFilter = $state<AuditPillarFilter>("all");
  let searchQuery = $state<string>("");
  let copyNotice = $state<string>("");

  const report = $derived(evaluateProjectAudit(catalog, stagedFiles));
  const driftSyncPlan = $derived(planLiveWorldDriftSync(report, stagedFiles));
  const commandCenter = $derived(buildLiveStudioCommandCenter(catalog, stagedFiles));
  const backlogPlan = $derived(buildAuthoringBacklogPlan(catalog, stagedFiles));
  const domainCoverage = $derived(auditCatalogDomainCoverage(catalog, stagedFiles));
  const triageScorecard = $derived(commandCenter.scorecard);
  const dashboard = $derived(triageScorecard.dashboard);

  let fixPreviewOpen = $state<boolean>(false);
  const pendingFix = $derived(
    fixPreviewOpen ? executeLiveStudioOneClickFix(catalog, stagedFiles) : null,
  );

  function showCommandCenterFix(): void {
    fixPreviewOpen = true;
    if (pendingFix && !pendingFix.applied) {
      copyNotice = pendingFix.summary;
      fixPreviewOpen = false;
    }
  }

  function acceptCommandCenterFix(): void {
    const res = pendingFix;
    if (!res?.applied || onApplyWorkspaceFixes?.(res.updatedDocs, res.summary) === false) return;
    fixPreviewOpen = false;
    copyNotice = res.summary;
  }

  function runReconcileStagedDrift(): void {
    const res = reconcileStagedDriftVersions(report, stagedFiles);
    if (res.reconciledCount > 0 && onApplyWorkspaceFixes) {
      if (onApplyWorkspaceFixes(
        res.updates.map((u) => ({ id: u.id, nextDoc: u.nextDoc, preserveHistorical: u.preserveHistorical })),
        `Reconciled ${res.reconciledCount} drifted staged pack(s) (${res.afterPlan.summary}).`,
      ) === false) return;
      copyNotice = `Reconciled ${res.reconciledCount} staged drift collision(s) -> ${res.afterPlan.summary}`;
    } else {
      copyNotice = res.afterPlan.summary;
    }
  }

  const visibleFindings = $derived(
    filterAuditFindings(report, {
      severity: filter,
      pillar: pillarFilter,
      query: searchQuery,
    }),
  );
  const visibleDrift = $derived(
    filter === "all" || filter === "drift"
      ? pillarFilter === "all" || pillarFilter === "workspace"
        ? filterAuditDrift(report, searchQuery)
        : []
      : [],
  );
  const showDrift = $derived(filter === "all" || filter === "drift");

  async function copyAuditMarkdown(): Promise<void> {
    const md = formatAuditMarkdownReport(report, dashboard.pillars);
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(md);
        copyNotice = "Copied audit Markdown report to clipboard.";
        return;
      } catch {
        copyNotice = "Clipboard write failed.";
        return;
      }
    }
    copyNotice = "Audit Markdown generated (clipboard unavailable in headless mode).";
  }

  async function copyTriageScorecard(): Promise<void> {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(triageScorecard.markdownSummary);
        copyNotice = "Copied Release Triage Scorecard Markdown to clipboard.";
        return;
      } catch {
        copyNotice = "Clipboard write failed.";
        return;
      }
    }
    copyNotice = "Release Triage Scorecard generated (clipboard unavailable in headless mode).";
  }

  async function copyDomainCoverageMatrix(): Promise<void> {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(domainCoverage.markdownMatrix);
        copyNotice = "Copied 12-Domain Catalog Coverage Matrix Markdown to clipboard.";
        return;
      } catch {
        copyNotice = "Clipboard write failed.";
        return;
      }
    }
    copyNotice = "12-Domain Catalog Coverage Matrix generated (clipboard unavailable in headless mode).";
  }
</script>

<div class="audit-panel" aria-label="Project integrity and live drift auditor">
  <div class="audit-head">
    <div>
      <strong>Project Integrity &amp; Live-Drift Auditor</strong>
      <span class="audit-sub">
        {report.checkedPacks} packs audited · {report.errorCount} errors · {report.warningCount} warnings · {report.driftCount} live drift
      </span>
    </div>
    <span
      class="score-pill"
      class:ready={report.catalogLoaded && report.releaseReady && report.readinessScore >= 90}
      class:warn={!report.catalogLoaded || !report.releaseReady || report.readinessScore < 90}
    >
      {#if !report.catalogLoaded}
        Catalog Not Loaded
      {:else}
        Advice score {report.readinessScore}% {report.releaseReady ? "· No error found here" : "· Action Needed"}
      {/if}
    </span>
    {#if dashboard.topPriorityPackId}
      <button
        type="button"
        class="jump-btn priority-btn"
        onclick={() => {
          if (dashboard.topPriorityPackId) onOpenPack(dashboard.topPriorityPackId);
        }}
      >
        Jump to Top Priority
      </button>
    {/if}
    <button type="button" class="jump-btn" onclick={() => void copyAuditMarkdown()}>
      Copy Audit Markdown
    </button>
  </div>
  {#if copyNotice}
    <div class="copy-notice" role="status">{copyNotice}</div>
  {/if}

  <div class="exec-pillar-grid" data-testid="studio-executive-dashboard">
    {#each dashboard.pillars as pillar (pillar.id)}
      <div
        class="pillar-card"
        class:is-critical={pillar.grade === "critical"}
        class:is-watch={pillar.grade === "watch"}
        class:is-filtered={pillarFilter === pillar.id}
      >
        <div class="pillar-top">
          <strong>{pillar.label}</strong>
          <span
            class="pillar-score"
            class:healthy={pillar.grade === "healthy"}
            class:watch={pillar.grade === "watch"}
            class:critical={pillar.grade === "critical"}
          >
            {pillar.score}%
          </span>
        </div>
        <div class="pillar-metric">{pillar.headlineMetric}</div>
        {#if pillar.errorCount > 0 || pillar.warningCount > 0}
          <div class="pillar-issue" title={pillar.topIssue ?? ""}>
            {pillar.errorCount} error(s) · {pillar.warningCount} warning(s)
          </div>
        {/if}
        <div class="pillar-actions">
          <button
            type="button"
            class="jump-btn pillar-jump"
            aria-pressed={pillarFilter === pillar.id}
            onclick={() => (pillarFilter = pillarFilter === pillar.id ? "all" : pillar.id)}
          >
            {pillarFilter === pillar.id ? "Showing Pillar" : `Filter ${pillar.label}`}
          </button>
          {#if pillar.focusPackId}
            <button
              type="button"
              class="jump-btn pillar-jump"
              onclick={() => {
                if (pillar.focusPackId) onOpenPack(pillar.focusPackId);
              }}
            >
              Inspect {pillar.label}
            </button>
          {/if}
        </div>
      </div>
    {/each}
  </div>

  {#if commandCenter.stagedPackCount > 0}
    <div class="triage-box" data-testid="studio-live-command-center">
      <div class="audit-head">
        <strong>
          Live Workspace Command Center · advice score {commandCenter.liveReadinessScore}% ·
          {commandCenter.auditedStagedCount}/{commandCenter.stagedPackCount} audited ·
          {commandCenter.regressedPackCount} regressed ·
          {commandCenter.crossPackBrokenCount} broken reference(s)
        </strong>
        {#if commandCenter.oneClickFixAvailable && onApplyWorkspaceFixes}
          <button
            type="button"
            class="jump-btn priority-btn"
            data-testid="command-center-fix-btn"
            onclick={showCommandCenterFix}
          >
            {commandCenter.oneClickFixSummary}
          </button>
        {/if}
      </div>
      {#if pendingFix?.applied}
        <HealPreview
          files={pendingFix.updatedDocs.map((u) => ({
            id: u.id,
            before: stagedFiles.find((s) => s.id === u.id)?.currentDoc ?? null,
            after: u.nextDoc,
          }))}
          onAccept={acceptCommandCenterFix}
          onCancel={() => (fixPreviewOpen = false)}
        />
      {/if}
      {#if commandCenter.liveHotspots.length > 0}
        <div class="triage-rows">
          {#each commandCenter.liveHotspots.slice(0, 6) as spot (spot.packId)}
            <div
              class="audit-row"
              class:is-error={spot.severityTier === "blocker"}
              data-testid="live-hotspot-row"
              title={spot.topMessage}
            >
              <div class="row-body">
                <div class="row-meta">
                  <span class="sev-badge" class:err={spot.severityTier === "blocker"}>{spot.severityTier}</span>
                  <span class="cat-badge">{spot.domain}</span>
                  <code>{spot.packId}</code>
                  <span class="audit-sub">
                    Staged {spot.stagedScore}% · E:{spot.stagedErrorCount + spot.catalogErrorCount} W:{spot.stagedWarningCount + spot.catalogWarningCount}
                    {#if spot.crossPackBreakCount > 0} · Refs:{spot.crossPackBreakCount} broken{/if}
                    {#if spot.regressed} · Regressed ({spot.scoreDelta}){/if}
                  </span>
                </div>
              </div>
              <button type="button" class="jump-btn" onclick={() => onOpenPack(spot.packId)}>
                Inspect
              </button>
            </div>
          {/each}
        </div>
      {/if}
    </div>
  {/if}

  <div class="triage-box" data-testid="catalog-12domain-coverage">
    <div class="audit-head">
      <strong>{domainCoverage.summary}</strong>
      <div class="pillar-actions">
        {#if domainCoverage.recommendedNextWizardDomain && onLaunchWizard}
          <button
            type="button"
            class="jump-btn priority-btn"
            data-testid="launch-next-domain-wizard-btn"
            onclick={() => {
              if (domainCoverage.recommendedNextWizardDomain) {
                onLaunchWizard(domainCoverage.recommendedNextWizardDomain);
              }
            }}
          >
            Launch {domainCoverage.recommendedNextWizardDomain} Wizard
          </button>
        {/if}
        <button
          type="button"
          class="jump-btn"
          data-testid="copy-12domain-md-btn"
          onclick={() => void copyDomainCoverageMatrix()}
        >
          Copy 12-Domain Matrix (.md)
        </button>
      </div>
    </div>
    <div class="triage-rows">
      {#each domainCoverage.rows.filter((r) => r.status !== "covered").slice(0, 6) as row (row.domain)}
        <div
          class="audit-row"
          class:is-error={row.status === "missing"}
          data-testid={`domain-gap-${row.domain}`}
        >
          <div class="row-body">
            <div class="row-meta">
              <span class="sev-badge" class:err={row.status === "missing"}>{row.status}</span>
              <strong>{row.label}</strong>
              <span class="audit-sub">
                {row.totalCount}/{row.targetMin} ({row.existingCount} catalog + {row.stagedCount} staged · {row.domainScore}%)
              </span>
            </div>
          </div>
          {#if onLaunchWizard && !(row.domain in UNOFFERED_WIZARDS)}
            <button
              type="button"
              class="jump-btn"
              onclick={() => onLaunchWizard(row.domain)}
            >
              Open {row.domain} Wizard
            </button>
          {/if}
        </div>
      {/each}
    </div>
  </div>

  {#if backlogPlan.totalItems > 0}
    <div class="triage-box" data-testid="studio-authoring-backlog">
      <div class="audit-head">
        <strong>{backlogPlan.summary}</strong>
      </div>
      <div class="triage-rows">
        {#each backlogPlan.items.slice(0, 6) as item (item.id)}
          <div
            class="audit-row"
            class:is-error={item.priority === "critical"}
            data-testid="backlog-action-row"
            title={item.rationale}
          >
            <div class="row-body">
              <div class="row-meta">
                <span class="sev-badge" class:err={item.priority === "critical"}>{item.priority}</span>
                <span class="cat-badge">{item.pillarId}</span>
                <strong>{item.title}</strong>
                <span class="audit-sub">
                  Impact {item.impactScore} · ~{item.estimatedMinutes}m
                </span>
              </div>
            </div>
            {#if item.actionKind === "auto_heal" && onApplyWorkspaceFixes}
              <button
                type="button"
                class="jump-btn priority-btn"
                data-testid="backlog-autoheal-btn"
                onclick={showCommandCenterFix}
              >
                Show Heals
              </button>
            {:else if item.actionKind === "open_wizard" && item.wizardDomain && !(item.wizardDomain in UNOFFERED_WIZARDS) && onLaunchWizard}
              <button
                type="button"
                class="jump-btn"
                data-testid="backlog-wizard-btn"
                onclick={() => {
                  if (item.wizardDomain) onLaunchWizard(item.wizardDomain);
                }}
              >
                Open {item.wizardDomain} Wizard
              </button>
            {:else if item.actionKind === "inspect_pack" && item.targetPackId}
              <button
                type="button"
                class="jump-btn"
                data-testid="backlog-inspect-btn"
                onclick={() => onOpenPack(item.targetPackId)}
              >
                Inspect Pack
              </button>
            {/if}
          </div>
        {/each}
      </div>
    </div>
  {/if}

  {#if triageScorecard.hotspots.length > 0}
    <div class="triage-box" data-testid="studio-triage-queue">
      <div class="audit-head">
        <strong>
          Release Triage Hotspots ({triageScorecard.hotspots.length} pack{triageScorecard.hotspots.length === 1 ? "" : "s"} ·
          {triageScorecard.releaseGateStatus === "blocked" ? "Blocked" : "Needs Triage"} ·
          ~{triageScorecard.estimatedTriageMinutes} min)
        </strong>
        <button type="button" class="jump-btn" onclick={() => void copyTriageScorecard()}>
          Copy Triage Scorecard
        </button>
      </div>
      <div class="triage-rows">
        {#each triageScorecard.hotspots.slice(0, 5) as spot (spot.packId)}
          <div class="audit-row" class:is-error={spot.severityTier === "blocker"} title={spot.topMessage}>
            <div class="row-body">
              <div class="row-meta">
                <span class="sev-badge" class:err={spot.severityTier === "blocker"}>{spot.severityTier}</span>
                <span class="cat-badge">{spot.pillarId}</span>
                <code>{spot.packId}</code>
                <span class="audit-sub">
                  E:{spot.errorCount} W:{spot.warningCount} D:{spot.driftCount} · Urgency {spot.urgencyScore}
                </span>
              </div>
            </div>
            <button type="button" class="jump-btn" onclick={() => onOpenPack(spot.packId)}>
              Triage Pack
            </button>
          </div>
        {/each}
      </div>
    </div>
  {/if}

  {#if driftSyncPlan.totalDriftCount > 0}
    <div class="audit-section" data-testid="live-drift-sync-planner">
      <div class="row-meta">
        <strong>{driftSyncPlan.summary}</strong>
        {#if driftSyncPlan.autoFixableCount > 0 && onApplyWorkspaceFixes}
          <button
            type="button"
            class="jump-btn"
            data-testid="reconcile-drift-btn"
            onclick={runReconcileStagedDrift}
          >
            Reconcile Staged Drift ({driftSyncPlan.autoFixableCount})
          </button>
        {/if}
      </div>
      {#each driftSyncPlan.items.slice(0, 4) as item (item.packId + item.driftKind)}
        <div class="audit-row" class:is-error={item.severity === "blocker"}>
          <div class="row-body">
            <div class="row-meta">
              <span class="sev-badge" class:err={item.severity === "blocker"}>{item.severity}</span>
              <span class="cat-badge">{item.driftKind}</span>
              <code>{item.packId}</code>
              <span class="audit-sub">{item.actionHint}</span>
            </div>
          </div>
          <button type="button" class="jump-btn" onclick={() => onOpenPack(item.packId)}>
            Open
          </button>
        </div>
      {/each}
    </div>
  {/if}

  <div class="audit-filters">
    <input
      type="text"
      class="audit-search"
      placeholder="Search findings or drift by pack, entry, or message..."
      aria-label="Search audit findings"
      bind:value={searchQuery}
    />
    <button
      type="button"
      class="pill"
      class:active={filter === "all"}
      onclick={() => (filter = "all")}
    >
      All ({report.findings.length + report.drift.length})
    </button>
    <button
      type="button"
      class="pill"
      class:active={filter === "error"}
      onclick={() => (filter = "error")}
    >
      Errors ({report.errorCount})
    </button>
    <button
      type="button"
      class="pill"
      class:active={filter === "warning"}
      onclick={() => (filter = "warning")}
    >
      Warnings ({report.warningCount})
    </button>
    <button
      type="button"
      class="pill"
      class:active={filter === "drift"}
      onclick={() => (filter = "drift")}
    >
      Live Drift ({report.driftCount})
    </button>
    {#if pillarFilter !== "all" || searchQuery.trim().length > 0}
      <button
        type="button"
        class="pill"
        onclick={() => {
          pillarFilter = "all";
          searchQuery = "";
        }}
      >
        Reset Filters
      </button>
    {/if}
  </div>

  {#if visibleFindings.length === 0 && (!showDrift || visibleDrift.length === 0)}
    <div class="audit-clean">
      {!report.catalogLoaded
        ? "Catalog not loaded yet. Connect to the server and refresh to audit packs."
        : report.findings.length === 0 && report.drift.length === 0
          ? "All audited cross-pack references, station rooms, units, industry recipes, and source digests are clean."
          : "No findings or drift entries match the current filter."}
    </div>
  {:else}
    <div class="audit-list">
      {#each visibleFindings as item, idx (idx)}
        <div class="audit-row" class:is-error={item.severity === "error"}>
          <div class="row-body">
            <div class="row-meta">
              <span class="sev-badge" class:err={item.severity === "error"}>
                {item.severity}
              </span>
              <span class="cat-badge">{item.category}</span>
              <code>{item.pack_id}</code>
            </div>
            <div class="row-msg">{item.message}</div>
            {#if item.suggestion}
              <div class="row-hint">{item.suggestion}</div>
            {/if}
          </div>
          <button
            type="button"
            class="jump-btn"
            onclick={() => onOpenPack(item.pack_id)}
          >
            Open Pack
          </button>
        </div>
      {/each}

      {#if showDrift}
        {#each visibleDrift as d (d.pack_id + d.status)}
          <div class="audit-row is-drift">
            <div class="row-body">
              <div class="row-meta">
                <span class="sev-badge drift">{d.status}</span>
                <code>{d.repo_path || d.pack_id}</code>
              </div>
              <div class="row-msg">{d.detail}</div>
            </div>
            <button
              type="button"
              class="jump-btn"
              onclick={() => onOpenPack(d.pack_id)}
            >
              Inspect Pack
            </button>
          </div>
        {/each}
      {/if}
    </div>
  {/if}
</div>

<style>
  .audit-panel {
    background: #121720;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 10px;
    display: flex;
    flex-direction: column;
    gap: 8px;
    margin-bottom: 10px;
  }
  .audit-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
  }
  .audit-sub {
    display: block;
    font-size: 11px;
    color: #8b949e;
  }
  .score-pill {
    font-size: 11px;
    font-weight: 600;
    padding: 2px 9px;
    border-radius: 999px;
    background: #21262d;
  }
  .score-pill.ready {
    background: rgba(63, 185, 80, 0.2);
    color: #56d364;
  }
  .score-pill.warn {
    background: rgba(210, 153, 34, 0.22);
    color: #e3b341;
  }
  .audit-filters {
    display: flex;
    gap: 6px;
    flex-wrap: wrap;
  }
  .pill {
    background: #161b22;
    border: 1px solid #30363d;
    color: #8b949e;
    border-radius: 999px;
    padding: 2px 9px;
    font-size: 11px;
    cursor: pointer;
  }
  .pill.active {
    color: #79c0ff;
    border-color: #58a6ff;
    background: rgba(56, 139, 253, 0.14);
  }
  .audit-clean {
    font-size: 11px;
    color: #56d364;
    padding: 6px 8px;
    background: rgba(63, 185, 80, 0.1);
    border: 1px solid rgba(63, 185, 80, 0.3);
    border-radius: 4px;
  }
  .audit-list {
    display: flex;
    flex-direction: column;
    gap: 6px;
    max-height: 210px;
    overflow-y: auto;
  }
  .audit-row {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 10px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
    padding: 6px 8px;
  }
  .audit-row.is-error {
    border-color: rgba(248, 81, 73, 0.55);
  }
  .audit-row.is-drift {
    border-color: rgba(210, 153, 34, 0.55);
  }
  .row-body {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .row-meta {
    display: flex;
    align-items: center;
    gap: 6px;
    font-size: 10px;
  }
  .sev-badge {
    padding: 1px 6px;
    border-radius: 999px;
    background: rgba(210, 153, 34, 0.22);
    color: #e3b341;
    font-weight: 600;
  }
  .sev-badge.err {
    background: rgba(248, 81, 73, 0.22);
    color: #ff7b72;
  }
  .sev-badge.drift {
    background: rgba(163, 113, 247, 0.22);
    color: #d2a8ff;
  }
  .cat-badge {
    color: #79c0ff;
  }
  .row-msg {
    font-size: 11.5px;
    color: #e6edf3;
  }
  .row-hint {
    font-size: 10.5px;
    color: #8b949e;
  }
  .jump-btn {
    background: #21262d;
    border: 1px solid #30363d;
    color: #c9d1d9;
    border-radius: 4px;
    padding: 3px 8px;
    font-size: 11px;
    cursor: pointer;
    white-space: nowrap;
  }
  .jump-btn:hover {
    border-color: #58a6ff;
  }
  .priority-btn {
    border-color: #d29922;
    color: #e3b341;
  }
  .exec-pillar-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(170px, 1fr));
    gap: 6px;
  }
  .pillar-card {
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
    padding: 6px 8px;
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .pillar-card.is-watch {
    border-color: rgba(210, 153, 34, 0.5);
  }
  .pillar-card.is-critical {
    border-color: rgba(248, 81, 73, 0.65);
  }
  .pillar-card.is-filtered {
    border-color: #58a6ff;
    background: rgba(56, 139, 253, 0.08);
  }
  .pillar-actions {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
    margin-top: auto;
  }
  .audit-search {
    background: #0d1117;
    border: 1px solid #30363d;
    color: #e6edf3;
    border-radius: 4px;
    padding: 3px 7px;
    font-size: 11px;
    min-width: 190px;
  }
  .copy-notice {
    font-size: 11px;
    color: #79c0ff;
  }
  .pillar-top {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
    font-size: 11px;
  }
  .pillar-score {
    font-size: 10px;
    font-weight: 700;
    padding: 1px 6px;
    border-radius: 999px;
  }
  .pillar-score.healthy {
    background: rgba(63, 185, 80, 0.2);
    color: #56d364;
  }
  .pillar-score.watch {
    background: rgba(210, 153, 34, 0.22);
    color: #e3b341;
  }
  .pillar-score.critical {
    background: rgba(248, 81, 73, 0.22);
    color: #ff7b72;
  }
  .pillar-metric {
    font-size: 10.5px;
    color: #8b949e;
  }
  .pillar-issue {
    font-size: 10px;
    color: #e3b341;
  }
  .pillar-jump {
    align-self: flex-start;
    margin-top: auto;
    font-size: 10px;
    padding: 2px 7px;
  }
  .triage-box {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 8px;
    border-radius: 6px;
    background: rgba(15, 23, 42, 0.72);
    border: 1px solid rgba(148, 163, 184, 0.25);
  }
  .triage-rows {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
</style>
