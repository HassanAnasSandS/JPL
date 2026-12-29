/* Cric360 website screens: leagues, matches, nets, tournaments, series, auctions, players, teams. */
'use strict';

/* ───────────── Leagues (home) ───────────── */
route('leagues', async view => {
  setTop('Cric360', '');
  document.title = 'Cric360 · Live cricket scores, stats and rankings for every league';
  const F = [
    ['#E5322B', 'matches', 'Ball-by-ball live scoring', 'Every run, wicket and extra goes live the moment it happens. Fans follow from anywhere.'],
    ['#1D5FD0', 'stats', 'Full scorecards & analytics', 'Batting and bowling cards, worm and run-rate charts, partnerships and wagon-style breakdowns.'],
    ['#0B7A4B', 'players', 'Player profiles & careers', 'Every player gets a profile with runs, wickets, strike rate, best figures and match history.'],
    ['#E3A528', 'tournaments', 'Tournaments & points tables', 'Fixtures, standings, net run rate and knockout rounds, updated automatically after every match.'],
    ['#7A22C4', 'rankings', 'Rankings & Hall of Fame', 'Top run-scorers, wicket-takers and all-rounders. Records that last forever.'],
    ['#0F2240', 'auctions', 'Auctions, drafting & nets', 'Run player auctions, draft teams and log nets practice — all in the same app.']
  ];
  const AUD = [['🏫', 'School leagues', 'Inter-house & inter-school', '#1D5FD0,#0F2240'], ['🏏', 'Gully cricket', 'Street & tape-ball', '#E5322B,#7a1410'], ['🏆', 'Local tournaments', 'City & night events', '#E3A528,#8F5B00'], ['💼', 'Office leagues', 'Banks & companies', '#0B7A4B,#05402a'], ['🤝', 'Friends & family', 'Cousins, Eid matches', '#7A22C4,#3d0f66'], ['🌙', 'Ramzan nights', 'Floodlit tape-ball', '#24395A,#0B1626']];
  view.innerHTML = `<div class="mk">
  <section class="mhero"><div class="wrapx">
    <div>
      <span class="kicker">Live · Score · Stats</span>
      <h1 class="h-xl" style="margin-top:18px">Your league.<br><em>Live to the world.</em></h1>
      <p class="lead">Ball-by-ball scoring, full scorecards, player rankings and records for every cricket league — school, gully, office or city. Follow any league below, free and without signing in.</p>
      <div class="acts"><a class="btn pri lg" href="#/#leagues">Explore leagues →</a><button type="button" class="btn ghost lg" data-register>Start your league free</button></div>
      <div class="trust"><div><b id="kLeagues">—</b><span>Leagues on Cric360</span></div><div><b id="kLive">—</b><span>Matches live now</span></div><div><b>6 months</b><span>Free for new leagues</span></div></div>
    </div>
    <div class="stage" aria-hidden="true">
      <div class="phone"><div class="scr2"><div class="notch"></div>
        <div class="ps-top"><span>CITY PREMIER LEAGUE</span><span class="pill live" style="height:20px;font-size:10px">LIVE</span></div>
        <div class="ps-card">
          <div class="ps-team"><span><span class="tg" style="background:#1D5FD0">LN</span>Lions</span><span class="s">168/4</span></div>
          <div class="ps-team"><span><span class="tg" style="background:#E5322B">TG</span>Tigers</span><span class="s" style="color:#fff;opacity:.85">142/6</span></div>
          <div class="ps-need">Tigers need 27 off 14 balls</div>
          <div class="ps-balls"><i>1</i><i class="f">4</i><i>0</i><i class="x">6</i><i class="w">W</i><i>2</i></div>
        </div>
        <div class="ps-card"><div style="font-size:11px;font-weight:800;color:#A9B7CB;letter-spacing:1px">TOP SCORERS</div>
          <div class="ps-row"><span class="a">AK</span><b>Ahmed K.</b><span>74*</span></div>
          <div class="ps-row"><span class="a">BR</span><b>Bilal R.</b><span>51</span></div>
          <div class="ps-row" style="border:0"><span class="a">HS</span><b>Hamza S.</b><span>38</span></div>
        </div>
        <div class="ps-card"><div style="font-size:11px;font-weight:800;color:#A9B7CB;letter-spacing:1px">RUNS PER OVER</div>
          <div class="ps-bar">${[30, 55, 40, 80, 62, 45, 90, 70, 58, 100].map(h => `<i style="height:${h}%"></i>`).join('')}</div>
        </div>
      </div></div>
      <div class="float f1"><span class="ic" style="background:#7A22C4">6</span><div>SIX!<small>Over 17.3 · 92m</small></div></div>
      <div class="float f2"><span class="ic" style="background:#E5322B">W</span><div>Bowled him!<small>Wicket · 142/6</small></div></div>
      <div class="float f3"><span class="ic" style="background:#E3A528">★</span><div>Player of the match<small>74* off 41</small></div></div>
    </div>
  </div></section>

  <section class="msec" id="leagues" style="scroll-margin-top:70px"><div class="wrapx">
    <div class="shead"><div><span class="kicker">Explore</span><h2 class="h-lg">Follow a league</h2><p class="lead">Live matches, scorecards, players and records — open any league to see everything.</p></div>
      <div class="lx-bar">${searchBox('Search leagues')}${chips([['all', 'All'], ['live', 'Live now']], 'all')}</div></div>
    <div id="lglist"></div>
    <div class="count" id="lgcount" style="text-align:center;margin-top:14px"></div>
  </div></section>

  <section class="msec alt" id="features" style="scroll-margin-top:70px"><div class="wrapx">
    <div class="shead"><div><span class="kicker">Features</span><h2 class="h-lg">Everything a real league needs</h2><p class="lead">The same tools the big leagues use — built for your ground, your teams and your players.</p></div></div>
    <div class="feats">${F.map(([c, i, t, d]) => `<div class="feat"><div class="ic" style="background:${c};box-shadow:0 10px 24px ${c}55">${icon(i, 26)}</div><b>${t}</b><p>${d}</p></div>`).join('')}</div>
  </div></section>

  <section class="msec" id="for" style="scroll-margin-top:70px"><div class="wrapx">
    <div class="shead"><div><span class="kicker">Who it's for</span><h2 class="h-lg">From the gully to the stadium</h2></div></div>
    <div class="aud">${AUD.map(([e, t, s2, g]) => `<div data-e="${e}" style="background:linear-gradient(160deg,${g})"><b>${t}</b><span>${s2}</span></div>`).join('')}</div>
  </div></section>

  <section class="msec alt" id="how" style="scroll-margin-top:70px"><div class="wrapx">
    <div class="shead"><div><span class="kicker">How it works</span><h2 class="h-lg">Live in three steps</h2></div></div>
    <div class="steps">
      <div class="step"><b>Register your league</b><p>Fill in the short form, then get the Cric360 Android app from us on WhatsApp. The first 6 months are free.</p></div>
      <div class="step"><b>Add teams & players</b><p>Create teams, add players with photos and set up your tournament, series or single match.</p></div>
      <div class="step"><b>Score live, share everywhere</b><p>Score ball by ball from your phone. Everyone follows live here — scorecards, stats and rankings update on their own.</p></div>
    </div>
  </div></section>

  <section class="msec"><div class="wrapx"><div class="band">
    <div><span class="free">★ First 6 months free</span><h2 class="h-lg">Ready to put your league on the map?</h2><p>Join the leagues already scoring live on Cric360. Setup takes minutes.</p><div class="fine">A subscription fee applies after the first 6 months.</div></div>
    <div class="acts"><button type="button" class="btn pri lg" data-register>Register your league</button><a class="btn ghost lg" href="#/#leagues">See live leagues</a></div>
  </div></div></section>
  </div>`;

  const hues = ['#0F2240,#1D5FD0', '#7a1410,#E5322B', '#05402a,#0B7A4B', '#8F5B00,#E3A528', '#3d0f66,#7A22C4', '#0B1626,#24395A', '#0c3b5e,#0ea5c6'];
  const hue = s2 => { let h = 0; for (const ch of s2 || '') h = (h * 31 + ch.charCodeAt(0)) >>> 0; return hues[h % hues.length]; };
  const host = $('#lglist'); let q = '', mode = 'all', liveSum = 0;
  const card = l => `<a class="lcard" href="#/l/${l.id}/matches"><div class="cv" style="--c:linear-gradient(135deg,${hue(l.name)})">${l.liveMatchCount ? `<span class="pill live">${l.liveMatchCount} LIVE</span>` : l.liveNetsCount ? '<span class="pill gold">Nets live</span>' : ''}</div>
      <img class="lo" src="${img.league(l.id)}" alt="" loading="lazy" onerror="this.outerHTML='<div class=&quot;lo ph&quot;>${esc(initials(l.name))}</div>'">
      <div class="bd"><b class="ellip">${esc(l.name)}</b><span class="hint">On Cric360 since ${esc(fmtDate(l.createdAtUtc))}</span>
      <div class="ft"><span>${l.liveMatchCount ? 'Watch live' : 'View league'}</span><span class="chev">→</span></div></div></a>`;
  const p = pager(host, {
    loader: async skip => {
      const key = 'leagues';
      let r;
      try { r = await get('leagues/page', { skip, take: 24, q, images: 'false' }, { global: true }); if (!skip && !q) store.set(key, r); }
      catch (e) { const c = !skip && !q && store.get(key); if (!c || e.name === 'AbortError') throw e; r = c; }
      r = { ...r, items: [...r.items] };
      if (skip === 0 && !q) { $('#kLeagues').textContent = n0(r.totalCount); }
      liveSum = (skip ? liveSum : 0) + r.items.reduce((a, l) => a + (l.liveMatchCount || 0), 0); if (!q) $('#kLive').textContent = n0(liveSum);
      if (mode === 'live') r.items = r.items.filter(l => l.liveMatchCount || l.liveNetsCount);
      return r;
    },
    wrap: h => `<div class="lgrid" data-list>${h}</div>`,
    countEl: $('#lgcount'),
    empty: () => mode === 'live' ? ['No matches live right now', 'Check back on match day, or open any league to see its results.'] : ['No leagues found', 'Try a different name.'],
    draw: items => items.map(card).join('')
  });
  const cachedL = store.get('leagues');
  host.innerHTML = cachedL?.items?.length ? `<div class="lgrid">${cachedL.items.map(card).join('')}</div>` : `<div class="lgrid">${'<div class="skel lcard sk"></div>'.repeat(4)}</div>`;
  if (cachedL) $('#kLeagues').textContent = n0(cachedL.totalCount);
  $('#leagues input[type=search]').oninput = debounce(e => { q = e.target.value.trim(); p.reload(); });
  onChips($('#leagues'), k => { mode = k; p.reload(); });
});

