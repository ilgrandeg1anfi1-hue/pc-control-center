// What the PC is doing, from the foreground window: decides which tools the "Now" screen shows.
export type Fg = { process: string; exe: string | null; title: string; fullscreen: boolean; since: number }
export type Kind = 'game' | 'ai' | 'video' | 'chat' | 'music' | 'general'
export type Ctx = { kind: Kind; app: string }

const browsers = /^(chrome|msedge|firefox|brave|opera|opera_gx|vivaldi|arc|zen|librewolf|waterfox)$/i
const players: Record<string, string> = { vlc: 'VLC', 'mpc-hc64': 'MPC-HC', 'mpc-hc': 'MPC-HC', potplayermini64: 'PotPlayer', potplayer: 'PotPlayer', video: 'Films & TV', mpv: 'mpv' }
const sites: [RegExp, string][] = [
  [/youtube/i, 'YouTube'], [/netflix/i, 'Netflix'], [/twitch/i, 'Twitch'], [/prime video/i, 'Prime Video'], [/disney\+/i, 'Disney+'],
  [/raiplay/i, 'RaiPlay'], [/crunchyroll/i, 'Crunchyroll'], [/vimeo/i, 'Vimeo'], [/mediaset ?infinity/i, 'Mediaset Infinity'], [/dazn/i, 'DAZN'],
]
const chats: Record<string, string> = {
  discord: 'Discord', whatsapp: 'WhatsApp', 'whatsapp.root': 'WhatsApp', telegram: 'Telegram', signal: 'Signal', 'ms-teams': 'Teams', teams: 'Teams',
  slack: 'Slack', messenger: 'Messenger',
}
const terminals = /^(windowsterminal|powershell|pwsh|cmd|conhost|wezterm-gui|alacritty|code|cursor|windsurf|warp)$/i
const agents: Record<string, string> = { claude: 'Claude', codex: 'Codex', ollama: 'Ollama', gemini: 'Gemini', antigravity: 'Antigravity' }
const stores = /\\(steamapps\\common|epic games|riot games|xboxgames|gog galaxy\\games|gog games|ea games|ubisoft game launcher\\games|battle\.net)\\/i

/** Nothing in front: the desktop itself belongs to the program of the folders, but a folder's window always has a title. */
const bare = (fg: Fg) => /^explorer$/i.test(fg.process) && (!fg.title || fg.title === 'Program Manager')

/** `agent`: the coding agent working in a terminal or editor (see `terminalAgent`), shown in its place when that is in front. */
export function classify(fg: Fg | null, agent: string | null = null): Ctx {
  if (!fg) return { kind: 'general', app: '' }
  const p = fg.process.toLowerCase()
  if (bare(fg)) return { kind: 'general', app: 'Desktop' }
  const exe = fg.exe ?? ''
  const name = exe ? exe.split(/[\\/]/).pop()!.replace(/\.exe$/i, '') : fg.process
  if (chats[p]) return { kind: 'chat', app: chats[p] }
  if (p === 'spotify') return { kind: 'music', app: 'Spotify' }
  if (players[p]) return { kind: 'video', app: players[p] }
  if (browsers.test(p)) {
    const site = sites.find(([re]) => re.test(fg.title))
    if (site) return { kind: 'video', app: site[1] }
    if (/whatsapp/i.test(fg.title)) return { kind: 'chat', app: 'WhatsApp' }
    if (/discord/i.test(fg.title)) return { kind: 'chat', app: 'Discord' }
    return { kind: 'general', app: pretty(name) }
  }
  if (/\\OpenAI\.Codex_/i.test(exe)) return { kind: 'ai', app: 'Codex' } // the Codex app's window is ChatGPT.exe
  if (agents[p]) return { kind: 'ai', app: agents[p] }
  if (terminals.test(p) && agent) return { kind: 'ai', app: agent }
  if (stores.test(exe) || (fg.fullscreen && !terminals.test(p))) return { kind: 'game', app: gameName(fg) }
  return { kind: 'general', app: pretty(name) }
}

export type AgentInfo = { sessions: { agent: string; updated: number }[]; cli: string[] }

/** The agent at work in a terminal: one running there (the one that wrote last, when several do), else one whose session log
 *  changed in the last 5 minutes. A CLI agent that runs in another tab still counts: the window does not say which tab is which. */
export function terminalAgent(a: AgentInfo | null, now: number): string | null {
  if (!a) return null
  const recent = [...a.sessions].sort((x, y) => y.updated - x.updated)
  return recent.find(s => a.cli.includes(s.agent))?.agent ?? a.cli[0] ?? recent.find(s => now - s.updated < 5 * 60_000)?.agent ?? null
}

