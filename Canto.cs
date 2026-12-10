// Voci che cantano: le righe w: cantate da una voce di Windows (SAPI), senza librerie esterne.
// 1. la voce di Windows legge il testo e dice quando inizia ogni fonema
// 2. un vocoder (inviluppo spettrale + impulsi) rifà la voce con l'altezza e la durata delle note:
//    la vocale parte sul tempo e si allunga, le consonanti stanno subito prima della nota
// 3. il motore audio (Audio.cs) mescola il risultato con il SoundFont, in ascolto e nel WAV
// Il cantato è calcolato una volta e tenuto in memoria finché note e testo non cambiano.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;

namespace CorbolMusic
{
    // Una voce del brano che canta
    class Sung
    {
        public Voice Voice;
        public List<Canto.Syl> Syls;
        public string Key, Error;
        public float[] L, R;                 // audio pronto, a 22050 Hz
        public volatile float Gain = 1;
        public readonly HashSet<NoteEvent> Replaced = new HashSet<NoteEvent>();   // note che lo strumento non suona più
        public bool Ready { get { return L != null || Error != null; } }
        public void SetVolume(int cc7) { Gain = (float)Math.Pow(cc7 / (double)Voice.DefaultVolume, 2); }
    }

    static class Canto
    {
        const int Rate = 22050, N = 1024, H = N / 2;
        const double FrameMs = 5;
        const float Level = 0.7f;   // davanti agli strumenti, senza coprirli

        class Phone { public string P; public double T, End, Dur; public int Word; public bool Sil, Vowel; }
        internal class Syl
        {
            public string Text; public bool More;                 // More: la parola continua
            public List<NoteEvent> Notes = new List<NoteEvent>();
            public double On0, V0, V1, Coda1;                     // ms nel parlato: inizio consonanti, vocale, fine coda
            public bool HasCoda { get { return Coda1 > V1 + 1; } }
        }
        const string Vowels = "aeiouyɛɔæɑɒʌəɜɪʊøœɐɨʉɚɝɵɤɯ";

        class Seg { public double A, B, Sa, Sb; }                 // uscita [A,B] ms <- parlato [Sa,Sb] ms

        // ---------- uso dall'app ----------

        public static bool Enabled { get { return Settings.Get("sound.sing", true); } set { Settings.Set("sound.sing", value); } }

        // Voce scelta; "" = automatica, nella lingua dell'interfaccia
        public static string VoiceSetting { get { return Settings.Get("sound.singer", ""); } set { Settings.Set("sound.singer", value); } }

        public static List<VoiceInfo> Voices()
        {
            // alcune voci compaiono nell'elenco ma non si possono usare
            try
            {
                using (var sp = new SpeechSynthesizer())
                    return sp.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo).ToList()
                        .Where(v => { try { sp.SelectVoice(v.Name); return true; } catch { return false; } }).ToList();
            }
            catch { return new List<VoiceInfo>(); }
        }

        static string PickVoice(List<VoiceInfo> all)
        {
            if (all.Any(v => v.Name == VoiceSetting)) return VoiceSetting;
            var a = all.FirstOrDefault(v => v.Culture.TwoLetterISOLanguageName == L.Code) ?? all.FirstOrDefault();
            return a == null ? null : a.Name;
        }

        class Rendered { public float[] L, R; public string Error; }
        static readonly Dictionary<string, Rendered> cache = new Dictionary<string, Rendered>();
        static readonly List<string> recent = new List<string>();
        const int MaxCached = 6;

        // Le parti da cantare del brano (svelto); lista vuota se non c'è testo o il canto è spento
        public static List<Sung> Plan(Timeline tl)
        {
            var res = new List<Sung>();
            if (!Enabled) return res;
            foreach (var v in tl.Voices.Where(x => !x.Drums && x.Measures.Any(m => m.Elems.Any(e => e.Lyrics.Any(l => l != null && l.Text.Any(char.IsLetter))))))
            {
                var p = new Sung { Voice = v, Syls = Syllables(tl, v) };
                if (p.Syls.Count == 0) continue;
                var sb = new StringBuilder(VoiceSetting + "|" + L.Code + "|" + tl.TotalMs.ToString("0"));
                foreach (var s in p.Syls)
                {
                    sb.Append('|').Append(s.Text).Append(s.More ? "-" : "");
                    foreach (var n in s.Notes) sb.Append(' ').Append((int)n.Ms).Append(',').Append((int)n.EndMs).Append(',').Append(n.Pitch).Append(',').Append(n.Velocity);
                }
                p.Key = sb.ToString();
                // il coro lascia il posto alla voce che canta; gli altri strumenti la raddoppiano
                bool choir = (v.Program >= 52 && v.Program <= 54) || v.Program == 85 || v.Program == 91;
                if (choir) foreach (var n in p.Syls.SelectMany(s => s.Notes)) if (n.Elem.Notes.Count == 1) p.Replaced.Add(n);
                p.SetVolume(v.Volume);
                lock (cache) Load(p);
                res.Add(p);
            }
            return res;
        }

