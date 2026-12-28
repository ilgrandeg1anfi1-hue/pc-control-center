// Text, links and files between the two devices, the search in Files, sequences of keys. Fake PC: nothing reaches the real one.
// Usage: node share.mjs [group,...] [out folder]   (after a build of the interface; the groups can run side by side)
import assert from 'node:assert/strict'
import { api, base, connect, dirs, start, stop, take, until, uploads, visit } from './sample-pc.mjs'
import { viewports } from './pw.mjs'

const only = (process.argv[2] ?? '').split(',').filter(Boolean), out = process.argv[3]
const groups = {}
const posted = {}
const answers = (url, r = {}) => { posted[url] = []; api[url] = (_, body) => { posted[url].push(body); return r } }
const toast = (page, text) => page.getByText(text).first().waitFor()
const shot = async (page, name) => { if (out) { await page.waitForTimeout(500); await page.screenshot({ path: `${out}/${name}.png`, fullPage: true }) } }

groups.text = async () => {
  answers('/api/u/apps/open-url')
  posted.clip = []
  api['/api/u/clipboard'] = (method, body) => method === 'POST' ? (posted.clip.push(body.text), { cut: false }) : { text: 'dal PC https://example.org/a', cut: false }
  const { ctx, page, errors } = await visit(viewports.phone, '/share')
  await page.getByRole('textbox', { name: 'Testo o link' }).fill('guarda https://example.com/x qui')
  await page.getByRole('button', { name: 'Copia sul PC' }).click()
  await toast(page, 'Copiato sul PC')
  await page.getByRole('button', { name: 'Apri sul PC' }).click()
  await toast(page, 'Aperto sul PC')
  assert.deepEqual([posted.clip, posted['/api/u/apps/open-url']], [['guarda https://example.com/x qui'], [{ url: 'https://example.com/x' }]])
  await page.getByRole('button', { name: 'Prendi il testo' }).click()
  assert.equal(await page.getByRole('link', { name: 'Apri il link' }).getAttribute('href'), 'https://example.org/a')
  await shot(page, 'share')
  api['/api/u/clipboard'] = { text: null, cut: false }
  await page.getByRole('button', { name: 'Prendi il testo' }).click()
  await page.getByText('gestore di password').waitFor()
  assert.equal(await page.getByText('Dalle altre app').count(), 0, 'the shortcut is offered only on an iPhone')
  assert.deepEqual(errors, [])
  await ctx.close()
}

/** As Android's share sheet does: a form sent to /share, which the service worker keeps. */
groups.sheet = async () => {
  answers('/api/auth/control'); uploads.length = 0
  const { ctx, page, errors } = await visit(viewports.phone, '/')
  await page.evaluate(() => navigator.serviceWorker.ready.then(() => navigator.serviceWorker.controller || new Promise(r => navigator.serviceWorker.addEventListener('controllerchange', r))))
  const send = (names, text) => page.evaluate(([names, text]) => {
    const f = Object.assign(document.createElement('form'), { action: '/share', method: 'POST', enctype: 'multipart/form-data' })
    const files = new DataTransfer(), input = Object.assign(document.createElement('input'), { type: 'file', name: 'files', multiple: true })
    for (const n of names) files.items.add(new File(['ciao'], n, { type: 'image/jpeg' }))
    input.files = files.files
    f.append(input, Object.assign(document.createElement('input'), { name: 'text', value: text }), Object.assign(document.createElement('input'), { name: 'url', value: text }))
    document.body.append(f)
    f.submit()
  }, [names, text])
  await Promise.all([page.waitForURL('**/share'), send(['perché.jpg', 'foto.jpg'], 'https://example.com')])
  await page.getByText('perché.jpg').waitFor()
  assert.equal(await page.getByRole('textbox', { name: 'Testo o link' }).inputValue(), 'https://example.com', 'the same text twice is written once')
  assert.deepEqual(uploads, [], 'nothing leaves before a tap')
  await shot(page, 'sheet')
  await page.getByRole('button', { name: 'Invia al PC' }).click()
  await toast(page, 'Inviati')
  assert.deepEqual(uploads, ['perché.jpg', 'foto.jpg'])
  await page.reload()
  await page.getByRole('button', { name: 'Scegli i file' }).waitFor()
  assert.equal(await page.getByText('perché.jpg').count(), 0, 'taken once')
  assert.deepEqual(errors, [])
  await ctx.close()
}

