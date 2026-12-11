package main

import (
	"bytes"
	"fmt"
	"math/rand/v2"
	"net"
	"strconv"
	"strings"
	"sync"
	"time"

	"github.com/pion/transport/v5"
	"github.com/pion/transport/v5/stdnet"
)

// impairment is a test-only network degradation: loss applies to both directions,
// delay and jitter (uniform 0..jitter added to delay) to outbound packets only.
type impairment struct {
	loss          float64 // 0..1
	delay, jitter time.Duration
}

func parseImpair(s string) (*impairment, error) {
	if s == "" {
		return nil, nil
	}
	imp := &impairment{}
	for _, kv := range strings.Split(s, ",") {
		k, v, _ := strings.Cut(kv, "=")
		n, err := strconv.ParseFloat(v, 64)
		if err != nil || n < 0 {
			return nil, fmt.Errorf("bad --impair item %q", kv)
		}
		switch k {
		case "loss":
			imp.loss = n / 100
		case "delay":
			imp.delay = time.Duration(n * float64(time.Millisecond))
		case "jitter":
			imp.jitter = time.Duration(n * float64(time.Millisecond))
		default:
			return nil, fmt.Errorf("bad --impair item %q", kv)
		}
	}
	return imp, nil
}

// impairNet hands pion/ice wrapped UDP sockets for its host candidates (ice opens them via Net.ListenUDP).
type impairNet struct {
	*stdnet.Net
	imp *impairment
}

func (n *impairNet) ListenUDP(network string, laddr *net.UDPAddr) (transport.UDPConn, error) {
	c, err := n.Net.ListenUDP(network, laddr)
	if err != nil {
		return nil, err
	}
	return &impairConn{UDPConn: c, imp: n.imp}, nil
}

// impairConn overrides ReadFrom/WriteTo, the only I/O ice uses on a non-*net.UDPConn
// (it skips its AddrPort fast path because this type does not implement it).
// Delayed packets go through one queue and one writer, so jitter never reorders them (as on a real link).
type impairConn struct {
	transport.UDPConn
	imp   *impairment
	mu    sync.Mutex
	last  time.Time // due time of the previous delayed packet
	queue chan delayed
	once  sync.Once
}

type delayed struct {
	p    []byte
	addr net.Addr
	due  time.Time
}

func (c *impairConn) ReadFrom(b []byte) (int, net.Addr, error) {
	for {
		n, addr, err := c.UDPConn.ReadFrom(b)
		if err != nil || rand.Float64() >= c.imp.loss {
			return n, addr, err
		}
	}
}

func (c *impairConn) WriteTo(b []byte, addr net.Addr) (int, error) {
	if rand.Float64() < c.imp.loss {
		return len(b), nil
	}
	d := c.imp.delay
	if c.imp.jitter > 0 {
		d += rand.N(c.imp.jitter)
	}
	if d <= 0 {
		return c.UDPConn.WriteTo(b, addr)
	}
	c.once.Do(func() {
		c.queue = make(chan delayed, 8192)
		go func() { // ends with the process; the sidecar runs one peer per process
			for pk := range c.queue {
				time.Sleep(time.Until(pk.due))
				c.UDPConn.WriteTo(pk.p, pk.addr)
			}
		}()
	})
	c.mu.Lock()
	defer c.mu.Unlock()
	due := time.Now().Add(d)
	if due.Before(c.last) {
		due = c.last
	}
	c.last = due
	select {
	case c.queue <- delayed{bytes.Clone(b), addr, due}:
	default: // queue full: dropped, like a router buffer overflow
	}
	return len(b), nil
}
