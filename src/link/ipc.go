package main

import (
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"sync"
)

// Frame kinds, see docs/internal/LINK-SPEC.md.
const (
	kindOffer  = 1
	kindAnswer = 2
	kindBin    = 3
	kindState  = 4
	kindClose  = 5
	kindError  = 6
	kindText   = 7
	kindMedia  = 8 // link→helper: one H.264 picture (Annex-B) of the browser's camera; ch 1 = keyframe
	kindKey    = 9 // helper→link: ask the camera for a keyframe

	maxFrame = 4 << 20 // limit on the len field (kind + chan + payload)
)

type frame struct {
	kind, ch byte
	payload  []byte
}

// readFrame returns io.EOF only on a clean end of stream between frames.
func readFrame(r io.Reader) (frame, error) {
	var h [6]byte
	if _, err := io.ReadFull(r, h[:]); err != nil {
		return frame{}, err
	}
	n := binary.LittleEndian.Uint32(h[:4])
	if n < 2 || n > maxFrame {
		return frame{}, fmt.Errorf("bad frame length %d", n)
	}
	f := frame{kind: h[4], ch: h[5], payload: make([]byte, n-2)}
	if _, err := io.ReadFull(r, f.payload); err != nil {
		if err == io.EOF {
			err = io.ErrUnexpectedEOF
		}
		return frame{}, err
	}
	return f, nil
}

// frameWriter serializes frames from any goroutine; each frame is one Write so frames never interleave.
type frameWriter struct {
	mu sync.Mutex
	w  io.Writer
}

func (fw *frameWriter) write(kind, ch byte, p []byte) error {
	if len(p)+2 > maxFrame {
		return errors.New("frame too large")
	}
	b := make([]byte, 6+len(p))
	binary.LittleEndian.PutUint32(b, uint32(len(p)+2))
	b[4], b[5] = kind, ch
	copy(b[6:], p)
	fw.mu.Lock()
	defer fw.mu.Unlock()
	_, err := fw.w.Write(b)
	return err
}
