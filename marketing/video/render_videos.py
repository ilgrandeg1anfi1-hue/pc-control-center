import base64
import functools
import http.server
import socketserver
import subprocess
import threading
import time
from pathlib import Path
from playwright.sync_api import sync_playwright

ROOT = Path(r"C:\Users\ilgra\.gemini\antigravity\scratch\pc-control-center")
VIDEO_DIR = ROOT / "marketing" / "video"
OUT_DIR = VIDEO_DIR / "out"
QC_DIR = VIDEO_DIR / "_qc"
TMP_AUDIO = VIDEO_DIR / "_tmp_audio"
OUT_DIR.mkdir(parents=True, exist_ok=True)
QC_DIR.mkdir(parents=True, exist_ok=True)


class QuietHandler(http.server.SimpleHTTPRequestHandler):
    def log_message(self, format, *args):
        pass


def start_server():
    handler = functools.partial(QuietHandler, directory=str(ROOT))
    httpd = socketserver.ThreadingTCPServer(("127.0.0.1", 0), handler)
    port = httpd.server_address[1]
    t = threading.Thread(target=httpd.serve_forever, daemon=True)
    t.start()
    return httpd, port


def render_one(browser, port: int, html_rel: str, width: int, height: int, duration_s: float, fps: int, audio_path: Path, out_mp4: Path, qc_prefix: str, qc_times: list[float]):
    t0 = time.time()
    total_frames = int(round(duration_s * fps))
    page = browser.new_page(viewport={"width": width, "height": height}, device_scale_factor=1)
    page.goto(f"http://127.0.0.1:{port}/{html_rel}", wait_until="load")
    page.evaluate("() => document.fonts.ready")
    cdp = page.context.new_cdp_session(page)

    ff_cmd = [
        "ffmpeg", "-y", "-v", "error",
        "-f", "image2pipe", "-vcodec", "mjpeg", "-framerate", str(fps), "-i", "-",
        "-i", str(audio_path),
        "-map", "0:v:0", "-map", "1:a:0",
        "-c:v", "libx264", "-preset", "medium", "-crf", "17", "-pix_fmt", "yuv420p",
        "-c:a", "copy", "-movflags", "+faststart", "-shortest",
        str(out_mp4),
    ]
    proc = subprocess.Popen(ff_cmd, stdin=subprocess.PIPE)

    for f in range(total_frames):
        sec = f / fps
        page.evaluate(
            """async (t) => {
                window.renderAt(t);
                const imgs = Array.from(document.images).filter(i => i.offsetParent !== null);
                await Promise.all(imgs.map(i => i.complete ? Promise.resolve() : i.decode().catch(() => {})));
            }""",
            sec,
        )
        res = cdp.send("Page.captureScreenshot", {"format": "jpeg", "quality": 93})
        proc.stdin.write(base64.b64decode(res["data"]))
        if f > 0 and f % 300 == 0:
            elapsed = time.time() - t0
            print(f"[{out_mp4.name}] {f}/{total_frames} frames ({elapsed:.1f}s)", flush=True)

    proc.stdin.close()
    ret = proc.wait()
    page.close()
    if ret != 0:
        raise RuntimeError(f"FFmpeg exited with code {ret} for {out_mp4.name}")

    # Extract QC frames from final encoded MP4
    for idx, qt in enumerate(qc_times, 1):
        subprocess.run(
            [
                "ffmpeg", "-y", "-v", "error",
                "-ss", f"{qt:.2f}", "-i", str(out_mp4),
                "-frames:v", "1", "-q:v", "2",
                str(QC_DIR / f"{qc_prefix}_{idx:02d}_{int(qt)}s.jpg"),
            ],
            check=True,
        )
    # Probe final stream info
    probe = subprocess.check_output(
        [
            "ffprobe", "-v", "error",
            "-show_entries", "format=duration,size:stream=codec_type,codec_name,width,height,r_frame_rate",
            "-of", "compact=p=0", str(out_mp4),
        ],
        text=True,
    ).strip()
    print(f"DONE {out_mp4.name} in {time.time() - t0:.1f}s\n{probe}", flush=True)


def main():
    httpd, port = start_server()
    try:
        with sync_playwright() as p:
            browser = p.chromium.launch(channel="msedge")
            render_one(
                browser, port,
                "marketing/video/video_16x9.html",
                1920, 1080, 52.0, 30,
                TMP_AUDIO / "audio_16x9.m4a",
                OUT_DIR / "pcc-launch-16x9.mp4",
                "qc_16x9", [1.0, 7.5, 14.5, 22.0, 29.0, 38.0, 44.0, 49.5],
            )
            render_one(
                browser, port,
                "marketing/video/video_9x16.html",
                1080, 1920, 32.0, 30,
                TMP_AUDIO / "audio_9x16.m4a",
                OUT_DIR / "pcc-promo-9x16.mp4",
                "qc_9x16", [1.4, 6.8, 12.2, 19.2, 24.5, 29.5],
            )
            browser.close()
    finally:
        httpd.shutdown()


if __name__ == "__main__":
    main()
