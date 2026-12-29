// A call with the PC: this page and the one on the PC talk over WebRTC by themselves (microphone, camera, speaker, echo cancellation),
// the service only passes on the ring and the two SDPs (src/Pcc/Devices/Calls.cs). It lives outside the pages: it goes on while the app is used.
import { ApiError, fresh, get, post } from './api'
import { microphone } from './audio'
import { on } from './state.svelte'
import { t } from './i18n'

/** This page runs on the PC itself: the service tells the two sides apart by the same loopback address. */
export const onPc = /^(127\.0\.0\.1|localhost|\[::1\])$/.test(location.hostname)

export const call = $state({
  state: 'off' as 'off' | 'calling' | 'ringing' | 'connecting' | 'live',
  local: null as MediaStream | null,
  remote: null as MediaStream | null,
  muted: false,
  camOff: false,
  since: 0,
  error: '', // why the last call did not start or ended
})

const RING_MS = 60_000 // as in Calls.cs
let id = '', offer = ''
let pc: RTCPeerConnection | null = null
let timer = 0, beat = 0, gen = 0
let lock: WakeLockSentinel | null = null
const sound = new Audio()

/** Microphone and camera, or whichever of the two there is: a PC without a webcam still talks. */
async function open(): Promise<MediaStream | null> {
  if (!navigator.mediaDevices) throw new Error(t('The microphone only works with the PC’s https address'))
  microphone('call', true)
  const audio = { echoCancellation: true, noiseSuppression: true, autoGainControl: true }
  const video = { facingMode: 'user', width: { ideal: 1280 }, height: { ideal: 720 }, frameRate: { ideal: 30, max: 30 } }
  for (const what of [{ audio, video }, { audio }, { video }])
    try { return await navigator.mediaDevices.getUserMedia(what) } catch { /* missing, in use or refused: the next choice */ }
  return null
}

function link(stream: MediaStream | null) {
  const p = pc = new RTCPeerConnection({ iceServers: [] }) // same network or tailnet: no server in between
  for (const kind of ['audio', 'video'] as const) {
    const track = stream?.getTracks().find(x => x.kind === kind)
    if (track) p.addTrack(track, stream!)
    else if (!offer) p.addTransceiver(kind, { direction: 'recvonly' }) // the caller offers both, so what the other side has is received
  }
  p.ontrack = e => {
    call.remote = new MediaStream([...(call.remote?.getTracks() ?? []), e.track])
    sound.srcObject = call.remote
    sound.play().catch(() => {})
  }
  p.onconnectionstatechange = () => {
    if (pc !== p) return
    clearTimeout(timer)
    if (p.connectionState === 'connected') { if (call.state !== 'live') { call.state = 'live'; call.since = Date.now() } }
    else if (p.connectionState === 'failed') hangUp(t('The two devices cannot reach each other: check that Tailscale is running on both'))
    else if (p.connectionState === 'disconnected') timer = window.setTimeout(() => hangUp(t('Connection lost')), 10_000)
  }
  return p
}

/** The local description with its addresses in it: one message instead of a stream of candidates. */
async function described(p: RTCPeerConnection) {
  await p.setLocalDescription()
  if (p.iceGatheringState !== 'complete')
    await new Promise<void>(done => {
      setTimeout(done, 2000)
      p.addEventListener('icegatheringstatechange', () => p.iceGatheringState === 'complete' && done())
    })
  return p.localDescription!.sdp
}

function begin(state: 'calling' | 'connecting') {
  Object.assign(call, { state, error: '', muted: false, camOff: false })
  sound.play().catch(() => {}) // within the tap: iOS lets it play later only if it was asked now
  navigator.wakeLock?.request('screen').then(l => { if (call.state === 'off') l.release(); else lock = l }).catch(() => {})
  return ++gen
}

async function media(mine: number) {
  const stream = await open()
  if (mine !== gen) { stream?.getTracks().forEach(x => x.stop()); return false } // hung up while the browser asked
  if (!stream && !offer) throw new Error(t('No microphone or camera: allow them for this site in the browser'))
  call.local = stream
  return true
}

