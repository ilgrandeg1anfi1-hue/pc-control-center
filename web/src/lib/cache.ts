// Lightweight in-memory stale-while-revalidate cache for instant tab switching.
type Entry<T> = { data: T; at: number }

const store = new Map<string, Entry<any>>()
const inflight = new Map<string, Promise<any>>()

export function peekCache<T>(key: string): T | undefined {
  return store.get(key)?.data as T | undefined
}

export function setCache<T>(key: string, data: T): T {
  store.delete(key) // the newest at the end
  store.set(key, { data, at: Date.now() })
  if (store.size > 80) store.delete(store.keys().next().value!)
  return data
}

export function invalidateCache(prefix?: string) {
  if (!prefix) { store.clear(); return }
  for (const k of store.keys()) if (k.startsWith(prefix)) store.delete(k)
}

export async function swr<T>(
  key: string,
  fetcher: () => Promise<T>,
  onData: (data: T) => void,
  ttlMs = 30_000,
): Promise<T> {
  const hit = store.get(key)
  if (hit) {
    onData(hit.data as T)
    if (Date.now() - hit.at < ttlMs) return hit.data as T
  }
  let pending = inflight.get(key) as Promise<T> | undefined
  if (!pending) {
    pending = fetcher()
      .then(data => {
        setCache(key, data)
        return data
      })
      .finally(() => inflight.delete(key))
    inflight.set(key, pending)
  }
  const fresh = await pending
  onData(fresh)
  return fresh
}
