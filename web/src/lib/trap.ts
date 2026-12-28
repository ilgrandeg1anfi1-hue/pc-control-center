const open: HTMLElement[] = [] // one over the other: the keys are for the one on top, not for one on its way out

/** Modal layers: keeps Tab inside the node (behind the scrim nothing must be reachable, keyboard and screen readers),
    gives focus back on close, and calls `close` on Escape and on Android's back button when given. */
export function trap(node: HTMLElement, close?: () => void) {
  const back = document.activeElement as HTMLElement | null
  open.push(node)
  const top = () => open.findLast(n => !n.inert) === node
  // on the document, not the node: a click on the scrim moves focus out of it
  function onkey(e: KeyboardEvent) {
    if (e.defaultPrevented || !top()) return
    if (e.key === 'Escape' && close) { e.preventDefault(); close(); return }
    if (e.key !== 'Tab') return
    const f = [...node.querySelectorAll<HTMLElement>('button:not(:disabled), a[href], input:not(:disabled), select:not(:disabled), textarea:not(:disabled), video[controls], audio[controls], [tabindex]:not([tabindex="-1"])')]
    if (!f.length) return
    const [first, last] = [f[0], f[f.length - 1]]
    if (!node.contains(document.activeElement)) { e.preventDefault(); first.focus() }
    else if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus() }
    else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus() }
  }
  document.addEventListener('keydown', onkey)
  // Android's back button goes to the last watcher, and to the page before only when there is none. Safari has neither
  const Watcher = (window as any).CloseWatcher
  let watcher: any
  const watch = () => { watcher = new Watcher(); watcher.onclose = () => { watch(); if (top()) close!() } } // each serves once, and what is open may stay: it asks before losing a draft
  if (close && Watcher) watch()
  return { destroy() {
    open.splice(open.indexOf(node), 1)
    document.removeEventListener('keydown', onkey)
    watcher?.destroy()
    // not when something else took the focus meanwhile, such as the field that opened the phone's keyboard
    if (document.activeElement === document.body || node.contains(document.activeElement)) back?.focus?.()
  } }
}
