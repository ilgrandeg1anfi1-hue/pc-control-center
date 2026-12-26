// The one engine behind everything that moves: a spring that starts from where a thing is on the screen, at the speed the finger gave it,
// and that can be caught again half way. It is worked out in advance and played by the browser (WAAPI, transform and opacity only), so a busy page does not make it stutter.
import { cubicOut } from 'svelte/easing'

export const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches

// ---- physics
/** damping 1 lands without a bounce, less than 1 passes the target and comes back; response is roughly how long it takes, in seconds. */
export type Spring = { damping?: number; response?: number }
/** For what a finger threw: a little bounce. */
export const FLICK: Spring = { damping: 0.8, response: 0.34 }

/** A spring let go at `x` from its target, moving at `v` per second: where it is and how fast it goes after `s` seconds. */
export function spring(x: number, v: number, { damping = 1, response = 0.36 }: Spring = {}): (s: number) => [number, number] {
  const w = (2 * Math.PI) / response
  if (damping >= 1) {
    const c = v + w * x
    return s => { const e = Math.exp(-w * s); return [(x + c * s) * e, (c - w * (x + c * s)) * e] }
  }
  const d = damping * w, wd = w * Math.sqrt(1 - damping * damping), c = (v + d * x) / wd
  return s => {
    const e = Math.exp(-d * s), cos = Math.cos(wd * s), sin = Math.sin(wd * s)
    return [e * (x * cos + c * sin), e * ((c * wd - d * x) * cos - (x * wd + d * c) * sin)]
  }
}
/** How much further something let go at `v` px/s would travel, as a scroll does: decides where a flick was going. */
export const project = (v: number) => (v / 1000) * 499
/** Past its limit a thing follows the finger less and less, instead of stopping dead. */
export const rubber = (over: number, size: number) => (over * size * 0.55) / (size + 0.55 * Math.abs(over))

type Look = Partial<Record<'transform' | 'opacity' | 'clipPath' | 'translate' | 'scale' | 'filter', string>>
/** An element, and how it looks when the value is x (going at v per second). */
export type Part = [el: HTMLElement | null | undefined, look: (x: number, v: number) => Look]

