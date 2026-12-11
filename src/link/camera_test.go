package main

import (
	"bytes"
	"encoding/binary"
	"net"
	"sync/atomic"
	"testing"
	"time"

	"github.com/pion/ice/v4"
	"github.com/pion/rtcp"
	"github.com/pion/rtp"
	"github.com/pion/rtp/codecs"
	"github.com/pion/webrtc/v4"
	"github.com/pion/webrtc/v4/pkg/media"
)

// picture makes an Annex-B picture carrying its number, big enough to need several packets when key.
func picture(n uint32, key bool) []byte {
	nal := func(head byte, size int) []byte {
		b := append([]byte{0, 0, 0, 1, head}, bytes.Repeat([]byte{0xAB}, size)...)
		binary.BigEndian.PutUint32(b[5:], 0x80808080|n&0x7f|n>>7<<8) // never a start code
		return b
	}
	if key {
		return append(append(nal(0x67, 10), nal(0x68, 8)...), nal(0x65, 6000)...)
	}
	return nal(0x41, 2500)
}

type fixedSeq struct{ n *uint16 }

func (s fixedSeq) NextSequenceNumber() uint16 { *s.n++; return *s.n }
func (s fixedSeq) RollOverCount() uint64      { return 0 }

func number(b []byte) uint32 {
	n := binary.BigEndian.Uint32(b[bytes.LastIndex(b, []byte{0, 0, 1})+4:])
	return n&0x7f | n>>8&0x7f<<7
}

func packets(seq *uint16, n uint32, key bool) []*rtp.Packet {
	p := rtp.NewPacketizer(1200, 102, 1, &codecs.H264Payloader{}, fixedSeq{seq}, 90000)
	out := p.Packetize(picture(n, key), 0)
	for _, k := range out {
		k.Timestamp = n * 3000
	}
	return out
}

func TestAssembler(t *testing.T) {
	var got []uint32
	var keys, asked int
	newA := func() *assembler {
		got, keys, asked = nil, 0, 0
		return &assembler{picture: func(b []byte, key bool) {
			got = append(got, number(b))
			if key {
				keys++
			}
		}, lost: func() { asked++ }}
	}
	now := time.Now()
	var seq uint16 = 65530 // the number wraps during the test
	var all []*rtp.Packet
	for n := range uint32(10) {
		all = append(all, packets(&seq, n, n == 0 || n == 7)...)
	}

	a := newA()
	for _, p := range all {
		a.push(p, now)
	}
	if len(got) != 10 || keys != 2 || asked != 0 {
		t.Fatalf("in order: %v keys %d asked %d", got, keys, asked)
	}

	a = newA() // neighbours swapped, and everything twice
	for i := 0; i < len(all); i++ {
		j := i
		if i > 0 && i%2 == 1 && i+1 < len(all) {
			j = i + 1
		} else if i > 1 && i%2 == 0 {
			j = i - 1
		}
		a.push(all[j], now)
		a.push(all[j], now)
	}
	if len(got) != 10 || asked != 0 {
		t.Fatalf("out of order: %v asked %d", got, asked)
	}

	a = newA() // a packet of picture 3 never comes: nothing until the keyframe 7
	for i, p := range all {
		if p.Timestamp == 3*3000 && all[i-1].Timestamp != p.Timestamp {
			continue
		}
		now = now.Add(20 * time.Millisecond)
		a.push(p, now)
	}
	if len(got) != 6 || got[2] != 2 || got[3] != 7 || asked == 0 {
		t.Fatalf("lost: %v asked %d", got, asked)
	}
}

// A browser's camera reaches the helper as pictures, also on a network that loses packets.
func TestCamera(t *testing.T) {
	for name, imp := range map[string]*impairment{"clean": nil, "loss 5%": {loss: 0.05, delay: 20 * time.Millisecond}} {
		t.Run(name, func(t *testing.T) {
			h := newHarness(t, imp)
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
			track, _ := webrtc.NewTrackLocalStaticSample(webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeH264, ClockRate: 90000,
				SDPFmtpLine: "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e01f"}, "v", "cam")
			sender, err := pc.AddTrack(track)
			if err != nil {
				t.Fatal(err)
			}
			var wantKey atomic.Bool
			var plis atomic.Int32
			go func() {
				for {
					ps, _, err := sender.ReadRTCP()
					if err != nil {
						return
					}
					for _, p := range ps {
						if _, ok := p.(*rtcp.PictureLossIndication); ok {
							plis.Add(1)
							wantKey.Store(true)
						}
					}
				}
			}()
			b := &browser{pc: pc}
			h.l.handle(frame{kindOffer, 0, b.offer(t)})
			ans := h.wait(t, "answer", func(f frame) bool {
				if f.kind == kindError {
					t.Fatalf("offer rejected: %s", f.payload)
				}
				return f.kind == kindAnswer
			})
			if err := pc.SetRemoteDescription(webrtc.SessionDescription{Type: webrtc.SDPTypeAnswer, SDP: string(ans.payload)}); err != nil {
				t.Fatal(err)
			}
			h.wait(t, "connected", isState("connected"))

			const n = 240
			go func() {
				for i := range uint32(n) {
					track.WriteSample(media.Sample{Data: picture(i, i == 0 || wantKey.Swap(false)), Duration: 33 * time.Millisecond})
					time.Sleep(33 * time.Millisecond)
				}
			}()
			got, keys, last := 0, 0, int64(-1)
			for deadline := time.After(11 * time.Second); last < n-1; {
				select {
				case f := <-h.frames:
					if f.kind != kindMedia {
						continue
					}
					if got == 0 && f.ch != 1 {
						t.Fatal("the first picture is not a keyframe")
					}
					i := int64(number(f.payload))
					if i <= last || i != last+1 && f.ch != 1 && got > 0 {
						t.Fatalf("picture %d after %d, key %d", i, last, f.ch)
					}
					if !bytes.Equal(f.payload, picture(uint32(i), f.ch == 1)) {
						t.Fatalf("picture %d damaged", i)
					}
					last = i
					got++
					keys += int(f.ch)
				case <-deadline:
					goto done
				}
			}
		done:
			t.Logf("%d of %d pictures, %d keyframes, %d requests", got, n, keys, plis.Load())
			if got < n*85/100 {
				t.Fatalf("only %d pictures of %d", got, n)
			}
			before := plis.Load()
			time.Sleep(keyframeGap)
			h.l.handle(frame{kindKey, 0, nil})
			time.Sleep(300 * time.Millisecond)
			if imp == nil && plis.Load() == before {
				t.Fatal("the helper's keyframe request did not reach the camera")
			}
		})
	}
}
