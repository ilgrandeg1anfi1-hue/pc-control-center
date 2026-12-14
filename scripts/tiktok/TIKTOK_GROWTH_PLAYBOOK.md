# Diagnosi del tetto delle 200 visualizzazioni su TikTok & Playbook di Crescita

## 1. Perché i video in `01 - Final Videos` si fermano a ~200 views

Dall'analisi diretta di `REPORT.md`, `qc-results.json` e delle copertine (`cover_01`..`cover_08`), la qualità tecnica (1080×1920, -14 LUFS, 0 freeze) è ottima, ma **4 segnali algoritmici** bloccano la distribuzione oltre il primo test batch da 200 utenti:

1. **Assenza di voce umana/conversazionale + musica sintetizzata Python (`dsp.py`)**: TikTok classifica i motion-graphic muti con audio sintetico come *pubblicità aziendali a bassa ritenzione*. Gli utenti scorrono via in < 1 secondo.
2. **Contenuto demo a basso impatto emotivo**: nelle riprese inglesi il desktop remoto mostra la pagina **FAQ del sito di PC Control Center** (`Questions. Why do I need Tailscale?`). Nessuno si ferma sul feed per guardare clic su una FAQ; servono payoff visivi riconoscibili (gioco/Steam, Spotify, agente AI che esegue comandi live, secondo schermo fisico).
3. **Zero trigger di commento**: la CTA *"Find it on GitHub"* spinge fuori piattaforma (penalizzato da TikTok) e non genera commenti. Servono CTA che incentivino commenti brevi (*"Commenta `MCP` per il repo"*, *"Usi ancora TeamViewer o RustDesk?"*).
4. **Copertine / Safe-Zone UI**: in `cover_04_pov.png` il box bianco copre il badge di stato dell'app e la temperatura CPU mostra `–` (trattino vuoto da istanza non elevata). Nei video reali usare sempre l'istanza con sensori reali attivi e margini sicuri (`MarginV >= 380` in basso per evitare sovrapposizione con descrizione/pulsanti TikTok).

## 2. Come usare la nuova pipeline automatizzata

```powershell
# 1. Genera i 5 pacchetti completi (script demo CLI, sottotitoli ASS safe-zone, voiceover text, caption + commento pinnato)
node scripts/tiktok/generate-hook-pack.mjs

# 2. (Una tantum) crea un token locale per far eseguire le demo reali al PC in automatico
pcc token create tiktok --scopes read,control --save

# 3. Esegui la demo live durante la cattura schermo / telefono
.\scripts\tiktok\generated\01-ai-controls-pc-locally\run-demo.ps1
```

## 3. Regole d'oro per superare le 200 views già dai prossimi 5 post

- **Primi 1,5 secondi (Hook fisico + parlato):** inquadra con la camera del telefono (5 secondi reali, anche a mano libera) lo schermo del PC che reagisce *mentre* premi sul telefono o mentre l'agente AI esegue il comando. Il girato reale da smartphone batte i mockup 3D/motion-graphic di 5–10× in ritenzione su TikTok.
- **Audio parlato obbligatorio + musica trending al 10–15% di volume** (aggiunta direttamente dall'app TikTok in fase di pubblicazione per agganciare i suoni di tendenza).
- **Pubblicazione su 4 canali gratuiti ad alto intento in parallelo:**
  1. **Directory MCP** (`awesome-mcp-servers`, `glama.ai/mcp`, `smithery.ai`, `pulsemcp.com`) sfruttando il nuovo comando `pcc mcp`.
  2. **Reddit mirato** (`r/selfhosted`, `r/Tailscale`, `r/ClaudeAI`, `r/LocalLLaMA`, `r/Windows11`) con video nativo da 20 s + tabella comparativa.
  3. **Winget (`microsoft/winget-pkgs`)** per installazione one-liner `winget install ...`.
  4. **AlternativeTo + Show HN** al rilascio della versione MCP-native.