/* ───────────── Matches ───────────── */
route('matches', async view => {
  setTop('Matches', C.league?.name || '');
  view.innerHTML = `<div id="live"></div>
    <div class="bar"><div class="grow"><div class="sect" style="margin:0">Completed matches</div></div>${searchBox('Search match or team')}<input type="date" class="sel" id="mdate" title="Match date"><span class="count" id="mcount"></span></div>
    <div id="mlist"></div>`;
  const live = await get('live/matches').catch(() => []);
  $('#live').innerHTML = live.length ? `<div class="sect">Live now</div><div class="cards">${live.map(m => matchCard(m, true)).join('')}</div><div class="sect">&nbsp;</div>` : '';
  let q = '', date = '';
  const p = pager($('#mlist'), {
    loader: skip => get('matches/page', { skip, take: 18, q, date }),
    wrap: h => `<div class="cards" data-list>${h}</div>`, countEl: $('#mcount'),
    empty: ['No standalone matches yet', 'Matches played in a tournament or series are listed inside that tournament or series.'],
    draw: items => items.map(m => matchCard(m)).join('')
  });
  $('#view input[type=search]').oninput = debounce(e => { q = e.target.value.trim(); p.reload(); });
  $('#mdate').onchange = e => { date = e.target.value; p.reload(); };
});

function scoreHero(s) {
  const st = s.status, live = st !== 2;
  const potm = s.playerOfTheMatchName ? `<span class="potm">${av(s.playerOfTheMatchPlayerId, s.playerOfTheMatchName)}Player of the match · ${esc(s.playerOfTheMatchName)}</span>` : '';
  const ovA = (s.innings || []).find(i => i.battingTeamId === s.teamAId)?.oversFaced, ovB = (s.innings || []).find(i => i.battingTeamId === s.teamBId)?.oversFaced;
  return `<section class="hero">
    <div class="row between wrap"><div class="meta">${esc(s.metaLine || '')}</div>${live ? '<span class="pill live">LIVE</span>' : '<span class="pill ok">Completed</span>'}</div>
    <div class="vs">
      <div class="side2"><span class="nm">${esc(s.teamAName)}</span><span class="scr">${s.teamARuns ?? 0}/${s.teamAWickets ?? 0}</span><span class="ov">${ovA ? ovA + ' ov' : ''}${s.teamACaptainName ? ' · C ' + esc(s.teamACaptainName) : ''}</span></div>
      <span class="mid">VS</span>
      <div class="side2 r"><span class="nm">${esc(s.teamBName)}</span><span class="scr">${s.teamBRuns ?? 0}/${s.teamBWickets ?? 0}</span><span class="ov">${ovB ? ovB + ' ov' : ''}${s.teamBCaptainName ? ' · C ' + esc(s.teamBCaptainName) : ''}</span></div>
    </div>
    ${live && s.currentBatter ? `<div class="meta" style="margin-top:8px">🏏 ${esc(s.currentBatter)}${s.currentNonStriker ? ' · ' + esc(s.currentNonStriker) : ''}<br>⚾ ${esc(s.currentBowler || '')} · Over ${esc(s.currentOver)} / ${esc(s.totalOvers)} · CRR ${esc(s.currentRunRate)}${s.isChase && s.chaseNeedText ? ' · ' + esc(s.chaseNeedText) : ''}</div>
      <div class="balls" style="margin-top:10px">${(s.thisOver || []).map(b => `<span class="ball ${esc(b.kind)}">${esc(b.text)}</span>`).join('')}</div>` : ''}
    <div class="result"><span>${esc(s.resultText || (live ? 'In progress' : ''))}</span>${potm}</div>
    ${s.tossText ? `<div class="meta" style="margin-top:8px">${esc(s.tossText)}</div>` : ''}
  </section>`;
}

function inningsHtml(inn, mid) {
  const bat = table([
    { t: 'Batter', l: 1, cls: 'nm', f: r => `<a href="#" data-prep="${r.playerId}">${esc(r.name)}${r.isCaptain ? ' (C)' : ''}</a><span class="dis">${esc(r.isOut ? r.dismissal : 'not out')}</span>` },
    { t: 'R', f: r => `<b>${r.runs}</b>` }, { t: 'B', k: 'balls' }, { t: '4s', k: 'fours' }, { t: '6s', k: 'sixes' },
    { t: 'SR', f: r => r.balls ? n1(r.runs * 100 / r.balls) : '–' }
  ], inn.batting || []);
  const bowl = table([
    { t: 'Bowler', l: 1, cls: 'nm', f: r => `<a href="#" data-prep="${r.playerId}">${esc(r.name)}${r.isCaptain ? ' (C)' : ''}</a>` },
    { t: 'O', f: r => oversText(r.ballsBowled) }, { t: 'M', k: 'maidens' }, { t: 'R', k: 'runsConceded' }, { t: 'W', f: r => `<b>${r.wickets}</b>` },
    { t: 'Wd', k: 'wides' }, { t: 'NB', k: 'noBalls' }, { t: 'Econ', f: r => r.ballsBowled ? n1(r.runsConceded * 6 / r.ballsBowled, 2) : '–' }
  ], inn.bowling || []);
  return `<div class="inn">
    <div class="ih"><b>${esc(inn.battingTeamName)} · Innings ${inn.inningsNumber}</b><span class="s">${inn.totalRuns}/${inn.wickets} <span style="font-size:12px;color:#cfe0ff">(${esc(inn.oversFaced)} ov)</span></span></div>
    <div class="tsmall" style="border-radius:0">${bat}</div>
    <div class="foot">${esc(inn.extrasText || '')}${inn.didNotBatText ? '<br>' + esc(inn.didNotBatText) : ''}${inn.fallOfWicketsText ? '<br>' + esc(inn.fallOfWicketsText) : ''}</div>
    <div class="sect">${esc(inn.bowlingTeamName)} bowling</div>
    <div class="tsmall">${bowl}</div>
  </div>`;
}