const pretty = (s: string) => ({ windowsterminal: 'Terminal', brave: 'Brave', opera: 'Opera', vivaldi: 'Vivaldi', explorer: 'File Explorer', code: 'VS Code', photos: 'Photos', 'microsoft.photos': 'Photos', powerpnt: 'PowerPoint', winword: 'Word', excel: 'Excel', msedge: 'Edge', chrome: 'Chrome', firefox: 'Firefox' } as Record<string, string>)[s.toLowerCase()] ?? s

// a game's window title is usually its name; the exe name is the fallback
const gameName = (fg: Fg) => fg.title.trim() || pretty(fg.process)

// labels and app names are English keys, translated where shown (this file stays free of imports: tests run it in Node)
// one-tap shortcuts for the app in front, sent as physical keys (KeyboardEvent.code) to the PC
export type Shortcut = { label: string; icon: string; keys: string[] }
const icons: Record<string, string> = {
  Previous: 'aleft', Next: 'aright', Back: 'aleft', Forward: 'aright', 'Zoom +': 'zoom', 'Zoom −': 'zoomout', Rotate: 'refresh', 'Full screen': 'fullscreen', Exit: 'close', Start: 'play',
  'Black screen': 'moon', 'Page up': 'aup', 'Page down': 'adown', 'Up a folder': 'up', Refresh: 'refresh', Reload: 'refresh', 'New folder': 'folder', Save: 'save', Undo: 'undo', Redo: 'redo',
  Pause: 'pause', Mute: 'mute', 'Prev. tab': 'back', 'Next tab': 'chevron', 'Switch window': 'switch', 'Show desktop': 'desktop', Maximize: 'window', Minimize: 'minimize', Screenshot: 'shot',
}
const k = (label: string, ...keys: string[]): Shortcut => ({ label, icon: icons[label], keys })
const zoom = [k('Zoom +', 'ControlLeft', 'NumpadAdd'), k('Zoom −', 'ControlLeft', 'NumpadSubtract')]
const pads: [RegExp, Shortcut[]][] = [
  [/^(photos|microsoft\.photos|imageglass|i_view64|i_view32|jpegview|nomacs|xnview|xnviewmp|honeyview)$/i,
    [k('Previous', 'ArrowLeft'), k('Next', 'ArrowRight'), ...zoom, k('Rotate', 'ControlLeft', 'KeyR'), k('Full screen', 'F11'), k('Exit', 'Escape')]],
  [/^(powerpnt|soffice\.bin|simpress)$/i,
    [k('Start', 'F5'), k('Back', 'ArrowLeft'), k('Forward', 'ArrowRight'), k('Black screen', 'KeyB'), k('Exit', 'Escape')]],
  [/^(acrobat|acrord32|sumatrapdf|foxitpdfreader|pdfxedit)$/i, [k('Page up', 'PageUp'), k('Page down', 'PageDown'), ...zoom]],
  [/^explorer$/i, [k('Back', 'AltLeft', 'ArrowLeft'), k('Up a folder', 'AltLeft', 'ArrowUp'), k('Refresh', 'F5'), k('New folder', 'ControlLeft', 'ShiftLeft', 'KeyN')]],
  [/^(winword|excel|onenote|notepad|notepad\+\+|code|cursor|windsurf)$/i,
    [k('Save', 'ControlLeft', 'KeyS'), k('Undo', 'ControlLeft', 'KeyZ'), k('Redo', 'ControlLeft', 'KeyY'), k('Page up', 'PageUp'), k('Page down', 'PageDown')]],
]
const videoPad = [k('Back', 'ArrowLeft'), k('Forward', 'ArrowRight'), k('Pause', 'Space'), k('Full screen', 'KeyF'), k('Mute', 'KeyM')]
const browserPad = [k('Back', 'AltLeft', 'ArrowLeft'), k('Forward', 'AltLeft', 'ArrowRight'), k('Reload', 'F5'),
  k('Prev. tab', 'ControlLeft', 'ShiftLeft', 'Tab'), k('Next tab', 'ControlLeft', 'Tab'), k('Page up', 'PageUp'), k('Page down', 'PageDown')]
const windowPad = [k('Switch window', 'AltLeft', 'Tab'), k('Show desktop', 'MetaLeft', 'KeyD'), k('Maximize', 'MetaLeft', 'ArrowUp'),
  k('Minimize', 'MetaLeft', 'ArrowDown'), k('Screenshot', 'MetaLeft', 'ShiftLeft', 'KeyS')]

/** Games, AI agents and chats get none: a stray key there would end up in a match, a prompt or a message. */
export function shortcuts(fg: Fg | null, kind: Kind): Shortcut[] {
  if (!fg || bare(fg) || kind === 'game' || kind === 'ai' || kind === 'chat' || kind === 'music') return []
  if (kind === 'video') return videoPad
  const p = fg.process.toLowerCase()
  const own = pads.find(([re]) => re.test(p))?.[1]
  if (own) return own
  return browsers.test(p) ? browserPad : windowPad
}
