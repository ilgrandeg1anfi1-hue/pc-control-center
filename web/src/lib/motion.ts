// Motion helpers for what CSS cannot reach: Svelte transitions and tweens ignore the prefers-reduced-motion media rule.
import { cubicOut } from 'svelte/easing'

export const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches

/** Dismissal of a floating layer: shorter than its entrance, starting fast (never ease-in: the eye is on it at that moment); only a fade with reduced motion.
    It scales toward the element's own transform-origin, so a menu shrinks back into the button that opened it. */
export function leave(_node: Element, { scale = 0.96, y = 0, duration = 160 } = {}) {
  return {
    duration,
    easing: cubicOut,
    css: (t: number) => reduce ? `opacity: ${t}` : `opacity: ${t}; transform: translateY(${(1 - t) * y}px) scale(${scale + (1 - scale) * t})`,
  }
}

/** Segmented control (.seg): one raised capsule glides to the new choice instead of blinking there, like the sidebar lens.
    The capsule is the control's own ::before, placed from the selected button; until it is placed the button paints itself. */
export function seg(node: HTMLElement) {
  let ready = false
  const place = () => {
    const b = node.querySelector<HTMLElement>(':scope > [aria-pressed="true"], :scope > [aria-selected="true"]')
    node.classList.toggle('lensed', !!b)
    if (!b) return
    node.style.setProperty('--lx', `${b.offsetLeft}px`)
    node.style.setProperty('--lw', `${b.offsetWidth}px`)
    // first placement without motion: the capsule is simply there when the page opens
    if (!ready) { ready = true; requestAnimationFrame(() => node.classList.add('ready')) }
  }
  place()
  const mo = new MutationObserver(place)
  mo.observe(node, { subtree: true, childList: true, attributes: true, attributeFilter: ['aria-pressed', 'aria-selected'] })
  const ro = new ResizeObserver(place) // web font arriving, labels changing, the control wrapping
  ro.observe(node)
  return { destroy() { mo.disconnect(); ro.disconnect() } }
}
