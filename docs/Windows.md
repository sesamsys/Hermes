# Windows port

The `windows-port` branch forks the macOS app to run natively on Windows. `main` stays the
macOS app. This file is the Windows counterpart of `HANDOFF.md`: read that for the project,
the architecture and LibHermes, and this for what differs on Windows.

## What applies from the macOS docs

| macOS docs say | On Windows |
|---|---|
| Build, install and relaunch after every change with `Support/install.sh` | Doesn't apply (Xcode, `/Applications`). Run the Go checks below, and rebuild what you changed (`hermesd`, or `Windows/install-signin.ps1` for the sign-in host). |
| `xcodebuild`, `Support/build-core.sh`, `release.sh`, notarization, Sparkle, `Signing.local.xcconfig` | Don't apply. |
| Shortcuts tests (`shortcuts run "MM Test Send"`), Siri, Spotlight, widget, Share extension | Don't apply; there is no Windows equivalent yet. |
| Data in `~/Library/Application Support/Hermes/` | `%APPDATA%\Hermes\` (`os.UserConfigDir()`), same files. |
| `brew install go` | `winget install GoLang.Go` |
| Keep `LibHermes/api.go` and `App/Core/Models.swift` in sync | Still true for `main`. The Windows client will have its own copy of the shapes; keep it in sync with `api.go` too. |
| Owner-only files (`0600`, `0700`) | Windows has no Unix permission bits; files in `%APPDATA%` get user-only access from the profile folder's ACL. |
| Working preferences (short answers, no commits unless asked, careful logging) | Still apply. Commits for the port go on `windows-port`, not `main`. |

`Core/main.go` (the cgo C bridge) isn't used on Windows: `hermesd` replaces it, so no C
compiler is needed. `Support/HistoryHTTP` (a dev tool) uses `syscall.Flock` and doesn't build
on Windows.

## Setting up and checking

```powershell
winget install GoLang.Go
cd LibHermes
$env:CGO_ENABLED = "0"
go vet ./...
go test ./...
go build -o ..\build\hermesd.exe ./cmd/hermesd
```

Check that macOS still builds after changing shared Go code: `$env:GOOS="darwin"; $env:GOARCH="arm64"; go build ./...`
(then remove `GOOS`/`GOARCH` again, or tests fail with "not a valid Win32 application").

`gofmt -l .` lists every file on a Windows checkout: git's `core.autocrlf` gives CRLF working
copies. The repository keeps LF, so it isn't a real formatting problem.

## Where things stand

- **LibHermes builds, vets and passes its tests on Windows** (Go 1.27.5, amd64).
- **`hermesd`** (`LibHermes/cmd/hermesd`) runs the library as a process: the C bridge's JSON
  over stdin/stdout. Tested logged out.
- **Browser sign-in for Edge and Chrome** works up to the browser: tested end to end with a
  simulated extension (the session reaches `login`). Needs a real sign-in in the browser.
- **No Windows UI yet.**

## hermesd

```powershell
..\build\hermesd.exe -data "$env:APPDATA\Hermes"   # the default
```

- stdin: one request per line, `{"id":1,"method":"threads.list","params":{…}}` (methods in
  `LibHermes/rpc.go`, plus `signin.*` below).
- stdout: one JSON object per line, `{"type":"response","id":…,"result"|"error":…}` or
  `{"type":"event","event":…,"data":…}` (shapes in `LibHermes/api.go`).
- When stdin closes it waits for accepted requests to be answered (at most about two minutes),
  then exits. `core.log` is in the data folder.

## Browser sign-in

The Windows version of the Safari helper (`SafariSignInExtension/`,
`Shared/BrowserSignInHandoff.swift`), with the same rules: it works only on the tab Hermes
opened, only during a sign-in Hermes started, for 10 minutes, and the cookies never leave the PC.
No embedded WebView.

```
Windows client ── signin.start ──▶ hermesd ── request.json ──▶ %APPDATA%\Hermes\BrowserSignIn\
                                     ▲                                  ▲ result.json
                                     │ login(cookies)                   │
Edge/Chrome: Hermes Sign In extension ── native messaging ──▶ hermes-signin.exe
```

| Part | Where |
|---|---|
| Handoff files (request, result, expiry, cookie checks) | `LibHermes/browsersignin` |
| Native messaging host (started by the browser, only for the extension's ID) | `LibHermes/cmd/hermes-signin` |
| The extension (Manifest V3) | `Windows/SignInExtension` |
| Host install/registration, per user, no admin | `Windows/install-signin.ps1` (`-Uninstall` removes it) |
| `signin.start` / `signin.cancel`, logging in | `LibHermes/cmd/hermesd/signin.go` |

The extension's ID, `ohdljkialpkkopjfgjoimoobhnmofpmp`, comes from the public `key` in its
manifest, so it's the same wherever it's loaded unpacked. The host's manifest allows only that
ID, and the host checks it again. There's no private key in the repository (unpacked loading
doesn't need one). Publishing to the Chrome Web Store or Edge Add-ons gives a new ID: update
`browsersignin.ExtensionID` and `install-signin.ps1` then.

### hermesd requests

- `signin.start` `{open?: bool, accountKey?: string}` → `{url, requestID, expiresAt}`. With
  `open`, hermesd opens the URL in the default browser.
- `signin.cancel` → `{}`.
- Then one `signin` event:
  - `{state: "complete"}`: logged in; the core's `state` events follow.
  - `{state: "restartRequired"}`: signed in again to the account already saved in the data
    folder. The session is staged in `browser-session.json` and used when hermesd next starts,
    keeping that account's messages and keys (as `Accounts.stageBrowserSession` does on macOS).
  - `{state: "expired"}` after 10 minutes.
  - `{state: "failed", error}`, including signing in to a different account than the saved
    one (logging in would delete the saved account's data).

### Trying it

1. `.\Windows\install-signin.ps1` (builds and registers the host for Edge and Chrome).
2. In Edge, `edge://extensions` (Chrome: `chrome://extensions`): turn on Developer mode,
   **Load unpacked**, choose `Windows\SignInExtension`. Check the ID is
   `ohdljkialpkkopjfgjoimoobhnmofpmp`.
3. Run `build\hermesd.exe` and type `{"id":1,"method":"signin.start","params":{"open":true}}`.
4. Sign in to Facebook in the browser tab that opens. The tab closes and hermesd prints the
   `signin` event, then `state` events as it connects.

The browser has to be the default one, or the tab opens elsewhere (`open: false` returns the
URL to open by hand). Firefox isn't supported yet (it registers hosts under
`HKCU\Software\Mozilla\NativeMessagingHosts` with an extension ID instead of an origin).

## What's left

| Part | Work |
|---|---|
| UI (`App/`, about 19k lines of AppKit) | A rewrite in a Windows toolkit (e.g. WinUI 3 / C#), talking to `hermesd`. Includes the sign-in window (steps, default-browser check, extension check). |
| Key storage | `device.json`, `e2ee.db` and the session rely on the profile folder's ACL. Consider an explicit owner-only ACL or DPAPI. |
| Notifications, badge | Toast notifications (Reply, Mark as Read) and the taskbar badge. |
| Updates and installer | Sparkle → MSIX / Velopack / WinGet; the installer would also register the sign-in host. |
| Firefox sign-in | A Firefox build of the extension and its host registration. |
| Mac-only extras | Shortcuts, Siri, Spotlight, the widget, the Share extension, Contacts, Quick Look: drop or replace later. |
