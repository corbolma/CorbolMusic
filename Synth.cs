// Sintetizzatore SoundFont: riceve messaggi MIDI e produce audio stereo in float.
// Per ogni voce: interpolazione Hermite del campione con i cicli (loop), inviluppo di volume e di modulazione,
// filtro passa-basso risonante, LFO di vibrato e di modulazione, pan a potenza costante, mandata al riverbero.
// Modulatori predefiniti SF2: velocity e CC7/CC11 sul volume (curva concava ~ quadratica), CC10 pan,
// CC1 vibrato, pitch bend (±2 semitoni), CC64 pedale, CC91 riverbero. Attenuazione con il fattore 0,4 di EMU/FluidSynth.
using System;
using System.Collections.Generic;

namespace CorbolMusic
{
    class Synth
    {
        public readonly int Rate;
        readonly SoundFont sf;
        readonly List<Voice> voices = new List<Voice>();
        readonly Channel[] ch = new Channel[16];
        readonly Reverb reverb;
        float[] revBuf = new float[0];
        long noteCounter;
        const int MaxVoices = 160;

        class Channel
        {
            public int Program, Bank;
            public float Volume = 100, Expression = 127, Pan = 64, Mod, Reverb = 40;
            public bool Sustain;
            public int Bend = 8192;
            public float BendRange = 2;
            public bool Drums;
            public readonly int[] Cc = new int[128];   // valori dei controlli, letti dai modulatori all'inizio della nota
            public Channel() { Cc[7] = 100; Cc[10] = 64; Cc[11] = 127; Cc[91] = 40; }
        }

        public Synth(SoundFont sf, int rate)
        {
            this.sf = sf;
            Rate = rate;
            reverb = new Reverb(rate);
            for (int i = 0; i < 16; i++) ch[i] = new Channel { Drums = i == 9, Bank = i == 9 ? 128 : 0 };
        }

        public int ActiveVoices { get { lock (voices) return voices.Count; } }

        public void Midi(int status, int d1, int d2)
        {
            int type = status & 0xF0, c = status & 0x0F;
            var C = ch[c];
            switch (type)
            {
                case 0x90:
                    if (d2 > 0) NoteOn(c, d1, d2); else NoteOff(c, d1);
                    break;
                case 0x80: NoteOff(c, d1); break;
                case 0xC0: C.Program = d1; break;
                case 0xE0: C.Bend = d1 | (d2 << 7); break;
                case 0xB0:
                    C.Cc[d1 & 0x7F] = d2;
                    switch (d1)
                    {
                        case 0: if (!C.Drums) C.Bank = d2; break;
                        case 1: C.Mod = d2; break;
                        case 7: C.Volume = d2; break;
                        case 10: C.Pan = d2; break;
                        case 11: C.Expression = d2; break;
                        case 91: C.Reverb = d2; break;
                        case 64:
                            C.Sustain = d2 >= 64;
                            if (!C.Sustain) foreach (var v in voices) if (v.Ch == c && v.Sustained) { v.Sustained = false; v.Release(); }
                            break;
                        case 120: voices.RemoveAll(v => v.Ch == c); break;   // tutti i suoni spenti
                        case 121: C.Mod = 0; C.Expression = 127; C.Sustain = false; C.Bend = 8192; C.Cc[1] = 0; C.Cc[11] = 127; C.Cc[64] = 0; break;
                        case 123: foreach (var v in voices) if (v.Ch == c) { v.Sustained = false; v.Release(); } break;
                    }
                    break;
            }
        }

        public void AllSoundOff() { voices.Clear(); foreach (var c in ch) { c.Sustain = false; c.Bend = 8192; } }

        void NoteOn(int c, int key, int vel)
        {
            var C = ch[c];
            var preset = sf.Find(C.Drums ? 128 : C.Bank, C.Program);
            if (preset == null) return;
            // stessa nota sullo stesso canale: la precedente si stacca
            foreach (var v in voices) if (v.Ch == c && v.Key == key && !v.Releasing) { v.Sustained = false; v.Release(); }
            long order = ++noteCounter;
            foreach (var r in preset.Regions)
            {
                if (key < r.KeyLo || key > r.KeyHi || vel < r.VelLo || vel > r.VelHi) continue;
                int excl = r.G[Gen.ExclusiveClass];
                if (excl != 0)
                    foreach (var v in voices) if (v.Ch == c && v.Exclusive == excl && v.Order != order) v.Kill();
                if (voices.Count >= MaxVoices) Steal();
                voices.Add(new Voice(this, sf.Data, r, c, key, vel, order, C.Cc));
            }
        }

