/* Overfield Builder v1.0 — Studio Frontend */
const STEP_TYPES = [
  ['talk', 'Talk to NPC', 'npc', 'npcs'],
  ['kill', 'Kill Monster', 'monster', 'monsters'],
  ['collect', 'Collect Item', 'item', 'items'],
  ['have', 'Own Item', 'item', 'items'],
  ['go_scene', 'Go to Scene', 'scene', 'scenes'],
  ['unlock_area', 'Unlock Area', 'scene', 'scenes'],
  ['open_box', 'Open Chest', 'box', null],
  ['mechanism', 'Interact Mechanism', 'mechanism', null],
  ['dungeon', 'Clear Dungeon/Sequence', 'dungeon', null],
  ['encounter', 'Finish Encounter', 'encounter', null],
  ['level', 'Reach Captain Level', null, null],
  ['emote', 'Use Emote', 'emote', null],
  ['eat', 'Eat Food', 'item', 'items'],
  ['cook', 'Cook Recipe', 'item', 'items'],
  ['raw', 'Raw EAchieveCondition', null, null],
];

const SCENES = [
  [9999, 'Rota Plaza (9999)'],
  [1, 'Garden Realm Day (1)'],
  [2, 'Behaim Realm Regular (2)'],
  [3, 'Garden Realm Night (3)'],
  [4, 'Behaim Realm Reverse (4)'],
  [5, 'Cake Realm Day (5)'],
  [1001, 'Crystal Ball (1001)'],
  [1002, 'Hot Pot (1002)'],
  [1003, 'Orison School (1003)'],
];

const state = {
  packs: [],
  pack: null,         // loaded pack object
  tab: 'overview',
  selectedFile: {},   // per category: filename
  dirty: false,
  simLine: 0,
  mapTool: 'select',  // select | npc | spawn | chest | trigger | entry
  mapSel: null,       // { kind, index }
  mapCam: { cx: 2650, cz: 1150, zoom: 0.55 },
  lastVal: null,
  lastPatch: null,
};

const $ = (id) => document.getElementById(id);

function toast(msg, kind = 'ok') {
  const el = $('toast');
  el.textContent = msg;
  el.className = 'toast ' + kind;
  clearTimeout(el._t);
  el._t = setTimeout(() => el.classList.add('hidden'), 2800);
}

function setDirty(v) {
  state.dirty = v;
  const pill = $('saveStatus');
  pill.textContent = v ? 'Unsaved changes' : 'Saved';
  pill.className = 'status-pill' + (v ? ' dirty' : '');
}

async function api(url, opts = {}) {
  const res = await fetch(url, {
    headers: { 'Content-Type': 'application/json' },
    ...opts,
    body: opts.body ? JSON.stringify(opts.body) : undefined,
  });
  const j = await res.json();
  if (!res.ok) throw new Error(j.error || `HTTP ${res.status}`);
  return j;
}

function esc(s) {
  return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
}

function langVal(obj, lang = 'en') {
  if (obj == null) return '';
  if (typeof obj === 'string') return lang === 'en' ? obj : '';
  return obj[lang] || '';
}

function setLangVal(parent, key, lang, val) {
  if (typeof parent[key] !== 'object' || parent[key] === null) {
    parent[key] = parent[key] ? { en: String(parent[key]) } : { en: '' };
  }
  parent[key][lang] = val;
  setDirty(true);
}

/* ---- Catalog Picker Modal ---- */
let _catCb = null, _catKind = 'items';
async function openCatalog(kind, title, cb) {
  _catKind = kind; _catCb = cb;
  $('catTitle').textContent = title || `Pick ${kind}`;
  $('catQuery').value = '';
  $('catalogModal').classList.remove('hidden');
  $('catQuery').focus();
  await runCatalogSearch();
}

async function runCatalogSearch() {
  const q = $('catQuery').value.trim();
  const data = await api(`/api/catalog?kind=${encodeURIComponent(_catKind)}&q=${encodeURIComponent(q)}`);
  $('catCount').textContent = `${data.results.length} of ${data.total}`;
  $('catList').innerHTML = data.results.map(r => `
    <div class="cat-row" data-id="${r.id}">
      <span>${esc(r.name)}</span>
      <span class="cid">${r.id}</span>
    </div>
  `).join('') || '<div class="cat-row muted">No matches</div>';
  $('catList').querySelectorAll('.cat-row[data-id]').forEach(el => {
    el.onclick = () => {
      const id = Number(el.dataset.id);
      $('catalogModal').classList.add('hidden');
      if (_catCb) _catCb(id);
    };
  });
}

/* ---- Pack Loading ---- */
async function refreshPacks(selectFolder = null) {
  const data = await api('/api/packs');
  state.packs = data.packs;
  $('packsPathLabel').textContent = data.packs_dir;
  const sel = $('packSelect');
  sel.innerHTML = state.packs.map(p =>
    `<option value="${esc(p.folder)}">${esc(p.meta.name || p.folder)} (${esc(p.folder)})${p.readonly ? ' [read-only]' : ''}</option>`
  ).join('');
  const preferred = selectFolder || (state.pack && state.pack.folder) ||
    (state.packs.find(p => !p.readonly)?.folder) || (state.packs[0]?.folder);
  if (preferred) {
    sel.value = preferred;
    await loadPack(preferred);
  }
}

async function loadPack(folder) {
  state.pack = await api(`/api/pack/${encodeURIComponent(folder)}`);
  state.selectedFile = {};
  for (const cat of ['story', 'quests', 'dialogue', 'npcs', 'areas', 'systems', 'tables']) {
    const fns = Object.keys(state.pack.files[cat] || {});
    if (fns.length) state.selectedFile[cat] = fns[0];
  }
  api('/api/live/context', { method: 'POST', body: { pack: folder, area: state.selectedFile.areas || '' } }).catch(() => {});
  setDirty(false);
  updateBadges();
  render();
}

function updateBadges() {
  if (!state.pack) return;
  const off = state.pack.official_counts || {};
  for (const cat of ['story', 'quests', 'dialogue', 'npcs', 'areas', 'dungeons', 'systems']) {
    const el = $('cnt-' + cat);
    if (!el) continue;
    if (state.pack.readonly && off[cat] != null) el.textContent = off[cat];
    else el.textContent = Object.keys(state.pack.files[cat] || {}).length;
  }
}

async function saveCurrent() {
  if (!state.pack) return;
  if (state.pack.readonly) return toast('official pack is read-only — create a custom pack first', 'err');
  try {
    if (state.tab === 'overview') {
      await api(`/api/pack/${encodeURIComponent(state.pack.folder)}/save`, {
        method: 'POST', body: { category: 'meta', data: state.pack.meta }
      });
      toast('Saved pack.json');
    } else if (['story', 'quests', 'dialogue', 'npcs', 'areas'].includes(state.tab)) {
      const fn = state.selectedFile[state.tab];
      if (!fn) return toast('Nothing selected to save', 'err');
      await api(`/api/pack/${encodeURIComponent(state.pack.folder)}/save`, {
        method: 'POST', body: { category: state.tab, filename: fn, data: state.pack.files[state.tab][fn] }
      });
      toast(`Saved ${state.tab}/${fn}`);
    }
    setDirty(false);
  } catch (e) {
    toast(e.message, 'err');
  }
}

function nextId(base = 900001) {
  let mx = base - 1;
  if (!state.pack) return base;
  for (const cat of ['story', 'quests', 'dialogue', 'npcs']) {
    for (const data of Object.values(state.pack.files[cat] || {})) {
      const arr = Array.isArray(data) ? data : [data];
      for (const x of arr) {
        const id = Number(x?.id ?? x?.ID ?? 0);
        if (id >= base && id < base + 100000 && id > mx) mx = id;
      }
    }
  }
  return mx + 1;
}

