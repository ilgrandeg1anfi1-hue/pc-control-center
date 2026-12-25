// Connected devices: a second device appears in Settings, "Disconnetti" (with the password) really signs it out.
// Usage: node sessions.mjs <baseUrl>   (password "password-di-prova")
import { launch, viewports } from './pw.mjs'
const [base] = process.argv.slice(2)
let fails = 0
const check = (ok, what) => { console.log(ok ? 'ok  ' : 'FAIL', what); if (!ok) fails++ }

const browser = await launch()
async function signedIn(ua) {
  const ctx = await browser.newContext({ viewport: viewports.phone, userAgent: ua })
  const page = await ctx.newPage()
  await page.goto(base)
  await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.reload()
  await page.locator('.shell').waitFor()
  return page
}
const me = await signedIn(undefined)
const phone = await signedIn('Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1')

await me.goto(base + '/settings/devices')
const row = me.locator('.row', { hasText: 'iPhone · Safari' }).first() // newest first: earlier runs may have left older ones
await row.waitFor().then(() => check(true, 'second device listed as "iPhone · Safari"'), () => check(false, 'second device listed as "iPhone · Safari"'))
check(await me.getByText('Questo dispositivo', { exact: true }).isVisible(), 'current device marked')

await row.getByRole('button', { name: 'Disconnetti' }).click()
await me.getByRole('alertdialog').getByRole('button', { name: 'Disconnetti' }).click()
await me.getByLabel('Password', { exact: true }).fill('password-di-prova')
await me.getByRole('button', { name: 'Conferma' }).click()
await me.getByText('Dispositivo disconnesso').waitFor().then(() => check(true, 'revoked with password confirmation'), () => check(false, 'revoked with password confirmation'))

const st = await phone.request.get(base + '/api/auth/state').then(r => r.json())
check(st.authenticated === false, 'revoked device is signed out on the PC side')
await phone.getByLabel('Password', { exact: true }).waitFor({ timeout: 15000 }).then(() => check(true, 'revoked device shows the login screen'), () => check(false, 'revoked device shows the login screen'))
check((await me.request.get(base + '/api/auth/state').then(r => r.json())).authenticated, 'this device stays signed in')

await browser.close()
console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
