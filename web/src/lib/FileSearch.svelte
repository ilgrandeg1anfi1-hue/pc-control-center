<script lang="ts" module>
  // Files by name in a folder and all those inside it, or in the whole PC. They come as they are found, and stay for whoever goes back from one of them.
  export type Hit = { dir: string; name: string; isDir: boolean; size: number; modified: number }
  type End = 'all' | 'full' | 'time' | 'stopped' | 'failed'
  const found = $state({ path: '', q: '', hits: [] as Hit[], end: null as End | null, error: '' })
  let going: AbortController | null = null

  /** What was last searched for there. */
  export const searchedIn = (path: string) => (found.path === path ? found.q : '')

  /** The field was emptied: it would be written again on the way back to this folder. */
  export function forget() { going?.abort(); going = null; Object.assign(found, { path: '', q: '', hits: [], end: null, error: '' }) }

  export async function search(path: string, q: string, hidden: boolean) {
    going?.abort()
    const mine = (going = new AbortController())
    Object.assign(found, { path, q, hits: [], end: null, error: '' })
    let end: End = 'failed', error = t('Connection lost')
    try {
      const r = await fetch('/api/u/files/search' + query({ q, path: path || undefined, hidden: hidden || undefined }), { headers: { 'X-PCC': '1' }, signal: mine.signal })
      if (r.status === 401) auth.refresh()
      if (!r.ok) error = t((await r.json().catch(() => null))?.error ?? 'Error {status}', { status: r.status })
      else {
        const reader = r.body!.getReader(), text = new TextDecoder()
        for (let rest = ''; ;) {
          const { done, value } = await reader.read()
          if (done || going !== mine) break
          const lines = (rest + text.decode(value, { stream: true })).split('\n')
          rest = lines.pop()!
          const all = lines.map(l => JSON.parse(l))
          found.hits.push(...all.filter(x => x.name))
          end = all.at(-1)?.end ?? end
        }
      }
    } catch { /* stopped, or the connection was lost */ }
    if (going !== mine) return
    going = null
    found.end = mine.signal.aborted ? 'stopped' : end
    if (found.end === 'failed') found.error = error
  }
</script>

<script lang="ts">
  import { onDestroy } from 'svelte'
  import { q as query } from './api'
  import Icon from './Icon.svelte'
  import { t } from './i18n'
  import { auth, fmt } from './state.svelte'

  let { path, onopen }: { path: string; onopen: (hit: Hit) => void } = $props()
  const here = $derived(found.path === path && !!found.q), one = $derived(found.hits.length === 1)
  onDestroy(() => { if (found.path === path) going?.abort() })
</script>

{#if here}
  <section aria-label={t('Search results')} aria-busy={!found.end}>
    <div class="group">
      {#each found.hits as h (h.dir + '\\' + h.name)}
        <button class="row" onclick={() => onopen(h)}>
          <span class="ib" style="--ib: {h.isDir ? 'var(--c-files)' : 'var(--c-gear)'}"><Icon name={h.isDir ? 'folder' : 'file'} size={17} stroke={2} /></span>
          <span class="grow"><span class="ellipsis">{h.name}</span><span class="faint small ellipsis">{h.dir}</span></span>
          {#if !h.isDir}<span class="faint small">{fmt.bytes(h.size)}</span>{/if}
        </button>
      {/each}
      <div class="row small muted" role="status">
        <span class="grow">{#if !found.end}{one ? t('Searching… 1 found') : t('Searching… {n} found', { n: found.hits.length })}
          {:else if found.end === 'failed'}{found.error}
          {:else if found.end === 'full'}{t('The first {n}: write more of the name to narrow it down.', { n: found.hits.length })}
          {:else if found.end === 'time'}{one ? t('Stopped after a minute, 1 found: start from a folder to look further in.') : t('Stopped after a minute, {n} found: start from a folder to look further in.', { n: found.hits.length })}
          {:else if found.end === 'stopped'}{one ? t('Stopped, 1 found.') : t('Stopped, {n} found.', { n: found.hits.length })}
          {:else}{one ? t('1 found.') : found.hits.length ? t('{n} found.', { n: found.hits.length }) : t('Nothing found with this name.')}{/if}</span>
        {#if !found.end}<button class="plain" onclick={() => going?.abort()}>{t('Stop')}</button>{/if}
      </div>
    </div>
  </section>
{/if}

<style>
  section { margin-bottom: 14px; }
  .row .grow { display: grid; }
</style>