/* ---- Official Data Browser (shown when viewing read-only 'official' pack) ---- */
async function renderOfficialBrowser(m, cat, title) {
  m.innerHTML = `
    <div class="card">
      <div class="card-head">
        <h2>Official ${title} (from H:\\Backup\\Server\\data-merged)</h2>
        <span class="tag warn">Read-Only Official Reference — Create/select a custom pack to edit or override</span>
      </div>
      <div class="cat-search-bar">
        <input id="offQ" placeholder="Search official ${title} by ID or English name...">
        <span class="muted" id="offCnt">Loading...</span>
      </div>
      <div class="cat-list" id="offList" style="max-height:calc(100vh - 250px)"></div>
    </div>`;
  const run = async () => {
    const q = $('offQ').value.trim();
    const res = await api(`/api/official/${encodeURIComponent(cat)}?q=${encodeURIComponent(q)}`);
    $('offCnt').textContent = `Showing ${res.results.length} of ${res.total}`;
    $('offList').innerHTML = res.results.map(r => `
      <div class="cat-row">
        <div><b>${esc(r.name)}</b> <span class="muted">${r.scene ? `· Scene ${r.scene}` : ''} ${r.stories != null ? `· ${r.stories} stories` : ''}</span></div>
        <div style="display:flex; align-items:center; gap:8px">
          <span class="cid">${r.id}</span>
          <button class="btn secondary sm" data-clone-id="${r.id}">Clone Override</button>
        </div>
      </div>`).join('') || '<div class="cat-row muted">No matches</div>';
    $('offList').querySelectorAll('[data-clone-id]').forEach(btn => {
      btn.onclick = async () => {
        try {
          const out = await api('/api/official/clone', { method: 'POST', body: { category: cat, id: Number(btn.dataset.cloneId) } });
          toast(`Cloned #${btn.dataset.cloneId} -> ${out.saved}`);
        } catch (e) { toast(e.message, 'err'); }
      };
    });
  };
  $('offQ').oninput = run;
  run();
}

/* ---- Main Render Switch ---- */
function render() {
  const m = $('mainView');
  if (!state.pack) { m.innerHTML = '<div class="card">No pack loaded. Click <b>+ New Pack</b> to create one.</div>'; return; }
  if (state.tab === 'overview') renderOverview(m);
  else if (state.tab === 'patch') renderPatch(m);
  else if (state.tab === 'systems') renderSystems(m);
  else if (state.tab === 'dungeons') {
    if (state.pack.readonly) return renderOfficialBrowser(m, 'dungeons', 'Dungeons & Stages');
    renderDungeons(m);
  } else if (state.pack.readonly && ['story', 'quests', 'dialogue', 'npcs', 'areas'].includes(state.tab)) {
    renderOfficialBrowser(m, state.tab, state.tab.toUpperCase());
  }
  else if (state.tab === 'story') renderStory(m);
  else if (state.tab === 'quests') renderQuests(m);
  else if (state.tab === 'dialogue') renderDialogue(m);
  else if (state.tab === 'npcs') renderNpcs(m);
  else if (state.tab === 'areas') renderAreas(m);
}

/* ---- 1. Overview ---- */
function renderOverview(m) {
  const pk = state.pack, mt = pk.meta, ro = pk.readonly ? 'disabled' : '';
  const off = pk.official_counts || {};
  const stats = ['story', 'quests', 'dialogue', 'npcs', 'areas', 'dungeons', 'systems', 'tables']
    .map(c => {
      const cnt = (pk.readonly && off[c] != null) ? off[c] : Object.keys(pk.files[c] || {}).length;
      return `<div class="stat-box"><div class="v">${cnt}</div><div class="k">${c.toUpperCase()}</div></div>`;
    }).join('');

  m.innerHTML = `
    <div class="stat-grid">${stats}</div>
    <div class="card">
      <div class="card-head">
        <h2>Pack Metadata (${esc(pk.folder)}/pack.json)</h2>
        ${pk.readonly ? '<span class="tag warn">Read-only Official Pack</span>' : '<button class="btn primary sm" id="ovSave">Save pack.json</button>'}
      </div>
      <div class="grid-2">
        <div class="form-row"><label>Display Name</label><input id="ovName" value="${esc(mt.name || '')}" ${ro}></div>
        <div class="form-row"><label>Author</label><input id="ovAuthor" value="${esc(mt.author || '')}" ${ro}></div>
        <div class="form-row"><label>Version</label><input id="ovVer" value="${esc(mt.version || '1.0')}" ${ro}></div>
        <div class="form-row"><label>Load Order (higher wins)</label><input type="number" id="ovOrder" value="${mt.order ?? 100}" ${ro}></div>
      </div>
      <div class="grid-2">
        <div class="form-row inline"><input type="checkbox" id="ovEnabled" ${mt.enabled !== false ? 'checked' : ''} ${ro}><label for="ovEnabled">Enabled on Server</label></div>
        <div class="form-row inline"><input type="checkbox" id="ovOverride" ${mt.override ? 'checked' : ''} ${ro}><label for="ovOverride">Allow overriding official IDs</label></div>
      </div>
    </div>
    <div class="card">
      <h3>Quick Workflow</h3>
      <ol style="margin:6px 0 0 18px; line-height:1.8; color:var(--mute)">
        <li>Click <b>+ New Pack</b> (if viewing <code>official</code>) to create your own pack in <code>H:\\Backup\\Server\\packs\\&lt;name&gt;</code>.</li>
        <li>Author <b>Story Chapters</b>, <b>Quests</b>, <b>Dialogue Trees</b>, <b>NPCs</b>, and place them on the <b>Area Map Editor</b> (use IDs <code>900000+</code>).</li>
        <li>Open <b>Validate &amp; Patch</b> to verify all references against <code>server/game/packs.py</code> and compile client bundles into <code>H:\\Backup\\Server\\patch</code>.</li>
      </ol>
    </div>`;
  if (!pk.readonly) {
    ['ovName', 'ovAuthor', 'ovVer', 'ovOrder', 'ovEnabled', 'ovOverride'].forEach(id => {
      $(id).oninput = () => {
        mt.name = $('ovName').value; mt.author = $('ovAuthor').value;
        mt.version = $('ovVer').value; mt.order = Number($('ovOrder').value) || 100;
        mt.enabled = $('ovEnabled').checked; mt.override = $('ovOverride').checked;
        setDirty(true);
      };
    });
    $('ovSave').onclick = saveCurrent;
  }
}

/* ---- Generic Split-List Helper ---- */
function renderFileList(cat, title, onNew) {
  const files = Object.keys(state.pack.files[cat] || {});
  const cur = state.selectedFile[cat];
  return `
    <div class="split-list">
      <div class="split-list-head">
        <b>${title}</b>
        ${state.pack.readonly ? '' : `<button class="btn primary sm" id="btnAddFile">+ New</button>`}
      </div>
      <div class="split-list-body">
        ${files.map(fn => `<div class="list-row ${fn === cur ? 'active' : ''}" data-fn="${esc(fn)}">
          <span>${esc(fn)}</span>
        </div>`).join('') || '<div class="muted" style="padding:10px">No files yet. Click + New.</div>'}
      </div>
    </div>`;
}

function bindFileList(cat, onNew) {
  document.querySelectorAll('.split-list .list-row').forEach(el => {
    el.onclick = () => { state.selectedFile[cat] = el.dataset.fn; state.simLine = 0; state.mapSel = null; render(); };
  });
  const btn = $('btnAddFile');
  if (btn) btn.onclick = onNew;
}

async function deleteSelectedFile(cat) {
  const fn = state.selectedFile[cat];
  if (!fn || state.pack.readonly) return;
  if (!confirm(`Delete ${cat}/${fn}?`)) return;
  await api(`/api/pack/${encodeURIComponent(state.pack.folder)}/delete`, {
    method: 'POST', body: { category: cat, filename: fn }
  });
  delete state.pack.files[cat][fn];
  state.selectedFile[cat] = Object.keys(state.pack.files[cat])[0] || null;
  updateBadges(); setDirty(false); render();
  toast(`Deleted ${cat}/${fn}`);
}

