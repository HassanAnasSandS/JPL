/* Cric360 website: a player's gallery and links (everyone), and "Edit profile" for the player:
   password, public details, photo, gallery, links, new password. The server checks every change
   against the pass it gave at sign-in; it is kept for this browser tab only. */
'use strict';
const mediaApi = id => `/api/public/leagues/${C.lid}/players/${id}/`;
const mediaPhoto = (id, photoId) => mediaApi(id) + 'photos/' + photoId;
const linkHost = u => { try { return new URL(u).hostname.replace(/^www\./, ''); } catch { return ''; } };
const safeLink = u => /^https?:\/\//i.test(u) ? u : '#';
const passKey = id => `c360pass:${C.lid}:${id}`;
const playerPass = {
  get(id) { try { return sessionStorage.getItem(passKey(id)); } catch { return playerPass[id]; } },
  set(id, v) { playerPass[id] = v; try { v ? sessionStorage.setItem(passKey(id), v) : sessionStorage.removeItem(passKey(id)); } catch { } }
};
async function mediaCall(id, path, { method = 'GET', json, form } = {}) {
  const headers = { Accept: 'application/json' }, pass = playerPass.get(id);
  if (pass) headers['X-Player-Pass'] = pass;
  if (json) headers['Content-Type'] = 'application/json';
  let r;
  try { r = await fetch(mediaApi(id) + path, { method, headers, body: json ? JSON.stringify(json) : form }); }
  catch { throw new Error('No connection. Please check your internet and try again.'); }
  const body = await r.json().catch(() => null);
  if (r.ok) return body;
  const e = new Error(body?.message || (r.status === 413 ? 'This photo is too large.' : 'Something went wrong. Please try again.'));
  e.status = r.status;
  throw e;
}

/* ── public Gallery tab ── */
const linkRow = (l, extra = '') => `<div class="lkrow"><a class="lk" href="${esc(safeLink(l.url))}" target="_blank" rel="noopener noreferrer nofollow ugc"><span class="lki">${icon('link', 18)}</span><span class="grow"><b class="ellip">${esc(l.title)}</b><small class="ellip">${esc(linkHost(l.url))}</small></span></a>${extra}</div>`;
async function playerGallery(host, id, isLive) {
  host.innerHTML = '<div class="spin"></div>';
  const m = await mediaCall(id, 'media');
  if (!isLive()) return;
  if (!m.photos.length && !m.links.length) { host.innerHTML = emptyBox('No photos or links yet', 'The player can add them with “Edit profile”.'); return; }
  host.innerHTML = (m.photos.length ? `<h3 class="gh">Photos <span class="hint">${m.photos.length}</span></h3><div class="gal">${m.photos.map((p, i) => `<button type="button" class="gp" data-i="${i}" aria-label="${esc(p.caption || 'Open photo ' + (i + 1))}"><img loading="lazy" src="${mediaPhoto(id, p.id)}" alt="">${p.caption ? `<span class="ellip">${esc(p.caption)}</span>` : ''}</button>`).join('')}</div>` : '')
    + (m.links.length ? `<h3 class="gh">Links <span class="hint">${m.links.length}</span></h3><div class="lks">${m.links.map(l => linkRow(l)).join('')}</div>` : '');
  $$('.gp', host).forEach(b => b.onclick = () => photoViewer(id, m.photos, +b.dataset.i));
}
function photoViewer(id, photos, i) {
  const back = document.activeElement, v = document.createElement('div');
  v.className = 'viewer'; v.setAttribute('role', 'dialog'); v.setAttribute('aria-label', 'Photo');
  v.innerHTML = `<button class="x" aria-label="Close">×</button>${photos.length > 1 ? '<button class="pr" aria-label="Previous photo">‹</button><button class="nx" aria-label="Next photo">›</button>' : ''}<img alt=""><div class="cp"></div>`;
  const show = n => { i = (n + photos.length) % photos.length; $('img', v).src = mediaPhoto(id, photos[i].id); $('.cp', v).textContent = [photos[i].caption, photos.length > 1 ? `${i + 1} of ${photos.length}` : ''].filter(Boolean).join(' · '); };
  const close = () => { v.remove(); document.removeEventListener('keydown', k); removeEventListener('hashchange', close); back?.focus?.(); };
  const k = e => { if (e.key === 'Escape') close(); else if (photos.length > 1 && e.key === 'ArrowLeft') show(i - 1); else if (photos.length > 1 && e.key === 'ArrowRight') show(i + 1); };
  v.onclick = e => { if (e.target.closest('.pr')) show(i - 1); else if (e.target.closest('.nx')) show(i + 1); else if (e.target === v || e.target.closest('.x')) close(); };
  document.addEventListener('keydown', k); addEventListener('hashchange', close);
  document.body.appendChild(v); show(i); $('.x', v).focus();
}

