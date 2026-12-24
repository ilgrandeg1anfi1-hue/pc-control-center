package main

import (
	"encoding/binary"
	"encoding/json"
	"errors"
	"log"
	"math"
	"net"
	"strings"
	"sync"
	"time"

	"github.com/pion/ice/v4"
	"github.com/pion/interceptor"
	"github.com/pion/interceptor/pkg/nack"
	"github.com/pion/transport/v5/stdnet"
	"github.com/pion/webrtc/v4"
)

const (
	chCtl, chMove, chVideo, chAudio = 0, 1, 2, 3

	maxInbound          = 64 << 10  // largest message accepted from the browser on ctl/move
	maxChunk            = 64 << 10  // largest video message sent, leading header included
	videoChunkHeaderLen = 7         // [flags: 0x80|last][frameID: u16][chunkIdx: u16][totalChunks: u16]
	videoMaxLifetimeMs  = 250       // no effect with pion 1.12, which starts the count again at every attempt. If an update changes that, raise it: the page waits longer
	dropAbove           = 256 << 10 // move/audio messages are dropped above this bufferedAmount
	videoDropAbove      = 4 << 20   // video deltas are dropped above this bufferedAmount: a stuck link, not one page that changed (500 KB and more)
)

var tailnet = []*net.IPNet{mustCIDR("100.64.0.0/10"), mustCIDR("fd7a:115c:a1e0::/48")}

func mustCIDR(s string) *net.IPNet {
	_, n, err := net.ParseCIDR(s)
	if err != nil {
		panic(err)
	}
	return n
}

func inTailnet(ip net.IP) bool {
	for _, n := range tailnet {
		if n.Contains(ip) {
			return true
		}
	}
	return false
}

var (
	minCwnd uint32 = 128 << 10
	rtoMax         = time.Second
)

func newAPI(allowLoopback bool, imp *impairment) (*webrtc.API, error) {
	se := webrtc.SettingEngine{}
	se.SetLite(true)
	se.SetICEMulticastDNSMode(ice.MulticastDNSModeDisabled)
	se.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4, webrtc.NetworkTypeUDP6})
	se.SetIncludeLoopbackCandidate(allowLoopback)
	se.SetIPFilter(func(ip net.IP) bool { return inTailnet(ip) || allowLoopback && ip.IsLoopback() })
	se.SetICETimeouts(3*time.Second, 6*time.Second, time.Second)
	// Advertised as a=max-message-size, so browsers refuse larger sends and pion bounds its read buffer.
	se.SetSCTPMaxMessageSize(maxInbound)
	// random loss on a mobile link must not collapse throughput: the app's own rate control (frames in flight, RTT) handles congestion
	se.SetSCTPMinCwnd(minCwnd)
	// Pion's RTO floor is 1 s, so this pins it there with no exponential backoff. Not lower: on a relayed mobile path (RTT ~500 ms) a
	// 400 ms cap fires before the ack and sends everything twice (measured x1.6 traffic); RACK already recovers single losses in about one RTT
	se.SetSCTPRTOMax(rtoMax)
	if err := se.SetAnsweringDTLSRole(webrtc.DTLSRoleServer); err != nil {
		return nil, err
	}
	if imp != nil {
		n, err := stdnet.NewNet()
		if err != nil {
			return nil, err
		}
		se.SetNet(&impairNet{Net: n, imp: imp})
	}
	m := &webrtc.MediaEngine{}
	if err := cameraCodecs(m); err != nil {
		return nil, err
	}
	ir := &interceptor.Registry{}
	// lost packets asked again (NACK), and the arrival times from which the browser adapts bitrate and resolution (TWCC)
	// Pion asks every 100 ms: with one retry only, a packet whose retry is lost too would cost every picture until the next keyframe
	again := webrtc.WithNackGeneratorOptions(nack.GeneratorInterval(40*time.Millisecond), nack.GeneratorMaxNacksPerPacket(6))
	if err := webrtc.RegisterDefaultInterceptorsWithOptions(m, ir, again); err != nil {
		return nil, err
	}
	return webrtc.NewAPI(webrtc.WithSettingEngine(se), webrtc.WithMediaEngine(m), webrtc.WithInterceptorRegistry(ir)), nil
}

