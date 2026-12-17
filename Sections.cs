// Sezioni dello spartito: ogni cella (voce, battuta) ha un indirizzo, "V2 B5" = voce 2, battuta 5 (da 1, come le vede l'utente).
// Con una sezione selezionata l'assistente riceve quelle battute e rimanda solo le battute cambiate, in un blocco ```section;
// CorbolMusic le sostituisce nel testo ABC, e tutto il resto del brano resta identico.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CorbolMusic
{
    class Section
    {
        // Da aggiungere alle istruzioni del modello
        public const string Rules = @"

SELECTED SECTION
- When the message contains ""SELECTED SECTION"", the user has highlighted those bars of those voices on the score and wants to change only them. Every bar has an address: V2 B5 is bar 5 of the second voice (both count from 1).
- Reply with the short message and then ONE fenced block that starts with ```section , containing only the bars that change, one per line, like this:
```section
V2 B5: ""Am""e2 c2 A4
V2 B6: d2 f2 e4
```
- Each line is the COMPLETE new content of that bar: no bar lines or repeat signs, no V: lines, no inline fields such as [K:...], no comments. Each bar must last exactly as long as it did (count it), with the same L: unit as the tune. Accidentals last until the end of the bar. Keep chord symbols, dynamics and articulations that are not affected. If a slur or a hairpin starts in this bar and ends in a later one (or the opposite), keep its opening or closing mark in the bar.
- Use only addresses listed in the SELECTED SECTION. Do not send the tune: the app replaces those bars and keeps everything else untouched, so make the section connect well with the bars before and after it, and with the other voices.
- If a single note is selected, change only that note unless the request needs more, and send its bar.
- Only if the request clearly cannot stay inside the section (add or remove a voice or bars, change instrument, tempo, key or the whole tune), use the usual ```abc block with the complete tune instead, and say so in the message.
- If the user only asks a question about the section, send no block.";

        public ScoreRegion R;
        public string Label;            // per l'utente: "Violoncello · battute 5-6"
        public string Prompt;           // per il modello
        int[] measures;                 // battute per voce quando è partita la richiesta

        static readonly Regex FieldLine = new Regex(@"^\s*([A-Za-z]:|%)");
        static readonly Regex Inline = new Regex(@"\[[A-Za-z]:[^\]]*\]");

        // Testo di una battuta, o null se non si può sostituire da sola (Z4, battuta spezzata da altre righe, commenti)
        public static string Cell(string text, Tune t, int v, int m)
        {
            if (v >= t.Voices.Count || m >= t.Voices[v].Measures.Count) return null;
            var me = t.Voices[v].Measures[m];
            if (me.Shared || me.SrcStart < 0 || me.SrcEnd <= me.SrcStart || me.SrcEnd > text.Length) return null;
            string s = text.Substring(me.SrcStart, me.SrcEnd - me.SrcStart);
            if (s.IndexOf('%') >= 0) return null;
            if (s.IndexOf('\n') >= 0 && s.Split('\n').Skip(1).Any(l => FieldLine.IsMatch(l))) return null;
            return s.Replace("\\\n", " ").Replace('\n', ' ').Trim();
        }

        // Nome della sezione per l'utente
        public static string Describe(Tune t, ScoreRegion r, Elem el, NoteHead head)
        {
            if (t == null || r == null || r.V0 >= t.Voices.Count) return "";
            int v1 = Math.Min(r.V1, t.Voices.Count - 1);
            var parts = new List<string>();
            parts.Add(r.M0 == r.M1 ? L.F("battuta {0}", "bar {0}", r.M0 + 1) : L.F("battute {0}-{1}", "bars {0}-{1}", r.M0 + 1, r.M1 + 1));
            if (t.Voices.Count > 1)
            {
                if (r.V0 == 0 && v1 == t.Voices.Count - 1) parts.Add(L.T("tutte le voci", "all voices"));
                else parts.Add(string.Join(" + ", t.Voices.Skip(r.V0).Take(v1 - r.V0 + 1).Select(AbcParser.VoiceLabel)));
            }
            if (el != null)
            {
                if (el.IsRest) parts.Add(L.T("pausa", "rest"));
                else if (el.Voice.Drums) parts.Add(L.T("colpo di batteria", "drum hit"));
                else if (head != null) parts.Add(L.F("nota {0} dell'accordo", "note {0} of the chord", Pitch.Name(head)));
                else if (el.Notes.Count > 1) parts.Add(L.T("accordo", "chord") + " " + string.Join(" ", el.Notes.OrderBy(h => h.Midi).Select(Pitch.Name)));
                else parts.Add(L.T("nota", "note") + " " + Pitch.Name(el.Notes[0]));
            }
            return string.Join(" · ", parts);
        }

        // Sezione da mandare all'assistente; text con "\n", t = il brano letto da text. null se le battute non si possono isolare.
        public static Section Create(Tune t, string text, ScoreRegion r, Elem el, NoteHead head)
        {
            if (t == null || r == null) return null;
            var s = new Section { R = r, Label = Describe(t, r, el, head), measures = t.Voices.Select(v => v.Measures.Count).ToArray() };
            var sb = new StringBuilder("\n\nSELECTED SECTION: ");
            sb.Append(r.M0 == r.M1 ? "bar " + (r.M0 + 1) : "bars " + (r.M0 + 1) + "-" + (r.M1 + 1)).Append(" of ");
            sb.Append(string.Join(", ", t.Voices.Select((v, i) => new { v, i }).Where(x => x.i >= r.V0 && x.i <= r.V1)
                .Select(x => "V" + (x.i + 1) + " (\"" + AbcParser.VoiceLabel(x.v) + "\"" + (x.v.Drums ? ", drums" : "") + ")"))).Append(".\nIts bars now:\n");
            int n = 0;
            for (int v = r.V0; v <= r.V1 && v < t.Voices.Count; v++)
                for (int m = r.M0; m <= r.M1 && m < t.Voices[v].Measures.Count; m++)
                {
                    string c = Cell(text, t, v, m);
                    if (c == null) return null;
                    n++;
                    var me = t.Voices[v].Measures[m];
                    sb.Append('V').Append(v + 1).Append(" B").Append(m + 1).Append(": ").Append(Inline.Replace(c, "").Trim());
                    sb.Append("    (lasts ").Append(AbcParser.Frac(me.Length)).Append(", key ").Append(me.Key.Name).Append(")\n");
                }
            if (n == 0) return null;
            if (el != null && el.SrcEnd > el.SrcStart && el.SrcEnd <= text.Length)
            {
                var m = el.Voice.Measures[el.MeasureIndex];
                int k = m.Elems.Where(x => !x.Piece).ToList().IndexOf(NoteEdit.Original(el)) + 1;
                sb.Append("The user selected one ").Append(el.IsRest ? "rest" : el.Notes.Count > 1 ? "chord" : "note").Append(" in it: element ").Append(k)
                  .Append(" of the bar, written ").Append(text.Substring(el.SrcStart, el.SrcEnd - el.SrcStart))
                  .Append(", starting ").Append(AbcParser.Frac(el.Start)).Append(" of a whole note after the bar line");
                if (head != null && head.SrcStart >= 0) sb.Append("; inside the chord, only the note ").Append(text.Substring(head.SrcStart, head.SrcEnd - head.SrcStart));
                sb.Append(".\n");
            }
            s.Prompt = sb.ToString().TrimEnd('\n');
            return s;
        }

        public class Line { public int V, M; public string Music; }

        static readonly Regex LineRx = new Regex(@"^\s*V\s*(\d+)\s*B\s*(\d+)\s*:(.*)$", RegexOptions.IgnoreCase);

        // Le battute del blocco ```section della risposta, o null se non c'è
        public static List<Line> Extract(string text, out string message)
        {
            message = (text ?? "").Trim();
            int a = (text ?? "").IndexOf("```section", StringComparison.OrdinalIgnoreCase);
            if (a < 0) return null;
            int nl = text.IndexOf('\n', a);
            if (nl < 0) return null;
            int b = text.IndexOf("```", nl, StringComparison.Ordinal);
            string body = b > 0 ? text.Substring(nl + 1, b - nl - 1) : text.Substring(nl + 1);
            message = (text.Substring(0, a) + (b > 0 ? text.Substring(b + 3) : "")).Trim();
            var res = new List<Line>();
            foreach (var ln in body.Split('\n'))
            {
                var mt = LineRx.Match(ln.TrimEnd('\r'));
                int v, m;
                if (!mt.Success || !int.TryParse(mt.Groups[1].Value, out v) || !int.TryParse(mt.Groups[2].Value, out m)) continue;
                res.Add(new Line { V = v - 1, M = m - 1, Music = mt.Groups[3].Value });
            }
            return res;
        }

        // Sostituisce le battute nel testo (con "\n"). null = non si può usare; problems = cosa non va (anche quando il testo c'è).
        // Il controllo finale è sul brano riletto: stesse voci, stesso numero di battute, tutto il resto invariato.
        public string Apply(string text, List<Line> lines, List<string> problems)
        {
            var t = AbcParser.Parse(text);
            if (t.Voices.Count != measures.Length || t.Voices.Where((v, i) => v.Measures.Count != measures[i]).Any())
            {
                problems.Add(L.T("Nel frattempo le battute del brano sono cambiate.", "The bars of the tune have changed in the meantime."));
                return null;
            }
            var edits = new List<TextEdit>();
            var changed = new HashSet<Tuple<int, int>>();
            foreach (var ln in lines)
            {
                string addr = "V" + (ln.V + 1) + " B" + (ln.M + 1);
                if (!R.Contains(ln.V, ln.M)) { problems.Add(addr + L.T(" è fuori dalla sezione selezionata", " is outside the selected section")); continue; }
                string old = Cell(text, t, ln.V, ln.M);
                if (old == null) { problems.Add(addr + L.T(" non si può sostituire", " cannot be replaced")); continue; }
                string mu = Regex.Replace(ln.Music, @"\(lasts [^)]*\)\s*$", "");
                int pc = mu.IndexOf('%');
                if (pc >= 0) mu = mu.Substring(0, pc);
                mu = Inline.Replace(mu, " ").Trim();
                mu = Regex.Replace(mu, @"^[|:\]\s]+", "");
                mu = Regex.Replace(mu, @"[\s:|]*\|[|\]:\s]*$", "").Trim();
                if (mu.Length == 0) { problems.Add(addr + L.T(" è vuota", " is empty")); continue; }
                if (HasBar(mu)) { problems.Add(addr + L.T(" contiene una stanghetta: una battuta per riga", " contains a bar line: one bar per line")); continue; }
                if (!changed.Add(Tuple.Create(ln.V, ln.M))) continue;
                // i cambi di tonalità, tempo o metro della battuta restano quelli
                string fields = string.Concat(Inline.Matches(old).Cast<Match>().Select(x => x.Value));
                var me = t.Voices[ln.V].Measures[ln.M];
                edits.Add(new TextEdit(me.SrcStart, me.SrcEnd, fields + mu));
            }
            if (edits.Count == 0)
            {
                if (problems.Count == 0) problems.Add(L.T("Nessuna battuta riconosciuta nella risposta.", "No bars recognised in the reply."));
                return null;
            }
            string res = TextEdit.Apply(text, edits);
            var t2 = AbcParser.Parse(res);
            if (t2.Voices.Count != t.Voices.Count || t2.Voices.Where((v, i) => v.Measures.Count != t.Voices[i].Measures.Count).Any())
            {
                problems.Add(L.T("Il numero di battute è cambiato.", "The number of bars changed."));
                return null;
            }
            for (int v = 0; v < t.Voices.Count; v++)
                for (int m = 0; m < t.Voices[v].Measures.Count; m++)
                {
                    var o = t.Voices[v].Measures[m];
                    var c = t2.Voices[v].Measures[m];
                    if (changed.Contains(Tuple.Create(v, m)))
                    {
                        if (c.Length != o.Length && c.Length != t.BarLength(o.MeterNum, o.MeterDen))
                            problems.Add(L.F("V{0} B{1} dura {2} invece di {3}", "V{0} B{1} lasts {2} instead of {3}", v + 1, m + 1, AbcParser.Frac(c.Length), AbcParser.Frac(o.Length)));
                    }
                    else if (Sound(o) != Sound(c))
                    {
                        // non dovrebbe succedere: per esempio una terzina lasciata a metà che continua nella battuta dopo
                        problems.Add(L.F("cambierebbe anche V{0} B{1}", "V{0} B{1} would change too", v + 1, m + 1));
                        return null;
                    }
                }
            int errs = t2.Errors.Count - t.Errors.Count;
            if (errs > 0) problems.AddRange(t2.Errors.Skip(Math.Max(0, t2.Errors.Count - errs)));
            return KeepDynamics(t, t2, res);
        }

        // Stanghetta fuori dalle sigle tra virgolette e dalle dinamiche
        static bool HasBar(string mu)
        {
            bool quoted = false;
            foreach (char c in mu)
            {
                if (c == '"') quoted = !quoted;
                else if (c == '|' && !quoted) return true;
            }
            return false;
        }

        // Note e durate di una battuta, per verificare che non sia cambiata
        public static string Sound(Measure m)
        {
            return string.Join(" ", m.Elems.Select(e => e.Start + ":" + e.Dur + ":" + string.Join(",", e.Notes.Select(h => h.Midi))));
        }

        static readonly string[] Dyns = { "ppp", "pp", "p", "mp", "mf", "f", "ff", "fff" };

        public static string NearestDynamic(int velocity) { return Dyns.OrderBy(x => Math.Abs(AbcParser.DynVelocity(x) - velocity)).First(); }

        // Una dinamica in ABC vale fino alla prossima: se la sezione l'ha cambiata, la battuta dopo riprende quella che aveva
        string KeepDynamics(Tune t, Tune t2, string text)
        {
            var edits = new List<TextEdit>();
            for (int v = R.V0; v <= R.V1 && v < t.Voices.Count; v++)
            {
                int m = R.M1 + 1;
                if (m >= t.Voices[v].Measures.Count) continue;
                var cm = t2.Voices[v].Measures[m];
                var o = t.Voices[v].Measures[m].Elems.FirstOrDefault();
                var c = cm.Elems.FirstOrDefault();
                if (o == null || c == null || o.Velocity == c.Velocity || c.Dyn != null || cm.SrcStart < 0) continue;
                string d = NearestDynamic(o.Velocity);
                edits.Add(new TextEdit(cm.SrcStart, cm.SrcStart, "!" + d + "!"));
            }
            return edits.Count == 0 ? text : TextEdit.Apply(text, edits);
        }
    }
}
