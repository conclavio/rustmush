using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Export;

/// <summary>
/// Builds a zero-server, self-contained single-file Offline Interactive Review Web App
/// (<c>index.html</c> and standalone <c>flow.html</c>) featuring:
/// <list type="bullet">
///   <item>Gallery with live filter, triage badges, and clickable redline hotspot pins from <c>tacsim.annotations</c></item>
///   <item>Searchable live <c>tacsim.panels</c> &amp; <c>tacsim.hud</c> JSON explorer</item>
///   <item>Interactive inline-SVG Navigation Flow Graph with deep-chain/dead-end alerts &amp; 1-click Copy Mermaid</item>
///   <item>Interactive Before/After Swipe Compare directly inside the browser</item>
/// </list>
/// </summary>
public static class OfflineReviewAppBuilder
{
    private const int MaxEmbeddedPanelCharsPerShot = 24_000;

    public static string BuildOfflineReviewHtml(
        SessionManifest manifest,
        string sessionDir,
        string? repoRootPath = null,
        bool startOnFlowTab = false)
    {
        var flowGraph = NavigationFlowAnalyzer.Analyze(manifest.SessionName, sessionDir, manifest.Shots, repoRootPath);
        string mermaidSource = NavigationFlowAnalyzer.ToMermaidFlowchart(flowGraph);

        // Pre-extract lightweight per-shot annotations & panels so the offline app works over file:///
        // without requiring manual PNG drag-and-drop (while keeping the PNG dropzone too).
        var shotExtras = new Dictionary<int, JsonObject>();
        foreach (var shot in manifest.Shots)
        {
            if (shot.IsVideo || !SessionStore.IsSafeBareFileName(shot.FileName)) continue;
            string pngPath = Path.Combine(sessionDir, shot.FileName);
            if (!File.Exists(pngPath)) continue;

            try
            {
                var chunks = PngMetadataCodec.ReadTextChunksFromFile(pngPath);
                var extra = new JsonObject();

                if (chunks.TryGetValue(PngChunkKeywords.Annotations, out var annChunk))
                {
                    try
                    {
                        var parsed = JsonNode.Parse(annChunk.Text);
                        if (parsed != null) extra["annotations"] = parsed;
                    }
                    catch { }
                }

                if (chunks.TryGetValue(PngChunkKeywords.Panels, out var panChunk))
                {
                    if (panChunk.Text.Length <= MaxEmbeddedPanelCharsPerShot)
                    {
                        try
                        {
                            var parsed = JsonNode.Parse(panChunk.Text);
                            if (parsed != null) extra["panels"] = parsed;
                        }
                        catch { }
                    }
                    else
                    {
                        extra["panels"] = new JsonObject
                        {
                            ["note"] = $"Full tacsim.panels is {panChunk.Text.Length:N0} chars; drop PNG to inspect complete chunk.",
                            ["feedKeys"] = new JsonArray(shot.PanelFeedKeys.Select(k => JsonValue.Create(k)).ToArray())
                        };
                    }
                }

                if (chunks.TryGetValue(PngChunkKeywords.Hud, out var hudChunk) && hudChunk.Text.Length <= 16_000)
                {
                    try
                    {
                        var parsed = JsonNode.Parse(hudChunk.Text);
                        if (parsed != null) extra["hud"] = parsed;
                    }
                    catch { }
                }

                if (extra.Count > 0)
                    shotExtras[shot.Sequence] = extra;
            }
            catch { }
        }

        string manifestJson = EscapeForInlineScript(JsonSerializer.Serialize(manifest, TacSimJsonOptions.Compact));
        string flowJson = EscapeForInlineScript(JsonSerializer.Serialize(flowGraph, TacSimJsonOptions.Compact));
        string mermaidJson = EscapeForInlineScript(JsonSerializer.Serialize(mermaidSource, TacSimJsonOptions.Compact));
        string extrasJson = EscapeForInlineScript(JsonSerializer.Serialize(shotExtras, TacSimJsonOptions.Compact));
        string initialTab = startOnFlowTab ? "flow" : "gallery";

        return $$"""
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width,initial-scale=1" />
<title>TacSim Design Review — {{WebUtility.HtmlEncode(manifest.SessionName)}}</title>
<style>
  :root { --bg:#0b1019; --panel:#131b29; --elev:#1a2538; --border:#25334a; --text:#e6edf7; --muted:#8fa3bf; --accent:#4ea8ff; --ok:#3ad29f; --warn:#f7b955; --danger:#f26464; }
  * { box-sizing:border-box; }
  body { margin:0; font-family:Inter,Segoe UI,system-ui,sans-serif; background:var(--bg); color:var(--text); }
  header { position:sticky; top:0; z-index:20; display:flex; flex-wrap:wrap; align-items:center; justify-content:space-between; gap:12px; padding:12px 20px; background:rgba(11,16,25,.95); backdrop-filter:blur(8px); border-bottom:1px solid var(--border); }
  h1 { margin:0; font-size:17px; letter-spacing:.02em; }
  .sub { color:var(--muted); font-size:12.5px; margin-top:2px; }
  .toolbar { display:flex; gap:8px; align-items:center; flex-wrap:wrap; }
  input[type=search], select { background:var(--panel); border:1px solid var(--border); color:var(--text); padding:7px 10px; border-radius:6px; font-size:13px; }
  input[type=search] { min-width:220px; }
  .btn { background:#1b2840; color:var(--text); border:1px solid var(--border); padding:7px 12px; border-radius:6px; cursor:pointer; font-size:13px; }
  .btn:hover, .btn.active { border-color:var(--accent); background:#203556; color:#fff; }
  .btn.primary { background:var(--accent); color:#07101d; border-color:var(--accent); font-weight:600; }
  main { padding:18px 20px; max-width:1760px; margin:0 auto; }
  .view { display:none; }
  .view.active { display:block; }
  .grid { display:grid; grid-template-columns:repeat(auto-fill,minmax(350px,1fr)); gap:16px; }
  .card { background:var(--panel); border:1px solid var(--border); border-radius:10px; overflow:hidden; cursor:pointer; transition:border-color .15s,transform .15s; display:flex; flex-direction:column; }
  .card:hover { border-color:var(--accent); transform:translateY(-2px); }
  .thumb-wrap { position:relative; aspect-ratio:16/9; background:#05080f; overflow:hidden; }
  .thumb-wrap img { width:100%; height:100%; object-fit:cover; display:block; }
  .seq { position:absolute; top:8px; left:8px; background:rgba(11,16,25,.9); border:1px solid var(--accent); color:#fff; font-weight:700; font-size:12px; padding:2px 8px; border-radius:5px; }
  .pill { position:absolute; top:8px; right:8px; font-size:11px; padding:2px 7px; border-radius:5px; background:rgba(11,16,25,.9); border:1px solid var(--border); }
  .pill.ok { color:var(--ok); border-color:rgba(58,210,159,.45); }
  .pill.warn { color:var(--warn); border-color:rgba(247,185,85,.45); }
  .pill.danger { color:var(--danger); border-color:rgba(242,100,100,.5); }
  .body { padding:11px 13px; display:flex; flex-direction:column; gap:6px; }
  .title { font-weight:600; font-size:14px; line-height:1.35; }
  .meta { font-size:12px; color:var(--muted); display:flex; flex-wrap:wrap; gap:8px; }
  .tags { display:flex; flex-wrap:wrap; gap:5px; }
  .tag { font-size:11px; padding:2px 7px; border-radius:999px; background:#1a263b; color:#b7d0f2; border:1px solid #293b59; }
  .modal-bg { position:fixed; inset:0; background:rgba(4,7,12,.92); display:none; z-index:50; padding:18px; }
  .modal-bg.open { display:flex; gap:16px; }
  .modal-img-pane { flex:1; display:flex; flex-direction:column; gap:10px; min-width:0; }
  .modal-img-wrap { flex:1; display:flex; align-items:center; justify-content:center; background:#05080f; border:1px solid var(--border); border-radius:8px; overflow:hidden; position:relative; }
  .stage-box { position:relative; display:inline-block; max-width:100%; max-height:100%; }
  .stage-box img, .stage-box video { max-width:100%; max-height:78vh; display:block; object-fit:contain; }
  .hotspot { position:absolute; transform:translate(-50%,-50%); width:26px; height:26px; border-radius:50%; background:var(--warn); color:#0b1019; font-weight:800; font-size:12px; display:flex; align-items:center; justify-content:center; border:2px solid #0b1019; cursor:pointer; box-shadow:0 2px 8px rgba(0,0,0,.6); }
  .hotspot.Bug { background:var(--danger); color:#fff; }
  .hotspot.Hierarchy { background:var(--accent); }
  .hotspot.Idea { background:var(--ok); }
  .hotspot.active { outline:3px solid #fff; }
  .modal-side { width:470px; max-width:44vw; background:var(--panel); border:1px solid var(--border); border-radius:8px; padding:14px; display:flex; flex-direction:column; gap:9px; overflow:auto; }
  pre { margin:0; background:#080d16; border:1px solid var(--border); border-radius:6px; padding:10px; font-size:11.5px; line-height:1.45; overflow:auto; max-height:46vh; color:#cfe3ff; }
  .tabs { display:flex; flex-wrap:wrap; gap:6px; }
  .tab { font-size:11.5px; padding:4px 9px; border-radius:5px; background:#0e1624; border:1px solid var(--border); color:var(--muted); cursor:pointer; }
  .tab.active { color:#fff; border-color:var(--accent); background:#1c2d4a; }
  .pin-list { display:flex; flex-direction:column; gap:6px; }
  .pin-item { padding:7px 9px; border-radius:6px; background:var(--elev); border:1px solid var(--border); font-size:12px; cursor:pointer; }
  .pin-item.active { border-color:var(--accent); }
  .flow-wrap { background:var(--panel); border:1px solid var(--border); border-radius:10px; padding:14px; overflow:auto; }
  .diag-list { display:flex; flex-wrap:wrap; gap:10px; margin-bottom:12px; }
  .diag-pill { background:var(--elev); border:1px solid var(--border); border-radius:8px; padding:8px 12px; font-size:12.5px; }
  .diag-pill.warn { border-color:var(--warn); color:var(--warn); }
  .swipe-box { position:relative; max-width:1280px; margin:14px auto 0; border:1px solid var(--border); border-radius:8px; overflow:hidden; background:#05080f; user-select:none; }
  .swipe-box img { display:block; width:100%; height:auto; }
  .swipe-top { position:absolute; inset:0; overflow:hidden; }
  .swipe-line { position:absolute; top:0; bottom:0; width:3px; background:var(--accent); box-shadow:0 0 12px var(--accent); pointer-events:none; }
  .swipe-slider { width:100%; margin-top:10px; }
</style>
</head>
<body>
<header>
  <div>
    <h1>TacSim Design Review — <span id="sessName"></span></h1>
    <div class="sub" id="summaryLine"></div>
  </div>
  <div class="toolbar">
    <button class="btn" id="navGallery">Gallery</button>
    <button class="btn" id="navFlow">Flow Graph</button>
    <button class="btn" id="navSwipe">Before / After Swipe</button>
    <input id="filterInput" type="search" placeholder="Filter shots, modals, feeds, tags..." />
  </div>
</header>
<main>
  <section id="viewGallery" class="view">
    <div id="grid" class="grid"></div>
  </section>

  <section id="viewFlow" class="view">
    <div class="toolbar" style="margin-bottom:12px">
      <button class="btn primary" id="btnCopyMermaid">Copy Mermaid Flowchart</button>
      <span class="sub" id="flowSummary"></span>
    </div>
    <div id="flowDiags" class="diag-list"></div>
    <div class="flow-wrap">
      <svg id="flowSvg" width="1200" height="420"></svg>
    </div>
    <pre id="mermaidPre" style="margin-top:12px;max-height:28vh"></pre>
  </section>

  <section id="viewSwipe" class="view">
    <div class="toolbar">
      <label class="sub">Before: <select id="swipeA"></select></label>
      <label class="sub">After: <select id="swipeB"></select></label>
      <span class="sub" id="swipePct">50%</span>
    </div>
    <div class="swipe-box" id="swipeBox">
      <img id="swipeImgA" alt="Before" />
      <div class="swipe-top" id="swipeTop"><img id="swipeImgB" alt="After" /></div>
      <div class="swipe-line" id="swipeLine"></div>
    </div>
    <input id="swipeRange" class="swipe-slider" type="range" min="0" max="100" value="50" />
  </section>
</main>

<div id="modalBg" class="modal-bg">
  <div class="modal-img-pane">
    <div style="display:flex;justify-content:space-between;align-items:center;gap:10px">
      <div id="modalTitle" style="font-weight:700;font-size:15.5px"></div>
      <div style="display:flex;gap:8px">
        <button class="btn" id="prevBtn">← Prev</button>
        <button class="btn" id="nextBtn">Next →</button>
        <button class="btn" id="closeBtn">Close [Esc]</button>
      </div>
    </div>
    <div class="modal-img-wrap">
      <div class="stage-box" id="stageBox">
        <img id="modalImg" alt="" />
        <video id="modalVideo" controls playsinline style="display:none"></video>
      </div>
    </div>
  </div>
  <div class="modal-side">
    <div id="modalMeta" class="meta"></div>
    <div id="modalNote" style="font-size:12.5px;color:#dbeafe"></div>
    <div id="modalTags" class="tags"></div>
    <div id="pinList" class="pin-list"></div>
    <input id="jsonSearch" type="search" placeholder="Search tacsim.panels / hud JSON..." style="min-width:0;width:100%" />
    <div id="chunkTabs" class="tabs"></div>
    <pre id="chunkView"></pre>
  </div>
</div>

<script>
const MANIFEST = {{manifestJson}};
const FLOW = {{flowJson}};
const MERMAID = {{mermaidJson}};
const EXTRAS = {{extrasJson}};
const INITIAL_TAB = "{{initialTab}}";

document.getElementById('sessName').textContent = MANIFEST.sessionName || 'Session';
document.getElementById('summaryLine').textContent =
  `${MANIFEST.shots.length} capture(s) · ${FLOW.nodeCount} flow node(s) · ${FLOW.edgeCount} transition(s) · Offline Review App`;

let filtered = MANIFEST.shots.slice();
let activeIdx = -1;
let activeTabKey = 'panels';

function setView(name) {
  for (const v of ['gallery', 'flow', 'swipe']) {
    document.getElementById('view' + v[0].toUpperCase() + v.slice(1)).classList.toggle('active', v === name);
    document.getElementById('nav' + v[0].toUpperCase() + v.slice(1)).classList.toggle('active', v === name);
  }
}
document.getElementById('navGallery').onclick = () => setView('gallery');
document.getElementById('navFlow').onclick = () => setView('flow');
document.getElementById('navSwipe').onclick = () => setView('swipe');

function renderGrid() {
  const q = document.getElementById('filterInput').value.trim().toLowerCase();
  filtered = MANIFEST.shots.filter(s => {
    if (!q) return true;
    const hay = [s.fileName, s.inferredTitle, s.location, s.roomId, s.stage, s.triageStatus, s.designNote, ...(s.openModals||[]), ...(s.tags||[]), ...(s.panelFeedKeys||[])].join(' ').toLowerCase();
    return hay.includes(q);
  });
  const grid = document.getElementById('grid');
  grid.textContent = '';
  filtered.forEach((s, idx) => {
    const card = document.createElement('div');
    card.className = 'card';
    card.onclick = () => openLightbox(idx);
    const extra = EXTRAS[s.sequence] || {};
    const pinCount = extra.annotations && extra.annotations.items ? extra.annotations.items.length : 0;

    const tw = document.createElement('div');
    tw.className = 'thumb-wrap';
    const img = document.createElement('img');
    img.loading = 'lazy';
    img.src = s.mediaKind === 'video' && s.posterFileName ? s.posterFileName : s.fileName;
    img.alt = s.inferredTitle || s.fileName;
    tw.appendChild(img);

    const seq = document.createElement('span');
    seq.className = 'seq';
    seq.textContent = '#' + String(s.sequence).padStart(3, '0');
    tw.appendChild(seq);

    const pill = document.createElement('span');
    pill.className = 'pill ' + (s.triageStatus === 'Bug' ? 'danger' : (s.triageStatus === 'Approved' ? 'ok' : 'warn'));
    pill.textContent = s.triageStatus ? s.triageStatus : (pinCount > 0 ? `${pinCount} pin(s)` : `${(s.panelFeedKeys||[]).length} feeds`);
    tw.appendChild(pill);
    card.appendChild(tw);

    const body = document.createElement('div');
    body.className = 'body';
    const title = document.createElement('div');
    title.className = 'title';
    title.textContent = s.inferredTitle || s.fileName;
    body.appendChild(title);
    const meta = document.createElement('div');
    meta.className = 'meta';
    meta.textContent = [s.location, s.activeScreen, `${s.width}×${s.height}`].filter(Boolean).join(' · ');
    body.appendChild(meta);
    card.appendChild(body);
    grid.appendChild(card);
  });
}

function openLightboxBySequence(seqNum) {
  let idx = filtered.findIndex(s => s.sequence === seqNum);
  if (idx < 0) {
    document.getElementById('filterInput').value = '';
    renderGrid();
    idx = filtered.findIndex(s => s.sequence === seqNum);
  }
  if (idx >= 0) openLightbox(idx);
}

function openLightbox(idx) {
  activeIdx = idx;
  const s = filtered[idx];
  if (!s) return;
  document.getElementById('modalBg').classList.add('open');
  document.getElementById('modalTitle').textContent = `#${String(s.sequence).padStart(3,'0')} — ${s.inferredTitle || s.fileName}`;
  document.getElementById('modalMeta').textContent = `${s.fileName} · ${s.width}×${s.height} · ${s.location || ''} ${s.triageStatus ? '· [' + s.triageStatus + ']' : ''}`;
  document.getElementById('modalNote').textContent = s.designNote ? `Design Note: ${s.designNote}` : '';

  const tagsEl = document.getElementById('modalTags');
  tagsEl.textContent = '';
  for (const t of (s.tags || [])) {
    const sp = document.createElement('span');
    sp.className = 'tag';
    sp.textContent = t;
    tagsEl.appendChild(sp);
  }

  const stage = document.getElementById('stageBox');
  stage.querySelectorAll('.hotspot').forEach(el => el.remove());
  const img = document.getElementById('modalImg');
  const vid = document.getElementById('modalVideo');
  if (s.mediaKind === 'video') {
    img.style.display = 'none';
    vid.style.display = 'block';
    vid.src = s.fileName;
  } else {
    vid.style.display = 'none';
    vid.pause();
    img.style.display = 'block';
    img.src = s.fileName;
  }

  const extra = EXTRAS[s.sequence] || {};
  const pins = extra.annotations && extra.annotations.items ? extra.annotations.items : [];
  const pinList = document.getElementById('pinList');
  pinList.textContent = '';
  pins.forEach((p, pi) => {
    const hs = document.createElement('div');
    hs.className = 'hotspot ' + (p.severity || '');
    hs.style.left = `${(p.x || 0) * 100}%`;
    hs.style.top = `${(p.y || 0) * 100}%`;
    hs.textContent = p.number || (pi + 1);
    hs.title = `[${p.severity}] ${p.label}${p.note ? ': ' + p.note : ''}`;
    stage.appendChild(hs);

    const row = document.createElement('div');
    row.className = 'pin-item';
    row.textContent = `#${p.number || (pi + 1)} [${p.severity}] ${p.label}${p.note ? ' — ' + p.note : ''}`;
    row.onclick = () => {
      stage.querySelectorAll('.hotspot').forEach(x => x.classList.remove('active'));
      pinList.querySelectorAll('.pin-item').forEach(x => x.classList.remove('active'));
      hs.classList.add('active');
      row.classList.add('active');
    };
    hs.onclick = row.onclick;
    pinList.appendChild(row);
  });

  renderJsonExplorer(extra);
}

function renderJsonExplorer(extra) {
  const tabsEl = document.getElementById('chunkTabs');
  tabsEl.textContent = '';
  const keys = Object.keys(extra);
  if (!keys.includes(activeTabKey)) activeTabKey = keys[0] || '';
  for (const k of keys) {
    const btn = document.createElement('button');
    btn.className = 'tab' + (k === activeTabKey ? ' active' : '');
    btn.textContent = 'tacsim.' + k;
    btn.onclick = () => { activeTabKey = k; renderJsonExplorer(extra); };
    tabsEl.appendChild(btn);
  }
  const q = document.getElementById('jsonSearch').value.trim().toLowerCase();
  const payload = activeTabKey ? extra[activeTabKey] : null;
  if (!payload) {
    document.getElementById('chunkView').textContent = '(No embedded panel/HUD data for this item)';
    return;
  }
  const lines = JSON.stringify(payload, null, 2).split('\n');
  document.getElementById('chunkView').textContent = q
    ? lines.filter(l => l.toLowerCase().includes(q)).join('\n') || '(No matching JSON lines)'
    : lines.join('\n');
}

function renderFlowGraph() {
  document.getElementById('flowSummary').textContent =
    `${FLOW.nodeCount} nodes · ${FLOW.edgeCount} transitions · Max modal chain depth: ${FLOW.maxModalChainDepth} · Dead-ends: ${FLOW.deadEndCount}`;
  document.getElementById('mermaidPre').textContent = MERMAID;
  document.getElementById('btnCopyMermaid').onclick = () => navigator.clipboard?.writeText(MERMAID);

  const diags = document.getElementById('flowDiags');
  diags.textContent = '';
  for (const d of (FLOW.diagnostics || [])) {
    const el = document.createElement('div');
    el.className = 'diag-pill' + (d.severity === 'Warning' ? ' warn' : '');
    el.textContent = `[${d.ruleId}] ${d.title}`;
    diags.appendChild(el);
  }

  const svg = document.getElementById('flowSvg');
  svg.textContent = '';
  const ns = 'http://www.w3.org/2000/svg';
  const nodes = FLOW.nodes || [];
  const cols = Math.max(1, Math.min(4, Math.ceil(Math.sqrt(nodes.length))));
  const nodeW = 220, nodeH = 56, gapX = 90, gapY = 54, padX = 28, padY = 28;
  const pos = {};
  nodes.forEach((n, i) => {
    const col = i % cols, row = Math.floor(i / cols);
    pos[n.nodeId] = { x: padX + col * (nodeW + gapX), y: padY + row * (nodeH + gapY) };
  });
  const totalW = Math.max(820, padX * 2 + cols * (nodeW + gapX));
  const totalH = Math.max(260, padY * 2 + Math.ceil(nodes.length / cols) * (nodeH + gapY));
  svg.setAttribute('width', totalW);
  svg.setAttribute('height', totalH);

  // Edges
  for (const e of (FLOW.edges || [])) {
    const a = pos[e.fromNodeId], b = pos[e.toNodeId];
    if (!a || !b) continue;
    const line = document.createElementNS(ns, 'line');
    line.setAttribute('x1', a.x + nodeW / 2);
    line.setAttribute('y1', a.y + nodeH / 2);
    line.setAttribute('x2', b.x + nodeW / 2);
    line.setAttribute('y2', b.y + nodeH / 2);
    line.setAttribute('stroke', '#4ea8ff');
    line.setAttribute('stroke-opacity', '0.55');
    line.setAttribute('stroke-width', '2');
    svg.appendChild(line);
  }

  // Clickable nodes
  for (const n of nodes) {
    const p = pos[n.nodeId];
    const g = document.createElementNS(ns, 'g');
    g.style.cursor = 'pointer';
    g.onclick = () => openLightboxBySequence(n.firstSequence);
    const rect = document.createElementNS(ns, 'rect');
    rect.setAttribute('x', p.x);
    rect.setAttribute('y', p.y);
    rect.setAttribute('width', nodeW);
    rect.setAttribute('height', nodeH);
    rect.setAttribute('rx', n.kind === 'modal' ? '14' : '6');
    rect.setAttribute('fill', n.isDeadEnd ? '#381e27' : (n.kind === 'modal' ? '#1b2d4a' : '#152033'));
    rect.setAttribute('stroke', n.isDeadEnd ? '#f26464' : (n.isEntry ? '#3ad29f' : '#4ea8ff'));
    rect.setAttribute('stroke-width', '1.6');
    g.appendChild(rect);

    const t1 = document.createElementNS(ns, 'text');
    t1.setAttribute('x', p.x + 10);
    t1.setAttribute('y', p.y + 23);
    t1.setAttribute('fill', '#e6edf7');
    t1.setAttribute('font-size', '12');
    t1.setAttribute('font-weight', '600');
    t1.textContent = (n.label || '').slice(0, 28);
    g.appendChild(t1);

    const t2 = document.createElementNS(ns, 'text');
    t2.setAttribute('x', p.x + 10);
    t2.setAttribute('y', p.y + 42);
    t2.setAttribute('fill', '#8fa3bf');
    t2.setAttribute('font-size', '10.5');
    t2.textContent = `#${String(n.firstSequence).padStart(3,'0')} · ${n.kind} · visits ${n.visitCount}`;
    g.appendChild(t2);
    svg.appendChild(g);
  }
}

function initSwipeCompare() {
  const imgs = MANIFEST.shots.filter(s => s.mediaKind !== 'video');
  const selA = document.getElementById('swipeA');
  const selB = document.getElementById('swipeB');
  selA.textContent = ''; selB.textContent = '';
  imgs.forEach((s, i) => {
    const optA = document.createElement('option');
    optA.value = s.fileName; optA.textContent = `#${String(s.sequence).padStart(3,'0')} ${s.inferredTitle}`;
    selA.appendChild(optA);
    selB.appendChild(optA.cloneNode(true));
  });
  if (imgs.length > 1) selB.selectedIndex = imgs.length - 1;
  function updateSwipe() {
    if (selA.value) document.getElementById('swipeImgA').src = selA.value;
    if (selB.value) document.getElementById('swipeImgB').src = selB.value;
    const pct = document.getElementById('swipeRange').value;
    document.getElementById('swipePct').textContent = pct + '%';
    document.getElementById('swipeTop').style.clipPath = `inset(0 ${100 - pct}% 0 0)`;
    document.getElementById('swipeLine').style.left = pct + '%';
  }
  selA.onchange = updateSwipe;
  selB.onchange = updateSwipe;
  document.getElementById('swipeRange').oninput = updateSwipe;
  updateSwipe();
}

document.getElementById('filterInput').oninput = renderGrid;
document.getElementById('jsonSearch').oninput = () => {
  if (activeIdx >= 0 && filtered[activeIdx]) renderJsonExplorer(EXTRAS[filtered[activeIdx].sequence] || {});
};
document.getElementById('prevBtn').onclick = () => { if (activeIdx > 0) openLightbox(activeIdx - 1); };
document.getElementById('nextBtn').onclick = () => { if (activeIdx + 1 < filtered.length) openLightbox(activeIdx + 1); };
document.getElementById('closeBtn').onclick = () => document.getElementById('modalBg').classList.remove('open');
document.addEventListener('keydown', e => {
  if (!document.getElementById('modalBg').classList.contains('open')) return;
  if (e.key === 'Escape') document.getElementById('modalBg').classList.remove('open');
  if (e.key === 'ArrowLeft' && activeIdx > 0) openLightbox(activeIdx - 1);
  if (e.key === 'ArrowRight' && activeIdx + 1 < filtered.length) openLightbox(activeIdx + 1);
});

renderGrid();
renderFlowGraph();
initSwipeCompare();
setView(INITIAL_TAB);
</script>
</body>
</html>
""";
    }

    public static string EscapeForInlineScript(string json) =>
        json.Replace("<", "\\u003c", StringComparison.Ordinal)
            .Replace(">", "\\u003e", StringComparison.Ordinal)
            .Replace("&", "\\u0026", StringComparison.Ordinal);
}