        void NoteOff(int c, int key)
        {
            foreach (var v in voices)
                if (v.Ch == c && v.Key == key && !v.Releasing)
                {
                    if (ch[c].Sustain) v.Sustained = true; else v.Release();
                }
        }

        // Toglie la voce meno importante: prima quelle in rilascio, poi la più vecchia
        void Steal()
        {
            Voice victim = null;
            foreach (var v in voices)
                if (victim == null || (v.Releasing && !victim.Releasing) || (v.Releasing == victim.Releasing && v.Order < victim.Order)) victim = v;
            if (victim != null) voices.Remove(victim);
        }

        // Riempie left/right (sovrascrive) con n campioni
        public void Render(float[] left, float[] right, int offset, int n)
        {
            Array.Clear(left, offset, n);
            Array.Clear(right, offset, n);
            if (revBuf.Length < n) revBuf = new float[n];
            Array.Clear(revBuf, 0, n);
            for (int i = voices.Count - 1; i >= 0; i--)
            {
                var v = voices[i];
                var C = ch[v.Ch];
                if (!v.Render(left, right, revBuf, offset, n, C.Volume, C.Expression, C.Pan, C.Mod, (C.Bend - 8192) / 8192f * C.BendRange * 100, C.Reverb))
                    voices.RemoveAt(i);
            }
            reverb.Process(revBuf, left, right, offset, n);
        }

        // ---------------- voce ----------------

        class Voice
        {
            readonly Synth syn;
            readonly short[] data;
            readonly double[] g;   // generatori effettivi della nota: regione + modulatori
            public readonly int Ch, Key, Exclusive;
            public readonly long Order;
            readonly int vel;
            double pos;
            readonly int start, end, loopStart, loopEnd;
            readonly bool loop, loopUntilRelease;
            readonly double baseCents, sampleRatio;
            readonly float staticGain;
            public bool Releasing, Sustained;
            bool done;
            readonly Env vol, mod;
            readonly Lfo vib, modLfo;
            // filtro (biquad)
            float fx1, fx2, fy1, fy2;
            float lastGain = -1;
            const int Chunk = 32;

            public Voice(Synth s, short[] data, SfRegion r, int ch, int key, int velocity, long order, int[] cc)
            {
                syn = s; this.data = data; Ch = ch; Key = key; Order = order;
                var gi = r.G;
                vel = gi[Gen.Velocity] >= 0 ? gi[Gen.Velocity] : velocity;
                int k = gi[Gen.Keynum] >= 0 ? gi[Gen.Keynum] : key;
                // Generatori effettivi: l'attenuazione del SoundFont con il fattore 0,4 (come EMU e FluidSynth),
                // poi i modulatori (velocity, tasto, controlli) sommati al loro generatore di destinazione
                g = new double[Gen.Count];
                for (int i = 0; i < Gen.Count; i++) g[i] = gi[i];
                g[Gen.Attenuation] = gi[Gen.Attenuation] * 0.4;
                if (r.Mods != null)
                    foreach (var m in r.Mods)
                        if (!m.IsDefaultVelToFilter)
                            g[m.Dest] += m.Amount * SfMod.Eval(m.Src, k, vel, cc) * SfMod.Eval(m.AmtSrc, k, vel, cc);
                Exclusive = gi[Gen.ExclusiveClass];
                var smp = r.Sample;
                // indirizzi del campione: anche questi possono essere spostati dai modulatori (es. velocity -> inizio)
                start = smp.Start + I(g[Gen.StartOffset]) + I(g[Gen.StartCoarse]) * 32768;
                end = smp.End + I(g[Gen.EndOffset]) + I(g[Gen.EndCoarse]) * 32768;
                loopStart = smp.LoopStart + I(g[Gen.StartLoopOffset]) + I(g[Gen.StartLoopCoarse]) * 32768;
                loopEnd = smp.LoopEnd + I(g[Gen.EndLoopOffset]) + I(g[Gen.EndLoopCoarse]) * 32768;
                start = Clamp(start, 0, data.Length - 1);
                end = Clamp(end, start + 1, data.Length);
                int mode = gi[Gen.SampleModes] & 3;
                loop = (mode == 1 || mode == 3) && loopEnd > loopStart + 1 && loopStart >= start && loopEnd <= end;
                loopUntilRelease = mode == 3;
                pos = start;
                int root = gi[Gen.RootKey] >= 0 ? gi[Gen.RootKey] : smp.OrigPitch;
                if (root > 127) root = 60;
                baseCents = (k - root) * g[Gen.ScaleTuning] + g[Gen.CoarseTune] * 100 + g[Gen.FineTune] + smp.Correction;
                sampleRatio = (double)smp.Rate / s.Rate;
                staticGain = Cb((float)Math.Max(0, Math.Min(1440, g[Gen.Attenuation])));
                vol = new Env(s.Rate, I(g[Gen.DelayVolEnv]), I(g[Gen.AttackVolEnv]), I(g[Gen.HoldVolEnv] + (60 - k) * g[Gen.KeyToVolEnvHold]),
                              I(g[Gen.DecayVolEnv] + (60 - k) * g[Gen.KeyToVolEnvDecay]), I(g[Gen.SustainVolEnv]), I(g[Gen.ReleaseVolEnv]), true);
                mod = new Env(s.Rate, I(g[Gen.DelayModEnv]), I(g[Gen.AttackModEnv]), I(g[Gen.HoldModEnv] + (60 - k) * g[Gen.KeyToModEnvHold]),
                              I(g[Gen.DecayModEnv] + (60 - k) * g[Gen.KeyToModEnvDecay]), I(g[Gen.SustainModEnv]), I(g[Gen.ReleaseModEnv]), false);
                vib = new Lfo(s.Rate, I(g[Gen.DelayVibLfo]), I(g[Gen.FreqVibLfo]));
                modLfo = new Lfo(s.Rate, I(g[Gen.DelayModLfo]), I(g[Gen.FreqModLfo]));
            }

