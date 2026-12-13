package main

import (
	"fmt"
	"time"

	"github.com/pion/rtcp"
	"github.com/pion/rtp"
	"github.com/pion/rtp/codecs"
	"github.com/pion/webrtc/v4"
)

const (
	reorderWait = 250 * time.Millisecond // a missing packet can still come back (NACK) within this time
	maxReorder  = 1024                   // packets kept while waiting for it
	maxPicture  = 2 << 20
	keyframeGap = 500 * time.Millisecond
)

// cameraCodecs offers H.264 only: every browser's camera encodes it, in hardware on phones, and Windows decodes it by itself.
func cameraCodecs(m *webrtc.MediaEngine) error {
	fb := []webrtc.RTCPFeedback{{Type: "nack"}, {Type: "nack", Parameter: "pli"}, {Type: "ccm", Parameter: "fir"}}
	pt := webrtc.PayloadType(102)
	for _, profile := range []string{"42e01f", "42001f", "4d001f", "640c1f", "64001f"} { // the browser's own order decides
		if err := m.RegisterCodec(webrtc.RTPCodecParameters{RTPCodecCapability: webrtc.RTPCodecCapability{
			MimeType: webrtc.MimeTypeH264, ClockRate: 90000, RTCPFeedback: fb,
			SDPFmtpLine: "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=" + profile}, PayloadType: pt}, webrtc.RTPCodecTypeVideo); err != nil {
			return err
		}
		if err := m.RegisterCodec(webrtc.RTPCodecParameters{RTPCodecCapability: webrtc.RTPCodecCapability{
			MimeType: webrtc.MimeTypeRTX, ClockRate: 90000, SDPFmtpLine: fmt.Sprint("apt=", pt)}, PayloadType: pt + 1}, webrtc.RTPCodecTypeVideo); err != nil {
			return err
		}
		pt += 2
	}
	return nil
}

// camera turns the track's packets into pictures until the track ends.
func (p *peer) camera(t *webrtc.TrackRemote) {
	if t.Codec().MimeType != webrtc.MimeTypeH264 {
		return
	}
	p.mu.Lock()
	p.video = t
	p.mu.Unlock()
	a := assembler{picture: func(b []byte, key bool) {
		ch := byte(0)
		if key {
			ch = 1
		}
		p.out(kindMedia, ch, b)
	}, lost: p.askKeyframe}
	p.askKeyframe()
	for {
		pkt, _, err := t.ReadRTP()
		if err != nil {
			return
		}
		a.push(pkt, time.Now())
	}
}

func (p *peer) askKeyframe() {
	p.mu.Lock()
	t := p.video
	ok := t != nil && !p.closed && time.Since(p.asked) > keyframeGap
	if ok {
		p.asked = time.Now()
	}
	p.mu.Unlock()
	if ok {
		p.pc.WriteRTCP([]rtcp.Packet{&rtcp.PictureLossIndication{MediaSSRC: uint32(t.SSRC())}})
	}
}

// assembler puts packets back in order and joins them into pictures. When a packet is really lost it stops until the next keyframe:
// pictures after a lost one would be shown broken.
type assembler struct {
	picture func(b []byte, key bool)
	lost    func()

	wait    map[uint16]*rtp.Packet // ahead of next
	next    uint16
	started bool
	since   time.Time // waiting for next since then
	waitKey bool

	h264     codecs.H264Packet
	fuaBytes int
	buf      []byte
	ts      uint32
	key     bool
	broken  bool // the picture being joined misses a packet
	retried time.Time
}

func (a *assembler) push(pkt *rtp.Packet, now time.Time) {
	if !a.started {
		a.started, a.waitKey, a.next, a.wait = true, true, pkt.SequenceNumber, map[uint16]*rtp.Packet{}
	}
	if int16(pkt.SequenceNumber-a.next) < 0 {
		return // already joined, or given up
	}
	a.wait[pkt.SequenceNumber] = pkt
	for {
		if q, ok := a.wait[a.next]; ok {
			delete(a.wait, a.next)
			a.next++
			a.since = time.Time{}
			a.join(q, now)
			continue
		}
		if len(a.wait) == 0 {
			return
		}
		if a.since.IsZero() {
			a.since = now
		}
		if now.Sub(a.since) < reorderWait && len(a.wait) < maxReorder {
			return
		}
		// lost: go on from the oldest packet there is
		first := a.next
		best := uint16(0xffff)
		for s := range a.wait {
			if d := s - first; d < best {
				best = d
			}
		}
		a.next = first + best
		a.since = time.Time{}
		a.h264 = codecs.H264Packet{}
		a.fuaBytes = 0
		// the picture after the gap may miss its first packets: it goes too
		a.ts, a.buf, a.key, a.broken, a.waitKey = a.wait[a.next].Timestamp, nil, false, true, true
		a.lost()
	}
}

func (a *assembler) join(pkt *rtp.Packet, now time.Time) {
	if pkt.Timestamp != a.ts { // a new picture
		a.h264 = codecs.H264Packet{}
		a.fuaBytes = 0
		a.buf, a.key, a.broken, a.ts = nil, false, false, pkt.Timestamp
	}
	if a.broken {
		return
	}
	if len(pkt.Payload) == 0 { // padding, sent to probe the bandwidth
		return
	}
	// Bound incomplete FU-A fragments held inside pion's H264Packet.fuaBuffer before Unmarshal appends without limit.
	if pkt.Payload[0]&0x1f == 28 {
		a.fuaBytes += len(pkt.Payload)
		if len(a.buf)+a.fuaBytes > maxPicture {
			a.h264 = codecs.H264Packet{}
			a.fuaBytes = 0
			a.buf, a.broken, a.waitKey = nil, true, true
			a.lost()
			return
		}
	}
	b, err := a.h264.Unmarshal(pkt.Payload)
	if len(b) > 0 {
		a.fuaBytes = 0
	}
	if err != nil || len(a.buf)+len(b) > maxPicture {
		a.h264 = codecs.H264Packet{}
		a.fuaBytes = 0
		a.buf, a.broken, a.waitKey = nil, true, true
		a.lost()
		return
	}
	a.key = a.key || hasIDR(b)
	a.buf = append(a.buf, b...)
	if !pkt.Marker || len(a.buf) == 0 {
		return
	}
	buf, key := a.buf, a.key
	a.buf, a.key = nil, false
	if key {
		a.waitKey = false
	}
	if a.waitKey {
		if now.Sub(a.retried) > keyframeGap { // the request, or the keyframe, may have been lost too
			a.retried = now
			a.lost()
		}
		return
	}
	a.picture(buf, key)
}

// hasIDR looks for a keyframe slice (NAL type 5) in Annex-B data.
func hasIDR(b []byte) bool {
	for i := 0; i+3 < len(b); i++ {
		if b[i] == 0 && b[i+1] == 0 && b[i+2] == 1 && b[i+3]&0x1f == 5 {
			return true
		}
	}
	return false
}
