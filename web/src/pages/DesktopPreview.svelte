<script lang="ts">
  // The dashboard's focal point: the PC's live screen, refreshed every few seconds while visible; a tap opens the remote desktop.
  // Each new frame fades in over the previous one, and its colors tint the room (lib/ambient.svelte.ts).
  import { onMount } from 'svelte'
  import { navigate, auth, live } from '../lib/state.svelte'
  import { sampleAmbient } from '../lib/ambient.svelte'
  import Icon from '../lib/Icon.svelte'
  import { t } from '../lib/i18n'

  let frames = $state<{ k: number; url: string }[]>([])
  let failed = $state(false), asked = $state(false) // asked: the PC has answered once

  onMount(() => {
    let alive = true, k = 0, timer: ReturnType<typeof setTimeout>
    // one request at a time, the next one 5 s after the previous answer (a slow PC used to pile them up);
    // nothing while the page is hidden or the service is paused (a request would wake the desktop helper)
    async function load() {
      if (!document.hidden && auth.mode !== 'paused') {
        try {
          const res = await fetch('/api/d/preview', { credentials: 'same-origin', cache: 'no-store', signal: AbortSignal.timeout(15000) })
          if (!res.ok || res.status === 204) failed = true
          else {
            const blob = await res.blob()
            if (!alive) return
            const url = URL.createObjectURL(blob)
            // keep the previous frame under the new one until the new one has faded in, then let it go
            const old = frames.slice(0, -1)
            frames = [...frames.slice(-1), { k: ++k, url }]
            old.forEach(f => URL.revokeObjectURL(f.url))
            failed = false
            sampleAmbient(blob)
          }
        } catch { failed = true }
        asked = true
      }
      if (alive) timer = setTimeout(load, 5000)
    }
    load()
    return () => { alive = false; clearTimeout(timer); frames.forEach(f => URL.revokeObjectURL(f.url)) }
  })
  // with the PC gone the last picture stays, and says that it is the last one
  const shown = $derived(frames.length > 0 && (!failed || !live.online))
  const now = $derived(!failed && live.online && auth.mode !== 'paused')
</script>

<a class="preview" class:live={shown} data-zoom="/desktop" href="/desktop" aria-label={t('Open remote desktop')} onclick={e => { e.preventDefault(); navigate('/desktop') }}>
  {#if shown}
    {#each frames as f (f.k)}<img src={f.url} alt="" />{/each}
  {:else}
    <span class="ph" aria-hidden="true"><Icon name="desktop" size={36} stroke={1.4} /><span>{auth.mode === 'paused' ? t('Preview paused') : asked || !live.online ? t('Preview unavailable') : t('Loading the preview…')}</span></span>
  {/if}
  {#if shown}<span class="label glass-bar"><span class="pip" class:old={!now}></span>{now ? t('Live') : t('Last picture')}</span>{/if}
  <span class="cta glass-bar"><Icon name="desktop" size={17} />{t('Remote desktop')}</span>
</a>

<style>
  /* the screen is the content: a thin bezel of light, and the room's shadow under it */
  .preview { position: relative; display: block; aspect-ratio: 16 / 9; border-radius: var(--radius-xl); overflow: hidden; color: var(--text); isolation: isolate;
    background: var(--surface); box-shadow: var(--edge), var(--lift); transition: transform var(--dur-2) var(--ease); -webkit-touch-callout: none; user-select: none; }
  .preview:active { transform: scale(0.985); }
  img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; transition: transform 600ms var(--ease-out); }
  /* a new frame dissolves in over the last one: the picture changes without a blink */
  img:last-of-type:not(:first-of-type) { animation: frame-in 500ms ease both; }
  @keyframes frame-in { from { opacity: 0; } }
  .preview::after { content: ''; position: absolute; inset: 0; border-radius: inherit; pointer-events: none; z-index: 2;
    box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.14), inset 0 0 0 1px rgba(255, 255, 255, 0.07); }
  .ph { position: absolute; inset: 0; display: grid; place-content: center; justify-items: center; gap: 10px; color: var(--text-3); font-size: var(--fs-sub); }
  .label, .cta { position: absolute; z-index: 1; display: flex; align-items: center; border-radius: var(--pill); color: #fff; white-space: nowrap;
    background: rgba(16, 18, 24, 0.68); -webkit-backdrop-filter: none; backdrop-filter: none; } /* over a moving picture the blur cost a phone a third of its frames while scrolling */
  .label { top: 12px; left: 12px; gap: 7px; padding: 5px 11px 5px 9px; font-size: var(--fs-cap); font-weight: 600; letter-spacing: 0.01em; }
  .pip { width: 7px; height: 7px; border-radius: 50%; background: var(--ok); }
  .pip.old { background: #9a9ca3; }
  .cta { right: 12px; bottom: 12px; gap: 8px; padding: 9px 15px 9px 13px; font-weight: 600; font-size: var(--fs-sub); transition: transform var(--dur-2) var(--ease); }
  .preview:not(.live) .cta { color: var(--text); background: var(--glass-tint); }
  @media (hover: hover) and (pointer: fine) {
    .preview:hover img { transform: scale(1.012); }
    .preview:hover .cta { transform: translateY(-2px); }
  }
</style>