            static int I(double v) { return (int)Math.Round(v); }

            static int Clamp(int v, int a, int b) { return v < a ? a : v > b ? b : v; }
            static float Cb(float cb) { return (float)Math.Pow(10, -cb / 200.0); }

            public void Release()
            {
                if (Releasing) return;
                Releasing = true;
                vol.Release();
                mod.Release();
            }

            public void Kill() { done = true; }

            float Sample(int i)
            {
                if (loop && (!loopUntilRelease || !Releasing))
                {
                    if (i >= loopEnd) i = loopStart + (i - loopEnd) % (loopEnd - loopStart);
                }
                else if (i >= end) return 0;
                if (i < 0 || i >= data.Length) return 0;
                return data[i];
            }

            // false = voce finita
            public bool Render(float[] L, float[] R, float[] rev, int off, int n, float cc7, float cc11, float cc10, float cc1, float bendCents, float cc91)
            {
                if (done) return false;
                float chanGain = (cc7 / 127f) * (cc7 / 127f) * (cc11 / 127f) * (cc11 / 127f);
                float pan = (float)Math.Max(-0.5, Math.Min(0.5, g[Gen.Pan] / 1000.0 + (cc10 - 64) / 127.0));
                float panL = (float)Math.Cos((pan + 0.5) * Math.PI / 2), panR = (float)Math.Sin((pan + 0.5) * Math.PI / 2);
                // mandata al riverbero: generatore + modulatore CC91 (già sommato all'inizio della nota)
                float send = (float)Math.Min(1, Math.Max(0, g[Gen.ReverbSend]) / 1000.0);
                int i = 0;
                while (i < n)
                {
                    int len = Math.Min(Chunk, n - i);
                    float ve = vol.Next(len), me = mod.Next(len);
                    float vl = vib.Next(len), ml = modLfo.Next(len);
                    if (vol.Finished) { done = true; return false; }
                    double cents = baseCents + bendCents + vl * (g[Gen.VibLfoToPitch] + cc1 / 127f * 50) + ml * g[Gen.ModLfoToPitch] + me * g[Gen.ModEnvToPitch];
                    double step = sampleRatio * Math.Pow(2, cents / 1200.0);
                    float gain = staticGain * chanGain * ve * Cb((float)(ml * g[Gen.ModLfoToVolume]));
                    if (lastGain < 0) lastGain = gain;
                    // Filtro passa-basso sempre attivo, come in FluidSynth (il riferimento per cui sono pensati i SoundFont GM):
                    // taglio limitato a 1500..13500 cent e a 0,45 x frequenza di campionamento; la risonanza SF2 è in cB sopra
                    // il livello in continua, quindi 0 dB = Butterworth (-3,01 dB); il volume si abbassa di metà del picco.
                    double fc = Math.Max(1500, Math.Min(13500, g[Gen.FilterFc] + me * g[Gen.ModEnvToFilterFc] + ml * g[Gen.ModLfoToFilterFc]));
                    double hz = Math.Max(5, Math.Min(syn.Rate * 0.45, 8.176 * Math.Pow(2, fc / 1200.0)));
                    const bool filter = true;
                    float b0, b1, b2, a1, a2;
                    {
                        double qdb = Math.Max(0, Math.Min(960, g[Gen.FilterQ])) / 10.0 - 3.01;
                        double q = Math.Pow(10, qdb / 20);
                        double w = 2 * Math.PI * hz / syn.Rate;
                        double alpha = Math.Sin(w) / (2 * q), cw = Math.Cos(w);
                        double a0 = 1 + alpha;
                        double comp = 1 / Math.Sqrt(q);
                        b0 = (float)((1 - cw) / 2 / a0 * comp); b1 = (float)((1 - cw) / a0 * comp); b2 = b0;
                        a1 = (float)(-2 * cw / a0); a2 = (float)((1 - alpha) / a0);
                    }
                    float dg = (gain - lastGain) / len, gcur = lastGain;
                    for (int j = 0; j < len; j++)
                    {
                        int ip = (int)pos;
                        float fr = (float)(pos - ip);
                        float xm1 = Sample(ip - 1 < start ? ip : ip - 1), x0 = Sample(ip), x1 = Sample(ip + 1), x2 = Sample(ip + 2);
                        // Hermite a 4 punti
                        float c1 = 0.5f * (x1 - xm1), c2 = xm1 - 2.5f * x0 + 2f * x1 - 0.5f * x2, c3 = 0.5f * (x2 - xm1) + 1.5f * (x0 - x1);
                        float s = ((c3 * fr + c2) * fr + c1) * fr + x0;
                        if (filter)
                        {
                            float y = b0 * s + b1 * fx1 + b2 * fx2 - a1 * fy1 - a2 * fy2;
                            fx2 = fx1; fx1 = s; fy2 = fy1; fy1 = y;
                            s = y;
                        }
                        gcur += dg;
                        s *= gcur * (1f / 32768f);
                        int o = off + i + j;
                        L[o] += s * panL;
                        R[o] += s * panR;
                        rev[i + j] += s * send;
                        pos += step;
                        if (loop && (!loopUntilRelease || !Releasing))
                        {
                            if (pos >= loopEnd) pos -= loopEnd - loopStart;
                        }
                        else if (pos >= end - 1) { done = true; break; }
                    }
                    lastGain = gain;
                    if (done) return false;
                    i += len;
                }
                return true;
            }
        }

