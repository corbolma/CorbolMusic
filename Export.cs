// Esportazione dello spartito:
//  - ScorePages: lo spartito impaginato in A4 (unità = 1/100 di pollice), con numero di pagina.
//  - PDF: vettoriale tramite la stampante "Microsoft Print to PDF" di Windows; se manca, PDF con le pagine
//    come immagini JPEG a 200 dpi (scritto qui, senza librerie).
//  - PNG: una immagine per pagina a 300 dpi.
//  - Stampa con anteprima.
//  - MusicXML 4.0 (partwise): per aprire e modificare lo spartito in MuseScore, Sibelius, Finale, Dorico.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Threading;

namespace CorbolMusic
{
    class ScorePages
    {
        public const float PageW = 827, PageH = 1169;          // A4 in centesimi di pollice
        public const float MarginX = 45, MarginTop = 50, MarginBottom = 60;
        public const float Sp = 6.6f;                           // pentagramma alto circa 6,7 mm
        readonly ScoreLayout lay;
        readonly Tune tune;
        public readonly List<Tuple<float, float>> Ranges;
        public int Count { get { return Ranges.Count; } }

        public ScorePages(Tune t)
        {
            tune = t;
            lay = ScoreLayout.Build(t, PageW - 2 * MarginX, Sp);
            Ranges = lay.PageRanges(PageH - MarginTop - MarginBottom);
        }

        // Disegna la pagina i con l'origine nell'angolo in alto a sinistra del foglio (unità 1/100")
        public void Draw(Graphics g, int i)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var st = g.Save();
            g.TranslateTransform(MarginX, MarginTop);
            lay.DrawRange(g, Ranges[i].Item1, Ranges[i].Item2);
            g.Restore(st);
            if (Count > 1 || !string.IsNullOrEmpty(tune.Title))
                using (var f = new Font("Georgia", 9f, FontStyle.Italic, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                {
                    string foot = (i > 0 && !string.IsNullOrEmpty(tune.Title) ? tune.Title + "  ·  " : "") + (Count > 1 ? (i + 1) + " / " + Count : "");
                    g.DrawString(foot, f, Brushes.DimGray, new RectangleF(0, PageH - MarginBottom + 25, PageW, 20), sf);
                }
        }

        public Bitmap Render(int i, int dpi)
        {
            float k = dpi / 100f;
            var bmp = new Bitmap((int)Math.Round(PageW * k), (int)Math.Round(PageH * k));
            bmp.SetResolution(dpi, dpi);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.PageUnit = GraphicsUnit.Pixel;
                g.ScaleTransform(k, k);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                Draw(g, i);
            }
            return bmp;
        }

        // PNG: "nome.png" per una pagina, "nome-1.png", "nome-2.png"... per più pagine. Restituisce i file creati.
        public List<string> SavePng(string path, int dpi = 300)
        {
            var files = new List<string>();
            for (int i = 0; i < Count; i++)
            {
                string f = Count == 1 ? path : Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + "-" + (i + 1) + Path.GetExtension(path));
                using (var b = Render(i, dpi)) b.Save(f, ImageFormat.Png);
                files.Add(f);
            }
            return files;
        }

