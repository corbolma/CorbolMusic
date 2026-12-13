# User guide

## The window
- **at the top** the bar: New, Open, Save, Export, **Play**, **Record**, **Lesson**, undo/redo, zoom, keyboard, mixer, ABC code and the **⋯** menu (language, sound, MIDI keyboard, assistant, Corbol apps, updates, guide)
- below, the **tabs** of the open tunes
- on the left the **score** and, below it, the **ABC code** panel (opened and closed with the code button)
- on the right the **AI assistant**
- at the bottom the status bar: problems in the tune, information, the SoundFont or MIDI output in use (♪)

## Tabs
Several tunes open at once, each with its own versions and its own conversation with the assistant.

| Keys | Action |
|---|---|
| Ctrl+N or **+** | new tune |
| Ctrl+O | opens one or more files, each in its own tab |
| Ctrl+Tab / Ctrl+Shift+Tab | next / previous tab |
| Ctrl+W, **×** or middle button | closes the tab (asks to save if needed) |
| Ctrl+S / Ctrl+Shift+S | save / save as (`.abc`) |

Drag tabs to reorder them; right-click has *Close others*, *Copy path*, *Open folder*. The files that were open come back next time. While the assistant composes you can work in another tab.

## Score
One staff per instrument, with clefs, key signature, notes, chords, beams, triplets, ties, rests, chord symbols, dynamics, articulations, hairpins, repeats, alternate endings and lyrics. The score updates as you type in the ABC code; the bottom bar flags bars that do not add up.

## Listening
| Keys | Action |
|---|---|
| Space | play / stop from the cursor |
| F5 | play from the start |
| Ctrl+Space | play the selection only |
| click on the score | places the cursor |
| double-click | plays right away from there |

While playing the notes light up and the score scrolls by itself. From **⋯ → Sound** (or the ♪ label at the bottom) you can:
- use the built-in **GeneralUser GS** SoundFont (downloaded on first use) or your **own SoundFont** (`.sf2`)
- send the notes to a **MIDI output**: the Windows synth, VirtualMIDISynth, a keyboard or a sound module
- turn **expressive playback** on or off: metric accents, small dynamic and timing variations, string and wind legato, piano pedal, stereo placement. It applies to listening and WAV; score, MusicXML and `.mid` stay as written.
- have the **words sung** (`w:` lines): a Windows voice reads them and CorbolMusic tunes it to the notes, in the WAV too. The first time takes a few seconds. If the tune's voice is a choir the singer takes its place; other instruments double it. *Singing voice* picks which one to use: choose one in the language of the lyrics. It needs a SoundFont (not the MIDI output); lessons and recording keep the instruments.

The **mixer** has a volume slider for each voice: you hear it right away and it is written into the tune.

## Editing notes
Click a note (or one note of a chord) to select it:

| Keys | Action |
|---|---|
| drag up/down, ↑ ↓ | one step |
| Shift+↑ ↓ | one semitone |
| Ctrl+↑ ↓ | one octave |
| + − | duration |
| Del | becomes a rest |
| ← → | next note |
| ↑ on a rest | becomes a note |

Clicking an empty spot selects that voice's bar; drag, Shift+click or Shift+← → to take more, across voices too: the same keys transpose or clear the whole section. Right-click opens a menu with accidentals, durations and ready-made requests for the assistant. Bar lengths never change; every edit is undone with **Ctrl+Z** and redone with **Ctrl+Y**.

## Playing and recording
- **MIDI keyboard**: opens by itself (**⋯ → MIDI keyboard** to choose it)
- **On-screen keyboard** (keyboard button) or **PC keys**: A W S E D F T G Y H U J K, Z/X to change octave
- **Microphone**: sing, hum or whistle a melody

What you play is heard right away with the chosen instrument. **Record** (R) starts from the selected bar with a one-bar count-in and the metronome, while the tune plays underneath. At the end the notes snap to the chosen grid (1/4, 1/8, 1/16) and become the “Recording” voice; on an empty tune CorbolMusic also detects the key. The ♩ field changes the tempo. Then ask the assistant *“continue my melody”*, *“harmonize it”*, *“add bass and drums”*.

## Importing
**Open** (Ctrl+O) or drag onto the window:
- **MIDI** (`.mid`): quantized (sixteenths or triplets per beat); a one-track piano is split into two hands at middle C
- **MusicXML** (`.musicxml`, `.mxl`) from MuseScore, Sibelius, Finale...: parts, staves, clefs, key signatures, ties, repeats and alternate endings
- **audio** (`.mp3`, `.mpeg`, `.m4a`, `.wma`, `.wav`, even a video's audio): becomes the tune's **backing track**

## Backing track
A bar above the score with the waveform. ▶ plays it; **speed** goes from 50% to 120% without changing pitch; drag on the waveform to pick an **A-B** section to loop. To play it with the score press **⌖ Bar 1** on the start of the tune (the arrow adjusts by ±20/100 ms): with **🔗 Follow the score** the track starts with *Play* and with the “In time” lesson. The tune's ♩ tempo must match the recording. Decoding uses Windows Media Foundation.

## Exporting
**Export** menu:
- **PDF** A4, vector, over several pages with title and page numbers
- **MusicXML** for MuseScore, Sibelius, Finale, Dorico
- **PNG** at 300 dpi, one per page
- **ABC**, the tune's text
- **Print** (Ctrl+P)
- **WAV**, with the same sound you hear, normalized to -1 dB
- **MP3** (256 kbps), the same sound in a file about 6 times smaller, to send or put on a phone. Windows encodes it (Media Foundation)
- **MIDI** (Ctrl+E), for a DAW or a keyboard

## Corbol apps
**⋯ → Corbol apps** starts the other installed Corbol apps. They can send CorbolMusic an `.abc` file to open or ABC text to put in a new tab.

The other way round, **Send to** (right-click the tab or the score) sends the tune to another installed Corbol app: if it is saved and unchanged the `.abc` file goes (CorbolPad opens it, CorbolFile shows its folder), otherwise the ABC text, for example into a new CorbolPad tab. Only the installed apps that can receive the tune are listed.
