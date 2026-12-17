# Building and releasing

CorbolMusic is written in C# 5 for .NET Framework 4.x and is built with the `csc.exe` compiler included in Windows: **nothing to install** (no Visual Studio, no .NET SDK).

## Build
```
build.bat
```
creates `CorbolMusic.exe` in the project folder. If the `corbolmusic.ico` icon is missing, `make-icon.ps1` generates it.

```
build.bat cli
```
creates `CorbolMusic-cli.exe`, the console version for tests: `/check`, `/render` (score to PNG), `/midi`, `/wav`, `/play`, `/ask`, `/download`, `/rectest`, `/keytest`, `/edit`, `/bars`, `/audiojoin`, `/section`, `/asksection`, `/pdf`, `/png`, `/musicxml`, `/import`, `/decode`, `/tracktest`, `/lessontest`, `/pianotest`. For example:
```
CorbolMusic-cli.exe /check esempi\valzer-malinconico.abc
CorbolMusic-cli.exe /render esempi\fra-martino-cantato.abc score.png
```

## The files
| File | Contents |
|---|---|
| `CorbolMusic.cs` | startup, command line, settings, main window, tabs, assistant, menus |
| `Abc.cs` | ABC notation parser |
| `Score.cs`, `ScoreUi.cs` | score drawing; selection and editing with mouse and keyboard |
| `Edit.cs`, `Sections.cs` | note edits in the ABC text; sections to change with the assistant |
| `Bars.cs`, `AudioEdit.cs` | cut, copy and paste bars; “Cut and join” audio editor |
| `AudioAi.cs` | the assistant in the audio editor (tests: `/audioinfo`, `/audioplan`, `/audioask`) |
| `Midi.cs`, `Perform.cs` | timeline, MIDI files, MIDI outputs; expressive playback |
| `Audio.cs`, `Synth.cs`, `SoundFont.cs`, `Mixer.cs` | WASAPI audio, SoundFont synth, GeneralUser GS download, mixer |
| `Canto.cs` | lyrics sung with a Windows voice |
| `Live.cs`, `LiveUi.cs`, `Mic.cs` | MIDI, on-screen and PC keyboards, recording, microphone |
| `Lesson.cs`, `PianoMic.cs`, `Fingering.cs` | lessons, acoustic piano recognition, fingering |
| `Import.cs`, `Export.cs`, `Track.cs` | MIDI and MusicXML import; PDF, PNG, MusicXML, printing; backing track |
| `Ai.cs` | assistant services (Claude Code, Claude API, OpenAI-compatible) and settings |
| `Tabs.cs` | tab bar |
| `CorbolLink.cs` | link with the other Corbol apps |
| `Updater.cs`, `Setup.cs` | GitHub updates and installer |
| `Lang.cs` | interface language (Italian and English texts in the code) |
| `Version.cs` | version |

## Releasing a version
1. `build-installer.bat patch` (or `minor`, `major`, or an explicit version `1.2.0`): updates `Version.cs`, builds and creates `dist\CorbolMusic-Setup-X.Y.Z.exe`, then prints the **SHA-256**.
2. Write the release notes in Italian and English in `dist\notes-X.Y.Z.md` and add the line ``SHA-256: `...` ``: the automatic update downloads the installer only if the hash matches.
3. Commit, tag and release:
   ```
   git commit -am "Version X.Y.Z"
   git tag vX.Y.Z
   git push origin main vX.Y.Z
   gh release create vX.Y.Z dist\CorbolMusic-Setup-X.Y.Z.exe --title "CorbolMusic X.Y.Z" --notes-file dist\notes-X.Y.Z.md
   ```

## Publishing the wiki
The wiki pages are in `wiki\`. After editing them:
```
powershell -ExecutionPolicy Bypass -File publish-wiki.ps1
```
copies the new or changed pages to the [GitHub wiki](https://github.com/corbolma/CorbolMusic/wiki) and removes deleted ones (does nothing if everything is already the same).
