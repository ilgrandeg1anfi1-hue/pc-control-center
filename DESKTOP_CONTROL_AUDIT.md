# Desktop Control Audit — PC Control Center v1.5

> **Written before the rebuild:** C1–C5 are addressed in the current code; status in `docs/CURRENT_STATE.md`. Check H1–H7 against the code before acting on them.

- **Date:** 2026-12-21
- **Scope:** Full technical & UX audit of the current Desktop Remote Control (`web/src/pages/Desktop.svelte`, `web/src/lib/remote-control/*`, `src/Pcc/Remote/Control/*`, `src/Pcc/Remote/Link.cs`, `src/Pcc/Remote/RemoteApi.cs`, `web/src/lib/remote.ts`, `web/src/lib/rtc.ts`).
- **Status:** Pre-rebuild audit. **No source code modified in this phase.**

---

## 1. Confirmed Critical Defects (Blocker)

### C1. Cursor invisible on LAN / fast Wi-Fi & missing host cursor rendering
- **Location:** `web/src/pages/Desktop.svelte` (`showLocalCursor` + `cursorShape: () => {}`), `src/Pcc/Remote/Control/ControlEngine.cs` (`MaybeEmitCursor`).
- **Root causes:**
  1. `showLocalCursor` defaults to `auto && rtt > 25`. On LAN / fast Wi-Fi (`rtt <= 25 ms`), the local cursor overlay is **hidden**.
  2. `cursorShape` callback in `Desktop.svelte` is an empty no-op (`() => {}`), so when Windows DXGI/GDI omits the hardware cursor from the video frame, **zero cursor is visible anywhere**.
  3. `ControlEngine.MaybeEmitCursor()` only runs when a mouse-move packet arrives (never on session open), and never calls `EnsureDeskAttached()` before `GetCursorPos()` (which can fail in Session 0).
  4. The SVG cursor had no contrast halo/shadow for white-on-white or dark-on-dark surfaces.
- **Severity:** **CRITICAL (Blocker)**

### C2. Radial `CommandPill` clips, overlaps & hides labels
- **Location:** `web/src/lib/remote-control/ui/CommandPill.svelte` (`.arc-btn`, `.pill-anchor`).
- **Root causes:**
  1. 5 buttons placed on a fixed `84px` arc around an edge-docked pill fly **off-viewport** or **collide with the bottom `LMB/MID/RMB` dock** when the pill is dragged near top/bottom (`yPct = 14%..86%`).
  2. `.arc-btn` is fixed `48x48px` circle with `font-size: 11px` and zero horizontal padding — labels like `Mouse`, `Touch`, `Zoom` crowd and clip.
  3. Unlabeled dot icon (`pill-dot`) gives zero affordance to first-time users.
  4. In Landscape, `.landscape-corners` (`right: 14px; bottom: 14px`) directly overlaps the `CommandPill` anchor.
- **Severity:** **CRITICAL (Blocker)**

### C3. Coordinate drift between CSS canvas rendering and `computeContainedVideoRect`
- **Location:** `web/src/pages/Desktop.svelte` (`updateLayout()` vs `.video-canvas { object-fit: contain }`).
- **Root cause:**
  - `updateLayout()` calls `computeContainedVideoRect(..., alignTop = isPortrait)`, placing `videoRect.y = 0` in Portrait.
  - Meanwhile CSS `<canvas>` has `width: 100%; height: 100%; object-fit: contain`, which **vertically centers** the bitmap inside `.video-stage` whenever `height > width / aspect`.
  - Result: Direct Touch clicks and local cursor overlay shift vertically from the actual video content.
- **Severity:** **CRITICAL (Blocker)**

### C4. No Exit / Back button inside `/desktop`
- **Location:** `web/src/pages/Desktop.svelte`.
- **Root cause:** `Shell.svelte` runs `/desktop` in `immersive` mode hiding the app navigation bar, expecting `/desktop` to provide its own Exit button. The current `Desktop.svelte` provides **no visible back/exit control**, trapping mobile users inside the remote desktop page.
- **Severity:** **CRITICAL (Blocker)**

### C5. `session.connect()` missing in initial deployed build (resolved in hotfix)
- **Location:** `web/src/pages/Desktop.svelte` `onMount()`.
- **Root cause:** `new RemoteSession(...)` was constructed without invoking `session.connect()`, leaving the UI stuck indefinitely on `Connecting to PC…`.
- **Status:** Patched immediately before this audit; must be covered by an automated Playwright smoke test asserting transition out of `connecting`.

---

## 2. Confirmed High-Severity Stability, UX & Visual Defects

### H1. Unbounded delta accumulation & busy `rAF` loop causing stutters/jumps
- **Location:** `web/src/lib/remote-control/controller.ts`.
- **Root causes:**
  1. Continuous `requestAnimationFrame` + `35 ms setInterval` run permanently even when completely idle (unnecessary CPU/battery drain on mobile).
  2. When `dcFast.bufferedAmount >= 4096`, `flushFast()` skips sending **without capping** `pendingDx`/`pendingDy`, causing massive cursor jumps once backpressure clears.
  3. `ControlEngine.cs` calls `_queue.TryAdd(..., 2000)` on discrete packets, risking blocking the WebRTC/WebSocket reader thread up to 2 seconds during UAC/desktop switches.
