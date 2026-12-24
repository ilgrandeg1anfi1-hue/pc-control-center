// Voice to text with the browser's own recognition: the audio goes to the browser's maker, never through PCC. Here only when to start, stop and write.
import { microphone } from '../audio'
import { locale } from '../i18n'

interface Recognition {
  lang: string
  interimResults: boolean
  onstart: (() => void) | null
  onresult: ((e: { results: ArrayLike<ArrayLike<{ transcript: string }>> }) => void) | null
  onerror: ((e: { error: string }) => void) | null
  onend: (() => void) | null
  start(): void
  stop(): void
  abort(): void
}
type Api = new () => Recognition
const api = () => { const g = globalThis as { SpeechRecognition?: Api; webkitSpeechRecognition?: Api }; return g.SpeechRecognition ?? g.webkitSpeechRecognition }

/** Not in an iPhone app opened from the home screen: there it can start and never answer (WebKit bug 321436). */
export const canListen = () => !!api() && (navigator as { standalone?: boolean }).standalone !== true

/** No answer at all for this long: the recognition is stuck. Chrome reports silence by itself before. */
const STUCK_MS = 12_000
/** Some versions of Safari never say that a sentence is over: a pause this long ends it. */
const PAUSE_MS = 2500

export interface DictationCallbacks {
  /** The sentence so far: it can still change. */
  heard: (text: string) => void
  /** A finished sentence, to be written. */
  write: (text: string) => void
  /** Empty, 'stuck', or the error of the browser. */
  ended: (error: string) => void
}

/** Listens one sentence after the other until a silence. Returns what stops it: the sentence in progress is written, unless dropped. */
export function listen(cb: DictationCallbacks): (drop?: boolean) => void {
  let on = true
  let dropped = false
  let wrote = false
  let timer: ReturnType<typeof setTimeout> | undefined
  let rec: Recognition
  let end: (error?: string) => void

  // one recognition per sentence, written once at its end: "continuous" repeats text on Android, and Safari may never mark a result as final
  const sentence = () => {
    const r = rec = new (api()!)()
    let text = '', error = '', over = false
    end = (why = error) => {
      if (over) return
      over = true
      clearTimeout(timer)
      if (text && !dropped) { wrote = true; cb.write(text + ' ') }
      if (on && text && !why) return sentence()
      on = false
      microphone('dictation', false)
      cb.ended(dropped || (wrote && (why === 'stuck' || why === 'no-speech')) ? '' : why) // silence after a sentence is how it ends
    }
    const finish = end
    const wait = (ms: number, why?: string) => {
      clearTimeout(timer)
      timer = setTimeout(() => { r.stop(); timer = setTimeout(() => { r.abort(); finish(why) }, 1000) }, ms)
    }
    r.lang = locale
    r.interimResults = true
    r.onstart = () => { if (!over && !text) wait(STUCK_MS, 'stuck') } // not from start(): the permission can take its time
    r.onresult = e => {
      if (over) return
      text = Array.from(e.results, x => x[0].transcript).join(' ').replace(/\s+/g, ' ').trim()
      cb.heard(text)
      wait(PAUSE_MS)
    }
    r.onerror = e => { error = e.error }
    r.onend = () => finish()
    try { r.start() } catch (e) { finish(String(e)) }
  }
  microphone('dictation', true)
  sentence()

  return (drop = false) => {
    if (!on) return
    on = false
    dropped = drop
    if (drop) { rec.abort(); return end('') }
    const finish = end
    clearTimeout(timer)
    rec.stop()
    timer = setTimeout(() => { rec.abort(); finish('') }, 1000)
  }
}
