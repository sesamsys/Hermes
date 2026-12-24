package browsersignin

import (
	"strings"
	"testing"
	"time"
)

var signedIn = map[string]string{"c_user": "100", "xs": "secret", "datr": "d"}

func TestHandoffDeliversCookiesOnce(t *testing.T) {
	dir, now := t.TempDir(), time.Now()
	req, err := Begin(dir, "main", now)
	if err != nil {
		t.Fatal(err)
	}
	if Take(dir, req, now) != nil {
		t.Fatal("cookies before the helper delivered any")
	}
	if ok, err := Complete(dir, req.ID, signedIn, now); !ok || err != nil {
		t.Fatalf("complete: %v %v", ok, err)
	}
	got := Take(dir, req, now)
	if got["c_user"] != "100" || got["xs"] != "secret" {
		t.Fatalf("took %v", got)
	}
	if Take(dir, req, now) != nil || Pending(dir, now) != nil {
		t.Fatal("the sign-in wasn't ended by taking its cookies")
	}
}

func TestHandoffRejectsOtherRequestsAndExpiry(t *testing.T) {
	dir, now := t.TempDir(), time.Now()
	old, _ := Begin(dir, "main", now)
	req, _ := Begin(dir, "main", now)
	if ok, _ := Complete(dir, old.ID, signedIn, now); ok {
		t.Fatal("a replaced request was completed")
	}
	if ok, _ := Complete(dir, req.ID, signedIn, now.Add(Lifetime)); ok {
		t.Fatal("an expired request was completed")
	}
	if ok, _ := Complete(dir, req.ID, map[string]string{"c_user": "100"}, now); ok {
		t.Fatal("completed without a session cookie")
	}
	if ok, _ := Complete(dir, req.ID, signedIn, now); !ok {
		t.Fatal("the current request wasn't completed")
	}
	if Take(dir, old, now) != nil {
		t.Fatal("a replaced request took the cookies")
	}
	if Take(dir, req, now.Add(Lifetime)) != nil {
		t.Fatal("took cookies after expiry")
	}
}

func TestCancelOnlyEndsItsOwnRequest(t *testing.T) {
	dir, now := t.TempDir(), time.Now()
	old, _ := Begin(dir, "main", now)
	req, _ := Begin(dir, "main", now)
	Cancel(dir, old)
	if p := Pending(dir, now); p == nil || p.ID != req.ID {
		t.Fatal("cancelling an old request ended the current one")
	}
	Cancel(dir, req)
	if Pending(dir, now) != nil {
		t.Fatal("the request wasn't cancelled")
	}
}

func TestValidCookies(t *testing.T) {
	for name, cookies := range map[string]map[string]string{
		"non-numeric user": {"c_user": "1a", "xs": "x"},
		"newline":          {"c_user": "1", "xs": "x\ny"},
		"empty name":       {"c_user": "1", "xs": "x", "": "v"},
		"too large":        {"c_user": "1", "xs": strings.Repeat("x", maxCookieBytes)},
	} {
		if ValidCookies(cookies) {
			t.Errorf("%s: accepted", name)
		}
	}
	if !ValidCookies(signedIn) {
		t.Error("a signed-in session was rejected")
	}
}
