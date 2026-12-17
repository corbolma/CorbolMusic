// Notazione ABC (v2.1, il sottoinsieme che usano l'assistente e chi scrive a mano) -> modello del brano.
// Il modello serve sia allo spartito (Score.cs) sia alla riproduzione e all'esportazione MIDI (Midi.cs).
// Tempi in tick: 480 per semiminima.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CorbolMusic
{
    enum Clef { Treble, Bass, Perc }

    class KeySig
    {
        public int Fifths;          // -7..7 (bemolli negativi, diesis positivi)
        public string Name = "C";
        public static readonly int[] SharpOrder = { 3, 0, 4, 1, 5, 2, 6 }; // F C G D A E B
        public static readonly int[] FlatOrder = { 6, 2, 5, 1, 4, 0, 3 };  // B E A D G C F

        // Alterazione di chiave per un grado (0 = C ... 6 = B)
        public int AccFor(int letter)
        {
            for (int i = 0; i < Math.Abs(Fifths); i++)
                if ((Fifths > 0 ? SharpOrder[i] : FlatOrder[i]) == letter) return Fifths > 0 ? 1 : -1;
            return 0;
        }
    }

    class NoteHead
    {
        public int Step;        // grado diatonico assoluto: ottava * 7 + lettera (C4 = 28)
        public int Midi;
        public int ShownAcc;    // alterazione scritta: 0 nessuna, 1 #, 2 ##, -1 b, -2 bb, 3 bequadro
        public bool Tie;        // legatura di valore verso la nota successiva
        // Posizione nel testo ABC: alterazione + lettera + ottava, e fine compresa la durata interna agli accordi (-1 = pezzo di una nota spezzata)
        public int SrcStart = -1, SrcEnd = -1, FullEnd = -1;
        public int Alter { get { return Midi - Pitch.NaturalMidi(Step); } }   // in semitoni (non ha senso per la batteria)
    }

    // Sillaba del testo cantato (righe w:), attaccata a una nota
    class Lyric
    {
        public string Text = "";
        public bool Hyphen;         // la parola continua sulla sillaba dopo (trattino)
        public bool HyphenBefore;   // continua una parola iniziata prima
        public Elem ExtendTo;       // "_": la sillaba si tiene fino a questa nota (melisma)
    }

    // Segni di articolazione scritti su una nota
    static class Art { public const int Staccato = 1, Accent = 2, Marcato = 4, Tenuto = 8; }

    class Elem
    {
        public int Id;
        public bool IsRest, Invisible, BarRest;
        public List<NoteHead> Notes = new List<NoteHead>();
        public int Start;       // tick dall'inizio della battuta
        public int Dur;         // durata reale (con le terzine)
        public int Base;        // figura: 1920 semibreve, 960 minima, 480 semiminima, 240 croma...
        public int Dots;
        public int Tuplet;      // 3 per le terzine, 0 altrimenti
        public bool TupletStart, TupletEnd;
        public bool SpaceBefore;  // nell'ABC c'è uno spazio prima: spezza le travature
        public string ChordSym, Dyn;
        public int Velocity = 80;
        // Per l'esecuzione (Perform.cs): articolazioni, forcelle (+1 crescendo, -1 diminuendo), legatura di portamento verso la nota dopo
        public int Art, Hair;
        public bool Slur, HairEnd;
        public int SrcStart, SrcEnd;   // posizione nel testo ABC
        // Per le modifiche dallo spartito: dove inizia la durata, quanto vale (in unità L) e quanti tick dura un'unità
        public int LenStart = -1, LenNum = 1, LenDen = 1, UnitTicks;
        public bool InnerLen;          // accordo con le durate scritte dentro le parentesi
        public bool Broken;            // ritmo puntato con > o <
        public bool Piece;             // pezzo successivo di una nota spezzata in più figure legate
        public Voice Voice;
        public int MeasureIndex;
        public List<Lyric> Lyrics = new List<Lyric>();   // una per strofa (null = niente in quella strofa)
    }

    // Segni che abbracciano più note, come indici nella voce "srotolata" in ordine di scrittura
    class MarkSpan
    {
        public int First, Last, Dir;

        public static List<Elem> Flat(Voice v) { return v.Measures.SelectMany(m => m.Elems).ToList(); }

        // Legature di portamento, dalla prima all'ultima nota (le pause ai bordi non contano)
        public static List<MarkSpan> Slurs(List<Elem> els)
        {
            var res = new List<MarkSpan>();
            for (int i = 0; i < els.Count; i++)
            {
                if (!els[i].Slur) continue;
                int j = i;
                while (j < els.Count && els[j].Slur) j++;
                int a = i, b = Math.Min(j, els.Count - 1);
                while (a < b && els[a].IsRest) a++;
                while (b > a && els[b].IsRest) b--;
                if (b > a) res.Add(new MarkSpan { First = a, Last = b });
                i = j;
            }
            return res;
        }

        // Forcelle: finiscono al segno di chiusura, alla dinamica dopo o alla forcella dopo; quelle mai chiuse si ignorano
        public static List<MarkSpan> Hairpins(List<Elem> els)
        {
            var res = new List<MarkSpan>();
            for (int i = 0; i < els.Count; i++)
            {
                if (els[i].Hair == 0) continue;
                int e = i;
                while (e + 1 < els.Count && !els[e].HairEnd && els[e + 1].Dyn == null && els[e + 1].Hair == 0) e++;
                if (e + 1 < els.Count || els[e].HairEnd) res.Add(new MarkSpan { First = i, Last = e, Dir = els[i].Hair });
                i = e;
            }
            return res;
        }
    }

    class Measure
    {
        public List<Elem> Elems = new List<Elem>();
        public int Length;              // tick effettivi
        public string EndBar = "|";     // "|", "||", "|]", ":|"...
        public bool RepeatStart, RepeatEnd;
        public int Ending;              // 1, 2... se qui inizia un finale alternativo
        public KeySig Key;
        public bool KeyChanged;
        public int MeterNum, MeterDen;
        public string MeterSym;
        public bool MeterChanged;
        public int Tempo;               // bpm della semiminima all'inizio della battuta
        public int SrcStart = -1, SrcEnd = -1;   // contenuto della battuta nel testo ABC, senza le stanghette
        public bool Shared;             // scritta insieme ad altre battute (Z4): non si può sostituire da sola
    }

    class Voice
    {
        public string Id, Name;
        public Clef Clef = Clef.Treble;
        public bool ClefExplicit;
        public int Program, Channel = -1;
        // Volume della voce (MIDI CC7, 0-127), da "%%MIDI control 7 N"; 110 se non indicato
        public const int DefaultVolume = 110;
        public int Volume = DefaultVolume;
        // Posizioni nel testo (con "\n") per il mixer: riga "%%MIDI control 7" della voce, e dove aggiungerla se manca
        public int VolumeStart = -1, VolumeEnd = -1, InsertAt = -1;
        public bool Drums;
        public Dictionary<string, int> DrumMap = new Dictionary<string, int>();
        public List<Measure> Measures = new List<Measure>();
        public List<LyricLine> LyricLines = new List<LyricLine>();
    }

    // Riga w: nel testo (Start..End, a capo compreso) e le note a cui si riferisce: la stessa lista per le strofe di seguito
    class LyricLine
    {
        public int Start, End, Verse, Extra;   // Extra: sillabe in più delle note
        public List<Elem> Elems;
    }

    class Tune
    {
        public const int Quarter = 480, Whole = 1920;
        public string Title = "", Composer = "";
        public int MeterNum = 4, MeterDen = 4;
        public string MeterSym;
        public KeySig Key = new KeySig();
        public int Tempo = 120;
        public int UnitNum = 1, UnitDen = 8;   // L: dell'intestazione
        public List<Voice> Voices = new List<Voice>();
        public List<Elem> Elems = new List<Elem>();
        public List<string> Errors = new List<string>();     // non è stato possibile leggere qualcosa
        public List<string> Warnings = new List<string>();   // battute di durata sbagliata, voci di lunghezza diversa

        public int MeasureCount { get { return Voices.Count == 0 ? 0 : Voices.Max(v => v.Measures.Count); } }
        public int BarLength(int num, int den) { return Whole * num / Math.Max(1, den); }
    }

    static class AbcParser
    {
        class VState
        {
            public Voice Voice;
            public Measure Cur;
            public int Pos;
            public KeySig Key;
            public int UnitNum = 1, UnitDen = 8;
            public int MeterNum, MeterDen;
            public string MeterSym;
            public int Tempo;
            public Dictionary<int, int> BarAcc = new Dictionary<int, int>();  // step -> semitoni scritti in questa battuta
            public int TupP, TupQ, TupLeft, TupR;
            public int BrokenNum = 1, BrokenDen = 1;   // per la nota successiva (> <)
            public bool PendingKeyChange, PendingMeterChange, PendingRepeatStart;
            public int PendingEnding;
            public string PendingChord, PendingDyn;
            public int Velocity = 80;
            public int PendingArt, PendingHair, SlurDepth, SlurBars;
            public bool PendingHairEnd;
            public List<Elem> SlurElems = new List<Elem>();   // elementi della legatura aperta
            public bool Space;
            public Elem LastElem;
            // Testo cantato: note scritte dopo l'ultimo blocco di righe w:, e quale strofa tocca alla prossima w:
            public List<Elem> LyricElems = new List<Elem>();
            public int LyricVerse;
            public bool AfterLyrics;
        }

        static readonly int[] LetterSemis = { 0, 2, 4, 5, 7, 9, 11 };

        public static Tune Parse(string text)
        {
            var t = new Tune();
            int unitNum = 1, unitDen = 0;
            var voices = new Dictionary<string, VState>();
            VState cur = null;
            bool inBody = false;
            var pendingMidi = new List<string>();   // %%MIDI prima di qualunque V: nel corpo
            text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            int lineStart = 0, lineNo = 0;

            Func<string, VState> getVoice = id =>
            {
                VState vs;
                if (voices.TryGetValue(id, out vs)) return vs;
                var v = new Voice { Id = id, Name = "" };
                t.Voices.Add(v);
                vs = new VState
                {
                    Voice = v, Key = t.Key, UnitNum = unitNum, UnitDen = unitDen == 0 ? 8 : unitDen,
                    MeterNum = t.MeterNum, MeterDen = t.MeterDen, MeterSym = t.MeterSym, Tempo = t.Tempo
                };
                voices[id] = vs;
                return vs;
            };

            while (lineStart <= text.Length)
            {
                int nl = text.IndexOf('\n', lineStart);
                if (nl < 0) nl = text.Length;
                string line = text.Substring(lineStart, nl - lineStart);
                int offset = lineStart;
                lineStart = nl + 1;
                lineNo++;
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;

                if (trimmed.StartsWith("%%"))
                {
                    string dir = trimmed.Substring(2).Trim();
                    if (dir.StartsWith("MIDI", StringComparison.OrdinalIgnoreCase))
                    {
                        string md = dir.Substring(4).Trim();
                        if (cur != null)
                        {
                            MidiDirective(cur.Voice, md);
                            var cv = cur.Voice;
                            if (IsVolumeDirective(md)) { cv.VolumeStart = offset; cv.VolumeEnd = lineStart; }
                            else if (cv.InsertAt >= 0 && cur.Cur == null && cv.Measures.Count == 0) cv.InsertAt = lineStart;   // dopo "%%MIDI program"
                        }
                        else pendingMidi.Add(md);
                    }
                    continue;
                }
                if (trimmed.StartsWith("%")) continue;

                // Campo di intestazione "X:..." su una riga a sé
                if (trimmed.Length >= 2 && trimmed[1] == ':' && char.IsLetter(trimmed[0]) && !(inBody && trimmed[0] == '|'))
                {
                    char f = trimmed[0];
                    string val = StripComment(trimmed.Substring(2)).Trim();
                    switch (f)
                    {
                        case 'T': if (t.Title.Length == 0 && !inBody) t.Title = val; break;
                        case 'C': if (t.Composer.Length == 0) t.Composer = val; break;
                        case 'M':
                            if (!inBody) { ParseMeter(val, out t.MeterNum, out t.MeterDen, out t.MeterSym); foreach (var vs in voices.Values) { vs.MeterNum = t.MeterNum; vs.MeterDen = t.MeterDen; vs.MeterSym = t.MeterSym; } }
                            else if (cur != null) { ParseMeter(val, out cur.MeterNum, out cur.MeterDen, out cur.MeterSym); cur.PendingMeterChange = true; }
                            break;
                        case 'L':
                            {
                                int n, d;
                                if (ParseFraction(val, out n, out d))
                                {
                                    if (!inBody) { unitNum = n; unitDen = d; foreach (var vs in voices.Values) { vs.UnitNum = n; vs.UnitDen = d; } }
                                    else if (cur != null) { cur.UnitNum = n; cur.UnitDen = d; }
                                }
                                break;
                            }
                        case 'Q':
                            {
                                int q = ParseTempo(val);
                                if (q > 0)
                                {
                                    if (!inBody) { t.Tempo = q; foreach (var vs in voices.Values) vs.Tempo = q; }
                                    else if (cur != null) cur.Tempo = q;
                                }
                                break;
                            }
                        case 'K':
                            {
                                Clef clef; bool hasClef;
                                var k = ParseKey(val, out clef, out hasClef);
                                if (!inBody)
                                {
                                    if (unitDen == 0) { unitNum = 1; unitDen = t.MeterDen > 0 && (double)t.MeterNum / t.MeterDen < 0.75 ? 16 : 8; foreach (var vs in voices.Values) { vs.UnitNum = unitNum; vs.UnitDen = unitDen; } }
                                    t.Key = k;
                                    foreach (var vs in voices.Values) { vs.Key = k; if (hasClef && !vs.Voice.ClefExplicit) { vs.Voice.Clef = clef; vs.Voice.ClefExplicit = true; } }
                                    inBody = true;
                                    if (voices.Count == 0) { cur = getVoice("1"); if (hasClef) { cur.Voice.Clef = clef; cur.Voice.ClefExplicit = true; } }
                                    else cur = voices.Values.First();
                                    if (cur.Voice.InsertAt < 0) cur.Voice.InsertAt = lineStart;
                                    foreach (var m in pendingMidi) MidiDirective(cur.Voice, m);
                                    pendingMidi.Clear();
                                }
                                else if (cur != null)
                                {
                                    cur.Key = k; cur.PendingKeyChange = true;
                                    if (hasClef) { cur.Voice.Clef = clef; cur.Voice.ClefExplicit = true; }
                                }
                                break;
                            }
                        case 'V':
                            {
                                var vs = VoiceField(val, getVoice);
                                if (inBody)
                                {
                                    cur = vs;
                                    if (vs.Voice.InsertAt < 0 || (vs.Cur == null && vs.Voice.Measures.Count == 0)) vs.Voice.InsertAt = lineStart;
                                    foreach (var m in pendingMidi) MidiDirective(cur.Voice, m);
                                    pendingMidi.Clear();
                                }
                                break;
                            }
                        case 'w':
                            if (inBody && cur != null)
                            {
                                var ll = cur.Voice.LyricLines;
                                var w = new LyricLine { Start = offset, End = Math.Min(lineStart, text.Length), Verse = cur.LyricVerse };
                                w.Elems = cur.LyricVerse > 0 && ll.Count > 0 ? ll[ll.Count - 1].Elems : cur.LyricElems.ToList();
                                w.Extra = Lyrics(t, cur, trimmed.Substring(2));
                                ll.Add(w);
                            }
                            break;
                        case 'X': case 'R': case 'Z': case 'N': case 'S': case 'O': case 'H': case 'A': case 'B': case 'D': case 'G': case 'F': case 'I': case 'P': case 'W': case 'U': case 'm': case 'r': case 's':
                            break;
                        default:
                            if (!inBody) break;
                            // non era un campo: è musica
                            ParseMusic(t, cur ?? (cur = getVoice("1")), line, offset, lineNo);
                            break;
                    }
                    continue;
                }

                if (!inBody)
                {
                    // musica senza K: -> si comincia comunque
                    inBody = true;
                    if (unitDen == 0) { unitNum = 1; unitDen = 8; }
                }
                if (cur == null) { cur = getVoice("1"); foreach (var m in pendingMidi) MidiDirective(cur.Voice, m); pendingMidi.Clear(); }
                ParseMusic(t, cur, line, offset, lineNo);
            }

            // Chiude le battute aperte
            foreach (var vs in voices.Values)
            {
                if (vs.SlurDepth > 0) DropSlur(vs);
                if (vs.PendingHairEnd && vs.LastElem != null) vs.LastElem.HairEnd = true;   // "!<)!" dopo l'ultima nota
                if (vs.Cur != null && vs.Cur.Elems.Count > 0) CloseMeasure(vs, "|]", false);
                else if (vs.Cur != null && vs.Voice.Measures.Count > 0 && vs.PendingRepeatStart == false) { }
                var ms = vs.Voice.Measures;
                if (ms.Count > 0 && ms[ms.Count - 1].EndBar == "|") ms[ms.Count - 1].EndBar = "|]";
            }
            t.UnitNum = unitNum; t.UnitDen = unitDen == 0 ? 8 : unitDen;
            t.Voices.RemoveAll(v => v.Measures.Count == 0 && t.Voices.Count > 1);
            Finish(t);
            return t;
        }

        static string StripComment(string s)
        {
            int i = s.IndexOf('%');
            return i >= 0 ? s.Substring(0, i) : s;
        }

        static VState VoiceField(string val, Func<string, VState> getVoice)
        {
            string id = val.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "1";
            var vs = getVoice(id);
            string rest = val.Substring(Math.Min(val.Length, val.IndexOf(id, StringComparison.Ordinal) + id.Length));
            string name = Attr(rest, "name") ?? Attr(rest, "nm");
            if (name != null) vs.Voice.Name = name;
            string clef = Attr(rest, "clef");
            if (clef != null) { vs.Voice.Clef = ClefFrom(clef); vs.Voice.ClefExplicit = true; }
            else
            {
                foreach (var w in rest.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    if (w == "bass" || w == "treble" || w == "perc") { vs.Voice.Clef = ClefFrom(w); vs.Voice.ClefExplicit = true; }
            }
            return vs;
        }

        static Clef ClefFrom(string s)
        {
            s = s.ToLowerInvariant();
            if (s.StartsWith("bass") || s.StartsWith("f")) return Clef.Bass;
            if (s.StartsWith("perc") || s.StartsWith("drum")) return Clef.Perc;
            return Clef.Treble;
        }

        // name="..." o name=parola
        static string Attr(string s, string key)
        {
            int i = 0;
            while ((i = s.IndexOf(key + "=", i, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                if (i > 0 && char.IsLetter(s[i - 1])) { i++; continue; }
                int a = i + key.Length + 1;
                if (a < s.Length && s[a] == '"')
                {
                    int b = s.IndexOf('"', a + 1);
                    return b > a ? s.Substring(a + 1, b - a - 1) : s.Substring(a + 1);
                }
                int e = a;
                while (e < s.Length && !char.IsWhiteSpace(s[e])) e++;
                return s.Substring(a, e - a);
            }
            return null;
        }

        static void MidiDirective(Voice v, string d)
        {
            var parts = d.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return;
            string cmd = parts[0].ToLowerInvariant();
            int n;
            if (cmd == "program")
            {
                if (int.TryParse(parts[parts.Length - 1], out n)) v.Program = Math.Max(0, Math.Min(127, n));
            }
            else if (cmd == "channel")
            {
                if (int.TryParse(parts[1], out n)) { v.Channel = n - 1; if (n == 10) { v.Drums = true; if (!v.ClefExplicit) v.Clef = Clef.Perc; } }
            }
            else if (cmd == "drummap" && parts.Length >= 3)
            {
                if (int.TryParse(parts[2], out n)) v.DrumMap[parts[1]] = n;
            }
            else if (IsVolumeDirective(d))
            {
                if (int.TryParse(parts[2], out n)) v.Volume = Math.Max(0, Math.Min(127, n));
            }
        }

        // "control 7 N" = volume del canale
        static bool IsVolumeDirective(string d)
        {
            var parts = d.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 3 && parts[0].Equals("control", StringComparison.OrdinalIgnoreCase) && parts[1] == "7";
        }

        // Modifica del testo (con "\n") che imposta il volume della voce v: si sostituiscono "len" caratteri da "start" con "ins".
        // false se non si sa dove scriverlo (brano senza K: o voce senza intestazione nel corpo).
        public static bool VolumeEdit(string text, Voice v, int volume, out int start, out int len, out string ins)
        {
            ins = "%%MIDI control 7 " + Math.Max(0, Math.Min(127, volume)) + "\n";
            if (v.VolumeStart >= 0 && v.VolumeStart <= text.Length)
            {
                start = v.VolumeStart;
                int end = Math.Min(v.VolumeEnd, text.Length);
                len = end - start;
                if (end == text.Length && (end == 0 || text[end - 1] != '\n')) ins = ins.TrimEnd('\n');   // ultima riga del file
                return true;
            }
            len = 0;
            start = v.InsertAt;
            if (start < 0) return false;
            if (start > text.Length || (start == text.Length && text.Length > 0 && text[text.Length - 1] != '\n')) { start = text.Length; ins = "\n" + ins.TrimEnd('\n'); }
            return true;
        }

        public static void ParseMeter(string s, out int num, out int den, out string sym)
        {
            s = s.Trim();
            sym = null;
            num = 4; den = 4;
            if (s == "C") { sym = "C"; return; }
            if (s == "C|") { sym = "C|"; num = 2; den = 2; return; }
            if (s.Equals("none", StringComparison.OrdinalIgnoreCase) || s.Length == 0) return;
            int a, b;
            var p = s.Split('/');
            if (p.Length == 2)
            {
                // "2+3/8"
                int sum = 0;
                foreach (var x in p[0].Split('+')) { int v; if (int.TryParse(x.Trim(), out v)) sum += v; }
                if (sum > 0 && int.TryParse(p[1].Trim(), out b) && b > 0) { num = sum; den = b; }
            }
            else if (int.TryParse(s, out a) && a > 0) { num = a; den = 4; }
        }

        static bool ParseFraction(string s, out int n, out int d)
        {
            n = 1; d = 8;
            var p = s.Trim().Split('/');
            if (p.Length != 2) return false;
            return int.TryParse(p[0].Trim(), out n) && int.TryParse(p[1].Trim(), out d) && n > 0 && d > 0;
        }

        // "1/4=120", "120", "3/8=60", "\"Allegro\" 1/4=132" -> bpm della semiminima
        static int ParseTempo(string s)
        {
            s = s.Trim();
            while (s.Contains('"'))
            {
                int a = s.IndexOf('"'), b = s.IndexOf('"', a + 1);
                if (b < 0) { s = s.Substring(0, a); break; }
                s = s.Remove(a, b - a + 1);
            }
            s = s.Trim();
            int eq = s.IndexOf('=');
            int bpm;
            if (eq < 0) return int.TryParse(s, out bpm) ? bpm : 0;
            if (!int.TryParse(s.Substring(eq + 1).Trim(), out bpm)) return 0;
            double beat = 0;
            foreach (var part in s.Substring(0, eq).Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int n, d;
                if (ParseFraction(part, out n, out d)) beat += (double)n / d;
            }
            if (beat <= 0) beat = 0.25;
            return (int)Math.Round(bpm * beat * 4);
        }

        public static KeySig ParseKey(string s, out Clef clef, out bool hasClef)
        {
            clef = Clef.Treble; hasClef = false;
            var k = new KeySig();
            s = StripComment(s).Trim();
            string c = Attr(s, "clef");
            if (c != null) { clef = ClefFrom(c); hasClef = true; }
            var words = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Where(w => !w.Contains("=")).ToList();
            foreach (var w in words) if (w == "bass" || w == "treble" || w == "perc") { clef = ClefFrom(w); hasClef = true; }
            words.RemoveAll(w => w == "bass" || w == "treble" || w == "perc");
            if (words.Count == 0 || words[0].Equals("none", StringComparison.OrdinalIgnoreCase) || words[0] == "Hp" || words[0] == "HP") return k;
            string tok = words[0];
            int i = 0;
            char letter = char.ToUpperInvariant(tok[0]);
            int li = "CDEFGAB".IndexOf(letter);
            if (li < 0) return k;
            int[] letterFifths = { 0, 2, 4, -1, 1, 3, 5 };
            int fifths = letterFifths[li];
            i = 1;
            string name = letter.ToString();
            if (i < tok.Length && tok[i] == '#') { fifths += 7; name += "#"; i++; }
            else if (i < tok.Length && tok[i] == 'b') { fifths -= 7; name += "b"; i++; }
            string rest = tok.Substring(i);
            string mode = (rest.Length > 0 ? rest : words.Count > 1 ? words[1] : "").ToLowerInvariant();
            string m3 = mode.Length >= 3 ? mode.Substring(0, 3) : mode;
            if (mode == "m" || m3 == "min" || m3 == "aeo") { fifths -= 3; name += "m"; }
            else if (m3 == "dor") { fifths -= 2; name += " dor"; }
            else if (m3 == "phr") { fifths -= 4; name += " phr"; }
            else if (m3 == "lyd") { fifths += 1; name += " lyd"; }
            else if (m3 == "mix") { fifths -= 1; name += " mix"; }
            else if (m3 == "loc") { fifths -= 5; name += " loc"; }
            k.Fifths = Math.Max(-7, Math.Min(7, fifths));
            k.Name = name;
            return k;
        }

        // Valori che si possono scrivere con una figura (con 0, 1 o 2 punti)
        static readonly int[] Bases = { 1920, 960, 480, 240, 120, 60, 30 };

        static bool Writable(int ticks, out int bas, out int dots)
        {
            foreach (var b in Bases)
            {
                if (ticks == b) { bas = b; dots = 0; return true; }
                if (ticks * 2 == b * 3) { bas = b; dots = 1; return true; }
                if (ticks * 4 == b * 7) { bas = b; dots = 2; return true; }
            }
            bas = 0; dots = 0;
            return false;
        }

        // Il valore scrivibile più grande che non supera "ticks"
        static int LargestWritable(int ticks)
        {
            for (int t = ticks; t > 0; t--)
            {
                int b, d;
                if (Writable(t, out b, out d)) return t;
            }
            return ticks;
        }

        static void ParseMusic(Tune t, VState vs, string line, int offset, int lineNo)
        {
            int i = 0, n = line.Length;
            Func<string, bool> err = msg =>
            {
                if (t.Errors.Count < 30) t.Errors.Add(L.F("Riga {0}: {1}", "Line {0}: {1}", lineNo, msg));
                return true;
            };
            if (vs.Cur == null) NewMeasure(vs);
            // musica dopo un blocco di righe w:: il prossimo testo è per queste note
            if (vs.AfterLyrics) { vs.LyricElems.Clear(); vs.LyricVerse = 0; vs.AfterLyrics = false; }
            vs.Space = true;
            bool inTok = false;   // il giro precedente ha letto un simbolo: la battuta arriva almeno fin qui

            while (i < n)
            {
                char c = line[i];
                if (inTok) { vs.Cur.SrcEnd = offset + i; inTok = false; }
                if (c == '%') break;
                bool barSign = c == '|' || c == ':' || (c == '[' && i + 1 < n && (line[i + 1] == '|' || char.IsDigit(line[i + 1])));
                if (!barSign && c != ' ' && c != '\t' && c != '\\')
                {
                    if (vs.Cur.SrcStart < 0) vs.Cur.SrcStart = offset + i;
                    inTok = true;
                }
                if (c == ' ' || c == '\t') { vs.Space = true; i++; continue; }
                if (c == '\\' || c == '`' || c == 'y' || c == '$') { i++; continue; }

                if (c == '"')
                {
                    int e = line.IndexOf('"', i + 1);
                    if (e < 0) { err(L.T("virgolette non chiuse", "unclosed quotes")); break; }
                    string s = line.Substring(i + 1, e - i - 1);
                    if (s.Length > 0 && "^_<>@".IndexOf(s[0]) < 0) vs.PendingChord = s;
                    i = e + 1;
                    continue;
                }
                if (c == '!' || c == '+')
                {
                    int e = line.IndexOf(c, i + 1);
                    if (e < 0) { i++; continue; }
                    string d = line.Substring(i + 1, e - i - 1);
                    int vel = DynVelocity(d);
                    if (vel > 0) { vs.Velocity = vel; vs.PendingDyn = d; }
                    else Decoration(vs, d);
                    i = e + 1;
                    continue;
                }
                if (".~HLMOPSTuv".IndexOf(c) >= 0)
                {
                    if (c == 'L') vs.PendingArt |= Art.Accent;
                    // "." è staccato, ma non in ".|" ".(" ".-" (stanghetta o legature tratteggiate)
                    else if (c == '.' && i + 1 < n && "|(-".IndexOf(line[i + 1]) < 0) vs.PendingArt |= Art.Staccato;
                    i++;
                    continue;
                }
                if (c == '{')
                {
                    int e = line.IndexOf('}', i + 1);
                    i = e < 0 ? n : e + 1;
                    continue;
                }
                if (c == '(')
                {
                    if (i + 1 < n && char.IsDigit(line[i + 1]))
                    {
                        int j = i + 1;
                        int p = ReadInt(line, ref j), q = 0, r = p;
                        if (j < n && line[j] == ':')
                        {
                            j++;
                            if (j < n && char.IsDigit(line[j])) q = ReadInt(line, ref j);
                            if (j < n && line[j] == ':') { j++; if (j < n && char.IsDigit(line[j])) r = ReadInt(line, ref j); }
                        }
                        if (q == 0)
                        {
                            bool compound = vs.MeterDen == 8 && vs.MeterNum % 3 == 0 && vs.MeterNum > 3;
                            q = p == 2 ? 3 : p == 3 ? 2 : p == 4 ? 3 : p == 6 ? 2 : p == 8 ? 3 : compound ? 3 : 2;
                        }
                        if (p > 0) { vs.TupP = p; vs.TupQ = q; vs.TupLeft = vs.TupR = r; }
                        i = j;
                        continue;
                    }
                    i++;   // legatura di portamento: non cambia i tempi, solo il modo di suonare
                    if (vs.SlurDepth++ == 0) { vs.SlurBars = 0; vs.SlurElems.Clear(); }
                    continue;
                }
                if (c == ')')
                {
                    i++;
                    if (vs.SlurDepth > 0 && --vs.SlurDepth == 0 && vs.LastElem != null) vs.LastElem.Slur = false;
                    continue;
                }
                if (c == '-')
                {
                    if (vs.LastElem != null) foreach (var h in vs.LastElem.Notes) h.Tie = true;
                    i++;
                    continue;
                }
                if (c == '>' || c == '<')
                {
                    int cnt = 0;
                    while (i < n && line[i] == c) { cnt++; i++; }
                    // A>B: A dura 3/2, B 1/2; A>>B: 7/4 e 1/4
                    int bigNum = cnt == 1 ? 3 : cnt == 2 ? 7 : 15, bigDen = cnt == 1 ? 2 : cnt == 2 ? 4 : 8;
                    int smallNum = cnt == 1 ? 1 : 1, smallDen = cnt == 1 ? 2 : cnt == 2 ? 4 : 8;
                    var last = vs.LastElem;
                    if (last != null && last.MeasureIndex == vs.Voice.Measures.Count && vs.Cur.Elems.Count > 0 && vs.Cur.Elems[vs.Cur.Elems.Count - 1] == last)
                    {
                        int oldDur = last.Dur;
                        int newDur = c == '>' ? oldDur * bigNum / bigDen : oldDur * smallNum / smallDen;
                        vs.Cur.Elems.RemoveAt(vs.Cur.Elems.Count - 1);
                        t.Elems.Remove(last);
                        vs.Pos -= oldDur;
                        last.Broken = true;
                        // si riaggiunge con la nuova durata (eventualmente spezzata in note legate)
                        AddElem(t, vs, last, newDur, newDur);
                    }
                    if (c == '>') { vs.BrokenNum = smallNum; vs.BrokenDen = smallDen; }
                    else { vs.BrokenNum = bigNum; vs.BrokenDen = bigDen; }
                    continue;
                }
                if (c == '[' && i + 2 < n && char.IsLetter(line[i + 1]) && line[i + 2] == ':')
                {
                    int e = line.IndexOf(']', i);
                    if (e < 0) e = n;
                    InlineField(t, vs, line.Substring(i + 1, e - i - 1));
                    i = Math.Min(n, e + 1);
                    continue;
                }
                if (c == '[' && i + 1 < n && char.IsDigit(line[i + 1]))
                {
                    int j = i + 1;
                    vs.PendingEnding = ReadInt(line, ref j);
                    while (j < n && (line[j] == ',' || line[j] == '-' || char.IsDigit(line[j]))) j++;
                    i = j;
                    continue;
                }
                if (c == '|' || c == ':' || (c == '[' && i + 1 < n && line[i + 1] == '|'))
                {
                    int j = i;
                    // "[" fa parte della stanghetta solo in "[|" e nei finali "|[1"; in "|[CEG]" e "|[K:G]" apre un accordo o un campo
                    while (j < n && (line[j] == '|' || line[j] == ':' || line[j] == ']' || (line[j] == '[' && j + 1 < n && (line[j + 1] == '|' || char.IsDigit(line[j + 1]))))) j++;
                    string bar = line.Substring(i, j - i).Trim();
                    i = j;
                    int ending = 0;
                    if (i < n && char.IsDigit(line[i]))
                    {
                        ending = ReadInt(line, ref i);
                        while (i < n && (line[i] == ',' || line[i] == '-' || char.IsDigit(line[i]))) i++;
                    }
                    Bar(vs, bar);
                    if (ending > 0) { if (vs.Cur != null && vs.Cur.Elems.Count == 0) vs.Cur.Ending = ending; else vs.PendingEnding = ending; }
                    vs.Space = true;
                    continue;
                }

                // Nota, accordo o pausa
                int srcStart = i;
                var el = new Elem { Voice = vs.Voice, SpaceBefore = vs.Space };
                int lenNum = 1, lenDen = 1;
                bool ok = true;
                if (c == '[')
                {
                    int e = line.IndexOf(']', i);
                    if (e < 0) { err(L.T("accordo non chiuso", "unclosed chord")); break; }
                    int j = i + 1;
                    bool first = true;
                    while (j < e)
                    {
                        if (line[j] == ' ' || line[j] == '-' || line[j] == '(' || line[j] == ')' || ".~".IndexOf(line[j]) >= 0) { if (line[j] == '-') { if (el.Notes.Count > 0) el.Notes[el.Notes.Count - 1].Tie = true; } j++; continue; }
                        if (line[j] == '!' ) { int e2 = line.IndexOf('!', j + 1); j = e2 < 0 || e2 > e ? e : e2 + 1; continue; }
                        int nn, nd;
                        int hs = j;
                        var h = ReadPitch(vs, line, ref j);
                        if (h == null) { err(L.F("carattere inatteso \"{0}\" nell'accordo", "unexpected character \"{0}\" in chord", line[j])); j++; continue; }
                        h.SrcStart = offset + hs; h.SrcEnd = offset + j;
                        ReadLength(line, ref j, out nn, out nd);
                        h.FullEnd = offset + j;
                        if (nn != 1 || nd != 1) el.InnerLen = true;
                        if (first) { lenNum = nn; lenDen = nd; first = false; }
                        el.Notes.Add(h);
                    }
                    i = e + 1;
                    el.LenStart = offset + i;
                    int on, od;
                    ReadLength(line, ref i, out on, out od);
                    lenNum *= on; lenDen *= od;
                    if (el.Notes.Count == 0) { el.IsRest = true; el.Invisible = true; }
                }
                else if (c == 'z' || c == 'x')
                {
                    el.IsRest = true; el.Invisible = c == 'x';
                    i++;
                    el.LenStart = offset + i;
                    ReadLength(line, ref i, out lenNum, out lenDen);
                }
                else if (c == 'Z' || c == 'X')
                {
                    i++;
                    int count = 1;
                    if (i < n && char.IsDigit(line[i])) count = ReadInt(line, ref i);
                    for (int k = 0; k < count; k++)
                    {
                        if (vs.Cur.Elems.Count > 0) Bar(vs, "|");
                        int len = Math.Max(1, Tune.Whole * vs.MeterNum / Math.Max(1, vs.MeterDen));
                        var r = new Elem { Voice = vs.Voice, IsRest = true, BarRest = true, Invisible = c == 'X', SrcStart = offset + srcStart, SrcEnd = offset + i, UnitTicks = Tune.Whole * vs.UnitNum / Math.Max(1, vs.UnitDen) };
                        AddElem(t, vs, r, len, len);
                        vs.Cur.SrcStart = offset + srcStart; vs.Cur.SrcEnd = offset + i; vs.Cur.Shared = count > 1;
                        if (k < count - 1) Bar(vs, "|");
                    }
                    vs.Space = false;
                    continue;
                }
                else if ("^_=ABCDEFGabcdefg".IndexOf(c) >= 0)
                {
                    var h = ReadPitch(vs, line, ref i);
                    if (h == null) { err(L.F("nota non valida vicino a \"{0}\"", "invalid note near \"{0}\"", line.Substring(srcStart, Math.Min(6, n - srcStart)))); i = srcStart + 1; continue; }
                    el.Notes.Add(h);
                    h.SrcStart = offset + srcStart; h.SrcEnd = h.FullEnd = offset + i;
                    el.LenStart = offset + i;
                    ReadLength(line, ref i, out lenNum, out lenDen);
                }
                else ok = false;

                if (!ok)
                {
                    err(L.F("carattere \"{0}\" non riconosciuto", "unrecognised character \"{0}\"", c));
                    i++;
                    continue;
                }

                el.SrcStart = offset + srcStart;
                el.SrcEnd = offset + i;
                el.LenNum = lenNum; el.LenDen = lenDen;
                el.UnitTicks = Tune.Whole * vs.UnitNum / Math.Max(1, vs.UnitDen);
                el.Broken = vs.BrokenNum != vs.BrokenDen;
                // Durata: unità L * lunghezza * (> <) * terzina
                long num = (long)Tune.Whole * vs.UnitNum * lenNum * vs.BrokenNum;
                long den = (long)vs.UnitDen * lenDen * vs.BrokenDen;
                vs.BrokenNum = vs.BrokenDen = 1;
                int written = (int)(num / Math.Max(1, den));
                if (written <= 0) { err(L.T("durata non valida", "invalid length")); continue; }
                int actual = written;
                if (vs.TupLeft > 0)
                {
                    el.Tuplet = vs.TupP;
                    actual = written * vs.TupQ / vs.TupP;
                    el.TupletStart = vs.TupLeft == vs.TupR;
                    vs.TupLeft--;
                    el.TupletEnd = vs.TupLeft == 0;
                }
                el.ChordSym = vs.PendingChord; vs.PendingChord = null;
                el.Dyn = vs.PendingDyn; vs.PendingDyn = null;
                el.Velocity = vs.Velocity;
                el.Hair = vs.PendingHair; vs.PendingHair = 0;
                el.HairEnd = vs.PendingHairEnd; vs.PendingHairEnd = false;
                if (!el.IsRest) el.Art = vs.PendingArt;
                el.Slur = vs.SlurDepth > 0;
                vs.PendingArt = 0;
                if (vs.Voice.Drums) ApplyDrumMap(vs.Voice, el, line, srcStart, i);
                AddElem(t, vs, el, written, actual);
                vs.Space = false;
            }
            if (inTok) vs.Cur.SrcEnd = offset + i;
        }

        static void ApplyDrumMap(Voice v, Elem el, string line, int a, int b)
        {
            // La mappa usa il nome della nota come è scritto nell'ABC (es. "F", "^g")
            foreach (var h in el.Notes)
            {
                foreach (var kv in v.DrumMap)
                {
                    int dummy = 0;
                    var vs = new VState { Key = new KeySig() };
                    var mh = ReadPitch(vs, kv.Key, ref dummy);
                    if (mh != null && mh.Step == h.Step && (mh.ShownAcc == h.ShownAcc || (mh.ShownAcc == 0 && h.ShownAcc == 3) || (mh.ShownAcc == 3 && h.ShownAcc == 0))) { h.Midi = kv.Value; break; }
                }
            }
        }

        // Altezza scritta come nella mappa della batteria ("F", "^g"), o null
        public static NoteHead PitchOf(string s)
        {
            int i = 0;
            return ReadPitch(new VState { Key = new KeySig() }, s, ref i);
        }

        static int ReadInt(string s, ref int i)
        {
            int v = 0;
            while (i < s.Length && char.IsDigit(s[i]) && v < 100000) { v = v * 10 + (s[i] - '0'); i++; }
            return v;
        }

        public static void ReadLength(string s, ref int i, out int num, out int den)
        {
            num = 1; den = 1;
            if (i < s.Length && char.IsDigit(s[i])) num = Math.Max(1, ReadInt(s, ref i));
            while (i < s.Length && s[i] == '/')
            {
                i++;
                if (i < s.Length && char.IsDigit(s[i])) den *= Math.Max(1, ReadInt(s, ref i));
                else den *= 2;
            }
        }

        static NoteHead ReadPitch(VState vs, string s, ref int i)
        {
            int acc = 0; bool hasAcc = false, natural = false;
            int start = i;
            while (i < s.Length && (s[i] == '^' || s[i] == '_' || s[i] == '='))
            {
                hasAcc = true;
                if (s[i] == '^') acc++; else if (s[i] == '_') acc--; else natural = true;
                i++;
            }
            if (i >= s.Length) { i = start; return null; }
            char c = s[i];
            int li = "CDEFGAB".IndexOf(char.ToUpperInvariant(c));
            if (li < 0 || !char.IsLetter(c) || c > 'g' || (char.IsUpper(c) && c > 'G')) { i = start; return null; }
            int octave = char.IsUpper(c) ? 4 : 5;
            i++;
            while (i < s.Length && (s[i] == '\'' || s[i] == ','))
            {
                octave += s[i] == '\'' ? 1 : -1;
                i++;
            }
            var h = new NoteHead { Step = octave * 7 + li };
            int semis;
            if (hasAcc)
            {
                semis = natural ? 0 : acc;
                h.ShownAcc = natural ? 3 : Math.Max(-2, Math.Min(2, acc));
                if (vs.BarAcc != null) vs.BarAcc[h.Step] = semis;
            }
            else
            {
                int a;
                semis = vs.BarAcc != null && vs.BarAcc.TryGetValue(h.Step, out a) ? a : vs.Key.AccFor(li);
            }
            h.Midi = (octave + 1) * 12 + LetterSemis[li] + semis;
            return h;
        }

        // Legatura di portamento mai chiusa (errore di scrittura): si ignora
        static void DropSlur(VState vs)
        {
            foreach (var e in vs.SlurElems) e.Slur = false;
            vs.SlurElems.Clear();
            vs.SlurDepth = 0;
        }

        // Articolazioni e forcelle scritte per esteso: !staccato!, !accent!, !<(! ... !<)!
        static void Decoration(VState vs, string d)
        {
            switch (d)
            {
                case "staccato": case "wedge": vs.PendingArt |= Art.Staccato; break;
                case "accent": case ">": case "emphasis": case "sfz": vs.PendingArt |= Art.Accent; break;
                case "marcato": case "^": vs.PendingArt |= Art.Marcato; break;
                case "tenuto": vs.PendingArt |= Art.Tenuto; break;
                case "<(": case "crescendo(": vs.PendingHair = 1; vs.PendingHairEnd = false; break;
                case ">(": case "diminuendo(": vs.PendingHair = -1; vs.PendingHairEnd = false; break;
                case "<)": case "crescendo)": case ">)": case "diminuendo)": vs.PendingHairEnd = true; break;
            }
        }

        public static int DynVelocity(string d)
        {
            switch (d)
            {
                case "pppp": return 20;
                case "ppp": return 30;
                case "pp": return 42;
                case "p": return 55;
                case "mp": return 68;
                case "mf": return 82;
                case "f": return 96;
                case "ff": return 110;
                case "fff": return 120;
                case "ffff": return 127;
                default: return 0;
            }
        }

        static void InlineField(Tune t, VState vs, string f)
        {
            char k = f[0];
            string val = f.Substring(2).Trim();
            if (k == 'K')
            {
                Clef clef; bool hasClef;
                vs.Key = ParseKey(val, out clef, out hasClef);
                vs.PendingKeyChange = true;
                if (vs.Cur != null && vs.Cur.Elems.Count == 0) { vs.Cur.Key = vs.Key; vs.Cur.KeyChanged = true; vs.PendingKeyChange = false; }
                if (hasClef) { vs.Voice.Clef = clef; vs.Voice.ClefExplicit = true; }
            }
            else if (k == 'M')
            {
                ParseMeter(val, out vs.MeterNum, out vs.MeterDen, out vs.MeterSym);
                if (vs.Cur != null && vs.Cur.Elems.Count == 0) { SetMeter(vs.Cur, vs); vs.Cur.MeterChanged = true; }
                else vs.PendingMeterChange = true;
            }
            else if (k == 'L')
            {
                int n, d;
                if (ParseFraction(val, out n, out d)) { vs.UnitNum = n; vs.UnitDen = d; }
            }
            else if (k == 'Q')
            {
                int q = ParseTempo(val);
                if (q > 0) { vs.Tempo = q; if (vs.Cur != null && vs.Cur.Elems.Count == 0) vs.Cur.Tempo = q; }
            }
        }

        static void SetMeter(Measure m, VState vs) { m.MeterNum = vs.MeterNum; m.MeterDen = vs.MeterDen; m.MeterSym = vs.MeterSym; }

        static void NewMeasure(VState vs)
        {
            var m = new Measure { Key = vs.Key, Tempo = vs.Tempo };
            SetMeter(m, vs);
            if (vs.PendingKeyChange) { m.KeyChanged = true; vs.PendingKeyChange = false; }
            if (vs.PendingMeterChange) { m.MeterChanged = true; vs.PendingMeterChange = false; }
            if (vs.PendingRepeatStart) { m.RepeatStart = true; vs.PendingRepeatStart = false; }
            if (vs.PendingEnding > 0) { m.Ending = vs.PendingEnding; vs.PendingEnding = 0; }
            vs.Cur = m;
            vs.Pos = 0;
            vs.BarAcc = new Dictionary<int, int>();
        }

        static void Bar(VState vs, string bar)
        {
            bool repEnd = bar.StartsWith(":") || bar.Contains(":|") || bar == "::";
            bool repStart = bar.EndsWith(":") || bar.Contains("|:") || bar == "::";
            if (vs.Cur.Elems.Count == 0)
            {
                // barra all'inizio della riga o della voce: non chiude una battuta vuota
                vs.Cur.SrcStart = vs.Cur.SrcEnd = -1;
                if (repEnd && vs.Voice.Measures.Count > 0)
                {
                    var prev = vs.Voice.Measures[vs.Voice.Measures.Count - 1];
                    prev.RepeatEnd = true;
                    prev.EndBar = ":|";
                }
                if (repStart) { vs.Cur.RepeatStart = true; }
                if (vs.PendingEnding > 0) { vs.Cur.Ending = vs.PendingEnding; vs.PendingEnding = 0; }
                return;
            }
            string end = repEnd ? ":|" : bar.Contains("]") ? "|]" : bar.Contains("||") || bar == "[|" ? "||" : "|";
            CloseMeasure(vs, end, repEnd);
            if (repStart) vs.Cur.RepeatStart = true;
        }

        static void CloseMeasure(VState vs, string endBar, bool repEnd)
        {
            var m = vs.Cur;
            m.Length = vs.Pos;
            m.EndBar = endBar;
            m.RepeatEnd = repEnd;
            if (vs.SlurDepth > 0 && ++vs.SlurBars > 8) DropSlur(vs);
            vs.Voice.Measures.Add(m);
            NewMeasure(vs);
        }

        // Aggiunge l'elemento alla battuta; se la durata scritta non è rappresentabile con una figura,
        // lo spezza in più figure legate (es. 5/8 = 1/2 + 1/8).
        static void AddElem(Tune t, VState vs, Elem el, int written, int actual)
        {
            if (vs.Cur == null) NewMeasure(vs);
            int bas = 0, dots = 0;
            if (el.BarRest || el.Tuplet > 0 || Writable(written, out bas, out dots))
            {
                if (el.BarRest) { bas = Tune.Whole; dots = 0; }
                else if (!Writable(written, out bas, out dots)) Writable(LargestWritable(written), out bas, out dots);
                el.Base = bas; el.Dots = dots;
                Place(t, vs, el, actual);
                return;
            }
            int left = written;
            Elem prev = null;
            bool firstPiece = true;
            while (left > 0)
            {
                int piece = LargestWritable(left);
                Writable(piece, out bas, out dots);
                var e = firstPiece ? el : new Elem
                {
                    Voice = el.Voice, IsRest = el.IsRest, Invisible = el.Invisible, Velocity = el.Velocity, Art = el.Art, Slur = el.Slur,
                    SrcStart = el.SrcStart, SrcEnd = el.SrcEnd, Piece = true,
                    Notes = el.Notes.Select(h => new NoteHead { Step = h.Step, Midi = h.Midi, ShownAcc = 0, Tie = h.Tie }).ToList()
                };
                e.Base = bas; e.Dots = dots;
                if (prev != null && !prev.IsRest) foreach (var h in prev.Notes) h.Tie = true;
                Place(t, vs, e, piece);
                prev = e;
                left -= piece;
                firstPiece = false;
            }
        }

        static void Place(Tune t, VState vs, Elem el, int dur)
        {
            el.Dur = dur;
            el.Start = vs.Pos;
            el.MeasureIndex = vs.Voice.Measures.Count;
            el.Id = t.Elems.Count;
            t.Elems.Add(el);
            vs.Cur.Elems.Add(el);
            vs.Pos += dur;
            vs.LastElem = el;
            if (vs.SlurDepth > 0) vs.SlurElems.Add(el);
            // le sillabe vanno sulle note scritte (non sulle pause né sui pezzi di una nota spezzata);
            // con > < la nota si riaggiunge: non va contata due volte
            var le = vs.LyricElems;
            if (!el.IsRest && !el.Piece && (le.Count == 0 || le[le.Count - 1] != el)) le.Add(el);
        }

        // Riga w: (ABC 2.1, 4.15): una sillaba per nota, nell'ordine.
        // spazio = nota dopo, "-" divide le sillabe, "_" tiene la sillaba sulla nota dopo, "*" salta una nota,
        // "~" spazio dentro la sillaba, "\-" trattino scritto, "|" va alla battuta dopo.
        // Più righe w: di seguito sono le strofe.
        static int Lyrics(Tune t, VState vs, string text)
        {
            var els = vs.LyricElems;
            int verse = vs.LyricVerse++;
            vs.AfterLyrics = true;
            int idx = 0, extra = 0;
            Lyric last = null;
            var sb = new StringBuilder();
            Action<Lyric> put = ly =>
            {
                if (idx >= els.Count) { idx++; if (ly == null || ly.Text.Length > 0) extra++; return; }
                var el = els[idx++];
                if (ly == null) return;
                while (el.Lyrics.Count <= verse) el.Lyrics.Add(null);
                el.Lyrics[verse] = ly;
            };
            Action<bool> flush = hyphen =>
            {
                if (sb.Length == 0) return;
                var ly = new Lyric { Text = sb.ToString(), Hyphen = hyphen, HyphenBefore = last != null && last.Hyphen };
                sb.Clear();
                put(ly);
                last = ly;
            };
            char prev = ' ';
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '%') break;
                if (c == '\\' && i + 1 < text.Length) { sb.Append(text[++i]); prev = 'x'; continue; }
                if (char.IsWhiteSpace(c)) flush(false);
                else if (c == '-')
                {
                    if (sb.Length > 0) flush(true);
                    else if (prev == '-')
                    {
                        // "--": la nota resta senza sillaba, ma la parola continua
                        var ly = new Lyric { Text = "", Hyphen = true, HyphenBefore = true };
                        put(ly);
                        last = ly;
                    }
                    else if (last != null) last.Hyphen = true;
                }
                else if (c == '_')
                {
                    flush(false);
                    if (idx < els.Count && last != null) last.ExtendTo = els[idx];
                    put(null);
                }
                else if (c == '*') { flush(false); put(null); }
                else if (c == '|')
                {
                    flush(false);
                    if (idx > 0 && idx < els.Count)
                    {
                        int mi = els[idx - 1].MeasureIndex;
                        while (idx < els.Count && els[idx].MeasureIndex == mi) idx++;
                    }
                }
                else if (c == '~') sb.Append(' ');
                else sb.Append(c);
                prev = c;
            }
            flush(false);
            if (extra > 0 && t.Warnings.Count < 40)
                t.Warnings.Add(L.F("Voce {0}: il testo \"{1}\" ha {2} sillabe in più delle note", "Voice {0}: the lyrics \"{1}\" have {2} more syllables than notes",
                    VoiceLabel(vs.Voice), text.Trim().Length > 30 ? text.Trim().Substring(0, 30) + "…" : text.Trim(), extra));
            return extra;
        }

        // Controlli finali: chiavi automatiche, durata delle battute, numero di battute per voce
        static void Finish(Tune t)
        {
            var exp = new Dictionary<int, int>();
            foreach (var v in t.Voices)
            {
                if (!v.ClefExplicit && !v.Drums)
                {
                    var notes = v.Measures.SelectMany(m => m.Elems).SelectMany(e => e.Notes).ToList();
                    if (notes.Count > 0 && notes.Average(h => h.Midi) < 55) v.Clef = Clef.Bass;
                }
                if (v.Drums && !v.ClefExplicit) v.Clef = Clef.Perc;
                if (string.IsNullOrEmpty(v.Name) && t.Voices.Count > 1) v.Name = "";
                for (int i = 0; i < v.Measures.Count; i++)
                {
                    var m = v.Measures[i];
                    int expected = t.BarLength(m.MeterNum, m.MeterDen);
                    bool pickup = i == 0 && m.Length < expected;
                    bool last = i == v.Measures.Count - 1;
                    if (m.Length != expected && !pickup && !(last && m.Length < expected) && t.Warnings.Count < 40)
                        t.Warnings.Add(L.F("Voce {0}, battuta {1}: dura {2} invece di {3}", "Voice {0}, bar {1}: lasts {2} instead of {3}",
                            VoiceLabel(v), i + 1, Frac(m.Length), Frac(expected)));
                }
            }
            if (t.Voices.Count > 1)
            {
                int max = t.Voices.Max(v => v.Measures.Count);
                foreach (var v in t.Voices)
                    if (v.Measures.Count != max)
                        t.Warnings.Add(L.F("La voce {0} ha {1} battute, le altre fino a {2}", "Voice {0} has {1} bars, others up to {2}", VoiceLabel(v), v.Measures.Count, max));
            }
        }

        public static string VoiceLabel(Voice v) { return string.IsNullOrEmpty(v.Name) ? v.Id : v.Name; }

        // 1440 tick -> "3/4"
        public static string Frac(int ticks)
        {
            int n = ticks, d = Tune.Whole;
            int g = Gcd(n, d);
            return g == 0 ? "0" : (n / g) + "/" + (d / g);
        }

        static int Gcd(int a, int b) { while (b != 0) { int x = a % b; a = b; b = x; } return Math.Abs(a); }
    }
}
