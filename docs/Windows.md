# Windows port: status and plan

Work happens on the `windows-port` branch; `main` stays the macOS app.

## Where things stand

- **LibHermes builds, vets and passes its tests on Windows** (Go 1.27.5, amd64,
  `CGO_ENABLED=0`). Two tests needed Windows-only fixes: one didn't close its SQLite
  file before the temp folder was removed, and one checked Unix `0600` permission bits,
  which Windows doesn't have.
- **`LibHermes/cmd/hermesd`** runs the library as its own process, with no cgo. It is the
  Windows counterpart of `Core/main.go`: the same JSON requests, responses and events,
  one per line over stdin/stdout. Checked logged out: `threads.list`, `history.status`
  and a `login` error all round-trip. Not yet tried against a live account.
- The macOS build is unaffected (`GOOS=darwin go build ./...` still passes).

## hermesd

```powershell
cd LibHermes
$env:CGO_ENABLED = "0"
go build -o ..\build\hermesd.exe ./cmd/hermesd
..\build\hermesd.exe -data "$env:APPDATA\Hermes"   # the default
```

- stdin: one request per line, `{"id":1,"method":"threads.list","params":{…}}`
  (the methods are in `LibHermes/rpc.go`).
- stdout: one JSON object per line, either `{"type":"response","id":…,"result"|"error":…}`
  or `{"type":"event","event":…,"data":…}` (shapes in `LibHermes/api.go`).
- When stdin closes, it waits for the requests it accepted to be answered (at most
  about two minutes), then exits. `core.log` is written in the data folder.

## What's left

| Part | Work |
|---|---|
| UI (`App/`, about 19k lines of AppKit) | A rewrite in a Windows toolkit (e.g. WinUI 3 / C#), talking to `hermesd`. `App/Core/Models.swift` becomes the client's copy of `api.go`. |
| Sign-in | The Safari extension handoff doesn't exist on Windows. Needs another way to get the Facebook session into `login` (e.g. a Chrome/Edge extension posting to the app), within the no-embedded-WebView decision. |
| Key storage | `device.json`, `e2ee.db` and the session rely on the profile folder's ACL. Consider an explicit owner-only ACL or DPAPI. |
| Notifications, badge | Toast notifications (Reply, Mark as Read) and the taskbar badge. |
| Updates | Sparkle → MSIX / Velopack / WinGet. |
| Mac-only extras | Shortcuts, Siri, Spotlight, the widget, the Share extension, Contacts, Quick Look: drop or replace later. |
| `Support/HistoryHTTP` | Dev tool; uses `syscall.Flock`, so it doesn't build on Windows. |
