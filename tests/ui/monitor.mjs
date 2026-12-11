// Phase 3 UI check: dashboard tiles, monitor charts, processes, sensors. Usage: node monitor.mjs <baseUrl> <outDir> (password: password-di-prova)
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
const ctx = await browser.newContext({ viewport: viewports.desktop })
const page = await ctx.newPage()
page.on('console', m => m.type() === 'error' && !/status of 40[13]/.test(m.text()) && errors.push('console: ' + m.text()))
page.on('pageerror', e => errors.push('pageerror: ' + e.message))

await page.goto(base)
await page.getByLabel('Password', { exact: true }).fill('password-di-prova')
await page.getByRole('button', { name: 'Accedi' }).click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
await page.waitForTimeout(4000) // a few live samples for the sparklines
for (const t of ['CPU', 'GPU', 'Memoria', 'Rete', 'Archiviazione']) ok(await page.getByRole('heading', { name: t, exact: true }).isVisible(), `dashboard tile ${t}`)
ok(await page.locator('svg path').count() > 4, 'sparklines drawn')
await page.screenshot({ path: `${out}/dashboard-desktop.png` })

await page.getByRole('link', { name: /CPU/ }).first().click()
await page.locator('.chart canvas').waitFor()
await page.waitForTimeout(1500)
ok(await page.getByRole('button', { name: 'CPU' }).getAttribute('aria-pressed') === 'true', 'monitor opens on CPU')
await page.screenshot({ path: `${out}/monitor-cpu.png` })
await page.getByRole('button', { name: '24 ore' }).click()
await page.waitForTimeout(800)

await page.getByRole('button', { name: 'Processi' }).click()
await page.getByText('explorer', { exact: false }).first().waitFor()
await page.getByLabel('Cerca processi').fill('csrss')
ok(await page.getByTitle('Processo di sistema').count() > 0, 'critical processes have no kill button')
await page.getByLabel('Cerca processi').fill('')
await page.screenshot({ path: `${out}/monitor-processes.png` })

await page.getByRole('button', { name: 'Sensori' }).click()
await page.locator('.sgroup').first().waitFor()
const groups = (await (await page.request.get(base + '/api/sensors')).json()).groups.length // how many depends on the PC: HWiNFO running, elevated or not
ok(groups > 0 && await page.locator('.sgroup').count() === groups, `sensor groups listed (${groups})`)
await page.getByLabel('Cerca sensori').fill('temp')
await page.waitForTimeout(300)
await page.screenshot({ path: `${out}/monitor-sensors.png` })

for (const theme of ['dark', 'light']) {
  await page.evaluate(t => localStorage.setItem('theme', t), theme)
  for (const name of ['phone', 'ipad']) {
    const vp = viewports[name]
    const c = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true, storageState: await ctx.storageState() })
    const p = await c.newPage()
    p.on('pageerror', e => errors.push('pageerror: ' + e.message))
    await p.goto(base + '/')
    await p.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
    await p.waitForTimeout(2500)
    const overflow = await p.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)
    ok(!overflow, `${name} ${theme}: no horizontal overflow on dashboard`)
    await p.screenshot({ path: `${out}/dashboard-${name}-${theme}.png`, fullPage: true })
    await p.goto(base + '/monitor/gpu0')
    await p.locator('.chart canvas').waitFor()
    await p.waitForTimeout(1200)
    ok(!(await p.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)), `${name} ${theme}: no horizontal overflow on monitor`)
    await p.screenshot({ path: `${out}/monitor-${name}-${theme}.png`, fullPage: true })
    await c.close()
  }
}

await browser.close()
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