- **Severity:** **HIGH**

### H2. iOS Safari `KeyboardBar` viewport jump & clipped close button
- **Location:** `web/src/lib/remote-control/ui/KeyboardBar.svelte`.
- **Root causes:**
  1. Off-screen `<textarea>` at `left: -9999px` can trigger iOS Safari auto-scroll/shift on focus.
  2. Close button (`⌄`) lives inside the horizontally scrollable row with `margin-left: auto`, making it awkward/clipped on narrow screens.
  3. Missing `1px` safe anchor (`position: fixed; bottom: 0; left: 0; opacity: 0; pointer-events: none;`) pattern.
- **Severity:** **HIGH**

### H3. `SettingsSheet` cramped in Landscape & unlocalized English labels
- **Location:** `web/src/lib/remote-control/ui/SettingsSheet.svelte`.
- **Root causes:**
  1. `max-height: 78dvh` with single-column layout in short Landscape viewports (`393px` height) leaves almost no readable space.
  2. Strings are hardcoded in English instead of using PCC's `t()` localization helper.
  3. No explicit disconnect/exit action or live transport status badge (`WebRTC` / `WebSocket` / `Native Touch` / `Smart Mouse`).
- **Severity:** **HIGH**

### H4. UI clarity & Apple Liquid Glass quality gap
- **Location:** Entire `web/src/lib/remote-control/ui/` & `Desktop.svelte`.
- **Root causes:**
  1. No persistent, ultra-clean, clearly labeled control bar — functions were hidden behind an ambiguous floating dot and radial arc.
  2. No visual distinction for **Drag Lock / Click Lock** active state.
  3. Flat dark cards instead of layered Apple Liquid Glass surfaces (specular top highlight, translucent multi-layer glass, refined SF-style typography, crisp SVG iconography, balanced spacing, and gentle spring feedback).
  4. Touchpad surface lacks subtle visual precision cues (corner hairlines / soft inner bezel / clear active glow on touch).
- **Severity:** **HIGH**

### H5. Node test runner mismatch with TypeScript extensions
- **Location:** `web/src/lib/remote-control/fsm-mouse.ts`, `fsm-touch.ts`.
- **Root cause:** `tsconfig.app.json` forbids `.ts` extensions in imports, whereas Node v26 strip-only mode requires them unless resolved by a custom loader (`tests/ts-loader.mjs`).
- **Severity:** **MEDIUM**

### H6. Virtual second screen (`/desktop/extra`) prop accepted but ignored
- **Location:** `web/src/pages/Desktop.svelte`.
- **Root cause:** `extra` prop is declared to satisfy `Shell.svelte`, but not wired to `session.extra`.
- **Severity:** **MEDIUM**

### H7. `sw.js` cache invalidation
- **Location:** `web/public/sw.js`.
- **Root cause:** Previously kept `CACHE = 'pcc-ui'` forever with no pruning on activate, causing phones to serve stale cached JS bundles after updates.
- **Status:** Bumped to `pcc-ui-v1.5` with pruning; should be bumped to `pcc-ui-v1.6` on the rebuilt release.

---

## 3. Existing Verified Architecture to Keep (Proven Reliable)
- `src/Pcc/Remote/Control/BinaryInputProtocol.cs` — Little-Endian binary codec (all opcodes `0x01..0x40`, fuzz-safe, wrap-safe `u16` seq guard).
- `src/Pcc/Remote/Control/SyntheticTouch.cs` — `CreateSyntheticPointerDevice` (`PT_TOUCH`) + `1500 ms` watchdog.
- `src/Pcc/Remote/Control/ControlEngine.cs` — Dedicated `AboveNormal` thread, `SendInput` (Virtual Desktop multi-monitor + Unicode surrogate pairs), honest `SendSAS` capability check, `ReleaseAll()` reverse order. *(Will be hardened with `EnsureDeskAttached()` before `GetCursorPos()`, initial cursor emit, and non-blocking overflow handling.)*
- `src/link/peer.go` + `src/Pcc/Remote/Link.cs` — WebRTC dual-channel binary forwarding (`ch 0` reliable, `ch 1` unreliable).
- `web/src/lib/remote-control/{protocol,viewport,ballistics,fsm-mouse,fsm-touch,keyboard,haptics}.ts` — Pure zero-DOM core modules (to be reviewed & tightened, never coupled to UI).

---

## 4. Tests Executed During Audit
- **Code inspection:** Full read-through of `Desktop.svelte`, `CommandPill.svelte`, `KeyboardBar.svelte`, `SettingsSheet.svelte`, `controller.ts`, `ControlEngine.cs`, `Link.cs`, `RemoteApi.cs`, `remote.ts`, `rtc.ts`, `sw.js`.
- **Existing automated baseline:**
  - `dotnet test src/Pcc.Tests`: 282/282 passed.
  - `node --test tests/sw.test.mjs`: 2/2 passed.
  - `npm --prefix web run check`: 0 errors, 0 warnings.
  - `npm --prefix web run build`: ok (`App-DsrkkZM-.js`).
- **Playwright availability verified:** `ms-playwright\chromium-1259` and `tests/ui/pw.mjs` (Edge headless, `393x852` portrait & `852x393` landscape viewports) are available for real screenshot verification of the rebuilt UI.
