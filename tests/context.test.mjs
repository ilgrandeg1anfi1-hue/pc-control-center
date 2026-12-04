// Self-check of the "Adesso" classifier. Usage: node tests/context.test.mjs (Node 23.6+ runs the .ts directly)
import assert from 'node:assert/strict'
import { classify } from '../web/src/lib/context.ts'

const fg = (process, title = '', exe = `C:\\Program Files\\${process}\\${process}.exe`, fullscreen = false) => ({ process, exe, title, fullscreen, since: 0 })
const cases = [
  [fg('Cyberpunk2077', 'Cyberpunk 2077', 'D:\\SteamLibrary\\steamapps\\common\\Cyberpunk 2077\\bin\\x64\\Cyberpunk2077.exe'), false, 'game', 'Cyberpunk 2077'],
  [fg('SomeGame', 'Some Game', 'C:\\Games\\SomeGame.exe', true), false, 'game', 'Some Game'],
  [fg('chrome', 'Lo-fi beats - YouTube - Google Chrome'), false, 'video', 'YouTube'],
  [fg('chrome', 'Lo-fi beats - YouTube - Google Chrome', undefined, true), false, 'video', 'YouTube'], // fullscreen video is not a game
  [fg('msedge', 'Gmail - Microsoft Edge'), false, 'general', 'Edge'],
  [fg('Discord', 'Discord'), false, 'chat', 'Discord'],
  [fg('WhatsApp.Root', 'WhatsApp'), false, 'chat', 'WhatsApp'],
  [fg('WindowsTerminal', 'claude'), true, 'ai', 'Terminale'],
  [fg('WindowsTerminal', 'PowerShell'), false, 'general', 'Terminale'],
  [fg('WindowsTerminal', 'PowerShell', undefined, true), false, 'general', 'Terminale'], // a maximized terminal is not a game
  [fg('Spotify', 'Artist - Song'), false, 'music', 'Spotify'],
  [fg('notepad', 'appunti.txt - Blocco note'), false, 'general', 'notepad'],
]
for (const [f, active, kind, app] of cases) assert.deepEqual(classify(f, active), { kind, app }, `${f.process} "${f.title}"`)
assert.deepEqual(classify(null), { kind: 'general', app: '' })
console.log(`ok   classify: ${cases.length + 1} cases`)

// shortcuts: each app gets its own pad; games, AI and chats get none
import { shortcuts } from '../web/src/lib/context.ts'
const labels = (f, kind) => shortcuts(f, kind).map(s => s.label)
assert.ok(labels(fg('Photos', 'IMG_001.jpg'), 'general').includes('Successiva →'))
assert.ok(labels(fg('POWERPNT', 'Deck.pptx'), 'general').includes('Schermo nero'))
assert.ok(labels(fg('chrome', 'Gmail'), 'general').includes('Ricarica'))
assert.ok(labels(fg('chrome', 'x - YouTube'), 'video').includes('Schermo intero'))
assert.ok(labels(fg('Unknown', 'x'), 'general').includes('Cambia finestra'))
for (const kind of ['game', 'ai', 'chat', 'music']) assert.equal(shortcuts(fg('x'), kind).length, 0)
assert.equal(shortcuts(null, 'general').length, 0)
console.log('ok   shortcuts: 7 cases')
