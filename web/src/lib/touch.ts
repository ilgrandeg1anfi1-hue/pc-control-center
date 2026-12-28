// What every control does under a finger, in one place: the size of its press and the light on it, switches that can be carried, sliders that fill.
import { mount, unmount } from 'svelte'
import Icon from './Icon.svelte'
import { drag, FLICK, Mover, project, rubber, tick, type Part } from './motion'

/** Where the last press was: what it opens grows from there. */
let press = { x: 0, y: 0, at: -1e9, finger: false }
export const pressed = () => (performance.now() - press.at < 1500 ? { x: press.x, y: press.y } : null)

addEventListener('pointerdown', e => {
  press = { x: e.clientX, y: e.clientY, at: performance.now(), finger: e.pointerType !== 'mouse' }
  const at = e.target as Element, el = at.closest?.<HTMLElement>('button, .btn, a')
  if (el) {
    const r = el.getBoundingClientRect(), s = el.style
    s.setProperty('--px', `${Math.round(e.clientX - r.left)}px`)
    s.setProperty('--py', `${Math.round(e.clientY - r.top)}px`)
    s.setProperty('--ps', Math.max(0.88, 1 - 7 / Math.max(r.width, r.height, 1)).toFixed(3)) // about the same few pixels on every size
  }
  const sw = at.closest?.<HTMLInputElement>('input[role="switch"]')
  if (sw && !sw.disabled && !e.button) carry(sw, e)
}, { capture: true, passive: true })
// Android opens the browser's own menu on a link held down: the app's links are buttons. The right button of a mouse keeps it
addEventListener('contextmenu', e => { if (press.finger && (e.target as Element).closest?.('button, label, a[href^="/"]')) e.preventDefault() })

/** A switch follows the finger, and stays where it is let go. A simple tap is left to the browser. */
function carry(sw: HTMLInputElement, e: PointerEvent) {
  const was = sw.checked, x = e.clientX, stop = new AbortController()
  let k = was ? 1 : 0, moved = false
  const on = (type: string, f: (e: PointerEvent) => void) => addEventListener(type as 'pointermove', f, { signal: stop.signal })
  on('pointermove', m => {
    if (m.pointerId !== e.pointerId || (!moved && Math.abs(m.clientX - x) < 5)) return
    moved = true
    sw.classList.add('carried')
    const next = Math.min(1, Math.max(0, (was ? 1 : 0) + (m.clientX - x) / 23))
    if (next > 0.5 !== k > 0.5) tick()
    k = next
    sw.style.setProperty('--k', String(k))
  })
  const end = (u: PointerEvent) => {
    if (u.pointerId !== e.pointerId) return
    stop.abort()
    sw.classList.remove('carried')
    sw.style.removeProperty('--k')
    if (!moved) return
    if (u.type === 'pointerup' && k > 0.5 !== was) sw.click()
    // after a drag some browsers send a click of their own, which would turn it back
    const no = (c: Event) => { if (c.target === sw || (c.target as Element).contains?.(sw)) { c.preventDefault(); c.stopPropagation() } }
    addEventListener('click', no, true)
    setTimeout(() => removeEventListener('click', no, true), 60)
  }
  on('pointerup', end)
  on('pointercancel', end)
}
addEventListener('change', e => { if ((e.target as Element).matches?.('input[role="switch"], input[type="checkbox"]')) tick() })

/** The part of a slider before its knob. Give it the value, so it follows changes that come from elsewhere too. */
export function fill(node: HTMLInputElement, _value?: unknown) {
  // the knob never goes past the ends: its centre runs on the width less its own
  const set = () => { const k = (Number(node.value) - Number(node.min || 0)) / ((Number(node.max || 100) - Number(node.min || 0)) || 1); node.style.setProperty('--fill', `calc(18px + (100% - 36px) * ${k.toFixed(4)})`) }
  requestAnimationFrame(set) // after the value has been set too
  node.addEventListener('input', set)
  return { update: () => { requestAnimationFrame(set) }, destroy: () => node.removeEventListener('input', set) }
}

