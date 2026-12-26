# Windows port

The `windows-port` branch forks the macOS app to run natively on Windows. `main` stays the
macOS app. This file is the Windows counterpart of `HANDOFF.md`: read that for the project,
the architecture and LibHermes, and this for what differs on Windows.

## What applies from the macOS docs

| macOS docs say | On Windows |
|---|---|
| Build, install and relaunch after every change with `Support/install.sh` | Doesn't apply (Xcode, `/Applications`). Run the Go checks below and build the app (`dotnet build` in `Windows/Hermes`), or `Windows/install-signin.ps1` after changing the sign-in host. |
| The Swift app in `App/` (AppKit) | `Windows/Hermes` (WinUI 3, C#). It has no code in common with `App/`; port features from it by behavior. |
| `xcodebuild`, `Support/build-core.sh`, notarization, `Signing.local.xcconfig` | Don't apply. |
| `Support/release.sh`, Sparkle, `appcast.xml`, `build/Hermes-<version>.md` | `Windows/release.ps1`, Velopack, `releases.win.json`, `Windows/releases/<version>.md`: see [Releases and updates](#releases-and-updates). Windows releases have their own version line. |
| Shortcuts tests (`shortcuts run "MM Test Send"`), Siri, Spotlight, widget, Share extension | Don't apply; there is no Windows equivalent yet. |
| Data in `~/Library/Application Support/Hermes/` | `%APPDATA%\Hermes\` (`os.UserConfigDir()`), same files. |
| `brew install go` | `winget install GoLang.Go` |
| Keep `LibHermes/api.go` and `App/Core/Models.swift` in sync | Also keep `Windows/Hermes/Core/Models.cs` in sync with `api.go` (it has the fields the Windows app uses so far). |
| Owner-only files (`0600`, `0700`) | Windows has no Unix permission bits; files in `%APPDATA%` get user-only access from the profile folder's ACL. |
| Working preferences (short answers, no commits unless asked, careful logging) | Still apply. Commits for the port go on `windows-port`, not `main`. |

`Core/main.go` (the cgo C bridge) isn't used on Windows: `hermesd` replaces it, so no C
compiler is needed. `Support/HistoryHTTP` (a dev tool) uses `syscall.Flock` and doesn't build
on Windows.

## Setting up and checking

```powershell
winget install GoLang.Go
winget install Microsoft.DotNet.SDK.10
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

## Tests (C#)

`Windows/Hermes.Tests` (xUnit) tests the app's logic without a window: `ChatStore` (the chat
list's order and filters, loading chats, opening a chat, sending, typing), `TextSpan`,
`Formatting` and the JSON shapes. They use `FakeCore` (`Support/FakeCore.cs`), a fake
`ICoreClient`, so no `hermesd` runs.

```powershell
cd Windows\Hermes.Tests
dotnet test
```

- `dotnet test` builds the app too, so close `Hermes.exe` first (see below), or copy `Windows`
  and `LibHermes` to another folder and run it there.
- New logic in a view model gets a test. Code that needs the core takes an `ICoreClient`
  (`Core/ICoreClient.cs`), not `HermesCore`, so a test can pass the fake.
- Tests can't create WinUI objects (no window, no runtime): don't build a `BitmapImage` or a
  control in code the tests call.
## Where things stand

Tested by hand on Windows 11 with a real account:

- **LibHermes builds, vets and passes its tests on Windows** (Go 1.27.5, amd64). The port
  added to it only what Windows needs and macOS doesn't use: `messages.searchAll`
  (`search.go`, with `search_all_test.go`), `Core.SavedAccountID`, `browsersignin`, and the
  `cmd/hermesd` and `cmd/hermes-signin` programs. The macOS build still compiles.
- **`hermesd`** (`LibHermes/cmd/hermesd`) runs the library as a process: the C bridge's JSON
  over stdin/stdout.
- **Browser sign-in for Edge and Chrome**: signing in from the app logs in and syncs.
- **The Windows app** (`Windows/Hermes`): the chat list, regular and encrypted chats (with
  the PIN), sending text, live updates, finding a chat, New Chat. See below for what's missing.

## The Windows app

```powershell
cd Windows\Hermes
dotnet build                     # x64 Debug; -p:Platform=ARM64 for ARM
.\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\Hermes.exe
dotnet publish -c Release        # a folder to copy: bin\x64\Release\…\publish\
```

- WinUI 3 on .NET 10, unpackaged, with the Windows App SDK runtime bundled
  (`WindowsAppSDKSelfContained`), so it runs without installing anything. Windows 10 1809 or later.
- Building it also builds `hermesd.exe` next to `Hermes.exe` (the `BuildHermesd` target in
  `Hermes.csproj`). It finds Go in `C:\Program Files\Go\bin`, else on `PATH`, or `-p:GoExe=…`.
- `Windows/nuget.config` names nuget.org, so the build doesn't depend on the machine's NuGet
  settings.
- The build has **no warnings** (`TreatWarningsAsErrors`); keep it that way. Code style is set in
  `Windows/.editorconfig` and checked by the build (`EnforceCodeStyleInBuild`). To build while
  `Hermes.exe` is running, build into another folder: `dotnet build -p:OutDir=$env:TEMP\hermes-check\`.
- One instance per user: launching it again brings the open window forward (`Program.cs`,
  Windows App SDK `AppInstance`), so two cores never share the data folder.
- Close the app before building again: a running `Hermes.exe` is locked, and the build fails
  copying it (MSB3027).

| File | What it is (macOS counterpart) |
|---|---|
| `Core/HermesCore.cs` | Runs `hermesd.exe` and talks JSON lines to it; responses and events arrive on the UI thread in order (`CoreBridge.swift`) |
| `Core/Models.cs` | The `api.go` shapes (`Models.swift`) |
| `Core/CoreProtocol.cs` | `CoreMethod` and `CoreEvent`: the request and event names of `api.go`, used instead of string literals; add one here when the app starts using a new one |
| `Core/ICoreClient.cs` | What `ChatStore`, `MediaService`, `Notifier` and `SignInView` need from the core; `HermesCore` implements it and tests use a fake |
| `Core/NativeMethods.cs` | The Win32 calls (`LibraryImport`) |
| `Core/TaskFireAndForget.cs` | `Forget()`: starts an async call without awaiting it; a failure goes to `windows-app.log` |
| `Core/SignInSupport.cs` | Whether the sign-in host is installed and the default browser is Edge or Chrome |
| `Core/Notifier.cs`, `Core/NotificationPictures.cs`, `Core/TaskbarBadge.cs` | Notifications and their clicks; the taskbar's unread count (`Notifier.swift`, `DockBadge.swift`) |
| `Core/MediaService.cs`, `Core/OutgoingMedia.cs` | Attachments' files and pictures, opening them safely; files staged for sending (`ImageCache`, `ChatStore.localFile`, `OutgoingMedia.swift`) |
| `ViewModels/AttachmentItem.cs`, `Views/StagedFile.cs` | An attachment in a message; a file added to the message being written (`AttachmentView`) |
| `ViewModels/ChatStore*.cs` | The state from the core's events (`ChatStore.swift`), one partial class in several files: `ChatStore.cs` (state, events, calls), `.ChatList` (list, filter, requests, finding chats and people), `.OpenChat` (opening, loading older messages, refresh), `.EncryptedHistory` (`history.status` / `.restore` / `.fetch` / `.older`, one at a time; `EncryptedHistoryImporter`), `.Groups` (mentions, members, polls), `.Actions` (pins, the chat menu's actions), `.FindInChat`, `.Messages` (reacting, replying, editing, sending, attachments, incoming messages), `.Presence` (read pictures, typing) |
| `ViewModels/ConversationItem.cs`, `MessageItem.cs`, `PersonItem.cs`, `Formatting.cs` | Rows, bubbles, people found, times and attachment labels |
| `Program.cs`, `App.xaml.cs` | One instance per user; crash log (`main.swift`, `AppDelegate`) |
| `MainWindow.xaml` | Shows sign-in or the chats by connection state (`AppDelegate`, `MainWindowController`) |
| `Views/SignInView.xaml` | The three sign-in steps (`LoginWindowController`), with **Add to Edge** / **How to add it** for the extension (`Core/SignInSupport.cs`) |
| `Views/MediaViewer.xaml` | The chat's pictures and videos over the window (`MediaViewer.swift`) |
| `Views/ChatsView.xaml` | Chat list, search, New Chat, the chat, the PIN dialog (`ConversationListViewController`, `NewChatViewController`, `ChatViewController`) |
| `Views/ChatsView.*.cs`, `Views/PeoplePickerDialog.cs` | `ChatsView`'s code-behind is one partial class: `.xaml.cs` (list, chat, composing, search), `.MessageMenu`, `.ChatMenu`, `.People` (members flyout actions), `.Pins` (pinned messages flyout actions), `.Polls`, `.Mentions`, `.Voice` (recording), `.ComposeLink`, `.QuickReaction`, `.Arrival` (new messages zoom in). `Views/Animations.cs` has the chat's animations. `PeoplePickerDialog` is the New Chat / Add Members picker. The members and pinned messages flyouts are in `ChatsView.xaml` (attached to their buttons, with `MemberTemplate` and `PinnedTemplate`), filled from `MembersFlyoutModel` and `PinsFlyoutModel` when the button is clicked; the two context menus (message, chat) stay in code because their items depend on the message or chat |
| `Core/Glyphs.cs`, `Core/AppResources.cs` | Icon code points by name; theme brushes and styles by key. Use these instead of `"\uE…"` literals and `Application.Current.Resources[…]` |

What it does:

- **Chats:** the list (newest first, more loaded as you scroll down), bubbles (yours blue,
  theirs gray, system messages centered), sender names in groups, replies and reactions shown,
  typing. A chat opens at its newest message and stays there as messages arrive.
  **Load Earlier Messages**, a button at the top while there's more, loads one page (a
  spinner on it meanwhile): stored messages (`messages.list` with `noServer`, so nothing is
  fetched in the background), and when none are stored before them, one page from Messenger,
  waited for (`messages.fetchOlder`), then shown. The list stays at the top, so the page shows
  from its oldest message with the button above it; scrolling down leads back to where you
  were. This differs from macOS, which loads as you scroll up: tried here, it kept fighting
  the list's own scrolling (WinUI's `KeepItemsInView` anchors nothing at the very top, so pages
  pushed down unseen and loaded one after another, and correcting the offset by hand jumped
  around), so the simpler button. Log: `older messages in …: N more shown`.
  **Refresh** (the ↻ by the chat's name, Ctrl+R or F5; Conversation › Refresh on macOS)
  throws the chat's stored messages away and loads them again (`threads.resync`).
- **The window** (`Core/WindowPlacement.cs`; the saved frame on macOS) opens where you left it,
  at its size, maximized if it was (`%APPDATA%\Hermes\windows-window.json`), made to fit the
  screen it's on, or centered if that screen is gone. The first time it's 1100 × 760 (scaled),
  at most 90% of the screen's work area, centered. (Before, Windows placed it, and at 125% on a
  1080p screen its bottom was off the screen.)
- **Sending text:** Enter sends, Shift+Enter is a new line. "Sending…" until the core confirms,
  "Not delivered" if it fails.
- **Encrypted chats:** a bar above the chat list (and a button in an empty encrypted chat)
  asks for the Messenger PIN once. Opening an encrypted chat then loads its newest page from
  the backup; Load Earlier Messages loads what's stored before the pages shown first (what the
  backup restored before, when the chat is opened again), then the backup's older pages
  (`history.older`), then stored messages, with `noServer` while the backup has more, so the
  chat's unencrypted past on Messenger comes last, as on macOS. Pages go on from where the
  pages shown reach (`_pagedFrom`), not from the oldest message on screen: opening reads the
  backup's newest page again, and the core sends back those of its messages whose reactions it
  applies, some older than the first page. Those wait for their page (they're not shown out of
  order), except while the backup's own page loads. (Before, asking the backup first after a
  reopen, or paging from such a message, skipped everything in between.) (Before, `messages.list` kept answering "more" for
  encrypted chats, meaning the server's past, without messages, and the backup's older pages
  were never asked for.) Previews in the list: the core fills an empty
  one from the newest stored message, so only chats with nothing stored (after a fresh
  sign-in) have none. For those, the newest page of the 20 most recent is fetched in the
  background once per session, after connecting and unlocking (log: `encrypted chats without
  a preview: N`), which sets their preview.
- **Find in Chat** (Ctrl+Shift+F, or the magnifier by the chat's name; `searchChanged` on
  macOS): the matches (`messages.search`: stored messages, ignoring case and accents) show in
  place of the chat, in a list of their own, so the chat keeps its place. Then older history is
  fetched page by page (`messages.fetchOlder`, at most 50 pages; an encrypted chat's from its
  backup, then its unencrypted past on Messenger) and searched again after each: "3 found ·
  searching older…". So it doesn't depend on how far back the chat was loaded, and what it
  fetches is stored, so the search box finds it too. Escape or × goes back to the chat at its newest message.
  Right-click works on the matches.
- **The list's filter** (the title above the list is a menu; `ConversationFilter` on macOS):
  All, Unread (the open chat stays while you read it), Messages (1:1), Groups, Marketplace,
  Requests. `ChatStore.Shown` is what the list shows, kept up to date as chats change (not
  rebuilt, so the list keeps its place); `Conversations` stays your chats for search, the
  badge and notifications. Changing the filter keeps the open chat open.
- **Message requests** (the Requests filter; `ChatViewController+Requests` on macOS): You May
  Know and Spam tabs, a page at a time from Messenger (`requests.load`, more as you scroll). A
  request shows Block / Delete / Accept and what accepting means instead of the message field;
  opening it doesn't mark it read or send typing (the sender doesn't learn you looked). Accept
  (`requests.accept`) moves it to your chats and shows it there; Delete and Block ask first
  (Block also deletes the request).
- **@mentions** in groups (`ChatsView.Mentions.cs`; ComposeView's mentions on macOS): "@" at
  the start or after a space opens a list above the message field of who matches what's
  typed (a name or one of its words starting with it, ignoring case and accents): @everyone
  where the chat takes it, and people (not you) in unencrypted groups, as on macOS. ↑/↓,
  Enter or Tab picks, Escape closes. The field is plain text, so the tags' places are kept
  alongside it: after each change they move with the text, and a tag edited inside becomes
  plain text. They're sent as `mentions` (UTF-16 offsets, as .NET strings count them). Tags
  in messages show in bold (`Views/RichText.cs`). Not while editing a message (edits are
  plain text), and a draft loses its tags while another message is being edited.
- **Group members** (the people button by a group's name; `MembersViewController` on
  macOS): the group's name and "N people", everyone by name and you last. Clicking someone
  opens your chat with them (`threads.open`); right-click: Message, View Profile. Add
  Members… uses New Chat's picker (without the current members) and adds the people chosen
  (`threads.addParticipants`).
- **A chat's menu** (right-click it in the list; `menuNeedsUpdate` on macOS): Open on Web
  (`threads.browserPath`, also for encrypted chats), Mark as Read / Unread (the core keeps
  "marked unread"; the open chat marked unread stays so until it's opened again), Mute /
  Unmute (a bell with a slash in the row), View Profile (1:1), Block… (1:1), Rename Group…,
  Delete Chat…, Leave Group…; the ones that can't be undone ask first, with the Mac's wording.
  Not ported: Open in New Window (one window so far), and the Contacts items (macOS only).
- **The search box** above the chat list (Ctrl+F): while it has text, the list shows chats
  whose name (or a member's) matches, and under them messages from every chat that contain
  the text (`messages.searchAll`, newest first, at most 100; ignoring case and accents). On
  macOS the box finds chats only, and Spotlight finds messages; Windows has no Spotlight, so
  the core got `messages.searchAll` (only the Windows app uses it). Clicking a message opens
  its chat with Find in Chat searching for the same text. Enter opens the first chat (or
  message); Escape clears the box. Only stored messages are searched: what Hermes has loaded,
  by opening a chat, Load Earlier Messages, or Find in Chat going further back. Older history
  still only on Messenger's server or in the encrypted backup isn't found here; Find in Chat
  (below) fetches it for one chat.
- **New Chat** (**Ctrl+N**, the pencil; `NewChatViewController` on macOS): stored contacts at
  once, then Messenger's people search. A click on someone, or Enter, adds them to a list
  under the box (× removes one; Enter on a typed name takes the first match). With the box
  empty, Enter (or Chat) goes ahead: one person opens the 1:1 chat (`threads.open`, created
  if needed), several start a group (`threads.createGroup`; new groups aren't end-to-end
  encrypted). Add Members uses the same picker (`PickPeople` in `ChatsView.xaml.cs`).
- **Read pictures** (`ReadersCellView` and `readPositions` on macOS): each other person's
  small picture under the last loaded message they've seen, at the chat's right, up to 8 and
  "+N"; hover for "Seen by" with each name and when (their read watermark). Their own
  messages don't count, and sending one means having read everything before it. Your last
  message says "Sent" until someone has seen it. Read marks come with the chat's members and
  as `readReceipt` events (`ChatStore.UpdateReaders`).
- **Chat themes** (`Views/ChatTheme.cs`; `BubbleColors` in `Bubble.swift` and
  `ChatBackgroundView.swift` on macOS), shown, not changed (as on the Mac): your bubbles in
  the theme's color, or its gradient across the visible chat (each bubble shows its part, so
  it shifts as you scroll: `ThemeBubble.Side` on a bubble's Border uses
  `EffectiveViewportChanged`); incoming bubbles and their text in the theme's colors; the
  theme's background colors, then its picture covering the chat (kept by ID in
  `%APPDATA%\Hermes\themebackgrounds`, since the links expire; a link that fails asks
  `threads.refreshThemeAssets` once per chat per session). Light and dark variants follow
  Windows' mode; text is black or white, whichever reads better (or the theme's own). Chats
  without a theme have Messenger blue (`#0099ff`, `#0e92eb` dark), as on the Mac. Opening a
  chat whose theme came as one sampled color asks `threads.refreshTheme` (the real gradient),
  and every 10 minutes while it's open (another device may change it).
- **Polls** (`ViewModels/PollItem.cs`, `Views/ChatsView.Polls.cs`; `PollViews.swift` on
  macOS): under their system message ("… created a poll"), on the creator's side, an orange
  row per option, wider the more votes it has, filled where you voted (a ring where not), with
  its first three voters' pictures; hover for the count and names. A click votes or takes the
  vote back (several allowed): it shows at once, `polls.vote` sends every option you vote for,
  and Messenger's copy of the poll replaces it only after your votes are sent. Of a poll's
  later changes ("… voted for …"), only the latest line shows. Add Choice and the **+**
  button's Create Poll… (groups that aren't encrypted, not requests; `polls.create`) open a
  dialog: the question, then choices, an empty "Choice N" under the last (10 at most, none the
  same ignoring case; Messenger's limits of 200 and 140 characters). The Mac makes polls in the
  message field instead. Opening such a group fetches its active polls once a session
  (`threads.fetchExtras`, as on macOS). Until the votes are synced, a poll shows the card's
  options without voting, with Messenger's button wording. An added option's row
  (`LSAddPollOption`) doesn't always come live (seen with open write); when a newer card
  counts more options than are stored (the three it lists plus "N more options"), the core
  fetches the poll again (`poll_point_query`, `queryPoll` in `polls.go`; shared with macOS).
- **Animations** (`Views/Animations.cs`; `ViewHelpers` and `ChatViewController+Animations` on
  macOS, with the Mac's spring, stiffness 300 and mass 1):
  - A **new message** zooms in from half its size, fading in over 0.18 s (`ChatsView.Arrival.cs`):
    one added at the end, less than two minutes old, in a chat open for over 1.5 s, not while
    Find in Chat shows matches (so opening a chat, Refresh and Load Earlier Messages don't).
    It starts when the list makes its row (`ContainerContentChanging`); the list's own add
    transition still runs around it.
  - **Statuses** fade (0.35 s): "Sending…" and "Sent" share one place and crossfade; "Edited"
    fades in (`Animations.FadeVisibility` instead of `Visibility`; `MessageItem.StatusText`
    keeps the last status so one going away fades out with its text). A row being made, or reused
    by the list for another message, shows its state at once: changes within 100 ms of a row
    getting its message don't animate.
  - **Polls**: an option's width grows or shrinks over 0.35 s with a little overshoot
    (`Animations.AnimatedWidth`, a storyboard with `BackEase`; WinUI's key splines can't
    overshoot like the Mac's curve); the fill, the text and the ring crossfade; a choice added
    later fades in when it first shows; a click pops (a spring from 94%). The ring now keeps its
    place when you've voted (it fades rather than being removed), as on macOS.
- **Attachments** (`Core/MediaService.cs`, `ViewModels/AttachmentItem.cs`): photos, GIFs,
  stickers and video previews in the chat; files, calls, polls and places as pills.
  - **Calls** happen in the browser, as on macOS (`CallManager`): Hermes can't make or take
    Messenger's calls, the web app can. The phone and camera by the chat's name (Conversation ›
    Audio Call / Video Call on macOS) and **Call Back** on a call in the chat open the chat on
    facebook.com (`threads.browserPath`; `ChatStore.StartCall`), where you press call. A call you
    missed has a red icon; yours they didn't answer says "No answer". An **incoming call** (the
    core's `incomingCall` event; not your own calls ringing on your other devices) is Windows'
    incoming call notification (`AppNotificationScenario.IncomingCall`: it stays and rings),
    with the caller's picture, "answer in your browser", **Open Messenger** (opens the chat in
    the browser) and **Dismiss**; clicking it opens the chat in Hermes. It goes when the call
    stops ringing, or after 45 seconds (`IncomingCallPanel` on macOS).
    Calling in Hermes itself was looked into (2026-12-25) and left: Windows has the ringing
    notification and media APIs, but nothing speaks Messenger's calls. whatsmeow only sees
    encrypted chats' calls and can decline them (`RejectCall`), mautrix-meta has only the call
    log, and Meta's call signaling is undocumented (reverse-engineering it would be large,
    fragile and risk the account). A WebView2 window showing Messenger's web call page was
    the in-app alternative, turned down (no embedded web views, as for sign-in). A native
    Decline for encrypted chats was possible but not wanted.
  - **Voice messages** play in the chat (`ViewModels/VoicePlayer.cs`; new on Windows: the
    Mac shows a pill that opens the file): play/pause, a slider to go elsewhere in it, the time
    ("0:12 / 0:45", its length before it plays, read from the file once its row shows), and the
    speed (1×, 1.5×, 2×, for all of them). One plays at a time; opening another chat stops it.
    Windows' `MediaPlayer` plays them (the Communications audio category): regular chats' are
    MP4/AAC, encrypted chats' usually Opus in Ogg (Windows' `MSOpusDecoder` and the Web Media
    Extensions' Ogg support). One Windows can't play says so; right-click › Open opens it in
    another app.
  - **Recording voice messages** (the microphone next to Send; `Core/VoiceRecorder.cs`,
    `Views/ChatsView.Voice.cs`; not on macOS yet): the message field becomes a bar with the
    time while recording; **Stop** (or Esc) keeps it to listen to (play/pause, its progress
    and "0:02 / 0:07") before **Send**; Send while recording sends it at once. Only **Delete**
    (the trash) discards it, or opening another chat (it's for the chat it was recorded in);
    Esc doesn't, once it's stopped. A voice message playing in the chat stops when recording or
    listening starts. Windows' `MediaCapture` records the default
    microphone into `outgoing\<slot>\Voice message.m4a`: AAC, mono, 64 kbps, the format
    mautrix-meta sends Messenger's voice messages in, so it's sent as it is. `messages.sendMedia`
    with `voice: {durationMs}` sends it as a voice message (Messenger's player, not a file):
    a voice clip upload (`voice_clip`) in regular chats, an `AudioMessage` with `PTT` and its
    seconds in encrypted ones (`markVoice`, `e2eeMediaContent` in `LibHermes/send.go`).
    Under a second isn't kept; logging out discards it too. No waveform is
    sent (it's optional in both kinds of chat) and none is shown while recording. If Windows doesn't let
    desktop apps use the microphone, it says where to turn that on.
  - **Link previews** (`Core/LinkPreviews.cs`, `ViewModels/LinkPreviewItem.cs`;
    `LinkPreviews.swift` and `LinkCardView` on macOS): a card under the message's text with
    the picture (tall ones cropped), title, a second line and the site; a click opens the link.
    A message that's only the link shows just the card, and the card replaces link pills (and a
    place's pill when it links to Maps). The first web link in the text is previewed; Facebook
    and Instagram links (whose pages need a login) and cards without a link use Messenger's
    card. Web pages are read for their Open Graph tags (`og:title`, `og:image`; macOS asks
    Apple's LinkPresentation), once, when the card is first shown, and kept in
    `%APPDATA%\Hermes\linkpreviews` (a hash of the link: `.json` and the picture). So Hermes
    fetches pages that others sent, as Messages and the Mac app do; the fetch takes http and
    https only, never connects to this PC or a private network (checked on the address it
    connects to, for every redirect), reads at most 512 KB of the page (up to `</head>`) and
    5 MB of picture, and gives up after 15 s; a failure is a plain card until the next launch.
  - **Links in the text** are clickable too, underlined (`TextSpan.Link`, a `Hyperlink` in
    `RichText`; http, https and "www." links, `LinkPreviews.LinksIn`): in the text's color on
    your bubbles and themed incoming ones, the system's link color on plain incoming ones, as
    on macOS. Hovering shows the address. Pictures come through `media.download` (which also decrypts encrypted chats' media
  into `media\`), at most four at a time, and are kept in memory (the last 300).
  - A click on a photo, GIF, sticker or video opens the **viewer** (`Views/MediaViewer.xaml`,
    `MediaViewer.swift`): over the whole window, the chat's small copy at once and the full one
    once downloaded (decoded at most 4096 pixels wide), Ctrl+scroll or a pinch to zoom, ← / →
    through the chat's loaded pictures and videos, Escape to close; Save As… and Open in App.
    Videos play in it (`MediaPlayerElement`), and GIFs Messenger sends as MP4s loop silently.
  - A click on anything else opens a link in the browser (`http`/`https` only), and an audio,
    PDF or text file in its app. Any other file is shown in Explorer, never run: a chat can
    send an `.exe`. Others' files get the Mark of the Web (`Zone.Identifier`, internet zone),
    so Windows warns before running one.
  - Right-clicking an attachment opens its message's menu (so pictures can be reacted to),
    with Open, Open in App (pictures), Save As… and Show in Folder added.
  - Sending: the **+** button, dropping files on the chat, or pasting files or a picture.
    They wait above the message field and go with it: photos and videos together in one
    message, every other file in its own, then the text (`OutgoingMedia.cs` copies each into
    `outgoing\`, and turns HEIC, TIFF and BMP into JPEG).

GIF files animate in the chat (WinUI's `BitmapImage` plays them). GIFs Messenger sends as
MP4s (most are; `LoopingVideoView` on macOS) play in the bubble too, muted and looping
(`AttachmentItem.LoopPlayer`, a `MediaPlayerPresenter`), only while their row is on screen.
Only a GIF on screen has a `MediaPlayer` (each holds video memory): one scrolled away, or in
a chat you left, is released, and gets a new one when it's back. The list reuses rows, so
`Attachment_DataContextChanged` releases the one a row showed before, and Loaded/Unloaded
start and release it. A click still opens the viewer.

- **Writing a link** (`Views/ChatsView.ComposeLink.cs`; macOS puts the card in the field): a
  card above the message field shows the link's preview, picked as the sent message's will be
  (`LinkPreviews.SourceFor`), after a 0.6 s pause in typing so half-typed links aren't
  fetched. × hides it for that link. It goes when the link does; the message is sent as typed.
- **The quick reaction** (`Views/ChatsView.QuickReaction.cs`; ComposeView's action button on
  macOS): with nothing to send, the send button is the chat's own quick reaction
  (`quickEmoji`), or a like in the theme's color (its last one); clicking sends it, and
  **Ctrl+L** sends it anytime, keeping what's typed.
- **A message's menu** (right-click, double-click, Shift+F10): the tapbacks in two rows, as
  on macOS (`ReactionMenuView`; a plain `Flyout`: a `CommandBarFlyout` keeps an empty label
  row under its buttons): Messenger's six, then the five you used last outside those, topped
  up with 😂 😍 🙏 🔥 🎉 (`Core/ReactionChoices.cs`, kept in
  `%APPDATA%\Hermes\windows-reactions.json`), and a smiley for any other emoji (Win+. opens
  Windows' emoji panel). Yours is checked, and choosing it again removes it; one set elsewhere
  that's in neither row has Remove Reaction. Then Reply, Copy and the rest. The heart is
  ❤️ with U+FE0F, written as an escape in `ReactionChoices.Standard`. Not for messages that
  are sending, failed or unsent. Reply shows a banner above the message field (× or Escape
  cancels) and sends `replyTo`. Hovering the reactions under a message shows who reacted.
  Your own messages also have **Edit** (and **Ctrl+E** edits your last one): the text goes
  into the message field under an "Editing message" banner; Enter saves (`messages.edit`),
  Escape cancels, and either way what you were writing comes back. A refused edit explains
  Messenger's limits (15 minutes after sending, five times). **Unsend…** asks first, then
  removes it for everyone (`messages.unsend`). Hovering "Edited" shows the earlier versions.
  **Pin Message / Unpin Message** (`messages.setPinned`); pinned ones have "📌 Pinned" above
  them, and a pin button by the chat's name (while it has pins) lists them (`messages.pinned`,
  from the database, newest pin first; `PinnedMessagesViewController` on macOS). Clicking one
  reveals it in the chat (older pages load until it's there) and highlights it for a moment;
  right-click: Reveal in the Chat, Unpin. A Find in Chat match's menu has **Show in Chat**.
- **Notifications** (`Core/Notifier.cs`, Windows App SDK `AppNotificationManager`, registered
  as "Hermes" with its icon, since the app isn't packaged): new messages from others and
  reactions to yours, with the sender's picture, Reply (a text field) and Mark as Read; a
  click opens the chat. Same rules as `Notifier.swift`: not for muted chats, the chat on
  screen, your own messages, or anything older than 5 minutes or from before launch (history,
  backfill); each message once. A group's shows the group, then "Sender: text". A chat's
  notifications go when it's read, here or elsewhere, or opened. Clicking one while the app
  isn't running starts it and opens the chat once connected. Pictures are cached in
  `%LOCALAPPDATA%\Hermes\NotificationPictures` (Windows shows unpackaged apps' notification
  pictures only from files).
- **Taskbar count** (`Core/TaskbarBadge.cs`): the number of unread chats that aren't muted,
  as a red overlay on the taskbar button (`ITaskbarList3.SetOverlayIcon`; the badge API needs
  a packaged app). Shown only while "Show badges on taskbar apps" is on in Windows settings.
- **Logging out** (⋯ above the chat list › **Log Out {name}…**; the Account menu's Log Out… on
  macOS): asks first, then `ChatStore.Logout` calls the core's `logout`, which disconnects and
  deletes the account, its chats and media, and the encrypted chats' device from this PC.
  `AppData.ForgetAccount` then removes the app's own copies: `outgoing`, `linkpreviews`,
  `themebackgrounds` and `NotificationPictures`. The window's place and the update check stay.
  The sign-in screen follows; signing in again needs no restart (a new encrypted chats device
  is registered, and the PIN restores the chats). Nothing is sent to Facebook: the browser
  stays signed in there. If the core isn't running, it says so and nothing is deleted.

Not in it yet: a waveform for voice messages; of the Mac's chat animations, read pictures
flying to their new message, rows gliding to a new place and the typing bubble turning into
the message; chats in their own windows, multiple accounts.

### Testing it

There are no automated UI tests. Try the change in the app, and read the log: the app writes
what it does to `core.log` with `source=app` (IDs and counts, never message text or the PIN),
next to the core's own lines. Crashes go to `%APPDATA%\Hermes\windows-app.log`.

A crash that leaves nothing there failed inside WinUI itself (`Microsoft.UI.Xaml.dll`,
exception `0xc000027b`, in Event Viewer › Windows Logs › Application). Windows keeps a dump in
`%LOCALAPPDATA%\CrashDumps`; `dotnet tool install -g dotnet-dump`, then
`dotnet-dump analyze <dump> -c clrstack` shows the UI thread's .NET stack. One cause found
this way: code run while the list lays out rows (`DataContextChanged`) that calls
`StorageFile`, which waits by pumping messages and re-enters layout. Start such work after the
pass (`await Task.Yield()`, as `AttachmentItem.LoadPicture` does).

A published (installed) Hermes that crashes this way at launch, while the build runs fine, is
missing `Hermes.pri` (Hermes's compiled XAML): unpackaged WinUI apps get it from `dotnet publish`
only with `EnableMsixTooling` (set in `Hermes.csproj`; no MSIX package is made). `release.ps1`
checks for it.

A `DispatcherQueueTimer` that only a local variable refers to can be garbage-collected before it
fires; then its work never happens, depending on when a collection runs. Keep it in a field (as
`VoicePlayer` does) or use `await Task.Delay(...)`. That was why a chat sometimes never
"settled" after opening, and scrolling to the top never loaded older messages (log:
`at the top of …: settled False`).

```powershell
# The app's lines and any warnings from the last 10 minutes.
$since = (Get-Date).AddMinutes(-10)
Get-Content "$env:APPDATA\Hermes\core.log" -Tail 5000 | ForEach-Object { try { $_ | ConvertFrom-Json } catch {} } |
  Where-Object { [datetime]$_.time -gt $since -and ($_.source -eq 'app' -or $_.level -in 'warn','error') } |
  ForEach-Object { "{0} {1,-5} {2} {3}" -f $_.time, $_.level, $_.message, $_.error }
```

Useful lines: `opened chat … N messages`, `closed chat …` (only when you pick another chat),
`history.fetch …: received N`, `pending … resolved as …`, `encrypted history ready: …`,
`notification reply|markRead|open for …`, `reaction set on|removed from …`, `replying to …`,
`edited …`, `unsent …`, `searched …: N found, M older pages fetched`, `marked … read|unread`,
`muted|unmuted …`, `deleting|leaving|blocking|renaming … done|failed`,
`searched all chats: N messages found`, `pinned|unpinned …`, `loaded … requests`,
`accepting … done`, `adding N members to … done`, `sending N mentions in …`,
`created group … with N people`, `created a poll with N options in …`, `voted in poll … for N
options`, `added N choices to poll …`.

`the window was busy for N ms (M s after launch)` (`Core/UiWatchdog.cs`): the UI thread didn't
get to a tiny task for over 300 ms, so the window couldn't be moved, scrolled or typed in
meanwhile (one line per stretch). If the window seems stuck and there's no such line, the UI
thread was free: look outside Hermes (Windows, the machine's load).

Lines with `"component":"lightspeed"` come from messagix's decoder, which logs to zerolog's
global logger (pointed at `core.log` by `NewCore`). `Skipping dependency …` and `Unknown
dependency in sp` name the stored procedures Meta sent that messagix doesn't decode.
`Meta disabled sync for sync group` names the group.

Notifications need a message from someone else (your own don't notify); with the chat open
and the window in front, none is shown. Windows' Focus / Do not disturb hides them too.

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

The unpacked extension's ID, `ohdljkialpkkopjfgjoimoobhnmofpmp`, comes from the public `key`
in its manifest, so it's the same wherever it's loaded unpacked. There's no private key in the
repository (unpacked loading doesn't need one). A store upload has no `key`, and each store
gives the extension its own ID. The host's manifest allows every ID in
`browsersignin.ExtensionIDs`, and the host checks the caller against them again:

- the unpacked one;
- `EdgeStoreExtensionID`, `chgncbfopagfponeiabkdgimgpgmdhno` (Edge Add-ons, Store ID
  `0RDCKDKPHF3T`; Partner Center shows it as the CRX ID);
- `ChromeStoreExtensionID`, empty until it's published there.

The same IDs are in `Core/SignInHost.cs` and `install-signin.ps1`.

### Store extension

Edge Add-ons first; the code is ready for the Chrome Web Store too.

1. `.\Windows\pack-extension.ps1` zips `Windows\SignInExtension` without its `key` into
   `Windows\build\HermesSignIn-<version>.zip` (the version is the manifest's; raise it for each
   store update).
2. Upload it in Partner Center (Edge) or the Chrome Web Store developer dashboard, with the
   listing, privacy answers and reviewer notes in
   [SignInExtension-store.md](SignInExtension-store.md). The privacy policy is
   [SignInExtension-privacy.md](SignInExtension-privacy.md), linked from GitHub (so push it
   first).
3. Once the store shows the extension's ID, put it in `EdgeStoreExtensionID` (or
   `ChromeStoreExtensionID`) in `LibHermes/browsersignin/handoff.go`, `Core/SignInHost.cs` and
   `install-signin.ps1`, and make a release: the installer and each update register the host
   again with the new ID allowed, and `hermes-signin.exe` accepts it.
4. The sign-in screen's step 1 then has **Add to Edge** (or **Add to Chrome**), which opens the
   store page in the default browser (`SignInSupport.ExtensionStorePage`). Each store installs
   only into its own browser, and the sign-in tab opens in the default one, so the button
   follows the default browser. Without a listing for it, the button is **How to add it**,
   which opens [Setting it up](#setting-it-up) on GitHub.

The unpacked extension keeps working alongside the store one, for development.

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

### Setting it up

Once per PC (the app tells you if the host is missing):

1. An installed Hermes registers the host itself (see [Releases and updates](#releases-and-updates)).
   For a build, `.\Windows\install-signin.ps1` (builds and registers the host for Edge and Chrome).
2. Add the extension. Once it's in the store for your default browser, choose **Add to Edge**
   (or **Add to Chrome**) on Hermes's sign-in screen. Until then, or for development: in Edge,
   `edge://extensions` (Chrome: `chrome://extensions`), turn on Developer mode,
   **Load unpacked**, choose `Windows\SignInExtension`. Check the ID is
   `ohdljkialpkkopjfgjoimoobhnmofpmp`.
3. Start the app and choose **Sign In**. Sign in to Facebook in the browser tab that opens;
   the tab closes and the app shows your chats.

Without the app: run `build\hermesd.exe` and type
`{"id":1,"method":"signin.start","params":{"open":true}}`; it prints the `signin` event, then
`state` events as it connects.

The browser has to be the default one, or the tab opens elsewhere (`open: false` returns the
URL to open by hand). Firefox isn't supported yet (it registers hosts under
`HKCU\Software\Mozilla\NativeMessagingHosts` with an extension ID instead of an origin).

## Releases and updates

Windows releases are Velopack packages on GitHub Releases of **sesamsys/Hermes**, tagged
`windows-v<version>` (Sparkle and `Support/release.sh` on macOS). They have their own version
line (0.1.0, …); each one's notes start with the macOS release it's based on ("Based on Hermes
for Mac 2.0.1.").

- **Installing:** `HermesWindows-win-Setup.exe` from the release. It installs for this user
  only, no administrator rights, to `%LOCALAPPDATA%\HermesWindows` (pack ID `HermesWindows`, not
  `Hermes`: `%LOCALAPPDATA%\Hermes` has the sign-in host and notification pictures), with Start
  menu and desktop shortcuts, and starts Hermes. Data stays in `%APPDATA%\Hermes`. It isn't
  code-signed, so SmartScreen warns the first time (More info › Run anyway). Uninstall from
  Windows' Settings › Apps.
- **The sign-in host:** Velopack runs `Hermes.exe` with its own arguments on install, after each
  update, and before uninstalling; `Program.cs` hands that to `VelopackApp` first, which registers
  the host (`Core/SignInHost.cs`, as `install-signin.ps1` does: copied to
  `%LOCALAPPDATA%\Hermes\SignIn`, outside the app's folder, so an update can replace the app while
  a browser has the host open) and removes it on uninstall. The extension comes from the store
  (see [Store extension](#store-extension)) or is loaded unpacked.
- **Updates** (`Core/Updater.cs`, `MainWindow.Updates.cs`), like Sparkle: checked a moment after
  launch if the last check was a day ago, then daily (`%APPDATA%\Hermes\windows-updates.json`
  keeps the last check and a skipped version). A newer release shows "A new version of Hermes is
  available!" with its notes: **Install and Relaunch** (downloads it, the delta when there is
  one, with progress, then restarts), **Skip This Version**, **Remind Me Later**. ⋯ (above the
  chat list) › **Check for Updates…** checks now ("You're up to date!"); **About Hermes** shows
  the version. Only an installed Hermes updates: a build folder's says so.
- **Making a release:** write `Windows/releases/<version>.md` (the notes: "Based on Hermes for
  Mac …", then `## What's new` and `## Fixes`, user-facing, as on macOS; the update dialog shows
  them), then `.\Windows\release.ps1 -Version <version>`. The first run writes the version into
  `Hermes.csproj` (which keeps the last release's, so dev builds show it) and stops: commit it
  with the notes, push, and run it again. It publishes the app (Release, x64,
  self-contained, with `hermesd.exe` and `hermes-signin.exe`; `-p:Version` sets the version),
  downloads the previous release for the delta, packs it (`vpk pack`) and uploads a **draft**
  release (`vpk upload github`, with `gh auth token`); publish it on GitHub after a look, or pass
  `-Publish`. `-NoUpload` only packs, into `Windows/build/releases`, to try the installer. Needs
  `vpk` (`dotnet tool install -g vpk --version 1.2.161`, the same version as the `Velopack`
  package) and the GitHub CLI signed in. The installer is about 125 MB (.NET and the Windows App
  SDK are in it); updates after the first are deltas.

## What's left

| Part | Work |
|---|---|
| The app's features | `Windows/Hermes` has the basics; the rest of `App/` (about 19k lines of AppKit) is still to port. Still to port from the Mac: chats in their own windows and multiple accounts (both put off for now). |
| Live updates in regular chats (delayed) | Meta turned on "open write" (gkx 9575) for most accounts on 2026-12-22. New messages in some unencrypted chats then come only as a database 1 transaction that bumps the sequence ID (`LSUpsertSequenceId`, with `LSDisableSyncForSyncGroup` for group 10), and the message itself arrived only at the next reconnect. This isn't Windows-specific: `main` has the same mautrix-meta. mautrix-meta from 2026-12-23 resnapshots the mailbox after such a bump (upstream #764, #814, #847), and LibHermes now uses it. `Configs successfully setup!` logs `messenger_open_write`. Such messages now arrive 3 to 33 s late: messagix waits 3 s after the bump and resnapshots at most every 30 s. Tested on 2026-12-25: a message sent at 08:27:03 arrived at 08:27:35. The web client reads these chats live from database 237 ("open ignition"); upstream #859 (still open) adds that. |
| Key storage | `device.json`, `e2ee.db` and the session rely on the profile folder's ACL. Consider an explicit owner-only ACL or DPAPI. |
| Code signing | The installer and app aren't signed: SmartScreen warns on the first install (More info › Run anyway). Signing (e.g. Azure Trusted Signing) can be added to `release.ps1` later (`vpk pack --signParams`/`--azureTrustedSignFile`) without other changes. |
| The sign-in extension in the stores | Submitted to Edge Add-ons; its ID is in, and the next release registers it ([Store extension](#store-extension)). **Add to Edge** works once Microsoft publishes it. The Chrome Web Store later. |
| Firefox sign-in | A Firefox build of the extension and its host registration. |
| Mac-only extras | Shortcuts, Siri, Spotlight, the widget, the Share extension, Contacts, Quick Look: drop or replace later. |
