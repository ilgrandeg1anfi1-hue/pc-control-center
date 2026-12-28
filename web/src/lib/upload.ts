import { q } from './api'
import { t, told } from './i18n'

/** One file to a folder of the PC, with its progress (fetch has none); the body is streamed raw. status 0: the connection was lost, or it was stopped. */
export function sendFile(file: File, dir: string, { name = file.name, overwrite = false, onprogress, signal }: {
  name?: string
  overwrite?: boolean
  onprogress?: (loaded: number) => void
  signal?: AbortSignal
} = {}): Promise<{ status: number; path?: string; error?: string }> {
  return new Promise(resolve => {
    const x = new XMLHttpRequest()
    x.open('POST', '/api/u/files/upload' + q({ dir, name, overwrite: overwrite || undefined }))
    x.setRequestHeader('X-PCC', '1')
    x.upload.onprogress = e => onprogress?.(e.loaded)
    x.onload = () => {
      let body: { path?: string; error?: string } = {}
      try { body = JSON.parse(x.responseText) } catch { /* not from PCC: the status says it */ }
      resolve(x.status === 200 ? { status: 200, path: body.path } : { status: x.status, error: body.error ? told(body.error) : t('Error {status}', { status: x.status }) })
    }
    x.onerror = () => resolve({ status: 0, error: t('Connection lost') })
    x.onabort = () => resolve({ status: 0 })
    signal?.addEventListener('abort', () => x.abort())
    x.send(file)
  })
}