/** A long press (or the right button): runs what a "…" button nearby does too. The click that would follow is not one. */
export function hold(node: HTMLElement, run: (at: { x: number; y: number }) => void) {
  let timer = 0, x = 0, y = 0, fired = false, finger = false
  const go = () => { fired = true; tick(12); run({ x, y }) }
  const down = (e: PointerEvent) => {
    clearTimeout(timer); fired = false
    finger = e.pointerType !== 'mouse'
    x = e.clientX; y = e.clientY
    if (finger && e.isPrimary && !(e.target as Element).closest('button.icon, input')) timer = window.setTimeout(go, 420)
  }
  const move = (e: PointerEvent) => { if (Math.hypot(e.clientX - x, e.clientY - y) > 9) clearTimeout(timer) }
  const up = () => clearTimeout(timer)
  const menu = (e: MouseEvent) => {
    if ((e.target as Element).closest('input')) return
    e.preventDefault()
    if (!finger) { x = e.clientX; y = e.clientY; run({ x, y }) }
  }
  const click = (e: Event) => { if (fired) { fired = false; e.preventDefault(); e.stopPropagation() } }
  const still = (e: TouchEvent) => { if (fired && e.cancelable) e.preventDefault() } // the finger now chooses in the menu: the page stays
  node.addEventListener('pointerdown', down); node.addEventListener('pointermove', move); node.addEventListener('pointerup', up); node.addEventListener('pointercancel', up)
  node.addEventListener('contextmenu', menu); node.addEventListener('click', click, true); node.addEventListener('touchmove', still, { passive: false })
  return { update: (f: typeof run) => { run = f }, destroy() {
    up()
    node.removeEventListener('pointerdown', down); node.removeEventListener('pointermove', move); node.removeEventListener('pointerup', up); node.removeEventListener('pointercancel', up)
    node.removeEventListener('contextmenu', menu); node.removeEventListener('click', click, true); node.removeEventListener('touchmove', still)
  } }
}

export type Act = { label: string; icon: string; color: string; run: () => void }
let shut: (() => void) | null = null // the row left open, one at a time
/** A row pulled to the left shows what can be done with it; pulled far, the last one is done at once. For fingers only: the same is in its menu. */
export function swipe(node: HTMLElement, acts: () => Act[]) {
  const W = 66
  let box: HTMLElement | null = null, icons: Record<string, unknown>[] = [], list: Act[] = [], held = 0, far = false
  const width = () => list.length * W + 6
  let row = new Mover(0)
  const clean = () => { row.clear(); icons.forEach(i => unmount(i)); icons = []; box?.remove(); box = null; if (shut === close) shut = null; removeEventListener('pointerdown', outside, true) }
  const close = async () => {
    if (shut === close) shut = null
    removeEventListener('pointerdown', outside, true)
    if (await row.to(0, { response: 0.36 })) clean()
  }
  const outside = (e: Event) => {
    if (box?.contains(e.target as Node)) return
    close()
    const no = (c: Event) => { c.preventDefault(); c.stopPropagation() } // this touch only closes it: what it landed on does nothing
    addEventListener('click', no, { capture: true, once: true })
    addEventListener('pointerdown', () => removeEventListener('click', no, true), { capture: true, once: true })
  }
  function build() {
    list = acts()
    box = document.createElement('div')
    box.className = 'acts'
    box.ariaHidden = 'true'
    const keys = list.map((a, i) => {
      const b = document.createElement('button')
      b.type = 'button'; b.tabIndex = -1; b.title = a.label
      b.style.setProperty('--c', a.color)
      b.onclick = e => { e.stopPropagation(); close(); a.run() }
      icons.push(mount(Icon, { target: b, props: { name: a.icon, size: 20, stroke: 2 } }))
      if (i === list.length - 1) b.style.flex = '1 0 auto'
      box!.append(b)
      return b
    })
    node.append(box)
    row = new Mover(0, [[node, x => ({ transform: `translateX(${x.toFixed(1)}px)` })], ...keys.map((b): Part => [b, x => { const k = Math.min(1, Math.max(0, -x / width())); return { scale: String(0.5 + 0.5 * k), opacity: String(k) } }])])
  }
  const off = drag(node, {
    axis: 'x',
    can: dir => (dir < 0 ? !!box || acts().length > 0 : !!box),
    start: () => {
      if (shut !== close) { shut?.(); if (!box) build(); shut = close; addEventListener('pointerdown', outside, true) }
      far = false; held = row.x; row.set(held)
    },
    move: d => {
      const x = held + d, now = -x > node.offsetWidth * 0.55
      if (now !== far) { far = now; tick(12) }
      box!.style.width = `${Math.max(width(), -x)}px`
      row.set(x > 0 ? rubber(x, 200) / 3 : x)
    },
    end: (d, v, lost) => {
      const x = held + d
      if (far && !lost) { const a = list[list.length - 1]; close(); a.run(); return }
      box!.style.width = `${width()}px`
      if (!lost && x + project(v) < -width() / 2) row.to(-width(), { v, ...FLICK })
      else close()
    },
  })
  return { update: (f: typeof acts) => { acts = f }, destroy() { off(); clean() } }
}