/* ---- 2. Story Chapters ---- */
function renderStory(m) {
  const cat = 'story', fn = state.selectedFile[cat], obj = fn ? state.pack.files[cat][fn] : null;
  m.innerHTML = `<div class="split">
    ${renderFileList(cat, 'Story Files')}
    <div class="split-detail" id="detailPane"></div>
  </div>`;
  bindFileList(cat, () => {
    const id = nextId(90001);
    const nfn = `chapter_${id}.json`;
    state.pack.files[cat][nfn] = {
      id, name: { en: `Chapter ${id}`, cn: '' }, description: '', after_chapter: 10005,
      stories: [{ id: id * 100 + 1, first_quest: nextId(900011), level: 1, reward: 0, review_dialogues: [] }]
    };
    state.selectedFile[cat] = nfn; updateBadges(); setDirty(true); render();
  });
  const d = $('detailPane');
  if (!obj) { d.innerHTML = '<div class="muted">Select or create a Story Chapter file.</div>'; return; }
  const stories = obj.stories || (obj.stories = []);
  d.innerHTML = `
    <div class="card-head">
      <h2>Story Chapter: ${esc(fn)}</h2>
      <div>
        <button class="btn primary sm" id="stSave">Save</button>
        <button class="btn danger sm" id="stDel">Delete</button>
      </div>
    </div>
    <div class="grid-3">
      <div class="form-row"><label>Chapter ID</label><input type="number" id="chId" value="${obj.id ?? ''}"></div>
      <div class="form-row"><label>After Chapter (PreChapterUnlock)</label><input type="number" id="chPre" value="${obj.after_chapter ?? ''}"></div>
      <div class="form-row"><label>Icon ID</label><input type="number" id="chIcon" value="${obj.icon ?? obj.id ?? ''}"></div>
    </div>
    <div class="grid-2">
      <div class="form-row"><label>Name (English)</label><input id="chNameEn" value="${esc(langVal(obj.name, 'en'))}"></div>
      <div class="form-row"><label>Name (Chinese)</label><input id="chNameCn" value="${esc(langVal(obj.name, 'cn'))}"></div>
    </div>
    <div class="card-head" style="margin-top:14px">
      <h3>Stories in Chapter (${stories.length})</h3>
      <button class="btn secondary sm" id="btnAddStory">+ Add Story</button>
    </div>
    ${stories.map((s, i) => `
      <div class="subcard">
        <div class="subcard-head">
          <span class="tag">Story #${i + 1} (ID ${s.id})</span>
          <button class="btn danger sm" data-rm-story="${i}">Remove</button>
        </div>
        <div class="grid-4">
          <div class="form-row"><label>Story ID</label><input type="number" data-st="${i}" data-k="id" value="${s.id ?? ''}"></div>
          <div class="form-row"><label>First Quest ID</label><input type="number" data-st="${i}" data-k="first_quest" value="${s.first_quest ?? ''}"></div>
          <div class="form-row"><label>Unlock Level</label><input type="number" data-st="${i}" data-k="level" value="${s.level ?? 1}"></div>
          <div class="form-row"><label>Reward Pool ID</label><input type="number" data-st="${i}" data-k="reward" value="${s.reward ?? 0}"></div>
        </div>
      </div>`).join('')}`;
  $('stSave').onclick = saveCurrent;
  $('stDel').onclick = () => deleteSelectedFile(cat);
  $('chId').oninput = e => { obj.id = Number(e.target.value); setDirty(true); };
  $('chPre').oninput = e => { obj.after_chapter = Number(e.target.value) || undefined; setDirty(true); };
  $('chIcon').oninput = e => { obj.icon = Number(e.target.value) || undefined; setDirty(true); };
  $('chNameEn').oninput = e => setLangVal(obj, 'name', 'en', e.target.value);
  $('chNameCn').oninput = e => setLangVal(obj, 'name', 'cn', e.target.value);
  $('btnAddStory').onclick = () => {
    stories.push({ id: (obj.id || 90001) * 100 + stories.length + 1, first_quest: nextId(900011), level: 1, reward: 0, review_dialogues: [] });
    setDirty(true); render();
  };
  d.querySelectorAll('[data-st]').forEach(el => {
    el.oninput = () => { stories[Number(el.dataset.st)][el.dataset.k] = Number(el.value); setDirty(true); };
  });
  d.querySelectorAll('[data-rm-story]').forEach(el => {
    el.onclick = () => { stories.splice(Number(el.dataset.rmStory), 1); setDirty(true); render(); };
  });
}

/* ---- 3. Quests & Steps ---- */
function renderQuests(m) {
  const cat = 'quests', fn = state.selectedFile[cat];
  let raw = fn ? state.pack.files[cat][fn] : null;
  m.innerHTML = `<div class="split">
    ${renderFileList(cat, 'Quest Files')}
    <div class="split-detail" id="detailPane"></div>
  </div>`;
  bindFileList(cat, () => {
    const id = nextId(900011);
    const nfn = `${id}.json`;
    state.pack.files[cat][nfn] = [{
      id, type: 'side', group: id, name: { en: `New Quest ${id}` }, description: { en: '' },
      instant_reward: true, reward: 0, steps: [{ do: 'talk', npc: 90001, text: { en: 'Talk to NPC' } }]
    }];
    state.selectedFile[cat] = nfn; updateBadges(); setDirty(true); render();
  });
  const d = $('detailPane');
  if (!raw) { d.innerHTML = '<div class="muted">Select or create a Quest file.</div>'; return; }
  const arr = Array.isArray(raw) ? raw : (state.pack.files[cat][fn] = [raw]);
  d.innerHTML = `
    <div class="card-head">
      <h2>Quests in ${esc(fn)} (${arr.length})</h2>
      <div>
        <button class="btn secondary sm" id="btnAddQuest">+ Add Quest to File</button>
        <button class="btn primary sm" id="qSave">Save</button>
        <button class="btn danger sm" id="qDel">Delete File</button>
      </div>
    </div>
    ${arr.map((q, qi) => `
      <div class="card" style="background:#fafbfd">
        <div class="card-head">
          <h3>Quest #${qi + 1} — ID ${q.id}</h3>
          <button class="btn danger sm" data-rm-q="${qi}">Remove Quest</button>
        </div>
        <div class="grid-4">
          <div class="form-row"><label>Quest ID</label><input type="number" data-q="${qi}" data-k="id" value="${q.id ?? ''}"></div>
          <div class="form-row"><label>Type</label>
            <select data-q="${qi}" data-k="type">
              ${['main', 'side', 'daily', 'event', 'delegate', 'extra'].map(t => `<option value="${t}" ${q.type === t ? 'selected' : ''}>${t}</option>`).join('')}
            </select>
          </div>
          <div class="form-row"><label>Group ID</label><input type="number" data-q="${qi}" data-k="group" value="${q.group ?? q.id ?? ''}"></div>
          <div class="form-row"><label>Start Dialogue ID</label><input type="number" data-q="${qi}" data-k="start_dialogue" value="${q.start_dialogue ?? ''}"></div>
        </div>
        <div class="grid-2">
          <div class="form-row"><label>Quest Name (EN)</label><input data-ql="${qi}" data-k="name" value="${esc(langVal(q.name, 'en'))}"></div>
          <div class="form-row"><label>Description (EN)</label><input data-ql="${qi}" data-k="description" value="${esc(langVal(q.description, 'en'))}"></div>
        </div>
        <div class="card-head" style="margin-top:8px">
          <b style="font-size:13px">Steps (${(q.steps || []).length})</b>
          <button class="btn secondary sm" data-add-step="${qi}">+ Add Step</button>
        </div>
        ${(q.steps || []).map((st, si) => {
          const meta = STEP_TYPES.find(x => x[0] === st.do) || STEP_TYPES[0];
          const field = meta[2], catKind = meta[3];
          return `<div class="subcard">
            <div class="subcard-head">
              <span class="tag">Step ${si + 1}</span>
              <button class="btn danger sm" data-rm-step="${qi}:${si}">Remove</button>
            </div>
            <div class="grid-3">
              <div class="form-row"><label>Action (do)</label>
                <select data-step="${qi}:${si}" data-k="do">
                  ${STEP_TYPES.map(([v, lbl]) => `<option value="${v}" ${st.do === v ? 'selected' : ''}>${lbl} (${v})</option>`).join('')}
                </select>
              </div>
              <div class="form-row"><label>${field ? `Target (${field})` : 'Param / ID'}</label>
                <div class="input-pick">
                  <input type="number" data-step-target="${qi}:${si}" data-field="${field || ''}" value="${field ? (st[field] ?? '') : ''}">
                  ${catKind ? `<button class="btn secondary sm" data-pick="${qi}:${si}:${catKind}:${field}">Pick</button>` : ''}
                </div>
              </div>
              <div class="form-row"><label>Count</label><input type="number" data-step="${qi}:${si}" data-k="count" value="${st.count ?? 1}"></div>
            </div>
            <div class="form-row"><label>Step Text (EN)</label><input data-step-txt="${qi}:${si}" value="${esc(langVal(st.text, 'en'))}"></div>
          </div>`;
        }).join('')}
      </div>`).join('')}`;

  $('qSave').onclick = saveCurrent;
  $('qDel').onclick = () => deleteSelectedFile(cat);
  $('btnAddQuest').onclick = () => {
    const id = nextId(900011);
    arr.push({ id, type: 'side', group: arr[0]?.group || id, name: { en: `Quest ${id}` }, description: { en: '' }, steps: [{ do: 'talk', npc: 90001, text: { en: '' } }] });
    setDirty(true); render();
  };
  d.querySelectorAll('[data-rm-q]').forEach(el => { el.onclick = () => { arr.splice(Number(el.dataset.rmQ), 1); setDirty(true); render(); }; });
  d.querySelectorAll('[data-q]').forEach(el => {
    el.oninput = () => {
      const q = arr[Number(el.dataset.q)], k = el.dataset.k;
      q[k] = el.type === 'number' ? (el.value === '' ? undefined : Number(el.value)) : el.value;
      setDirty(true);
    };
  });
  d.querySelectorAll('[data-ql]').forEach(el => {
    el.oninput = () => setLangVal(arr[Number(el.dataset.ql)], el.dataset.k, 'en', el.value);
  });
  d.querySelectorAll('[data-add-step]').forEach(el => {
    el.onclick = () => { (arr[Number(el.dataset.addStep)].steps ||= []).push({ do: 'kill', monster: 1001, count: 3, text: { en: '' } }); setDirty(true); render(); };
  });
  d.querySelectorAll('[data-rm-step]').forEach(el => {
    el.onclick = () => { const [qi, si] = el.dataset.rmStep.split(':').map(Number); arr[qi].steps.splice(si, 1); setDirty(true); render(); };
  });
  d.querySelectorAll('[data-step]').forEach(el => {
    el.onchange = () => {
      const [qi, si] = el.dataset.step.split(':').map(Number), k = el.dataset.k;
      arr[qi].steps[si][k] = el.type === 'number' ? Number(el.value) : el.value;
      setDirty(true); if (k === 'do') render();
    };
  });
  d.querySelectorAll('[data-step-target]').forEach(el => {
    el.oninput = () => {
      const [qi, si] = el.dataset.stepTarget.split(':').map(Number), f = el.dataset.field;
      if (f) arr[qi].steps[si][f] = Number(el.value);
      setDirty(true);
    };
  });
  d.querySelectorAll('[data-step-txt]').forEach(el => {
    el.oninput = () => { const [qi, si] = el.dataset.stepTxt.split(':').map(Number); setLangVal(arr[qi].steps[si], 'text', 'en', el.value); };
  });
  d.querySelectorAll('[data-pick]').forEach(el => {
    el.onclick = () => {
      const [qi, si, kind, field] = el.dataset.pick.split(':');
      openCatalog(kind, `Pick ${field}`, (id) => { arr[Number(qi)].steps[Number(si)][field] = id; setDirty(true); render(); });
    };
  });
}

