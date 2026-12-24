// The keys and shortcuts the user can put on screen. A layout is a list of ids: a catalog entry's, or "combo:<codes>:<name>" for the user's own.
import { t } from '../i18n'
import { SCANCODES } from './keyboard'
import type { ControlMode, ModifierId } from './types'

/** What a tile does when it is not a key combination. */
export type TileAction =
  | 'paste' | 'dictate' | 'right' | 'middle' | 'drag' | 'zoom' | 'windows' | 'keyboard' | 'audio' | 'release' | 'fullscreen' | 'lock' | 'sas'
  | `mod-${ModifierId}`

/** tint: the hue of its group, as in the icon tiles of the other pages. */
export type Tile = { id: string; label: string; icon?: string; text?: string; keys?: string[]; act?: TileAction; tint?: string }

const k = (id: string, label: string, keys: string[], face: { icon?: string; text?: string } = {}): Tile => ({ id, label, keys, ...face })
const a = (id: TileAction, label: string, face: { icon?: string; text?: string }): Tile => ({ id, label, act: id, ...face })

const KEY_TINT = '#d1d1d6' // letters, not a glyph: in the grey of the other pages they look disabled

export const CATALOG: { title: string; tint: string; tiles: Tile[] }[] = [
  { title: t('Tools'), tint: 'var(--accent)', tiles: [
    a('paste', t('Paste from phone'), { icon: 'paste' }),
    a('dictate', t('Dictation'), { icon: 'mic' }),
    a('windows', t('Windows'), { icon: 'window' }),
    a('right', t('Right click'), { icon: 'rclick' }),
    a('middle', t('Middle click'), { icon: 'mclick' }),
    a('drag', t('Drag lock'), { icon: 'drag' }),
    a('zoom', t('Zoom'), { icon: 'zoom' }),
    a('keyboard', t('Keyboard'), { icon: 'keyboard' }),
    a('audio', t('PC audio'), { icon: 'volume' }),
    a('fullscreen', t('Full screen'), { icon: 'fullscreen' }),
    a('lock', t('Lock PC'), { icon: 'lock' }),
    a('release', t('Release keys'), { icon: 'refresh' }),
    a('sas', t('Ctrl+Alt+Del'), { icon: 'shield' }),
  ] },
  { title: t('Windows and apps'), tint: 'var(--c-desk)', tiles: [
    k('win', 'Win', ['MetaLeft'], { icon: 'win' }),
    k('alttab', 'Alt+Tab', ['AltLeft', 'Tab'], { icon: 'switch' }),
    k('taskview', t('Task view'), ['MetaLeft', 'Tab'], { icon: 'apps' }),
    k('desktop', t('Desktop'), ['MetaLeft', 'KeyD'], { icon: 'desktop' }),
    k('close', t('Close app'), ['AltLeft', 'F4'], { icon: 'close' }),
    k('snap-left', t('Snap left'), ['MetaLeft', 'ArrowLeft'], { text: '◧' }),
    k('snap-right', t('Snap right'), ['MetaLeft', 'ArrowRight'], { text: '◨' }),
    k('explorer', t('File Explorer'), ['MetaLeft', 'KeyE'], { icon: 'folder' }),
    k('run', t('Run'), ['MetaLeft', 'KeyR'], { icon: 'terminal' }),
    k('search', t('Search'), ['MetaLeft', 'KeyS'], { icon: 'search' }),
    k('settings', t('Settings'), ['MetaLeft', 'KeyI'], { icon: 'settings' }),
    k('taskmgr', t('Task Manager'), ['ControlLeft', 'ShiftLeft', 'Escape'], { icon: 'cpu' }),
    k('screenshot', t('Screenshot'), ['MetaLeft', 'ShiftLeft', 'KeyS'], { icon: 'image' }),
    k('cliphistory', t('Clipboard history'), ['MetaLeft', 'KeyV'], { icon: 'clock' }),
    k('emoji', t('Emoji'), ['MetaLeft', 'Period'], { text: '☺' }),
  ] },
  { title: t('Edit'), tint: 'var(--c-files)', tiles: [
    k('copy', t('Copy'), ['ControlLeft', 'KeyC'], { icon: 'copy' }),
    k('cut', t('Cut'), ['ControlLeft', 'KeyX'], { icon: 'cut' }),
    k('pastepc', t('Paste'), ['ControlLeft', 'KeyV'], { text: 'Ctrl V' }),
    k('undo', t('Undo'), ['ControlLeft', 'KeyZ'], { icon: 'undo' }),
    k('redo', t('Redo'), ['ControlLeft', 'KeyY'], { icon: 'redo' }),
    k('selectall', t('Select all'), ['ControlLeft', 'KeyA'], { text: 'Ctrl A' }),
    k('save', t('Save'), ['ControlLeft', 'KeyS'], { icon: 'drive' }),
    k('find', t('Find'), ['ControlLeft', 'KeyF'], { text: 'Ctrl F' }),
  ] },
  { title: t('Browser'), tint: 'var(--c-ai)', tiles: [
    k('newtab', t('New tab'), ['ControlLeft', 'KeyT'], { icon: 'plus' }),
    k('closetab', t('Close tab'), ['ControlLeft', 'KeyW'], { text: 'Ctrl W' }),
    k('reopentab', t('Reopen tab'), ['ControlLeft', 'ShiftLeft', 'KeyT'], { text: '⇧ T' }),
    k('nexttab', t('Next tab'), ['ControlLeft', 'Tab'], { icon: 'chevron' }),
    k('goback', t('Back'), ['AltLeft', 'ArrowLeft'], { icon: 'back' }),
    k('address', t('Address bar'), ['ControlLeft', 'KeyL'], { icon: 'globe' }),
    k('reload', t('Reload'), ['F5'], { text: 'F5' }),
  ] },
  { title: t('Keys'), tint: KEY_TINT, tiles: [
    k('esc', 'Esc', ['Escape'], { text: 'esc' }),
    k('tab', 'Tab', ['Tab'], { text: 'tab' }),
    k('enter', t('Enter'), ['Enter'], { text: '↵' }),
    k('backspace', t('Backspace'), ['Backspace'], { text: '⌫' }),
    k('del', t('Del'), ['Delete'], { text: '⌦' }),
    k('space', t('Space'), ['Space'], { text: '␣' }),
    k('up', t('Up arrow'), ['ArrowUp'], { text: '↑' }),
    k('down', t('Down arrow'), ['ArrowDown'], { text: '↓' }),
    k('left', t('Left arrow'), ['ArrowLeft'], { text: '←' }),
    k('right-arrow', t('Right arrow'), ['ArrowRight'], { text: '→' }),
    k('home', t('Home'), ['Home'], { text: '⇤' }),
    k('end', t('End'), ['End'], { text: '⇥' }),
    k('pgup', t('PgUp'), ['PageUp'], { text: '⇞' }),
    k('pgdn', t('PgDn'), ['PageDown'], { text: '⇟' }),
    k('insert', t('Insert'), ['Insert'], { text: 'ins' }),
    k('printscreen', t('Print Screen'), ['PrintScreen'], { text: 'prt' }),
    k('menu', t('Menu key'), ['ContextMenu'], { text: '☰' }),
    k('caps', t('Caps Lock'), ['CapsLock'], { text: '⇪' }),
    a('mod-ctrl', t('Hold Ctrl'), { text: 'ctrl' }),
    a('mod-alt', t('Hold Alt'), { text: 'alt' }),
    a('mod-shift', t('Hold Shift'), { text: '⇧' }),
    a('mod-win', t('Hold Win'), { text: 'win' }),
  ] },
  { title: t('Media'), tint: 'var(--c-apps)', tiles: [
    k('play', t('Play/Pause'), ['MediaPlayPause'], { icon: 'play' }),
    k('prev', t('Previous track'), ['MediaTrackPrevious'], { icon: 'prev' }),
    k('next', t('Next track'), ['MediaTrackNext'], { icon: 'next' }),
    k('voldown', t('Volume down'), ['AudioVolumeDown'], { text: '−' }),
    k('volup', t('Volume up'), ['AudioVolumeUp'], { text: '+' }),
    k('mute', t('Mute'), ['AudioVolumeMute'], { icon: 'mute' }),
  ] },
  { title: 'F1–F12', tint: KEY_TINT, tiles: Array.from({ length: 12 }, (_, i) => k(`f${i + 1}`, `F${i + 1}`, [`F${i + 1}`], { text: `F${i + 1}` })) },
]

