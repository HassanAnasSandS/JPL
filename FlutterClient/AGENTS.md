# Flutter port boundary

The user explicitly requires that all pre-existing MAUI, .NET API, web-client,
configuration, and other repository files remain untouched. Work only within
`FlutterClient/`. Do not change the parent solution or project files. Reuse the
existing API contracts; do not change the server to accommodate this client.

Do not claim MAUI parity or a performance improvement until verified. Track
remaining differences in `docs/PARITY.md`. Preserve Admin local-first behavior,
account/league isolation, and manual synchronization. Never silently discard a
sync conflict or submit scoring changes under another device's ownership.
