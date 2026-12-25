// Remote desktop UI check in a real browser (Edge: WebCodecs H.264). Usage: node remote.mjs <baseUrl> <outDir>
// Does not send input to the PC: it only watches the stream.
import { guardInput, launch, signIn, streaming, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
for (const [name, vp] of [['desktop', viewports.desktop], ['phoneLand', viewports.phoneLand], ['phone', viewports.phone]]) {
  const ctx = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: !!vp.isMobile, hasTouch: !!vp.hasTouch })
  await guardInput(ctx)
  const page = await ctx.newPage()
  page.on('pageerror', e => errors.push('pageerror: ' + e.message))
  page.on('console', m => m.type() === 'error' && !/status of 40[13]/.test(m.text()) && errors.push('console: ' + m.text()))
  await signIn(page, base)
  await page.goto(base + '/desktop')
  await page.locator('.stage canvas').first().waitFor()
  await streaming(page)
  await page.waitForTimeout(2500)
  const painted = await page.evaluate(() => {
    const c = document.querySelector('.stage canvas')
    return { w: c.width, h: c.height }
  })
  ok(painted.w > 0 && painted.h > 0, `${name}: video frames painted (${painted.w}x${painted.h})`)
  const fit = await page.evaluate(() => {
    const v = document.querySelector('.stage').getBoundingClientRect(), s = document.querySelector('.stage canvas').getBoundingClientRect()
    return s.left >= v.left - 1 && s.right <= v.right + 1 && s.top >= v.top - 1 && s.bottom <= v.bottom + 1
  })
  ok(fit, `${name}: screen fits the viewport`)
  ok(!(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)), `${name}: no horizontal overflow`)
  const bar = page.locator(name === 'desktop' ? '.bar' : '.rc')
  const open = async what => { if (name === 'desktop') await page.mouse.move(720, 4); await bar.getByRole('button', { name: what, exact: true }).click(); await page.locator('.panel').waitFor() }
  const close = async () => { await page.getByRole('button', { name: 'Fatto', exact: true }).click(); await page.locator('.panel').waitFor({ state: 'detached' }) }
  await open('Azioni')
  ok(await page.locator('.panel').getByRole('button', { name: 'Cambia app' }).isVisible(), `${name}: the keys open`)
  await close()
  if (name !== 'phoneLand') ok(await page.waitForFunction(() => /\d+ ms/.test(document.querySelector('.status')?.textContent ?? ''), null, { timeout: 8000 }).then(() => true, () => false), `${name}: round trip shown`)
  if (name === 'desktop') {
    await open('Opzioni')
    await page.locator('.panel').getByRole('button', { name: 'Audio', exact: true }).click()
    await page.getByLabel('Volume del PC').waitFor()
    await page.screenshot({ path: `${out}/remote-${name}-settings.png` })
    await close()
    const st = await page.locator('.stats').textContent()
    ok(/rete \(ping\)/.test(st) && /codifica [\d,]+ ms/.test(st) && /decodifica [\d,]+ ms/.test(st) && /cattura [\d,]+ ms/.test(st) && /avc1\./.test(st), `${name}: overlay splits the latency (${st.replace(/\s+/g, ' ').trim()})`)
    await page.mouse.move(720, 4)
    await page.getByRole('button', { name: 'Audio del PC' }).click()
    await page.waitForTimeout(1500)
    ok(await page.evaluate(() => typeof AudioDecoder !== 'undefined'), `${name}: browser can decode Opus (AudioDecoder)`)
  }
  await page.screenshot({ path: `${out}/remote-${name}.png` })
  await ctx.close()
}
await browser.close()
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
