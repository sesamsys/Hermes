package libhermes

import (
	"slices"
	"strings"
	"unicode"

	"golang.org/x/text/runes"
	"golang.org/x/text/transform"
	"golang.org/x/text/unicode/norm"
)

// MARK: - Searching a chat

// searchFold lowercases and drops accents, so "tukorfuro" finds "Tükörfúrógép".
func searchFold(s string) string {
	folded, _, err := transform.String(transform.Chain(norm.NFD, runes.Remove(runes.In(unicode.Mn)), norm.NFC), s)
	if err != nil {
		folded = s
	}
	return strings.ToLower(folded)
}

// searchMessages finds the chat's stored messages containing the text (ignoring case and
// accents), oldest first, at most the newest limit. HasMore: Messenger has older history the
// app can fetch (fetchOlder) to search further back.
func (c *Core) searchMessages(threadID, text string, limit int) apiMessagesPage {
	query := searchFold(strings.TrimSpace(text))
	var found []*messageRow
	if query != "" {
		for _, m := range c.store.AllMessages(threadID) {
			if !m.IsSystem && !m.IsUnsent && strings.Contains(searchFold(m.Text), query) {
				found = append(found, m)
			}
		}
	}
	if limit > 0 && len(found) > limit {
		found = found[len(found)-limit:]
	}
	return c.messagesPage(found, c.canFetchOlder(threadID))
}

// MARK: - Searching every chat

const (
	searchAllDefault = 100
	searchAllMax     = 500
)

// searchAllMessages finds the stored messages containing the text (ignoring case and accents)
// in every chat of the chat list (not requests, spam or archived chats), newest first, at most
// limit. HasMore: there are more matches. Only what's stored: older history still on Messenger
// isn't searched. The Windows app's search box uses it (the macOS app has Spotlight for this).
func (c *Core) searchAllMessages(text string, limit int) apiMessagesPage {
	query := searchFold(strings.TrimSpace(text))
	if query == "" {
		return apiMessagesPage{Messages: []apiMessage{}}
	}
	if limit <= 0 {
		limit = searchAllDefault
	}
	limit = min(limit, searchAllMax)
	listed := map[string]bool{}
	for _, t := range c.store.ListThreads() {
		if t.Visible() && t.RequestList() == "" {
			listed[t.ID] = true
		}
	}
	ids, more := c.store.searchMessageIDs(query, listed, limit)
	rows := c.store.messagesByID(ids)
	// messagesByID doesn't keep the order: newest first again.
	order := make(map[string]int, len(ids))
	for i, id := range ids {
		order[id] = i
	}
	slices.SortFunc(rows, func(a, b *messageRow) int { return order[a.ID] - order[b.ID] })
	return c.messagesPage(rows, more)
}

// searchMessageIDs returns the IDs of the newest messages in the chats whose folded text
// contains the (folded) query, at most limit, and whether there are more. It reads only the
// text, not whole messages, so searching thousands stays quick.
func (s *Store) searchMessageIDs(query string, threads map[string]bool, limit int) (ids []string, more bool) {
	rows, err := s.db.Query(`SELECT id, thread_id, text FROM messages
		WHERE is_system=0 AND is_unsent=0 AND text!='' ORDER BY timestamp DESC`)
	if err != nil {
		return nil, false
	}
	defer rows.Close()
	for rows.Next() {
		var id, threadID, text string
		if rows.Scan(&id, &threadID, &text) != nil || !threads[threadID] {
			continue
		}
		if !strings.Contains(searchFold(text), query) {
			continue
		}
		if len(ids) == limit {
			return ids, true
		}
		ids = append(ids, id)
	}
	return ids, false
}
