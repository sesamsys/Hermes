"use strict";
// Hermes Sign In for Chrome and Edge: the counterpart of SafariSignInExtension/background.js.
// It works only on the tab Hermes opened for signing in (marked with ?hermes_signin=<request>),
// and only hands Facebook's cookies to the native host (hermes-signin.exe), which checks the
// request against the one Hermes started. No credentials or page data are logged or sent elsewhere.

const HOST = "hermes.signin";
const LIFETIME_MS = 10 * 60 * 1000; // browsersignin.Lifetime
const native = message => chrome.runtime.sendNativeMessage(HOST, message);

const facebookURL = value => {
  try {
    const url = new URL(value);
    return url.protocol === "https:" && (url.hostname === "facebook.com" || url.hostname.endsWith(".facebook.com")) ? url : null;
  } catch { return null; }
};

// Bindings live in session storage: in memory only, and gone when the browser closes.
const bindingKey = tabId => `signin-${tabId}`;
const getBinding = async tabId => (await chrome.storage.session.get(bindingKey(tabId)))[bindingKey(tabId)];
const dropBinding = tabId => chrome.storage.session.remove(bindingKey(tabId));

async function bind(tabId, request) {
  const reply = await native({operation: "authorize", request});
  if (!reply?.allowed) return;
  await chrome.storage.session.set({[bindingKey(tabId)]: {request, since: Date.now()}});
  await chrome.tabs.sendMessage(tabId, {operation: "watch"}).catch(() => {});
}

// Bind only the specific sign-in tab opened by Hermes, following its redirects.
chrome.webNavigation.onBeforeNavigate.addListener(details => {
  if (details.frameId !== 0) return;
  const request = facebookURL(details.url)?.searchParams.get("hermes_signin");
  if (request && /^[0-9a-f]{32}$/.test(request)) bind(details.tabId, request).catch(() => {});
}, {url: [{hostEquals: "facebook.com"}, {hostSuffix: ".facebook.com"}]});

// Whether to keep watching the tab. The host is only started once there's a session to deliver,
// rather than at every check.
async function check(tab) {
  const url = facebookURL(tab?.url);
  if (!url || tab.id == null) return false;
  const binding = await getBinding(tab.id);
  if (!binding) return false;
  if (Date.now() - binding.since > LIFETIME_MS) { await dropBinding(tab.id); return false; }
  if (/\/(login|checkpoint|two_step_verification|recover|confirmemail|auth_platform)(\/|\.|$)/.test(url.pathname)) return true;
  const values = await chrome.cookies.getAll({url: "https://www.facebook.com/"});
  const cookies = {};
  for (const cookie of values) {
    const domain = cookie.domain.replace(/^\./, "");
    if (domain === "facebook.com" || domain.endsWith(".facebook.com")) cookies[cookie.name] = cookie.value;
  }
  if (!cookies.c_user || !cookies.xs) return true;
  const delivered = await native({operation: "complete", request: binding.request, cookies});
  // Delivered, or Hermes no longer waits for this request (cancelled, expired or replaced).
  await dropBinding(tab.id);
  if (delivered?.allowed) await chrome.tabs.remove(tab.id).catch(() => {});
  return false;
}

// Chrome needs sendResponse (returning true keeps the channel open) rather than a returned promise.
chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (message?.operation !== "check" || !sender.tab || sender.id !== chrome.runtime.id) return false;
  check(sender.tab)
    .then(watch => sendResponse({watch}))
    .catch(() => sendResponse({watch: false}));
  return true;
});

chrome.tabs.onRemoved.addListener(tabId => { dropBinding(tabId); });
