// What another app of this phone shared with this one: put aside by the service worker (public/sw.js), taken once by the page.
export async function takeShared(): Promise<{ text: string; files: File[] } | null> {
  if (!('caches' in window) || !(await caches.has('pcc-shared'))) return null
  const box = await caches.open('pcc-shared')
  const text = await (await box.match('/share/text'))?.text() ?? ''
  const files: File[] = []
  for (let i = 0, r; (r = await box.match(`/share/${i}`)); i++) files.push(new File([await r.blob()], decodeURIComponent(r.headers.get('X-Name') ?? 'file'), { type: r.headers.get('Content-Type') ?? '' }))
  await caches.delete('pcc-shared')
  return { text, files }
}
