package main

import (
	"bytes"
	"crypto/rand"
	"encoding/binary"
	"encoding/json"
	"fmt"
	"net"
	"strings"
	"testing"
	"time"

	"github.com/pion/ice/v4"
	"github.com/pion/webrtc/v4"
)

// harness drives the sidecar through link.handle, exactly as the stdin loop does, and collects emitted frames.
type harness struct {
	l      *link
	frames chan frame
}

func newHarness(t *testing.T, imp *impairment) *harness {
	api, err := newAPI(true, imp)
	if err != nil {
		t.Fatal(err)
	}
	h := &harness{frames: make(chan frame, 4096)}
	h.l = &link{api: api, emit: func(k, c byte, p []byte) { h.frames <- frame{k, c, bytes.Clone(p)} }}
	t.Cleanup(h.l.closePeer)
	return h
}

// wait returns the first frame matching ok, discarding others.
func (h *harness) wait(t *testing.T, what string, ok func(frame) bool) frame {
	t.Helper()
	deadline := time.After(30 * time.Second)
	for {
		select {
		case f := <-h.frames:
			if ok(f) {
				return f
			}
		case <-deadline:
			t.Fatalf("timeout waiting for %s", what)
		}
	}
}

func isState(s string) func(frame) bool {
	return func(f frame) bool {
		var m stateMsg
		return f.kind == kindState && json.Unmarshal(f.payload, &m) == nil && m.State == s
	}
}

func isKind(k byte) func(frame) bool { return func(f frame) bool { return f.kind == k } }

// browser plays the web client: a regular (non-lite) pion peer that creates the 4 negotiated channels and the offer.
type browser struct {
	pc   *webrtc.PeerConnection
	dcs  [4]*webrtc.DataChannel
	recv [4]chan webrtc.DataChannelMessage
	open chan struct{}
}

func newBrowser(t *testing.T) *browser {
	se := webrtc.SettingEngine{}
	se.SetICEMulticastDNSMode(ice.MulticastDNSModeDisabled)
	se.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4})
	se.SetIncludeLoopbackCandidate(true)
	se.SetIPFilter(func(ip net.IP) bool { return ip.IsLoopback() })
	pc, err := webrtc.NewAPI(webrtc.WithSettingEngine(se)).NewPeerConnection(webrtc.Configuration{})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { pc.Close() })
	b := &browser{pc: pc, open: make(chan struct{})}
	for i, name := range []string{"ctl", "move", "video", "audio"} {
		init := &webrtc.DataChannelInit{Negotiated: new(true), ID: new(uint16(i))}
		if i == chMove || i == chAudio {
			init.Ordered, init.MaxRetransmits = new(false), new(uint16(0))
		} else if i == chVideo {
			life := uint16(videoMaxLifetimeMs)
			init.Ordered, init.MaxPacketLifeTime = new(false), &life
		}
		dc, err := pc.CreateDataChannel(name, init)
		if err != nil {
			t.Fatal(err)
		}
		b.dcs[i] = dc
		b.recv[i] = make(chan webrtc.DataChannelMessage, 4096)
		r := b.recv[i]
		dc.OnMessage(func(m webrtc.DataChannelMessage) { r <- m })
	}
	b.dcs[chCtl].OnOpen(func() { close(b.open) })
	return b
}

func (b *browser) offer(t *testing.T) []byte {
	o, err := b.pc.CreateOffer(nil)
	if err != nil {
		t.Fatal(err)
	}
	done := webrtc.GatheringCompletePromise(b.pc)
	if err := b.pc.SetLocalDescription(o); err != nil {
		t.Fatal(err)
	}
	<-done
	return []byte(b.pc.LocalDescription().SDP)
}

// connect runs OFFER -> ANSWER -> STATE connected and returns the connected STATE.
func connect(t *testing.T, h *harness, b *browser) stateMsg {
	t.Helper()
	h.l.handle(frame{kindOffer, 0, b.offer(t)})
	return finish(t, h, b)
}

func finish(t *testing.T, h *harness, b *browser) stateMsg {
	t.Helper()
	ans := h.wait(t, "answer", func(f frame) bool {
		if f.kind == kindError {
			t.Fatalf("offer rejected: %s", f.payload)
		}
		return f.kind == kindAnswer
	})
	if !strings.Contains(string(ans.payload), "a=ice-lite") || !strings.Contains(string(ans.payload), "a=setup:passive") {
		t.Fatal("answer is not ICE-lite / DTLS server")
	}
	if err := b.pc.SetRemoteDescription(webrtc.SessionDescription{Type: webrtc.SDPTypeAnswer, SDP: string(ans.payload)}); err != nil {
		t.Fatal(err)
	}
	st := h.wait(t, "connected", isState("connected"))
	select {
	case <-b.open:
	case <-time.After(10 * time.Second):
		t.Fatal("browser ctl not open")
	}
	var m stateMsg
	json.Unmarshal(st.payload, &m)
	return m
}

