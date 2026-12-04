// Turns the hero screen on once its screenshot has loaded, and draws the nav rule after scrolling.
const stage = document.querySelector('.stage')
if (stage) {
  const img = stage.querySelector('.monitor img')
  const on = () => requestAnimationFrame(() => stage.classList.add('is-on'))
  img.complete ? on() : (img.addEventListener('load', on), img.addEventListener('error', on))
  setTimeout(on, 2500) // never leave the screen dark if the image is slow
}
const nav = document.querySelector('.nav')
const mark = () => nav.classList.toggle('is-scrolled', scrollY > 8)
addEventListener('scroll', mark, { passive: true }); mark()
