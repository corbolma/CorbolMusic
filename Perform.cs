// Esecuzione espressiva: dalle note scritte agli eventi MIDI "suonati".
//  - velocity: accenti metrici, profilo della melodia, nota superiore degli accordi, accenti e forcelle scritti, piccole variazioni
//  - tempi: scarti di pochi millisecondi, accordi leggermente arpeggiati (chitarre)
//  - durate: staccato, legato di archi e fiati, legature di portamento
//  - pedale del pianoforte sui cambi d'armonia, pan degli strumenti
// Lavora solo sugli eventi: spartito, evidenziazione, MusicXML e file .mid restano come scritti.
// Le variazioni sono deterministiche: lo stesso brano suona sempre uguale, anche partendo da metà.
using System;
using System.Collections.Generic;
using System.Linq;

namespace CorbolMusic
{
    static class Perform
    {
        public static bool Enabled { get { return Settings.Get("sound.expr", true); } set { Settings.Set("sound.expr", value); } }

        // ---------------- strumenti ----------------

        static bool Pedal(Voice v) { return !v.Drums && v.Program <= 5; }                       // pianoforti, anche elettrici
        static bool Guitar(Voice v) { return !v.Drums && v.Program >= 24 && v.Program <= 31; }
        static bool Legato(Voice v)
        {
            int p = v.Program;
            return !v.Drums && ((p >= 16 && p <= 23) || (p >= 40 && p <= 44) || (p >= 48 && p <= 54) || (p >= 56 && p <= 95));
        }

        // Posizione di partenza nel panorama, come in un'orchestra vista dalla platea
        static int BasePan(Voice v)
        {
            if (v.Drums) return 64;
            switch (v.Program)
            {
                case 40: return 44;                       // violino
                case 41: return 72;                       // viola
                case 42: return 84;                       // violoncello
                case 43: return 78;                       // contrabbasso
                case 46: return 40;                       // arpa
                case 56: return 76; case 57: return 84; case 58: return 80;   // tromba, trombone, tuba
                case 60: return 46;                       // corno
                case 64: case 65: case 66: case 67: return 54;                // sassofoni
                case 68: return 58; case 70: return 74; case 71: return 72;   // oboe, fagotto, clarinetto
                case 72: case 73: case 74: return 56;     // ottavino, flauti
            }
            return Guitar(v) ? 46 : 64;
        }

        // Pan di ogni canale: con una voce sola si resta al centro; le voci dello stesso strumento si allargano,
        // ma non le due mani del pianoforte (il campione è già stereo)
        public static Dictionary<int, int> Pans(Timeline tl)
        {
            var res = new Dictionary<int, int>();
            foreach (var kv in tl.Channels) res[kv.Value] = 64;
            if (tl.Voices.Count < 2) return res;
            foreach (var g in tl.Voices.Where(v => !v.Drums).GroupBy(v => v.Program))
            {
                var list = g.ToList();
                bool spread = list.Count > 1 && !Pedal(list[0]);
                for (int i = 0; i < list.Count; i++)
                {
                    double p = BasePan(list[i]) + (spread ? (i - (list.Count - 1) / 2.0) * 18 : 0);
                    res[tl.Channels[list[i]]] = Math.Max(24, Math.Min(104, (int)Math.Round(p)));
                }
            }
            return res;
        }

        // ---------------- note ----------------

        class Played
        {
            public NoteEvent N;
            public double On, Off;
            public int Vel;
        }