/* ---- 4. Dialogue Tree Editor + Live Simulator ---- */
function renderDialogue(m) {
  const cat = 'dialogue', fn = state.selectedFile[cat], dlg = fn ? state.pack.files[cat][fn] : null;
  m.innerHTML = `<div class="split">
    ${renderFileList(cat, 'Dialogue Files')}
    <div class="split-detail" id="detailPane"></div>
  </div>`;
  bindFileList(cat, () => {
    const id = nextId(900011);
    const nfn = `${id}.json`;
    state.pack.files[cat][nfn] = {
      id, lines: [{ speaker: { en: 'Mira' }, text: { en: 'Hello, Captain!' }, end: true }]
    };
    state.selectedFile[cat] = nfn; state.simLine = 0; updateBadges(); setDirty(true); render();
  });
  const d = $('detailPane');
  if (!dlg) { d.innerHTML = '<div class="muted">Select or create a Dialogue file.</div>'; return; }
  const lines = dlg.lines || (dlg.lines = []);
  const curSim = lines[state.simLine] || lines[0];

  d.innerHTML = `
    <div class="card-head">
      <h2>Dialogue #${dlg.id} (${esc(fn)})</h2>
      <div>
        <button class="btn secondary sm" id="btnAddLine">+ Add Line</button>
        <button class="btn primary sm" id="dlSave">Save</button>
        <button class="btn danger sm" id="dlDel">Delete</button>
      </div>
    </div>
    <div class="grid-2">
      <div class="form-row"><label>Dialogue ID</label><input type="number" id="dlId" value="${dlg.id ?? ''}"></div>
      <div class="form-row"><label>Asset Name (optional)</label><input id="dlAsset" value="${esc(dlg.asset_name || '')}" placeholder="Rozefield_${dlg.id}_Chat"></div>
    </div>
    ${lines.map((ln, i) => `
      <div class="subcard">
        <div class="subcard-head">
          <div><span class="tag">Line ${i}</span> ${ln.end ? '<span class="tag ok">END</span>' : ''}</div>
          <div>
            <button class="btn secondary sm" data-add-ch="${i}">+ Choice</button>
            <button class="btn danger sm" data-rm-ln="${i}">Remove</button>
          </div>
        </div>
        <div class="grid-3">
          <div class="form-row"><label>Speaker (EN)</label><input data-ln="${i}" data-k="speaker" value="${esc(langVal(ln.speaker, 'en'))}"></div>
          <div class="form-row" style="grid-column:span 2"><label>Line Text (EN)</label><input data-ln="${i}" data-k="text" value="${esc(langVal(ln.text, 'en'))}"></div>
        </div>
        <div class="form-row inline">
          <input type="checkbox" id="lnEnd${i}" data-ln-end="${i}" ${ln.end ? 'checked' : ''}><label for="lnEnd${i}">End conversation after this line</label>
        </div>
        ${(ln.choices || []).map((ch, j) => `
          <div class="grid-3" style="margin-top:6px; padding-left:14px; border-left:3px solid var(--acc)">
            <div class="form-row" style="grid-column:span 2"><label>Choice ${j + 1} Text (EN)</label><input data-ch="${i}:${j}" value="${esc(langVal(ch.text, 'en'))}"></div>
            <div class="form-row"><label>Jump to Line (goto)</label>
              <div class="input-pick">
                <input type="number" data-ch-goto="${i}:${j}" value="${ch.goto ?? 0}">
                <button class="btn danger sm" data-rm-ch="${i}:${j}">✕</button>
              </div>
            </div>
          </div>`).join('')}
      </div>`).join('')}
    <div class="sim-box">
      <div style="display:flex; justify-content:space-between; margin-bottom:8px">
        <span class="tag">Interactive Preview (Line ${state.simLine})</span>
        <button class="btn secondary sm" id="simReset">Restart</button>
      </div>
      ${curSim ? `
        <div class="sim-speaker">${esc(langVal(curSim.speaker, 'en') || 'Narrator')}</div>
        <div class="sim-text">${esc(langVal(curSim.text, 'en'))}</div>
        <div class="sim-choices">
          ${(curSim.choices && curSim.choices.length)
            ? curSim.choices.map(c => `<button data-sim-go="${c.goto}">${esc(langVal(c.text, 'en'))} → Line ${c.goto}</button>`).join('')
            : (curSim.end || state.simLine >= lines.length - 1
                ? `<button data-sim-go="0">✓ End of Dialogue (Replay)</button>`
                : `<button data-sim-go="${state.simLine + 1}">Continue → Line ${state.simLine + 1}</button>`)}
        </div>` : '<div class="muted">No lines</div>'}
    </div>`;

  $('dlSave').onclick = saveCurrent;
  $('dlDel').onclick = () => deleteSelectedFile(cat);
  $('dlId').oninput = e => { dlg.id = Number(e.target.value); setDirty(true); };
  $('dlAsset').oninput = e => { dlg.asset_name = e.target.value || undefined; setDirty(true); };
  $('btnAddLine').onclick = () => { lines.push({ speaker: { en: 'Mira' }, text: { en: '' } }); setDirty(true); render(); };
  $('simReset').onclick = () => { state.simLine = 0; render(); };
  d.querySelectorAll('[data-sim-go]').forEach(el => { el.onclick = () => { state.simLine = Number(el.dataset.simGo) || 0; render(); }; });
  d.querySelectorAll('[data-ln]').forEach(el => { el.oninput = () => setLangVal(lines[Number(el.dataset.ln)], el.dataset.k, 'en', el.value); });
  d.querySelectorAll('[data-ln-end]').forEach(el => { el.onchange = () => { lines[Number(el.dataset.lnEnd)].end = el.checked || undefined; setDirty(true); render(); }; });
  d.querySelectorAll('[data-rm-ln]').forEach(el => { el.onclick = () => { lines.splice(Number(el.dataset.rmLn), 1); setDirty(true); render(); }; });
  d.querySelectorAll('[data-add-ch]').forEach(el => {
    el.onclick = () => { (lines[Number(el.dataset.addCh)].choices ||= []).push({ text: { en: 'Option' }, goto: Math.min(lines.length - 1, Number(el.dataset.addCh) + 1) }); setDirty(true); render(); };
  });
  d.querySelectorAll('[data-ch]').forEach(el => { const [i, j] = el.dataset.ch.split(':').map(Number); el.oninput = () => setLangVal(lines[i].choices[j], 'text', 'en', el.value); });
  d.querySelectorAll('[data-ch-goto]').forEach(el => { const [i, j] = el.dataset.chGoto.split(':').map(Number); el.oninput = () => { lines[i].choices[j].goto = Number(el.value); setDirty(true); }; });
  d.querySelectorAll('[data-rm-ch]').forEach(el => { const [i, j] = el.dataset.rmCh.split(':').map(Number); el.onclick = () => { lines[i].choices.splice(j, 1); setDirty(true); render(); }; });
}

