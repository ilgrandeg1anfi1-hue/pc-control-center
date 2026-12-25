// This phone as the PC's microphone, speaker and webcam: one socket (/ws/u/phone) for all, open only while one of them is on.
// The camera's pictures go over WebRTC (camera.ts); the socket carries its signalling.
// It lives outside the pages, so it goes on while the app is used. Each device's state is what the PC reports, not what was asked.
import { microphone, opusSupported, PcSound } from './audio'
import { CameraLink, openCamera, type Facing } from './camera'
import { auth, stored } from './state.svelte'
import { t } from './i18n'

export type DeviceState = 'off' | 'connecting' | 'connected' | 'active' | 'error'
export const micQualities = {
  // they differ only in how much is sent (mic-capture.js), never in how the voice is recorded: that is phone.mic.clean
  low: { label: t('Voice'), about: t('clear voice, less data (0.1 Mbit/s)'), rate: 24000, adpcm: true },
  medium: { label: t('Normal'), about: t('full sound (0.2 Mbit/s)'), rate: 48000, adpcm: true },
  high: { label: t('High'), about: t('uncompressed sound (0.8 Mbit/s)'), rate: 48000, adpcm: false },
} as const
export type MicQuality = keyof typeof micQualities

export const phone = $state({
  mic: { state: 'off' as DeviceState, error: '', level: 0, ms: 0, input: '', muted: false, quality: stored<MicQuality>('phone.mic', 'medium'), clean: stored('phone.clean', false) },
  speaker: { state: 'off' as DeviceState, error: '', ms: 0, muted: false, volume: stored('phone.volume', 100) },
  // fps, kbps and size are what the PC receives; inUse = a program on the PC has the webcam open
  cam: { state: 'off' as DeviceState, error: '', facing: stored<Facing>('phone.cam', 'user'), stream: null as MediaStream | null, fps: 0, kbps: 0, size: '', inUse: false },
})

/** A phone or a tablet: its camera is the one to use. On the PC itself the phone is asked instead. */
export const handheld = matchMedia('(pointer: coarse)').matches

let ws: WebSocket | null = null
let retry = 0, retryTimer = 0, beat = 0, lastRx = 0, connectingSince = 0
let mic: { stream: MediaStream; ctx: AudioContext; rate: number; adpcm: boolean } | null = null
let cam: { stream: MediaStream; link: CameraLink | null; tries: number } | null = null
let camTimer = 0
let sound: PcSound | null = null
let lock: WakeLockSentinel | null = null

const wanted = () => mic !== null || sound !== null || cam !== null
const send = (o: unknown) => { if (ws?.readyState === WebSocket.OPEN) ws.send(JSON.stringify(o)) }
const askMic = () => send({ t: 'mic', on: true, rate: mic!.rate, adpcm: mic!.adpcm })
const askSpeaker = async () => { const opus = await opusSupported; if (sound) send({ t: 'speaker', on: true, opus }) }

let micGen = 0
let speakerGen = 0
let camGen = 0