        // Inviluppo SF2. Volume: attacco lineare in ampiezza, decadimento e rilascio lineari in dB (96 dB per "tempo"),
        // sustain in cB di attenuazione. Modulazione: tutto lineare 0..1, sustain in 0,1%.
        class Env
        {
            readonly int rate;
            readonly double delay, attack, hold, decay, release;
            readonly double sustain;   // volume: dB di attenuazione; mod: livello 0..1
            readonly bool isVol;
            int stage;   // 0 delay 1 attack 2 hold 3 decay 4 sustain 5 release 6 fine
            double t, level;   // level: vol = attenuazione in dB (0 = pieno) ; mod = 0..1
            double attackLevel; // per l'attacco del volume (ampiezza 0..1)
            public bool Finished { get { return stage == 6; } }

            static double Sec(int tc) { return Math.Pow(2, Math.Max(-12000, Math.Min(8000, tc)) / 1200.0); }

            public Env(int rate, int dl, int at, int ho, int de, int su, int re, bool vol)
            {
                this.rate = rate; isVol = vol;
                delay = Sec(dl); attack = Sec(at); hold = Sec(ho); decay = Sec(de); release = Math.Max(0.006, Sec(re));
                if (vol) sustain = Math.Max(0, Math.Min(1440, su)) / 10.0;
                else sustain = 1 - Math.Max(0, Math.Min(1000, su)) / 1000.0;
                stage = 0;
                level = vol ? 0 : 0;
            }

            public void Release()
            {
                if (stage >= 5) return;
                if (isVol && stage <= 1) level = stage == 0 ? 100 : -20 * Math.Log10(Math.Max(1e-5, attackLevel));
                if (!isVol && stage <= 1) level = stage == 0 ? 0 : SfMod.ConvexTab(127 * attackLevel);
                stage = 5; t = 0;
            }

