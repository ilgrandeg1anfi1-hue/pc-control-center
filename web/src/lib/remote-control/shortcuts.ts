// The keys and shortcuts the user can put on screen. A layout is a list of ids: a catalog entry's, or "combo:<codes>:<name>" for the user's own, with a comma between one
// combination and the next when it is a sequence.
import { t } from '../i18n'
import { SCANCODES } from './keyboard'
import type { ModifierId } from './types'

/** What a tile does when it is not a key combination. */
export type TileAction = 'zoom' | 'release' | 'lock' | 'sas' | `mod-${ModifierId}`

/** tint: the hue of its group, as in the icon tiles of the other pages. next: the combinations that follow the first, in a sequence. */
export type Tile = { id: string; label: string; icon?: string; text?: string; keys?: string[]; next?: string[][]; act?: TileAction; tint?: string }

const k = (id: string, label: string, keys: string[], face: { icon?: string; text?: string } = {}): Tile => ({ id, label, keys, ...face })
const a = (id: TileAction, label: string, face: { icon?: string; text?: string }): Tile => ({ id, label, act: id, ...face })

const KEY_TINT = 'var(--text)' // letters, not a glyph: in the grey of the other pages they look disabled

export const CATALOG: { title: string; tint: string; tiles: Tile[] }[] = [
  { title: t('Windows and apps'), tint: 'var(--c-desk)', tiles: [
    k('win', t('Start menu'), ['MetaLeft'], { icon: 'win' }),
    k('alttab', t('Switch app'), ['AltLeft', 'Tab'], { icon: 'switch' }),
    k('taskview', t('Task view'), ['MetaLeft', 'Tab'], { icon: 'taskview' }),
    k('desktop', t('Desktop'), ['MetaLeft', 'KeyD'], { icon: 'desktop' }),
    k('close', t('Close app'), ['AltLeft', 'F4'], { icon: 'winclose' }),
    k('snap-left', t('Snap left'), ['MetaLeft', 'ArrowLeft'], { icon: 'snapl' }),
    k('snap-right', t('Snap right'), ['MetaLeft', 'ArrowRight'], { icon: 'snapr' }),
    k('explorer', t('File Explorer'), ['MetaLeft', 'KeyE'], { icon: 'folder' }),
    k('run', t('Run'), ['MetaLeft', 'KeyR'], { icon: 'terminal' }),
    k('search', t('Search the PC'), ['MetaLeft', 'KeyS'], { icon: 'search' }),
    k('settings', t('Settings'), ['MetaLeft', 'KeyI'], { icon: 'settings' }),
    k('taskmgr', t('Task Manager'), ['ControlLeft', 'ShiftLeft', 'Escape'], { icon: 'pulse' }),
    k('screenshot', t('Screenshot'), ['MetaLeft', 'ShiftLeft', 'KeyS'], { icon: 'shot' }),
    k('cliphistory', t('Clipboard history'), ['MetaLeft', 'KeyV'], { icon: 'clock' }),
    k('emoji', t('Emoji'), ['MetaLeft', 'Period'], { icon: 'smile' }),
    a('lock', t('Lock PC'), { icon: 'lock' }),
    a('sas', t('Ctrl+Alt+Del'), { icon: 'shield' }),
    a('zoom', t('Magnify the view'), { icon: 'zoom' }),
    a('release', t('Release keys'), { icon: 'keyup' }),
  ] },
  { title: t('Edit'), tint: 'var(--c-files)', tiles: [
    k('copy', t('Copy'), ['ControlLeft', 'KeyC'], { icon: 'copy' }),
    k('cut', t('Cut'), ['ControlLeft', 'KeyX'], { icon: 'cut' }),
    k('pastepc', t('Paste'), ['ControlLeft', 'KeyV'], { icon: 'paste' }),
    k('undo', t('Undo'), ['ControlLeft', 'KeyZ'], { icon: 'undo' }),
    k('redo', t('Redo'), ['ControlLeft', 'KeyY'], { icon: 'redo' }),
    k('selectall', t('Select all'), ['ControlLeft', 'KeyA'], { icon: 'selectall' }),
    k('save', t('Save'), ['ControlLeft', 'KeyS'], { icon: 'save' }),
    k('find', t('Find'), ['ControlLeft', 'KeyF'], { icon: 'search' }),
  ] },
  { title: t('Browser'), tint: 'var(--c-ai)', tiles: [
    k('newtab', t('New tab'), ['ControlLeft', 'KeyT'], { icon: 'plus' }),
    k('closetab', t('Close tab'), ['ControlLeft', 'KeyW'], { text: 'Ctrl W' }),
    k('reopentab', t('Reopen tab'), ['ControlLeft', 'ShiftLeft', 'KeyT'], { text: '⇧ T' }),
    k('nexttab', t('Next tab'), ['ControlLeft', 'Tab'], { icon: 'chevron' }),
    k('goback', t('Back'), ['AltLeft', 'ArrowLeft'], { icon: 'back' }),
    k('address', t('Address bar'), ['ControlLeft', 'KeyL'], { icon: 'globe' }),
    k('reload', t('Reload'), ['F5'], { icon: 'refresh' }),
  ] },
  { title: t('Keys'), tint: KEY_TINT, tiles: [
    k('esc', 'Esc', ['Escape'], { text: 'Esc' }),
    k('tab', 'Tab', ['Tab'], { text: 'Tab' }),
    k('enter', t('Enter'), ['Enter'], { icon: 'enter' }),
    k('backspace', t('Backspace'), ['Backspace'], { icon: 'backspace' }),
    k('del', t('Del'), ['Delete'], { text: t('Del') }),
    k('space', t('Space'), ['Space'], { icon: 'space' }),
    k('up', t('Up arrow'), ['ArrowUp'], { icon: 'aup' }),
    k('down', t('Down arrow'), ['ArrowDown'], { icon: 'adown' }),
    k('left', t('Left arrow'), ['ArrowLeft'], { icon: 'aleft' }),
    k('right-arrow', t('Right arrow'), ['ArrowRight'], { icon: 'aright' }),
    k('home', t('Home'), ['Home'], { text: 'Home' }),
    k('end', t('End'), ['End'], { text: t('End') }),
    k('pgup', t('PgUp'), ['PageUp'], { text: t('PgUp') }),
    k('pgdn', t('PgDn'), ['PageDown'], { text: t('PgDn') }),
    k('insert', t('Insert'), ['Insert'], { text: 'Ins' }),
    k('printscreen', t('Print Screen'), ['PrintScreen'], { icon: 'image' }),
    k('menu', t('Menu key'), ['ContextMenu'], { text: 'Menu' }),
    k('caps', t('Caps Lock'), ['CapsLock'], { text: 'Caps' }),
    a('mod-ctrl', t('Hold Ctrl'), { text: 'Ctrl' }),
    a('mod-alt', t('Hold Alt'), { text: 'Alt' }),
    a('mod-shift', t('Hold Shift'), { text: 'Shift' }),
    a('mod-win', t('Hold Win'), { text: 'Win' }),
  ] },
  { title: t('Media'), tint: 'var(--c-apps)', tiles: [
    k('play', t('Play/Pause'), ['MediaPlayPause'], { icon: 'play' }),
    k('prev', t('Previous track'), ['MediaTrackPrevious'], { icon: 'prev' }),
    k('next', t('Next track'), ['MediaTrackNext'], { icon: 'next' }),
    k('voldown', t('Volume down'), ['AudioVolumeDown'], { icon: 'voldown' }),
    k('volup', t('Volume up'), ['AudioVolumeUp'], { icon: 'volup' }),
    k('mute', t('Mute'), ['AudioVolumeMute'], { icon: 'mute' }),
  ] },
  { title: 'F1–F12', tint: KEY_TINT, tiles: Array.from({ length: 12 }, (_, i) => k(`f${i + 1}`, `F${i + 1}`, [`F${i + 1}`], { text: `F${i + 1}` })) },
]

