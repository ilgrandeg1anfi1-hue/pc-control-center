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
/** How much more along its own axis than across it a finger must go: a slanted scroll is still a scroll. */
const STRAIGHT = 1.7
/** Things with a drag of their own, which no gesture around them may take. */
const OWN = { y: 'input[type="range"], canvas:not([data-free]), .xterm, .u-over, [role="dialog"], [data-own]', x: '' }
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
  move: (d: number, at: Touch | MouseEvent) => void
  /** v: px per second. lost: the system or a second finger took over, nothing was decided. */
  end: (d: number, v: number, lost: boolean) => void
  mouse?: boolean
}
/** A drag is not a click on what it started from: the one the browser is about to send is lost. */
function swallow() {
  const no = (c: Event) => { c.preventDefault(); c.stopPropagation() }
  addEventListener('click', no, { capture: true, once: true }); setTimeout(() => removeEventListener('click', no, true))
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
      if (Math.abs(d) < Math.abs(h.axis === 'x' ? dy : dx) * STRAIGHT || scrolls(target, node, h.axis, dir) || !h.can(dir, p)) { state = 'idle'; return }
      state = 'on'
      from = main(p) // no jump
      trail = []
      h.start?.()
    }
    if (e.cancelable) e.preventDefault()
    trail.push([main(p), e.timeStamp])
    if (trail.length > 6) trail.shift()
    h.move(main(p) - from, p)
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
    if (dragged) swallow()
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
    and a finger can carry it: what is under it on release is chosen.
    keys: groups of keys on a page that does not scroll (the remote desktop), in a row, a column or a grid. There the drop comes up under the finger as it
    lands and follows it: the key it is let go on is pressed, and far from the group none is. Then it lies on the chosen one ('pick') or goes ('press').
    A key with data-hold is down for as long as the finger is, so the drop does not leave it: it only leans. */
/** A row that scrolls sideways fades on the side where there is more of it. */
export function fades(node: HTMLElement) {
  const set = () => {
    const last = node.lastElementChild, box = node.getBoundingClientRect()
    const l = node.scrollLeft > 2, r = !!last && last.getBoundingClientRect().right - box.right > 2
    const mask = l || r ? `linear-gradient(90deg, ${l ? 'transparent, #000 32px' : '#000'}, ${r ? '#000 calc(100% - 44px), transparent' : '#000'})` : ''
    node.style.webkitMaskImage = node.style.maskImage = mask
  }
  const ro = new ResizeObserver(set), mo = new MutationObserver(() => { see(); set() })
  const see = () => { ro.observe(node); for (const c of node.children) ro.observe(c) }
  see()
  mo.observe(node, { childList: true })
  node.addEventListener('scroll', set, { passive: true })
  return { destroy() { ro.disconnect(); mo.disconnect(); node.removeEventListener('scroll', set) } }
}

