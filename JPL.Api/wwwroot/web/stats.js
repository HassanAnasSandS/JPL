/* Cric360 website insights: Statistics, Rankings, Hall of Fame, Strength Meter (same data and rules as the app). */
'use strict';

const camel = k => k[0].toLowerCase() + k.slice(1);
const div = (a, b, d = 2) => b > 0 ? n1(a / b, d) : '–';
const pc = (a, b) => b > 0 ? n1(a * 100 / b) + '%' : '–';
const fpm = r => (r.catches || 0) + (r.runOutsEffected || 0) + (r.stumpings || 0);

/* value overrides for keys whose JSON value is missing or needs formatting */
const VAL = {
  Loss: r => r.loss, Lost: r => r.lost,
  MatchWinPct: r => pc(r.won, r.matches), TossWinPct: r => pc(r.tossWon, (r.tossWon || 0) + (r.tossLost || 0)),
  TournamentWinPct: r => pc(r.tournamentWon, r.tournaments), SeriesWinPct: r => pc(r.seriesWon, r.series),
  HighestScore: r => esc(r.highestScoreText || '–'), BestBowling: r => esc(r.bestBowlingText || '–'),
  OversBowled: r => oversText(r.oversBowledBalls), OversBowledBalls: r => r.oversBowledBalls,
  BattingStrikeRate: r => div(r.runs * 100, r.ballsFaced), BattingAverage: r => r.dismissals ? div(r.runs, r.dismissals) : (r.runs ? n1(r.runs, 2) : '–'),
  BoundaryPct: r => pc((r.fours || 0) * 4 + (r.sixes || 0) * 6, r.runs),
  AvgPerSession: r => div(r.runs, r.sessions), AvgPerOut: r => r.dismissals ? div(r.runs, r.dismissals) : (r.runs ? n1(r.runs, 2) : '–'),
  BowlingStrikeRate: r => div(r.oversBowledBalls, r.wickets), BowlingAverage: r => div(r.runsConceded, r.wickets), BowlingEconomy: r => div(r.runsConceded * 6, r.oversBowledBalls),
  FieldingTotal: r => fpm(r), FieldingPerMatch: r => div(fpm(r), r.matches), FieldingPerSession: r => div(fpm(r), r.sessions),
  CaptainWinPct: r => pc(r.captainWon, r.captainMatches), CaptainTossWinPct: r => pc(r.captainTossWon, (r.captainTossWon || 0) + (r.captainTossLost || 0)),
  CaptainTournamentWinPct: r => pc(r.captainTournamentWon, r.captainTournaments), CaptainSeriesWinPct: r => pc(r.captainSeriesWon, r.captainSeries),
  CaptainNrr: r => esc(r.captainNrrText || '–'),
  AttendancePct: r => esc(r.attendancePctText || '–'),
  ExpensePurchased: r => esc(r.expensePurchasedText), ExpenseContributed: r => esc(r.expenseContributedText), ExpenseRemaining: r => esc(r.expenseRemainingText),
  PaymentTotal: r => esc(r.paymentTotalText), PaymentPaid: r => esc(r.paymentPaidText), PaymentRemaining: r => esc(r.paymentRemainingText), PaymentPaidPct: r => esc(r.paymentPaidPctText)
};
const TEAMVAL = { WinPct: r => esc(r.winPctText), Nrr: r => esc(r.nrrText), Lost: r => r.lost, TournamentWinPct: VAL.TournamentWinPct, SeriesWinPct: VAL.SeriesWinPct, TossWinPct: VAL.TossWinPct };
const PSVAL = {
  PlayerRuns: r => r.playerRuns, PlayerBalls: r => r.playerBalls, PlayerOuts: r => r.playerOuts,
  PlayerStrikeRate: r => div(r.playerRuns * 100, r.playerBalls), PlayerAverage: r => r.playerOuts ? div(r.playerRuns, r.playerOuts) : n1(r.playerRuns, 2),
  PartnershipInnings: r => r.innings, PartnershipRuns: r => `<b>${r.runs}</b>`, PartnershipBalls: r => r.balls, PartnershipOuts: r => r.outs,
  PartnershipAverage: r => r.outs ? div(r.runs, r.outs) : n1(r.runs, 2), PartnershipStrikeRate: r => div(r.runs * 100, r.balls)
};

