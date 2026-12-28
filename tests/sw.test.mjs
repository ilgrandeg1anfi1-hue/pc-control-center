import assert from 'node:assert/strict'
import test from 'node:test'
import fs from 'node:fs'
import vm from 'node:vm'

function createMockCaches(initial = {}) {
  const buckets = new Map()
  for (const [name, entries] of Object.entries(initial)) {
    buckets.set(name, new Map(Object.entries(entries)))
  }
  const keyOf = k => (typeof k === 'string' ? k : k.url)
  const openBucket = name => {
    if (!buckets.has(name)) buckets.set(name, new Map())
    const map = buckets.get(name)
    return {
      put: async (k, v) => { map.set(keyOf(k), v) },
      match: async k => map.get(keyOf(k)),
      keys: async () => [...map.keys()].map(url => ({ url })),
    }
  }
  return {
    buckets,
    api: {
      open: async name => openBucket(name),
      keys: async () => [...buckets.keys()],
      delete: async name => buckets.delete(name),
      match: async k => {
        const key = keyOf(k)
        for (const map of buckets.values()) {
          if (map.has(key)) return map.get(key)
        }
        return undefined
      },
    },
  }
}

function makeRes(body, { status = 200, contentType = 'text/html; charset=utf-8', type = 'basic', redirected = false } = {}) {
  return {
    ok: status >= 200 && status < 300,
    status,
    statusText: status === 200 ? 'OK' : 'Error',
    type,
    redirected,
    body,
    headers: new Headers(contentType ? { 'content-type': contentType } : {}),
    clone() { return makeRes(body, { status, contentType, type, redirected }) },
    text: async () => String(body),
  }
}

function loadSw({ initialCaches = {}, fastTimers = true } = {}) {
  const listeners = new Map()
  const { buckets, api: cachesApi } = createMockCaches(initialCaches)
  const sandbox = {
    URL,
    Promise,
    Response,
    Request,
    Headers,
    AbortController,
    setTimeout: fastTimers ? (fn, ms) => setTimeout(fn, Math.min(ms, 20)) : setTimeout,
    clearTimeout,
    location: { origin: 'https://pc.example.ts.net' },
    self: {
      skipWaiting: async () => 'skipped',
      clients: { claim: async () => 'claimed' },
      addEventListener: (type, fn) => listeners.set(type, fn),
    },
    caches: cachesApi,
    fetch: async () => makeRes('ok', { contentType: 'application/javascript' }),
  }
  const code = fs.readFileSync(new URL('../web/public/sw.js', import.meta.url), 'utf8')
  vm.runInNewContext(code, sandbox)
  return { listeners, buckets, sandbox }
}

test('sw.js bypasses /api/, /ws, /sw.js, Range, non-GET, and cross-origin requests', () => {
  const { listeners } = loadSw()
  const onFetch = listeners.get('fetch')
  const cases = [
    new Request('https://pc.example.ts.net/api/diagnostics', { method: 'GET' }),
    new Request('https://pc.example.ts.net/ws', { method: 'GET' }),
    new Request('https://pc.example.ts.net/sw.js', { method: 'GET' }),
    new Request('https://pc.example.ts.net/assets/video.mp4', { method: 'GET', headers: { Range: 'bytes=0-100' } }),
    new Request('https://pc.example.ts.net/index.html', { method: 'POST' }),
    new Request('https://other.example/app.js', { method: 'GET' }),
  ]
  for (const req of cases) {
    let responded = false
    onFetch({ request: req, respondWith: () => { responded = true } })
    assert.equal(responded, false, `expected bypass for ${req.method} ${req.url}`)
  }
})

test('sw.js takes a /share POST only from the share-sheet navigation, not a cross-site background fetch', () => {
  const { listeners } = loadSw()
  const onFetch = listeners.get('fetch')
  const share = mode => {
    let responded = false
    onFetch({ request: { url: 'https://pc.example.ts.net/share', method: 'POST', mode, headers: new Headers() }, respondWith: () => { responded = true } })
    return responded
  }
  assert.equal(share('navigate'), true, 'the real share sheet navigates: it must be handled')
  assert.equal(share('no-cors'), false, 'a cross-site background POST must be ignored')
  assert.equal(share('cors'), false, 'a cross-site background POST must be ignored')
})

