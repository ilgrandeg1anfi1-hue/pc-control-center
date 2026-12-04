<script lang="ts">
  // Dashboard tile: screen thumbnail refreshed every few seconds while visible; a tap opens the remote desktop.
  import { onMount } from 'svelte'
  import { navigate, auth } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'

  let src = $state('')
  let failed = $state(false)

  onMount(() => {
    let alive = true, url = '', timer: ReturnType<typeof setTimeout>
    // one request at a time, the next one 5 s after the previous answer (a slow PC used to pile them up);
    // nothing while the page is hidden or the service is paused (a request would wake the desktop helper)
    async function load() {
      if (!document.hidden && auth.mode !== 'paused') {
        try {
          const res = await fetch('/api/d/preview', { credentials: 'same-origin', cache: 'no-store', signal: AbortSignal.timeout(15000) })
          if (!res.ok || res.status === 204) failed = true
          else {
            const next = URL.createObjectURL(await res.blob())
            if (!alive) return URL.revokeObjectURL(next)
            if (url) URL.revokeObjectURL(url)
            src = url = next
            failed = false
          }
        } catch { failed = true }
      }
      if (alive) timer = setTimeout(load, 5000)
    }
    load()
    return () => { alive = false; clearTimeout(timer); if (url) URL.revokeObjectURL(url) }
  })
  const shown = $derived(!!src && !failed)
</script>

<a class="preview" class:live={shown} href="/desktop" onclick={e => { e.preventDefault(); navigate('/desktop') }}>
  {#if shown}<img {src} alt="Anteprima dello schermo del PC" />{:else}
    <span class="ph" aria-hidden="true"><Icon name="desktop" size={40} stroke={1.4} /></span>
  {/if}
  <span class="label glass-bar"><span class="pip" class:on={shown}></span>{auth.mode === 'paused' ? 'Anteprima in pausa' : shown ? 'Monitor principale' : 'Anteprima non disponibile'}</span>
  <span class="cta glass-bar"><Icon name="desktop" size={18} />Apri il desktop remoto</span>
</a>

<style>
  .preview { position: relative; display: block; aspect-ratio: 16 / 9; min-height: 180px; border-radius: var(--radius-xl); overflow: hidden; color: var(--text);
    background: radial-gradient(80% 90% at 30% 20%, color-mix(in srgb, var(--c-desk) 22%, transparent), transparent 70%), var(--surface);
    box-shadow: var(--edge), var(--lift); transition: transform var(--dur-2) var(--ease); }
  .preview:active { transform: scale(0.985); }
  /* landscape phones: the picture must not push everything else below the fold */
  @media (max-height: 500px) { .preview { max-height: 62vh; width: 100%; } }
  img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; }
  /* a lit rim over the picture, as on a glass display */
  .preview::after { content: ''; position: absolute; inset: 0; border-radius: inherit; pointer-events: none; box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.16), inset 0 0 0 1px rgba(255, 255, 255, 0.08); }
  .ph { position: absolute; inset: 0; display: grid; place-items: center; color: var(--text-3); }
  .label { position: absolute; top: 12px; left: 12px; display: flex; align-items: center; gap: 7px; padding: 5px 12px 5px 10px; border-radius: var(--pill); font-size: var(--fs-cap); font-weight: 600; color: var(--text); }
  .pip { width: 7px; height: 7px; border-radius: 50%; background: var(--text-3); }
  .pip.on { background: var(--ok); box-shadow: 0 0 8px var(--ok); }
  .cta { position: absolute; left: 50%; bottom: 14px; translate: -50% 0; display: flex; align-items: center; gap: 8px; padding: 10px 18px; border-radius: var(--pill);
    font-weight: 600; white-space: nowrap; color: var(--text); transition: transform var(--dur-2) var(--ease); }
  .cta :global(svg) { color: var(--accent); }
  /* over a real screenshot the glass must stay legible in the light theme too */
  .live .label, .live .cta { color: #fff; background: rgba(18, 22, 32, 0.55); }
  .live .cta :global(svg) { color: #7db6ff; }
  @media (hover: hover) and (pointer: fine) { .preview:hover .cta { transform: translateY(-2px); } }
</style>
