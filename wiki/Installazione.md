# Installazione

## Requisiti
- Windows 10 o Windows 11
- .NET Framework 4.x (già incluso in Windows)
- **Non servono permessi di amministratore**
- Facoltativi: [Claude Code](https://claude.com/claude-code) per l'assistente senza chiave API; una tastiera MIDI; un microfono

## Installare
1. Scarica `CorbolMusic-Setup-X.Y.Z.exe` dalla pagina [Releases](https://github.com/corbolma/CorbolMusic/releases/latest).
2. Avvialo. Se Windows mostra *"Windows ha protetto il PC"*, clicca **Ulteriori informazioni → Esegui comunque** (vedi [[Domande frequenti|Domande-frequenti]]).
3. Scegli le opzioni:
   - **Apri con CorbolMusic i file .abc, .mid e MusicXML** (consigliato)
   - **Crea un collegamento sul desktop**
   - **Avvia CorbolMusic al termine**
4. Clicca **Installa**.

CorbolMusic viene installata in `%LOCALAPPDATA%\Programs\CorbolMusic` e compare nel menu Start.

Al primo **Suona** CorbolMusic propone di scaricare il SoundFont **GeneralUser GS** di S. Christian Collins (31 MB, una volta sola, verificato con SHA-256) in `%LOCALAPPDATA%\CorbolMusic\soundfonts`.

## Tipi di file
Con l'opzione attiva CorbolMusic compare in **Apri con** per `.abc`, `.mid`, `.midi`, `.musicxml` e `.mxl`. I file `.abc`, che di solito non hanno un programma, si aprono direttamente con CorbolMusic; per gli altri il programma predefinito che hai già scelto non cambia.

## Aggiornare
- **Automaticamente:** all'avvio CorbolMusic controlla, al massimo una volta al giorno, se c'è una versione nuova. Quando c'è, nella barra in alto compare **Aggiorna a X.Y.Z**. L'installer viene scaricato da GitHub e avviato solo se il suo SHA-256 corrisponde a quello scritto nelle note della release. Si spegne da **⋯ → Controlla aggiornamenti all'avvio**; **⋯ → Controlla aggiornamenti** controlla subito.
- **A mano:** scarica il nuovo installer e avvialo. Il pulsante indica cosa succederà:

| Pulsante | Significato |
|---|---|
| **Installa** | CorbolMusic non è installata |
| **Aggiorna** | è installata una versione più vecchia |
| **Reinstalla** | è già installata la stessa versione |
| **Installa comunque** | è installata una versione **più recente**: attenzione, tornerai indietro |

L'installer chiude CorbolMusic se è aperta: se un brano non è salvato ti chiede se salvarlo. Impostazioni, SoundFont e schede restano.

## Disinstallare
**Impostazioni → App → App installate → CorbolMusic → Disinstalla**.

Vengono rimossi programma, collegamenti, tipi di file, impostazioni e SoundFont scaricati. I tuoi brani restano dove sono.

## Installazione silenziosa
```
CorbolMusic-Setup-X.Y.Z.exe /silent
```
Installa (o aggiorna) senza finestre, mantenendo le scelte dell'installazione precedente. Non torna mai a una versione più vecchia, salvo `/force`. Per disinstallare: `"%LOCALAPPDATA%\Programs\CorbolMusic\Uninstall.exe" /uninstall /silent`.
