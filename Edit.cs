// Modifica diretta delle note dallo spartito: altezza, alterazioni, durata, cancellazione, pause che diventano note.
// Ogni operazione diventa una lista di piccole sostituzioni nel testo ABC (con "\n"), così il resto del brano non cambia
// di una virgola. Le alterazioni in ABC valgono fino alla fine della battuta: dopo ogni modifica si riscrivono, dove
// serve, quelle delle note seguenti della stessa battuta, che devono continuare a suonare come prima.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CorbolMusic
{
    class TextEdit
    {
        public int Start, Len;
        public string Ins;

        public TextEdit(int start, int end, string ins) { Start = start; Len = end - start; Ins = ins; }

        public static string Apply(string text, IEnumerable<TextEdit> edits)
        {
            var sb = new StringBuilder(text);
            foreach (var e in edits.OrderByDescending(x => x.Start).ThenByDescending(x => x.Len))
                sb.Remove(e.Start, e.Len).Insert(e.Start, e.Ins);
            return sb.ToString();
        }
    }

    // Altezza scritta: grado diatonico (come NoteHead.Step) e alterazione in semitoni
    class Pitch
    {
        public int Step, Alter;
        public Pitch(int step, int alter) { Step = step; Alter = alter; }
        public int Midi { get { return NaturalMidi(Step) + Alter; } }

        static readonly int[] Semis = { 0, 2, 4, 5, 7, 9, 11 };
        public static int NaturalMidi(int step) { return (step / 7 + 1) * 12 + Semis[step % 7]; }

        // "Sol4" in italiano, "G4" in inglese
        public static string LetterName(int step)
        {
            if (step < 0) return "";
            string[] it = { "Do", "Re", "Mi", "Fa", "Sol", "La", "Si" };
            return (L.Code == "it" ? it[step % 7] : "CDEFGAB"[step % 7].ToString()) + (step / 7);
        }

        public static string Name(NoteHead h)
        {
            string s = LetterName(h.Step);
            int cut = s.Length;
            while (cut > 0 && char.IsDigit(s[cut - 1])) cut--;
            string acc = h.Alter == 1 ? "♯" : h.Alter == -1 ? "♭" : h.Alter == 2 ? "♯♯" : h.Alter == -2 ? "♭♭" : "";
            return s.Substring(0, cut) + acc + s.Substring(cut);
        }

        // Nome ABC senza alterazione: C, C c c'
        public string Letter()
        {
            int oct = Step / 7;
            char c = "CDEFGAB"[Step % 7];
            return oct >= 5 ? char.ToLowerInvariant(c) + new string('\'', oct - 5) : c + new string(',', 4 - oct);
        }

        public static string AccPrefix(int alter) { return alter == 0 ? "=" : alter > 0 ? new string('^', Math.Min(2, alter)) : new string('_', Math.Min(2, -alter)); }

        static readonly int[] SharpLetter = { 0, 0, 1, 1, 2, 3, 3, 4, 4, 5, 5, 6 }, FlatLetter = { 0, 1, 1, 2, 2, 3, 4, 4, 5, 5, 6, 6 };

        // Nota MIDI -> altezza scritta: nota della tonalità se c'è, altrimenti diesis salendo e bemolle scendendo
        public static Pitch FromMidi(int midi, KeySig key, bool up)
        {
            int pc = midi % 12;
            for (int li = 0; li < 7; li++)
            {
                int a = key.AccFor(li);
                if ((Semis[li] + a + 12) % 12 == pc) return Make(midi, li, a);
            }
            int letter = up ? SharpLetter[pc] : FlatLetter[pc];
            int alter = Semis[letter] == pc ? 0 : up ? 1 : -1;
            return Make(midi, letter, alter);
        }

        static Pitch Make(int midi, int letter, int alter) { return new Pitch(((midi - Semis[letter] - alter) / 12 - 1) * 7 + letter, alter); }
    }

    enum MoveKind { Diatonic, Semitone, Octave, Accidental }

    static class NoteEdit
    {
        // Figure per i comandi "più lunga" e "più corta", in tick
        public static readonly int[] Lengths = { 60, 120, 180, 240, 360, 480, 720, 960, 1440, 1920 };

        static List<Elem> Sequence(Voice v) { return v.Measures.SelectMany(m => m.Elems).ToList(); }

        // Una nota spezzata in più figure (5/8 = minima + croma) nel testo è una sola: si lavora sul primo pezzo
        public static Elem Original(Elem el)
        {
            if (!el.Piece || el.MeasureIndex >= el.Voice.Measures.Count) return el;
            return el.Voice.Measures[el.MeasureIndex].Elems.FirstOrDefault(x => !x.Piece && x.SrcStart == el.SrcStart) ?? el;
        }

        public static NoteHead Original(Elem el, NoteHead h)
        {
            if (h == null || !el.Piece) return h;
            int i = el.Notes.IndexOf(h);
            var o = Original(el);
            return i >= 0 && i < o.Notes.Count ? o.Notes[i] : null;
        }

        // Note di una sezione (senza i pezzi delle note spezzate)
        public static List<Elem> ElemsOf(Tune t, ScoreRegion r)
        {
            var res = new List<Elem>();
            for (int v = r.V0; v <= r.V1 && v < t.Voices.Count; v++)
                for (int m = r.M0; m <= r.M1 && m < t.Voices[v].Measures.Count; m++)
                    res.AddRange(t.Voices[v].Measures[m].Elems.Where(e => !e.Piece));
            return res;
        }

        static void AddTied(Elem el, NoteHead h, Dictionary<NoteHead, Elem> set)
        {
            var seq = Sequence(el.Voice);
            int at = seq.IndexOf(el);
            if (at < 0) return;
            set[h] = el;
            var cur = h;
            for (int i = at; cur.Tie && i + 1 < seq.Count; i++)
            {
                var nx = seq[i + 1].Notes.FirstOrDefault(x => x.Midi == h.Midi);
                if (nx == null) break;
                set[nx] = seq[i + 1];
                cur = nx;
            }
            for (int i = at - 1; i >= 0; i--)
            {
                var pv = seq[i].Notes.FirstOrDefault(x => x.Midi == h.Midi && x.Tie);
                if (pv == null) break;
                set[pv] = seq[i];
            }
        }

        // Cambia l'altezza delle note. withTied: anche le note legate a queste (altrimenti la legatura si romperebbe).
        // null = non si può (nota fuori dall'estensione, o comando che non vale per la batteria).
        public static List<TextEdit> Move(Tune t, string text, List<Elem> elems, NoteHead only, MoveKind kind, int n, bool withTied, out string why)
        {
            why = null;
            var edits = new List<TextEdit>();
            var set = new Dictionary<NoteHead, Elem>();
            foreach (var e in elems)
                foreach (var h in e.Notes)
                {
                    if (only != null && h != only) continue;
                    if (withTied) AddTied(e, h, set); else set[h] = e;
                }
            var targets = new Dictionary<NoteHead, Pitch>();
            var bars = new HashSet<Measure>();
            foreach (var kv in set)
            {
                var h = kv.Key;
                var el = kv.Value;
                if (el.Piece || h.SrcStart < 0) continue;   // ci pensa il primo pezzo
                var m = el.Voice.Measures[el.MeasureIndex];
                if (el.Voice.Drums && el.Voice.DrumMap.Count > 0)
                {
                    if (kind == MoveKind.Octave || kind == MoveKind.Accidental) { why = L.T("Nella batteria ogni riga è uno strumento: usa ↑ e ↓.", "In the drums each line is an instrument: use ↑ and ↓."); return null; }
                    string tok = DrumMove(el.Voice, h, n);
                    if (tok == null) { why = L.T("Non ci sono altri pezzi della batteria in quella direzione.", "There are no more drum sounds that way."); return null; }
                    edits.Add(new TextEdit(h.SrcStart, h.SrcEnd, tok));
                    continue;
                }
                Pitch p;
                if (kind == MoveKind.Diatonic) { int s = h.Step + n; p = new Pitch(s, s < 0 ? 0 : m.Key.AccFor(s % 7)); }
                else if (kind == MoveKind.Octave) p = new Pitch(h.Step + 7 * n, h.Alter);
                else if (kind == MoveKind.Accidental) p = new Pitch(h.Step, n);
                else p = Pitch.FromMidi(Math.Max(0, h.Midi + n), m.Key, n > 0);
                if (p.Step < 7 || p.Midi < 12 || p.Midi > 120) { why = L.T("La nota uscirebbe dall'estensione.", "The note would be out of range."); return null; }
                targets[h] = p;
                bars.Add(m);
            }
            foreach (var m in bars) Rewrite(text, m, targets, null, null, edits);
            return edits;
        }

        // Il pezzo della batteria più vicino a n gradi di distanza, nella mappa della voce
        static string DrumMove(Voice v, NoteHead h, int n)
        {
            string best = null;
            int bd = int.MaxValue, pos = h.Step * 4 + (h.ShownAcc == 1 ? 1 : h.ShownAcc == -1 ? -1 : 0);
            foreach (var k in v.DrumMap.Keys)
            {
                var kh = AbcParser.PitchOf(k);
                if (kh == null) continue;
                int d = kh.Step * 4 + (kh.ShownAcc == 1 ? 1 : kh.ShownAcc == -1 ? -1 : 0) - pos;
                if (d == 0 || Math.Sign(d) != Math.Sign(n)) continue;
                int dist = Math.Abs(d - n * 4);
                if (dist < bd) { bd = dist; best = k; }
            }
            return best;
        }

        // Riscrive le altezze di una battuta: quelle cambiate (targets), e le alterazioni delle altre dove adesso servirebbero diverse.
        // removed: elementi che spariscono; fills: pause che diventano note.
        static void Rewrite(string text, Measure m, Dictionary<NoteHead, Pitch> targets, HashSet<Elem> removed, Dictionary<Elem, Pitch> fills, List<TextEdit> edits)
        {
            var acc = new Dictionary<int, int>();   // grado -> alterazione in vigore
            Func<Pitch, bool, string> write = (p, keepExplicit) =>
            {
                int now;
                if (!acc.TryGetValue(p.Step, out now)) now = m.Key.AccFor(p.Step % 7);
                if (now == p.Alter && !keepExplicit) return p.Letter();
                acc[p.Step] = p.Alter;
                return Pitch.AccPrefix(p.Alter) + p.Letter();
            };
            foreach (var el in m.Elems)
            {
                if (el.Piece || (removed != null && removed.Contains(el))) continue;
                if (el.IsRest)
                {
                    Pitch f;
                    if (fills != null && fills.TryGetValue(el, out f))
                    {
                        if (el.BarRest) edits.Add(new TextEdit(el.SrcStart, el.SrcEnd, write(f, false) + RecordingToAbc.Len(el.Dur, Math.Max(1, el.UnitTicks))));
                        else edits.Add(new TextEdit(el.SrcStart, el.SrcStart + 1, write(f, false)));
                    }
                    continue;
                }
                if (el.Voice.Drums) continue;
                foreach (var h in el.Notes)
                {
                    if (h.SrcStart < 0) continue;
                    Pitch p;
                    bool changed = targets != null && targets.TryGetValue(h, out p);
                    p = changed ? targets[h] : new Pitch(h.Step, h.Alter);
                    string old = text.Substring(h.SrcStart, h.SrcEnd - h.SrcStart);
                    bool wasExplicit = h.ShownAcc != 0;
                    if (!changed && wasExplicit) { acc[h.Step] = h.Alter; continue; }   // resta com'è scritta
                    string tok = write(p, false);
                    if (tok != old) edits.Add(new TextEdit(h.SrcStart, h.SrcEnd, tok));
                }
            }
        }

        static bool At(string text, int i, char c) { return i >= 0 && i < text.Length && text[i] == c; }

        // Note -> pause della stessa durata
        public static List<TextEdit> ToRests(Tune t, string text, List<Elem> elems)
        {
            var edits = new List<TextEdit>();
            var gone = new HashSet<Elem>(elems.Where(e => !e.IsRest && !e.Piece));
            foreach (var el in gone)
            {
                int end = el.SrcEnd;
                if (At(text, end, '-')) end++;   // legatura verso la nota dopo
                edits.Add(new TextEdit(el.SrcStart, end, "z" + RecordingToAbc.Len(el.LenNum, el.LenDen)));
                // legatura dalla nota prima
                var seq = Sequence(el.Voice);
                int i = seq.IndexOf(el) - 1;
                if (i >= 0)
                {
                    var pv = Original(seq[i]);
                    if (!gone.Contains(pv) && !pv.IsRest && At(text, pv.SrcEnd, '-')) edits.Add(new TextEdit(pv.SrcEnd, pv.SrcEnd + 1, ""));
                }
            }
            foreach (var m in gone.Select(e => e.Voice.Measures[e.MeasureIndex]).Distinct().ToList()) Rewrite(text, m, null, gone, null, edits);
            return edits;
        }

        // Toglie una sola nota da un accordo
        public static List<TextEdit> RemoveHead(string text, Elem el, NoteHead h)
        {
            var edits = new List<TextEdit>();
            if (h.SrcStart < 0) return edits;
            int end = h.FullEnd;
            if (At(text, end, '-')) end++;
            edits.Add(new TextEdit(h.SrcStart, end, ""));
            // le alterazioni seguenti, come se la nota non ci fosse: si toglie dall'elenco solo per questo calcolo
            int i = el.Notes.IndexOf(h);
            el.Notes.RemoveAt(i);
            Rewrite(text, el.Voice.Measures[el.MeasureIndex], null, null, null, edits);
            el.Notes.Insert(i, h);
            return edits;
        }

        // Una pausa diventa una nota: l'altezza è quella della nota vicina della stessa voce
        public static List<TextEdit> Fill(Tune t, string text, Elem rest, out string why)
        {
            why = null;
            var m = rest.Voice.Measures[rest.MeasureIndex];
            if (m.Shared || "zxZX".IndexOf(text[rest.SrcStart]) < 0) { why = L.T("Questa pausa vale per più battute: scrivila per esteso nel codice ABC.", "This rest spans several bars: write it out in the ABC code."); return null; }
            var edits = new List<TextEdit>();
            var seq = Sequence(rest.Voice);
            int at = seq.IndexOf(rest);
            var near = seq.Take(at).LastOrDefault(e => !e.IsRest) ?? seq.Skip(at).FirstOrDefault(e => !e.IsRest);
            if (rest.Voice.Drums && rest.Voice.DrumMap.Count > 0)
            {
                string tok = near != null && near.Notes[0].SrcStart >= 0 ? text.Substring(near.Notes[0].SrcStart, near.Notes[0].SrcEnd - near.Notes[0].SrcStart) : rest.Voice.DrumMap.Keys.First();
                if (rest.BarRest) edits.Add(new TextEdit(rest.SrcStart, rest.SrcEnd, tok + RecordingToAbc.Len(rest.Dur, Math.Max(1, rest.UnitTicks))));
                else edits.Add(new TextEdit(rest.SrcStart, rest.SrcStart + 1, tok));
                return edits;
            }
            int step = near != null ? near.Notes.Max(h => h.Step) : rest.Voice.Clef == Clef.Bass ? 22 : 34;   // riga centrale
            var fills = new Dictionary<Elem, Pitch>();
            fills[rest] = new Pitch(step, m.Key.AccFor(step % 7));
            Rewrite(text, m, null, null, fills, edits);
            return edits;
        }

        // Durata scritta dell'elemento, in tick (note spezzate comprese)
        public static int WrittenTicks(Elem el) { return el.UnitTicks * el.LenNum / Math.Max(1, el.LenDen); }

        // Cambia la durata senza cambiare quella della battuta: accorciando si aggiunge una pausa, allungando si prende
        // spazio a quello che segue nella battuta.
        public static List<TextEdit> SetLength(Tune t, string text, Elem el, int ticks, out string why)
        {
            why = null;
            var m = el.Voice.Measures[el.MeasureIndex];
            if (el.Tuplet > 0 || el.Broken) { why = L.T("La durata di terzine e ritmi puntati con > si cambia nel codice ABC o con l'assistente.", "Change the length of triplets and > rhythms in the ABC code or with the assistant."); return null; }
            if (el.InnerLen || el.LenStart < 0 || el.UnitTicks <= 0) { why = L.T("Questa durata si cambia nel codice ABC o con l'assistente.", "Change this length in the ABC code or with the assistant."); return null; }
            var edits = new List<TextEdit>();
            int total = WrittenTicks(el);
            if (ticks == total) return edits;
            string len = RecordingToAbc.Len(ticks, el.UnitTicks);
            if (ticks < total)
            {
                int end = el.SrcEnd;
                if (At(text, end, '-')) end++;
                edits.Add(new TextEdit(el.LenStart, end, len + "z" + RecordingToAbc.Len(total - ticks, el.UnitTicks)));
                return edits;
            }
            int need = ticks - total;
            var removed = new HashSet<Elem>();
            foreach (var nx in m.Elems.SkipWhile(x => x != el).Skip(1).Where(x => !x.Piece))
            {
                if (need <= 0) break;
                if (nx.Tuplet > 0 || nx.Broken || nx.LenStart < 0 || nx.InnerLen || nx.UnitTicks <= 0) { why = L.T("Subito dopo c'è una terzina o un ritmo puntato: allungala nel codice ABC o con l'assistente.", "A triplet or > rhythm follows: lengthen it in the ABC code or with the assistant."); return null; }
                int d = WrittenTicks(nx);
                if (d <= need)
                {
                    removed.Add(nx);
                    int end = nx.SrcEnd;
                    if (At(text, end, '-')) end++;
                    edits.Add(new TextEdit(nx.SrcStart, end, ""));
                    need -= d;
                }
                else
                {
                    edits.Add(new TextEdit(nx.LenStart, nx.SrcEnd, RecordingToAbc.Len(d - need, nx.UnitTicks)));
                    need = 0;
                }
            }
            int free = Math.Max(0, t.BarLength(m.MeterNum, m.MeterDen) - m.Length);   // battuta non ancora piena
            if (need > free) { why = L.T("Non c'è posto nella battuta per una durata maggiore.", "There is no room in the bar for a longer note."); return null; }
            // la legatura verso una nota che è stata assorbita non serve più
            edits.Add(new TextEdit(el.LenStart, removed.Count > 0 && At(text, el.SrcEnd, '-') ? el.SrcEnd + 1 : el.SrcEnd, len));
            Rewrite(text, m, null, removed, null, edits);
            return edits;
        }
    }
}
