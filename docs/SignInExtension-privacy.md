# Hermes Sign In: privacy policy

*Last updated: December 25, 2026*

Hermes Sign In is a browser extension for Microsoft Edge and Google Chrome. Its only job is to
pass your Facebook sign-in to Hermes for Windows, a Messenger app that runs on your PC, when
you sign in from Hermes. This page says what it reads, where that goes, and what it keeps.

## What it reads

- **Which tab Hermes opened.** When you choose Sign In in Hermes, Hermes opens facebook.com in
  your browser with a one-time sign-in code in the address (`?hermes_signin=…`). The extension
  watches page loads on facebook.com for that code, so it knows which tab to help with. It
  ignores every other tab and every other website.
- **Facebook's cookies, on that tab only, once you've signed in.** When that tab is signed in to
  Facebook, the extension reads the facebook.com cookies that make up your session (such as
  `c_user` and `xs`). These let Hermes use Messenger as you, the same way the Facebook website
  does.

It doesn't read your password, the content of web pages, your browsing history, or cookies from
any other website.

## Where it goes

The cookies go to one place: Hermes on your own PC, through the browser's native messaging
(a program, `hermes-signin.exe`, that Hermes installs and the browser starts for this extension
only). That program first checks that the sign-in code matches the sign-in Hermes started, then
writes the cookies to a folder only your Windows account can read, where Hermes picks them up
and deletes the file.

The extension sends nothing over the internet, to the developer or to anyone else. It has no
analytics, ads or tracking. Hermes itself then talks to Meta's servers as Messenger does.

## What it keeps

While a sign-in is under way, the extension remembers the tab and the sign-in code in the
browser's session storage, which is kept in memory and cleared when the browser closes. It
forgets them once the sign-in is handed to Hermes, cancelled, or after 10 minutes. It stores
nothing else.

## Permissions

| Permission | Why |
|---|---|
| Access to facebook.com | To recognize the tab Hermes opened and see when it has signed in. |
| Cookies | To read the facebook.com session cookies on that tab. |
| Native messaging | To hand them to Hermes on your PC. |
| Storage | To remember the sign-in tab while the sign-in is under way (session storage only). |
| Web navigation | To notice when the tab Hermes opened loads, following Facebook's redirects. |

## Source and contact

The extension and Hermes are open source (AGPL-3.0):
[github.com/sesamsys/Hermes](https://github.com/sesamsys/Hermes), in `Windows/SignInExtension`.
Questions or problems: write to the support contact on the extension's store page.

Hermes isn't affiliated with or endorsed by Meta. Facebook and Messenger are trademarks of
Meta Platforms, Inc.
