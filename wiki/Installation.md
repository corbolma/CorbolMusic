# Installation

## Requirements
- Windows 10 or Windows 11
- .NET Framework 4.x (already part of Windows)
- **No administrator rights needed**
- Optional: [Claude Code](https://claude.com/claude-code) for the assistant without an API key; a MIDI keyboard; a microphone

## Install
1. Download `CorbolMusic-Setup-X.Y.Z.exe` from the [Releases](https://github.com/corbolma/CorbolMusic/releases/latest) page.
2. Run it. If Windows shows *"Windows protected your PC"*, click **More info → Run anyway** (see the [[FAQ]]).
3. Choose the options:
   - **Open .abc, .mid and MusicXML files with CorbolMusic** (recommended)
   - **Create a desktop shortcut**
   - **Launch CorbolMusic when finished**
4. Click **Install**.

CorbolMusic is installed in `%LOCALAPPDATA%\Programs\CorbolMusic` and appears in the Start menu.

On the first **Play** CorbolMusic offers to download the **GeneralUser GS** SoundFont by S. Christian Collins (31 MB, only once, verified with SHA-256) to `%LOCALAPPDATA%\CorbolMusic\soundfonts`.

## File types
With the option on, CorbolMusic appears in **Open with** for `.abc`, `.mid`, `.midi`, `.musicxml` and `.mxl`. `.abc` files, which usually have no program, open directly with CorbolMusic; for the others the default program you already chose does not change.

## Update
- **Automatically:** at startup CorbolMusic checks, at most once a day, whether a new version exists. When it does, **Update to X.Y.Z** appears in the top bar. The installer is downloaded from GitHub and started only if its SHA-256 matches the one written in the release notes. Turn it off from **⋯ → Check for updates at startup**; **⋯ → Check for updates** checks right away.
- **By hand:** download the new installer and run it. The button tells you what will happen:

| Button | Meaning |
|---|---|
| **Install** | CorbolMusic is not installed |
| **Update** | an older version is installed |
| **Reinstall** | the same version is already installed |
| **Install anyway** | a **newer** version is installed: careful, you will go back |

The installer closes CorbolMusic if it is open: it asks to save any unsaved tune. Settings, SoundFont and tabs are kept.

## Uninstall
**Settings → Apps → Installed apps → CorbolMusic → Uninstall**.

The program, shortcuts, file types, settings and downloaded SoundFonts are removed. Your tunes stay where they are.

## Silent install
```
CorbolMusic-Setup-X.Y.Z.exe /silent
```
Installs (or updates) without windows, keeping the choices of the previous install. It never goes back to an older version, unless `/force`. To uninstall: `"%LOCALAPPDATA%\Programs\CorbolMusic\Uninstall.exe" /uninstall /silent`.