/** Must be called from a tap: the browser asks for the microphone. */
export async function micOn() {
  const m = phone.mic, q = micQualities[m.quality]
  if (mic || m.state === 'connecting') return
  const gen = ++micGen
  m.state = 'connecting'; m.error = ''
  let stream: MediaStream | null = null, ctx: AudioContext | null = null
  try {
    if (!navigator.mediaDevices) throw new Error(t('The microphone only works with the PC’s https address'))
    microphone('phone', true)
    // a phone does all three with its "call" processing, which makes the voice sound like a phone call: only if asked for
    stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: m.clean, noiseSuppression: m.clean, autoGainControl: m.clean, channelCount: 1 } })
    if (micGen !== gen) { stream.getTracks().forEach(tr => tr.stop()); return }
    ctx = new AudioContext({ sampleRate: 48000, latencyHint: 'interactive' })
    await ctx.audioWorklet.addModule('/mic-capture.js')
    if (micGen !== gen) { stream.getTracks().forEach(tr => tr.stop()); ctx.close().catch(() => {}); return }
    const half = q.rate * 2 === ctx.sampleRate, rate = half ? q.rate : ctx.sampleRate
    const node = new AudioWorkletNode(ctx, 'mic-capture', { processorOptions: { half, adpcm: q.adpcm } }), mute = ctx.createGain()
    mute.gain.value = 0 // it must lead somewhere to run, but never to this phone's own speaker
    ctx.createMediaStreamSource(stream).connect(node).connect(mute).connect(ctx.destination)
    const most = rate * (q.adpcm ? 0.5 : 2) / 3 // bytes in a third of a second: the most that may wait to leave
    node.port.onmessage = e => {
      m.level = m.muted ? 0 : Math.max(e.data.peak, m.level * 0.8)
      // a slow network loses sound instead of piling up delay
      if (!m.muted && m.state !== 'error' && mic && ws?.readyState === WebSocket.OPEN && ws.bufferedAmount < most) ws.send(e.data.data)
    }
    // the system took the microphone away (a call, another app, the permission)
    stream.getAudioTracks()[0].onended = () => { if (micGen === gen) fail('mic', t('The phone stopped the microphone')) }
    await ctx.resume()
    if (micGen !== gen) { stream.getTracks().forEach(tr => tr.stop()); ctx.close().catch(() => {}); return }
    mic = { stream, ctx, rate, adpcm: q.adpcm }
    start(askMic)
  } catch (e: any) {
    stream?.getTracks().forEach(t => t.stop())
    ctx?.close().catch(() => {})
    if (micGen !== gen) return
    microphone('phone', false)
    m.state = 'error'
    m.error = refused(e, 'mic')
  }
}

/** A device the browser refused, in words: one key per device, as the Italian needs its own article and gender. */
const refused = (e: any, dev: 'mic' | 'cam') => {
  const isMic = dev === 'mic'
  if (e?.name === 'NotAllowedError') return isMic ? t('Microphone permission denied: allow it in the browser settings') : t('Camera permission denied: allow it in the browser settings')
  if (e?.name === 'NotFoundError') return isMic ? t('No microphone on this device') : t('No camera on this device')
  if (e?.name === 'NotReadableError') return isMic ? t('Another app is using the microphone') : t('Another app is using the camera')
  return e?.message ?? String(e)
}

export function micOff() {
  micGen++
  mic?.stream.getTracks().forEach(t => t.stop())
  mic?.ctx.close().catch(() => {})
  mic = null
  microphone('phone', false)
  Object.assign(phone.mic, { state: 'off', error: '', level: 0 })
  send({ t: 'mic', on: false })
  rest()
}

export async function micQuality(q: MicQuality) {
  phone.mic.quality = q
  localStorage.setItem('phone.mic', JSON.stringify(q))
  await restartMic()
}

export async function micClean(on: boolean) {
  phone.mic.clean = on
  localStorage.setItem('phone.clean', JSON.stringify(on))
  await restartMic()
}

async function restartMic() { if (mic) { micOff(); await micOn() } }

/** Must be called from a tap (iOS). */
export async function speakerOn() {
  const s = phone.speaker
  if (sound || s.state === 'connecting') return
  const gen = ++speakerGen
  s.state = 'connecting'; s.error = ''
  try {
    const started = await PcSound.start()
    if (speakerGen !== gen) { started.close(); return }
    sound = started
    speakerVolume()
  } catch (e: any) {
    if (speakerGen !== gen) return
    s.state = 'error'; s.error = e?.message ?? String(e); return
  }
  start(askSpeaker)
}

export function speakerOff() {
  speakerGen++
  sound?.close()
  sound = null
  Object.assign(phone.speaker, { state: 'off', error: '' })
  send({ t: 'speaker', on: false })
  rest()
}

export function speakerVolume() {
  localStorage.setItem('phone.volume', JSON.stringify(phone.speaker.volume))
  sound?.volume(phone.speaker.muted ? 0 : phone.speaker.volume / 100)
}