        static bool Load(Sung p)
        {
            Rendered r;
            if (!cache.TryGetValue(p.Key, out r)) return false;
            p.L = r.L; p.R = r.R; p.Error = r.Error;
            recent.Remove(p.Key); recent.Add(p.Key);
            return true;
        }

        static readonly object working = new object();

        // Calcola quello che manca (qualche secondo: non sul thread della finestra). In caso d'errore resta Sung.Error.
        public static void Prepare(List<Sung> parts, double totalMs)
        {
            lock (working)
                foreach (var p in parts.Where(x => !x.Ready))
                {
                    lock (cache) if (Load(p)) continue;
                    var r = new Rendered();
                    try
                    {
                        string name = PickVoice(Voices());
                        if (name == null) throw new Exception(L.T("in Windows non c'è nessuna voce installata", "no voice is installed in Windows"));
                        var pcm = Speak(p.Syls, name);
                        var dry = Sing(pcm, p.Syls, totalMs);
                        r.L = Wet(dry, 0); r.R = Wet(dry, 12);
                    }
                    catch (Exception ex) { r.L = r.R = null; r.Error = ex.Message; }
                    lock (cache)
                    {
                        cache[p.Key] = r;
                        Load(p);
                        while (recent.Count > MaxCached) { cache.Remove(recent[0]); recent.RemoveAt(0); }
                    }
                }
        }

        // Aggiunge la voce a left/right: fromMs è il punto del brano del campione "off"
        public static void Mix(Sung p, float[] left, float[] right, int off, int n, double fromMs, int rate, float[] fade)
        {
            float[] l = p.L, r = p.R;
            if (l == null) return;
            float g = p.Gain;
            double q = fromMs * Rate / 1000, step = (double)Rate / rate;
            for (int i = 0; i < n; i++, q += step)
            {
                int k = (int)Math.Floor(q);
                if (k < 0) continue;
                if (k + 1 >= l.Length) break;
                float f = (float)(q - k), a = fade == null ? g : g * fade[i];
                left[off + i] += (l[k] + (l[k + 1] - l[k]) * f) * a;
                right[off + i] += (r[k] + (r[k + 1] - r[k]) * f) * a;
            }
        }

        // ---------- testo ----------

        // Le note della voce nell'ordine di esecuzione, raggruppate per sillaba; ad ogni ripetizione la strofa dopo
        static List<Syl> Syllables(Timeline tl, Voice v)
        {
            var res = new List<Syl>();
            var seen = new Dictionary<Elem, int>();
            foreach (var n in tl.Notes.Where(x => x.Elem.Voice == v).GroupBy(x => x.Tick).OrderBy(g => g.Key).Select(g => g.OrderBy(x => x.Pitch).Last()))
            {
                int k; seen.TryGetValue(n.Elem, out k); seen[n.Elem] = k + 1;
                var ls = n.Elem.Lyrics;
                var ly = ls.Count > 0 ? ls[Math.Min(k, ls.Count - 1)] : null;
                if (ly != null && ly.Text.Any(char.IsLetter)) res.Add(new Syl { Text = ly.Text, More = ly.Hyphen });
                else
                {
                    // senza sillaba: si tiene quella di prima, ma solo finché non c'è una pausa
                    if (res.Count == 0 || n.Ms - res[res.Count - 1].Notes.Last().EndMs > 30) continue;
                    if (ly != null && ly.HyphenBefore) res[res.Count - 1].More = ly.Hyphen;
                }
                res[res.Count - 1].Notes.Add(n);
            }
            return res;
        }

        // ---------- parlato ----------