func recvMsg(t *testing.T, c chan webrtc.DataChannelMessage) webrtc.DataChannelMessage {
	t.Helper()
	select {
	case m := <-c:
		return m
	case <-time.After(10 * time.Second):
		t.Fatal("timeout waiting for browser message")
	}
	return webrtc.DataChannelMessage{}
}

func TestEndToEnd(t *testing.T) {
	h, b := newHarness(t, nil), newBrowser(t)
	start := time.Now()
	st := connect(t, h, b)
	t.Logf("connected in %v, state %+v", time.Since(start), st)
	if st.Local != "udp4" {
		t.Fatalf("local = %q", st.Local)
	}

	// ctl, both directions, text and binary.
	h.l.handle(frame{kindText, chCtl, []byte(`{"t":"pong"}`)})
	if m := recvMsg(t, b.recv[chCtl]); !m.IsString || string(m.Data) != `{"t":"pong"}` {
		t.Fatalf("ctl to browser: %q", m.Data)
	}
	h.l.handle(frame{kindBin, chCtl, []byte{2, 1, 2}})
	if m := recvMsg(t, b.recv[chCtl]); m.IsString || !bytes.Equal(m.Data, []byte{2, 1, 2}) {
		t.Fatal("ctl binary to browser")
	}
	b.dcs[chCtl].SendText(`{"t":"ping"}`)
	if f := h.wait(t, "ctl text", isKind(kindText)); f.ch != chCtl || string(f.payload) != `{"t":"ping"}` {
		t.Fatalf("ctl from browser: %+v", f)
	}

	// 300 KiB video message: v2 frame-indexed unordered chunks of at most 64 KiB, reassembled byte-exact.
	video := make([]byte, 300<<10)
	rand.Read(video)
	h.l.handle(frame{kindBin, chVideo, video})
	var parts [][]byte
	var gotFrameID uint16
	totalExpected := 0
	chunks := 0
	for {
		m := recvMsg(t, b.recv[chVideo])
		chunks++
		if len(m.Data) > maxChunk || len(m.Data) < videoChunkHeaderLen {
			t.Fatalf("chunk size %d", len(m.Data))
		}
		flags := m.Data[0]
		if flags&0x80 == 0 {
			t.Fatalf("missing v2 header flag: %#x", flags)
		}
		fid := binary.LittleEndian.Uint16(m.Data[1:3])
		idx := int(binary.LittleEndian.Uint16(m.Data[3:5]))
		tot := int(binary.LittleEndian.Uint16(m.Data[5:7]))
		if parts == nil {
			gotFrameID = fid
			totalExpected = tot
			parts = make([][]byte, tot)
		}
		if fid != gotFrameID || tot != totalExpected || idx >= tot {
			t.Fatalf("bad chunk header: fid=%d idx=%d tot=%d", fid, idx, tot)
		}
		parts[idx] = bytes.Clone(m.Data[videoChunkHeaderLen:])
		complete := true
		for _, part := range parts {
			if part == nil {
				complete = false
				break
			}
		}
		if complete {
			break
		}
	}
	var got []byte
	for _, part := range parts {
		got = append(got, part...)
	}
	if !bytes.Equal(got, video) || chunks != 5 {
		t.Fatalf("video reassembly: %d bytes in %d chunks", len(got), chunks)
	}

	// move and audio (unordered, no retransmits) deliver on loopback.
	for i := range 10 {
		h.l.handle(frame{kindText, chMove, fmt.Appendf(nil, `{"t":"probe","n":%d}`, i)})
		h.l.handle(frame{kindBin, chAudio, []byte{6, byte(i)}})
	}
	for range 10 {
		recvMsg(t, b.recv[chMove])
		recvMsg(t, b.recv[chAudio])
	}
	// Inbound audio is ignored; inbound move is forwarded.
	b.dcs[chAudio].Send([]byte{6, 0})
	b.dcs[chMove].SendText(`{"t":"m","x":1,"y":2,"n":1}`)
	if f := h.wait(t, "move text", isKind(kindText)); f.ch != chMove {
		t.Fatalf("got frame on chan %d", f.ch)
	}
	time.Sleep(200 * time.Millisecond)
	for len(h.frames) > 0 {
		if f := <-h.frames; f.kind != kindState {
			t.Fatalf("unexpected frame kind %d chan %d", f.kind, f.ch)
		}
	}

	// Periodic STATE while connected; rtt comes from SCTP since the ICE-lite pair has none.
	var m stateMsg
	json.Unmarshal(h.wait(t, "periodic state", isState("connected")).payload, &m)
	t.Logf("periodic state %+v", m)
	if m.Sent == 0 || m.Recv == 0 || m.RTT <= 0 {
		t.Fatalf("stats missing: %+v", m)
	}
}

