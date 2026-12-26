// Package browsersignin is the Windows counterpart of Shared/BrowserSignInHandoff.swift:
// a short-lived, account-bound handoff between Hermes and its browser sign-in helper.
//
// Hermes writes request.json (a random ID, the account it's for, when) to a folder
// only the user can read. The browser extension's native messaging host
// (cmd/hermes-signin) checks a sign-in tab's ID against it and, once Facebook has
// signed in, writes result.json with the cookies. Hermes takes the result, which
// removes both files. A request expires after Lifetime. Nothing here goes over the
// network.
package browsersignin

import (
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"os"
	"path/filepath"
	"time"
)

// Lifetime is how long a sign-in request stays valid.
const Lifetime = 10 * time.Minute

const (
	// HostName is the native messaging host's name, registered by
	// Windows/install-signin.ps1 for Chrome and Edge.
	HostName = "hermes.signin"
	// ExtensionID is Windows/SignInExtension's ID when it's loaded unpacked, fixed by
	// the public key in its manifest.
	ExtensionID = "ohdljkialpkkopjfgjoimoobhnmofpmp"
	// EdgeStoreExtensionID and ChromeStoreExtensionID are the IDs each store gives
	// the published extension (a store upload has no key, so it gets a new ID).
	// Empty until it's published there.
	EdgeStoreExtensionID   = "chgncbfopagfponeiabkdgimgpgmdhno"
	ChromeStoreExtensionID = ""
)

// ExtensionIDs are the extensions that may start the host: the unpacked one and
// each published one. Windows/Hermes/Core/SignInHost.cs and
// Windows/install-signin.ps1 register the same list.
func ExtensionIDs() []string {
	var ids []string
	for _, id := range []string{ExtensionID, EdgeStoreExtensionID, ChromeStoreExtensionID} {
		if id != "" {
			ids = append(ids, id)
		}
	}
	return ids
}

const (
	requestFile = "request.json"
	resultFile  = "result.json"
	maxFileSize = 256 << 10
	// The same bounds as BrowserSignInHandoff.valid.
	maxCookies     = 128
	maxCookieBytes = 131072
)

// Request is one sign-in Hermes started.
type Request struct {
	ID         string    `json:"id"`
	AccountKey string    `json:"accountKey"`
	CreatedAt  time.Time `json:"createdAt"`
}

type result struct {
	Request Request           `json:"request"`
	Cookies map[string]string `json:"cookies"`
}

// DefaultDir is %AppData%\Hermes\BrowserSignIn (the user config folder elsewhere).
// HERMES_SIGNIN_DIR overrides it, for tests; the browser starts the host without it.
func DefaultDir() (string, error) {
	if dir := os.Getenv("HERMES_SIGNIN_DIR"); dir != "" {
		return dir, nil
	}
	base, err := os.UserConfigDir()
	if err != nil {
		return "", err
	}
	return filepath.Join(base, "Hermes", "BrowserSignIn"), nil
}

// Begin starts a sign-in for the account, replacing any earlier one.
func Begin(dir, accountKey string, now time.Time) (Request, error) {
	// On Windows the folder gets its user-only access from the profile folder it's in.
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return Request{}, err
	}
	_ = os.Chmod(dir, 0o700)
	id, err := newID()
	if err != nil {
		return Request{}, err
	}
	req := Request{ID: id, AccountKey: accountKey, CreatedAt: now.UTC()}
	if err = writeJSON(dir, requestFile, req); err != nil {
		return Request{}, err
	}
	_ = os.Remove(filepath.Join(dir, resultFile))
	return req, nil
}

// Pending is the sign-in in progress, if one is and it hasn't expired.
func Pending(dir string, now time.Time) *Request {
	var req Request
	if readJSON(dir, requestFile, &req) != nil || !validID(req.ID) {
		return nil
	}
	age := now.Sub(req.CreatedAt)
	if age < -5*time.Second || age >= Lifetime {
		return nil
	}
	return &req
}

