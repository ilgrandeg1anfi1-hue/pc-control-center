// Fetch wrapper: CSRF header, JSON, and the "confirm with password" retry for sensitive actions.
import { askPassword } from './confirm.svelte'
import { invalidateCache, swr } from './cache'
import { auth } from './state.svelte'
import { t } from './i18n'

export class ApiError extends Error {
  constructor(public status: number, message: string, public data?: any) { super(message) }
}

async function raw(method: string, url: string, body?: unknown, init: RequestInit = {}): Promise<Response> {
  const headers: Record<string, string> = { 'X-PCC': '1' }
  let payload: BodyInit | undefined
  if (body instanceof FormData || body instanceof Blob) payload = body
  else if (body !== undefined) { headers['Content-Type'] = 'application/json'; payload = JSON.stringify(body) }
  const { headers: initHeaders, ...rest } = init
  const mergedHeaders = new Headers(headers)
  if (initHeaders) new Headers(initHeaders).forEach((v, k) => mergedHeaders.set(k, v))
  // no answer at all: the browser's own "Failed to fetch" / "Load failed" would end up, in English, in toasts and cards
  return fetch(url, { method, headers: mergedHeaders, body: payload, credentials: 'same-origin', ...rest }).catch(() => { throw new ApiError(0, t('The PC is not responding: check the connection')) })
}

export async function call<T = any>(method: string, url: string, body?: unknown, init?: RequestInit): Promise<T> {
  let res = await raw(method, url, body, init)
  if (res.status === 403) {
    const err = await res.clone().json().catch(() => null)
    if (err?.error === 'confirm') {
      if (!(await askPassword())) throw new ApiError(403, t('Operation cancelled'))
      res = await raw(method, url, body, init)
    }
  }
  if (res.status === 401 && !url.startsWith('/api/auth/')) { invalidateCache(); auth.refresh(); throw new ApiError(401, t('Session expired')) }
  if (res.status === 503 && !url.startsWith('/api/auth/')) {
    const err = await res.json().catch(() => null)
    if (!err?.error || err.code === 'paused') { auth.refresh(); throw new ApiError(503, t('Remote access is paused'), err) }
    throw new ApiError(503, t(err.error), err)
  }
  if (!res.ok) {
    const err = await res.json().catch(() => null)
    throw new ApiError(res.status, t(err?.error ?? 'Error {status}', { status: res.status }), err)
  }
  const type = res.headers.get('content-type') ?? ''
  return (type.includes('json') ? res.json() : res.text()) as Promise<T>
}

export const get = <T = any>(url: string) => call<T>('GET', url)
export const getCached = <T = any>(url: string, onData: (data: T) => void, ttlMs = 30_000) => swr<T>(url, () => get<T>(url), onData, ttlMs)
export const post = <T = any>(url: string, body?: unknown) => call<T>('POST', url, body ?? {})
export const del = <T = any>(url: string) => call<T>('DELETE', url)
export const q = (o: Record<string, string | number | boolean | undefined>) =>
  '?' + new URLSearchParams(Object.entries(o).filter(([, v]) => v !== undefined).map(([k, v]) => [k, String(v)])).toString()