async function playerReport(mid, pid) {
  const m = modal('Player report', '<div class="spin"></div>');
  try {
    const r = await get(`matches/${mid}/players/${pid}/report`, null, { signal: new AbortController().signal });
    const sec = (t, sum, balls) => balls?.length || sum ? `<div class="sect">${t}</div><div class="card pad"><b>${esc(sum || '')}</b><div class="balls mt">${(balls || []).map(b => `<span class="ball ${esc(b.kind)}" title="${esc(b.overText + ' · ' + b.detail)}">${esc(b.mark)}</span>`).join('')}</div>
      <div class="mt">${(balls || []).map(b => `<div class="row" style="padding:5px 0;border-bottom:1px solid var(--line);font-size:13px"><span class="hint" style="width:44px">${esc(b.overText)}</span><span class="ball ${esc(b.kind)}" style="min-width:26px;height:26px">${esc(b.mark)}</span><span class="grow">${esc(b.detail)}</span><span class="hint">${esc(b.inningsLabel)}</span></div>`).join('')}</div></div>` : '';
    $('.mh b', m).textContent = r.playerName;
    $('.mb', m).innerHTML = `<div class="row">${av(r.playerId, r.playerName, 'lg')}<div><b class="h2">${esc(r.playerName)}</b><div class="muted">${esc(r.teamName)} · ${esc(r.matchTitle)}</div><a href="#/l/${C.lid}/players/${r.playerId}" class="hint" onclick="this.closest('.modal').remove()">Open full profile →</a></div></div>`
      + (r.hasBatting ? sec('Batting', r.battingSummary, r.battingBalls) : '') + (r.hasBowling ? sec('Bowling', r.bowlingSummary, r.bowlingBalls) : '') + (r.hasFielding ? sec('Fielding', r.fieldingSummary, r.fieldingBalls) : '')
      + (!r.hasBatting && !r.hasBowling && !r.hasFielding ? emptyBox('No contribution recorded') : '');
  } catch (e) { $('.mb', m).innerHTML = `<div class="err">${esc(e.message)}</div>`; }
}

function analyticsHtml(a) {
  const ser = (a.wormSeries || []).map(s => ({ label: s.label, color: s.color, points: s.points, marks: s.points.filter(p => p.isWicket) }));
  const rr = (a.runRateSeries || []).map(s => ({ label: s.label, color: s.color, points: s.points }));
  const legend = list => `<div class="legend">${list.map(s => `<span><i style="background:${s.color}"></i>${esc(s.label)}</span>`).join('')}</div>`;
  const manh = inn => {
    const W = 460, H = 240, B = 26, T = 18, L = 30; const n = inn.manhattan.length || 1, max = Math.max(6, ...inn.manhattan.map(x => x.value)); const w = (W - L - 10) / n;
    return `<svg class="chart" viewBox="0 0 ${W} ${H}">${[0, .5, 1].map(f => `<line x1="${L}" x2="${W - 10}" y1="${H - B - f * (H - B - T)}" y2="${H - B - f * (H - B - T)}" stroke="#E4E9F1"/><text x="${L - 6}" y="${H - B - f * (H - B - T) + 4}" font-size="11" text-anchor="end" fill="#7A889B">${Math.round(max * f)}</text>`).join('')}
      ${inn.manhattan.map((x, i) => { const h = x.value / max * (H - B - T); return `<rect x="${L + i * w + w * .15}" y="${H - B - h}" width="${w * .7}" height="${h}" rx="4" fill="${x.color}"/>${x.wickets ? `<circle cx="${L + i * w + w / 2}" cy="${H - B - h - 9}" r="6" fill="#CF2F27"/><text x="${L + i * w + w / 2}" y="${H - B - h - 5.5}" font-size="9" text-anchor="middle" fill="#fff" font-weight="700">${x.wickets}</text>` : ''}<text x="${L + i * w + w / 2}" y="${H - 9}" font-size="11" text-anchor="middle" fill="#7A889B">${esc(x.label)}</text>`; }).join('')}</svg>`;
  };
  return `
    ${(a.insights || []).length ? `<div class="card pad"><b class="h2">Key insights</b><ul style="margin:10px 0 0;padding-left:18px;line-height:1.8">${a.insights.map(x => `<li>${esc(x)}</li>`).join('')}</ul></div>` : ''}
    <div class="grid g2 mt">
      <div class="card pad"><div class="row between"><b class="h2">Worm</b>${legend(ser)}</div>${lineChart(ser)}<div class="hint">Cumulative runs · ● wicket</div></div>
      <div class="card pad"><div class="row between"><b class="h2">Run rate</b>${legend(rr)}</div>${lineChart(rr)}</div>
    </div>
    ${(a.innings || []).map(inn => `<div class="sect">${esc(inn.teamName)} · ${inn.runs}/${inn.wickets}</div>
      <div class="tiles"><div class="tile navy"><div class="k">Run rate</div><div class="v">${esc(inn.runRate)}</div></div><div class="tile"><div class="k">Fours</div><div class="v">${inn.fours}</div></div><div class="tile"><div class="k">Sixes</div><div class="v">${inn.sixes}</div></div><div class="tile"><div class="k">Dot balls</div><div class="v">${inn.dots}</div></div></div>
      <div class="grid g2 mt">
        <div class="card pad"><b class="h2">Runs per over</b>${manh(inn)}</div>
        <div class="card pad"><b class="h2">Phases</b>${(inn.phases || []).map(p => `<div class="row between" style="padding:10px 0;border-bottom:1px solid var(--line)"><div><b>${esc(p.name)}</b><div class="hint">Overs ${esc(p.overs)}</div></div><div style="text-align:right"><b>${esc(p.runs)}/${esc(p.wickets)}</b><div class="hint">${esc(p.rateLine)}</div></div></div>`).join('')}
          <b class="h2" style="display:block;margin-top:16px">Partnerships</b>${barChart((inn.partnerships || []).map(p => [p.pair, p.runs]), { gold: true })}</div>
      </div>`).join('')}`;
}