        static float[] Speak(List<Syl> syls, string voiceName)
        {
            // parole = gruppi di sillabe; la punteggiatura diventa virgola, così nessuna finale si spegne da punto fermo
            var words = new List<List<Syl>>();
            bool more = false;
            foreach (var s in syls) { if (more) words[words.Count - 1].Add(s); else words.Add(new List<Syl> { s }); more = s.More; }
            var sbText = new StringBuilder();
            var starts = new List<int>();
            for (int w = 0; w < words.Count; w++)
            {
                string t = string.Concat(words[w].Select(s => s.Text)).Replace('~', ' ').Replace('\u00a0', ' ');
                string bare = new string(t.Where(c => char.IsLetterOrDigit(c) || c == '\'' || c == '’' || c == ' ').ToArray()).Trim();
                if (bare.Length > 1 && bare == bare.ToUpper()) bare = bare.ToLower();   // altrimenti lo compita
                bool punct = t.Length > 0 && "?!.,;:".IndexOf(t[t.Length - 1]) >= 0;
                bool rest = w + 1 < words.Count && words[w + 1][0].Notes[0].Ms - words[w].Last().Notes.Last().EndMs > 30;
                starts.Add(sbText.Length);
                sbText.Append(bare).Append(punct || rest ? ", " : " ");
            }
            string text = sbText.ToString().TrimEnd();

            var phones = new List<Phone>();
            int word = -1, at = 0;
            var ms = new MemoryStream();
            using (var sp = new SpeechSynthesizer())
            using (var done = new ManualResetEvent(false))
            {
                Exception error = null;
                sp.SelectVoice(voiceName);
                sp.Rate = -3;
                sp.SpeakProgress += (o, e) =>
                {
                    int k = text.IndexOf(e.Text, at, StringComparison.OrdinalIgnoreCase);
                    if (k < 0) { word = Math.Min(word + 1, words.Count - 1); return; }
                    at = k + e.Text.Length;
                    word = starts.FindLastIndex(x => x <= k);
                };
                sp.PhonemeReached += (o, e) =>
                {
                    bool sil = e.Phoneme.Length == 0 || e.Phoneme[0] < 32;
                    bool vow = !sil && Vowels.IndexOf(e.Phoneme[0]) >= 0;
                    phones.Add(new Phone { P = e.Phoneme, T = e.AudioPosition.TotalMilliseconds, Dur = e.Duration.TotalMilliseconds, Word = word, Sil = sil, Vowel = vow });
                };
                sp.SpeakCompleted += (o, e) => { error = e.Error; done.Set(); };
                sp.SetOutputToAudioStream(ms, new SpeechAudioFormatInfo(Rate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
                sp.SpeakAsync(text);
                if (!done.WaitOne(120000)) throw new Exception(L.T("la voce di Windows non risponde", "the Windows voice does not answer"));
                if (error != null) throw error;
                sp.SetOutputToNull();
            }
            var raw = ms.ToArray();
            var pcm = new float[raw.Length / 2];
            for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(raw, i * 2) / 32768f;
            if (phones.Count == 0) throw new Exception(L.F("la voce \"{0}\" non può cantare: scegline un'altra in ⋯ → Suono", "the voice \"{0}\" cannot sing: choose another one in ⋯ → Sound", voiceName));

            // alcune voci danno le posizioni come se l'audio fosse a 16 kHz: vale la scala che torna con le durate
            Func<double, double> misfit = k => Enumerable.Range(0, phones.Count - 1).Where(i => !phones[i].Sil)
                .Select(i => Math.Abs((phones[i + 1].T - phones[i].T) * k - phones[i].Dur)).OrderBy(x => x).Skip(phones.Count / 3).FirstOrDefault();
            double scale = misfit(16000.0 / Rate) < misfit(1) ? 16000.0 / Rate : 1;
            foreach (var p in phones) p.T *= scale;
            for (int i = 0; i < phones.Count; i++) phones[i].End = i + 1 < phones.Count ? phones[i + 1].T : pcm.Length * 1000.0 / Rate;

            Syl before = null;
            for (int w = 0; w < words.Count; w++)
            {
                // nuclei vocalici della parola: uno per sillaba (i dittonghi si uniscono)
                var nuc = new List<int[]>();
                for (int i = 0; i < phones.Count; i++) if (phones[i].Word == w && phones[i].Vowel) nuc.Add(new[] { i, i });
                while (nuc.Count > words[w].Count)
                {
                    int best = Enumerable.Range(0, nuc.Count - 1).OrderBy(i => nuc[i + 1][0] - nuc[i][1]).First();
                    nuc[best][1] = nuc[best + 1][1]; nuc.RemoveAt(best + 1);
                }
                // parola senza vocali (o non letta): vale come vocale tutto quello che c'è, o la sillaba di prima
                if (nuc.Count == 0)
                {
                    int f = phones.FindIndex(x => x.Word == w && !x.Sil), g = phones.FindLastIndex(x => x.Word == w && !x.Sil);
                    if (f < 0)
                    {
                        if (before == null) throw new Exception(L.F("parola non pronunciata: {0}", "word not spoken: {0}", string.Concat(words[w].Select(x => x.Text))));
                        foreach (var x in words[w]) { x.V0 = x.On0 = before.V0; x.V1 = x.Coda1 = before.V1; }
                        continue;
                    }
                    nuc.Add(new[] { f, g });
                }
                for (int k = 0; k < words[w].Count; k++)
                {
                    var s = words[w][k];
                    if (k >= nuc.Count)
                    {
                        // più sillabe che vocali: si ripete l'ultima
                        s.V0 = s.On0 = before.V0; s.V1 = before.V1; s.Coda1 = before.Coda1; before.Coda1 = before.V1;
                        before = s;
                        continue;
                    }
                    int a = nuc[k][0], b = nuc[k][1];
                    s.V0 = phones[a].T; s.V1 = phones[b].End;
                    int c = a; while (c > 0 && !phones[c - 1].Sil && !phones[c - 1].Vowel) c--;
                    s.On0 = phones[c].T;
                    int d = b; while (d + 1 < phones.Count && !phones[d + 1].Sil && !phones[d + 1].Vowel) d++;
                    // coda solo prima di un silenzio: altrimenti quelle consonanti sono già l'attacco della sillaba dopo
                    s.Coda1 = d + 1 >= phones.Count || phones[d + 1].Sil ? phones[d].End : s.V1;
                    before = s;
                }
            }
            return pcm;
        }

        // ---------- canto ----------

        static float[] Sing(float[] pcm, List<Syl> syls, double totalMs)
        {
            // dal parlato alle note
            var segs = new List<Seg>();
            double free = 0;   // fin dove l'uscita è già occupata
            for (int i = 0; i < syls.Count; i++)
            {
                var s = syls[i];
                var next = i + 1 < syls.Count ? syls[i + 1] : null;
                double start = s.Notes[0].Ms, end = s.Notes[s.Notes.Count - 1].EndMs;
                bool legato = next != null && next.Notes[0].Ms - end < 30;
                double pre = s.V0 - s.On0;
                if ((i == 0 || syls[i - 1].Notes.Last().EndMs < start - 30) && pre > 0)
                {
                    // se prima non c'è posto (inizio del brano) la consonante ruba un po' alla nota
                    double a = Math.Max(free, start - pre), b = Math.Max(start, a + Math.Min(pre * 0.8, (end - start) * 0.4));
                    segs.Add(new Seg { A = a, B = b, Sa = s.On0, Sb = s.V0 });
                    start = b;
                }

                double coda = s.Coda1 - s.V1, onset = legato ? next.V0 - next.On0 : 0;
                if (!legato) end -= 25;
                double k = Math.Min(1, (end - start) * 0.5 / Math.Max(1, coda + onset));   // nota corta: consonanti più rapide
                double vEnd = end - (coda + onset) * k;

                // vocale: inizio e fine a velocità naturale, il centro allungato
                double v0 = s.V0, v1 = s.HasCoda || legato ? s.V1 : s.V1 - 0.2 * (s.V1 - s.V0), len = v1 - v0, dur = vEnd - start;
                if (dur > len)
                {
                    double h = 0.42 * len;
                    segs.Add(new Seg { A = start, B = start + h, Sa = v0, Sb = v0 + h });
                    segs.Add(new Seg { A = start + h, B = vEnd - h, Sa = v0 + h, Sb = v1 - h });
                    segs.Add(new Seg { A = vEnd - h, B = vEnd, Sa = v1 - h, Sb = v1 });
                }
                else segs.Add(new Seg { A = start, B = vEnd, Sa = v0, Sb = v1 });
                double t = vEnd;
                if (coda > 0) { segs.Add(new Seg { A = t, B = t + coda * k, Sa = s.V1, Sb = s.Coda1 }); t += coda * k; }
                if (onset > 0) segs.Add(new Seg { A = t, B = end, Sa = next.On0, Sb = next.V0 });
                free = end + 30;
            }

            var an = new Analysis(pcm);
            int total = (int)((totalMs + 1500) * Rate / 1000);
            var voc = new float[total + 4 * N];
            var res = new float[total];

            // livello: tutte le vocali allo stesso volume, con un po' di dinamica scritta
            var gT = new List<double>(); var gV = new List<double>();
            foreach (var s in syls)
            {
                double e = 1e-9; int c = 0;
                for (int i = (int)(s.V0 * Rate / 1000); i < (int)(s.V1 * Rate / 1000) && i < pcm.Length; i++) { e += pcm[i] * pcm[i]; c++; }
                gT.Add(s.Notes[0].Ms); gV.Add(0.12 / Math.Sqrt(e / Math.Max(1, c)) * Math.Pow(s.Notes[0].Velocity / 80.0, 0.6));
            }
            Func<double, double> gain = t => Interp(gT, gV, t);

            var notes = syls.SelectMany(s => s.Notes).ToList();
            var rnd = new Random(7);
            int si = 0;
            Func<double, Seg> seg = t => { while (si > 0 && segs[si].A > t) si--; while (si + 1 < segs.Count && segs[si].B <= t) si++; return t >= segs[si].A && t < segs[si].B ? segs[si] : null; };
            // dentro la vocale allungata la voce non si spegne mai
            Func<double, double, double> vo = (t, u) => { var g = seg(t); return g != null && g.B - g.A > 1.05 * (g.Sb - g.Sa) ? 1 : an.Voicing(u); };
            Func<double, double> src = t => { var g = seg(t); return g == null ? -1 : g.Sa + (t - g.A) / Math.Max(0.01, g.B - g.A) * (g.Sb - g.Sa); };

            // 1) parte sonora: un impulso filtrato per ogni periodo
            double pos = 0, drift = 0;
            var re = new double[N]; var im = new double[N]; var sp = new double[H + 1]; var tmp = new double[H + 1];
            var nr = new double[N]; var ni = new double[N];
            while (pos < total)
            {
                double t = pos * 1000 / Rate, u = src(t);
                drift = drift * 0.985 + (rnd.NextDouble() - 0.5) * 0.012;
                double midi = PitchAt(notes, t) + drift;
                double T0 = Rate / (440 * Math.Pow(2, (midi - 69) / 12));
                if (u >= 0)
                {
                    double voiced = vo(t, u);
                    if (voiced > 0.01)
                    {
                        Array.Clear(sp, 0, sp.Length);
                        int cnt = 0;
                        foreach (double off in new[] { -10.0, -5, 0, 5, 10 })   // sfuma i salti fra un pezzo di parlato e l'altro
                        {
                            double uu = src(t + off);
                            if (uu < 0) continue;
                            an.Spectrum(uu, tmp);
                            for (int b = 0; b <= H; b++) sp[b] += tmp[b];
                            cnt++;
                        }
                        for (int b = 0; b <= H; b++) sp[b] /= 2.0 * cnt;   // log potenza -> log ampiezza
                        MinPhase(sp, re, im);
                        int p0 = (int)pos; double frac = pos - p0;
                        int tn = Math.Max(1, (int)Math.Round(T0));
                        Array.Clear(nr, 0, N); Array.Clear(ni, 0, N);
                        for (int j = 0; j < tn && j < H; j++) nr[j] = Gauss(rnd);
                        Fft(nr, ni, false);
                        double amp = Math.Sqrt(T0) * gain(t) * voiced * (1 + 0.04 * (rnd.NextDouble() - 0.5));
                        for (int b = 0; b <= H; b++)
                        {
                            double f = b * (double)Rate / N;
                            double ap = 0.05 + 0.5 * Math.Max(0, Math.Min(1, (f - 2500) / 5500));   // soffio sulle alte
                            double ph = -2 * Math.PI * b * frac / N, pk = Math.Sqrt(1 - ap * ap) * Math.Sqrt(T0);
                            double er = (pk * Math.Cos(ph) + ap * nr[b]) , ei = (pk * Math.Sin(ph) + ap * ni[b]);
                            double g = amp / Math.Sqrt(T0);
                            double xr = (re[b] * er - im[b] * ei) * g, xi = (re[b] * ei + im[b] * er) * g;
                            if (b == 0 || b == H) xi = 0;
                            if (f < 60) { xr = 0; xi = 0; }
                            re[b] = xr; im[b] = xi;
                            if (b > 0 && b < H) { re[N - b] = xr; im[N - b] = -xi; }
                        }
                        Fft(re, im, true);
                        for (int j = 0; j < N; j++) voc[p0 + j] += (float)re[j];
                    }
                }
                pos += T0;
            }

            // 2) consonanti sorde: il parlato originale; 3) sfumature agli estremi delle frasi
            for (int i = 0; i < total; i++)
            {
                double t = i * 1000.0 / Rate, u = src(t), x = voc[i];
                if (u >= 0)
                {
                    double uv = 1 - vo(t, u);
                    double q = u * Rate / 1000; int qi = (int)q;
                    if (uv > 0.01 && qi + 1 < pcm.Length) x += (pcm[qi] + (pcm[qi + 1] - pcm[qi]) * (q - qi)) * uv * gain(t) * 0.8;
                }
                res[i] = (float)x;
            }
            var edges = new List<double[]>();
            foreach (var g in segs) { if (edges.Count > 0 && g.A - edges.Last()[1] < 2) edges.Last()[1] = g.B; else edges.Add(new[] { g.A, g.B }); }
            var env = new float[total];
            foreach (var e in edges)
                for (int i = Math.Max(0, (int)(e[0] * Rate / 1000)); i < total && i < (e[1] + 25) * Rate / 1000; i++)
                {
                    double t = i * 1000.0 / Rate;
                    env[i] = (float)Math.Max(env[i], Math.Max(0, Math.Min(1, Math.Min((t - e[0]) / 12, (e[1] + 25 - t) / 90))));
                }
            for (int i = 0; i < total; i++) res[i] *= env[i] * Level;
            return res;
        }

        // Altezza (MIDI) al tempo t: portamento breve, vibrato che entra dopo un po' sulle note lunghe
        static double PitchAt(List<NoteEvent> notes, double t)
        {
            // dopo una pausa la nota nuova vale già per le consonanti che la precedono
            Func<int, bool> fresh = k => k == 0 || notes[k].Ms - notes[k - 1].EndMs > 30;
            int lo = 0, hi = notes.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (notes[mid].Ms - (fresh(mid) ? Math.Min(300, notes[mid].Ms - notes[mid - 1].EndMs) : 45) <= t) lo = mid; else hi = mid - 1;
            }
            int i = lo;
            double m = notes[i].Pitch, since = t - (notes[i].Ms - 45);
            if (!fresh(i) && since < 80)
            {
                double x = Math.Max(0, since / 80); x = x * x * (3 - 2 * x);
                m = notes[i - 1].Pitch + (m - notes[i - 1].Pitch) * x;
            }
            double dur = notes[i].EndMs - notes[i].Ms, d = t - notes[i].Ms;
            if (dur > 450 && d > 250) m += 0.28 * Math.Min(1, (d - 250) / 350) * Math.Sin(2 * Math.PI * 5.4 * (d - 250) / 1000);
            return m;
        }

        static double Interp(List<double> xs, List<double> ys, double x)
        {
            if (x <= xs[0]) return ys[0];
            int i = xs.BinarySearch(x);
            i = i >= 0 ? i + 1 : ~i;
            if (i < xs.Count)
            {
                // il volume passa a quello della sillaba dopo negli ultimi 120 ms
                double k = Math.Max(0, 1 - (xs[i] - x) / 120);
                return ys[i - 1] + (ys[i] - ys[i - 1]) * k;
            }
            return ys[ys.Count - 1];
        }

        // Altezza (Hz) attorno al campione c, o 0. Non si usa PitchTracker: riconosce anche i fischi e certe "a" gli sembrano tali.
        static double Yin(float[] x, int c, double lo, double hi, double thr = 0.15)
        {
            int max = (int)(Rate / lo), min = (int)(Rate / hi), win = 500, a = c - (win + max) / 2;
            if (a < 0 || a + win + max + 2 > x.Length) return 0;
            double en = 0;
            for (int j = 0; j < win; j++) en += x[a + j] * x[a + j];
            if (Math.Sqrt(en / win) < 0.004) return 0;
            var d = new double[max + 2]; d[0] = 1;
            double run = 0;
            for (int l = 1; l <= max + 1; l++)
            {
                double s = 0;
                for (int j = 0; j < win; j++) { double q = x[a + j] - x[a + j + l]; s += q * q; }
                run += s; d[l] = run > 0 ? s * l / run : 1;
            }
            int best = min;
            for (int l = min; l <= max; l++) if (d[l] < d[best]) best = l;
            for (int l = min; l <= max; l++) if (d[l] < thr) { while (l < max && d[l + 1] < d[l]) l++; best = l; break; }
            if (d[best] > 0.35) return 0;
            double den = d[best - 1] - 2 * d[best] + d[best + 1];
            return Rate / (best + (den > 0 ? 0.5 * (d[best - 1] - d[best + 1]) / den : 0));
        }

        static double Gauss(Random r) { return Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()); }

