// The pages as a person uses them: files, editors, terminal, the panels of the remote desktop. Fake PC, real touches (Edge).
// Usage: node pages.mjs [group,...]   (after a build of the interface)
import assert from 'node:assert/strict'
import { api, base, connect, fingers, open, start, stop, visit } from './sample-pc.mjs'
import { viewports } from './pw.mjs'

const only = (process.argv[2] ?? '').split(',').filter(Boolean)
const groups = {}
const settled = page => page.waitForFunction(() => document.querySelectorAll('.view').length === 1 && !document.querySelector('.view.moving') && !document.querySelector('.view').getAnimations().length)
const DIR = 'C:\\Users\\x\\Download', FOLDER = '/files/' + encodeURIComponent(DIR)
const file = (name, dir = false) => ({ name, dir, size: dir ? 0 : 5000, modified: Date.now(), hidden: false })
/** Whether something at the bottom is in sight, frame by frame while `act` happens. */
const watched = async (page, sel, act, ms = 700) => {
  await page.evaluate(([sel, ms]) => {
    window.__seen = []; const began = performance.now()
    const look = () => { __seen.push([...document.querySelectorAll(sel)].some(n => { const r = n.getBoundingClientRect(); return r.top >= 0 && r.bottom <= innerHeight && r.left >= 0 && r.right <= innerWidth && getComputedStyle(n).opacity > 0.9 })); if (performance.now() - began < ms) requestAnimationFrame(look) }
    look()
  }, [sel, ms])
  await act()
  await page.waitForTimeout(ms + 100)
  return page.evaluate(() => __seen)
}

