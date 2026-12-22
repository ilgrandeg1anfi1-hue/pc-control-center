# PC Control Center — Report Tecnico Ottimizzazioni Latenza (13 Tecniche)

> **Storico (21/12/2026):** punto di partenza per la v1.6.0; rimisurare prima di agire.

**Data:** 2026-12-21  
**Ambiente verificato:** Windows 11 Pro `10.0.26300` · NVIDIA GeForce RTX 2060 (Turing TU106, driver `32.0.16.2147`) · Parsec Virtual Display Adapter `0.45.0.0` · Tailscale `1.104.7` (MTU `1280` IPv4/IPv6, DERP `fra` `38.6 ms`) · Peer remoto attivo: `iPhone 15 (iOS)` (`direct: false`, relay `fra`).  
**Branch:** `debug/pre-1.5-recovery` (modifiche locali v1.4.0 preesistenti preservate integralmente).

---

## 1. Riepilogo esecutivo delle 13 tecniche

| # | Tecnica | Stato iniziale | Verifica ufficiale / HW | Decisione | Impatto / Note |
|---|---|---|---|---|---|
| 1 | **Named Pipe Hardening + `SetProcessMitigationPolicy`** | `PipeSecurity` + check PID in `HelperHost.cs` / `VirtualCamera.cs`. Nessuna mitigation di processo. | `ProcessImageLoadPolicy` compatibile con .NET 10 JIT. `ProcessDynamicCodePolicy` (ACG) **incompatibile** con CoreCLR JIT (crash). | **IMPLEMENTATA** | Aggiunto `src/Pcc/Core/ProcessHardening.cs` (con `QueryImageLoadPolicy()`), applicato in `Program.cs`, esposto in `/api/diagnostics`. Aggiunto `NetworkSid` Deny esplicito su `HelperHost.cs` e `VirtualCamera.cs`. |
| 2 | **Intel PresentMon ETW & WPR/WPA** | Nessuno script di cattura. `wpr.exe` già presente; `PresentMon` / `wpa` assenti. | API/CLI native Windows. | **IMPLEMENTATA (diagnostica)** | Creato `scripts/diagnostics-latency.ps1` (supporta `wpr -start GeneralProfile`, auto-rileva `PresentMon`/`wpa`/`dotnet-trace`, snapshot GPU/Tailscale/processi). Baseline salvata in `docs/latency-diag-baseline.json`. |
| 3 | **WinDbg TTD, AppVerifier/PageHeap & `dotnet-trace`** | Tool non installati sul sistema (`dotnet tool list -g` vuoto). | Solo diagnostica esterna; non devono essere attivi in produzione. | **DOCUMENTATA** | Rilevamento automatico in `diagnostics-latency.ps1`. Non simulati risultati in assenza dei binari. |
| 4 | **Tailscale Peer Relays, MTU 1280, UDP GSO, WhoIs** | `Tailscale 1.104.7` con MTU **già 1280** IPv4/IPv6 e `UPnP` attivo (`MappingVariesByDestIP: false`). | UDP GSO è principalmente Linux data plane (Windows usa WFP). Peer attivo (`iPhone 15`) attualmente su DERP `fra` (`direct: false`). | **VERIFICATA + DIAGNOSTICA** | `diagnostics-latency.ps1` rileva `direct` vs `relay`, MTU e byte TX/RX per peer. Nessun Peer Relay configurato nel tailnet: possibile miglioramento infrastrutturale se la rete mobile blocca UDP diretto. |
| 5 | **Mailbox latest-frame** | `RemoteApi.cs` usava `Channel.CreateUnbounded` per il video; `remote.ts` disegnava ogni frame senza coalescing pre-vsync. | WebCodecs `VideoFrame.close()` obbligatorio sui frame scartati. | **IMPLEMENTATA** | Lato server: `BoundedChannelOptions(8)` `DropOldest` + richiesta `KeyFrame()` automatica su overflow per evitare corruzione H.264. Lato browser (`web/src/lib/remote.ts`): mailbox `pendingFrame` + `requestAnimationFrame` + cleanup in `resetDecoder()`. |
| 6 | **Ring buffer `VirtualAlloc2`, timer high-res & MMCSS** | `Streamer.cs` aveva già `IGNORE_TIMER_RESOLUTION` + `timeBeginPeriod(1)`. Mancava MMCSS. | `AvSetMmThreadCharacteristicsW("Games")` è API Windows ufficiale; non usa priorità `REALTIME`. `VirtualAlloc2` ring buffer non è un bottleneck per frame H.264 <100 KB. | **IMPLEMENTATA (MMCSS)** | Attivato MMCSS `"Games"` con `AvRevertMmThreadCharacteristics` in `finally` sul thread `pcc-capture`. Scartato `VirtualAlloc2` (complessità superflua rispetto a `byte[]` Gen0/channel). |
| 7 | **NVENC `ICodecAPI` & event wait** | `Encoder.cs` usa MFT hardware con `LowLatency=1`, `CBR`, `GopSize=fps*600`. `WaitEvent()` faceva `Thread.Sleep(1)`. | GUID Microsoft `codecapi.h` verificati: `AVEncMPVDefaultBPictureCount` (`0`), `AVEncCommonQualityVsSpeed` (`0`). | **IMPLEMENTATA** | Impostati esplicitamente `DefaultBFrames=0` e `QualityVsSpeed=0` (best-effort). Aggiunto micro-spin adattivo (`~200 µs`) in `WaitEvent()` prima di `Thread.Sleep(1)` per abbattere jitter di wakeup sub-ms senza i rischi COM di `BeginGetEvent` su GPU reset. |
| 8 | **SudoVDA & cursore DXGI separato** | Cursore DXGI separato **già implementato** (`Msg.CursorShape` / `Msg.CursorPos`). Monitor virtuale usa `ParsecVDD 0.45.0.0`. | SudoVDA non installato; sostituire ParsecVDD funzionante non riduce latenza di input. | **VERIFICATA** | Mantenuto `new byte[10]` su `CursorPos` per garantire assenza di data race con `lastPos`/`outbox` lock-free. |
| 9 | **DXGI NT Handle zero-copy & scheduling Windows** | Pipeline GPU **già zero-copy su CPU**: `CopyResource` -> `VideoProcessorBlt` (NV12) -> `MFCreateDXGISurfaceBuffer`. | `IDXGIDevice.GPUThreadPriority = 7` (range valido `-7..7`, non `REALTIME` CPU) riduce contention GPU. | **IMPLEMENTATA (GPU priority)** | Impostata `dxgiDev.GPUThreadPriority = 7` in best-effort in `Streamer.cs`. |
| 10 | **RTP `playout-delay`** | Il desktop remoto viaggia su **WebRTC DataChannel SCTP (`chVideo`)**, non RTP. Solo `camera.go` (telefono->PC) usa RTP. | Su SCTP non c'è header RTP né jitter buffer RTP lato browser. | **SCARTATA (non applicabile al desktop)** | L'architettura attuale DataChannel + WebCodecs `optimizeForLatency: true` evita già il jitter buffer RTP. |
| 11 | **`splitEncodeMode` & `enableSubFrameWrite`** | `Encoder.cs` passa da Media Foundation MFT, non da `nvEncodeAPI64.dll` diretto. | Documentazione ufficiale NVIDIA: `splitEncodeMode` **non è applicabile ad H.264** ed è **mutualmente esclusivo** con `enableSubFrameWrite`. RTX 2060 ha un singolo blocco NVENC Turing. | **SCARTATA** | `enableSubFrameWrite` resta una possibile evoluzione solo con un futuro backend NVENC SDK nativo. |
| 12 | **`qpDeltaMap`, ROI, RPI/Intra Refresh & 4:4:4/SCC** | `Encoder.cs` usa H.264 Baseline `NV12` (`4:2:0`). | `4:4:4` forza spesso software decode su **iPhone 15 / Safari iOS** (aumento drastico latenza). `qpDeltaMap`/ROI/Intra Refresh completi richiedono SDK nativo `nvEncodeAPI64.dll`. | **SCARTATA (4:4:4 default)** | Mantenuto `4:2:0` Baseline per massima compatibilità hardware mobile. |
| 13 | **WebTransport & WebCodecs** | **WebCodecs** (`VideoDecoder` con `optimizeForLatency: true`) già attivo. | WebTransport ha raggiunto supporto Baseline (Safari 26.4+, Chrome, Firefox), ma `tailscale serve` fa proxy HTTP/1.1–HTTP/2 TCP verso localhost. | **PROTOCOLLO ISOLATO / DOCUMENTATA** | WebRTC (`pcc-link`) resta il trasporto primario UDP. WebCodecs potenziato con mailbox latest-frame. |

