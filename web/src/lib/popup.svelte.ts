// One menu for the whole app: it grows out of the button that opened it (Menu.svelte draws it).
export type Entry = { label: string; icon?: string; run: () => unknown; danger?: boolean; checked?: boolean; disabled?: boolean; /** only a heading for those below */ head?: boolean }
export type Menu = { title?: string; entries: (Entry | null)[]; at: { left: number; top: number; right: number; bottom: number }; from: HTMLElement | null }

export const menu = $state<{ open: Menu | null }>({ open: null })

/** at: the button pressed (its event), or a point under a long press. A null entry draws a line. */
export function openMenu(at: Event | { x: number; y: number }, entries: (Entry | null | false | undefined)[], title?: string) {
  const el = at instanceof Event ? (at.currentTarget as HTMLElement) : null
  const p = el?.getBoundingClientRect() ?? { left: (at as { x: number }).x, right: (at as { x: number }).x, top: (at as { y: number }).y, bottom: (at as { y: number }).y }
  menu.open = { title, entries: entries.filter(e => e || e === null) as (Entry | null)[], at: { left: p.left, top: p.top, right: p.right, bottom: p.bottom }, from: el }
}
