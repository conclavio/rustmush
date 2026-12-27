using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TacSimShot.Models;
using TacSimShot.Png;

namespace TacSimShot.Session;

/// <summary>
/// Persists sequential tutorial-order screenshot metadata in manifest.json and maintains a
/// self-contained dark-mode HTML contact sheet (index.html) with built-in PNG iTXt chunk inspection.
/// </summary>
public sealed partial class SessionStore
{
    private readonly object _gate = new();
    public string OutputDirectory { get; }
    public string ManifestPath => Path.Combine(OutputDirectory, "manifest.json");
    public string IndexHtmlPath => Path.Combine(OutputDirectory, "index.html");
    public SessionManifest Manifest { get; private set; }

    [GeneratedRegex(@"^(\d{3,})_.*\.png$", RegexOptions.IgnoreCase)]
    private static partial Regex SeqFileRegex();

    public SessionStore(string outputDirectory, string? sessionName = null, string? description = null)
    {
        OutputDirectory = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(OutputDirectory);
        Manifest = LoadOrInitialize(sessionName ?? Path.GetFileName(OutputDirectory), description);
    }

    private SessionManifest LoadOrInitialize(string sessionName, string? description)
    {
        SessionManifest manifest;
        if (File.Exists(ManifestPath))
        {
            try
            {
                manifest = JsonSerializer.Deserialize<SessionManifest>(
                    File.ReadAllText(ManifestPath),
                    TacSimJsonOptions.Pretty) ?? NewManifest(sessionName, description);
            }
            catch
            {
                manifest = NewManifest(sessionName, description);
            }
        }
        else
        {
            manifest = NewManifest(sessionName, description);
        }

        // Guarantee NextSequence is strictly greater than any recorded shot or existing NNN_*.png on disk
        int maxSeq = manifest.Shots.Count > 0 ? manifest.Shots.Max(s => s.Sequence) : 0;
        foreach (string file in Directory.EnumerateFiles(OutputDirectory, "*.png"))
        {
            var m = SeqFileRegex().Match(Path.GetFileName(file));
            if (m.Success && int.TryParse(m.Groups[1].Value, out int n) && n > maxSeq)
                maxSeq = n;
        }
        manifest.NextSequence = Math.Max(manifest.NextSequence, maxSeq + 1);
        return manifest;
    }

    private static SessionManifest NewManifest(string sessionName, string? description = null)
    {
        string now = DateTime.UtcNow.ToString("O");
        return new SessionManifest
        {
            SchemaVersion = 1,
            SessionName = sessionName,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            NextSequence = 1,
            Shots = new List<SessionShotEntry>()
        };
    }

    public int ReserveNextSequence()
    {
        lock (_gate)
        {
            int seq = Manifest.NextSequence;
            // Ensure no existing file starts with this sequence prefix
            while (Directory.EnumerateFiles(OutputDirectory, $"{seq:D3}_*.png").Any())
                seq++;
            Manifest.NextSequence = seq + 1;
            return seq;
        }
    }

    public void RecordShot(SessionShotEntry entry)
    {
        lock (_gate)
        {
            Manifest.Shots.Add(entry);
            Manifest.Shots.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
            Manifest.NextSequence = Math.Max(Manifest.NextSequence, entry.Sequence + 1);
            Manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            SaveManifestAtomic();
            WriteIndexHtml();
        }
    }

    public SessionShotEntry? UndoLastShot()
    {
        lock (_gate)
        {
            if (Manifest.Shots.Count == 0)
                return null;

            var last = Manifest.Shots[^1];
            Manifest.Shots.RemoveAt(Manifest.Shots.Count - 1);

            string pngPath = Path.Combine(OutputDirectory, last.FileName);
            if (File.Exists(pngPath))
            {
                try { File.Delete(pngPath); } catch { }
            }

            int maxRemaining = Manifest.Shots.Count > 0 ? Manifest.Shots.Max(s => s.Sequence) : 0;
            Manifest.NextSequence = maxRemaining + 1;
            Manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            SaveManifestAtomic();
            WriteIndexHtml();
            return last;
        }
    }

