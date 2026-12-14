// Keeps the interface openable while the PC is off, so the phone can say so and guide the power-on.
// Only the interface is cached, never /api or /ws. Network first: a new version is used as soon as the PC answers.
// shortcut: old hashed assets stay in the cache after updates (a few hundred KB each), add pruning if it ever matters.
const CACHE = 'pcc-ui'
const WAIT = 4000 // a switched-off PC over Tailscale often never refuses the connection: stop waiting and use the copy

self.addEventListener('install', () => self.skipWaiting())
self.addEventListener('activate', e => e.waitUntil(self.clients.claim()))

self.addEventListener('fetch', e => {
  const req = e.request
  const url = new URL(req.url)
  if (req.method !== 'GET' || url.origin !== location.origin || url.pathname.startsWith('/api/') || url.pathname.startsWith('/ws')) return
  const key = req.mode === 'navigate' ? '/' : req // every page is the same index.html
  e.respondWith((async () => {
    const network = fetch(req).then(res => {
      // not the index.html the server returns for a missing file: it would replace a good cached script
      if (res.ok && res.type === 'basic' && (req.mode === 'navigate' || !res.headers.get('content-type')?.includes('text/html'))) { const copy = res.clone(); caches.open(CACHE).then(c => c.put(key, copy)).catch(() => {}) }
      return res
    })
    const cached = await caches.match(key)
    if (!cached) return network
    let timer
    const late = new Promise(r => { timer = setTimeout(() => r(cached), WAIT) })
    try { return await Promise.race([network.then(res => (res.ok ? res : cached), () => cached), late]) } // 502 from tailscale serve: use the copy
    finally { clearTimeout(timer) }
  })())
})
