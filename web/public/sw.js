// Keeps the interface openable when the PC is off or Tailscale hiccups (e.g. iOS Safari Wi-Fi <-> 5G switches).
// Never intercepts /api, /ws, /sw.js, non-GET, cross-origin, or Range requests. One exception: what another app shares (POST /share).
// Guarantee: FetchEvent.respondWith() never rejects (prevents Safari "FetchEvent.respondWith received an error: TypeError: Load failed").
const CACHE = 'pcc-ui-v1.7'
const SHARED = 'pcc-shared' // what came from the share sheet, until the page takes it (lib/shared.ts)
const SHELL_WAIT_MS = 3500 // stop waiting on a dead Tailscale tunnel and serve cached shell promptly
const NET_TIMEOUT_MS = 8000 // bound hung sockets on iOS Safari instead of waiting 60+ s
const RETRY_DELAYS = [250, 750]
const PRECACHE_URLS = ['/', '/manifest.webmanifest', '/icon.svg']

const sleep = ms => new Promise(r => setTimeout(r, ms))
const isTransientStatus = s => s === 502 || s === 503 || s === 504
const isImmutableAsset = pathname => pathname.startsWith('/assets/') || pathname.startsWith('/fonts/')

function extractAssetUrls(html) {
  const urls = new Set()
  const re = /(?:src|href)=["'](\/(?:assets|fonts)\/[^"'#?]+)["']/g
  let m
  while ((m = re.exec(html)) !== null) urls.add(m[1])
  return [...urls]
}

// Safari/WebKit rejects respondWith() if a navigation response has redirected === true.
function sanitizeResponse(res, isNavigate) {
  if (!isNavigate || !res.redirected) return res
  return new Response(res.body, {
    status: res.status,
    statusText: res.statusText,
    headers: new Headers(res.headers),
  })
}

function isCacheable(res, isNavigate) {
  if (!res || res.status !== 200 || res.type !== 'basic') return false
  const ct = (res.headers.get('content-type') || '').toLowerCase()
  // Never store SPA fallback index.html under a JS/CSS/font/image cache key
  if (!isNavigate && ct.includes('text/html')) return false
  if (isNavigate && ct && !ct.includes('text/html')) return false
  return true
}

