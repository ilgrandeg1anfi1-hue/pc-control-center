// Face ID in place of the password, with a virtual authenticator in the browser: offered after the password, it confirms and signs in, a refusal leaves
// the password, two-step verification asks for its code, and Settings turns it off. Only sign-ins and sessions of the test server are touched.
// The page believes it is on a phone: the PC never takes a key from itself, so its answers about keys are played here (the real ones are in PasskeyTests.cs).
// Usage: node passkey.mjs http://localhost:<port> <outDir> (password: password-di-prova; by name, because browsers refuse it on 127.0.0.1).
import { createPublicKey, randomBytes, verify, createHash } from 'node:crypto'
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const password = 'password-di-prova', h = { 'X-PCC': '1' }

const browser = await launch()
const phone = { viewport: viewports.phone, screen: viewports.phone, isMobile: true, hasTouch: true, userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1' }
const ctx = await browser.newContext(phone)
const page = await ctx.newPage()
page.setDefaultTimeout(8000)
page.on('console', m => m.type() === 'error' && !/status of 40[0134]/.test(m.text()) && errors.push('console: ' + m.text()))
page.on('pageerror', e => errors.push('pageerror: ' + e.message))
const cdp = await ctx.newCDPSession(page)
await cdp.send('WebAuthn.enable')
const { authenticatorId } = await cdp.send('WebAuthn.addVirtualAuthenticator', { options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true } })
const recognized = isUserVerified => cdp.send('WebAuthn.setUserVerified', { authenticatorId, isUserVerified })

// the PC's part, as in AuthApi.cs
let key = null, challenge, code = null, expired = false
const b64 = s => Buffer.from(s, 'base64url')
const asked = (d, type) => { const c = JSON.parse(b64(d.clientData)); return c.type === type && c.challenge === challenge && c.origin === base && challenge && !(challenge = null) }
const signed = d => key?.id === d.id && asked(d, 'webauthn.get') && verify('sha256', Buffer.concat([b64(d.authData), createHash('sha256').update(b64(d.clientData)).digest()]), createPublicKey({ key: b64(key.key), format: 'der', type: 'spki' }), b64(d.signature))
await ctx.route('**/api/auth/state', async r => { const x = await r.fetch(); await r.fulfill({ response: x, json: { ...await x.json(), remember: true, passkey: !!key } }) })
await ctx.route('**/api/auth/passkey/*', async r => {
  const what = new URL(r.request().url()).pathname.split('/').pop(), d = r.request().postDataJSON()
  const reply = (status, json) => r.fulfill({ status, json })
  const no = () => reply(401, { error: 'Not recognized: use the password' })
  if (what === 'new' && expired) { expired = false; return reply(403, { error: 'confirm' }) }
  if (what === 'new' || what === 'off') { const x = await r.fetch(); if (x.status() === 403) return r.fulfill({ response: x }) } // the password is asked by the real one
  if (what === 'off') { key = null; return reply(200, {}) }
  if (what === 'new' && code && d.code !== code) return reply(401, { error: d.code ? 'Invalid verification code' : 'Enter the verification code', totp: true })
  if (what === 'new' || (what === 'ask' && key)) { challenge = randomBytes(32).toString('base64url'); return reply(200, { challenge, rp: 'localhost', ids: [key?.id], user: 'cGhvbmU', name: 'PC' }) }
  if (what === 'add') { if (!asked(d, 'webauthn.create') || d.alg !== -7) return reply(400, { error: 'The device did not confirm: try again' }); key = d; return reply(200, {}) }
  if (what === 'ask' || !signed(d)) return no()
  await page.request.post(base + '/api/auth/' + what, { headers: h, data: { password } }) // confirm or login
  return reply(200, {})
})

const b = name => page.getByRole('button', { name, exact: true })
const settings = async () => { await page.goto(base + '/settings'); await b('Esci da questo dispositivo').waitFor() }
// something harmless that needs the confirmation: disconnecting another session of this server
async function disconnectOthers() {
  const other = await browser.newContext()
  await other.request.post(base + '/api/auth/login', { headers: h, data: { password } })
  await other.close()
  await page.goto(base + '/settings/devices')
  await b('Disconnetti tutti gli altri').click()
  await b('Disconnetti tutti').click()
}
const done = () => page.getByText('Altri dispositivi disconnessi').waitFor()
const signedIn = () => b('Esci da questo dispositivo').waitFor() // the page comes back where it was signed out
const signOut = async () => { await settings(); await b('Esci da questo dispositivo').click(); await page.getByRole('heading', { level: 1 }).waitFor() }

await page.goto(base)
await page.getByLabel('Password', { exact: true }).fill(password)
await b('Accedi').click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()