        // ---------- analisi del parlato ----------

        class Analysis
        {
            readonly List<double[]> spec = new List<double[]>();
            readonly double[] voicing;

            public Analysis(float[] pcm)
            {
                int n = (int)(pcm.Length * 1000.0 / Rate / FrameMs);
                voicing = new double[n];
                var frames = new double[n][];
                System.Threading.Tasks.Parallel.For(0, n, k =>
                {
                    var re = new double[N]; var im = new double[N];
                    double t = k * FrameMs;
                    double f0 = Yin(pcm, (int)(t * Rate / 1000), 80, 420);
                    voicing[k] = f0 > 0 ? 1 : 0;
                    if (f0 <= 0) f0 = 200;
                    f0 = Math.Max(90, f0);

                    // CheapTrick (semplificato): finestra di 3 periodi, lisciatura larga 2/3 f0, poi liftering
                    int hw = (int)(1.5 * Rate / f0), c = (int)(t * Rate / 1000);
                    Array.Clear(re, 0, N); Array.Clear(im, 0, N);
                    double en = 0, mean = 0, ws = 0;
                    for (int j = -hw; j <= hw; j++)
                    {
                        double w = 0.5 + 0.5 * Math.Cos(Math.PI * j / hw), x = c + j >= 0 && c + j < pcm.Length ? pcm[c + j] : 0;
                        en += w * w; mean += x * w; ws += w;
                    }
                    mean /= ws;
                    for (int j = -hw; j <= hw; j++)
                    {
                        double w = 0.5 + 0.5 * Math.Cos(Math.PI * j / hw), x = c + j >= 0 && c + j < pcm.Length ? pcm[c + j] : 0;
                        re[(j + N) % N] += (x - mean) * w / Math.Sqrt(en);
                    }
                    Fft(re, im, false);
                    var pw = new double[H + 1];
                    for (int b = 0; b <= H; b++) pw[b] = re[b] * re[b] + im[b] * im[b];
                    // sotto f0 si specchia, altrimenti l'inviluppo cade verso la continua
                    double fb = f0 * N / Rate;
                    var pw2 = (double[])pw.Clone();
                    for (int b = 0; b < fb / 2 + 1; b++) pw2[b] = pw[b] + pw[(int)Math.Round(fb - b)];
                    double half = fb / 3;
                    var L = new double[N];
                    for (int b = 0; b <= H; b++)
                    {
                        double s = 0, sw = 0;
                        for (int j = (int)Math.Floor(-half - 1); j <= half + 1; j++)
                        {
                            double ww = Math.Max(0, Math.Min(1, half + 0.5 - Math.Abs(j)));
                            int q = Math.Abs(b + j); if (q > H) q = N - q;
                            s += ww * pw2[q]; sw += ww;
                        }
                        L[b] = Math.Log(s / sw + 1e-12);
                        if (b > 0 && b < H) L[N - b] = L[b];
                    }
                    var z = new double[N];
                    Fft(L, z, true);
                    for (int j = 0; j < N; j++)
                    {
                        double q = Math.Min(j, N - j) / (double)Rate, a = Math.PI * f0 * q;
                        L[j] *= (q == 0 ? 1 : Math.Sin(a) / a) * (1.3 - 0.3 * Math.Cos(2 * a));
                        z[j] = 0;
                    }
                    Fft(L, z, false);
                    var o = new double[H + 1];
                    Array.Copy(L, o, H + 1);
                    frames[k] = o;
                });
                spec.AddRange(frames);
                // bordi morbidi fra sordo e sonoro
                var sm = new double[n];
                for (int k = 0; k < n; k++) sm[k] = (voicing[Math.Max(0, k - 1)] + 2 * voicing[k] + voicing[Math.Min(n - 1, k + 1)]) / 4;
                voicing = sm;
            }