/* ---- 5. NPCs & Shops ---- */
function renderNpcs(m) {
  const cat = 'npcs', fn = state.selectedFile[cat], npc = fn ? state.pack.files[cat][fn] : null;
  m.innerHTML = `<div class="split">
    ${renderFileList(cat, 'NPC Files')}
    <div class="split-detail" id="detailPane"></div>
  </div>`;
  bindFileList(cat, () => {
    const id = nextId(90001);
    const nfn = `${id}.json`;
    state.pack.files[cat][nfn] = { id, name: { en: `NPC ${id}` }, title: { en: '' }, functions: ['talk'], talk: [], shops: [] };
    state.selectedFile[cat] = nfn; updateBadges(); setDirty(true); render();
  });
  const d = $('detailPane');
  if (!npc) { d.innerHTML = '<div class="muted">Select or create an NPC file.</div>'; return; }
  const funcs = new Set((npc.functions || []).map(f => typeof f === 'string' ? f : f.type));
  d.innerHTML = `
    <div class="card-head">
      <h2>NPC #${npc.id} (${esc(fn)})</h2>
      <div>
        <button class="btn primary sm" id="npSave">Save</button>
        <button class="btn danger sm" id="npDel">Delete</button>
      </div>
    </div>
    <div class="grid-3">
      <div class="form-row"><label>NPC ID</label><input type="number" id="nId" value="${npc.id ?? ''}"></div>
      <div class="form-row"><label>Name (EN)</label><input id="nName" value="${esc(langVal(npc.name, 'en'))}"></div>
      <div class="form-row"><label>Title (EN)</label><input id="nTitle" value="${esc(langVal(npc.title, 'en'))}"></div>
    </div>
    <div class="form-row">
      <label>NPC Functions</label>
      <div style="display:flex; gap:16px; padding:6px 0">
        ${['talk', 'shop', 'quest_board', 'commission'].map(f => `
          <label style="display:flex; align-items:center; gap:6px; cursor:pointer">
            <input type="checkbox" data-nfunc="${f}" ${funcs.has(f) ? 'checked' : ''}> ${f}
          </label>`).join('')}
      </div>
    </div>
    <div class="grid-2">
      <div class="form-row"><label>Talk Dialogue IDs (comma-separated)</label><input id="nTalk" value="${esc((npc.talk || []).join(', '))}"></div>
      <div class="form-row"><label>Shop IDs (comma-separated)</label>
        <div class="input-pick">
          <input id="nShops" value="${esc((npc.shops || []).join(', '))}">
          <button class="btn secondary sm" id="pickShop">Pick Shop</button>
        </div>
      </div>
    </div>`;
  $('npSave').onclick = saveCurrent;
  $('npDel').onclick = () => deleteSelectedFile(cat);
  $('nId').oninput = e => { npc.id = Number(e.target.value); setDirty(true); };
  $('nName').oninput = e => setLangVal(npc, 'name', 'en', e.target.value);
  $('nTitle').oninput = e => setLangVal(npc, 'title', 'en', e.target.value);
  d.querySelectorAll('[data-nfunc]').forEach(el => {
    el.onchange = () => {
      const f = el.dataset.nfunc;
      if (el.checked) funcs.add(f); else funcs.delete(f);
      npc.functions = Array.from(funcs); setDirty(true);
    };
  });
  $('nTalk').oninput = e => { npc.talk = e.target.value.split(',').map(x => Number(x.trim())).filter(Boolean); setDirty(true); };
  $('nShops').oninput = e => { npc.shops = e.target.value.split(',').map(x => Number(x.trim())).filter(Boolean); setDirty(true); };
  $('pickShop').onclick = () => openCatalog('shops', 'Pick Official Shop ID', (id) => {
    (npc.shops ||= []).push(id); setDirty(true); render();
  });
}

/* ---- 6. Interactive 2D Area Map Editor ---- */
function renderAreas(m) {
  const cat = 'areas', fn = state.selectedFile[cat], area = fn ? state.pack.files[cat][fn] : null;
  m.innerHTML = `<div class="split">
    ${renderFileList(cat, 'Area Files')}
    <div class="split-detail" id="detailPane" style="display:flex; flex-direction:column;"></div>
  </div>`;
  bindFileList(cat, () => {
    const nfn = `area_${Date.now().toString().slice(-4)}.json`;
    state.pack.files[cat][nfn] = {
      id: nfn.replace('.json', ''), map: 1, name: { en: 'New Area' },
      npcs: [], spawns: [], chests: [], triggers: [], entry: { x: 2500, y: 0, z: 1000 }
    };
    state.selectedFile[cat] = nfn; updateBadges(); setDirty(true); render();
  });
  const d = $('detailPane');
  if (!area) { d.innerHTML = '<div class="muted">Select or create an Area file.</div>'; return; }
  area.npcs ||= []; area.spawns ||= []; area.chests ||= []; area.triggers ||= [];
  area.entry ||= { x: 2500, y: 0, z: 1000 };

  d.innerHTML = `
    <div class="card-head">
      <div style="display:flex; align-items:center; gap:10px; flex-wrap:wrap">
        <h2 style="margin:0">${esc(langVal(area.name, 'en') || area.id)}</h2>
        <select id="arMap" style="padding:4px 8px">
          ${SCENES.map(([sid, sname]) => `<option value="${sid}" ${Number(area.map) === sid ? 'selected' : ''}>${esc(sname)}</option>`).join('')}
        </select>
        <input id="arName" value="${esc(langVal(area.name, 'en'))}" placeholder="Area Name" style="width:160px; padding:5px 8px">
      </div>
      <div>
        <button class="btn primary sm" id="arSave">Save Area</button>
        <button class="btn danger sm" id="arDel">Delete</button>
      </div>
    </div>
    <div class="map-wrap">
      <div class="map-stage">
        <div class="map-toolbar">
          <span>Tool:</span>
          ${[['select', '👆 Select/Drag'], ['npc', '🔵 +NPC'], ['spawn', '🔴 +Monster'], ['chest', '🟡 +Chest'], ['trigger', '🟣 +Trigger'], ['entry', '🟢 Entry']].map(([k, lbl]) =>
            `<button data-mtool="${k}" class="${state.mapTool === k ? 'active' : ''}">${lbl}</button>`).join('')}
          <span style="margin-left:auto" id="mapCoords">X: 0  Z: 0</span>
          <button id="mapFit">Center</button>
        </div>
        <canvas id="areaCanvas"></canvas>
      </div>
      <div class="map-inspector" id="mapInspector"></div>
    </div>`;

  $('arSave').onclick = saveCurrent;
  $('arDel').onclick = () => deleteSelectedFile(cat);
  $('arMap').onchange = e => { area.map = Number(e.target.value); setDirty(true); };
  $('arName').oninput = e => setLangVal(area, 'name', 'en', e.target.value);
  d.querySelectorAll('[data-mtool]').forEach(el => {
    el.onclick = () => { state.mapTool = el.dataset.mtool; render(); };
  });
  $('mapFit').onclick = () => {
    state.mapCam = { cx: area.entry.x || 2500, cz: area.entry.z || 1000, zoom: 0.55 };
    drawAreaCanvas(area);
  };
  setupAreaCanvas(area);
  renderMapInspector(area);
}