---

## 2. File creati / modificati

- **Nuovi file:**
  - `src/Pcc/Core/ProcessHardening.cs` — `SetProcessMitigationPolicy` sicuro per .NET 10 JIT (`ImageLoadPolicy`, `ExtensionPointDisablePolicy` solo `service`).
  - `src/Pcc.Tests/LatencyHardeningTests.cs` — Test di regressione e stress (mitigation kernel, video mailbox overflow, RateControl spike).
  - `scripts/diagnostics-latency.ps1` — Raccolta diagnostica read-only (WPR, PresentMon/dotnet-trace detection, Tailscale path/MTU/relay, processi).
  - `docs/latency-diag-baseline.json` — Snapshot diagnostico baseline reale.
  - `docs/LATENCY_OPTIMIZATION_REPORT.md` — Questo report.
- **Modifiche chirurgiche:**
  - `src/Pcc/Program.cs` — Applicazione `ProcessHardening.Apply(o.Mode, disableExtensionPoints: o.Mode == "service")`.
  - `src/Pcc/HelperHost.cs` — `NetworkSid` Deny esplicito su Named Pipe DACL.
  - `src/Pcc/Devices/VirtualCamera.cs` — `NetworkSid` Deny esplicito su Named Pipe DACL.
  - `src/Pcc/Core/Diagnostics.cs` — Campo read-only `mitigations` in `/api/diagnostics`.
  - `src/Pcc/Remote/Streamer.cs` — MMCSS `"Games"` + `IDXGIDevice.GPUThreadPriority = 7` (safe, non-REALTIME).
  - `src/Pcc/Remote/Encoder.cs` — `DefaultBFrames = 0`, `QualityVsSpeed = 0`, micro-spin adattivo `~200 µs` in `WaitEvent()`.
  - `src/Pcc/Remote/RemoteApi.cs` — Coda `video` bounded (8 frame, `DropOldest`) con richiesta automatica di `KeyFrame()` su overflow.
  - `web/src/lib/remote.ts` — Mailbox latest-frame pre-vsync (`pendingFrame` + `requestAnimationFrame` + cleanup `resetDecoder()`).
  - `tests/remote.test.mjs` — Test unitario mailbox latest-frame.

---

## 3. Rischi residui e prossimi passi consigliati

1. **Connessione relay DERP `fra`:** al momento `iPhone 15` è su relay `fra` (`direct: false`). Configurare un **Tailscale Peer Relay** dedicato o verificare il NAT mobile può tagliare decine di ms end-to-end più di qualsiasi tuning locale.
2. **Tool esterni non presenti:** installare opzionalmente `dotnet tool install --global dotnet-trace` e `Intel PresentMon` se servono trace ETW/EventPipe di fine-tuning.
3. **Evoluzione futura (solo se misurato bottleneck encode >4 ms):** valutare backend NVENC nativo (`nvEncodeAPI64.dll`) per `enableSubFrameWrite`, `Intra Refresh` e `qpDeltaMap`/ROI.
