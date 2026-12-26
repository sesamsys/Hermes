# Hermes Sign In: store listing

What to fill in when submitting `Windows/build/HermesSignIn-<version>.zip` (from
`Windows\pack-extension.ps1`) to Microsoft Edge Add-ons (Partner Center) or the Chrome Web
Store. See [Windows.md](Windows.md#store-extension) for the steps around it.

## Listing

- **Name:** Hermes Sign In (from the manifest)
- **Category:** Productivity
- **Language:** English
- **Short description** (the manifest's, also used as Chrome's summary):
  Connect your Facebook sign-in to Hermes automatically, only when you start signing in from Hermes.
- **Description:**

  > Hermes Sign In is the companion of Hermes for Windows, an open-source Messenger app for the
  > desktop. It makes signing in to Hermes one step: choose Sign In in Hermes, sign in to
  > Facebook in the browser tab that opens, and the tab closes with Hermes signed in.
  >
  > It works only on the tab Hermes opened for signing in, and only once you've signed in
  > there. It then hands your Facebook session cookies to Hermes on your PC, through the
  > browser's native messaging. Nothing is sent over the internet, and the extension keeps
  > nothing after the sign-in. It doesn't read your password, page content or browsing
  > history, or anything from other websites.
  >
  > The extension does nothing on its own: it needs Hermes for Windows, which installs the
  > small helper the browser talks to.
  >
  > Hermes isn't affiliated with or endorsed by Meta. Facebook and Messenger are trademarks of
  > Meta Platforms, Inc.
  >
  > Source code: https://github.com/sesamsys/Hermes

- **Website:** https://github.com/sesamsys/Hermes
- **Privacy policy URL:**
  https://github.com/sesamsys/Hermes/blob/windows-port/docs/SignInExtension-privacy.md
  (push it first, so the page exists)
- **Support contact:** the Partner Center account's email address (the fork's GitHub issues
  are turned off).
- **Logo:** `Windows/SignInExtension/store-logo.png`, 300×300, scaled from the macOS app icon
  (`docs/images/icon.png`). It isn't part of the extension's zip. Chrome uses the extension's
  128×128 `icon.png`.
- **Screenshots:** optional on Edge (640×480 or 1280×800); Chrome wants at least one (1280×800
  or 640×400). `Windows/SignInExtension/store-screenshot.png` is Hermes's sign-in screen at
  1280×800. To take one without signing out, start a build with `APPDATA` set to an empty
  folder: hermesd keeps its data in `%APPDATA%\Hermes`, so it starts signed out (the app's own
  settings, like `windows-window.json`, still use the real folder).
- **Visibility:** Public. (Hidden keeps it off search but installable from its link, which
  is all Hermes needs.)

## Privacy questions

- **Single purpose** (Chrome): Hands the user's Facebook sign-in to the Hermes app on the
  same PC, when the user starts signing in from Hermes.
- **Data collected:** Authentication information (Facebook session cookies). It's passed to
  the Hermes app on the user's PC only, not sent to the developer or anyone else, not sold,
  not used for anything but signing in.
- **Remote code:** None.

### Permission justifications

| Permission | Justification |
|---|---|
| `cookies` | Reads the facebook.com session cookies once the user has signed in, to give them to the Hermes app on the same PC. |
| `nativeMessaging` | Talks to `hermes.signin`, the helper Hermes installs, which hands the session to Hermes. |
| `storage` | Remembers which tab is the sign-in tab while the sign-in is under way (session storage, cleared when the browser closes). |
| `webNavigation` | Recognizes the tab Hermes opened (by the one-time code in its address) and follows Facebook's redirects on it. |
| Host `https://*.facebook.com/*` | The sign-in happens on facebook.com; the extension does nothing on any other site. |

## Notes for certification

> This extension is the sign-in helper of Hermes for Windows, a desktop Messenger app
> (https://github.com/sesamsys/Hermes/releases, the latest windows-v release). It does nothing
> unless Hermes starts a sign-in: Hermes opens
> https://www.facebook.com/login/?hermes_signin=<32 hex digits> and the extension, through
> native messaging to the host Hermes installs (hermes.signin), checks that code and later
> hands over the facebook.com session cookies. To try it: install Hermes for Windows, start
> it, choose Sign In, and sign in to Facebook in the tab that opens; the tab closes and Hermes
> shows the chats. Without Hermes, the extension stays idle. A Facebook account is needed;
> the source of the extension is in Windows/SignInExtension of the same repository.
