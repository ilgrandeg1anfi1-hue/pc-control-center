# PC Control Center (PCC) — Project Protocol

Public MIT repo: no secrets/PII in tracked files; never commit/push/merge/release without explicit approval. (Extends global `GEMINI.md`.)

## 1. Memory Bootstrap
- Read only `docs/CURRENT_STATE.md` + relevant section of `docs/PROJECT_CONTEXT.md`.
- Open `ROADMAP.md`, `KNOWN_ISSUES.md`, `WORKLOG.md` only when needed. Never read `docs/internal/REPORT-*.md`.
- Update affected memory docs only on state/issue changes (max 3–5 bullets).

## 2. Security & Anti-Regression
- Destructive/privileged endpoints: enforce `.RequireConfirm()` + `Events.Add`.
- Local paths: reject UNC (`\\`) and device paths (`\\.\`, `\\?\`) via `AppsApi.IsSafeLocalFolderPath`.
- Preserve least-privilege loopback `AgentTokens`, `GdiCapture` DXGI fallback, and `ActiveRuns.TryUpdate` race guard.

## 3. Proportional Tests (Run Only Touched Areas)
- **C#:** `dotnet test src/Pcc.Tests --filter "FullyQualifiedName~<Class>" --verbosity minimal` (full suite pre-release/cross-cutting only).
- **Web:** `npm --prefix web run check`; `node tests/context.test.mjs; node tests/i18n.test.mjs`; `npm --prefix web run build` if UI changed.
- **Go (`src/link/`):** `Push-Location src/link; go vet ./...; go test ./...; Pop-Location`.
- **UI (`tests/ui/<suite>.mjs`):** Single suite only. **Safety:** dev server drives REAL PC—stub input/destructive routes via `ctx.route`.
- **Docs-only:** Zero test/build runs.

## 4. Routing & Output Discipline
- **Default (`Helium` / `Hydrogen` Medium–High):** 1–2 file fixes, docs, i18n, tests, routine optimizations, and mechanical/research/browser subagents (`Model: "flash"` / `"flash_lite"`).
- **Hard (`Neon Medium`):** Architecture, multi-module refactoring, RAM/CPU/pipeline optimizations, deep root-cause debug.
- **Critical / 100% Essential (`Neon High`):** Auth/security hardening, concurrency/race conditions, DXGI/WebRTC low-level, otherwise unsolvable blockers.
- **Output:** No trivial subagents; never re-read analyzed files; filter command logs (no 100+ lines); skip redundant intermediate reports.
