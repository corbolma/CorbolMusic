# Guida utente

## La finestra
- **in alto** la barra: Nuovo, Apri, Salva, Esporta, **Suona**, **Registra**, **Lezione**, annulla/ripeti, zoom, tastiera, mixer, codice ABC e il menu **⋯** (lingua, suono, tastiera MIDI, assistente, app Corbol, aggiornamenti, guida)
- sotto, le **schede** dei brani aperti
- a sinistra lo **spartito** e, sotto, il pannello **Codice ABC** (si apre e chiude con il pulsante del codice)
- a destra l'**assistente IA**
- in basso la barra di stato: problemi nel brano, informazioni, il SoundFont o l'uscita MIDI in uso (♪)

## Schede
Più brani aperti insieme, ognuno con le sue versioni e la sua conversazione con l'assistente.

| Tasti | Azione |
|---|---|
| Ctrl+N o **+** | brano nuovo |
| Ctrl+O | apre uno o più file, ognuno nella sua scheda |
| Ctrl+Tab / Ctrl+Maiusc+Tab | scheda seguente / precedente |
| Ctrl+W, **×** o tasto centrale | chiude la scheda (chiede di salvare se serve) |
| Ctrl+S / Ctrl+Maiusc+S | salva / salva con nome (`.abc`) |

Le schede si riordinano trascinandole; il tasto destro ha *Chiudi le altre*, *Copia percorso*, *Apri la cartella*. Alla riapertura tornano i file che erano aperti. Mentre l'assistente compone puoi lavorare in un'altra scheda.

## Spartito
Un pentagramma per ogni strumento, con chiavi, armatura, note, accordi, travature, terzine, legature, pause, sigle degli accordi, dinamiche, articolazioni, forcelle, ritornelli, finali alternativi e testo cantato. Lo spartito si aggiorna mentre scrivi nel codice ABC; la barra in basso segnala le battute che non tornano.

## Ascoltare
| Tasti | Azione |
|---|---|
| Spazio | suona / ferma dal cursore |
| F5 | suona dall'inizio |
| Ctrl+Spazio | suona solo la selezione |
| clic sullo spartito | mette il cursore |
| doppio clic | suona subito da quel punto |

