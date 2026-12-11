# PC Control Center

**Il tuo PC resta a casa. Tu no.** Controlla un PC Windows dal browser del telefono attraverso la tua rete Tailscale. Nessuna porta aperta, nessun account cloud.

[![Scarica per Windows](https://img.shields.io/github/v/release/ilgrandeg1anfi1-hue/pc-control-center?label=Scarica%20per%20Windows&style=for-the-badge)](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)

[English](README.md) · **Italiano** · [Pagina del progetto](https://ilgrandeg1anfi1-hue.github.io/pc-control-center/it/) · [Guida](docs/GUIDA.md)

- Desktop remoto: video H.264, audio Opus, appunti condivisi, barra scorciatoie, touch, tastiera, schermata di blocco e UAC
- Il telefono come microfono, altoparlante, webcam o secondo schermo del PC
- Webcam, con un avviso sul PC finché è aperta
- Monitoraggio in tempo reale: CPU, GPU, memoria, dischi, rete, temperature, processi
- Routine: sequenze di passi con un tocco, programmate o all'avvio
- App, file, alimentazione, Windows Update, pulizia, scansioni di Defender
- Terminale web e sessioni di agenti AI con approvazioni dal telefono

L'interfaccia è in inglese; l'italiano si sceglie in Impostazioni → Aspetto → Lingua.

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

## Installazione

1. Apri **[Releases](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** e scarica `PCControlCenter-Setup-<versione>.exe`.
2. Avvialo. Windows chiede i permessi di amministratore (il programma funziona come servizio di Windows).
3. Le caselle facoltative installano Tailscale e WebView2 se mancano (dalle fonti ufficiali di winget).
4. Alla fine il browser apre `http://127.0.0.1:47100`. Inserisci il codice di configurazione mostrato dall'icona di PC Control Center nell'area di notifica e scegli una password.
5. Dal telefono: Impostazioni › Accesso dal telefono mostra l'indirizzo da aprire tramite Tailscale.

L'installer non è ancora firmato: SmartScreen mostra "PC protetto da Windows". Scegli **Ulteriori informazioni › Esegui comunque**. Smart App Control blocca del tutto i programmi non firmati: su quei PC va disattivato per installare.

Avviarlo di nuovo ripara o aggiorna l'installazione: non crea mai una seconda copia.

## Versione portable

`PCControlCenter-Portable-<versione>.zip`: estrailo dove vuoi e avvia `pcc.exe`. Una finestra mostra l'indirizzo e il codice di configurazione, e il browser si apre da solo. I dati stanno nella cartella `data` accanto a `pcc.exe`: spostando la cartella intera li porti su un altro PC.

Limiti, perché manca il servizio di Windows: si ferma quando chiudi la sua finestra e non parte con Windows; il desktop remoto non vede la schermata di blocco né le richieste UAC; alcuni sensori e strumenti di sistema richiedono di avviare `pcc.exe` come amministratore; niente aggiornamenti dall'app. Il servizio non si può mai installare da una cartella portable (un servizio SYSTEM deve partire da una cartella modificabile solo dagli amministratori).

## Aggiornamenti

La versione installata controlla GitHub una volta al giorno. **Impostazioni › Aggiornamenti** mostra la nuova versione con le note; **Installa** chiede la password, scarica l'installer, lo confronta con `SHA256SUMS.txt` della release e lo avvia. La connessione cade per circa un minuto.

Impostazioni, password e storico restano. Prima di aggiornare l'installer salva la versione attuale e il suo database; se la nuova versione non parte li rimette a posto e l'app lo segnala. Scaricare il setup più recente da Releases e avviarlo fa lo stesso.

## Disinstallazione

Impostazioni di Windows › App › PC Control Center › Disinstalla. Rimuove il servizio, i suoi processi, la voce nel menu Start e i file del programma. Poi chiede se eliminare anche impostazioni, password e storico: **No** (la scelta predefinita) li conserva per una reinstallazione.

Disinstallazione silenziosa: `unins000.exe /VERYSILENT` conserva i dati; con `/PURGE` li elimina.

## Dove si trovano i file

| Cosa | Dove |
|---|---|
| Programma | `C:\Program Files\PC Control Center` |
| Impostazioni, hash della password, storico, log degli aggiornamenti | `C:\ProgramData\PCControlCenter` (leggibile solo da SYSTEM e amministratori) |
| Dati del browser della finestra sul PC | `%LOCALAPPDATA%\PCControlCenter` |
| Portable | cartella `data` accanto a `pcc.exe` |

## Sicurezza

- Il servizio ascolta solo su `127.0.0.1:47100`; gli altri dispositivi lo raggiungono con `tailscale serve` nella tua tailnet privata. Durante una sessione di desktop remoto `pcc-link.exe` riceve anche UDP, solo sugli indirizzi Tailscale del PC; una regola firewall lo permette, solo dagli indirizzi della tailnet. Niente viene aperto sul router o verso Internet.
- Password (PBKDF2), verifica in due passaggi facoltativa, blocco dopo troppi tentativi; le azioni delicate chiedono di nuovo la password.
- Le release sono compilate da GitHub Actions a partire da questo repository, con `SHA256SUMS.txt` e [attestazione di provenienza](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations): `gh attestation verify PCControlCenter-Setup-<versione>.exe --repo ilgrandeg1anfi1-hue/pc-control-center`.
- Segnalare una vulnerabilità: [SECURITY.md](SECURITY.md).

## Risoluzione dei problemi

| Problema | Cosa fare |
|---|---|
| "PC protetto da Windows" | Ulteriori informazioni › Esegui comunque (l'installer non è firmato). |
| Il setup dice che la porta 47100 è occupata | La usa un altro programma. Trovalo con `netstat -ano \| findstr :47100` (ultima colonna = id del processo), chiudilo e riavvia il setup. |
| La pagina `http://127.0.0.1:47100` non si apre | In Servizi, PC Control Center deve essere *In esecuzione*. Se non parte, riavvia il setup. L'errore è nel Visualizzatore eventi › Registri di Windows › Applicazione, oppure lo stampa `pcc.exe install` da un prompt amministratore nella cartella del programma. |
| Codice di configurazione perso | Icona nell'area di notifica › Codice di configurazione, oppure da amministratore: `"C:\Program Files\PC Control Center\pcc.exe" setup-code`. |
| Password dimenticata | Icona nell'area di notifica › Reimposta password (chiede i permessi di amministratore; disattiva anche la verifica in due passaggi). |
| Il telefono non raggiunge il PC | Tailscale con lo stesso account su entrambi, certificati HTTPS attivi nella console di Tailscale, poi Impostazioni › Accesso dal telefono › Pubblica. |
| Mancano temperature o ventole | Installa HWiNFO con "Shared Memory Support", oppure avvia la portable come amministratore. |
| La finestra si apre nel browser | Installa WebView2 Runtime (opzione del setup, oppure `winget install Microsoft.EdgeWebView2Runtime`). |
| Un aggiornamento non è riuscito | La versione precedente torna da sola. Dettagli in `C:\ProgramData\PCControlCenter\updates\update.log`; scarica il setup da Releases e avvialo. |

Domande e bug: [Issues](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/issues).

## Compilazione e rilascio

Compilazione, test, procedura di rilascio e architettura sono descritti nel [README in inglese](README.md#build). In breve, per pubblicare una versione: aggiorna la versione nei file indicati, aggiungi la sezione in `CHANGELOG.md`, fai push su `main`, poi `git tag v<versione> && git push origin v<versione>`: GitHub Actions compila, prova l'installer su un Windows pulito e pubblica la release.

## Licenza

MIT
