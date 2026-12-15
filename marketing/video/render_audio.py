import subprocess
from pathlib import Path
import numpy as np
import wave

ROOT = Path(r"C:\Users\ilgra\.gemini\antigravity\scratch\pc-control-center")
TMP = ROOT / "marketing" / "video" / "_tmp_audio"
TMP.mkdir(parents=True, exist_ok=True)

SR = 48000


def lowpass_1pole(x: np.ndarray, cutoff_hz: np.ndarray | float) -> np.ndarray:
    """Smooth one-pole low-pass filter (vectorized block processing for speed)."""
    y = np.zeros_like(x)
    if np.isscalar(cutoff_hz):
        rc = 1.0 / (2.0 * np.pi * max(20.0, float(cutoff_hz)))
        dt = 1.0 / SR
        a = dt / (rc + dt)
        val = 0.0
        # Fast chunked IIR using exponential decay approximation via FFT for constant cutoff
        freqs = np.fft.rfftfreq(len(x), 1.0 / SR)
        H = 1.0 / np.sqrt(1.0 + (freqs / max(20.0, float(cutoff_hz))) ** 4)
        return np.fft.irfft(np.fft.rfft(x) * H, n=len(x))
    # Time-varying smooth filter via 128-sample blocks
    block = 256
    prev = 0.0
    for i in range(0, len(x), block):
        end = min(len(x), i + block)
        fc = float(np.mean(cutoff_hz[i:end]))
        a = min(0.99, (2.0 * np.pi * fc / SR) / (1.0 + 2.0 * np.pi * fc / SR))
        for j in range(i, end):
            prev = prev + a * (x[j] - prev)
            y[j] = prev
    return y


def add_stereo(buf: np.ndarray, start_s: float, sig_l: np.ndarray, sig_r: np.ndarray | None = None, gain: float = 1.0):
    if sig_r is None:
        sig_r = sig_l
    i0 = int(start_s * SR)
    if i0 >= buf.shape[0] or i0 < 0:
        return
    n = min(len(sig_l), buf.shape[0] - i0)
    buf[i0 : i0 + n, 0] += sig_l[:n] * gain
    buf[i0 : i0 + n, 1] += sig_r[:n] * gain


def make_kick(dur=0.28):
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    freq = 44.0 + 135.0 * np.exp(-t * 36.0)
    phase = 2.0 * np.pi * np.cumsum(freq) / SR
    env = np.exp(-t * 11.5) * (1.0 - np.exp(-t * 400.0))
    body = np.tanh(np.sin(phase) * 1.45) * env
    click = np.sin(2.0 * np.pi * 1400.0 * t) * np.exp(-t * 220.0) * 0.14
    return body + click


def make_hat(dur=0.06, open_hat=False):
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    rng = np.random.default_rng(101 if open_hat else 42)
    noise = rng.normal(0, 1, len(t))
    # High-pass via FFT (>6500 Hz)
    freqs = np.fft.rfftfreq(len(noise), 1.0 / SR)
    H = np.clip((freqs - 5500.0) / 3500.0, 0.0, 1.0)
    h = np.fft.irfft(np.fft.rfft(noise) * H, n=len(noise))
    decay = 28.0 if open_hat else 85.0
    env = np.exp(-t * decay) * (1.0 - np.exp(-t * 800.0))
    return h * env * 0.22


def make_clap(dur=0.18):
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    rng = np.random.default_rng(77)
    noise = rng.normal(0, 1, len(t))
    freqs = np.fft.rfftfreq(len(noise), 1.0 / SR)
    bp = np.exp(-0.5 * ((freqs - 1800.0) / 900.0) ** 2)
    s = np.fft.irfft(np.fft.rfft(noise) * bp, n=len(noise))
    env = np.exp(-t * 24.0) * (1.0 + 0.5 * np.exp(-((t - 0.012) / 0.004) ** 2))
    return s * env * 0.45


def make_sub_impact(dur=1.1):
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    freq = 36.0 + 68.0 * np.exp(-t * 6.5)
    phase = 2.0 * np.pi * np.cumsum(freq) / SR
    env = np.exp(-t * 2.8) * (1.0 - np.exp(-t * 160.0))
    sub = np.tanh(np.sin(phase) * 1.4) * env
    rng = np.random.default_rng(9)
    air = lowpass_1pole(rng.normal(0, 1, len(t)), 900.0) * np.exp(-t * 6.0) * 0.25
    return sub * 0.72 + air


def make_whoosh(dur=0.65):
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    rng = np.random.default_rng(314)
    n_l = rng.normal(0, 1, len(t))
    n_r = rng.normal(0, 1, len(t))
    cutoff = 250.0 + 3800.0 * np.sin(np.pi * t / dur) ** 2
    env = (np.sin(np.pi * t / dur) ** 1.6) * 0.42
    return lowpass_1pole(n_l, cutoff) * env, lowpass_1pole(n_r, cutoff) * env