// Complete stores the cookies for the pending request with this ID. It reports
// false (and stores nothing) if that isn't the pending request or the cookies
// aren't a signed-in Facebook session.
func Complete(dir, id string, cookies map[string]string, now time.Time) (bool, error) {
	req := Pending(dir, now)
	if req == nil || req.ID != id || !ValidCookies(cookies) {
		return false, nil
	}
	if err := writeJSON(dir, resultFile, result{Request: *req, Cookies: cookies}); err != nil {
		return false, err
	}
	return true, nil
}

// Take returns the cookies once the helper has delivered them for req, and ends
// the sign-in. It returns nil while they haven't come.
func Take(dir string, req Request, now time.Time) map[string]string {
	pending := Pending(dir, now)
	if pending == nil || !pending.same(req) {
		return nil
	}
	var res result
	if readJSON(dir, resultFile, &res) != nil || !res.Request.same(req) || !ValidCookies(res.Cookies) {
		return nil
	}
	Cancel(dir, req)
	return res.Cookies
}

// Cancel ends the sign-in, if req is still the current one.
func Cancel(dir string, req Request) {
	var current Request
	if readJSON(dir, requestFile, &current) != nil || current.ID != req.ID {
		return
	}
	_ = os.Remove(filepath.Join(dir, requestFile))
	_ = os.Remove(filepath.Join(dir, resultFile))
}

// ValidCookies reports whether the cookies look like a signed-in Facebook session
// of a reasonable size.
func ValidCookies(cookies map[string]string) bool {
	user, session := cookies["c_user"], cookies["xs"]
	if user == "" || session == "" || len(cookies) > maxCookies {
		return false
	}
	for _, r := range user {
		if r < '0' || r > '9' {
			return false
		}
	}
	size := 0
	for name, value := range cookies {
		if name == "" || hasNewline(name) || hasNewline(value) {
			return false
		}
		size += len(name) + len(value)
	}
	return size <= maxCookieBytes
}

func (r Request) same(other Request) bool {
	return r.ID == other.ID && r.AccountKey == other.AccountKey && r.CreatedAt.Equal(other.CreatedAt)
}

func hasNewline(s string) bool {
	for _, r := range s {
		if r == '\n' || r == '\r' || r == '\u2028' || r == '\u2029' || r == '\u0085' {
			return true
		}
	}
	return false
}

// newID is 128 random bits as 32 hex digits.
func newID() (string, error) {
	var b [16]byte
	if _, err := rand.Read(b[:]); err != nil {
		return "", err
	}
	return hex.EncodeToString(b[:]), nil
}

func validID(id string) bool {
	if len(id) != 32 {
		return false
	}
	_, err := hex.DecodeString(id)
	return err == nil
}

func readJSON(dir, name string, value any) error {
	f, err := os.Open(filepath.Join(dir, name))
	if err != nil {
		return err
	}
	defer f.Close()
	info, err := f.Stat()
	if err != nil {
		return err
	}
	if info.Size() > maxFileSize {
		return errors.New("handoff file is too large")
	}
	return json.NewDecoder(f).Decode(value)
}

// writeJSON replaces the file atomically (os.Rename replaces an existing file on Windows too).
func writeJSON(dir, name string, value any) error {
	data, err := json.Marshal(value)
	if err != nil {
		return err
	}
	tmp, err := os.CreateTemp(dir, ".handoff-*")
	if err != nil {
		return err
	}
	defer os.Remove(tmp.Name())
	_ = tmp.Chmod(0o600)
	if _, err = tmp.Write(data); err == nil {
		err = tmp.Sync()
	}
	if closeErr := tmp.Close(); err == nil {
		err = closeErr
	}
	if err != nil {
		return err
	}
	return os.Rename(tmp.Name(), filepath.Join(dir, name))
}