/** Must be called from a tap: the browser asks for microphone and camera. */
export async function dial() {
  if (call.state !== 'off') return
  offer = ''
  const mine = begin('calling')
  try {
    if (!(await media(mine))) return
    const sdp = await described(link(call.local))
    if (mine !== gen) return
    id = crypto.randomUUID()
    await post('/api/call/ring', { id, sdp })
    if (mine === gen && (call.state as string) === 'calling') timer = window.setTimeout(() => hangUp(t('No answer')), RING_MS)
  } catch (e: any) { if (mine === gen) hangUp(e?.message ?? String(e)) }
}

/** Must be called from a tap. */
export async function answer() {
  if (call.state !== 'ringing') return
  clearTimeout(timer)
  const mine = begin('connecting')
  try {
    if (!(await media(mine))) return
    const p = link(call.local)
    await p.setRemoteDescription({ type: 'offer', sdp: offer })
    const sdp = await described(p)
    if (mine !== gen) return
    await post('/api/call/answer', { id, sdp })
    if (mine === gen) report()
  } catch (e: any) {
    if (mine !== gen) return
    // answered elsewhere meanwhile: that call goes on, only this page leaves it
    e instanceof ApiError && e.status === 404 ? close(e.message) : hangUp(e?.message ?? String(e))
  }
}

/** The service ends a call when one side stops reporting: a phone signed out must not keep the PC's microphone open. */
function report() {
  clearInterval(beat)
  beat = window.setInterval(() => post('/api/call/alive', { id }).catch(e => { if (e instanceof ApiError && [401, 404].includes(e.status)) close(t('The call has ended')) }), 15_000)
}

export function hangUp(error = '') {
  if (id) post('/api/call/end', { id }).catch(() => {})
  close(error)
}

function close(error = '') {
  gen++
  clearTimeout(timer); clearInterval(beat)
  pc?.close(); pc = null
  call.local?.getTracks().forEach(x => x.stop())
  microphone('call', false)
  sound.srcObject = null
  lock?.release().catch(() => {}); lock = null
  id = offer = ''
  Object.assign(call, { state: 'off', local: null, remote: null, error })
}

export function mute() { call.muted = !call.muted; call.local?.getAudioTracks().forEach(x => (x.enabled = !call.muted)) }
export function camera() { call.camOff = !call.camOff; call.local?.getVideoTracks().forEach(x => (x.enabled = !call.camOff)) }

function ring(r: { id: string; pc: boolean; sdp: string } | null) {
  if (!r || r.pc === onPc || (call.state !== 'off' && call.state !== 'ringing')) return
  clearTimeout(timer)
  id = r.id; offer = r.sdp
  Object.assign(call, { state: 'ringing', error: '' })
  navigator.vibrate?.([400, 200, 400, 200, 400])
  timer = window.setTimeout(() => close(), RING_MS)
}

/** Listens for calls while the app is open. The first look finds the call that opened this window. */
export function listen() {
  const answered = (sdp: string) => {
    clearTimeout(timer)
    call.state = 'connecting'
    report()
    pc?.setRemoteDescription({ type: 'answer', sdp }).catch(e => hangUp(String(e?.message ?? e)))
  }
  // also after a reconnection: what was said while this page was hidden or off the network is not repeated
  const look = () => {
    const was = id
    return fresh('call', () => get('/api/call')).then(r => {
      if (call.state === 'calling' && r.answer?.id === id) answered(r.answer.sdp)
      else if (call.state === 'ringing' && id === was && !r.call) close()
      else ring(r.call)
    }).catch(() => {})
  }
  look()
  const offs = [on('reconnect', look), on('call', (m: { t: string; id: string; pc: boolean; sdp: string }) => {
    if (m.t === 'ring') ring(m)
    else if (m.id !== id) return
    else if (m.t === 'end') close(call.state === 'ringing' ? '' : t('The call has ended'))
    else if (call.state === 'ringing') close() // answered on another device
    else if (call.state === 'calling') answered(m.sdp)
  })]
  const bye = () => { if (call.state !== 'off' && call.state !== 'ringing') fetch('/api/call/end', { method: 'POST', keepalive: true, headers: { 'X-PCC': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ id }) }).catch(() => {}) }
  addEventListener('pagehide', bye)
  return () => { offs.forEach(f => f()); removeEventListener('pagehide', bye) }
}
