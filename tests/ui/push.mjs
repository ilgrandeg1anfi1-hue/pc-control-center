// Notifications: the switch for when the app is closed, "tell me when it closes", and the notice inside the open page.
// No push service is reached: the browser's subscription is played here, and so is the PC's answer about it (the real one is in PushTests.cs).
// Usage: node push.mjs http://localhost:<port> <outDir> (password: password-di-prova). It follows and ends only a process of its own.
import { spawn } from 'node:child_process'
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
const ctx = await browser.newContext({ viewport: viewports.phone, screen: viewports.phone, isMobile: true, hasTouch: true, permissions: ['notifications'] })
await ctx.addInitScript(() => {
  let mine = null
  PushManager.prototype.getSubscription = async () => mine
  PushManager.prototype.subscribe = async options => (mine = { options, toJSON: () => ({ endpoint: 'https://web.push.apple.com/test', keys: { p256dh: 'device', auth: 'secret' } }), unsubscribe: async () => !(mine = null) })
})
let remembered = false
const told = []
await ctx.route('**/api/push', r => r.request().method() === 'GET' ? r.fulfill({ json: { key: 'AQID', remembered } }) : (told.push(r.request().postDataJSON()), r.fulfill({ status: 200 })))
await ctx.route('**/api/push/off', r => { told.push('off'); r.fulfill({ status: 200 }) })
const page = await ctx.newPage()
page.setDefaultTimeout(8000)
page.on('console', m => m.type() === 'error' && !/status of 40[0134]/.test(m.text()) && errors.push('console: ' + m.text()))
page.on('pageerror', e => errors.push('pageerror: ' + e.message))
const shot = async name => { await page.waitForTimeout(400); await page.screenshot({ path: `${out}/${name}.png` }) }
const wide = () => page.evaluate(() => document.documentElement.scrollWidth > innerWidth)

await ctx.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/notifications')
await page.getByText('accedi di nuovo con “Ricorda questo dispositivo”').waitFor()
const toggle = page.getByRole('switch', { name: /Anche ad app chiusa/ })
ok(!(await toggle.count()), 'a device that is not remembered is told why it cannot have them')
await shot('push-not-remembered')

remembered = true
await page.reload()
await toggle.waitFor()
ok(!(await toggle.isChecked()) && !told.length, 'off until it is turned on')
await toggle.click()
await page.waitForFunction(() => document.querySelector('[role=switch]').checked && !document.querySelector('[aria-busy=true]'))
ok(JSON.stringify(told) === JSON.stringify([{ endpoint: 'https://web.push.apple.com/test', key: 'device', auth: 'secret', lang: 'it' }]), 'turned on, the PC gets the address, its keys and the language')
await shot('push-on')
await toggle.click()
await page.waitForFunction(() => !document.querySelector('[role=switch]').checked)
ok(told.at(-1) === 'off', 'turned off')

const child = spawn(process.execPath, ['-e', 'setTimeout(() => {}, 90000)'])
await page.goto(base + '/monitor/processes')
await page.getByLabel('Cerca processi').fill(String(child.pid))
const bell = page.getByRole('button', { name: 'Avvisami quando si chiude node' })
await bell.click()
await page.getByRole('heading', { name: 'Notifiche anche ad app chiusa?' }).waitFor()
await shot('push-offer')
await page.getByRole('button', { name: 'Attiva', exact: true }).click()
await page.waitForFunction(() => !document.querySelector('.scrim'))
ok(told.at(-1)?.key === 'device', 'following the first program offers them')
ok(await bell.getAttribute('aria-pressed') === 'true', 'the program is followed')
await page.getByLabel('Cerca processi').fill('')
await shot('push-processes')
ok(!(await wide()), 'the processes fit the screen')
await page.reload()
await page.getByLabel('Cerca processi').fill(String(child.pid))
await page.waitForFunction(() => document.querySelector('.proc button[aria-pressed=true]'))
ok(true, 'and still is when the page is opened again')

await page.goto(base + '/apps')
await page.getByRole('button', { name: 'Aperte' }).click()
await page.waitForTimeout(600)
await shot('push-windows')
ok(!(await wide()), 'the open windows fit the screen')
child.kill()
await page.locator('.toast', { hasText: 'node si è chiuso' }).waitFor()
await shot('push-toast')
ok(true, 'its end shows up in the page that is open')
await page.goto(base + '/notifications')
await page.locator('.msg', { hasText: 'node si è chiuso' }).waitFor()
ok(!(await page.locator('.toast').count()), 'and stays in the list')
await shot('push-list')

await browser.close()
console.log(errors.length ? 'ERRORS\n' + errors.join('\n') : 'OK')
process.exit(errors.length ? 1 : 0)
