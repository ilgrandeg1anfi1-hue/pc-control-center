<script lang="ts">
  // Dashboard tile: screen thumbnail refreshed every few seconds while visible; a tap opens the remote desktop.
  import { onMount } from 'svelte'
  import { navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'

  let src = $state('')
  let failed = $state(false)

  onMount(() => {
    let alive = true, url = ''
    async function load() {
      if (document.hidden) return
      try {
        const res = await fetch('/api/d/preview', { credentials: 'same-origin', cache: 'no-store' })
        if (!res.ok || res.status === 204) { failed = true; return }
        const next = URL.createObjectURL(await res.blob())
        if (!alive) return URL.revokeObjectURL(next)
        if (url) URL.revokeObjectURL(url)
        src = url = next
        failed = false
      } catch { failed = true }
    }
    load()
    const t = setInterval(load, 5000)
    return () => { alive = false; clearInterval(t); if (url) URL.revokeObjectURL(url) }
  })
</script>

<a class="preview" href="/desktop" onclick={e => { e.preventDefault(); navigate('/desktop') }}>
  {#if src && !failed}<img {src} alt="Anteprima dello schermo del PC" />{/if}
  <span class="cta"><Icon name="desktop" size={18} />Apri il desktop remoto</span>
</a>

<style>
  .preview { position: relative; background: var(--surface); border-radius: var(--radius-l); min-height: 150px; overflow: hidden; display: flex; align-items: flex-end; justify-content: center; color: var(--accent); font-weight: 560; }
  img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; }
  .cta { position: relative; display: flex; align-items: center; gap: 6px; margin: 10px; padding: 6px 12px; border-radius: 16px; background: color-mix(in srgb, var(--surface) 88%, transparent); backdrop-filter: blur(12px); -webkit-backdrop-filter: blur(12px); }
  .preview:not(:has(img)) { align-items: center; }
</style>
