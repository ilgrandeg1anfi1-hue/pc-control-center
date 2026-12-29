// Lightweight in-memory stale-while-revalidate cache for instant tab switching.
/** asked: the place of its read among all the others, in the order they were asked for. */
type Entry<T> = { data: T; at: number; asked: number }

const store = new Map<string, Entry<any>>()
const inflight = new Map<string, Promise<any>>()
let turn = 0
export const ask = () => ++turn

export function peekCache<T>(key: string): T | undefined {
  return store.get(key)?.data as T | undefined
}

/** Gives back what to show. Not always `data`: what was asked for later, or pushed by the PC meanwhile, is newer, and a slow answer does not take it back. */
export function setCache<T>(key: string, data: T, asked = ask()): T {
  const had = store.get(key)
  if (had && had.asked > asked) return had.data
  store.delete(key) // the newest at the end
  store.set(key, { data, at: Date.now(), asked })
  if (store.size > 80) store.delete(store.keys().next().value!)
  return data
}

export function invalidateCache(prefix?: string) {
  for (const all of [store, inflight]) for (const k of all.keys()) if (!prefix || k.startsWith(prefix)) all.delete(k) // a read under way may be from before the change
}

/** fetcher: `get`, which keeps the answer. */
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
    const mine: Promise<T> = fetcher().finally(() => { if (inflight.get(key) === mine) inflight.delete(key) })
    inflight.set(key, (pending = mine))
  }
  const fresh = await pending
  onData(fresh)
  return fresh
}
