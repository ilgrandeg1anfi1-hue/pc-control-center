// Spike (throwaway): can a phone browser reach a Pion ICE-lite peer on the PC's Tailscale address?
// Serves one test page on the tailnet address only, guarded by a random key printed at start; echoes a DataChannel.
// Usage: go run . [-listen 100.x.y.z:47199] [-loopback]
package main

import (
	"crypto/rand"
	"encoding/hex"
	"flag"
	"fmt"
	"io"
	"log"
	"net"
	"net/http"
	"os"
	"time"

	"github.com/pion/ice/v4"
	"github.com/pion/webrtc/v4"
)

var tailnet = []*net.IPNet{mustCIDR("100.64.0.0/10"), mustCIDR("fd7a:115c:a1e0::/48")}

func mustCIDR(s string) *net.IPNet { _, n, err := net.ParseCIDR(s); if err != nil { panic(err) }; return n }

func inTailnet(ip net.IP) bool {
	for _, n := range tailnet {
		if n.Contains(ip) {
			return true
		}
	}
	return false
}

func main() {
	listen := flag.String("listen", "", "address for the test page (default: this PC's first tailnet IPv4, port 47199)")
	loopback := flag.Bool("loopback", false, "also offer 127.0.0.1 (local browser test)")
	life := flag.Duration("for", 2*time.Hour, "exit after this long")
	flag.Parse()
	time.AfterFunc(*life, func() { os.Exit(0) })

	if *listen == "" {
		addrs, _ := net.InterfaceAddrs()
		for _, a := range addrs {
			if ipn, ok := a.(*net.IPNet); ok && ipn.IP.To4() != nil && inTailnet(ipn.IP) {
				*listen = ipn.IP.String() + ":47199"
			}
		}
		if *listen == "" {
			log.Fatal("no tailnet address found")
		}
	}
	b := make([]byte, 12)
	rand.Read(b)
	key := hex.EncodeToString(b)

	se := webrtc.SettingEngine{}
	se.SetLite(true)
	se.SetICEMulticastDNSMode(ice.MulticastDNSModeDisabled)
	se.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4, webrtc.NetworkTypeUDP6})
	se.SetIncludeLoopbackCandidate(*loopback)
	se.SetIPFilter(func(ip net.IP) bool { return inTailnet(ip) || (*loopback && ip.IsLoopback()) })
	if err := se.SetAnsweringDTLSRole(webrtc.DTLSRoleServer); err != nil {
		log.Fatal(err)
	}
	api := webrtc.NewAPI(webrtc.WithSettingEngine(se))

	http.HandleFunc("/", func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Query().Get("k") != key {
			http.Error(w, "no", http.StatusForbidden)
			return
		}
		w.Header().Set("Content-Type", "text/html; charset=utf-8")
		io.WriteString(w, page)
	})
	http.HandleFunc("/offer", func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Query().Get("k") != key || r.Method != http.MethodPost {
			http.Error(w, "no", http.StatusForbidden)
			return
		}
		sdp, _ := io.ReadAll(io.LimitReader(r.Body, 64<<10))
		pc, err := api.NewPeerConnection(webrtc.Configuration{})
		if err != nil {
			http.Error(w, err.Error(), 500)
			return
		}
		id := uint16(0)
		neg := true
		dc, _ := pc.CreateDataChannel("echo", &webrtc.DataChannelInit{Negotiated: &neg, ID: &id})
		dc.OnMessage(func(m webrtc.DataChannelMessage) { dc.SendText(string(m.Data)) })
		pc.OnICEConnectionStateChange(func(s webrtc.ICEConnectionState) {
			log.Printf("ice %s", s)
			if s == webrtc.ICEConnectionStateConnected {
				if p, err := pc.SCTP().Transport().ICETransport().GetSelectedCandidatePair(); err == nil && p != nil {
					log.Printf("pair local %s:%d remote %s:%d (%s)", p.Local.Address, p.Local.Port, p.Remote.Address, p.Remote.Port, p.Remote.Typ)
				}
			}
			if s == webrtc.ICEConnectionStateFailed || s == webrtc.ICEConnectionStateClosed {
				pc.Close()
			}
		})
		if err := pc.SetRemoteDescription(webrtc.SessionDescription{Type: webrtc.SDPTypeOffer, SDP: string(sdp)}); err != nil {
			http.Error(w, err.Error(), 400)
			pc.Close()
			return
		}
		ans, _ := pc.CreateAnswer(nil)
		done := webrtc.GatheringCompletePromise(pc)
		pc.SetLocalDescription(ans)
		<-done
		go func() { time.Sleep(10 * time.Minute); pc.Close() }()
		io.WriteString(w, pc.LocalDescription().SDP)
	})
	fmt.Printf("open on the phone: http://%s/?k=%s\n", *listen, key)
	log.Fatal(http.ListenAndServe(*listen, nil))
}

const page = `<!doctype html><meta name=viewport content="width=device-width"><title>PCC RTC spike</title>
<body style="font:16px system-ui;padding:16px"><h3>Prova WebRTC</h3><pre id=o>...</pre><button onclick="run()">Riprova</button>
<script>
const o = document.getElementById('o'), log = s => o.textContent += s + '\n'
async function run() {
  o.textContent = ''
  const t0 = performance.now()
  const pc = new RTCPeerConnection({ iceServers: [] })
  const dc = pc.createDataChannel('echo', { negotiated: true, id: 0 })
  pc.oniceconnectionstatechange = () => log('ice: ' + pc.iceConnectionState + ' @' + Math.round(performance.now() - t0) + ' ms')
  await pc.setLocalDescription(await pc.createOffer())
  const r = await fetch('/offer' + location.search, { method: 'POST', body: pc.localDescription.sdp })
  if (!r.ok) { log('offer: ' + r.status + ' ' + await r.text()); return }
  await pc.setRemoteDescription({ type: 'answer', sdp: await r.text() })
  const fail = setTimeout(() => log('NON connesso dopo 10 s'), 10000)
  dc.onopen = async () => {
    clearTimeout(fail)
    log('canale aperto dopo ' + Math.round(performance.now() - t0) + ' ms')
    const rtts = []
    dc.onmessage = e => rtts.push(performance.now() - +e.data)
    for (let i = 0; i < 50; i++) { dc.send(String(performance.now())); await new Promise(r => setTimeout(r, 100)) }
    await new Promise(r => setTimeout(r, 1000))
    rtts.sort((a, b) => a - b)
    const q = p => rtts.length ? Math.round(rtts[Math.min(rtts.length - 1, Math.floor(p * rtts.length))]) : '-'
    log('echo ' + rtts.length + '/50, RTT p50 ' + q(0.5) + ' ms, p95 ' + q(0.95) + ' ms')
    const st = await pc.getStats()
    st.forEach(s => { if (s.type === 'candidate-pair' && s.nominated) { const l = st.get(s.localCandidateId), rm = st.get(s.remoteCandidateId); log('coppia: ' + (l && (l.candidateType + ' ' + (l.address || '') + ' ' + l.networkType)) + ' -> ' + (rm && rm.address) + ', RTT ICE ' + Math.round((s.currentRoundTripTime || 0) * 1000) + ' ms') } })
  }
}
run()
</script>`
