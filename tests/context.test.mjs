// Self-check of the "Now" classifier. Usage: node tests/context.test.mjs (Node 23.6+ runs the .ts directly)
import assert from 'node:assert/strict'
import { classify, terminalAgent } from '../web/src/lib/context.ts'

const fg = (process, title = '', exe = `C:\\Program Files\\${process}\\${process}.exe`, fullscreen = false) => ({ process, exe, title, fullscreen, since: 0 })
const cases = [
  [fg('Cyberpunk2077', 'Cyberpunk 2077', 'D:\\SteamLibrary\\steamapps\\common\\Cyberpunk 2077\\bin\\x64\\Cyberpunk2077.exe'), null, 'game', 'Cyberpunk 2077'],
  [fg('SomeGame', 'Some Game', 'C:\\Games\\SomeGame.exe', true), null, 'game', 'Some Game'],
  [fg('chrome', 'Lo-fi beats - YouTube - Google Chrome'), null, 'video', 'YouTube'],
  [fg('chrome', 'Lo-fi beats - YouTube - Google Chrome', undefined, true), null, 'video', 'YouTube'], // fullscreen video is not a game
  [fg('msedge', 'Gmail - Microsoft Edge'), null, 'general', 'Edge'],
  [fg('Discord', 'Discord'), null, 'chat', 'Discord'],
  [fg('WhatsApp.Root', 'WhatsApp'), null, 'chat', 'WhatsApp'],
  [fg('WindowsTerminal', 'claude'), 'Claude Code', 'ai', 'Claude Code'],
  [fg('Code', 'main.ts - VS Code'), 'Codex', 'ai', 'Codex'],
  [fg('ChatGPT', 'ChatGPT', 'C:\\Program Files\\WindowsApps\\OpenAI.Codex_26.1209.2770.0_x64__2p2nqsd0c76g0\\app\\ChatGPT.exe'), null, 'ai', 'Codex'],
  [fg('ChatGPT', 'ChatGPT', 'C:\\Program Files\\WindowsApps\\OpenAI.ChatGPT-Desktop_1.0.0.0_x64__2p2nqsd0c76g0\\app\\ChatGPT.exe'), null, 'general', 'ChatGPT'],
  [fg('claude', 'Claude'), null, 'ai', 'Claude'],
  [fg('Spotify', 'Artist - Song'), 'Claude Code', 'music', 'Spotify'], // an agent at work elsewhere does not change the app in front
  [fg('WindowsTerminal', 'PowerShell'), null, 'general', 'Terminal'],
  [fg('WindowsTerminal', 'PowerShell', undefined, true), null, 'general', 'Terminal'], // a maximized terminal is not a game
  [fg('Spotify', 'Artist - Song'), null, 'music', 'Spotify'],
  [fg('notepad', 'appunti.txt - Blocco note'), null, 'general', 'notepad'],
]
for (const [f, active, kind, app] of cases) assert.deepEqual(classify(f, active), { kind, app }, `${f.process} "${f.title}"`)
assert.deepEqual(classify(null), { kind: 'general', app: '' })
console.log(`ok   classify: ${cases.length + 1} cases`)

// terminalAgent: a CLI agent running wins (the one that wrote last), else a session written in the last 5 minutes
const now = 10 * 60_000, ses = (agent, ago) => ({ agent, updated: now - ago * 60_000 })
assert.equal(terminalAgent(null, now), null)
assert.equal(terminalAgent({ sessions: [], cli: [] }, now), null)
assert.equal(terminalAgent({ sessions: [], cli: ['Gemini CLI'] }, now), 'Gemini CLI') // no session log of its own
assert.equal(terminalAgent({ sessions: [ses('Claude Code', 1), ses('Codex', 0.5)], cli: ['Claude Code', 'Codex'] }, now), 'Codex')
assert.equal(terminalAgent({ sessions: [ses('Codex', 0.5)], cli: ['Claude Code'] }, now), 'Claude Code') // Codex app's session, Claude in the terminal
assert.equal(terminalAgent({ sessions: [ses('Claude Code', 2)], cli: [] }, now), 'Claude Code') // e.g. the IDE extension
assert.equal(terminalAgent({ sessions: [ses('Claude Code', 9)], cli: [] }, now), null) // stale
console.log('ok   terminalAgent: 7 cases')

// shortcuts: each app gets its own pad; games, AI and chats get none
import { shortcuts } from '../web/src/lib/context.ts'
const labels = (f, kind) => shortcuts(f, kind).map(s => s.label)
assert.ok(labels(fg('Photos', 'IMG_001.jpg'), 'general').includes('Next'))
for (const f of ['Photos', 'POWERPNT', 'Acrobat', 'explorer', 'WINWORD', 'chrome', 'x']) for (const kind of ['general', 'video']) for (const s of shortcuts(fg(f, 'x'), kind)) assert.ok(s.icon, `${s.label} has its icon`)
assert.ok(labels(fg('POWERPNT', 'Deck.pptx'), 'general').includes('Black screen'))
assert.ok(labels(fg('chrome', 'Gmail'), 'general').includes('Reload'))
assert.ok(labels(fg('chrome', 'x - YouTube'), 'video').includes('Full screen'))
assert.ok(labels(fg('Unknown', 'x'), 'general').includes('Switch window'))
for (const kind of ['game', 'ai', 'chat', 'music']) assert.equal(shortcuts(fg('x'), kind).length, 0)
assert.equal(shortcuts(null, 'general').length, 0)
// the desktop is not a folder
for (const title of ['Program Manager', '']) { assert.equal(classify(fg('explorer', title)).app, 'Desktop'); assert.equal(shortcuts(fg('explorer', title), 'general').length, 0) }
assert.equal(classify(fg('explorer', 'Download')).app, 'File Explorer')
console.log('ok   shortcuts: 7 cases')