// link owns the single current peer. handle is called from one goroutine only (the stdin loop).
type link struct {
	api  *webrtc.API
	emit func(kind, ch byte, p []byte)
	cur  *peer
}

func (l *link) handle(f frame) {
	switch f.kind {
	case kindOffer:
		l.closePeer()
		p, err := newPeer(l.api, l.emit, string(f.payload))
		if err != nil {
			log.Printf("offer: %v", err)
			l.emit(kindError, 0, []byte(err.Error()))
			return
		}
		l.cur = p
	case kindClose:
		l.closePeer()
	case kindKey:
		if l.cur != nil {
			l.cur.askKeyframe()
		}
	case kindText, kindBin:
		if l.cur != nil {
			l.cur.send(f)
		}
	default:
		log.Printf("ignored frame kind %d", f.kind)
	}
}

func (l *link) closePeer() {
	if l.cur != nil {
		l.cur.close()
		l.cur = nil
	}
}

type peer struct {
	pc   *webrtc.PeerConnection
	dcs  []*webrtc.DataChannel // none when the browser only sends its camera
	emit func(kind, ch byte, p []byte)
	done chan struct{}

	mu            sync.Mutex // guards the fields below and orders emits against close
	closed        bool
	opened        int
	state         string
	video         *webrtc.TrackRemote // the browser's camera
	asked         time.Time           // last keyframe request
	videoFrameID  uint16              // monotonic frame counter for unordered chVideo reassembly
	videoDropped  uint64              // delta frames skipped due to SCTP backpressure
	needKeyNotify bool
}

func newPeer(api *webrtc.API, emit func(kind, ch byte, p []byte), offer string) (*peer, error) {
	pc, err := api.NewPeerConnection(webrtc.Configuration{})
	if err != nil {
		return nil, err
	}
	p := &peer{pc: pc, emit: emit, done: make(chan struct{})}
	abort := func(err error) (*peer, error) {
		p.mu.Lock()
		already := p.closed
		p.closed = true
		p.mu.Unlock()
		if !already {
			close(p.done)
		}
		pc.Close()
		return nil, err
	}
	pc.OnTrack(func(t *webrtc.TrackRemote, _ *webrtc.RTPReceiver) { p.camera(t) })
	names := []string{"ctl", "move", "video", "audio"}
	if !strings.Contains(offer, "\nm=application") {
		names = nil
	}
	for i, name := range names {
		init := &webrtc.DataChannelInit{Negotiated: new(true), ID: new(uint16(i))}
		if i == chMove || i == chAudio {
			init.Ordered, init.MaxRetransmits = new(false), new(uint16(0))
		} else if i == chVideo {
			// Unordered with bounded lifetime eliminates SCTP Head-of-Line blocking on lossy WAN / Peer Relay links.
			life := uint16(videoMaxLifetimeMs)
			init.Ordered, init.MaxPacketLifeTime = new(false), &life
		}
		dc, err := pc.CreateDataChannel(name, init)
		if err != nil {
			return abort(err)
		}
		p.dcs = append(p.dcs, dc)
		ch := byte(i)
		dc.OnOpen(p.onOpen)
		dc.OnClose(p.close)
		dc.OnMessage(func(m webrtc.DataChannelMessage) { p.onMessage(ch, m) })
	}
	pc.OnDataChannel(func(*webrtc.DataChannel) { p.fail("remote opened an in-band data channel") })
	// pion closes SCTP with an error when the remote uses a stream id without DCEP (unknown channel).
	pc.SCTP().OnClose(func(err error) {
		if err != nil {
			p.fail("sctp: " + err.Error())
		} else {
			p.close()
		}
	})
	pc.OnConnectionStateChange(p.onState)

	if err := pc.SetRemoteDescription(webrtc.SessionDescription{Type: webrtc.SDPTypeOffer, SDP: offer}); err != nil {
		// pion's parse errors quote SDP text, which must not reach the logs.
		return abort(errors.New("invalid offer"))
	}
	ans, err := pc.CreateAnswer(nil)
	if err != nil {
		return abort(err)
	}
	gathered := webrtc.GatheringCompletePromise(pc)
	if err := pc.SetLocalDescription(ans); err != nil {
		return abort(err)
	}
	select {
	case <-gathered:
	case <-time.After(5 * time.Second):
		return abort(errors.New("ICE gathering timed out"))
	}
	sdp := pc.LocalDescription().SDP
	if !strings.Contains(sdp, "a=candidate:") {
		return abort(errors.New("no usable local address (is Tailscale up?)"))
	}
	emit(kindAnswer, 0, []byte(sdp))
	go p.tick()
	return p, nil
}

