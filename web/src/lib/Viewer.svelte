<script lang="ts">
  // A file seen large: it opens out of its thumbnail and goes back into it. Pulled down it follows the finger and closes; pictures turn like pages.
  import { onMount, tick as rendered, type Snippet } from 'svelte'
  import { t } from './i18n'
  import Icon from './Icon.svelte'
  import { drag, FLICK, Mover, project, reduce, rubber } from './motion'
  import { trap } from './trap'

  let { name, turns, picture, from, onstep, onclose, bar, children }: {
    name: string
    /** there are others beside it */
    turns: boolean
    /** a finger may turn it: other kinds use the sideways drag themselves */
    picture: boolean
    /** where its thumbnail is now */
    from: () => DOMRect | null
    onstep: (d: 1 | -1) => void
    onclose: () => void
    bar: Snippet
    children: Snippet
  } = $props()

  let root: HTMLElement, back: HTMLElement, top: HTMLElement, box: HTMLElement
  type Pose = { x: number; y: number; s: number; a: number; dark: number }
  const full: Pose = { x: 0, y: 0, s: 1, a: 1, dark: 1 }
  const mix = (a: Pose, b: Pose, k: number): Pose => ({ x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k, s: a.s + (b.s - a.s) * k, a: a.a + (b.a - a.a) * k, dark: a.dark + (b.dark - a.dark) * k })
  const one = (n: number) => String(Math.min(1, Math.max(0, n)))
  let a = full, b = full, m = new Mover(1), closing = false
  const now = () => mix(a, b, m.x)
  function put(p: Pose) { m.clear(); a = b = p; m = mover(); m.set(1) }
  const mover = () => new Mover(0, [
    [box, k => { const p = mix(a, b, k); return { transform: `translate(${p.x.toFixed(1)}px, ${p.y.toFixed(1)}px) scale(${Math.max(0.02, p.s).toFixed(4)})`, opacity: one(p.a) } }],
    [back, k => ({ opacity: one(mix(a, b, k).dark) })],
    [top, k => ({ opacity: one(mix(a, b, k).dark * 2 - 1) })],
  ], 0.002)
  function go(to: Pose, how = {}) { const p = now(); m.clear(); a = p; b = to; m = mover(); return m.to(1, { response: 0.38, ...how }) }
  function thumb(): Pose {
    const r = from(), w = box.offsetWidth, h = box.offsetHeight
    if (!r || r.bottom < 0 || r.top > innerHeight) return { x: 0, y: 90, s: 0.8, a: 0, dark: 0 }
    return { x: r.left + r.width / 2 - box.offsetLeft - w / 2, y: r.top + r.height / 2 - box.offsetTop - h / 2, s: r.width / Math.min(w, h), a: 0.2, dark: 0 }
  }
  export async function close() {
    if (closing) return
    closing = true
    root.style.pointerEvents = 'none' // what is behind is used again at once
    if (reduce) await root.animate({ opacity: [1, 0] }, 160).finished
    else await go(thumb(), { response: 0.3 })
    if (closing) onclose()
  }
  const appear = () => { put(thumb()); go(full, { damping: 0.86, response: 0.42 }) }
  // another file was opened while this one was going away: it must not be closed in its place
  $effect(() => { void name; if (closing) { closing = false; root.style.pointerEvents = ''; appear() } })

  onMount(() => {
    if (reduce) root.animate({ opacity: [0, 1] }, 200)
    else appear()
    let was = full, leaving: 0 | 1 | -1 = 0
    const start = () => {
      was = now()
      // caught while one picture goes and the next is due: that one counts, or quick flicks would all turn the same page
      if (leaving) { onstep(leaving); was = { ...full, x: was.x + leaving * (innerWidth + 20) }; leaving = 0 }
      put(was)
    }
    const up = drag(root, {
      axis: 'y', can: () => !closing, start,
      move: d => { const y = was.y + d, k = Math.min(1, Math.abs(y) / innerHeight); put({ x: was.x, y: y < 0 ? rubber(y, 200) : y, s: was.s * (1 - (y > 0 ? k * 0.45 : 0)), a: 1, dark: y > 0 ? 1 - k * 1.5 : 1 }) },
      end: (d, v, lost) => { if (!lost && d > 0 && d + project(v) > 180) close(); else go(full, FLICK) },
    })
    const side = drag(root, {
      axis: 'x', can: () => picture && !closing, start,
      move: d => put({ ...full, x: turns ? was.x + d : rubber(d, 200) }),
      end: async (d, v, lost) => {
        const w = innerWidth, to = lost || !turns || Math.abs(d + project(v)) < w / 2 ? 0 : d < 0 ? 1 : -1
        if (!to) return void go(full, FLICK)
        leaving = to
        if (!(await go({ ...full, x: -to * (w + 20) }, { response: 0.26 }))) return
        leaving = 0
        onstep(to)
        await rendered()
        put({ ...full, x: to * (w + 20) })
        go(full, { response: 0.32 })
      },
    })
    return () => { up(); side(); m.clear() }
  })
  function key(e: KeyboardEvent) {
    if (closing || e.target instanceof HTMLMediaElement) return // there the arrows move along the film
    if (e.key === 'ArrowRight' && turns) onstep(1)
    if (e.key === 'ArrowLeft' && turns) onstep(-1)
  }
</script>

<svelte:window onkeydown={key} />

<div class="viewer" role="dialog" aria-modal="true" aria-label={name} bind:this={root} use:trap={close} onwheel={e => { if (!(e.target as Element).closest('pre')) e.preventDefault() }}>
  <div class="back" bind:this={back}></div>
  <div class="vbar" bind:this={top}>
    <button class="icon" aria-label={t('Close preview')} onclick={close}><Icon name="close" size={22} /></button>
    {@render bar()}
  </div>
  <div class="vbody" class:clear={turns && !picture} bind:this={box}>{@render children()}</div>
  {#if turns}
    <button class="nav prev" aria-label={t('Previous')} onclick={() => onstep(-1)}><Icon name="back" size={24} /></button>
    <button class="nav next" aria-label={t('Next')} onclick={() => onstep(1)}><Icon name="chevron" size={24} /></button>
  {/if}
</div>

<style>
  .viewer { position: fixed; inset: 0; z-index: 70; color: #fff; display: grid; grid-template: auto minmax(0, 1fr) / minmax(0, 1fr); padding: var(--safe-t) var(--safe-r) var(--safe-b) var(--safe-l); touch-action: none; overflow: hidden; }
  .back { position: absolute; inset: 0; background: #000; }
  .vbar { position: relative; z-index: 1; display: flex; align-items: center; gap: 10px; padding: 8px 12px; }
  .vbar .icon { color: #fff; background: rgba(255, 255, 255, 0.14); }
  .vbody { position: relative; min-height: 0; min-width: 0; display: grid; grid-template: minmax(0, 1fr) / minmax(0, 1fr); place-items: center; padding: 8px; }
  /* film controls and the last lines of a text are not under the two arrows */
  .vbody.clear { padding-bottom: 72px; }
  @media (max-height: 500px) { .vbody.clear { padding: 8px 72px; } }
  .nav { position: absolute; bottom: calc(16px + var(--safe-b)); background: rgba(60, 60, 66, 0.6); color: #fff; width: 46px; height: 46px; padding: 0; border-radius: 50%; }
  .nav.prev { left: calc(16px + var(--safe-l)); }
  .nav.next { right: calc(16px + var(--safe-r)); }
</style>
