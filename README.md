<h1 align="center">CorbolMusic</h1>

<p align="center">
  Comporre musica con l'IA, vedere lo spartito e ascoltarlo. Per Windows.<br>
  <a href="https://github.com/corbolma/CorbolMusic/releases/latest"><b>⬇ Scarica / Download</b></a> ·
  <a href="https://github.com/corbolma/CorbolMusic/wiki">Wiki</a> ·
  <a href="#english">English below</a>
</p>

<p align="center"><img src="icon-preview.png" width="128" alt="CorbolMusic"></p>

## Italiano

### Installare
Scarica `CorbolMusic-Setup-X.Y.Z.exe` dalla pagina [Releases](https://github.com/corbolma/CorbolMusic/releases/latest) e avvialo: si installa solo per il tuo utente, senza permessi di amministratore, in `%LOCALAPPDATA%\Programs\CorbolMusic`. Gli aggiornamenti arrivano da soli (con verifica dello SHA-256). Windows 10 o 11, niente altro da installare. Guida completa nella [wiki](https://github.com/corbolma/CorbolMusic/wiki).

### Cosa fa

- **Assistente IA**: scrivi o detta cosa vuoi, ad esempio *«componi un valzer malinconico per pianoforte e violoncello»*, *«aggiungi una batteria»*, *«rendila più veloce»*, *«cambia la melodia della battuta 5»*. Se selezioni una sezione dello spartito (una nota, una battuta, più battute di una o più voci), la richiesta cambia **solo quella**: l'assistente rimanda le sole battute cambiate e CorbolMusic verifica che tutto il resto sia identico. Puoi usare **Claude Code** (abbonamento Claude, nessuna chiave: è il servizio predefinito), **Claude** (API Anthropic) o un servizio **compatibile OpenAI** (OpenAI, OpenRouter, Ollama, LM Studio...). Le chiavi sono cifrate con DPAPI di Windows. Con Claude Code, se hai più abbonamenti con utenze diverse, la riga **Account** nelle impostazioni dell'assistente sceglie il login (*Aggiungi...* crea un account e apre Claude Code per il login, *Accedi di nuovo...* lo rifà); l'email dell'account in uso si vede accanto al servizio.
- **Dettatura**: il pulsante 🎤 apre la dettatura vocale di Windows (Win+H).
- **Spartito**: un pentagramma per ogni strumento, con chiavi di violino, basso e percussioni, armatura, note, accordi, travature, terzine, legature, pause, sigle degli accordi, dinamiche, articolazioni (staccato, accenti, tenuto, marcato), legature di portamento, forcelle, ritornelli e finali alternativi. Durante la riproduzione le note suonate si colorano e lo spartito scorre da solo.
- **Suono** (Spazio o F5): un sintetizzatore SoundFont integrato con strumenti campionati, riverbero e audio WASAPI a bassa latenza. Al primo «Suona» CorbolMusic propone di scaricare **GeneralUser GS** di S. Christian Collins (31 MB, una sola volta, verificato con SHA-256; licenza libera anche per uso commerciale) in `%LOCALAPPDATA%\CorbolMusic\soundfonts`. Dal menu **⋯ → Suono** (o dalla scritta ♪ in basso a destra) puoi caricare un **SoundFont personale** (`.sf2`) oppure mandare le note a un'**uscita MIDI**: il sintetizzatore di Windows, VirtualMIDISynth, una tastiera o un expander. **Da un punto qualsiasi**: clic sullo spartito per mettere il cursore (poi Spazio), doppio clic per suonare subito da lì; le note lunghe già iniziate si sentono. **F5** dall'inizio, **Ctrl+Spazio** solo la selezione.
- **Esecuzione espressiva**: il brano non suona "a macchinetta". Accenti metrici, piccole variazioni di dinamica e tempo, legato di archi e fiati, pedale automatico del pianoforte, strumenti disposti nello stereo; si sentono anche legature di portamento, staccato, accenti e forcelle scritti nell'ABC (`(AB)`, `.A`, `!accent!`, `!<(! ... !<)!`). Vale per l'ascolto e per il WAV; spartito, MusicXML e `.mid` restano come scritti. Si disattiva da **⋯ → Suono → Esecuzione espressiva**.
- **Modificare lo spartito**: clic su una nota (o su una sola nota di un accordo) e trascinala su o giù, oppure **↑ ↓** un grado, **Maiusc+↑ ↓** un semitono, **Ctrl+↑ ↓** un'ottava, **+ −** durata, **Canc** pausa, **← →** nota accanto; su una pausa ↑ la trasforma in nota. Clic in un punto vuoto seleziona la battuta di quella voce, trascinando (o con Maiusc+clic, Maiusc+← →) se ne prendono di più: gli stessi tasti traspongono o svuotano tutta la sezione. Tasto destro per il menu con alterazioni, durate e richieste pronte per l'assistente. La durata delle battute e le altre note non cambiano mai; ogni modifica si annulla con Ctrl+Z.
- **Testo cantato**: sotto una riga di note scrivi `w:` con una sillaba per nota (`w: Fra Mar-ti-no, cam-pa-na-ro`): `-` divide le sillabe, `_` tiene la sillaba sulla nota dopo, `*` salta una nota; più righe `w:` sono le strofe (la seconda si canta al ritornello). CorbolMusic **le canta** con una voce di Windows, in ascolto e nel WAV (**⋯ → Suono → Canta le parole**). Il testo compare sotto il pentagramma, si colora mentre suona e passa nel **MusicXML** (`<lyric>`) e nel **MIDI** (eventi lyric): così OpenUtau, Synthesizer V o MuseScore ricevono note e sillabe già abbinate. Puoi anche chiedere all'assistente *«scrivi un testo in italiano per la melodia»*. Se le sillabe sono più delle note, la barra in basso lo segnala.
- **Notazione ABC**: il brano è un testo che si può modificare a mano nel pannello *Codice ABC*. Lo spartito si aggiorna mentre scrivi e la barra in basso segnala le battute che non tornano. Se l'IA sbaglia il conto di una battuta, CorbolMusic glielo fa correggere automaticamente.
- **Suonare e registrare**: collega una **tastiera MIDI** (si apre da sola; ⋯ → Tastiera MIDI per sceglierla) oppure suona con la **tastiera sullo schermo** o con i **tasti del PC** (A W S E D F T G Y H U J K, Z/X per cambiare ottava). Quello che suoni si sente subito con lo strumento scelto. **Registra** (R) parte dalla battuta selezionata con un conteggio di una battuta e il metronomo, mentre il brano suona sotto. Lo spartito si disegna mentre suoni; alla fine le note vengono allineate alla griglia scelta (1/4, 1/8, 1/16) e diventano la voce «Registrazione». Su un brano vuoto CorbolMusic riconosce anche la tonalità. Poi puoi chiedere all'assistente *«continua la mia melodia»*, *«armonizzala»*, *«aggiungi basso e batteria»*. Il campo ♩ cambia il tempo del brano.
- **Importare MIDI e MusicXML**: **Apri** (Ctrl+O) o trascina sulla finestra un `.mid` o un `.musicxml`/`.mxl` (MuseScore, Sibelius, Finale...): diventa un brano ABC in una scheda nuova, pronto per spartito, lezione e assistente. Dal MIDI la quantizzazione sceglie per ogni movimento tra semicrome e terzine, e un pianoforte su una traccia sola si divide in mano destra e sinistra (al Do centrale); dal MusicXML arrivano parti, pentagrammi, chiavi, armature, legature, ritornelli e finali alternativi.
- **Base audio (MP3, MPEG...)**: apri un audio (`.mp3`, `.mpeg`, `.m4a`, `.wma`, `.wav`, anche l'audio di un video) e diventa la **base** del brano attivo: una barra sopra lo spartito con la forma d'onda. ▶ la suona; la **velocità** va dal 50% al 120% **senza cambiare l'intonazione**; trascinando sulla forma d'onda si sceglie un tratto **A-B da ripetere**. Per suonarla insieme allo spartito premi **⌖ Battuta 1** sull'attacco del brano (la freccia regola di ±20/100 ms): con **🔗 Segui lo spartito** la base parte con *Suona* e con la **lezione «A tempo»**, dalla stessa battuta e alla stessa velocità della lezione. Il tempo (♩) del brano deve essere quello della registrazione. La base è salvata nel brano con la riga `%%corbol-audio <ms> <file>`. La decodifica usa Media Foundation di Windows: niente da installare.
- **Versioni**: ogni modifica dell'assistente è una nuova versione; si torna indietro con Ctrl+Z e avanti con Ctrl+Y.
- **Schede**: come in CorbolPad, più brani aperti insieme, ognuno con le sue versioni e la sua conversazione con l'assistente. **Ctrl+N** o **+** per un brano nuovo, **Ctrl+O** apre uno o più file (ognuno nella sua scheda), **Ctrl+Tab** / **Ctrl+Maiusc+Tab** per passare da una all'altra, **Ctrl+W**, la **×** o il tasto centrale per chiudere (chiede di salvare se serve); si riordinano trascinandole e il tasto destro ha *Chiudi le altre*, *Copia percorso*, *Apri la cartella*. Mentre l'assistente compone puoi lavorare in un'altra scheda: la risposta arriva nel brano giusto. Alla riapertura tornano i file che erano aperti.
- **Scaricare lo spartito** (menu **Esporta**):
  - **PDF** in A4, impaginato su più pagine con titolo e numeri di pagina. È vettoriale (nitido a qualsiasi zoom) grazie alla stampante «Microsoft Print to PDF» di Windows; se manca, le pagine diventano immagini a 200 dpi.
  - **MusicXML** (`.musicxml`) per aprire e modificare lo spartito in **MuseScore, Sibelius, Finale, Dorico**: parti, strumenti, armature, tempi, legature, terzine, travature, sigle degli accordi, dinamiche, articolazioni, legature di portamento, forcelle, ritornelli e finali alternativi, batteria.
  - **Immagine PNG** a 300 dpi, una per pagina.
  - **ABC** (`.abc`), il formato di testo del brano.
  - **Stampa** (Ctrl+P).
- **Esportare il suono**: **audio WAV** (con lo stesso suono che senti, normalizzato a -1 dB), **audio MP3** (lo stesso suono, 256 kbps, circa 6 volte più leggero, codificato da Windows) oppure **MIDI** (`.mid`, Ctrl+E) per una DAW o una tastiera.

### Compilare
`build.bat` usa il compilatore C# incluso in Windows (.NET Framework 4.x): niente da installare.
`build.bat cli` crea `CorbolMusic-cli.exe`, che serve per i test: `/check`, `/render` (spartito in PNG), `/midi`, `/wav`, `/play` (suona e stampa la posizione), `/ask`, `/download`, `/rectest` (simula una registrazione), `/keytest` (riconoscimento della tonalità), `/edit` (modifica una nota), `/section` e `/asksection` (modifica una sezione), `/pdf`, `/png`, `/musicxml`, `/import` (MIDI o MusicXML in ABC), `/decode` (base audio decodificata e rallentata in WAV), `/tracktest` (base audio nella finestra: velocità, tratto A-B, sincronia con Suona e con la lezione).

`build-installer.bat` crea l'installer in `dist\` (vedi [Compilare e rilasciare](https://github.com/corbolma/CorbolMusic/wiki/Compilare-e-rilasciare)).

### Prossime idee
- Pedale e dinamica più fedeli nella registrazione, quantizzazione con terzine.

### Assistente IA e dati personali

**Assistente IA e dati personali.** Verso i servizi in rete (Claude, Claude Code, OpenAI, Mistral...) nome del PC e dell'utente, email, telefoni, IBAN, codici fiscali e chiavi partono come segnaposti e tornano veri solo sul PC. Con **Stesse impostazioni in tutte le app Corbol** servizio, chiavi, modelli e dati personali sono in comune con le altre app (`%APPDATA%\Corbol\ai.txt`, chiavi cifrate); si possono scegliere anche da CorbolSuite, pulsante **Assistente IA**. CorbolMusic non ha l'assistente locale: se è quello scelto nelle impostazioni comuni, te lo dice invece di usare un servizio in rete. L'interruttore **Memoria** è comune a tutte le app: per ora la memoria la usa CorbolPrompt.

---

## English

**Install:** download `CorbolMusic-Setup-X.Y.Z.exe` from [Releases](https://github.com/corbolma/CorbolMusic/releases/latest) and run it: per-user install, no administrator rights, automatic updates with SHA-256 check. Windows 10 or 11. Full guide in the [wiki](https://github.com/corbolma/CorbolMusic/wiki/English).

Compose music with AI, see the score and listen to it. Several tunes open at once in tabs, as in CorbolPad (Ctrl+N, Ctrl+O, Ctrl+Tab, Ctrl+W), each with its own versions and conversation; open files come back next time. Ask the assistant (Claude Code, Claude API or any OpenAI-compatible service) in writing or by voice (Windows voice typing, Win+H). With Claude Code you can pick which account to use (one configuration folder per login, `CLAUDE_CONFIG_DIR`); the email of the account in use is shown next to the service. The tune is ABC notation: CorbolMusic draws it as a multi-staff score and plays it with a built-in SoundFont synth (GeneralUser GS, downloaded on first use, or your own `.sf2`; WASAPI output) or any MIDI output, highlighting the notes as they play. Click anywhere on the score to place the cursor and play from there (double-click, or Space). Select a note, a bar or several bars of some voices: edit the notes with the mouse or the keyboard, or ask the assistant, which then changes only that section while the app checks that everything else is untouched. Import MIDI and MusicXML files as ABC tunes (quantized, with triplets; one-track piano split into two hands), or open an MP3/MPEG/M4A as a backing track: slow it down without changing pitch, loop an A-B section, and mark bar 1 so it plays along with the score and the “In time” lesson. Play live and record from a MIDI keyboard, the on-screen keyboard or the PC keys (count-in, metronome, quantization, key detection), then let the AI continue or harmonize it. Sung lyrics in ABC `w:` lines are drawn under the staff, sung by a Windows voice tuned to the notes (on playback and in the WAV), and exported to MusicXML and MIDI, ready for a singing synthesizer. Download the score as PDF (A4, vector), MusicXML (MuseScore, Sibelius, Finale, Dorico), PNG or ABC, print it, or export the sound as `.wav`, `.mp3` and `.mid`. Build with `build.bat` (no SDK needed).

## App Corbol / Corbol apps
Le app Corbol installate sullo stesso PC lavorano insieme: si aprono l'una con l'altra file e testi e si mandano comandi ([come funziona](https://github.com/corbolma/CorbolMusic/wiki/App-Corbol)).
The Corbol apps installed on the same PC work together: they open files and text in each other and exchange commands ([how it works](https://github.com/corbolma/CorbolMusic/wiki/Corbol-apps)).

| App | Italiano | English |
|---|---|---|
| [CorbolImg](https://github.com/corbolma/CorbolImg) | Visualizzatore di immagini con convertitore integrato | Image viewer with a built-in converter |
| [CorbolIp](https://github.com/corbolma/CorbolIp) | Widget della rete: IP, DNS, velocità, Wi-Fi, VPN | Network widget: IP, DNS, speed, Wi-Fi, VPN |
| [CorbolPad](https://github.com/corbolma/CorbolPad) | Blocco note a schede, veloce anche con file grandi | Tabbed notepad, fast even with large files |
| [CorbolPrompt](https://github.com/corbolma/CorbolPrompt) | Terminale a schede con assistente IA e Lisp | Tabbed terminal with an AI assistant and Lisp |
| [CorbolSys](https://github.com/corbolma/CorbolSys) | Monitor del sistema: CPU, RAM, GPU, dischi, rete | System monitor: CPU, RAM, GPU, disks, network |

MIT License - Copyright © 2026 Mauro Corboli

### AI assistant and personal data

**AI assistant and personal data.** Towards online services (Claude, Claude Code, OpenAI, Mistral...) the PC and user name, emails, phone numbers, IBANs, tax codes and keys leave as placeholders and come back real only on this PC. With **Same settings in all Corbol apps** service, keys, models and personal data are shared with the other apps (`%APPDATA%\Corbol\ai.txt`, keys encrypted); they can also be chosen from CorbolSuite, **AI assistant** button. CorbolMusic has no local assistant: if that is the shared choice, it tells you instead of using an online service. The **Memory** switch is shared by all the apps: for now the memory is used by CorbolPrompt.
