<script lang="ts">
  // The PC's webcam: JPEG frames over /ws/u/webcam. The PC shows a tray notice and logs every opening.
  import { seg } from '../lib/motion'
  import { onMount } from 'svelte'
  import { get } from '../lib/api'
  import { navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'

  let cams = $state<{ id: string; name: string }[]>([])
  let camId = $state(localStorage.getItem('webcam.id') ?? '')
  let src = $state('')
  let status = $state<'connecting' | 'live' | 'error' | 'closed'>('connecting')
  let message = $state('')
  let fps = $state(0)
  let ws: WebSocket | null = null
  let frames = 0

  function open() {
    ws?.close()
    status = 'connecting'
    message = ''
    const s = new WebSocket(`${location.origin.replace('http', 'ws')}/ws/u/webcam?id=${encodeURIComponent(camId)}`)
    s.binaryType = 'blob'
    s.onmessage = e => {
      if (typeof e.data === 'string') {
        const m = JSON.parse(e.data)
        if (m.t === 'error') { status = 'error'; message = m.message }
        if (m.t === 'kicked') { status = 'closed'; message = m.by === 'pause' ? 'PC Control Center è in pausa: la webcam è stata chiusa.' : m.by === 'pc' ? 'La webcam è stata chiusa dal PC.' : 'La webcam è stata aperta da un altro dispositivo.' }
        return
      }
      const old = src
      src = URL.createObjectURL(e.data)
      if (old) URL.revokeObjectURL(old)
      status = 'live'
      frames++
    }
    s.onclose = () => { if (ws === s && status !== 'error' && status !== 'closed') { status = 'closed'; message = 'Collegamento interrotto.' } }
    ws = s
  }
  function pick(id: string) { camId = id; localStorage.setItem('webcam.id', id); open() }

  onMount(() => {
    get<{ id: string; name: string }[]>('/api/u/webcam').then(c => { cams = c }).catch(() => {})
    open()
    const t = setInterval(() => { fps = frames; frames = 0 }, 1000)
    return () => { clearInterval(t); const s = ws; ws = null; s?.close(); if (src) URL.revokeObjectURL(src) }
  })
</script>

<div class="remote">
  <div class="bar" role="toolbar" aria-label="Webcam">
    <button class="exit" aria-label="Esci dalla webcam" onclick={() => navigate('/')}><Icon name="close" size={16} stroke={2.4} /><span>Esci</span></button>
    <div class="seg" use:seg role="group" aria-label="Vista">
      <button aria-pressed="false" onclick={() => navigate('/desktop')}>Schermo</button>
      <button aria-pressed="true">Webcam</button>
    </div>
    {#if cams.length > 1}
      <select aria-label="Webcam" value={camId || cams[0].id} onchange={e => pick(e.currentTarget.value)}>
        {#each cams as c}<option value={c.id}>{c.name}</option>{/each}
      </select>
    {/if}
    <span class="state small num">{#if status === 'live'}{fps} fps{/if}</span>
  </div>
  <div class="view">
    {#if src}<img {src} alt="Immagine della webcam del PC" class:dim={status !== 'live'} />{/if}
    {#if status !== 'live'}
      <div class="overlay">
        {#if status === 'connecting'}<p class="faint">Apertura della webcam…</p>
        {:else}<p>{message}</p><button class="primary" onclick={open}>Riapri</button>{/if}
      </div>
    {/if}
  </div>
  <p class="note faint small">Sul PC compare un avviso finché la webcam è aperta.</p>
</div>

<style>
  /* "Esci" closes the remote view: an X with its word, so it is never mistaken for a "back" inside the PC */
  .exit { gap: 5px; min-height: max(32px, var(--tap)); padding: 5px 12px 5px 9px; margin-right: 4px; border-radius: 16px; font-size: 14px; font-weight: 600; color: #fff; background: rgba(255, 255, 255, 0.14); }
  .remote { display: flex; flex-direction: column; height: 100%; background: #000; color: #fff; }
  .bar { display: flex; align-items: center; gap: 8px; padding: 8px 10px; background: rgba(20, 20, 22, 0.9); }
  .bar select { width: auto; max-width: 40vw; }
  .state { margin-left: auto; opacity: 0.7; }
  .view { flex: 1; position: relative; display: grid; place-items: center; min-height: 0; }
  img { max-width: 100%; max-height: 100%; object-fit: contain; transition: opacity var(--dur-3) var(--ease); }
  img.dim { opacity: 0.3; }
  .overlay { position: absolute; inset: 0; display: grid; place-content: center; justify-items: center; gap: 12px; text-align: center; padding: 20px; }
  .note { text-align: center; margin: 0; padding: 6px; }
</style>