test('sw.js caches navigation shell under "/" and serves cached fallback on network error', async () => {
  const { listeners, buckets, sandbox } = loadSw()
  const onFetch = listeners.get('fetch')
  sandbox.fetch = async () => makeRes('<html>app</html>', { contentType: 'text/html' })

  let resPromise
  onFetch({
    request: { url: 'https://pc.example.ts.net/remote', method: 'GET', mode: 'navigate', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const first = await resPromise
  assert.equal(first.status, 200)
  await new Promise(r => setTimeout(r, 30))
  const current = [...buckets.values()][0]
  assert.ok(current?.has('/'))

  sandbox.fetch = async () => { throw new TypeError('Load failed') }
  onFetch({
    request: { url: 'https://pc.example.ts.net/files', method: 'GET', mode: 'navigate', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const fallback = await resPromise
  assert.equal(await fallback.text(), '<html>app</html>')
})

test('sw.js never rejects respondWith on cold-cache Safari TypeError: Load failed (returns 503 HTML recovery)', async () => {
  const { listeners, sandbox } = loadSw()
  const onFetch = listeners.get('fetch')
  let attempts = 0
  sandbox.fetch = async () => { attempts++; throw new TypeError('Load failed') }

  let resPromise
  onFetch({
    request: { url: 'https://pc.example.ts.net/desktop', method: 'GET', mode: 'navigate', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const res = await resPromise
  assert.equal(attempts, 3) // 1 initial + 2 retries
  assert.equal(res.status, 503)
  assert.match(res.headers.get('content-type') || '', /text\/html/i)
  assert.equal(res.headers.get('cache-control'), 'no-store')
  const html = await res.text()
  assert.match(html, /http-equiv="refresh"/)
  assert.match(html, /href="\/desktop"/)
})

test('sw.js retries transient Safari Load failed / 502 on cold cache and recovers', async () => {
  const { listeners, sandbox } = loadSw()
  const onFetch = listeners.get('fetch')
  let attempts = 0
  sandbox.fetch = async () => {
    attempts++
    if (attempts === 1) throw new TypeError('Load failed')
    if (attempts === 2) return makeRes('Bad Gateway', { status: 502, contentType: 'text/plain' })
    return makeRes('<html>recovered</html>', { contentType: 'text/html' })
  }

  let resPromise
  onFetch({
    request: { url: 'https://pc.example.ts.net/', method: 'GET', mode: 'navigate', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const res = await resPromise
  assert.equal(attempts, 3)
  assert.equal(res.status, 200)
  assert.equal(await res.text(), '<html>recovered</html>')
})

test('the offline page never links to another site: //host is a site, not a path', async () => {
  const sw = loadSw()
  const link = path => sw.sandbox.offlineHtmlResponse(path).text().then(html => /<a href="([^"]*)"/.exec(html)[1])
  assert.equal(await link('/files?p=1'), '/files?p=1')
  assert.equal(await link('//evil.example'), '/')
  assert.equal(await link('/\\evil.example'), '/')
})

test('sw.js serves hashed /assets/* cache-first and returns 503 without rejecting on uncached network failure', async () => {
  const assetUrl = 'https://pc.example.ts.net/assets/App-abc123.js'
  const { listeners, sandbox } = loadSw({
    initialCaches: { 'pcc-ui-v1.7': { [assetUrl]: makeRes('console.log(1)', { contentType: 'application/javascript' }) } },
  })
  const onFetch = listeners.get('fetch')
  let netCalls = 0
  sandbox.fetch = async () => { netCalls++; throw new TypeError('Load failed') }

  let resPromise
  onFetch({
    request: { url: assetUrl, method: 'GET', mode: 'cors', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const hit = await resPromise
  assert.equal(netCalls, 0)
  assert.equal(await hit.text(), 'console.log(1)')

  // Uncached missing asset while offline must resolve to 503 instead of rejecting
  onFetch({
    request: { url: 'https://pc.example.ts.net/assets/missing-999.js', method: 'GET', mode: 'cors', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const miss = await resPromise
  assert.equal(miss.status, 503)
  assert.equal(netCalls, 3)
})

test('sw.js unwraps redirected navigation responses for Safari compatibility', async () => {
  const { listeners, sandbox } = loadSw()
  const onFetch = listeners.get('fetch')
  sandbox.fetch = async () => makeRes('<html>clean</html>', { contentType: 'text/html', redirected: true })

  let resPromise
  onFetch({
    request: { url: 'https://pc.example.ts.net/', method: 'GET', mode: 'navigate', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const res = await resPromise
  assert.equal(res.redirected, false)
  assert.equal(res.status, 200)
  assert.equal(await res.text(), '<html>clean</html>')
})

test('sw.js activate migrates cached "/" from previous cache before deleting old caches', async () => {
  const { listeners, buckets } = loadSw({
    initialCaches: { 'pcc-ui-v1.6': {
      '/': makeRes('<html>old-shell</html>', { contentType: 'text/html' }),
      'https://pc.example.ts.net/assets/old.js': makeRes('old()', { contentType: 'application/javascript' }),
    } },
  })
  const onActivate = listeners.get('activate')
  let done
  onActivate({ waitUntil: p => { done = p } })
  await done
  assert.equal(buckets.has('pcc-ui-v1.6'), false)
  assert.ok(buckets.get('pcc-ui-v1.7')?.has('/'))
  assert.equal(await buckets.get('pcc-ui-v1.7').get('/').text(), '<html>old-shell</html>')
  assert.ok(buckets.get('pcc-ui-v1.7').has('https://pc.example.ts.net/assets/old.js'), 'the old shell needs its scripts')
})

test('sw.js late cache fallback produces no unhandled rejection when slow fetch later fails', async () => {
  const { listeners, sandbox } = loadSw({
    initialCaches: { 'pcc-ui-v1.7': { '/': makeRes('<html>cached</html>', { contentType: 'text/html' }) } },
  })
  const onFetch = listeners.get('fetch')
  let rejectFetch
  sandbox.fetch = () => new Promise((_, rej) => { rejectFetch = rej })

  let unhandled = null
  const onUnhandled = err => { unhandled = err }
  process.on('unhandledRejection', onUnhandled)
  try {
    let resPromise
    onFetch({
      request: { url: 'https://pc.example.ts.net/', method: 'GET', mode: 'navigate', headers: new Headers() },
      respondWith: p => { resPromise = p },
    })
    const res = await resPromise
    assert.equal(await res.text(), '<html>cached</html>')
    rejectFetch?.(new TypeError('Load failed'))
    await new Promise(r => setTimeout(r, 40))
    assert.equal(unhandled, null)
  } finally {
    process.off('unhandledRejection', onUnhandled)
  }
})

test('sw.js clones Response synchronously before respondWith resolves (real browser body-lock guard)', async () => {
  const { listeners, buckets, sandbox } = loadSw()
  const onFetch = listeners.get('fetch')
  let bodyLocked = false
  let waitUntilPromise = null

  sandbox.fetch = async () => ({
    ok: true,
    status: 200,
    statusText: 'OK',
    type: 'basic',
    redirected: false,
    headers: new Headers({ 'content-type': 'text/html; charset=utf-8' }),
    clone() {
      if (bodyLocked) throw new TypeError('Response body is already used')
      return makeRes('<html>synced</html>', { contentType: 'text/html; charset=utf-8' })
    },
    async text() {
      bodyLocked = true
      return '<html>synced</html>'
    },
  })

  let resPromise
  onFetch({
    request: { url: 'https://pc.example.ts.net/', method: 'GET', mode: 'navigate', headers: new Headers() },
    respondWith: p => { resPromise = p },
    waitUntil: p => { waitUntilPromise = p },
  })
  const res = await resPromise
  // Immediately consume body as Chromium/Safari does upon receiving the Response
  assert.equal(await res.text(), '<html>synced</html>')
  assert.ok(waitUntilPromise, 'expected waitUntil to keep SW alive while caching')
  await waitUntilPromise
  assert.ok(buckets.get('pcc-ui-v1.7')?.has('/'), 'shell must be cached even when consumer immediately locks Response body')
})

test('a notification is shown as the PC wrote it, and a tap brings to its page', async () => {
  const { listeners, sandbox } = loadSw()
  const shown = [], done = []
  const run = async (type, e) => { listeners.get(type)({ ...e, waitUntil: p => done.push(p) }); await Promise.all(done) }
  sandbox.self.registration = { showNotification: async (title, options) => shown.push({ title, ...options }) }
  const message = { web_push: 8030, notification: { title: 'AI agents', body: 'Claude has finished: tests', lang: 'en', navigate: 'https://pc.example.ts.net/ai' } }
  await run('push', { data: { json: () => message } })
  assert.deepEqual({ ...shown[0] }, { title: 'AI agents', body: 'Claude has finished: tests', lang: 'en', icon: '/icon-192.png', data: 'https://pc.example.ts.net/ai' })

  const calls = []
  const tap = { notification: { data: shown[0].data, close: () => calls.push('close') } }
  Object.assign(sandbox.self.clients, { matchAll: async () => [], openWindow: async url => calls.push('open ' + url) })
  await run('notificationclick', tap)
  // already open: the page is told where to go, and is not loaded again
  sandbox.self.clients.matchAll = async () => [{ focus: async () => calls.push('focus'), postMessage: m => calls.push('go ' + m.open) }]
  await run('notificationclick', tap)
  assert.deepEqual(calls, ['close', 'open https://pc.example.ts.net/ai', 'close', 'focus', 'go /ai'])
})
