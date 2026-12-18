/* Cric360 website core: guest API, router, shell and shared widgets. No login; the server
   serves /api/public/guest/... as the app's built-in Guest. */
'use strict';
const C = {};
const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => [...el.querySelectorAll(s)];
const esc = v => v == null ? '' : String(v).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const n0 = v => (v == null || v === '' || Number.isNaN(+v)) ? '0' : (+v).toLocaleString('en-US');
const n1 = (v, d = 1) => (v == null || !isFinite(+v)) ? '–' : (+v).toFixed(d);
const pct = (a, b) => b > 0 ? (a * 100 / b) : 0;
const initials = s => (s || '?').trim().split(/\s+/).slice(0, 2).map(w => w[0]).join('').toUpperCase();
const debounce = (f, ms = 300) => { let t; return (...a) => { clearTimeout(t); t = setTimeout(() => f(...a), ms); }; };
const fmtDate = d => { if (!d) return ''; const x = new Date(d); return isNaN(x) ? '' : x.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }); };
const fmtDay = d => { if (!d) return ''; const x = new Date(d); return isNaN(x) ? '' : x.toLocaleDateString('en-GB', { weekday: 'short', day: '2-digit', month: 'short' }); };
const oversText = balls => `${Math.floor((balls || 0) / 6)}.${(balls || 0) % 6}`;

/* ── API ── */
const API = '/api/public/guest';
let viewCtl = new AbortController();
async function get(path, params, opt = {}) {
  const qs = new URLSearchParams();
  for (const [k, v] of Object.entries(params || {})) {
    if (v == null || v === '' || v === false) continue;
    if (Array.isArray(v)) v.forEach(x => qs.append(k, x)); else qs.append(k, v);
  }
  const url = `${API}/${opt.global ? '' : C.lid + '/'}${path}${qs.toString() ? '?' + qs : ''}`;
  const r = await fetch(url, { signal: opt.signal || viewCtl.signal, headers: { Accept: 'application/json' } });
  if (r.status === 404 && opt.allow404) return null;
  if (!r.ok) {
    let msg = `Could not load (${r.status}).`;
    try { const t = await r.text(); if (t && t.length < 300) msg = t.replace(/^"|"$/g, ''); } catch { }
    throw new Error(msg);
  }
  return r.json();
}
const img = {
  player: id => `${API}/${C.lid}/players/${id}/image`,
  team: id => `${API}/${C.lid}/teams/${id}/image`,
  league: id => `${API}/leagues/${id}/logo`
};

/* league-level caches (cleared when the league changes) */
const cache = {};
function cached(key, f) { return cache[key] ??= f().catch(e => { delete cache[key]; throw e; }); }
const photoIds = () => cached('photos', async () => new Set(await get('players/photos').catch(() => [])));
const teamPhotoIds = () => cached('tphotos', async () => new Set(await get('teams/photos').catch(() => [])));
const formats = () => cached('formats', () => get('formats').then(r => (r || []).filter(f => !f.isDeleted)));
const filterOptions = () => cached('fopts', () => get('stats/filter-options'));
const venues = () => cached('venues', () => get('venues').then(r => (r || []).filter(v => !v.isDeleted)).catch(() => []));
const allPlayers = () => cached('players', async () => {
  const out = []; for (let s = 0; ; s += 100) { const p = await get('players/page', { skip: s, take: 100, status: 'all' }); out.push(...p.items); if (out.length >= p.totalCount || !p.items.length) break; }
  return out;
});
const allTeams = () => cached('teams', async () => {
  const out = []; for (let s = 0; ; s += 100) { const p = await get('teams/page', { skip: s, take: 100, status: 'all' }); out.push(...p.items); if (out.length >= p.totalCount || !p.items.length) break; }
  return out;
});

/* avatars: photo when the league has one, initials otherwise */
let PH = new Set(), TPH = new Set();
function av(id, name, cls = '') {
  return id && PH.has(id)
    ? `<img class="av ${cls}" loading="lazy" src="${img.player(id)}" alt="" data-ini="${esc(initials(name))}">`
    : `<div class="av ini ${cls}">${esc(initials(name))}</div>`;
}
function tlogo(id, name) {
  return id && TPH.has(id)
    ? `<img class="tlogo" loading="lazy" src="${img.team(id)}" alt="" data-ini="${esc(initials(name))}">`
    : `<div class="tlogo ini" style="border-radius:12px">${esc(initials(name))}</div>`;
}

