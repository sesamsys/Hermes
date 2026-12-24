package libhermes

import (
	"testing"

	"go.mau.fi/mautrix-meta/pkg/messagix/table"
)

func TestSearchAllMessages(t *testing.T) {
	c, _ := historyTestCore(t)
	c.store.PutThread(&threadRow{ID: "1", Type: table.ONE_TO_ONE, Name: "Anna", LastActivity: 5000, Folder: folderInbox})
	c.store.PutThread(&threadRow{ID: "2", Type: table.GROUP_THREAD, Name: "Hikers", LastActivity: 4000, Folder: folderInbox})
	c.store.PutThread(&threadRow{ID: "3", Type: table.ONE_TO_ONE, Name: "A request", LastActivity: 3000, Folder: folderRequests})
	c.store.PutThread(&threadRow{ID: "4", Type: table.ONE_TO_ONE, Name: "Archived", LastActivity: 2000, Folder: folderArchived})
	for _, m := range []*messageRow{
		{ID: "a1", ThreadID: "1", SenderID: "10", Timestamp: 1000, Text: "Árvíztűrő tükörfúrógép"},
		{ID: "a2", ThreadID: "1", SenderID: "10", Timestamp: 3000, Text: "the tukor again"},
		{ID: "b1", ThreadID: "2", SenderID: "11", Timestamp: 2000, Text: "Tükör at the hut"},
		{ID: "b2", ThreadID: "2", SenderID: "11", Timestamp: 2500, Text: "tükör", IsSystem: true},
		{ID: "b3", ThreadID: "2", SenderID: "11", Timestamp: 2600, Text: "unrelated"},
		{ID: "r1", ThreadID: "3", SenderID: "12", Timestamp: 2700, Text: "tükör from a stranger"},
		{ID: "x1", ThreadID: "4", SenderID: "13", Timestamp: 2800, Text: "tükör, archived"},
	} {
		if err := c.store.PutMessage(m); err != nil {
			t.Fatal(err)
		}
	}

	page := c.searchAllMessages("TUKOR", 0)
	got := make([]string, len(page.Messages))
	for i, m := range page.Messages {
		got[i] = m.ID
	}
	// Newest first; not system messages, requests or archived chats; accents and case ignored.
	want := []string{"a2", "b1", "a1"}
	if len(got) != len(want) || got[0] != want[0] || got[1] != want[1] || got[2] != want[2] {
		t.Fatalf("found %v, want %v", got, want)
	}
	if page.HasMore {
		t.Fatal("hasMore without more matches")
	}
	if page.Messages[1].ThreadID != "2" {
		t.Fatal("a match doesn't say its chat")
	}

	limited := c.searchAllMessages("tukor", 2)
	if len(limited.Messages) != 2 || !limited.HasMore || limited.Messages[0].ID != "a2" {
		t.Fatalf("limit 2: %d messages, hasMore %v", len(limited.Messages), limited.HasMore)
	}
	if empty := c.searchAllMessages("   ", 0); len(empty.Messages) != 0 || empty.HasMore {
		t.Fatal("an empty search found something")
	}
}
