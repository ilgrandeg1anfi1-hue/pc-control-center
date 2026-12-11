import { mount } from 'svelte'
import './app.css'
import { ready } from './lib/i18n'

// the interface is imported after the language's dictionary: texts picked while its modules load are already translated
await ready
const { default: App } = await import('./App.svelte')
export default mount(App, { target: document.getElementById('app')! })

// the interface keeps its size: no browser zoom from Ctrl+wheel (also a trackpad pinch), Ctrl +/- or a pinch on iPhone (Ctrl+0 stays: it only brings back 100%).
// Listeners only cancel the browser's default: the remote desktop still gets these events and handles them itself.
addEventListener('wheel', e => { if (e.ctrlKey) e.preventDefault() }, { passive: false })
addEventListener('keydown', e => { if ((e.ctrlKey || e.metaKey) && ['+', '-', '=', '_'].includes(e.key)) e.preventDefault() })
for (const t of ['gesturestart', 'gesturechange', 'gestureend']) addEventListener(t, e => e.preventDefault(), { passive: false })
// iOS Safari shows :active (every press highlight in the app) only where a touchstart listener exists; an empty passive one costs nothing
addEventListener('touchstart', () => {}, { passive: true })

// offline copy of the interface (see public/sw.js); browsers allow it only over https or on localhost
if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(() => {})