// out emits a frame unless the peer is closed, so a replaced peer never reports after its successor.
func (p *peer) out(kind, ch byte, b []byte) {
	p.mu.Lock()
	defer p.mu.Unlock()
	if !p.closed {
		p.emit(kind, ch, b)
	}
}

func (p *peer) report(state string) {
	b := p.stateJSON(state)
	p.mu.Lock()
	defer p.mu.Unlock()
	if p.closed {
		return
	}
	if state != p.state {
		log.Printf("state %s", state)
		p.state = state
	}
	p.emit(kindState, 0, b)
}

func (p *peer) fail(msg string) {
	log.Printf("error: %s", msg)
	p.out(kindError, 0, []byte(msg))
	p.close()
}

func (p *peer) close() {
	b := p.stateJSON("closed")
	p.mu.Lock()
	if p.closed {
		p.mu.Unlock()
		return
	}
	p.closed = true
	// reported under the lock, before the slow pc.Close: a "closed" arriving after the next peer's "connected" would take that one down
	p.emit(kindState, 0, b)
	p.mu.Unlock()
	close(p.done)
	log.Printf("state closed")
	p.pc.Close()
}

func (p *peer) onOpen() {
	p.mu.Lock()
	p.opened++
	all := p.opened == len(p.dcs)
	p.mu.Unlock()
	if all {
		p.report("connected")
	}
}

func (p *peer) onState(s webrtc.PeerConnectionState) {
	switch s {
	case webrtc.PeerConnectionStateConnected:
		// Before the channels are open the helper could not send yet; onOpen reports the first connected.
		p.mu.Lock()
		all := p.opened == len(p.dcs)
		p.mu.Unlock()
		if all {
			p.report("connected")
		}
	case webrtc.PeerConnectionStateDisconnected:
		p.report("disconnected")
	case webrtc.PeerConnectionStateFailed:
		p.report("failed")
		p.close()
	case webrtc.PeerConnectionStateClosed:
		p.close()
	}
}

func (p *peer) tick() {
	t := time.NewTicker(time.Second)
	defer t.Stop()
	for {
		select {
		case <-p.done:
			return
		case <-t.C:
			p.mu.Lock()
			connected := p.state == "connected"
			p.mu.Unlock()
			if connected {
				p.report("connected")
			}
		}
	}
}

func (p *peer) onMessage(ch byte, m webrtc.DataChannelMessage) {
	if ch == chVideo || ch == chAudio {
		return
	}
	if len(m.Data) > maxInbound {
		p.fail("inbound message too large")
		return
	}
	kind := byte(kindBin)
	if m.IsString {
		kind = kindText
	}
	p.out(kind, ch, m.Data)
}

func (p *peer) send(f frame) {
	if int(f.ch) >= len(p.dcs) {
		log.Printf("send on unknown channel %d", f.ch)
		return
	}
	dc := p.dcs[f.ch]
	if (f.ch == chMove || f.ch == chAudio) && dc.BufferedAmount() > dropAbove {
		return
	}
	var err error
	switch {
	case f.kind == kindText:
		err = dc.SendText(string(f.payload))
	case f.ch == chVideo:
		isKey := len(f.payload) >= 2 && f.payload[0] == 1 && f.payload[1] == 1
		drop, ask := p.dropVideo(isKey, dc.BufferedAmount())
		if ask {
			// Signal C# that we dropped a delta frame so it emits a clean recovery keyframe
			p.out(kindKey, chVideo, nil)
		}
		if drop {
			return
		}
		p.mu.Lock()
		p.videoFrameID++
		fid := p.videoFrameID
		p.mu.Unlock()
		err = sendChunked(dc, fid, f.payload)
	default:
		err = dc.Send(f.payload)
	}
	// Sends before open or after close are expected during transitions and dropped silently.
	if err != nil && dc.ReadyState() == webrtc.DataChannelStateOpen {
		log.Printf("send on %s: %v", dc.Label(), err)
	}
}

