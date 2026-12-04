<script lang="ts">
  // Now playing (Spotify, YouTube in the browser, …) from the PC's media controls.
  import { onMount } from 'svelte'
  import { get, post } from './api'
  import { attempt } from './confirm.svelte'
  import { on } from './state.svelte'
  import Icon from './Icon.svelte'

  type S = { id: string; app: string; title: string | null; artist: string | null; album: string | null; status: string; position: number; duration: number;
    canPlay: boolean; canPause: boolean; canNext: boolean; canPrev: boolean; canSeek: boolean; hasArt: boolean; current: boolean }

  let { compact = false }: { compact?: boolean } = $props()
  let sessions = $state<S[]>([])
  let error = $state(false)
  let pick = $state<string | null>(null)
  let tick = $state(Date.now())
  let received = Date.now()
  let seeking = $state<number | null>(null)

  const s = $derived(sessions.find(x => x.id === pick) ?? sessions.find(x => x.status === 'playing') ?? sessions[0])
  const pos = $derived(s ? Math.min(s.duration, s.position + (s.status === 'playing' ? (tick - received) / 1000 : 0)) : 0)

  function set(list: S[]) { sessions = list; received = Date.now(); tick = received; error = false }

  onMount(() => {
    get<S[]>('/api/u/media').then(set).catch(() => (error = true))
    const off = on('media', set)
    const t = setInterval(() => (tick = Date.now()), 500)
    return () => { off(); clearInterval(t) }
  })

  const ctl = (action: string, position?: number) => attempt(() => post('/api/u/media', { id: s?.id, action, position }))
  const mmss = (v: number) => `${Math.floor(v / 60)}:${String(Math.floor(v % 60)).padStart(2, '0')}`
  // the art changes with the track; the key busts the browser cache
  const art = $derived(s?.hasArt ? `/api/u/media/art?id=${encodeURIComponent(s.id)}&k=${encodeURIComponent((s.title ?? '') + (s.artist ?? ''))}` : null)
</script>

{#if s}
  <section class="card media" class:compact aria-label="In riproduzione">
    <div class="top">
      {#if art}<img src={art} alt="" class="art" />{:else}<div class="art ph"><Icon name="music" size={compact ? 20 : 28} /></div>{/if}
      <div class="meta">
        <div class="title">{s.title ?? s.app}</div>
        <div class="muted small line">{[s.artist, s.album].filter(Boolean).join(' – ') || s.app}</div>
        {#if sessions.length > 1}
          <div class="apps">
            {#each sessions as x}
              <button class="chip" aria-pressed={x.id === s.id} onclick={() => (pick = x.id)}>{x.app}</button>
            {/each}
          </div>
        {:else}<div class="faint small">{s.app}</div>{/if}
      </div>
    </div>
    {#if s.duration > 0}
      <div class="time">
        <span class="faint small mono">{mmss(seeking ?? pos)}</span>
        <input type="range" min="0" max={s.duration} step="1" value={seeking ?? pos} disabled={!s.canSeek} aria-label="Posizione"
          oninput={e => (seeking = +e.currentTarget.value)}
          onchange={e => { ctl('seek', +e.currentTarget.value); seeking = null }} />
        <span class="faint small mono">{mmss(s.duration)}</span>
      </div>
    {/if}
    <div class="ctl">
      <button class="icon" aria-label="Precedente" disabled={!s.canPrev} onclick={() => ctl('prev')}><Icon name="prev" size={24} /></button>
      <button class="play" aria-label={s.status === 'playing' ? 'Pausa' : 'Riproduci'} disabled={!s.canPlay && !s.canPause} onclick={() => ctl('toggle')}>
        <Icon name={s.status === 'playing' ? 'pause' : 'play'} size={26} />
      </button>
      <button class="icon" aria-label="Successivo" disabled={!s.canNext} onclick={() => ctl('next')}><Icon name="next" size={24} /></button>
    </div>
  </section>
{:else if !compact}
  <section class="card media empty-media">
    <Icon name="music" size={22} />
    <span class="muted">{error ? 'Controlli multimediali non disponibili: nessun utente connesso al PC.' : 'Niente in riproduzione. Avvia Spotify o un video di YouTube sul PC.'}</span>
  </section>
{/if}

<style>
  .media { display: grid; gap: 12px; }
  .top { display: flex; gap: 14px; align-items: center; min-width: 0; }
  .media { border-radius: var(--radius-xl); padding: 16px; }
  /* the cover's own color washes the card, like Now Playing */
  .media:has(img.art) { background: linear-gradient(160deg, color-mix(in srgb, var(--c-ai) 10%, transparent), transparent 60%), var(--surface); }
  .art { width: 76px; height: 76px; border-radius: 14px; object-fit: cover; flex: none; background: var(--surface-2); box-shadow: 0 10px 24px -12px rgba(0, 0, 0, 0.6); }
  .compact .art { width: 56px; height: 56px; border-radius: 12px; }
  .ph { display: grid; place-items: center; color: var(--text-3); }
  .meta { min-width: 0; flex: 1; display: grid; gap: 2px; }
  .title { font-weight: 600; font-size: 17px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .line { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .apps { display: flex; gap: 6px; flex-wrap: wrap; margin-top: 4px; }
  .chip { min-height: 28px; padding: 2px 11px; font-size: 12px; font-weight: 560; }
  .chip[aria-pressed='true'] { background: var(--surface-3); color: var(--text); }
  .time { display: flex; align-items: center; gap: 10px; }
  .time input { flex: 1; min-height: 0; padding: 0; accent-color: var(--accent); background: none; }
  .ctl { display: flex; justify-content: center; align-items: center; gap: 22px; }
  .compact .ctl { gap: 10px; }
  .ctl :global(button.icon) { color: var(--text); }
  .play { width: 54px; height: 54px; border-radius: 50%; padding: 0; background: var(--text); color: var(--bg); box-shadow: 0 8px 22px -10px rgba(0, 0, 0, 0.6); }
  .compact .play { width: 48px; height: 48px; }
  .empty-media { display: flex; gap: 12px; align-items: center; color: var(--text-3); }
</style>
