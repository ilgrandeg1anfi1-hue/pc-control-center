import './ts-loader.mjs'
import assert from 'node:assert/strict'
import test from 'node:test'

const store = new Map()
globalThis.localStorage ??= {
  getItem: k => (store.has(k) ? store.get(k) : null),
  setItem: (k, v) => store.set(k, String(v)),
  removeItem: k => store.delete(k),
}
globalThis.location ??= { protocol: 'http:', host: '127.0.0.1:47100', pathname: '/', origin: 'http://127.0.0.1:47100' }
globalThis.addEventListener ??= () => {}
globalThis.matchMedia ??= () => ({ matches: false })
globalThis.document ??= { documentElement: { dataset: {} }, querySelector: () => null, addEventListener: () => {} }
globalThis.$state ??= (v => v)

const { ApiError, call, get, post, del, q } = await import('../web/src/lib/api.ts')

test('q builds query strings omitting undefined values', () => {
  assert.equal(q({ a: '1', b: undefined, c: 42, d: true }), '?a=1&c=42&d=true')
})

test('call sends X-PCC header, JSON payload, and parses JSON response', async () => {
  const seen = []
  const prevFetch = globalThis.fetch
  globalThis.fetch = async (url, init) => {
    seen.push({ url, method: init.method, xPcc: init.headers.get('X-PCC'), ct: init.headers.get('Content-Type'), body: init.body })
    return new Response(JSON.stringify({ ok: true, id: 7 }), {
      status: 200,
      headers: { 'content-type': 'application/json' },
    })
  }
  try {
    const res = await post('/api/test', { hello: 'world' })
    assert.deepEqual(res, { ok: true, id: 7 })
    assert.equal(seen[0].method, 'POST')
    assert.equal(seen[0].xPcc, '1')
    assert.equal(seen[0].ct, 'application/json')
    assert.equal(seen[0].body, '{"hello":"world"}')
  } finally {
    globalThis.fetch = prevFetch
    const { live } = await import('../web/src/lib/state.svelte.ts')
    live.disconnect()
  }
})

test('call maps network errors and 503 paused to ApiError', async () => {
  const prevFetch = globalThis.fetch
  globalThis.fetch = async () => { throw new TypeError('Failed to fetch') }
  try {
    await assert.rejects(() => get('/api/ping'), err => err instanceof ApiError && err.status === 0)
  } finally {
    globalThis.fetch = prevFetch
  }

  globalThis.fetch = async url => {
    if (String(url).includes('/api/auth/state')) {
      return new Response(JSON.stringify({ setup: false, authenticated: false }), { status: 200, headers: { 'content-type': 'application/json' } })
    }
    return new Response(JSON.stringify({ code: 'paused', error: 'Paused' }), {
      status: 503,
      headers: { 'content-type': 'application/json' },
    })
  }
  try {
    await assert.rejects(() => call('GET', '/api/metrics'), err => err instanceof ApiError && err.status === 503)
  } finally {
    globalThis.fetch = prevFetch
  }

  globalThis.fetch = async () => new Response('deleted', { status: 200, headers: { 'content-type': 'text/plain' } })
  try {
    assert.equal(await del('/api/item/1'), 'deleted')
  } finally {
    globalThis.fetch = prevFetch
    const { live } = await import('../web/src/lib/state.svelte.ts')
    live.disconnect()
  }
})
