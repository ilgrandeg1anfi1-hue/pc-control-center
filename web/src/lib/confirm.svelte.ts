// Global dialogs: password re-entry for sensitive actions, yes/no confirmations, toasts.
type Pending = { resolve: (ok: boolean) => void }

export const dialog = $state({
  password: null as Pending | null,
  confirm: null as (Pending & { title: string; message: string; action: string; danger: boolean }) | null,
})

export function askPassword(): Promise<boolean> {
  return new Promise(resolve => { dialog.password = { resolve } })
}

export function confirm(title: string, message: string, action = 'Conferma', danger = false): Promise<boolean> {
  return new Promise(resolve => { dialog.confirm = { resolve, title, message, action, danger } })
}

export type Toast = { id: number; text: string; level: 'info' | 'warn' | 'error' | 'ok' }
export const toasts = $state<Toast[]>([])
let next = 1
export function toast(text: string, level: Toast['level'] = 'info') {
  const id = next++
  toasts.push({ id, text, level })
  setTimeout(() => { const i = toasts.findIndex(t => t.id === id); if (i >= 0) toasts.splice(i, 1) }, level === 'error' ? 6000 : 3500)
}

/** Runs an action, showing its error as a toast. */
export async function attempt<T>(fn: () => Promise<T>, ok?: string): Promise<T | undefined> {
  try {
    const r = await fn()
    if (ok) toast(ok, 'ok')
    return r
  } catch (e: any) {
    if (e?.message !== 'Operazione annullata') toast(e?.message ?? String(e), 'error')
  }
}
