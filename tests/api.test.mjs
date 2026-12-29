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
globalThis.history ??= { pushState() {}, replaceState() {} }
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

test('call retries idempotent GET on transient Load failed and 502, but never retries POST/DELETE', async () => {
  const prevFetch = globalThis.fetch
  let getAttempts = 0
  globalThis.fetch = async (_url, init) => {
    getAttempts++
    assert.equal(init.cache, 'no-store')
    if (getAttempts === 1) throw new TypeError('Load failed')
    if (getAttempts === 2) return new Response('Bad Gateway', { status: 502 })
    return new Response(JSON.stringify({ ok: true }), { status: 200, headers: { 'content-type': 'application/json' } })
  }
  try {
    const res = await get('/api/status')
    assert.deepEqual(res, { ok: true })
    assert.equal(getAttempts, 3)
  } finally {
    globalThis.fetch = prevFetch
  }

  let postAttempts = 0
  globalThis.fetch = async () => { postAttempts++; throw new TypeError('Load failed') }
  try {
    await assert.rejects(() => post('/api/power/sleep'), err => err instanceof ApiError && err.status === 0)
    assert.equal(postAttempts, 1)
  } finally {
    globalThis.fetch = prevFetch
  }

  let delAttempts = 0
  globalThis.fetch = async () => { delAttempts++; throw new TypeError('Load failed') }
  try {
    await assert.rejects(() => del('/api/item/1'), err => err instanceof ApiError && err.status === 0)
    assert.equal(delAttempts, 1)
  } finally {
    globalThis.fetch = prevFetch
  }
})

test('writes have no time limit, reads that time out are not repeated', async () => {
  const prevFetch = globalThis.fetch
  const prevTimeout = globalThis.setTimeout
  const signals = []
  globalThis.fetch = async (_url, init) => {
    signals.push(init.signal)
    if (init.method === 'POST') return new Response('{}', { status: 200, headers: { 'content-type': 'application/json' } })
    return new Promise((_, reject) => init.signal.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError'))))
  }
  globalThis.setTimeout = (fn, _ms, ...a) => prevTimeout(fn, 1, ...a)
  try {
    await post('/api/u/files/transfer', {})
    assert.equal(signals[0], undefined)
    await assert.rejects(() => get('/api/slow'), err => err instanceof ApiError && err.status === 0)
    assert.equal(signals.length, 2)
  } finally {
    globalThis.fetch = prevFetch
    globalThis.setTimeout = prevTimeout
  }
})

test('call respects caller AbortSignal without retrying', async () => {
  const prevFetch = globalThis.fetch
  let attempts = 0
  const ac = new AbortController()
  globalThis.fetch = async () => {
    attempts++
    ac.abort()
    throw new DOMException('Aborted', 'AbortError')
  }
  try {
    await assert.rejects(() => call('GET', '/api/slow', undefined, { signal: ac.signal }), err => err instanceof ApiError && err.status === 0)
    assert.equal(attempts, 1)
  } finally {
    globalThis.fetch = prevFetch
  }
})

test('call maps persistent network errors and 503 paused to ApiError', async () => {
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

// two reads of the same thing under way: a slow helper, or a phone going from Wi-Fi to 4G
test('a slow answer does not take back what was asked for, or pushed, after it', async () => {
  const { setCache, invalidateCache, swr } = await import('../web/src/lib/cache.ts')
  const prevFetch = globalThis.fetch
  const waiting = []
  globalThis.fetch = () => new Promise(r => waiting.push(d => r(Response.json(d))))
  const ask = url => { const read = get(url); return [read, d => { waiting.shift()(d); return read }] }
  try {
    const first = get('/api/list'), second = get('/api/list'), [older, newer] = waiting.splice(0)
    newer(['a', 'b'])
    assert.deepEqual(await second, ['a', 'b'])
    older(['a'])
    assert.deepEqual(await first, ['a', 'b'])

    const [, answer] = ask('/api/list') // in order, each is what it is
    assert.deepEqual(await answer(['c']), ['c'])

    const [, late] = ask('/api/state')
    setCache('/api/state', 'said by the PC')
    assert.equal(await late('before'), 'said by the PC')

    // a window closed while the list was being read: the next look does not settle for that one
    const shown = []
    const poll = swr('/api/windows', () => get('/api/windows'), d => shown.push(d))
    invalidateCache('/api/windows')
    const after = swr('/api/windows', () => get('/api/windows'), d => shown.push(d))
    const [before, now] = waiting.splice(0)
    now([])
    await after
    before(['closed'])
    await poll
    assert.deepEqual(shown, [[], []])
  } finally { globalThis.fetch = prevFetch }
})
