<script lang="ts">
  // One web terminal: xterm.js bound to a ConPTY session over /ws/u/term/{id}; reconnects replay recent output.
  import { onMount } from 'svelte'
  import type { Terminal } from '@xterm/xterm'
  import { t } from './i18n'
  import { auth } from './state.svelte'
  import { drag } from './motion'

  let { id, onexit }: { id: number; onexit?: () => void } = $props()
  let host: HTMLDivElement
  let ws: WebSocket | null = null
  let term: Terminal | undefined
  let ctrl = $state(false)
  let closed = false
  let retryTimer: ReturnType<typeof setTimeout> | undefined
  let connectTimer: ReturnType<typeof setTimeout> | undefined
  let retries = 0
  let everOpened = false
  let loadFailed = $state(false)
  let offline = $state(false) // link lost: typing goes nowhere until it is back, so say so

  let told = 0
  const send = (d: string) => {
    if (ws?.readyState !== 1) return
    ws.send(JSON.stringify({ t: 'i', d }))
    // typing goes through the socket alone, and the PC signs out who makes no request for a while: a session was closed on whoever was writing
    if (Date.now() - told > 60_000) { told = Date.now(); fetch('/api/auth/state', { credentials: 'same-origin', cache: 'no-store' }).catch(() => {}) }
  }
  const resize = () => ws?.readyState === 1 && ws.send(JSON.stringify({ t: 'r', c: term!.cols, r: term!.rows }))

  function connect() {
    if (closed || !auth.authenticated) return // a reconnect timer that fires after the terminal was closed or signed out
    clearTimeout(retryTimer)
    clearTimeout(connectTimer)
    if (ws) {
      const old = ws
      old.onopen = old.onmessage = old.onclose = null
      ws = null
      try { old.close() } catch {}
    }
    const proto = location.protocol === 'https:' ? 'wss' : 'ws'
    const s = new WebSocket(`${proto}://${location.host}/ws/u/term/${id}`)
    s.binaryType = 'arraybuffer'
    connectTimer = setTimeout(() => {
      if (ws !== s || s.readyState !== WebSocket.CONNECTING) return
      try { s.close() } catch {}
      s.onclose?.(new CloseEvent('close'))
    }, 6000)
    s.onopen = () => {
      if (ws !== s || closed) { s.close(); return }
      clearTimeout(connectTimer)
      everOpened = true; retries = 0; offline = false; term!.reset(); resize()
    }
    s.onmessage = e => { if (ws === s && !closed) term!.write(new Uint8Array(e.data as ArrayBuffer)) }
    s.onclose = () => {
      if (ws !== s || closed) return
      clearTimeout(connectTimer)
      ws = null
      offline = true
      // Stop retrying if the terminal never opened (e.g. 403/404 for a closed or non-owned terminal) or signed out
      if (!auth.authenticated || (!everOpened && retries >= 3)) { onexit?.(); return }
      if (document.hidden) return
      // it worked before: the network is down, or the terminal is gone. The list tells, and removes it in the second case
      if (retries >= 3) onexit?.()
      const base = Math.min(8000, 500 * 2 ** retries++)
      retryTimer = setTimeout(connect, Math.round(base * (0.8 + Math.random() * 0.4)))
    }
    ws = s
  }

  /** xterm does not follow a finger: back through what it wrote, and the page itself where there is no more of it. */
  function scrolling(tm: Terminal) {
    let last = 0, part = 0, glide = 0, page = false
    const by = (px: number) => {
      if (page) return scrollBy(0, -px)
      part -= px / (tm.element!.clientHeight / tm.rows)
      const lines = Math.trunc(part)
      if (lines) { tm.scrollLines(lines); part -= lines }
    }
    const stop = () => cancelAnimationFrame(glide)
    tm.element!.addEventListener('touchstart', stop, { passive: true })
    const off = drag(tm.element!, {
      axis: 'y', can: dir => { const b = tm.buffer.active; page = b.viewportY === (dir > 0 ? 0 : b.baseY); return true },
      start: () => { last = part = 0 },
      move: d => { by(d - last); last = d },
      end: (_, v) => {
        let was = performance.now()
        const on = (now: number) => { const ms = now - was; was = now; by((v * ms) / 1000); v *= 0.998 ** ms; if (Math.abs(v) > 30) glide = requestAnimationFrame(on) }
        glide = requestAnimationFrame(on)
      },
    })
    return () => { stop(); off() }
  }

  onMount(() => {
    let alive = true, ro: ResizeObserver | undefined, still: (() => void) | undefined
    // xterm is loaded on first use, it is not needed by most pages
    Promise.all([import('@xterm/xterm'), import('@xterm/addon-fit'), import('@xterm/xterm/css/xterm.css')]).then(([{ Terminal }, { FitAddon }]) => {
      if (!alive) return
      const css = getComputedStyle(document.documentElement)
      term = new Terminal({
        fontFamily: css.getPropertyValue('--mono') || 'Consolas, monospace', fontSize: matchMedia('(max-width: 600px)').matches ? 12 : 14,
        cursorBlink: true, scrollback: 5000, allowProposedApi: false,
        theme: { background: '#0c0c0c' },
      })
      const fit = new FitAddon()
      term.loadAddon(fit)
      term.open(host)
      still = scrolling(term)
      fit.fit()
      term.onData(d => {
        // the on-screen Ctrl key turns the next letter into a control character (for phones)
        if (ctrl && d.length === 1 && /[a-z@\[\\\]^_]/i.test(d)) { d = String.fromCharCode(d.toUpperCase().charCodeAt(0) & 0x1f); ctrl = false }
        send(d)
      })
      term.onResize(resize)
      ro = new ResizeObserver(() => { try { fit.fit() } catch {} })
      ro.observe(host)
      connect()
      term.focus()
    }, () => (loadFailed = true)) // chunk not downloaded (connection dropped): say so instead of a blank box
    const wake = (force = false) => {
      if (!alive || closed || !term || document.hidden || !auth.authenticated) return
      retries = 0
      if (!ws || ws.readyState === WebSocket.CLOSED || ws.readyState === WebSocket.CLOSING || (force && ws.readyState === WebSocket.CONNECTING)) connect()
    }
    const onVis = () => wake(false)
    const onNet = () => wake(true)
    document.addEventListener('visibilitychange', onVis)
    window.addEventListener('online', onNet)
    window.addEventListener('pageshow', onNet)
    return () => {
      alive = false; closed = true
      document.removeEventListener('visibilitychange', onVis)
      window.removeEventListener('online', onNet)
      window.removeEventListener('pageshow', onNet)
      clearTimeout(retryTimer); clearTimeout(connectTimer); ro?.disconnect(); still?.(); ws?.close(); term?.dispose()
    }
  })

  const keys: [string, string][] = [['Esc', '\x1b'], ['Tab', '\t'], ['↑', '\x1b[A'], ['↓', '\x1b[B'], ['←', '\x1b[D'], ['→', '\x1b[C'], ['Ctrl+C', '\x03'], ['Ctrl+D', '\x04'], ['/', '/'], ['|', '|'], ['~', '~'], ['-', '-']]
  export function focus() { term?.focus() }
  const keep = (e: PointerEvent) => e.preventDefault() // the focus stays where it is, and the phone's keyboard with it: open or closed