    public SessionShotEntry? DeleteShot(int sequence)
    {
        lock (_gate)
        {
            int idx = Manifest.Shots.FindIndex(s => s.Sequence == sequence);
            if (idx < 0) return null;

            var removed = Manifest.Shots[idx];
            Manifest.Shots.RemoveAt(idx);

            string pngPath = Path.Combine(OutputDirectory, removed.FileName);
            if (File.Exists(pngPath))
            {
                try { File.Delete(pngPath); } catch { }
            }

            int maxRemaining = Manifest.Shots.Count > 0 ? Manifest.Shots.Max(s => s.Sequence) : 0;
            Manifest.NextSequence = maxRemaining + 1;
            Manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            SaveManifestAtomic();
            WriteIndexHtml();
            return removed;
        }
    }

    public bool UpdateShotAnnotation(int sequence, string? newTitle, string? designNote)
    {
        lock (_gate)
        {
            var entry = Manifest.Shots.FirstOrDefault(s => s.Sequence == sequence);
            if (entry == null) return false;

            if (!string.IsNullOrWhiteSpace(newTitle))
                entry.InferredTitle = newTitle.Trim();
            entry.DesignNote = string.IsNullOrWhiteSpace(designNote) ? null : designNote.Trim();

            string pngPath = Path.Combine(OutputDirectory, entry.FileName);
            if (File.Exists(pngPath))
            {
                byte[] pngBytes = File.ReadAllBytes(pngPath);
                var chunks = PngMetadataCodec.ReadTextChunks(pngBytes);
                if (chunks.TryGetValue(PngChunkKeywords.Meta, out var metaChunk))
                {
                    var meta = JsonSerializer.Deserialize<MetaChunk>(metaChunk.Text, TacSimJsonOptions.Pretty);
                    if (meta != null)
                    {
                        meta.InferredTitle = entry.InferredTitle;
                        meta.DesignNote = entry.DesignNote;
                        byte[] updatedPng = PngMetadataCodec.InjectItxtChunks(
                            pngBytes,
                            [new PngTextChunk(PngChunkKeywords.Meta, JsonSerializer.Serialize(meta, TacSimJsonOptions.Pretty), Compressed: false)]);
                        string tmp = pngPath + ".tmp";
                        File.WriteAllBytes(tmp, updatedPng);
                        File.Move(tmp, pngPath, overwrite: true);
                        entry.FileSizeBytes = updatedPng.LongLength;
                    }
                }
            }

            Manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            SaveManifestAtomic();
            WriteIndexHtml();
            return true;
        }
    }

