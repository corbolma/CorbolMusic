# ABC notation

In CorbolMusic a tune is text in [ABC notation](https://abcnotation.com/wiki/abc:standard:v2.1) (standard 2.1): you see and edit it in the **ABC code** panel, and the score updates as you type. Usually the assistant writes it, but it helps to be able to read it.

## An example
```abc
X:1
T:Frère Jacques
C:Traditional
M:4/4
L:1/4
Q:1/4=100
V:1 name="Voice" clef=treble
V:2 name="Piano" clef=bass
K:C
V:1
%%MIDI program 53
|: !mf!C D E C | C D E C | E F G2 | E F G2 :|
w: Frè-re Jac-ques, frè-re Jac-ques, dor-mez vous? dor-mez vous?
V:2
%%MIDI program 0
|: C,2 G,,2 | C,2 G,,2 | C,2 G,,2 | C,2 G,,2 :|
```

## Header
| Line | Meaning |
|---|---|
| `T:` | title |
| `C:` | composer |
| `M:4/4` | time signature |
| `L:1/4` | default note length |
| `Q:1/4=100` | tempo (♩ = 100) |
| `V:1 name="..." clef=treble` | a voice (one staff), with name and clef (`treble`, `bass`, `perc`) |
| `K:C`, `K:Am`, `K:Bb` | key |
| `%%MIDI program 0` | General MIDI instrument of the voice (0 = piano, 42 = cello, 53 = voice...) |

## Notes
- `C D E F G A B`; `c` (lower case) one octave up; `,` lowers and `'` raises by an octave (`C,` `c'`)
- `^` sharp, `_` flat, `=` natural (`^F`, `_B`)
- length: `C2` double, `C/2` or `C/` half, `C3/2` dotted
- `z` rest, `|` bar line, `[CEG]` chord, `(3ABC` triplet, `C-C` tie
- `"Am"C` chord symbol above the note
- `|:` `:|` repeat, `[1` `[2` alternate endings

## Expression
- dynamics: `!p!`, `!mf!`, `!f!`...; hairpins `!<(!` ... `!<)!` and `!>(!` ... `!>)!`
- articulations: `.C` staccato, `!accent!C`, `!tenuto!C`, `!marcato!C`
- slur: `(ABc)`

## Lyrics
Under a line of notes, `w:` with one syllable per note: `-` splits syllables, `_` holds the syllable over the next note, `*` skips a note. Several `w:` lines are verses (the second is sung on the repeat). CorbolMusic **sings the lyrics** when you play. Lyrics go into MusicXML and MIDI: OpenUtau, Synthesizer V or MuseScore get notes and syllables already matched.

## CorbolMusic's own lines
| Line | Meaning |
|---|---|
| `%%MIDI control 7 N` | voice volume (written by the mixer) |
| `%%corbol-audio <ms> <file>` | linked backing track and position of bar 1 |