</script>

<div class="term">
  <div class="screen" bind:this={host}>{#if loadFailed}<p class="muted small">{t('Terminal not loaded: check the connection and reload the page.')}</p>{/if}</div>
  {#if offline}<div class="lost small" role="status">{t('Connection lost: reconnecting…')}</div>{/if}
  <div class="keys" role="group" aria-label={t('Special keys')}>
    <button class:on={ctrl} aria-pressed={ctrl} onpointerdown={keep} onclick={() => { ctrl = !ctrl; term?.focus() }}>Ctrl</button>
    {#each keys as [l, s]}<button onpointerdown={keep} onclick={() => send(s)}>{l}</button>{/each}
  </div>
</div>

<style>
  .term { display: grid; grid-template-rows: 1fr auto; height: 100%; min-height: 0; background: #0c0c0c; border-radius: var(--radius-m); overflow: hidden; }
  .screen { min-height: 0; min-width: 0; /* or the terminal keeps it as wide as itself, and shrinks one column per frame */ padding: 6px 0 0 8px; touch-action: none; }
  .keys { display: flex; gap: 4px; padding: 6px; overflow-x: auto; scrollbar-width: none; background: #1c1c1e; }
  .keys button { flex: none; min-height: 44px; padding: 4px 12px; background: rgba(255, 255, 255, 0.1); color: #fff; font: 500 13px var(--mono); }
  .keys button.on { background: var(--accent); }
  .term { position: relative; }
  .lost { position: absolute; top: 8px; right: 8px; padding: 4px 10px; border-radius: 999px; background: rgba(255, 159, 10, 0.9); color: #000; }
  @media (hover: hover) and (pointer: fine) { .keys { display: none; } }
</style>
