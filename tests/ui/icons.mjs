// Renders web/public/icon.svg to the PNG sizes the manifest and iOS need. Usage: node tests/ui/icons.mjs
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { launch } from './pw.mjs'
const dir = new URL('../../web/public/', import.meta.url)
const svg = readFileSync(new URL('icon.svg', dir), 'utf8')
const browser = await launch()
for (const size of [180, 192, 512]) {
  const page = await browser.newPage({ viewport: { width: size, height: size } })
  // iOS rounds the corners itself, so its icon is full-bleed
  const art = size === 180 ? svg.replace('rx="112"', 'rx="0"') : svg
  await page.setContent(`<style>html,body{margin:0;background:transparent}svg{width:${size}px;height:${size}px;display:block}</style>${art}`)
  await page.screenshot({ path: fileURLToPath(new URL(`icon-${size}.png`, dir)), omitBackground: true })
  await page.close()
}
await browser.close()
console.log('ok')
