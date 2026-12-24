package main

import (
	"context"
	"encoding/json"
	"errors"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"sync"
	"time"

	"hermes/libhermes"
	"hermes/libhermes/browsersignin"
)

// Browser sign-in, hermesd's own requests (the macOS app does this in
// LoginWindowController and Accounts.stageBrowserSession):
//
//	signin.start  {open?: bool, accountKey?: string} → {url, requestID, expiresAt}
//	signin.cancel                                    → {}
//
// and then one "signin" event: {state: "complete"} (logged in; the core's "state"
// events follow), {state: "restartRequired"} (signed in again to the saved account:
// the session is staged and is picked up when hermesd next starts, keeping the
// account's messages and keys), {state: "expired"} or {state: "failed", error}.

const loginURL = "https://www.facebook.com/login/"

type signInEvent struct {
	State string `json:"state"`
	Error string `json:"error,omitempty"`
}

type signInStarted struct {
	URL       string    `json:"url"`
	RequestID string    `json:"requestID"`
	ExpiresAt time.Time `json:"expiresAt"`
}

type signIn struct {
	core    *libhermes.Core
	dataDir string
	out     *output

	mu     sync.Mutex
	dir    string
	req    *browsersignin.Request
	cancel context.CancelFunc
}

func newSignIn(core *libhermes.Core, dataDir string, out *output) *signIn {
	return &signIn{core: core, dataDir: dataDir, out: out}
}

// handle answers a signin.* request; it reports false for other methods.
func (s *signIn) handle(id int64, method string, params json.RawMessage) bool {
	switch method {
	case "signin.start":
		var p struct {
			Open       bool   `json:"open"`
			AccountKey string `json:"accountKey"`
		}
		if len(params) > 0 && json.Unmarshal(params, &p) != nil {
			s.out.response(id, nil, errors.New("invalid params"))
			return true
		}
		result, err := s.start(p.AccountKey, p.Open)
		s.out.response(id, result, err)
	case "signin.cancel":
		s.stop()
		s.out.response(id, nil, nil)
	default:
		return false
	}
	return true
}

func (s *signIn) start(accountKey string, open bool) (*signInStarted, error) {
	s.stop()
	dir, err := browsersignin.DefaultDir()
	if err != nil {
		return nil, err
	}
	if accountKey == "" {
		accountKey = "main"
	}
	req, err := browsersignin.Begin(dir, accountKey, time.Now())
	if err != nil {
		return nil, err
	}
	link, err := url.Parse(loginURL)
	if err != nil {
		return nil, err
	}
	link.RawQuery = url.Values{"hermes_signin": {req.ID}}.Encode()

	ctx, cancel := context.WithDeadline(context.Background(), req.CreatedAt.Add(browsersignin.Lifetime))
	s.mu.Lock()
	s.dir, s.req, s.cancel = dir, &req, cancel
	s.mu.Unlock()
	go s.wait(ctx, dir, req)

	if open {
		if err = openBrowser(link.String()); err != nil {
			s.stop()
			return nil, errors.New("couldn't open the browser: " + err.Error())
		}
	}
	return &signInStarted{URL: link.String(), RequestID: req.ID, ExpiresAt: req.CreatedAt.Add(browsersignin.Lifetime)}, nil
}

// stop cancels the sign-in in progress, if any.
func (s *signIn) stop() {
	s.mu.Lock()
	cancel, dir, req := s.cancel, s.dir, s.req
	s.cancel, s.req = nil, nil
	s.mu.Unlock()
	if cancel != nil {
		cancel()
	}
	if req != nil {
		browsersignin.Cancel(dir, *req)
	}
}

// current reports whether req is still the sign-in in progress.
func (s *signIn) current(req browsersignin.Request) bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.req != nil && s.req.ID == req.ID
}

func (s *signIn) wait(ctx context.Context, dir string, req browsersignin.Request) {
	ticker := time.NewTicker(500 * time.Millisecond)
	defer ticker.Stop()
	for {
		select {
		case <-ctx.Done():
			if errors.Is(ctx.Err(), context.DeadlineExceeded) && s.current(req) {
				s.stop()
				s.out.event("signin", signInEvent{State: "expired"})
			}
			return
		case <-ticker.C:
			cookies := browsersignin.Take(dir, req, time.Now())
			if cookies == nil {
				continue
			}
			s.mu.Lock()
			if s.req != nil && s.req.ID == req.ID {
				s.req, s.cancel = nil, nil
			}
			s.mu.Unlock()
			s.out.event("signin", s.finish(cookies))
			return
		}
	}
}

// finish logs in with the delivered session.
func (s *signIn) finish(cookies map[string]string) signInEvent {
	saved, user := s.core.SavedAccountID(), cookies["c_user"]
	switch {
	case saved != "" && saved == user:
		if err := stageBrowserSession(s.dataDir, user, cookies); err != nil {
			return signInEvent{State: "failed", Error: "couldn't save the session: " + err.Error()}
		}
		return signInEvent{State: "restartRequired"}
	case saved != "":
		// Login would replace the saved account's messages and keys.
		return signInEvent{State: "failed", Error: "signed in to a different Facebook account than the one saved in this data folder"}
	}
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Minute)
	defer cancel()
	if err := s.core.Login(ctx, cookies); err != nil {
		return signInEvent{State: "failed", Error: err.Error()}
	}
	return signInEvent{State: "complete"}
}

// stageBrowserSession writes browser-session.json, which the core validates and
// uses at its next start (LibHermes/browser_session.go).
func stageBrowserSession(dataDir, userID string, cookies map[string]string) error {
	data, err := json.Marshal(struct {
		UserID    string            `json:"userID"`
		CreatedAt float64           `json:"createdAt"`
		Cookies   map[string]string `json:"cookies"`
	}{userID, float64(time.Now().UnixNano()) / 1e9, cookies})
	if err != nil {
		return err
	}
	tmp, err := os.CreateTemp(dataDir, ".session-*")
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
	return os.Rename(tmp.Name(), filepath.Join(dataDir, "browser-session.json"))
}

// openBrowser opens the link in the default browser, without a shell.
func openBrowser(link string) error {
	switch runtime.GOOS {
	case "windows":
		return exec.Command("rundll32", "url.dll,FileProtocolHandler", link).Start()
	case "darwin":
		return exec.Command("open", link).Start()
	default:
		return exec.Command("xdg-open", link).Start()
	}
}