func TestInBandChannelClosesPeer(t *testing.T) {
	h, b := newHarness(t, nil), newBrowser(t)
	connect(t, h, b)
	if _, err := b.pc.CreateDataChannel("evil", nil); err != nil {
		t.Fatal(err)
	}
	h.wait(t, "error", isKind(kindError))
	h.wait(t, "closed", isState("closed"))
}

func TestNewOfferReplacesPeer(t *testing.T) {
	h := newHarness(t, nil)
	b1, b2 := newBrowser(t), newBrowser(t)
	connect(t, h, b1)
	old := h.l.cur
	h.l.handle(frame{kindOffer, 0, b2.offer(t)})
	h.wait(t, "closed of old peer", isState("closed"))
	finish(t, h, b2)
	if h.l.cur == old {
		t.Fatal("peer not replaced")
	}
	old.mu.Lock()
	closed := old.closed
	old.mu.Unlock()
	if !closed {
		t.Fatal("old peer still open")
	}
	h.l.handle(frame{kindText, chCtl, []byte("x")})
	if m := recvMsg(t, b2.recv[chCtl]); string(m.Data) != "x" {
		t.Fatal("new peer ctl")
	}
}

func TestDeltasAreDroppedUntilTheNextKeyframe(t *testing.T) {
	p := &peer{}
	for i, c := range []struct {
		key       bool
		buffered  uint64
		drop, ask bool
	}{
		{false, 0, false, false},
		{false, videoDropAbove + 1, true, true},
		{false, 0, true, false}, // the queue drained, but the browser misses a frame
		{true, videoDropAbove + 1, false, false},
		{false, 0, false, false},
	} {
		if drop, ask := p.dropVideo(c.key, c.buffered); drop != c.drop || ask != c.ask {
			t.Fatalf("step %d: drop %v ask %v", i, drop, ask)
		}
	}
}

// A page that changes all at once is one frame of 500 KB and more. On a mobile path it leaves over two or three round trips, with the next
// frames behind it: asking for a keyframe then (as large again) took the bitrate to its floor in half a second.
func TestABigFrameOnALongPathIsNotABacklog(t *testing.T) {
	h, b := newHarness(t, &impairment{delay: 110 * time.Millisecond}), newBrowser(t)
	connect(t, h, b)
	h.l.handle(frame{kindBin, chVideo, append([]byte{1, 1}, make([]byte, 560<<10)...)})
	for range 3 { // what the PC sends before it waits for an answer
		time.Sleep(33 * time.Millisecond)
		h.l.handle(frame{kindBin, chVideo, append([]byte{1, 0}, make([]byte, 20<<10)...)})
	}
	for {
		select {
		case f := <-h.frames:
			if f.kind == kindKey {
				t.Fatal("asked for a keyframe")
			}
		default:
			return
		}
	}
}

func TestImpairLoss(t *testing.T) {
	h, b := newHarness(t, &impairment{loss: 0.2}), newBrowser(t)
	start := time.Now()
	connect(t, h, b)
	t.Logf("connected under 20%% loss in %v", time.Since(start))

	const n = 200
	for i := range n {
		h.l.handle(frame{kindText, chMove, fmt.Appendf(nil, "%d", i)})
		h.l.handle(frame{kindText, chCtl, fmt.Appendf(nil, "%d", i)})
		time.Sleep(2 * time.Millisecond)
	}
	for i := range n {
		if m := recvMsg(t, b.recv[chCtl]); string(m.Data) != fmt.Sprint(i) {
			t.Fatalf("ctl message %d: got %q", i, m.Data)
		}
	}
	time.Sleep(500 * time.Millisecond)
	moved := len(b.recv[chMove])
	t.Logf("move delivered %d/%d, ctl %d/%d", moved, n, n, n)
	if moved == 0 || moved >= n {
		t.Fatalf("move delivered %d/%d, want partial loss", moved, n)
	}
}
