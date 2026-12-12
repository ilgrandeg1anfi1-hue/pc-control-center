// Hero screen turn-on, nav rule and mobile menu, demo tabs, and videos that play only while visible.
const still = matchMedia('(prefers-reduced-motion: reduce)').matches

const stage = document.querySelector('.stage')
if (stage) {
  const v = stage.querySelector('video')
  const on = () => requestAnimationFrame(() => stage.classList.add('is-on'))
  v.readyState >= 2 ? on() : (v.addEventListener('loadeddata', on), v.addEventListener('error', on))
  setTimeout(on, 2500) // never leave the screen dark if the video is slow
}

const nav = document.querySelector('.nav')
const mark = () => nav.classList.toggle('is-scrolled', scrollY > 8)
addEventListener('scroll', mark, { passive: true }); mark()

const toggle = document.querySelector('.nav__toggle'), menu = document.getElementById('menu')
const setMenu = open => { toggle.setAttribute('aria-expanded', open); menu.classList.toggle('is-open', open) }
toggle.addEventListener('click', () => setMenu(toggle.getAttribute('aria-expanded') !== 'true'))
menu.addEventListener('click', e => { if (e.target.closest('a')) setMenu(false) })
addEventListener('keydown', e => { if (e.key === 'Escape' && menu.classList.contains('is-open')) { setMenu(false); toggle.focus() } })
matchMedia('(min-width: 901px)').addEventListener('change', () => setMenu(false))

// Videos: muted loops that play while on screen. With reduced motion they stay still, with controls to play by hand.
const visible = new Set()
const sync = v => (visible.has(v) && !v.closest('[hidden]') ? v.play().catch(() => {}) : v.pause())
const videos = [...document.querySelectorAll('video')]
if (still) videos.forEach(v => { v.controls = true; v.removeAttribute('aria-hidden') })
else {
  const io = new IntersectionObserver(es => es.forEach(e => { e.isIntersecting ? visible.add(e.target) : visible.delete(e.target); sync(e.target) }), { threshold: .25 })
  videos.forEach(v => io.observe(v))
}

// Demo tabs (WAI-ARIA tabs pattern: arrows move, Home/End jump)
const tabs = [...document.querySelectorAll('.demo [role="tab"]')]
const select = t => {
  tabs.forEach(x => {
    const on = x === t, panel = document.getElementById(x.getAttribute('aria-controls'))
    x.setAttribute('aria-selected', on); x.tabIndex = on ? 0 : -1; panel.hidden = !on
    panel.querySelectorAll('video').forEach(v => { if (!on) v.pause(); else if (!still) { visible.add(v); v.currentTime = 0; sync(v) } })
  })
}
tabs.forEach((t, i) => {
  t.addEventListener('click', () => select(t))
  t.addEventListener('keydown', e => {
    const k = { ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 }[e.key]
    const n = k ? tabs[(i + k + tabs.length) % tabs.length] : e.key === 'Home' ? tabs[0] : e.key === 'End' ? tabs.at(-1) : null
    if (n) { e.preventDefault(); n.focus(); select(n) }
  })
})
