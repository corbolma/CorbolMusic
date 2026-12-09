// Suonare dal vivo e registrare.
//  - MidiIn: tastiera MIDI collegata (winmm midiIn*). I messaggi arrivano su un thread di sistema e vengono
//    passati a un thread nostro (nella callback di winmm non si devono chiamare altre funzioni multimediali).
//  - PianoKeys: tastiera sullo schermo (C2-C7): mostra i tasti premuti e quelli del brano, si suona col mouse.
//  - Recorder: raccoglie le note con il tempo musicale (ms della timeline) mentre il brano suona.
//  - RecordingToAbc: quantizza le note sulla griglia e le scrive come voce ABC allineata alle battute del brano;
//    riconosce la tonalità (profili di Krumhansl-Kessler) quando si registra su un brano vuoto.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CorbolMusic
{
    class MidiIn : IDisposable
    {
        delegate void MidiInProc(IntPtr h, uint msg, IntPtr inst, IntPtr p1, IntPtr p2);
        [DllImport("winmm.dll")] static extern int midiInOpen(out IntPtr h, uint dev, MidiInProc cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int midiInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int midiInStop(IntPtr h);
        [DllImport("winmm.dll")] static extern int midiInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int midiInClose(IntPtr h);
        [DllImport("winmm.dll")] static extern int midiInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int midiInGetDevCaps(UIntPtr dev, ref MIDIINCAPS caps, int size);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MIDIINCAPS
        {
            public ushort wMid, wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwSupport;
        }

        IntPtr h;
        readonly MidiInProc proc;   // tenuto in un campo: il GC non deve raccoglierlo
        readonly BlockingCollection<int> queue = new BlockingCollection<int>();
        readonly Thread worker;
        public readonly string Name;
        public event Action<int, int, int> Message;   // status, d1, d2 (sul thread di MidiIn)

        public static List<string> InputNames()
        {
            var list = new List<string>();
            int n = 0;
            try { n = midiInGetNumDevs(); } catch { }
            for (int i = 0; i < n; i++)
            {
                var caps = new MIDIINCAPS();
                list.Add(midiInGetDevCaps((UIntPtr)(uint)i, ref caps, Marshal.SizeOf(typeof(MIDIINCAPS))) == 0 ? caps.szPname : "MIDI In " + (i + 1));
            }
            return list;
        }

        MidiIn(string name)
        {
            Name = name;
            proc = Callback;
            worker = new Thread(Work) { IsBackground = true, Name = "CorbolMusic MIDI in", Priority = ThreadPriority.Highest };
        }

        // Apre il dispositivo con quel nome; null con l'errore se non è possibile
        public static MidiIn Open(string name, out string error)
        {
            error = null;
            int idx = InputNames().IndexOf(name);
            if (idx < 0) { error = L.T("tastiera MIDI non trovata", "MIDI keyboard not found"); return null; }
            var m = new MidiIn(name);
            int r = midiInOpen(out m.h, (uint)idx, m.proc, IntPtr.Zero, 0x30000);   // CALLBACK_FUNCTION
            if (r != 0) { error = L.F("impossibile aprire la tastiera MIDI (errore {0}): forse la usa un altro programma.", "could not open the MIDI keyboard (error {0}): maybe another program is using it.", r); return null; }
            m.worker.Start();
            midiInStart(m.h);
            return m;
        }

        void Callback(IntPtr h, uint msg, IntPtr inst, IntPtr p1, IntPtr p2)
        {
            if (msg == 0x3C3) queue.Add((int)p1.ToInt64());   // MIM_DATA
        }

        void Work()
        {
            foreach (int m in queue.GetConsumingEnumerable())
            {
                int status = m & 0xFF, d1 = (m >> 8) & 0x7F, d2 = (m >> 16) & 0x7F;
                if (status < 0x80 || status >= 0xF0) continue;   // clock, active sensing, sysex
                var h = Message;
                if (h != null) try { h(status, d1, d2); } catch { }
            }
        }

        public void Dispose()
        {
            if (h != IntPtr.Zero)
            {
                try { midiInStop(h); midiInReset(h); midiInClose(h); } catch { }
                h = IntPtr.Zero;
            }
            queue.CompleteAdding();
        }
    }

    // Strumenti General MIDI proposti per suonare e registrare
    static class Instruments
    {
        public static readonly int[] Programs = { 0, 4, 6, 11, 19, 24, 25, 33, 40, 42, 48, 52, 56, 65, 71, 73, 80, 88 };

        public static string Name(int p)
        {
            switch (p)
            {
                case 0: return L.T("Pianoforte", "Piano");
                case 4: return L.T("Piano elettrico", "Electric piano");
                case 6: return L.T("Clavicembalo", "Harpsichord");
                case 11: return L.T("Vibrafono", "Vibraphone");
                case 19: return L.T("Organo", "Organ");
                case 24: return L.T("Chitarra classica", "Nylon guitar");
                case 25: return L.T("Chitarra acustica", "Steel guitar");
                case 33: return L.T("Basso elettrico", "Electric bass");
                case 40: return L.T("Violino", "Violin");
                case 42: return L.T("Violoncello", "Cello");
                case 48: return L.T("Archi", "Strings");
                case 52: return L.T("Coro", "Choir");
                case 56: return L.T("Tromba", "Trumpet");
                case 65: return L.T("Sax contralto", "Alto sax");
                case 71: return L.T("Clarinetto", "Clarinet");
                case 73: return L.T("Flauto", "Flute");
                case 80: return L.T("Synth solista", "Synth lead");
                case 88: return L.T("Synth pad", "Synth pad");
                default: return "GM " + p;
            }
        }
    }

    class PianoKeys : Control
    {
        public const int Low = 36, High = 96;   // C2..C7
        readonly HashSet<int> live = new HashSet<int>();
        HashSet<int> song = new HashSet<int>();
        readonly Dictionary<int, Color> marks = new Dictionary<int, Color>();
        int mouseKey = -1;
        public event Action<int> KeyDown_, KeyUp_;
        static readonly bool[] Black = { false, true, false, true, false, false, true, false, true, false, true, false };
        static readonly Color Accent = Color.FromArgb(124, 58, 237), SongColor = Color.FromArgb(200, 182, 250);

        public PianoKeys()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(40, 40, 40);
        }

        public void SetLive(int key, bool on) { if (on ? live.Add(key) : live.Remove(key)) Invalidate(); }
        public void ClearLive() { live.Clear(); Invalidate(); }
        public void SetSong(HashSet<int> keys) { if (!keys.SetEquals(song)) { song = keys; Invalidate(); } }
        // Colore di un tasto suonato (lezione: verde giusto, rosso sbagliato); null lo toglie
        public void SetMark(int key, Color? c) { if (c.HasValue) marks[key] = c.Value; else if (!marks.Remove(key)) return; Invalidate(); }
        public void ClearMarks() { if (marks.Count > 0) { marks.Clear(); Invalidate(); } }

        int WhiteCount { get { int n = 0; for (int k = Low; k <= High; k++) if (!Black[k % 12]) n++; return n; } }

        RectangleF KeyRect(int key)
        {
            float ww = (float)(Width - 1) / WhiteCount;
            int whitesBefore = 0;
            for (int k = Low; k < key; k++) if (!Black[k % 12]) whitesBefore++;
            if (!Black[key % 12]) return new RectangleF(whitesBefore * ww, 0, ww, Height - 1);
            float bw = ww * 0.62f;
            return new RectangleF(whitesBefore * ww - bw / 2, 0, bw, (Height - 1) * 0.62f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            using (var pen = new Pen(Color.FromArgb(120, 120, 120)))
            using (var f = new Font("Segoe UI", Math.Max(6f, Height * 0.11f), GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                for (int pass = 0; pass < 2; pass++)
                    for (int k = Low; k <= High; k++)
                    {
                        bool black = Black[k % 12];
                        if (black != (pass == 1)) continue;
                        var r = KeyRect(k);
                        Color mk;
                        Color c = marks.TryGetValue(k, out mk) ? mk : live.Contains(k) ? Accent : song.Contains(k) ? (black ? Color.FromArgb(150, 120, 230) : SongColor) : black ? Color.FromArgb(25, 25, 25) : Color.White;
                        using (var b = new SolidBrush(c)) g.FillRectangle(b, r);
                        g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                        if (k % 12 == 0)
                            g.DrawString("C" + (k / 12 - 1), f, Brushes.Gray, new RectangleF(r.X, r.Bottom - f.Height - 3, r.Width, f.Height + 2), sf);
                    }
            }
        }

        int KeyAt(Point p)
        {
            for (int k = Low; k <= High; k++) if (Black[k % 12] && KeyRect(k).Contains(p)) return k;
            for (int k = Low; k <= High; k++) if (!Black[k % 12] && KeyRect(k).Contains(p)) return k;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Capture = true;
            Press(KeyAt(e.Location));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Button != MouseButtons.Left || mouseKey < 0) return;
            int k = KeyAt(e.Location);
            if (k != mouseKey) { Release(); Press(k); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Release();
            Capture = false;
        }

        void Press(int k)
        {
            if (k < 0) return;
            mouseKey = k;
            var h = KeyDown_;
            if (h != null) h(k);
        }

        void Release()
        {
            if (mouseKey < 0) return;
            int k = mouseKey;
            mouseKey = -1;
            var h = KeyUp_;
            if (h != null) h(k);
        }
    }

    class RecNote
    {
        public double On, Off;
        public int Pitch, Vel;
    }

    class Recorder : INoteSource
    {
        readonly object lk = new object();
        readonly List<RecNote> notes = new List<RecNote>();
        readonly Dictionary<int, RecNote> held = new Dictionary<int, RecNote>();

        public void NoteOn(int pitch, int vel, double ms)
        {
            lock (lk)
            {
                RecNote old;
                if (held.TryGetValue(pitch, out old)) old.Off = ms;
                var n = new RecNote { On = ms, Off = double.NaN, Pitch = pitch, Vel = vel };
                notes.Add(n);
                held[pitch] = n;
            }
        }

        public void NoteOff(int pitch, double ms)
        {
            lock (lk)
            {
                RecNote n;
                if (held.TryGetValue(pitch, out n)) { n.Off = ms; held.Remove(pitch); }
            }
        }

        // Copia delle note; quelle ancora tenute finiscono a "now"
        public List<RecNote> Snapshot(double now)
        {
            lock (lk) return notes.Select(n => new RecNote { On = n.On, Off = double.IsNaN(n.Off) ? Math.Max(n.On + 1, now) : n.Off, Pitch = n.Pitch, Vel = n.Vel }).ToList();
        }

        public int Count { get { lock (lk) return notes.Count; } }
    }

    static class RecordingToAbc
    {
        class Bar
        {
            public double StartMs, MsPerTick;
            public int Len, Num = 4, Den = 4;
        }

        // Battute del brano con il loro inizio in ms (prima esecuzione) e, dopo la fine, battute nuove dello stesso metro
        static List<Bar> Bars(Tune t, Timeline tl, int upTo)
        {
            var bars = new List<Bar>();
            int n = t.MeasureCount;
            int num = t.MeterNum, den = t.MeterDen, tempo = t.Tempo;
            double end = 0;
            for (int m = 0; m < n; m++)
            {
                int k = tl.Order.IndexOf(m);
                var refM = t.Voices.Where(v => m < v.Measures.Count).Select(v => v.Measures[m]).FirstOrDefault();
                if (refM != null) { num = refM.MeterNum; den = refM.MeterDen; }
                int len = t.Voices.Where(v => m < v.Measures.Count).Select(v => v.Measures[m].Length).DefaultIfEmpty(0).Max();
                if (len <= 0) len = t.BarLength(num, den);
                if (k >= 0) tempo = tl.OrderTempo[k];
                var b = new Bar { StartMs = k >= 0 ? tl.OrderMs[k] : end, Len = len, Num = num, Den = den, MsPerTick = 60000.0 / (Tune.Quarter * Math.Max(1, tempo)) };
                bars.Add(b);
                end = Math.Max(end, b.StartMs + len * b.MsPerTick);
            }
            if (tl.TotalMs > end) end = tl.TotalMs;
            while (bars.Count <= upTo)
            {
                var b = new Bar { StartMs = end, Len = t.BarLength(num, den), Num = num, Den = den, MsPerTick = 60000.0 / (Tune.Quarter * Math.Max(1, tempo)) };
                bars.Add(b);
                end += b.Len * b.MsPerTick;
            }
            return bars;
        }

        public static double BarStartMs(Tune t, Timeline tl, int measure) { return Bars(t, tl, measure)[measure].StartMs; }
        public static double BarMs(Tune t, Timeline tl, int measure) { var b = Bars(t, tl, measure)[measure]; return b.Len * b.MsPerTick; }

        // Testo ABC (solo le battute, senza V:) della voce registrata, dalla battuta 1 alla "lastMeasure" inclusa.
        // grid: griglia di quantizzazione in tick (480 semiminime, 240 crome, 120 semicrome).
        public static string Build(Tune t, Timeline tl, int startMeasure, List<RecNote> rec, int grid, KeySig key, int unitNum, int unitDen, out int lastMeasure, bool mono = false)
        {
            lastMeasure = Math.Max(t.MeasureCount - 1, startMeasure);
            // posizione di ogni nota: battuta e tick (quantizzati)
            var bars = Bars(t, tl, lastMeasure + 400);
            var placed = new List<Tuple<long, long, int>>();   // inizio, fine (tick assoluti), altezza
            var barStart = new long[bars.Count];
            for (int i = 1; i < bars.Count; i++) barStart[i] = barStart[i - 1] + bars[i - 1].Len;
            Func<double, bool, long> toTick = (ms, isEnd) =>
            {
                int m = startMeasure;
                for (int i = startMeasure; i < bars.Count; i++) { if (bars[i].StartMs <= ms + 1e-6) m = i; else break; }
                if (ms < bars[startMeasure].StartMs) m = startMeasure;
                double tick = (ms - bars[m].StartMs) / bars[m].MsPerTick;
                if (!isEnd && tick >= bars[m].Len + grid / 2.0) return -1;   // secondo giro di un ritornello: si scarta
                long q = (long)Math.Round(tick / grid) * grid;
                q = Math.Max(0, Math.Min(bars[m].Len, q));
                return barStart[m] + q;
            };
            foreach (var n in rec)
            {
                long a = toTick(n.On, false);
                if (a < 0 || n.On < bars[startMeasure].StartMs - grid / 2.0 * bars[startMeasure].MsPerTick) continue;
                long b = toTick(n.Off, true);
                if (b <= a) b = a + grid;
                placed.Add(Tuple.Create(a, b, n.Pitch));
            }
            if (mono && placed.Count > 1)
            {
                // una nota alla volta (voce, fischio): tra due note che dopo la quantizzazione partono insieme resta la più lunga,
                // e ogni nota finisce al più dove inizia la successiva
                placed = placed.OrderBy(p => p.Item1).ThenByDescending(p => p.Item2 - p.Item1).ToList();
                var clean = new List<Tuple<long, long, int>>();
                foreach (var p in placed)
                {
                    if (clean.Count > 0 && clean[clean.Count - 1].Item1 == p.Item1) continue;
                    clean.Add(p);
                }
                for (int i = 0; i + 1 < clean.Count; i++)
                    if (clean[i].Item2 > clean[i + 1].Item1) clean[i] = Tuple.Create(clean[i].Item1, clean[i + 1].Item1, clean[i].Item3);
                placed = clean;
            }
            if (placed.Count > 0)
            {
                long maxEnd = placed.Max(p => p.Item2);
                for (int i = 0; i < bars.Count; i++) if (barStart[i] < maxEnd) lastMeasure = Math.Max(lastMeasure, i);
            }

            // Fette: tra due confini (inizi, fini, inizi battuta) l'insieme delle note che suonano
            var bounds = new SortedSet<long>();
            for (int i = 0; i <= lastMeasure + 1 && i < barStart.Length; i++) bounds.Add(barStart[i]);
            foreach (var p in placed) { bounds.Add(p.Item1); bounds.Add(Math.Min(p.Item2, barStart[Math.Min(lastMeasure + 1, barStart.Length - 1)])); }
            var bl = bounds.ToList();
            long unitTicks = (long)Tune.Whole * unitNum / Math.Max(1, unitDen);
            var sb = new StringBuilder();
            int barsOnLine = 0;
            for (int m = 0; m <= lastMeasure; m++)
            {
                long m0 = barStart[m], m1 = barStart[m] + bars[m].Len;
                var bar = bars[m];
                int beat = bar.Den == 8 && bar.Num % 3 == 0 ? 720 : Tune.Whole / Math.Max(1, bar.Den);
                var acc = new Dictionary<int, int>();   // grado -> alterazione in vigore in questa battuta
                var slices = bl.Where(x => x >= m0 && x < m1).ToList();
                for (int s = 0; s < slices.Count; s++)
                {
                    long a = slices[s], b = s + 1 < slices.Count ? slices[s + 1] : m1;
                    if (b <= a) continue;
                    var sounding = placed.Where(p => p.Item1 <= a && p.Item2 >= b).ToList();
                    long rel = a - m0;
                    if (s > 0 && rel % beat == 0) sb.Append(' ');
                    string len = Len(b - a, unitTicks);
                    if (sounding.Count == 0) { sb.Append('z').Append(len); continue; }
                    var pitches = sounding.Select(p => p.Item3).Distinct().OrderBy(x => x).ToList();
                    var parts = new List<string>();
                    foreach (int pitch in pitches)
                    {
                        // legatura se la stessa nota continua nella fetta successiva
                        bool tie = sounding.Any(p => p.Item3 == pitch && p.Item2 > b);
                        parts.Add(Pitch(pitch, key, acc) + (tie ? "-" : ""));
                    }
                    if (parts.Count == 1) sb.Append(parts[0].TrimEnd('-')).Append(len).Append(parts[0].EndsWith("-") ? "-" : "");
                    else
                    {
                        bool allTie = parts.All(x => x.EndsWith("-"));
                        sb.Append('[').Append(string.Join("", parts.Select(x => allTie ? x.TrimEnd('-') : x))).Append(']').Append(len).Append(allTie ? "-" : "");
                    }
                }
                if (slices.Count == 0) sb.Append('z').Append(Len(bar.Len, unitTicks));
                sb.Append(m == lastMeasure ? " |]" : " | ");
                if (++barsOnLine == 4 && m < lastMeasure) { sb.Append('\n'); barsOnLine = 0; }
            }
            return sb.ToString().Replace("  ", " ").Trim() + "\n";
        }

        // Durata in unità L: "", "2", "/2", "3/2"
        public static string Len(long ticks, long unit)
        {
            long n = ticks, d = unit;
            long g = Gcd(n, d);
            n /= g; d /= g;
            if (d == 1) return n == 1 ? "" : n.ToString();
            if (n == 1) return d == 2 ? "/" : "/" + d;
            return n + "/" + d;
        }

        static long Gcd(long a, long b) { while (b != 0) { long x = a % b; a = b; b = x; } return Math.Abs(a); }

        static readonly int[] SharpLetter = { 0, 0, 1, 1, 2, 3, 3, 4, 4, 5, 5, 6 }, SharpAcc = { 0, 1, 0, 1, 0, 0, 1, 0, 1, 0, 1, 0 };
        static readonly int[] FlatLetter = { 0, 1, 1, 2, 2, 3, 4, 4, 5, 5, 6, 6 }, FlatAcc = { 0, -1, 0, -1, 0, 0, -1, 0, -1, 0, -1, 0 };
        static readonly int[] LetterSemis = { 0, 2, 4, 5, 7, 9, 11 };

        // Nota MIDI -> ABC, con le alterazioni scritte solo quando servono (armatura e alterazioni già nella battuta)
        internal static string Pitch(int midi, KeySig key, Dictionary<int, int> acc)
        {
            int pc = ((midi % 12) + 12) % 12;
            bool flats = key.Fifths < 0 || (key.Fifths == 0 && (pc == 3 || pc == 10));
            int letter = flats ? FlatLetter[pc] : SharpLetter[pc];
            int a = flats ? FlatAcc[pc] : SharpAcc[pc];
            // preferisce la nota naturale/della chiave quando l'armatura la altera già (es. F# in Sol maggiore)
            for (int li = 0; li < 7; li++)
            {
                int ka = key.AccFor(li);
                if (ka != 0 && (LetterSemis[li] + ka + 12) % 12 == pc) { letter = li; a = ka; break; }
            }
            int octave = (midi - LetterSemis[letter] - a) / 12 - 1;
            int step = octave * 7 + letter;
            int current;
            if (!acc.TryGetValue(step, out current)) current = key.AccFor(letter);
            string prefix = "";
            if (a != current) { prefix = a == 0 ? "=" : a > 0 ? new string('^', a) : new string('_', -a); acc[step] = a; }
            string name = "CDEFGAB"[letter].ToString();
            var sb = new StringBuilder(prefix);
            if (octave >= 5) { sb.Append(name.ToLowerInvariant()); sb.Append('\'', octave - 5); }
            else { sb.Append(name); sb.Append(',', Math.Max(0, 4 - octave)); }
            return sb.ToString();
        }

        // Tonalità più probabile (Krumhansl-Kessler), pesando le note per durata
        static readonly double[] Major = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
        static readonly double[] Minor = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };
        static readonly int[] MajorScale = { 0, 2, 4, 5, 7, 9, 11 }, MinorScale = { 0, 2, 3, 5, 7, 8, 10, 11 };
        static readonly string[] MajorNames = { "C", "Db", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" };
        static readonly string[] MinorNames = { "Cm", "C#m", "Dm", "Ebm", "Em", "Fm", "F#m", "Gm", "G#m", "Am", "Bbm", "Bm" };

        public static string DetectKey(List<RecNote> notes)
        {
            var hist = new double[12];
            foreach (var n in notes) hist[((n.Pitch % 12) + 12) % 12] += Math.Max(50, Math.Min(2000, n.Off - n.On));
            if (hist.Sum() <= 0) return null;
            double best = double.MinValue;
            string name = null;
            for (int tonic = 0; tonic < 12; tonic++)
                for (int mode = 0; mode < 2; mode++)
                {
                    var prof = mode == 0 ? Major : Minor;
                    // correlazione con il profilo, meno una penalità per le note fuori scala
                    // (sulle frasi brevi la sola correlazione sbaglia facilmente: Do-Re-Mi-Fa-Sol non è Sol maggiore)
                    var scale = mode == 0 ? MajorScale : MinorScale;
                    double outside = 0;
                    for (int pc = 0; pc < 12; pc++) if (!scale.Contains((pc - tonic + 12) % 12)) outside += hist[pc];
                    double c = Corr(hist, prof, tonic) - 2.0 * outside / hist.Sum();
                    if (c > best) { best = c; name = mode == 0 ? MajorNames[tonic] : MinorNames[tonic]; }
                }
            return name;
        }

        static double Corr(double[] h, double[] prof, int tonic)
        {
            double mh = h.Average(), mp = prof.Average(), num = 0, dh = 0, dp = 0;
            for (int i = 0; i < 12; i++)
            {
                double x = h[(i + tonic) % 12] - mh, y = prof[i] - mp;
                num += x * y; dh += x * x; dp += y * y;
            }
            return dh <= 0 || dp <= 0 ? 0 : num / Math.Sqrt(dh * dp);
        }
    }
}