/** Must be called from a tap: the browser asks for the camera. */
export async function camOn() {
  const c = phone.cam
  if (cam || c.state === 'connecting') return
  const gen = ++camGen
  c.state = 'connecting'; c.error = ''
  try {
    if (!navigator.mediaDevices) throw new Error(t('The camera only works with the PC’s https address'))
    if (typeof RTCPeerConnection === 'undefined') throw new Error(t('This browser does not support WebRTC'))
    const stream = await openCamera(c.facing)
    if (camGen !== gen) { stream.getTracks().forEach(t => t.stop()); return } // switched off or restarted while the browser asked
    cam = { stream, link: null, tries: 0 }
    show(stream)
    start(askCam)
  } catch (e: any) {
    if (camGen !== gen) return
    cam = null
    Object.assign(c, { state: 'error', stream: null, error: refused(e, 'cam') })
  }
}

export function camOff() {
  camGen++
  clearTimeout(camTimer)
  cam?.link?.close()
  cam && stopCam(cam.stream)
  cam = null
  Object.assign(phone.cam, { state: 'off', error: '', stream: null, fps: 0, kbps: 0, size: '', inUse: false })
  send({ t: 'cam', on: false })
  rest()
}

/** Front ⇄ back, without leaving the PC's programs: the connection stays, only the pictures change. */
let turning = false
export async function camTurn(facing: Facing) {
  const c = phone.cam
  if (turning || facing === c.facing) return
  const before = c.facing
  c.facing = facing
  localStorage.setItem('phone.cam', JSON.stringify(facing))
  const on = cam
  if (!on) return
  turning = true
  stopCam(on.stream) // a phone opens one camera at a time
  try {
    const stream = await openCamera(facing).catch(() => openCamera(c.facing = before))
    if (cam !== on) { stopCam(stream); return } // switched off meanwhile
    on.stream = stream
    show(stream)
    await on.link?.replace(stream.getVideoTracks()[0])
  } catch (e: any) {
    if (cam === on) fail('cam', refused(e, 'cam'))
  } finally { turning = false }
}

function show(stream: MediaStream) {
  phone.cam.stream = stream
  // the system took the camera away (a call, another app, the permission)
  stream.getVideoTracks()[0].onended = () => fail('cam', t('The phone stopped the camera'))
}

function stopCam(stream: MediaStream) { stream.getTracks().forEach(t => { t.onended = null; t.stop() }) }

/** A new WebRTC link: at the start, and whenever the one before or the socket is lost. */
function askCam() {
  clearTimeout(camTimer)
  const c = cam
  if (!c) return
  c.link?.close()
  phone.cam.state = 'connecting'
  try {
    c.link = new CameraLink(c.stream.getVideoTracks()[0], sdp => send({ t: 'cam', on: true, sdp }), connected => {
      if (cam !== c) return
      if (connected) { c.tries = 0; phone.cam.state = 'connected'; return }
      c.link = null
      phone.cam.state = 'connecting'
      if (++c.tries > 5) fail('cam', t('The video does not reach the PC: check that Tailscale is running on the phone'))
      else camTimer = window.setTimeout(() => { if (ws?.readyState === WebSocket.OPEN) askCam() }, 2500) // the PC refuses offers less than 2 s apart; otherwise the socket asks when it is back
    })
  } catch (e: any) { fail('cam', e?.message ?? String(e)) }
}

function fail(which: 'mic' | 'speaker' | 'cam', message: string) {
  which === 'mic' ? micOff() : which === 'cam' ? camOff() : speakerOff()
  Object.assign(phone[which], { state: 'error', error: message })
}

function start(ask: () => void) {
  navigator.wakeLock?.request('screen').then(l => { lock?.release().catch(() => {}); lock = l; if (!wanted()) rest() }, () => {}) // a phone that sleeps stops its microphone
  if (ws?.readyState === WebSocket.OPEN) ask()
  else if (!ws) connect()
}

/** Nothing on any more: no socket, no timers. */
function rest() {
  if (wanted()) return
  clearInterval(beat); clearTimeout(retryTimer)
  lock?.release().catch(() => {}); lock = null
  const s = ws
  ws = null
  s?.close()
}

