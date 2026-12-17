// Taglia, copia e incolla battute, anche tra brani diversi. Si lavora sul testo ABC (con "\n"): le battute copiate si
// riscrivono per il posto in cui arrivano (alterazioni secondo la tonalità, durate secondo L:), così suonano uguali;
// ripetizioni, cambi di tonalità, legature, dinamiche e parole (righe w:) attorno si sistemano.
// Alla fine il brano si rilegge e ogni battuta deve suonare come previsto: se no la modifica non si fa.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CorbolMusic
{
    enum PasteMode { Replace, Insert }

    // Battute copiate: il brano da cui vengono (che non cambia più) e la sezione
    class BarClip
    {
        public string Text;
        public Tune Tune;
        public ScoreRegion R;
        public int Bars { get { return R.M1 - R.M0 + 1; } }
        public int Voices { get { return R.V1 - R.V0 + 1; } }
    }

    class BarEdit
    {
        class Refused : Exception { public Refused(string why) : base(why) { } }

        // Da dove viene una battuta del risultato: una battuta del brano o degli appunti, oppure una pausa (V = null)
        class Origin
        {
            public Voice V;
            public int Index, RestLength;
            public Measure M { get { return V == null ? null : V.Measures[Index]; } }
            public bool Follows(Origin o) { return V != null && o.V == V && Index == o.Index + 1; }
        }

        const string Gone = "\u0001";   // segna quello che si è tolto, per non lasciare righe vuote (in ABC finiscono il brano)
        static readonly Regex Inline = new Regex(@"\[[A-Za-z]:[^\]]*\]");
        static readonly Regex LeadingFields = new Regex(@"^(\s*\[[A-Za-z]:[^\]]*\])+");
        static readonly Regex SignRx = new Regex(@"(?:\[\||[|:\]])*(?:\[\||[|:])[\]|]*(?:(?:\s*\[\d+|\d+)(?:[,-]\d+)*)?|\[\d+(?:[,-]\d+)*");

        string text;
        string text0;   // il testo a cui si riferiscono le posizioni del brano di partenza
        Tune t;
        readonly List<TextEdit> edits = new List<TextEdit>();
        List<List<Origin>> origins;
        readonly Dictionary<Tuple<int, Voice, KeySig, int>, List<string>> cache = new Dictionary<Tuple<int, Voice, KeySig, int>, List<string>>();

        BarEdit(string text) { this.text = text; t = AbcParser.Parse(text); }

        // ---------- comandi ----------

        public static BarClip Copy(string text, ScoreRegion r, out string why)
        {
            why = null;
            try
            {
                var e = new BarEdit(text);
                r = e.Clamp(r);
                e.ExpandRests(r.V0, r.V1, r.M0, r.M1);
                for (int v = r.V0; v <= r.V1; v++)
                    for (int m = r.M0; m <= r.M1 && m < e.t.Voices[v].Measures.Count; m++) e.Cell(v, m);
                return new BarClip { Text = e.text, Tune = e.t, R = r };
            }
            catch (Refused x) { why = x.Message; return null; }
        }

        // Con tutte le voci selezionate le battute spariscono; altrimenti diventano pause, o le altre voci andrebbero fuori posto
        public static bool CutRemoves(Tune t, ScoreRegion r)
        {
            return r.V0 == 0 && r.V1 >= t.Voices.Count - 1 && t.Voices.All(v => r.M0 > 0 || r.M1 < v.Measures.Count - 1);
        }

        public static string Cut(string text, ScoreRegion r, out string why)
        {
            why = null;
            try
            {
                var e = new BarEdit(text);
                r = e.Clamp(r);
                bool remove = CutRemoves(e.t, r);
                e.ExpandRests(r.V0, r.V1, r.M0, r.M1);
                e.StartOrigins();
                for (int v = r.V0; v <= r.V1; v++)
                {
                    int last = Math.Min(r.M1, e.t.Voices[v].Measures.Count - 1);
                    if (last < r.M0) continue;
                    if (remove) { e.Remove(v, r.M0, last); continue; }
                    for (int m = r.M0; m <= last; m++)
                    {
                        var me = e.t.Voices[v].Measures[m];
                        e.Replace(v, m, RestCell(me.Length, e.BarLen(me), e.EndUnit(v, m)), Rest(me.Length));
                    }
                }
                return e.Finish();
            }
            catch (Refused x) { why = x.Message; return null; }
        }

        // Incolla dalla voce v0, battuta m0. Replace: al posto delle battute che ci sono (quelle in più si aggiungono in fondo);
        // Insert: prima della battuta m0, e le voci che non ricevono niente hanno pause. m0 = numero di battute: in fondo al brano.
        public static string Paste(string text, BarClip c, int v0, int m0, PasteMode mode, out string why)
        {
            why = null;
            try
            {
                var e = new BarEdit(text);
                if (e.t.MeasureCount == 0) return e.NewTune(c);
                if (v0 + c.Voices > e.t.Voices.Count)
                    throw new Refused(L.F("Le battute copiate sono di {0} voci: da qui in giù ce ne sono {1}.", "The copied bars have {0} voices: there are {1} from here down.", c.Voices, e.t.Voices.Count - v0));
                for (int i = 0; i < c.Voices; i++)
                    if (e.t.Voices[v0 + i].Drums != c.Tune.Voices[c.R.V0 + i].Drums)
                        throw new Refused(L.T("La batteria si incolla solo su una voce di batteria, e le altre voci solo fuori dalla batteria.", "Drums can only be pasted onto a drum voice, and other voices only outside the drums."));
                int total = e.t.MeasureCount, n = c.Bars;
                m0 = Math.Min(m0, total);
                if (mode == PasteMode.Insert) e.ExpandRests(0, e.t.Voices.Count - 1, m0, m0);
                else e.ExpandRests(v0, v0 + c.Voices - 1, m0, m0 + n - 1);
                for (int v = 0; v < e.t.Voices.Count; v++)   // dove si aggiunge in fondo
                {
                    int count = e.t.Voices[v].Measures.Count;
                    if (count < m0 + n) e.ExpandRests(v, v, count - 1, count - 1);
                }
                e.StartOrigins();
                int newTotal = mode == PasteMode.Insert ? total + n : Math.Max(total, m0 + n);
                for (int v = 0; v < e.t.Voices.Count; v++)
                {
                    int from = v >= v0 && v < v0 + c.Voices ? c.R.V0 + v - v0 : -1;   // voce degli appunti, -1 = pause
                    int count = e.t.Voices[v].Measures.Count;
                    if (mode == PasteMode.Insert && m0 < count) { e.Insert(v, m0, c, from); continue; }
                    if (mode == PasteMode.Replace && from >= 0)
                        for (int k = 0; k < n && m0 + k < count; k++)
                        {
                            Origin o;
                            string cell = e.ClipCell(c, from, k, e.t.Voices[v], e.t.Voices[v].Measures[m0 + k], e.EndKey(v, m0 + k), e.EndUnit(v, m0 + k), out o);
                            e.Replace(v, m0 + k, cell, o);
                        }
                    int upTo = from >= 0 ? m0 + n : newTotal > total ? newTotal : 0;
                    if (upTo > count) e.Append(v, upTo - count, c, from, count - m0);
                }
                return e.Finish();
            }
            catch (Refused x) { why = x.Message; return null; }
        }

        // ---------- lettura del posto ----------

        ScoreRegion Clamp(ScoreRegion r)
        {
            return new ScoreRegion { V0 = r.V0, V1 = Math.Min(r.V1, t.Voices.Count - 1), M0 = r.M0, M1 = Math.Min(r.M1, t.MeasureCount - 1) };
        }

        static Origin Rest(int length) { return new Origin { RestLength = length }; }

        void StartOrigins()
        {
            origins = t.Voices.Select(v => v.Measures.Select((m, i) => new Origin { V = v, Index = i }).ToList()).ToList();
        }

        int BarLen(Measure m) { return t.BarLength(m.MeterNum, m.MeterDen); }

        string Cell(int v, int m)
        {
            string s = Section.Cell(text, t, v, m);
            if (s == null)
                throw new Refused(L.F("{0}, battuta {1}: nel codice ABC è spezzata da commenti o altre righe, non si può spostare da sola.", "{0}, bar {1}: it is split by comments or other lines in the ABC code and cannot be moved on its own.", AbcParser.VoiceLabel(t.Voices[v]), m + 1));
            return s;
        }

        // Le pause di più battute (Z4) che toccano la sezione si scrivono una per una
        void ExpandRests(int v0, int v1, int m0, int m1)
        {
            var ed = new List<TextEdit>();
            for (int v = v0; v <= v1; v++)
            {
                var ms = t.Voices[v].Measures;
                for (int m = m0; m <= m1 && m < ms.Count; m++)
                {
                    var me = ms[m];
                    if (!me.Shared || ed.Any(x => x.Start == me.SrcStart)) continue;
                    int n = ms.Count(x => x.Shared && x.SrcStart == me.SrcStart);
                    ed.Add(new TextEdit(me.SrcStart, me.SrcEnd, string.Join(" | ", Enumerable.Repeat(text[me.SrcStart].ToString(), n))));
                }
            }
            if (ed.Count == 0) return;
            text = TextEdit.Apply(text, ed);
            t = AbcParser.Parse(text);
        }

        // Tonalità e unità di durata in vigore alla fine della battuta
        KeySig EndKey(int v, int m)
        {
            var k = Inline.Matches(Cell(v, m)).Cast<Match>().LastOrDefault(x => x.Value[1] == 'K');
            Clef clef; bool has;
            return k == null ? t.Voices[v].Measures[m].Key : AbcParser.ParseKey(k.Value.Substring(3, k.Length - 4), out clef, out has);
        }

        int EndUnit(int v, int m) { return Unit(t.Voices[v].Measures[m].Elems.Last(e => !e.Piece)); }

        int Unit(Elem e) { return e.UnitTicks > 0 ? e.UnitTicks : Tune.Whole * t.UnitNum / t.UnitDen; }

        static string RestCell(int length, int bar, int unit)
        {
            return length == bar || length <= 0 ? "Z" : "z" + RecordingToAbc.Len(length, unit);
        }

        // La battuta k degli appunti, scritta per il posto di "at" (o una pausa, se from < 0 o la voce copiata era più corta)
        string ClipCell(BarClip c, int from, int k, Voice dest, Measure at, KeySig key, int unit, out Origin o)
        {
            int bar = BarLen(at);
            var src = from < 0 ? null : c.Tune.Voices[from];
            if (src == null || c.R.M0 + k >= src.Measures.Count) { o = Rest(bar); return "Z"; }
            var m = src.Measures[c.R.M0 + k];
            if (c.Tune.BarLength(m.MeterNum, m.MeterDen) != bar)
                throw new Refused(L.F("Il tempo è diverso: le battute copiate sono in {0}/{1}, qui il brano è in {2}/{3}.", "The meter is different: the copied bars are in {0}/{1}, here the tune is in {2}/{3}.", m.MeterNum, m.MeterDen, at.MeterNum, at.MeterDen));
            o = new Origin { V = src, Index = c.R.M0 + k };
            var id = Tuple.Create(from, dest, key, unit);
            List<string> cells;
            if (!cache.TryGetValue(id, out cells)) cache[id] = cells = Music(c, from, dest, key, unit);
            return cells[k];
        }

        // ---------- riscrittura delle battute copiate ----------

        // Tutte le battute copiate di una voce, senza legature o forcelle a metà
        static List<string> Music(BarClip c, int from, Voice dest, KeySig key, int unit)
        {
            var cells = new List<string>();
            for (int m = c.R.M0; m <= c.R.M1 && m < c.Tune.Voices[from].Measures.Count; m++) cells.Add(Rewrite(c, from, m, dest, key, unit));
            string all = string.Join("\n", cells);
            var bad = Unmatched(all, new[] { Tuple.Create(0, all.Length) });
            return TextEdit.Apply(all, bad).Split('\n').Select(x => x.Trim()).ToList();
        }

        static string Rewrite(BarClip c, int v, int m, Voice dest, KeySig key, int unit)
        {
            var voice = c.Tune.Voices[v];
            var me = voice.Measures[m];
            var ed = new List<TextEdit>();
            var acc = new Dictionary<int, int>();   // grado -> alterazione in vigore
            foreach (var el in me.Elems.Where(x => !x.Piece))
            {
                foreach (var h in el.Notes)
                {
                    if (h.SrcStart < 0) continue;
                    string old = c.Text.Substring(h.SrcStart, h.SrcEnd - h.SrcStart), tok;
                    if (dest.DrumMap.Count > 0) tok = DrumToken(dest, old, h.Midi);
                    else
                    {
                        bool mapped = voice.DrumMap.Count > 0;   // lì la nota scritta è solo il nome di uno strumento
                        var p = mapped ? Pitch.FromMidi(h.Midi, key, true) : new Pitch(h.Step, h.Alter);
                        int now;
                        if (!acc.TryGetValue(p.Step, out now)) now = key.AccFor(p.Step % 7);
                        if (!mapped && h.ShownAcc != 0) tok = old;   // resta com'è scritta
                        else tok = (now == p.Alter ? "" : Pitch.AccPrefix(p.Alter)) + p.Letter();
                        if (now != p.Alter || h.ShownAcc != 0) acc[p.Step] = p.Alter;
                    }
                    if (tok != old) ed.Add(new TextEdit(h.SrcStart - me.SrcStart, h.SrcEnd - me.SrcStart, tok));
                }
                if (el.LenStart < 0 || el.UnitTicks == unit || el.UnitTicks <= 0) continue;
                int num = el.LenNum, den = el.LenDen, i = el.LenStart;
                if (el.InnerLen) AbcParser.ReadLength(c.Text, ref i, out num, out den);   // solo la durata dopo la parentesi
                ed.Add(new TextEdit(el.LenStart - me.SrcStart, el.SrcEnd - me.SrcStart, RecordingToAbc.Len((long)num * el.UnitTicks, (long)den * unit)));
            }
            string s = TextEdit.Apply(c.Text.Substring(me.SrcStart, me.SrcEnd - me.SrcStart), ed);
            return Inline.Replace(s.Replace("\\\n", " ").Replace('\n', ' '), "").Trim();
        }

        static string DrumToken(Voice dest, string old, int midi)
        {
            int same;
            if (dest.DrumMap.TryGetValue(old, out same) && same == midi) return old;
            foreach (var kv in dest.DrumMap) if (kv.Value == midi) return kv.Key;
            throw new Refused(L.F("La batteria di questo brano non ha uno dei suoni copiati (nota MIDI {0}).", "This tune's drums lack one of the copied sounds (MIDI note {0}).", midi));
        }

        // ---------- sostituire, inserire, aggiungere, togliere ----------

        void Replace(int v, int m, string music, Origin o)
        {
            var me = t.Voices[v].Measures[m];
            string fields = string.Concat(Inline.Matches(Cell(v, m)).Cast<Match>().Select(x => x.Value));   // i cambi di tonalità e tempo restano
            edits.Add(new TextEdit(me.SrcStart, me.SrcEnd, fields + music));
            origins[v][m] = o;
        }

        // Le battute nuove vanno dopo i segni e i campi con cui inizia la battuta m: ritornello e tonalità nuova partono da loro
        void Insert(int v, int m, BarClip c, int from)
        {
            var me = t.Voices[v].Measures[m];
            Cell(v, m);
            int at = me.SrcStart + LeadingFields.Match(text.Substring(me.SrcStart, me.SrcEnd - me.SrcStart)).Length;
            var sb = new StringBuilder();
            var add = new List<Origin>();
            for (int k = 0; k < c.Bars; k++)
            {
                Origin o;
                sb.Append(ClipCell(c, from, k, t.Voices[v], me, me.Key, Unit(me.Elems[0]), out o)).Append(" | ");
                add.Add(o);
            }
            edits.Add(new TextEdit(at, at, sb.ToString()));
            origins[v].InsertRange(m, add);
        }

        // n battute in fondo alla voce; first = indice negli appunti della prima (negativo: prima ci vogliono pause)
        void Append(int v, int n, BarClip c, int from, int first)
        {
            var ms = t.Voices[v].Measures;
            int last = ms.Count - 1;
            var me = ms[last];
            var key = EndKey(v, last);
            int unit = EndUnit(v, last);
            var cells = new List<string>();
            for (int k = first; k < first + n; k++)
            {
                Origin o;
                cells.Add(ClipCell(c, k < 0 ? -1 : from, k, t.Voices[v], me, key, unit, out o));
                origins[v].Add(o);
            }
            var end = Signs(v, ms.Count);
            string music = string.Join(" | ", cells);
            if (me.RepeatEnd && end.Count > 0)   // dopo il segno di ritornello, non dentro
            {
                int p = end.Last().Item1 + end.Last().Item2.Length;
                edits.Add(new TextEdit(p, p, " " + music + " |]"));
            }
            else edits.Add(new TextEdit(me.SrcEnd, me.SrcEnd, " | " + music + (end.Count == 0 ? " |]" : "")));
        }

        // Stanghette e finali tra la battuta m-1 e la m, con la posizione
        List<Tuple<int, string>> Signs(int v, int m)
        {
            var ms = t.Voices[v].Measures;
            var res = new List<Tuple<int, string>>();
            Action<int, int> scan = (a, b) =>
            {
                string s = text.Substring(a, Math.Max(0, b - a));
                int pc = s.IndexOf('%');
                if (pc >= 0) s = s.Substring(0, pc);
                s = Inline.Replace(s, x => new string(' ', x.Length));
                foreach (Match x in SignRx.Matches(s)) res.Add(Tuple.Create(a + x.Index, x.Value));
            };
            int from = m > 0 ? ms[m - 1].SrcEnd : 0, to = m < ms.Count ? ms[m].SrcStart : text.Length;
            if (m > 0)
            {
                int eol = text.IndexOf('\n', from);
                scan(from, Math.Min(eol < 0 ? text.Length : eol, to));
            }
            if (m < ms.Count)
            {
                int bol = to > 0 ? text.LastIndexOf('\n', to - 1) + 1 : 0;
                if (bol >= from) scan(bol, to);
            }
            return res;
        }

        void Remove(int v, int m0, int m1)
        {
            var ms = t.Voices[v].Measures;
            var left = Signs(v, m0);
            var right = Signs(v, m1 + 1);
            var rest = new List<Tuple<int, string>>();
            var fields = new Dictionary<char, string>();
            for (int m = m0; m <= m1; m++)
            {
                foreach (Match x in Inline.Matches(Cell(v, m))) fields[x.Value[1]] = x.Value;
                edits.Add(new TextEdit(ms[m].SrcStart, ms[m].SrcEnd, Gone));
                if (m < m1) rest.AddRange(Signs(v, m + 1));
            }
            rest.AddRange(right);
            // i cambi di tonalità o tempo valgono ancora per quello che segue
            if (fields.Count > 0 && m1 + 1 < ms.Count) edits.Add(new TextEdit(ms[m1 + 1].SrcStart, ms[m1 + 1].SrcStart, string.Concat(fields.Values)));

            // i segni attorno diventano uno solo: i ritornelli tolti per intero spariscono, quelli a metà restano
            var all = left.Concat(rest).ToList();
            var ends = all.Select(x => Regex.Match(x.Item2, @"\[?\d.*$").Value).Where(x => x.Length > 0).ToList();
            if (ends.Count > 1) throw new Refused(L.T("Qui ci sono i finali alternativi di un ritornello: toglili dal codice ABC o con l'assistente.", "There are alternative endings of a repeat here: remove them in the ABC code or with the assistant."));
            var rep = new List<char>();   // 'c' = fine di un ritornello, 'o' = inizio
            foreach (var x in all)
            {
                string s = Regex.Replace(x.Item2, @"\s*\[?\d.*$", "");
                if (s.StartsWith(":") || s.Contains(":|"))
                {
                    if (rep.Count > 0 && rep[rep.Count - 1] == 'o') rep.RemoveAt(rep.Count - 1);
                    else if (rep.Count == 0) rep.Add('c');
                }
                if ((s.EndsWith(":") || s.Contains("|:")) && (rep.Count == 0 || rep[rep.Count - 1] != 'o')) rep.Add('o');
            }
            bool close = rep.Contains('c') && m0 > 0, open = rep.Contains('o') && m1 + 1 < ms.Count;
            string thick = right.Concat(left).Select(x => x.Item2).FirstOrDefault(x => x.Contains("|]") || x.Contains("||"));
            string sign = close && open ? ":|:" : close ? ":|" : open ? "|:" : thick == null ? "|" : thick.Contains("|]") ? "|]" : "||";
            sign += ends.FirstOrDefault() ?? "";
            var keep = m0 == 0 && sign == "|" ? null : left.Count > 0 ? left[0] : rest.Count > 0 && (open || ends.Count > 0) ? rest[rest.Count - 1] : null;   // null: la voce inizia senza stanghetta
            foreach (var x in all)
                if (x != keep || x.Item2 != sign) edits.Add(new TextEdit(x.Item1, x.Item1 + x.Item2.Length, x == keep ? sign : Gone));

            // le parole delle righe di musica che spariscono
            var gone = new HashSet<Elem>(ms.Skip(m0).Take(m1 - m0 + 1).SelectMany(m => m.Elems));
            foreach (var w in t.Voices[v].LyricLines)
                if (w.Elems.Count > 0 && w.Elems.All(gone.Contains)) edits.Add(new TextEdit(w.Start, w.End, Gone));
            origins[v].RemoveRange(m0, m1 - m0 + 1);
        }

        // Brano ancora vuoto: prende voci, tempo, tonalità e velocità delle battute copiate (e tiene il suo titolo)
        string NewTune(BarClip c)
        {
            var s = c.Tune;
            var vs = s.Voices.Skip(c.R.V0).Take(c.Voices).ToList();
            var m0 = vs.First(v => v.Measures.Count > c.R.M0).Measures[c.R.M0];
            int unit = Tune.Whole * s.UnitNum / s.UnitDen;
            var sb = new StringBuilder("X:1\nT:" + t.Title + "\n");
            if (t.Composer.Length > 0) sb.Append("C:" + t.Composer + "\n");
            sb.Append("M:" + (m0.MeterSym ?? m0.MeterNum + "/" + m0.MeterDen) + "\nL:" + s.UnitNum + "/" + s.UnitDen + "\nQ:1/4=" + m0.Tempo + "\n");
            for (int i = 0; i < vs.Count; i++)
                sb.Append("V:" + (i + 1) + (string.IsNullOrEmpty(vs[i].Name) ? "" : " name=\"" + vs[i].Name + "\"") + " clef=" + (vs[i].Clef == Clef.Bass ? "bass" : vs[i].Clef == Clef.Perc ? "perc" : "treble") + "\n");
            sb.Append("K:" + m0.Key.Name + "\n");
            origins = new List<List<Origin>>();
            for (int i = 0; i < vs.Count; i++)
            {
                var v = vs[i];
                sb.Append("V:" + (i + 1) + "\n");
                sb.Append(v.Drums ? "%%MIDI channel 10\n" : "%%MIDI program " + v.Program + "\n");
                foreach (var kv in v.DrumMap) sb.Append("%%MIDI drummap " + kv.Key + " " + kv.Value + "\n");
                if (v.Volume != Voice.DefaultVolume) sb.Append("%%MIDI control 7 " + v.Volume + "\n");
                var os = new List<Origin>();
                var cells = new List<string>();
                for (int k = 0; k < c.Bars; k++)
                {
                    Origin o;
                    cells.Add(ClipCell(c, c.R.V0 + i, k, v, m0, m0.Key, unit, out o));
                    os.Add(o);
                }
                origins.Add(os);
                sb.Append(string.Join(" | ", cells) + " |]\n");
            }
            text = sb.ToString();
            return Finish();
        }

        // ---------- sistemazione finale ----------

        string Finish()
        {
            string s = TextEdit.Apply(text, edits);
            s = Regex.Replace(s, @"(^|\n)[ \t\u0001]*\u0001[ \t\u0001]*(?=\n|$)", "");
            s = Regex.Replace(s, @"[ \t\u0001]*\u0001[ \t\u0001]*(?=\n|$)", "");
            s = Regex.Replace(s, @"\u0001[ \t\u0001]*", "");
            var old = t;
            text0 = text;
            Reload(s);

            var ed = new List<TextEdit>();
            for (int v = 0; v < t.Voices.Count; v++)
            {
                var os = origins[v];
                var ms = t.Voices[v].Measures;
                bool changed = false;
                for (int j = 0; j <= ms.Count; j++)
                {
                    // giunture: tra due battute che prima non erano una dopo l'altra
                    bool same = j == 0 ? os[0].V != null && os[0].Index == 0
                        : j == ms.Count ? os[j - 1].V != null && os[j - 1].Index == os[j - 1].V.Measures.Count - 1
                        : os[j].Follows(os[j - 1]);
                    if (same) continue;
                    changed = true;
                    if (j > 0) DropTie(ms[j - 1], j < ms.Count ? ms[j] : null, ed);
                    // una dinamica vale fino alla prossima: la musica che c'era riprende la sua
                    int k = j;
                    while (k < ms.Count && ms[k].Elems.All(e => e.BarRest) && k + 1 < ms.Count && os[k + 1].Follows(os[k])) k++;
                    if (k >= ms.Count || os[k].V == null || !old.Voices.Contains(os[k].V) || ms[k].Elems[0].BarRest) continue;
                    var was = os[k].M.Elems[0];
                    var now = ms[k].Elems[0];
                    if (was.Velocity != now.Velocity && now.Dyn == null) ed.Add(new TextEdit(ms[k].SrcStart, ms[k].SrcStart, "!" + Section.NearestDynamic(was.Velocity) + "!"));
                }
                if (!changed || (v < old.Voices.Count && Unmatched(text0, Spans(old.Voices[v])).Count > 0)) continue;
                ed.AddRange(Unmatched(text, Spans(t.Voices[v])));
            }
            if (ed.Count > 0) Reload(TextEdit.Apply(text, ed));

            ed = new List<TextEdit>();
            for (int v = 0; v < t.Voices.Count; v++) FixLyrics(v, ed);
            if (ed.Count > 0) Reload(TextEdit.Apply(text, ed));
            return text;
        }

        // Rilegge il brano e controlla che ogni battuta suoni come quella da cui viene
        void Reload(string s)
        {
            text = s;
            t = AbcParser.Parse(s);
            bool ok = t.Voices.Count == origins.Count;
            for (int v = 0; ok && v < origins.Count; v++)
            {
                var ms = t.Voices[v].Measures;
                ok = ms.Count == origins[v].Count;
                for (int m = 0; ok && m < ms.Count; m++)
                {
                    var o = origins[v][m];
                    ok = o.V == null ? ms[m].Length == o.RestLength && ms[m].Elems.All(e => e.IsRest) : Section.Sound(ms[m]) == Section.Sound(o.M);
                }
            }
            if (!ok) throw new Refused(L.T("Queste battute non si possono spostare senza cambiare anche le altre: per esempio c'è una terzina a cavallo della stanghetta.", "These bars cannot be moved without changing the others too: for example, a triplet may cross the bar line."));
        }

        // Legatura di valore verso una nota che non c'è più
        void DropTie(Measure m, Measure next, List<TextEdit> ed)
        {
            var el = m.Elems.Last();
            if (el.IsRest) return;
            var tied = el.Notes.Where(h => h.Tie).ToList();
            if (tied.Count == 0 || (next != null && tied.Any(h => next.Elems[0].Notes.Any(x => x.Midi == h.Midi)))) return;
            var mt = Regex.Match(text.Substring(el.SrcEnd, Math.Max(0, m.SrcEnd - el.SrcEnd)), @"^[)\s]*-");
            if (mt.Success) ed.Add(new TextEdit(el.SrcEnd + mt.Length - 1, el.SrcEnd + mt.Length, ""));
            foreach (var h in NoteEdit.Original(el).Notes)
                if (h.FullEnd >= 0 && h.FullEnd < el.SrcEnd && text[h.FullEnd] == '-') ed.Add(new TextEdit(h.FullEnd, h.FullEnd + 1, ""));
        }

        static IEnumerable<Tuple<int, int>> Spans(Voice v) { return v.Measures.Where(m => m.SrcStart >= 0).Select(m => Tuple.Create(m.SrcStart, m.SrcEnd)).Distinct(); }

        // Legature di portamento e forcelle aperte e mai chiuse, o chiuse e mai aperte: le sostituzioni per toglierle
        static List<TextEdit> Unmatched(string s, IEnumerable<Tuple<int, int>> spans)
        {
            var bad = new List<TextEdit>();
            var slurs = new Stack<TextEdit>();
            var hairs = new Stack<TextEdit>();
            foreach (var sp in spans)
                for (int i = sp.Item1; i < sp.Item2; i++)
                {
                    char c = s[i];
                    if (c == '(') { if (i + 1 >= s.Length || !char.IsDigit(s[i + 1])) slurs.Push(new TextEdit(i, i + 1, "")); }
                    else if (c == ')') { if (slurs.Count > 0) slurs.Pop(); else bad.Add(new TextEdit(i, i + 1, "")); }
                    else if (c == '"' || c == '!' || c == '{' || c == '[')
                    {
                        int e = s.IndexOf(c == '{' ? '}' : c == '[' ? ']' : c, i + 1);
                        if (e < 0 || e >= sp.Item2) continue;
                        string d = c == '!' ? s.Substring(i + 1, e - i - 1) : "";
                        if (d == "<(" || d == ">(" || d == "crescendo(" || d == "diminuendo(") hairs.Push(new TextEdit(i, e + 1, ""));
                        else if (d == "<)" || d == ">)" || d == "crescendo)" || d == "diminuendo)") { if (hairs.Count > 0) hairs.Pop(); else bad.Add(new TextEdit(i, e + 1, "")); }
                        i = e;
                    }
                }
            bad.AddRange(slurs);
            bad.AddRange(hairs);
            return bad;
        }

        // ---------- parole ----------

        static List<Elem> Sung(Measure m) { return m.Elems.Where(e => !e.IsRest && !e.Piece).ToList(); }

        // Note su cui si tiene la sillaba di prima ("_"), per strofa
        static HashSet<Tuple<Elem, int>> Held(Voice v)
        {
            var res = new HashSet<Tuple<Elem, int>>();
            foreach (var w in v.LyricLines)
                for (int i = 0; i < w.Elems.Count; i++)
                {
                    var ly = w.Elems[i].Lyrics.ElementAtOrDefault(w.Verse);
                    if (ly == null || ly.ExtendTo == null) continue;
                    for (int j = i + 1; j < w.Elems.Count; j++)
                    {
                        res.Add(Tuple.Create(w.Elems[j], w.Verse));
                        if (w.Elems[j] == ly.ExtendTo) break;
                    }
                }
            return res;
        }

        // Le sillabe seguono le loro note: si riscrivono le righe w: che dopo la modifica non corrispondono più
        void FixLyrics(int v, List<TextEdit> ed)
        {
            var voice = t.Voices[v];
            if (origins[v].Select((o, i) => o.V != null && o.Index == i && o.V.Measures.Count == origins[v].Count && o.V == origins[v][0].V).All(x => x)) return;   // voce non toccata
            var from = new Dictionary<Elem, Elem>();   // nota -> nota da cui viene
            for (int m = 0; m < voice.Measures.Count; m++)
            {
                if (origins[v][m].V == null) continue;
                var a = Sung(voice.Measures[m]);
                var b = Sung(origins[v][m].M);
                for (int i = 0; i < a.Count && i < b.Count; i++) from[a[i]] = b[i];
            }
            if (voice.LyricLines.Count == 0 && from.Values.All(e => e.Lyrics.Count == 0)) return;
            var held = new HashSet<Tuple<Elem, int>>();
            foreach (var x in origins[v].Where(o => o.V != null).Select(o => o.V).Distinct()) held.UnionWith(Held(x));
            var heldNow = Held(voice);
            Func<List<Elem>, int, string> want = (els, k) => Words(els.Select(e => from[e]).ToList(), k, held);

            var done = new HashSet<Elem>();
            foreach (var g in voice.LyricLines.GroupBy(w => w.Elems))
            {
                var els = g.Key;
                done.UnionWith(els);
                var lines = g.OrderBy(w => w.Verse).ToList();
                int verses = els.Count == 0 ? 0 : els.Max(e => from[e].Lyrics.Count);
                var desired = Enumerable.Range(0, verses).Select(k => want(els, k)).ToList();
                while (desired.Count > 0 && desired[desired.Count - 1].Length == 0) desired.RemoveAt(desired.Count - 1);
                for (int k = 0; k < lines.Count; k++)
                {
                    var w = lines[k];
                    string now = Words(els, w.Verse, heldNow);
                    if (k >= desired.Count) { if (els.Count == 0 || w.Extra > 0 || now.Length > 0) ed.Add(new TextEdit(w.Start, w.End, "")); }
                    else if (w.Extra > 0 || now != desired[k]) ed.Add(new TextEdit(w.Start, w.End, Line(desired[k]) + (text[w.End - 1] == '\n' ? "\n" : "")));
                }
                if (desired.Count > lines.Count) AddLines(lines[lines.Count - 1].End, desired.Skip(lines.Count), ed);
            }
            // note dopo l'ultima riga w:, che lì non avevano parole
            var tail = voice.Measures.SelectMany(Sung).Where(e => !done.Contains(e)).ToList();
            int lastSung = tail.FindLastIndex(e => from[e].Lyrics.Count > 0);
            if (lastSung < 0) return;
            int eol = text.IndexOf('\n', tail[lastSung].SrcEnd);
            eol = eol < 0 ? text.Length : eol + 1;
            tail = tail.Where(e => e.SrcStart < eol).ToList();
            AddLines(eol, Enumerable.Range(0, tail.Max(e => from[e].Lyrics.Count)).Select(k => want(tail, k)), ed);
        }

        static string Line(string words) { return "w: " + (words.Length == 0 ? "*" : words); }

        void AddLines(int at, IEnumerable<string> words, List<TextEdit> ed)
        {
            string s = string.Concat(words.Select(x => Line(x) + "\n"));
            if (at > 0 && text[at - 1] != '\n') s = "\n" + s.TrimEnd('\n');
            ed.Add(new TextEdit(at, at, s));
        }

        // La riga w: di una strofa, dalle sillabe delle note
        static string Words(List<Elem> els, int verse, HashSet<Tuple<Elem, int>> held)
        {
            var sb = new StringBuilder();
            int used = 0;
            bool space = false;
            Func<int, Lyric> at = k => els[k].Lyrics.ElementAtOrDefault(verse);
            for (int i = 0; i < els.Count; i++)
            {
                var ly = at(i);
                if (space) sb.Append(' ');
                if (ly != null && ly.Text.Length > 0)
                {
                    sb.Append(Regex.Replace(ly.Text, @"[-_*|%~\\]", @"\$0").Replace(' ', '~'));
                    bool first = true;
                    while (i + 1 < els.Count && at(i + 1) == null && held.Contains(Tuple.Create(els[i + 1], verse))) { sb.Append(first ? "_" : " _"); first = false; i++; }
                    var next = Enumerable.Range(i + 1, els.Count - i - 1).Select(at).FirstOrDefault(x => x != null);
                    bool hyphen = ly.Hyphen && (next == null || next.HyphenBefore);
                    if (hyphen) sb.Append('-');
                    space = !hyphen;
                    used = sb.Length;
                }
                else if (ly != null && sb.Length > 0 && sb[sb.Length - 1] == '-') { sb.Append('-'); space = false; used = sb.Length; }
                else { sb.Append('*'); space = true; }
            }
            return sb.ToString(0, used);
        }
    }
}
