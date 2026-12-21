import assert from 'node:assert/strict'
import test from 'node:test'
import fs from 'node:fs'
import vm from 'node:vm'

function loadSw() {
  const listeners = new Map()
  const cacheStore = new Map()
  const sandbox = {
    URL,
    Promise,
    Response,
    Request,
    Headers,
    setTimeout,
    clearTimeout,
    location: { origin: 'https://pcc.local' },
    self: {
      skipWaiting: () => 'skipped',
      clients: { claim: () => 'claimed' },
      addEventListener: (type, fn) => listeners.set(type, fn),
    },
    caches: {
      open: async () => ({
        put: async (k, v) => cacheStore.set(typeof k === 'string' ? k : k.url, v),
      }),
      match: async k => cacheStore.get(typeof k === 'string' ? k : k.url),
    },
    fetch: async () => new Response('ok', { status: 200, headers: { 'content-type': 'application/javascript' } }),
  }
  const code = fs.readFileSync(new URL('../web/public/sw.js', import.meta.url), 'utf8')
  vm.runInNewContext(code, sandbox)
  return { listeners, cacheStore, sandbox }
}

test('sw.js bypasses /api/, /ws, non-GET, and cross-origin requests', () => {
  const { listeners } = loadSw()
  const onFetch = listeners.get('fetch')
  const cases = [
    new Request('https://pcc.local/api/diagnostics', { method: 'GET' }),
    new Request('https://pcc.local/ws', { method: 'GET' }),
    new Request('https://pcc.local/index.html', { method: 'POST' }),
    new Request('https://other.example/app.js', { method: 'GET' }),
  ]
  for (const req of cases) {
    let responded = false
    onFetch({ request: req, respondWith: () => { responded = true } })
    assert.equal(responded, false, `expected bypass for ${req.method} ${req.url}`)
  }
})

test('sw.js caches navigation shell under "/" and serves cached fallback on network error', async () => {
  const { listeners, cacheStore, sandbox } = loadSw()
  const onFetch = listeners.get('fetch')
  sandbox.fetch = async () => ({
    ok: true,
    status: 200,
    type: 'basic',
    headers: new Headers({ 'content-type': 'text/html' }),
    clone() { return this },
    text: async () => '<html>app</html>',
  })

  let resPromise
  onFetch({
    request: { url: 'https://pcc.local/remote', method: 'GET', mode: 'navigate', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const first = await resPromise
  assert.equal(first.status, 200)
  await new Promise(r => setTimeout(r, 10))
  assert.ok(cacheStore.has('/'))

  sandbox.fetch = async () => { throw new Error('offline') }
  onFetch({
    request: { url: 'https://pcc.local/files', method: 'GET', mode: 'navigate', headers: new Headers() },
    respondWith: p => { resPromise = p },
  })
  const fallback = await resPromise
  assert.equal(await fallback.text(), '<html>app</html>')
})
