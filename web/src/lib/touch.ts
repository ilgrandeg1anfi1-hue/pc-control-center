// What every control does under a finger, in one place: the size of its press and the light on it, switches that can be carried, sliders that fill.
import { tick } from './motion'

addEventListener('pointerdown', e => {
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
