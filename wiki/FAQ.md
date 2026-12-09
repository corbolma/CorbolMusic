# FAQ

### Windows says "Windows protected your PC"
The installer is not signed with a paid certificate, so SmartScreen does not know it. Click **More info → Run anyway**. To check the file, compare its SHA-256 (`certutil -hashfile CorbolMusic-Setup-X.Y.Z.exe SHA256`) with the one on the release page. All the code is here, and you can also [[build it yourself|Building-and-releasing]].

### I hear nothing
- On the first **Play** CorbolMusic asks to download the SoundFont: you need Internet only once. If the download failed, try again from **⋯ → Sound**.
- Check at the bottom right (♪) what is in use: if it is an external MIDI output that is off or unplugged, go back to the SoundFont from **⋯ → Sound**.
- Check the tune's volume in the **mixer**.

### The sound lags when I play the keyboard
CorbolMusic uses low-latency WASAPI. If you still hear a delay, try another audio output (Bluetooth headphones always add delay) or a MIDI output such as VirtualMIDISynth.

### The MIDI keyboard is not found
Plug it in before starting CorbolMusic or choose it from **⋯ → MIDI keyboard**. If it is open in another program (a DAW), close it: Windows does not share MIDI ports.

### The microphone does not recognize the notes
Pick the right microphone, move it closer to the instrument and reduce noise. With the accompaniment on, use headphones. For singing, a melody sung on "la" or whistled, one note at a time, works best.

### The assistant does not answer
- **Claude Code**: it must be installed and logged in (in **⋯ → Assistant settings** the account email, or *not logged in*, is shown next to the service).
- **API**: check key, address and model.
- A request is cancelled with the same send button.

### Where are my settings?
- settings and tabs to reopen: `%APPDATA%\CorbolMusic`
- downloaded SoundFonts: `%LOCALAPPDATA%\CorbolMusic\soundfonts`
- tunes: wherever you save them (`.abc`)

### Can I open the score in MuseScore?
Yes: **Export → MusicXML**. The other way round, open a `.musicxml`/`.mxl` or `.mid` in CorbolMusic.
