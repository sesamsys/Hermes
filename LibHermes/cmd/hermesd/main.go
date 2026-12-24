// Command hermesd runs LibHermes as a standalone process, without cgo.
//
// It is the Windows counterpart of Core/main.go (the C ABI adapter the macOS app
// links). A client starts hermesd and talks to it over stdin/stdout:
//
//	stdin:  one JSON request per line, e.g. {"id":1,"method":"threads.list"}
//	stdout: one JSON response or event per line (the same envelopes as the C bridge)
//
// The library's methods are in LibHermes/rpc.go; hermesd adds browser sign-in
// (signin.go). When stdin closes, hermesd waits (up to drainTimeout) for the
// requests it has already accepted to be answered, then exits. Its own errors go
// to stderr; the library writes core.log in the data directory.
package main

import (
	"bufio"
	"encoding/json"
	"flag"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"sync"
	"time"

	"hermes/libhermes"
)

const (
	// maxRequestSize bounds one request line.
	maxRequestSize = 16 << 20
	// drainTimeout is how long hermesd waits for answers after stdin closes
	// (the library's own request timeout is 2 minutes).
	drainTimeout = 2*time.Minute + 10*time.Second
)

func main() {
	dataDir := flag.String("data", defaultDataDir(), "Hermes account data directory")
	flag.Parse()

	if err := os.MkdirAll(*dataDir, 0o700); err != nil {
		fmt.Fprintln(os.Stderr, "hermesd: cannot create data directory:", err)
		os.Exit(1)
	}

	var pending outstanding
	out := newOutput(os.Stdout)
	core := libhermes.NewCore(*dataDir, func(data []byte) {
		out.write(data)
		if id, ok := responseID(data); ok {
			pending.answered(id)
		}
	})
	signIn := newSignIn(core, *dataDir, out)

	ready := make(chan struct{})
	go core.Start(ready)
	<-ready

	// Requests are handed over in order, as Core/main.go does; HandleRequest
	// queues slow work (sends) itself.
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 0, 64<<10), maxRequestSize)
	for scanner.Scan() {
		line := scanner.Bytes()
		if len(line) == 0 {
			continue
		}
		var head struct {
			ID     int64           `json:"id"`
			Method string          `json:"method"`
			Params json.RawMessage `json:"params"`
		}
		if err := json.Unmarshal(line, &head); err != nil || head.Method == "" {
			fmt.Fprintln(os.Stderr, "hermesd: ignored an invalid request line")
			continue
		}
		if signIn.handle(head.ID, head.Method, head.Params) {
			continue
		}
		pending.add(head.ID)
		request := make([]byte, len(line))
		copy(request, line)
		core.HandleRequest(request)
	}
	if err := scanner.Err(); err != nil {
		fmt.Fprintln(os.Stderr, "hermesd: reading requests:", err)
	}
	signIn.stop()
	if !pending.wait(drainTimeout) {
		fmt.Fprintln(os.Stderr, "hermesd: exiting with unanswered requests")
	}
}

// output writes one JSON object per line, from any goroutine.
type output struct {
	mu sync.Mutex
	w  *bufio.Writer
}

func newOutput(w io.Writer) *output { return &output{w: bufio.NewWriter(w)} }

func (o *output) write(data []byte) {
	o.mu.Lock()
	defer o.mu.Unlock()
	_, _ = o.w.Write(data)
	_ = o.w.WriteByte('\n')
	_ = o.w.Flush()
}

func (o *output) encode(value any) {
	data, err := json.Marshal(value)
	if err != nil {
		fmt.Fprintln(os.Stderr, "hermesd: encoding output:", err)
		return
	}
	o.write(data)
}

// response and event use the library's envelopes (LibHermes/events.go).
func (o *output) response(id int64, result any, err error) {
	env := struct {
		Type   string `json:"type"`
		ID     int64  `json:"id"`
		Result any    `json:"result,omitempty"`
		Error  string `json:"error,omitempty"`
	}{Type: "response", ID: id}
	switch {
	case err != nil:
		env.Error = err.Error()
	case result == nil:
		env.Result = struct{}{}
	default:
		env.Result = result
	}
	o.encode(env)
}

func (o *output) event(name string, data any) {
	o.encode(struct {
		Type  string `json:"type"`
		Event string `json:"event"`
		Data  any    `json:"data"`
	}{"event", name, data})
}

// outstanding counts accepted requests by ID until their response is written.
type outstanding struct {
	mu    sync.Mutex
	ids   map[int64]int
	empty *sync.Cond
}

func (o *outstanding) init() {
	if o.ids == nil {
		o.ids = map[int64]int{}
		o.empty = sync.NewCond(&o.mu)
	}
}

func (o *outstanding) add(id int64) {
	o.mu.Lock()
	defer o.mu.Unlock()
	o.init()
	o.ids[id]++
}

func (o *outstanding) answered(id int64) {
	o.mu.Lock()
	defer o.mu.Unlock()
	o.init()
	if o.ids[id] <= 1 {
		delete(o.ids, id)
	} else {
		o.ids[id]--
	}
	if len(o.ids) == 0 {
		o.empty.Broadcast()
	}
}

// wait blocks until every request is answered or the timeout passes.
func (o *outstanding) wait(timeout time.Duration) bool {
	done := make(chan struct{})
	go func() {
		o.mu.Lock()
		o.init()
		for len(o.ids) > 0 {
			o.empty.Wait()
		}
		o.mu.Unlock()
		close(done)
	}()
	select {
	case <-done:
		return true
	case <-time.After(timeout):
		return false
	}
}

func responseID(data []byte) (int64, bool) {
	var env struct {
		Type string `json:"type"`
		ID   int64  `json:"id"`
	}
	if json.Unmarshal(data, &env) != nil || env.Type != "response" {
		return 0, false
	}
	return env.ID, true
}

// defaultDataDir is %AppData%\Hermes on Windows, and the user config directory elsewhere.
func defaultDataDir() string {
	base, err := os.UserConfigDir()
	if err != nil {
		base = "."
	}
	return filepath.Join(base, "Hermes")
}