function worldToScreen(x, z, cw, ch) {
  const { cx, cz, zoom } = state.mapCam;
  return [cw / 2 + (x - cx) * zoom, ch / 2 - (z - cz) * zoom];
}
function screenToWorld(sx, sy, cw, ch) {
  const { cx, cz, zoom } = state.mapCam;
  return [Math.round(cx + (sx - cw / 2) / zoom), Math.round(cz - (sy - ch / 2) / zoom)];
}

function drawAreaCanvas(area) {
  const canvas = $('areaCanvas');
  if (!canvas) return;
  const cw = canvas.width = canvas.clientWidth;
  const ch = canvas.height = canvas.clientHeight;
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = '#141923'; ctx.fillRect(0, 0, cw, ch);

  // Grid
  const step = state.mapCam.zoom > 0.35 ? 100 : 250;
  const [wx0, wz1] = screenToWorld(0, 0, cw, ch);
  const [wx1, wz0] = screenToWorld(cw, ch, cw, ch);
  ctx.strokeStyle = '#1f2736'; ctx.lineWidth = 1;
  for (let gx = Math.floor(wx0 / step) * step; gx <= wx1; gx += step) {
    const [sx] = worldToScreen(gx, 0, cw, ch);
    ctx.beginPath(); ctx.moveTo(sx, 0); ctx.lineTo(sx, ch); ctx.stroke();
  }
  for (let gz = Math.floor(wz0 / step) * step; gz <= wz1; gz += step) {
    const [, sy] = worldToScreen(0, gz, cw, ch);
    ctx.beginPath(); ctx.moveTo(0, sy); ctx.lineTo(cw, sy); ctx.stroke();
  }

  const drawPin = (kind, idx, x, z, color, label, rad = 0) => {
    const [sx, sy] = worldToScreen(x, z, cw, ch);
    const sel = state.mapSel && state.mapSel.kind === kind && state.mapSel.index === idx;
    if (rad > 0) {
      ctx.beginPath(); ctx.arc(sx, sy, rad * state.mapCam.zoom, 0, Math.PI * 2);
      ctx.fillStyle = 'rgba(141, 90, 224, 0.16)'; ctx.fill();
      ctx.strokeStyle = color; ctx.lineWidth = sel ? 2 : 1; ctx.stroke();
    }
    ctx.beginPath(); ctx.arc(sx, sy, sel ? 10 : 7, 0, Math.PI * 2);
    ctx.fillStyle = color; ctx.fill();
    if (sel) { ctx.strokeStyle = '#fff'; ctx.lineWidth = 2.5; ctx.stroke(); }
    ctx.fillStyle = '#e5edf9'; ctx.font = '11px Segoe UI'; ctx.fillText(label, sx + 10, sy + 4);
  };

  area.triggers.forEach((t, i) => drawPin('trigger', i, t.pos.x, t.pos.z, '#9b6dff', `Trigger ${t.id}`, t.radius || 200));
  area.chests.forEach((c, i) => drawPin('chest', i, c.pos.x, c.pos.z, '#f0b929', `Chest #${i + 1}`));
  area.spawns.forEach((s, i) => drawPin('spawn', i, s.pos.x, s.pos.z, '#f05462', `Monster ${s.monster} (x${s.count || 1})`));
  area.npcs.forEach((n, i) => drawPin('npc', i, n.pos.x, n.pos.z, '#13c5d6', `NPC ${n.npc}`));
  drawPin('entry', 0, area.entry.x, area.entry.z, '#32d483', 'Entry');
}

function setupAreaCanvas(area) {
  const canvas = $('areaCanvas');
  if (!canvas) return;
  let dragging = null, panning = false, lastX = 0, lastY = 0;

  const findHit = (sx, sy) => {
    const cw = canvas.width, ch = canvas.height;
    const lists = [
      ['entry', [area.entry]], ['npc', area.npcs], ['spawn', area.spawns],
      ['chest', area.chests], ['trigger', area.triggers]
    ];
    for (const [kind, arr] of lists) {
      for (let i = 0; i < arr.length; i++) {
        const p = kind === 'entry' ? arr[i] : arr[i].pos;
        const [px, py] = worldToScreen(p.x, p.z, cw, ch);
        if (Math.hypot(px - sx, py - sy) < 13) return { kind, index: i };
      }
    }
    return null;
  };

  canvas.onwheel = (e) => {
    e.preventDefault();
    state.mapCam.zoom = Math.max(0.08, Math.min(3, state.mapCam.zoom * (e.deltaY < 0 ? 1.15 : 0.87)));
    drawAreaCanvas(area);
  };
  canvas.onmousedown = (e) => {
    const r = canvas.getBoundingClientRect();
    const sx = e.clientX - r.left, sy = e.clientY - r.top;
    const [wx, wz] = screenToWorld(sx, sy, canvas.width, canvas.height);
    if (e.button === 1 || e.button === 2 || e.shiftKey) { panning = true; lastX = e.clientX; lastY = e.clientY; return; }
    if (state.mapTool === 'select') {
      const h = findHit(sx, sy);
      state.mapSel = h;
      if (h) dragging = h; else { panning = true; lastX = e.clientX; lastY = e.clientY; }
      drawAreaCanvas(area); renderMapInspector(area); return;
    }
    if (state.mapTool === 'npc') { area.npcs.push({ npc: 90001, pos: { x: wx, y: 0, z: wz }, rot: 180 }); state.mapSel = { kind: 'npc', index: area.npcs.length - 1 }; }
    else if (state.mapTool === 'spawn') { area.spawns.push({ monster: 1001, pos: { x: wx, y: 0, z: wz }, count: 3, respawn_sec: 60 }); state.mapSel = { kind: 'spawn', index: area.spawns.length - 1 }; }
    else if (state.mapTool === 'chest') { area.chests.push({ box: 0, pos: { x: wx, y: 0, z: wz }, reward: 0 }); state.mapSel = { kind: 'chest', index: area.chests.length - 1 }; }
    else if (state.mapTool === 'trigger') { area.triggers.push({ id: `trig_${area.triggers.length + 1}`, pos: { x: wx, y: 0, z: wz }, radius: 250, on_enter: { quest_step: 900012 } }); state.mapSel = { kind: 'trigger', index: area.triggers.length - 1 }; }
    else if (state.mapTool === 'entry') { area.entry = { x: wx, y: 0, z: wz }; state.mapSel = { kind: 'entry', index: 0 }; }
    setDirty(true); drawAreaCanvas(area); renderMapInspector(area);
  };
  canvas.onmousemove = (e) => {
    const r = canvas.getBoundingClientRect();
    const sx = e.clientX - r.left, sy = e.clientY - r.top;
    const [wx, wz] = screenToWorld(sx, sy, canvas.width, canvas.height);
    const mc = $('mapCoords'); if (mc) mc.textContent = `X: ${wx}  Z: ${wz}`;
    if (panning) {
      state.mapCam.cx -= (e.clientX - lastX) / state.mapCam.zoom;
      state.mapCam.cz += (e.clientY - lastY) / state.mapCam.zoom;
      lastX = e.clientX; lastY = e.clientY; drawAreaCanvas(area);
    } else if (dragging) {
      const obj = dragging.kind === 'entry' ? area.entry :
        (dragging.kind === 'npc' ? area.npcs : dragging.kind === 'spawn' ? area.spawns : dragging.kind === 'chest' ? area.chests : area.triggers)[dragging.index].pos;
      obj.x = wx; obj.z = wz; setDirty(true); drawAreaCanvas(area); renderMapInspector(area);
    }
  };
  window.onmouseup = () => { dragging = null; panning = false; };
  canvas.oncontextmenu = e => e.preventDefault();
  setTimeout(() => drawAreaCanvas(area), 0);
}

