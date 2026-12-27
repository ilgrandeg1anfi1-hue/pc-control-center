<script lang="ts">
  // The PC's screen lights the room behind the controls: this is what their glass lets through.
  // It never leaves the graphics card. Reading even a few pixels back stopped a phone for 30-50 ms, and a new CSS gradient as wide as the page for 100.
  let { source, on, fps }: { source: HTMLCanvasElement; on: boolean; fps: number } = $props()
  const W = 384, H = 216 // no smaller: under 257×256 pixels in all, a browser may keep a canvas out of the graphics card
  // which part of the picture (left, top; half as wide, 0.6 as high) lights which part of the page (centre; half its size, in parts of the longer side), and how much
  const glows = [
    { part: [0, 0], at: [-0.04, -0.1], size: [0.7, 0.55], much: 0.7 },
    { part: [0.25, 0.2], at: [0.04, 0.66], size: [0.48, 0.36], much: 0.58 },
    { part: [0.5, 0.4], at: [1, 0.88], size: [0.6, 0.5], much: 0.62 },
  ]
  let out: HTMLCanvasElement

  $effect(() => {
    if (!on || getComputedStyle(out).display === 'none') return
    // above: the light as it should be. Below: three round masks, and room to mix their colors
    const desk = document.createElement('canvas')
    desk.width = W; desk.height = H * 2
    const g = desk.getContext('2d')!, o = out.getContext('2d', { alpha: false })!
    glows.forEach((_, i) => {
      const mask = g.createRadialGradient(64 + i * 128, H + 64, 0, 64 + i * 128, H + 64, 64)
      for (const [at, a] of [[0, 1], [0.2, 0.74], [0.4, 0.42], [0.6, 0.17], [0.8, 0.04], [1, 0]]) mask.addColorStop(at, `rgba(0, 0, 0, ${a})`)
      g.fillStyle = mask
      g.fillRect(i * 128, H, 128, 128)
    })
    g.imageSmoothingQuality = 'medium'
    const y = H + 140
    let drawn = 0, left = 0, was = ''
    const timer = setInterval(() => {
      const bg = getComputedStyle(out).backgroundColor
      if (fps || bg !== was) left = 20 // with a still picture it goes on until the light has settled
      if (!left || document.hidden) return
      left--; was = bg
      // the picture in 16×10 pixels; then only its hue and saturation, with a lightness between 0.18 and 0.42
      const draw = (mode: GlobalCompositeOperation, alpha: number) => { g.globalCompositeOperation = mode; g.globalAlpha = alpha }
      draw('source-over', 1)
      g.drawImage(source, 0, y, 16, 10)
      g.fillStyle = '#3c3c3c'; g.fillRect(32, y, 16, 10)
      draw('source-over', 0.24); g.drawImage(source, 32, y, 16, 10)
      draw('luminosity', 1); g.drawImage(desk, 32, y, 16, 10, 0, y, 16, 10)
      draw('source-over', 0.72)
      if (document.documentElement.dataset.theme === 'light') { g.fillStyle = '#fff'; g.fillRect(0, y, 16, 10) }
      draw('source-over', 1)
      g.fillStyle = bg; g.fillRect(0, 0, W, H)
      const long = Math.max(innerWidth, innerHeight)
      glows.forEach(({ part, at, size, much }, i) => {
        draw('source-over', 1)
        g.drawImage(desk, part[0] * 16, y + part[1] * 10, 8, 6, 64 + i * 4, y, 1, 1) // its average
        draw('source-atop', 1); g.imageSmoothingEnabled = false
        g.drawImage(desk, 64 + i * 4, y, 1, 1, i * 128, H, 128, 128) // the mask in that color
        draw('source-over', much); g.imageSmoothingEnabled = true
        const w = (size[0] * long / innerWidth) * W, h = (size[1] * long / innerHeight) * H
        g.save(); g.beginPath(); g.rect(0, 0, W, H); g.clip()
        g.drawImage(desk, i * 128, H, 128, 128, at[0] * W - w, at[1] * H - h, w * 2, h * 2)
        g.restore()
      })
      o.globalAlpha = drawn++ ? 0.16 : 1 // little by little: a film does not make the room flash
      o.drawImage(desk, 0, 0, W, H, 0, 0, W, H)
    }, 250)
    return () => clearInterval(timer)
  })
</script>

<canvas class:on bind:this={out} width={W} height={H} aria-hidden="true"></canvas>

<style>
  canvas { position: absolute; inset: 0; z-index: -1; width: 100%; height: 100%; background: var(--bg); opacity: 0; transition: opacity 1.2s var(--ease); pointer-events: none; }
  .on { opacity: 1; }
  @media (prefers-reduced-transparency: reduce) { canvas { display: none; } }
</style>
