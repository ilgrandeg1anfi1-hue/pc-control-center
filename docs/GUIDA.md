# PC Control Center — Guida

Controlla questo PC dal telefono o da un altro computer, tramite browser: desktop remoto, monitoraggio, app, file, strumenti, agenti AI e alimentazione. Funziona solo sulla tua rete privata Tailscale: nessuna porta aperta su Internet.

Requisiti: Windows 10 2004 o successivo (x64), un account Tailscale gratuito, Tailscale installato sul PC e sul telefono con lo stesso account.

L'interfaccia è in inglese; per averla in italiano: Settings → Appearance → Language → Italiano. Questa guida usa i nomi dell'interfaccia in italiano.

## Installazione
1. Esegui `PCControlCenter-Setup-<versione>.exe` e conferma la richiesta di amministratore. L'installer copia il programma in `C:\Program Files\PC Control Center` e avvia il servizio **PC Control Center**. Opzioni: "Avvia con Windows" (consigliato, modificabile poi in Impostazioni → Avvio) e, solo se mancano, Tailscale e WebView2 Runtime, installati con winget dalle fonti ufficiali solo se li spunti. Il software già presente non viene toccato. L'ultima pagina riassume cosa è fatto e cosa resta da fare a mano.
2. Al termine si apre `http://127.0.0.1:47100`. Il **codice di configurazione** è nell'icona PC Control Center nell'area di notifica (in basso a destra).
3. Inserisci il codice e scegli una password (almeno 10 caratteri). Il wizard finisce sulla verifica in due passaggi (facoltativa, vedi sotto).

L'installer non è firmato digitalmente: Windows SmartScreen mostra un avviso ("Ulteriori informazioni" → "Esegui comunque"). Sui PC con **Smart App Control** attivo il programma non parte finché non viene firmato.

## Accesso dal telefono (Tailscale)
In **Impostazioni → Accesso dal telefono** c'è la lista di controllo:
1. **Tailscale connesso** sul PC.
2. **Certificati HTTPS** attivi: console di Tailscale → DNS → HTTPS Certificates (una volta sola per l'account). Servono al desktop remoto, che nel browser funziona solo in HTTPS. Il nome del PC finisce nei registri pubblici dei certificati (Certificate Transparency): se è un nome personale, cambialo prima in Tailscale.
3. **Pubblica** la pagina sulla rete Tailscale (equivale a `tailscale serve --bg 47100`). La vedono solo i tuoi dispositivi Tailscale, mai Internet.
4. Sul telefono apri l'indirizzo `https://<nome-pc>.<tailnet>.ts.net` mostrato e aggiungilo alla schermata Home (iPhone: Condividi → Aggiungi alla schermata Home). Così il desktop remoto va a schermo intero.

La riga **Questo dispositivo** indica se il telefono raggiunge il PC direttamente o tramite un relay. Con il relay (frequente sulla rete mobile) il desktop remoto è più lento: se resta su relay, inoltrare sul router di casa la porta UDP 41641 verso questo PC (è la porta cifrata di Tailscale) può rendere la connessione diretta. Meglio di UPnP, che lascia aprire porte a qualunque programma del PC.

Il desktop remoto sceglie il **collegamento** da solo: WebRTC, oppure il WebSocket quando WebRTC cade o è chiaramente più lento. Entrambi passano da Tailscale. Opzioni → Altro mostra il percorso e copia un report delle misure.

## Sicurezza
- Accesso con password. Con **Ricorda questo dispositivo** attivo (lo è, tranne che sul PC stesso) la password si scrive una volta sola: il dispositivo resta collegato finché non lo scolleghi da Impostazioni o non lo usi per 90 giorni. Un telefono ricordato apre il PC senza chiedere nulla: tieni attivo il suo blocco schermo. Se lo disattivi, serve un nuovo accesso dopo 30 minuti di inattività (configurabile), comunque dopo 12 ore, e alla chiusura del browser.
- **Face ID, impronta o Windows Hello**: proposti dopo la prima password sui dispositivi che li hanno (non sul PC stesso), oppure in Impostazioni → Sessione. Su quel dispositivo prendono il posto della password, per confermare e per accedere; la password continua a funzionare.
- Le azioni delicate chiedono di nuovo la password: alimentazione, disinstallazioni, eliminazione definitiva di file, azioni personalizzate, avvio degli agenti AI, messaggi e approvazione dei loro comandi, modifiche alla sicurezza, caricamento, rinomina, copia e spostamento di file. Una conferma vale 5 minuti. Il desktop remoto non la chiede: chi ha in mano un dispositivo collegato può usare il PC.
- **Verifica in due passaggi (consigliata)**: Impostazioni → Verifica in due passaggi → Attiva. Inquadra il QR con l'app di autenticazione (Password di iPhone, Google Authenticator, 1Password…) oppure, dal telefono, tocca "Aggiungi direttamente". Conserva gli 8 **codici di recupero**: ciascuno vale una volta se perdi il telefono. Quando la attivi, gli altri dispositivi devono accedere di nuovo.
- Troppi tentativi errati bloccano temporaneamente l'accesso e generano una notifica.
- **Password dimenticata**: dal PC, icona nell'area di notifica → Reimposta password (richiede l'amministratore). Disattiva anche la verifica in due passaggi e mostra un nuovo codice di configurazione.
- **Blocca accesso remoto**: icona nell'area di notifica → Blocca accesso remoto. Le sessioni aperte si chiudono subito e nessuno può collegarsi fino allo sblocco.
- **Dispositivi connessi**: Impostazioni → Dispositivi connessi elenca i dispositivi collegati; "Disconnetti" (con la password) chiude la sessione di uno o di tutti gli altri ed elimina il loro Face ID o la loro impronta: per rientrare serve la password.
- Per disattivare la verifica in due passaggi serve un codice dell'app o un codice di recupero.
- Se in Impostazioni compare "Tailscale Funnel è attivo", la pagina può essere raggiungibile da Internet: disattivalo con `tailscale funnel reset` e ripubblica la pagina.
- Il file manager non modifica Windows, Programmi, i profili di altri utenti e i dati del servizio (protezione disattivabile in Impostazioni → File).