            public double Voicing(double ms)
            {
                double k = ms / FrameMs; int i = (int)k;
                return i + 1 >= voicing.Length ? 0 : voicing[i] + (voicing[i + 1] - voicing[i]) * (k - i);
            }

            public void Spectrum(double ms, double[] o)
            {
                double k = ms / FrameMs; int i = Math.Max(0, Math.Min(spec.Count - 2, (int)k)); double f = Math.Max(0, Math.Min(1, k - i));
                double[] a = spec[i], b = spec[i + 1];
                for (int j = 0; j <= H; j++) o[j] = a[j] + (b[j] - a[j]) * f;
            }
        }

        // Da log-ampiezza (0..H) allo spettro a fase minima, in re/im
        static void MinPhase(double[] la, double[] re, double[] im)
        {
            for (int b = 0; b <= H; b++) { re[b] = la[b]; if (b > 0 && b < H) re[N - b] = la[b]; }
            Array.Clear(im, 0, N);
            Fft(re, im, true);
            for (int j = 1; j < H; j++) re[j] *= 2;
            for (int j = H + 1; j < N; j++) re[j] = 0;
            Array.Clear(im, 0, N);
            Fft(re, im, false);
            for (int b = 0; b < N; b++) { double e = Math.Exp(re[b]), p = im[b]; re[b] = e * Math.Cos(p); im[b] = e * Math.Sin(p); }
        }