export function seg(node: HTMLElement, keys?: 'pick' | 'press') {
  const faded = keys ? null : fades(node)
  const lens = document.createElement('i')
  lens.className = 'lens'
  lens.ariaHidden = 'true'
  node.prepend(lens)
  const stretch = (v: number) => Math.min(0.3, Math.abs(v) / 3600)
  // the place goes in translate: in transform, the swelling of app.css (scale) would enlarge it too, and the drop would lie further on than the finger
  const look = (x: number, y: number, vx: number, vy: number) => {
    const a = stretch(vx), b = stretch(vy)
    return { translate: `${x.toFixed(2)}px ${y.toFixed(2)}px`, transform: `scale(${(1 + a - b * 0.45).toFixed(3)}, ${(1 + b - a * 0.45).toFixed(3)})` }
  }
  // one spring takes it along the line from where it is (1) to where it goes (0), in any direction
  let from = { x: 0, y: 0 }, goal = from, vx = 0, vy = 0 // vx, vy: the speed the finger gives it
  const mover = new Mover(0, [[lens, (k, v) => { const x = from.x - goal.x, y = from.y - goal.y; return look(goal.x + x * k, goal.y + y * k, x * v, y * v) }]], 0.002)
  const where = () => { const k = mover.x; return { x: goal.x + (from.x - goal.x) * k, y: goal.y + (from.y - goal.y) * k } }
  const sit = (x: number, y: number) => { from = goal = { x, y }; mover.set(0); Object.assign(lens.style, look(x, y, vx, vy)) }
  const go = (x: number, y: number) => {
    const p = where(), v = mover.v, sx = vx + (from.x - goal.x) * v, sy = vy + (from.y - goal.y) * v, dx = p.x - x, dy = p.y - y, far = dx * dx + dy * dy
    vx = vy = 0
    if (far < 0.25) return sit(x, y)
    from = p; goal = { x, y }
    mover.to(0, { from: 1, v: (sx * dx + sy * dy) / far, response: 0.4, damping: 0.86 })
  }
  const items = () => ([...(keys ? node.querySelectorAll('button') : node.children)] as HTMLElement[]).filter(c => c !== lens && c.offsetWidth > 0)
  /** Its place in the group, also when something stands between the two. */
  const box = (it: HTMLElement) => {
    let x = 0, y = 0
    for (let e: Element | null = it; e && e !== node; e = (e as HTMLElement).offsetParent) { x += (e as HTMLElement).offsetLeft; y += (e as HTMLElement).offsetTop }
    return { it, x, y, w: it.offsetWidth, h: it.offsetHeight }
  }
  let on: HTMLElement | null = null // what it lies on
  const fit = (it: HTMLElement) => { const b = box(on = it); lens.style.width = `${b.w}px`; lens.style.height = `${b.h}px`; return b }
  const chosen = () => keys === 'press' ? undefined : items().find(c => c.matches('[aria-pressed="true"], [aria-selected="true"], [aria-current="page"]'))
  // too long to fit: a finger scrolls it, and carries only the drop. Not from scrollWidth, which the drop itself can stretch
  const long = () => { const all = items(), last = all[all.length - 1]; return !keys && !!last && last.offsetLeft + last.offsetWidth > node.clientWidth + 1 }
  const centre = (b: HTMLElement, still = false) => { if (long()) node.scrollTo({ left: b.offsetLeft - (node.clientWidth - b.offsetWidth) / 2, behavior: still || reduce ? 'auto' : 'smooth' }) }
  let placed = false, carried = false
  let held: { id: number; key: HTMLElement; x: number; y: number; t: number } | null = null // the finger on a key
  const lay = (it: HTMLElement, still = false) => {
    const b = fit(it)
    if (placed && !still) go(b.x, b.y)
    else { placed = true; vx = vy = 0; sit(b.x, b.y) } // the first time it is simply there
  }
  const place = (still = false) => {
    if (held?.key.isConnected) return
    const c = chosen()
    node.classList.toggle('lensed', !!c)
    if (!keys) node.style.touchAction = long() ? '' : 'pan-y' // before the finger comes: at its touch it is too late, and the browser takes the drag for itself
    if (!c) { placed = false; if (still && on?.isConnected) { const b = box(on); sit(b.x, b.y) } } // while it fades, what it lies on can move
    if (!c || carried) return
    centre(c, !placed || still)
    lay(c, still)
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

  let over: HTMLElement | null = null // the item under the finger, lit as the chosen one (data-over)
  const light = (it: HTMLElement | null) => { over?.removeAttribute('data-over'); over = it; it?.setAttribute('data-over', '') }
  // carried, it lies under the finger; what still parts them (it was elsewhere, or it takes another width) closes in a moment
  let at = goal, gap = goal, since = 0, last = 0
  const follow = (t: number) => {
    if (!carried) return
    const k = Math.exp(Math.min(0, since - t) / 45), x = at.x + gap.x * k, y = at.y + gap.y * k, p = where(), ms = Math.max(1, t - last)
    vx += (((x - p.x) / ms) * 1000 - vx) * 0.3
    vy += (((y - p.y) / ms) * 1000 - vy) * 0.3
    last = t
    sit(x, y)
    requestAnimationFrame(follow)
  }
  const take = () => { light(null); carried = true; vx = vy = 0; node.classList.add('carried'); requestAnimationFrame(follow) }
  const carry = (p: Touch | MouseEvent) => {
    const r = node.getBoundingClientRect(), z = node.offsetWidth / r.width // a panel coming in is drawn smaller than it is
    const holds = held?.key.matches('[data-hold]')
    if (held && !holds) {
      const away = Math.max(r.left - p.clientX, p.clientX - r.right, r.top - p.clientY, p.clientY - r.bottom) > 56
      node.classList.toggle('lensed', !away)
      if (away) return light(null)
    }
    const all = (holds ? [held!.key] : items().filter(c => !c.matches(':disabled, [data-hold]'))).map(box), one = held && all.length === 1 && all[0]
    if (!all.length) return
    // alone, it leans from its place, wherever it was touched
    const x = one ? one.x + one.w / 2 + p.clientX - held!.x : (p.clientX - r.left) * z + node.scrollLeft
    const y = one ? one.y + one.h / 2 + p.clientY - held!.y : (p.clientY - r.top) * z + node.scrollTop
    const off = (b: typeof all[0]) => Math.hypot(b.x + b.w / 2 - x, b.y + b.h / 2 - y), to = all.reduce((a, b) => (off(b) < off(a) ? b : a))
    const lim = (n: number, a: number[], b: number[]) => { const c = Math.min(Math.max(...b), Math.max(Math.min(...a), n)); return keys ? c + rubber(n - c, 14) : c }
    at = { x: lim(x - to.w / 2, all.map(b => b.x), all.map(b => b.x + b.w - to.w)), y: lim(y - to.h / 2, all.map(b => b.y), all.map(b => b.y + b.h - to.h)) }
    if (to.it === over) return
    if (over) tick(5)
    light(to.it)
    const now = where()
    gap = { x: now.x - at.x, y: now.y - at.y }; since = performance.now()
    fit(to.it)
    if (to.x < node.scrollLeft || to.x + to.w > node.scrollLeft + node.clientWidth) centre(to.it)
  }
  /** The finger is gone: the item it leaves the drop on. */
  const leave = () => { const it = over?.isConnected ? over : null; light(null); carried = false; node.classList.remove('carried'); return it }

  let off: () => void
  if (!keys) off = drag(node, {
    axis: 'x', mouse: true,
    can: (_, at) => placed && (!long() || at instanceof MouseEvent || !!chosen()?.contains(at.target as Node)),
    start: take,
    move: (_, p) => carry(p),
    end: (_d, _v, lost) => {
      const it = leave()
      if (!lost && it && it !== chosen()) it.click()
      requestAnimationFrame(() => { if (!carried) place() }) // on the choice; a refused one leaves it where it was
    },
  })
  else {
    // the finger is known by its number: another one can be on the touchpad meanwhile
    const ways = ['pointermove', 'pointerup', 'pointercancel'] as const
    let late: (() => void) | null = null // what this touch does, when it is not a tap of the browser
    let quick = false // it was a tap, and the browser sends its click: not when another finger is on the page
    const down = (e: PointerEvent) => {
      const key = items().find(c => c.contains(e.target as Node))
      if (held && !held.key.isConnected) up() // its key was taken away from under the finger
      if (!key || key.matches(':disabled') || e.button) return
      if (held) { // a second finger on another key: the drop stays with the first, and no click of the browser comes
        if (e.pointerType === 'touch' && !key.matches('[data-hold]')) key.addEventListener('pointerup', u => {
          if (u.pointerId === e.pointerId && Math.hypot(u.clientX - e.clientX, u.clientY - e.clientY) < 24) { quick = false; late = () => key.click() }
        }, { once: true })
        return
      }
      late = null
      quick = e.isPrimary
      if (keys === 'press') placed = +getComputedStyle(lens).opacity > 0.1 // still fading on the last key, it comes from there
      light(key)
      lay(key)
      held = { id: e.pointerId, key, x: e.clientX, y: e.clientY, t: e.timeStamp }
      node.classList.add('lensed', 'held')
      for (const k of ways) addEventListener(k, next)
    }
    const next = (e: PointerEvent) => {
      if (e.pointerId !== held?.id) return
      const { key, x, y, t } = held, holds = key.matches('[data-hold]')
      if (e.type === 'pointermove') {
        if (!carried) {
          if (Math.hypot(e.clientX - x, e.clientY - y) < SLOP) return
          take()
          if (!holds) key.dispatchEvent(new PointerEvent('pointercancel')) // it is no longer the one pressed: it must not begin to repeat
        }
        return carry(e)
      }
      const slid = carried, it = up()
      if (it) lay(it)
      // after a slide, or a while, the browser has no click, or one for the wrong key
      const press = () => { if (it && !holds && e.type === 'pointerup' && (!slid || it !== chosen())) it.click() }
      if (!slid && e.timeStamp - t < 350) { if (e.pointerType === 'touch') late = press; return void setTimeout(place, 300) } // a tap: its click is on the way
      quick = false
      if (e.pointerType === 'touch') late = press // in the touchend that follows: there iOS still opens its keyboard
      else { press(); swallow() }
      setTimeout(place)
    }
    const up = () => {
      for (const k of ways) removeEventListener(k, next)
      held = null
      node.classList.remove('held')
      if (keys === 'press') node.classList.remove('lensed')
      return leave()
    }
    const end = (e: TouchEvent) => { const f = quick && !e.touches.length ? null : late; late = null; if (f) { if (e.cancelable) e.preventDefault(); f() } }
    node.classList.add('liquid')
    node.addEventListener('pointerdown', down)
    node.addEventListener('touchend', end)
    off = () => { up(); node.removeEventListener('pointerdown', down); node.removeEventListener('touchend', end) }
  }
  return {
    update(k?: 'pick' | 'press') { keys = k; was = chosen(); place() },
    destroy() { off(); faded?.destroy(); mo.disconnect(); ro.disconnect(); mover.clear(); lens.remove() },
  }
}