for (const g of CATALOG) for (const x of g.tiles) x.tint = g.tint
const byId = new Map(CATALOG.flatMap(g => g.tiles).map(x => [x.id, x]))

export const DEFAULT_TILES = ['win', 'alttab', 'desktop', 'explorer', 'pastepc', 'undo', 'selectall', 'save', 'esc', 'enter', 'close', 'lock']

const NAMES: Record<string, string> = {
  ControlLeft: 'Ctrl', AltLeft: 'Alt', ShiftLeft: 'Shift', MetaLeft: 'Win', Escape: 'Esc', Delete: 'Del', PageUp: 'PgUp', PageDown: 'PgDn',
  ArrowUp: '↑', ArrowDown: '↓', ArrowLeft: '←', ArrowRight: '→', Minus: '-', Equal: '=', Comma: ',', Period: '.', Slash: '/',
}
export const keyName = (code: string) => NAMES[code] ?? code.replace(/^(Key|Digit)/, '')

export const MAX_STEPS = 8
export const stepsName = (steps: string[][]) => steps.map(s => s.map(keyName).join('+')).join(', ')
export const comboId = (steps: string[][], name = '') => `combo:${steps.map(s => s.join('+')).join(',')}:${name.trim().slice(0, 24)}`

/** The tile of an id, or null for one that no longer exists or was never valid. */
export function tileOf(id: string): Tile | null {
  const known = byId.get(id)
  if (known) return known
  const m = /^combo:([A-Za-z0-9+,]+):(.*)$/.exec(id)
  if (!m) return null
  const steps = m[1].split(',').map(s => s.split('+'))
  if (steps.length > MAX_STEPS || !steps.every(s => s.length <= 5 && s.every(c => Object.hasOwn(SCANCODES, c)))) return null
  const [keys, ...next] = steps
  return { id, keys, ...(next.length ? { next } : {}), label: m[2] || stepsName(steps), text: keyName(steps.at(-1)!.at(-1)!), tint: KEY_TINT }
}

const STORE = 'rd.keys'

export function loadTiles(): string[] {
  try {
    // up to 1.5.3 each mode had its own keys: the ones of the trackpad go on
    const raw = JSON.parse(localStorage.getItem(STORE) ?? localStorage.getItem('rd.keys.mouse') ?? 'null')
    if (Array.isArray(raw)) return [...new Set(raw)].filter((x): x is string => typeof x === 'string' && !!tileOf(x))
  } catch { /* unreadable: the defaults */ }
  return [...DEFAULT_TILES]
}

export function saveTiles(ids: string[]) {
  try { localStorage.setItem(STORE, JSON.stringify(ids)) } catch { /* private browsing: kept for this visit */ }
}