        static void Fft(double[] re, double[] im, bool inverse)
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
                double ang = (inverse ? 2 : -2) * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int j = 0; j < len / 2; j++)
                    {
                        int u = i + j, v = u + len / 2;
                        double xr = re[v] * cr - im[v] * ci, xi = re[v] * ci + im[v] * cr;
                        re[v] = re[u] - xr; im[v] = im[u] - xi; re[u] += xr; im[u] += xi;
                        double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                    }
                }
            }
            if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
        }

        // ---------- riverbero ----------

        static float[] Wet(float[] dry, int spread)
        {
            var w = Reverb(dry, spread);
            for (int i = 0; i < w.Length; i++) w[i] = dry[i] + 0.16f * w[i];
            return w;
        }

        static float[] Reverb(float[] x, int spread)
        {
            var sum = new float[x.Length];
            foreach (int d0 in new[] { 779, 809, 746, 711, 639, 678 })
            {
                int d = d0 + spread; var buf = new float[d]; float lp = 0;
                for (int i = 0; i < x.Length; i++) { float y = buf[i % d]; lp = y * 0.75f + lp * 0.25f; buf[i % d] = x[i] * 0.3f + lp * 0.8f; sum[i] += y; }
            }
            foreach (int d0 in new[] { 113, 278 })
            {
                int d = d0 + spread; var buf = new float[d];
                for (int i = 0; i < sum.Length; i++) { float b = buf[i % d], y = b - sum[i]; buf[i % d] = sum[i] + b * 0.5f; sum[i] = y; }
            }
            return sum;
        }

        // Verifica: l'altezza cantata al centro di ogni nota contro quella scritta
        public static void Check(Sung p)
        {
            var voice = p.L;
            int good = 0, tot = 0;
            foreach (var n in p.Syls.SelectMany(x => x.Notes))
            {
                var ps = new List<double>();
                for (double t = n.Ms + 60; t < n.Ms + 60 + 0.45 * (n.EndMs - n.Ms); t += 10)
                {
                    double f = Yin(voice, (int)(t * Rate / 1000), 100, 1000);
                    if (f > 0) ps.Add(69 + 12 * Math.Log(f / 440, 2));
                }
                ps.Sort();
                tot++;
                double m = ps.Count > 0 ? ps[ps.Count / 2] : double.NaN;
                if (Math.Abs(m - n.Pitch) < 0.35) good++; else Console.WriteLine("note " + (int)n.Ms + " ms: expected " + n.Pitch + ", sung " + m.ToString("0.00"));
            }
            Console.WriteLine("syllables " + p.Syls.Count + ", in tune " + good + "/" + tot);
        }
    }

    partial class MainForm
    {
        // ---------- prova (/singtest brano.abc x) ----------

        // Suona, ferma durante la preparazione, riparte da metà, suona solo una parte: stampa cosa succede
        public string SingTest()
        {
            var log = new StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Action<string> note = what => log.AppendLine(sw.ElapsedMilliseconds.ToString().PadLeft(6) + " " + what + ": wait=" + singWait + " playing=" + player.Playing
                + " pos=" + (int)player.PositionMs + " singing=" + (player.Singing == null ? "-" : player.Singing.Length.ToString()) + " button=" + bPlay.Text + " info=" + sInfo.Text);
            Action<int> run = ms => { var t = System.Diagnostics.Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(10); } };
            Func<Func<bool>, int, bool> until = (f, ms) => { var t = System.Diagnostics.Stopwatch.StartNew(); while (!f() && t.ElapsedMilliseconds < ms) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(10); } return f(); };
            run(800);
            Play(0); note("play");
            TogglePlay(); note("stop while preparing");
            run(6000); note("after 6 s (must be stopped)");
            Play(0); note("play again (ready)");
            run(1500); note("after 1.5 s");
            StopPlayback(); run(200); note("stop");
            Play(1); run(600); note("from bar 2");
            StopPlayback();
            Play(0, 0, new ScoreRegion { M0 = 0, M1 = 0, V0 = 0, V1 = 0 });
            run(300); note("bar 1 only");
            until(() => !player.Playing, 6000); run(200); note("end of bar 1");
            Canto.Enabled = false;
            Play(0); run(300); note("singing off");
            StopPlayback();
            return log.ToString();
        }
    }
}