Durante la riproduzione le note si colorano e lo spartito scorre da solo. Dal menu **⋯ → Suono** (o dalla scritta ♪ in basso) puoi:
- usare il SoundFont integrato **GeneralUser GS** (scaricato al primo uso) o un **SoundFont personale** (`.sf2`)
- mandare le note a un'**uscita MIDI**: il sintetizzatore di Windows, VirtualMIDISynth, una tastiera o un expander
- attivare o spegnere l'**esecuzione espressiva**: accenti metrici, piccole variazioni di dinamica e tempo, legato di archi e fiati, pedale del pianoforte, strumenti nello stereo. Vale per l'ascolto e il WAV; spartito, MusicXML e `.mid` restano come scritti.
- far **cantare le parole** (righe `w:`): le legge una voce di Windows e CorbolMusic la intona sulle note, anche nel WAV. La prima volta ci vuole qualche secondo. Se la voce del brano è un coro, chi canta prende il suo posto; gli altri strumenti la raddoppiano. *Voce che canta* sceglie quale usare: quella giusta è nella lingua del testo. Serve un SoundFont (non l'uscita MIDI); lezione e registrazione restano con gli strumenti.

Il **mixer** ha un cursore di volume per ogni voce: si sente subito e viene scritto nel brano.

## Modificare le note
Clic su una nota (o su una nota di un accordo) per selezionarla:

| Tasti | Azione |
|---|---|
| trascina su/giù, ↑ ↓ | un grado |
| Maiusc+↑ ↓ | un semitono |
| Ctrl+↑ ↓ | un'ottava |
| + − | durata |
| Canc | diventa pausa |
| ← → | nota accanto |
| ↑ su una pausa | diventa nota |

Clic in un punto vuoto seleziona la battuta di quella voce; trascinando, con Maiusc+clic o Maiusc+← → se ne prendono di più, anche di più voci: gli stessi tasti traspongono o svuotano tutta la sezione. Il tasto destro apre un menu con alterazioni, durate e richieste pronte per l'assistente. La durata delle battute non cambia mai; ogni modifica si annulla con **Ctrl+Z** e si rifà con **Ctrl+Y**.

### Tagliare, copiare e incollare battute
Seleziona una o più battute (anche di più voci), poi usa i tasti o il menu del tasto destro:

| Tasti | Azione |
|---|---|
| Ctrl+C | copia le battute |
| Ctrl+X | taglia: con **tutte le voci** selezionate le battute spariscono, altrimenti restano pause |
| Ctrl+V | incolla al posto delle battute selezionate (senza selezione: in fondo al brano) |
| Ctrl+Maiusc+V | incolla prima delle battute selezionate; le altre voci ricevono pause |

- Con una sola nota selezionata si lavora su **tutta la sua battuta**.
- Si può incollare in un'altra scheda: le note suonano uguali anche se la tonalità è diversa, e le parole (`w:`) seguono le note. Un brano nuovo e vuoto prende voci, tempo e tonalità delle battute incollate.
- Il tempo deve essere lo stesso (battute in 3/4 non entrano in un brano in 4/4) e la batteria si incolla solo sulla batteria.
- I segni di ritornello non si copiano. I finali alternativi (1. e 2.) si tolgono dal codice ABC o con l'assistente.

## Suonare e registrare
- **Tastiera MIDI**: si apre da sola (**⋯ → Tastiera MIDI** per sceglierla)
- **Tastiera sullo schermo** (pulsante della tastiera) o **tasti del PC**: A W S E D F T G Y H U J K, con Z/X per cambiare ottava
- **Microfono**: canta, canticchia o fischia una melodia

Quello che suoni si sente subito con lo strumento scelto. **Registra** (R) parte dalla battuta selezionata con una battuta di conteggio e il metronomo, mentre il brano suona sotto. Alla fine le note vengono allineate alla griglia scelta (1/4, 1/8, 1/16) e diventano la voce «Registrazione»; su un brano vuoto CorbolMusic riconosce anche la tonalità. Il campo ♩ cambia il tempo del brano. Poi puoi chiedere all'assistente *«continua la mia melodia»*, *«armonizzala»*, *«aggiungi basso e batteria»*.

## Importare
**Apri** (Ctrl+O) o trascina sulla finestra:
- **MIDI** (`.mid`): quantizzato (semicrome o terzine per ogni movimento); un pianoforte su una traccia sola si divide in due mani al Do centrale
- **MusicXML** (`.musicxml`, `.mxl`) da MuseScore, Sibelius, Finale...: parti, pentagrammi, chiavi, armature, legature, ritornelli e finali alternativi
- **audio** (`.mp3`, `.mpeg`, `.m4a`, `.wma`, `.wav`, anche l'audio di un video): diventa la **base** del brano

## Base audio
Una barra sopra lo spartito con la forma d'onda. ▶ la suona; la **velocità** va dal 50% al 120% senza cambiare l'intonazione; trascinando sulla forma d'onda scegli un tratto **A-B** da ripetere. Per suonarla insieme allo spartito premi **⌖ Battuta 1** sull'attacco del brano (la freccia regola di ±20/100 ms): con **🔗 Segui lo spartito** la base parte con *Suona* e con la lezione «A tempo». Il tempo ♩ del brano deve essere quello della registrazione. La decodifica usa Media Foundation di Windows.

## Tagliare e unire audio (MP3)
Pulsante **✂ Taglia audio** nella barra in alto, oppure le forbici sulla barra della base audio: si apre una **scheda** con le forbici, accanto a quelle dei brani. Trascinaci uno o più file (`.mp3`, `.m4a`, `.wav`...): si mettono uno dopo l'altro, in ordine di nome. Puoi avere più montaggi aperti e copiare da uno all'altro; con **Ctrl+Tab** torni allo spartito. I montaggi non si riaprono da soli alla prossima volta: alla chiusura CorbolMusic chiede se salvarli.

| Tasti | Azione |
|---|---|
| trascina sulla forma d'onda | seleziona un tratto (Maiusc+clic lo allunga, doppio clic prende tutta la parte tra due tagli) |
| S | **divide** la traccia dove c'è la linea, senza togliere niente; con un tratto selezionato divide ai suoi bordi; durante l'ascolto divide nel punto che senti |
| clic sul numero di una parte | la seleziona (Maiusc+clic: anche quelle in mezzo) |
| Pag↓ / Pag↑ | parte seguente / precedente |
| Spazio | ascolta la selezione, o dal cursore in poi |
| ← / → | indietro / avanti di un passo: un fotogramma (1/25 di secondo), o quello scelto tra i pulsanti ◀ ▶ (da 1 millesimo a 5 secondi); durante l'ascolto si ferma e parte da lì |
| Ctrl+← / Ctrl+→ | 10 passi |
| Maiusc+← / Maiusc+→ | allarga o stringe la selezione di un passo (con Ctrl: 10) |
| Ctrl+X / Ctrl+C / Ctrl+V | taglia / copia / incolla nel punto del cursore o al posto della selezione |
| Canc | elimina il tratto e unisce quello che resta |
| Ctrl+T | tiene solo il tratto scelto |
| Ctrl+Z / Ctrl+Y | annulla / ripete |
| rotella, Maiusc+rotella | ingrandisce, scorre |
| Ctrl+S / Ctrl+Maiusc+S | salva / salva con nome, in MP3 (256 kbps) o WAV |

### Con l'assistente
Nella scheda audio il pannello a destra lavora sul montaggio: scrivi o detta la richiesta e il risultato compare sulla forma d'onda. **Un solo Ctrl+Z** annulla tutta la modifica.
- *«togli il silenzio all'inizio e alla fine»*
- *«taglia da 1:20 a 1:45 e metti una dissolvenza in uscita di 3 secondi»*
- *«sposta questo pezzo in fondo»*, con un tratto selezionato
- *«fai una versione da 60 secondi»*
- *«dividi dove ci sono le pause»*, *«togli la parte 2»*

L'assistente **non sente la musica**: riceve solo nomi dei file, durata, tagli, selezione, silenzi e volume nel tempo, calcolati sul PC. L'audio non viene inviato. Per togliere un ritornello o una parola, selezionala tu o scrivi i tempi. Se cambi il montaggio mentre sta lavorando, la sua modifica non viene applicata: chiedila di nuovo.

### Da sapere
- **Dissolvenze e volume**: in entrata e in uscita (senza selezione: i primi o gli ultimi 3 secondi), più forte, più piano, al massimo senza distorcere.
- Le linee arancioni separano le **parti**, numerate sopra la forma d'onda. Il tasto destro su un tratto selezionato può togliere le divisioni.
- Nei punti di taglio c'è sempre una dissolvenza incrociata di pochi millisecondi, per non sentire "clic".
- Le registrazioni originali non cambiano mai: si salva in un file nuovo. L'MP3 viene ricodificato, con una perdita di qualità minima; per non perdere niente salva in WAV.
- **Salva → Salva ogni parte in un file**: dopo aver diviso la traccia, scegli un nome (per esempio `concerto`) e crea `concerto-1.mp3`, `concerto-2.mp3`..., in MP3 o WAV.
- **Salva → Salva e usa come base del brano** mette il risultato sopra lo spartito. Ogni registrazione può durare al massimo 30 minuti.

## Esportare
Menu **Esporta**:
- **PDF** A4 vettoriale, su più pagine con titolo e numeri di pagina
- **MusicXML** per MuseScore, Sibelius, Finale, Dorico
- **PNG** a 300 dpi, una per pagina
- **ABC**, il testo del brano
- **Stampa** (Ctrl+P)
- **WAV**, con lo stesso suono che senti, normalizzato a -1 dB
- **MP3** (256 kbps), lo stesso suono in un file circa 6 volte più piccolo, per mandarlo o metterlo sul telefono. Lo codifica Windows (Media Foundation)
- **MIDI** (Ctrl+E), per una DAW o una tastiera

## App Corbol
**⋯ → App Corbol** avvia le altre app Corbol installate. Le altre app possono mandare a CorbolMusic un file `.abc` da aprire o un testo ABC da mettere in una scheda nuova.

Nel senso opposto, **Manda a** (tasto destro sulla scheda o sullo spartito) manda il brano a un'altra app Corbol installata: se è salvato e non cambiato va il file `.abc` (CorbolPad lo apre, CorbolFile mostra la cartella), altrimenti il testo ABC, per esempio in una scheda nuova di CorbolPad. Nell'elenco compaiono solo le app installate che sanno ricevere il brano.
