# Desktop Remote Control v1.5 — Architecture & Verification Report

> **The interface part is outdated (2026-12-24):** the page and its `ui/` components were rewritten twice, `CommandPill` and `web/src/lib/input/` removed. The protocol, the PC side and the gesture state machines are still as described, except that the trackpad now sends positions (`0x02`) instead of deltas, two fingers are told apart in `two-fingers.ts`, and direct touch uses phone gestures by default (hold and move aims with a lens, it no longer drags; Windows touch is an option). Status: `CURRENT_STATE.md`.

- **Date:** 2026-12-21
- **Spec Reference:** `desktop_remote_control_research_spec.md`
- **Verified Backup of Original v1.4.1 System:** `PCC-DesktopControl-Backup-v1.4.1` (33 files from `HEAD` `46c3e46`, ZIP archive + SHA256 manifest, 0 verification mismatches, untouched during development)

## 1. Implemented Architecture

### Backend (`src/Pcc/Remote/Control/`)
- `BinaryInputProtocol.cs` — Zero-dependency Little-Endian codec implementing all §4.2 opcodes (`0x01 MOUSE_MOVE_REL`, `0x02 MOUSE_MOVE_ABS`, `0x03 MOUSE_BUTTON`, `0x04 MOUSE_WHEEL`, `0x10 KEY_SCANCODE`, `0x11 KEY_UNICODE`, `0x12 KEY_MOD_SYNC`, `0x20 TOUCH_FRAME`, `0x30 SYSTEM_CMD`, `0x40 HOST_CURSOR_STATE`). Includes `u16` wrap-around sequence guard and fuzz-safe bounds validation.
- `SyntheticTouch.cs` — Windows 10 1809+ native multi-touch (`CreateSyntheticPointerDevice` + `InjectSyntheticPointerInput`, `PT_TOUCH`, up to 10 contacts) with automatic availability detection and **1500 ms Touch Watchdog** releasing stale contacts.
- `ControlEngine.cs` — Dedicated `AboveNormal`-priority thread (`pcc-control-input`) integrating `SendInput` (mouse rel/abs across Virtual Desktop multi-monitor bounds including negative offsets, wheel V/H, hardware scancodes + extended flag, UTF-16 Unicode surrogate pairs), `SyntheticTouch`, `ActiveInputs` tracking with reverse-order `ReleaseAll()` (`TOUCH_CANCEL → MOUSE_UP → KEY_UP`), `SYSTEM_CMD` handling, honest `SendSAS` capability detection, and `HOST_CURSOR_STATE` (`0x40`) feedback emission.
- **Transport wiring:** `Link.cs` now dispatches `Kind.Bin` frames from `pcc-link` (Go WebRTC sidecar, which already forwards binary DataChannel messages on `ch 0 ctl` and `ch 1 move`). `RemoteApi.cs` handles both WebRTC binary frames and WebSocket binary fallback frames, advertises host capabilities via `{ t: "caps", binaryInput, nativeTouch, sas }`, and calls `ReleaseAll()` + `ResetSequences()` on transport switches and disconnects.