route('matches:id', async (view, id) => {
  setTop('Scorecard', C.league?.name || '', backBtn(`#/l/${C.lid}/matches`, 'Matches'));
  let tab = 'score', timer;
  const draw = async () => {
    const s = await get(`matches/${id}/scorecard`);
    setTop(s.title || 'Scorecard', `${s.teamAName} vs ${s.teamBName}`, backBtn(`#/l/${C.lid}/matches`, 'Matches'));
    view.innerHTML = scoreHero(s) + `<div class="tabs"><button data-t="score" class="${tab === 'score' ? 'on' : ''}">Scorecard</button><button data-t="an" class="${tab === 'an' ? 'on' : ''}">Analytics</button>${s.liveStreamUrl ? `<a class="btn" style="margin-left:auto" href="${esc(s.liveStreamUrl)}" target="_blank" rel="noopener">▶ Watch stream</a>` : ''}</div><div id="tabv"></div>`;
    const tv = $('#tabv');
    const show = async () => {
      if (tab === 'score') tv.innerHTML = (s.innings || []).length ? s.innings.map(i => inningsHtml(i, id)).join('') : emptyBox('No balls yet', 'Scorecard starts with the first ball.');
      else { tv.innerHTML = '<div class="spin"></div>'; const a = await get(`matches/${id}/analytics`); tv.innerHTML = analyticsHtml(a); }
      $$('[data-prep]', tv).forEach(a => a.onclick = e => { e.preventDefault(); playerReport(id, a.dataset.prep); });
    };
    $$('.tabs [data-t]', view).forEach(b => b.onclick = () => { tab = b.dataset.t; $$('.tabs [data-t]', view).forEach(x => x.classList.toggle('on', x === b)); show().catch(e => tv.innerHTML = `<div class="err">${esc(e.message)}</div>`); });
    await show();
    return s.status !== 2;
  };
  const live = await draw();
  if (live) { const sig = viewCtl.signal; timer = setInterval(() => { if (sig.aborted) return clearInterval(timer); if (tab === 'score' && !document.hidden) draw().catch(() => { }); }, 12000); }
});

/* ───────────── Nets ───────────── */
route('nets', async view => {
  setTop('Nets Practice', C.league?.name || '');
  view.innerHTML = `<div id="live"></div><div class="bar"><div class="grow"><div class="sect" style="margin:0">Sessions</div></div>${searchBox('Search session')}<span class="count" id="ncount"></span></div><div id="nlist"></div>`;
  const live = await get('live/nets').catch(() => []);
  let q = '';
  const card = (s, isLive) => `<a class="mc ${isLive ? 'livec' : ''}" href="#/l/${C.lid}/nets/${s.id}"><div class="hd"><span>${esc(fmtDay(s.sessionDateUtc))}</span>${isLive ? '<span class="pill live">LIVE</span>' : `<span>${s.playerCount ?? ''} players</span>`}</div>
    <div class="tm"><b class="ellip">${esc(s.name)}</b><span class="sc">${s.runs ?? 0}/${s.wickets ?? 0}</span></div><div class="res n">${s.overs ?? 0}${s.ballsInOver ? '.' + s.ballsInOver : ''} overs bowled</div></a>`;
  $('#live').innerHTML = live.length ? `<div class="sect">Live now</div><div class="cards">${live.map(s => card(s, true)).join('')}</div>` : '';
  const p = pager($('#nlist'), { loader: skip => get('netsessions/page', { skip, take: 18, q }), wrap: h => `<div class="cards" data-list>${h}</div>`, countEl: $('#ncount'), empty: ['No nets sessions yet', ''], draw: it => it.map(s => card(s)).join('') });
  $('#view input[type=search]').oninput = debounce(e => { q = e.target.value.trim(); p.reload(); });
});
route('nets:id', async (view, id) => {
  const s = await get(`netsessions/${id}/scorecard`);
  setTop(s.name, s.metaLine || 'Nets session', backBtn(`#/l/${C.lid}/nets`, 'Nets'));
  const bat = [...(s.batting || [])].sort((a, b) => b.runs - a.runs), bowl = [...(s.bowling || [])].sort((a, b) => b.wickets - a.wickets || a.runsConceded - b.runsConceded);
  view.innerHTML = `<div class="tiles"><div class="tile navy"><div class="k">Total</div><div class="v">${s.totalRuns}/${s.wickets}</div></div><div class="tile"><div class="k">Overs</div><div class="v">${esc(s.oversText)}</div></div><div class="tile"><div class="k">Extras</div><div class="v">${s.extras}</div></div><div class="tile"><div class="k">Players</div><div class="v">${(s.players || []).length}</div></div></div>
    <div class="grid g2 mt">
      <div><div class="sect">Batting</div><div class="tsmall">${table([{ t: 'Batter', l: 1, cls: 'nm', f: r => `<a href="#/l/${C.lid}/players/${r.playerId}">${esc(r.name)}</a><span class="dis">${esc(r.dismissal || (r.isOut ? 'out' : 'not out'))}</span>` }, { t: 'R', f: r => `<b>${r.runs}</b>` }, { t: 'B', k: 'balls' }, { t: '4s', k: 'fours' }, { t: '6s', k: 'sixes' }, { t: 'Outs', k: 'outs' }, { t: 'SR', f: r => r.balls ? n1(r.runs * 100 / r.balls) : '–' }], bat)}</div></div>
      <div><div class="sect">Bowling</div><div class="tsmall">${table([{ t: 'Bowler', l: 1, cls: 'nm', f: r => `<a href="#/l/${C.lid}/players/${r.playerId}">${esc(r.name)}</a>` }, { t: 'O', f: r => oversText(r.ballsBowled) }, { t: 'R', k: 'runsConceded' }, { t: 'W', f: r => `<b>${r.wickets}</b>` }, { t: 'Wd', k: 'wides' }, { t: 'NB', k: 'noBalls' }, { t: 'Econ', f: r => r.ballsBowled ? n1(r.runsConceded * 6 / r.ballsBowled, 2) : '–' }], bowl)}</div></div>
    </div>`;
});