    public void UpdateSessionDetails(string newName, string? description)
    {
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(newName))
                Manifest.SessionName = newName.Trim();
            Manifest.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            Manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            SaveManifestAtomic();
            WriteIndexHtml();
        }
    }

    public void RebuildIndex()
    {
        lock (_gate)
        {
            SaveManifestAtomic();
            WriteIndexHtml();
        }
    }

    private void SaveManifestAtomic()
    {
        string tmp = ManifestPath + ".tmp";
        string json = JsonSerializer.Serialize(Manifest, TacSimJsonOptions.Pretty);
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, ManifestPath, overwrite: true);
    }

    private void WriteIndexHtml()
    {
        string manifestJson = JsonSerializer.Serialize(Manifest, TacSimJsonOptions.Compact)
            .Replace("</script>", "<\\/script>", StringComparison.OrdinalIgnoreCase);

        string html = $$"""
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width,initial-scale=1" />
<title>TacSim Design Session — {{System.Net.WebUtility.HtmlEncode(Manifest.SessionName)}}</title>
<style>
  :root { --bg:#0b1019; --panel:#131b29; --border:#25334a; --text:#e6edf7; --muted:#8fa3bf; --accent:#4ea8ff; --ok:#3ad29f; --warn:#f7b955; }
  * { box-sizing:border-box; }
  body { margin:0; font-family:Inter,Segoe UI,system-ui,sans-serif; background:var(--bg); color:var(--text); }
  header { position:sticky; top:0; z-index:20; display:flex; flex-wrap:wrap; align-items:center; justify-content:space-between; gap:12px; padding:14px 20px; background:rgba(11,16,25,.94); backdrop-filter:blur(8px); border-bottom:1px solid var(--border); }
  h1 { margin:0; font-size:18px; letter-spacing:.02em; }
  .sub { color:var(--muted); font-size:13px; }
  .toolbar { display:flex; gap:10px; align-items:center; flex-wrap:wrap; }
  input[type=search] { background:var(--panel); border:1px solid var(--border); color:var(--text); padding:7px 11px; border-radius:6px; min-width:240px; }
  .btn { background:#1b2840; color:var(--text); border:1px solid var(--border); padding:7px 12px; border-radius:6px; cursor:pointer; font-size:13px; }
  .btn:hover { border-color:var(--accent); }
  main { padding:20px; max-width:1700px; margin:0 auto; }
  .grid { display:grid; grid-template-columns:repeat(auto-fill,minmax(360px,1fr)); gap:16px; }
  .card { background:var(--panel); border:1px solid var(--border); border-radius:10px; overflow:hidden; cursor:pointer; transition:border-color .15s,transform .15s; display:flex; flex-direction:column; }
  .card:hover { border-color:var(--accent); transform:translateY(-2px); }
  .thumb-wrap { position:relative; aspect-ratio:16/9; background:#05080f; overflow:hidden; }
  .thumb-wrap img { width:100%; height:100%; object-fit:cover; display:block; }
  .seq { position:absolute; top:8px; left:8px; background:rgba(11,16,25,.88); border:1px solid var(--accent); color:#fff; font-weight:700; font-size:12px; padding:3px 8px; border-radius:5px; }
  .mem-pill { position:absolute; top:8px; right:8px; font-size:11px; padding:3px 7px; border-radius:5px; background:rgba(11,16,25,.88); border:1px solid var(--border); }
  .mem-pill.ok { color:var(--ok); border-color:rgba(58,210,159,.45); }
  .mem-pill.ocr { color:var(--warn); border-color:rgba(247,185,85,.45); }
  .body { padding:12px 14px; display:flex; flex-direction:column; gap:6px; }
  .title { font-weight:600; font-size:14px; line-height:1.35; }
  .meta { font-size:12px; color:var(--muted); display:flex; flex-wrap:wrap; gap:8px; }
  .tags { display:flex; flex-wrap:wrap; gap:5px; margin-top:2px; }
  .tag { font-size:11px; padding:2px 7px; border-radius:999px; background:#1a263b; color:#b7d0f2; border:1px solid #293b59; }
  .modal-bg { position:fixed; inset:0; background:rgba(4,7,12,.9); display:none; z-index:50; padding:20px; }
  .modal-bg.open { display:flex; gap:18px; }
  .modal-img-pane { flex:1; display:flex; flex-direction:column; gap:10px; min-width:0; }
  .modal-img-wrap { flex:1; display:flex; align-items:center; justify-content:center; background:#05080f; border:1px solid var(--border); border-radius:8px; overflow:hidden; }
  .modal-img-wrap img { max-width:100%; max-height:100%; object-fit:contain; }
  .modal-side { width:460px; max-width:42vw; background:var(--panel); border:1px solid var(--border); border-radius:8px; padding:14px; display:flex; flex-direction:column; gap:10px; overflow:auto; }
  pre { margin:0; background:#080d16; border:1px solid var(--border); border-radius:6px; padding:10px; font-size:11.5px; line-height:1.45; overflow:auto; max-height:52vh; color:#cfe3ff; }
  .dropzone { border:1px dashed var(--border); border-radius:8px; padding:10px; font-size:12px; color:var(--muted); text-align:center; }
  .dropzone.over { border-color:var(--accent); color:var(--text); }
  .tabs { display:flex; flex-wrap:wrap; gap:6px; }
  .tab { font-size:11.5px; padding:4px 8px; border-radius:5px; background:#0e1624; border:1px solid var(--border); color:var(--muted); cursor:pointer; }
  .tab.active { color:#fff; border-color:var(--accent); background:#1c2d4a; }
</style>
</head>
<body>
<header>
  <div>
    <h1>TacSim 3D Design Review — <span id="sessName"></span></h1>
    <div class="sub" id="summaryLine"></div>
  </div>
  <div class="toolbar">
    <input id="filterInput" type="search" placeholder="Filter by location, modal, tag, room..." />
    <label class="btn">Inspect PNG Chunks<input id="pngPicker" type="file" accept=".png" style="display:none" /></label>
  </div>
</header>
<main>
  <div id="grid" class="grid"></div>
</main>
<div id="modalBg" class="modal-bg">
  <div class="modal-img-pane">
    <div style="display:flex;justify-content:space-between;align-items:center;gap:10px">
      <div id="modalTitle" style="font-weight:700;font-size:16px"></div>
      <div style="display:flex;gap:8px">
        <button class="btn" id="prevBtn">← Prev</button>
        <button class="btn" id="nextBtn">Next →</button>
        <button class="btn" id="closeBtn">Close [Esc]</button>
      </div>
    </div>
    <div class="modal-img-wrap"><img id="modalImg" alt="" /></div>
  </div>
  <div class="modal-side">
    <div id="modalMeta" class="meta"></div>
    <div id="modalTags" class="tags"></div>
    <div id="dropzone" class="dropzone">Drop this PNG here (or click "Inspect PNG Chunks" above) to view full embedded <code>tacsim.*</code> PNG iTXt JSON chunks directly in browser.</div>
    <div id="chunkTabs" class="tabs"></div>
    <pre id="chunkView"></pre>
  </div>
</div>
<script>
const MANIFEST = {{manifestJson}};
document.getElementById('sessName').textContent = MANIFEST.sessionName || 'Session';
document.getElementById('summaryLine').textContent =
  `${MANIFEST.shots.length} screenshots in tutorial order · Updated ${MANIFEST.updatedAtUtc}`;

let filtered = MANIFEST.shots.slice();
let activeIdx = -1;
let loadedChunks = null;

function renderGrid() {
  const q = document.getElementById('filterInput').value.trim().toLowerCase();
  filtered = MANIFEST.shots.filter(s => {
    if (!q) return true;
    const hay = [s.fileName, s.inferredTitle, s.location, s.roomId, s.stage, ...(s.openModals||[]), ...(s.tags||[]), ...(s.panelFeedKeys||[])].join(' ').toLowerCase();
    return hay.includes(q);
  });
  const grid = document.getElementById('grid');
  grid.innerHTML = '';
  filtered.forEach((s, idx) => {
    const card = document.createElement('div');
    card.className = 'card';
    card.onclick = () => openShot(idx);
    const pillCls = s.memoryAttached ? 'ok' : 'ocr';
    const pillTxt = s.memoryAttached ? `${(s.panelFeedKeys||[]).length} panels` : 'OCR only';
    card.innerHTML = `
      <div class="thumb-wrap">
        <img loading="lazy" src="${encodeURI(s.fileName)}" alt="${escapeHtml(s.inferredTitle)}" />
        <div class="seq">#${String(s.sequence).padStart(3,'0')}</div>
        <div class="mem-pill ${pillCls}">${pillTxt}</div>
      </div>
      <div class="body">
        <div class="title">${escapeHtml(s.inferredTitle)}</div>
        <div class="meta">
          <span>${escapeHtml(s.location)}</span>
          ${s.roomId ? `<span>${escapeHtml(s.roomId)}</span>` : ''}
          <span>${s.width}×${s.height}</span>
        </div>
        <div class="tags">${(s.tags||[]).map(t => `<span class="tag">${escapeHtml(t)}</span>`).join('')}</div>
      </div>`;
    grid.appendChild(card);
  });
}

function openShot(idx) {
  if (idx < 0 || idx >= filtered.length) return;
  activeIdx = idx;
  loadedChunks = null;
  const s = filtered[idx];
  document.getElementById('modalTitle').textContent = `#${String(s.sequence).padStart(3,'0')} — ${s.inferredTitle}`;
  document.getElementById('modalImg').src = encodeURI(s.fileName);
  document.getElementById('modalMeta').innerHTML =
    `<span><b>File:</b> ${escapeHtml(s.fileName)}</span>` +
    `<span><b>Location:</b> ${escapeHtml(s.location)}</span>` +
    (s.roomId ? `<span><b>Room:</b> ${escapeHtml(s.roomId)}</span>` : '') +
    (s.stage ? `<span><b>Stage:</b> ${escapeHtml(s.stage)}</span>` : '') +
    `<span><b>Chunks:</b> ${escapeHtml((s.chunksPresent||[]).join(', '))}</span>`;
  document.getElementById('modalTags').innerHTML = (s.tags||[]).map(t => `<span class="tag">${escapeHtml(t)}</span>`).join('');
  document.getElementById('chunkTabs').innerHTML = '';
  document.getElementById('chunkView').textContent = JSON.stringify(s, null, 2);
  document.getElementById('modalBg').classList.add('open');
}

async function parsePngItxtChunks(arrayBuffer) {
  const bytes = new Uint8Array(arrayBuffer);
  const view = new DataView(arrayBuffer);
  const dec = new TextDecoder('utf-8');
  const out = {};
  let pos = 8;
  while (pos + 12 <= bytes.length) {
    const len = view.getUint32(pos);
    const type = String.fromCharCode(bytes[pos+4], bytes[pos+5], bytes[pos+6], bytes[pos+7]);
    const data = bytes.subarray(pos + 8, pos + 8 + len);
    if (type === 'iTXt') {
      const kEnd = data.indexOf(0);
      if (kEnd > 0) {
        const key = String.fromCharCode(...data.subarray(0, kEnd));
        const comp = data[kEnd + 1];
        let p = kEnd + 3;
        while (p < data.length && data[p] !== 0) p++;
        p++;
        while (p < data.length && data[p] !== 0) p++;
        p++;
        let payload = data.subarray(p);
        if (comp === 1 && typeof DecompressionStream !== 'undefined') {
          const ds = new DecompressionStream('deflate');
          const writer = ds.writable.getWriter();
          writer.write(payload);
          writer.close();
          const buf = await new Response(ds.readable).arrayBuffer();
          out[key] = dec.decode(buf);
        } else {
          out[key] = dec.decode(payload);
        }
      }
    }
    pos += 12 + len;
    if (type === 'IEND') break;
  }
  return out;
}

async function showChunksFromFile(file) {
  const buf = await file.arrayBuffer();
  loadedChunks = await parsePngItxtChunks(buf);
  const keys = Object.keys(loadedChunks);
  const tabs = document.getElementById('chunkTabs');
  tabs.innerHTML = '';
  if (keys.length === 0) {
    document.getElementById('chunkView').textContent = 'No PNG iTXt chunks found in ' + file.name;
    return;
  }
  if (!document.getElementById('modalBg').classList.contains('open')) {
    document.getElementById('modalTitle').textContent = file.name;
    document.getElementById('modalImg').src = URL.createObjectURL(file);
    document.getElementById('modalBg').classList.add('open');
  }
  keys.forEach((k, i) => {
    const b = document.createElement('button');
    b.className = 'tab' + (i === 0 ? ' active' : '');
    b.textContent = k;
    b.onclick = () => {
      [...tabs.children].forEach(c => c.classList.remove('active'));
      b.classList.add('active');
      try { document.getElementById('chunkView').textContent = JSON.stringify(JSON.parse(loadedChunks[k]), null, 2); }
      catch { document.getElementById('chunkView').textContent = loadedChunks[k]; }
    };
    tabs.appendChild(b);
  });
  tabs.firstChild.click();
}

function escapeHtml(s) {
  return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
}

document.getElementById('filterInput').oninput = renderGrid;
document.getElementById('closeBtn').onclick = () => document.getElementById('modalBg').classList.remove('open');
document.getElementById('prevBtn').onclick = () => openShot(activeIdx - 1);
document.getElementById('nextBtn').onclick = () => openShot(activeIdx + 1);
document.getElementById('pngPicker').onchange = e => { if (e.target.files[0]) showChunksFromFile(e.target.files[0]); };
const dz = document.getElementById('dropzone');
dz.ondragover = e => { e.preventDefault(); dz.classList.add('over'); };
dz.ondragleave = () => dz.classList.remove('over');
dz.ondrop = e => { e.preventDefault(); dz.classList.remove('over'); if (e.dataTransfer.files[0]) showChunksFromFile(e.dataTransfer.files[0]); };
window.addEventListener('keydown', e => {
  if (!document.getElementById('modalBg').classList.contains('open')) return;
  if (e.key === 'Escape') document.getElementById('modalBg').classList.remove('open');
  if (e.key === 'ArrowLeft') openShot(activeIdx - 1);
  if (e.key === 'ArrowRight') openShot(activeIdx + 1);
});
renderGrid();
</script>
</body>
</html>
""";
        string tmp = IndexHtmlPath + ".tmp";
        File.WriteAllText(tmp, html, new UTF8Encoding(false));
        File.Move(tmp, IndexHtmlPath, overwrite: true);
    }
}
