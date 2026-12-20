# Flutter implementation plan — source review 2026-12-03

Targets: Android, iOS, Windows. All implementation stays in FlutterClient.
The existing API, MAUI, web, and repository configuration are read-only inputs.

## Reviewed source changes

The checkout has 56 modified tracked files and new controller/service files;
these changes predate this review. The current source baseline is recorded in
`tool/review-2026-12-03.sha256.json`. The original baseline is retained separately.
Splitting ApiControllers.cs into controllers does not itself change client routes.

| Source change | Flutter action |
|---|---|
| LoginResponse.Subscription and X-Cric360-Subscription response header | Persist dates per account/league; evaluate Trial/Active/Grace/Expired offline |
| AuthService.CanWrite and LeagueWriteGuardMiddleware expiry restrictions | Disable local mutations after grace; preserve queued changes; continue pulls; resume sending after renewal |
| Server-side bearer sessions, logout, 429 login throttle | Preserve opaque token; best-effort revoke captured token on logout; show server errors; handle session expiry without deleting local data |
| NetSession startedByUserId/startedOnDeviceId and SyncController owner checks | Stamp setup/legacy mutation; guard edit, scoring, undo, completion and deletion |
| LeagueSubscriptionsController + MAUI subscription page | Platform-only payment history, record fee, void with reason, change trial end |
| DataFreshness / PageLoadGate (local 15min, API 2min) | Invalidate after changes and sync; retain loaded pages; bounded refresh on return/resume |
| SQLite private cache, WAL, synchronous=NORMAL, busy_timeout | Configure Flutter's separate SQLite database for WAL and bounded lock waiting |
| Auction manual completion in JPL2/JPL3 Notes | Decode DONE accurately; preserve packed metadata; port creator completion; full auction execution still separate work |
| MAUI stats overlays extracted to templates | Preserve partnership and player-history behavior in eventual dedicated stats UI; this is not a new API |

## Execution order

1. Implemented subscription date parsing/persistence, offline phase evaluation, session revocation, and nets ownership guards.
2. Implemented platform payment history, recording, void-with-reason and trial date editing; home league warnings are once daily per phase.
3. Implemented SQLite schema v3 with durable deferred rows. Pulls retain pending edits; successful push acknowledgement removes superseded deferred state atomically. Renewal resumes uploads.
4. Added tests for series completion/ties and tournament quarter-finals, playoffs, semi-finals, final-only and round-robin-only progression.
5. Added WAL/busy timeout, retained module pages, 15min local/2min online freshness and invalidation after mutations. Analysis/build verification is recorded in VALIDATION.md.
6. Continue remaining parity work below; do not label the app a complete MAUI replacement yet.

## Existing Flutter coverage and remaining work

- Implemented foundation: role-based navigation, secure session, account/league-separated SQLite,
  paginated/searchable catalog, players/teams/venues/formats, expense/booking rows,
  manual outbox sync, offline match/nets scoring and scorecards, event fixtures,
  cached statistics/rankings/hall of fame, strength calculations.
- Event progression tests cover all generated single-pool bracket formats and series wins/ties.
  Multi-group scheduling, awards, custom pairing, qualification envelopes and exact MAUI
  tournament presentation still require broader parity work.
- Full auction setup/run/report parity (blind bids, jokers, captain claims and draft groups)
  remains incomplete. Creator manual completion is implemented for supported JPL2/JPL3
  records, with fixed DONE/history positions and clearing the open round without awarding
  unsold players. Unknown/legacy formats are rejected for editing. Do not invent API routes
  for local MAUI actions. Undoing picks/reopening belongs to the remaining auction run UI.
- Advanced scoring gaps include complete wicket/extra combinations, dropped catches,
  award calculations/selection, and live publishing.
- Dedicated statistics filters, partnership/player history, public profiles, and exact
  visual parity across the 47 current MAUI XAML pages remain incomplete.
- Windows build needs Visual Studio Desktop development with C++/CMake/SDK and plugin symlink support.
  iOS build/signing requires macOS with Xcode. No signed binaries claimed.
- Performance improvements require device measurements; pagination, indexed relations,
  batched writes and cached calculation are implementation choices, not benchmark results.

## Validation

Use isolated SQLite databases and mocked HTTP for contract/workflow tests. Do not
create payments or sports records against the live server during automated checks.
Run analyzer, Flutter tests, Android debug build and source hash verification.
Record actual outcomes in VALIDATION.md after checks finish.
