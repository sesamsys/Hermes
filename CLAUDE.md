# Hermes

Read `HANDOFF.md` first: it has the project context, the user's working preferences, the build commands and the architecture.

**On the `windows-port` branch, on Windows:** also read `docs/Windows.md`. It says which of these instructions apply there (macOS-only steps such as `Support/install.sh` don't) and has the Windows build, test and sign-in steps.

- After every change, build, install and relaunch the app without asking: `Support/install.sh` (Release build, team-signed, installed to /Applications, which Siri and Shortcuts need).
- Keep `LibHermes/api.go`, the history response types in `LibHermes/secure_history.go`, and `App/Core/Models.swift` in sync. `Core/` is only the C bridge.
