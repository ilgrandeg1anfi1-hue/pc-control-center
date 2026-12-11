// pcc-link: WebRTC DataChannel sidecar for the PC Control Center helper.
// Speaks the framed stdin/stdout protocol of docs/internal/LINK-SPEC.md; stderr carries logs only.
package main

import (
	"bufio"
	"flag"
	"io"
	"log"
	"os"
)

func main() {
	allowLoopback := flag.Bool("allow-loopback", false, "also use loopback addresses (tests only)")
	impairSpec := flag.String("impair", "", "test only: loss=<pct>,delay=<ms>,jitter=<ms>")
	flag.Parse()
	log.SetPrefix("pcc-link: ")
	log.SetFlags(log.Ltime | log.Lmicroseconds)

	imp, err := parseImpair(*impairSpec)
	if err != nil {
		log.Fatal(err)
	}
	api, err := newAPI(*allowLoopback, imp)
	if err != nil {
		log.Fatal(err)
	}
	fw := &frameWriter{w: os.Stdout}
	// Anything a library prints to stdout would corrupt the frame stream.
	os.Stdout = os.Stderr
	l := &link{api: api, emit: func(kind, ch byte, p []byte) { fw.write(kind, ch, p) }}

	r := bufio.NewReaderSize(os.Stdin, 64<<10)
	for {
		f, err := readFrame(r)
		if err != nil {
			l.closePeer()
			if err == io.EOF {
				return
			}
			log.Fatalf("stdin: %v", err)
		}
		l.handle(f)
	}
}
