<script lang="ts">
  // Now playing (Spotify, YouTube in the browser, …) from the PC's media controls.
  // The card takes its light from the cover; the scrubber is a thin bar that thickens under the finger, like Apple Music.
  import { onMount } from 'svelte'
  import { get, post } from './api'
  import { attempt } from './confirm.svelte'
  import { peekCache, setCache } from './cache'
  import { on, live } from './state.svelte'
  import { slide } from 'svelte/transition'
  import { reduce } from './motion'
  import { t } from './i18n'
  import { averageTone } from './ambient.svelte'
  import Icon from './Icon.svelte'

  type S = { id: string; app: string; title: string | null; artist: string | null; album: string | null; status: string; position: number; duration: number;
    canPlay: boolean; canPause: boolean; canNext: boolean; canPrev: boolean; canSeek: boolean; hasArt: boolean; current: boolean }

  let { compact = false }: { compact?: boolean } = $props()
  let sessions = $state<S[]>(peekCache('/api/u/media') ?? [])
  let error = $state(false)
  let loaded = $state(!!peekCache('/api/u/media')) // the PC has said what plays: until then its place is kept
  let pick = $state<string | null>(null)
  let tick = $state(Date.now())
  let received = Date.now()
  let seeking = $state<number | null>(null)
  let tone = $state<string | null>(null)

  const s = $derived(sessions.find(x => x.id === pick) ?? sessions.find(x => x.status === 'playing') ?? sessions[0])
  const pos = $derived(s ? Math.min(s.duration, s.position + (s.status === 'playing' ? (tick - received) / 1000 : 0)) : 0)

  function set(list: S[]) { sessions = list; received = Date.now(); tick = received; error = false; loaded = true }

  onMount(() => {
    const load = () => get<S[]>('/api/u/media').then(set).catch(() => { error = loaded = true })
    load()
    const offs = [on('media', l => set(setCache('/api/u/media', l))), on('reconnect', load)]
    const t = setInterval(() => { if (s?.status === 'playing') tick = Date.now() }, 500) // paused: nothing moves, nothing to redraw
    return () => { offs.forEach(f => f()); clearInterval(t) }
  })

  const ctl = (action: string, position?: number) => attempt(() => post('/api/u/media', { id: s?.id, action, position }))
  // the PC reports positions only now and then: count from the new one at once, or the bar jumps back until the next report
  let asked = false
  async function seek(v: number) {
    asked = true
    if ((await ctl('seek', v)) !== undefined && s) { s.position = v; received = tick = Date.now() }
    seeking = null; asked = false
  }
  // brought back to where it was, or taken over by the system: no "change" comes, and the bar would stay there while the song goes on
  const letGo = () => setTimeout(() => { if (!asked) seeking = null }, 100)
  const mmss = (v: number) => `${Math.floor(v / 60)}:${String(Math.floor(v % 60)).padStart(2, '0')}`
  // the art changes with the track; the key busts the browser cache
  const art = $derived(s?.hasArt ? `/api/u/media/art?id=${encodeURIComponent(s.id)}&k=${encodeURIComponent((s.title ?? '') + (s.artist ?? ''))}` : null)
  $effect(() => { if (!art) tone = null })
  const cur = $derived(seeking ?? pos)
</script>

