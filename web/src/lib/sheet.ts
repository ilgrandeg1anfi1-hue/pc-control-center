// Layers that float over the page (panels, questions): they arrive on a spring, follow a finger that pulls them down, and leave the way they came.
// Markup: <div class="scrim" out:sink></div><div use:rise={{ onclose }} out:sink>…</div>, the dark right before the layer.
import { cubicOut } from 'svelte/easing'
import { drag, Mover, project, reduce, spring } from './motion'

export type Origin = { x: number; y: number } | null
type Layer = { node: HTMLElement; y: Mover; size: number; bottom: boolean; far: number; thrown: number }
const layers = new WeakMap<Element, Layer>()

/** bottom: a sheet from the lower edge. Otherwise it grows out of `origin`, the button that opened it, or in its place. still: it cannot be pulled away. */
export function rise(node: HTMLElement, { onclose, bottom = false, origin = null, still = false }: { onclose: () => void; bottom?: boolean; origin?: Origin; still?: boolean }) {
  const scrim = node.previousElementSibling as HTMLElement, size = bottom ? innerHeight - node.offsetTop : 260
  if (origin) { const r = node.getBoundingClientRect(); node.style.transformOrigin = `${origin.x - r.left}px ${origin.y - r.top}px` }
  const far = origin ? 0.4 : 0.9, clear = (y: number) => String(Math.min(1, Math.max(0, 1 - y / size)))
  const y = new Mover(0, [[node, y => ({ translate: `0 ${y.toFixed(1)}px`, ...(bottom ? {} : { opacity: clear(y) }) })], [scrim, y => ({ opacity: clear(y) })]])
  const layer: Layer = { node, y, size, bottom, far, thrown: 0 }
  layers.set(node, layer)
  layers.set(scrim, layer)
  const home = (v = 0) => y.to(0, { v, damping: 0.86, response: 0.32 })
  if (reduce) for (const el of [node, scrim]) el.animate({ opacity: [0, 1] }, 200)
  else if (bottom) { y.set(size); home() }
  else {
    new Mover(1, [[node, k => ({ scale: String(1 - (1 - far) * k), opacity: String(Math.min(1, (1 - k) * 1.6)) })], [scrim, k => ({ opacity: String(1 - k) })]], 0.002).to(0, { damping: origin ? 0.8 : 0.74, response: 0.3 })
  }
  let held = 0
  const off = still ? () => {} : drag(node, {
    axis: 'y',
    can: () => !node.inert,
    start: () => { held = y.x; y.set(held) }, // also on its way in
    move: d => y.set(Math.max(0, held + d)), // never above its place: a list that has come to its end would lift the whole layer
    end: (d, v, lost) => {
      if (lost || held + d + project(v) < Math.min(size / 2, 320)) return void home(held + d > 0 ? v : 0)
      layer.thrown = v
      onclose()
      requestAnimationFrame(() => { layer.thrown = 0; if (!node.inert) home() }) // it was not the moment to close
    },
  })
  // opened again while it was leaving: Svelte keeps the same element
  const back = new MutationObserver(() => { if (!node.inert) home() })
  back.observe(node, { attributeFilter: ['inert'] })
  return { destroy() { off(); back.disconnect() } }
}

/** The way out, from where it is now and at the finger's speed. For the layer and for the dark behind it. */
export function sink(el: Element) {
  const l = layers.get(el)
  if (!l || reduce) return { duration: 160, css: (t: number) => `opacity: ${t}` }
  const { y, size, thrown, far } = l, from = y.x, dark = el !== l.node
  y.set(from) // still, until the first frame of the way out
  if (l.bottom) {
    const at = spring(from - size, thrown, { response: 0.26 }), ms = 310
    return { duration: ms, css: (_: number, u: number) => { const p = size + at((u * ms) / 1000)[0]; return dark ? `opacity: ${Math.max(0, 1 - p / size)}` : `translate: 0 ${p}px` } }
  }
  const was = Math.max(0, 1 - from / size), small = far < 0.5 ? 0.6 : 0.94
  return { duration: 170, easing: cubicOut, css: (t: number, u: number) => (dark ? `opacity: ${t * was}` : `opacity: ${t * was}; translate: 0 ${from + thrown * 0.08 * u}px; scale: ${small + (1 - small) * t}`) }
}

/** The phone's keyboard covers the page without resizing it: --kb is how much of the bottom it takes. */
export function above(node: HTMLElement) {
  const v = visualViewport
  if (!v) return
  const set = () => node.style.setProperty('--kb', `${Math.max(0, Math.round(innerHeight - v.height - v.offsetTop))}px`)
  set()
  v.addEventListener('resize', set)
  v.addEventListener('scroll', set)
  return { destroy() { v.removeEventListener('resize', set); v.removeEventListener('scroll', set) } }
}