function renderMapInspector(area) {
  const box = $('mapInspector');
  if (!box) return;
  const s = state.mapSel;
  if (!s) {
    box.innerHTML = `<h3>Area Summary</h3>
      <div class="muted" style="line-height:1.8">
        <div>🔵 NPCs: <b>${area.npcs.length}</b></div>
        <div>🔴 Monster Spawns: <b>${area.spawns.length}</b></div>
        <div>🟡 Chests: <b>${area.chests.length}</b></div>
        <div>🟣 Triggers: <b>${area.triggers.length}</b></div>
        <hr style="border:none;border-top:1px solid var(--line);margin:10px 0">
        Click any pin to inspect or drag it.<br>Scroll to zoom, right-drag to pan.
      </div>`;
    return;
  }
  const arr = s.kind === 'npc' ? area.npcs : s.kind === 'spawn' ? area.spawns : s.kind === 'chest' ? area.chests : s.kind === 'trigger' ? area.triggers : null;
  const item = arr ? arr[s.index] : area.entry;
  const pos = arr ? item.pos : item;
  box.innerHTML = `
    <div class="card-head">
      <h3 style="text-transform:capitalize">${s.kind} #${s.index + 1}</h3>
      <div>
        <button class="btn secondary sm" id="miTp3d" title="Fly 3D Builder Client camera to this exact spot">📍 3D Cam</button>
        ${arr ? '<button class="btn danger sm" id="miDel">Delete</button>' : ''}
      </div>
    </div>
    <div class="grid-3">
      <div class="form-row"><label>X</label><input type="number" id="miX" value="${pos.x}"></div>
      <div class="form-row"><label>Y</label><input type="number" id="miY" value="${pos.y}"></div>
      <div class="form-row"><label>Z</label><input type="number" id="miZ" value="${pos.z}"></div>
    </div>
    ${s.kind === 'npc' ? `
      <div class="form-row"><label>NPC ID</label>
        <div class="input-pick"><input type="number" id="miNpc" value="${item.npc}"><button class="btn secondary sm" id="miPickNpc">Pick</button></div>
      </div>
      <div class="form-row"><label>Rotation (deg)</label><input type="number" id="miRot" value="${item.rot ?? 0}"></div>` : ''}
    ${s.kind === 'spawn' ? `
      <div class="form-row"><label>Monster ID</label>
        <div class="input-pick"><input type="number" id="miMon" value="${item.monster}"><button class="btn secondary sm" id="miPickMon">Pick</button></div>
      </div>
      <div class="grid-2">
        <div class="form-row"><label>Count</label><input type="number" id="miCnt" value="${item.count ?? 1}"></div>
        <div class="form-row"><label>Respawn (s)</label><input type="number" id="miRsp" value="${item.respawn_sec ?? 60}"></div>
      </div>` : ''}
    ${s.kind === 'chest' ? `
      <div class="grid-2">
        <div class="form-row"><label>Box ID</label><input type="number" id="miBox" value="${item.box ?? 0}"></div>
        <div class="form-row"><label>Reward Pool</label><input type="number" id="miRew" value="${item.reward ?? 0}"></div>
      </div>` : ''}
    ${s.kind === 'trigger' ? `
      <div class="form-row"><label>Trigger ID</label><input id="miTid" value="${esc(item.id || '')}"></div>
      <div class="grid-2">
        <div class="form-row"><label>Radius</label><input type="number" id="miRad" value="${item.radius ?? 250}"></div>
        <div class="form-row"><label>Quest Step ID</label><input type="number" id="miQstep" value="${item.on_enter?.quest_step ?? ''}"></div>
      </div>` : ''}`;

  const bind = (id, fn) => { const el = $(id); if (el) el.oninput = () => { fn(el.value); setDirty(true); drawAreaCanvas(area); }; };
  bind('miX', v => pos.x = Number(v)); bind('miY', v => pos.y = Number(v)); bind('miZ', v => pos.z = Number(v));
  bind('miNpc', v => item.npc = Number(v)); bind('miRot', v => item.rot = Number(v));
  bind('miMon', v => item.monster = Number(v)); bind('miCnt', v => item.count = Number(v)); bind('miRsp', v => item.respawn_sec = Number(v));
  bind('miBox', v => item.box = Number(v)); bind('miRew', v => item.reward = Number(v));
  bind('miTid', v => item.id = v); bind('miRad', v => item.radius = Number(v));
  bind('miQstep', v => { (item.on_enter ||= {}).quest_step = Number(v); });
  if ($('miTp3d')) $('miTp3d').onclick = async () => {
    await api('/api/live/teleport', { method: 'POST', body: { pos } });
    toast(`Queued 3D camera jump -> (${pos.x}, ${pos.y}, ${pos.z})`);
  };
  if ($('miDel')) $('miDel').onclick = () => { arr.splice(s.index, 1); state.mapSel = null; setDirty(true); drawAreaCanvas(area); renderMapInspector(area); };
  if ($('miPickNpc')) $('miPickNpc').onclick = () => openCatalog('npcs', 'Pick NPC', id => { item.npc = id; setDirty(true); drawAreaCanvas(area); renderMapInspector(area); });
  if ($('miPickMon')) $('miPickMon').onclick = () => openCatalog('monsters', 'Pick Monster', id => { item.monster = id; setDirty(true); drawAreaCanvas(area); renderMapInspector(area); });
}

/* ---- 6b. Dungeons & Battle Stages ---- */
function renderDungeons(m) {
  const cat = 'tables', fn = 'dungeon.json';
  const tbl = state.pack.files[cat][fn] || { Dungeon: [] };
  const rows = tbl.Dungeon || (tbl.Dungeon = []);
  m.innerHTML = `
    <div class="card">
      <div class="card-head">
        <h2>Custom Dungeons &amp; Battle Stages (tables/dungeon.json)</h2>
        <div>
          <button class="btn secondary sm" id="btnAddDg">+ New Stage</button>
          <button class="btn primary sm" id="btnSaveDg">Save</button>
        </div>
      </div>
      <div class="muted" style="margin-bottom:12px">Author new Sequences, Aberrant Fields, or Scene 6 (Cake Night) stages. Use IDs <code>900000+</code> (or enable <code>override</code> to edit an official stage).</div>
      ${rows.map((r, i) => `
        <div class="subcard">
          <div class="subcard-head">
            <span class="tag">Stage #${i + 1} — ID ${r.ID}</span>
            <button class="btn danger sm" data-rm-dg="${i}">Remove</button>
          </div>
          <div class="grid-4">
            <div class="form-row"><label>Dungeon ID</label><input type="number" data-dg="${i}" data-k="ID" value="${r.ID ?? ''}"></div>
            <div class="form-row"><label>Scene ID (e.g. 4 or 6)</label><input type="number" data-dg="${i}" data-k="SceneID" value="${r.SceneID ?? 6}"></div>
            <div class="form-row"><label>Time Limit (s)</label><input type="number" data-dg="${i}" data-k="TimeLimit" value="${r.TimeLimit ?? 600}"></div>
            <div class="form-row"><label>Reward Pool ID</label><input type="number" data-dg="${i}" data-k="RewardID" value="${r.RewardID ?? 0}"></div>
          </div>
        </div>`).join('') || '<div class="muted">No custom stages in this pack yet. Click <b>+ New Stage</b>.</div>'}
    </div>`;
  $('btnAddDg').onclick = () => {
    state.pack.files[cat][fn] = tbl;
    rows.push({ ID: 900101 + rows.length, SceneID: 6, TimeLimit: 600, RewardID: 0 });
    setDirty(true); render();
  };
  $('btnSaveDg').onclick = async () => {
    await api(`/api/pack/${encodeURIComponent(state.pack.folder)}/save`, { method: 'POST', body: { category: cat, filename: fn, data: tbl } });
    setDirty(false); toast('Saved tables/dungeon.json');
  };
  m.querySelectorAll('[data-dg]').forEach(el => { el.oninput = () => { rows[Number(el.dataset.dg)][el.dataset.k] = Number(el.value); setDirty(true); }; });
  m.querySelectorAll('[data-rm-dg]').forEach(el => { el.onclick = () => { rows.splice(Number(el.dataset.rmDg), 1); setDirty(true); render(); }; });
}

