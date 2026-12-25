// Face ID, a fingerprint or Windows Hello in place of the password (WebAuthn). The browser asks for the owner and signs the PC's question;
// the PC keeps only the public key, and takes its answers from this device alone (Auth/Passkeys.cs).
import { post } from './api'
import { dialog } from './confirm.svelte'
import { auth } from './state.svelte'
import { t } from './i18n'

export const text = (b: ArrayBuffer) => btoa(String.fromCharCode(...new Uint8Array(b))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
export const bytes = (s: string) => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0))

const ua = navigator.userAgent
/** What people call it on this device. An iPhone with a home button has Touch ID, and a screen less than twice as tall as it is wide; an iPad can have either. */
export const passkeyName = /iPhone/.test(ua) ? (screen.height > 2 * screen.width ? 'Face ID' : 'Touch ID')
  : /iPad/.test(ua) || (/Mac/.test(ua) && navigator.maxTouchPoints > 1) ? t('Face ID or Touch ID')
  : /Mac/.test(ua) ? 'Touch ID' : /Windows/.test(ua) ? 'Windows Hello' : t('your fingerprint')
export const passkeyIcon = /Face|Hello/.test(passkeyName) ? 'face' : 'finger'

/** `can`: this device recognizes its owner, and the page is at a name (browsers refuse it at a number, such as the one the PC's own window opens). */
export const passkey = $state({ can: false })
if (/[a-z]$/i.test(location.hostname)) globalThis.PublicKeyCredential?.isUserVerifyingPlatformAuthenticatorAvailable?.().then(v => { passkey.can = v }, () => {})
/** It can be offered: not on the PC itself, where every program would share the key. */
export const canPasskey = () => passkey.can && auth.remember
/** This device has its key: it can confirm and sign in with it. */
export const hasPasskey = () => passkey.can && auth.passkey

/** This browser goes on with the password: it was chosen in place of the other, or the other was refused. */
export const prefersPassword = () => localStorage.getItem('passkey') === 'no'
export const preferPassword = (on: boolean) => { if (on) localStorage.setItem('passkey', 'no'); else localStorage.removeItem('passkey') }

async function sign(signal?: AbortSignal) {
  const q = await post('/api/auth/passkey/ask')
  const c = await navigator.credentials.get({ signal, publicKey: {
    challenge: bytes(q.challenge), rpId: q.rp, userVerification: 'required', timeout: 120_000,
    allowCredentials: q.ids.map((id: string) => ({ type: 'public-key', id: bytes(id), transports: ['internal'] })),
  } }) as PublicKeyCredential
  const r = c.response as AuthenticatorAssertionResponse
  return { id: c.id, clientData: text(r.clientDataJSON), authData: text(r.authenticatorData), signature: text(r.signature) }
}
export async function confirmWithPasskey(signal: AbortSignal) { await post('/api/auth/passkey/confirm', await sign(signal)) }
export async function signInWithPasskey(remember: boolean) { await post('/api/auth/passkey/login', { ...await sign(), remember }) }

export type Question = { challenge: string; rp: string; user: string; name: string }
let offering = false
/** Asks whether to use it from now on. The PC's question comes before the dialog: Safari opens Face ID only right after a tap, so the button must find it ready. */
export async function offerPasskey() {
  if (offering) return // the password that question needs would offer it again
  offering = true
  try {
    const question: Question | null = await post('/api/auth/passkey/new').catch(e => { if (!e.data?.totp) throw e; return null }) // two-step verification: the dialog asks for the code
    await new Promise<void>(resolve => { dialog.passkey = { resolve, question, totp: !question } })
  } finally { offering = false }
}
export async function addPasskey(q: Question) {
  const c = await navigator.credentials.create({ publicKey: {
    challenge: bytes(q.challenge), rp: { id: q.rp, name: 'PC Control Center' }, user: { id: bytes(q.user), name: q.name, displayName: q.name }, timeout: 120_000,
    pubKeyCredParams: [{ type: 'public-key', alg: -7 }, { type: 'public-key', alg: -257 }],
    authenticatorSelection: { authenticatorAttachment: 'platform', userVerification: 'required' },
  } }) as PublicKeyCredential
  const r = c.response as AuthenticatorAttestationResponse
  await post('/api/auth/passkey/add', { id: c.id, clientData: text(r.clientDataJSON), authData: text(r.getAuthenticatorData()), key: text(r.getPublicKey()!), alg: r.getPublicKeyAlgorithm() })
  auth.passkey = true
  preferPassword(false)
}

/** What to show when it fails: nothing if the owner closed it, or the browser wants a tap first (the button is there). */
export const passkeyError = (e: any): string =>
  e?.name === 'NotAllowedError' || e?.name === 'AbortError' ? '' : e instanceof DOMException || e instanceof TypeError ? t('The device did not confirm: try again') : e?.message ?? String(e)
