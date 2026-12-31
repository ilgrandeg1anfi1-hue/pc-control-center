<script lang="ts">
  // The windows open on the PC, as the open apps of an iPhone: a tap brings one to the front, flung upwards it closes. The rest is in its menu.
  import { flip } from 'svelte/animate'
  import { cubicOut } from 'svelte/easing'
  import { averageTone } from './ambient.svelte'
  import { q } from './api'
  import { t } from './i18n'
  import Icon from './Icon.svelte'
  import { drag, FLICK, Mover, reduce, tick } from './motion'
  import { openMenu } from './popup.svelte'
  import { watched } from './push.svelte'
  import { hold } from './touch'
  import { toggleWatch } from './WatchBell.svelte'

  export type Win = { handle: number; title: string; process: string; app?: string; pid: number }
  let { wins, onfocus, onclose }: { wins: Win[]; onfocus: (w: Win) => void; onclose: (w: Win) => void } = $props()

  const appOf = (w: Win) => w.app || w.process
  let noIcon = $state.raw(new Set<number>())
  let tones = $state<Record<number, string | null>>({})
  let gone = $state.raw(new Set<number>()) // thrown away: they come back if the app kept its window open (it asks to save)
  // Windows lists them front to back, so every tap would shuffle the cards: each keeps the place it had when it was first seen
  const seen: number[] = []
  const shown = $derived.by(() => {
    for (const w of wins) if (!seen.includes(w.handle)) seen.push(w.handle)
    return wins.filter(w => !gone.has(w.handle)).sort((a, b) => seen.indexOf(a.handle) - seen.indexOf(b.handle))
  })
  function shut(w: Win) {
    gone = new Set(gone).add(w.handle)
    onclose(w)
    setTimeout(() => { const s = new Set(gone); s.delete(w.handle); gone = s }, 4000)
  }
  // Store apps and folders: that process stays when the window closes
  const options = (w: Win) => [
    { label: t('Bring to front'), icon: 'eye', run: () => onfocus(w) },
    !/^(ApplicationFrameHost|explorer)$/i.test(w.process) && { label: watched.pids.includes(w.pid) ? t('No longer tell me when it closes') : t('Tell me when it closes'), icon: 'bell', run: () => toggleWatch(w.pid, w.process) },
    null,
    { label: t('Close'), icon: 'close', danger: true, run: () => shut(w) },
  ]

  const row = matchMedia('(max-width: 600px)')
  const SLACK = 40 // px the finger goes before the card leaves its place
  const pageEnd = () => scrollY + innerHeight >= document.documentElement.scrollHeight - 2
  function fling(node: HTMLElement, w: Win) {
    const y = new Mover(0, [[node, y => ({ transform: `translateY(${y.toFixed(1)}px) scale(${(1 + Math.max(-1, Math.min(0, y / 900))).toFixed(4)})`, opacity: String(Math.max(0, Math.min(1, 1.25 + y / node.offsetHeight))) })]])
    let far = false, held = 0
    const off = drag(node, {
      // the page scrolls first, from the cards too: one is lifted only when there is nothing left to scroll. On a wide window they fill the page, and none is
      axis: 'y', can: dir => row.matches && (y.moving || (dir < 0 && pageEnd())),
      start: () => { far = false; held = y.moving ? y.x : SLACK; y.set(Math.min(0, held)) }, // also on its way back, or out
      move: d => { d += held; const now = -d > node.offsetHeight * 0.6; if (now !== far) { far = now; tick(12) } y.set(Math.min(0, d)) },
      // the distance decides, not the speed: a quick flick meant for the page must not close a program
      end: async (_, v, lost) => { if (!far || lost) return void y.to(0, { v, ...FLICK }); if (await y.to(-node.offsetHeight * 1.3, { v: Math.min(v, -600), response: 0.3 })) shut(w) },
    })
    return { destroy: off }
  }
</script>

{#if shown.length}
  <div class="deck" role="list">
    {#each shown as w (w.handle)}
      <div class="slot" role="listitem" animate:flip={{ duration: reduce ? 0 : 380, easing: cubicOut }}>
        <div class="win" use:hold={at => openMenu(at, options(w), w.title)} use:fling={w} style:--tone={tones[w.handle] ?? 'var(--c-desk)'}>
          <button type="button" class="face" aria-label={t('Bring {title} to front', { title: w.title })} onclick={() => onfocus(w)}>
            {#if noIcon.has(w.handle)}<Icon name="window" size={52} stroke={1.5} />
            {:else}<img src={'/api/u/windows/icon' + q({ handle: w.handle, app: appOf(w) })} alt="" width="60" height="60" draggable="false" onload={e => (tones[w.handle] = averageTone(e.currentTarget as HTMLImageElement))} onerror={() => (noIcon = new Set(noIcon).add(w.handle))} />{/if}
            <span class="app ellipsis">{appOf(w)}</span>
            <span class="what ellipsis">{w.title}</span>
          </button>
          <button type="button" class="icon opts" aria-label={t('More options for {name}', { name: w.title })} aria-haspopup="menu" onclick={e => openMenu(e, options(w), w.title)}><Icon name="more" size={19} />{#if watched.pids.includes(w.pid)}<span class="dot"></span>{/if}</button>
        </div>
      </div>
    {/each}
  </div>
{:else}<div class="group"><div class="row muted">{t('No windows open.')}</div></div>{/if}

<style>
  .deck { display: grid; grid-template-columns: repeat(auto-fill, minmax(190px, 1fr)); gap: 14px; }
  .win { position: relative; }
  .face { display: grid; grid-template-columns: minmax(0, 1fr); justify-items: center; align-content: center; gap: 4px; width: 100%; height: 190px; padding: 16px; border-radius: 30px; white-space: nowrap;
    background: radial-gradient(130% 90% at 50% 0%, color-mix(in srgb, var(--tone) 46%, transparent), transparent 78%), var(--surface); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.12); }
  .face img { object-fit: contain; filter: drop-shadow(0 10px 14px rgba(0, 0, 0, 0.35)); }
  .app { max-width: 100%; margin-top: 12px; font-size: var(--fs-body); font-weight: 620; }
  .what { max-width: 100%; font-size: var(--fs-foot); font-weight: 420; color: var(--text-2); }
  .opts { position: absolute; top: 6px; right: 6px; }
  .dot { position: absolute; top: 10px; right: 9px; width: 7px; height: 7px; border-radius: 50%; background: var(--accent); }
  /* on a phone (with room above, for the one that flies away) one beside the other, off the edges, stopping at each */
  @media (max-width: 600px) {
    .deck { display: flex; gap: 12px; margin: -130px -16px -20px; padding: 130px 16px 20px; pointer-events: none; overflow: auto hidden; scroll-snap-type: x mandatory; scroll-padding: 0 16px; scrollbar-width: none; }
    .deck::-webkit-scrollbar { display: none; }
    .slot { pointer-events: auto; flex: 0 0 min(62%, 240px); scroll-snap-align: start; }
    .face { height: 230px; }
  }
</style>