/** Where the files go: chosen by opening folders, kept, and used by what is sent. */
groups.folder = async () => {
  answers('/api/auth/control'); uploads.length = 0
  const { ctx, page, errors } = await visit(viewports.phone, '/share')
  const inside = { 'D:\\': ['Foto', 'Musica'], 'D:\\Foto': [], 'D:\\Foto\\Mare': [] }, chosen = []
  await page.route('**/api/u/files/list*', r => { const path = new URL(r.request().url()).searchParams.get('path'); return r.fulfill({ json: { path, entries: [...(inside[path] ?? []).map(name => ({ name, dir: true })), { name: 'nota.txt', dir: false }] } }) })
  api['/api/u/files/mkdir'] = (_, b) => { inside[b.path].push(b.name); return { path: b.path + '\\' + b.name } }
  api['/api/u/files/share-folder'] = (_, b) => { chosen.push(b.path); return b }
  const row = name => page.locator('.panel').getByRole('button', { name }), pick = page.locator('.panel').getByRole('button', { name: 'Scegli', exact: true })
  await page.getByRole('button', { name: 'Cartella sul PC Download' }).click()
  await row(/Archivio/).waitFor()
  assert.equal(await pick.count(), 0, 'nothing to choose yet')
  await row(/Archivio/).click()
  await row('Foto').waitFor()
  assert.equal(await row('nota.txt').count(), 0, 'folders only')
  await shot(page, 'folder')
  await row('Foto').click()
  await page.getByText('Qui dentro non ci sono cartelle').waitFor()
  await row('Nuova cartella').click()
  const ask = page.getByRole('dialog', { name: 'Nuova cartella' })
  await ask.getByRole('textbox').fill('Mare')
  await ask.getByRole('button', { name: 'Crea' }).click()
  await row(/D:\\Foto\\Mare/).waitFor() // it is opened
  await pick.click()
  await page.locator('.panel').waitFor({ state: 'detached' })
  assert.deepEqual(chosen, ['D:\\Foto\\Mare'])
  await page.getByRole('button', { name: 'Cartella sul PC Mare' }).waitFor()
  await page.locator('input[type=file]').setInputFiles({ name: 'onda.jpg', mimeType: 'image/jpeg', buffer: Buffer.from('x') })
  await shot(page, 'chosen')
  await page.getByRole('button', { name: 'Invia al PC' }).click()
  await toast(page, 'Inviati: sono in Mare')
  assert.deepEqual([uploads, dirs.at(-1)], [['onda.jpg'], 'D:\\Foto\\Mare'])
  // sent before the page knows the folder: it waits for it, and does not use another
  api['/api/u/files/roots'] = { ...api['/api/u/files/roots'], share: 'D:\\Foto' }
  await page.route('**/api/u/files/roots*', async r => { await new Promise(d => setTimeout(d, 1500)); await r.continue() })
  await page.goto(base + '/share')
  await page.locator('input[type=file]').setInputFiles({ name: 'sabbia.jpg', mimeType: 'image/jpeg', buffer: Buffer.from('x') })
  await page.getByRole('button', { name: 'Invia al PC' }).click()
  await toast(page, 'Inviati: sono in Foto')
  assert.equal(dirs.at(-1), 'D:\\Foto')
  // a folder that does not open says why, and the way back is there
  await page.getByRole('button', { name: 'Cartella sul PC Foto' }).click()
  await page.route('**/api/u/files/list*', r => r.fulfill({ status: 403, json: { error: 'Access denied' } }))
  await row(/Sistema/).click()
  await page.locator('.panel [role=alert]').waitFor()
  assert.equal(await pick.count(), 0)
  await row(/Indietro/).click()
  await row('Desktop').waitFor()
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.iphone = async () => {
  let on = false, used = null
  api['/api/auth/share'] = () => ({ can: true, on, used })
  api['/api/auth/share/new'] = () => { on = true; return { key: 'pcc_sh_prova' } }
  api['/api/auth/share/off'] = () => { on = false; return {} }
  const { ctx, page, errors } = await visit({ ...viewports.phone, userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Version/18.0 Safari/604.1' }, '/share')
  await page.getByRole('button', { name: 'Prepara il comando rapido' }).click()
  await page.getByText(base + '/api/u/files/share?key=pcc_sh_prova').waitFor() // one thing to copy
  await page.getByText('Non ha ancora raggiunto il PC').waitFor()
  used = Date.now() - 5000
  await page.getByRole('button', { name: 'Controlla di nuovo' }).click()
  await page.getByText('Ultima volta che ha raggiunto il PC').waitFor()
  await shot(page, 'iphone')
  await page.getByRole('button', { name: 'Rimuovi' }).click()
  await page.getByRole('button', { name: 'Prepara il comando rapido' }).waitFor()
  assert.equal(await page.getByText('pcc_sh_prova').count(), 0)
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.search = async () => {
  const hit = (dir, name, isDir = false) => JSON.stringify({ dir, name, isDir, size: 10, modified: Date.now() })
  const asked = []
  api['/api/u/files/search'] = () => { asked.push(1); return [hit('C:\\Users\\x\\Download', 'foto-mare.jpg'), hit('D:\\', 'Foto', true), '{"end":"all"}'].join('\n') + '\n' }
  const { ctx, page, errors } = await visit(viewports.phone, '/files')
  await page.getByRole('searchbox', { name: 'Cerca nel PC' }).fill('foto')
  await page.getByText('Trovati 2.').waitFor()
  assert.equal(asked.length, 1, 'once, when the typing stops')
  await shot(page, 'search')
  // a file opens in its folder; going back, the results are still there
  await page.getByRole('button', { name: /foto-mare\.jpg/ }).click()
  await page.getByRole('dialog', { name: 'foto-mare.jpg' }).waitFor()
  await page.keyboard.press('Escape')
  await page.goBack()
  await page.getByText('Trovati 2.').waitFor()
  assert.equal(asked.length, 1)
  await page.getByRole('searchbox', { name: 'Cerca nel PC' }).fill('foto m')
  await page.getByRole('searchbox', { name: 'Cerca nel PC' }).press('Enter')
  await page.waitForTimeout(900)
  assert.equal(asked.length, 2, 'Enter, and not again when the typing stops')
  // an emptied field stays empty for whoever comes back
  await page.getByRole('searchbox', { name: 'Cerca nel PC' }).fill('')
  await page.getByRole('link', { name: 'Download' }).first().click()
  await page.goBack()
  assert.equal(await page.getByRole('searchbox', { name: 'Cerca nel PC' }).inputValue(), '')
  // in a folder: the filter first, the folders inside when asked
  await page.goto(base + '/files/' + encodeURIComponent('C:\\Users\\x\\Download'))
  await page.getByRole('searchbox').fill('foto')
  await page.getByRole('button', { name: 'Cerca “foto” anche nelle cartelle interne' }).click()
  await page.getByText('Trovati 2.').waitFor()
  await page.getByRole('region', { name: 'Risultati della ricerca' }).getByRole('button', { name: /foto-mare\.jpg/ }).click() // it is in this very folder
  await page.getByRole('dialog', { name: 'foto-mare.jpg' }).waitFor()
  await page.keyboard.press('Escape')
  api['/api/u/files/search'] = () => '{"dir":"C:\\\\","name":"foto","isDir":true}\n' // cut off before its last line
  await page.getByRole('searchbox').fill('foto x')
  await page.getByRole('searchbox').press('Enter')
  await page.getByText('Connessione interrotta').waitFor()
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.sequence = async () => {
  const { ctx, page, sent, errors } = await connect(viewports.phone, () => localStorage.setItem('rd.keys', JSON.stringify(['esc'])))
  await page.getByRole('button', { name: 'Azioni', exact: true }).click()
  await page.getByRole('button', { name: 'Modifica', exact: true }).click()
  const chip = name => page.locator('.compose').getByRole('button', { name, exact: true })
  await chip('Ctrl').click(); await chip('Win').click()
  await page.locator('.compose select').selectOption('KeyR')
  await chip("Poi un'altra").click()
  await chip('Win').click()
  await page.locator('.compose select').selectOption('Enter')
  await page.locator('.compose input').fill('Apri')
  await shot(page, 'sequence')
  await chip('Aggiungi').click()
  assert.deepEqual(await page.evaluate(() => JSON.parse(localStorage.getItem('rd.keys'))), ['esc', 'combo:MetaLeft+KeyR,Enter:Apri'])
  await page.getByRole('button', { name: 'Fatto', exact: true }).click() // it closes the panel
  await page.getByRole('button', { name: 'Azioni', exact: true }).click()
  sent.length = 0
  await page.getByRole('button', { name: 'Apri', exact: true }).click()
  await until('the last key', () => sent.filter(m => m[0] === 0x10).length === 6)
  assert.deepEqual(take(sent).filter(x => x.t[0] === 'k').map(x => x.t), ['k5bd', 'k13d', 'k13u', 'k5bu', 'k1cd', 'k1cu'])
  assert.deepEqual(errors, [])
  await ctx.close()
}

await start()
let failed = 0
for (const [name, run] of Object.entries(groups).filter(([n]) => !only.length || only.includes(n))) {
  const before = { ...api }
  try { await run(); console.log('ok   ' + name) } catch (e) { failed++; console.log('FAIL ' + name + '\n' + (e.stack ?? e)) }
  for (const k of Object.keys(api)) k in before ? (api[k] = before[k]) : delete api[k]
}
await stop()
process.exit(failed ? 1 : 0)
