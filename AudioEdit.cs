// Montaggio audio ("Taglia e unisci"): taglia, copia, incolla e unisce registrazioni (MP3, M4A, WAV...), con dissolvenze e volume.
//  - Le registrazioni non cambiano mai: il montaggio è una lista di pezzi (registrazione, inizio, durata, volume), quindi
//    ogni modifica è immediata e Annulla tiene solo le liste.
//  - Nei punti di taglio c'è sempre una dissolvenza incrociata di pochi millisecondi, così non si sentono "clic".
//  - Si salva in un file nuovo, MP3 o WAV, mai sopra una registrazione aperta nel montaggio.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CorbolMusic
{
    // Una registrazione decodificata, stereo a AudioDoc.Rate
    class AudioSource
    {
        public const int Block = 256;
        public readonly string Path;   // null = suono calcolato (dissolvenze)
        public readonly float[] L, R;
        public readonly float[] Min, Max;   // per disegnare: estremi di ogni blocco di campioni

        public AudioSource(string path, float[] l, float[] r)
        {
            Path = path; L = l; R = r;
            int n = (l.Length + Block - 1) / Block;
            Min = new float[n]; Max = new float[n];
            for (int b = 0; b < n; b++)
            {
                float lo = 0, hi = 0;
                int e = Math.Min(l.Length, (b + 1) * Block);
                for (int i = b * Block; i < e; i++)
                {
                    float x = l[i], y = r[i];
                    if (x < lo) lo = x; if (x > hi) hi = x;
                    if (y < lo) lo = y; if (y > hi) hi = y;
                }
                Min[b] = lo; Max[b] = hi;
            }
        }

        // Lenta: da chiamare fuori dal thread della finestra
        public static AudioSource Load(string path, Func<bool> cancelled)
        {
            float[] l, r;
            AudioDecoder.Decode(path, AudioDoc.Rate, out l, out r, cancelled);
            if (l.Length == 0) throw new Exception(CorbolMusic.L.T("il file non contiene audio", "the file contains no audio"));
            return new AudioSource(System.IO.Path.GetFullPath(path), l, r);
        }
    }

    class AudioPiece
    {
        public readonly AudioSource Src;
        public readonly int From, Len;
        public readonly float Gain;
        public AudioPiece(AudioSource src, int from, int len, float gain) { Src = src; From = from; Len = len; Gain = gain; }
        public AudioPiece Part(int at, int len) { return new AudioPiece(Src, From + at, len, Gain); }
    }

    // Il montaggio: non cambia mai, ogni modifica ne crea uno nuovo. Posizioni in campioni.
    class AudioDoc
    {
        public const int Rate = 44100;
        const int Join = 220;   // metà della dissolvenza incrociata nei tagli (5 ms)
        public static readonly AudioDoc Empty = new AudioDoc(new AudioPiece[0]);

        public readonly AudioPiece[] Pieces;
        public readonly long[] Start;      // Start[i] = inizio del pezzo i; l'ultimo valore è la durata
        readonly int[] half;               // ampiezza della dissolvenza all'inizio del pezzo i (e alla fine dell'ultimo)
        readonly bool[] cross;             // incrociata (i due pezzi continuano oltre il taglio), o fino al silenzio

        public long Length { get { return Start[Pieces.Length]; } }

        public AudioDoc(IEnumerable<AudioPiece> pieces)
        {
            var list = new List<AudioPiece>();
            foreach (var p in pieces)
            {
                if (p.Len <= 0) continue;
                var q = list.Count > 0 ? list[list.Count - 1] : null;
                if (q != null && q.Src == p.Src && q.Gain == p.Gain && q.From + q.Len == p.From) list[list.Count - 1] = new AudioPiece(q.Src, q.From, q.Len + p.Len, q.Gain);
                else list.Add(p);
            }
            Pieces = list.ToArray();
            int n = Pieces.Length;
            Start = new long[n + 1];
            for (int i = 0; i < n; i++) Start[i + 1] = Start[i] + Pieces[i].Len;
            half = new int[n + 1];
            cross = new bool[n + 1];
            for (int i = 0; i <= n && n > 0; i++)
            {
                var a = i > 0 ? Pieces[i - 1] : null;
                var b = i < n ? Pieces[i] : null;
                int h = Math.Min(Join, Math.Min(a == null ? int.MaxValue : a.Len / 2, b == null ? int.MaxValue : b.Len / 2));
                bool aWhole = a == null || a.From + a.Len == a.Src.L.Length, bWhole = b == null || b.From == 0;
                if (aWhole && bWhole) h = 0;   // inizio e fine naturali: niente da raccordare
                half[i] = h;
                cross[i] = a != null && b != null && a.From + a.Len + h <= a.Src.L.Length && b.From >= h;
            }
        }

        public int PieceAt(long pos)
        {
            int i = Array.BinarySearch(Start, pos);
            if (i < 0) i = ~i - 1;
            return Math.Max(0, Math.Min(Pieces.Length - 1, i));
        }

        // n campioni da "pos", con le dissolvenze nei tagli; fuori dal montaggio c'è silenzio
        public void Read(long pos, int n, float[] l, float[] r, int at)
        {
            int k = 0;
            if (pos < 0) { k = (int)Math.Min(n, -pos); Array.Clear(l, at, k); Array.Clear(r, at, k); }
            if (Pieces.Length > 0 && k < n && pos + k < Length)
                for (int i = PieceAt(pos + k); i < Pieces.Length && k < n; i++)
                {
                    var p = Pieces[i];
                    int a = (int)(pos + k - Start[i]), cnt = Math.Min(n - k, p.Len - a);
                    float[] sl = p.Src.L, sr = p.Src.R;
                    int h0 = half[i], h1 = p.Len - half[i + 1];
                    for (int j = 0; j < cnt; j++)
                    {
                        int x = a + j;
                        float g = p.Gain, vl, vr;
                        if (x < h0)
                        {
                            float w = (x + 0.5f) / h0;
                            if (cross[i]) { w = 0.5f + 0.5f * w; Mix(p, x, w, Pieces[i - 1], Pieces[i - 1].Len + x, out vl, out vr); }
                            else { vl = sl[p.From + x] * g * w; vr = sr[p.From + x] * g * w; }
                        }
                        else if (x >= h1)
                        {
                            float w = (p.Len - x - 0.5f) / half[i + 1];
                            if (cross[i + 1]) { w = 0.5f + 0.5f * w; Mix(p, x, w, Pieces[i + 1], x - p.Len, out vl, out vr); }
                            else { vl = sl[p.From + x] * g * w; vr = sr[p.From + x] * g * w; }
                        }
                        else { vl = sl[p.From + x] * g; vr = sr[p.From + x] * g; }
                        l[at + k + j] = vl; r[at + k + j] = vr;
                    }
                    k += cnt;
                }
            if (k < n) { Array.Clear(l, at + k, n - k); Array.Clear(r, at + k, n - k); }
        }

        static void Mix(AudioPiece p, int x, float w, AudioPiece q, int y, out float l, out float r)
        {
            float a = w * p.Gain, b = (1 - w) * q.Gain;
            l = p.Src.L[p.From + x] * a + q.Src.L[q.From + y] * b;
            r = p.Src.R[p.From + x] * a + q.Src.R[q.From + y] * b;
        }

        // ---------- modifiche ----------

        public AudioDoc Slice(long a, long b)
        {
            var res = new List<AudioPiece>();
            for (int i = 0; i < Pieces.Length; i++)
            {
                long s = Math.Max(a, Start[i]), e = Math.Min(b, Start[i + 1]);
                if (e > s) res.Add(Pieces[i].Part((int)(s - Start[i]), (int)(e - s)));
            }
            return new AudioDoc(res);
        }

        // Al posto del tratto a-b (anche vuoto) mette "mid"
        public AudioDoc Replace(long a, long b, AudioDoc mid)
        {
            return new AudioDoc(Slice(0, a).Pieces.Concat(mid.Pieces).Concat(Slice(b, Length).Pieces));
        }

        public AudioDoc WithGain(long a, long b, float gain)
        {
            return Replace(a, b, new AudioDoc(Slice(a, b).Pieces.Select(p => new AudioPiece(p.Src, p.From, p.Len, p.Gain * gain))));
        }

        // Dissolvenza in entrata o in uscita sul tratto: si calcola il suono, con un po' di margine per i raccordi ai lati
        public AudioDoc WithFade(long a, long b, bool fadeIn)
        {
            int n = checked((int)(b - a));
            var l = new float[n + 2 * Join];
            var r = new float[n + 2 * Join];
            Read(a - Join, l.Length, l, r, 0);
            for (int i = 0; i < l.Length; i++)
            {
                double t = Math.Max(0, Math.Min(1, (i - Join + 0.5) / n));
                float g = (float)(0.5 - 0.5 * Math.Cos(Math.PI * (fadeIn ? t : 1 - t)));
                l[i] *= g; r[i] *= g;
            }
            return Replace(a, b, new AudioDoc(new[] { new AudioPiece(new AudioSource(null, l, r), Join, n, 1) }));
        }

        public float Peak(long a, long b)
        {
            const int block = 8192;
            var l = new float[block];
            var r = new float[block];
            float m = 0;
            for (long p = a; p < b; p += block)
            {
                int n = (int)Math.Min(block, b - p);
                Read(p, n, l, r, 0);
                for (int i = 0; i < n; i++) m = Math.Max(m, Math.Max(Math.Abs(l[i]), Math.Abs(r[i])));
            }
            return m;
        }

        // Estremi del suono tra a e b, per la forma d'onda
        public void Extremes(long a, long b, out float lo, out float hi)
        {
            lo = hi = 0;
            if (Pieces.Length == 0 || b <= 0 || a >= Length) return;
            a = Math.Max(0, a); b = Math.Min(Length, b);
            for (int i = PieceAt(a); i < Pieces.Length && Start[i] < b; i++)
            {
                var p = Pieces[i];
                int s = p.From + (int)(Math.Max(a, Start[i]) - Start[i]), e = p.From + (int)(Math.Min(b, Start[i + 1]) - Start[i]);
                float x = 0, y = 0;
                if (e - s >= 2 * AudioSource.Block)
                    for (int k = s / AudioSource.Block; k <= (e - 1) / AudioSource.Block; k++) { x = Math.Min(x, p.Src.Min[k]); y = Math.Max(y, p.Src.Max[k]); }
                else
                    for (int k = s; k < e; k++) { x = Math.Min(x, Math.Min(p.Src.L[k], p.Src.R[k])); y = Math.Max(y, Math.Max(p.Src.L[k], p.Src.R[k])); }
                lo = Math.Min(lo, x * p.Gain); hi = Math.Max(hi, y * p.Gain);
            }
        }

        // ---------- file ----------

        // Lineare fino a 0,95, poi compresso: il suono originale non cambia, e un volume alzato troppo non gracchia
        public static float Soft(float x)
        {
            float a = Math.Abs(x);
            if (a <= 0.95f) return x;
            float y = 0.95f + 0.05f * (float)Math.Tanh((a - 0.95f) / 0.05f);
            return x < 0 ? -y : y;
        }

        // MP3 (256 kbps) o WAV a 16 bit, secondo il nome. Scrive accanto e poi scambia: se qualcosa va storto il file di prima resta.
        // Da chiamare su un thread MTA.
        public void Save(string path, Action<double> progress)
        {
            path = Path.GetFullPath(path);
            bool mp3 = path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);
            if (Length == 0) throw new Exception(L.T("il montaggio è vuoto", "there is no audio to save"));
            if (!mp3 && Length * 4 > int.MaxValue - 64) throw new Exception(L.T("troppo lungo per un file WAV: salvalo in MP3", "too long for a WAV file: save it as MP3"));
            string tmp = Path.Combine(Path.GetDirectoryName(path), "~" + Guid.NewGuid().ToString("N").Substring(0, 8) + (mp3 ? ".mp3" : ".wav"));
            try
            {
                using (var mw = mp3 ? new Mp3Writer(tmp, Rate) : null)
                using (var w = mp3 ? null : new BinaryWriter(File.Create(tmp)))
                {
                    if (w != null)
                    {
                        int bytes = (int)(Length * 4);
                        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                        w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
                        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
                    }
                    const int block = 4096;
                    var l = new float[block];
                    var r = new float[block];
                    var buf = new byte[4 * block];
                    int turn = 0;
                    for (long p = 0; p < Length; p += block)
                    {
                        int n = (int)Math.Min(block, Length - p), b = 0;
                        Read(p, n, l, r, 0);
                        for (int i = 0; i < n; i++)
                        {
                            short x = (short)Math.Round(Soft(l[i]) * 32767), y = (short)Math.Round(Soft(r[i]) * 32767);
                            buf[b++] = (byte)x; buf[b++] = (byte)(x >> 8); buf[b++] = (byte)y; buf[b++] = (byte)(y >> 8);
                        }
                        if (mw != null) mw.Write(buf, b); else w.Write(buf, 0, b);
                        if (progress != null && ++turn % 200 == 0) progress((double)p / Length);
                    }
                    if (mw != null) mw.Finish();
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch { try { File.Delete(tmp); } catch { } throw; }
        }

        // /audiojoin out.mp3 file da a [file da a]... [fadein=s] [fadeout=s] : unisce tratti di registrazioni (secondi, "-" = inizio o fine)
        public static int CliJoin(string[] args)
        {
            var doc = Empty;
            double fin = 0, fout = 0;
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i].StartsWith("fadein=")) { fin = double.Parse(args[i].Substring(7), CultureInfo.InvariantCulture); continue; }
                if (args[i].StartsWith("fadeout=")) { fout = double.Parse(args[i].Substring(8), CultureInfo.InvariantCulture); continue; }
                var s = AudioSource.Load(args[i], null);
                var one = new AudioDoc(new[] { new AudioPiece(s, 0, s.L.Length, 1) });
                long a = args[i + 1] == "-" ? 0 : (long)(double.Parse(args[i + 1], CultureInfo.InvariantCulture) * Rate);
                long b = args[i + 2] == "-" ? one.Length : (long)(double.Parse(args[i + 2], CultureInfo.InvariantCulture) * Rate);
                doc = doc.Replace(doc.Length, doc.Length, one.Slice(a, b));
                i += 2;
            }
            if (fin > 0) doc = doc.WithFade(0, Math.Min(doc.Length, (long)(fin * Rate)), true);
            if (fout > 0) doc = doc.WithFade(Math.Max(0, doc.Length - (long)(fout * Rate)), doc.Length, false);
            doc.Save(args[1], null);
            Console.WriteLine("ok " + ((double)doc.Length / Rate).ToString("0.000", CultureInfo.InvariantCulture) + " s, " + doc.Pieces.Length + " pieces");
            return 0;
        }
    }

    // Ascolto del montaggio
    class AudioDocPlayer
    {
        readonly object lk = new object();
        AudioOut output;
        AudioDoc doc;
        double pos;
        long end;
        bool playing;
        float[] bl = new float[4096], br = new float[4096];

        public bool Playing { get { return playing; } }

        public long Position
        {
            get
            {
                lock (lk) return (long)Math.Max(0, Math.Min(end, pos - (output == null ? 0 : output.LatencyMs * AudioDoc.Rate / 1000)));
            }
        }

        // null, o perché non si può suonare
        public string Play(AudioDoc d, long from, long to)
        {
            if (output == null)
            {
                string err;
                output = AudioOut.Start(Render, out err);
                if (output == null) return err;
            }
            lock (lk) { doc = d; pos = from; end = to; playing = true; }
            return null;
        }

        public void Stop() { lock (lk) playing = false; }

        public void Close()
        {
            Stop();
            if (output != null) { output.Stop(); output = null; }
        }

        void Render(float[] l, float[] r, int n)
        {
            lock (lk)
            {
                var o = output;
                if (!playing || o == null) { Array.Clear(l, 0, n); Array.Clear(r, 0, n); return; }
                double step = (double)AudioDoc.Rate / o.Rate;
                long first = (long)Math.Floor(pos) - 1;
                int need = (int)Math.Ceiling(n * step) + 5;
                if (bl.Length < need) { bl = new float[need]; br = new float[need]; }
                doc.Read(first, need, bl, br, 0);
                for (int i = 0; i < n; i++)
                {
                    double p = pos + i * step;
                    if (p >= end) { l[i] = r[i] = 0; continue; }
                    int k = (int)(Math.Floor(p) - first);
                    float t = (float)(p - Math.Floor(p));
                    l[i] = AudioDoc.Soft(Cubic(bl, k, t));
                    r[i] = AudioDoc.Soft(Cubic(br, k, t));
                }
                pos += n * step;
                if (pos >= end) playing = false;
            }
        }

        static float Cubic(float[] x, int k, float t)
        {
            float x0 = x[k - 1], x1 = x[k], x2 = x[k + 1], x3 = x[k + 2];
            return x1 + 0.5f * t * (x2 - x0 + t * (2 * x0 - 5 * x1 + 4 * x2 - x3 + t * (3 * (x1 - x2) + x3 - x0)));
        }
    }

    // Forma d'onda con selezione, cursore e zoom
    class AudioEditView : Control
    {
        public AudioDoc Doc = AudioDoc.Empty;
        public long SelA, SelB;           // SelA == SelB: solo il cursore
        public long PlayPos = -1;
        public string Message;
        public event Action SelectionChanged, ViewChanged;
        public double View0 { get; private set; }      // primo campione visibile
        public double PerPixel { get; private set; }   // campioni per pixel
        long anchor;
        bool dragging;
        readonly float scale;

        static readonly Color Wave = Color.FromArgb(124, 58, 237), SelBack = Color.FromArgb(219, 234, 254), SelEdge = Color.FromArgb(37, 99, 235), Cut = Color.FromArgb(217, 119, 6), PlayHead = Color.FromArgb(220, 38, 38);

        public AudioEditView(float scale)
        {
            this.scale = scale;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.White;
            Cursor = Cursors.IBeam;
            PerPixel = 1;
        }

        int Ruler { get { return (int)(22 * scale); } }
        public bool HasSelection { get { return SelB > SelA; } }
        public double VisibleSamples { get { return Math.Max(1, Width) * PerPixel; } }
        double FullPerPixel { get { return Math.Max(1.0, (double)Doc.Length / Math.Max(1, Width - 2)); } }
        int X(long pos) { return (int)Math.Max(-10, Math.Min(Width + 10, Math.Round((pos - View0) / PerPixel))); }
        long At(int x) { return (long)Math.Max(0, Math.Min(Doc.Length, Math.Round(View0 + x * PerPixel))); }

        public void SetDoc(AudioDoc d, bool fit)
        {
            bool all = fit || Doc.Length == 0 || PerPixel >= FullPerPixel * 0.999;
            Doc = d;
            SelA = Math.Min(SelA, d.Length); SelB = Math.Min(SelB, d.Length);
            SetView(View0, all ? FullPerPixel : PerPixel);
            Changed();
        }

        public void Select(long a, long b)
        {
            SelA = Math.Max(0, Math.Min(a, b)); SelB = Math.Min(Doc.Length, Math.Max(a, b));
            SelA = Math.Min(SelA, SelB);
            Changed();
        }

        // Sposta il cursore; extend: sposta invece un bordo della selezione, l'altro resta fermo
        public void Step(long delta, bool extend)
        {
            long p;
            if (extend)
            {
                if (anchor != SelA && anchor != SelB) anchor = delta < 0 ? SelB : SelA;
                p = (anchor == SelA ? SelB : SelA) + delta;
            }
            else p = (delta < 0 ? SelA : SelB) + delta;
            p = Math.Max(0, Math.Min(Doc.Length, p));
            if (!extend) anchor = p;
            Select(anchor, p);
            Show(p);
        }

        void Changed() { Invalidate(); var h = SelectionChanged; if (h != null) h(); }

        public void SetView(double first, double perPixel)
        {
            PerPixel = Math.Max(1, Math.Min(FullPerPixel, perPixel));
            View0 = Math.Max(0, Math.Min(Doc.Length - VisibleSamples, first));
            Invalidate();
            var h = ViewChanged;
            if (h != null) h();
        }

        // factor < 1 ingrandisce; il punto sotto x resta fermo
        public void Zoom(double factor, int x)
        {
            double p = View0 + x * PerPixel, z = Math.Max(1, Math.Min(FullPerPixel, PerPixel * factor));
            SetView(p - x * z, z);
        }

        public void ZoomCenter(double factor)
        {
            int x = X(SelA + (SelB - SelA) / 2);
            Zoom(factor, x >= 0 && x <= Width ? x : Width / 2);
        }

        public void ZoomSelection()
        {
            if (HasSelection) { double z = (SelB - SelA) * 1.1 / Math.Max(1, Width); SetView(SelA - (SelB - SelA) * 0.05, z); }
            else SetView(0, FullPerPixel);
        }

        public void Show(long pos)
        {
            if (pos < View0 || pos > View0 + VisibleSamples) SetView(pos - VisibleSamples * 0.1, PerPixel);
        }

        public void SetPlayPos(long pos)
        {
            if (pos == PlayPos) return;
            foreach (long p in new[] { PlayPos, pos }) if (p >= 0) Invalidate(new Rectangle(X(p) - 3, 0, 7, Height));
            PlayPos = pos;
            if (pos >= 0 && !dragging) Show(pos);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            SetView(View0, PerPixel);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            if (Doc.Length == 0 || Message != null)
            {
                TextRenderer.DrawText(g, Message ?? L.T("Trascina qui uno o più file audio (MP3, M4A, WAV...), oppure premi «Aggiungi file».", "Drop one or more audio files here (MP3, M4A, WAV...), or press “Add file”."),
                    Font, ClientRectangle, Color.DimGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            int top = Ruler, h = Height - top, mid = top + h / 2;
            int end = X(Doc.Length);
            if (HasSelection) using (var b = new SolidBrush(SelBack)) g.FillRectangle(b, X(SelA), top, Math.Max(1, X(SelB) - X(SelA)), h);
            using (var line = new Pen(Color.FromArgb(225, 225, 232))) g.DrawLine(line, 0, mid, end, mid);
            using (var pen = new Pen(Wave))
                for (int x = Math.Max(0, clip.Left); x < Math.Min(end, clip.Right); x++)
                {
                    float lo, hi;
                    Doc.Extremes((long)(View0 + x * PerPixel), (long)Math.Ceiling(View0 + (x + 1) * PerPixel), out lo, out hi);
                    int y0 = mid - (int)(Math.Min(1, hi) * (h / 2 - 2)), y1 = mid - (int)(Math.Max(-1, lo) * (h / 2 - 2));
                    g.DrawLine(pen, x, y0, x, Math.Max(y0 + 1, y1));
                }
            // punti di taglio
            using (var pen = new Pen(Cut) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
                for (int i = 1; i < Doc.Pieces.Length; i++)
                    if (Doc.Start[i] >= View0 && Doc.Start[i] <= View0 + VisibleSamples) { int x = X(Doc.Start[i]); g.DrawLine(pen, x, top, x, Height); }
            DrawRuler(g, end);
            using (var pen = new Pen(SelEdge, Math.Max(1, scale)))
            {
                g.DrawLine(pen, X(SelA), 0, X(SelA), Height);
                if (HasSelection) g.DrawLine(pen, X(SelB), 0, X(SelB), Height);
            }
            if (PlayPos >= 0) using (var pen = new Pen(PlayHead, 2)) g.DrawLine(pen, X(PlayPos), 0, X(PlayPos), Height);
        }

        static readonly double[] Steps = { 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800 };

        void DrawRuler(Graphics g, int end)
        {
            using (var b = new SolidBrush(Color.FromArgb(248, 248, 251))) g.FillRectangle(b, 0, 0, Width, Ruler);
            double perSec = AudioDoc.Rate / PerPixel;
            double step = Steps.FirstOrDefault(s => s * perSec >= 80 * scale);
            if (step == 0) step = 3600;
            using (var pen = new Pen(Color.Silver))
                for (long i = (long)(View0 / AudioDoc.Rate / step); ; i++)
                {
                    double t = i * step;
                    int x = (int)Math.Round((t * AudioDoc.Rate - View0) / PerPixel);
                    if (x > Math.Min(end, Width)) break;
                    g.DrawLine(pen, x, Ruler / 2, x, Ruler);
                    TextRenderer.DrawText(g, Time(t, step < 1 ? (step < 0.1 ? 2 : 1) : 0), Font, new Point(x + 2, 1), Color.DimGray);
                }
        }

        public static string Time(double s, int decimals)
        {
            double k = Math.Pow(10, decimals);
            s = Math.Round(s * k) / k;
            int m = (int)(s / 60);
            return m + ":" + (s - m * 60).ToString(decimals == 0 ? "00" : "00." + new string('0', decimals), CultureInfo.InvariantCulture);
        }

        protected override bool IsInputKey(Keys k)
        {
            switch (k & Keys.KeyCode) { case Keys.Left: case Keys.Right: case Keys.Home: case Keys.End: return true; }
            return base.IsInputKey(k);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (Doc.Length == 0 || Message != null) return;
            long p = At(e.X);
            if (e.Button == MouseButtons.Right) { if (!HasSelection || p < SelA || p > SelB) Select(p, p); return; }
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks > 1)   // doppio clic: tutto il pezzo tra due tagli
            {
                int i = Doc.PieceAt(p);
                Select(Doc.Start[i], Doc.Start[i + 1]);
                return;
            }
            if ((ModifierKeys & Keys.Shift) != 0) anchor = Math.Abs(p - SelA) < Math.Abs(p - SelB) ? SelB : SelA;
            else anchor = p;
            dragging = true;
            Select(anchor, p);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            if (e.X < 0) SetView(View0 + e.X * PerPixel, PerPixel);
            else if (e.X > Width) SetView(View0 + (e.X - Width) * PerPixel, PerPixel);
            Select(anchor, At(e.X));
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Doc.Length == 0) return;
            if ((ModifierKeys & Keys.Shift) != 0) SetView(View0 - e.Delta / 120.0 * VisibleSamples * 0.15, PerPixel);
            else Zoom(Math.Pow(1.25, -e.Delta / 120.0), e.X);
        }
    }

    class AudioEditForm : Form
    {
        class State { public AudioDoc Doc; public long A, B; }

        public event Action Playing;              // l'ascolto comincia: il resto dell'app tace
        public event Action<string> UseAsTrack;   // usa il file salvato come base del brano

        readonly float scale;
        readonly ToolStrip tool = new ToolStrip();
        readonly StatusStrip status = new StatusStrip();
        readonly ToolStripStatusLabel sInfo = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft }, sSel = new ToolStripStatusLabel();
        readonly HScrollBar bar = new HScrollBar { Dock = DockStyle.Bottom };
        readonly AudioEditView view;
        readonly AudioDocPlayer player = new AudioDocPlayer();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 30 };
        readonly ToolStripButton bPlay, bCut, bCopy, bPaste, bDelete, bKeep, bUndo, bRedo, bIn, bOut, bFit, bBack, bNext;
        readonly ToolStripDropDownButton bAdd, bSound, bSave, bStep;
        readonly ToolStripMenuItem miTrack;
        readonly List<State> states = new List<State> { new State { Doc = AudioDoc.Empty } };
        readonly HashSet<string> sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // registrazioni aperte: non si sovrascrivono
        int at;                     // versione attuale
        AudioDoc saved = AudioDoc.Empty, clip;
        string savedPath, suggested;
        bool loading, saving, setting;

        int S(int v) { return (int)Math.Round(v * scale); }
        AudioDoc Doc { get { return states[at].Doc; } }
        bool Modified { get { return Doc != saved && Doc.Length > 0; } }

        public AudioEditForm(float scale)
        {
            this.scale = scale;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(S(1120), S(360));
            MinimumSize = new Size(S(560), S(260));
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = true;
            KeyPreview = true;
            AllowDrop = true;

            view = new AudioEditView(scale) { Dock = DockStyle.Fill };
            tool.GripStyle = ToolStripGripStyle.Hidden;
            tool.RenderMode = ToolStripRenderMode.System;
            tool.ImageScalingSize = new Size(S(18), S(18));
            tool.Padding = new Padding(S(6), S(3), S(6), S(3));
            tool.BackColor = Color.FromArgb(250, 250, 250);

            bAdd = Drop('\uE710', L.T("Aggiungi file", "Add file"));
            bAdd.DropDownItems.Add(Item(L.T("In fondo...", "At the end..."), "Ctrl+O", () => AddDialog(false)));
            bAdd.DropDownItems.Add(Item(L.T("Nel punto del cursore...", "At the cursor..."), null, () => AddDialog(true)));
            tool.Items.Add(new ToolStripSeparator());
            bPlay = Btn(Glyphs.Play, L.T("Ascolta", "Listen"), L.T("Ascolta la selezione, o dal cursore in poi (Spazio)", "Play the selection, or from the cursor on (Space)"), TogglePlay);
            string more = L.T("\nCon Ctrl: 10 passi · con Maiusc: allarga o stringe la selezione", "\nWith Ctrl: 10 steps · with Shift: extends or shrinks the selection");
            bBack = Btn('\uE76B', null, L.T("Indietro di un passo (←)", "Back one step (←)") + more, () => StepBy(-1, ModifierKeys));
            bStep = new ToolStripDropDownButton { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = L.T("Di quanto si sposta il cursore a ogni passo", "How far the cursor moves at each step") };
            tool.Items.Add(bStep);
            bNext = Btn('\uE76C', null, L.T("Avanti di un passo (→)", "Forward one step (→)") + more, () => StepBy(1, ModifierKeys));
            for (int i = 0; i < StepSizes.Length; i++)
            {
                int n = i;
                bStep.DropDownItems.Add(Item(StepName(n), null, () => SetStep(n)));
            }
            SetStep(Settings.Get("audioStep", DefaultStep));
            tool.Items.Add(new ToolStripSeparator());
            bCut = Btn('\uE8C6', L.T("Taglia", "Cut"), "Ctrl+X", () => CopySelection(true));
            bCopy = Btn('\uE8C8', L.T("Copia", "Copy"), "Ctrl+C", () => CopySelection(false));
            bPaste = Btn('\uE77F', L.T("Incolla", "Paste"), L.T("Nel punto del cursore, o al posto della selezione (Ctrl+V)", "At the cursor, or in place of the selection (Ctrl+V)"), PasteClip);
            bDelete = Btn('\uE74D', L.T("Elimina", "Delete"), L.T("Toglie la selezione e unisce quello che resta (Canc)", "Removes the selection and joins what is left (Del)"), DeleteSelection);
            bKeep = Btn('\uE7A8', L.T("Tieni solo questo", "Keep only this"), L.T("Toglie tutto tranne la selezione (Ctrl+T)", "Removes everything but the selection (Ctrl+T)"), KeepSelection);
            tool.Items.Add(new ToolStripSeparator());
            bSound = Drop('\uE767', L.T("Dissolvenze e volume", "Fades and volume"));
            bSound.DropDownItems.Add(Item(L.T("Dissolvenza in entrata", "Fade in"), null, () => Fade(true)));
            bSound.DropDownItems.Add(Item(L.T("Dissolvenza in uscita", "Fade out"), null, () => Fade(false)));
            bSound.DropDownItems.Add(new ToolStripSeparator());
            bSound.DropDownItems.Add(Item(L.T("Più forte (+3 dB)", "Louder (+3 dB)"), null, () => Gain(1.4125f)));
            bSound.DropDownItems.Add(Item(L.T("Più piano (−3 dB)", "Softer (−3 dB)"), null, () => Gain(1 / 1.4125f)));
            bSound.DropDownItems.Add(Item(L.T("Volume al massimo senza distorcere", "As loud as possible without distortion"), null, Normalize));
            tool.Items.Add(new ToolStripSeparator());
            bUndo = Btn(Glyphs.Undo, null, L.T("Annulla (Ctrl+Z)", "Undo (Ctrl+Z)"), () => Go(at - 1));
            bRedo = Btn(Glyphs.Redo, null, L.T("Ripeti (Ctrl+Y)", "Redo (Ctrl+Y)"), () => Go(at + 1));
            bOut = Btn(Glyphs.ZoomOut, null, L.T("Rimpicciolisci (rotella del mouse)", "Zoom out (mouse wheel)"), () => view.ZoomCenter(1.6));
            bIn = Btn(Glyphs.ZoomIn, null, L.T("Ingrandisci (rotella del mouse)", "Zoom in (mouse wheel)"), () => view.ZoomCenter(1 / 1.6));
            bFit = Btn('\uE9A6', null, L.T("Ingrandisci la selezione, o mostra tutto", "Zoom to the selection, or show everything"), () => view.ZoomSelection());
            tool.Items.Add(new ToolStripSeparator());
            bSave = Drop(Glyphs.Save, L.T("Salva", "Save"));
            bSave.DropDownItems.Add(Item(L.T("Salva", "Save"), "Ctrl+S", () => Save(false, null)));
            bSave.DropDownItems.Add(Item(L.T("Salva con nome... (MP3 o WAV)", "Save as... (MP3 or WAV)"), L.T("Ctrl+Maiusc+S", "Ctrl+Shift+S"), () => Save(true, null)));
            bSave.DropDownItems.Add(new ToolStripSeparator());
            miTrack = Item(L.T("Salva e usa come base del brano", "Save and use as the tune's backing track"), null, () => Save(false, () => { if (UseAsTrack != null) UseAsTrack(savedPath); }));
            bSave.DropDownItems.Add(miTrack);

            var cm = new ContextMenuStrip();
            cm.Opening += (s, e) =>
            {
                cm.Items.Clear();
                e.Cancel = loading || saving || Doc.Length == 0;
                if (e.Cancel) return;
                bool sel = view.HasSelection;
                cm.Items.Add(Item(bPlay.Text, L.T("Spazio", "Space"), TogglePlay));
                cm.Items.Add(new ToolStripSeparator());
                cm.Items.Add(Item(bCut.Text, "Ctrl+X", () => CopySelection(true), sel));
                cm.Items.Add(Item(bCopy.Text, "Ctrl+C", () => CopySelection(false), sel));
                cm.Items.Add(Item(bPaste.Text, "Ctrl+V", PasteClip, clip != null));
                cm.Items.Add(Item(bDelete.Text, L.T("Canc", "Del"), DeleteSelection, sel));
                cm.Items.Add(Item(bKeep.Text, "Ctrl+T", KeepSelection, sel));
                cm.Items.Add(new ToolStripSeparator());
                cm.Items.Add(Item(L.T("Dissolvenza in entrata", "Fade in"), null, () => Fade(true)));
                cm.Items.Add(Item(L.T("Dissolvenza in uscita", "Fade out"), null, () => Fade(false)));
                cm.Items.Add(new ToolStripSeparator());
                cm.Items.Add(Item(L.T("Seleziona tutto", "Select all"), "Ctrl+A", () => view.Select(0, Doc.Length)));
            };
            view.ContextMenuStrip = cm;

            status.Items.AddRange(new ToolStripItem[] { sInfo, sSel });
            Controls.Add(view);
            Controls.Add(bar);
            Controls.Add(tool);
            Controls.Add(status);

            view.SelectionChanged += UpdateUi;
            view.ViewChanged += SyncBar;
            bar.ValueChanged += delegate { if (!setting) view.SetView(bar.Value * (double)Unit, view.PerPixel); };
            timer.Tick += delegate
            {
                if (player.Playing) { view.SetPlayPos(player.Position); return; }
                timer.Stop();
                view.SetPlayPos(-1);
                UpdateUi();
            };
            DragEnter += (s, e) => { if (!loading && !saving && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) AddFiles(f, false); };
            FormClosing += OnClosingAsk;
            FormClosed += delegate { timer.Stop(); player.Close(); };
            sInfo.Text = L.T("Trascina per selezionare · rotella per ingrandire · doppio clic per tutto il pezzo tra due tagli", "Drag to select · wheel to zoom · double-click for the whole piece between two cuts");
            UpdateUi();
        }

        ToolStripButton Btn(char glyph, string text, string tip, Action click)
        {
            var b = new ToolStripButton(text ?? "", Glyphs.Make(glyph, S(18), Color.FromArgb(40, 40, 40))) { ToolTipText = tip, DisplayStyle = text == null ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.ImageAndText };
            b.Click += delegate { click(); };
            tool.Items.Add(b);
            return b;
        }

        ToolStripDropDownButton Drop(char glyph, string text)
        {
            var b = new ToolStripDropDownButton(text, Glyphs.Make(glyph, S(18), Color.FromArgb(40, 40, 40)));
            tool.Items.Add(b);
            return b;
        }

        static ToolStripMenuItem Item(string text, string keys, Action click, bool enabled = true)
        {
            var m = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys, Enabled = enabled };
            m.Click += delegate { click(); };
            return m;
        }

        // ---------- passi ----------

        // Nell'audio non ci sono fotogrammi: valgono 1/25 di secondo, o 1/30, come nei video
        static readonly int[] StepSizes = { 44, 441, AudioDoc.Rate / 25, AudioDoc.Rate / 25 * 5, AudioDoc.Rate / 25 * 10, AudioDoc.Rate / 30, AudioDoc.Rate, AudioDoc.Rate * 5 };
        const int DefaultStep = 2;
        int step = DefaultStep;

        static string StepName(int i)
        {
            switch (i)
            {
                case 0: return L.T("1 millesimo di secondo", "1 millisecond");
                case 1: return L.T("1 centesimo di secondo", "1 hundredth of a second");
                case 2: return L.T("1 fotogramma (1/25 s)", "1 frame (1/25 s)");
                case 3: return L.T("5 fotogrammi (1/5 s)", "5 frames (1/5 s)");
                case 4: return L.T("10 fotogrammi (2/5 s)", "10 frames (2/5 s)");
                case 5: return L.T("1 fotogramma (1/30 s)", "1 frame (1/30 s)");
                case 6: return L.T("1 secondo", "1 second");
                default: return L.T("5 secondi", "5 seconds");
            }
        }

        // Campioni in un fotogramma, o 0 se il passo scelto non è in fotogrammi
        int FrameSize { get { return step == 5 ? AudioDoc.Rate / 30 : step >= 2 && step <= 4 ? AudioDoc.Rate / 25 : 0; } }

        void SetStep(int i)
        {
            step = i < 0 || i >= StepSizes.Length ? DefaultStep : i;
            for (int n = 0; n < bStep.DropDownItems.Count; n++) ((ToolStripMenuItem)bStep.DropDownItems[n]).Checked = n == step;
            bStep.Text = StepName(step);
            if (Settings.Get("audioStep", DefaultStep) != step) Settings.Set("audioStep", step);
            if (bSave != null) UpdateUi();
        }

        // Durante l'ascolto si ferma e si parte dal punto che si sta sentendo
        void StepBy(int dir, Keys mods)
        {
            if (loading || saving || Doc.Length == 0) return;
            bool extend = (mods & Keys.Shift) != 0;
            if (player.Playing)
            {
                long p = player.Position;
                StopPlay();
                if (!extend) view.Select(p, p);
            }
            view.Step((long)dir * StepSizes[step] * ((mods & Keys.Control) != 0 ? 10 : 1), extend);
        }

        // ---------- stato ----------

        const int Unit = 64;   // campioni per unità della barra di scorrimento

        void SyncBar()
        {
            setting = true;
            int max = (int)(view.Doc.Length / Unit), page = (int)Math.Max(1, Math.Min(max, view.VisibleSamples / Unit));
            bar.Enabled = view.VisibleSamples < view.Doc.Length;
            bar.Maximum = Math.Max(1, max);
            bar.LargeChange = Math.Max(1, page);
            bar.SmallChange = Math.Max(1, page / 10);
            bar.Value = Math.Max(0, Math.Min(Math.Max(0, bar.Maximum - bar.LargeChange + 1), (int)(view.View0 / Unit)));
            setting = false;
        }

        void UpdateUi()
        {
            bool idle = !loading && !saving, any = idle && Doc.Length > 0, sel = any && view.HasSelection, playing = player.Playing;
            bAdd.Enabled = idle;
            bPlay.Enabled = any;
            bPlay.Text = playing ? L.T("Ferma", "Stop") : L.T("Ascolta", "Listen");
            bPlay.Image = playing ? stopImage ?? (stopImage = Glyphs.Make(Glyphs.Stop, S(18), Color.FromArgb(40, 40, 40))) : playImage ?? (playImage = bPlay.Image);
            bCut.Enabled = bCopy.Enabled = bDelete.Enabled = bKeep.Enabled = sel;
            bPaste.Enabled = idle && clip != null;
            bSound.Enabled = bSave.Enabled = bIn.Enabled = bOut.Enabled = bFit.Enabled = bBack.Enabled = bNext.Enabled = bStep.Enabled = any;
            bUndo.Enabled = idle && at > 0;
            bRedo.Enabled = idle && at < states.Count - 1;
            string total = T(Doc.Length);
            sSel.Text = Doc.Length == 0 ? "" : view.HasSelection ? L.F("Selezione {0} - {1} ({2}) · totale {3}", "Selection {0} - {1} ({2}) · total {3}", T(view.SelA), T(view.SelB), T(view.SelB - view.SelA), total)
                : L.F("Cursore {0}{2} · totale {1}", "Cursor {0}{2} · total {1}", T(view.SelA), total, FrameSize == 0 ? "" : L.F(" (fotogramma {0})", " (frame {0})", view.SelA / FrameSize));
            Text = (Modified ? "* " : "") + (savedPath != null ? Path.GetFileName(savedPath) + " - " : "") + L.T("Taglia e unisci audio", "Cut and join audio");
        }
        Image playImage, stopImage;

        static string T(long samples) { return AudioEditView.Time((double)samples / AudioDoc.Rate, 3); }

        // Una modifica: versione nuova, con la selezione com'era e come diventa
        void Change(AudioDoc d, long a, long b, string info)
        {
            StopPlay();
            states[at].A = view.SelA; states[at].B = view.SelB;
            states.RemoveRange(at + 1, states.Count - at - 1);
            bool first = Doc.Length == 0;
            states.Add(new State { Doc = d, A = a, B = b });
            at++;
            view.SelA = a; view.SelB = b;
            view.SetDoc(d, first);
            view.Show(a);
            sInfo.Text = info;
            UpdateUi();
        }

        void Go(int to)
        {
            if (loading || saving || to < 0 || to >= states.Count) return;
            StopPlay();
            states[at].A = view.SelA; states[at].B = view.SelB;
            at = to;
            view.SelA = states[at].A; view.SelB = states[at].B;
            view.SetDoc(Doc, false);
            sInfo.Text = "";
            UpdateUi();
        }

        // ---------- comandi ----------

        bool NeedSelection()
        {
            if (loading || saving) return false;
            if (view.HasSelection) return true;
            sInfo.Text = L.T("Prima seleziona un tratto: trascina sulla forma d'onda.", "Select a section first: drag on the waveform.");
            return false;
        }

        void CopySelection(bool cut)
        {
            if (!NeedSelection()) return;
            long a = view.SelA, b = view.SelB;
            clip = Doc.Slice(a, b);
            if (cut) Change(Doc.Replace(a, b, AudioDoc.Empty), a, a, L.F("Tagliato: {0}", "Cut: {0}", T(b - a)));
            else { sInfo.Text = L.F("Copiato: {0}", "Copied: {0}", T(b - a)); UpdateUi(); }
        }

        void PasteClip()
        {
            if (loading || saving || clip == null) return;
            long a = view.SelA;
            Change(Doc.Replace(a, view.SelB, clip), a, a + clip.Length, L.F("Incollato: {0}", "Pasted: {0}", T(clip.Length)));
        }

        void DeleteSelection()
        {
            if (!NeedSelection()) return;
            long a = view.SelA, b = view.SelB;
            Change(Doc.Replace(a, b, AudioDoc.Empty), a, a, L.F("Eliminato: {0}", "Deleted: {0}", T(b - a)));
        }

        void KeepSelection()
        {
            if (!NeedSelection()) return;
            var d = Doc.Slice(view.SelA, view.SelB);
            Change(d, 0, 0, L.F("Tenuto solo il tratto scelto: {0}", "Kept only the selection: {0}", T(d.Length)));
            view.SetView(0, double.MaxValue);
        }

        // Senza selezione: i primi o gli ultimi 3 secondi
        void Fade(bool fadeIn)
        {
            if (loading || saving || Doc.Length == 0) return;
            long a = view.SelA, b = view.SelB, n = Math.Min(Doc.Length, 3 * AudioDoc.Rate);
            if (!view.HasSelection) { a = fadeIn ? 0 : Doc.Length - n; b = a + n; }
            if (b - a > 120L * AudioDoc.Rate) { sInfo.Text = L.T("Per una dissolvenza scegli un tratto di 2 minuti al massimo.", "Choose a section of at most 2 minutes for a fade."); return; }
            Change(Doc.WithFade(a, b, fadeIn), a, b, (fadeIn ? L.T("Dissolvenza in entrata: ", "Fade in: ") : L.T("Dissolvenza in uscita: ", "Fade out: ")) + T(a) + " - " + T(b));
        }

        // Volume della selezione, o di tutto
        void Gain(float g)
        {
            if (loading || saving || Doc.Length == 0) return;
            bool sel = view.HasSelection;
            Change(Doc.WithGain(sel ? view.SelA : 0, sel ? view.SelB : Doc.Length, g), view.SelA, view.SelB, L.T("Volume: ", "Volume: ") + (g > 1 ? "+" : "") + (20 * Math.Log10(g)).ToString("0.0") + " dB");
        }

        void Normalize()
        {
            if (loading || saving || Doc.Length == 0) return;
            bool sel = view.HasSelection;
            float p = Doc.Peak(sel ? view.SelA : 0, sel ? view.SelB : Doc.Length);
            if (p < 1e-4f) { sInfo.Text = L.T("Qui c'è solo silenzio.", "There is only silence here."); return; }
            Gain(0.89f / p);   // -1 dB
        }

        void TogglePlay()
        {
            if (player.Playing) { StopPlay(); return; }
            if (loading || saving || Doc.Length == 0) return;
            long a = view.SelA, b = view.HasSelection ? view.SelB : Doc.Length;
            if (a >= b) a = 0;   // cursore in fondo
            var h = Playing;
            if (h != null) h();
            string err = player.Play(Doc, a, b);
            if (err != null) { sInfo.Text = err; return; }
            timer.Start();
            UpdateUi();
        }

        void StopPlay()
        {
            player.Stop();
            timer.Stop();
            view.SetPlayPos(-1);
            UpdateUi();
        }

        // ---------- file ----------

        void AddDialog(bool atCursor)
        {
            if (loading || saving) return;
            using (var d = new OpenFileDialog { Multiselect = true, Filter = L.T("Audio", "Audio") + "|" + string.Join(";", AudioDecoder.Extensions.Select(x => "*" + x)) + "|" + L.T("Tutti i file", "All files") + "|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames, atCursor);
        }

        // Uno dopo l'altro, nell'ordine dei nomi
        public void AddFiles(string[] files, bool atCursor)
        {
            if (loading || saving || files.Length == 0) return;
            StopPlay();
            files = files.OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToArray();
            loading = true;
            view.Message = L.T("Carico l'audio...", "Loading the audio...");
            view.Invalidate();
            UpdateUi();
            ThreadPool.QueueUserWorkItem(delegate
            {
                var list = new List<AudioSource>();
                var errors = new List<string>();
                foreach (var f in files)
                {
                    try { list.Add(AudioSource.Load(f, () => IsDisposed)); }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex) { errors.Add(Path.GetFileName(f) + ": " + ex.Message); }
                }
                try { BeginInvoke((Action)delegate { Added(list, errors, atCursor); }); }
                catch (InvalidOperationException) { }   // finestra chiusa nel frattempo
            });
        }

        void Added(List<AudioSource> list, List<string> errors, bool atCursor)
        {
            loading = false;
            view.Message = null;
            if (list.Count > 0)
            {
                foreach (var s in list) sources.Add(s.Path);
                if (suggested == null) suggested = list[0].Path;
                var add = new AudioDoc(list.Select(s => new AudioPiece(s, 0, s.L.Length, 1)));
                bool first = Doc.Length == 0;
                long a = atCursor ? view.SelA : Doc.Length;
                Change(Doc.Replace(a, a, add), first ? 0 : a, first ? 0 : a + add.Length, L.F("Aggiunto: {0}", "Added: {0}", string.Join(", ", list.Select(s => Path.GetFileName(s.Path)))));
                if (!first) view.SetView(0, double.MaxValue);
                else if (list.Count == 1) { saved = Doc; UpdateUi(); }   // un file appena aperto non è ancora un montaggio
            }
            view.Invalidate();
            UpdateUi();
            if (errors.Count > 0) MessageBox.Show(this, string.Join("\n", errors), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // then: cosa fare quando il file è scritto
        void Save(bool ask, Action then)
        {
            if (loading || saving || Doc.Length == 0) return;
            string file = savedPath;
            if (file != null && !ask && !Modified) { if (then != null) then(); else sInfo.Text = L.T("Già salvato.", "Already saved."); return; }
            if (file == null || ask || sources.Contains(file))
            {
                using (var d = new SaveFileDialog { Filter = L.T("Audio MP3", "MP3 audio") + " (*.mp3)|*.mp3|" + L.T("Audio WAV", "WAV audio") + " (*.wav)|*.wav", AddExtension = true, DefaultExt = "mp3" })
                {
                    string from = savedPath ?? suggested;
                    if (from != null)
                    {
                        d.InitialDirectory = Path.GetDirectoryName(from);
                        d.FileName = Path.GetFileNameWithoutExtension(from) + (savedPath == null ? L.T(" - montaggio", " - edited") : "");
                        if (savedPath != null && savedPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) { d.FilterIndex = 2; d.DefaultExt = "wav"; }
                    }
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    file = Path.GetFullPath(d.FileName);
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".mp3" && ext != ".wav") file += d.FilterIndex == 2 ? ".wav" : ".mp3";
                }
                if (sources.Contains(file))
                {
                    MessageBox.Show(this, L.T("Questo file è una delle registrazioni del montaggio: scegli un altro nome, così l'originale resta intatto.", "This file is one of the recordings being edited: choose another name, so the original stays intact."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }
            SaveTo(file, then);
        }

        public void SaveTo(string file, Action then)
        {
            StopPlay();
            var doc = Doc;
            saving = true;
            sInfo.Text = L.T("Salvo...", "Saving...");
            UpdateUi();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null;
                try
                {
                    doc.Save(file, p =>
                    {
                        try { BeginInvoke((Action)delegate { if (saving) sInfo.Text = L.F("Salvo... {0}%", "Saving... {0}%", (int)(p * 100)); }); } catch (InvalidOperationException) { }
                    });
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        saving = false;
                        if (err == null) { saved = doc; savedPath = file; }
                        sInfo.Text = err == null ? L.F("Salvato: {0}", "Saved: {0}", file) : "";
                        UpdateUi();
                        if (err != null) MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        else if (then != null) then();
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        void OnClosingAsk(object sender, FormClosingEventArgs e)
        {
            if (saving) { e.Cancel = true; return; }   // il file si sta scrivendo
            if (!Modified) return;
            Activate();
            var r = MessageBox.Show(this, L.T("Salvare il montaggio audio?", "Save the edited audio?"), L.T("Taglia e unisci audio", "Cut and join audio"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.No) { saved = Doc; return; }
            e.Cancel = true;
            if (r == DialogResult.Yes) Save(false, Close);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            switch (k)
            {
                case Keys.Space: TogglePlay(); return true;
                case Keys.Escape: if (player.Playing) StopPlay(); else view.Select(view.SelA, view.SelA); return true;
                case Keys.Control | Keys.X: CopySelection(true); return true;
                case Keys.Control | Keys.C: CopySelection(false); return true;
                case Keys.Control | Keys.V: PasteClip(); return true;
                case Keys.Delete: case Keys.Back: DeleteSelection(); return true;
                case Keys.Control | Keys.T: KeepSelection(); return true;
                case Keys.Control | Keys.A: view.Select(0, Doc.Length); return true;
                case Keys.Control | Keys.Z: Go(at - 1); return true;
                case Keys.Control | Keys.Y: Go(at + 1); return true;
                case Keys.Control | Keys.O: AddDialog(false); return true;
                case Keys.Control | Keys.S: Save(false, null); return true;
                case Keys.Control | Keys.Shift | Keys.S: Save(true, null); return true;
                case Keys.Home: view.Select(0, 0); view.Show(0); return true;
                case Keys.End: view.Select(Doc.Length, Doc.Length); view.Show(Doc.Length); return true;
                case Keys.Left: case Keys.Control | Keys.Left: case Keys.Shift | Keys.Left: case Keys.Control | Keys.Shift | Keys.Left: StepBy(-1, k); return true;
                case Keys.Right: case Keys.Control | Keys.Right: case Keys.Shift | Keys.Right: case Keys.Control | Keys.Shift | Keys.Right: StepBy(1, k); return true;
            }
            return base.ProcessCmdKey(ref msg, k);
        }
    }

    partial class MainForm
    {
        AudioEditForm audioEdit;

        // Finestra "Taglia e unisci audio"; files = registrazioni da aggiungere, o null
        void ShowAudioEdit(params string[] files)
        {
            if (audioEdit == null || audioEdit.IsDisposed)
            {
                audioEdit = new AudioEditForm(scale) { Icon = Icon };
                audioEdit.Playing += delegate
                {
                    if (player.Playing || singWait) StopPlayback();
                    if (track != null) { track.Pause(); UpdateTrackUi(); }
                };
                audioEdit.UseAsTrack += f =>
                {
                    // il file può essere appena cambiato: si rilegge
                    trackCache.Remove(f);
                    if (string.Equals(f, trackPath, StringComparison.OrdinalIgnoreCase)) { trackPath = null; SyncTrackFromText(); }
                    else OpenAudio(f);
                    Activate();
                };
                audioEdit.Show(this);
            }
            audioEdit.Activate();
            if (files != null && files.Length > 0) audioEdit.AddFiles(files, false);
        }
    }
}
