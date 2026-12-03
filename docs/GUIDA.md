# PC Control Center — Guida

Controlla questo PC dal telefono o da un altro computer, tramite browser: desktop remoto, monitoraggio, app, file, strumenti, agenti AI e alimentazione. Funziona solo sulla tua rete privata Tailscale: nessuna porta aperta su Internet.

Requisiti: Windows 10 2004 o successivo (x64), un account Tailscale gratuito, Tailscale installato sul PC e sul telefono con lo stesso account.

## Installazione
1. Esegui `PCControlCenter-Setup-<versione>.exe` e conferma la richiesta di amministratore. L'installer copia il programma in `C:\Program Files\PC Control Center` e avvia il servizio **PC Control Center**, che parte con Windows.
2. Al termine si apre `http://127.0.0.1:47100`. Il **codice di configurazione** è nell'icona PC Control Center nell'area di notifica (in basso a destra).
3. Inserisci il codice e scegli una password (almeno 10 caratteri). Il wizard finisce sulla verifica in due passaggi (facoltativa, vedi sotto).

L'installer non è firmato digitalmente: Windows SmartScreen mostra un avviso ("Ulteriori informazioni" → "Esegui comunque"). Sui PC con **Smart App Control** attivo il programma non parte finché non viene firmato.

## Accesso dal telefono (Tailscale)
In **Impostazioni → Accesso dal telefono** c'è la lista di controllo:
1. **Tailscale connesso** sul PC.
2. **Certificati HTTPS** attivi: console di Tailscale → DNS → HTTPS Certificates (una volta sola per l'account). Servono al desktop remoto, che nel browser funziona solo in HTTPS. Il nome del PC finisce nei registri pubblici dei certificati (Certificate Transparency): se è un nome personale, cambialo prima in Tailscale.
3. **Pubblica** la pagina sulla rete Tailscale (equivale a `tailscale serve --bg 47100`). La vedono solo i tuoi dispositivi Tailscale, mai Internet.
4. Sul telefono apri l'indirizzo `https://<nome-pc>.<tailnet>.ts.net` mostrato e aggiungilo alla schermata Home (iPhone: Condividi → Aggiungi alla schermata Home). Così il desktop remoto va a schermo intero.

La riga **Questo dispositivo** indica se il telefono raggiunge il PC direttamente o tramite un relay. Con il relay (frequente sulla rete mobile) il desktop remoto è più lento: abilitare UPnP sul router di casa di solito rende la connessione diretta.

## Sicurezza
- Accesso con password; dopo 30 minuti di inattività (configurabile) e comunque dopo 12 ore serve un nuovo login. Il cookie non sopravvive alla chiusura del browser.
- Le azioni delicate chiedono di nuovo la password: alimentazione, disinstallazioni, eliminazione definitiva di file, azioni personalizzate, progetti degli agenti, modifiche alla sicurezza.
- **Verifica in due passaggi (consigliata)**: Impostazioni → Verifica in due passaggi → Attiva. Inquadra il QR con l'app di autenticazione (Password di iPhone, Google Authenticator, 1Password…) oppure, dal telefono, tocca "Aggiungi direttamente". Conserva gli 8 **codici di recupero**: ciascuno vale una volta se perdi il telefono.
- Troppi tentativi errati bloccano temporaneamente l'accesso e generano una notifica.
- **Password dimenticata**: dal PC, icona nell'area di notifica → Reimposta password (richiede l'amministratore). Disattiva anche la verifica in due passaggi e mostra un nuovo codice di configurazione.
- **Pausa**: icona nell'area di notifica → Metti in pausa l'accesso remoto (15 minuti, 1 ora o fino alla riattivazione). Le sessioni aperte si chiudono subito.
- Il file manager non modifica Windows, Programmi, i profili di altri utenti e i dati del servizio (protezione disattivabile in Impostazioni → File).

## Funzioni
- **Dashboard e Monitoraggio**: CPU, GPU, memoria, dischi, rete, temperature, processi, storico e avvisi. Le temperature della CPU arrivano da HWiNFO (se condivide i sensori) o da LibreHardwareMonitor.
- **Desktop remoto**: video H.264 (NVENC se disponibile), audio, tastiera, mouse e touch, Ctrl+Alt+Canc, schermata di blocco e richieste UAC, volume, risoluzione (con ritorno automatico dopo 15 secondi se non confermi).
- **App**: finestre aperte, avvio dal menu Start, app installate e disinstallazione, aggiornamenti winget, programmi all'avvio, controlli multimediali, collegamenti a Discord.
- **File**: sfoglia, anteprime, caricamento e download, rinomina, copia e sposta, cestino.
- **Strumenti**: pulizia di file temporanei e cache degli shader con anteprima della dimensione, stato dell'antivirus e analisi di Microsoft Defender, driver della scheda video, azioni personalizzate, cronologia delle attività con output in tempo reale.
- **Agenti AI**: sessioni di Claude Code con le richieste di permesso approvate dal telefono, progetti con profilo (chiede sempre / legge da solo / legge e modifica / fa tutto), cronologia e ripresa delle sessioni. **Terminale** web (PowerShell, Prompt dei comandi, WSL, CLI interattive) che resta attivo se chiudi la pagina.
- **Alimentazione**: spegnimento e riavvio (anche programmati), sospensione, ibernazione se abilitata, blocco.

## Accensione da remoto (Wake-on-LAN)
Un PC spento non può ricevere comandi: serve un dispositivo sempre acceso nella stessa rete. Alimentazione → Accensione da remoto riporta l'indirizzo MAC e lo stato della scheda di rete. Da fare una volta:
1. **BIOS/UEFI**: abilita "Power On By PCI-E" (o "Wake on LAN") e disattiva ErP/EuP, che toglie corrente alla scheda di rete da spento.
2. **Windows**: lascia attivo "Magic Packet" nelle proprietà avanzate della scheda di rete. L'avvio rapido di Windows può impedire il risveglio da spento: la pagina segnala se è attivo.
3. **Router**: usa la funzione Wake-on-LAN del router (se c'è) indicando il MAC del PC, oppure un'app WoL su un dispositivo sempre acceso nella LAN.

## Disinstallazione
Impostazioni di Windows → App → PC Control Center → Disinstalla. Viene chiesto se eliminare anche impostazioni, password e storico (`C:\ProgramData\PCControlCenter`); rispondendo No restano per una reinstallazione. La disinstallazione ripristina il criterio di Windows modificato per Ctrl+Alt+Canc.

## Limiti noti
- Un solo monitor; solo x64.
- Contenuti protetti da DRM appaiono neri; alcuni giochi a schermo intero esclusivo possono non essere catturati.
- iPhone: l'audio parte dopo un tocco e si interrompe con lo schermo bloccato o l'app in background.
- Consumo dati del desktop remoto: circa 1–1,5 GB/ora a 720p.
- Agenti: è integrato Claude Code. Altre CLI (Codex, Gemini, Aider…) si usano dal Terminale o come azione personalizzata con `{input}`.
- Le approvazioni di Claude Code usano il protocollo dell'Agent SDK, non documentato come API della CLI: un aggiornamento di Claude Code potrebbe richiedere un adeguamento.
