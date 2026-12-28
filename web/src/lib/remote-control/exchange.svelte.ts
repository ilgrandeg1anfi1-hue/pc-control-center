// What passes between this device and the PC from the remote desktop: files, the picture of its screen, links.
import { get, post, q } from '../api'
import { askInput, attempt } from '../confirm.svelte'
import { t } from '../i18n'
import { sendFile } from '../upload'

/** The file on its way to the PC. waiting: chosen, or about to be, and not here yet. */
export const sending = $state<{ name: string; part: number; stop: (() => void) | null; waiting: boolean }>({ name: '', part: 0, stop: null, waiting: false })

/** Opens this device's own picker. An iPhone takes its time to get a video ready after it was chosen, and says nothing meanwhile: the page does. */
export function pick(input: HTMLInputElement) {
  sending.waiting = matchMedia('(pointer: coarse)').matches
  for (const e of ['change', 'cancel']) input.addEventListener(e, () => (sending.waiting = false), { once: true })
  input.click()
}

/** The name, or "name (2)", "name (3)"… when the folder already has it: every photo of an iPhone is called image.jpg. */
export function freeName(name: string, taken: Set<string>): string {
  const dot = name.lastIndexOf('.'), stem = dot > 0 ? name.slice(0, dot) : name, ext = dot > 0 ? name.slice(dot) : ''
  let free = name
  for (let n = 2; taken.has(free.toLowerCase()); n++) free = `${stem} (${n})${ext}`
  return free
}

/** To the Download folder of the PC: the paths there, none when it was stopped. */
export async function filesToPc(files: File[], into?: string): Promise<string[]> {
  if (sending.stop) throw new Error(t('Wait until {name} has been sent', { name: sending.name }))
  const abort = new AbortController(), paths: string[] = []
  Object.assign(sending, { name: files[0].name, part: 0, stop: () => abort.abort() }) // in sight at once: the PC has a few things to answer first
  try {
    await post('/api/auth/control') // asks for the password when it is needed: an upload refused for it could not
    const roots = await get<{ places: { name: string; path: string }[]; uploadMaxMb: number }>('/api/u/files/roots')
    const dir = into ?? roots.places.find(p => p.name === 'Download')?.path
    if (!dir) throw new Error(t('Folder not found'))
    const large = files.find(f => f.size > roots.uploadMaxMb * 1048576)
    if (large) throw new Error(t('{name}: too large (maximum {max} MB)', { name: large.name, max: roots.uploadMaxMb }))
    const { entries } = await get<{ entries: { name: string }[] }>('/api/u/files/list' + q({ path: dir }))
    const taken = new Set(entries.map(e => e.name.toLowerCase()))
    for (const file of files) {
      if (abort.signal.aborted) return []
      const name = freeName(file.name, taken)
      taken.add(name.toLowerCase())
      sending.name = name
      sending.part = 0
      const r = await sendFile(file, dir, { name, signal: abort.signal, onprogress: n => { sending.part = n / Math.max(1, file.size) } })
      if (abort.signal.aborted) return []
      if (!r.path) throw new Error(r.error)
      paths.push(r.path)
    }
  } finally { sending.stop = null }
  return paths
}

export type PcFile = { path: string; name: string; size: number }
type Copied = { version: number; files: PcFile[]; folders: number; explorer: boolean }

/** The files selected on the PC, or the ones copied last. copy: presses Ctrl+C there, only when the window in front shows files: in a terminal it would stop the program. */
export async function filesOfPc(copy: () => void): Promise<Copied> {
  const read = () => get<Copied>('/api/u/files/clipboard')
  let now = await read()
  if (!now.explorer) return now
  const before = now.version
  copy()
  for (let i = 0; i < 8 && now.version === before; i++) {
    await new Promise(r => setTimeout(r, 150))
    now = await read()
  }
  return now
}

export const downloadUrl = (path: string) => '/api/u/files/raw' + q({ path, download: true })

/** The PC's screen as it is now, to the share sheet of a phone or to the downloads. */
export function savePicture(canvas: HTMLCanvasElement) {
  // not toBlob: the share sheet opens only during the tap, not when an encoder is done
  const bytes = Uint8Array.from(atob(canvas.toDataURL('image/png').split(',')[1]), c => c.charCodeAt(0))
  const file = new File([bytes], `PC ${new Date().toLocaleString('sv').replaceAll(':', '.')}.png`, { type: 'image/png' })
  const save = () => {
    const a = document.createElement('a')
    a.href = URL.createObjectURL(file)
    a.download = file.name
    a.click()
    setTimeout(() => URL.revokeObjectURL(a.href), 60000)
  }
  if (!matchMedia('(pointer: coarse)').matches || !navigator.canShare?.({ files: [file] })) return save()
  navigator.share({ files: [file] }).catch(e => { if (e?.name !== 'AbortError') save() })
}

/** A web address, the one copied on this device if there is one, opened in the PC's browser. */
export async function openLink() {
  let copied = ''
  try { copied = (await navigator.clipboard.readText()).trim() } catch { /* not allowed: it is typed */ }
  const typed = (await askInput(t('Open a link on the PC'), t('Web address'), /^https?:\/\/\S+$/i.test(copied) ? copied : '', 'https://', t('Open')))?.trim()
  if (!typed) return
  await attempt(() => post('/api/u/apps/open-url', { url: /^[a-z][a-z\d+.-]*:\/\//i.test(typed) ? typed : 'https://' + typed }), t('Opened on the PC'))
}
