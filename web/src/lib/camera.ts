// This device's camera to the PC over WebRTC (H.264, from the phone's own hardware encoder), received there by pcc-link.
// The browser adapts size and bitrate to the network by itself. Signalling goes through the caller's socket.

import { t } from './i18n'

export type Facing = 'user' | 'environment'

/** Must be called from a tap the first time: the browser asks for the camera. A preference, not a must: a PC has no "back". */
export const openCamera = (facing: Facing) =>
  navigator.mediaDevices.getUserMedia({ video: { facingMode: facing, width: { ideal: 1280 }, height: { ideal: 720 }, frameRate: { ideal: 30, max: 30 } } })

export class CameraLink {
  private pc = new RTCPeerConnection({ iceServers: [] })
  private sender: RTCRtpSender
  get connected() { return this.pc.connectionState === 'connected' }

  /** state: connected, or lost (once: make a new link). */
  constructor(track: MediaStreamTrack, signal: (sdp: string) => void, private state: (connected: boolean) => void) {
    const tr = this.pc.addTransceiver(track, { direction: 'sendonly', sendEncodings: [{ maxBitrate: 4_000_000 }] })
    this.sender = tr.sender
    const codecs = RTCRtpSender.getCapabilities('video')?.codecs.filter(c => /^video\/(h264|rtx)$/i.test(c.mimeType)) ?? []
    if (!codecs.some(c => /h264/i.test(c.mimeType))) { this.pc.close(); throw new Error(t('This browser cannot send H.264 video')) }
    tr.setCodecPreferences(codecs)
    this.pc.onconnectionstatechange = () => {
      if (this.pc.connectionState === 'connected') this.state(true)
      else if (/failed|disconnected/.test(this.pc.connectionState)) this.lost()
    }
    this.pc.createOffer()
      .then(o => this.pc.setLocalDescription(o))
      .then(() => { if (this.pc.signalingState !== 'closed') signal(this.pc.localDescription!.sdp) })
      .catch(() => this.lost())
  }

  answer(sdp: string) { this.pc.setRemoteDescription({ type: 'answer', sdp }).catch(() => this.lost()) }
  /** Another camera on the same connection. */
  replace(track: MediaStreamTrack) { return this.sender.replaceTrack(track) }
  close() { this.pc.onconnectionstatechange = null; this.pc.close() }

  private lost() {
    if (this.pc.signalingState === 'closed') return // closed here
    this.close()
    this.state(false)
  }
}
