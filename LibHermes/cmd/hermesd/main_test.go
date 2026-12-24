package main

import (
	"testing"
	"time"
)

func TestResponseID(t *testing.T) {
	if id, ok := responseID([]byte(`{"type":"response","id":7,"result":{}}`)); !ok || id != 7 {
		t.Fatalf("response not recognized: %d %v", id, ok)
	}
	if _, ok := responseID([]byte(`{"type":"event","event":"state","data":{}}`)); ok {
		t.Fatal("event taken for a response")
	}
}

func TestOutstandingWaitsForEveryAnswer(t *testing.T) {
	var o outstanding
	if !o.wait(time.Second) {
		t.Fatal("waiting with nothing outstanding should return at once")
	}
	o.add(1)
	o.add(1) // a client reusing an ID still needs both answers
	o.add(2)
	o.answered(1)
	o.answered(2)
	if o.wait(50 * time.Millisecond) {
		t.Fatal("returned with a request still unanswered")
	}
	o.answered(1)
	o.answered(9) // an unknown ID is ignored
	if !o.wait(time.Second) {
		t.Fatal("still waiting after every request was answered")
	}
}