for (const g of CATALOG) for (const x of g.tiles) x.tint = g.tint
const byId = new Map(CATALOG.flatMap(g => g.tiles).map(x => [x.id, x]))

export const DEFAULT_TILES: Record<ControlMode, string[]> = {
  mouse: ['esc', 'alttab', 'win', 'desktop', 'copy', 'paste', 'dictate', 'undo', 'drag'],
  touch: ['esc', 'right', 'win', 'windows', 'copy', 'paste', 'dictate', 'undo', 'zoom'],
}

const NAMES: Record<string, string> = {
  ControlLeft: 'Ctrl', AltLeft: 'Alt', ShiftLeft: 'Shift', MetaLeft: 'Win', Escape: 'Esc', Delete: 'Del', PageUp: 'PgUp', PageDown: 'PgDn',
  ArrowUp: '↑', ArrowDown: '↓', ArrowLeft: '←', ArrowRight: '→', Minus: '-', Equal: '=', Comma: ',', Period: '.', Slash: '/',
}
export const keyName = (code: string) => NAMES[code] ?? code.replace(/^(Key|Digit)/, '')

export const comboId = (codes: string[], name = '') => `combo:${codes.join('+')}:${name.trim().slice(0, 24)}`

/** The tile of an id, or null for one that no longer exists or was never valid. */
export function tileOf(id: string): Tile | null {
  const known = byId.get(id)
  if (known) return known
  const m = /^combo:([A-Za-z0-9+]+):(.*)$/.exec(id)
  if (!m) return null
  const keys = m[1].split('+')
  if (keys.length > 5 || !keys.every(c => Object.hasOwn(SCANCODES, c))) return null
  const names = keys.map(keyName)
  return { id, keys, label: m[2] || names.join('+'), text: names[names.length - 1], tint: KEY_TINT }
}

const storeKey = (mode: ControlMode) => `rd.keys.${mode}`

export function loadTiles(mode: ControlMode): string[] {
  try {
    const raw = JSON.parse(localStorage.getItem(storeKey(mode)) ?? 'null')
    if (Array.isArray(raw)) return [...new Set(raw)].filter((x): x is string => typeof x === 'string' && !!tileOf(x))
  } catch { /* unreadable: the defaults */ }
  return [...DEFAULT_TILES[mode]]
}

export function saveTiles(mode: ControlMode, ids: string[]) {
  try { localStorage.setItem(storeKey(mode), JSON.stringify(ids)) } catch { /* private browsing: kept for this visit */ }
}