function connect() {
  clearTimeout(retryTimer)
  const s = ws = new WebSocket(`${location.origin.replace('http', 'ws')}/ws/u/phone`)
  s.binaryType = 'arraybuffer'
  connectingSince = Date.now()
  clearInterval(beat)
  beat = window.setInterval(() => {
    if (ws !== s) return
    if (s.readyState === WebSocket.CONNECTING) {
      if (connectingSince && Date.now() - connectingSince > 6000) { try { s.close() } catch {}; lost(s) }
      return
    }
    if (s.readyState !== WebSocket.OPEN) return
    if (Date.now() - lastRx > 6000) { try { s.close() } catch {}; lost(s); return } // the PC reports every second
    send({ t: 'ping' })
  }, 2000)
  s.onopen = () => {
    if (ws !== s) return
    retry = 0; lastRx = Date.now(); connectingSince = 0
    if (mic) { phone.mic.state = 'connected'; askMic() }
    if (sound) { phone.speaker.state = 'connected'; askSpeaker() }
    if (cam) { cam.tries = 0; askCam() }
  }
  s.onmessage = e => {
    if (ws !== s) return
    lastRx = Date.now()
    if (typeof e.data !== 'string') { sound?.message(e.data); return }
    let m: any
    try { m = JSON.parse(e.data) } catch { return }
    if (m.t === 'state') {
      if (mic) {
        phone.mic.state = m.mic && m.mic.bytes > 0 ? 'active' : 'connected'
        if (m.mic) { phone.mic.input = m.mic.input; phone.mic.ms = m.mic.ms }
      }
      if (sound) {
        // the PC sends packets only while something plays: silent is still connected
        phone.speaker.state = m.speaker && m.speaker.packets > 0 ? 'active' : 'connected'
        phone.speaker.ms = sound.outputMs
      }
      if (cam && m.cam) {
        Object.assign(phone.cam, { fps: m.cam.frames, kbps: m.cam.kbps, size: m.cam.size, inUse: m.cam.inUse })
        phone.cam.state = !cam.link?.connected ? 'connecting' : m.cam.frames > 0 ? 'active' : 'connected'
      }
    } else if (m.t === 'cam-answer') cam?.link?.answer(m.sdp)
    else if (m.t === 'error') fail(m.on, m.message)
    else if (m.t === 'kicked') {
      const why = m.by === 'pause' ? t('PC Control Center is paused') : m.by === 'other' ? t('Opened on another device') : t('Closed by the PC')
      if (mic) fail('mic', why)
      if (sound) fail('speaker', why)
      if (cam) fail('cam', why)
    }
  }
  s.onclose = () => lost(s)
}

function lost(s: WebSocket) {
  if (ws !== s) return
  ws = null
  connectingSince = 0
  clearInterval(beat)
  if (!wanted()) return
  if (!auth.authenticated) { micOff(); speakerOff(); camOff(); return } // signed out
  if (mic) { phone.mic.state = 'connecting'; phone.mic.level = 0 }
  if (sound) phone.speaker.state = 'connecting'
  if (cam) phone.cam.state = 'connecting'
  const base = Math.min(10000, 500 * 2 ** retry++)
  retryTimer = window.setTimeout(connect, Math.round(base * (0.8 + Math.random() * 0.4)))
}

// back in the foreground or on a network: now, not at the end of the wait; the wake lock ends whenever the page is hidden
function wake(force = false) {
  if (document.hidden || !wanted()) return
  retry = 0
  sound?.resume().catch(() => {})
  mic?.ctx.resume().catch(() => {})
  if (ws && ((ws.readyState === WebSocket.CONNECTING && (force || (connectingSince && Date.now() - connectingSince > 3000)))
    || (ws.readyState === WebSocket.OPEN && force && Date.now() - lastRx > 4000))) {
    const stale = ws
    stale.onopen = stale.onmessage = stale.onclose = null
    ws = null
    connectingSince = 0
    clearInterval(beat)
    try { stale.close() } catch {}
  }
  start(() => {})
}
document.addEventListener('visibilitychange', () => wake(false))
addEventListener('online', () => wake(true))
addEventListener('pageshow', () => wake(true))
