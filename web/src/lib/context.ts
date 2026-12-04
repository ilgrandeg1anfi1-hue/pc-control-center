// What the PC is doing, from the foreground window: decides which tools the "Adesso" screen shows.
export type Fg = { process: string; exe: string | null; title: string; fullscreen: boolean; since: number }
export type Kind = 'game' | 'ai' | 'video' | 'chat' | 'music' | 'general'
export type Ctx = { kind: Kind; app: string }

const browsers = /^(chrome|msedge|firefox|brave|opera|opera_gx|vivaldi|arc|zen|librewolf|waterfox)$/i
const players: Record<string, string> = { vlc: 'VLC', 'mpc-hc64': 'MPC-HC', 'mpc-hc': 'MPC-HC', potplayermini64: 'PotPlayer', potplayer: 'PotPlayer', video: 'Film e TV', mpv: 'mpv' }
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

/** `agentActive`: an AI agent wrote to its session log in the last minutes. */
export function classify(fg: Fg | null, agentActive = false): Ctx {
  if (!fg) return { kind: 'general', app: '' }
  const p = fg.process.toLowerCase()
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
  if (agents[p]) return { kind: 'ai', app: agents[p] }
  if (terminals.test(p) && agentActive) return { kind: 'ai', app: pretty(name) }
  if (stores.test(exe) || (fg.fullscreen && !terminals.test(p))) return { kind: 'game', app: gameName(fg) }
  return { kind: 'general', app: pretty(name) }
}

const pretty = (s: string) => ({ windowsterminal: 'Terminale', explorer: 'Esplora file', code: 'VS Code', photos: 'Foto', 'microsoft.photos': 'Foto', powerpnt: 'PowerPoint', winword: 'Word', excel: 'Excel', msedge: 'Edge', chrome: 'Chrome', firefox: 'Firefox' } as Record<string, string>)[s.toLowerCase()] ?? s

// a game's window title is usually its name; the exe name is the fallback
const gameName = (fg: Fg) => fg.title.trim() || pretty(fg.process)

// one-tap shortcuts for the app in front, sent as physical keys (KeyboardEvent.code) to the PC
export type Shortcut = { label: string; keys: string[] }
const k = (label: string, ...keys: string[]): Shortcut => ({ label, keys })
const zoom = [k('Zoom +', 'ControlLeft', 'NumpadAdd'), k('Zoom −', 'ControlLeft', 'NumpadSubtract')]
const pads: [RegExp, Shortcut[]][] = [
  [/^(photos|microsoft\.photos|imageglass|i_view64|i_view32|jpegview|nomacs|xnview|xnviewmp|honeyview)$/i,
    [k('← Precedente', 'ArrowLeft'), k('Successiva →', 'ArrowRight'), ...zoom, k('Ruota', 'ControlLeft', 'KeyR'), k('Schermo intero', 'F11'), k('Esci', 'Escape')]],
  [/^(powerpnt|soffice\.bin|simpress)$/i,
    [k('Avvia', 'F5'), k('← Indietro', 'ArrowLeft'), k('Avanti →', 'ArrowRight'), k('Schermo nero', 'KeyB'), k('Esci', 'Escape')]],
  [/^(acrobat|acrord32|sumatrapdf|foxitpdfreader|pdfxedit)$/i, [k('Pagina su', 'PageUp'), k('Pagina giù', 'PageDown'), ...zoom]],
  [/^explorer$/i, [k('← Indietro', 'AltLeft', 'ArrowLeft'), k('Cartella su', 'AltLeft', 'ArrowUp'), k('Aggiorna', 'F5'), k('Nuova cartella', 'ControlLeft', 'ShiftLeft', 'KeyN')]],
  [/^(winword|excel|onenote|notepad|notepad\+\+|code|cursor|windsurf)$/i,
    [k('Salva', 'ControlLeft', 'KeyS'), k('Annulla', 'ControlLeft', 'KeyZ'), k('Ripeti', 'ControlLeft', 'KeyY'), k('Pagina su', 'PageUp'), k('Pagina giù', 'PageDown')]],
]
const videoPad = [k('← Indietro', 'ArrowLeft'), k('Avanti →', 'ArrowRight'), k('Pausa', 'Space'), k('Schermo intero', 'KeyF'), k('Muto', 'KeyM')]
const browserPad = [k('← Indietro', 'AltLeft', 'ArrowLeft'), k('Avanti →', 'AltLeft', 'ArrowRight'), k('Ricarica', 'F5'),
  k('Scheda prec.', 'ControlLeft', 'ShiftLeft', 'Tab'), k('Scheda succ.', 'ControlLeft', 'Tab'), k('Pagina su', 'PageUp'), k('Pagina giù', 'PageDown')]
const windowPad = [k('Cambia finestra', 'AltLeft', 'Tab'), k('Mostra desktop', 'MetaLeft', 'KeyD'), k('Ingrandisci', 'MetaLeft', 'ArrowUp'),
  k('Riduci', 'MetaLeft', 'ArrowDown'), k('Cattura schermo', 'MetaLeft', 'ShiftLeft', 'KeyS')]

/** Games, AI agents and chats get none: a stray key there would end up in a match, a prompt or a message. */
export function shortcuts(fg: Fg | null, kind: Kind): Shortcut[] {
  if (!fg || kind === 'game' || kind === 'ai' || kind === 'chat' || kind === 'music') return []
  if (kind === 'video') return videoPad
  const p = fg.process.toLowerCase()
  const own = pads.find(([re]) => re.test(p))?.[1]
  if (own) return own
  return browsers.test(p) ? browserPad : windowPad
}
