import './ts-loader.mjs'
import assert from 'node:assert/strict'
import test from 'node:test'

const store = new Map()
const attrs = {}
globalThis.localStorage ??= {
  getItem: k => (store.has(k) ? store.get(k) : null),
  setItem: (k, v) => store.set(k, String(v)),
  removeItem: k => store.delete(k),
}
globalThis.location ??= { protocol: 'http:', host: '127.0.0.1:47100', pathname: '/', origin: 'http://127.0.0.1:47100' }
globalThis.history ??= { pushState: (_s, _t, url) => { globalThis.location.pathname = url }, replaceState: (_s, _t, url) => { globalThis.location.pathname = url } }
globalThis.window ??= globalThis
globalThis.window.scrollTo ??= () => {}
globalThis.addEventListener ??= () => {}
globalThis.matchMedia ??= () => ({ matches: false })
globalThis.document ??= {
  documentElement: { dataset: {} },
  querySelector: () => ({ setAttribute: (k, v) => { attrs[k] = v } }),
  addEventListener: () => {},
}
globalThis.$state ??= (v => v)

const { auth, setMode, applyTheme, navigate, route, live, recent, applyMetricsFrame } = await import('../web/src/lib/state.svelte.ts')

test('setMode switches between active and paused and clears stale metrics', () => {
  live.metrics = { cpu: 50 }
  recent.push({ cpu: 50 })
  setMode({ mode: 'paused', until: 123456 })
  assert.equal(auth.mode, 'paused')
  assert.equal(live.modeUntil, 123456)
  assert.equal(live.metrics, null)
  assert.equal(recent.length, 0)
  setMode({ mode: 'active', until: null })
  assert.equal(auth.mode, 'active')
  assert.equal(live.modeUntil, null)
})

test('applyTheme updates dataset and theme-color meta', () => {
  applyTheme('light')
  assert.equal(globalThis.document.documentElement.dataset.theme, 'light')
  assert.equal(attrs.content, '#f2f2f7')
  applyTheme('dark')
  assert.equal(globalThis.document.documentElement.dataset.theme, 'dark')
  assert.equal(attrs.content, '#000000')
})

test('navigate updates route.path and location.pathname', () => {
  navigate('/files')
  assert.equal(route.path, '/files')
  assert.equal(globalThis.location.pathname, '/files')
  navigate('/', true)
  assert.equal(route.path, '/')
})

test('applyMetricsFrame merges delta updates onto previous snapshot', () => {
  recent.length = 0
  applyMetricsFrame({ ts: 1000, uptime: 10, cpu: { load: 12 }, ram: { used: 4, total: 16 }, volumes: [{ letter: 'C:' }] })
  applyMetricsFrame({ ts: 2000, uptime: 11, delta: true, cpu: { load: 24 } })
  assert.equal(live.metrics.ts, 2000)
  assert.equal(live.metrics.cpu.load, 24)
  assert.equal(live.metrics.ram.used, 4)
  assert.equal(live.metrics.volumes.length, 1)
  assert.equal(live.metrics.delta, undefined)
  assert.equal(recent.length, 2)
})