const streak = p => [[`Best${p}WinningStreak`, 'Best W streak'], [`Current${p}WinningStreak`, 'Cur W streak'], [`Worst${p}LosingStreak`, 'Worst L streak'], [`Current${p}LosingStreak`, 'Cur L streak']];
const CATS = [
  { id: 0, t: 'Match', sort: 'Matches', cols: [['Matches', 'Played'], ['Won', 'Won'], ['Loss', 'Lost'], ['Tied', 'Tied'], ['MatchWinPct', 'Win%'], ['TossWon', 'Toss W'], ['TossLost', 'Toss L'], ['TossWinPct', 'Toss%'], ...streak('')] },
  { id: 1, t: 'Tournament', sort: 'Tournaments', cols: [['Tournaments', 'Played'], ['TournamentWon', 'Won'], ['TournamentLoss', 'Lost'], ['TournamentTied', 'Tied'], ['TournamentWinPct', 'Win%'], ...streak('Tournament')] },
  { id: 2, t: 'Series', sort: 'Series', cols: [['Series', 'Played'], ['SeriesWon', 'Won'], ['SeriesLoss', 'Lost'], ['SeriesTied', 'Tied'], ['SeriesWinPct', 'Win%'], ...streak('Series')] },
  { id: 3, t: 'Batting', sort: 'Runs', nets: 1, cols: [['Matches', 'M'], ['InningsBatted', 'Inns'], ['BallsFaced', 'Balls'], ['Runs', 'Runs'], ['HighestScore', 'HS'], ['BattingAverage', 'Avg'], ['BattingStrikeRate', 'SR'], ['Fifties', '50s'], ['Hundreds', '100s'], ['Ducks', 'Ducks'], ['GoldenDucks', 'G.Ducks'], ['Dots', '0s'], ['Ones', '1s'], ['Twos', '2s'], ['Threes', '3s'], ['Fours', '4s'], ['Sixes', '6s'], ['BoundaryPct', 'Bdry%'], ['Dismissals', 'Out'], ['NotOuts', 'NO'], ['BowledOut', 'Bld'], ['CaughtOut', 'Cgt'], ['LbwOut', 'LBW'], ['RunOut', 'RO'], ['PartnerRunOuts', 'P.RO'], ['StumpedOut', 'St'], ['HitWicketOut', 'HW']] },
  { id: 4, t: 'Bowling', sort: 'Wickets', nets: 1, cols: [['Matches', 'M'], ['InningsBowled', 'Inns'], ['OversBowled', 'Overs'], ['OversBowledBalls', 'Balls'], ['RunsConceded', 'Runs'], ['Wickets', 'Wkts'], ['BestBowling', 'BB'], ['BowlingAverage', 'Avg'], ['BowlingEconomy', 'Econ'], ['BowlingStrikeRate', 'SR'], ['FiveWicketHauls', '5W'], ['Maidens', 'Mdns'], ['HatTricks', 'Hat-T'], ['DuckWkts', 'Duck W'], ['GoldenDuckWkts', 'G.Duck W'], ['DotBallsBowled', '0s'], ['FoursConceded', '4s'], ['SixesConceded', '6s'], ['WidesBowled', 'Wd'], ['NoBallsBowled', 'NB'], ['ByesConceded', 'B'], ['LegByesConceded', 'LB'], ['BowledWkts', 'Bld'], ['CaughtWkts', 'Cgt'], ['LbwWkts', 'LBW'], ['StumpedWkts', 'St'], ['HitWicketWkts', 'HW'], ['RunOutWkts', 'RO']] },
  { id: 5, t: 'Fielding', sort: 'Catches', nets: 1, cols: [['Matches', 'M'], ['Catches', 'Ct'], ['RunOutsEffected', 'RO'], ['Stumpings', 'St'], ['FieldingTotal', 'Total'], ['FieldingPerMatch', 'Per match'], ['DroppedCatches', 'Drops']] },
  { id: 6, t: 'Captaincy', sort: 'CaptainMatches', cols: [['CaptainMatches', 'Played'], ['CaptainWon', 'Won'], ['CaptainLoss', 'Lost'], ['CaptainTied', 'Tied'], ['CaptainWinPct', 'Win%'], ['CaptainTossWon', 'Toss W'], ['CaptainTossLost', 'Toss L'], ['CaptainTossWinPct', 'Toss%'], ['CaptainTournaments', 'Tour'], ['CaptainTournamentWon', 'T.Won'], ['CaptainTournamentLoss', 'T.Lost'], ['CaptainTournamentTied', 'T.Tied'], ['CaptainTournamentWinPct', 'T.Win%'], ['CaptainSeries', 'Series'], ['CaptainSeriesWon', 'S.Won'], ['CaptainSeriesLoss', 'S.Lost'], ['CaptainSeriesTied', 'S.Tied'], ['CaptainSeriesWinPct', 'S.Win%'], ['CaptainPoints', 'Pts'], ['CaptainNrr', 'NRR'], ['CaptainRunsFor', 'RF'], ['CaptainRunsAgainst', 'RA']] },
  { id: 7, t: 'Teams', sort: 'Played', team: 1, cols: [['Played', 'P'], ['Won', 'W'], ['Lost', 'L'], ['Tied', 'T'], ['WinPct', 'Win%'], ['Points', 'Pts'], ['Nrr', 'NRR'], ['TossWon', 'Toss W'], ['TossLost', 'Toss L'], ['TossWinPct', 'Toss%'], ['Tournaments', 'Tour'], ['TournamentWon', 'T.Won'], ['TournamentLoss', 'T.Lost'], ['TournamentTied', 'T.Tied'], ['TournamentWinPct', 'T.Win%'], ['Series', 'Series'], ['SeriesWon', 'S.Won'], ['SeriesLoss', 'S.Lost'], ['SeriesTied', 'S.Tied'], ['SeriesWinPct', 'S.Win%'], ['RunsFor', 'RF'], ['RunsAgainst', 'RA']] },
  { id: 8, t: 'Attendance', sort: 'AttendancePct', cols: [['AttendanceTotal', 'Total'], ['AttendancePresent', 'Present'], ['AttendanceAbsent', 'Absent'], ['AttendancePct', '%']] },
  { id: 9, t: 'Expenses', sort: 'ExpensePurchased', cols: [['ExpensePurchased', 'Purchased'], ['ExpenseContributed', 'Contributed'], ['ExpenseRemaining', 'Remaining']] },
  { id: 10, t: 'Payments', sort: 'PaymentTotal', cols: [['PaymentTotal', 'Total'], ['PaymentPaid', 'Paid'], ['PaymentRemaining', 'Remaining'], ['PaymentPaidPct', 'Paid %']] },
  { id: 11, t: 'Partnerships', sort: 'PartnershipRuns', ps: 1, cols: [['PartnershipInnings', 'Inns'], ['PartnershipRuns', 'Runs'], ['PartnershipBalls', 'Balls'], ['PartnershipAverage', 'Avg'], ['PartnershipStrikeRate', 'SR'], ['PartnershipOuts', 'Outs'], ['PlayerRuns', 'His runs'], ['PlayerBalls', 'His balls'], ['PlayerStrikeRate', 'His SR'], ['PlayerAverage', 'His avg'], ['PlayerOuts', 'His outs']] },
  { id: 12, t: 'Awards', nets: 1, netsOnly: 1, aw: 1, cols: [] }
];
const NETS_BAT_EXTRA = [['Sessions', 'Sessions'], ['AvgPerSession', 'Avg/Session'], ['AvgPerOut', 'Avg/Out']];

/* filter state persists for the visit (per league) */
const SF = { source: 'matches', cat: 3, q: '', sort: null, asc: false, from: '', to: '', venueId: '', formatIds: [], tournamentIds: [], seriesIds: [], matchIds: [], role: '', captainId: '', capSide: 'own', fromDebut: false, lid: null };
const hiddenCols = () => { try { return JSON.parse(localStorage.getItem('c360.hidden') || '{}'); } catch { return {}; } };
const saveHidden = h => localStorage.setItem('c360.hidden', JSON.stringify(h));
const dateParams = f => ({ fromUtc: f.from ? new Date(f.from + 'T00:00:00').toISOString() : '', toExclusiveUtc: f.to ? new Date(new Date(f.to + 'T00:00:00').getTime() + 864e5).toISOString() : '' });
const eventParams = f => ({ formatIds: f.formatIds, tournamentIds: f.tournamentIds, seriesIds: f.seriesIds, matchIds: f.matchIds });
const activeFilterCount = f => [f.from, f.to, f.venueId, f.role, f.captainId, f.fromDebut].filter(Boolean).length + f.formatIds.length + f.tournamentIds.length + f.seriesIds.length + f.matchIds.length;