/* ── password ── */
const pwField = (name, label, auto, hint = '') => `<div class="rf"><label for="pf-${name}">${label}</label><input id="pf-${name}" name="${name}" type="password" maxlength="128" autocomplete="${auto}"><div class="rh">${hint}</div></div>`;
const showPw = '<label class="rshow"><input type="checkbox" data-show> Show password</label>';
const onShowPw = root => { $('[data-show]', root).onchange = e => $$('.rf input', root).forEach(i => { i.type = e.target.checked ? 'text' : 'password'; }); };
function openPlayerProfile(id, name) {
  const page = `#/l/${C.lid}/players/${id}/edit`;
  if (playerPass.get(id)) { location.hash = page; return; }
  let busy = false;
  const m = modal('Edit profile', `<form class="rform" novalidate>${pwField('password', `Password for ${esc(name)}`, 'current-password')}${showPw}
    <div class="err hidden" data-err role="alert"></div><button class="btn pri lg rgo" type="submit">Continue</button>
    <p class="hint rnote">Only this player can edit this profile. Don’t have a password? Ask your league admin.</p></form>`, 'Enter your player password', () => !busy);
  m.classList.add('reg');
  const form = $('form', m), err = $('[data-err]', m), go = $('.rgo', m), pw = $('[name=password]', m);
  onShowPw(m); pw.focus();
  const fail = t => { err.textContent = t; err.classList.toggle('hidden', !t); };
  form.onsubmit = async e => {
    e.preventDefault(); if (busy) return;
    if (!pw.value) { fail('Enter your password.'); pw.focus(); return; }
    busy = true; form.inert = true; go.textContent = 'Checking…'; fail('');
    try {
      const r = await mediaCall(id, 'login', { method: 'POST', json: { password: pw.value } });
      playerPass.set(id, r.pass); m.remove(); location.hash = page;
    } catch (x) { fail(x.message); }
    finally { busy = false; form.inert = false; go.textContent = 'Continue'; if (m.isConnected) { pw.focus(); pw.select(); } }
  };
}

/* any picture the browser can read → JPG no larger than `edge`; also drops the place a phone stores in photos */
async function toJpg(file, edge, limit) {
  const src = URL.createObjectURL(file);
  try {
    const im = new Image(); im.src = src; await im.decode();
    for (let e = edge, q = .84; e >= 320; e = Math.round(e * .8), q = Math.max(.6, q - .06)) {
      const k = Math.min(1, e / Math.max(im.naturalWidth, im.naturalHeight)), c = document.createElement('canvas');
      c.width = Math.max(1, Math.round(im.naturalWidth * k)); c.height = Math.max(1, Math.round(im.naturalHeight * k));
      const g = c.getContext('2d'); g.fillStyle = '#fff'; g.fillRect(0, 0, c.width, c.height); g.drawImage(im, 0, 0, c.width, c.height);
      const b = await new Promise(ok => c.toBlob(ok, 'image/jpeg', q));
      if (b && b.size <= limit) return b;
    }
    throw new Error();
  } catch { throw new Error(`“${file.name}” could not be used. Please choose a JPG or PNG photo.`); }
  finally { URL.revokeObjectURL(src); }
}
const asForm = (blob, extra = {}) => { const f = new FormData(); f.append('file', blob, 'photo.jpg'); for (const k in extra) f.append(k, extra[k]); return f; };

