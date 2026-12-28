// Where every page sits: which addresses are a page of their own, how deep each one is, and what "back" means there.
const ROOTS = ['/', '/apps', '/files', '/more']

export const sectionOf = (path: string) => '/' + (path.split('/')[1] ?? '')
/** The page an address belongs to: a folder and a group of settings are pages, the tabs of Monitor and the modes of the desktop are not. */
export const pageOf = (path: string) => (/^\/(files|settings)\/./.test(path) ? path : sectionOf(path))

/** The folder an address of Files opens, "" for the list of drives. */
export function folderOf(path: string) {
  if (!path.startsWith('/files/')) return ''
  try { return decodeURIComponent(path.slice(7)) } catch { return '' }
}
export const filesAt = (folder: string) => (folder ? '/files/' + encodeURIComponent(folder) : '/files')

/** The page above, null at the root of a tab. */
export function above(path: string): string | null {
  const s = sectionOf(path)
  if (s === '/files' && pageOf(path) !== s) {
    const parts = folderOf(path).split('\\').filter(Boolean)
    return filesAt(parts.length > 1 ? parts.slice(0, -1).join('\\') + (parts.length === 2 ? '\\' : '') : '')
  }
  if (s === '/settings' && pageOf(path) !== s) return s
  if (path === '/desktop/webcam' || path === '/desktop/extra') return '/devices'
  if (ROOTS.includes(s)) return null
  return ['/desktop', '/now', '/monitor'].includes(s) ? '/' : '/more'
}
export function depth(path: string): number { const up = above(path); return up === null ? 0 : 1 + depth(up) }
/** Back goes where the page was opened from, when that is higher up; else to the page above. */
export const backFrom = (path: string, from?: string | null) => (from && pageOf(from) !== pageOf(path) && depth(from) < depth(path) ? from : above(path))
