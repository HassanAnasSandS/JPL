# Cric360 Flutter client

Independent Android, iOS and Windows client alongside MAUI. All port code lives
inside FlutterClient. Existing API, web and MAUI projects remain read-only inputs.

This is an in-progress port, not yet a complete MAUI replacement. See
[the source review and parity plan](docs/PARITY.md) and [validation](docs/VALIDATION.md).

## Run

The lockfile was resolved with Flutter 3.50.0 / Dart 3.14.0. Use that SDK or a
compatible later SDK. Material widgets come from the material_ui package.

```powershell
flutter pub get
flutter run -d windows
flutter run -d <android-device-id>
```

Default API: https://cric360.shoptick.shop/. Select a test server with
`--dart-define=API_BASE_URL=https://your-server.example/`.

Use an existing account. Admin data is local and account/league separated;
open **Sync logs > Sync now** to download it on the first device login.
Admin feature pages never silently fall back to server calls. User/Guest roles
read online APIs. SuperAdmin manages users/leagues. No admin password is shipped.

This app has its own app ID and database. It does not open or migrate MAUI data.
Logout clears the secure session and attempts server token revocation, preserving
unsynced work. After subscription grace expires, editing stops and pending writes
stay queued; sync still downloads changes and can resume uploads after renewal.
Platform subscription payments record fees already received outside the app;
they do not charge an account. Automated checks use mocked HTTP, not live payments.

## Verify and build

```powershell
dart analyze lib test
flutter test --no-pub --timeout 45s
flutter build apk --debug --no-pub
flutter build windows
# On a Mac with Xcode and configured signing:
flutter build ios
```

On this workstation the working SDK is E:/TournamentSchedulerByCric360/tools/flutter.
The unrelated flutter file on system PATH is unusable. Invoke the SDK directly:

```powershell
$dartExe = 'E:/TournamentSchedulerByCric360/tools/flutter/bin/cache/dart-sdk/bin/dart.exe'
$flutterTool = 'E:/TournamentSchedulerByCric360/tools/flutter/bin/cache/flutter_tools.snapshot'
& $dartExe $flutterTool test --no-pub --timeout 45s
& $dartExe $flutterTool build apk --debug --no-pub
```

Windows needs Visual Studio Desktop development with C++, CMake, Windows SDK and
plugin symlink support. iOS compilation/signing requires macOS and Xcode.

Verify source preservation against the start of the December 3 review:

```powershell
./tool/Verify-OriginalFiles.ps1 -Baseline review-2026-12-03.sha256.json
```

The initial original-files.sha256.json is retained separately. It reports the
independent API/MAUI changes that prompted this review. Do not revert those changes
to make the old snapshot pass. See docs/PARITY.md for remaining work and limitations.
