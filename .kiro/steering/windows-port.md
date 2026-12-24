---
inclusion: always
---

# Windows port

This checkout is used to fork the macOS app to run natively on Windows, on the
`windows-port` branch. `main` stays the macOS app: don't commit Windows work to it.

- Read `docs/Windows.md` first. It says which instructions in `CLAUDE.md` and `HANDOFF.md`
  apply on Windows, and has the Windows build, test and sign-in steps.
- macOS-only steps (`Support/install.sh`, `xcodebuild`, Shortcuts tests, signing, notarizing)
  can't run here: skip them rather than trying, and say so.
- Checks: in `LibHermes`, with `CGO_ENABLED=0`, `go vet ./...` and `go test ./...`. After
  changing shared Go code, also `GOOS=darwin GOARCH=arm64 go build ./...` so `main` keeps
  building, then clear `GOOS`/`GOARCH`.
- The Windows app is `Windows/Hermes` (WinUI 3, C#, .NET 10): `dotnet build` there, with no
  warnings. It also builds `hermesd.exe`. Keep `Core/Models.cs` in sync with `LibHermes/api.go`.
- Keep Windows-specific documentation in `docs/Windows.md` up to date with each change.