/* ───────────── Tournaments ───────────── */
const statusPill = (st, text) => `<span class="pill ${st === 3 ? 'ok' : st === 2 || st === 1 ? 'gold' : ''}">${esc(text || '')}</span>`;
route('tournaments', async view => {
  setTop('Tournaments', C.league?.name || '');
  view.innerHTML = `<div class="bar">${searchBox('Search tournament')}<span class="count" id="tcount"></span></div><div id="tlist"></div>`;
  let q = '';
  const p = pager($('#tlist'), {
    loader: skip => get('tournaments/page', { skip, take: 18, q }), wrap: h => `<div class="cards" data-list>${h}</div>`, countEl: $('#tcount'), empty: ['No tournaments yet', ''],
    draw: it => it.map(t => `<a class="item" href="#/l/${C.lid}/tournaments/${t.id}"><div class="tlogo ini" style="border-radius:14px">🏆</div><div class="grow"><div class="t ellip">${esc(t.name)}</div><div class="s">${t.teamCount} teams · ${t.fixtureCount} fixtures${t.groupCount > 1 ? ` · ${t.groupCount} groups` : ''}</div>${t.winnerTeamName ? `<div class="s" style="color:var(--goldText);font-weight:700">Champion · ${esc(t.winnerTeamName)}</div>` : ''}</div>${statusPill(t.status, t.statusText)}</a>`).join('')
  });
  $('#view input[type=search]').oninput = debounce(e => { q = e.target.value.trim(); p.reload(); });
});
function awardsHtml(o, kind) {
  const a = [[`Player of the ${kind}`, o[`playerOfThe${kind}PlayerId`], o[`playerOfThe${kind}Name`]], ['Best batsman', o.bestBatsmanPlayerId, o.bestBatsmanName], ['Best bowler', o.bestBowlerPlayerId, o.bestBowlerName], ['Best fielder', o.bestFielderPlayerId, o.bestFielderName]].filter(x => x[2]);
  return a.length ? `<div class="sect">Awards</div><div class="cards" style="grid-template-columns:repeat(auto-fill,minmax(230px,1fr))">${a.map(([t, id, n]) => `<a class="item" href="#/l/${C.lid}/players/${id}">${av(id, n)}<div class="grow"><div class="s">${esc(t)}</div><div class="t ellip">${esc(n)}</div></div></a>`).join('')}</div>` : '';
}
function standingsTable(rows) {
  return `<div class="tsmall">${table([{ t: '#', f: r => r.rank, cls: 'rk' }, { t: 'Team', l: 1, cls: 'nm', f: r => esc(r.teamName) }, { t: 'P', k: 'played' }, { t: 'W', k: 'won' }, { t: 'L', k: 'lost' }, { t: 'T', k: 'tied' }, { t: 'NRR', f: r => (r.netRunRate >= 0 ? '+' : '') + n1(r.netRunRate, 3) }, { t: 'Pts', f: r => `<b class="hl">${r.points}</b>` }], rows, { stickyFirst: false })}</div>`;
}
function fixtureRow(f) {
  const open = f.matchId && f.canOpenScorecard !== false;
  return `<${open ? `a href="#/l/${C.lid}/matches/${f.matchId}"` : 'div'} class="item" style="cursor:${open ? 'pointer' : 'default'}"><span class="pill">${esc(f.label || '#' + f.sequence)}</span><div class="grow"><div class="t ellip">${esc(f.teamAName || f.teamASlot || 'TBD')} <span class="hint">vs</span> ${esc(f.teamBName || f.teamBSlot || 'TBD')}</div><div class="s">${esc(f.resultText || f.matchStatusText || 'Not started')}</div></div>${open ? '<span class="chev">›</span>' : ''}</${open ? 'a' : 'div'}>`;
}
route('tournaments:id', async (view, id) => {
  const t = await get(`tournaments/${id}`);
  setTop(t.name, t.statusText, backBtn(`#/l/${C.lid}/tournaments`, 'Tournaments'));
  const groups = [...new Set((t.standings || []).map(s => s.groupNumber))].sort((a, b) => a - b);
  const stages = [...new Set((t.fixtures || []).map(f => f.stageText))];
  view.innerHTML = `<section class="hero"><div class="row between wrap"><div class="meta">${esc(t.formatText || '')}${t.venueName ? ' · ' + esc(t.venueName) : ''}</div>${statusPill(t.status, t.statusText)}</div>
      <div class="big" style="margin-top:10px">${esc(t.name)}</div><div class="meta">${(t.teams || []).length} teams · ${(t.fixtures || []).length} fixtures · ${t.oversLimit} overs</div>
      ${t.winnerTeamName ? `<div class="result"><span>🏆 Champion · ${esc(t.winnerTeamName)}</span></div>` : ''}</section>
    ${awardsHtml(t, 'Tournament')}
    <div class="tabs"><button data-t="st" class="on">Points table</button><button data-t="fx">Fixtures</button><button data-t="tm">Teams</button></div><div id="tabv"></div>`;
  const tv = $('#tabv');
  const show = k => {
    if (k === 'st') tv.innerHTML = groups.length ? groups.map(g => `${groups.length > 1 ? `<div class="sect">Group ${g}</div>` : ''}${standingsTable(t.standings.filter(s => s.groupNumber === g))}`).join('') : emptyBox('No standings yet');
    if (k === 'fx') tv.innerHTML = stages.length ? stages.map(st => `<div class="sect">${esc(st)}</div><div class="grid" style="gap:10px">${t.fixtures.filter(f => f.stageText === st).map(fixtureRow).join('')}</div>`).join('') : emptyBox('No fixtures yet');
    if (k === 'tm') tv.innerHTML = `<div class="cards">${(t.teams || []).map(x => `<a class="item" href="#/l/${C.lid}/teams/${x.teamId}">${tlogo(x.teamId, x.teamName)}<div class="grow"><div class="t ellip">${esc(x.teamName)}</div>${groups.length > 1 ? `<div class="s">Group ${x.groupNumber}</div>` : ''}</div><span class="chev">›</span></a>`).join('')}</div>`;
  };
  $$('.tabs [data-t]', view).forEach(b => b.onclick = () => { $$('.tabs [data-t]', view).forEach(x => x.classList.toggle('on', x === b)); show(b.dataset.t); });
  show('st');
});

/* ───────────── Series ───────────── */
route('series', async view => {
  setTop('Series', C.league?.name || '');
  view.innerHTML = `<div class="bar">${searchBox('Search series')}<span class="count" id="scount"></span></div><div id="slist"></div>`;
  let q = '';
  const p = pager($('#slist'), {
    loader: skip => get('series/page', { skip, take: 18, q }), wrap: h => `<div class="cards" data-list>${h}</div>`, countEl: $('#scount'), empty: ['No series yet', 'Bilateral series of this league will show here.'],
    draw: it => it.map(s => `<a class="item" href="#/l/${C.lid}/series/${s.id}"><div class="grow"><div class="t ellip">${esc(s.name)}</div><div class="s">${esc(s.teamAName)} <b>${s.teamAWins}</b> – <b>${s.teamBWins}</b> ${esc(s.teamBName)} · ${s.matchCount} matches</div>${s.winnerTeamName ? `<div class="s" style="color:var(--goldText);font-weight:700">Winner · ${esc(s.winnerTeamName)}</div>` : s.isTied ? '<div class="s">Series tied</div>' : ''}</div>${statusPill(s.status, s.statusText)}</a>`).join('')
  });
  $('#view input[type=search]').oninput = debounce(e => { q = e.target.value.trim(); p.reload(); });
});
route('series:id', async (view, id) => {
  const s = await get(`series/${id}`);
  setTop(s.name, s.statusText, backBtn(`#/l/${C.lid}/series`, 'Series'));
  const wa = (s.standings || []).find(x => x.teamId === s.teamAId), wb = (s.standings || []).find(x => x.teamId === s.teamBId);
  view.innerHTML = `<section class="hero"><div class="row between wrap"><div class="meta">${esc(s.formatText || '')}${s.venueName ? ' · ' + esc(s.venueName) : ''} · ${s.matchCount} matches</div>${statusPill(s.status, s.statusText)}</div>
    <div class="vs"><div class="side2"><span class="nm">${esc(s.teamAName)}</span><span class="scr">${wa?.won ?? 0}</span></div><span class="mid">VS</span><div class="side2 r"><span class="nm">${esc(s.teamBName)}</span><span class="scr">${wb?.won ?? 0}</span></div></div>
    ${s.winnerTeamName ? `<div class="result"><span>🏆 ${esc(s.winnerTeamName)} won the series</span></div>` : s.isTied ? '<div class="result"><span>Series tied</span></div>' : ''}</section>
    ${awardsHtml(s, 'Series')}<div class="sect">Standings</div>${standingsTable(s.standings || [])}<div class="sect">Matches</div><div class="grid" style="gap:10px">${(s.fixtures || []).map(fixtureRow).join('') || emptyBox('No fixtures yet')}</div>`;
});

