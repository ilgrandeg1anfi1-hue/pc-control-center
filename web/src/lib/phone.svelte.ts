// This phone as the PC's microphone and speaker: one socket (/ws/u/phone) for both, open only while one of them is on.
// It lives outside the pages, so it goes on while the app is used. Each device's state is what the PC reports, not what was asked.
import { opusSupported, PcSound } from './audio'
import { auth, stored } from './state.svelte'

export type DeviceState = 'off' | 'connecting' | 'connected' | 'active' | 'error'
export const micQualities = {
  low: { label: 'Voce', rate: 16000, clean: true },
  medium: { label: 'Normale', rate: 24000, clean: true },
  high: { label: 'Alta', rate: 48000, clean: false }, // the sound as it is, e.g. music
} as const
export type MicQuality = keyof typeof micQualities

export const phone = $state({
  mic: { state: 'off' as DeviceState, error: '', level: 0, ms: 0, input: '', muted: false, quality: stored<MicQuality>('phone.mic', 'medium') },
  speaker: { state: 'off' as DeviceState, error: '', ms: 0, muted: false, volume: stored('phone.volume', 100) },
})

let ws: WebSocket | null = null
let retry = 0, retryTimer = 0, beat = 0, lastRx = 0
let mic: { stream: MediaStream; ctx: AudioContext } | null = null
let sound: PcSound | null = null
let lock: WakeLockSentinel | null = null

const wanted = () => mic !== null || sound !== null
const send = (o: unknown) => { if (ws?.readyState === WebSocket.OPEN) ws.send(JSON.stringify(o)) }
const askMic = () => send({ t: 'mic', on: true, rate: mic!.ctx.sampleRate })
const askSpeaker = async () => { const opus = await opusSupported; if (sound) send({ t: 'speaker', on: true, opus }) }

/** Must be called from a tap: the browser asks for the microphone. */
export async function micOn() {
  const m = phone.mic, q = micQualities[m.quality]
  if (mic || m.state === 'connecting') return
  m.state = 'connecting'; m.error = ''
  let stream: MediaStream | null = null, ctx: AudioContext | null = null
  try {
    if (!navigator.mediaDevices) throw new Error('Il microfono funziona solo con l’indirizzo https del PC')
    stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: q.clean, noiseSuppression: q.clean, autoGainControl: q.clean, channelCount: 1 } })
    ctx = new AudioContext({ sampleRate: q.rate, latencyHint: 'interactive' })
    await ctx.audioWorklet.addModule('/mic-capture.js')
    const node = new AudioWorkletNode(ctx, 'mic-capture'), mute = ctx.createGain()
    mute.gain.value = 0 // it must lead somewhere to run, but never to this phone's own speaker
    ctx.createMediaStreamSource(stream).connect(node).connect(mute).connect(ctx.destination)
    node.port.onmessage = e => {
      m.level = m.muted ? 0 : Math.max(e.data.peak, m.level * 0.8)
      // a slow network loses sound instead of piling up delay
      if (!m.muted && m.state !== 'error' && ws?.readyState === WebSocket.OPEN && ws.bufferedAmount < 32768) ws.send(e.data.pcm)
    }
    // the system took the microphone away (a call, another app, the permission)
    stream.getAudioTracks()[0].onended = () => fail('mic', 'Il telefono ha interrotto il microfono')
    await ctx.resume()
    mic = { stream, ctx }
    start(askMic)
  } catch (e: any) {
    stream?.getTracks().forEach(t => t.stop())
    ctx?.close().catch(() => {})
    m.state = 'error'
    m.error = e?.name === 'NotAllowedError' ? 'Permesso per il microfono negato: concedilo nelle impostazioni del browser' : e?.name === 'NotFoundError' ? 'Nessun microfono su questo dispositivo' : e?.message ?? String(e)
  }
}

export function micOff() {
  mic?.stream.getTracks().forEach(t => t.stop())
  mic?.ctx.close().catch(() => {})
  mic = null
  Object.assign(phone.mic, { state: 'off', error: '', level: 0 })
  send({ t: 'mic', on: false })
  rest()
}

export async function micQuality(q: MicQuality) {
  phone.mic.quality = q
  localStorage.setItem('phone.mic', JSON.stringify(q))
  if (mic) { micOff(); await micOn() }
}

/** Must be called from a tap (iOS). */
export async function speakerOn() {
  const s = phone.speaker
  if (sound || s.state === 'connecting') return
  s.state = 'connecting'; s.error = ''
  try { sound = await PcSound.start(); speakerVolume() } catch (e: any) { s.state = 'error'; s.error = e?.message ?? String(e); return }
  start(askSpeaker)
}

export function speakerOff() {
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

function fail(which: 'mic' | 'speaker', message: string) {
  which === 'mic' ? micOff() : speakerOff()
  Object.assign(phone[which], { state: 'error', error: message })
}

function start(ask: () => void) {
  navigator.wakeLock?.request('screen').then(l => { lock?.release(); lock = l; if (!wanted()) rest() }, () => {}) // a phone that sleeps stops its microphone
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
  s.onopen = () => {
    if (ws !== s) return
    retry = 0; lastRx = Date.now()
    clearInterval(beat)
    beat = window.setInterval(() => {
      if (Date.now() - lastRx > 6000) { s.close(); lost(s); return } // the PC reports every second
      send({ t: 'ping' })
    }, 2000)
    if (mic) { phone.mic.state = 'connected'; askMic() }
    if (sound) { phone.speaker.state = 'connected'; askSpeaker() }
  }
  s.onmessage = e => {
    if (ws !== s) return
    lastRx = Date.now()
    if (typeof e.data !== 'string') { sound?.message(e.data); return }
    const m = JSON.parse(e.data)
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
    } else if (m.t === 'error') fail(m.on, m.message)
    else if (m.t === 'kicked') {
      const why = m.by === 'pause' ? 'PC Control Center è in pausa' : m.by === 'other' ? 'Aperto da un altro dispositivo' : 'Chiuso dal PC'
      if (mic) fail('mic', why)
      if (sound) fail('speaker', why)
    }
  }
  s.onclose = () => lost(s)
}

function lost(s: WebSocket) {
  if (ws !== s) return
  ws = null
  clearInterval(beat)
  if (!wanted()) return
  if (!auth.authenticated) { micOff(); speakerOff(); return } // signed out
  if (mic) { phone.mic.state = 'connecting'; phone.mic.level = 0 }
  if (sound) phone.speaker.state = 'connecting'
  retryTimer = window.setTimeout(connect, Math.min(10000, 500 * 2 ** retry++))
}

// back in the foreground or on a network: now, not at the end of the wait; the wake lock ends whenever the page is hidden
function wake() {
  if (document.hidden || !wanted()) return
  sound?.resume().catch(() => {})
  mic?.ctx.resume().catch(() => {})
  start(() => {})
}
document.addEventListener('visibilitychange', wake)
addEventListener('online', wake)
