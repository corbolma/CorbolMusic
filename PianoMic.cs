// Microfono per il pianoforte acustico nella lezione.
// Non serve trascrivere tutto: la lezione sa quali note aspetta, quindi basta capire QUANDO arriva una nota nuova
// (attacco) e verificare QUALI note sono appena state suonate.
//  - Attacchi: flusso spettrale (finestra 1024, passo 256 a 22050 Hz) con soglia adattiva e cancello sul volume.
//  - Note: spettro "nuovo" (dopo l'attacco) meno spettro "vecchio" (prima): restano solo le note appena colpite, non
//    quelle che suonano ancora (pedale). Su quella differenza: somma delle armoniche per ogni tasto, si prende la più
//    forte, si tolgono le sue armoniche e si ripete (più note = accordo).
//  - Resolve: confronto con le note attese; un errore di ottava (armonica scambiata) vale come nota giusta, una nota
//    sbagliata si segnala solo se non si è sentita nessuna delle note attese (meglio non accusare a torto).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace CorbolMusic
{
    class PianoOnset
    {
        public long Sample;                                  // campione dell'attacco
        public double Ms;                                    // istante dell'attacco (orologio di chi chiama Feed)
        public List<Tuple<int, double>> Pitches = new List<Tuple<int, double>>();   // nota MIDI, forza relativa (1 = la più forte)
        public double[] New, Old;                            // spettri dopo e prima dell'attacco
        double maxSal = -1;

        // La nota è stata colpita adesso? Le sue prime armoniche (la 2a e la 3a per i bassi, la cui fondamentale si sente poco)
        // devono essere forti rispetto alla nota più forte e cresciute rispetto a prima dell'attacco. Solo le prime: con
        // quelle alte un accordo sbagliato le "tocca" per caso.
        public bool Struck(int midi, double minRel)
        {
            if (maxSal < 0) { maxSal = 1e-12; for (int p = 21; p <= 108; p++) maxSal = Math.Max(maxSal, PianoListener.Core(New, p)); }
            // armonica per armonica: quella che cresce non deve essere coperta da un'altra nota che suonava già
            foreach (var h in PianoListener.CoreHarmonics(midi))
            {
                double n = PianoListener.PeakAt(New, h.Item1) * h.Item2, o = PianoListener.PeakAt(Old, h.Item1) * h.Item2;
                if (n >= minRel * maxSal && n >= 1.4 * o) return true;
            }
            return false;
        }
    }

    class PianoListener
    {
        public const int Rate = 22050, FluxWin = 1024, Hop = 256, Win = 2048, FftN = 8192;
        const int Ring = 1 << 15;                            // ~1,5 s di audio
        readonly float[] ring = new float[Ring];
        long total, nextFrame;
        double lastNowMs;
        readonly double[] hannFlux = Hann(FluxWin), hannWin = Hann(Win);
        double[] prevLog, prevLog2;
        public static double Compress = 100, MinFlux = 13, FluxK = 1.6;   // regolazioni (le prove le cambiano)
        readonly List<double> fluxHist = new List<double>();
        readonly List<double> rmsHist = new List<double>();
        double pendFlux = -1, pendPrev = 0;                  // massimo locale in attesa del fotogramma dopo
        long pendSample;
        long lastOnset = long.MinValue / 2;
        readonly List<long> queue = new List<long>();        // attacchi in attesa di abbastanza campioni per l'analisi
        public event Action<PianoOnset> Onset;
        public static Action<string> Debug;                  // prove: valori degli attacchi

        static double[] Hann(int n) { var w = new double[n]; for (int i = 0; i < n; i++) w[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)); return w; }

        // Campioni nuovi; nowMs = istante in cui è arrivato l'ultimo
        public void Feed(float[] s, int n, double nowMs)
        {
            for (int i = 0; i < n; i++) ring[(total + i) & (Ring - 1)] = s[i];
            total += n;
            lastNowMs = nowMs;
            while (nextFrame + FluxWin <= total) { Frame(nextFrame); nextFrame += Hop; }
            // analisi: 20 ms dopo l'attacco parte la finestra "nuova" di Win campioni
            int settle = Rate / 50;
            for (int i = 0; i < queue.Count; )
            {
                long on = queue[i];
                if (on + settle + Win <= total) { queue.RemoveAt(i); Analyse(on); }
                else i++;
            }
        }

        public double SampleMs(long sample) { return lastNowMs - (total - sample) * 1000.0 / Rate; }

        float At(long i) { return i < 0 || i < total - Ring ? 0f : ring[i & (Ring - 1)]; }

        void Frame(long start)
        {
            var re = new double[FluxWin];
            var im = new double[FluxWin];
            double e = 0;
            for (int i = 0; i < FluxWin; i++) { double x = At(start + i); e += x * x; re[i] = x * hannFlux[i]; }
            double rms = Math.Sqrt(e / FluxWin);
            Fft(re, im);
            int hi = (int)(5000.0 * FluxWin / Rate);
            var lg = new double[hi];
            for (int k = 1; k < hi; k++) lg[k] = Math.Log(1 + Compress * Math.Sqrt(re[k] * re[k] + im[k] * im[k]));
            // SuperFlux: confronto con il massimo dei bin vicini di due fotogrammi prima, così il vibrato,
            // il chorus e le piccole oscillazioni di una nota che suona non sembrano attacchi
            double flux = 0;
            if (prevLog2 != null) for (int k = 2; k < hi - 1; k++) flux += Math.Max(0, lg[k] - Math.Max(prevLog2[k - 1], Math.Max(prevLog2[k], prevLog2[k + 1])));
            prevLog2 = prevLog;
            prevLog = lg;
            // soglia adattiva: mediana del flusso recente; volume minimo: sopra il rumore di fondo
            fluxHist.Add(flux); if (fluxHist.Count > 40) fluxHist.RemoveAt(0);
            rmsHist.Add(rms); if (rmsHist.Count > 400) rmsHist.RemoveAt(0);
            double med = fluxHist.OrderBy(x => x).ElementAt(fluxHist.Count / 2);
            double floor = rmsHist.Min();
            long center = start + FluxWin / 2;
            // un fotogramma di ritardo: il massimo si riconosce quando il successivo è più basso
            if (Debug != null && pendFlux > 3) Debug(SampleMs(pendSample).ToString("0") + "ms flux=" + pendFlux.ToString("0.0") + " med=" + med.ToString("0.0") + " rms=" + rms.ToString("0.0000") + " floor=" + floor.ToString("0.0000"));
            if (pendFlux >= 0)
            {
                bool peak = pendFlux > pendPrev && pendFlux >= flux;
                if (peak && pendFlux > med * FluxK + MinFlux * 0.3 && pendFlux > MinFlux && pendSample - lastOnset > Rate * 0.09)
                {
                    lastOnset = pendSample;
                    queue.Add(pendSample);
                }
                pendPrev = pendFlux;
            }
            // rumore di fondo = il volume più basso degli ultimi 4-5 s; con la musica che non si ferma mai è alto, quindi poco margine
            bool loud = rms > Math.Max(0.002, floor * 1.3);
            pendFlux = loud ? flux : 0;
            pendSample = center - Hop;
        }

        // ---------- note appena colpite ----------

        void Analyse(long on)
        {
            int settle = Rate / 50;
            var now = Spectrum(on + settle);
            var old = Spectrum(on - settle - Win);
            int n = now.Length;
            var d = new double[n];
            for (int k = 0; k < n; k++) d[k] = Math.Max(0, now[k] - 1.1 * old[k]);
            var o = new PianoOnset { Sample = on, Ms = SampleMs(on), New = now, Old = old };
            o.Pitches = Estimate(d);
            var h = Onset;
            if (h != null) h(o);
        }

        double[] Spectrum(long start)
        {
            var re = new double[FftN];
            var im = new double[FftN];
            for (int i = 0; i < Win; i++) re[i] = At(start + i) * hannWin[i];
            Fft(re, im);
            int hi = (int)(5500.0 * FftN / Rate);
            var m = new double[hi];
            for (int k = 0; k < hi; k++) m[k] = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
            return m;
        }

        static double Freq(int midi) { return 440 * Math.Pow(2, (midi - 69) / 12.0); }

        // Massimo dello spettro intorno a f (±2,5%, meno di mezzo semitono)
        public static double PeakAt(double[] d, double f)
        {
            double bin = (double)Rate / FftN;
            int a = Math.Max(1, (int)Math.Floor(f * 0.975 / bin)), b = Math.Min(d.Length - 1, (int)Math.Ceiling(f * 1.025 / bin));
            // solo un vero picco (massimo locale): il fianco di una nota vicina che entra nella finestra non conta
            // (con 2048 campioni ogni nota "sbava" di ±21 Hz, più di un semitono sotto il Do centrale)
            double m = 0;
            for (int k = Math.Max(1, a); k <= b && k + 1 < d.Length; k++)
                if (d[k] > m && d[k] >= d[k - 1] && d[k] >= d[k + 1]) m = d[k];
            return m;
        }

        // Prime armoniche di una nota (frequenza, peso): per i bassi la 2a e la 3a, la fondamentale si sente poco
        public static Tuple<double, double>[] CoreHarmonics(int midi)
        {
            double f0 = Freq(midi);
            return f0 < 110 ? new[] { Tuple.Create(f0 * 2, 1.0), Tuple.Create(f0 * 3, 1.0) } : new[] { Tuple.Create(f0, 1.0), Tuple.Create(f0 * 2, 0.8) };
        }

        public static double Core(double[] d, int midi)
        {
            double m = 0;
            foreach (var h in CoreHarmonics(midi)) m = Math.Max(m, PeakAt(d, h.Item1) * h.Item2);
            return m;
        }

        public static double Salience(double[] d, int midi)
        {
            double f0 = Freq(midi), s = 0;
            int hmax = Math.Min(10, (int)(5000 / f0));
            for (int h = 1; h <= hmax; h++) s += PeakAt(d, f0 * h) / Math.Pow(h, 0.6);
            return s;
        }

        // Note più forti nella differenza di spettro, dalla più forte; si ferma sotto il 30% della prima
        static List<Tuple<int, double>> Estimate(double[] d)
        {
            var res = new List<Tuple<int, double>>();
            double first = 0, total = 0;
            for (int k = 0; k < d.Length; k++) total += d[k];
            if (total <= 1e-9) return res;
            for (int iter = 0; iter < 6; iter++)
            {
                int best = -1;
                double bs = 0;
                for (int p = 21; p <= 108; p++)
                {
                    if (res.Any(r => r.Item1 == p)) continue;
                    double s = Salience(d, p);
                    if (s > bs) { bs = s; best = p; }
                }
                if (best < 0) break;
                if (iter == 0)
                {
                    first = bs;
                    // la nota più forte deve emergere dal resto (non un rumore largo)
                    double mean = total / d.Length;
                    if (PeakAt(d, Freq(best)) < mean * 6 && PeakAt(d, Freq(best) * 2) < mean * 6) break;
                }
                else if (bs < first * 0.3) break;
                res.Add(Tuple.Create(best, bs / first));
                // via le sue armoniche (non del tutto: un'altra nota dell'accordo può averne in comune)
                double f0 = Freq(best), binW = (double)Rate / FftN;
                for (int h = 1; h <= 12 && f0 * h < 5400; h++)
                {
                    int a = Math.Max(0, (int)(f0 * h * 0.975 / binW)), b = Math.Min(d.Length - 1, (int)(f0 * h * 1.025 / binW) + 1);
                    for (int k = a; k <= b; k++) d[k] *= 0.15;
                }
            }
            return res;
        }

        // Note da "premere" per la lezione: quelle attese che si sentono (anche un'ottava sopra o sotto), oppure la nota
        // sbagliata più forte se non si sente nessuna di quelle attese
        // Con più passi possibili: le note del primo passo di cui si sente qualcosa; se non si sente nessun passo, la nota sbagliata
        public static List<int> Resolve(PianoOnset o, List<HashSet<int>> steps) { int c; return Resolve(o, steps, out c, null); }

        // chosen: indice in "steps" del passo riconosciuto (-1 se nessuno). Il primo passo basta riconoscerlo in parte, per gli
        // altri ci vuole l'accordo intero; tra quelli riconosciuti vale il primo, o con timeCost quello più vicino nel tempo.
        public static List<int> Resolve(PianoOnset o, List<HashSet<int>> steps, out int chosen, Func<int, double> timeCost)
        {
            bool partial = false;
            chosen = -1;
            List<int> best = null;
            for (int i = 0; i < steps.Count; i++)
            {
                var keys = Present(o, steps[i]);
                if (keys.Count > 0 && (i == 0 || keys.Count == steps[i].Count))
                {
                    if (best == null || (timeCost != null && timeCost(i) < timeCost(chosen))) { best = keys; chosen = i; }
                    if (timeCost == null) break;
                }
                else if (keys.Count > 0) partial = true;
            }
            if (best != null) return best;
            // qualcosa di un passo più avanti, ma non tutto: non si sa, meglio non fare niente
            return partial ? new List<int>() : Wrong(o, steps.SelectMany(s => s).Distinct().ToList());
        }

        static List<int> Present(PianoOnset o, ICollection<int> expected)
        {
            var keys = new List<int>();
            foreach (int e in expected)
                if (o.Struck(e, 0.2) || (!expected.Contains(e + 12) && o.Struck(e + 12, 0.35)) || (!expected.Contains(e - 12) && o.Struck(e - 12, 0.35))) keys.Add(e);
            return keys;
        }

        public static List<int> Resolve(PianoOnset o, ICollection<int> expected)
        {
            var heard = o.Pitches;
            var keys = new List<int>();
            foreach (int e in expected)
            {
                bool found = o.Struck(e, 0.2)
                          || ((!expected.Contains(e + 12) && o.Struck(e + 12, 0.35)) || (!expected.Contains(e - 12) && o.Struck(e - 12, 0.35)));
                if (found) keys.Add(e);
            }
            return keys.Count > 0 ? keys : Wrong(o, expected);
        }

        // La nota sbagliata più forte (non un'armonica di una nota attesa: ottava, dodicesima), o niente
        static List<int> Wrong(PianoOnset o, ICollection<int> expected)
        {
            var heard = o.Pitches;
            var keys = new List<int>();
            {
                var wrong = heard.Where(h => h.Item2 >= 0.6 && !expected.Any(e => { int iv = h.Item1 - e; return iv == 12 || iv == -12 || iv == 19 || iv == 24 || iv == -19; }))
                                 .OrderByDescending(h => h.Item2).FirstOrDefault();
                if (wrong != null) keys.Add(wrong.Item1);
            }
            return keys;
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
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi;
                        re[a] += xr; im[a] += xi;
                        double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                    }
                }
            }
        }

        // Audio di prova: le note della lezione suonate dal SoundFont (pianoforte) mezzo secondo dopo l'inizio; con wrongNotes un passo
        // ogni 9 mezzo tono sopra (in wrongStep), con accomp anche le altre voci, con noise rumore ed eco di una stanza
        public static float[] RenderTest(LessonEngine eng, string sf2, bool wrongNotes, bool withAccomp, bool noise, Func<string, int, float[]> wavMono, HashSet<int> wrongStep)
        {
            var ev = new List<MidiEv>();
            for (int ch = 0; ch < 16; ch++) ev.Add(new MidiEv(0, 0xC0 | ch, 0, 0));
                        for (int i = 0; i < eng.Steps.Count; i++)
            {
                var s = eng.Steps[i];
                bool wrong = wrongNotes && i % 9 == 4;
                if (wrong) wrongStep.Add(i);
                double on = 500 + eng.L(s.Ms);
                foreach (var n in s.Notes)
                {
                    int p = n.Pitch + (wrong ? 1 : 0);
                    ev.Add(new MidiEv(on, 0x90, p, 70 + (i * 7) % 30));
                    ev.Add(new MidiEv(Math.Max(on + 60, 500 + eng.L(Math.Min(n.EndMs, eng.EndMs)) - 10), 0x80, p, 0));
                }
            }
            if (withAccomp)
                foreach (var n in eng.Accomp)
                {
                    ev.Add(new MidiEv(500 + eng.L(n.Ms), 0x91, n.Pitch, 55));
                    ev.Add(new MidiEv(500 + eng.L(n.EndMs) - 10, 0x81, n.Pitch, 0));
                }
            ev = ev.OrderBy(e => e.Ms).ThenBy(e => (e.Status & 0xF0) == 0x80 ? 0 : 1).ToList();
            string wav = Path.Combine(Path.GetTempPath(), "corbolmusic-pianotest.wav");
            AudioEngine.RenderWav(wav, sf2, ev.ToArray(), 500 + eng.LengthMs, null, CancellationToken.None);
            var x = wavMono(wav, Rate);
            try { File.Delete(wav); } catch { }
            if (noise)
            {
                var rnd = new Random(3);
                double peak = x.Max(v => Math.Abs(v));
                for (int i = 0; i < x.Length; i++) x[i] += (float)((rnd.NextDouble() * 2 - 1) * peak * 0.01);
                // eco di una stanza: due riflessioni
                for (int i = x.Length - 1; i >= 0; i--) { if (i >= 600) x[i] += 0.35f * x[i - 600]; if (i >= 1500) x[i] += 0.2f * x[i - 1500]; }
            }
            return x;
        }

        // ---------- prova da riga di comando ----------

        // /pianotest brano.abc [voce] [accomp] [noise]: suona la voce con il SoundFont (pianoforte), con una nota sbagliata ogni
        // 9 passi, la fa "sentire" al riconoscitore e misura attacchi trovati, accordi riconosciuti e note sbagliate segnalate
        public static int CliTest(Tune t, string[] args, Func<string, int, float[]> wavMono)
        {
            string sf2 = Sound.ActiveSoundFont ?? (Sound.GmInstalled ? Sound.GmPath : null);
            if (sf2 == null) { Console.WriteLine("no SoundFont"); return 2; }
            var tl = Timeline.Build(t);
            int vi = 0;
            if (args.Length > 2) int.TryParse(args[2], out vi);
            bool withAccomp = args.Contains("accomp"), noise = args.Contains("noise"), clean = args.Contains("clean");
            var student = new HashSet<Voice> { t.Voices[Math.Max(0, Math.Min(t.Voices.Count - 1, vi))] };
            var eng = new LessonEngine(t, tl, student, 0, t.MeasureCount - 1, 0.8, true);
            var wrongStep = new HashSet<int>();
            var x = RenderTest(eng, sf2, !clean, withAccomp, noise, wavMono, wrongStep);
            if (args.Contains("debug")) Debug = m => Console.WriteLine("    " + m);
            foreach (var a in args)
            {
                double v;
                if (a.StartsWith("c=") && double.TryParse(a.Substring(2), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) Compress = v;
                if (a.StartsWith("m=") && double.TryParse(a.Substring(2), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) MinFlux = v;
                if (a.StartsWith("k=") && double.TryParse(a.Substring(2), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) FluxK = v;
            }
            var pl = new PianoListener();
            var onsets = new List<PianoOnset>();
            pl.Onset += o => onsets.Add(o);
            var buf = new float[1024];
            for (int i = 0; i < x.Length; i += 1024)
            {
                int n = Math.Min(1024, x.Length - i);
                Array.Copy(x, i, buf, 0, n);
                pl.Feed(buf, n, (i + n) * 1000.0 / Rate);
            }
            // confronto con i passi
            int found = 0, chordOk = 0, chordPart = 0, wrongSeen = 0, falseWrong = 0, okSteps = 0;
            double timeErr = 0;
            var used = new HashSet<PianoOnset>();
            for (int i = 0; i < eng.Steps.Count; i++)
            {
                var s = eng.Steps[i];
                double t0 = 500 + eng.L(s.Ms);
                var o = onsets.Where(q => !used.Contains(q) && Math.Abs(q.Ms - t0) <= 90).OrderBy(q => Math.Abs(q.Ms - t0)).FirstOrDefault();
                if (o == null) { if (args.Contains("v")) Console.WriteLine("  step " + i + " at " + t0.ToString("0") + " NOT FOUND"); continue; }
                used.Add(o);
                found++;
                timeErr += Math.Abs(o.Ms - t0);
                var keys = Resolve(o, s.Pitches);
                if (wrongStep.Contains(i)) { if (keys.Count > 0 && !keys.Any(k => s.Pitches.Contains(k))) wrongSeen++; }
                else
                {
                    okSteps++;
                    int got = keys.Count(k => s.Pitches.Contains(k));
                    if (got == s.Pitches.Count) chordOk++; else if (got > 0) chordPart++;
                    if (keys.Any(k => !s.Pitches.Contains(k))) falseWrong++;
                }
                if (args.Contains("v")) Console.WriteLine("  step " + i + (wrongStep.Contains(i) ? " (wrong)" : "") + " exp " + string.Join(",", s.Pitches.OrderBy(p => p)) + " heard " + string.Join(",", o.Pitches.Select(p => p.Item1 + ":" + p.Item2.ToString("0.00", CultureInfo.InvariantCulture))) + " -> " + string.Join(",", keys));
            }
            int extra = onsets.Count - used.Count;
            Console.WriteLine("steps=" + eng.Steps.Count + " onsets=" + onsets.Count + " found=" + found + " (" + (100 * found / Math.Max(1, eng.Steps.Count)) + "%) avgTimeErr=" + (timeErr / Math.Max(1, found)).ToString("0") + "ms extraOnsets=" + extra);
            // lezione guidata solo dall'audio: "Ti aspetta" (se resta bloccato si va avanti a mano e si conta) e "Ti segue"
            var ord = onsets.OrderBy(o => o.Ms).ToList();
            var w = new LessonEngine(t, tl, student, 0, t.MeasureCount - 1, 0.8, true);
            w.Reset(0);
            int stuck = 0, early = 0;
            foreach (var o in ord)
            {
                double t0 = 500 + w.L(w.PassDone ? 0 : w.Steps[w.Current].Ms);
                // il passo atteso doveva arrivare prima di questo attacco e non è arrivato: bloccato, si sblocca a mano
                while (!w.PassDone && 500 + w.L(w.Steps[w.Current].Ms) < o.Ms - 150)
                {
                    stuck++;
                    bool adv0;
                    foreach (int p in w.Steps[w.Current].Pitches.ToList()) w.PressWait(p, o.Ms, out adv0);
                }
                if (w.PassDone) break;
                int cur = w.Current;
                foreach (int k in Resolve(o, w.Listening(0)))
                {
                    bool adv;
                    w.PressWait(k, o.Ms, out adv);
                    if (adv && o.Ms < 500 + w.L(w.Steps[cur].Ms) - 150) early++;   // avanzato da un attacco che non era quello del passo
                    if (adv) break;
                }
            }
            var f = new LessonEngine(t, tl, student, 0, t.MeasureCount - 1, 0.8, false, true);
            f.Reset(0);
            f.StartFollow(0, 0);
            int fWrongTime = 0;
            foreach (var o in ord)
            {
                List<int> stepIdx;
                var cand = f.Listening(o.Ms, out stepIdx);
                int chosen;
                var ks = Resolve(o, cand, out chosen, f.FollowTimeCost(o.Ms));
                foreach (int k in ks)
                {
                    bool rs;
                    var fr = f.PressFollow(k, o.Ms, out rs, chosen >= 0 ? stepIdx[chosen] : -1);
                    if (args.Contains("vf")) Console.WriteLine("  onset " + o.Ms.ToString("0") + " key " + k + " -> " + fr + (rs ? " reached step " + (f.Current - 1) + " at " + (500 + f.L(f.Steps[f.Current - 1].Ms)).ToString("0") : "") + " rate=" + f.Rate.ToString("0.00", CultureInfo.InvariantCulture));
                    if (rs && Math.Abs(500 + f.L(f.Steps[f.Current - 1].Ms) - o.Ms) > 150) fWrongTime++;
                }
            }
            int reachedN = f.Steps.Count(s => s.ReachedAt >= 0);
            Console.WriteLine("lesson wait: stuck=" + stuck + " advancedEarly=" + early + " done=" + w.PassDone + " | follow: reached=" + reachedN + "/" + f.Steps.Count + " wrongTime=" + fWrongTime + " rate=" + f.Rate.ToString("0.00", CultureInfo.InvariantCulture) + " (0.80)");
            Console.WriteLine("right steps: " + okSteps + " full=" + chordOk + " (" + (100 * chordOk / Math.Max(1, okSteps)) + "%) partial=" + chordPart + " falseWrong=" + falseWrong + " | wrong steps: " + wrongStep.Count + " detected=" + wrongSeen);
            return 0;
        }
    }
}
