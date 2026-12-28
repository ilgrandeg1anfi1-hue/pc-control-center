<script lang="ts">
  // The PC's webcam: JPEG frames over /ws/u/webcam. The PC shows a tray notice and logs every opening.
  import { seg } from '../lib/motion'
  import { onMount } from 'svelte'
  import { get, post } from '../lib/api'
  import { attempt } from '../lib/confirm.svelte'
  import { back, navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import { t } from '../lib/i18n'

  let cams = $state<{ id: string; name: string }[]>([])
  let phoneCam = $state('') // the name Windows gives to the phone's camera
  let camId = $state(localStorage.getItem('webcam.id') ?? '')
  let canvas: HTMLCanvasElement
  let painting = false, shown = $state(false)
  let status = $state<'connecting' | 'live' | 'error' | 'closed'>('connecting')
  let message = $state('')
  let fps = $state(0)
  let ws: WebSocket | null = null
  let frames = 0
  let retry = 0
  let retryTimer: ReturnType<typeof setTimeout> | undefined
  let connectTimer: ReturnType<typeof setTimeout> | undefined
  let unmounted = false

  function open() {
    if (unmounted) return
    clearTimeout(retryTimer)
    clearTimeout(connectTimer)
    if (ws) {
      const old = ws
      old.onopen = old.onmessage = old.onclose = null
      try { old.close() } catch {}
      ws = null
    }
    status = 'connecting'
    message = ''
    const s = new WebSocket(`${location.origin.replace('http', 'ws')}/ws/u/webcam?id=${encodeURIComponent(camId)}`)
    s.binaryType = 'blob'
    connectTimer = setTimeout(() => {
      if (ws !== s || s.readyState !== WebSocket.CONNECTING) return
      try { s.close() } catch {}
      s.onclose?.(new CloseEvent('close'))
    }, 6000)
    s.onopen = () => {
      if (ws !== s) return
      clearTimeout(connectTimer)
      retry = 0
    }
    s.onmessage = e => {
      if (ws !== s) return
      clearTimeout(connectTimer)
      retry = 0
      if (typeof e.data === 'string') {
        let m: any
        try { m = JSON.parse(e.data) } catch { return }
        if (m.t === 'error') { status = 'error'; message = m.message }
        if (m.t === 'kicked') { status = 'closed'; message = m.by === 'pause' ? t('PC Control Center is paused: the webcam was closed.') : m.by === 'pc' ? t('The webcam was closed by the PC.') : t('The webcam was opened on another device.') }
        return
      }
      paint(e.data)
    }
    s.onclose = () => {
      if (ws !== s) return
      clearTimeout(connectTimer)
      ws = null
      if (unmounted || status === 'error' || status === 'closed') return
      if (document.hidden) return
      status = 'connecting'
      const base = Math.min(8000, 500 * 2 ** retry++)
      retryTimer = setTimeout(open, Math.round(base * (0.8 + Math.random() * 0.4)))
    }
    ws = s
  }
  // a frame that arrives while one is being decoded is dropped: an <img> given a new address before the last one had loaded stayed blank on a slow phone
  async function paint(jpeg: Blob) {
    if (painting) return
    painting = true
    let b: ImageBitmap | null = null
    try {
      b = await createImageBitmap(jpeg)
      if (ws && canvas) {
        if (canvas.width !== b.width || canvas.height !== b.height) { canvas.width = b.width; canvas.height = b.height }
        canvas.getContext('2d')!.drawImage(b, 0, 0)
        shown = true
        status = 'live'
        frames++
      }
    } catch { /* a broken frame: the next one */ }
    finally { b?.close(); painting = false }
  }
  function pick(id: string) { camId = id; localStorage.setItem('webcam.id', id); open() }

  onMount(() => {
    get<{ id: string; name: string }[]>('/api/u/webcam').then(c => { cams = c }).catch(() => {})
    get<{ cam: { name: string } }>('/api/u/phone').then(p => { phoneCam = p.cam.name }).catch(() => {})
    open()
    const t = setInterval(() => { fps = frames; frames = 0 }, 1000)
    // out of sight, the PC's camera (and its light) goes off; back in front, it starts again by itself: a phone kills the socket meanwhile
    let away = false
    const vis = () => {
      if (document.hidden) {
        if (status === 'live' || status === 'connecting') { away = true; clearTimeout(retryTimer); clearTimeout(connectTimer); const s = ws; ws = null; if (s) { s.onopen = s.onmessage = s.onclose = null; try { s.close() } catch {} } }
      } else if (away || (!ws && status !== 'error' && status !== 'closed')) { away = false; retry = 0; open() }
    }
    const wakeNet = () => {
      if (document.hidden || status === 'error' || status === 'closed') return
      if (!ws || ws.readyState !== WebSocket.OPEN) { retry = 0; open() }
    }
    document.addEventListener('visibilitychange', vis)
    window.addEventListener('online', wakeNet)
    window.addEventListener('pageshow', wakeNet)
    return () => {
      unmounted = true
      document.removeEventListener('visibilitychange', vis)
      window.removeEventListener('online', wakeNet)
      window.removeEventListener('pageshow', wakeNet)
      clearInterval(t); clearTimeout(retryTimer); clearTimeout(connectTimer); const s = ws; ws = null; s?.close()
    }
  })
</script>

<div class="remote">
  <div class="bar" role="toolbar" aria-label={t('Webcam')}>
    <button class="exit" aria-label={t('Exit webcam')} onclick={() => back('/')}><Icon name="close" size={16} stroke={2.4} /><span>{t('Exit')}</span></button>
    <div class="seg" use:seg role="group" aria-label={t('View')}>
      <button aria-pressed="false" onclick={() => navigate('/desktop', true)}>{t('Screen')}</button>
      <button aria-pressed="true">{t('Webcam')}</button>
    </div>
    {#if cams.length > 1}
      <select aria-label={t('Webcam')} value={(cams.find(c => c.id === camId) ?? cams[0]).id} onchange={e => pick(e.currentTarget.value)}>
        {#each cams as c}<option value={c.id}>{c.name}</option>{/each}
      </select>
    {/if}
    {#if phoneCam && (cams.find(c => c.id === camId) ?? cams[0])?.name.startsWith(phoneCam)}
      <button class="ask" onclick={() => attempt(() => post('/api/u/phone/ask-camera'), t('Confirm on the phone, with PC Control Center open'))}><Icon name="phone" size={16} /><span>{t('Start from the phone')}</span></button>
    {/if}
    <span class="state small num">{#if status === 'live'}{fps} fps{/if}</span>
  </div>
  <div class="view">
    <canvas bind:this={canvas} data-free width="1280" height="720" aria-label={t('Image from the PC webcam')} class:dim={status !== 'live'} class:hidden={!shown}></canvas>
    {#if status !== 'live'}
      <div class="overlay">
        {#if status === 'connecting'}<p class="faint">{t('Opening the webcam…')}</p>
        {:else}<p>{t(message)}</p><button class="primary" onclick={open}>{t('Reopen')}</button>{/if}
      </div>
    {/if}
  </div>
  <p class="note faint small">{t('The PC shows a notice while the webcam is open.')}</p>
</div>

<style>
  /* "Exit" closes the remote view: an X with its word, so it is never mistaken for a "back" inside the PC */
  .exit { gap: 5px; min-height: max(32px, var(--tap)); padding: 5px 12px 5px 9px; margin-right: 4px; border-radius: 16px; font-size: 14px; font-weight: 600; color: #fff; background: rgba(255, 255, 255, 0.14); }
  .ask { gap: 6px; min-height: max(32px, var(--tap)); padding: 5px 12px; border-radius: 16px; color: #fff; background: rgba(255, 255, 255, 0.14); white-space: nowrap; }
  /* the height of the screen itself: the parents have none, and a percentage let the picture grow past the screen. Like the remote desktop, it keeps out of the safe areas by itself */
  .remote {
    --text: #fff; --text-2: rgba(255, 255, 255, 0.72); --text-3: rgba(255, 255, 255, 0.45);
    --surface: rgba(34, 34, 38, 0.9); --surface-2: rgba(255, 255, 255, 0.12); --surface-solid: #1c1c1e; --sep: rgba(255, 255, 255, 0.14);
    --lens: rgba(255, 255, 255, 0.14); --lens-edge: inset 0 1px 0 rgba(255, 255, 255, 0.22), inset 0 0 0 1px rgba(255, 255, 255, 0.05); /* the light theme's is white, under white text */
    display: grid; grid-template: 'bar' auto 'view' minmax(0, 1fr) 'note' auto / minmax(0, 1fr); height: 100vh; height: 100dvh; background: #000; color: #fff;
  }
  .bar { grid-area: bar; display: flex; flex-wrap: wrap; align-items: center; gap: 8px; padding: calc(8px + var(--safe-t)) calc(10px + var(--safe-r)) 8px calc(10px + var(--safe-l)); background: rgba(20, 20, 22, 0.9); }
  .bar select { width: auto; max-width: 40vw; }
  .state { margin-left: auto; opacity: 0.7; }
  .view { grid-area: view; position: relative; }
  canvas { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; transition: opacity var(--dur-3) var(--ease); }
  canvas.dim { opacity: 0.3; }
  canvas.hidden { visibility: hidden; }
  .overlay { position: absolute; inset: 0; display: grid; place-content: center; justify-items: center; gap: 12px; text-align: center; padding: 20px; }
  .note { grid-area: note; text-align: center; margin: 0; padding: 6px calc(6px + var(--safe-r)) calc(6px + var(--safe-b)) calc(6px + var(--safe-l)); }
  /* a phone on its side: the controls in a column, the whole height for the picture */
  @media (max-height: 500px) and (orientation: landscape) {
    .remote { grid-template: 'bar view' minmax(0, 1fr) 'note view' auto / auto minmax(0, 1fr); }
    .bar { flex-flow: column; align-items: stretch; width: calc(190px + var(--safe-l)); padding-right: 10px; overflow-y: auto; }
    .bar select { max-width: none; }
    .exit { margin-right: 0; flex: none; }
    .state { margin: 0; text-align: center; }
    .view { margin: var(--safe-t) var(--safe-r) var(--safe-b) 0; }
    .note { width: calc(190px + var(--safe-l)); padding-right: 6px; background: rgba(20, 20, 22, 0.9); }
  }</style>
