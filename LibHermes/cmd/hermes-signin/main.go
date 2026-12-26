// Command hermes-signin is the native messaging host of the Hermes Sign In browser
// extension (Windows/SignInExtension), for Chrome and Edge on Windows. It is the
// counterpart of SafariSignInExtension/SafariWebExtensionHandler.swift.
//
// The browser starts it for the extension only (the host manifest's allowed_origins:
// the unpacked ID and each store's, see browsersignin.ExtensionIDs)
// and passes the extension's origin as the first argument, which is checked again.
// Messages are a 32-bit little-endian length and then JSON, both ways:
//
//	{"operation":"authorize","request":ID}           → {"allowed":bool}
//	{"operation":"complete","request":ID,"cookies":{…}} → {"allowed":bool}
//
// Cookies are only written to the handoff folder (see package browsersignin),
// never logged or sent anywhere.
package main

import (
	"encoding/binary"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"time"

	"hermes/libhermes/browsersignin"
)

// The browser allows up to 64 MiB; a sign-in message is a few kilobytes.
const maxMessage = 1 << 20

type message struct {
	Operation string            `json:"operation"`
	Request   string            `json:"request"`
	Cookies   map[string]string `json:"cookies"`
}

type reply struct {
	Allowed bool `json:"allowed"`
}

func main() {
	if len(os.Args) < 2 || !allowedOrigin(os.Args[1]) {
		fmt.Fprintln(os.Stderr, "hermes-signin: started by an unknown caller")
		os.Exit(1)
	}
	dir, err := browsersignin.DefaultDir()
	if err != nil {
		fmt.Fprintln(os.Stderr, "hermes-signin:", err)
		os.Exit(1)
	}
	if err = serve(os.Stdin, os.Stdout, dir); err != nil {
		fmt.Fprintln(os.Stderr, "hermes-signin:", err)
		os.Exit(1)
	}
}

func allowedOrigin(origin string) bool {
	for _, id := range browsersignin.ExtensionIDs() {
		if origin == "chrome-extension://"+id+"/" {
			return true
		}
	}
	return false
}

// serve answers messages until the browser closes the connection.
func serve(in io.Reader, out io.Writer, dir string) error {
	for {
		var msg message
		err := read(in, &msg)
		if errors.Is(err, io.EOF) {
			return nil
		}
		if err != nil {
			return err
		}
		if err = write(out, handle(msg, dir, time.Now())); err != nil {
			return err
		}
	}
}

func handle(msg message, dir string, now time.Time) reply {
	switch msg.Operation {
	case "authorize":
		pending := browsersignin.Pending(dir, now)
		return reply{Allowed: pending != nil && msg.Request != "" && pending.ID == msg.Request}
	case "complete":
		ok, err := browsersignin.Complete(dir, msg.Request, msg.Cookies, now)
		return reply{Allowed: ok && err == nil}
	default:
		return reply{}
	}
}

func read(in io.Reader, value any) error {
	var size uint32
	if err := binary.Read(in, binary.LittleEndian, &size); err != nil {
		if errors.Is(err, io.ErrUnexpectedEOF) {
			return io.EOF
		}
		return err
	}
	if size > maxMessage {
		return errors.New("message too large")
	}
	data := make([]byte, size)
	if _, err := io.ReadFull(in, data); err != nil {
		return err
	}
	return json.Unmarshal(data, value)
}

func write(out io.Writer, value any) error {
	data, err := json.Marshal(value)
	if err != nil {
		return err
	}
	if err = binary.Write(out, binary.LittleEndian, uint32(len(data))); err != nil {
		return err
	}
	_, err = out.Write(data)
	return err
}
