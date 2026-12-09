// Registrazione dal microfono: canti, canticchi o fischi una melodia e diventa una voce dello spartito.
// - cattura con waveIn di Windows (microfono predefinito), mono 22050 Hz
// - altezza con l'algoritmo YIN ogni 10 ms
// - divisione in note: pause o attacchi (calo di volume) separano le note, un cambio d'altezza stabile ne inizia una nuova;
//   l'intonazione generale viene corretta (chi canta un po' calante o crescente ma intonato con se stesso)
// Le note escono come RecNote, quindi la quantizzazione e il resto sono gli stessi della tastiera MIDI.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace CorbolMusic
{
    interface INoteSource
    {
        List<RecNote> Snapshot(double now);
        int Count { get; }
    }

    class PitchTracker
    {
        public const int Rate = 22050, Hop = 220, Win = 1024, MaxLag = 420, MinLag = 5;   // 10 ms; da ~52 Hz a ~4400 Hz

        public struct Frame { public float Midi, Rms; }   // Midi = NaN se non c'è un'altezza

        readonly List<float> pending = new List<float>();
        readonly List<Frame> frames = new List<Frame>();
        readonly object lk = new object();
        readonly double[] d = new double[MaxLag + 2];
        readonly float[] x = new float[Win + MaxLag];
        public double MsOffset;                 // tempo (ms del brano) del campione 0
        public float Peak;                      // massimo assoluto del segnale (0 = microfono muto)
        public long Samples;

        public void Feed(float[] s, int n)
        {
            for (int i = 0; i < n; i++) { pending.Add(s[i]); float a = Math.Abs(s[i]); if (a > Peak) Peak = a; }
            Samples += n;
            while (pending.Count >= Win + MaxLag)
            {
                pending.CopyTo(0, x, 0, x.Length);
                var f = Analyze(x);
                lock (lk) frames.Add(f);
                pending.RemoveRange(0, Hop);
            }
        }

        public List<Frame> Frames() { lock (lk) return frames.ToList(); }
        public int FrameCount { get { lock (lk) return frames.Count; } }
        public Frame Last { get { lock (lk) return frames.Count > 0 ? frames[frames.Count - 1] : new Frame { Midi = float.NaN }; } }

        // ms del brano al centro del frame i
        public double FrameMs(int i) { return FrameMs(i, MsOffset); }
        public static double FrameMs(int i, double offset) { return offset + (i * (double)Hop + Win / 2.0) * 1000.0 / Rate; }

        Frame Analyze(float[] buf)
        {
            double mean = 0;
            for (int j = 0; j < buf.Length; j++) mean += buf[j];
            mean /= buf.Length;
            for (int j = 0; j < buf.Length; j++) buf[j] -= (float)mean;
            double e = 0;
            for (int j = 0; j < Win; j++) e += buf[j] * buf[j];
            float rms = (float)Math.Sqrt(e / Win);
            var fr = new Frame { Midi = float.NaN, Rms = rms };
            if (rms < 1e-4) return fr;

            // fischio: quasi una sinusoide pura ma con molto soffio, che confonde YIN (ottave sbagliate o "rumore").
            // Se un solo picco sopra ~850 Hz contiene gran parte dell'energia, l'altezza è quella del picco.
            float w = Whistle(buf);
            if (!float.IsNaN(w)) { fr.Midi = w; return fr; }

            // YIN: differenza e differenza normalizzata cumulativa
            d[0] = 1;
            double run = 0;
            for (int tau = 1; tau <= MaxLag; tau++)
            {
                double s = 0;
                for (int j = 0; j < Win; j++) { double v = buf[j] - buf[j + tau]; s += v * v; }
                run += s;
                d[tau] = run > 0 ? s * tau / run : 1;
            }
            int best = -1;
            for (int tau = MinLag; tau < MaxLag; tau++)
                if (d[tau] < 0.15)
                {
                    while (tau + 1 < MaxLag && d[tau + 1] < d[tau]) tau++;
                    best = tau;
                    break;
                }
            if (best < 0)
            {
                double m = double.MaxValue;
                for (int tau = MinLag; tau < MaxLag; tau++) if (d[tau] < m) { m = d[tau]; best = tau; }
                if (m > 0.3) return fr;   // suono senza altezza (soffio, rumore, consonanti)
            }
            double t = best;
            if (best > 1 && best < MaxLag)
            {
                double a = d[best - 1], b = d[best], c = d[best + 1], den = a - 2 * b + c;
                if (den > 0) t = best + 0.5 * (a - c) / den;
            }
            double f0 = Rate / t;
            double midi = 69 + 12 * Math.Log(f0 / 440.0, 2);
            if (midi >= 28 && midi <= 108) fr.Midi = (float)midi;
            return fr;
        }

        const int FftN = 2048;   // finestra di Win campioni con zero-padding: un bin ogni ~10.8 Hz
        readonly double[] re = new double[FftN], im = new double[FftN], pw = new double[FftN / 2];
        static readonly double[] hann = Enumerable.Range(0, Win).Select(j => 0.5 - 0.5 * Math.Cos(2 * Math.PI * j / (Win - 1))).ToArray();

        float Whistle(float[] buf)
        {
            for (int j = 0; j < FftN; j++) { re[j] = j < Win ? buf[j] * hann[j] : 0; im[j] = 0; }
            Fft(re, im);
            for (int k = 0; k < FftN / 2; k++) pw[k] = re[k] * re[k] + im[k] * im[k];
            double bin = (double)Rate / FftN;
            int lo = (int)(300 / bin), hi = Math.Min(FftN / 2 - 2, (int)(5000 / bin));
            int pLo = (int)(850 / bin), pHi = Math.Min(hi - 5, (int)(4400 / bin));
            double band = 0;
            for (int k = lo; k <= hi; k++) band += pw[k];
            if (band <= 0) return float.NaN;
            int best = pLo;
            for (int k = pLo; k <= pHi; k++) if (pw[k] > pw[best]) best = k;
            double peak = 0;
            for (int k = best - 4; k <= best + 4; k++) peak += pw[k];
            if (peak < band * 0.55) return float.NaN;
            // posizione esatta del picco: interpolazione parabolica sul logaritmo
            double a = Math.Log(pw[best - 1] + 1e-20), b = Math.Log(pw[best] + 1e-20), c = Math.Log(pw[best + 1] + 1e-20), den = a - 2 * b + c;
            double kk = best + (den < 0 ? 0.5 * (a - c) / den : 0);
            double midi = 69 + 12 * Math.Log(kk * bin / 440.0, 2);
            return midi >= 28 && midi <= 108 ? (float)midi : float.NaN;
        }

        static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int j = 0; j < len / 2; j++)
                    {
                        int u = i + j, v = i + j + len / 2;
                        double xr = re[v] * cr - im[v] * ci, xi = re[v] * ci + im[v] * cr;
                        re[v] = re[u] - xr; im[v] = im[u] - xi;
                        re[u] += xr; im[u] += xi;
                        double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                    }
                }
            }
        }

        // ---------- dalle altezze alle note ----------

        public static List<RecNote> Notes(List<Frame> f, Func<int, double> frameMs, out int octaveShift)
        {
            octaveShift = 0;
            var notes = new List<RecNote>();
            int n = f.Count;
            if (n == 0) return notes;

            // soglia del silenzio: rumore di fondo e volume massimo
            var rmsSorted = f.Select(x => x.Rms).OrderBy(x => x).ToList();
            float floor = rmsSorted[(int)(n * 0.1)], max = rmsSorted[n - 1];
            float thr = Math.Max(0.001f, Math.Max(floor * 3, max * 0.04f));

            var m = new float[n];
            for (int i = 0; i < n; i++) m[i] = !float.IsNaN(f[i].Midi) && f[i].Rms > thr ? f[i].Midi : float.NaN;

            // filtro mediano su 5 frame (toglie gli errori d'ottava isolati)
            var mf = new float[n];
            var win = new List<float>(5);
            for (int i = 0; i < n; i++)
            {
                mf[i] = m[i];
                if (float.IsNaN(m[i])) continue;
                win.Clear();
                for (int k = i - 2; k <= i + 2; k++) if (k >= 0 && k < n && !float.IsNaN(m[k])) win.Add(m[k]);
                win.Sort();
                float med = win[win.Count / 2];
                if (Math.Abs(m[i] - med) > 1.5f) mf[i] = med;
            }

            // intonazione generale: di quanto (in semitoni) si canta sopra o sotto il La 440
            double sx = 0, sy = 0;
            for (int i = 0; i < n; i++)
                if (!float.IsNaN(mf[i])) { double ph = 2 * Math.PI * (mf[i] - Math.Round(mf[i])); sx += Math.Cos(ph); sy += Math.Sin(ph); }
            float tune = (sx == 0 && sy == 0) ? 0 : (float)(Math.Atan2(sy, sx) / (2 * Math.PI));
            for (int i = 0; i < n; i++) if (!float.IsNaN(mf[i])) mf[i] -= tune;

            // nuovi attacchi sulla stessa nota ("ta-ta-ta", "fiu fiu"): valli di volume seguite da una risalita
            var valley = new bool[n];
            for (int i = 3; i < n - 3; i++)
            {
                float r = f[i].Rms;
                if (float.IsNaN(mf[i]) && float.IsNaN(mf[i - 1])) continue;
                bool localMin = true;
                for (int k = i - 3; k <= i + 3; k++) if (k != i && f[k].Rms < r) { localMin = false; break; }
                if (!localMin) continue;
                float before = 0, after = 0;
                for (int k = Math.Max(0, i - 10); k < i; k++) before = Math.Max(before, f[k].Rms);
                for (int k = i + 1; k <= Math.Min(n - 1, i + 10); k++) after = Math.Max(after, f[k].Rms);
                // il tremolo di una nota tenuta scende a circa metà; un nuovo attacco scende di più
                if (r < before * 0.45f && after > r * 1.8f) valley[i] = true;
            }

            // segmentazione
            var segs = new List<Tuple<int, int>>();   // primo frame, ultimo frame (inclusi)
            int start = -1, last = -1, gap = 0, change = 0;
            float peak = 0;
            var cur = new List<float>();
            Action<int> close = endFrame =>
            {
                if (start >= 0 && endFrame >= start) segs.Add(Tuple.Create(start, endFrame));
                start = -1; cur.Clear(); peak = 0; change = 0;
            };
            for (int i = 0; i < n; i++)
            {
                bool voiced = !float.IsNaN(mf[i]);
                bool dip = voiced && start >= 0 && (valley[i] || f[i].Rms < peak * 0.25f);   // calo di volume: nuovo attacco
                if (!voiced || dip)
                {
                    if (start >= 0 && (++gap >= 3 || dip)) { close(last); gap = 0; }
                    continue;
                }
                gap = 0;
                if (start < 0) { start = i; cur.Clear(); peak = 0; change = 0; }
                else
                {
                    var s = cur.OrderBy(v => v).ToList();
                    float med = s[s.Count / 2];
                    if (Math.Abs(mf[i] - med) > 0.7f)
                    {
                        if (++change >= 4)
                        {
                            // l'altezza è cambiata in modo stabile: la nota nuova inizia dove è iniziato il cambio
                            int ns = i - change + 1;
                            close(ns - 1);
                            start = ns;
                            for (int k = ns; k < i; k++) if (!float.IsNaN(mf[k])) cur.Add(mf[k]);
                            for (int k = ns; k < i; k++) peak = Math.Max(peak, f[k].Rms);
                        }
                    }
                    else change = 0;
                }
                cur.Add(mf[i]);
                peak = Math.Max(peak, f[i].Rms);
                last = i;
            }
            if (start >= 0) close(last);

            foreach (var sg in segs)
            {
                if (sg.Item2 - sg.Item1 + 1 < 6) continue;   // meno di 60 ms: rumore o passaggio fra due note
                var ps = new List<float>();
                float pk = 0;
                for (int i = sg.Item1; i <= sg.Item2; i++) { if (!float.IsNaN(mf[i])) ps.Add(mf[i]); pk = Math.Max(pk, f[i].Rms); }
                if (ps.Count == 0) continue;
                ps.Sort();
                // altezza: mediana della parte centrale (attacco e coda spesso sono scivolate)
                int a = ps.Count / 5, b = Math.Max(a + 1, ps.Count - ps.Count / 5);
                var mid = ps.Skip(a).Take(b - a).ToList();
                int pitch = (int)Math.Round(mid[mid.Count / 2]);
                int vel = (int)Math.Max(45, Math.Min(115, 55 + 20 * Math.Log10(Math.Max(1e-6, pk / thr)) * 2));
                notes.Add(new RecNote { On = frameMs(sg.Item1), Off = frameMs(sg.Item2) + Hop * 1000.0 / Rate, Pitch = pitch, Vel = vel });
            }

            // fischio: si scrive un'ottava sotto (come l'ottavino), altrimenti tutto sopra il rigo
            if (notes.Count > 0)
            {
                var ps = notes.Select(x => x.Pitch).OrderBy(x => x).ToList();
                if (ps[ps.Count / 2] > 84) { octaveShift = -12; foreach (var x in notes) x.Pitch -= 12; }
            }
            return notes;
        }
    }

    class MicRecorder : INoteSource, IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WAVEINCAPS { public ushort wMid, wPid; public uint vDriverVersion; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname; public uint dwFormats; public ushort wChannels, wReserved1; }

        [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetDevCaps(IntPtr id, ref WAVEINCAPS c, int size);
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, uint dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

        const int Buffers = 8, BufSamples = 1024;
        static readonly int HdrSize = Marshal.SizeOf(typeof(WAVEHDR));
        static readonly int FlagsOfs = (int)Marshal.OffsetOf(typeof(WAVEHDR), "dwFlags"), RecOfs = (int)Marshal.OffsetOf(typeof(WAVEHDR), "dwBytesRecorded");

        IntPtr h;
        readonly IntPtr[] hdrs = new IntPtr[Buffers], data = new IntPtr[Buffers];
        readonly Thread thread;
        volatile bool stop;
        readonly Func<double> clock;
        readonly Func<bool> clockRunning;
        readonly List<double> offsets = new List<double>();
        double lastClock = double.NaN;
        public readonly PitchTracker Tracker = new PitchTracker();
        public int OctaveShift { get; private set; }
        public event Action<float[], int> Samples;   // campioni appena arrivati (sul thread del microfono), per chi li analizza a modo suo

        MicRecorder(Func<double> clock, Func<bool> clockRunning)
        {
            this.clock = clock;
            this.clockRunning = clockRunning;
            thread = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        }

        // Nomi dei microfoni (Windows li tronca a 31 caratteri)
        public static List<string> DeviceNames()
        {
            var list = new List<string>();
            int n = waveInGetNumDevs();
            for (int i = 0; i < n; i++)
            {
                var c = new WAVEINCAPS();
                list.Add(waveInGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(c)) == 0 ? c.szPname : "#" + (i + 1));
            }
            return list;
        }

        public string DeviceName { get; private set; }

        // Apre il microfono "device" (vuoto o non trovato = predefinito di Windows) e comincia ad ascoltare. clock = posizione del brano in ms.
        public static MicRecorder Start(string device, Func<double> clock, Func<bool> clockRunning, out string error)
        {
            error = null;
            if (waveInGetNumDevs() == 0) { error = L.T("Non trovo nessun microfono. Collegalo e controlla che sia attivo in Impostazioni di Windows > Sistema > Audio.", "No microphone found. Plug it in and check that it is enabled in Windows Settings > System > Sound."); return null; }
            var r = new MicRecorder(clock, clockRunning);
            var fmt = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = PitchTracker.Rate, wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = PitchTracker.Rate * 2 };
            int idx = string.IsNullOrEmpty(device) ? -1 : DeviceNames().IndexOf(device);
            r.DeviceName = idx >= 0 ? device : L.T("predefinito di Windows", "Windows default");
            int e = waveInOpen(out r.h, idx >= 0 ? (uint)idx : 0xFFFFFFFF, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
            if (e != 0)
            {
                error = L.F("Impossibile aprire il microfono (errore {0}). Controlla in Impostazioni di Windows > Privacy > Microfono che le app desktop possano usarlo.",
                            "Could not open the microphone (error {0}). In Windows Settings > Privacy > Microphone, check that desktop apps may use it.", e);
                return null;
            }
            for (int i = 0; i < Buffers; i++)
            {
                r.data[i] = Marshal.AllocHGlobal(BufSamples * 2);
                r.hdrs[i] = Marshal.AllocHGlobal(HdrSize);
                Marshal.StructureToPtr(new WAVEHDR { lpData = r.data[i], dwBufferLength = BufSamples * 2 }, r.hdrs[i], false);
                waveInPrepareHeader(r.h, r.hdrs[i], HdrSize);
                waveInAddBuffer(r.h, r.hdrs[i], HdrSize);
            }
            waveInStart(r.h);
            r.thread.Start();
            return r;
        }

        void Work()
        {
            var samples = new short[BufSamples];
            var fl = new float[BufSamples];
            int next = 0;
            while (!stop)
            {
                IntPtr hdr = hdrs[next];
                if ((Marshal.ReadInt32(hdr, FlagsOfs) & 1) == 0) { Thread.Sleep(4); continue; }   // WHDR_DONE
                int bytes = Marshal.ReadInt32(hdr, RecOfs);
                int n = Math.Min(BufSamples, bytes / 2);
                Marshal.Copy(data[next], samples, 0, n);
                for (int i = 0; i < n; i++) fl[i] = samples[i] / 32768f;
                var sh = Samples;
                if (sh != null) try { sh(fl, n); } catch { }
                lock (Tracker)
                {
                    Tracker.Feed(fl, n);
                    // il campione appena arrivato è "adesso": così si lega il tempo del microfono a quello del brano
                    double now = clockRunning() ? clock() : double.NaN;
                    bool moving = !double.IsNaN(now) && !double.IsNaN(lastClock) && now > lastClock;   // all'avvio la posizione resta ferma per un attimo
                    lastClock = now;
                    if (moving && offsets.Count < 60)
                    {
                        offsets.Add(now - Tracker.Samples * 1000.0 / PitchTracker.Rate);
                        var s = offsets.OrderBy(v => v).ToList();
                        Tracker.MsOffset = s[s.Count / 2];
                    }
                }
                Marshal.WriteInt32(hdr, FlagsOfs, Marshal.ReadInt32(hdr, FlagsOfs) & ~1);
                if (!stop) waveInAddBuffer(h, hdr, HdrSize);
                next = (next + 1) % Buffers;
            }
        }

        public List<RecNote> Snapshot(double now)
        {
            List<PitchTracker.Frame> f;
            double ofs;
            lock (Tracker) { f = Tracker.Frames(); ofs = Tracker.MsOffset; }
            int shift;
            var notes = PitchTracker.Notes(f, i => PitchTracker.FrameMs(i, ofs), out shift);
            OctaveShift = shift;
            return notes;
        }

        public int Count { get { return Tracker.FrameCount; } }

        // Nota che si sente adesso (-1 se silenzio) e volume 0-1
        public int CurrentPitch { get { var f = Tracker.Last; return float.IsNaN(f.Midi) || f.Rms < 0.002f ? -1 : (int)Math.Round(f.Midi); } }
        public float Level { get { float r = Tracker.Last.Rms; return r <= 0 ? 0 : Math.Max(0f, Math.Min(1f, (float)(20 * Math.Log10(r) + 60) / 50)); } }   // da -60 dB (vuoto) a -10 dB (pieno)
        public bool Silent { get { return Tracker.Samples > PitchTracker.Rate * 2 && Tracker.Peak < 0.00012f; } }   // meno di 4 su 32768: silenzio digitale, microfono spento o muto

        public void Dispose()
        {
            if (stop) return;
            stop = true;
            thread.Join(500);
            if (h == IntPtr.Zero) return;
            waveInReset(h);
            for (int i = 0; i < Buffers; i++)
            {
                waveInUnprepareHeader(h, hdrs[i], HdrSize);
                Marshal.FreeHGlobal(hdrs[i]);
                Marshal.FreeHGlobal(data[i]);
            }
            waveInClose(h);
            h = IntPtr.Zero;
        }
    }
}