/* ---- 6c. Systems & Table Fixer ("Fix Current Builds") ---- */
function renderSystems(m) {
  const cat = 'systems', fn = state.selectedFile[cat], obj = fn ? state.pack.files[cat][fn] : null;
  m.innerHTML = `<div class="split">
    ${renderFileList(cat, 'System Rules (systems/*.json)')}
    <div class="split-detail" id="detailPane"></div>
  </div>`;
  bindFileList(cat, () => {
    const n = prompt('System rule filename (e.g. world.json, shops.json, coop.json, atlas.json):', 'world.json');
    if (!n) return;
    const nfn = n.endsWith('.json') ? n : n + '.json';
    state.pack.files[cat][nfn] = state.pack.files[cat][nfn] || {};
    state.selectedFile[cat] = nfn; updateBadges(); setDirty(true); render();
  });
  const d = $('detailPane');
  if (!obj) { d.innerHTML = '<div class="muted">Select or create a system rule JSON file to inspect or override server rules.</div>'; return; }
  d.innerHTML = `
    <div class="card-head">
      <h2>systems/${esc(fn)} ${state.pack.readonly ? '<span class="tag warn">Read-only</span>' : ''}</h2>
      ${state.pack.readonly ? '' : '<button class="btn primary sm" id="sysSave">Save JSON</button>'}
    </div>
    <textarea id="sysJson" style="width:100%; height:calc(100vh - 220px); font-family:Consolas,monospace; font-size:12.5px" ${state.pack.readonly ? 'readonly' : ''}>${esc(JSON.stringify(obj, null, 2))}</textarea>`;
  if ($('sysSave')) $('sysSave').onclick = async () => {
    try {
      const parsed = JSON.parse($('sysJson').value);
      state.pack.files[cat][fn] = parsed;
      await api(`/api/pack/${encodeURIComponent(state.pack.folder)}/save`, { method: 'POST', body: { category: cat, filename: fn, data: parsed } });
      setDirty(false); toast(`Saved systems/${fn}`);
    } catch (e) { toast('Invalid JSON: ' + e.message, 'err'); }
  };
}

/* ---- 7. Validator & Client Patch Builder ---- */
function renderPatch(m) {
  const v = state.lastVal, p = state.lastPatch;
  m.innerHTML = `
    <div class="card">
      <div class="card-head">
        <h2>1. Pack Validator (server/game/packs.py)</h2>
        <button class="btn primary" id="runVal">Validate All Packs</button>
      </div>
      <div class="muted" style="margin-bottom:10px">Runs Rozefield's exact pack loader and cross-checks Quest IDs, Dialogue jump targets, NPC references, and Area placements.</div>
      ${v ? `
        <div style="margin-bottom:10px">
          <span class="tag ${v.ok ? 'ok' : 'err'}">${v.ok ? '✓ Validation Passed' : '✕ Problems Found'}</span>
          <span class="tag">${v.packs.length} pack(s)</span>
          <span class="tag">${Object.keys(v.tables).length} table sheet(s)</span>
        </div>
        <div class="log-box">${esc([
          ...v.packs.map(x => `[pack] ${x.pack} v${x.version} -> ${x.rows} table rows`),
          ...(v.problems.length ? ['', '=== PROBLEMS ===', ...v.problems] : []),
          ...(v.warnings.length ? ['', '=== WARNINGS ===', ...v.warnings] : ['\nNo warnings.']),
        ].join('\n'))}</div>` : ''}
    </div>
    <div class="card">
      <div class="card-head">
        <h2>2. Client Bundle Patch Builder (pbstaticconfigure.bundle)</h2>
        <div style="display:flex; gap:8px; align-items:center">
          <input id="patchVer" placeholder="Optional version tag (auto timestamp)" style="width:240px">
          <button class="btn primary" id="runPatch">Build Client Patch</button>
        </div>
      </div>
      <div class="muted" style="margin-bottom:10px">Compiles all enabled packs' tables &amp; strings into <code>H:\\Backup\\Server\\patch\\pbstaticconfigure.bundle</code> and regenerates the YooAsset manifest (auto-creates a <code>.pre_builder.bak</code> safety backup).</div>
      ${p ? `
        <div style="margin-bottom:10px">
          <span class="tag ${p.ok ? 'ok' : 'err'}">${p.ok ? '✓ Patch Built' : '✕ Build Failed'}</span>
          ${p.version ? `<span class="tag">Version: ${esc(p.version)}</span>` : ''}
        </div>
        <div class="log-box">${esc((p.logs || []).join('\n'))}</div>` : ''}
    </div>`;

  $('runVal').onclick = async () => {
    try {
      state.lastVal = await api(`/api/pack/${encodeURIComponent(state.pack.folder)}/validate`, { method: 'POST' });
      render(); toast(state.lastVal.ok ? 'Validation passed!' : 'Validation found issues', state.lastVal.ok ? 'ok' : 'err');
    } catch (e) { toast(e.message, 'err'); }
  };
  $('runPatch').onclick = async () => {
    $('runPatch').disabled = true; $('runPatch').textContent = 'Building...';
    try {
      state.lastPatch = await api('/api/patch/build', { method: 'POST', body: { version: $('patchVer').value } });
      render(); toast(state.lastPatch.ok ? 'Client patch built!' : 'Patch build failed', state.lastPatch.ok ? 'ok' : 'err');
    } catch (e) { toast(e.message, 'err'); render(); }
  };
}

/* ---- Wiring ---- */
document.querySelectorAll('.nav-item').forEach(el => {
  el.onclick = () => {
    document.querySelectorAll('.nav-item').forEach(x => x.classList.remove('active'));
    el.classList.add('active');
    state.tab = el.dataset.tab;
    render();
  };
});
$('packSelect').onchange = e => loadPack(e.target.value);
$('btnSaveAll').onclick = saveCurrent;
$('btnValidate').onclick = async () => {
  state.tab = 'patch';
  document.querySelectorAll('.nav-item').forEach(x => x.classList.toggle('active', x.dataset.tab === 'patch'));
  state.lastVal = await api(`/api/pack/${encodeURIComponent(state.pack.folder)}/validate`, { method: 'POST' });
  render();
};
$('btnNewPack').onclick = () => $('newPackModal').classList.remove('hidden');
$('npCancel').onclick = () => $('newPackModal').classList.add('hidden');
$('npCreate').onclick = async () => {
  try {
    const pk = await api('/api/packs/create', {
      method: 'POST',
      body: { folder: $('npFolder').value, name: $('npName').value, author: $('npAuthor').value, copy_template: $('npTemplate').checked }
    });
    $('newPackModal').classList.add('hidden');
    await refreshPacks(pk.folder);
    toast(`Created pack "${pk.folder}"`);
  } catch (e) { toast(e.message, 'err'); }
};
$('catClose').onclick = () => $('catalogModal').classList.add('hidden');
$('catQuery').oninput = () => runCatalogSearch();
window.addEventListener('keydown', (e) => {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') { e.preventDefault(); saveCurrent(); }
});

$('btnLaunch3D').onclick = async () => {
  try {
    const r = await api('/api/live/launch', { method: 'POST' });
    if (r.ok) toast('Launching 3D Builder Client (press F10 in-game for Builder HUD, F6 for Free-Cam)');
    else toast(r.error || 'Launch failed', 'err');
  } catch (e) { toast(e.message, 'err'); }
};

let _lastEvCount = 0;
async function pollLive3D() {
  try {
    const st = await api('/api/live/status');
    const el = $('live3dStatus');
    if (st.connected) {
      el.textContent = `🟢 3D Connected · ${st.scene_name || 'Scene ' + st.scene_id} (${st.pos.x}, ${st.pos.y}, ${st.pos.z})`;
      el.className = 'status-pill';
    } else {
      el.textContent = '⚪ 3D Client Offline';
      el.className = 'status-pill dirty';
    }
    if (st.recent_events && st.recent_events.length && st.recent_events.length !== _lastEvCount) {
      _lastEvCount = st.recent_events.length;
      const ev = st.recent_events[0];
      toast(`3D Placed ${ev.kind} #${ev.target_id} -> ${ev.pack}/areas/${ev.area}`);
      if (state.pack && state.pack.folder === ev.pack) await loadPack(ev.pack);
    }
  } catch (_) {}
}
setInterval(pollLive3D, 2000);
pollLive3D();

refreshPacks();
