<div align="center">

<picture><source media="(prefers-color-scheme: dark)" srcset="site/logo.svg"><img src="docs/media/logo-on-light.svg" width="72" alt=""></picture>

# PC Control Center

**Il PC resta a casa. Tu no.**<br>
Controlla il PC Windows dal telefono o da agenti AI: desktop remoto dal vivo, sensori hardware, app, file, alimentazione e **server Model Context Protocol (MCP) nativo** (`pcc mcp`).<br>
Gira sul PC stesso e risponde solo sulla tua rete privata Tailscale (e rigorosamente su `127.0.0.1` loopback per i token MCP/CLI).

[![Ultima release](https://img.shields.io/github/v/release/ilgrandeg1anfi1-hue/pc-control-center?label=release&color=0066cc)](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)
[![Licenza MIT](https://img.shields.io/badge/licence-MIT-30d158)](LICENSE)
[![Windows 10 e 11](https://img.shields.io/badge/Windows-10%20%7C%2011-1d2028)](#requisiti)
[![MCP Server](https://img.shields.io/badge/MCP-stdio%20server%20(15%20tools)-6f42c1)](#server-model-context-protocol-mcp)
[![CI](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/actions/workflows/ci.yml/badge.svg)](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/actions/workflows/ci.yml)

**[Scarica per Windows](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** · [Server MCP](#server-model-context-protocol-mcp) · [Sito](https://ilgrandeg1anfi1-hue.github.io/pc-control-center/it/) · [Guida](docs/GUIDA.md) · [Agent skill](docs/AGENT_SKILL.md) · [English](README.md)

<a href="https://ilgrandeg1anfi1-hue.github.io/pc-control-center/it/"><img src="docs/media/readme-hero.jpg" alt="PC Control Center: la dashboard in tempo reale di un PC Windows su un monitor e su un telefono" width="900"></a>

</div>

## Guardalo in funzione

Registrazioni reali dell'app che controlla un PC vero, niente di simulato.

<table>
  <tr>
    <td width="30%" valign="top"><img src="docs/media/demo-phone.webp" alt="Sul telefono: la dashboard con lo schermo del PC dal vivo, poi Apri desktop e i tocchi sul PC" width="100%"></td>
    <td valign="top">
      <img src="docs/media/demo-remote.webp" alt="Desktop remoto su un telefono in orizzontale: i tocchi aprono le pagine di un sito sul PC" width="100%"><br><br>
      <img src="docs/media/demo-monitor.webp" alt="Il monitor in un browser desktop: carico e temperatura della scheda video che si aggiornano ogni secondo" width="100%">
    </td>
  </tr>
</table>

## Perché PC Control Center

- **Un'unica app per tutto il PC.** Desktop remoto, monitor hardware, telefono come periferica, manutenzione di Windows, routine, file e terminale di solito richiedono cinque app e cinque account. Qui stanno tutti in una pagina, servita dal PC.
- **Privata per progettazione.** Nessuna porta aperta, nessun account presso di noi, nessun nostro server di mezzo. La pagina esiste solo sulla tua rete Tailscale.
- **Niente da installare sul telefono.** È un'app web: aprila in un browser moderno e aggiungila alla schermata Home.
- **Nativa per gli agenti AI.** Server MCP `stdio` integrato (`pcc mcp`, 15 strumenti) e CLI JSON (`pcc ctl`) con token locali a permessi limitati solo su loopback `127.0.0.1`, per Claude Desktop, Cursor, VS Code e Antigravity.
- **Gratuita, senza condizioni nascoste.** Licenza MIT, anche per uso di lavoro. Nessun abbonamento, nessuna clausola «solo uso personale».

## Funzionalità

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>Desktop remoto</h3>
      H.264 con codifica hardware e audio Opus, via WebRTC dentro la tua tailnet, con WebSocket di riserva. Tocco, gesti da trackpad, mouse, tastiera e barra delle scorciatoie. Ctrl+Alt+Canc, schermata di blocco e richieste UAC, appunti condivisi.<br><br>
      <img src="site/media/remote-land.webp" alt="Il desktop del PC su un telefono tenuto in orizzontale" width="100%">
    </td>
    <td width="50%" valign="top">
      <h3>Monitoraggio in tempo reale</h3>
      CPU, GPU, memoria, dischi, rete, temperature e ventole ogni secondo, da LibreHardwareMonitor o HWiNFO. Fino a 30 giorni di storico, processi e avvisi.<br><br>
      <img src="site/media/monitor.webp" alt="Un'ora di carico e temperatura della scheda video" width="100%">
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h3>Il telefono come dispositivo del PC</h3>
      Secondo schermo (Parsec VDD), webcam (Windows 11), microfono (VB-CABLE) e altoparlante. Ognuno compare in Windows come qualsiasi altro dispositivo.<br><br>
      <img src="site/media/devices.webp" alt="Dispositivi del telefono: qualità del microfono e altoparlante" width="60%">
    </td>
    <td valign="top">
      <h3>Adesso</h3>
      Uno schermo laterale che segue l'app in primo piano sul PC, con le sue notifiche e scorciatoie, e indica l'agente di programmazione in azione nel terminale.<br><br>
      <img src="site/media/now.webp" alt="La schermata Adesso su un telefono" width="60%">
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h3>Manutenzione, routine e strumenti</h3>
      Windows Update, aggiornamenti delle app tramite winget, scansioni di Defender, driver grafico, pulizia con le dimensioni mostrate per prime e Diagnostica di sistema. **Routine 2.0** (wizard in 4 passi, modelli, pianificazioni, trigger di avvio e app, avanzamento in tempo reale), **Azioni personalizzate 2.0** e **Command Palette (`Ctrl+K`)**.<br><br>
      <img src="site/media/tools.webp" alt="Windows Update e l'elenco della pulizia con le dimensioni" width="100%">
    </td>
    <td valign="top">
      <h3>Alimentazione, file, app, agenti</h3>
      Spegnimento, riavvio, sospensione e blocco, anche con timer; Wake-on-LAN guidato; modalità Fuori casa. File con anteprime e caricamenti. App, menu Start, programmi all'avvio, media e registro eventi ricercabile. Sessioni di Claude Code con approvazioni dal telefono, Codex / Gemini CLI / Aider / agenti personalizzati e terminale web (PowerShell, CMD, WSL).<br><br>
      <img src="site/media/power.webp" alt="Azioni di alimentazione su un telefono" width="48%"> <img src="site/media/ai.webp" alt="Agenti AI su un telefono" width="48%">
    </td>
  </tr>
</table>

L'interfaccia è in inglese, con l'italiano disponibile in Impostazioni. È una PWA installabile che funziona in verticale e in orizzontale, su tablet e in qualsiasi browser desktop, con tema scuro o chiaro.

## Server Model Context Protocol (MCP)

PC Control Center include un **server Model Context Protocol (MCP)** nativo su `stdio` (`pcc mcp`, JSON-RPC 2.0, protocollo `2024-11-05`, in [`src/Pcc/Agents/McpServer.cs`](src/Pcc/Agents/McpServer.cs)) e una CLI JSON deterministica (`pcc ctl`, [`src/Pcc/Agents/ControlCli.cs`](src/Pcc/Agents/ControlCli.cs)).

Client AI come **Claude Desktop**, **Cursor**, **VS Code** e **Antigravity** possono collegarsi in locale per leggere i sensori hardware, catturare screenshot del desktop, avviare o portare in primo piano app, controllare media e volume, eseguire routine e gestire l'alimentazione senza alcun relay cloud.

### Configurazione rapida

1. Apri **Impostazioni → Agenti AI e MCP** (oppure esegui `pcc token create <nome> --scopes read,control --save`) per creare un token locale (`pcc_ag_...`).
2. Aggiungi il server MCP alla configurazione del client (es. `claude_desktop_config.json`, `.cursor/mcp.json`, o `~/.gemini/config/mcp_config.json`):

```json
{
  "mcpServers": {
    "pc-control-center": {
      "command": "C:\\Program Files\\PC Control Center\\pcc.exe",
      "args": ["mcp"],
      "env": {
        "PCC_TOKEN": "pcc_ag_IL_TUO_TOKEN"
      }
    }
  }
}
```

### Strumenti MCP esposti (15)

| Strumento | Scope | Descrizione |
|---|---|---|
| `pc_status` | `read` | CPU, GPU, RAM, dischi, rete, temperature, uptime, finestra attiva, modalità pausa e opzioni di alimentazione. |
| `pc_screenshot` | `read` | Screenshot JPEG live del desktop restituito come immagine MCP per verifica visiva. |
| `system_diagnostics` | `read` | Diagnostica del servizio: versione, uptime, memoria/thread/handle, stato helper, dimensione database, stream attivi e motore sensori. |
| `processes_list` | `read` | Processi Windows ordinati per CPU e memoria (filtri opzionali `query` e `limit`). |
| `apps_list` | `read` | App avviabili dal menu Start (filtro opzionale `query`). |
| `apps_launch` | `control` | Avvia un'app dal menu Start per ID o nome e verifica la comparsa della finestra. |
| `windows_list` | `read` | Finestre desktop aperte con handle numerico, titolo e processo. |
| `windows_focus` | `control` | Porta in primo piano una finestra aperta per `handle` o titolo. |
| `windows_close` | `control` | Chiude in modo pulito (`WM_CLOSE`) una finestra desktop per `handle` o titolo e ne verifica la chiusura. |
| `media_control` | `control` | Legge o controlla la riproduzione multimediale di Windows (`status`, `play`, `pause`, `toggle`, `next`, `prev`). |
| `volume_control` | `control` | Legge o imposta il volume principale (`level` 0–100) e lo stato `muted`. |
| `routines_list` | `read` | Elenca le routine salvate con ID, nome, pianificazione e passi. |
| `routines_run` | `control` | Esegue una routine salvata per ID o nome (`wait: true` opzionale). |
| `power_action` | `control` / `danger` | Gestisce l'alimentazione (`lock`, `sleep`, `hibernate`, `restart`, `shutdown`, `cancel`). `shutdown`/`restart` usano `dryRun: true` di default salvo `dryRun: false` esplicito. |
| `mode_set` | `control` | Imposta PC Control Center in modalità `active` o `paused`. |

### Confini di sicurezza MCP

- I token Bearer con scope (`read`, `control`, `danger`) sono accettati **esclusivamente su loopback `127.0.0.1`** senza header proxy e non attraversano mai Tailscale.
- I token agente non possono modificare password, 2FA, impostazioni o altri token.
- Consulta [`docs/AGENT_SKILL.md`](docs/AGENT_SKILL.md) per il protocollo consigliato `Observe → Act → Verify`.

## Come funziona

```mermaid
flowchart LR
  P["Telefono, tablet o browser<br/>(la PWA)"] -- "HTTPS dentro la tua tailnet<br/>WireGuard, end to end" --> T["Tailscale sul PC<br/>tailscale serve"]
  T --> S["servizio pcc.exe<br/>solo 127.0.0.1:47100"]
  P -. "video e input del desktop remoto<br/>WebRTC su UDP, solo indirizzi della tailnet" .-> L["pcc-link.exe"]
  L --- S
  S --- H["Helper nelle sessioni utente e console<br/>app, file, cattura, input, audio"]
```

Niente resta in ascolto sul router o su Internet, e non esiste alcun server di PC Control Center. L'unica richiesta in uscita propria è il controllo giornaliero degli aggiornamenti su GitHub.

## Come si confronta

| | PC Control Center | TeamViewer, AnyDesk | Chrome Remote Desktop | RustDesk | Unified Remote | KDE Connect |
|---|---|---|---|---|---|---|
| Sul telefono | browser, niente da installare | app | app | app | app | app |
| Vedere e controllare lo schermo | sì | sì | sì | sì | versione a pagamento | non indicato (mouse e tastiera remoti) |
| Dove passa il traffico | solo la tua rete Tailscale | lo instradano i server del produttore | lo instradano i server di Google | relay pubblico o un tuo server | la tua rete locale | la tua rete locale |
| Account | Tailscale (gratuito) | account del produttore | account Google | nessuno | non dichiarato | nessuno, i dispositivi si abbinano |
| Sensori hardware e storico | integrati | componente a pagamento (TeamViewer) | non indicato | non indicato | non indicato | non indicato |
| Telefono come dispositivo del PC (2° schermo, webcam, mic) | integrato | non indicato | non indicato | non indicato | non indicato | non indicato |
| Routine, manutenzione e alimentazione | integrati (wizard, pianificazioni, trigger app) | tramite schermo; wake/riavvio su alcuni piani | tramite schermo | tramite schermo | telecomandi alimentazione/wake | comandi personalizzati |
| Server AI / MCP nativo e CLI JSON | integrati (`pcc mcp`, 15 strumenti, solo loopback) | non indicato | non indicato | non indicato | non indicato | non indicato |
| Codice sorgente | aperto (MIT) | chiuso | chiuso | aperto (AGPL-3.0) | chiuso | aperto (GPL) |
| Gratuito | casa e lavoro | solo uso personale, non commerciale | sì | sì | versione base | sì |
| Computer controllabili | Windows 10/11 | Windows, macOS, Linux | Windows, macOS, Linux | Windows, macOS, Linux | Windows, macOS, Linux | Linux, Windows, macOS |

Verificato sul sito di ciascun produttore a dicembre 2026; «non indicato» significa che lì non abbiamo trovato questa funzione. Scegli un altro strumento se ti serve assistere il computer di altre persone, controllare un Mac o un Linux, trasmettere giochi con la latenza più bassa (Sunshine e Moonlight sono fatti per questo) o un prodotto commerciale completamente supportato. PC Control Center è un progetto di una sola persona, per il tuo PC.

## Requisiti

| | Minimi | Consigliati |
|---|---|---|
| Windows | 10 versione 2004, x64 | 11, x64 |
| Memoria | 4 GB | 8 GB |
| Disco | 250 MB | 500 MB |
| Grafica | qualsiasi | GPU con encoder H.264 hardware (NVIDIA, AMD, Intel) per un desktop remoto fluido |
| Accesso dal telefono | [Tailscale](https://tailscale.com/download) su PC e telefono, stesso account, certificati HTTPS attivi | uguale |
| Finestra sul PC | – (si usa il browser) | Microsoft Edge WebView2 Runtime (già presente in Windows 11) |

Non serve altro: il runtime .NET è incluso nel programma.

Facoltativi, per singole funzioni:

| Funzione | Cosa serve sul PC |
|---|---|
| Telefono come secondo schermo | [Parsec Virtual Display Driver](https://github.com/nomi-san/parsec-vdd) (`winget install Parsec.ParsecVDD`) |
| Telefono come microfono del PC | [VB-CABLE](https://vb-audio.com/Cable/) |
| Telefono come webcam | Windows 11 (l'API della webcam virtuale non è in Windows 10) |
| Temperature e ventole su alcune schede | HWiNFO con «Shared Memory Support» |

## Installazione

| Download | Ideale per | Link diretto |
|---|---|---|
| **Installer Windows** (`~70 MB`) | Uso quotidiano: servizio Windows, schermata di blocco e UAC, avvio automatico, aggiornamenti firmati | **[Scarica Setup `.exe`](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** |
| **ZIP Portable** (`~70 MB`) | Provarlo senza installazione (senza servizio, senza cattura UAC/schermata di blocco) | **[Scarica Portable `.zip`](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** |

1. Apri **[Releases](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** e scarica `PCControlCenter-Setup-<version>.exe`.
2. Avvialo. Windows chiede i permessi di amministratore (il programma funziona come servizio di Windows).
3. Le caselle facoltative installano Tailscale e WebView2 se mancano (dalle fonti ufficiali di winget).
4. Alla fine il browser apre `http://127.0.0.1:47100`. Inserisci il codice di configurazione mostrato dall'icona di PC Control Center nell'area di notifica, poi scegli una password.
5. Dal telefono: Impostazioni › Accesso dal telefono mostra l'indirizzo da aprire tramite Tailscale. Aggiungilo alla schermata Home.

L'installer non è ancora firmato: SmartScreen mostra «PC protetto da Windows». Scegli **Ulteriori informazioni › Esegui comunque**. Smart App Control blocca del tutto i programmi non firmati: su quei PC va disattivato per installare.

Avviarlo di nuovo ripara o aggiorna l'installazione: non crea mai una seconda copia.

### Versione portable

`PCControlCenter-Portable-<version>.zip`: estrailo dove vuoi e avvia `pcc.exe`. Una finestra mostra l'indirizzo e il codice di configurazione, e il browser si apre. I dati restano nella cartella `data` accanto a `pcc.exe`, quindi l'intera cartella si può spostare su un altro PC.

Limiti, perché manca il servizio di Windows: si ferma quando chiudi la sua finestra e non parte con Windows; il desktop remoto non vede la schermata di blocco né le richieste UAC; alcuni sensori e strumenti di sistema richiedono di avviare `pcc.exe` come amministratore; niente aggiornamenti dall'app. Il servizio non si può mai installare da una cartella portable (un servizio SYSTEM deve partire da una cartella modificabile solo dagli amministratori).

### Aggiornamenti

La versione installata controlla GitHub una volta al giorno. **Impostazioni › Aggiornamenti** mostra la nuova versione con le note; **Installa** chiede la password, scarica l'installer, lo confronta con `SHA256SUMS.txt` della release, la cui firma deve corrispondere alla chiave di rilascio del progetto, e lo avvia. La connessione cade per circa un minuto.

Impostazioni, password e storico restano. Prima di aggiornare, l'installer salva la versione attuale e il suo database; se la nuova versione non parte, li ripristina e l'app lo segnala. Scaricare il setup più recente da Releases e avviarlo fa lo stesso.

### Disinstallazione

Impostazioni di Windows › App › PC Control Center › Disinstalla. Rimuove il servizio, i suoi processi, la voce nel menu Start e i file del programma. Poi chiede se eliminare anche impostazioni, password e storico: **No** (la scelta predefinita) li conserva per una reinstallazione.

Disinstallazione silenziosa: `unins000.exe /VERYSILENT` conserva i dati; con `/PURGE` li elimina.

### Dove si trovano i file

| Cosa | Dove |
|---|---|
| Programma | `C:\Program Files\PC Control Center` |
| Impostazioni, hash della password, storico, log degli aggiornamenti | `C:\ProgramData\PCControlCenter` (leggibile solo da SYSTEM e dagli amministratori) |
| Dati del browser della finestra sul PC | `%LOCALAPPDATA%\PCControlCenter` |
| Portable | la cartella `data` accanto a `pcc.exe` |

## Sicurezza

- Il servizio ascolta solo su `127.0.0.1:47100`; gli altri dispositivi lo raggiungono tramite `tailscale serve` sulla tua tailnet privata. Mentre è aperta una sessione di desktop remoto, `pcc-link.exe` riceve anche UDP, solo sugli indirizzi Tailscale del PC; una regola del firewall lo consente, solo dagli indirizzi della tailnet. Non si apre nulla sul router né verso Internet.
- Password (PBKDF2), verifica in due passaggi facoltativa con codici di recupero, blocco dopo ripetuti tentativi falliti; le azioni delicate (alimentazione, disinstallazioni, eliminazioni definitive, terminale e agenti, desktop remoto, scrittura di file) chiedono di nuovo la password.
- I dispositivi connessi sono elencati e si possono revocare; l'icona nell'area di notifica blocca ogni accesso remoto con un clic; compare un avviso se Tailscale Funnel potrebbe esporre la pagina.
- Le release sono compilate da GitHub Actions a partire da questo repository, con `SHA256SUMS.txt` e [attestazione di provenienza](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations): `gh attestation verify PCControlCenter-Setup-<version>.exe --repo ilgrandeg1anfi1-hue/pc-control-center`.
- Segnalare una vulnerabilità: [SECURITY.md](SECURITY.md).

## Privacy

- Non viene inviata a nessuno telemetria, analisi o segnalazione di crash. L'unica richiesta in uscita propria è il controllo giornaliero degli aggiornamenti tramite l'API di GitHub (le release di questo repository).
- Storico delle metriche, eventi e impostazioni restano in `C:\ProgramData\PCControlCenter` sul PC.
- Aprire la webcam del PC, il desktop remoto o i dispositivi del telefono mostra un avviso sul PC e viene registrato nello storico eventi dell'app.
- Audio, video e la fotocamera del telefono viaggiano tra i tuoi dispositivi dentro la tua tailnet; non vengono registrati.

## FAQ

<details><summary><b>Perché mi serve Tailscale?</b></summary>

Collega il telefono al PC in modo privato, senza aprire porte sul router, sia sul Wi-Fi di casa sia con i dati mobili. Basta un account personale gratuito; usa lo stesso sul PC e sul telefono.
</details>

<details><summary><b>Il telefono ha bisogno di un'app?</b></summary>

No. Qualsiasi browser moderno su iPhone o Android lo apre; aggiungilo alla schermata Home e gira a schermo intero.
</details>

<details><summary><b>Quanti dati usa il desktop remoto?</b></summary>

A 720p, circa da 1 a 1,5 GB all'ora. La qualità si adatta alla rete.
</details>

<details><summary><b>Cosa non mostra il desktop remoto?</b></summary>

I video protetti da DRM appaiono neri e alcuni giochi in schermo intero esclusivo non si possono catturare. Con più monitor scegli quale vedere.
</details>

<details><summary><b>Qualcosa da sapere su iPhone?</b></summary>

Il suono parte dopo un tocco e si ferma quando lo schermo si blocca o cambi app. Aggiungi la pagina alla schermata Home così il desktop gira a schermo intero.
</details>

## Risoluzione dei problemi

| Problema | Cosa fare |
|---|---|
| «PC protetto da Windows» | Ulteriori informazioni › Esegui comunque (l'installer non è firmato). |
| Il setup dice che la porta 47100 è in uso | La usa un altro programma. Trovalo con `netstat -ano \| findstr :47100` (ultima colonna = ID del processo), chiudilo e avvia di nuovo il setup. |
| La pagina `http://127.0.0.1:47100` non si apre | In Servizi, PC Control Center deve essere *In esecuzione*. Se non parte, avvia di nuovo il setup. L'errore è in Visualizzatore eventi › Registri di Windows › Applicazione, oppure lo stampa `pcc.exe install` da un prompt dei comandi come amministratore nella cartella del programma. |
| Codice di configurazione perso | Icona nell'area di notifica › Setup code, oppure da amministratore: `"C:\Program Files\PC Control Center\pcc.exe" setup-code`. |
| Password dimenticata | Icona nell'area di notifica › Reset password (chiede i permessi di amministratore; disattiva anche la verifica in due passaggi). |
| Il telefono non raggiunge il PC | Tailscale con lo stesso account su entrambi, certificati HTTPS attivi nella console di amministrazione di Tailscale, poi Impostazioni › Accesso dal telefono › Pubblica. |
| Mancano temperature o ventole | Installa HWiNFO con «Shared Memory Support», oppure avvia la versione portable come amministratore. |
| La finestra si apre nel browser | Installa WebView2 Runtime (opzione del setup, oppure `winget install Microsoft.EdgeWebView2Runtime`). |
| Un aggiornamento non è riuscito | La versione precedente torna da sola. Dettagli in `C:\ProgramData\PCControlCenter\updates\update.log`; scarica il setup da Releases e avvialo. |

Domande e bug: [Issues](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/issues).

## Roadmap

Ciò che si sa venire dopo, dai punti aperti del [changelog](CHANGELOG.md). Non sono promesse né date.

- [ ] Testare il microfono, la pagina della webcam e il secondo schermo della 0.9 su un vero iPhone e un vero telefono Android (finora verificato solo su un telefono emulato)
- [ ] Posizionamento del secondo schermo con più monitor fisici (coperto solo da test unitari)
- [ ] Un installer firmato digitalmente, così SmartScreen smette di avvisare
- [ ] Altre lingue dell'interfaccia (ognuna è un solo file di dizionario in `web/src/lib/locales/`)

## Compilazione

Servono .NET 10 SDK, Node 22.12+ (23.6+ per `tests/context.test.mjs`, che importa TypeScript direttamente), Go (versione in `src/link/go.mod`) per il sidecar WebRTC `pcc-link.exe`, [Zig](https://ziglang.org/) per la webcam virtuale `pcc-cam.dll` (`installer/build-cam.ps1`) e Inno Setup 6.

```bash
cd web && npm ci && npm run build   # frontend -> src/Pcc/wwwroot
cd src/Pcc && dotnet build          # backend
pwsh installer/build.ps1            # test + pubblicazione single-file + installer + zip portable + SHA256SUMS.txt in dist-installer/
```

Istanza di sviluppo sulla porta 47199 con dati di prova, eliminabili:

```bash
source tests/dev.sh && start fresh
api $B/api/metrics
stop
```

## Architettura

Un unico eseguibile, `pcc.exe`, gira in più ruoli:

- `service`: servizio di Windows (LocalSystem), Kestrel su `127.0.0.1:47100`, autenticazione, monitoraggio, alimentazione, strumenti di sistema, aggiornamenti
- `user`: helper nella sessione dell'utente connesso (app, file, media, terminale, area di notifica)
- `desktop`: helper SYSTEM nella sessione console (cattura, input, audio, desktop sicuro)
- `run`: tutto in un unico processo come utente corrente (sviluppo e versione portable)

Gli helper ascoltano su named pipe riservate a SYSTEM. `pcc-link.exe` (Go) trasporta il desktop remoto via WebRTC. Il frontend è Svelte 5 + Vite in `web/`; il sito è HTML statico in `site/`, pubblicato dal workflow Pages.

## Test

| Cosa | Comando |
|---|---|
| Unit | `cd src/Pcc.Tests && dotnet test` |
| Tipi del frontend | `cd web && npm run check` |
| UI (Playwright) | `node tests/ui/<monitor\|remote\|system\|files\|agents\|totp>.mjs <base> <shots-dir>` |
| Installer (come amministratore) | `pwsh installer/test-install.ps1` (aggiornamento, ripristino, disinstallazione, reinstallazione; conserva i dati) |
| Servizio installato | `bash tests/integration/service.sh -` |
| Sicurezza | `bash tests/integration/security.sh` |

## Rilascio

1. Imposta la nuova versione in `src/Pcc/Pcc.csproj`, `web/package.json` (e `npm install --package-lock-only`), `site/index.html`, `site/it/index.html` e `.github/ISSUE_TEMPLATE/bug.yml` (la CI controlla che coincidano).
2. Aggiungi una sezione `## <version> (<date>)` in cima a `CHANGELOG.md`: diventa le note della release.
3. Fai commit, push su `main` e attendi la CI.
4. `git tag v<version> && git push origin v<version>`.

Il workflow **Release** compila, prova l'installer su un runner Windows pulito (aggiornamento dall'ultima release, ripristino dopo un aggiornamento fallito, disinstallazione, purge, portable) e crea una bozza di release con l'installer, lo zip portable e `SHA256SUMS.txt`, pronta per la firma offline ([docs/SIGNING.md](docs/SIGNING.md)) prima della pubblicazione. Le copie installate vedono una release pubblicata entro un giorno. Avvia il workflow a mano (Actions › Release › Run workflow) per compilare e provare senza pubblicare.

## Contribuire

Segnalazioni di bug e idee: [Issues](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/issues) (i modelli chiedono la versione e i passaggi). Le pull request sono benvenute; tienile piccole, esegui i test unitari e `npm run check`, e descrivi come hai provato su un PC reale. I problemi di sicurezza passano da [SECURITY.md](SECURITY.md), non dalle issue pubbliche.

## Licenza

MIT. Componenti di terze parti e relative licenze: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Non affiliato a Microsoft, Tailscale, Anthropic né agli altri prodotti citati qui.
