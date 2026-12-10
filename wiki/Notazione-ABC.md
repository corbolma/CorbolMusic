# Notazione ABC

In CorbolMusic un brano è un testo in [notazione ABC](https://abcnotation.com/wiki/abc:standard:v2.1) (standard 2.1): lo vedi e lo modifichi nel pannello **Codice ABC**, e lo spartito si aggiorna mentre scrivi. Di solito lo scrive l'assistente, ma è utile saperlo leggere.

## Un esempio
```abc
X:1
T:Fra Martino
C:Tradizionale
M:4/4
L:1/4
Q:1/4=100
V:1 name="Voce" clef=treble
V:2 name="Piano" clef=bass
K:C
V:1
%%MIDI program 53
|: !mf!C D E C | C D E C | E F G2 | E F G2 :|
w: Fra Mar-ti-no, cam-pa-na-ro, dor-mi tu? dor-mi tu?
V:2
%%MIDI program 0
|: C,2 G,,2 | C,2 G,,2 | C,2 G,,2 | C,2 G,,2 :|
```

## Intestazione
| Riga | Significato |
|---|---|
| `T:` | titolo |
| `C:` | compositore |
| `M:4/4` | tempo (metro) |
| `L:1/4` | durata della nota base |
| `Q:1/4=100` | velocità (♩ = 100) |
| `V:1 name="..." clef=treble` | una voce (un pentagramma), con nome e chiave (`treble`, `bass`, `perc`) |
| `K:C`, `K:Am`, `K:Bb` | tonalità |
| `%%MIDI program 0` | strumento General MIDI della voce (0 = pianoforte, 42 = violoncello, 53 = voce...) |

## Note
- `C D E F G A B` = Do Re Mi Fa Sol La Si; `c` (minuscola) un'ottava sopra; `,` abbassa e `'` alza di un'ottava (`C,` `c'`)
- `^` diesis, `_` bemolle, `=` bequadro (`^F`, `_B`)
- durata: `C2` doppia, `C/2` o `C/` metà, `C3/2` puntata
- `z` pausa, `|` stanghetta, `[CEG]` accordo, `(3ABC` terzina, `C-C` legatura di valore
- `"Am"C` sigla dell'accordo sopra la nota
- `|:` `:|` ritornello, `[1` `[2` finali alternativi

## Espressione
- dinamiche: `!p!`, `!mf!`, `!f!`...; forcelle `!<(!` ... `!<)!` e `!>(!` ... `!>)!`
- articolazioni: `.C` staccato, `!accent!C`, `!tenuto!C`, `!marcato!C`
- legatura di portamento: `(ABc)`

## Testo cantato
Sotto una riga di note `w:` con una sillaba per nota: `-` divide le sillabe, `_` tiene la sillaba sulla nota dopo, `*` salta una nota. Più righe `w:` sono le strofe (la seconda si canta al ritornello). CorbolMusic **canta il testo** quando suoni. Il testo passa nel MusicXML e nel MIDI: OpenUtau, Synthesizer V o MuseScore ricevono note e sillabe già abbinate.

## Righe proprie di CorbolMusic
| Riga | Significato |
|---|---|
| `%%MIDI control 7 N` | volume della voce (lo scrive il mixer) |
| `%%corbol-audio <ms> <file>` | base audio collegata e posizione della battuta 1 |