            // Avanza di n campioni e restituisce il valore (ampiezza per il volume, 0..1 per la modulazione)
            public float Next(int n)
            {
                double dt = (double)n / rate;
                switch (stage)
                {
                    case 0:
                        t += dt;
                        if (t >= delay) { stage = 1; t = 0; }
                        return 0;
                    case 1:
                        t += dt;
                        attackLevel = Math.Min(1, t / Math.Max(1e-4, attack));
                        if (t >= attack) { stage = 2; t = 0; attackLevel = 1; level = isVol ? 0 : 1; }
                        // volume: attacco lineare in ampiezza; modulazione: attacco convesso (SF2 2.04, come FluidSynth 2.1+)
                        return isVol ? (float)attackLevel : (float)SfMod.ConvexTab(127 * attackLevel);
                    case 2:
                        t += dt;
                        if (t >= hold) { stage = 3; t = 0; level = isVol ? 0 : 1; }
                        return 1;
                    case 3:
                        if (isVol)
                        {
                            level += 96 * dt / Math.Max(1e-4, decay);
                            if (level >= sustain) { level = sustain; stage = 4; }
                            if (level >= 100) { stage = 6; return 0; }
                            return Amp(level);
                        }
                        level -= dt / Math.Max(1e-4, decay);
                        if (level <= sustain) { level = sustain; stage = 4; }
                        return (float)level;
                    case 4:
                        if (isVol) { if (level >= 100) { stage = 6; return 0; } return Amp(level); }
                        return (float)level;
                    case 5:
                        if (isVol)
                        {
                            level += 96 * dt / release;
                            if (level >= 96) { stage = 6; return 0; }
                            return Amp(level);
                        }
                        level -= dt / release;
                        if (level <= 0) { level = 0; stage = 6; }
                        return (float)level;
                    default:
                        return 0;
                }
            }

            static float Amp(double db) { return (float)Math.Pow(10, -db / 20); }
        }

        // LFO triangolare, -1..1
        class Lfo
        {
            readonly int rate;
            readonly double delay, freq;
            double t, phase;

            public Lfo(int rate, int delayTc, int freqCents)
            {
                this.rate = rate;
                delay = Math.Pow(2, Math.Max(-12000, delayTc) / 1200.0);
                freq = 8.176 * Math.Pow(2, Math.Max(-16000, Math.Min(4500, freqCents)) / 1200.0);
            }

            public float Next(int n)
            {
                double dt = (double)n / rate;
                if (t < delay) { t += dt; return 0; }
                phase = (phase + freq * dt) % 1.0;
                double p = phase;
                return (float)(p < 0.25 ? p * 4 : p < 0.75 ? 2 - p * 4 : p * 4 - 4);
            }
        }

        // Riverbero Freeverb (8 comb + 4 allpass per canale)
        class Reverb
        {
            readonly Comb[] cl, cr;
            readonly Allpass[] al, ar;
            const float Gain = 0.015f, Wet = 1.2f;

            public Reverb(int rate)
            {
                int[] combs = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
                int[] alls = { 556, 441, 341, 225 };
                double k = rate / 44100.0;
                const int spread = 23;
                cl = new Comb[8]; cr = new Comb[8];
                for (int i = 0; i < 8; i++) { cl[i] = new Comb((int)(combs[i] * k)); cr[i] = new Comb((int)((combs[i] + spread) * k)); }
                al = new Allpass[4]; ar = new Allpass[4];
                for (int i = 0; i < 4; i++) { al[i] = new Allpass((int)(alls[i] * k)); ar[i] = new Allpass((int)((alls[i] + spread) * k)); }
            }

            public void Process(float[] input, float[] L, float[] R, int off, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    float x = input[i] * Gain, ol = 0, or = 0;
                    for (int c = 0; c < 8; c++) { ol += cl[c].Process(x); or += cr[c].Process(x); }
                    for (int a = 0; a < 4; a++) { ol = al[a].Process(ol); or = ar[a].Process(or); }
                    L[off + i] += ol * Wet;
                    R[off + i] += or * Wet;
                }
            }

            class Comb
            {
                readonly float[] buf; int idx; float store;
                const float Feedback = 0.84f, Damp = 0.25f;
                public Comb(int size) { buf = new float[Math.Max(1, size)]; }
                public float Process(float x)
                {
                    float y = buf[idx];
                    store = y * (1 - Damp) + store * Damp;
                    buf[idx] = x + store * Feedback;
                    if (++idx >= buf.Length) idx = 0;
                    return y;
                }
            }

            class Allpass
            {
                readonly float[] buf; int idx;
                public Allpass(int size) { buf = new float[Math.Max(1, size)]; }
                public float Process(float x)
                {
                    float b = buf[idx];
                    float y = -x + b;
                    buf[idx] = x + b * 0.5f;
                    if (++idx >= buf.Length) idx = 0;
                    return y;
                }
            }
        }
    }
}