groups.files = async () => {
  api['/api/u/files/list'] = { path: DIR, parent: 'C:\\Users\\x', entries: [...Array.from({ length: 5 }, (_, i) => file('cartella ' + i, true)), ...Array.from({ length: 40 }, (_, i) => file(`file ${i}.txt`))] }
  const { ctx, page, errors } = await visit(viewports.phone, FOLDER)
  const f = await fingers(ctx, page)
  await page.getByRole('button', { name: 'Azioni per file 0.txt' }).click()
  await page.getByRole('menuitem', { name: 'Copia' }).click()
  await page.waitForFunction(() => document.querySelector('.strip')?.getAnimations().length === 0) // it has come in: on a busy PC it takes longer
  // the bar with "Paste here" stays in its place while the pages travel under it
  let seen = await watched(page, '.strip', () => page.locator('.list .main').first().click())
  assert.ok(seen.length > 10 && seen.every(Boolean), `into a folder (${seen.filter(x => !x).length} of ${seen.length} frames without it)`)
  await settled(page)
  await page.evaluate(() => scrollTo(0, 900))
  await page.waitForTimeout(300)
  seen = await watched(page, '.strip', () => f.drag([[120, 400]], [[330, 400]], { steps: 12 }), 1000)
  assert.ok(seen.every(Boolean), `back with the finger (${seen.filter(x => !x).length} of ${seen.length} frames without it)`)
  await page.getByRole('button', { name: 'Annulla' }).click()
  await page.locator('.strip').waitFor({ state: 'detached' })
  // a choice in progress survives what brings the folder up to date
  await page.goto(base + FOLDER)
  await page.getByRole('button', { name: 'Opzioni della cartella' }).click()
  await page.getByRole('menuitem', { name: 'Seleziona' }).click()
  await page.locator('.list .main').nth(6).click()
  api['/api/u/files/upload'] = { path: DIR + '\\nuovo.txt' }
  await page.locator('input[type=file]').setInputFiles({ name: 'nuovo.txt', mimeType: 'text/plain', buffer: Buffer.from('x') })
  const card = page.getByRole('status', { name: 'Caricamenti' })
  await card.waitFor()
  const [a, b] = await Promise.all([page.locator('.strip').boundingBox(), card.boundingBox()])
  assert.ok(b.y + b.height <= a.y, 'the uploads are above the bar, not on it')
  await page.waitForTimeout(500)
  assert.equal(await page.locator('.strip .grow').textContent(), '1 selezionato')
  // and the last file is not under it
  await page.evaluate(() => scrollTo(0, 1e6))
  await page.waitForTimeout(300)
  const last = await page.locator('.list .row').last().boundingBox()
  assert.ok(last.y + last.height <= a.y, 'the last file can be reached')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.long = async () => { // a thousand entries: only the rows near the window are made, all of them can be reached
  api['/api/u/files/list'] = { path: DIR, parent: 'C:\\Users\\x', entries: Array.from({ length: 1000 }, (_, i) => file(`cartella ${i}`, true)) }
  const { ctx, page, errors } = await visit(viewports.phone, FOLDER)
  await page.locator('.list .row').first().waitFor()
  assert.ok(await page.locator('.list .row').count() < 200)
  await page.evaluate(() => scrollTo(0, 30000))
  const near = page.getByText(/^cartella 5[0-9]{2}$/).filter({ visible: true })
  await near.first().waitFor()
  await page.evaluate(() => [...document.querySelectorAll('.list .main')].find(n => n.getBoundingClientRect().top > 200).click())
  await settled(page)
  await page.goBack()
  await settled(page)
  await page.waitForTimeout(300)
  assert.equal(await page.evaluate(() => scrollY), 30000, 'back where it was')
  assert.ok(await page.evaluate(() => !!document.elementFromPoint(150, 500)?.closest('.row')), 'and the rows are there')
  await page.evaluate(() => scrollTo(0, 1e6))
  await page.getByText('cartella 999', { exact: true }).waitFor()
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.viewer = async () => {
  api['/api/u/files/list'] = { path: DIR, parent: 'C:\\Users\\x', entries: [...['a.exe', 'b.exe', 'c.txt', 'd.mp4', 'e.txt'].map(n => file(n)), ...Array.from({ length: 40 }, (_, i) => file(`z${i}.txt`))] }
  const { ctx, page, errors } = await visit(viewports.desktop, FOLDER)
  const name = () => page.locator('.vname').textContent()
  await page.route(u => u.pathname === '/api/u/files/thumb' && u.searchParams.get('path').endsWith('a.exe'), r => r.abort())
  await page.locator('.list .main').first().click()
  await page.waitForTimeout(500)
  await page.keyboard.press('ArrowRight')
  assert.equal(await name(), 'b.exe')
  await page.locator('.viewer .big').waitFor({ timeout: 2000 }) // the picture that failed was the one before
  // the wheel is not for the page behind
  const y = await page.evaluate(() => scrollY)
  await page.mouse.move(700, 450)
  await page.mouse.wheel(0, 600)
  await page.waitForTimeout(250)
  assert.equal(await page.evaluate(() => scrollY), y)
  // arrows over a film move along it
  await page.keyboard.press('ArrowRight')
  await page.keyboard.press('ArrowRight')
  await page.locator('.viewer video').evaluate(n => n.focus())
  await page.keyboard.press('ArrowRight')
  assert.equal(await name(), 'd.mp4')
  // the two arrows are not on the text
  await page.getByRole('button', { name: 'Precedente' }).click()
  await page.waitForTimeout(400)
  const [pre, arrow] = [await page.locator('.viewer pre').boundingBox(), await page.locator('.viewer .nav.next').boundingBox()]
  assert.ok(pre.y + pre.height <= arrow.y, 'the arrows are below the text')
  assert.deepEqual(errors, [])
  await ctx.close()
  // pictures leafed through quickly: every flick turns one
  api['/api/u/files/list'] = { path: DIR, parent: 'C:\\Users\\x', entries: Array.from({ length: 9 }, (_, i) => file(`foto ${i}.jpg`)) }
  const quick = await visit(viewports.phone, FOLDER), f = await fingers(quick.ctx, quick.page)
  await quick.page.locator('.list .main').first().click()
  await quick.page.waitForTimeout(700)
  for (let i = 0; i < 4; i++) { await f.drag([[330, 400]], [[80, 405]], { steps: 4, ms: 8 }); await quick.page.waitForTimeout(120) }
  await quick.page.waitForTimeout(900)
  assert.equal(await quick.page.locator('.vname').textContent(), 'foto 4.jpg')
  assert.equal(await quick.page.locator('.vbody').evaluate(n => n.getBoundingClientRect().left), 0)
  // closed, and another tapped at once: it opens
  await quick.page.keyboard.press('Escape')
  await quick.page.waitForTimeout(40)
  const row = await quick.page.locator('.list .main').nth(1).boundingBox()
  await f.tap([[row.x + 100, row.y + 20]])
  await quick.page.waitForTimeout(900)
  assert.equal(await quick.page.locator('.vname').textContent({ timeout: 1000 }), 'foto 1.jpg')
  await quick.page.keyboard.press('Escape')
  await quick.page.locator('.viewer').waitFor({ state: 'detached', timeout: 2000 })
  await quick.ctx.close()
  // the bar with the most buttons fits a narrow phone
  api['/api/u/files/list'] = { path: DIR, parent: 'C:\\Users\\x', entries: [file('un documento dal nome lungo.pdf')] }
  const small = await visit({ ...viewports.phone, width: 320, height: 568 }, FOLDER)
  await small.page.locator('.list .main').first().click()
  const down = await small.page.locator('.viewer a[download]').boundingBox()
  assert.ok(down.x + down.width <= 320, `the last button is on the screen (${down.x + down.width})`)
  await small.ctx.close()
}

groups.routines = async () => {
  api['/api/routines'] = [{ id: 1, name: 'Notte', icon: 'moon', trigger: 'daily 23:30', enabled: true, steps: [{ kind: 'volume', level: 40 }, { kind: 'open_url', url: 'https://example.com' }] }]
  const { ctx, page, errors } = await visit(viewports.desktop, '/tools')
  const saved = []
  page.on('request', r => { if (r.method() === 'PUT') saved.push(r.url()) })
  const open = async () => { await page.locator('.r-row .text').first().click(); await page.getByRole('tab', { name: 'Passi' }).click(); await page.waitForTimeout(500) }
  await open()
  // looking is not changing
  await page.getByRole('button', { name: 'Annulla' }).click()
  await page.locator('.panel').waitFor({ state: 'detached', timeout: 2000 })
  await open()
  // the knob of a slider, not its card
  const slider = page.locator('.step-card input[type=range]'), r = await slider.boundingBox()
  await page.mouse.move(r.x + r.width * 0.4, r.y + r.height / 2)
  await page.mouse.down()
  await page.mouse.move(r.x + r.width * 0.9, r.y + r.height / 2, { steps: 8 })
  await page.mouse.up()
  assert.ok(+(await slider.inputValue()) > 80, `the slider follows the mouse (${await slider.inputValue()})`)
  // Enter in a field is not "save"
  await page.locator('.step-card input[type=url]').press('Enter')
  await page.waitForTimeout(200)
  assert.deepEqual(saved, [])
  await page.locator('.sc-kind').first().dragTo(page.locator('.step-card').nth(1))
  assert.deepEqual(await page.locator('.sc-kind').allTextContents(), ['Apri un sito web', 'Regola il volume'], 'its name still drags it')
  // the next step is seen from its top
  await page.locator('.panel .body').evaluate(n => n.scrollTo(0, 1e6))
  await page.getByRole('tab', { name: 'Quando' }).click()
  await page.waitForTimeout(100)
  assert.equal(await page.locator('.panel .body').evaluate(n => n.scrollTop), 0)
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.refused = async () => { // what the PC refuses goes back by itself: a switch, a menu, a device that fails at once
  api['/api/u/audio'] = { outputs: [{ id: 'a', name: 'Altoparlanti', default: true }, { id: 'b', name: 'Cuffie', default: false }], inputs: [] }
  api['/api/u/phone'] = { mic: 'CABLE Output', cam: { name: 'Webcam del telefono', problem: null } }
  const { ctx, page, errors } = await visit(viewports.phone, '/settings', () => Object.defineProperty(navigator, 'mediaDevices', { value: undefined }))
  await page.route(/\/api\//, r => r.request().method() === 'GET' ? r.fallback() : r.fulfill({ status: 400, contentType: 'application/json', body: '{"error":"no"}' }))
  const check = async (name, path) => {
    if (path) await page.goto(base + path)
    const sw = page.getByRole('switch', { name }), was = await sw.isChecked()
    await sw.click()
    await page.waitForTimeout(300)
    assert.equal(await sw.isChecked(), was, name)
  }
  await check('Mostra le notifiche di Windows')
  await check('Usa il telefono come microfono del PC', '/devices')
  await check('Usa il telefono come webcam del PC')
  const out = page.getByLabel('Uscita di Windows')
  await out.selectOption('b')
  await page.waitForTimeout(300)
  assert.equal(await out.inputValue(), 'a')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.apps = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/apps')
  const f = await fingers(ctx, page), closed = []
  page.on('request', r => { if (r.method() === 'POST') closed.push(r.url()) })
  // a card thrown out and caught again before it is gone: still open
  const card = page.locator('.win').first()
  await card.waitFor(); await page.waitForTimeout(500)
  await page.evaluate(() => scrollTo(0, document.documentElement.scrollHeight)) // before that, the page scrolls
  await page.waitForTimeout(200)
  const b = await card.boundingBox(), at = [b.x + b.width / 2, b.y + b.height * 0.9]
  await f.drag([at], [[at[0], at[1] - b.height * 0.9]], { steps: 6, ms: 10 })
  await f.drag([[at[0], b.y + 20]], [[at[0], at[1]]], { steps: 10, ms: 5 })
  await page.waitForTimeout(700)
  assert.deepEqual(closed, [], 'nothing was closed')
  // the bar of the song, dragged and brought back to where it was, goes on with the song
  const bar = page.locator('.scrub').first(), at0 = await bar.boundingBox(), value = () => bar.inputValue().then(Number)
  const x0 = at0.x + (at0.width * await value()) / +(await bar.getAttribute('max')), y0 = at0.y + at0.height / 2, v0 = await value()
  await f.touch('touchStart', [[x0, y0]])
  for (let d = 40; d > -20 && (d === 40 || await value() !== v0); d--) await f.touch('touchMove', [[x0 + d, y0]])
  assert.equal(await value(), v0)
  await f.touch('touchEnd', [])
  await page.waitForTimeout(2600)
  assert.ok(await value() > v0, `the song goes on (${v0} -> ${await value()})`)
  // the PC does not answer: the page says so once, and stays still
  await page.route('**/api/u/windows', r => r.abort())
  await page.locator('.view .failed').first().waitFor({ timeout: 9000 })
  const seen = await watched(page, '.view .failed', () => {}, 6000)
  assert.ok(seen.every(Boolean), `the error comes and goes (${seen.filter(x => !x).length} of ${seen.length} frames)`)
  // an app that was removed leaves the list
  await page.getByRole('button', { name: 'Installate' }).click()
  await page.getByRole('button', { name: 'Disinstalla Blender' }).click()
  api['/api/u/apps'] = []
  await page.getByRole('alertdialog').getByRole('button', { name: 'Disinstalla' }).click()
  await page.getByRole('button', { name: 'Disinstalla Blender' }).waitFor({ state: 'detached' })
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.twice = async () => { // the PC names the same thing twice: a page with two rows of one key would stop working
  let live
  const now = await open(viewports.phone, '/now', ws => (live = ws))
  await now.page.getByText('Accesso da iPhone').waitFor()
  live.send(JSON.stringify({ type: 'event', data: { ...api['/api/events'][0], notify: false } })) // already in the list that was just read
  live.send(JSON.stringify({ type: 'event', data: { id: 6, ts: Date.now(), level: 'info', kind: 'job', message: 'Copia finita', read: false } }))
  await now.page.locator('.note').getByText('Copia finita').waitFor()
  assert.equal(await now.page.locator('.note').getByText(api['/api/events'][0].message).count(), 1)
  assert.deepEqual(now.errors, [])
  await now.ctx.close()
  // a task of the service and one of the user can have the same number
  api['/api/u/jobs'] = [{ id: 7, scope: 'user', kind: 'action', title: 'Azione aperta', started: Date.now(), status: 'running', exitCode: null }]
  api['/api/u/jobs/7'] = { ...api['/api/u/jobs'][0], output: 'azione' }
  api['/api/jobs/7'] = { id: 7, scope: 'system', kind: 'routine', title: 'Routine: Buonanotte', started: Date.now(), status: 'running', exitCode: null, output: 'passo 1' }
  api['/api/routines/r1/run'] = { id: 7 }
  const run = await open(viewports.phone, '/now', ws => (live = ws))
  run.live = live
  await run.page.waitForTimeout(500)
  await run.page.getByRole('button', { name: 'Buonanotte' }).click()
  await run.page.locator('.panel pre').waitFor()
  await run.page.waitForTimeout(300)
  assert.equal(await run.page.locator('.panel pre').innerText(), 'passo 1', 'the output of the routine just started')
  run.live.send(JSON.stringify({ type: 'job', data: { ...api['/api/u/jobs'][0], append: 'azione' } }))
  await run.page.waitForTimeout(200)
  assert.equal(await run.page.locator('.panel pre').innerText(), 'passo 1', 'what the other one writes stays out')
  await run.ctx.close()
  // winget lists a program once for each version installed
  api['/api/u/apps/updates'] = ['8.0.1', '8.0.2'].map(version => ({ name: '.NET Runtime', id: 'Microsoft.DotNet.Runtime.8', version, available: '8.0.9' }))
  const apps = await visit(viewports.phone, '/apps')
  await apps.page.getByRole('button', { name: 'Aggiornamenti' }).click()
  await apps.page.getByRole('button', { name: 'Controlla aggiornamenti' }).click()
  await apps.page.getByText('8.0.2').waitFor()
  assert.deepEqual(apps.errors, [])
  await apps.ctx.close()
  // two of Windows' folders moved to the same place
  const roots = api['/api/u/files/roots']
  api['/api/u/files/roots'] = { ...roots, places: ['Music', 'Video'].map(name => ({ name, path: 'D:\\Media' })) }
  const files = await visit(viewports.phone, '/files')
  await files.page.locator('a.row').nth(1).waitFor()
  assert.deepEqual(files.errors, [])
  await files.ctx.close()
  api['/api/u/files/roots'] = roots
  // the PC's clock put back over midnight: today, yesterday, today
  const events = api['/api/events'], ago = h => Date.now() - h * 3600_000
  api['/api/events'] = [ago(0), ago(24), ago(0)].map((ts, i) => ({ id: 9 - i, ts, level: 'info', kind: 'system', message: `Evento ${i}`, read: true }))
  const notes = await visit(viewports.phone, '/notifications')
  await notes.page.getByText('Evento 2').waitFor()
  assert.equal(await notes.page.locator('.day').count(), 2)
  assert.deepEqual(notes.errors, [])
  await notes.ctx.close()
  api['/api/events'] = events
}

groups.late = async () => { // an answer that comes after something newer: what was done here, or said by the PC, meanwhile stays
  /** The next question to an address waits for go(). */
  const hold = async (page, url, json) => {
    let go; const gate = new Promise(r => (go = r))
    await page.route('**' + url, async r => { await gate; await r.fulfill({ json }) }, { times: 1 })
    return go
  }
  const notte = { id: 1, name: 'Notte', icon: 'moon', trigger: 'manual', enabled: true, steps: [{ kind: 'wait', seconds: 60 }] }
  let live
  const { ctx, page, errors } = await open(viewports.desktop, '/settings', ws => (live = ws))
  // a routine that starts while the list is being read
  let go = await hold(page, '/api/routines', [notte])
  await page.goto(base + '/tools')
  await page.waitForTimeout(300)
  api['/api/routines'] = [{ ...notte, runningJobId: 5 }]
  live.send(JSON.stringify({ type: 'routine_progress', data: { routineId: 1, jobId: 5, name: 'Notte', status: 'running', currentStep: 0, steps: [{ index: 0, kind: 'wait', label: 'Attesa', status: 'running' }] } }))
  await page.locator('.lr-steps').waitFor()
  go()
  await page.waitForTimeout(400)
  assert.equal(await page.locator('.lr-steps').count(), 1, 'the steps of the routine are still there')
  // an action being saved, left, and another one begun
  go = await hold(page, '/api/u/actions', { id: 9 })
  const add = page.getByRole('button', { name: 'Nuova azione personalizzata' }), name = page.locator('#ca-name')
  await add.click()
  await name.fill('Prima')
  await page.locator('#ca-url').fill('https://example.com')
  await page.locator('.editor .actions button').click()
  await page.getByRole('button', { name: 'Annulla' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Scarta' }).click()
  await add.click()
  await name.fill('Seconda')
  go()
  await page.waitForTimeout(400)
  assert.equal(await name.inputValue({ timeout: 1000 }), 'Seconda', 'the second one is still being written')
  assert.deepEqual(errors, [])
  await ctx.close()
  // the volume moved before the PC has said what it was
  const rd = await connect(viewports.phone), options = rd.page.getByRole('button', { name: 'Opzioni', exact: true }), volume = rd.page.getByLabel('Volume del PC')
  const sound = async () => { await options.click(); await rd.page.locator('.panel .seg.tabs button').nth(2).click() }
  await sound()
  await volume.waitFor()
  await rd.page.keyboard.press('Escape')
  await rd.page.locator('.panel').waitFor({ state: 'detached' })
  go = await hold(rd.page, '/api/d/volume', { level: 40, muted: false, device: 'Altoparlanti' })
  await sound()
  await volume.fill('70')
  go()
  await rd.page.waitForTimeout(400)
  assert.equal(await volume.inputValue(), '70')
  assert.deepEqual(rd.errors, [])
  await rd.ctx.close()
}

groups.leave = async () => { // "Esci" goes back: the phone's back button must not open the desktop, or light the webcam, again
  const { ctx, page, errors } = await visit(viewports.phone, '/power')
  const at = p => page.waitForURL(base + p)
  await page.getByRole('link', { name: 'Dashboard' }).first().click()
  await at('/')
  await page.getByRole('link', { name: 'Apri il desktop remoto' }).click()
  await at('/desktop')
  await page.getByRole('button', { name: 'Esci', exact: true }).click()
  await at('/')
  await page.goBack()
  await at('/power')
  await page.goForward()
  await at('/')
  await page.getByRole('link', { name: 'Apri il desktop remoto' }).click()
  await page.getByRole('button', { name: 'Opzioni', exact: true }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Altro', exact: true }).click()
  await page.getByRole('button', { name: 'Webcam del PC' }).click()
  await at('/desktop/webcam')
  await page.getByRole('button', { name: 'Esci dalla webcam' }).click()
  await at('/')
  await page.goBack()
  await at('/power')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.over = async () => { // a notification tapped with something open over the page: it goes with the page
  const { ctx, page, errors } = await visit(viewports.phone, '/power')
  const tapped = () => page.evaluate(() => navigator.serviceWorker.dispatchEvent(new MessageEvent('message', { data: { open: '/notifications' } })))
  await page.getByRole('button', { name: 'Riavvia' }).first().click()
  await page.getByRole('alertdialog').or(page.getByRole('dialog')).waitFor()
  await tapped()
  await page.waitForURL('**/notifications')
  await page.getByRole('alertdialog').or(page.getByRole('dialog')).waitFor({ state: 'detached' })
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.pausing = async () => { // the second of two quick taps falls on "Until resumed", which comes up under the finger: PCC would stay paused for good
  const asked = []
  api['/api/mode'] = (method, body) => { if (method === 'POST') asked.push(body); return { mode: method === 'POST' ? body.mode : 'active' } }
  const { ctx, page, errors } = await visit(viewports.phone, '/')
  const b = page.getByRole('button', { name: 'Metti in pausa' }).first()
  await b.evaluate(n => n.scrollIntoView({ block: 'center' }))
  await page.waitForTimeout(400)
  const r = await b.boundingBox(), at = [r.x + r.width / 2, r.y + r.height / 2]
  for (let i = 0; i < 2; i++) { await page.touchscreen.tap(...at); await page.waitForTimeout(200) }
  await page.waitForTimeout(700)
  assert.deepEqual(asked, [])
  await page.getByRole('button', { name: '15 min' }).tap()
  await page.waitForTimeout(300)
  assert.deepEqual(asked, [{ mode: 'paused', minutes: 15 }])
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.bar = async () => { // a notice never lies on "Paste here", and the one that says it is done comes where the bar was
  api['/api/u/files/list'] = { path: DIR, parent: 'C:\\Users\\x', entries: [file('a.txt')] }
  api['/api/u/files/transfer'] = {}
  for (const v of [viewports.phone, viewports.desktop]) {
    const { ctx, page, errors } = await visit(v, FOLDER)
    await page.getByRole('button', { name: 'Azioni per a.txt' }).click()
    await page.getByRole('menuitem', { name: 'Copia' }).click()
    await page.locator('.toast').waitFor()
    await page.waitForTimeout(700)
    const [bar, notice] = await Promise.all([page.locator('.strip.glass-bar').boundingBox(), page.locator('.toast').boundingBox()])
    assert.ok(notice.y + notice.height <= bar.y || notice.y >= bar.y + bar.height, `${v.width}: the notice is clear of the bar (${JSON.stringify([notice, bar])})`)
    await page.locator('.toast').waitFor({ state: 'detached' })
    await page.getByRole('button', { name: 'Incolla qui' }).click()
    await page.locator('.toast').waitFor()
    const seen = []
    for (let i = 0; i < 8; i++) { seen.push((await page.locator('.toast').boundingBox()).y); await page.waitForTimeout(80) }
    assert.ok(seen.every(y => y > v.height / 2), `${v.width}: done, said below (${seen})`)
    assert.deepEqual(errors, [])
    await ctx.close()
  }
}

groups.countdown = async () => { // with PCC paused no numbers come from the PC: the time left goes on by itself
  api['/api/power'] = { ...api['/api/power'], scheduled: { action: 'shutdown', at: Date.now() / 1000 + 50 } }
  const { ctx, page, errors } = await open(viewports.phone, '/', () => {})
  const soon = page.locator('.soon span')
  await soon.waitFor()
  const first = await soon.textContent()
  await page.waitForTimeout(2200)
  assert.notEqual(await soon.textContent(), first)
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.unanswered = async () => { // the first question about Windows Update gets no answer
  const { ctx, page } = await visit(viewports.phone, '/')
  await page.route('**/api/tools/updates', r => r.abort())
  await page.goto(base + '/tools')
  await page.locator('.row', { hasText: 'Windows Update' }).getByText('Non disponibile').waitFor({ timeout: 4000 })
  await ctx.close()
}

groups.question = async () => { // a lock after a restart does not hide the restart
  api['/api/routines'] = [{ ...api['/api/routines'][0], hasDanger: true, steps: [{ kind: 'power', action: 'restart' }, { kind: 'power', action: 'lock' }] }]
  const { ctx, page } = await visit(viewports.phone, '/now')
  await page.getByRole('button', { name: 'Buonanotte' }).click()
  await page.locator('.dlg').getByText('Alla fine il PC si riavvia.').waitFor({ timeout: 3000 })
  await ctx.close()
}

groups.hosts = async () => { // the window of a Store app belongs to a program they all share: closing it would close them all
  api['/api/u/windows'] = [...api['/api/u/windows'], { handle: 8, title: 'Calcolatrice', pid: 8, process: 'ApplicationFrameHost', app: 'Calcolatrice' }, { handle: 9, title: 'Download', pid: 9, process: 'explorer', app: 'Esplora file' }]
  api['/api/routines'] = [{ id: 1, name: 'Notte', icon: 'moon', trigger: 'manual', enabled: true, steps: [{ kind: 'close_app', name: 'Spotify', label: 'Spotify' }] }]
  const { ctx, page } = await visit(viewports.desktop, '/tools')
  await page.locator('.r-row .text').first().click()
  await page.getByRole('tab', { name: 'Passi' }).click()
  const names = page.locator('.app-pick option')
  await names.filter({ hasText: 'Outlook' }).waitFor({ state: 'attached' }) // the open windows are in the list
  assert.deepEqual((await names.allTextContents()).filter(n => /Calcolatrice|Esplora/.test(n)), [])
  await ctx.close()
}

const after = (ms, body, status = 200) => async r => { await new Promise(done => setTimeout(done, ms)); await r.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) }) }

groups.saving = async () => { // a routine that takes its time to be saved, left for another one
  api['/api/routines'] = ['Notte', 'Studio'].map((name, i) => ({ id: i + 1, name, icon: 'moon', trigger: 'daily 23:30', enabled: true, steps: [{ kind: 'volume', level: 40 }] }))
  const { ctx, page, errors } = await visit(viewports.desktop, '/tools')
  await page.route('**/api/routines/1', after(2000, { id: 1 }))
  await page.locator('.r-row .text').first().click()
  await page.getByRole('tab').last().click()
  await page.locator('.panel button.primary').last().click()
  await page.keyboard.press('Escape')
  await page.locator('.panel').waitFor({ state: 'detached', timeout: 1500 })
  await page.locator('.r-row .text').nth(1).click()
  await page.locator('.panel').waitFor()
  await page.getByText('Routine salvata').waitFor()
  await page.waitForTimeout(500)
  assert.equal(await page.locator('.panel').count(), 1, 'the other one is still open')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.output = async () => { // a job that writes, and ends, while its panel opens
  let live
  const job = { id: 3, scope: 'system', kind: 'cleanup', title: 'Pulizia', started: Date.now(), status: 'running', exitCode: null }
  api['/api/jobs'] = [job]
  const { ctx, page, errors } = await open(viewports.phone, '/tools', ws => (live = ws))
  await page.route('**/api/jobs/3', after(800, { ...job, output: 'riga 1\nriga 2\n' }))
  await page.locator('main button').filter({ hasText: /^Pulizia/ }).first().click()
  await page.waitForTimeout(300)
  live.send(JSON.stringify({ type: 'job', data: { ...job, append: 'riga 2\n' } })) // in the answer too
  live.send(JSON.stringify({ type: 'job', data: { ...job, status: 'done', exitCode: 0, append: 'riga 3\n' } }))
  await page.waitForTimeout(1200)
  assert.equal(await page.locator('.panel pre').textContent(), 'riga 1\nriga 2\nriga 3\n')
  assert.equal(await page.locator('.panel .badge').innerText(), 'Completata')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.typed = async () => { // a number written while the PC's answer is on its way stays
  const { ctx, page, errors } = await visit(viewports.phone, '/settings/password')
  const f = page.locator('#idle')
  await f.waitFor()
  await page.route('**/api/settings', after(2500, { idleMinutes: 30, autostart: true }))
  await page.getByRole('link', { name: 'File', exact: true }).last().click()
  await page.waitForURL('**/files')
  await settled(page)
  await page.goBack()
  await page.waitForURL('**/settings/password')
  await settled(page)
  await f.fill('45')
  await page.waitForTimeout(2500)
  assert.equal(await f.inputValue(), '45')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.said = async () => { // the PC's errors have values in them: they are translated all the same
  const { ctx, page } = await visit(viewports.phone, FOLDER)
  await page.route('**/api/u/files/upload*', after(0, { error: 'A folder named foto (1) already exists' }, 400))
  await page.locator('input[type=file]').first().setInputFiles({ name: 'foto (1)', mimeType: 'text/plain', buffer: Buffer.from('x') })
  await page.getByText('Esiste già una cartella con il nome foto (1)').first().waitFor()
  await ctx.close()
}

groups.picking = async () => { // a phone gets a video ready before it hands it over, and the PC has its own things to answer: the page says it all along
  const { ctx, page, errors } = await visit(viewports.phone, FOLDER)
  await page.route('**/api/auth/control', after(1500, {}))
  const card = page.locator('.uploads'), choose = async () => {
    const chooser = page.waitForEvent('filechooser')
    await page.getByRole('button', { name: 'Altre azioni' }).or(page.locator('.page-head button').last()).first().click()
    await page.getByRole('menuitem', { name: 'Carica file' }).click()
    return chooser
  }
  await choose()
  await card.getByText('Preparo i file…').waitFor({ timeout: 1000 })
  await page.locator('input[type=file]').first().dispatchEvent('cancel') // nothing chosen
  await card.waitFor({ state: 'detached' })
  const chooser = await choose()
  await chooser.setFiles(['uno.mov', 'due.txt'].map(name => ({ name, mimeType: 'text/plain', buffer: Buffer.from('x') })))
  await page.waitForTimeout(400)
  assert.deepEqual(await card.locator('.name').allTextContents(), ['uno.mov', 'due.txt'], 'before the PC has answered')
  assert.equal(await card.getByText('Preparo i file…').count(), 0)
  // many at once stay in their card, which scrolls
  await (await choose()).setFiles(Array.from({ length: 40 }, (_, i) => ({ name: `foto ${i}.jpg`, mimeType: 'image/jpeg', buffer: Buffer.from('x') })))
  await page.waitForTimeout(300)
  const b = await card.boundingBox()
  assert.ok(b.y > 200, `the page stays in sight (${b.y})`)
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.words = async () => { // what is written on the screen, with nothing over it and no space lost
  let { ctx, page, errors } = await visit(viewports.phone, '/nowhere')
  const back = await page.locator('.back-link').boundingBox(), title = await page.locator('.view h1').evaluate(n => { const r = document.createRange(); r.selectNodeContents(n); return r.getBoundingClientRect().x })
  assert.ok(title >= back.x + back.width, `the words of a page that does not exist are under the back button (${title})`)
  await page.goto(base + '/tools')
  assert.match(await page.locator('.r-last').first().innerText(), /\S · Completata$/)
  api['/api/u/files/roots'] = { drives: [], places: [{ name: 'Download', path: DIR }], uploadMaxMb: 100 }
  await page.goto(base + '/files')
  await page.locator('.view .group a.row').first().waitFor()
  assert.equal(await page.locator('.view .group a.row').first().innerText(), 'Download')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.tools = async () => {
  api['/api/u/actions'] = [{ id: 1, name: 'Volume basso', kind: 'volume', file: '', args: '', config: { level: 20 } }]
  const { ctx, page, errors } = await visit(viewports.phone, '/tools')
  await page.locator('.act-row .text').click()
  await page.locator('.panel').waitFor()
  await page.getByRole('button', { name: 'Annulla' }).click() // nothing changed: nothing to ask
  await page.locator('.panel').waitFor({ state: 'detached', timeout: 2000 })
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.ai = async () => {
  api['/api/u/agents/s1'] = { events: [{ k: 'user', ts: Date.now(), text: 'ciao' }, { k: 'tool', name: 'Bash', input: JSON.stringify({ command: 'npm --prefix web run check && node tests/ui/gestures.mjs pages,scroll,rows' }) }] }
  api['/api/u/term'] = { shells: [{ id: 'pwsh', name: 'PowerShell' }], sessions: [{ id: 1, title: 'PowerShell', cwd: 'C:\\', started: Date.now(), exited: null, exitCode: null, mine: true }] }
  const { ctx, page, errors } = await visit(viewports.phone, '/ai')
  // a session is the whole page, not something further down
  await page.locator('aside .group button.row').first().click()
  const feed = page.locator('.feed')
  await feed.waitFor()
  await page.waitForTimeout(400)
  const b = await feed.boundingBox()
  assert.ok(b.y < 300, `the session is in sight (${b.y})`)
  assert.equal(await feed.evaluate(n => n.scrollWidth - n.clientWidth), 0, 'and no wider than its box')
  // what the PC says while its list of events is on the way is not lost: it may be a question that waits for an answer
  const old = { k: 'user', ts: 1, text: 'prima' }, asked = { k: 'permission', ts: 2, requestId: 'q1', name: 'Bash', input: '{}' }
  api['/api/u/agents/s1'] = { events: [old] }
  let live
  const race = await open(viewports.phone, '/ai', ws => (live = ws))
  await race.page.route('**/api/u/agents/s1', async r => { live.send(JSON.stringify({ type: 'agent', data: { id: 's1', ev: old } })); live.send(JSON.stringify({ type: 'agent', data: { id: 's1', ev: asked } })); await new Promise(d => setTimeout(d, 300)); await r.continue() })
  await race.page.locator('aside .group button.row').first().click()
  await race.page.waitForResponse(/agents\/s1$/)
  await race.page.waitForTimeout(300)
  assert.equal(await race.page.getByRole('button', { name: 'Consenti' }).count(), 1, 'the question is still there')
  assert.equal(await race.page.locator('.feed').getByText('prima').count(), 1, 'and nothing is there twice')
  await race.ctx.close()
  // what the terminal wrote before is reached with a finger; its keys leave the phone's keyboard as it is
  await page.routeWebSocket(/ws\/u\/term/, ws => { setTimeout(() => ws.send(Buffer.from(Array.from({ length: 200 }, (_, i) => 'riga ' + i).join('\r\n'))), 100) })
  await page.getByRole('button', { name: 'Terminale' }).first().click()
  const first = () => page.locator('.xterm-rows > div').first().textContent().then(x => +x.replace(/\D/g, ''))
  await page.getByText('riga 199').waitFor()
  const f = await fingers(ctx, page), t = await page.locator('.xterm').boundingBox(), top = await first()
  await f.drag([[t.x + 100, t.y + 80]], [[t.x + 100, t.y + 280]], { steps: 12 })
  await page.waitForTimeout(400)
  assert.ok(await first() < top - 10, `back through the output (${top} -> ${await first()})`)
  await f.tap([[t.x + 100, t.y + 100]])
  await page.evaluate(() => { window.__left = 0; document.activeElement.addEventListener('blur', () => __left++) })
  const key = await page.getByRole('button', { name: 'Tab', exact: true }).boundingBox()
  await f.tap([[key.x + 10, key.y + 20]])
  await page.waitForTimeout(200)
  assert.equal(await page.evaluate(() => __left), 0)
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.remote = async () => {
  const phone = await connect(viewports.phone)
  await phone.page.getByRole('button', { name: 'Opzioni', exact: true }).click()
  await phone.page.waitForTimeout(700)
  // each tab opens from its top, and the panel is as tall as what it holds
  const tabs = phone.page.locator('.panel .seg.tabs')
  await phone.page.locator('.panel .body').evaluate(n => n.scrollTo(0, 300))
  for (const i of [1, 2, 3, 0]) {
    await tabs.locator('button').nth(i).click()
    await phone.page.waitForTimeout(350)
    const spare = await phone.page.evaluate(() => document.querySelector('.panel').getBoundingClientRect().bottom - document.querySelector('.panel .content').getBoundingClientRect().bottom)
    assert.ok(spare < 60, `tab ${i}: ${spare} px of nothing`)
    assert.equal(await phone.page.locator('.panel .body').evaluate(n => n.scrollTop), 0)
  }
  assert.deepEqual(phone.errors, [])
  await phone.ctx.close()
  // the phone's keyboard is gone, but the view still says it is moved: the bar at the bottom stays whole
  const moved = await connect(viewports.phone, height => Object.defineProperty(window, 'visualViewport', { value: Object.assign(new EventTarget(), { width: 393, height, offsetTop: 40, offsetLeft: 0, scale: 1 }) }), viewports.phone.height)
  const dock = await moved.page.locator('.dock').boundingBox()
  assert.ok(dock.y + dock.height <= viewports.phone.height, `the bar is on the screen (${dock.y + dock.height})`)
  await moved.ctx.close()
  // the bar of the PC: a mouse resting on the edge of the screen keeps it open
  const { ctx, page } = await connect(viewports.desktop)
  await page.mouse.move(720, 500)
  await page.waitForTimeout(1200)
  await page.mouse.move(720, 2, { steps: 4 })
  await page.waitForTimeout(500)
  for (let i = 0; i < 20; i++) {
    await page.mouse.move(720 + (i % 2), 2)
    await page.waitForTimeout(100)
    assert.ok(await page.evaluate(() => document.querySelector('.top').classList.contains('open')), `open after ${i * 100} ms`)
  }
  await ctx.close()
}

await start()
let failed = 0
for (const [name, run] of Object.entries(groups).filter(([n]) => !only.length || only.includes(n))) { // one at a time: a flick is a matter of milliseconds
  const before = { ...api }
  try { await run(); console.log('ok   ' + name) } catch (e) { failed++; console.log('FAIL ' + name + '\n' + (e.stack ?? e)) }
  for (const k of Object.keys(api)) k in before ? (api[k] = before[k]) : delete api[k]
}
await stop()
process.exit(failed ? 1 : 0)