{#if s}
  <section class="media" class:compact class:toned={!!tone} style={tone ? `--tone:${tone}` : ''} aria-label={t('Now playing')}>
    <div class="top">
      {#key art}
        {#if art}<img src={art} alt="" class="art" onload={e => (tone = averageTone(e.currentTarget as HTMLImageElement))} />{:else}<div class="art ph"><Icon name="music" size={compact ? 20 : 28} /></div>{/if}
      {/key}
      <div class="meta">
        <div class="title">{s.title ?? s.app}</div>
        <div class="line">{[s.artist, s.album].filter(Boolean).join(' · ') || s.app}</div>
        {#if sessions.length > 1}
          <div class="apps">
            {#each sessions as x}
              <button class="chip" aria-pressed={x.id === s.id} onclick={() => (pick = x.id)}>{x.app}</button>
            {/each}
          </div>
        {:else if !compact}<div class="app">{s.app}</div>{/if}
      </div>
      <div class="ctl">
        <button class="icon" aria-label={t('Previous')} disabled={!s.canPrev || !live.online} onclick={() => ctl('prev')}><Icon name="prev" size={22} /></button>
        <button class="play" aria-label={s.status === 'playing' ? t('Pause') : t('Play')} disabled={(!s.canPlay && !s.canPause) || !live.online} onclick={() => ctl('toggle')}>
          <Icon name={s.status === 'playing' ? 'pause' : 'play'} size={compact ? 20 : 24} stroke={2.4} />
        </button>
        <button class="icon" aria-label={t('Next')} disabled={!s.canNext || !live.online} onclick={() => ctl('next')}><Icon name="next" size={22} /></button>
      </div>
    </div>
    {#if s.duration > 0}
      <div class="time">
        <input class="scrub" type="range" min="0" max={s.duration} step="1" value={cur} disabled={!s.canSeek || !live.online} aria-label={t('Position')} aria-valuetext={t('{position} of {duration}', { position: mmss(cur), duration: mmss(s.duration) })}
          style="--p:{(100 * cur) / s.duration}%"
          oninput={e => (seeking = +e.currentTarget.value)}
          onchange={e => seek(+e.currentTarget.value)} onpointerup={letGo} onpointercancel={letGo} />
        <div class="times num"><span>{mmss(cur)}</span><span>-{mmss(Math.max(0, s.duration - cur))}</span></div>
      </div>
    {/if}
  </section>
{:else if !loaded}
  <div class="skeleton wait" class:compact aria-hidden="true" out:slide={{ duration: reduce || s || !compact ? 0 : 260 }}></div>
{:else if !compact}
  <section class="media empty-media">
    <span class="ib" style="--ib: var(--c-apps)"><Icon name="music" size={18} /></span>
    <span class="muted">{error ? t('Media controls not available: no user is signed in to the PC.') : t('Nothing playing. Start Spotify or a YouTube video on the PC.')}</span>
  </section>
{/if}

<style>
  /* radius 20, padding 10: the cover's radius is 10, concentric with the card */
  .media { --tone: var(--surface-3); display: grid; gap: 8px; padding: 10px 12px 10px 10px; border-radius: 20px; min-width: 0;
    background: var(--surface); box-shadow: var(--edge); transition: background-color 600ms ease; }
  .media.toned { background: linear-gradient(120deg, color-mix(in oklab, var(--tone) 30%, transparent), color-mix(in oklab, var(--tone) 6%, transparent) 70%), var(--surface); }
  .top { display: flex; gap: 12px; align-items: center; min-width: 0; }
  .art { width: 64px; height: 64px; border-radius: 10px; object-fit: cover; flex: none; background: var(--surface-2);
    box-shadow: 0 8px 20px -10px rgba(0, 0, 0, 0.6), inset 0 0 0 1px rgba(255, 255, 255, 0.06); animation: art-in 400ms var(--ease-out); }
  @keyframes art-in { from { opacity: 0; transform: scale(0.94); } }
  .compact .art { width: 48px; height: 48px; border-radius: 10px; }
  .ph { display: grid; place-items: center; color: var(--text-3); }
  .meta { min-width: 0; flex: 1; display: grid; grid-template-columns: minmax(0, 1fr); gap: 1px; }
  .title { font-weight: 600; font-size: var(--fs-body); letter-spacing: -0.01em; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .line, .app { font-size: var(--fs-foot); color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .app { color: var(--text-3); }
  .apps { display: flex; gap: 6px; flex-wrap: wrap; margin-top: 4px; }
  .chip { max-width: 100%; overflow: hidden; text-overflow: ellipsis; min-height: 26px; padding: 2px 10px; font-size: 12px; font-weight: 560; }
  .chip[aria-pressed='true'] { background: var(--lens); box-shadow: var(--lens-edge); }
  .ctl { display: flex; align-items: center; gap: 2px; flex: none; }
  .ctl :global(button.icon) { color: var(--text); min-width: 38px; }
  .play { width: 44px; height: 44px; min-height: 0; border-radius: 50%; padding: 0; background: var(--text); color: var(--bg); box-shadow: none; }
  @media (hover: hover) and (pointer: fine) { .play:hover:not(:disabled) { background: var(--text); opacity: 0.88; } }
  .time { display: grid; gap: 2px; padding: 0 2px; }
  .times { display: flex; justify-content: space-between; font-size: 11.5px; font-weight: 500; color: var(--text-3); }

  /* scrubber: no thumb; a 4 px bar that grows to 8 px while held */
  /* 28 px to hit, drawn as 4: the negative margin keeps the layout of an 18 px bar */
  .scrub { -webkit-appearance: none; appearance: none; width: 100%; height: 28px; min-height: 0; margin: -5px 0; padding: 0; background: transparent; box-shadow: none; border: 0; cursor: pointer; }
  .scrub::-webkit-slider-runnable-track { height: 4px; border-radius: 4px; transition: height var(--dur-2) var(--ease);
    background: linear-gradient(90deg, var(--text) var(--p), color-mix(in srgb, var(--text) 18%, transparent) var(--p)); }
  .scrub:active::-webkit-slider-runnable-track { height: 8px; }
  .scrub::-webkit-slider-thumb { -webkit-appearance: none; appearance: none; width: 14px; height: 14px; opacity: 0; }
  .scrub::-moz-range-track { height: 4px; border-radius: 4px; background: color-mix(in srgb, var(--text) 18%, transparent); }
  .scrub::-moz-range-progress { height: 4px; border-radius: 4px; background: var(--text); }
  .scrub::-moz-range-thumb { width: 14px; height: 14px; opacity: 0; border: 0; }
  .scrub:disabled { cursor: default; opacity: 0.6; }
  .scrub:focus { box-shadow: none; }

  .wait { height: 127px; border-radius: 20px; }
  .wait.compact { height: 111px; }
  .empty-media { display: flex; gap: 12px; align-items: center; padding: 14px 16px; }
  /* a narrow column: the keys under the title, which has two lines */
  @container (max-width: 330px) {
    .top { flex-wrap: wrap; }
    .meta { flex-basis: calc(100% - 60px); }
    .title { white-space: normal; display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 2; line-clamp: 2; }
    .ctl { flex: 1 1 100%; justify-content: center; gap: 16px; }
    .wait.compact { height: 167px; }
  }
  @media (max-width: 380px) { .ctl :global(button.icon) { min-width: 34px; padding: 6px; } .compact .art { width: 44px; height: 44px; } }
</style>