function catCols(cat, source) {
  if (source !== 'nets') return cat.cols;
  const cols = cat.cols.map(c => c[0] === 'Matches' ? ['Sessions', 'Sessions'] : c[0] === 'FieldingPerMatch' ? ['FieldingPerSession', 'Per session'] : c);
  return cat.id === 3 ? [...cols, ...NETS_BAT_EXTRA.slice(1)] : cols;
}

async function eventFilterHtml(f, opts) {
  const [fm, fo, vn] = await Promise.all([formats(), filterOptions(), venues()]);
  const sec = (t, h, open) => `<details class="fgroup" ${open ? 'open' : ''}><summary><b>${t}</b></summary>${h}</details>`;
  let h = '';
  if (opts.dates !== false) h += `<div class="fgroup"><b>Date range</b><div class="row"><input type="date" class="sel grow" name="from" value="${f.from}"><span class="hint">to</span><input type="date" class="sel grow" name="to" value="${f.to}"></div></div>`;
  if (opts.venue) h += `<div class="fgroup"><b>Venue</b><select class="sel" name="venue" style="width:100%"><option value="">All venues</option>${vn.map(v => `<option value="${v.id}" ${v.id === f.venueId ? 'selected' : ''}>${esc(v.name)}</option>`).join('')}</select></div>`;
  if (opts.role) h += `<div class="fgroup"><b>Player role</b>${['', 'captain', 'player'].map((v, i) => `<label class="row" style="padding:4px 0"><input type="radio" name="role" value="${v}" ${f.role === v ? 'checked' : ''}>${['All', 'As a captain', 'As a player'][i]}</label>`).join('')}</div>
    <div class="fgroup"><b>Captain</b><select class="sel" name="cap" style="width:100%"><option value="">Any captain</option>${(fo.captains || []).map(c => `<option value="${c.id}" ${c.id === f.captainId ? 'selected' : ''}>${esc(c.name)}</option>`).join('')}</select>
    <div class="row mt">${[['own', 'Playing under'], ['opp', 'Playing against']].map(([v, t]) => `<label class="row"><input type="radio" name="capside" value="${v}" ${f.capSide === v ? 'checked' : ''}>${t}</label>`).join('')}</div></div>`;
  if (opts.debut) h += `<div class="fgroup"><label class="row"><input type="checkbox" name="debut" ${f.fromDebut ? 'checked' : ''}>Count attendance from each player's debut</label></div>`;
  const q = `<input class="sel" placeholder="Filter list" data-fq style="width:100%;margin-bottom:8px">`;
  h += sec(`Formats ${f.formatIds.length ? `(${f.formatIds.length})` : ''}`, checkList('fmt', fm.map(x => [x.id, x.name + (x.detailsLine ? ' · ' + x.detailsLine : '')]), f.formatIds), f.formatIds.length);
  h += sec(`Tournaments ${f.tournamentIds.length ? `(${f.tournamentIds.length})` : ''}`, q + checkList('tour', (fo.tournaments || []).map(x => [x.id, x.name]), f.tournamentIds), f.tournamentIds.length);
  h += sec(`Series ${f.seriesIds.length ? `(${f.seriesIds.length})` : ''}`, q + checkList('ser', (fo.series || []).map(x => [x.id, x.name]), f.seriesIds), f.seriesIds.length);
  h += sec(`Matches ${f.matchIds.length ? `(${f.matchIds.length})` : ''}`, q + checkList('mat', (fo.matches || []).map(x => [x.id, x.name || x.title]), f.matchIds), f.matchIds.length);
  return h;
}
function readEventFilters(d, f) {
  const v = n => d.querySelector(`[name="${n}"]`);
  if (v('from')) { f.from = v('from').value; f.to = v('to').value; }
  if (v('venue')) f.venueId = v('venue').value;
  if (v('role')) { f.role = d.querySelector('[name=role]:checked')?.value || ''; f.captainId = v('cap').value; f.capSide = d.querySelector('[name=capside]:checked')?.value || 'own'; }
  if (v('debut')) f.fromDebut = v('debut').checked;
  f.formatIds = readChecks(d, 'fmt'); f.tournamentIds = readChecks(d, 'tour'); f.seriesIds = readChecks(d, 'ser'); f.matchIds = readChecks(d, 'mat');
}
function clearEventFilters(f) { Object.assign(f, { from: '', to: '', venueId: '', formatIds: [], tournamentIds: [], seriesIds: [], matchIds: [], role: '', captainId: '', capSide: 'own', fromDebut: false }); }
function wireFilterSearch(d) { $$('[data-fq]', d).forEach(i => i.oninput = () => { const t = i.value.toLowerCase(); $$('label', i.parentElement).forEach(l => l.style.display = l.textContent.toLowerCase().includes(t) ? '' : 'none'); }); }

/* the sheet opens at once and fills when the lists arrive; a second tap cannot open a second one */
function openFilters(title, f, opts, redraw) {
  if ($('.drawer')) return;
  let ready = false;
  const d = drawer(title, '<div class="spin"></div>', d => { if (ready) { readEventFilters(d, f); redraw(); } }, () => { clearEventFilters(f); redraw(); });
  const ap = $('[data-apply]', d); ap.disabled = true;
  eventFilterHtml(f, opts).then(h => { $('.pb', d).innerHTML = h; ready = true; ap.disabled = false; wireFilterSearch(d); })
    .catch(e => { if (e.name === 'AbortError') d.remove(); else $('.pb', d).innerHTML = `<div class="err">${esc(e.message)}</div>`; });
}