await disconnectOthers()
await page.getByRole('heading', { name: 'Conferma con la password' }).waitFor()
await page.locator('.dlg input[type=password]').fill(password)
await b('Conferma').click()
await page.getByRole('heading', { name: 'Usare Face ID al posto della password?' }).waitFor()
await page.waitForTimeout(400)
await page.screenshot({ path: `${out}/passkey-offer.png` })
// left open for more than five minutes: the question is too old, and so is the password
challenge = null
await b('Usa Face ID').click()
await page.getByText('Il dispositivo non ha confermato').waitFor()
expired = true
await b('Usa Face ID').click()
await page.locator('.dlg input[type=password]').fill(password)
await b('Conferma').click()
await done()
ok(key, 'offered after the password, accepted also after a while, and the action went on')

await signOut()
await b('Accedi con Face ID').waitFor()
await page.screenshot({ path: `${out}/passkey-signin.png` })
await b('Accedi con Face ID').click()
await signedIn()
ok(true, 'signs in with the face alone')

await disconnectOthers()
await done()
ok(!(await page.locator('.dlg input').count()), 'the face confirms by itself, without the password')

await signOut()
await b('Accedi con Face ID').click()
await signedIn()
await recognized(false)
await disconnectOthers()
await page.getByRole('heading', { name: 'Conferma con Face ID' }).waitFor()
await page.locator('.dlg button.primary[aria-busy=false]').waitFor()
await page.waitForTimeout(400)
await page.screenshot({ path: `${out}/passkey-refused.png` })
ok(!(await page.locator('.dlg .err').count()), 'somebody else: it stays there, with both ways open')
await b('Usa la password').click()
await page.locator('.dlg input[type=password]').fill(password)
await b('Conferma').click()
await done()
ok(true, 'and the password still works')
await recognized(true)

await signOut()
await b('Usa la password').click()
await page.getByLabel('Password', { exact: true }).fill(password)
await b('Accedi').click()
await signedIn()
await disconnectOthers()
await page.locator('.dlg input[type=password]').waitFor()
await page.waitForTimeout(400)
await page.screenshot({ path: `${out}/passkey-password.png` })
await b('Usa Face ID').click()
await done()
ok(true, 'the password chosen last time comes first, the face is one tap away')

const toggle = page.getByRole('switch', { name: /Usa Face ID/ })
await settings()
ok(await toggle.isChecked(), 'Settings: on')
await toggle.scrollIntoViewIfNeeded()
await page.screenshot({ path: `${out}/passkey-settings.png` })
await toggle.click()
await page.waitForFunction(() => !document.querySelector('[role=switch][aria-busy]'))
await page.waitForTimeout(500)
ok(!key && !(await toggle.isChecked()), 'turned off')

// on again from Settings, by a session that has not confirmed yet, with two-step verification: one password, one question, the code
await signOut()
ok(!(await b('Accedi con Face ID').count()), 'turned off, the sign-in page asks for the password only')
await page.getByLabel('Password', { exact: true }).fill(password)
await b('Accedi').click()
await signedIn()
code = '123456'
await settings()
await toggle.click()
await page.locator('.dlg input[type=password]').fill(password)
await b('Conferma').click()
await page.getByLabel(/Codice dell'app/).waitFor()
await page.waitForTimeout(400)
await page.screenshot({ path: `${out}/passkey-code.png` })
await page.getByLabel(/Codice dell'app/).fill('000000')
await b('Usa Face ID').click()
await page.getByText('Codice di verifica non valido').waitFor()
await page.getByLabel(/Codice dell'app/).fill(code)
await b('Usa Face ID').click()
await page.locator('.scrim').waitFor({ state: 'detached' })
ok(key && await toggle.isChecked(), 'on again from Settings, with the code of two-step verification')

// on the PC itself nothing of this is offered
await ctx.unroute('**/api/auth/state')
await settings()
ok(!(await toggle.count()), 'not offered on the PC itself')

// the switch on the sign-in page: the PC says when a device can be remembered (never on the PC itself, as here)
const far = await browser.newContext(phone)
const p2 = await far.newPage()
let sent
await far.route('**/api/auth/state', async r => { const x = await r.fetch(); r.fulfill({ response: x, json: { ...await x.json(), authenticated: false, passkey: false, remember: true } }) })
await far.route('**/api/auth/login', r => { sent = r.request().postDataJSON(); r.fulfill({ status: 401, json: { error: 'Wrong password' } }) })
await p2.goto(base)
await p2.getByLabel('Password', { exact: true }).fill('x')
ok(await p2.getByRole('switch', { name: 'Ricorda questo dispositivo' }).isChecked(), 'remembering is on by default')
await p2.screenshot({ path: `${out}/remember.png` })
await p2.getByRole('button', { name: 'Accedi' }).click()
await p2.getByText('Password errata').waitFor()
ok(sent.remember === true, 'and the sign-in says so')
await p2.getByRole('switch', { name: 'Ricorda questo dispositivo' }).click()
await p2.getByRole('button', { name: 'Accedi' }).click()
await p2.waitForTimeout(300)
ok(sent.remember === false, 'turned off, it does not')

await browser.close()
console.log(errors.length ? 'ERRORS\n' + errors.join('\n') : 'OK')
process.exit(errors.length ? 1 : 0)
