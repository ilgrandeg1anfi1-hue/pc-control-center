import { mount } from 'svelte'
import './app.css'
import './lib/touch'
import { ready, t } from './lib/i18n'

// offline copy of the interface (see public/sw.js); browsers allow it only over https or on localhost.
// updateViaCache: 'none' ensures Safari/iOS always checks the fresh service worker script on updates.
if ('serviceWorker' in navigator) {
  navigator.serviceWorker.register('/sw.js', { updateViaCache: 'none' }).catch(() => {})
}

// Recover cleanly if a stale cached index.html references an outdated Vite chunk after a PC update
addEventListener('vite:preloadError', e => {
  const key = 'pcc.chunkReload'
  const last = Number(sessionStorage.getItem(key) || '0')
  if (Date.now() - last > 15_000) {
    e.preventDefault() // only when reloading: otherwise the page must see the real error
    sessionStorage.setItem(key, String(Date.now()))
    location.reload()
  }
})

// the interface keeps its size: no browser zoom from Ctrl+wheel (also a trackpad pinch), Ctrl +/- or a pinch on iPhone (Ctrl+0 stays: it only brings back 100%).
// Listeners only cancel the browser's default: the remote desktop still gets these events and handles them itself.
addEventListener('wheel', e => { if (e.ctrlKey) e.preventDefault() }, { passive: false })
addEventListener('keydown', e => { if ((e.ctrlKey || e.metaKey) && ['+', '-', '=', '_'].includes(e.key)) e.preventDefault() })
for (const t of ['gesturestart', 'gesturechange', 'gestureend']) addEventListener(t, e => e.preventDefault(), { passive: false })
// iOS Safari shows :active (every press highlight in the app) only where a touchstart listener exists; an empty passive one costs nothing
addEventListener('touchstart', () => {}, { passive: true })

async function loadAppWithRetry() {
  const delays = [300, 900]
  for (let i = 0; ; i++) {
    try { return (await import('./App.svelte')).default }
    catch (err) {
      if (i >= delays.length) throw err
      await new Promise(r => setTimeout(r, delays[i]))
    }
  }
}

function renderBootFallback(target: HTMLElement) {
  target.innerHTML = ''
  const wrap = document.createElement('main')
  wrap.style.cssText = 'min-height:100vh;display:grid;place-items:center;padding:24px;text-align:center;'
  const card = document.createElement('div')
  card.style.cssText = 'max-width:360px;width:100%;padding:22px;border-radius:18px;background:var(--surface, #16181f);box-shadow:var(--edge, none);'
  const title = document.createElement('h1')
  title.style.cssText = 'margin:0 0 8px;font-size:20px;'
  title.textContent = t('Connection lost')
  const detail = document.createElement('p')
  detail.style.cssText = 'margin:0 0 16px;opacity:0.76;font-size:14px;'
  detail.textContent = t('The PC is not responding: check the connection')
  const btn = document.createElement('button')
  btn.className = 'primary'
  btn.textContent = t('Try again')
  btn.onclick = () => location.reload()
  card.append(title, detail, btn)
  wrap.append(card)
  target.append(wrap)
  const retry = () => { if (!document.hidden) location.reload() }
  addEventListener('online', retry, { once: true })
  document.addEventListener('visibilitychange', retry)
}

// the interface is imported after the language's dictionary: texts picked while its modules load are already translated
await ready
const target = document.getElementById('app')!
let app: ReturnType<typeof mount> | undefined
try {
  const App = await loadAppWithRetry()
  app = mount(App, { target })
} catch (err) {
  console.error(err)
  renderBootFallback(target)
}
export default app
