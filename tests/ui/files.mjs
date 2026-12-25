// Phase 5 UI check in a throwaway folder (%TEMP%\pcc-ui-files): browse, preview, upload, rename, recycle, permanent delete.
// Usage: node files.mjs <baseUrl> <outDir> (password: password-di-prova)
import { launch, viewports } from './pw.mjs'
import { writeFileSync, mkdtempSync } from 'node:fs'
import { join } from 'node:path'
import { tmpdir } from 'node:os'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const dir = join(process.env.LOCALAPPDATA, 'Temp', 'pcc-ui-files')

const browser = await launch()
const ctx = await browser.newContext({ viewport: viewports.desktop })
const page = await ctx.newPage()
page.on('console', m => m.type() === 'error' && !/status of 40[1349]/.test(m.text()) && errors.push('console: ' + m.text()))
page.on('pageerror', e => errors.push('pageerror: ' + e.message))
const H = { 'X-PCC': '1' }
const api = (url, data) => page.request.post(base + url, { headers: H, data })

await page.goto(base)
await page.getByLabel('Password', { exact: true }).fill('password-di-prova')
await page.getByRole('button', { name: 'Accedi' }).click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()

// fixture folder: a text file and a PNG, uploaded through the API
await api('/api/auth/confirm', { password: 'password-di-prova' })
await api('/api/u/files/delete-permanent', { paths: [dir] })
await api('/api/u/files/mkdir', { path: join(process.env.LOCALAPPDATA, 'Temp'), name: 'pcc-ui-files' })
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAAHklEQVR4nGP8z4AfMBGQHlUwqmBUwaiCUQWjCkYVDAAuXwEfBlXbYgAAAABJRU5ErkJggg==', 'base64')
await page.request.post(`${base}/api/u/files/upload?dir=${encodeURIComponent(dir)}&name=pixel.png`, { headers: H, data: png })
await page.request.post(`${base}/api/u/files/upload?dir=${encodeURIComponent(dir)}&name=note.txt`, { headers: H, data: Buffer.from('ciao dal PC\nseconda riga') })

await page.goto(base + '/files')
await page.getByRole('heading', { name: 'Unità' }).waitFor()
ok(await page.getByText(/liberi su/).first().isVisible(), 'drives with free space')
await page.screenshot({ path: `${out}/files-roots.png` })

await page.goto(base + '/files/' + encodeURIComponent(dir))
await page.getByRole('button', { name: /^note\.txt/ }).waitFor()
ok(await page.getByRole('navigation', { name: 'Percorso' }).getByText('pcc-ui-files').isVisible(), 'breadcrumb shows folder')

await page.getByRole('button', { name: /^note\.txt/ }).click()
await page.getByText('seconda riga').waitFor()
ok(true, 'text preview')
await page.keyboard.press('ArrowRight')
await page.getByRole('dialog', { name: 'pixel.png' }).locator('img').waitFor()
ok(await page.getByRole('dialog', { name: 'pixel.png' }).locator('img').evaluate(i => i.complete && i.naturalWidth === 16), 'image preview, arrow keys step')
await page.screenshot({ path: `${out}/files-preview.png` })
await page.keyboard.press('Escape')

// upload through the file picker
const tmp = mkdtempSync(join(tmpdir(), 'pcc-up-'))
writeFileSync(join(tmp, 'caricato.txt'), 'x'.repeat(200000))
await page.locator('input[type=file]').setInputFiles(join(tmp, 'caricato.txt'))
await page.getByRole('button', { name: /^caricato\.txt/ }).waitFor()
ok(true, 'upload through picker')

// rename via the row menu (question)
await page.getByLabel('Azioni per caricato.txt').click()
await page.getByRole('menuitem', { name: 'Rinomina' }).click()
await page.locator('.dlg input').fill('rinominato.txt')
await page.locator('.dlg').getByRole('button', { name: 'Rinomina' }).click()
await page.getByRole('button', { name: /^rinominato\.txt/ }).waitFor()
ok(true, 'rename')

// select + recycle
await page.getByLabel('Opzioni della cartella').click()
await page.getByRole('menuitem', { name: 'Seleziona' }).click()
await page.getByRole('checkbox', { name: 'Seleziona rinominato.txt' }).check()
ok(await page.getByText('1 selezionati').isVisible(), 'selection bar')
await page.getByRole('toolbar').getByLabel('Sposta nel cestino').click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Sposta nel cestino' }).click()
await page.getByRole('button', { name: /^rinominato\.txt/ }).waitFor({ state: 'detached' })
ok(true, 'move to recycle bin')

// copy pixel.png into a new folder (question), via clipboard strip
await page.getByRole('button', { name: 'Fatto' }).click()
await page.getByLabel('Opzioni della cartella').click()
await page.getByRole('menuitem', { name: 'Nuova cartella' }).click()
await page.locator('.dlg input').fill('copie')
await page.getByRole('button', { name: 'Crea' }).click()
await page.getByRole('button', { name: /^copie/ }).waitFor()
await page.getByLabel('Azioni per pixel.png').click()
await page.getByRole('menuitem', { name: 'Copia' }).click()
await page.getByRole('button', { name: /^copie/ }).click()
await page.getByRole('button', { name: 'Incolla qui' }).click()
await page.getByRole('button', { name: /^pixel\.png/ }).waitFor()
ok(true, 'copy and paste into folder')
await page.getByRole('navigation', { name: 'Percorso' }).getByRole('link', { name: 'pcc-ui-files' }).click()
await page.getByRole('button', { name: /^note\.txt/ }).waitFor()

const vp = viewports.phone
const c = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true, storageState: await ctx.storageState() })
const p = await c.newPage()
await p.goto(base + '/files/' + encodeURIComponent(dir))
await p.getByRole('button', { name: /^note\.txt/ }).waitFor()
ok(!(await p.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)), 'phone: no horizontal overflow')
await p.screenshot({ path: `${out}/files-phone.png` })

// permanent delete of the fixture folder from the UI (asks for the password if the confirmation expired)
await page.goto(base + '/files/' + encodeURIComponent(join(process.env.LOCALAPPDATA, 'Temp')))
await page.getByLabel('Filtra file').fill('pcc-ui-files')
await page.getByLabel('Azioni per pcc-ui-files').click()
await page.getByRole('menuitem', { name: 'Elimina definitivamente' }).click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Elimina definitivamente' }).click()
await page.getByRole('button', { name: /^pcc-ui-files/ }).waitFor({ state: 'detached' })
ok(true, 'permanent delete of a folder')

await browser.close()
console.log(errors.length ? `FAILED (${errors.length})\n` + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
