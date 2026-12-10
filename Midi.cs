// Riproduzione e esportazione MIDI.
//  - Timeline: il brano "srotolato" (ritornelli e finali alternativi) in eventi nota con tempi in tick e millisecondi.
//  - MidiOut: winmm.dll (midiOutShortMsg), di solito il sintetizzatore "Microsoft GS Wavetable Synth" di Windows.
//  - Player: un thread che invia gli eventi all'ora giusta; la finestra legge la posizione per evidenziare le note.
//  - MidiFile: file .mid di tipo 1 (una traccia per voce), 480 tick per semiminima.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CorbolMusic
{
    class NoteEvent
    {
        public long Tick, EndTick;
        public double Ms, EndMs;
        public int Channel, Pitch, Velocity;
        public Elem Elem, Last;   // Last: l'ultimo elemento, se la nota è legata a quelli dopo
    }

    class Timeline
    {
        public List<NoteEvent> Notes = new List<NoteEvent>();
        public List<int> Order = new List<int>();          // indici delle battute nell'ordine di esecuzione
        public List<long> OrderTick = new List<long>();    // tick d'inizio di ogni passo
        public List<double> OrderMs = new List<double>();
        public List<int> OrderTempo = new List<int>();
        public long TotalTicks;
        public double TotalMs;
        public Dictionary<Voice, int> Channels = new Dictionary<Voice, int>();
        public List<Voice> Voices = new List<Voice>();      // nell'ordine del brano (per il mixer)
        public List<Elem> Spans = new List<Elem>();  // per l'evidenziazione (anche le pause)
        public List<double> SpanStart = new List<double>(), SpanEnd = new List<double>();

        public static Timeline Build(Tune t)
        {
            var tl = new Timeline();
            tl.Voices.AddRange(t.Voices);
            int n = t.MeasureCount;
            if (n == 0) return tl;
            var refVoice = t.Voices.OrderByDescending(v => v.Measures.Count).First();
            Func<int, Measure> M = i => i < refVoice.Measures.Count ? refVoice.Measures[i] : null;

            // Finali alternativi: a quale finale appartiene ogni battuta
            var ending = new int[n];
            int curEnd = 0;
            for (int i = 0; i < n; i++)
            {
                var m = M(i);
                if (m == null) break;
                if (m.Ending > 0) curEnd = m.Ending;
                else if (m.RepeatStart) curEnd = 0;
                ending[i] = curEnd;
                if (curEnd > 0 && (m.RepeatEnd || m.EndBar == "||" || m.EndBar == "|]")) curEnd = 0;
            }

            // Ordine di esecuzione
            int idx = 0, start = 0, pass = 1, lastE = 0, guard = 0;
            var done = new HashSet<int>();
            while (idx < n && guard++ < 10000)
            {
                var m = M(idx);
                if (m != null && m.RepeatStart && idx != start && ending[idx] == 0) { start = idx; pass = 1; }
                int e = ending[idx];
                if (e != 0 && e != pass) { idx++; lastE = e; continue; }
                if (e == 0 && lastE != 0) { pass = 1; start = idx; }
                lastE = e;
                tl.Order.Add(idx);
                if (m != null && m.RepeatEnd && !done.Contains(idx)) { done.Add(idx); pass++; idx = start; lastE = 0; continue; }
                if (m != null && m.RepeatEnd) start = idx + 1;
                idx++;
            }

            // Canali: uno per voce, la batteria sul 10
            int nextCh = 0;
            foreach (var v in t.Voices)
            {
                int ch;
                if (v.Drums) ch = 9;
                else if (v.Channel >= 0 && v.Channel < 16) ch = v.Channel;
                else
                {
                    if (nextCh == 9) nextCh++;
                    ch = Math.Min(15, nextCh++);
                }
                tl.Channels[v] = ch;
            }

            // Tempi delle battute
            long tick = 0;
            double ms = 0;
            int tempo = t.Tempo;
            foreach (int mi in tl.Order)
            {
                var m = M(mi);
                if (m != null && m.Tempo > 0) tempo = m.Tempo;
                int len = t.Voices.Max(v => mi < v.Measures.Count ? v.Measures[mi].Length : 0);
                if (len <= 0 && m != null) len = t.BarLength(m.MeterNum, m.MeterDen);
                tl.OrderTick.Add(tick);
                tl.OrderMs.Add(ms);
                tl.OrderTempo.Add(tempo);
                tick += len;
                ms += len * 60000.0 / (Tune.Quarter * Math.Max(1, tempo));
            }
            tl.TotalTicks = tick;
            tl.TotalMs = ms;

            // Note, con le legature di valore unite in un'unica nota
            foreach (var v in t.Voices)
            {
                int ch = tl.Channels[v];
                var open = new Dictionary<int, NoteEvent>();   // altezza -> nota legata alla successiva
                for (int k = 0; k < tl.Order.Count; k++)
                {
                    int mi = tl.Order[k];
                    if (mi >= v.Measures.Count) { open.Clear(); continue; }
                    double msPerTick = 60000.0 / (Tune.Quarter * Math.Max(1, tl.OrderTempo[k]));
                    foreach (var el in v.Measures[mi].Elems)
                    {
                        long t0 = tl.OrderTick[k] + el.Start, t1 = t0 + el.Dur;
                        double m0 = tl.OrderMs[k] + el.Start * msPerTick, m1 = m0 + el.Dur * msPerTick;
                        tl.Spans.Add(el); tl.SpanStart.Add(m0); tl.SpanEnd.Add(m1);
                        if (el.IsRest) { open.Clear(); continue; }
                        var nextOpen = new Dictionary<int, NoteEvent>();
                        foreach (var h in el.Notes)
                        {
                            NoteEvent ne;
                            if (open.TryGetValue(h.Midi, out ne) && ne.EndTick == t0) { ne.EndTick = t1; ne.EndMs = m1; ne.Last = el; }
                            else
                            {
                                ne = new NoteEvent { Tick = t0, EndTick = t1, Ms = m0, EndMs = m1, Channel = ch, Pitch = Math.Max(0, Math.Min(127, h.Midi)), Velocity = Math.Max(1, Math.Min(127, el.Velocity)), Elem = el };
                                tl.Notes.Add(ne);
                            }
                            if (h.Tie) nextOpen[h.Midi] = ne;
                        }
                        open = nextOpen;
                    }
                }
            }
            tl.Notes.Sort((a, b) => a.Tick.CompareTo(b.Tick));
            return tl;
        }

        // Lo stesso brano senza alcune note (quelle che canta una voce)
        public Timeline Without(IEnumerable<NoteEvent> notes)
        {
            var skip = new HashSet<NoteEvent>(notes);
            if (skip.Count == 0) return this;
            var t = (Timeline)MemberwiseClone();
            t.Notes = Notes.Where(n => !skip.Contains(n)).ToList();
            return t;
        }

        // Passo di esecuzione da cui partire per suonare dalla battuta "measure"
        public double MsOfMeasure(int measure) { return MsOf(measure, 0); }

        // Istante di un punto qualsiasi: battuta e tick dentro la battuta (la prima volta che si suona)
        public double MsOf(int measure, int tick)
        {
            int k = Order.IndexOf(measure);
            return k >= 0 ? OrderMs[k] + tick * 60000.0 / (Tune.Quarter * Math.Max(1, OrderTempo[k])) : 0;
        }

        // Fine della battuta "last", per suonare da "first" a "last"
        public double EndMsOf(int first, int last)
        {
            int k = Order.IndexOf(first);
            if (k < 0) return TotalMs;
            int e = Order.IndexOf(last, k);
            return e >= 0 && e + 1 < OrderMs.Count ? OrderMs[e + 1] : TotalMs;
        }
    }

    static class Winmm
    {
        [DllImport("winmm.dll")] public static extern int midiOutOpen(out IntPtr h, uint dev, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] public static extern int midiOutClose(IntPtr h);
        [DllImport("winmm.dll")] public static extern int midiOutShortMsg(IntPtr h, uint msg);
        [DllImport("winmm.dll")] public static extern int midiOutReset(IntPtr h);
        [DllImport("winmm.dll")] public static extern int midiOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] public static extern int midiOutGetDevCaps(UIntPtr dev, ref MIDIOUTCAPS caps, int size);
        [DllImport("winmm.dll")] public static extern int timeBeginPeriod(int ms);
        [DllImport("winmm.dll")] public static extern int timeEndPeriod(int ms);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MIDIOUTCAPS
        {
            public ushort wMid, wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public ushort wTechnology, wVoices, wNotes, wChannelMask;
            public uint dwSupport;
        }

        public static List<string> OutputNames()
        {
            var list = new List<string>();
            int n = 0;
            try { n = midiOutGetNumDevs(); } catch { }
            for (int i = 0; i < n; i++)
            {
                var caps = new MIDIOUTCAPS();
                list.Add(midiOutGetDevCaps((UIntPtr)(uint)i, ref caps, Marshal.SizeOf(typeof(MIDIOUTCAPS))) == 0 ? caps.szPname : "MIDI " + (i + 1));
            }
            return list;
        }
    }

    // Uscita MIDI: dispositivo scelto nelle impostazioni (nome), altrimenti il mapper di Windows.
    class MidiOut : IDisposable
    {
        IntPtr h;
        public bool IsOpen { get { return h != IntPtr.Zero; } }
        public string Error;

        public MidiOut(string deviceName)
        {
            uint dev = 0xFFFFFFFF;   // MIDI_MAPPER
            var names = Winmm.OutputNames();
            int i = string.IsNullOrEmpty(deviceName) ? -1 : names.IndexOf(deviceName);
            if (i >= 0) dev = (uint)i;
            int r = Winmm.midiOutOpen(out h, dev, IntPtr.Zero, IntPtr.Zero, 0);
            if (r != 0 && dev != 0xFFFFFFFF) r = Winmm.midiOutOpen(out h, 0xFFFFFFFF, IntPtr.Zero, IntPtr.Zero, 0);
            if (r != 0) { h = IntPtr.Zero; Error = L.F("Impossibile aprire l'uscita MIDI (errore {0}).", "Could not open the MIDI output (error {0}).", r); }
        }

        public void Send(int status, int d1, int d2)
        {
            if (h != IntPtr.Zero) Winmm.midiOutShortMsg(h, (uint)(status | (d1 << 8) | (d2 << 16)));
        }

        public void AllOff()
        {
            for (int ch = 0; ch < 16; ch++)
            {
                Send(0xB0 | ch, 64, 0);   // pedale
                Send(0xB0 | ch, 123, 0);  // tutte le note spente
            }
        }

        public void Dispose()
        {
            if (h == IntPtr.Zero) return;
            try { AllOff(); Winmm.midiOutReset(h); Winmm.midiOutClose(h); } catch { }
            h = IntPtr.Zero;
        }
    }

    // Riproduzione: con un SoundFont attivo usa il motore audio (sintetizzatore integrato), altrimenti
    // un thread che manda gli eventi a un'uscita MIDI di Windows.
    class Player
    {
        Thread thread;
        volatile bool stop;
        readonly System.Collections.Concurrent.ConcurrentQueue<MidiEv> live = new System.Collections.Concurrent.ConcurrentQueue<MidiEv>();
        readonly Stopwatch sw = new Stopwatch();
        double startMs;
        AudioEngine engine;
        public Timeline Timeline { get; private set; }
        public double EndMs { get; private set; }            // dove finisce quello che si sta suonando
        public HashSet<Voice> Only { get; private set; }     // solo queste voci, o null = tutte
        public bool Playing { get { return engine != null ? engine.SequenceActive : thread != null && thread.IsAlive; } }
        public double PositionMs { get { return engine != null ? Math.Max(startMs, engine.PositionMs) : startMs + sw.Elapsed.TotalMilliseconds; } }
        public Sung[] Singing { get; private set; }          // le voci che stanno cantando, o null
        public event Action Finished;
        public string Error;

        // Eventi MIDI della timeline da "fromMs": programmi e controlli all'inizio, poi note (a parità di tempo prima gli spegnimenti)
        // resume: riprende le note lunghe già iniziate in "fromMs" (si parte da metà battuta); toMs e only: solo un pezzo, solo alcune voci
        public static List<MidiEv> BuildEvents(Timeline tl, double fromMs, bool resume = false, double toMs = double.MaxValue, HashSet<Voice> only = null)
        {
            var ev = new List<MidiEv>();
            for (int ch = 0; ch < 16; ch++) { ev.Add(new MidiEv(fromMs, 0xB0 | ch, 121, 0)); ev.Add(new MidiEv(fromMs, 0xB0 | ch, 7, 110)); ev.Add(new MidiEv(fromMs, 0xB0 | ch, 91, 40)); ev.Add(new MidiEv(fromMs, 0xB0 | ch, 10, 64)); ev.Add(new MidiEv(fromMs, 0xB0 | ch, 64, 0)); }
            foreach (var kv in tl.Channels) if (kv.Value != 9) ev.Add(new MidiEv(fromMs, 0xC0 | kv.Value, kv.Key.Program, 0));
            foreach (var kv in tl.Channels) ev.Add(new MidiEv(fromMs, 0xB0 | kv.Value, 7, kv.Key.Volume));
            if (Perform.Enabled)
            {
                foreach (var kv in Perform.Pans(tl)) ev.Add(new MidiEv(fromMs, 0xB0 | kv.Key, 10, kv.Value));
                ev.AddRange(Perform.Events(tl, fromMs, resume, toMs, only));
                return ev;
            }
            // esecuzione letterale
            var notes = new List<MidiEv>();
            foreach (var n in tl.Notes)
            {
                if (n.Ms >= toMs - 1 || (only != null && !only.Contains(n.Elem.Voice))) continue;
                // note già iniziate: si riprendono solo se resta abbastanza da sentire (la batteria mai)
                if (n.Ms < fromMs - 1 && (!resume || n.Channel == 9 || n.EndMs < fromMs + 80)) continue;
                double on = Math.Max(n.Ms, fromMs);
                notes.Add(new MidiEv(on, 0x90 | n.Channel, n.Pitch, n.Velocity));
                // si stacca un istante prima della nota successiva, così le note ribattute si sentono
                notes.Add(new MidiEv(Math.Max(on + 10, Math.Min(n.EndMs, toMs) - 8), 0x80 | n.Channel, n.Pitch, 0));
            }
            notes = notes.OrderBy(e => e.Ms).ThenBy(e => (e.Status & 0xF0) == 0x80 ? 0 : 1).ToList();
            ev.AddRange(notes);
            return ev;
        }

        // Avvia la riproduzione; sf2 = SoundFont da usare, o null per l'uscita MIDI "device"
        // sung = voci che cantano già pronte (solo con il SoundFont)
        public void Play(Timeline tl, double fromMs, string sf2, string device, double toMs = double.MaxValue, HashSet<Voice> only = null, List<Sung> sung = null)
        {
            toMs = Math.Min(toMs, tl.TotalMs);
            string err;
            Sung[] vox = null;
            if (sung != null && sung.Count > 0 && sf2 != null && AudioEngine.Get(sf2, out err) != null)
                vox = sung.Where(s => s.L != null && (only == null || only.Contains(s.Voice))).ToArray();
            var played = vox == null ? tl : tl.Without(vox.SelectMany(s => s.Replaced));
            PlayEvents(tl, BuildEvents(played, fromMs, true, toMs, only), fromMs, toMs, sf2, device, vox);
            Only = only;
        }

        // Suona una sequenza qualsiasi (es. brano + metronomo durante la registrazione) da "fromMs" a "endMs"
        public void PlayEvents(Timeline tl, List<MidiEv> ev, double fromMs, double endMs, string sf2, string device, Sung[] vox = null)
        {
            Stop();
            Timeline = tl;
            EndMs = endMs;
            Only = null;
            Singing = null;
            stop = false;
            startMs = fromMs;
            Error = null;

            if (sf2 != null)
            {
                string err;
                var eng = AudioEngine.Get(sf2, out err);
                if (eng != null)
                {
                    engine = eng;
                    eng.PlaySequence(ev.ToArray(), fromMs, endMs + 300, () => { if (engine == eng) RaiseFinished(); }, vox, endMs >= tl.TotalMs ? double.MaxValue : endMs);
                    Singing = vox;
                    return;
                }
                Error = err;   // si ripiega sul MIDI di Windows
            }
            engine = null;
            thread = new Thread(() =>
            {
                using (var o = new MidiOut(device))
                {
                    if (!o.IsOpen) { Error = o.Error; RaiseFinished(); return; }
                    Winmm.timeBeginPeriod(1);
                    try
                    {
                        sw.Restart();
                        int i = 0;
                        while (!stop)
                        {
                            double now = PositionMs;
                            while (i < ev.Count && ev[i].Ms <= now) { var e = ev[i++]; o.Send(e.Status, e.D1, e.D2); }
                            MidiEv le;
                            while (live.TryDequeue(out le)) o.Send(le.Status, le.D1, le.D2);
                            if (i >= ev.Count && now >= endMs) break;
                            double wait = i < ev.Count ? ev[i].Ms - now : endMs - now;
                            Thread.Sleep((int)Math.Max(1, Math.Min(10, wait)));
                        }
                        o.AllOff();
                    }
                    finally { Winmm.timeEndPeriod(1); }
                }
                sw.Stop();
                if (!stop) RaiseFinished();
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        void RaiseFinished() { var f = Finished; if (f != null) f(); }

        // Messaggio mandato subito durante la riproduzione (es. volume cambiato dal mixer)
        public void SendLive(int status, int d1, int d2)
        {
            var e = engine;
            if (e != null) e.Send(status, d1, d2);
            else if (thread != null && thread.IsAlive) live.Enqueue(new MidiEv(0, status, d1, d2));
        }

        public void Stop()
        {
            stop = true;
            if (engine != null) { var e = engine; engine = null; e.StopSequence(); }
            if (thread != null) { thread.Join(1000); thread = null; }
            MidiEv x;
            while (live.TryDequeue(out x)) { }
            sw.Stop();
        }

        // Anteprima di una nota o di un accordo (clic sullo spartito)
        public static void Preview(Elem el, int program, int channel, string sf2, string device, int volume = Voice.DefaultVolume)
        {
            if (el == null || el.IsRest) return;
            var notes = el.Notes.Select(h => h.Midi).ToList();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                var eng = sf2 != null ? AudioEngine.Get(sf2, out err) : null;
                if (eng != null)
                {
                    if (channel != 9) eng.Send(0xC0 | channel, program, 0);
                    eng.Send(0xB0 | channel, 7, volume);
                    foreach (var p in notes) eng.Send(0x90 | channel, p, 90);
                    Thread.Sleep(500);
                    foreach (var p in notes) eng.Send(0x80 | channel, p, 0);
                    return;
                }
                using (var o = new MidiOut(device))
                {
                    if (!o.IsOpen) return;
                    if (channel != 9) o.Send(0xC0 | channel, program, 0);
                    o.Send(0xB0 | channel, 7, volume);
                    foreach (var p in notes) o.Send(0x90 | channel, p, 90);
                    Thread.Sleep(450);
                    foreach (var p in notes) o.Send(0x80 | channel, p, 0);
                    Thread.Sleep(50);
                }
            });
        }
    }

    static class MidiFile
    {
        public static void Write(string path, Tune t, Timeline tl)
        {
            var tracks = new List<byte[]>();
            // Traccia 0: titolo, metro, tempo
            {
                var ev = new List<Tuple<long, byte[]>>();
                ev.Add(Tuple.Create(0L, Meta(0x03, Encoding.UTF8.GetBytes(t.Title ?? ""))));
                int den = t.MeterDen, dpow = 0;
                while ((1 << dpow) < den) dpow++;
                ev.Add(Tuple.Create(0L, Meta(0x58, new byte[] { (byte)t.MeterNum, (byte)dpow, 24, 8 })));
                int last = -1;
                for (int k = 0; k < tl.Order.Count; k++)
                {
                    int tempo = tl.OrderTempo[k];
                    if (tempo == last) continue;
                    last = tempo;
                    int us = 60000000 / Math.Max(1, tempo);
                    ev.Add(Tuple.Create(tl.OrderTick[k], Meta(0x51, new[] { (byte)(us >> 16), (byte)(us >> 8), (byte)us })));
                }
                tracks.Add(Track(ev, tl.TotalTicks));
            }
            foreach (var v in t.Voices)
            {
                int ch = tl.Channels[v];
                var ev = new List<Tuple<long, byte[]>>();
                ev.Add(Tuple.Create(0L, Meta(0x03, Encoding.UTF8.GetBytes(AbcParser.VoiceLabel(v)))));
                if (ch != 9) ev.Add(Tuple.Create(0L, new[] { (byte)(0xC0 | ch), (byte)v.Program }));
                ev.Add(Tuple.Create(0L, new[] { (byte)(0xB0 | ch), (byte)7, (byte)v.Volume }));
                // Testo cantato (meta evento 0x05) sulla prima nota di ogni attacco: al ritornello la strofa dopo
                var times = new Dictionary<Elem, int>();
                var lastTick = new Dictionary<Elem, long>();
                foreach (var n in tl.Notes.Where(x => x.Elem.Voice == v))
                {
                    var el = n.Elem;
                    long lt;
                    if (el.Lyrics.Count > 0 && !(lastTick.TryGetValue(el, out lt) && lt == n.Tick))
                    {
                        int k;
                        times.TryGetValue(el, out k);
                        times[el] = k + 1;
                        lastTick[el] = n.Tick;
                        var ly = k < el.Lyrics.Count && el.Lyrics[k] != null ? el.Lyrics[k] : el.Lyrics.Count == 1 ? el.Lyrics[0] : null;
                        if (ly != null && ly.Text.Length > 0) ev.Add(Tuple.Create(n.Tick, Meta(0x05, Encoding.UTF8.GetBytes(ly.Text))));
                    }
                    ev.Add(Tuple.Create(n.EndTick, new[] { (byte)(0x80 | ch), (byte)n.Pitch, (byte)0 }));
                    ev.Add(Tuple.Create(n.Tick, new[] { (byte)(0x90 | ch), (byte)n.Pitch, (byte)n.Velocity }));
                }
                tracks.Add(Track(ev, tl.TotalTicks));
            }
            using (var f = new BinaryWriter(File.Create(path)))
            {
                f.Write(Encoding.ASCII.GetBytes("MThd"));
                WriteBE(f, 6, 4);
                WriteBE(f, 1, 2);
                WriteBE(f, tracks.Count, 2);
                WriteBE(f, Tune.Quarter, 2);
                foreach (var tr in tracks)
                {
                    f.Write(Encoding.ASCII.GetBytes("MTrk"));
                    WriteBE(f, tr.Length, 4);
                    f.Write(tr);
                }
            }
        }

        static byte[] Meta(int type, byte[] data)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0xFF); ms.WriteByte((byte)type);
            WriteVar(ms, data.Length);
            ms.Write(data, 0, data.Length);
            return ms.ToArray();
        }

        static byte[] Track(List<Tuple<long, byte[]>> ev, long end)
        {
            // ordinamento stabile per tempo: a parità restano prima gli spegnimenti (aggiunti per primi)
            var sorted = ev.Select((e, i) => new { e, i }).OrderBy(x => x.e.Item1).ThenBy(x => (x.e.Item2[0] & 0xF0) == 0x80 ? 0 : 1).ThenBy(x => x.i).Select(x => x.e).ToList();
            var ms = new MemoryStream();
            long prev = 0;
            foreach (var e in sorted)
            {
                WriteVar(ms, (int)(e.Item1 - prev));
                prev = e.Item1;
                ms.Write(e.Item2, 0, e.Item2.Length);
            }
            WriteVar(ms, (int)Math.Max(0, end - prev));
            ms.Write(new byte[] { 0xFF, 0x2F, 0x00 }, 0, 3);
            return ms.ToArray();
        }

        static void WriteVar(Stream s, int v)
        {
            var b = new Stack<byte>();
            b.Push((byte)(v & 0x7F));
            while ((v >>= 7) > 0) b.Push((byte)((v & 0x7F) | 0x80));
            foreach (var x in b) s.WriteByte(x);
        }

        static void WriteBE(BinaryWriter f, int v, int bytes)
        {
            for (int i = bytes - 1; i >= 0; i--) f.Write((byte)(v >> (8 * i)));
        }
    }
}
