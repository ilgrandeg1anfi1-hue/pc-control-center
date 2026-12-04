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
</script>

<a class="preview" href="/desktop" onclick={e => { e.preventDefault(); navigate('/desktop') }}>
  {#if src && !failed}<img {src} alt="Anteprima dello schermo del PC" />{/if}
  <span class="cta glass-bar"><Icon name="desktop" size={18} />Apri il desktop remoto</span>
</a>

<style>
  .preview { position: relative; background: var(--surface); border-radius: var(--radius-l); min-height: 150px; overflow: hidden; display: flex; align-items: flex-end; justify-content: center; color: var(--accent); font-weight: 560; }
  img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; }
  .cta { position: relative; display: flex; align-items: center; gap: 6px; margin: 10px; padding: 7px 14px; border-radius: 18px; }
  .preview:not(:has(img)) { align-items: center; }
</style>
