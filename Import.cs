// Import di brani da altri formati: MIDI (.mid) e MusicXML (.musicxml, .xml, .mxl) -> testo ABC.
//  - Tutto passa da un modello comune (ImpScore): battute, tempi, tonalità e, per ogni pentagramma, le note in tick
//    (480 per semiminima, come Tune.Quarter).
//  - MIDI: le note suonate non cadono mai esatte sulla griglia; ogni movimento (semiminima) si quantizza a semicrome
//    oppure a terzine di crome, quella delle due che sbaglia meno. Un pianoforte su una traccia sola si divide in due
//    mani (sotto/sopra il Do centrale), così la lezione propone "Mano destra", "Mano sinistra" e "Due mani".
//  - MusicXML: le durate sono già esatte; si leggono parti, pentagrammi (pianoforte = due mani), chiavi, armature,
//    tempi, legature di valore, ritornelli e finali alternativi.
//  - Scrittura: per ogni battuta "fette" tra un inizio/fine di nota e l'altro; più note insieme = accordo, una nota che
//    continua nella fetta dopo = legatura. Le durate sono sempre giuste anche quando le note si sovrappongono.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace CorbolMusic
{
    class ImpNote { public long On, Off; public int Pitch, Vel = 80; }

    class ImpPart
    {
        public string Name;
        public int Program;
        public bool Drums;
        public string Clef;                 // "treble", "bass" o null (si sceglie dall'altezza media)
        public List<ImpNote> Notes = new List<ImpNote>();
    }

    class ImpBar
    {
        public long Start, Len;
        public int Num = 4, Den = 4;
        public bool RepStart, RepEnd;
        public int Ending;
    }

    class ImpScore
    {
        public string Title, Composer;
        public int Fifths = 99;             // 99 = non indicata: si riconosce dalle note
        public bool Minor;
        public bool Exact;                  // durate già scritte (MusicXML): niente quantizzazione "umana"
        public readonly List<KeyValuePair<long, double>> Tempos = new List<KeyValuePair<long, double>>();
        public readonly List<ImpBar> Bars = new List<ImpBar>();
        public readonly List<ImpPart> Parts = new List<ImpPart>();
    }

    static class Importer
    {
        public static readonly string[] Extensions = { ".mid", ".midi", ".kar", ".musicxml", ".xml", ".mxl" };

        public static bool CanImport(string path)
        {
            return Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        // File -> testo ABC
        public static string ToAbc(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            ImpScore s = ext == ".mid" || ext == ".midi" || ext == ".kar" ? MidiImport.Read(path) : XmlImport.Read(path);
            if (string.IsNullOrWhiteSpace(s.Title)) s.Title = Path.GetFileNameWithoutExtension(path);
            return AbcOut.Write(s);
        }

        // Nome dello strumento General MIDI per famiglia (come lo vede chi suona, non la lista completa)
        public static string GmName(int p)
        {
            if (p < 0) return L.T("Batteria", "Drums");
            string[] it = { "Pianoforte", "Percussioni intonate", "Organo", "Chitarra", "Basso", "Archi", "Archi", "Ottoni", "Ance", "Flauti", "Synth solista", "Synth pad", "Effetti synth", "Etnico", "Percussioni", "Effetti" };
            string[] en = { "Piano", "Chromatic percussion", "Organ", "Guitar", "Bass", "Strings", "Ensemble", "Brass", "Reeds", "Pipes", "Synth lead", "Synth pad", "Synth effects", "Ethnic", "Percussive", "Sound effects" };
            int f = Math.Max(0, Math.Min(15, p / 8));
            return L.T(it[f], en[f]);
        }
    }

    // ---------------- MIDI ----------------

    static class MidiImport
    {
        public static ImpScore Read(string path)
        {
            var b = File.ReadAllBytes(path);
            int pos = 0;
            // RIFF MIDI (.rmi): il file MIDI è nel blocco "data"
            if (b.Length > 20 && Encoding.ASCII.GetString(b, 0, 4) == "RIFF")
            {
                int k = Find(b, "MThd");
                if (k < 0) throw new Exception(L.T("file MIDI non valido", "invalid MIDI file"));
                pos = k;
            }
            if (b.Length < pos + 14 || Encoding.ASCII.GetString(b, pos, 4) != "MThd") throw new Exception(L.T("non è un file MIDI", "not a MIDI file"));
            int hlen = Be32(b, pos + 4);
            int ntrk = Be16(b, pos + 10), div = Be16(b, pos + 12);
            if ((div & 0x8000) != 0) throw new Exception(L.T("file MIDI con tempo SMPTE: non supportato", "SMPTE-timed MIDI file: not supported"));
            if (div <= 0) div = 480;
            pos += 8 + hlen;

            var s = new ImpScore();
            var meters = new List<Tuple<long, int, int>>();
            Func<long, long> T = t => (long)Math.Round(t * (double)Tune.Quarter / div);
            var parts = new Dictionary<int, ImpPart>();      // traccia * 16 + canale
            var trackNames = new Dictionary<int, string>();
            var order = new List<int>();
            for (int tr = 0; tr < ntrk && pos + 8 <= b.Length; tr++)
            {
                if (Encoding.ASCII.GetString(b, pos, 4) != "MTrk") { pos += 8 + Be32(b, pos + 4); tr--; if (pos >= b.Length) break; continue; }
                int len = Be32(b, pos + 4), p = pos + 8, end = Math.Min(b.Length, p + len);
                pos = end;
                long tick = 0;
                int running = 0;
                var program = new int[16];
                var open = new Dictionary<int, List<ImpNote>>();   // canale * 128 + nota
                while (p < end)
                {
                    tick += ReadVar(b, ref p);
                    if (p >= end) break;
                    int st = b[p];
                    if (st >= 0x80) { p++; if (st < 0xF0) running = st; }
                    else st = running;
                    if (st == 0xFF)
                    {
                        int type = b[p++];
                        int ml = (int)ReadVar(b, ref p);
                        if (p + ml > end) break;
                        if (type == 0x03 && !trackNames.ContainsKey(tr)) trackNames[tr] = Text(b, p, ml);
                        else if (type == 0x51 && ml >= 3) s.Tempos.Add(new KeyValuePair<long, double>(T(tick), 60000000.0 / Math.Max(1, (b[p] << 16) | (b[p + 1] << 8) | b[p + 2])));
                        else if (type == 0x58 && ml >= 2) meters.Add(Tuple.Create(T(tick), (int)b[p], 1 << Math.Min(6, (int)b[p + 1])));
                        else if (type == 0x59 && ml >= 2 && s.Fifths == 99) { s.Fifths = (sbyte)b[p]; s.Minor = b[p + 1] == 1; }
                        else if (type == 0x2F) { p += ml; break; }
                        p += ml;
                        continue;
                    }
                    if (st == 0xF0 || st == 0xF7) { int sl = (int)ReadVar(b, ref p); p += sl; continue; }
                    if (st < 0x80) { p++; continue; }   // dato senza stato: si salta
                    int kind = st & 0xF0, ch = st & 0x0F;
                    int d1 = p < end ? b[p] : 0;
                    int d2 = kind == 0xC0 || kind == 0xD0 ? 0 : p + 1 < end ? b[p + 1] : 0;
                    p += kind == 0xC0 || kind == 0xD0 ? 1 : 2;
                    if (kind == 0xC0) { program[ch] = d1; continue; }
                    if (kind != 0x90 && kind != 0x80) continue;
                    int key = ch * 128 + d1;
                    if (kind == 0x90 && d2 > 0)
                    {
                        int id = tr * 16 + ch;
                        ImpPart part;
                        if (!parts.TryGetValue(id, out part))
                        {
                            part = new ImpPart { Program = ch == 9 ? -1 : program[ch], Drums = ch == 9 };
                            parts[id] = part;
                            order.Add(id);
                        }
                        var n = new ImpNote { On = T(tick), Off = -1, Pitch = d1, Vel = d2 };
                        part.Notes.Add(n);
                        List<ImpNote> l;
                        if (!open.TryGetValue(key, out l)) open[key] = l = new List<ImpNote>();
                        l.Add(n);
                    }
                    else
                    {
                        List<ImpNote> l;
                        if (open.TryGetValue(key, out l) && l.Count > 0) { l[0].Off = Math.Max(l[0].On + 1, T(tick)); l.RemoveAt(0); }
                    }
                }
                foreach (var l in open.Values) foreach (var n in l) n.Off = Math.Max(n.On + Tune.Quarter / 4, T(tick));
            }
            foreach (var part in parts.Values)
                foreach (var n in part.Notes) if (n.Off < 0) n.Off = n.On + Tune.Quarter / 4;

            // nomi: il nome della traccia, altrimenti lo strumento
            var used = new HashSet<string>();
            foreach (int id in order)
            {
                var part = parts[id];
                if (part.Notes.Count == 0) continue;
                string tn;
                trackNames.TryGetValue(id / 16, out tn);
                tn = (tn ?? "").Trim();
                bool sameTrack = order.Count(x => x / 16 == id / 16) > 1;
                string name = tn.Length > 0 && !sameTrack ? tn : Importer.GmName(part.Drums ? -1 : part.Program);
                string baseName = name;
                for (int k = 2; used.Contains(name); k++) name = baseName + " " + k;
                used.Add(name);
                part.Name = name;
                s.Parts.Add(part);
            }
            // titolo: il nome della prima traccia quando è solo di "servizio" (formato 1, senza note)
            string t0;
            if (trackNames.TryGetValue(0, out t0) && !order.Any(x => x / 16 == 0) && t0.Trim().Length > 0) s.Title = t0.Trim();
            s.Tempos.Sort((x, y) => x.Key.CompareTo(y.Key));

            // battute dal metro (con i cambi di metro)
            meters.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            long last = s.Parts.SelectMany(x => x.Notes).Select(n => n.Off).DefaultIfEmpty(0).Max();
            int num = 4, den = 4, mi = 0;
            for (long at = 0; at < last || s.Bars.Count == 0;)
            {
                while (mi < meters.Count && meters[mi].Item1 <= at) { num = Math.Max(1, meters[mi].Item2); den = Math.Max(1, meters[mi].Item3); mi++; }
                long blen = (long)Tune.Whole * num / den;
                // un cambio di metro a metà battuta: la battuta finisce lì
                if (mi < meters.Count && meters[mi].Item1 < at + blen && meters[mi].Item1 > at) blen = meters[mi].Item1 - at;
                s.Bars.Add(new ImpBar { Start = at, Len = blen, Num = num, Den = den });
                at += blen;
            }
            SplitPiano(s);
            return s;
        }

        // Pianoforte su un solo pentagramma con note in basso e in alto: due mani, divise al Do centrale
        static void SplitPiano(ImpScore s)
        {
            // due o più parti di pianoforte: le mani sono già separate
            if (s.Parts.Count(x => !x.Drums && x.Program <= 7) != 1) return;
            for (int i = 0; i < s.Parts.Count; i++)
            {
                var p = s.Parts[i];
                if (p.Drums || p.Program > 7 || p.Notes.Count < 16) continue;
                int low = p.Notes.Count(n => n.Pitch < 60), high = p.Notes.Count - low;
                if (low < p.Notes.Count / 8 || high < p.Notes.Count / 8) continue;
                var right = new ImpPart { Name = p.Name + " - " + L.T("destra", "right"), Program = p.Program, Clef = "treble", Notes = p.Notes.Where(n => n.Pitch >= 60).ToList() };
                var left = new ImpPart { Name = p.Name + " - " + L.T("sinistra", "left"), Program = p.Program, Clef = "bass", Notes = p.Notes.Where(n => n.Pitch < 60).ToList() };
                s.Parts[i] = right;
                s.Parts.Insert(i + 1, left);
                i++;
            }
        }

        static int Find(byte[] b, string id)
        {
            var k = Encoding.ASCII.GetBytes(id);
            for (int i = 0; i + k.Length <= b.Length; i++)
            {
                int j = 0;
                while (j < k.Length && b[i + j] == k[j]) j++;
                if (j == k.Length) return i;
            }
            return -1;
        }

        static string Text(byte[] b, int p, int n)
        {
            // i nomi delle tracce sono spesso in Latin-1, a volte in UTF-8
            try { return new UTF8Encoding(false, true).GetString(b, p, n).Replace("\0", ""); }
            catch { return Encoding.GetEncoding(1252).GetString(b, p, n).Replace("\0", ""); }
        }

        static int Be16(byte[] b, int p) { return (b[p] << 8) | b[p + 1]; }
        static int Be32(byte[] b, int p) { return (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3]; }

        static long ReadVar(byte[] b, ref int p)
        {
            long v = 0;
            for (int i = 0; i < 4 && p < b.Length; i++)
            {
                int c = b[p++];
                v = (v << 7) | (uint)(c & 0x7F);
                if ((c & 0x80) == 0) break;
            }
            return v;
        }
    }

    // ---------------- MusicXML ----------------

    static class XmlImport
    {
        public static ImpScore Read(string path)
        {
            XDocument doc;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            if (Path.GetExtension(path).ToLowerInvariant() == ".mxl")
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    string root = null;
                    var cont = zip.GetEntry("META-INF/container.xml");
                    if (cont != null)
                        using (var r = XmlReader.Create(cont.Open(), settings))
                        {
                            var c = XDocument.Load(r);
                            var rf = c.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile");
                            if (rf != null) root = (string)rf.Attribute("full-path");
                        }
                    var entry = root != null ? zip.GetEntry(root) : null;
                    if (entry == null) entry = zip.Entries.FirstOrDefault(e => !e.FullName.StartsWith("META-INF") && (e.FullName.EndsWith(".xml") || e.FullName.EndsWith(".musicxml")));
                    if (entry == null) throw new Exception(L.T("nel file .mxl non c'è lo spartito", "no score inside the .mxl file"));
                    using (var r = XmlReader.Create(entry.Open(), settings)) doc = XDocument.Load(r);
                }
            }
            else using (var r = XmlReader.Create(path, settings)) doc = XDocument.Load(r);

            var top = doc.Root;
            if (top == null || top.Name.LocalName != "score-partwise")
                throw new Exception(top != null && top.Name.LocalName == "score-timewise"
                    ? L.T("MusicXML \"timewise\" non supportato: esportalo come \"partwise\"", "\"timewise\" MusicXML is not supported: export it as \"partwise\"")
                    : L.T("non è un file MusicXML", "not a MusicXML file"));
            var s = new ImpScore { Exact = true };
            s.Title = Str(El(El(top, "work"), "work-title")) ?? Str(El(top, "movement-title"));
            var ident = El(top, "identification");
            if (ident != null) s.Composer = ident.Elements().Where(e => e.Name.LocalName == "creator" && (string)e.Attribute("type") == "composer").Select(e => e.Value.Trim()).FirstOrDefault();

            // elenco delle parti: nome, programma, batteria, suoni delle percussioni
            var info = new Dictionary<string, Tuple<string, int, bool>>();
            var unpitched = new Dictionary<string, int>();
            foreach (var sp in Els(El(top, "part-list"), "score-part"))
            {
                string id = (string)sp.Attribute("id") ?? "";
                string name = Str(El(sp, "part-name")) ?? id;
                int prog = 0;
                bool drums = false;
                foreach (var mi in Els(sp, "midi-instrument"))
                {
                    int v;
                    if (int.TryParse(Str(El(mi, "midi-program")), out v) && v > 0) prog = v - 1;
                    if (Str(El(mi, "midi-channel")) == "10") drums = true;
                    if (int.TryParse(Str(El(mi, "midi-unpitched")), out v)) { unpitched[(string)mi.Attribute("id") ?? ""] = v - 1; drums = true; }
                }
                info[id] = Tuple.Create(name, prog, drums);
            }

            bool first = true;
            foreach (var part in Els(top, "part"))
            {
                string id = (string)part.Attribute("id") ?? "";
                Tuple<string, int, bool> pi;
                if (!info.TryGetValue(id, out pi)) pi = Tuple.Create(id, 0, false);
                int divisions = 1, staves = 1, mIndex = 0;
                var staffNotes = new Dictionary<int, List<ImpNote>>();
                var clefs = new Dictionary<int, string>();
                bool percClef = false;
                long measureStart = 0;
                foreach (var m in Els(part, "measure"))
                {
                    long pos = 0, maxPos = 0, lastOn = 0;
                    int num = 4, den = 4;
                    if (s.Bars.Count > 0) { num = s.Bars[s.Bars.Count - 1].Num; den = s.Bars[s.Bars.Count - 1].Den; }
                    if (!first && mIndex < s.Bars.Count) measureStart = s.Bars[mIndex].Start;
                    var bar = first ? new ImpBar { Start = measureStart } : null;
                    Func<string, long> Dur = d => { double v; return double.TryParse(d, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? (long)Math.Round(v * Tune.Quarter / Math.Max(1, divisions)) : 0; };
                    foreach (var e in m.Elements())
                    {
                        switch (e.Name.LocalName)
                        {
                            case "attributes":
                                {
                                    int v;
                                    if (int.TryParse(Str(El(e, "divisions")), out v) && v > 0) divisions = v;
                                    if (int.TryParse(Str(El(e, "staves")), out v) && v > 0) staves = v;
                                    var key = El(e, "key");
                                    if (key != null && first && s.Fifths == 99 && int.TryParse(Str(El(key, "fifths")), out v)) { s.Fifths = v; s.Minor = Str(El(key, "mode")) == "minor"; }
                                    var time = El(e, "time");
                                    int bn, bd;
                                    if (time != null && int.TryParse((Str(El(time, "beats")) ?? "").Split('+')[0], out bn) && int.TryParse(Str(El(time, "beat-type")), out bd) && bn > 0 && bd > 0) { num = bn; den = bd; }
                                    foreach (var c in Els(e, "clef"))
                                    {
                                        int st = 1;
                                        int.TryParse((string)c.Attribute("number"), out st);
                                        string sign = Str(El(c, "sign"));
                                        if (sign == "percussion") percClef = true;
                                        clefs[Math.Max(1, st)] = sign == "F" ? "bass" : sign == "G" ? "treble" : null;
                                    }
                                    break;
                                }
                            case "note":
                                {
                                    if (El(e, "grace") != null) break;
                                    long dur = Dur(Str(El(e, "duration")));
                                    bool chord = El(e, "chord") != null;
                                    long on = chord ? lastOn : pos;
                                    if (!chord) { lastOn = pos; pos += dur; maxPos = Math.Max(maxPos, pos); }
                                    if (El(e, "rest") != null || El(e, "cue") != null) break;
                                    int midi = -1;
                                    var pitch = El(e, "pitch");
                                    if (pitch != null) midi = Midi(Str(El(pitch, "step")), Str(El(pitch, "alter")), Str(El(pitch, "octave")));
                                    var unp = El(e, "unpitched");
                                    if (unp != null)
                                    {
                                        var inst = El(e, "instrument");
                                        int um;
                                        if (inst != null && unpitched.TryGetValue((string)inst.Attribute("id") ?? "", out um)) midi = um;
                                        else midi = Midi(Str(El(unp, "display-step")), null, Str(El(unp, "display-octave")));
                                    }
                                    if (midi < 0 || midi > 127) break;
                                    int staff = 1;
                                    int.TryParse(Str(El(e, "staff")), out staff);
                                    staff = Math.Max(1, staff);
                                    List<ImpNote> list;
                                    if (!staffNotes.TryGetValue(staff, out list)) staffNotes[staff] = list = new List<ImpNote>();
                                    long abs = measureStart + on;
                                    bool tieStop = e.Elements().Any(x => x.Name.LocalName == "tie" && (string)x.Attribute("type") == "stop");
                                    if (tieStop)
                                    {
                                        var prev = list.LastOrDefault(n => n.Pitch == midi && n.Off == abs);
                                        if (prev != null) { prev.Off = abs + dur; break; }
                                    }
                                    int vel = 80;
                                    double dv;
                                    if (double.TryParse((string)e.Attribute("dynamics"), NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) vel = Math.Max(1, Math.Min(127, (int)Math.Round(dv * 0.9)));
                                    list.Add(new ImpNote { On = abs, Off = abs + Math.Max(1, dur), Pitch = midi, Vel = vel });
                                    break;
                                }
                            case "backup": pos = Math.Max(0, pos - Dur(Str(El(e, "duration")))); break;
                            case "forward": pos += Dur(Str(El(e, "duration"))); maxPos = Math.Max(maxPos, pos); break;
                            case "direction":
                            case "sound":
                                if (first)
                                {
                                    var snd = e.Name.LocalName == "sound" ? e : El(e, "sound");
                                    double q;
                                    if (snd != null && double.TryParse((string)snd.Attribute("tempo"), NumberStyles.Float, CultureInfo.InvariantCulture, out q) && q > 0)
                                        s.Tempos.Add(new KeyValuePair<long, double>(measureStart + pos, q));
                                    else
                                    {
                                        var met = e.Descendants().FirstOrDefault(x => x.Name.LocalName == "metronome");
                                        if (met != null && Str(El(met, "beat-unit")) == "quarter" && double.TryParse(Str(El(met, "per-minute")), NumberStyles.Float, CultureInfo.InvariantCulture, out q) && q > 0)
                                            s.Tempos.Add(new KeyValuePair<long, double>(measureStart + pos, q));
                                    }
                                }
                                break;
                            case "barline":
                                if (bar != null)
                                {
                                    var rep = El(e, "repeat");
                                    if (rep != null) { if ((string)rep.Attribute("direction") == "forward") bar.RepStart = true; else bar.RepEnd = true; }
                                    var end = El(e, "ending");
                                    if (end != null && (string)end.Attribute("type") == "start")
                                    {
                                        string nums = (string)end.Attribute("number") ?? "";
                                        int en;
                                        if (int.TryParse(new string(nums.TakeWhile(char.IsDigit).ToArray()), out en)) bar.Ending = en;
                                    }
                                }
                                break;
                        }
                    }
                    long len = maxPos;
                    if (len <= 0) len = (long)Tune.Whole * num / den;
                    if (first)
                    {
                        bar.Len = len; bar.Num = num; bar.Den = den;
                        s.Bars.Add(bar);
                    }
                    measureStart = (first || mIndex >= s.Bars.Count ? measureStart : s.Bars[mIndex].Start) + (first ? len : mIndex < s.Bars.Count ? s.Bars[mIndex].Len : len);
                    mIndex++;
                }
                first = false;
                bool drums = pi.Item3 || percClef;
                bool piano = !drums && pi.Item2 <= 7 && staffNotes.Count == 2;
                foreach (var kv in staffNotes.OrderBy(x => x.Key))
                {
                    if (kv.Value.Count == 0) continue;
                    string name = pi.Item1;
                    if (staffNotes.Count > 1) name += piano ? " - " + (kv.Key == 1 ? L.T("destra", "right") : L.T("sinistra", "left")) : " " + kv.Key;
                    string clef;
                    clefs.TryGetValue(kv.Key, out clef);
                    s.Parts.Add(new ImpPart { Name = name, Program = drums ? -1 : pi.Item2, Drums = drums, Clef = drums ? null : clef, Notes = kv.Value.OrderBy(n => n.On).ToList() });
                }
            }
            s.Tempos.Sort((x, y) => x.Key.CompareTo(y.Key));
            if (s.Bars.Count == 0) throw new Exception(L.T("lo spartito è vuoto", "the score is empty"));
            return s;
        }

        static int Midi(string step, string alter, string octave)
        {
            int o, idx = "CDEFGAB".IndexOf((step ?? "").Trim().ToUpperInvariant());
            if (idx < 0 || !int.TryParse(octave, out o)) return -1;
            double a = 0;
            if (alter != null) double.TryParse(alter, NumberStyles.Float, CultureInfo.InvariantCulture, out a);
            return (o + 1) * 12 + new[] { 0, 2, 4, 5, 7, 9, 11 }[idx] + (int)Math.Round(a);
        }

        static XElement El(XElement e, string name) { return e == null ? null : e.Elements().FirstOrDefault(x => x.Name.LocalName == name); }
        static IEnumerable<XElement> Els(XElement e, string name) { return e == null ? Enumerable.Empty<XElement>() : e.Elements().Where(x => x.Name.LocalName == name); }
        static string Str(XElement e) { return e == null ? null : e.Value.Trim(); }
    }

    // ---------------- scrittura ABC ----------------

    static class AbcOut
    {
        const int Seg = 480;   // movimento per le terzine: la semiminima

        static readonly string[] MajorKeys = { "Cb", "Gb", "Db", "Ab", "Eb", "Bb", "F", "C", "G", "D", "A", "E", "B", "F#", "C#" };
        static readonly string[] MinorKeys = { "Abm", "Ebm", "Bbm", "Fm", "Cm", "Gm", "Dm", "Am", "Em", "Bm", "F#m", "C#m", "G#m", "D#m", "A#m" };

        public static string Write(ImpScore s)
        {
            var parts = s.Parts.Where(p => p.Notes.Count > 0).ToList();
            if (parts.Count == 0) throw new Exception(L.T("nel file non ci sono note", "there are no notes in the file"));
            // tonalità: quella scritta, altrimenti la più probabile dalle note
            string keyName;
            if (s.Fifths != 99 && s.Fifths >= -7 && s.Fifths <= 7) keyName = (s.Minor ? MinorKeys : MajorKeys)[s.Fifths + 7];
            else
            {
                var rec = parts.Where(p => !p.Drums).SelectMany(p => p.Notes).Select(n => new RecNote { On = n.On, Off = n.Off, Pitch = n.Pitch }).ToList();
                keyName = RecordingToAbc.DetectKey(rec) ?? "C";
            }
            var key = AbcParser.Parse("X:1\nK:" + keyName + "\n").Key;

            // battute fino all'ultima nota
            // (una nota suonata che sborda di poco oltre la battuta non ne crea una vuota)
            long last = parts.SelectMany(p => p.Notes).Max(n => n.Off) - (s.Exact ? 0 : Tune.Quarter / 4);
            var bars = s.Bars.ToList();
            while (bars.Count > 1 && bars[bars.Count - 1].Start >= last) bars.RemoveAt(bars.Count - 1);
            while (bars[bars.Count - 1].Start + bars[bars.Count - 1].Len < last)
            {
                var lb = bars[bars.Count - 1];
                bars.Add(new ImpBar { Start = lb.Start + lb.Len, Len = (long)Tune.Whole * lb.Num / lb.Den, Num = lb.Num, Den = lb.Den });
            }
            // tempo all'inizio di ogni battuta (solo i cambi di almeno 2 bpm, se no un MIDI "suonato" ne avrebbe ovunque)
            var barTempo = new int[bars.Count];
            int ti = 0, curTempo = s.Tempos.Count > 0 && s.Tempos[0].Key <= 0 ? (int)Math.Round(s.Tempos[0].Value) : 120, shown = curTempo;
            double tval = curTempo;
            for (int m = 0; m < bars.Count; m++)
            {
                while (ti < s.Tempos.Count && s.Tempos[ti].Key <= bars[m].Start + Seg / 4) tval = s.Tempos[ti++].Value;
                int t = (int)Math.Round(tval);
                if (Math.Abs(t - shown) >= 2) { barTempo[m] = t; shown = t; }
            }
            int firstTempo = curTempo;

            var sb = new StringBuilder();
            sb.Append("X:1\n");
            sb.Append("T:").Append(OneLine(s.Title)).Append('\n');
            if (!string.IsNullOrWhiteSpace(s.Composer)) sb.Append("C:").Append(OneLine(s.Composer)).Append('\n');
            sb.Append("M:").Append(bars[0].Num).Append('/').Append(bars[0].Den).Append('\n');
            sb.Append("L:1/8\n");
            sb.Append("Q:1/4=").Append(Math.Max(20, Math.Min(400, firstTempo))).Append('\n');
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                string clef = p.Clef;
                if (clef == null && !p.Drums)
                {
                    var ps = p.Notes.Select(n => n.Pitch).OrderBy(x => x).ToList();
                    clef = ps[ps.Count / 2] < 60 ? "bass" : "treble";
                }
                sb.Append("V:").Append(i + 1).Append(" name=\"").Append(p.Name.Replace("\"", "'")).Append('"');
                if (clef != null) sb.Append(" clef=").Append(clef);
                sb.Append('\n');
            }
            sb.Append("K:").Append(keyName).Append('\n');
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                sb.Append("V:").Append(i + 1).Append('\n');
                if (p.Drums) sb.Append("%%MIDI channel 10\n");
                else sb.Append("%%MIDI program ").Append(Math.Max(0, Math.Min(127, p.Program))).Append('\n');
                sb.Append(Voice(p, bars, barTempo, key, s.Exact));
            }
            return sb.ToString();
        }

        static string OneLine(string s) { return (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim(); }

        // Movimenti a terzine e quantizzazione delle note di un pentagramma
        static List<ImpNote> Quantize(List<ImpNote> src, List<ImpBar> bars, bool exact, HashSet<long> triplets)
        {
            int baseGrid = exact ? 30 : 120;
            Func<long, int> barOf = t =>
            {
                int lo = 0, hi = bars.Count - 1;
                while (lo < hi) { int mid = (lo + hi + 1) / 2; if (bars[mid].Start <= t) lo = mid; else hi = mid - 1; }
                return lo;
            };
            Func<ImpBar, bool> canTriplet = b => b.Den <= 4 && !(b.Den == 8 && b.Num % 3 == 0) && b.Len % Seg == 0;
            // segmento (movimento) di un istante
            Func<long, long> segOf = t => { var b = bars[barOf(t)]; long rel = t - b.Start; return b.Start + Math.Max(0, rel / Seg) * Seg; };

            // terzine: dove gli attacchi stanno molto meglio su 1/3 di movimento che sulla griglia normale
            foreach (var g in src.GroupBy(n => segOf(n.On)))
            {
                var b = bars[barOf(g.Key)];
                if (!canTriplet(b)) continue;
                double e0 = 0, e3 = 0;
                int inner = 0;
                bool third = false;
                foreach (long on in g.Select(n => n.On).Distinct())
                {
                    long rel = on - g.Key;
                    e0 += Math.Abs(rel - Math.Round((double)rel / baseGrid) * baseGrid);
                    double r3 = Math.Round(rel / 160.0) * 160;
                    e3 += Math.Abs(rel - r3);
                    if (rel > baseGrid / 2) inner++;
                    if (r3 == 160 || r3 == 320) third = true;
                }
                if (third && inner >= 1 && (exact ? e3 < e0 * 0.5 : e3 < e0 * 0.9)) triplets.Add(g.Key);
            }
            Func<long, bool, long> q = (t, isEnd) =>
            {
                // la fine di una nota si quantizza con la griglia del movimento in cui cade (t - 1: la fine esatta di un movimento resta lì)
                long seg = segOf(isEnd ? Math.Max(0, t - 1) : t);
                var b = bars[barOf(seg)];
                bool trip = triplets.Contains(seg);
                int grid = trip ? 160 : canTriplet(b) || b.Len % baseGrid == 0 ? baseGrid : 30;
                long rel = t - seg;
                long r = (long)Math.Round((double)rel / grid) * grid;
                return seg + r;
            };
            var res = new List<ImpNote>();
            foreach (var n in src)
            {
                long a = q(n.On, false), e = q(n.Off, true);
                if (e <= a)
                {
                    long seg = segOf(a);
                    e = a + (triplets.Contains(seg) ? 160 : baseGrid);
                }
                res.Add(new ImpNote { On = a, Off = e, Pitch = n.Pitch, Vel = n.Vel });
            }
            // stessa nota ripetuta: la prima finisce dove inizia la seconda
            res = res.OrderBy(n => n.On).ThenBy(n => n.Pitch).ToList();
            var lastOf = new Dictionary<int, ImpNote>();
            var clean = new List<ImpNote>();
            foreach (var n in res)
            {
                ImpNote prev;
                if (lastOf.TryGetValue(n.Pitch, out prev))
                {
                    if (prev.On == n.On) { prev.Off = Math.Max(prev.Off, n.Off); continue; }
                    if (prev.Off > n.On) prev.Off = n.On;
                }
                lastOf[n.Pitch] = n;
                clean.Add(n);
            }
            if (!exact)
            {
                // legato di chi suona: una nota che sborda appena nell'attacco successivo si ferma lì
                var ons = clean.Select(n => n.On).Distinct().OrderBy(x => x).ToList();
                foreach (var n in clean)
                {
                    int k = ons.BinarySearch(n.On + 1);
                    if (k < 0) k = ~k;
                    if (k < ons.Count && ons[k] < n.Off && n.Off - ons[k] <= baseGrid && ons[k] > n.On) n.Off = ons[k];
                }
            }
            return clean;
        }

        static string Voice(ImpPart p, List<ImpBar> bars, int[] barTempo, KeySig key, bool exact)
        {
            var triplets = new HashSet<long>();
            var notes = Quantize(p.Notes, bars, exact, triplets);
            long end = bars[bars.Count - 1].Start + bars[bars.Count - 1].Len;
            var bounds = new SortedSet<long>();
            foreach (var b in bars) bounds.Add(b.Start);
            bounds.Add(end);
            foreach (long t in triplets) { bounds.Add(t); bounds.Add(t + Seg); }
            foreach (var n in notes) { bounds.Add(n.On); bounds.Add(Math.Min(end, n.Off)); }
            var bl = bounds.ToList();
            long unit = Tune.Whole / 8;
            var sb = new StringBuilder();
            int onLine = 0, num = bars[0].Num, den = bars[0].Den;
            int ni = 0;
            var active = new List<ImpNote>();
            for (int m = 0; m < bars.Count; m++)
            {
                var bar = bars[m];
                long m0 = bar.Start, m1 = bar.Start + bar.Len;
                if (bar.RepStart) sb.Append("|:");
                if (bar.Ending > 0) sb.Append('[').Append(bar.Ending).Append(' ');
                if (bar.Num != num || bar.Den != den) { sb.Append("[M:").Append(bar.Num).Append('/').Append(bar.Den).Append("] "); num = bar.Num; den = bar.Den; }
                if (barTempo[m] > 0) sb.Append("[Q:1/4=").Append(barTempo[m]).Append("] ");
                int beat = bar.Den == 8 && bar.Num % 3 == 0 && bar.Num > 3 ? 720 : Tune.Whole / Math.Max(1, bar.Den);
                var acc = new Dictionary<int, int>();
                int lo = bl.BinarySearch(m0);
                if (lo < 0) lo = ~lo;
                for (int s = lo; s < bl.Count && bl[s] < m1; s++)
                {
                    long a = bl[s], b = s + 1 < bl.Count ? Math.Min(m1, bl[s + 1]) : m1;
                    if (b <= a) continue;
                    while (ni < notes.Count && notes[ni].On <= a) active.Add(notes[ni++]);
                    active.RemoveAll(n => n.Off <= a);
                    var sounding = active.Where(n => n.Off >= b).ToList();
                    long rel = a - m0;
                    bool trip = triplets.Contains(a);
                    if (s > lo && (rel % beat == 0 || trip)) sb.Append(' ');
                    if (trip)
                    {
                        int k = 0;
                        for (int j = s; j < bl.Count && bl[j] < a + Seg; j++) k++;
                        sb.Append("(3:2:").Append(k);
                    }
                    long dur = b - a;
                    long segA = a - ((a - m0) % Seg);
                    if (triplets.Contains(segA) && bar.Len % Seg == 0) dur = dur * 3 / 2;
                    string len = RecordingToAbc.Len(dur, unit);
                    if (sounding.Count == 0) { sb.Append('z').Append(len); continue; }
                    var parts = new List<string>();
                    foreach (int pitch in sounding.Select(n => n.Pitch).Distinct().OrderBy(x => x))
                    {
                        bool tie = sounding.Any(n => n.Pitch == pitch && n.Off > b);
                        parts.Add(RecordingToAbc.Pitch(pitch, key, acc) + (tie ? "-" : ""));
                    }
                    if (parts.Count == 1) sb.Append(parts[0].TrimEnd('-')).Append(len).Append(parts[0].EndsWith("-") ? "-" : "");
                    else
                    {
                        bool allTie = parts.All(x => x.EndsWith("-"));
                        sb.Append('[').Append(string.Join("", parts.Select(x => allTie ? x.TrimEnd('-') : x))).Append(']').Append(len).Append(allTie ? "-" : "");
                    }
                }
                bool lastBar = m == bars.Count - 1;
                sb.Append(bar.RepEnd ? " :|" : lastBar ? " |]" : " |");
                if (!lastBar && ++onLine == 4) { sb.Append('\n'); onLine = 0; }
                else if (!lastBar) sb.Append(' ');
            }
            return sb.ToString().Replace("  ", " ").Trim() + "\n";
        }
    }
}