/* ── the player's own page ── */
const AVATARS = [['batter', 'Batter'], ['opener', 'Opening batter'], ['power', 'Power hitter'], ['keeper', 'Wicket-keeper'], ['pacer', 'Fast bowler'], ['spinner', 'Spinner'], ['allrounder', 'All-rounder'], ['captain', 'Captain'], ['classic', 'Test player'], ['women-batter', 'Batter (women)'], ['women-bowler', 'Bowler (women)'], ['women-hijab', 'All-rounder (women)']];
const FIELDS = [
  ['fullName', 'Player name *', 120], ['nickName', 'Nickname', 40],
  ['playingRole', 'Role', 40, ['Batter', 'Bowler', 'All Rounder', 'Wicket Keeper', 'Wicket Keeper Batter']],
  ['battingStyle', 'Batting style', 40, ['Right Handed Batsman', 'Left Handed Batsman']],
  ['bowlingStyle', 'Bowling style', 60, ['Right Arm Fast', 'Right Arm Medium Fast', 'Right Arm Off Spin', 'Right Arm Leg Spin', 'Left Arm Fast', 'Left Arm Medium Fast', 'Left Arm Spin']]
];
async function editPlayerProfile(view, id) {
  const pub = `#/l/${C.lid}/players/${id}`;
  if (!playerPass.get(id)) { location.replace(pub); return; }
  let me, media;
  try { [me, media] = await Promise.all([mediaCall(id, 'me'), mediaCall(id, 'media')]); }
  catch (e) { if (e.status !== 401) throw e; playerPass.set(id, null); location.replace(pub); return; }
  if (location.hash !== pub + '/edit') return;   // left the page while it was loading
  setTop('Edit profile', me.fullName, backBtn(pub, 'Public page'));
  view.innerHTML = `<div class="pfgrid">
    <section class="card pfc" id="pf-det"><h3>Public details</h3><p class="hint">Everyone can see these. Never put a phone number here.</p>
      <form class="rform" novalidate><div class="rtwo">${FIELDS.map(([k, t, max, list]) => `<div class="rf"><label for="pf-${k}">${t}</label><input id="pf-${k}" name="${k}" type="text" maxlength="${max}" autocomplete="off" value="${esc(me[k])}" ${list ? `list="pl-${k}"` : ''}>${list ? `<datalist id="pl-${k}">${list.map(x => `<option value="${x}">`).join('')}</datalist>` : ''}</div>`).join('')}</div>
      <div class="rf"><label for="pf-bio">Bio</label><textarea id="pf-bio" name="bio" maxlength="500" rows="3">${esc(me.bio)}</textarea></div>
      <button class="btn pri" type="submit">Save details</button><div class="say" role="status"></div></form></section>
    <section class="card pfc" id="pf-pic"><h3>Player photo</h3>
      <div class="pfpic"><div data-pic></div><div class="row wrap"><label class="btn pri" tabindex="0" data-pick>Choose photo<input type="file" accept="image/*" hidden></label><button type="button" class="btn" data-nopic>Remove</button></div></div>
      <div class="hint" style="margin:14px 0 8px">Or choose a cricket avatar</div><div class="avs">${AVATARS.map(([k, t]) => `<button type="button" data-av="${k}" title="${t}" aria-label="${t} avatar"><img loading="lazy" src="/web/avatars/${k}.jpg" alt=""></button>`).join('')}</div><div class="say" role="status"></div></section>
    <section class="card pfc wide" id="pf-gal"><div class="row wrap pfh"><div class="grow"><h3>Gallery <span class="hint" data-n></span></h3><p class="hint">Photos here are shown to everyone on your player page.</p></div><label class="btn pri" tabindex="0" data-pick>Add photos<input type="file" accept="image/*" multiple hidden></label></div><div class="say" role="status"></div><div data-list></div></section>
    <section class="card pfc" id="pf-lnk"><h3>Links <span class="hint" data-n></span></h3><p class="hint">YouTube videos, Facebook, Instagram, news or anything about your cricket.</p>
      <form class="rform" novalidate><div class="rf"><label for="pf-url">Link</label><input id="pf-url" name="url" type="url" inputmode="url" maxlength="500" placeholder="https://youtube.com/…" autocomplete="off"></div><div class="rf"><label for="pf-title">Title (optional)</label><input id="pf-title" name="title" type="text" maxlength="80" placeholder="e.g. My best innings" autocomplete="off"></div><div class="row"><button class="btn pri" type="submit">Add link</button><button class="btn hidden" type="button" data-cancel>Cancel</button></div><div class="say" role="status"></div></form><div class="lks" data-list></div></section>
    <section class="card pfc" id="pf-pw"><h3>Change password</h3><form class="rform" novalidate><input type="text" name="username" autocomplete="username" value="${esc(me.fullName)}" hidden>${pwField('current', 'Current password', 'current-password')}${pwField('next', 'New password', 'new-password', 'At least 6 characters.')}${pwField('confirm', 'Confirm new password', 'new-password')}${showPw}<button class="btn pri" type="submit">Change password</button><div class="say" role="status"></div></form>
      <hr><button type="button" class="btn" data-out>Sign out</button></section></div>`;

  const say = (box, text, bad = false) => { const s = $('.say', box); s.textContent = text; s.classList.toggle('bad', bad); };
  /* one change at a time per card; a pass that ended sends the player back to the password */
  const run = async (box, text, work) => {
    if (box.inert) return; box.inert = true; say(box, text);
    try { say(box, await work() || ''); }
    catch (e) {
      if (e.status === 401) { playerPass.set(id, null); location.hash = pub; openPlayerProfile(id, me.fullName); return; }
      say(box, e.message, true);
    } finally { box.inert = false; }
  };
  $$('[data-pick]', view).forEach(b => b.onkeydown = e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); $('input', b).click(); } });

  /* details */
  const det = $('#pf-det');
  $('form', det).onsubmit = e => {
    e.preventDefault();
    const v = Object.fromEntries(new FormData(e.target));
    if (!v.fullName.trim()) { say(det, 'Player name is required.', true); $('[name=fullName]', det).focus(); return; }
    run(det, 'Saving…', async () => {
      await mediaCall(id, 'me', { method: 'PUT', json: v });
      me = { ...me, ...v, fullName: v.fullName.trim() }; delete cache.players; $('#subtitle').textContent = me.fullName; paintPic();
      return 'Saved.';
    });
  };

  /* photo */
  const pic = $('#pf-pic');
  const paintPic = () => { $('[data-pic]', pic).innerHTML = av(id, me.fullName, 'lg'); $('[data-nopic]', pic).classList.toggle('hidden', !me.hasPhoto); };
  const picChanged = has => { me.hasPhoto = has; has ? PH.add(id) : PH.delete(id); store.set('ph:' + C.lid, [...PH]); (C.newPhoto ??= {})[id] = Date.now(); paintPic(); };
  const sendPic = blob => mediaCall(id, 'me/image', { method: 'POST', form: asForm(blob) }).then(() => { picChanged(true); return 'Photo saved.'; });
  $('input[type=file]', pic).onchange = e => { const f = e.target.files[0]; if (f) run(pic, 'Saving photo…', async () => sendPic(await toJpg(f, 720, 500_000))); e.target.value = ''; };
  $$('[data-av]', pic).forEach(b => b.onclick = () => run(pic, 'Saving photo…', async () => {
    const r = await fetch(`/web/avatars/${b.dataset.av}.jpg`); if (!r.ok) throw new Error('This avatar could not be loaded.');
    return sendPic(await r.blob());
  }));
  $('[data-nopic]', pic).onclick = () => { if (confirm('Remove your player photo?')) run(pic, 'Removing…', async () => { await mediaCall(id, 'me/image', { method: 'DELETE' }); picChanged(false); return 'Photo removed.'; }); };
  if (me.hasPhoto) PH.add(id); paintPic();

  const refresh = async () => { media = await mediaCall(id, 'media'); paintGal(); paintLinks(); };
  /* gallery */
  const gal = $('#pf-gal');
  const paintGal = () => {
    $('[data-n]', gal).textContent = `${media.photos.length} of ${media.maxPhotos}`;
    $('[data-list]', gal).innerHTML = media.photos.length ? `<div class="gal ed">${media.photos.map((p, i) => `<div class="ge"><button type="button" class="gp" data-i="${i}" aria-label="Open photo ${i + 1}"><img loading="lazy" src="${mediaPhoto(id, p.id)}" alt=""></button><input type="text" maxlength="120" placeholder="Add a caption" aria-label="Caption" data-cap="${p.id}" value="${esc(p.caption)}"><button type="button" class="btn sm del" data-del="${p.id}">Delete</button></div>`).join('')}</div>` : '<div class="empty hint">No photos yet. Use “Add photos”.</div>';
    $$('.gp', gal).forEach(b => b.onclick = () => photoViewer(id, media.photos, +b.dataset.i));
    $$('[data-cap]', gal).forEach(i => i.onchange = () => run(gal, 'Saving caption…', async () => { await mediaCall(id, 'me/photos/' + i.dataset.cap, { method: 'PUT', json: { caption: i.value } }); media.photos.find(p => p.id === i.dataset.cap).caption = i.value.trim(); return 'Caption saved.'; }));
    $$('[data-del]', gal).forEach(b => b.onclick = () => { if (confirm('Delete this photo? This cannot be undone.')) run(gal, 'Deleting…', async () => { await mediaCall(id, 'me/photos/' + b.dataset.del, { method: 'DELETE' }); await refresh(); return 'Photo deleted.'; }); });
  };
  $('input[type=file]', gal).onchange = e => {
    const files = [...e.target.files]; e.target.value = ''; if (!files.length) return;
    run(gal, 'Uploading…', async () => {
      let done = 0; const bad = [];
      for (const f of files) {
        say(gal, files.length > 1 ? `Uploading ${done + bad.length + 1} of ${files.length}…` : 'Uploading…');
        try { await mediaCall(id, 'me/photos', { method: 'POST', form: asForm(await toJpg(f, 1600, 1_900_000)) }); done++; }
        catch (x) { if (x.status === 401) throw x; bad.push(x.message); if (/full/.test(x.message)) break; }
      }
      await refresh();
      if (bad.length) throw new Error(`${done} added. ${[...new Set(bad)].join(' ')}`);
      return `${done} photo${done === 1 ? '' : 's'} added.`;
    });
  };

  /* links */
  const lnk = $('#pf-lnk'), lf = $('form', lnk); let editing = null;
  const setEdit = l => { editing = l; lf.url.value = l?.url || ''; lf.title.value = l?.title || ''; $('[type=submit]', lf).textContent = l ? 'Save link' : 'Add link'; $('[data-cancel]', lf).classList.toggle('hidden', !l); if (l) lf.url.focus(); };
  const paintLinks = () => {
    $('[data-n]', lnk).textContent = `${media.links.length} of ${media.maxLinks}`;
    $('[data-list]', lnk).innerHTML = media.links.map(l => linkRow(l, `<button type="button" class="btn sm" data-ed="${l.id}">Edit</button><button type="button" class="btn sm del" data-del="${l.id}">Delete</button>`)).join('');
    $$('[data-ed]', lnk).forEach(b => b.onclick = () => { say(lnk, ''); setEdit(media.links.find(l => l.id === b.dataset.ed)); });
    $$('[data-del]', lnk).forEach(b => b.onclick = () => { if (confirm('Delete this link?')) run(lnk, 'Deleting…', async () => { await mediaCall(id, 'me/links/' + b.dataset.del, { method: 'DELETE' }); if (editing?.id === b.dataset.del) setEdit(null); await refresh(); return 'Link deleted.'; }); });
  };
  $('[data-cancel]', lf).onclick = () => { setEdit(null); say(lnk, ''); };
  lf.onsubmit = e => {
    e.preventDefault();
    const v = { url: lf.url.value.trim(), title: lf.elements.title.value.trim() };
    if (!v.url) { say(lnk, 'Enter a link.', true); lf.url.focus(); return; }
    run(lnk, 'Saving…', async () => {
      await mediaCall(id, editing ? 'me/links/' + editing.id : 'me/links', { method: editing ? 'PUT' : 'POST', json: v });
      const was = editing; setEdit(null); await refresh(); return was ? 'Link saved.' : 'Link added.';
    });
  };

  /* password */
  const pw = $('#pf-pw'), pf = $('form', pw); onShowPw(pw);
  pf.onsubmit = e => {
    e.preventDefault();
    const c = pf.current.value, n = pf.next.value;
    const bad = !c ? 'Enter your current password.' : n.length < 6 ? 'New password must be at least 6 characters.' : n !== n.trim() ? 'Password cannot start or end with a space.' : n !== pf.confirm.value ? 'The two new passwords do not match.' : '';
    if (bad) { say(pw, bad, true); return; }
    run(pw, 'Saving…', async () => {
      const r = await mediaCall(id, 'me/password', { method: 'PUT', json: { currentPassword: c, newPassword: n } });
      playerPass.set(id, r.pass); pf.reset(); $$('.rf input', pw).forEach(i => { i.type = 'password'; });
      return 'Password changed.';
    });
  };
  $('[data-out]', pw).onclick = () => { playerPass.set(id, null); location.hash = pub; };
  paintGal(); paintLinks();
}