function offlineHtmlResponse(targetUrl) {
  const safeHref = typeof targetUrl === 'string' && /^\/(?![/\\])/.test(targetUrl) ? targetUrl.replace(/["<>]/g, '') : '/'
  const html = `<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover" />
  <meta http-equiv="refresh" content="4" />
  <title>PC Control Center</title>
  <style>
    :root { color-scheme: dark light; }
    body { margin: 0; min-height: 100vh; display: grid; place-items: center; padding: 24px; font: 15px/1.45 -apple-system, BlinkMacSystemFont, system-ui, sans-serif; background: #0b0c0f; color: #f2f4f8; }
    @media (prefers-color-scheme: light) { body { background: #eceef2; color: #111318; } .card { background: #fff; box-shadow: 0 1px 3px rgba(0,0,0,.1); } }
    .card { max-width: 380px; width: 100%; background: #16181f; border-radius: 18px; padding: 22px; text-align: center; }
    h1 { margin: 0 0 8px; font-size: 19px; font-weight: 650; }
    p { margin: 0 0 18px; opacity: .76; }
    a { display: inline-block; padding: 10px 18px; border-radius: 12px; background: #0a84ff; color: #fff; text-decoration: none; font-weight: 600; }
  </style>
</head>
<body>
  <main class="card">
    <h1>Connection interrupted</h1>
    <p>Waiting for Tailscale and the PC to respond. Retrying automatically...</p>
    <a href="${safeHref}">Try again now</a>
  </main>
</body>
</html>`
  return new Response(html, {
    status: 503,
    statusText: 'Service Unavailable',
    headers: { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' },
  })
}

function unavailableResponse() {
  return new Response('', {
    status: 503,
    statusText: 'Service Unavailable',
    headers: { 'Cache-Control': 'no-store' },
  })
}

async function fetchOnce(url, opts, timeoutMs) {
  const hasAbort = typeof AbortController === 'function'
  const ac = hasAbort ? new AbortController() : null
  let timer
  const fetchInit = {
    method: 'GET',
    credentials: 'same-origin',
    redirect: 'follow',
    ...opts,
    ...(ac ? { signal: ac.signal } : {}),
  }
  const reqPromise = fetch(url, fetchInit)
  if (!timeoutMs || timeoutMs <= 0) return reqPromise
  reqPromise.catch(() => {}) // prevent unhandled rejection if timeout settles first
  try {
    return await Promise.race([
      reqPromise,
      new Promise((_, reject) => {
        timer = setTimeout(() => {
          reject(new Error('timeout')) // before abort(): its AbortError would win the race and be retried
          try { ac?.abort() } catch {}
        }, timeoutMs)
      }),
    ])
  } finally {
    clearTimeout(timer)
  }
}

async function fetchWithRetry(url, { isNavigate = false, retries = RETRY_DELAYS.length, timeoutMs = NET_TIMEOUT_MS } = {}) {
  let lastRes = null
  for (let attempt = 0; attempt <= retries; attempt++) {
    // On retry, use cache:'reload' so Safari drops stale pooled/cached state after a Wi-Fi <-> 5G handoff.
    const cacheMode = attempt > 0 ? 'reload' : (isNavigate ? 'no-cache' : 'default')
    try {
      const res = await fetchOnce(url, { cache: cacheMode }, timeoutMs)
      if (!isTransientStatus(res.status) || attempt === retries) return res
      lastRes = res
    } catch (err) {
      // A full timeout means the tunnel/PC is silently blackholing packets: don't stall 3x longer retrying.
      if (err?.message === 'timeout' || attempt === retries) return lastRes
    }
    const wait = RETRY_DELAYS[Math.min(attempt, RETRY_DELAYS.length - 1)]
    await sleep(wait)
  }
  return lastRes
}

async function cacheShellAssets(cache, html) {
  const assets = extractAssetUrls(html)
  await Promise.all(assets.map(async assetPath => {
    try {
      const fullUrl = new URL(assetPath, location.origin).href
      if (await cache.match(fullUrl)) return
      const res = await fetchWithRetry(fullUrl, { isNavigate: false, retries: 1, timeoutMs: NET_TIMEOUT_MS })
      if (isCacheable(res, false)) await cache.put(fullUrl, res.clone())
    } catch {}
  }))
}

// Clone synchronously BEFORE any await or returning `res` to respondWith(),
// otherwise the browser consumes `res.body` first and `res.clone()` throws TypeError.
function putInCache(key, res, isNavigate, waitUntil) {
  if (!isCacheable(res, isNavigate)) return
  let copyForCache
  let copyForAssets = null
  try {
    copyForCache = res.clone()
    if (isNavigate) copyForAssets = res.clone()
  } catch {
    return
  }
  const work = (async () => {
    try {
      const cache = await caches.open(CACHE)
      await cache.put(key, copyForCache)
      if (copyForAssets) {
        const html = await copyForAssets.text()
        await cacheShellAssets(cache, html)
      }
    } catch {}
  })()
  if (typeof waitUntil === 'function') {
    try { waitUntil(work) } catch {}
  }
}

self.addEventListener('install', e => {
  e.waitUntil((async () => {
    try {
      const cache = await caches.open(CACHE)
      await Promise.all(PRECACHE_URLS.map(async u => {
        try {
          const isNav = u === '/'
          const target = new URL(u, location.origin).href
          const key = isNav ? '/' : target
          const res = await fetchWithRetry(target, { isNavigate: isNav, retries: 1, timeoutMs: NET_TIMEOUT_MS })
          if (isCacheable(res, isNav)) {
            await cache.put(key, res.clone())
            if (isNav) {
              const html = await res.clone().text()
              await cacheShellAssets(cache, html)
            }
          }
        } catch {}
      }))
    } catch {}
    await self.skipWaiting()
  })())
})

self.addEventListener('activate', e => {
  e.waitUntil((async () => {
    try {
      const keys = await caches.keys()
      const current = await caches.open(CACHE)
      // Preserve the previous shell, with the scripts it loads, if install ran offline.
      if (!(await current.match('/'))) {
        for (const k of keys) {
          if (k === CACHE) continue
          try {
            const old = await caches.open(k)
            const prevShell = await old.match('/')
            if (!prevShell) continue
            for (const req of await old.keys()) await current.put(req, await old.match(req))
            await current.put('/', prevShell.clone())
            break
          } catch {}
        }
      }
      await Promise.all(keys.filter(k => k !== CACHE && k !== SHARED).map(k => caches.delete(k).catch(() => false)))
    } catch {}
    await self.clients.claim()
  })())
})

async function handleImmutableAsset(req, key, waitUntil) {
  try {
    const cached = await caches.match(key)
    if (cached) return cached
  } catch {}
  const res = await fetchWithRetry(req.url, { isNavigate: false, retries: RETRY_DELAYS.length, timeoutMs: NET_TIMEOUT_MS })
  if (res) {
    if (isCacheable(res, false)) putInCache(key, res, false, waitUntil)
    return res
  }
  return unavailableResponse()
}

async function handleNavigation(req, url, waitUntil) {
  const key = '/'
  let cached = null
  try { cached = await caches.match(key) } catch {}

  const network = fetchWithRetry(req.url, {
    isNavigate: true,
    retries: cached ? 1 : RETRY_DELAYS.length,
    timeoutMs: NET_TIMEOUT_MS,
  }).then(res => {
    if (!res) return null
    const clean = sanitizeResponse(res, true)
    if (isCacheable(clean, true)) putInCache(key, clean, true, waitUntil)
    return clean
  }).catch(() => null)

  if (!cached) {
    const res = await network
    if (res && res.ok) return res
    return offlineHtmlResponse(url.pathname + url.search)
  }

  let timer
  const late = new Promise(r => { timer = setTimeout(() => r(cached), SHELL_WAIT_MS) })
  try {
    const winner = await Promise.race([
      network.then(res => (res && res.ok ? res : cached)),
      late,
    ])
    return winner || cached
  } finally {
    clearTimeout(timer)
  }
}

async function handleStatic(req, key, waitUntil) {
  let cached = null
  try { cached = await caches.match(key) } catch {}

  const network = fetchWithRetry(req.url, {
    isNavigate: false,
    retries: cached ? 1 : RETRY_DELAYS.length,
    timeoutMs: NET_TIMEOUT_MS,
  }).then(res => {
    if (!res) return null
    if (isCacheable(res, false)) putInCache(key, res, false, waitUntil)
    return res
  }).catch(() => null)

  if (!cached) {
    const res = await network
    return res || unavailableResponse()
  }

  let timer
  const late = new Promise(r => { timer = setTimeout(() => r(cached), SHELL_WAIT_MS) })
  try {
    const winner = await Promise.race([
      network.then(res => (res && res.ok ? res : cached)),
      late,
    ])
    return winner || cached
  } finally {
    clearTimeout(timer)
  }
}

// Android's share sheet sends a form to /share (manifest). Any site can send one too: here it is only put aside, and the page asks before it goes to the PC.
async function takeShared(req) {
  try {
    const form = await req.formData()
    await caches.delete(SHARED)
    const box = await caches.open(SHARED)
    const said = ['text', 'url'].map(k => String(form.get(k) ?? '').trim()).filter(Boolean)
    await box.put('/share/text', new Response([...new Set(said)].join('\n') || String(form.get('title') ?? '')))
    let i = 0
    for (const f of form.getAll('files')) {
      if (typeof f === 'string') continue
      await box.put(`/share/${i++}`, new Response(f, { headers: { 'Content-Type': f.type || 'application/octet-stream', 'X-Name': encodeURIComponent(f.name) } }))
    }
    return Response.redirect(`${location.origin}/share`, 303)
  } catch {
    await caches.delete(SHARED).catch(() => {})
    return Response.redirect(`${location.origin}/share#failed`, 303)
  }
}

self.addEventListener('fetch', e => {
  const req = e.request
  let url
  try { url = new URL(req.url) } catch { return }
  // only the share sheet's own navigation, never a cross-site background fetch (no-cors POST): that could silently wipe a pending share and stash hostile content
  if (req.method === 'POST' && req.mode === 'navigate' && url.origin === location.origin && url.pathname === '/share') return e.respondWith(takeShared(req))
  if (
    req.method !== 'GET'
    || url.origin !== location.origin
    || url.pathname === '/api'
    || url.pathname.startsWith('/api/')
    || url.pathname.startsWith('/ws')
    || url.pathname === '/sw.js'
    || req.headers?.has?.('range')
  ) return

  const isNavigate = req.mode === 'navigate'
  const waitUntil = typeof e.waitUntil === 'function' ? p => e.waitUntil(p) : undefined
  e.respondWith((async () => {
    try {
      if (isNavigate) return await handleNavigation(req, url, waitUntil)
      if (isImmutableAsset(url.pathname)) return await handleImmutableAsset(req, req.url, waitUntil)
      return await handleStatic(req, req.url, waitUntil)
    } catch {
      try {
        const fallback = await caches.match(isNavigate ? '/' : req.url)
        if (fallback) return fallback
      } catch {}
      return isNavigate ? offlineHtmlResponse(url.pathname + url.search) : unavailableResponse()
    }
  })())
})

// Notifications with the app closed, written by the PC (Core/Push.cs). Newer versions of Safari show them by themselves, without coming here.
self.addEventListener('push', e => {
  const { title, navigate, ...options } = e.data.json().notification
  e.waitUntil(self.registration.showNotification(title, { ...options, icon: '/icon-192.png', data: navigate }))
})
self.addEventListener('notificationclick', e => {
  e.notification.close()
  e.waitUntil((async () => {
    const [page] = await self.clients.matchAll({ type: 'window' })
    if (!page) return self.clients.openWindow(e.notification.data)
    await page.focus()
    page.postMessage({ open: new URL(e.notification.data).pathname }) // it goes there by itself: loading it again would cut a call or the remote desktop
  })())
})
