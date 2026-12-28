// Notifications with the app closed (Core/Push.cs): the browser gives an address on its maker's servers, where the PC sends them encrypted for this device.
import { get, post } from './api'
import { attempt, toast } from './confirm.svelte'
import { bytes, text } from './passkey.svelte'
import { navigate } from './state.svelte'
import { lang, t } from './i18n'

/** An iPad says it is a Mac. */
export const ios = /iPhone|iPad/.test(navigator.userAgent) || navigator.maxTouchPoints > 1 && /Mac/.test(navigator.userAgent)

/** `can`: this browser has them and the PC accepts this device. `install`: an iPhone has them only in an app on the Home Screen. */
export const push = $state({ can: false, on: false, install: false, remembered: false })
let key = ''
let worker: ServiceWorkerRegistration

const tell = (s: PushSubscription) => { const { endpoint, keys } = s.toJSON(); return post('/api/push', { endpoint, key: keys!.p256dh, auth: keys!.auth, lang }) }

/** At each start of the app: the PC forgets this device when it signs out, the browser may change the address, and the user the language. */
export async function loadPush() {
  const pc = await get('/api/push')
  if (!pc.key) return // the PC itself
  if (!('PushManager' in window)) { push.install = ios; return }
  key = pc.key
  push.remembered = pc.remembered
  worker = await navigator.serviceWorker.ready
  let s = await worker.pushManager.getSubscription()
  if (s && text(s.options.applicationServerKey!) !== key) { await s.unsubscribe(); s = null } // of a PC set up from scratch since then
  push.can = true
  push.on = !!s && pc.remembered && await tell(s).then(() => true, () => false)
}

/** From a tap: browsers ask for the permission only then. */
export const turnOn = () => attempt(async () => {
  if (await Notification.requestPermission() !== 'granted') return toast(t('This device does not allow notifications from here: turn them on in its settings'), 'warn')
  await tell(await worker.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: bytes(key) }).catch(() => { throw new Error(t('This browser did not turn on the notifications')) }))
  push.on = true
})
export const turnOff = () => attempt(async () => {
  await post('/api/push/off')
  push.on = false
  await (await worker.pushManager.getSubscription())?.unsubscribe()
})

// a notification was tapped with the app open (sw.js)
navigator.serviceWorker?.addEventListener('message', e => {
  if (!e.data?.open) return
  dispatchEvent(new PopStateEvent('popstate', { state: history.state })) // what is open over the page (a menu, a question) closes as it does going back
  navigate(e.data.open)
})

/** "Tell me when it closes" (Monitoring/Watch.cs): the programs followed, by process number. */
export const watched = $state({ pids: [] as number[] })
export const loadWatched = () => get('/api/processes/watched').then(p => { watched.pids = p }, () => {})
