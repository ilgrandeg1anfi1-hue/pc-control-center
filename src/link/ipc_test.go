package main

import (
	"bytes"
	"encoding/binary"
	"errors"
	"io"
	"testing"
)

func TestFrameRoundtrip(t *testing.T) {
	var buf bytes.Buffer
	fw := &frameWriter{w: &buf}
	in := []frame{
		{kindOffer, 0, []byte("v=0")},
		{kindBin, chVideo, bytes.Repeat([]byte{7}, 300<<10)},
		{kindText, chCtl, nil},
		{kindBin, chMove, make([]byte, maxFrame-2)},
	}
	for _, f := range in {
		if err := fw.write(f.kind, f.ch, f.payload); err != nil {
			t.Fatal(err)
		}
	}
	for i, want := range in {
		got, err := readFrame(&buf)
		if err != nil {
			t.Fatalf("frame %d: %v", i, err)
		}
		if got.kind != want.kind || got.ch != want.ch || !bytes.Equal(got.payload, want.payload) {
			t.Fatalf("frame %d mismatch", i)
		}
	}
	if _, err := readFrame(&buf); err != io.EOF {
		t.Fatalf("want io.EOF at end, got %v", err)
	}
}

func TestFrameRejects(t *testing.T) {
	if err := (&frameWriter{w: io.Discard}).write(kindBin, 0, make([]byte, maxFrame-1)); err == nil {
		t.Fatal("oversize write accepted")
	}
	for _, n := range []uint32{0, 1, maxFrame + 1} {
		h := binary.LittleEndian.AppendUint32(nil, n)
		if _, err := readFrame(bytes.NewReader(append(h, 3, 0))); err == nil {
			t.Fatalf("len %d accepted", n)
		}
	}
	// Truncated payload is not a clean EOF.
	h := binary.LittleEndian.AppendUint32(nil, 10)
	if _, err := readFrame(bytes.NewReader(append(h, 3, 0, 1))); !errors.Is(err, io.ErrUnexpectedEOF) {
		t.Fatalf("want ErrUnexpectedEOF, got %v", err)
	}
}
