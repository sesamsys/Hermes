package main

import (
	"bytes"
	"testing"
	"time"

	"hermes/libhermes/browsersignin"
)

func frames(t *testing.T, messages ...message) *bytes.Buffer {
	t.Helper()
	var buf bytes.Buffer
	for _, m := range messages {
		if err := write(&buf, m); err != nil {
			t.Fatal(err)
		}
	}
	return &buf
}

func replies(t *testing.T, out *bytes.Buffer) []bool {
	t.Helper()
	var got []bool
	for out.Len() > 0 {
		var r reply
		if err := read(out, &r); err != nil {
			t.Fatal(err)
		}
		got = append(got, r.Allowed)
	}
	return got
}

func TestHostDeliversCookiesForThePendingRequest(t *testing.T) {
	dir := t.TempDir()
	req, err := browsersignin.Begin(dir, "main", time.Now())
	if err != nil {
		t.Fatal(err)
	}
	cookies := map[string]string{"c_user": "100", "xs": "secret"}
	in := frames(t,
		message{Operation: "authorize", Request: "wrong"},
		message{Operation: "authorize", Request: req.ID},
		message{Operation: "complete", Request: "wrong", Cookies: cookies},
		message{Operation: "complete", Request: req.ID, Cookies: cookies},
		message{Operation: "unknown"},
	)
	var out bytes.Buffer
	if err = serve(in, &out, dir); err != nil {
		t.Fatal(err)
	}
	want := []bool{false, true, false, true, false}
	got := replies(t, &out)
	if len(got) != len(want) {
		t.Fatalf("replies %v, want %v", got, want)
	}
	for i := range want {
		if got[i] != want[i] {
			t.Fatalf("replies %v, want %v", got, want)
		}
	}
	if taken := browsersignin.Take(dir, req, time.Now()); taken["xs"] != "secret" {
		t.Fatal("Hermes didn't get the delivered cookies")
	}
}

func TestHostChecksTheCaller(t *testing.T) {
	for _, id := range browsersignin.ExtensionIDs() {
		if !allowedOrigin("chrome-extension://" + id + "/") {
			t.Fatalf("the Hermes extension %s was refused", id)
		}
	}
	if allowedOrigin("chrome-extension:///") {
		t.Fatal("an empty extension ID was allowed")
	}
	if allowedOrigin("chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/") {
		t.Fatal("another extension was allowed")
	}
}

func TestHostRefusesOversizedMessages(t *testing.T) {
	var buf bytes.Buffer
	buf.Write([]byte{0, 0, 0, 0x7f}) // about 2 GiB
	if err := serve(&buf, &bytes.Buffer{}, t.TempDir()); err == nil {
		t.Fatal("an oversized message was accepted")
	}
}