/* head to head filters: dates in the open, the rest behind "More filters" */
const newFilters = () => ({ from: '', to: '', venueId: '', formatIds: [], tournamentIds: [], seriesIds: [], matchIds: [], role: '', captainId: '', capSide: 'own', fromDebut: false });
const h2hParams = f => ({ ...dateParams(f), ...eventParams(f), venueId: f.venueId });
function h2hBar(host, f, reload) {
  const day = n => { const d = new Date(); d.setDate(d.getDate() - n); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
  const quick = { all: ['All dates', '', ''], d30: ['Last 30 days', day(29), day(0)], d90: ['Last 90 days', day(89), day(0)], yr: ['This year', new Date().getFullYear() + '-01-01', day(0)] };
  const draw = () => {
    const other = activeFilterCount(f) - (f.from ? 1 : 0) - (f.to ? 1 : 0);
    host.innerHTML = `<div class="h2hf"><div class="chips">${Object.entries(quick).map(([k, [t, a, b]]) => `<button class="chip ${f.from === a && f.to === b ? 'on' : ''}" data-r="${k}">${t}</button>`).join('')}</div>
      <div class="row"><label class="hint" for="h2hfrom">From</label><input type="date" class="sel" id="h2hfrom" value="${f.from}"><label class="hint" for="h2hto">to</label><input type="date" class="sel" id="h2hto" value="${f.to}">
      <button class="btn" data-more>${icon('filter', 16)} More filters${other ? ` <span class="pill gold">${other}</span>` : ''}</button>${activeFilterCount(f) ? '<button class="btn" data-clr>Clear</button>' : ''}</div></div>`;
    $$('[data-r]', host).forEach(b => b.onclick = () => { [, f.from, f.to] = quick[b.dataset.r]; apply(); });
    $('#h2hfrom', host).onchange = e => { f.from = e.target.value; apply(); };
    $('#h2hto', host).onchange = e => { f.to = e.target.value; apply(); };
    $('[data-more]', host).onclick = () => openFilters('Head to head filters', f, { venue: true }, apply);
    if ($('[data-clr]', host)) $('[data-clr]', host).onclick = () => { clearEventFilters(f); apply(); };
  };
  const apply = () => { draw(); reload(); };
  draw();
}

/* Statistics › Batting: one player's record at every batting position, under the filters of the table */
async function positionsModal(id, name, params, filtered) {
  const m = modal(`${name} · Batting positions`, '<div class="spin"></div>', filtered ? 'Under the filters selected on Statistics' : 'All completed matches');
  const mb = $('.mb', m);
  try {
    const rows = await get(`stats/batting-positions/${id}`, params);
    const has = r => r.innings > 0 || r.outs > 0, c = (t, f) => ({ t, f: r => has(r) ? f(r) : '–' });
    mb.innerHTML = `<div class="tw">${table([{ t: 'No.', f: r => `<b>${r.position}</b>` }, c('Inns', r => r.innings), c('Runs', r => `<b>${r.runs}</b>`), c('Balls', r => r.balls),
      c('HS', r => r.highestScore + (r.highestScoreNotOut ? '*' : '')), c('Avg', r => n1(r.outs ? r.runs / r.outs : r.runs, 2)), c('SR', r => r.balls ? n1(r.runs * 100 / r.balls) : '–'),
      c('4s', r => r.fours), c('6s', r => r.sixes), c('50s', r => r.fifties), c('100s', r => r.hundreds), c('NO', r => r.notOuts), c('Ducks', r => r.ducks)], rows, { rowAttr: r => has(r) ? '' : 'class="none"' })}</div>
      <div class="hint mt">Position = order in which batters came to the crease (openers are 1 and 2).</div>`;
  } catch (e) { if (e.name === 'AbortError') m.remove(); else mb.innerHTML = `<div class="err">${esc(e.message)}</div>`; }
}

/* ───────────── Statistics ───────────── */
route('stats', async view => {
  if (SF.lid !== C.lid) { Object.assign(SF, { lid: C.lid, sort: null, q: '' }); clearEventFilters(SF); }
  setTop('Statistics', C.league?.name || '');
  const draw = () => {
    const cats = CATS.filter(c => SF.source === 'nets' ? c.nets : !c.netsOnly);
    if (!cats.find(c => c.id === SF.cat)) SF.cat = 3;
    const cat = CATS.find(c => c.id === SF.cat);
    const nf = activeFilterCount(SF);
    view.innerHTML = `
      <div class="bar"><div class="seg">${[['matches', 'Matches'], ['nets', 'Nets']].map(([k, t]) => `<button data-src="${k}" class="${SF.source === k ? 'on' : ''}">${t}</button>`).join('')}</div>
        ${searchBox(cat.team ? 'Search team' : cat.aw ? 'Search session' : 'Search player', SF.q)}
        ${cat.aw ? '' : `<button class="btn" id="fbtn">${icon('filter', 16)} Filters${nf ? ` <span class="pill gold">${nf}</span>` : ''}</button>`}
        ${cat.aw ? '' : `<button class="btn" id="cbtn">${icon('cols', 16)} Columns</button>`}<span class="count" id="scount"></span></div>
      ${chips(cats.map(c => [c.id, c.t]), SF.cat, 'data-cat')}
      <div id="slist" class="mt"></div>`;
    $$('[data-src]', view).forEach(b => b.onclick = () => { SF.source = b.dataset.src; SF.sort = null; draw(); });
    onChips(view, v => { SF.cat = +v; SF.sort = null; draw(); }, 'cat');
    $('#view input[type=search]').oninput = debounce(e => { SF.q = e.target.value.trim(); list(); });
    $('#fbtn') && ($('#fbtn').onclick = () => openFilters('Filters', SF, { venue: SF.source !== 'nets', role: !cat.team && !cat.ps && SF.source !== 'nets', debut: cat.id === 8 }, draw));
    $('#cbtn') && ($('#cbtn').onclick = () => {
      const all = catCols(cat, SF.source), key = SF.source + ':' + cat.id, h = hiddenCols(), hid = h[key] || [];
      const m = modal('Columns', `<div class="checks">${all.map(([k, t]) => `<label><input type="checkbox" value="${k}" ${hid.includes(k) ? '' : 'checked'}>${esc(t)} <span class="hint">${esc(k.replace(/([a-z])([A-Z])/g, '$1 $2'))}</span></label>`).join('')}</div><div class="row mt2" style="justify-content:flex-end"><button class="btn" data-all>Show all</button><button class="btn pri" data-ok>Done</button></div>`, cat.t);
      $('[data-all]', m).onclick = () => $$('input', m).forEach(i => i.checked = true);
      $('[data-ok]', m).onclick = () => { h[key] = $$('input', m).filter(i => !i.checked).map(i => i.value); saveHidden(h); m.remove(); list(); };
    });
    const list = () => {
      const host = $('#slist');
      if (cat.aw) {
        return pager(host, {
          loader: skip => get('stats/nets/awards/page', { skip, take: 20, q: SF.q }), countEl: $('#scount'), empty: ['No awards yet', ''],
          wrap: h => `<div class="tw">${table([{ t: 'Session', l: 1, cls: 'nm' }, { t: 'Player of session', l: 1 }, { t: 'Best batsman', l: 1 }, { t: 'Best bowler', l: 1 }, { t: 'Best fielder', l: 1 }], []).replace('<tbody data-list></tbody>', `<tbody data-list>${h}</tbody>`)}</div>`,
          draw: it => it.map(r => `<tr><td class="l nm stk"><a href="#/l/${C.lid}/nets/${r.sessionId}">${esc(r.sessionName)}</a><span class="dis">${esc(fmtDate(r.sessionDateUtc))}</span></td>${['playerOfTheSessionName', 'bestBatsmanName', 'bestBowlerName', 'bestFielderName'].map(k => `<td class="l">${esc(r[k] || '–')}</td>`).join('')}</tr>`).join('')
        });
      }
      const hid = hiddenCols()[SF.source + ':' + cat.id] || [];
      const cols = catCols(cat, SF.source).filter(c => !hid.includes(c[0]));
      const sort = SF.sort || cat.sort;
      const posBtn = cat.id === 3 && SF.source !== 'nets';
      const roleParams = () => ({ asCaptain: SF.role === 'captain', asPlayer: SF.role === 'player', captainPlayerId: SF.captainId, captainOpponentSide: SF.captainId && SF.capSide === 'opp' });
      const V = cat.team ? TEAMVAL : cat.ps ? PSVAL : VAL;
      const first = cat.team ? { t: 'Team', l: 1, cls: 'nm', f: r => `<div class="row" style="gap:10px">${tlogo(r.teamId, r.teamName).replace('class="tlogo', 'style="width:32px;height:32px;font-size:12px" class="tlogo')}<a href="#/l/${C.lid}/teams/${r.teamId}">${esc(r.teamName)}</a></div>`, sort: 'TeamName' }
        : cat.ps ? { t: 'Partnership', l: 1, cls: 'nm', f: r => `<a href="#/l/${C.lid}/players/${r.playerId}">${esc(r.playerName)}</a> <span class="hint">&amp;</span> <a href="#/l/${C.lid}/players/${r.partnerId}">${esc(r.partnerName)}</a>`, sort: 'PartnershipName' }
          : { t: 'Player', l: 1, cls: 'nm', f: r => `<div class="row" style="gap:10px">${av(r.playerId, r.playerName, 'sm')}<a href="#/l/${C.lid}/players/${r.playerId}">${esc(r.playerName)}</a>${posBtn ? `<button class="posb" data-pos="${r.playerId}" title="Record at each batting position" aria-label="Batting positions of ${esc(r.playerName)}">1–11</button>` : ''}</div>`, sort: 'PlayerName' };
      const tcols = [{ t: '#', cls: 'rk', f: (r, i) => r._i }, first, ...cols.map(([k, t]) => ({ t, sort: k, cls: k === sort ? 'hl' : '', f: r => { const v = V[k] ? V[k](r) : r[camel(k)]; return v == null ? '0' : typeof v === 'number' ? n0(v) : v; } }))];
      const tableHead = table(tcols, [], { sortKey: sort, asc: SF.asc, stickyFirst: false });
      let idx = 0;
      const p = pager(host, {
        countEl: $('#scount'), empty: ['No stats for these filters', 'Try clearing a filter.'],
        loader: skip => {
          if (skip === 0) idx = 0;
          const base = { skip, take: 25, q: SF.q, ...dateParams(SF), ...eventParams(SF), venueId: SF.venueId };
          if (cat.team) return get('stats/teams/page', { ...base, sort, dir: SF.asc ? 'asc' : 'desc' });
          if (cat.ps) return get('stats/partnerships/page', { ...base, sort, ascending: SF.asc });
          return get('stats/leaderboard/page', { ...base, sort, dir: SF.asc ? 'asc' : 'desc', source: SF.source === 'nets' ? 'nets' : '', attendanceFromDebut: SF.fromDebut, ...roleParams() });
        },
        wrap: h => `<div class="tw">${tableHead.replace('<tbody data-list></tbody>', `<tbody data-list>${h}</tbody>`)}</div>`,
        draw: it => it.map(r => { r._i = ++idx; return `<tr>${tcols.map((c, i) => `<td class="${c.cls || ''} ${c.l ? 'l' : ''} ${i === 1 ? 'stk' : ''}">${c.f(r)}</td>`).join('')}</tr>`; }).join('')
      });
      host.onclick = e => {
        const pb = e.target.closest('[data-pos]');
        if (pb) { positionsModal(pb.dataset.pos, pb.parentElement.querySelector('a').textContent, { ...h2hParams(SF), ...roleParams() }, activeFilterCount(SF) > 0); return; }
        const th = e.target.closest('th[data-sort]'); if (!th) return; const k = th.dataset.sort; SF.asc = k === sort ? !SF.asc : (k === 'PlayerName' || k === 'TeamName' || k === 'PartnershipName'); SF.sort = k; list(); };
      return p;
    };
    list();
  };
  draw();
});

/* ───────────── Rankings ───────────── */
const RF = { cat: 'batting', q: '', from: '', to: '', formatIds: [], tournamentIds: [], seriesIds: [], matchIds: [], lid: null };
const RCATS = [['batting', 'Batting'], ['bowling', 'Bowling'], ['allrounder', 'All-rounder'], ['fielder', 'Fielding'], ['captain', 'Captain'], ['team', 'Team']];
route('rankings', async view => {
  if (RF.lid !== C.lid) { RF.lid = C.lid; clearEventFilters(RF); RF.q = ''; }
  setTop('Rankings', C.league?.name || '');
  const draw = () => {
    const nf = activeFilterCount(RF);
    view.innerHTML = `<div class="bar">${searchBox(RF.cat === 'team' ? 'Search team' : 'Search player', RF.q)}<button class="btn" id="fbtn">${icon('filter', 16)} Filters${nf ? ` <span class="pill gold">${nf}</span>` : ''}</button><span class="count" id="rcount"></span></div>
      ${chips(RCATS, RF.cat, 'data-rc')}<div id="pod"></div><div id="rlist" class="mt"></div>`;
    onChips(view, v => { RF.cat = v; draw(); }, 'rc');
    $('#view input[type=search]').oninput = debounce(e => { RF.q = e.target.value.trim(); list(); });
    $('#fbtn').onclick = () => openFilters('Ranking filters', RF, {}, draw);
    const isTeam = RF.cat === 'team';
    const link = r => isTeam ? '#' : `#/l/${C.lid}/players/${r.playerId}`;
    const pic = (r, cls) => isTeam ? `<div class="av ini ${cls}">${esc(initials(r.playerName.split(' · ')[0]))}</div>` : av(r.playerId, r.playerName, cls);
    const row = r => `<a class="rk ${r.rank <= 3 ? 'top' + r.rank : ''}" href="${link(r)}"><span class="n">${r.rank}</span>${pic(r, '')}<div class="grow" style="min-width:0"><div class="t ellip">${esc(r.playerName)}</div><div class="s ellip">${esc(r.detail || '')}</div>${bestRank(r)}</div><div class="pv"><b>${esc(r.primaryValue)}</b><span>${esc(r.primaryLabel)}</span></div>${r.secondaryLabel ? `<div class="pv hide-sm"><b>${esc(r.secondaryValue)}</b><span>${esc(r.secondaryLabel)}</span></div>` : ''}</a>`;
    let turn = 0;
    const list = () => {
      const my = ++turn;   // an older search must not draw its podium over the newer one
      $('#pod').innerHTML = '';
      pager($('#rlist'), {
        countEl: $('#rcount'), empty: ['No rankings yet', 'Rankings appear after matches are played.'],
        loader: async skip => {
          const r = await get('stats/rankings/page', { skip, take: 20, q: RF.q, category: RF.cat, ...dateParams(RF), ...eventParams(RF) });
          if (my === turn && $('#pod') && skip === 0 && !RF.q && r.items.length >= 3) {
            const t = r.items.slice(0, 3), order = [t[1], t[0], t[2]];
            $('#pod').innerHTML = `<div class="podium">${order.map(x => `<a class="pod p${x.rank}" href="${link(x)}">${pic(x, 'lg')}<span class="medal">${['🥇', '🥈', '🥉'][x.rank - 1]}</span><b class="ellip">${esc(x.playerName)}</b><span class="v">${esc(x.primaryValue)} <small>${esc(x.primaryLabel)}</small></span>${bestRank(x)}</a>`).join('')}</div>`;
          }
          return r;
        },
        wrap: h => `<div class="grid" style="gap:8px" data-list>${h}</div>`,
        draw: it => it.map(row).join('')
      });
    };
    list();
  };
  draw();
});

/* ───────────── Hall of Fame ───────────── */
const HCATS = [['potm', 'Player of the Match', '🏅'], ['captain', 'Captain Win Trophies', '🎖️'], ['tourchamp', 'Tournament Champions', '🏆'], ['serieschamp', 'Series Champions', '🏆'], ['potour', 'Player of the Tournament', '⭐'], ['poseries', 'Player of the Series', '⭐'], ['bestbat', 'Best Batsman', '🏏'], ['bestbowl', 'Best Bowler', '🎯'], ['bestfield', 'Best Fielder', '🧤']];
const HF = { cat: 'potm', q: '', formatIds: [], tournamentIds: [], seriesIds: [], matchIds: [], lid: null };
route('halloffame', async view => {
  if (HF.lid !== C.lid) { HF.lid = C.lid; clearEventFilters(HF); HF.q = ''; }
  setTop('Hall of Fame', C.league?.name || '');
  const draw = () => {
    const nf = activeFilterCount(HF), c = HCATS.find(x => x[0] === HF.cat);
    view.innerHTML = `<div class="bar">${searchBox('Search player', HF.q)}<button class="btn" id="fbtn">${icon('filter', 16)} Filters${nf ? ` <span class="pill gold">${nf}</span>` : ''}</button><span class="count" id="hcount"></span></div>
      ${chips(HCATS.map(x => [x[0], x[1]]), HF.cat, 'data-hc')}
      <div class="cta mt2" style="margin-bottom:14px"><div style="font-size:40px">${c[2]}</div><div class="grow"><b class="h2">${esc(c[1])}</b><div class="muted">Most trophies in ${esc(C.league?.name || 'this league')}</div></div></div><div id="hlist"></div>`;
    onChips(view, v => { HF.cat = v; draw(); }, 'hc');
    $('#view input[type=search]').oninput = debounce(e => { HF.q = e.target.value.trim(); list(); });
    $('#fbtn').onclick = () => openFilters('Hall of Fame filters', HF, { dates: false }, draw);
    const list = () => pager($('#hlist'), {
      countEl: $('#hcount'), empty: ['No trophies yet', 'Awards appear once matches and events are completed.'],
      loader: skip => get('hall-of-fame/page', { skip, take: 20, q: HF.q, category: HF.cat, ...eventParams(HF) }),
      wrap: h => `<div class="grid" style="gap:8px" data-list>${h}</div>`,
      draw: it => it.map(r => `<a class="rk ${r.rank <= 3 ? 'top' + r.rank : ''}" href="#/l/${C.lid}/players/${r.playerId}"><span class="n">${r.rank}</span>${av(r.playerId, r.playerName)}<div class="grow" style="min-width:0"><div class="t ellip">${esc(r.playerName)}</div><div class="s ellip">${esc(r.detail || '')}</div></div><div class="pv"><b>${r.trophies}</b><span>${r.trophies === 1 ? 'trophy' : 'trophies'}</span></div></a>`).join('')
    });
    list();
  };
  draw();
});

/* ───────────── Strength Meter (port of StrengthScores.cs) ───────────── */
const U = (v, s, f) => f <= s ? (v >= f ? 1 : 0) : Math.min(1, Math.max(0, (v - s) / (f - s)));
const LB = (v, best, worst) => !isFinite(v) ? 0 : v <= best ? 1 : v >= worst ? 0 : (worst - v) / (worst - best);
const SS = {
  bat(p) {
    const inn = p.inningsBatted || 0, balls = p.ballsFaced || 0; if (inn <= 0 && balls <= 0) return 0;
    const avg = p.dismissals > 0 ? p.runs / p.dismissals : p.runs, sr = balls > 0 ? p.runs * 100 / balls : 0;
    const bnd = (p.fours || 0) + (p.sixes || 0) * 1.5, mil = Math.min(100, (p.fifties || 0) * 18 + (p.hundreds || 0) * 35);
    const raw = U(avg, 8, 42) * 100 * .34 + U(sr, 70, 155) * 100 * .24 + U(p.runs, 8, 90) * 100 * .24 + U(p.highestScore || 0, 8, 55) * 100 * .08 + U(bnd, 2, 25) * 100 * .05 + mil * .05;
    return Math.min(100, raw * (.82 + .18 * Math.min(1, Math.max(inn / 4, balls / 40))));
  },
  bowl(p) {
    const b = p.oversBowledBalls || 0, w = p.wickets || 0; if (b <= 0) return 0;
    const ov = b / 6, econ = p.runsConceded * 6 / b, avg = w > 0 ? p.runsConceded / w : Infinity, sr = w > 0 ? b / w : Infinity;
    const raw = LB(econ, 5, 11) * 100 * .28 + LB(avg, 12, 36) * 100 * .22 + LB(sr, 10, 28) * 100 * .12 + U(w, 1, 8) * 100 * .32 + U(p.maidens || 0, 0, 4) * 100 * .06;
    return Math.min(100, raw * (.80 + .20 * Math.min(1, Math.max(ov / 6, w / 4))));
  },
  field(p) {
    const m = p.matches || 0; const a = fpm(p); if (m <= 0 && a <= 0) return 0;
    const dpm = m > 0 ? a / m : a;
    const raw = U(dpm, .15, 1.1) * 55 + U(a, 1, 8) * 30 + U(p.stumpings || 0, 0, 4) * 15 - U(p.droppedCatches || 0, 0, 5) * 25;
    return Math.max(0, Math.min(100, raw * (.8 + .2 * Math.min(1, m / 5))));
  },
  cap(p) {
    const cm = p.captainMatches || 0; if (cm <= 0) return 0;
    const wp = ((p.captainWon || 0) + (p.captainTied || 0) * .5) / cm * 100;
    const raw = wp * .62 + U(p.captainWon || 0, 0, 6) * 100 * .25 + U(cm, 1, 8) * 100 * .13;
    return Math.min(100, raw * (.78 + .22 * Math.min(1, cm / 4)));
  },
  exp(p) { return Math.min(100, U(p.matches || 0, 0, 10) * 100 * .42 + U(p.inningsBatted || 0, 0, 12) * 100 * .22 + U((p.oversBowledBalls || 0) / 6, 0, 16) * 100 * .14 + U((p.tournaments || 0) + (p.series || 0), 0, 5) * 100 * .12 + U(p.sessions || 0, 0, 8) * 100 * .10); },
  scale(raw, max) { if (raw <= 0) return 0; if (max <= .01) return Math.round(Math.min(100, raw)); const rel = 100 * raw / max; return Math.round(Math.max(0, Math.min(100, Math.min(raw * .28 + rel * .72, Math.max(raw + 18, raw * 1.22))))); }
};
const leagueRatings = () => cached('ratings', async () => {
  const rows = []; for (let s = 0; ; s += 100) { const p = await get('stats/leaderboard/page', { skip: s, take: 100, sort: 'Matches' }); rows.push(...p.items); if (rows.length >= p.totalCount || !p.items.length) break; }
  const raw = rows.map(p => { const b = SS.bat(p), w = SS.bowl(p); return { id: p.playerId, name: p.playerName, bat: b, bowl: w, field: SS.field(p), ar: b > 0 && w > 0 ? Math.sqrt(b * w) : 0, cap: SS.cap(p), exp: SS.exp(p) }; });
  const K = ['bat', 'bowl', 'field', 'ar', 'cap', 'exp'], max = {}; K.forEach(k => max[k] = Math.max(0, ...raw.map(r => r[k])));
  const out = new Map(); raw.forEach(r => { const o = { id: r.id, name: r.name }; K.forEach(k => o[k] = SS.scale(r[k], max[k])); out.set(r.id, o); });
  return out;
});
const ZERO = { bat: 0, bowl: 0, field: 0, ar: 0, cap: 0, exp: 0 };
const overall = (r, cap) => Math.round((r.bat + r.bowl + r.field + r.ar + r.exp + (cap ? r.cap : 0)) / (cap ? 6 : 5));
function sideRating(ids, R, capId) {
  const rs = ids.map(i => R.get(i) || ZERO); if (!rs.length) return { ...ZERO };
  const a = k => Math.round(rs.reduce((s, r) => s + r[k], 0) / rs.length);
  return { bat: a('bat'), bowl: a('bowl'), field: a('field'), ar: a('ar'), exp: a('exp'), cap: capId ? (R.get(capId)?.cap || 0) : a('cap') };
}
const SKL = [['bat', 'Batting', 'Bat'], ['bowl', 'Bowling', 'Bowl'], ['field', 'Fielding', 'Field'], ['ar', 'All-rounder', 'AR'], ['exp', 'Experience', 'Exp'], ['cap', 'Captaincy', 'Cap']];
function radar(sides) {
  const W = 320, c = 160, R = 118, n = SKL.length, pt = (i, v) => { const a = -Math.PI / 2 + i * 2 * Math.PI / n; return [c + Math.cos(a) * R * v / 100, c + Math.sin(a) * R * v / 100]; };
  let g = [25, 50, 75, 100].map(l => `<polygon points="${SKL.map((_, i) => pt(i, l).join(',')).join(' ')}" fill="none" stroke="#E4E9F1"/>`).join('');
  g += SKL.map(([, t], i) => { const [x, y] = pt(i, 122); return `<line x1="${c}" y1="${c}" x2="${pt(i, 100)[0]}" y2="${pt(i, 100)[1]}" stroke="#E4E9F1"/><text x="${x}" y="${y + 4}" font-size="11" text-anchor="middle" fill="#576579">${t}</text>`; }).join('');
  g += sides.map(s => `<polygon points="${SKL.map(([k], i) => pt(i, s.r[k]).join(',')).join(' ')}" fill="${s.color}" fill-opacity=".16" stroke="${s.color}" stroke-width="2.5"/>`).join('');
  return `<svg viewBox="-30 -10 380 340" class="chart" style="max-width:420px;margin:auto;display:block">${g}</svg>`;
}
const SM = { mode: 'teams', a: '', b: '', capA: '', capB: '', pa: [], pb: [], lid: null };
route('strength', async view => {
  if (SM.lid !== C.lid) Object.assign(SM, { lid: C.lid, a: '', b: '', capA: '', capB: '', pa: [], pb: [] });
  setTop('Strength Meter', C.league?.name || '');
  view.innerHTML = '<div class="spin"></div>';
  const [R, teams, players] = await Promise.all([leagueRatings(), allTeams(), allPlayers()]);
  const activeP = players.filter(p => p.isActive), activeT = teams.filter(t => t.isActive);
  const pname = id => players.find(p => p.id === id)?.fullName || R.get(id)?.name || 'Player';
  const draw = async () => {
    const opt = (list, sel, ph) => `<option value="">${ph}</option>` + list.map(x => `<option value="${x.id}" ${x.id === sel ? 'selected' : ''}>${esc(x.name || x.fullName)}</option>`).join('');
    let picker = '';
    if (SM.mode === 'teams') picker = `<div class="grid g2"><div class="card pad"><b>Team A</b><select class="sel mt" data-k="a" style="width:100%">${opt(activeT, SM.a, 'Pick team A')}</select></div><div class="card pad"><b>Team B</b><select class="sel mt" data-k="b" style="width:100%">${opt(activeT, SM.b, 'Pick team B')}</select></div></div>`;
    else picker = `<div class="grid g2">${[['pa', 'capA', 'Side A'], ['pb', 'capB', 'Side B']].map(([k, ck, t]) => `<div class="card pad"><div class="row between"><b>${t}</b><span class="hint">${SM[k].length} players</span></div>
      <select class="sel mt" data-add="${k}" style="width:100%"><option value="">+ Add player</option>${activeP.filter(p => !SM.pa.includes(p.id) && !SM.pb.includes(p.id)).map(p => `<option value="${p.id}">${esc(p.fullName)}</option>`).join('')}</select>
      <div class="row wrap mt" style="gap:6px">${SM[k].map(id => `<span class="pill ${id === SM[ck] ? 'gold' : ''}">${esc(pname(id))} <a href="#" data-cap="${ck}:${id}" title="Make captain" style="color:inherit">${id === SM[ck] ? '(C)' : 'C'}</a> <a href="#" data-rm="${k}:${id}" style="color:inherit">×</a></span>`).join('') || '<span class="hint">No players yet</span>'}</div></div>`).join('')}</div>`;
    let sides = [];
    if (SM.mode === 'teams') {
      for (const [k, color] of [['a', '#1D5FD0'], ['b', '#E3A528']]) if (SM[k]) { const t = await get(`teams/${SM[k]}`); const ids = (t.playingPlayerIds?.length ? t.playingPlayerIds : t.playerIds) || []; sides.push({ title: t.name, ids, cap: t.captainPlayerId, color }); }
    } else {
      if (SM.pa.length) sides.push({ title: 'Side A', ids: SM.pa, cap: SM.capA, color: '#1D5FD0' });
      if (SM.pb.length) sides.push({ title: 'Side B', ids: SM.pb, cap: SM.capB, color: '#E3A528' });
    }
    sides.forEach(s => { s.r = sideRating(s.ids, R, s.cap); s.o = overall(s.r, !!s.cap); });
    let res = '';
    if (sides.length) {
      const top = [...sides].sort((x, y) => y.o - x.o), tie = sides.length > 1 && top[0].o === top[1].o;
      res = `${sides.length > 1 ? `<div class="cta mt2"><div class="grow"><b class="h2">${tie ? `Evenly matched at ${top[0].o}` : `${esc(top[0].title)} look stronger`}</b><div class="muted">${sides.map(s => `${esc(s.title)} ${s.o}`).join('  ·  ')}</div></div></div>` : ''}
        <div class="grid g2 mt">
          <div class="card pad">${radar(sides)}<div class="legend" style="justify-content:center">${sides.map(s => `<span><i style="background:${s.color}"></i>${esc(s.title)} · ${s.o}</span>`).join('')}</div></div>
          <div class="card pad">${SKL.map(([k, t]) => `<div style="margin-bottom:12px"><div class="row between"><b>${t}</b><span class="hint">${sides.map(s => s.r[k]).join(' vs ')}</span></div>${sides.map(s => `<div class="meter mt" style="margin-top:6px"><i style="width:${s.r[k]}%;background:${s.color}"></i></div>`).join('')}</div>`).join('')}</div>
        </div>
        ${sides.map(s => `<div class="sect">${esc(s.title)} · players</div><div class="tsmall">${table([{ t: 'Player', l: 1, cls: 'nm', f: id => `<div class="row" style="gap:10px">${av(id, pname(id), 'sm')}<a href="#/l/${C.lid}/players/${id}">${esc(pname(id))}</a>${id === s.cap ? ' <span class="pill gold">C</span>' : ''}</div>` }, ...SKL.map(([k, , s]) => ({ t: s, f: id => (R.get(id) || ZERO)[k] })), { t: 'Overall', f: id => `<b class="hl">${overall(R.get(id) || ZERO, id === s.cap)}</b>` }], [...s.ids].sort((x, y) => overall(R.get(y) || ZERO) - overall(R.get(x) || ZERO)))}</div>`).join('')}`;
    } else res = emptyBox(SM.mode === 'teams' ? 'Pick two teams to compare' : 'Add players to both sides', 'Ratings use every match played in this league.');
    view.innerHTML = `<div class="bar"><div class="seg">${[['teams', 'Compare teams'], ['players', 'Build sides']].map(([k, t]) => `<button data-mode="${k}" class="${SM.mode === k ? 'on' : ''}">${t}</button>`).join('')}</div><span class="hint grow">Scores 0–100 from batting, bowling, fielding, all-round, experience and captaincy records.</span></div>${picker}${res}`;
    $$('[data-mode]', view).forEach(b => b.onclick = () => { SM.mode = b.dataset.mode; draw(); });
    $$('select[data-k]', view).forEach(s => s.onchange = () => { SM[s.dataset.k] = s.value; draw(); });
    $$('select[data-add]', view).forEach(s => s.onchange = () => { if (s.value) { SM[s.dataset.add].push(s.value); draw(); } });
    $$('[data-rm]', view).forEach(a => a.onclick = e => { e.preventDefault(); const [k, id] = a.dataset.rm.split(':'); SM[k] = SM[k].filter(x => x !== id); const ck = k === 'pa' ? 'capA' : 'capB'; if (SM[ck] === id) SM[ck] = ''; draw(); });
    $$('[data-cap]', view).forEach(a => a.onclick = e => { e.preventDefault(); const [k, id] = a.dataset.cap.split(':'); SM[k] = SM[k] === id ? '' : id; draw(); });
  };
  await draw();
});