### Frontend (`web/src/lib/remote-control/` & `web/src/pages/Desktop.svelte`)
Completely independent from the previous `Desktop.svelte` and the discarded `web/src/lib/input/` experiment:
- `types.ts` — Shared configuration, thresholds (§6.1), and semantic command contracts.
- `protocol.ts` — Pooled Little-Endian `ArrayBuffer`/`DataView` encoder/decoder matching `BinaryInputProtocol.cs` byte-for-byte.
- `viewport.ts` — Pure coordinate engine (`Client → Video → Norm [0..1]`, letterboxing/pillarboxing, zoom/pan `Z ∈ [1,5]`, negative-offset multi-monitor virtual desktop mapping).
- `ballistics.ts` — Precision+velocity cursor curve (`S`, `α`, `v0=0.35`, `Gmax=6.0`) with sub-pixel remainder accumulation and inertial scrolling (`λ=4.5 s⁻¹`) with immediate soft axis locking.
- `fsm-mouse.ts` — Pure deterministic Mouse Emulation FSM (zero-delay click option, tap, double-tap, double-tap-and-hold drag, long-press RMB, 2f tap RMB, 2f scroll with inertia, 2f local pinch zoom, 3f tap MMB, 3f swipe shortcuts, `pointercancel` safety release).
- `fsm-touch.ts` — Pure deterministic Direct Touch FSM supporting **Native Touch (`PT_TOUCH`)** with 3-finger local zoom disambiguation (auto-cancels active native contacts before local zooming) and **Smart Mouse fallback**.
- `keyboard.ts` — Set 1 hardware scancode map + 3-state sticky modifiers (`OFF → LATCHED → LOCKED`) + modifier mask sync.
- `haptics.ts` — Cross-platform `HapticEngine` (`navigator.vibrate` on Android; clean visual ripple + optional WebAudio click on iOS — no broken checkbox `switch` hack).
- `controller.ts` — `RemoteControlEngine` orchestrating `getCoalescedEvents()`, `rAF` coalescing, immediate flush of pending deltas before every `MOUSE_BUTTON`, `bufferedAmount < 4096` SCTP bufferbloat guard, and `visibilitychange`/`pagehide`/`blur` anti-stuck failsafes.
- `ui/CommandPill.svelte`, `ui/KeyboardBar.svelte`, `ui/SettingsSheet.svelte`, and new `Desktop.svelte`:
  - Portrait: 16:9 video aligned at top + automatic ergonomic **Trackpad Zone** below + optional `LMB / MID / RMB` dock.
  - Landscape: full-screen unobstructed video with auto-fading frosted-glass **Command Pill** + radial arc menu + quick corner `[KB]` / `[Mouse|Touch]` pills.
  - `KeyboardBar`: off-screen `<textarea autocorrect="off" autocapitalize="off" spellcheck="false">` IME bridge anchored via `window.visualViewport` with iOS `offsetTop` reset guard.
  - Zero-latency local cursor overlay (CSS `translate3d`, auto-enabled when RTT > 25 ms) + instant touch ripple feedback.

## 2. Differences vs Research Spec & Verified Platform Limitations

1. **`SendSAS` (`Ctrl+Alt+Del`):** Implemented with honest runtime capability detection (`WindowsIdentity.IsSystem`). PCC does **not** silently elevate privileges or modify `SoftwareSASGeneration` in the Windows Registry; when not running as `SYSTEM`, the button is clearly disabled with an explanatory hint while `Task Manager` (`Ctrl+Shift+Esc`) remains available.
2. **Legacy `InitializeTouchInjection` fallback:** Not added because target hosts are Windows 10 1809+ / Windows 11 (`CreateSyntheticPointerDevice`). Older Windows hosts automatically fall back to **Smart Mouse** Direct Touch via the advertised `caps.nativeTouch` flag.
3. **iOS Safari haptics & `Fullscreen API`:** `navigator.vibrate` is unavailable on iOS and the legacy `<input type="checkbox" switch>` workaround is blocked in iOS 26.5+; PCC uses instant visual ripple feedback + optional WebAudio click. `visualViewport` reset guard mitigates the iOS 26 keyboard `offsetTop` bug.
4. **Live `HOST_CURSOR_STATE` shape sync:** Position & visibility are synced on `0x40` (`HOST_CURSOR_STATE`); shape byte is reserved (`0`) in this build pending full cursor-shape enum mapping.
5. **Physical Device QA:** Automated tests verify protocol, math, FSM determinism, C# regressions, and production build. Real iOS Safari / Android Chrome / 4G/DERP / UAC live hardware checks remain to be executed by the user on physical devices.

## 3. Verification Results (2026-12-21)

- **C# full regression suite** (`dotnet test src/Pcc.Tests`): **282/282 passed** (including 8 new `ControlV15Tests` covering round-trip encoding, `u16` wrap-around sequence guard, bounds checks, Italian/emoji Unicode batches, multi-contact `TOUCH_FRAME`, and fuzz truncation).
- **Node unit & FSM replay tests** (`tests/remote-control.test.mjs`, `tests/rtc.test.mjs`, `tests/context.test.mjs`, `tests/i18n.test.mjs`): **11/11 passed** (caught and fixed first-frame axis locking in `ballistics.ts`).
- **Go WebRTC sidecar** (`src/link`: `go vet ./...; go test ./...`): **passed**.
- **Svelte/TS check & production build** (`npm --prefix web run check` + `build`): **0 errors, 0 warnings**.
