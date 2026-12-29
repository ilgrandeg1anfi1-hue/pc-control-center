// Fetch wrapper: CSRF header, JSON, bounded timeout, transient retry for idempotent reads, and "confirm with password" retry.
import { askPassword } from './confirm.svelte'
import { ask, invalidateCache, setCache, swr } from './cache'
import { auth, on } from './state.svelte'
import { t, told } from './i18n'

// reads only: a write (file copy, winget, update download) may take minutes, and aborting it cancels it on the PC
const READ_TIMEOUT_MS = 30_000
const RETRY_BASE_MS = [250, 700]
const isIdempotent = (method: string) => method === 'GET' || method === 'HEAD'
const isTransientGateway = (status: number) => status === 502 || status === 504

const sleep = (ms: number, signal?: AbortSignal | null) =>
  new Promise<void>((resolve, reject) => {
    if (signal?.aborted) { reject(signal.reason ?? new DOMException('Aborted', 'AbortError')); return }
    const timer = setTimeout(() => { signal?.removeEventListener('abort', onAbort); resolve() }, ms)
    const onAbort = () => { clearTimeout(timer); reject(signal?.reason ?? new DOMException('Aborted', 'AbortError')) }
    signal?.addEventListener('abort', onAbort, { once: true })
  })

function jitter(ms: number): number {
  return Math.round(ms * (0.8 + Math.random() * 0.4))
}

export class ApiError extends Error {
  constructor(public status: number, message: string, public data?: any) { super(message) }
}

async function fetchWithTimeout(url: string, init: RequestInit, timeoutMs: number): Promise<Response> {
  if (timeoutMs <= 0 || init.signal || typeof AbortController !== 'function') {
    return fetch(url, init)
  }
  const ac = new AbortController()
  const timer = setTimeout(() => ac.abort(), timeoutMs)
  try {
    return await fetch(url, { ...init, signal: ac.signal })
  } finally {
    clearTimeout(timer)
  }
}

async function raw(method: string, url: string, body?: unknown, init: RequestInit = {}): Promise<Response> {
  const upper = method.toUpperCase()
  const headers: Record<string, string> = { 'X-PCC': '1' }
  let payload: BodyInit | undefined
  const isUpload = body instanceof FormData || body instanceof Blob
  if (isUpload) payload = body
  else if (body !== undefined) { headers['Content-Type'] = 'application/json'; payload = JSON.stringify(body) }
  const { headers: initHeaders, ...rest } = init
  const mergedHeaders = new Headers(headers)
  if (initHeaders) new Headers(initHeaders).forEach((v, k) => mergedHeaders.set(k, v))

  const reqInit: RequestInit = {
    method: upper,
    headers: mergedHeaders,
    body: payload,
    credentials: 'same-origin',
    ...(isIdempotent(upper) && !rest.cache ? { cache: 'no-store' } : {}),
    ...rest,
  }
  const timeoutMs = isIdempotent(upper) ? READ_TIMEOUT_MS : 0
  const maxRetries = isIdempotent(upper) ? RETRY_BASE_MS.length : 0

  for (let attempt = 0; ; attempt++) {
    try {
      const res = await fetchWithTimeout(url, reqInit, timeoutMs)
      if (isTransientGateway(res.status) && attempt < maxRetries && !init.signal?.aborted) {
        await sleep(jitter(RETRY_BASE_MS[attempt]), init.signal)
        continue
      }
      return res
    } catch (err) {
      if (init.signal?.aborted) throw new ApiError(0, t('The PC is not responding: check the connection'))
      // a read that timed out is slow, not lost: asking again would only pile up work on the PC
      if (attempt < maxRetries && (err as Error)?.name !== 'AbortError') {
        try { await sleep(jitter(RETRY_BASE_MS[attempt]), init.signal) }
        catch { throw new ApiError(0, t('The PC is not responding: check the connection')) }
        continue
      }
      // no answer at all: the browser's own "Failed to fetch" / "Load failed" would end up, in English, in toasts and cards
      throw new ApiError(0, t('The PC is not responding: check the connection'))
    }
  }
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
    throw new ApiError(503, told(err.error), err)
  }
  if (!res.ok) {
    const err = await res.json().catch(() => null)
    throw new ApiError(res.status, told(err?.error ?? 'Error {status}', { status: res.status }), err)
  }
  const type = res.headers.get('content-type') ?? ''
  return (type.includes('json') ? res.json() : res.text()) as Promise<T>
}

/** The last answer stays in memory: a page that opens again starts from it (peekCache) instead of from nothing, then brings itself up to date. */
export const get = async <T = any>(url: string, init?: RequestInit): Promise<T> => { const asked = ask(), r = await call<T>('GET', url, undefined, init); return init ? r : setCache(url, r, asked) }
/** Reads a list that the PC also updates one piece at a time with `topic`. If one of those comes while the answer is on its way, the answer may be from before it: it is asked for again. */
export async function fresh<T>(topic: string, read: () => Promise<T>, counts: (data: any) => unknown = () => true): Promise<T> {
  let crossed = false
  const off = on(topic, d => { if (counts(d)) crossed = true })
  try {
    let r = await read()
    for (let i = 0; crossed && i < 3; i++) { crossed = false; r = await read().catch(() => r) }
    return r
  } finally { off() }
}
export const getCached = <T = any>(url: string, onData: (data: T) => void, ttlMs = 30_000) => swr<T>(url, () => get<T>(url), onData, ttlMs)
export const post = <T = any>(url: string, body?: unknown) => call<T>('POST', url, body ?? {})
export const del = <T = any>(url: string) => call<T>('DELETE', url)
export const q = (o: Record<string, string | number | boolean | undefined>) =>
  '?' + new URLSearchParams(Object.entries(o).filter(([, v]) => v !== undefined).map(([k, v]) => [k, String(v)])).toString()