        public PrintDocument Document()
        {
            var doc = new PrintDocument { DocumentName = string.IsNullOrEmpty(tune.Title) ? "CorbolMusic" : tune.Title };
            foreach (PaperSize ps in doc.PrinterSettings.PaperSizes)
                if (ps.Kind == PaperKind.A4) { doc.DefaultPageSettings.PaperSize = ps; break; }
            doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            doc.OriginAtMargins = false;
            int page = 0;
            doc.BeginPrint += delegate { page = 0; };
            doc.PrintPage += (s, e) =>
            {
                var g = e.Graphics;
                // le coordinate della stampante partono dall'area stampabile: si riporta l'origine al bordo del foglio
                g.TranslateTransform(-e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                Draw(g, page);
                page++;
                e.HasMorePages = page < Count;
            };
            return doc;
        }

        // PDF vettoriale con "Microsoft Print to PDF"; false se la stampante non c'è o non ha funzionato
        public bool SavePdfVector(string path)
        {
            try
            {
                var doc = Document();
                doc.PrinterSettings.PrinterName = "Microsoft Print to PDF";
                if (!doc.PrinterSettings.IsValid) return false;
                foreach (PaperSize ps in doc.PrinterSettings.PaperSizes)
                    if (ps.Kind == PaperKind.A4) { doc.DefaultPageSettings.PaperSize = ps; break; }
                if (File.Exists(path)) File.Delete(path);
                doc.PrinterSettings.PrintToFile = true;
                doc.PrinterSettings.PrintFileName = path;
                doc.PrintController = new StandardPrintController();
                doc.Print();
                // il file lo scrive lo spooler di Windows: si aspetta che sia completo
                for (int i = 0; i < 100; i++)
                {
                    try
                    {
                        if (File.Exists(path) && new FileInfo(path).Length > 0)
                            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) return true;
                    }
                    catch (IOException) { }
                    Thread.Sleep(100);
                }
                return File.Exists(path);
            }
            catch { return false; }
        }

