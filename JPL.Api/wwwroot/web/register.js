/* Cric360 website: "Register your league" form. Uses the same public sign-up as the app
   (POST /api/public/leagues/register), then points the new admin to WhatsApp for the Android app. */
'use strict';
(() => {
  const NAME_MAX = 160, LOGO_MAX = 2_000_000;
  const RULES = {
    leagueName(v) {
      const s = v.trim().replace(/\s+/g, ' ');
      return s.length < 2 ? 'Enter your league name (at least 2 characters).'
        : s.length > NAME_MAX ? `League name must be ${NAME_MAX} characters or fewer.`
          : !/[\p{L}\p{Nd}]/u.test(s) ? 'League name must contain letters or numbers.' : '';
    },
    whatsApp(v) {
      const d = v.replace(/\D/g, '').replace(/^00/, '');
      return /^(0|92)?3\d{9}$/.test(d) ? '' : 'Enter a valid Pakistan WhatsApp number (03XX XXXXXXX).';
    },
    username(v) {
      const s = v.trim();
      return s.length < 3 || s.length > 40 ? 'Username must be 3 to 40 characters.'
        : !/^[A-Za-z0-9._-]+$/.test(s) ? 'Use letters, numbers, dot, dash and underscore only (no spaces).' : '';
    },
    password(v, all) {
      return !v.trim() || v.length < 6 ? 'Password must be at least 6 characters.'
        : v.length > 128 ? 'Password must be 128 characters or fewer.'
          : v !== v.trim() ? 'Password cannot start or end with a space.'
            : v.toLowerCase() === all.username.trim().toLowerCase() ? 'Password cannot be the same as the username.' : '';
    },
    confirm(v, all) { return v !== all.password ? 'The two passwords do not match.' : ''; }
  };

  const field = (name, label, attrs, hint = '') => `<div class="rf">
    <label for="rg-${name}">${label}</label>
    <input id="rg-${name}" name="${name}" aria-describedby="rg-${name}-e" ${attrs}>
    <div class="rh">${hint}</div><div class="re" id="rg-${name}-e" role="alert"></div></div>`;

  const FORM = `<form class="rform" novalidate>
    <div class="rlogo"><div class="pv" data-pv>${icon('tournaments', 28)}</div>
      <div class="grow"><b>League logo</b> <span class="hint">(optional)</span>
        <div class="row wrap" style="margin-top:8px"><label class="btn" tabindex="0" data-pick>Choose image<input type="file" accept="image/*" hidden></label><button type="button" class="btn hidden" data-nologo>Remove</button></div></div></div>
    ${field('leagueName', 'League name', `type="text" maxlength="${NAME_MAX}" autocomplete="organization" placeholder="e.g. City Premier League"`)}
    ${field('whatsApp', 'WhatsApp number', 'type="tel" inputmode="tel" autocomplete="tel" placeholder="03XX XXXXXXX"')}
    ${field('username', 'Username', 'type="text" maxlength="40" autocomplete="username" autocapitalize="none" spellcheck="false"', 'You will use this to sign in to the Cric360 app.')}
    <div class="rtwo">${field('password', 'Password', 'type="password" autocomplete="new-password"', 'At least 6 characters.')}
    ${field('confirm', 'Confirm password', 'type="password" autocomplete="new-password"')}</div>
    <label class="rshow"><input type="checkbox" data-show> Show password</label>
    <div class="err hidden" data-err role="alert"></div>
    <button class="btn pri lg rgo" type="submit">Register league</button>
    <p class="hint rnote" data-note aria-live="polite">The first 6 months are free.</p>
  </form>`;

  /* Any browser-readable image → PNG/JPG under the server's 2 MB limit. */
  async function readLogo(file) {
    const toB64 = blob => new Promise((ok, bad) => { const r = new FileReader(); r.onload = () => ok(r.result); r.onerror = () => bad(r.error); r.readAsDataURL(blob); });
    if (/^image\/(png|jpeg)$/.test(file.type) && file.size <= 600_000) return toB64(file);
    const src = URL.createObjectURL(file);
    try {
      const im = new Image(); im.src = src; await im.decode();
      const k = Math.min(1, 640 / Math.max(im.naturalWidth, im.naturalHeight));
      const c = document.createElement('canvas');
      c.width = Math.max(1, Math.round(im.naturalWidth * k)); c.height = Math.max(1, Math.round(im.naturalHeight * k));
      c.getContext('2d').drawImage(im, 0, 0, c.width, c.height);
      const blob = await new Promise(ok => c.toBlob(ok, 'image/png'));
      if (!blob || blob.size > LOGO_MAX) throw new Error();
      return await toB64(blob);
    } finally { URL.revokeObjectURL(src); }
  }

  /* The connection can end before the server does; it still finishes a league it has started. */
  async function waitForLeague(name) {
    for (let i = 0; i < 40; i++) {
      await new Promise(ok => setTimeout(ok, 6000));
      try {
        const p = await get('leagues/page', { skip: 0, take: 50, q: name, images: 'false' }, { global: true, signal: new AbortController().signal });
        const l = p.items.find(x => x.name.toLowerCase() === name.toLowerCase());
        if (l) return { leagueId: l.id, leagueName: l.name };
      } catch { }
    }
    return null;
  }

  function done(m, r, username) {
    const text = `Hello Cric360 team,\n\nI have registered my league on Cric360.\n\nLeague name: ${r.leagueName}\nUsername: ${username}\n\nPlease send me the Cric360 Android app so I can get my access. Thank you.`;
    $('.mh .h2', m).textContent = 'Registration complete';
    $('.mh .hint', m).textContent = '';
    $('.mb', m).innerHTML = `<div class="rdone">
      <div class="ok" aria-hidden="true">✓</div>
      <h3 tabindex="-1">${esc(r.leagueName)} is registered!</h3>
      <p>To get your access, contact us on WhatsApp and get the <b>Cric360 Android app</b>. Then sign in with your username and the password you just chose.</p>
      <div class="ru">Your username<b>${esc(username)}</b></div>
      <a class="btn lg rwa" href="${WA}?text=${encodeURIComponent(text)}" target="_blank" rel="noopener">Get the Android app on WhatsApp</a>
      <div class="hint">WhatsApp 0322 2857730</div>
      <a class="rview" href="#/l/${esc(r.leagueId)}/matches">View your league page</a></div>`;
    $('.rview', m).onclick = () => m.remove();
    $('h3', m).focus();
  }

  function openRegister() {
    let busy = false, finished = false, tried = false, logo = null;
    const values = () => Object.fromEntries(Object.keys(RULES).map(k => [k, $(`[name=${k}]`, m).value]));
    // A stray click or Esc must not throw away a half-filled form, or hide one being sent.
    const m = modal('Register your league', FORM, 'Create your league and its admin account',
      viaX => finished || (!busy && (viaX || !Object.values(values()).some(Boolean))));
    m.classList.add('reg');
    const form = $('form', m), err = $('[data-err]', m), note = $('[data-note]', m), go = $('.rgo', m);
    const fail = t => { err.textContent = t; err.classList.toggle('hidden', !t); if (t) err.scrollIntoView({ block: 'nearest' }); };
    const check = () => {
      const v = values(); let first = null;
      for (const k in RULES) {
        const t = RULES[k](v[k], v), i = $(`[name=${k}]`, m);
        $(`#rg-${k}-e`, m).textContent = t; i.classList.toggle('bad', !!t); i.setAttribute('aria-invalid', !!t);
        if (t) first ??= i;
      }
      return first;
    };
    const setLogo = d => {
      logo = d; $('[data-pv]', m).innerHTML = d ? `<img src="${d}" alt="">` : icon('tournaments', 28);
      $('[data-nologo]', m).classList.toggle('hidden', !d);
    };
    form.oninput = () => { if (tried) check(); };
    $('[data-show]', m).onchange = e => ['password', 'confirm'].forEach(k => { $(`[name=${k}]`, m).type = e.target.checked ? 'text' : 'password'; });
    $('[data-pick]', m).onkeydown = e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); $('input[type=file]', m).click(); } };
    $('[data-nologo]', m).onclick = () => setLogo(null);
    $('input[type=file]', m).onchange = async e => {
      const f = e.target.files[0]; e.target.value = ''; if (!f) return;
      try { setLogo(await readLogo(f)); fail(''); } catch { fail('That image could not be used. Please choose a PNG or JPG.'); }
    };
    form.onsubmit = async e => {
      e.preventDefault();
      if (busy) return;
      tried = true; fail('');
      const bad = check(); if (bad) { bad.focus(); return; }
      const v = values(), name = v.leagueName.trim().replace(/\s+/g, ' '), user = v.username.trim();
      busy = true; form.inert = true; go.textContent = 'Creating your league…';
      note.textContent = 'This can take a few minutes. Please keep this page open.';
      try {
        let r = null, res = null;
        try {
          res = await fetch('/api/public/leagues/register', {
            method: 'POST', headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ leagueName: name, imageBase64: logo && logo.split(',')[1], whatsAppNumber: v.whatsApp.trim(), username: user, password: v.password })
          });
          if (res.ok) r = await res.json();
        } catch { }
        if (!r) {
          // 52x and 504 come from the network in front of the server, not from the server itself.
          if (!res || res.ok || res.status === 504 || res.status >= 520) {
            note.textContent = 'Still working on it. Please keep this page open.';
            r = await waitForLeague(name);
            if (!r) throw new Error('We could not confirm your registration. Check your internet connection and try again, or contact us on WhatsApp 0322 2857730.');
          } else {
            let t = (await res.text().catch(() => '')).trim();
            try { const j = JSON.parse(t); t = typeof j === 'string' ? j : ''; } catch { }
            throw new Error(t && t.length < 300 && !t.startsWith('<') ? t : 'Your league could not be registered. Please try again, or contact us on WhatsApp 0322 2857730.');
          }
        }
        finished = true; done(m, r, user);
      } catch (x) {
        fail(x.message); go.textContent = 'Register league'; note.textContent = 'The first 6 months are free.';
      } finally { busy = false; form.inert = false; }
    };
    $('[name=leagueName]', m).focus();
  }

  document.addEventListener('click', e => { if (e.target.closest('[data-register]')) { e.preventDefault(); openRegister(); } });
})();