/* ───────────── Auctions ───────────── */
route('auctions', async view => {
  setTop('Auction/Drafting', C.league?.name || '');
  view.innerHTML = `<div class="tabs" style="margin-top:0"><button data-t="list" class="on">Auctions</button><button data-t="rep">Player report</button></div><div id="tabv"></div>`;
  const tv = $('#tabv');
  const list = () => {
    tv.innerHTML = `<div class="bar">${searchBox('Search auction')}<span class="count" id="acount"></span></div><div id="alist"></div>`;
    let q = '';
    const p = pager($('#alist'), {
      loader: skip => get('auctions/page', { skip, take: 18, q }), wrap: h => `<div class="cards" data-list>${h}</div>`, countEl: $('#acount'), empty: ['No auctions yet', ''],
      draw: it => it.map(a => { const sold = (a.lots || []).filter(l => l.isSold), tot = sold.reduce((s, l) => s + (l.soldPrice || 0), 0); return `<a class="item" href="#/l/${C.lid}/auctions/${a.id}"><div class="tlogo ini" style="border-radius:14px">🔨</div><div class="grow"><div class="t ellip">${esc(a.title)}</div><div class="s">${esc(fmtDate(a.auctionDateUtc))} · ${(a.captains || []).length} captains · ${sold.length}/${(a.lots || []).length} sold</div></div><div style="text-align:right"><b>${n0(tot)}</b><div class="hint">total spent</div></div></a>`; }).join('')
    });
    $('input[type=search]', tv).oninput = debounce(e => { q = e.target.value.trim(); p.reload(); });
  };
  const rep = async () => {
    tv.innerHTML = '<div class="spin"></div>';
    const r = await get('auctions/report');
    let sortKey = 'totalSoldAmount', asc = false, q = '';
    const cols = [{ t: 'Player', l: 1, cls: 'nm', f: x => `<a href="#/l/${C.lid}/players/${x.playerId}">${esc(x.playerName)}</a>` }, { t: 'Auctions', k: 'auctionsParticipated', sort: 'auctionsParticipated' }, { t: 'Sold', k: 'timesSold', sort: 'timesSold' }, { t: 'Unsold', k: 'timesUnsold', sort: 'timesUnsold' }, { t: 'Total sold', f: x => `<b>${n0(x.totalSoldAmount)}</b>`, sort: 'totalSoldAmount' }, { t: 'Avg price', f: x => n0(Math.round(x.averageSoldPrice)), sort: 'averageSoldPrice' }, { t: 'Highest', f: x => n0(x.highestSoldPrice), sort: 'highestSoldPrice' }, { t: 'As captain', k: 'timesAsCaptain', sort: 'timesAsCaptain' }, { t: 'Wallet', f: x => n0(x.totalWalletAssigned), sort: 'totalWalletAssigned' }, { t: 'Spent', f: x => n0(x.totalSpentAsCaptain), sort: 'totalSpentAsCaptain' }];
    const draw = () => { const rows = r.filter(x => x.playerName.toLowerCase().includes(q)).sort((a, b) => (asc ? 1 : -1) * ((a[sortKey] ?? 0) - (b[sortKey] ?? 0))); $('#rt').innerHTML = rows.length ? `<div class="tw">${table(cols, rows, { sortKey, asc })}</div>` : emptyBox('No players'); $$('th[data-sort]', tv).forEach(th => th.onclick = () => { asc = th.dataset.sort === sortKey ? !asc : false; sortKey = th.dataset.sort; draw(); }); };
    tv.innerHTML = `<div class="bar">${searchBox('Filter player')}</div><div id="rt"></div>`;
    $('input[type=search]', tv).oninput = debounce(e => { q = e.target.value.trim().toLowerCase(); draw(); }, 150);
    draw();
  };
  $$('.tabs [data-t]', view).forEach(b => b.onclick = () => { $$('.tabs [data-t]', view).forEach(x => x.classList.toggle('on', x === b)); (b.dataset.t === 'list' ? list : rep)().catch?.(e => tv.innerHTML = `<div class="err">${esc(e.message)}</div>`); });
  list();
});
route('auctions:id', async (view, id) => {
  const [a, players] = await Promise.all([get(`auctions/${id}`), allPlayers()]);
  const name = pid => players.find(p => p.id === pid)?.fullName || 'Player';
  setTop(a.title, fmtDate(a.auctionDateUtc), backBtn(`#/l/${C.lid}/auctions`, 'Auctions'));
  const lots = a.lots || [], sold = lots.filter(l => l.isSold), unsold = lots.filter(l => !l.isSold);
  const caps = (a.captains || []).map(c => { const bought = sold.filter(l => l.soldToCaptainPlayerId === c.playerId); const spent = bought.reduce((s, l) => s + (l.soldPrice || 0), 0); return { ...c, bought, spent }; });
  view.innerHTML = `<div class="tiles"><div class="tile navy"><div class="k">Players</div><div class="v">${lots.length}</div></div><div class="tile"><div class="k">Sold</div><div class="v">${sold.length}</div></div><div class="tile"><div class="k">Unsold</div><div class="v">${unsold.length}</div></div><div class="tile gold"><div class="k">Total spent</div><div class="v">${n0(sold.reduce((s, l) => s + (l.soldPrice || 0), 0))}</div></div></div>
    <div class="sect">Captains</div><div class="grid g2">${caps.map(c => `<div class="card pad"><div class="row">${av(c.playerId, name(c.playerId))}<div class="grow"><b class="h2">${esc(name(c.playerId))}</b><div class="hint">Wallet ${n0(c.walletAmount)} · Spent ${n0(c.spent)} · Left ${n0(c.walletAmount - c.spent)}</div></div><span class="pill gold">${c.bought.length} players</span></div>
      <div class="track g mt"><i style="width:${Math.min(100, pct(c.spent, c.walletAmount)).toFixed(1)}%"></i></div>
      <div class="mt">${c.bought.sort((x, y) => y.soldPrice - x.soldPrice).map(l => `<div class="row" style="padding:7px 0;border-bottom:1px solid var(--line)">${av(l.playerId, name(l.playerId), 'sm')}<a class="grow ellip" href="#/l/${C.lid}/players/${l.playerId}" style="color:var(--text);font-weight:600">${esc(name(l.playerId))}</a><b>${n0(l.soldPrice)}</b></div>`).join('') || '<span class="hint">No players bought</span>'}</div></div>`).join('')}</div>
    ${unsold.length ? `<div class="sect">Unsold</div><div class="card pad"><div class="row wrap" style="gap:8px">${unsold.map(l => `<span class="pill">${esc(name(l.playerId))} · base ${n0(l.basePrice)}</span>`).join('')}</div></div>` : ''}`;
});

/* ───────────── Players ───────────── */
route('players', async view => {
  setTop('Players', C.league?.name || '');
  view.innerHTML = `<div class="bar">${searchBox('Search player')}<span class="count" id="pcount"></span></div>
    <div class="row wrap" style="gap:12px;margin-bottom:14px">${chips([['active', 'Active'], ['inactive', 'Inactive'], ['all', 'All']], 'active', 'data-st')}${chips([['', 'Any role'], ['batter', 'Batters'], ['bowler', 'Bowlers'], ['allrounder', 'All-rounders'], ['keeper', 'Keepers']], '', 'data-rl')}${chips([['', 'Any hand'], ['right', 'Right hand'], ['left', 'Left hand']], '', 'data-hd')}</div>
    <div id="plist"></div>`;
  const f = { q: '', status: 'active', role: '', hand: '' };
  const p = pager($('#plist'), {
    loader: skip => get('players/page', { skip, take: 24, ...f }), wrap: h => `<div class="cards" data-list style="grid-template-columns:repeat(auto-fill,minmax(260px,1fr))">${h}</div>`, countEl: $('#pcount'), empty: ['No players found', 'Try another name or filter.'],
    draw: it => it.map(x => `<a class="item" href="#/l/${C.lid}/players/${x.id}">${av(x.id, x.fullName)}<div class="grow"><div class="t ellip">${esc(x.fullName)}${x.nickName ? ` <span class="hint">(${esc(x.nickName)})</span>` : ''}</div><div class="s ellip">${esc([x.playingRole, x.battingStyle, x.bowlingStyle].filter(Boolean).join(' · ') || 'Player')}</div></div>${x.isActive ? '' : '<span class="pill">Inactive</span>'}</a>`).join('')
  });
  $('#view input[type=search]').oninput = debounce(e => { f.q = e.target.value.trim(); p.reload(); });
  onChips(view, v => { f.status = v; p.reload(); }, 'st'); onChips(view, v => { f.role = v; p.reload(); }, 'rl'); onChips(view, v => { f.hand = v; p.reload(); }, 'hd');
});

