// 2FA end to end: enable from Settings (codes computed here from the shown key), login with TOTP, with a recovery code,
// wrong code refused, then disable. Leaves 2FA off. Usage: node totp.mjs <baseUrl> <outDir> (password: password-di-prova).
import { createHmac } from 'node:crypto'
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const b32 = s => { const a = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'; let bits = '', out = []; for (const ch of s.replace(/\s/g, '')) bits += a.indexOf(ch).toString(2).padStart(5, '0'); for (let i = 0; i + 8 <= bits.length; i += 8) out.push(parseInt(bits.slice(i, i + 8), 2)); return Buffer.from(out) }
const totp = (key, step) => { const m = Buffer.alloc(8); m.writeBigUInt64BE(BigInt(step)); const h = createHmac('sha1', key).update(m).digest(); const o = h[19] & 15; return String((h.readUInt32BE(o) & 0x7fffffff) % 1e6).padStart(6, '0') }
const step = () => Math.floor(Date.now() / 30000)

const browser = await launch()
const ctx = await browser.newContext({ viewport: viewports.phone })
const page = await ctx.newPage()
page.on('console', m => m.type() === 'error' && !/status of 40[01349]/.test(m.text()) && errors.push('console: ' + m.text()))
page.on('pageerror', e => errors.push('pageerror: ' + e.message))
const login = async (code) => {
  await page.goto(base)
  await page.getByLabel('Password', { exact: true }).fill('password-di-prova')
  await page.getByRole('button', { name: 'Accedi' }).click()
  if (code === undefined) return
  await page.getByLabel(/Codice dell'app/).fill(code)
  await page.getByRole('button', { name: 'Accedi' }).click()
}
const logout = () => page.request.post(base + '/api/auth/logout', { headers: { 'X-PCC': '1' } })

await login()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
await page.request.post(base + '/api/auth/confirm', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/settings/two-step')
await page.getByRole('heading', { name: 'Verifica in due passaggi' }).scrollIntoViewIfNeeded()
await page.getByRole('button', { name: 'Attiva' }).click()
await page.getByRole('img', { name: /Codice QR/ }).waitFor()
ok(await page.getByRole('link', { name: /Aggiungi direttamente/ }).getAttribute('href').then(h => h.startsWith('otpauth://totp/')), 'otpauth link offered')
const key = b32(await page.locator('.sel').innerText())
await page.screenshot({ path: `${out}/totp-setup.png` })
await page.getByLabel('Codice di verifica').fill('000000')
await page.getByRole('button', { name: 'Attiva' }).click()
await page.getByText(/Codice non valido/).waitFor()
ok(true, 'wrong setup code refused')
await page.getByLabel('Codice di verifica').fill(totp(key, step()))
await page.getByRole('button', { name: 'Attiva' }).click()
await page.getByText('Codici di recupero').waitFor()
const codes = await page.locator('.codes li').allInnerTexts()
ok(codes.length === 8, '8 recovery codes shown once')
await page.getByRole('button', { name: 'Li ho salvati' }).click()
await page.getByText(/Attiva. Codici di recupero rimasti: 8/).waitFor()

await logout()
await login()
await page.getByLabel(/Codice dell'app/).waitFor()
ok(true, 'login asks for the code after the password')
await page.getByLabel(/Codice dell'app/).fill('123456')
await page.getByRole('button', { name: 'Accedi' }).click()
await page.getByText('Codice di verifica non valido').waitFor()
ok(true, 'wrong code refused')
await page.getByLabel(/Codice dell'app/).fill(totp(key, step() + 1)) // the step used to enable is spent
await page.getByRole('button', { name: 'Accedi' }).click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
ok(true, 'login with TOTP')

await logout()
await login(codes[0])
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
ok(true, 'login with a recovery code')
await logout()
await login(codes[0])
await page.getByText('Codice di verifica non valido').waitFor()
ok(true, 'recovery code works once')
await page.getByLabel(/Codice dell'app/).fill(codes[1])
await page.getByRole('button', { name: 'Accedi' }).click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()

await page.request.post(base + '/api/auth/confirm', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/settings/two-step')
await page.getByText(/Codici di recupero rimasti: 6/).waitFor()
await page.getByRole('button', { name: 'Disattiva' }).click()
await page.getByLabel(/Per disattivarla/).fill('000000')
await page.getByRole('button', { name: 'Disattiva' }).click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Disattiva' }).click()
await page.getByText(/non valido/i).waitFor()
await page.getByRole('alertdialog').waitFor({ state: 'detached' }) // still fading out: its button would match too
ok(true, 'disable refused with a wrong code')
// a recovery code: the current TOTP step was just used to log in, and a code is never accepted twice
await page.getByLabel(/Per disattivarla/).fill(codes[2])
await page.getByRole('button', { name: 'Disattiva' }).click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Disattiva' }).click()
await page.getByText(/Al login, oltre alla password/).waitFor()
await logout()
await login()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
ok(true, 'disabled: password alone again')

await browser.close()
console.log(errors.length ? `FAILED (${errors.length})\n` + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