def make_ui_click(pitch=1650.0):
    dur = 0.045
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    s = (np.sin(2.0 * np.pi * pitch * t) + 0.4 * np.sin(2.0 * np.pi * pitch * 1.5 * t)) * np.exp(-t * 110.0)
    return s * 0.35


def make_key_tick(seed=1):
    dur = 0.025
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    rng = np.random.default_rng(seed)
    n = lowpass_1pole(rng.normal(0, 1, len(t)), 3200.0) * np.exp(-t * 180.0)
    tone = np.sin(2.0 * np.pi * (2400.0 + (seed % 5) * 180.0) * t) * np.exp(-t * 240.0)
    return (n * 0.22 + tone * 0.14)


def make_warm_pad(freqs_hz, dur):
    """Lush detuned analog-style warm chord pad with gentle shimmer."""
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    l = np.zeros_like(t)
    r = np.zeros_like(t)
    for idx, f in enumerate(freqs_hz):
        # Soft triangle + fundamental + gentle 2nd harmonic, slight stereo detune
        ph_l = 2.0 * np.pi * (f * 0.9985) * t + idx * 0.7
        ph_r = 2.0 * np.pi * (f * 1.0015) * t + idx * 1.1
        w_l = np.sin(ph_l) + 0.32 * np.sin(2.0 * ph_l) + 0.12 * np.sin(3.0 * ph_l)
        w_r = np.sin(ph_r) + 0.32 * np.sin(2.0 * ph_r) + 0.12 * np.sin(3.0 * ph_r)
        l += w_l
        r += w_r
    l /= len(freqs_hz) * 1.4
    r /= len(freqs_hz) * 1.4
    l = lowpass_1pole(l, 1150.0)
    r = lowpass_1pole(r, 1150.0)
    fade_in = np.clip(t / 0.18, 0.0, 1.0)
    fade_out = np.clip((dur - t) / 0.25, 0.0, 1.0)
    env = fade_in * fade_out
    return l * env, r * env


def make_pluck(freq_hz, dur=0.42):
    t = np.linspace(0, dur, int(SR * dur), endpoint=False)
    s = np.sin(2.0 * np.pi * freq_hz * t) + 0.45 * np.sin(4.0 * np.pi * freq_hz * t) * np.exp(-t * 14.0)
    env = np.exp(-t * 7.5) * (1.0 - np.exp(-t * 300.0))
    return s * env * 0.32


