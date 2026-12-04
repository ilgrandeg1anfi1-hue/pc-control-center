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
  const name = exe ? exe.split('\\').pop()!.replace(/\.exe$/i, '') : fg.process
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

const pretty = (s: string) => ({ windowsterminal: 'Terminale', explorer: 'Esplora file', code: 'VS Code', msedge: 'Edge', chrome: 'Chrome', firefox: 'Firefox' } as Record<string, string>)[s.toLowerCase()] ?? s

// a game's window title is usually its name; the exe name is the fallback
const gameName = (fg: Fg) => fg.title.trim() || pretty(fg.process)