const tile = (k, v, cls = '') => `<div class="tile ${cls}"><div class="k">${esc(k)}</div><div class="v">${v}</div></div>`;
function careerTiles(c, kind) {
  const avg = c.dismissals ? c.runs / c.dismissals : c.runs, sr = c.ballsFaced ? c.runs * 100 / c.ballsFaced : 0;
  const econ = c.oversBowledBalls ? c.runsConceded * 6 / c.oversBowledBalls : 0, bavg = c.wickets ? c.runsConceded / c.wickets : 0;
  const map = {
    bat: [['Innings', c.inningsBatted, 'navy'], ['Runs', n0(c.runs), 'gold'], ['Highest', esc(c.highestScoreText || c.highestScore)], ['Average', n1(avg)], ['Strike rate', n1(sr)], ['Balls', n0(c.ballsFaced)], ['50s', c.fifties], ['100s', c.hundreds], ['4s', c.fours], ['6s', c.sixes], ['Ducks', c.ducks], ['Not outs', c.notOuts], ['Dots', c.dots], ['Out', c.dismissals]],
    bowl: [['Innings', c.inningsBowled, 'navy'], ['Wickets', c.wickets, 'gold'], ['Best', esc(c.bestBowlingText || '–')], ['Overs', oversText(c.oversBowledBalls)], ['Runs', n0(c.runsConceded)], ['Economy', n1(econ, 2)], ['Average', c.wickets ? n1(bavg) : '–'], ['Maidens', c.maidens], ['Hat-tricks', c.hatTricks], ['Dot balls', c.dotBallsBowled], ['Wides', c.widesBowled], ['No balls', c.noBallsBowled]],
    field: [['Catches', c.catches, 'gold'], ['Run outs', c.runOutsEffected], ['Stumpings', c.stumpings], ['Dropped', c.droppedCatches], ['Matches', c.matches, 'navy']],
    cap: [['Matches', c.captainMatches, 'navy'], ['Won', c.captainWon, 'gold'], ['Lost', c.captainLoss], ['Tied', c.captainTied], ['Win %', n1(pct(c.captainWon, c.captainMatches)) + '%'], ['Points', c.captainPoints], ['NRR', esc(c.captainNrrText || '–')], ['Toss won', c.captainTossWon], ['Tournaments', c.captainTournaments], ['Titles', c.captainTournamentWon], ['Series', c.captainSeries]],
    rec: [['Matches', c.matches, 'navy'], ['Won', c.won, 'gold'], ['Lost', c.loss], ['Tied', c.tied], ['Win %', n1(pct(c.won, c.matches)) + '%'], ['Best streak', c.bestWinningStreak], ['Tournaments', c.tournaments], ['Titles', c.tournamentWon], ['Series', c.series], ['Series won', c.seriesWon], ['Toss won', c.tossWon], ['Nets sessions', c.sessions]]
  };
  return `<div class="tiles">${map[kind].map(([k, v, cls]) => tile(k, v ?? 0, cls)).join('')}</div>`;
}
route('players:id', async (view, id, rest) => {
  if (rest[0] === 'edit') return editPlayerProfile(view, id);
  // match statistics never count nets, so the sessions come from the nets statistics
  const [p, c, nets] = await Promise.all([get(`players/${id}`), get(`stats/players/${id}`, null, { allow404: true }),
    get(`stats/players/${id}`, { source: 'nets' }, { allow404: true }).catch(e => { if (e.name === 'AbortError') throw e; return null; })]);
  if (c) c.sessions = nets ? nets.sessions : '–';
  setTop(p.fullName, C.league?.name || '', backBtn(`#/l/${C.lid}/players`, 'Players'));
  const c0 = c || {};
  view.innerHTML = `<section class="hero"><div class="row" style="gap:18px">${av(p.id, p.fullName, 'lg')}<div class="grow"><div class="big">${esc(p.fullName)}</div><div class="meta">${esc([p.nickName && `“${p.nickName}”`, p.playingRole, p.battingStyle, p.bowlingStyle].filter(Boolean).join(' · ') || 'Player')}</div>${p.bio ? `<div class="meta" style="margin-top:6px">${esc(p.bio)}</div>` : ''}<div class="ranks" id="pranks"></div></div></div>
    <div class="result"><span>${n0(c0.matches)} matches · ${n0(c0.runs)} runs · ${n0(c0.wickets)} wickets · ${n0((c0.catches || 0) + (c0.runOutsEffected || 0) + (c0.stumpings || 0))} dismissals in the field</span><span class="row"><button type="button" class="btn pri" id="pedit">Edit profile</button>${p.isActive ? '<span class="pill ok">Active</span>' : '<span class="pill">Inactive</span>'}</span></div></section>
    <div class="tabs">${[['rec', 'Overview'], ['bat', 'Batting'], ['bowl', 'Bowling'], ['field', 'Fielding'], ['cap', 'Captaincy'], ['hist', 'Matches'], ['gal', 'Gallery'], ['vsb', 'vs Bowlers'], ['vsbt', 'vs Batters'], ['vsf', 'Fielding vs'], ['vsc', 'vs Captains'], ['ps', 'Partnerships']].map(([k, t], i) => `<button data-t="${k}" class="${i ? '' : 'on'}">${t}</button>`).join('')}</div><div id="h2hf"></div><div id="tabv"></div>`;
  // the rankings of the whole league take a moment: the page does not wait for them
  $('#pedit').onclick = () => openPlayerProfile(id, p.fullName);
  const badges = $('#pranks');
  leagueRanks().then(r => {
    badges.innerHTML = [['batting', 'Batting'], ['bowling', 'Bowling'], ['allRounder', 'All-rounder'], ['fielder', 'Fielding'], ['captain', 'Captain']]
      .map(([k, t]) => { const row = (r?.[k] || []).find(x => x.playerId === id); return row ? `<a class="pill" href="#/l/${C.lid}/rankings">#${row.rank} ${t}${row.careerBestRank ? ` <small title="First reached on ${fmtDate(row.careerBestDateUtc)}">Career best #${row.careerBestRank}</small>` : ''}</a>` : ''; }).join('');
  }).catch(() => { });
  const tv = $('#tabv'), HF2 = newFilters();
  let turn = 0;   // only the newest tab / filter may write the result
  const orders = {};   // chosen column of every tab, kept while this page is open
  const conf = async (path, cols, sortBy) => {
    const order = orders[path] ??= { i: cols.findIndex(c => c.t === sortBy), asc: false };
    const my = ++turn; tv.innerHTML = '<div class="spin"></div>';
    try {
      const r = await get(`stats/confrontations/${id}/${path}`, h2hParams(HF2));
      if (my !== turn) return;
      tv.innerHTML = r.length ? `<div class="tw">${table(cols, r)}</div>` : activeFilterCount(HF2) ? emptyBox('No data for these filters', 'Try other dates or clear the filters.') : emptyBox('No data yet');
      sortable(tv, cols, order);
    } catch (e) { if (my === turn) throw e; }
  };
  const nm = (idk, nk) => ({ t: 'Player', l: 1, cls: 'nm', f: r => `<a href="#/l/${C.lid}/players/${r[idk]}">${esc(r[nk])}</a>` });
  const H2H = ['vsb', 'vsbt', 'vsf', 'vsc', 'ps'];
  const fail = e => { if (e.name !== 'AbortError') tv.innerHTML = `<div class="err">${esc(e.message)}</div>`; };
  const show = async k => {
    if (H2H.includes(k)) h2hBar($('#h2hf'), HF2, () => show(k).catch(fail)); else { turn++; $('#h2hf').innerHTML = ''; }
    if (!c && ['rec', 'bat', 'bowl', 'field', 'cap'].includes(k)) { tv.innerHTML = emptyBox('No stats yet', 'Stats appear after the first match.'); return; }
    if (k === 'rec') tv.innerHTML = careerTiles(c, 'rec');
    else if (['bat', 'bowl', 'field', 'cap'].includes(k)) tv.innerHTML = careerTiles(c, k);
    else if (k === 'hist') {
      tv.innerHTML = '<div class="spin"></div>';
      const my = turn, r = await get(`stats/players/${id}/matches`);
      if (my !== turn) return;
      tv.innerHTML = r.length ? chips([['new', 'Newest first'], ['old', 'Oldest first']], 'new', 'data-od') + '<div class="cards mt" id="pmatches"></div>' : emptyBox('No matches yet');
      const list = v => { const h = $('#pmatches', tv); if (h) h.innerHTML = (v === 'old' ? [...r].reverse() : r).map(m => matchCard(m)).join(''); };
      onChips(tv, list, 'od'); list('new');
    }
    else if (k === 'gal') { const my = turn; await playerGallery(tv, id, () => my === turn); }
    else if (k === 'vsb') await conf('vs-bowlers', [nm('bowlerId', 'bowlerName'), { t: 'Balls', k: 'balls' }, { t: 'Runs', f: r => `<b>${r.runs}</b>` }, { t: 'Outs', k: 'outs' }, { t: 'SR', f: r => r.balls ? n1(r.runs * 100 / r.balls) : '–' }, { t: '0', k: 'dots' }, { t: '4s', k: 'fours' }, { t: '6s', k: 'sixes' }, { t: 'Bld', k: 'bowled' }, { t: 'Cgt', k: 'caught' }], 'Balls');
    else if (k === 'vsbt') await conf('vs-batters', [nm('batterId', 'batterName'), { t: 'Balls', k: 'balls' }, { t: 'Runs', k: 'runs' }, { t: 'Wkts', f: r => `<b>${r.outs}</b>` }, { t: 'Econ', f: r => r.balls ? n1(r.runs * 6 / r.balls, 2) : '–' }, { t: '0', k: 'dots' }, { t: '4s', k: 'fours' }, { t: '6s', k: 'sixes' }], 'Balls');
    else if (k === 'vsf') await conf('vs-fielding', [nm('batterId', 'batterName'), { t: 'Catches', k: 'catches' }, { t: 'Run outs', k: 'runOuts' }, { t: 'Stumpings', k: 'stumpings' }, { t: 'Dropped', k: 'droppedCatches' }, { t: 'Total', f: r => `<b>${r.total}</b>` }], 'Total');
    else if (k === 'vsc') await conf('vs-captains', [nm('opponentCaptainId', 'opponentCaptainName'), { t: 'P', k: 'played' }, { t: 'W', k: 'won' }, { t: 'L', k: 'lost' }, { t: 'T', k: 'tied' }, { t: 'Win %', f: r => `<b>${esc(r.winPctText)}</b>` }, { t: 'NRR', f: r => esc(r.nrrText) }, { t: 'Record', ns: 1, f: r => esc(r.recordText) }], 'P');
    else if (k === 'ps') await conf('partnerships', [nm('partnerId', 'partnerName'), { t: 'Inns', k: 'innings' }, { t: 'Runs', f: r => `<b>${r.runs}</b>` }, { t: 'Balls', k: 'balls' }, { t: 'Outs', k: 'outs' }, { t: 'SR', f: r => r.balls ? n1(r.runs * 100 / r.balls) : '–' }, { t: 'His runs', k: 'playerRuns' }, { t: 'Partner runs', k: 'partnerRuns' }], 'Runs');
  };
  $$('.tabs [data-t]', view).forEach(b => b.onclick = () => { $$('.tabs [data-t]', view).forEach(x => x.classList.toggle('on', x === b)); show(b.dataset.t).catch(fail); });
  show('rec');
});

/* ───────────── Teams ───────────── */
route('teams', async view => {
  setTop('Teams', C.league?.name || '');
  view.innerHTML = `<div class="bar">${searchBox('Search team')}<input class="sel" id="tcap" placeholder="Captain name" style="min-width:180px"><span class="count" id="tcount"></span></div>
    <div style="margin-bottom:14px">${chips([['active', 'Active'], ['inactive', 'Inactive'], ['all', 'All']], 'active', 'data-st')}</div><div id="tlist"></div>`;
  const f = { q: '', captain: '', status: 'active' };
  const p = pager($('#tlist'), {
    loader: skip => get('teams/page', { skip, take: 24, ...f }), wrap: h => `<div class="cards" data-list>${h}</div>`, countEl: $('#tcount'), empty: ['No teams found', ''],
    draw: it => it.map(t => `<a class="item" href="#/l/${C.lid}/teams/${t.id}">${tlogo(t.id, t.name)}<div class="grow"><div class="t ellip">${esc(t.name)}</div><div class="s ellip">${t.captainName ? 'C · ' + esc(t.captainName) + ' · ' : ''}${t.playerCount} players</div></div>${t.isActive ? '' : '<span class="pill">Inactive</span>'}</a>`).join('')
  });
  $('#view input[type=search]').oninput = debounce(e => { f.q = e.target.value.trim(); p.reload(); });
  $('#tcap').oninput = debounce(e => { f.captain = e.target.value.trim(); p.reload(); });
  onChips(view, v => { f.status = v; p.reload(); }, 'st');
});
route('teams:id', async (view, id) => {
  const [t, players] = await Promise.all([get(`teams/${id}`), allPlayers()]);
  const name = pid => players.find(p => p.id === pid)?.fullName || 'Player';
  setTop(t.name, C.league?.name || '', backBtn(`#/l/${C.lid}/teams`, 'Teams'));
  const statRow = await get('stats/teams/page', { q: t.name, take: 50 }).then(r => r.items.find(x => x.teamId === id)).catch(() => null);
  const s = statRow || {};
  view.innerHTML = `<section class="hero"><div class="row" style="gap:18px">${tlogo(id, t.name).replace('class="tlogo', 'style="width:84px;height:84px;border-radius:20px" class="tlogo')}<div class="grow"><div class="big">${esc(t.name)}</div><div class="meta">${t.captainPlayerId ? 'Captain · ' + esc(name(t.captainPlayerId)) + ' · ' : ''}${(t.playerIds || []).length} players</div></div>${t.isActive ? '<span class="pill ok">Active</span>' : '<span class="pill">Inactive</span>'}</div></section>
    <div class="sect">Record</div><div class="tiles">${tile('Played', s.played ?? 0, 'navy')}${tile('Won', s.won ?? 0, 'gold')}${tile('Lost', s.lost ?? 0)}${tile('Tied', s.tied ?? 0)}${tile('Win %', esc(s.winPctText || '0%'))}${tile('NRR', esc(s.nrrText || '–'))}${tile('Points', s.points ?? 0)}${tile('Tournaments', s.tournaments ?? 0)}${tile('Titles', s.tournamentWon ?? 0)}${tile('Series', s.series ?? 0)}</div>
    <div class="sect">Squad</div><div class="cards" style="grid-template-columns:repeat(auto-fill,minmax(240px,1fr))">${(t.playerIds || []).map(pid => `<a class="item" href="#/l/${C.lid}/players/${pid}">${av(pid, name(pid))}<div class="grow"><div class="t ellip">${esc(name(pid))}</div><div class="s">${pid === t.captainPlayerId ? 'Captain' : (t.playingPlayerIds || []).includes(pid) ? 'Playing XI' : 'Squad'}</div></div></a>`).join('') || emptyBox('No players')}</div>
    <div class="sect">Head to head</div><div id="h2hf"></div><div id="tvs"></div>`;
  const F = newFilters(), order = { i: 1, asc: false }; let turn = 0;
  const VS = [{ t: 'Opponent', l: 1, cls: 'nm', f: r => esc(r.opponentTeamName) }, { t: 'P', k: 'played' }, { t: 'W', k: 'won' }, { t: 'L', k: 'lost' }, { t: 'T', k: 'tied' }, { t: 'Win %', f: r => esc(r.winPctText) }, { t: 'NRR', f: r => esc(r.nrrText) }, { t: 'RF', k: 'runsFor' }, { t: 'RA', k: 'runsAgainst' }];
  const loadVs = async () => {
    const my = ++turn, host = $('#tvs'); host.innerHTML = '<div class="spin"></div>';
    let html;
    try {
      const vs = await get(`stats/teams/${id}/vs`, h2hParams(F));
      html = vs.length ? `<div class="tsmall">${table(VS, vs)}</div>` : activeFilterCount(F) ? emptyBox('No matches for these filters', 'Try other dates or clear the filters.') : emptyBox('No matches against other teams yet');
    } catch (e) { if (e.name === 'AbortError') return; html = `<div class="err">${esc(e.message)}</div>`; }
    if (my === turn) { host.innerHTML = html; sortable(host, VS, order); }
  };
  h2hBar($('#h2hf'), F, loadVs);
  loadVs();
});
