# Validation — 2026-12-03

## Completed checks

- Dart analyzer: **No issues found** (`dart analyze lib test`).
- Flutter suite: **43 tests passed**, including SQLite transaction rollback,
  account/league separation, pending/conflicted outbox preservation, snapshot
  watermarks, durable deferred pulls, expiry/renewal, revoked-session response
  isolation, logout token capture, nets ownership, scoring arithmetic, event
  brackets, packed auction completion and payment form API contracts.
- Widget layouts: login at 360 and 1280 pixels, subscription page/payment form
  at 360 and 1280 pixels. Mocked API data only; no production records created.
- Subscription page screenshots visually inspected with OpenSans/Material icons:
  [phone](previews/subscription-360.png), [desktop](previews/subscription-1280.png).
- Source preservation: **2,212 pre-existing files unchanged** against
  `tool/review-2026-12-03.sha256.json`. The older baseline is retained; independent
  API/MAUI edits were already present when this review started.

## Build checks

- Android debug APK: build running; outcome will be recorded here after completion.
- Windows: prior environment inspection found missing Visual Studio C++/CMake/SDK
  components and plugin symlink support. No successful Windows build claimed.
- iOS: project present, but not compiled or signed on this Windows workstation.
  Requires a Mac with Xcode and signing configuration.

## Limits of this validation

Mock HTTP tests validate client behavior against the reviewed source contracts.
They do not prove the currently deployed server matches this uncommitted checkout.
Real-device scoring, sync with a test league, upgrade from an installed Flutter
build, signed release builds, accessibility and performance profiling still need
verification. The SQLite schema v3 introduces durable deferred pulls; fresh schema
behavior is tested, but a released-device migration has not been exercised.

Full MAUI visual/feature parity remains incomplete; see [PARITY.md](PARITY.md).
No measured claim that Flutter is faster than MAUI is made.