// dropVideo decides whether a frame is skipped and whether to ask for a keyframe. After the first skipped delta every
// following one is useless too: it builds on a picture the browser never got.
func (p *peer) dropVideo(isKey bool, buffered uint64) (drop, ask bool) {
	p.mu.Lock()
	defer p.mu.Unlock()
	if isKey {
		p.needKeyNotify = false
		return false, false
	}
	if !p.needKeyNotify && buffered <= videoDropAbove {
		return false, false
	}
	p.videoDropped++
	ask = !p.needKeyNotify
	p.needKeyNotify = true
	return true, ask
}

// sendChunked splits b into unordered-safe messages:
// [0x80 | last][frameID: u16 LE][chunkIdx: u16 LE][totalChunks: u16 LE][payload]
// so the browser can reassemble frames out-of-order and drop incomplete frames immediately without HoL blocking.
func sendChunked(dc *webrtc.DataChannel, frameID uint16, b []byte) error {
	maxPayload := maxChunk - videoChunkHeaderLen
	total := (len(b) + maxPayload - 1) / maxPayload
	if total == 0 {
		total = 1
	}
	if total > math.MaxUint16 {
		return errors.New("video frame exceeds max chunk count")
	}
	for idx := 0; idx < total; idx++ {
		start := idx * maxPayload
		end := min(start+maxPayload, len(b))
		flags := byte(0x80)
		if idx == total-1 {
			flags |= 0x01
		}
		pkt := make([]byte, videoChunkHeaderLen+(end-start))
		pkt[0] = flags
		binary.LittleEndian.PutUint16(pkt[1:3], frameID)
		binary.LittleEndian.PutUint16(pkt[3:5], uint16(idx))
		binary.LittleEndian.PutUint16(pkt[5:7], uint16(total))
		copy(pkt[videoChunkHeaderLen:], b[start:end])
		if err := dc.Send(pkt); err != nil {
			return err
		}
	}
	return nil
}

type stateMsg struct {
	State        string  `json:"state"`
	RTT          float64 `json:"rtt"`
	Local        string  `json:"local"`
	Sent         uint64  `json:"sent"`
	Recv         uint64  `json:"recv"`
	Buffered     uint64  `json:"buffered"`
	VideoDropped uint64  `json:"videoDropped,omitempty"`
	LocalType    string  `json:"localType,omitempty"`
	RemoteType   string  `json:"remoteType,omitempty"`
}

func (p *peer) stateJSON(state string) []byte {
	m := stateMsg{State: state}
	p.mu.Lock()
	m.VideoDropped = p.videoDropped
	p.mu.Unlock()
	sctp := p.pc.SCTP()
	if sctp != nil && sctp.Transport() != nil && sctp.Transport().ICETransport() != nil {
		it := sctp.Transport().ICETransport() // bundled: the same for the camera
		if pair, _ := it.GetSelectedCandidatePair(); pair != nil {
			m.Local = "udp4"
			if ip := net.ParseIP(pair.Local.Address); ip != nil && ip.To4() == nil {
				m.Local = "udp6"
			}
			m.LocalType = pair.Local.Typ.String()
			m.RemoteType = pair.Remote.Typ.String()
		}
		// Pair stats on a closed ICE agent only produce an error log.
		if state != "closed" {
			if s, ok := it.GetSelectedCandidatePairStats(); ok {
				m.RTT = s.CurrentRoundTripTime
			}
			// An ICE-lite agent never sends checks, so the pair usually has no RTT: fall back to SCTP's smoothed RTT.
			if m.RTT == 0 {
				for _, s := range p.pc.GetStats() {
					if st, ok := s.(webrtc.SCTPTransportStats); ok {
						m.RTT = st.SmoothedRoundTripTime
					}
				}
			}
			m.RTT = math.Round(m.RTT*1e4) / 10 // seconds -> ms, 0.1 ms resolution
		}
		ts := it.Stats()
		m.Sent, m.Recv = ts.BytesSent, ts.BytesReceived
	}
	for _, dc := range p.dcs {
		m.Buffered += dc.BufferedAmount()
	}
	b, _ := json.Marshal(m)
	return b
}
