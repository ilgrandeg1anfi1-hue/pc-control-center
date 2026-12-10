// Remote desktop UI check in a real browser (Edge: WebCodecs H.264). Usage: node remote.mjs <baseUrl> <outDir>
// Does not send input to the PC: it only watches the stream.
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
for (const [name, vp] of [['desktop', viewports.desktop], ['phoneLand', viewports.phoneLand], ['phone', viewports.phone]]) {
  const ctx = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: !!vp.isMobile, hasTouch: !!vp.hasTouch })
  const page = await ctx.newPage()
  page.on('pageerror', e => errors.push('pageerror: ' + e.message))
  page.on('console', m => m.type() === 'error' && !/status of 40[13]/.test(m.text()) && errors.push('console: ' + m.text()))
  await page.goto(base + '/desktop')
  await page.getByLabel('Password', { exact: true }).fill('password-di-prova')
  await page.getByRole('button', { name: 'Accedi' }).click()
  await page.locator('.remote canvas').first().waitFor()
  await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 15000 })
  await page.waitForTimeout(2500)
  const painted = await page.evaluate(() => {
    const c = document.querySelector('.screen canvas')
    return { w: c.width, h: c.height }
  })
  ok(painted.w > 0 && painted.h > 0, `${name}: video frames painted (${painted.w}x${painted.h})`)
  const fit = await page.evaluate(() => {
    const v = document.querySelector('.viewport').getBoundingClientRect(), s = document.querySelector('.screen').getBoundingClientRect()
    return s.left >= v.left - 1 && s.right <= v.right + 1 && s.top >= v.top - 1 && s.bottom <= v.bottom + 1
  })
  ok(fit, `${name}: screen fits the viewport`)
  ok(!(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)), `${name}: no horizontal overflow`)
  if (name !== 'desktop') await page.getByRole('button', { name: 'Tasti', exact: true }).click() // on a phone the key bar opens on demand
  ok(await page.locator('.shortcuts button', { hasText: 'Alt+Tab' }).isVisible(), `${name}: shortcut bar shown`)
  ok(await page.waitForFunction(() => / \d+ ms/.test(document.querySelector('.state')?.textContent ?? ''), null, { timeout: 8000 }).then(() => true, () => false), `${name}: round trip reported by the PC`)
  if (name === 'desktop') {
    await page.getByRole('button', { name: 'Tasti', exact: true }).click()
    ok(!(await page.locator('.shortcuts').count()), `${name}: shortcut bar hides`)
    await page.getByRole('button', { name: 'Tasti', exact: true }).click()
    await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
    await page.getByText(/Volume del PC/).waitFor()
    await page.getByLabel('Mostra statistiche sullo schermo').check()
    await page.screenshot({ path: `${out}/remote-${name}-settings.png` })
    await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
    ok(await page.locator('.stats', { hasText: 'rete (ping)' }).isVisible(), `${name}: stats overlay`)
    const st = await page.locator('.stats').textContent()
    ok(/codifica [\d,]+ ms/.test(st) && /decodifica [\d,]+ ms/.test(st) && /cattura [\d,]+ ms/.test(st) && /avc1\./.test(st), `${name}: overlay splits the latency (${st.replace(/\s+/g, ' ').trim()})`)
    await page.getByRole('button', { name: 'Attiva audio' }).click()
    await page.waitForTimeout(1500)
    ok(await page.evaluate(() => typeof AudioDecoder !== 'undefined'), `${name}: browser can decode Opus (AudioDecoder)`)
  }
  await page.screenshot({ path: `${out}/remote-${name}.png` })
  await ctx.close()
}
await browser.close()
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