        // Pseudo-casuale in -1..1 che dipende solo dalla nota (più denso verso lo zero)
        static double Rnd(long a, int b, int c)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (int x in new[] { (int)a, (int)(a >> 32), b, c }) { h = (h ^ (uint)x) * 16777619; h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; }
                return ((h & 0xFFFF) / 65535.0 + (h >> 16) / 65535.0) - 1;
            }
        }

        // Quanto è forte questo punto della battuta
        static int Metric(Elem el)
        {
            if (el.MeasureIndex >= el.Voice.Measures.Count) return 0;
            var m = el.Voice.Measures[el.MeasureIndex];
            int den = Math.Max(1, m.MeterDen), bar = Tune.Whole * m.MeterNum / den;
            int pos = el.Start;
            if (el.MeasureIndex == 0 && m.Length < bar) pos += bar - m.Length;   // anacrusi
            bool compound = den >= 8 && m.MeterNum % 3 == 0 && m.MeterNum > 3;
            int beat = Math.Max(1, (compound ? 3 : 1) * Tune.Whole / den);
            if (pos == 0) return 8;
            if (pos % beat != 0) return -5;
            int beats = bar / beat;
            return beats >= 4 && beats % 2 == 0 && pos / beat == beats / 2 ? 4 : 0;
        }

        // Variazione di velocity dovuta alle forcelle (crescendo e diminuendo), nell'ordine in cui la voce è scritta.
        // L'arrivo è la dinamica scritta alla fine, se c'è; altrimenti un gradino, che resta fino alla prossima dinamica.
        static Dictionary<Elem, double> Hairpins(Voice v)
        {
            var res = new Dictionary<Elem, double>();
            var els = MarkSpan.Flat(v);
            var pins = MarkSpan.Hairpins(els).ToDictionary(p => p.First);
            double carry = 0;
            for (int i = 0; i < els.Count; i++)
            {
                if (els[i].Dyn != null) carry = 0;
                MarkSpan pin;
                if (!pins.TryGetValue(i, out pin)) { if (carry != 0) res[els[i]] = carry; continue; }
                int dir = pin.Dir, e = pin.Last;
                double from = els[i].Velocity + carry, to = from + dir * 14;
                if (e + 1 < els.Count && els[e + 1].Dyn != null && Math.Sign(els[e + 1].Velocity - from) == dir) to = els[e + 1].Velocity;
                double total = 0, t = 0;
                for (int k = i; k <= e; k++) total += els[k].Dur;
                for (int k = i; k <= e; k++) { res[els[k]] = from + (to - from) * t / Math.Max(1, total) - els[k].Velocity; t += els[k].Dur; }
                carry = to - els[i].Velocity;
                i = e;
            }
            return res;
        }

        static int VelocityOf(NoteEvent n, double mean, double hair)
        {
            var el = n.Elem;
            double v = n.Velocity + hair + Metric(el);
            if ((el.Art & Art.Marcato) != 0) v += 24;
            else if ((el.Art & Art.Accent) != 0) v += 18;
            else if ((el.Art & Art.Tenuto) != 0) v += 3;
            if (el.Voice.Drums)
            {
                if ((n.Pitch == 42 || n.Pitch == 44 || n.Pitch == 46) && Metric(el) < 0) v -= 5;   // charleston in levare
                v += Rnd(n.Tick, n.Pitch, 1) * 5;
            }
            else
            {
                v += Math.Max(-6, Math.Min(6, (n.Pitch - mean) * 0.5));                       // la melodia respira salendo e scendendo
                if (el.Notes.Count > 1) v += n.Pitch == el.Notes.Max(h => h.Midi) ? 3 : -4;   // la voce superiore canta
                v += Rnd(n.Tick, n.Pitch, n.Channel) * 4;
            }
            return Math.Max(12, Math.Min(127, (int)Math.Round(v)));
        }

        static List<Played> PlayVoice(Voice v, List<NoteEvent> notes)
        {
            var res = new List<Played>();
            if (notes.Count == 0) return res;
            double mean = notes.Average(n => (double)n.Pitch);
            var hair = Hairpins(v);
            var onsets = new HashSet<long>(notes.Select(n => n.Tick));
            bool legato = Legato(v), guitar = Guitar(v);
            foreach (var n in notes)
            {
                double h;
                hair.TryGetValue(n.Elem, out h);
                // accordi: dal basso all'alto, un filo alla volta (più evidente sulle chitarre)
                int below = v.Drums || n.Elem.Notes.Count < 2 ? 0 : n.Elem.Notes.Count(x => x.Midi < n.Pitch);
                double on = n.Ms + Math.Min(40, below * (guitar ? 9 : 1.5)) + Rnd(n.Tick, v.Drums ? 0 : n.Pitch, 77 + n.Channel) * (v.Drums ? 2.5 : 4);
                double len = n.EndMs - n.Ms, off = n.EndMs;
                var last = n.Last ?? n.Elem;
                bool joined = onsets.Contains(n.EndTick);   // la voce prosegue subito
                if (v.Drums) off = n.EndMs - 8;
                else if ((last.Art & Art.Staccato) != 0) off = n.Ms + Math.Max(50, len * ((last.Art & Art.Tenuto) != 0 ? 0.8 : 0.5));
                else if (last.Slur && joined) off = n.EndMs + Math.Min(35, len * 0.25);
                else if (legato && joined) off = n.EndMs + Math.Min(12, len * 0.1);
                else if (!legato) off = n.EndMs - 4;
                res.Add(new Played { N = n, On = on, Off = Math.Max(on + 20, off), Vel = VelocityOf(n, mean, h) });
            }
            return res;
        }

        // ---------------- pedale ----------------

        class Span { public double Down, Up; }

        // Il pedale cambia a ogni battuta, a ogni sigla d'accordo e quando una nota nuova stride con quelle ancora nell'aria;
        // si alza nelle pause e non si usa sotto lo staccato o per tratti troppo brevi.
        static List<Span> PedalSpans(Timeline tl, List<NoteEvent> notes)
        {
            var spans = new List<Span>();
            if (notes.Count == 0) return spans;
            var bars = new HashSet<long>(tl.OrderTick);
            var chords = new HashSet<long>();
            foreach (var n in tl.Notes) if (!string.IsNullOrEmpty(n.Elem.ChordSym)) chords.Add(n.Tick);

            double start = -1, end = 0;       // tratto aperto: inizio, e fine dell'ultima nota scritta
            long endTick = 0;
            bool dry = false;
            var held = new List<int>();
            Action<double> close = t =>
            {
                // il pedale scende appena dopo l'attacco, così prende le note nuove e non le vecchie
                if (!dry && t - start >= 260) spans.Add(new Span { Down = start + 45, Up = t });
                start = -1;
                held.Clear();
                dry = false;
            };
            foreach (var g in notes.GroupBy(n => n.Tick).OrderBy(g => g.Key))
            {
                double ms = g.First().Ms;
                if (start >= 0)
                {
                    if (g.Key - endTick >= Tune.Quarter * 3 / 4) close(end);   // pausa vera: si sente il silenzio
                    else if (bars.Contains(g.Key) || chords.Contains(g.Key) || g.Any(n => Clash(held, n.Pitch))) close(ms);
                }
                if (start < 0) start = ms;
                foreach (var n in g)
                {
                    held.Add(n.Pitch);
                    if ((n.Elem.Art & Art.Staccato) != 0) dry = true;
                    if (n.EndTick > endTick) { endTick = n.EndTick; end = n.EndMs; }
                }
            }
            if (start >= 0) close(end);
            return spans;
        }

        static bool Clash(List<int> held, int pitch)
        {
            foreach (int h in held)
            {
                int d = Math.Abs(h - pitch), pc = d % 12;
                if (pc == 1 || pc == 11) return true;                                        // semitono
                if ((pc == 2 || pc == 10) && d < 12 && Math.Min(h, pitch) < 60) return true; // tono nel grave
            }
            return false;
        }

        // ---------------- eventi ----------------

        // Note e pedale da "fromMs" a "toMs", in ordine di tempo (a parità: spegnimenti, controlli, attacchi)
        public static List<MidiEv> Events(Timeline tl, double fromMs, bool resume, double toMs, HashSet<Voice> only)
        {
            var ev = new List<MidiEv>();
            toMs = Math.Min(toMs, tl.TotalMs);
            var played = new List<Played>();
            foreach (var g in tl.Notes.Where(n => only == null || only.Contains(n.Elem.Voice)).GroupBy(n => n.Elem.Voice))
                played.AddRange(PlayVoice(g.Key, g.ToList()));

            // una nota ribattuta si stacca prima del nuovo attacco, anche con il legato
            foreach (var g in played.GroupBy(p => p.N.Channel * 128 + p.N.Pitch))
            {
                var l = g.OrderBy(p => p.On).ToList();
                for (int i = 0; i + 1 < l.Count; i++)
                    if (l[i + 1].On > l[i].On + 20 && l[i].Off > l[i + 1].On - 8) l[i].Off = Math.Max(l[i].On + 10, l[i + 1].On - 8);
            }

            foreach (var p in played)
            {
                var n = p.N;
                if (n.Ms >= toMs - 1) continue;
                // note già iniziate: si riprendono solo se resta abbastanza da sentire (la batteria mai)
                bool started = n.Ms < fromMs - 1;
                if (started && (!resume || n.Channel == 9 || p.Off < fromMs + 80)) continue;
                double on = started ? fromMs : Math.Max(fromMs, p.On);
                double off = Math.Max(on + 10, Math.Min(p.Off, toMs - 8));
                ev.Add(new MidiEv(on, 0x90 | n.Channel, n.Pitch, p.Vel));
                ev.Add(new MidiEv(off, 0x80 | n.Channel, n.Pitch, 0));
            }

            // le mani del pianoforte hanno un pedale solo: stesso strumento, stesso pedale su tutti i suoi canali
            foreach (var g in tl.Voices.Where(v => Pedal(v) && (only == null || only.Contains(v))).GroupBy(v => v.Program))
            {
                var set = new HashSet<Voice>(g);
                var chans = g.Select(v => tl.Channels[v]).Distinct().ToList();
                foreach (var s in PedalSpans(tl, tl.Notes.Where(n => set.Contains(n.Elem.Voice)).ToList()))
                {
                    double down = Math.Max(s.Down, fromMs), up = Math.Min(s.Up, toMs);
                    if (up <= down + 1) continue;
                    foreach (int c in chans) { ev.Add(new MidiEv(down, 0xB0 | c, 64, 127)); ev.Add(new MidiEv(up, 0xB0 | c, 64, 0)); }
                }
            }
            return ev.OrderBy(e => e.Ms).ThenBy(e => (e.Status & 0xF0) == 0x80 ? 0 : (e.Status & 0xF0) == 0xB0 ? 1 : 2).ToList();
        }
    }
}
