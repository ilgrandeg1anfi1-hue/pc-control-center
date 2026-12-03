// Fetch wrapper: CSRF header, JSON, and the "confirm with password" retry for sensitive actions.
import { askPassword } from './confirm.svelte'
import { auth } from './state.svelte'

export class ApiError extends Error {
  constructor(public status: number, message: string, public data?: any) { super(message) }
}

async function raw(method: string, url: string, body?: unknown, init: RequestInit = {}): Promise<Response> {
  const headers: Record<string, string> = { 'X-PCC': '1' }
  let payload: BodyInit | undefined
  if (body instanceof FormData || body instanceof Blob) payload = body
  else if (body !== undefined) { headers['Content-Type'] = 'application/json'; payload = JSON.stringify(body) }
  return fetch(url, { method, headers, body: payload, credentials: 'same-origin', ...init })
}

export async function call<T = any>(method: string, url: string, body?: unknown, init?: RequestInit): Promise<T> {
  let res = await raw(method, url, body, init)
  if (res.status === 403) {
    const err = await res.clone().json().catch(() => null)
    if (err?.error === 'confirm') {
      if (!(await askPassword())) throw new ApiError(403, 'Operazione annullata')
      res = await raw(method, url, body, init)
    }
  }
  if (res.status === 401 && !url.startsWith('/api/auth/')) { auth.refresh(); throw new ApiError(401, 'Sessione scaduta') }
  if (res.status === 503 && !url.startsWith('/api/auth/')) { auth.refresh(); throw new ApiError(503, 'Accesso remoto in pausa') }
  if (!res.ok) {
    const err = await res.json().catch(() => null)
    throw new ApiError(res.status, err?.error ?? `Errore ${res.status}`, err)
  }
  const type = res.headers.get('content-type') ?? ''
  return (type.includes('json') ? res.json() : res.text()) as Promise<T>
}

export const get = <T = any>(url: string) => call<T>('GET', url)
export const post = <T = any>(url: string, body?: unknown) => call<T>('POST', url, body ?? {})
export const del = <T = any>(url: string) => call<T>('DELETE', url)
export const q = (o: Record<string, string | number | boolean | undefined>) =>
  '?' + new URLSearchParams(Object.entries(o).filter(([, v]) => v !== undefined).map(([k, v]) => [k, String(v)])).toString()