/** One value that moves things: put in place by a finger, or sent to its target by a spring that keeps the speed. */
export class Mover {
  #x: number
  #run: { to: number; at: (s: number) => [number, number]; began: number; anims: Animation[]; done: (landed: boolean) => void } | null = null
  /** rest: how close to the target counts as arrived, in the units of the value */
  constructor(x: number, public parts: Part[] = [], private rest = 0.4) { this.#x = x }

  #now(): [number, number] {
    if (!this.#run) return [this.#x, 0]
    const ms = this.#run.anims[0]?.currentTime ?? performance.now() - this.#run.began // the animation's own clock: it starts a frame later than ours
    const [d, v] = this.#run.at(Number(ms) / 1000)
    return [this.#run.to + d, v]
  }
  get x() { return this.#now()[0] }
  get v() { return this.#now()[1] }
  get moving() { return !!this.#run }

  #paint(x: number, v = 0) { for (const [el, look] of this.parts) if (el) Object.assign(el.style, look(x, v)) }
  #halt() { const r = this.#run; this.#run = null; if (r) { r.anims.forEach(a => a.cancel()); r.done(false) } }

  /** At x, now: whatever was running stops there. v: only for how it looks. */
  set(x: number, v = 0) { this.#x = x; this.#paint(x, v); this.#halt() }

  /** To its target. True when it lands, false when something else took over on the way. */
  to(to: number, { v = this.v, from = this.x, ...how }: Spring & { v?: number; from?: number } = {}): Promise<boolean> {
    if (reduce || document.hidden) { this.set(to); return Promise.resolve(true) }
    const at = spring(from - to, v, how), frames: [number, number][] = []
    let s = 0
    for (; s < 1.6; s += 1 / 60) {
      const [d, speed] = at(s)
      frames.push([to + d, speed])
      if (Math.abs(d) < this.rest && Math.abs(speed) < this.rest * 12) break
    }
    frames.push([to, 0])
    const anims: Animation[] = []
    for (const [el, look] of this.parts) if (el) anims.push(el.animate(frames.map(([x, v]) => look(x, v)), { duration: s * 1000, easing: 'linear' }))
    this.#halt()
    this.#x = to
    this.#paint(to) // under the animation: what stays when it ends
    return new Promise(done => {
      const run = this.#run = { to, at, began: performance.now(), anims, done }
      const land = () => { if (this.#run === run) { this.#run = null; done(true) } }
      if (anims.length) anims[0].onfinish = land
      else setTimeout(land, s * 1000)
    })
  }
  /** Stops, and leaves no trace on the elements. */
  clear() {
    this.#halt()
    for (const [el, look] of this.parts) if (el) for (const k of Object.keys(look(this.#x, 0))) el.style[k as 'transform'] = ''
  }
}

// ---- the finger
const SLOP = 9
/** Things with a drag of their own, which no gesture around them may take. */
const OWN = { y: 'input[type="range"], canvas, .xterm, .u-over, [role="dialog"], [data-own]', x: '' }
OWN.x = OWN.y + ', input[role="switch"], .seg'
/** Something between the finger and the node still has room to scroll that way. */
function scrolls(el: Element | null, node: Element, axis: 'x' | 'y', dir: number) {
  for (; el && el !== node; el = el.parentElement) {
    const [size, room, at] = axis === 'x' ? [el.clientWidth, el.scrollWidth, el.scrollLeft] : [el.clientHeight, el.scrollHeight, el.scrollTop]
    if (room <= size + 1 || !/auto|scroll/.test(getComputedStyle(el)[axis === 'x' ? 'overflowX' : 'overflowY'])) continue
    if (dir > 0 ? at > 0 : at < room - size - 1) return true
  }
  return false
}

export type Drag = {
  axis: 'x' | 'y'
  /** Asked once, when the finger has shown where it goes (1: right or down). */
  can: (dir: 1 | -1, at: Touch | MouseEvent) => boolean
  start?: () => void
  move: (d: number) => void
  /** v: px per second. lost: the system or a second finger took over, nothing was decided. */
  end: (d: number, v: number, lost: boolean) => void
  mouse?: boolean
}
/** A drag along one axis. It follows from the first pixels, leaves scrolling and the other axis alone, and yields to whatever inside took the finger first. */
export function drag(node: HTMLElement, h: Drag) {
  const main = (p: Touch | MouseEvent) => (h.axis === 'x' ? p.clientX : p.clientY)
  let state: 'idle' | 'wait' | 'on' = 'idle'
  let x = 0, y = 0, from = 0, trail: [number, number][] = [], target: Element | null = null
  const begin = (p: Touch | MouseEvent, el: Element) => { const own = el.closest(OWN[h.axis]); state = own && own !== node && node.contains(own) ? 'idle' : 'wait'; x = p.clientX; y = p.clientY; target = el }
  const step = (p: Touch | MouseEvent, e: Event) => {
    if (state === 'idle') return
    if (state === 'wait') {
      if (e.defaultPrevented) { state = 'idle'; return }
      const dx = p.clientX - x, dy = p.clientY - y
      if (Math.hypot(dx, dy) < SLOP) return
      const d = h.axis === 'x' ? dx : dy, dir = d > 0 ? 1 : -1
      if (Math.abs(d) < Math.abs(h.axis === 'x' ? dy : dx) * 1.2 || scrolls(target, node, h.axis, dir) || !h.can(dir, p)) { state = 'idle'; return }
      state = 'on'
      from = main(p) // no jump
      trail = []
      h.start?.()
    }
    if (e.cancelable) e.preventDefault()
    trail.push([main(p), e.timeStamp])
    if (trail.length > 6) trail.shift()
    h.move(main(p) - from)
  }
  const finish = (at: number, lost: boolean) => {
    if (state !== 'on') { state = 'idle'; return }
    state = 'idle'
    const last = trail[trail.length - 1], first = trail.find(p => at - p[1] < 100)
    const v = first && last[1] > first[1] ? ((last[0] - first[0]) / (last[1] - first[1])) * 1000 : 0
    h.end(last[0] - from, lost ? 0 : v, lost)
  }
  const tmove = (e: TouchEvent) => step(e.touches[0], e)
  const tend = (e: TouchEvent) => finish(e.timeStamp, e.type !== 'touchend')
  // what was touched can be redrawn meanwhile (a list, a picture): its events still reach it, but no longer climb up to here, and the drag would stay half way
  const orphan = (e: TouchEvent) => { if (!node.contains(e.target as Node)) (e.type === 'touchmove' ? tmove : tend)(e) }
  let touch = new AbortController()
  const tstart = (e: TouchEvent) => {
    if (e.touches.length > 1) return finish(e.timeStamp, true)
    touch.abort(); touch = new AbortController()
    for (const k of ['touchmove', 'touchend', 'touchcancel']) e.target!.addEventListener(k, orphan as EventListener, { passive: false, signal: touch.signal })
    begin(e.touches[0], e.target as Element)
  }
  node.addEventListener('touchstart', tstart, { passive: true })
  node.addEventListener('touchmove', tmove, { passive: false })
  node.addEventListener('touchend', tend)
  node.addEventListener('touchcancel', tend)
  const mmove = (e: PointerEvent) => step(e, e)
  const mup = (e: PointerEvent) => {
    removeEventListener('pointermove', mmove); removeEventListener('pointerup', mup)
    const dragged = state === 'on'
    finish(e.timeStamp, false)
    if (dragged) { // a drag is not a click on what it started from
      const no = (c: Event) => { c.preventDefault(); c.stopPropagation() }
      addEventListener('click', no, { capture: true, once: true }); setTimeout(() => removeEventListener('click', no, true))
    }
  }
  const mdown = (e: PointerEvent) => {
    if (e.pointerType !== 'mouse' || e.button) return
    begin(e, e.target as Element)
    addEventListener('pointermove', mmove); addEventListener('pointerup', mup)
  }
  if (h.mouse) node.addEventListener('pointerdown', mdown)
  return () => {
    touch.abort()
    node.removeEventListener('touchstart', tstart); node.removeEventListener('touchmove', tmove)
    node.removeEventListener('touchend', tend); node.removeEventListener('touchcancel', tend)
    node.removeEventListener('pointerdown', mdown); removeEventListener('pointermove', mmove); removeEventListener('pointerup', mup)
  }
}

/** A tick under the finger where the phone has one to give (Android). */
export const tick = (ms = 8) => { try { navigator.vibrate?.(ms) } catch { /* not before the first touch */ } }

// ---- ready-made movements
/** "No", the way iOS says it. */
export function shake(el: HTMLElement | null | undefined) {
  tick(30)
  if (!reduce) el?.animate({ translate: [0, -13, 12, -9, 7, -4, 2, 0].map(x => `${x}px 0`) }, { duration: 480, easing: 'ease-out' })
}
/** Dismissal of a floating layer: shorter than its entrance, starting fast (never ease-in: the eye is on it at that moment); only a fade with reduced motion.
    It scales toward the element's own transform-origin, so a menu shrinks back into the button that opened it. */
export function leave(_node: Element, { scale = 0.96, y = 0, duration = 160 } = {}) {
  return {
    duration,
    easing: cubicOut,
    css: (t: number) => reduce ? `opacity: ${t}` : `opacity: ${t}; transform: translateY(${(1 - t) * y}px) scale(${scale + (1 - scale) * t})`,
  }
}

/** A row of choices with one drop of glass on the current one (.seg, the tab bar). It glides to a new choice, stretching as it goes,
    and a finger can carry it: what is under it on release is chosen. */
export function seg(node: HTMLElement) {
  const lens = document.createElement('i')
  lens.className = 'lens'
  lens.ariaHidden = 'true'
  node.prepend(lens)
  const stretch = (v: number) => Math.min(0.3, Math.abs(v) / 3600)
  const mover = new Mover(0, [[lens, (x, v) => ({ transform: `translateX(${x.toFixed(2)}px) scale(${(1 + stretch(v)).toFixed(3)}, ${(1 - stretch(v) * 0.45).toFixed(3)})` })]])
  const items = () => [...node.children].filter((c): c is HTMLElement => c !== lens && (c as HTMLElement).offsetWidth > 0)
  const chosen = () => items().find(c => c.matches('[aria-pressed="true"], [aria-selected="true"], [aria-current="page"]'))
  // too long to fit: a finger scrolls it, and carries only the drop. Not from scrollWidth, which the drop itself can stretch
  const long = () => { const all = items(), last = all[all.length - 1]; return !!last && last.offsetLeft + last.offsetWidth > node.clientWidth + 1 }
  const centre = (b: HTMLElement, still = false) => { if (long()) node.scrollTo({ left: b.offsetLeft - (node.clientWidth - b.offsetWidth) / 2, behavior: still || reduce ? 'auto' : 'smooth' }) }
  let placed = false, carried = false
  const place = (still = false) => {
    const b = chosen()
    node.classList.toggle('lensed', !!b)
    node.style.touchAction = long() ? '' : 'pan-y' // before the finger comes: at its touch it is too late, and the browser takes the drag for itself
    if (!b || carried) { if (!b) placed = false; return }
    lens.style.width = `${b.offsetWidth}px`
    centre(b, !placed || still)
    if (placed && !still) mover.to(b.offsetLeft, { response: 0.4, damping: 0.86 })
    else { placed = true; mover.set(b.offsetLeft) } // the first time it is simply there
  }
  place()
  let was = chosen()
  const mo = new MutationObserver(() => { watch(); const b = chosen(); if (b !== was) { was = b; place() } })
  mo.observe(node, { subtree: true, childList: true, attributes: true, attributeFilter: ['aria-pressed', 'aria-selected', 'aria-current'] })
  let width = node.offsetWidth
  const ro = new ResizeObserver(() => { const w = node.offsetWidth; place(w !== width || !mover.moving); width = w }) // web font arriving, labels changing, the control wrapping
  const watch = () => { for (const c of node.children) if (c !== lens) ro.observe(c) } // a row as wide as the page keeps its width when its labels change theirs
  ro.observe(node)
  watch()

  let from = 0, over: HTMLElement | null = null // the item under the finger, lit as the chosen one (data-over)
  const light = (it: HTMLElement | null) => { over?.removeAttribute('data-over'); over = it; it?.setAttribute('data-over', '') }
  // carried, it lies under the finger; what still parts them (it was elsewhere, or it takes another width) closes in a moment
  let at = 0, gap = 0, since = 0, last = 0, speed = 0
  const follow = (t: number) => {
    if (!carried) return
    const x = at + gap * Math.exp(Math.min(0, since - t) / 45)
    speed += (((x - mover.x) / Math.max(1, t - last)) * 1000 - speed) * 0.3
    last = t
    mover.set(x, speed)
    requestAnimationFrame(follow)
  }
  const off = drag(node, {
    axis: 'x', mouse: true,
    can: (_, at) => { from = at.clientX; return placed && (!long() || at instanceof MouseEvent || !!chosen()?.contains(at.target as Node)) },
    start: () => { carried = true; speed = 0; node.classList.add('carried'); requestAnimationFrame(follow) },
    move: d => {
      const r = node.getBoundingClientRect(), all = items().filter(c => !(c as HTMLButtonElement).disabled), end = all[all.length - 1]
      const x = (from + d - r.left) * (node.offsetWidth / r.width) + node.scrollLeft // the tab bar can be drawn smaller than it is
      const it = all.reduce((a, b) => (Math.abs(b.offsetLeft + b.offsetWidth / 2 - x) < Math.abs(a.offsetLeft + a.offsetWidth / 2 - x) ? b : a))
      at = Math.min(end.offsetLeft + end.offsetWidth - it.offsetWidth, Math.max(all[0].offsetLeft, x - it.offsetWidth / 2))
      if (it !== over) {
        if (over) tick(5)
        light(it)
        gap = mover.x - at; since = performance.now()
        lens.style.width = `${it.offsetWidth}px`
        if (it.offsetLeft < node.scrollLeft || it.offsetLeft + it.offsetWidth > node.scrollLeft + node.clientWidth) centre(it)
      }
    },
    end: (_d, _v, lost) => {
      const it = over
      light(null)
      carried = false
      node.classList.remove('carried')
      if (!lost && it && it !== chosen()) it.click()
      requestAnimationFrame(() => { if (!carried) place() }) // on the choice; a refused one leaves it where it was
    },
  })
  return { destroy() { off(); mo.disconnect(); ro.disconnect(); mover.clear(); lens.remove() } }
}
