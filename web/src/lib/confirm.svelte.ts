// Global dialogs: password re-entry for sensitive actions, yes/no confirmations, toasts.
import { t } from './i18n'
import type { Question } from './passkey.svelte'
type Pending = { resolve: (ok: boolean) => void }

export const dialog = $state({
  password: null as Pending | null,
  passkey: null as { resolve: () => void; question: Question | null; totp: boolean } | null,
  confirm: null as (Pending & { title: string; message: string; action: string; danger: boolean; slide: string }) | null,
  input: null as { resolve: (value: string | null) => void; title: string; message: string; value: string; placeholder: string; action: string } | null,
})

// two requests that need the password at once share one dialog (a second one would orphan the first's promise). Shared only while it is open:
// after it the offer of Face ID can ask for the password again, and the first promise waits for that offer
let pw: Promise<boolean>
export function askPassword(): Promise<boolean> {
  if (!dialog.password) pw = new Promise(resolve => { dialog.password = { resolve } })
  return pw
}

/** slide: the words on the track that a finger slides in place of pressing the button. */
export function confirm(title: string, message: string, action = t('Confirm'), danger = false, slide = ''): Promise<boolean> {
  dialog.confirm?.resolve(false) // a newer question replaces an unanswered one, which counts as cancelled
  return new Promise(resolve => { dialog.confirm = { resolve, title, message, action, danger, slide } })
}

export function askInput(title: string, message = '', initialValue = '', placeholder = '', action = t('Confirm')): Promise<string | null> {
  dialog.input?.resolve(null)
  return new Promise(resolve => { dialog.input = { resolve, title, message, value: initialValue, placeholder, action } })
}

export type Toast = { id: number; text: string; level: 'info' | 'warn' | 'error' | 'ok'; held?: boolean }
export const toasts = $state<Toast[]>([])
let next = 1
export function dismiss(id: number) { const i = toasts.findIndex(t => t.id === id); if (i >= 0) toasts.splice(i, 1) }
export function toast(text: string, level: Toast['level'] = 'info') {
  const id = next++
  toasts.push({ id, text, level })
  // a toast under the pointer or the finger (being read, or dragged) waits until it is let go
  const end = () => { if (toasts.find(t => t.id === id)?.held) setTimeout(end, 1000); else dismiss(id) }
  setTimeout(end, level === 'error' ? 6000 : 3500)
}

// the button just pressed, so attempt() can show it busy at once while its request runs
let pressed: { el: HTMLButtonElement; at: number } | null = null
addEventListener('click', e => { const el = (e.target as Element).closest?.('button'); if (el) pressed = { el, at: performance.now() } }, true)

/** Runs an action, showing its error as a toast. The button that started it is marked busy until it ends. */
export async function attempt<T>(fn: () => Promise<T>, ok?: string): Promise<T | undefined> {
  const el = pressed && performance.now() - pressed.at < 100 ? pressed.el : null
  pressed = null
  el?.setAttribute('aria-busy', 'true')
  try {
    const r = await fn()
    if (ok) toast(ok, 'ok')
    return r
  } catch (e: any) {
    if (e?.message !== t('Operation cancelled')) toast(e?.message ?? String(e), 'error')
  } finally {
    el?.removeAttribute('aria-busy')
  }
}