def build_soundtrack(duration_s: float, cuts: list[float], clicks: list[float], typing_span: tuple[float, float], groove_start: float, groove_end: float, out_wav: Path, out_m4a: Path):
    n_samples = int(duration_s * SR)
    buf = np.zeros((n_samples, 2), dtype=np.float64)

    # Modern tech keynote chord progression (Cm9 -> Abmaj7 -> Ebmaj7 -> Bbadd9), 4 seconds per bar (8 beats @ 120 BPM)
    chords = [
        [130.81, 155.56, 196.00, 233.08, 293.66],  # Cm9
        [103.83, 155.56, 196.00, 207.65, 261.63],  # Abmaj7
        [155.56, 196.00, 233.08, 293.66, 311.13],  # Ebmaj7
        [116.54, 174.61, 233.08, 261.63, 293.66],  # Bbadd9
    ]
    arp_notes = [
        [261.63, 311.13, 392.00, 466.16, 587.33, 466.16, 392.00, 311.13],
        [207.65, 261.63, 311.13, 392.00, 523.25, 392.00, 311.13, 261.63],
        [311.13, 392.00, 466.16, 587.33, 622.25, 587.33, 466.16, 392.00],
        [233.08, 293.66, 349.23, 466.16, 523.25, 466.16, 349.23, 293.66],
    ]

    bar_len = 4.0
    beat = 0.5  # 120 BPM
    kick = make_kick()
    hat_c = make_hat(0.045, False)
    hat_o = make_hat(0.11, True)
    clap = make_clap()
    impact = make_sub_impact()

    # Pads & subtle modern arpeggio across entire piece
    num_bars = int(np.ceil(duration_s / bar_len))
    for b in range(num_bars):
        t0 = b * bar_len
        if t0 >= duration_s - 0.3:
            break
        dur = min(bar_len + 0.15, duration_s - t0)
        pad_l, pad_r = make_warm_pad(chords[b % len(chords)], dur)
        pad_gain = 0.24 if t0 < groove_start else 0.30
        if t0 >= groove_end:
            pad_gain = 0.26
        add_stereo(buf, t0, pad_l, pad_r, gain=pad_gain)

        # Gentle clean muted pluck arpeggio during active showcase
        if groove_start - 0.5 <= t0 < groove_end:
            notes = arp_notes[b % len(arp_notes)]
            for step in range(8):
                ts = t0 + step * 0.5
                if groove_start <= ts < groove_end:
                    pl = make_pluck(notes[step], 0.38)
                    pan = 0.38 if step % 2 == 0 else 0.62
                    add_stereo(buf, ts, pl * (1.0 - pan), pl * pan, gain=0.16)

    # Rhythm section @ 120 BPM (clean modern Apple/Linear keynote groove)
    t_beat = groove_start
    step_idx = 0
    while t_beat < groove_end:
        if step_idx % 2 == 0:
            add_stereo(buf, t_beat, kick, kick, gain=0.58)
        if step_idx % 4 == 2:
            add_stereo(buf, t_beat, clap, clap, gain=0.22)
        # Subtle 8th-note hi-hats
        add_stereo(buf, t_beat, hat_c, hat_c, gain=0.16)
        if t_beat + 0.25 < groove_end:
            h = hat_o if (step_idx % 4 == 3) else hat_c
            add_stereo(buf, t_beat + 0.25, h * 0.9, h * 1.1, gain=0.13)
        t_beat += beat
        step_idx += 1

    # Subtle sidechain ducking on pad/arp feel around kicks + clean transitions
    for c in cuts:
        wl, wr = make_whoosh(0.55)
        add_stereo(buf, max(0.0, c - 0.42), wl, wr, gain=0.52)
        add_stereo(buf, c, impact, impact, gain=0.52)

    # Opening impact
    add_stereo(buf, 0.05, impact, impact, gain=0.45)

    # Tactile UI clicks
    for idx, ck in enumerate(clicks):
        s = make_ui_click(1550.0 + (idx % 3) * 240.0)
        add_stereo(buf, ck, s, s, gain=0.32)

    # MCP terminal typing foley
    ts0, ts1 = typing_span
    t_cur = ts0
    k = 0
    while t_cur < ts1:
        tk = make_key_tick(k + 1)
        add_stereo(buf, t_cur, tk * 0.85, tk * 1.15, gain=0.28)
        t_cur += 0.068 + ((k * 37) % 5) * 0.012
        k += 1

    # Smooth fade-out last 1.2s
    fade_n = int(1.2 * SR)
    fade = np.linspace(1.0, 0.0, fade_n) ** 1.5
    buf[-fade_n:, 0] *= fade
    buf[-fade_n:, 1] *= fade

    # Soft limiter prevent clipping before FFmpeg loudnorm
    peak = np.max(np.abs(buf))
    if peak > 0:
        buf = np.tanh(buf / peak * 1.15) * 0.88

    pcm = (buf * 32767.0).astype(np.int16)
    with wave.open(str(out_wav), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        wf.writeframes(pcm.tobytes())

    # Master via FFmpeg to -14 LUFS broadcast/social loudness
    subprocess.run(
        [
            "ffmpeg", "-y", "-v", "error",
            "-i", str(out_wav),
            "-af", "highpass=f=28,loudnorm=I=-14:TP=-1.5:LRA=8",
            "-c:a", "aac", "-b:a", "256k", "-ar", "48000",
            str(out_m4a),
        ],
        check=True,
    )
    print(f"MASTERED AUDIO: {out_m4a.name} ({duration_s}s, -14 LUFS)")


if __name__ == "__main__":
    # Video 1 (16:9, 52.0s)
    build_soundtrack(
        duration_s=52.0,
        cuts=[5.0, 11.5, 19.0, 26.0, 33.5, 41.5, 47.0],
        clicks=[2.5, 6.2, 12.6, 14.0, 15.4, 20.4, 21.8, 27.2, 28.0, 28.8, 29.6, 39.2, 43.0, 44.2, 48.0],
        typing_span=(34.2, 37.8),
        groove_start=5.0,
        groove_end=47.0,
        out_wav=TMP / "audio_16x9.wav",
        out_m4a=TMP / "audio_16x9.m4a",
    )
    # Video 2 (9:16, 32.0s)
    build_soundtrack(
        duration_s=32.0,
        cuts=[2.5, 9.0, 15.0, 22.0, 27.0],
        clicks=[0.8, 1.3, 3.6, 5.2, 10.2, 11.0, 11.8, 12.6, 19.6, 23.4, 28.2],
        typing_span=(15.6, 18.8),
        groove_start=2.5,
        groove_end=27.0,
        out_wav=TMP / "audio_9x16.wav",
        out_m4a=TMP / "audio_9x16.m4a",
    )