/* ── icons (stroke) ── */
const I = {
  matches: '<path d="M4 7h16M4 12h16M4 17h10"/>',
  nets: '<path d="M4 4h16v16H4z"/><path d="M4 9h16M4 14h16M9 4v16M14 4v16"/>',
  tournaments: '<path d="M8 21h8M12 17v4M7 4h10v5a5 5 0 0 1-10 0V4zM17 5h3v2a3 3 0 0 1-3 3M7 5H4v2a3 3 0 0 0 3 3"/>',
  series: '<path d="M4 6h7v5H4zM13 6h7v5h-7zM4 13h7v5H4zM13 13h7v5h-7z"/>',
  auctions: '<path d="M14 4l6 6-3 3-6-6zM11 7l-7 7 3 3 7-7M3 21h10"/>',
  players: '<circle cx="12" cy="8" r="4"/><path d="M4 21c0-4.4 3.6-8 8-8s8 3.6 8 8"/>',
  teams: '<path d="M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z"/>',
  stats: '<path d="M4 20V10M10 20V4M16 20v-7M22 20H2"/>',
  rankings: '<path d="M6 20v-6M12 20V8M18 20v-9"/><path d="M12 3l1.2 2.4 2.6.4-1.9 1.8.5 2.6L12 9l-2.4 1.2.5-2.6L8.2 5.8l2.6-.4z"/>',
  halloffame: '<path d="M12 3l2.6 5.3 5.9.9-4.3 4.1 1 5.8L12 16.4 6.8 19.1l1-5.8L3.5 9.2l5.9-.9z"/>',
  strength: '<path d="M3 12h3l3-7 4 14 3-7h5"/>',
  home: '<path d="M3 11l9-7 9 7v9a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z"/>',
  menu: '<path d="M4 7h16M4 12h16M4 17h16"/>',
  search: '<circle cx="11" cy="11" r="7"/><path d="M20 20l-3.5-3.5"/>',
  filter: '<path d="M4 5h16l-6 8v5l-4 2v-7z"/>',
  more: '<circle cx="5" cy="12" r="1.6"/><circle cx="12" cy="12" r="1.6"/><circle cx="19" cy="12" r="1.6"/>',
  cols: '<path d="M4 4h16v16H4zM10 4v16M15 4v16"/>'
};
const icon = (k, w = 19) => `<svg viewBox="0 0 24 24" width="${w}" height="${w}" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${I[k] || ''}</svg>`;

/* ── shell ── */
const NAV = [
  ['PLAY', [['matches', 'Matches'], ['nets', 'Nets Practice'], ['tournaments', 'Tournaments'], ['series', 'Series'], ['auctions', 'Auction/Drafting']]],
  ['SQUAD', [['players', 'Players'], ['teams', 'Teams']]],
  ['INSIGHTS', [['stats', 'Statistics'], ['rankings', 'Rankings'], ['halloffame', 'Hall of Fame'], ['strength', 'Strength Meter']]]
];
const TABS = [['matches', 'Matches'], ['players', 'Players'], ['stats', 'Stats'], ['rankings', 'Rankings']];
function shell() {
  document.body.innerHTML = `
  <div class="app" id="app">
    <aside class="side">
      <div class="brand" data-go="#/"><img src="/web/logo.webp" alt=""><div><b>Cric360</b><span>Live · Score · Stats</span></div></div>
      <div id="lgbox"></div>
      <nav class="nav" id="nav"></nav>
      <div class="foot">Viewing as guest · read only</div>
    </aside>
    <div class="scrim" id="scrim"></div>
    <main class="main">
      <header class="top"><button class="burger" id="burger" aria-label="Menu">${icon('menu', 22)}</button><div class="grow"><h1 id="title">Cric360</h1><div class="sub" id="subtitle"></div></div><div id="topx"></div></header>
      <div class="content" id="view"></div>
    </main>
    <nav class="tabbar" id="tabbar"></nav>
  </div>`;
  $('#burger').onclick = () => $('#app').classList.toggle('open');
  $('#scrim').onclick = () => $('#app').classList.remove('open');
  document.addEventListener('click', e => {
    const g = e.target.closest('[data-go]');
    if (g) { e.preventDefault(); location.hash = g.dataset.go; }
  });
}
function paintShell(section) {
  const inLeague = !!C.lid;
  $('#lgbox').innerHTML = inLeague && C.league ? `<div class="lgbox" data-go="#/"><img class="lg" src="${img.league(C.lid)}" onerror="this.style.visibility='hidden'" alt=""><div class="t"><b>${esc(C.league.name)}</b><span>Selected league</span></div><span class="sw">Switch</span></div>` : '';
  $('#nav').innerHTML = !inLeague
    ? `<h6>CRIC360</h6><a class="on" href="#/">${icon('home')}Leagues</a>`
    : `<a href="#/" class="${section === 'home' ? 'on' : ''}">${icon('home')}All leagues</a>` + NAV.map(([h, items]) => `<h6>${h}</h6>` + items.map(([k, t]) => `<a href="#/l/${C.lid}/${k}" class="${section === k ? 'on' : ''}">${icon(k)}${t}</a>`).join('')).join('');
  $('#tabbar').innerHTML = !inLeague
    ? `<a href="#/" class="on">${icon('home', 22)}Leagues</a>`
    : TABS.map(([k, t]) => `<a href="#/l/${C.lid}/${k}" class="${section === k ? 'on' : ''}">${icon(k, 22)}${t}</a>`).join('') + `<a href="#" id="tabmore">${icon('more', 22)}More</a>`;
  const m = $('#tabmore'); if (m) m.onclick = e => { e.preventDefault(); $('#app').classList.add('open'); };
}
function setTop(title, sub = '', extra = '') {
  $('#title').textContent = title; $('#subtitle').textContent = sub; $('#topx').innerHTML = extra;
  document.title = title + (C.league ? ` · ${C.league.name}` : '') + ' · Cric360';
}
const backBtn = (href, label = 'Back') => `<button class="back" data-go="${href}">← ${esc(label)}</button>`;