        // PDF con le pagine come immagini JPEG (ripiego)
        public void SavePdfRaster(string path, int dpi = 200)
        {
            var objs = new List<byte[]>();
            var pageIds = new List<int>();
            int n = Count;
            // oggetti: 1 catalogo, 2 pagine, poi per ogni pagina: pagina, contenuto, immagine
            for (int i = 0; i < n; i++) pageIds.Add(3 + i * 3);
            objs.Add(Ascii("<< /Type /Catalog /Pages 2 0 R >>"));
            objs.Add(Ascii("<< /Type /Pages /Kids [" + string.Join(" ", pageIds.Select(id => id + " 0 R")) + "] /Count " + n + " >>"));
            var jpg = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
            var ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
            string w = Num(PageW * 0.72f), h = Num(PageH * 0.72f);   // punti PDF (1/72")
            for (int i = 0; i < n; i++)
            {
                int pid = pageIds[i];
                byte[] img;
                int iw, ih;
                using (var b = Render(i, dpi))
                using (var ms = new MemoryStream())
                {
                    b.Save(ms, jpg, ep);
                    img = ms.ToArray(); iw = b.Width; ih = b.Height;
                }
                objs.Add(Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + w + " " + h + "] /Resources << /XObject << /Im0 " + (pid + 2) + " 0 R >> >> /Contents " + (pid + 1) + " 0 R >>"));
                var content = Ascii("q " + w + " 0 0 " + h + " 0 0 cm /Im0 Do Q");
                objs.Add(Concat(Ascii("<< /Length " + content.Length + " >>\nstream\n"), content, Ascii("\nendstream")));
                objs.Add(Concat(Ascii("<< /Type /XObject /Subtype /Image /Width " + iw + " /Height " + ih + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + img.Length + " >>\nstream\n"), img, Ascii("\nendstream")));
            }
            using (var f = File.Create(path))
            {
                var offsets = new List<long>();
                Write(f, Ascii("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n"));
                for (int i = 0; i < objs.Count; i++)
                {
                    offsets.Add(f.Position);
                    Write(f, Ascii((i + 1) + " 0 obj\n"));
                    Write(f, objs[i]);
                    Write(f, Ascii("\nendobj\n"));
                }
                long xref = f.Position;
                var sb = new StringBuilder("xref\n0 " + (objs.Count + 1) + "\n0000000000 65535 f \n");
                foreach (var o in offsets) sb.Append(o.ToString("0000000000")).Append(" 00000 n \n");
                sb.Append("trailer\n<< /Size " + (objs.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
                Write(f, Ascii(sb.ToString()));
            }
        }

        static string Num(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        static byte[] Ascii(string s) { return Encoding.GetEncoding(28591).GetBytes(s); }
        static void Write(Stream s, byte[] b) { s.Write(b, 0, b.Length); }
        static byte[] Concat(params byte[][] parts)
        {
            var ms = new MemoryStream();
            foreach (var p in parts) ms.Write(p, 0, p.Length);
            return ms.ToArray();
        }
    }

    static class MusicXml
    {
        static readonly int[] LetterSemis = { 0, 2, 4, 5, 7, 9, 11 };
        static readonly HashSet<int> Cymbals = new HashSet<int> { 42, 44, 46, 49, 51, 52, 53, 55, 57, 59 };

        static string X(string s) { return SecurityElement.Escape(s ?? ""); }

        // MusicXML: volume 0-100 (percentuale del massimo MIDI)
        static string XmlVolume(Voice v) { return "<volume>" + Math.Round(v.Volume * 100.0 / 127, 1).ToString(CultureInfo.InvariantCulture) + "</volume>"; }

        static string TypeName(int bas)
        {
            switch (bas)
            {
                case 1920: return "whole";
                case 960: return "half";
                case 480: return "quarter";
                case 240: return "eighth";
                case 120: return "16th";
                case 60: return "32nd";
                default: return "64th";
            }
        }

        public static void Write(string path, Tune t, Timeline tl)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\"?>\n");
            sb.Append("<!DOCTYPE score-partwise PUBLIC \"-//Recordare//DTD MusicXML 4.0 Partwise//EN\" \"http://www.musicxml.org/dtds/partwise.dtd\">\n");
            sb.Append("<score-partwise version=\"4.0\">\n");
            if (!string.IsNullOrEmpty(t.Title)) sb.Append("  <work><work-title>").Append(X(t.Title)).Append("</work-title></work>\n");
            sb.Append("  <identification>\n");
            if (!string.IsNullOrEmpty(t.Composer)) sb.Append("    <creator type=\"composer\">").Append(X(t.Composer)).Append("</creator>\n");
            sb.Append("    <encoding><software>CorbolMusic ").Append(AppVersion.Text).Append("</software><encoding-date>")
              .Append(DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("</encoding-date></encoding>\n  </identification>\n");
            if (!string.IsNullOrEmpty(t.Title))
                sb.Append("  <credit page=\"1\"><credit-type>title</credit-type><credit-words justify=\"center\" valign=\"top\" font-size=\"22\">").Append(X(t.Title)).Append("</credit-words></credit>\n");
            if (!string.IsNullOrEmpty(t.Composer))
                sb.Append("  <credit page=\"1\"><credit-type>composer</credit-type><credit-words justify=\"right\" valign=\"top\">").Append(X(t.Composer)).Append("</credit-words></credit>\n");

            // Elenco delle parti
            sb.Append("  <part-list>\n");
            for (int v = 0; v < t.Voices.Count; v++)
            {
                var voice = t.Voices[v];
                string id = "P" + (v + 1);
                int ch;
                if (!tl.Channels.TryGetValue(voice, out ch)) ch = v;
                sb.Append("    <score-part id=\"").Append(id).Append("\">\n      <part-name>").Append(X(AbcParser.VoiceLabel(voice))).Append("</part-name>\n");
                if (voice.Drums)
                {
                    foreach (int p in DrumPitches(voice))
                        sb.Append("      <score-instrument id=\"").Append(id).Append("-I").Append(p).Append("\"><instrument-name>").Append(DrumName(p)).Append("</instrument-name></score-instrument>\n");
                    foreach (int p in DrumPitches(voice))
                        sb.Append("      <midi-instrument id=\"").Append(id).Append("-I").Append(p).Append("\"><midi-channel>10</midi-channel><midi-unpitched>").Append(p + 1).Append("</midi-unpitched>").Append(XmlVolume(voice)).Append("</midi-instrument>\n");
                }
                else
                {
                    sb.Append("      <score-instrument id=\"").Append(id).Append("-I1\"><instrument-name>").Append(X(AbcParser.VoiceLabel(voice))).Append("</instrument-name></score-instrument>\n");
                    sb.Append("      <midi-instrument id=\"").Append(id).Append("-I1\"><midi-channel>").Append(ch + 1).Append("</midi-channel><midi-program>").Append(voice.Program + 1).Append("</midi-program>").Append(XmlVolume(voice)).Append("</midi-instrument>\n");
                }
                sb.Append("    </score-part>\n");
            }
            sb.Append("  </part-list>\n");

            int nm = t.MeasureCount;
            int[] ending = Endings(t, nm);
            for (int v = 0; v < t.Voices.Count; v++)
            {
                var voice = t.Voices[v];
                string id = "P" + (v + 1);
                sb.Append("  <part id=\"").Append(id).Append("\">\n");
                KeySig lastKey = null;
                int lastNum = 0, lastDen = 0;
                string lastSym = null;
                for (int mi = 0; mi < nm; mi++)
                {
                    var refM = RefMeasure(t, mi);
                    var m = mi < voice.Measures.Count ? voice.Measures[mi] : null;
                    var info = m ?? refM;
                    int len = t.Voices.Where(x => mi < x.Measures.Count).Select(x => x.Measures[mi].Length).DefaultIfEmpty(t.BarLength(info.MeterNum, info.MeterDen)).Max();
                    bool implicitBar = mi == 0 && len < t.BarLength(info.MeterNum, info.MeterDen);
                    sb.Append("    <measure number=\"").Append(implicitBar ? "0" : (mi + (RefMeasureShort(t) ? 0 : 1)).ToString()).Append("\"").Append(implicitBar ? " implicit=\"yes\"" : "").Append(">\n");
                    // ritornello e finale alternativo all'inizio
                    if (refM.RepeatStart || (ending[mi] > 0 && (mi == 0 || ending[mi - 1] != ending[mi] || refM.Ending > 0)))
                    {
                        sb.Append("      <barline location=\"left\">");
                        if (refM.RepeatStart) sb.Append("<bar-style>heavy-light</bar-style>");
                        if (ending[mi] > 0 && (mi == 0 || ending[mi - 1] != ending[mi] || refM.Ending > 0)) sb.Append("<ending number=\"").Append(ending[mi]).Append("\" type=\"start\">").Append(ending[mi]).Append(".</ending>");
                        if (refM.RepeatStart) sb.Append("<repeat direction=\"forward\"/>");
                        sb.Append("</barline>\n");
                    }
                    // attributi: divisioni, armatura, tempo, chiave
                    var key = info.Key ?? t.Key;
                    bool keyCh = lastKey == null || key.Fifths != lastKey.Fifths || key.Name != lastKey.Name;
                    bool meterCh = info.MeterNum != lastNum || info.MeterDen != lastDen || info.MeterSym != lastSym;
                    if (mi == 0 || keyCh || meterCh)
                    {
                        sb.Append("      <attributes>\n");
                        if (mi == 0) sb.Append("        <divisions>").Append(Tune.Quarter).Append("</divisions>\n");
                        if (keyCh) sb.Append("        <key><fifths>").Append(key.Fifths).Append("</fifths><mode>").Append(key.Name.EndsWith("m") ? "minor" : "major").Append("</mode></key>\n");
                        if (meterCh)
                        {
                            sb.Append("        <time").Append(info.MeterSym == "C" ? " symbol=\"common\"" : info.MeterSym == "C|" ? " symbol=\"cut\"" : "").Append("><beats>")
                              .Append(info.MeterNum).Append("</beats><beat-type>").Append(info.MeterDen).Append("</beat-type></time>\n");
                        }
                        if (mi == 0)
                        {
                            if (voice.Clef == Clef.Bass) sb.Append("        <clef><sign>F</sign><line>4</line></clef>\n");
                            else if (voice.Clef == Clef.Perc) sb.Append("        <clef><sign>percussion</sign></clef>\n");
                            else sb.Append("        <clef><sign>G</sign><line>2</line></clef>\n");
                        }
                        sb.Append("      </attributes>\n");
                        lastKey = key; lastNum = info.MeterNum; lastDen = info.MeterDen; lastSym = info.MeterSym;
                    }
                    // indicazione di tempo (prima parte, prima battuta o cambio)
                    if (v == 0)
                    {
                        int k = tl.Order.IndexOf(mi);
                        int tempo = k >= 0 ? tl.OrderTempo[k] : t.Tempo;
                        int prevTempo = mi == 0 ? -1 : (tl.Order.IndexOf(mi - 1) >= 0 ? tl.OrderTempo[tl.Order.IndexOf(mi - 1)] : tempo);
                        if (tempo != prevTempo)
                            sb.Append("      <direction placement=\"above\"><direction-type><metronome><beat-unit>quarter</beat-unit><per-minute>").Append(tempo)
                              .Append("</per-minute></metronome></direction-type><sound tempo=\"").Append(tempo).Append("\"/></direction>\n");
                    }
                    if (m == null || m.Elems.Count == 0)
                        sb.Append("      <note><rest measure=\"yes\"/><duration>").Append(len).Append("</duration><voice>1</voice></note>\n");
                    else WriteElems(sb, t, voice, m, id);
                    // barra finale, ritornello, fine del finale alternativo
                    string bar = refM.EndBar;
                    bool endEnding = ending[mi] > 0 && (mi == nm - 1 || ending[mi + 1] != ending[mi] || (RefMeasure(t, mi + 1) != null && RefMeasure(t, mi + 1).Ending > 0));
                    if (bar != "|" || endEnding)
                    {
                        sb.Append("      <barline location=\"right\"><bar-style>").Append(bar == "||" ? "light-light" : bar == "|" ? "regular" : "light-heavy").Append("</bar-style>");
                        if (endEnding) sb.Append("<ending number=\"").Append(ending[mi]).Append("\" type=\"").Append(refM.RepeatEnd ? "stop" : "discontinue").Append("\"/>");
                        if (refM.RepeatEnd) sb.Append("<repeat direction=\"backward\"/>");
                        sb.Append("</barline>\n");
                    }
                    sb.Append("    </measure>\n");
                }
                sb.Append("  </part>\n");
            }
            sb.Append("</score-partwise>\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        static bool RefMeasureShort(Tune t)
        {
            var m = RefMeasure(t, 0);
            return m != null && m.Length < t.BarLength(m.MeterNum, m.MeterDen);
        }

        static Measure RefMeasure(Tune t, int mi)
        {
            foreach (var v in t.Voices) if (mi < v.Measures.Count) return v.Measures[mi];
            return null;
        }

        static int[] Endings(Tune t, int n)
        {
            var e = new int[n];
            int cur = 0;
            for (int i = 0; i < n; i++)
            {
                var m = RefMeasure(t, i);
                if (m == null) continue;
                if (m.Ending > 0) cur = m.Ending;
                else if (m.RepeatStart) cur = 0;
                e[i] = cur;
                if (cur > 0 && (m.RepeatEnd || m.EndBar == "||" || m.EndBar == "|]")) cur = 0;
            }
            return e;
        }

        static List<int> DrumPitches(Voice v)
        {
            return v.Measures.SelectMany(m => m.Elems).SelectMany(e => e.Notes).Select(h => h.Midi).Distinct().OrderBy(x => x).ToList();
        }

        static string DrumName(int p)
        {
            switch (p)
            {
                case 35: case 36: return "Bass Drum";
                case 37: return "Side Stick";
                case 38: case 40: return "Snare";
                case 42: return "Closed Hi-Hat";
                case 44: return "Pedal Hi-Hat";
                case 46: return "Open Hi-Hat";
                case 49: case 57: return "Crash Cymbal";
                case 51: case 59: return "Ride Cymbal";
                case 41: case 43: return "Low Tom";
                case 45: case 47: return "Mid Tom";
                case 48: case 50: return "High Tom";
                default: return "Drum " + p;
            }
        }

        static void WriteElems(StringBuilder sb, Tune t, Voice voice, Measure m, string partId)
        {
            // travature: stessi gruppi dello spartito (note brevi consecutive senza spazi)
            var beam = new Dictionary<Elem, string>();
            List<Elem> cur = null;
            Action flush = () =>
            {
                if (cur != null && cur.Count > 1)
                    for (int i = 0; i < cur.Count; i++) beam[cur[i]] = i == 0 ? "begin" : i == cur.Count - 1 ? "end" : "continue";
            };
            foreach (var el in m.Elems)
            {
                bool beamable = !el.IsRest && el.Base <= 240 && el.Base > 0;
                if (!beamable || el.SpaceBefore || cur == null) { flush(); cur = beamable ? new List<Elem> { el } : null; }
                else cur.Add(el);
            }
            flush();

            // legature di portamento e forcelle: dove iniziano e dove finiscono
            var flat = MarkSpan.Flat(voice);
            var slurs = MarkSpan.Slurs(flat);
            var pins = MarkSpan.Hairpins(flat);
            var slurStart = new HashSet<Elem>(slurs.Select(x => flat[x.First]));
            var slurStop = new HashSet<Elem>(slurs.Select(x => flat[x.Last]));
            var pinStart = pins.ToDictionary(x => flat[x.First], x => x.Dir);
            var pinStop = new HashSet<Elem>(pins.Select(x => flat[x.Last]));
            Action<string> wedge = type => sb.Append("      <direction placement=\"below\"><direction-type><wedge type=\"").Append(type).Append("\"/></direction-type></direction>\n");

            foreach (var el in m.Elems)
            {
                int pinDir;
                if (!string.IsNullOrEmpty(el.ChordSym)) Harmony(sb, el.ChordSym);
                if (!string.IsNullOrEmpty(el.Dyn))
                    sb.Append("      <direction placement=\"below\"><direction-type><dynamics><").Append(el.Dyn).Append("/></dynamics></direction-type></direction>\n");
                if (pinStart.TryGetValue(el, out pinDir)) wedge(pinDir > 0 ? "crescendo" : "diminuendo");
                bool wholeRest = el.IsRest && (el.BarRest || (m.Elems.Count == 1 && el.Dur >= t.BarLength(m.MeterNum, m.MeterDen)));
                int normal = 0;
                if (el.Tuplet > 0)
                {
                    int written = el.Base * (el.Dots == 0 ? 4 : el.Dots == 1 ? 6 : 7) / 4;
                    normal = el.Dur > 0 ? (int)Math.Round((double)el.Tuplet * el.Dur / written) : 2;
                }
                if (el.IsRest)
                {
                    sb.Append("      <note").Append(el.Invisible ? " print-object=\"no\"" : "").Append(">").Append(wholeRest ? "<rest measure=\"yes\"/>" : "<rest/>")
                      .Append("<duration>").Append(el.Dur).Append("</duration><voice>1</voice>");
                    if (!wholeRest) { sb.Append("<type>").Append(TypeName(el.Base)).Append("</type>"); for (int d = 0; d < el.Dots; d++) sb.Append("<dot/>"); }
                    if (el.Tuplet > 0) sb.Append("<time-modification><actual-notes>").Append(el.Tuplet).Append("</actual-notes><normal-notes>").Append(normal).Append("</normal-notes></time-modification>");
                    sb.Append("</note>\n");
                    if (pinStop.Contains(el)) wedge("stop");
                    continue;
                }
                var heads = el.Notes.OrderBy(h => h.Step).ToList();
                for (int i = 0; i < heads.Count; i++)
                {
                    var h = heads[i];
                    int letter = ((h.Step % 7) + 7) % 7, octave = (int)Math.Floor(h.Step / 7.0);
                    sb.Append("      <note>");
                    if (i > 0) sb.Append("<chord/>");
                    if (voice.Drums)
                        sb.Append("<unpitched><display-step>").Append("CDEFGAB"[letter]).Append("</display-step><display-octave>").Append(octave).Append("</display-octave></unpitched>");
                    else
                    {
                        int alter = h.Midi - ((octave + 1) * 12 + LetterSemis[letter]);
                        sb.Append("<pitch><step>").Append("CDEFGAB"[letter]).Append("</step>");
                        if (alter != 0) sb.Append("<alter>").Append(alter).Append("</alter>");
                        sb.Append("<octave>").Append(octave).Append("</octave></pitch>");
                    }
                    sb.Append("<duration>").Append(el.Dur).Append("</duration>");
                    bool tieStop = TiedFromPrevious(voice, el, h);
                    if (tieStop) sb.Append("<tie type=\"stop\"/>");
                    if (h.Tie) sb.Append("<tie type=\"start\"/>");
                    if (voice.Drums) sb.Append("<instrument id=\"").Append(partId).Append("-I").Append(h.Midi).Append("\"/>");
                    sb.Append("<voice>1</voice><type>").Append(TypeName(el.Base)).Append("</type>");
                    for (int d = 0; d < el.Dots; d++) sb.Append("<dot/>");
                    if (h.ShownAcc != 0)
                        sb.Append("<accidental>").Append(h.ShownAcc == 1 ? "sharp" : h.ShownAcc == -1 ? "flat" : h.ShownAcc == 2 ? "double-sharp" : h.ShownAcc == -2 ? "flat-flat" : "natural").Append("</accidental>");
                    if (el.Tuplet > 0) sb.Append("<time-modification><actual-notes>").Append(el.Tuplet).Append("</actual-notes><normal-notes>").Append(normal).Append("</normal-notes></time-modification>");
                    if (voice.Drums && Cymbals.Contains(h.Midi)) sb.Append("<notehead>x</notehead>");
                    string b;
                    if (i == 0 && beam.TryGetValue(el, out b))
                    {
                        sb.Append("<beam number=\"1\">").Append(b).Append("</beam>");
                    }
                    var nota = new StringBuilder();
                    if (tieStop) nota.Append("<tied type=\"stop\"/>");
                    if (h.Tie) nota.Append("<tied type=\"start\"/>");
                    if (i == 0 && el.Tuplet > 0 && el.TupletStart) nota.Append("<tuplet type=\"start\" bracket=\"").Append(beam.ContainsKey(el) ? "no" : "yes").Append("\"/>");
                    if (i == 0 && el.Tuplet > 0 && el.TupletEnd) nota.Append("<tuplet type=\"stop\"/>");
                    if (i == 0 && slurStop.Contains(el)) nota.Append("<slur type=\"stop\" number=\"1\"/>");
                    if (i == 0 && slurStart.Contains(el)) nota.Append("<slur type=\"start\" number=\"1\"/>");
                    if (i == 0 && el.Art != 0 && !el.Piece)
                    {
                        nota.Append("<articulations>");
                        if ((el.Art & Art.Accent) != 0) nota.Append("<accent/>");
                        if ((el.Art & Art.Marcato) != 0) nota.Append("<strong-accent type=\"up\"/>");
                        if ((el.Art & Art.Staccato) != 0) nota.Append("<staccato/>");
                        if ((el.Art & Art.Tenuto) != 0) nota.Append("<tenuto/>");
                        nota.Append("</articulations>");
                    }
                    if (nota.Length > 0) sb.Append("<notations>").Append(nota).Append("</notations>");
                    if (i == 0) Lyrics(sb, el);
                    sb.Append("</note>\n");
                }
                if (pinStop.Contains(el)) wedge("stop");
            }
        }

        // Testo cantato: una <lyric> per strofa; syllabic dice dove sta la sillaba nella parola
        static void Lyrics(StringBuilder sb, Elem el)
        {
            for (int k = 0; k < el.Lyrics.Count; k++)
            {
                var ly = el.Lyrics[k];
                if (ly == null || ly.Text.Length == 0) continue;
                string syl = ly.HyphenBefore ? (ly.Hyphen ? "middle" : "end") : (ly.Hyphen ? "begin" : "single");
                sb.Append("<lyric number=\"").Append(k + 1).Append("\"><syllabic>").Append(syl).Append("</syllabic><text>").Append(X(ly.Text)).Append("</text>");
                if (ly.ExtendTo != null) sb.Append("<extend/>");
                sb.Append("</lyric>");
            }
        }

        // La nota è la continuazione di una legatura di valore della nota precedente nella stessa voce?
        static bool TiedFromPrevious(Voice v, Elem el, NoteHead h)
        {
            Elem prev = null;
            var m = v.Measures[el.MeasureIndex];
            int idx = m.Elems.IndexOf(el);
            if (idx > 0) prev = m.Elems[idx - 1];
            else if (el.MeasureIndex > 0 && v.Measures[el.MeasureIndex - 1].Elems.Count > 0) prev = v.Measures[el.MeasureIndex - 1].Elems.Last();
            return prev != null && !prev.IsRest && prev.Notes.Any(p => p.Tie && p.Midi == h.Midi);
        }

        // Sigla dell'accordo -> <harmony> (fondamentale, tipo, basso)
        static void Harmony(StringBuilder sb, string sym)
        {
            string s = sym.Trim();
            if (s.Length == 0 || "ABCDEFG".IndexOf(s[0]) < 0) return;
            int i = 1, alter = 0;
            if (i < s.Length && (s[i] == '#' || s[i] == 'b')) { alter = s[i] == '#' ? 1 : -1; i++; }
            string rest = s.Substring(i), bass = null;
            int slash = rest.IndexOf('/');
            if (slash >= 0) { bass = rest.Substring(slash + 1); rest = rest.Substring(0, slash); }
            string kind;
            switch (rest)
            {
                case "": case "maj": case "M": kind = "major"; break;
                case "m": case "min": case "-": kind = "minor"; break;
                case "7": kind = "dominant"; break;
                case "maj7": case "M7": case "Δ": case "Δ7": kind = "major-seventh"; break;
                case "m7": case "min7": case "-7": kind = "minor-seventh"; break;
                case "dim": case "°": kind = "diminished"; break;
                case "dim7": case "°7": kind = "diminished-seventh"; break;
                case "m7b5": case "ø": case "ø7": kind = "half-diminished"; break;
                case "aug": case "+": kind = "augmented"; break;
                case "6": kind = "major-sixth"; break;
                case "m6": kind = "minor-sixth"; break;
                case "9": kind = "dominant-ninth"; break;
                case "maj9": kind = "major-ninth"; break;
                case "m9": kind = "minor-ninth"; break;
                case "sus4": case "sus": kind = "suspended-fourth"; break;
                case "sus2": kind = "suspended-second"; break;
                case "7sus4": kind = "suspended-fourth"; break;
                case "mMaj7": case "mM7": kind = "major-minor"; break;
                case "5": kind = "power"; break;
                default: kind = "other"; break;
            }
            sb.Append("      <harmony><root><root-step>").Append(s[0]).Append("</root-step>");
            if (alter != 0) sb.Append("<root-alter>").Append(alter).Append("</root-alter>");
            sb.Append("</root><kind text=\"").Append(X(rest)).Append("\">").Append(kind).Append("</kind>");
            if (!string.IsNullOrEmpty(bass) && "ABCDEFG".IndexOf(bass[0]) >= 0)
            {
                sb.Append("<bass><bass-step>").Append(bass[0]).Append("</bass-step>");
                if (bass.Length > 1 && (bass[1] == '#' || bass[1] == 'b')) sb.Append("<bass-alter>").Append(bass[1] == '#' ? 1 : -1).Append("</bass-alter>");
                sb.Append("</bass>");
            }
            sb.Append("</harmony>\n");
        }
    }
}