## Funzioni
- **Dashboard e Monitoraggio**: CPU, GPU, memoria, dischi, rete, temperature, processi, storico e avvisi. Le temperature della CPU arrivano da HWiNFO (se condivide i sensori) o da LibreHardwareMonitor.
- **Disposizione dei blocchi**: in Dashboard (Modifica disposizione, in fondo alla pagina) e in Adesso (icona a matita) trascini ogni blocco in qualsiasi posizione, oppure lo sposti con le frecce. La disposizione resta salvata su quel dispositivo, separata per telefono verticale e orizzontale; Ripristina torna a quella iniziale.
- **Desktop remoto**: video H.264 (NVENC se disponibile), audio, tastiera, mouse e touch, Ctrl+Alt+Canc, schermata di blocco e richieste UAC, volume, risoluzione (con ritorno automatico dopo 15 secondi se non confermi).
  - Dal telefono: **Trackpad** (immagine sopra, touchpad sotto) o **Tocco** (tocchi l'immagine; tieni premuto e muovi per mirare con la lente). Sinistro, rotella, destro e **Trascina** sono sempre in vista; in Tocco scelgono cosa fa il tocco successivo.
  - **Azioni**: invia file nella cartella Download del PC e incollali, scarica i file selezionati in Esplora file, incolla e copia testo, foto dello schermo, apri un link, detta, ascolta il PC, e le tue scorciatoie (tienine premuta una per cambiarle).
- **App**: finestre aperte, avvio dal menu Start, app installate e disinstallazione, aggiornamenti winget, programmi all'avvio, controlli multimediali, collegamenti a Discord.
- **Webcam**: la webcam del PC dal vivo, dal desktop remoto (Opzioni → Altro).
- **Dispositivi del telefono** (Altro → Dispositivi): il telefono come altoparlante e come microfono del PC, e la scelta di uscita e microfono di Windows. Per il microfono serve [VB-CABLE](https://vb-audio.com/Cable/) sul PC (installalo e riavvia): poi, in Discord o altrove, scegli "CABLE Output". Il telefono deve restare sbloccato con la pagina aperta. Installare VB-CABLE può cambiare l'uscita predefinita di Windows: rimettila da questa pagina.
- **Webcam dal telefono** (Altro → Dispositivi → Webcam): la fotocamera del telefono diventa una vera webcam di Windows 11, "Phone webcam", da scegliere in Discord, Zoom, Meet e gli altri programmi. Dal telefono accendi l'interruttore; dal PC premi "Usa il telefono" e confermi sul telefono, che deve avere PC Control Center aperto. Frontale o posteriore, in verticale o in orizzontale. Il telefono deve restare sbloccato con la pagina aperta. Qualità del microfono: Voce usa pochi dati (circa 0,1 Mbit/s), Normale ha un suono pieno (circa 0,2 Mbit/s), Alta non è compressa (circa 0,8 Mbit/s); tutte registrano lo stesso suono non ritoccato. «Riduci eco e rumore» accende la riduzione di eco e rumore del telefono, utile con l'altoparlante acceso.
- **Secondo schermo** (Altro → Dispositivi): il telefono o il tablet diventa un monitor in più del PC, in verticale o in orizzontale come lo tieni; la grandezza si sceglie nelle Opzioni. La prima volta tocca dove si trova il telefono rispetto al PC (destra, sinistra, sopra, sotto) e Windows lo mette lì; si cambia dall'ingranaggio. «Esci» lo scollega subito; con la pagina in secondo piano o senza rete si scollega entro circa 15 secondi. Serve il driver Parsec sul PC: `winget install Parsec.ParsecVDD`.
- **Più dispositivi insieme**: fino a quattro usano il desktop remoto nello stesso momento, ognuno con la sua immagine; con il quinto si chiude quello collegato da più tempo. Telefono e tablet possono essere ognuno un monitor in più. Con **Opzioni → Controllo → Solo trackpad e tastiera** il telefono non mostra lo schermo e muove il puntatore su tutti i monitor: utile quando guardi il PC, una TV, o un tablet usato come secondo schermo.
- **Condividi** (Altro → Condividi): testo e link verso il PC e dal PC, file nella cartella Download, senza aprire il desktop remoto. Su Android l'app installata compare nel menu Condividi delle altre app; su iPhone serve un comando rapido, che la pagina spiega passo per passo.
- **File**: ricerca per nome in tutto il PC o in una cartella, sfoglia, anteprime, caricamento e download, rinomina, copia e sposta, cestino.
- **Strumenti**: pulizia di file temporanei e cache degli shader con anteprima della dimensione, stato dell'antivirus e analisi di Microsoft Defender, driver della scheda video, **Azioni personalizzate 2.0** (preset per URL, cartelle, app, volume, media o script personalizzati, modificabili sul posto) e cronologia delle attività con output in tempo reale.
- **Routine 2.0** (Strumenti → Routine): procedura guidata in 4 passi con modelli pronti e avanzamento in tempo reale passo dopo passo. Concatena azioni (apri/chiudi app, apri URL, volume, media, azione personalizzata, pulizia, Windows Update, analisi Defender, pausa, fuori casa, alimentazione) e avviale con un tocco, a orario (`ogni giorno`, `feriali`, `weekend`, `settimanale`), all'avvio o all'apertura/chiusura di un'app.
- **Command Palette (`Ctrl+K`)**: barra rapida da tastiera per navigare, avviare app, routine e azioni personalizzate da qualsiasi pagina.
- **Notifiche e registro eventi**: ricerca istantanea e filtri per categoria (Sicurezza, Alimentazione, Routine, Agenti AI, Sistema, Monitoraggio, Desktop remoto).
- **Notifiche ad app chiusa**: Altro → Notifiche → "Anche ad app chiusa", su ogni dispositivo che deve riceverle. Ti avvisano quando un agente AI ha finito o ti aspetta, si chiude un programma che segui, il PC scalda troppo, un disco è quasi pieno, una routine non riesce, oppure qualcuno accede da un nuovo dispositivo o viene bloccato. Il dispositivo deve essere ricordato; su iPhone e iPad l'app deve stare nella schermata Home. Finché sono attive, il PC legge le temperature anche senza pagine aperte.
- **Avvisami quando si chiude**: la campanella accanto a un programma in App → Aperte o in Monitor → Processi. Utile per un'esportazione lunga, un rendering o un download. Le app dello Store e le cartelle non ce l'hanno: Windows tiene acceso il loro programma anche a finestra chiusa.
- **Diagnostica di sistema** (Impostazioni → Diagnostica di sistema): riepilogo in tempo reale di versione, uptime, memoria/thread/handle del servizio, stato helper, dimensione database, stream attivi e motore sensori (`pcc ctl doctor` da CLI).
- **Server MCP e CLI (`pcc mcp` / `pcc ctl`)**: server Model Context Protocol nativo su `stdio` con 15 strumenti (scope `read`, `control`, `danger`) vincolato strettamente a `127.0.0.1` loopback per Claude Desktop, Cursor, VS Code e Antigravity. Crea i token locali in **Impostazioni → Agenti AI e MCP**. Vedi [AGENT_SKILL.md](AGENT_SKILL.md).
- **Agenti AI**: qualsiasi agente. Le CLI presenti sul PC (Codex, Gemini CLI, Aider, OpenCode, Copilot CLI…) e i tuoi agenti personalizzati (nome + comando) si aprono nel terminale web; le app AI a finestra (ChatGPT, Claude, Gemini, Cursor…) si avviano sul PC e aprono il desktop remoto. Claude Code include anche sessioni strutturate con richieste di permesso approvate dal telefono, profili per progetto, cronologia e ripresa. **Terminale** web (PowerShell, Prompt dei comandi, WSL, CLI interattive) che resta attivo se chiudi la pagina.
- **Alimentazione**: spegnimento e riavvio (anche programmati), sospensione, ibernazione se abilitata, blocco e **Modalità Fuori casa** (schema a basso consumo con CPU al 30%, schermo spento dopo 1 minuto e accesso remoto sempre raggiungibile).
- **Pausa** (Dashboard → Metti in pausa, oppure icona nell'area di notifica): per 15 minuti, 1 ora, 2 ore o fino alla ripresa. Si fermano monitoraggio, grafici e traffico di rete, si chiudono desktop remoto, webcam e dispositivi del telefono in uso, e il servizio quasi non usa CPU (il desktop remoto riparte se lo apri). Login, alimentazione e routine restano attivi. Riprende da solo allo scadere e a ogni riavvio del PC.
- **Finestra sul PC**: doppio clic sull'icona nell'area di notifica (serve WebView2 Runtime, altrimenti si apre il browser). Chiudendola resta nell'area di notifica.

## Accensione da remoto (Wake-on-LAN)
Un PC spento non può eseguire il sito, e un browser non può inviare il "magic packet": a mandarlo è il FRITZ!Box. Alimentazione → Accensione da remoto controlla i requisiti, corregge quelli di Windows (solo dopo la tua conferma, con la possibilità di annullare) e indica quelli da fare a mano:
1. **BIOS** (ASUS): Advanced → APM Configuration → "Power On By PCI-E" su Enabled ed "ErP Ready" su Disabled.
2. **FRITZ!Box**: Rete domestica → Rete → modifica il PC → attiva il Wake on LAN e "Assegna sempre lo stesso indirizzo IPv4".
3. **Da fuori casa**: il FRITZ!Box si apre solo dalla rete di casa. Internet → Condivisioni → VPN (WireGuard) → aggiungi il telefono e importa la configurazione nell'app WireGuard.
4. Fai le due **prove** (dalla sospensione e dallo spegnimento): la funzione risulta "Pronta" solo dopo una prova riuscita.

Per accendere da fuori: attiva la VPN del FRITZ!Box, apri `http://192.168.178.1` → Rete domestica → il PC → "Avvia computer", poi torna su Tailscale. Se il PC non risponde, la pagina del sito (salvata sul telefono) mostra gli stessi passaggi e attende fino a 4 minuti: segna "Acceso" solo quando il PC risponde davvero, altrimenti elenca le cause probabili. Su iPhone può essere attiva una sola VPN alla volta.

## Aggiornamenti e versione portable
Impostazioni → Aggiornamenti mostra la nuova versione e la installa dopo la password; impostazioni e dati restano, e se la nuova versione non parte torna quella precedente. Senza installare: lo zip portable nella pagina Releases (meno funzioni). Dettagli nel [README](../README.it.md#aggiornamenti).

## Disinstallazione
Impostazioni di Windows → App → PC Control Center → Disinstalla. Viene chiesto se eliminare anche impostazioni, password e storico (`C:\ProgramData\PCControlCenter`); rispondendo No restano per una reinstallazione. La disinstallazione ripristina il criterio di Windows modificato per Ctrl+Alt+Canc.

## Limiti noti
- Solo x64; il desktop remoto mostra un monitor alla volta.
- Contenuti protetti da DRM appaiono neri; alcuni giochi a schermo intero esclusivo possono non essere catturati.
- iPhone: l'audio parte dopo un tocco e si interrompe con lo schermo bloccato o l'app in background.
- Consumo dati del desktop remoto: circa 1–1,5 GB/ora a 720p.
- Agenti: richieste di permesso, costi e cronologia sono specifici di Claude Code. Gli altri agenti CLI girano nel terminale interattivo o come app nel desktop remoto.
- Le approvazioni di Claude Code usano il protocollo dell'Agent SDK, non documentato come API della CLI: un aggiornamento di Claude Code potrebbe richiedere un adeguamento.
