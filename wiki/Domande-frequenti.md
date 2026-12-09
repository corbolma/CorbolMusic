# Domande frequenti

### Windows dice "Windows ha protetto il PC"
L'installer non è firmato con un certificato a pagamento, quindi SmartScreen non lo conosce. Clicca **Ulteriori informazioni → Esegui comunque**. Se vuoi controllare il file, confronta il suo SHA-256 (`certutil -hashfile CorbolMusic-Setup-X.Y.Z.exe SHA256`) con quello scritto nella pagina della release. Il codice è tutto qui, e puoi anche [[compilarlo da te|Compilare-e-rilasciare]].

### Non sento niente
- Al primo **Suona** CorbolMusic chiede di scaricare il SoundFont: serve Internet una volta sola. Se il download non è riuscito, riprova da **⋯ → Suono**.
- Controlla in basso a destra (♪) cosa è in uso: se è un'uscita MIDI esterna spenta o scollegata, torna al SoundFont da **⋯ → Suono**.
- Controlla il volume del brano nel **mixer**.

### Il suono è in ritardo quando suono la tastiera
CorbolMusic usa WASAPI a bassa latenza. Se senti ancora ritardo, prova un'altra uscita audio (le cuffie Bluetooth aggiungono sempre ritardo) oppure un'uscita MIDI come VirtualMIDISynth.

### La tastiera MIDI non viene trovata
Collegala prima di avviare CorbolMusic oppure sceglila da **⋯ → Tastiera MIDI**. Se è aperta in un altro programma (una DAW), chiudilo: Windows non condivide le porte MIDI.

### Il microfono non riconosce le note
Scegli il microfono giusto, avvicinalo allo strumento e riduci i rumori. Con l'accompagnamento acceso usa le cuffie. Per il canto funziona meglio una melodia cantata con "la" o fischiata, una nota per volta.

### L'assistente non risponde
- **Claude Code**: deve essere installato e con il login fatto (in **⋯ → Impostazioni dell'assistente** accanto al servizio c'è l'email dell'account, o *login non fatto*).
- **API**: controlla chiave, indirizzo e modello.
- Una richiesta si annulla con lo stesso pulsante d'invio.

### Dove sono le mie impostazioni?
- impostazioni e schede da riaprire: `%APPDATA%\CorbolMusic`
- SoundFont scaricati: `%LOCALAPPDATA%\CorbolMusic\soundfonts`
- i brani: dove li salvi tu (`.abc`)

### Posso aprire lo spartito in MuseScore?
Sì: **Esporta → MusicXML**. In senso inverso, apri in CorbolMusic un `.musicxml`/`.mxl` o un `.mid`.
