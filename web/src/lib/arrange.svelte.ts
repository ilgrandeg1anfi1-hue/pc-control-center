// Movable blocks: a page is one or two columns of blocks, and the user moves each block to any slot of any column.
// The arrangement is kept per device and per column count (the phone upright and turned can each have their own).
import { tick } from 'svelte'

export type Layout = string[][]

/** Keeps the saved layout honest: unknown ids go, missing ones (a block added by an update) return where the default has them. */
function repair(saved: unknown, def: Layout): Layout {
  if (!Array.isArray(saved) || saved.length !== def.length) return def.map(c => [...c])
  const known = new Set(def.flat()), seen = new Set<string>()
  const out = saved.map(c => (Array.isArray(c) ? c : []).filter(id => typeof id === 'string' && known.has(id) && !seen.has(id) && seen.add(id)))
  def.forEach((c, i) => c.forEach(id => { if (!seen.has(id)) out[i].push(id) }))
  return out
}

export class Arrangement {
  editing = $state(false)
  dragging = $state<string | null>(null)
  #layouts = $state<Record<number, Layout>>({})

  constructor(private key: string, private defaults: Record<number, Layout>) {
    for (const n in defaults) {
      let saved: unknown = null
      try { saved = JSON.parse(localStorage.getItem(`arrange:${key}:${n}`) ?? 'null') } catch { /* a broken entry is ignored */ }
      this.#layouts[n] = repair(saved, defaults[n])
    }
  }

  layout(cols: number): Layout { return this.#layouts[cols] ?? this.#layouts[1] }

  #save(cols: number) { localStorage.setItem(`arrange:${this.key}:${cols}`, JSON.stringify(this.#layouts[cols])) }

  /** Every change goes through here: the blocks that shift glide from where they were (FLIP), the one in hand is left alone. */
  async #commit(cols: number, next: Layout, root: HTMLElement | null) {
    const before = new Map<string, DOMRect>()
    root?.querySelectorAll<HTMLElement>('[data-block]').forEach(el => before.set(el.dataset.block!, el.getBoundingClientRect()))
    this.#layouts[cols] = next
    this.#save(cols)
    await tick()
    if (!root || matchMedia('(prefers-reduced-motion: reduce)').matches) return
    root.querySelectorAll<HTMLElement>('[data-block]').forEach(el => {
      const id = el.dataset.block!, b = before.get(id)
      if (!b || id === this.dragging) return
      const a = el.getBoundingClientRect(), dx = b.left - a.left, dy = b.top - a.top
      if (Math.abs(dx) + Math.abs(dy) > 1) el.animate([{ transform: `translate(${dx}px, ${dy}px)` }, { transform: 'none' }], { duration: 340, easing: 'cubic-bezier(0.23, 1, 0.32, 1)' })
    })
  }

  /** Moves a block to column `col`, slot `at` (counted after taking it out). */
  move(cols: number, id: string, col: number, at: number, root: HTMLElement | null) {
    const next = this.layout(cols).map(c => c.filter(x => x !== id))
    next[col].splice(Math.max(0, Math.min(at, next[col].length)), 0, id)
    return this.#commit(cols, next, root)
  }

  /** Keyboard and buttons: one slot up or down, flowing from the end of a column into the next one. */
  step(cols: number, id: string, d: -1 | 1, root: HTMLElement | null) {
    const l = this.layout(cols), c = l.findIndex(x => x.includes(id)), i = l[c].indexOf(id)
    if (d < 0 && i > 0) return this.move(cols, id, c, i - 1, root)
    if (d > 0 && i < l[c].length - 1) return this.move(cols, id, c, i + 1, root)
    if (d < 0 && c > 0) return this.move(cols, id, c - 1, l[c - 1].length, root)
    if (d > 0 && c < l.length - 1) return this.move(cols, id, c + 1, 0, root)
  }

  reset(cols: number, root: HTMLElement | null) {
    return this.#commit(cols, this.defaults[cols].map(c => [...c]), root).then(() => localStorage.removeItem(`arrange:${this.key}:${cols}`))
  }

  /** Pointer drag from a block's handle (mouse, touch, pen). The block follows the finger; the others make room as it passes over them. */
  grab(e: PointerEvent, cols: number, id: string, root: HTMLElement) {
    if (e.button !== 0) return
    e.preventDefault()
    const find = () => root.querySelector<HTMLElement>(`[data-block="${CSS.escape(id)}"]`)
    let el = find()
    if (!el) return
    const r = el.getBoundingClientRect()
    const gx = e.clientX - r.left, gy = e.clientY - r.top
    let px = e.clientX, py = e.clientY, over: Element | null = null, busy = false, moved = false, raf = 0
    this.dragging = id
    navigator.vibrate?.(10)

    const frame = () => {
      if (!moved) { raf = requestAnimationFrame(frame); return } // pressed near an edge it would scroll, and carry the block, by itself
      // near the top or bottom edge the page scrolls, so a block can travel the whole page
      const edge = 72, v = py < edge ? -(edge - py) / 4 : py > innerHeight - edge ? (py - innerHeight + edge) / 4 : 0
      if (v) scrollBy(0, v)
      el = find()
      if (el) {
        el.style.transform = ''
        const b = el.getBoundingClientRect()
        el.style.transform = `translate(${px - gx - b.left}px, ${py - gy - b.top}px)`
      }
      if (!busy) {
        const hit = document.elementsFromPoint(px, py)
        const block = hit.find(n => n instanceof HTMLElement && n.dataset.block && n.dataset.block !== id && root.contains(n)) as HTMLElement | undefined
        const col = hit.find(n => n instanceof HTMLElement && n.dataset.col != null && root.contains(n)) as HTMLElement | undefined
        // a block that just moved out of the way must be left before it can trigger again, or two blocks swap back and forth
        const target = block ?? col ?? null
        if (target !== over) {
          over = target
          const l = this.layout(cols)
          let to: [number, number] | null = null
          if (block) { const c = l.findIndex(x => x.includes(block.dataset.block!)); to = [c, l[c].indexOf(block.dataset.block!)] }
          else if (col) {
            // the column itself is hit through gaps and through the held block's own slot: only below its last block does it mean "at the end"
            const c = +col.dataset.col!, rest = [...col.querySelectorAll<HTMLElement>(':scope > [data-block]')].filter(n => n.dataset.block !== id)
            const bottom = rest.length ? rest.at(-1)!.getBoundingClientRect().bottom : -Infinity
            if (py > bottom && l[c].at(-1) !== id) to = [c, l[c].filter(x => x !== id).length]
          }
          if (to) { busy = true; this.move(cols, id, to[0], to[1], root).then(() => (busy = false)) }
        }
      }
      raf = requestAnimationFrame(frame)
    }
    const moveP = (ev: PointerEvent) => { px = ev.clientX; py = ev.clientY; moved ||= Math.hypot(px - e.clientX, py - e.clientY) > 6 }
    const end = () => {
      cancelAnimationFrame(raf)
      removeEventListener('pointermove', moveP); removeEventListener('pointerup', end); removeEventListener('pointercancel', end)
      const last = find()
      if (last) {
        // settle into the slot from where it was let go
        const t = last.style.transform
        last.style.transform = ''
        if (t && !matchMedia('(prefers-reduced-motion: reduce)').matches) last.animate([{ transform: t }, { transform: 'none' }], { duration: 300, easing: 'cubic-bezier(0.23, 1, 0.32, 1)' })
      }
      this.dragging = null
    }
    addEventListener('pointermove', moveP)
    addEventListener('pointerup', end)
    addEventListener('pointercancel', end)
    raf = requestAnimationFrame(frame)
  }
}
