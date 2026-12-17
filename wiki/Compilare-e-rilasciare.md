# Compilare e rilasciare

CorbolMusic è scritto in C# 5 per .NET Framework 4.x e si compila con il compilatore `csc.exe` incluso in Windows: **non serve installare niente** (né Visual Studio né l'SDK .NET).

## Compilare
```
build.bat
```
crea `CorbolMusic.exe` nella cartella del progetto. Se manca l'icona `corbolmusic.ico`, la genera `make-icon.ps1`.

```
build.bat cli
```
crea `CorbolMusic-cli.exe`, la versione da console per le prove: `/check`, `/render` (spartito in PNG), `/midi`, `/wav`, `/play`, `/ask`, `/download`, `/rectest`, `/keytest`, `/edit`, `/bars`, `/audiojoin`, `/section`, `/asksection`, `/pdf`, `/png`, `/musicxml`, `/import`, `/decode`, `/tracktest`, `/lessontest`, `/pianotest`. Per esempio:
```
CorbolMusic-cli.exe /check esempi\valzer-malinconico.abc
CorbolMusic-cli.exe /render esempi\fra-martino-cantato.abc spartito.png
```

## I file
| File | Contenuto |
|---|---|
| `CorbolMusic.cs` | avvio, riga di comando, impostazioni, finestra principale, schede, assistente, menu |
| `Abc.cs` | lettura della notazione ABC |
| `Score.cs`, `ScoreUi.cs` | disegno dello spartito; selezione e modifica col mouse e la tastiera |
| `Edit.cs`, `Sections.cs` | modifiche alle note nel testo ABC; sezioni da cambiare con l'assistente |
| `Bars.cs`, `AudioEdit.cs` | taglia, copia e incolla battute; montaggio audio «Taglia e unisci» |
| `AudioAi.cs` | l'assistente nel montaggio audio (prova: `/audioinfo`, `/audioplan`, `/audioask`) |
| `Midi.cs`, `Perform.cs` | timeline, file MIDI, uscite MIDI; esecuzione espressiva |
| `Audio.cs`, `Synth.cs`, `SoundFont.cs`, `Mixer.cs` | audio WASAPI, sintetizzatore SoundFont, download di GeneralUser GS, mixer |
| `Canto.cs` | le parole cantate con una voce di Windows |
| `Live.cs`, `LiveUi.cs`, `Mic.cs` | tastiera MIDI, sullo schermo e del PC, registrazione, microfono |
| `Lesson.cs`, `PianoMic.cs`, `Fingering.cs` | lezioni, riconoscimento del pianoforte acustico, diteggiatura |
| `Import.cs`, `Export.cs`, `Track.cs` | importare MIDI e MusicXML; PDF, PNG, MusicXML, stampa; base audio |
| `Ai.cs` | servizi dell'assistente (Claude Code, API Claude, compatibili OpenAI) e impostazioni |
| `Tabs.cs` | barra delle schede |
| `CorbolLink.cs` | collegamento con le altre app Corbol |
| `Updater.cs`, `Setup.cs` | aggiornamenti da GitHub e installer |
| `Lang.cs` | lingua dell'interfaccia (testi in italiano e inglese nel codice) |
| `Version.cs` | versione |

## Rilasciare una versione
1. `build-installer.bat patch` (oppure `minor`, `major`, o una versione esplicita `1.2.0`): aggiorna `Version.cs`, compila e crea `dist\CorbolMusic-Setup-X.Y.Z.exe`, poi stampa lo **SHA-256**.
2. Scrivi le note della release in italiano e in inglese in `dist\notes-X.Y.Z.md` e aggiungi la riga ``SHA-256: `...` ``: l'aggiornamento automatico scarica l'installer solo se l'hash corrisponde.
3. Commit, tag e release:
   ```
   git commit -am "Versione X.Y.Z"
   git tag vX.Y.Z
   git push origin main vX.Y.Z
   gh release create vX.Y.Z dist\CorbolMusic-Setup-X.Y.Z.exe --title "CorbolMusic X.Y.Z" --notes-file dist\notes-X.Y.Z.md
   ```

## Pubblicare la wiki
Le pagine della wiki sono in `wiki\`. Dopo averle modificate:
```
powershell -ExecutionPolicy Bypass -File publish-wiki.ps1
```
copia nella [wiki di GitHub](https://github.com/corbolma/CorbolMusic/wiki) le pagine nuove o cambiate e toglie quelle eliminate (se è già tutto uguale non fa nulla).