/* ── router ── */
const ROUTES = {};
function route(name, f) { ROUTES[name] = f; }
async function router() {
  viewCtl.abort(); viewCtl = new AbortController();
  $('#app').classList.remove('open');
  const parts = location.hash.replace(/^#\/?/, '').split('/').filter(Boolean).map(decodeURIComponent);
  const view = $('#view');
  window.scrollTo(0, 0);
  try {
    if (parts[0] !== 'l' || !parts[1]) {
      setLeague(null); paintShell('home');
      return await ROUTES.leagues(view);
    }
    await setLeague(parts[1]);
    const section = parts[2] || 'matches';
    paintShell(section);
    const f = ROUTES[section + (parts[3] ? ':id' : '')] || ROUTES[section];
    if (!f) { view.innerHTML = emptyBox('Page not found', 'Pick a section from the menu.'); return; }
    view.innerHTML = '<div class="spin"></div>';
    await f(view, parts[3], parts.slice(4));
  } catch (e) {
    if (e.name === 'AbortError') return;
    view.innerHTML = `<div class="err">${esc(e.message || 'Something went wrong.')}</div>`;
  }
}
async function setLeague(id) {
  if (id === C.lid) return;
  for (const k in cache) delete cache[k];
  C.lid = id; C.league = null; PH = new Set(); TPH = new Set();
  if (!id) return;
  C.league = await get(`leagues/${id}`, null, { global: true, signal: new AbortController().signal }).catch(() => ({ id, name: 'League' }));
  [PH, TPH] = await Promise.all([photoIds(), teamPhotoIds()]);
}

/* ── shared widgets ── */
const emptyBox = (t, s = '') => `<div class="card empty"><b>${esc(t)}</b>${esc(s)}</div>`;
const searchBox = (ph, val = '') => `<label class="search">${icon('search')}<input type="search" placeholder="${esc(ph)}" value="${esc(val)}"></label>`;
const chips = (items, on, attr = 'data-k') => `<div class="chips">${items.map(([k, t]) => `<button class="chip ${String(k) === String(on) ? 'on' : ''}" ${attr}="${esc(k)}">${esc(t)}</button>`).join('')}</div>`;
function onChips(root, f, attr = 'k') {
  $$(`[data-${attr}]`, root).forEach(b => b.onclick = () => { $$(`[data-${attr}]`, root).forEach(x => x.classList.toggle('on', x === b)); f(b.dataset[attr]); });
}

/* Paged list with "Load more": loader(skip) → {items,totalCount}; draw(items) → html */
function pager(host, { loader, draw, empty = ['Nothing here yet', ''], wrap = x => x, countEl }) {
  let skip = 0, total = 0, gen = 0, busy = false;
  host.innerHTML = '<div class="spin"></div>';
  const more = async (reset) => {
    if (busy && !reset) return; busy = true; const my = reset ? ++gen : gen;
    if (reset) { skip = 0; host.innerHTML = '<div class="spin"></div>'; }
    try {
      const page = await loader(skip);
      if (my !== gen) return;
      total = page.totalCount ?? page.items.length;
      const html = draw(page.items, skip);
      if (skip === 0) host.innerHTML = page.items.length ? wrap(html) + '<button class="more hidden">Load more</button>' : emptyBox(...empty);
      else { const list = host.querySelector('[data-list]') || host.firstElementChild; list.insertAdjacentHTML('beforeend', html); }
      skip += page.items.length;
      const b = host.querySelector('.more'); if (b) { b.classList.toggle('hidden', skip >= total); b.onclick = () => more(false); }
      if (countEl) countEl.textContent = total ? `${skip} of ${n0(total)}` : '';
    } catch (e) { if (e.name !== 'AbortError') host.innerHTML = `<div class="err">${esc(e.message)}</div>`; }
    finally { busy = false; }
  };
  more(true);
  return { reload: () => more(true) };
}

function modal(title, bodyHtml, sub = '') {
  const m = document.createElement('div'); m.className = 'modal';
  m.innerHTML = `<div class="box"><div class="mh"><div class="grow"><b class="h2">${esc(title)}</b>${sub ? `<div class="hint">${esc(sub)}</div>` : ''}</div><button class="x" aria-label="Close">×</button></div><div class="mb">${bodyHtml}</div></div>`;
  const close = () => { m.remove(); document.removeEventListener('keydown', k); };
  const k = e => { if (e.key === 'Escape') close(); };
  m.onclick = e => { if (e.target === m || e.target.closest('.x')) close(); };
  document.addEventListener('keydown', k);
  document.body.appendChild(m);
  return m;
}

/* match card (list) */
function matchCard(m, live = false) {
  const st = m.status, done = st === 2;
  const aw = m.winnerTeamId && m.winnerTeamId === m.teamAId, bw = m.winnerTeamId && m.winnerTeamId === m.teamBId;
  const sc = (r, w) => (r == null) ? '' : `${r}/${w ?? 0}`;
  return `<a class="mc ${live ? 'livec' : ''}" href="#/l/${C.lid}/matches/${m.id || m.matchId}">
    <div class="hd"><span class="ellip">${esc(m.title || 'Match')}${m.venue ? ' · ' + esc(m.venue) : ''}</span><span>${live ? '<span class="pill live">LIVE</span>' : esc(fmtDay(m.matchDateUtc))}</span></div>
    <div class="tm ${aw ? 'win' : ''}"><b class="ellip">${esc(m.teamAName)}</b><span class="sc">${sc(m.teamARuns, m.teamAWickets)}</span></div>
    <div class="tm ${bw ? 'win' : ''}"><b class="ellip">${esc(m.teamBName)}</b><span class="sc">${sc(m.teamBRuns, m.teamBWickets)}</span></div>
    <div class="res ${done ? '' : 'n'}">${esc(m.resultText || (done ? 'Completed' : live ? 'In progress' : 'Scheduled'))}${m.oversLimit ? ` <span class="hint" style="float:right">${m.oversLimit} ov</span>` : ''}</div>
  </a>`;
}

/* sortable table: cols = [{k,t,l?,f?(row)→html, sort?:key}] */
function table(cols, rows, { sortKey, asc, onSort, rowAttr, stickyFirst = true } = {}) {
  const th = cols.map((c, i) => `<th class="${c.l ? 'l' : ''} ${c.sort ? 'sort' : ''} ${c.sort && c.sort === sortKey ? 'on' : ''} ${i === 0 && stickyFirst ? 'stk' : ''}" ${c.sort ? `data-sort="${c.sort}"` : ''}>${esc(c.t)}${c.sort && c.sort === sortKey ? (asc ? ' ↑' : ' ↓') : ''}</th>`).join('');
  const body = rows.map((r, ri) => `<tr ${rowAttr ? rowAttr(r) : ''}>${cols.map((c, i) => `<td class="${c.cls || ''} ${c.l ? 'l' : ''} ${i === 0 && stickyFirst ? 'stk' : ''}">${c.f ? c.f(r, ri) : esc(r[c.k])}</td>`).join('')}</tr>`).join('');
  return `<table class="t"><thead><tr>${th}</tr></thead><tbody data-list>${body}</tbody></table>`;
}

function barChart(rows, { gold = false, fmt = n0 } = {}) {
  const max = Math.max(1, ...rows.map(r => r[1]));
  return rows.map(([k, v]) => `<div class="barrow"><span class="ellip">${esc(k)}</span><div class="track ${gold ? 'g' : ''}"><i style="width:${(v * 100 / max).toFixed(1)}%"></i></div><b style="text-align:right">${fmt(v)}</b></div>`).join('');
}

/* line chart (svg) for worm / run rate: series=[{label,color,points:[{x,y}]}] */
function lineChart(series, { h = 250, xLabel = 'Overs', yLabel = '' } = {}) {
  const W = 460, H = h, L = 38, R = 10, T = 12, B = 30;
  const pts = series.flatMap(s => s.points || []);
  if (!pts.length) return '<div class="hint">No data</div>';
  const xm = Math.max(1, ...pts.map(p => p.x ?? p.over ?? 0)), ym = Math.max(1, ...pts.map(p => p.y ?? p.runs ?? 0));
  const nice = v => { const p = Math.pow(10, Math.floor(Math.log10(v))); return Math.ceil(v / p) * p; };
  const Y = nice(ym), X = Math.ceil(xm);
  const sx = x => L + (x / X) * (W - L - R), sy = y => H - B - (y / Y) * (H - T - B);
  let g = '';
  for (let i = 0; i <= 4; i++) { const v = Y * i / 4, y = sy(v); g += `<line x1="${L}" x2="${W - R}" y1="${y}" y2="${y}" stroke="#E4E9F1"/><text x="${L - 8}" y="${y + 4}" text-anchor="end" font-size="11" fill="#7A889B">${+v.toFixed(1)}</text>`; }
  const step = Math.max(1, Math.ceil(X / 10));
  for (let x = 0; x <= X; x += step) g += `<text x="${sx(x)}" y="${H - B + 18}" text-anchor="middle" font-size="11" fill="#7A889B">${x}</text>`;
  const lines = series.map(s => { const p = (s.points || []).map(p => [sx(p.x ?? p.over ?? 0), sy(p.y ?? p.runs ?? 0)]); if (!p.length) return ''; return `<polyline points="${p.map(q => q.map(v => v.toFixed(1)).join(',')).join(' ')}" fill="none" stroke="${s.color}" stroke-width="3" stroke-linejoin="round" stroke-linecap="round"/>` + (s.marks || []).map(m => `<circle cx="${sx(m.x).toFixed(1)}" cy="${sy(m.y).toFixed(1)}" r="5" fill="#fff" stroke="${s.color}" stroke-width="2.5"/>`).join(''); }).join('');
  return `<svg class="chart" viewBox="0 0 ${W} ${H}">${g}${lines}<text x="${(W + L) / 2}" y="${H - 4}" text-anchor="middle" font-size="11" fill="#576579">${esc(xLabel)}</text></svg>`;
}

/* filter drawer: groups=[{id,label,html,read()}] */
function drawer(title, groupsHtml, onApply, onClear) {
  const d = document.createElement('div'); d.className = 'drawer';
  d.innerHTML = `<div class="pane"><div class="ph"><b class="h2">${esc(title)}</b><button class="x" aria-label="Close">×</button></div><div class="pb">${groupsHtml}</div><div class="pf"><button class="btn" data-clear>Clear</button><button class="btn pri" data-apply>Apply</button></div></div>`;
  const close = () => d.remove();
  d.onclick = e => { if (e.target === d || e.target.closest('.x')) close(); };
  $('[data-apply]', d).onclick = () => { onApply(d); close(); };
  $('[data-clear]', d).onclick = () => { onClear(); close(); };
  document.body.appendChild(d);
  return d;
}
const checkList = (name, items, sel) => `<div class="checks">${items.length ? items.map(([id, t]) => `<label><input type="checkbox" name="${name}" value="${esc(id)}" ${sel.includes(id) ? 'checked' : ''}>${esc(t)}</label>`).join('') : '<span class="hint">None</span>'}</div>`;
const readChecks = (root, name) => $$(`input[name="${name}"]:checked`, root).map(x => x.value);

/* a missing photo falls back to initials */
document.addEventListener('error', e => {
  const t = e.target; if (!(t instanceof HTMLImageElement) || !t.dataset.ini) return;
  const d = document.createElement('div'); d.className = t.className + ' ini'; d.textContent = t.dataset.ini;
  if (t.classList.contains('tlogo')) d.style.borderRadius = '12px';
  if (t.getAttribute('style')) d.setAttribute('style', t.getAttribute('style'));
  t.replaceWith(d);
}, true);
window.addEventListener('hashchange', router);
window.addEventListener('DOMContentLoaded', () => { shell(); router(); });
