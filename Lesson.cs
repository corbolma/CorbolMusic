// Modalità lezione: imparare a suonare il brano sulla tastiera.
//  - "Ti aspetta": il brano si ferma su ogni nota (o accordo) finché non la suoni giusta; le altre voci le suona il programma.
//  - "A tempo": il brano va avanti alla velocità scelta e ogni nota viene giudicata: giusta, in anticipo, in ritardo, sbagliata, saltata.
//  - "Ti segue": suoni al tuo tempo e l'accompagnamento ti segue, come un pianista accompagnatore: il tempo si stima dalle
//    tue ultime note e se ti fermi l'accompagnamento aspetta sulla nota successiva.
//  - Mano: la voce (o le voci) che studi; le altre fanno da accompagnamento. Velocità in percentuale; le battute selezionate
//    sullo spartito sono il tratto da studiare, da ripetere a ciclo.
//  - Maestro AI: le statistiche dei giri (dove sbagli, cosa suoni al posto di cosa, dove esiti, se corri o rallenti) vanno
//    all'assistente, che risponde con consigli precisi e un esercizio su misura in ABC, da aprire in una scheda nuova.
//  - Diteggiatura suggerita (Fingering.cs) sopra le note della mano destra e sotto quelle della sinistra; il maestro AI la riceve.
//  - Microfono: per il pianoforte acustico (PianoMic.cs) al posto della tastiera MIDI, in tutti e tre i modi.
// LessonEngine non sa nulla della finestra: si prova anche da riga di comando (/lessontest).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Corbol;

namespace CorbolMusic
{
    // Un passo della lezione: le note da suonare insieme (stesso istante, anche delle due mani)
    class LessonStep
    {
        public int Index, Measure;
        public long Tick;
        public double Ms;                                   // ms del brano (al tempo scritto)
        public List<NoteEvent> Notes = new List<NoteEvent>();
        public HashSet<int> Pitches = new HashSet<int>();
        public List<Elem> Elems = new List<Elem>();
        // giro in corso ("Ti aspetta")
        public double ShownAt, DoneAt;
        public List<int> WrongKeys = new List<int>();
        // "Ti segue": quando è stato raggiunto (-1 mai), note suonate, tempo locale (frazione del tempo scritto) e ms reali dal passo raggiunto prima
        public double ReachedAt = -1, LocalRate, Gap;
        public HashSet<int> Played = new HashSet<int>();
    }

    // Una nota da suonare in modalità "A tempo"
    class LessonExpect
    {
        public NoteEvent Note;
        public LessonStep Step;
        public double T, TEnd;                              // ms della lezione (0 = inizio del tratto, velocità già applicata)
        public bool Done, Missed;
        public double Offset;                               // ms di anticipo (-) o ritardo (+)
    }

    class LessonBar
    {
        public int Measure, Notes, Hit, Wrong, Missed, Early, Late, Hesitations;
        public double OffsetSum, RateSum;
        public int OffsetN, RateN;
        public List<string> Details = new List<string>();
        public int Problems { get { return Wrong + Missed + Early + Late + Hesitations; } }
    }

    class LessonPass
    {
        public bool Wait, Follow, Complete;
        public int Speed;                                   // percentuale
        public int Tempo;                                   // "Ti segue": tempo tipico del giro, % del tempo scritto
        public int Notes, Hit, Wrong, Missed, Early, Late, Hesitations;
        public double Seconds;
        public SortedDictionary<int, LessonBar> Bars = new SortedDictionary<int, LessonBar>();
        // note giuste al primo colpo rispetto a tutto quello che si è suonato (note attese + note sbagliate)
        public int Score { get { return Notes + Wrong == 0 ? 0 : (int)Math.Round(100.0 * Hit / (Notes + Wrong)); } }
    }

    enum LessonHit { None, Good, Wrong }

    class LessonEngine
    {
        public readonly Tune Tune;
        public readonly Timeline Tl;
        public readonly HashSet<Voice> Student;
        public readonly int M0, M1;
        public readonly double StartMs, EndMs;              // tratto da studiare, ms del brano
        public readonly double Speed;                       // 1 = tempo scritto
        public readonly bool Wait, Follow;
        public bool Clocked { get { return !Wait && !Follow; } }   // "A tempo": il brano va avanti da solo con il player
        public readonly int BaseTempo;                       // tempo scritto all'inizio del tratto
        public readonly double Window;                      // tolleranza "A tempo" (ms della lezione)
        public readonly List<LessonStep> Steps = new List<LessonStep>();
        public readonly List<LessonExpect> Expects = new List<LessonExpect>();
        public readonly List<NoteEvent> Accomp = new List<NoteEvent>();   // note delle altre voci nel tratto
        public Dictionary<Elem, int[]> Fingers;              // diteggiatura mostrata sullo spartito (per il maestro AI), o null
        public readonly Dictionary<Elem, int> Marks = new Dictionary<Elem, int>();   // 1 giusta, 2 imprecisa, 3 sbagliata o saltata
        public int Current;                                 // passo da suonare ("Ti aspetta")
        public bool PassDone;
        readonly HashSet<int> pressed = new HashSet<int>();
        readonly List<Tuple<double, int>> extra = new List<Tuple<double, int>>();   // note sbagliate "A tempo": posizione, tasto
        double passStart;

        public double LengthMs { get { return L(EndMs); } }
        public double L(double tuneMs) { return (tuneMs - StartMs) / Speed; }

        public LessonEngine(Tune t, Timeline tl, HashSet<Voice> student, int m0, int m1, double speed, bool wait, bool follow = false)
        {
            Tune = t; Tl = tl; Student = student; Speed = Math.Max(0.1, speed); Follow = follow; Wait = wait && !follow;
            M0 = Math.Max(0, m0); M1 = Math.Max(M0, m1);
            StartMs = tl.MsOf(M0, 0);
            EndMs = M1 >= t.MeasureCount - 1 ? tl.TotalMs : tl.EndMsOf(M0, M1);
            if (EndMs <= StartMs) EndMs = tl.TotalMs;
            int k = Math.Max(0, tl.Order.IndexOf(M0));
            int tempo = k < tl.OrderTempo.Count ? tl.OrderTempo[k] : t.Tempo;
            BaseTempo = tempo;
            double quarter = 60000.0 / Math.Max(1, tempo) / Speed;
            Window = Math.Max(90, Math.Min(220, quarter * 0.3));

            var byTick = new Dictionary<long, LessonStep>();
            foreach (var n in tl.Notes)
            {
                if (n.Ms < StartMs - 0.5 || n.Ms >= EndMs - 0.5) continue;
                if (!student.Contains(n.Elem.Voice)) { Accomp.Add(n); continue; }
                LessonStep s;
                if (!byTick.TryGetValue(n.Tick, out s)) { s = new LessonStep { Tick = n.Tick, Ms = n.Ms, Measure = n.Elem.MeasureIndex }; byTick[n.Tick] = s; Steps.Add(s); }
                s.Notes.Add(n);
                s.Pitches.Add(n.Pitch);
                if (!s.Elems.Contains(n.Elem)) s.Elems.Add(n.Elem);
            }
            Steps.Sort((a, b) => a.Tick.CompareTo(b.Tick));
            for (int i = 0; i < Steps.Count; i++)
            {
                Steps[i].Index = i;
                foreach (var n in Steps[i].Notes) Expects.Add(new LessonExpect { Note = n, Step = Steps[i], T = L(n.Ms), TEnd = L(Math.Min(n.EndMs, EndMs)) });
            }
        }

        // Nuovo giro
        public void Reset(double now)
        {
            Current = 0;
            PassDone = Steps.Count == 0;
            pressed.Clear();
            extra.Clear();
            Marks.Clear();
            passStart = now;
            foreach (var s in Steps) { s.ShownAt = s.DoneAt = 0; s.WrongKeys.Clear(); s.ReachedAt = -1; s.LocalRate = s.Gap = 0; s.Played.Clear(); }
            reached.Clear();
            lastReached = -1;
            foreach (var e in Expects) { e.Done = e.Missed = false; e.Offset = 0; }
            if (Steps.Count > 0) Steps[0].ShownAt = now;
        }

        // ---------- "Ti aspetta" ----------

        // Tasto premuto all'istante "now" (ms reali); advanced: il passo è completo e si va al successivo
        public LessonHit PressWait(int key, double now, out bool advanced)
        {
            advanced = false;
            if (PassDone || Current >= Steps.Count) return LessonHit.None;
            var s = Steps[Current];
            if (Current > 0 && now - Steps[Current - 1].DoneAt < 100 && Steps[Current - 1].Pitches.Contains(key)) return LessonHit.None;   // eco o doppio attacco
            if (!s.Pitches.Contains(key)) { s.WrongKeys.Add(key); return LessonHit.Wrong; }
            pressed.Add(key);
            if (pressed.IsSupersetOf(s.Pitches))
            {
                s.DoneAt = now;
                foreach (var e in s.Elems) Marks[e] = s.WrongKeys.Count > 0 ? 2 : 1;
                pressed.Clear();
                Current++;
                advanced = true;
                if (Current >= Steps.Count) PassDone = true;
                else Steps[Current].ShownAt = now;
            }
            return LessonHit.Good;
        }

        // Accompagnamento dopo il passo "done" (-1 = inizio) fino al passo successivo, a partire dall'istante "now" (ms reali)
        public List<MidiEv> AccompAfter(int done, double now)
        {
            var ev = new List<MidiEv>();
            double from = done < 0 ? StartMs : Steps[done].Ms;
            double to = done + 1 < Steps.Count ? Steps[done + 1].Ms : EndMs;
            foreach (var n in Accomp)
            {
                if (n.Ms < from - 0.5 || n.Ms >= to - 0.5) continue;
                double on = now + (n.Ms - from) / Speed;
                double off = now + (Math.Min(n.EndMs, EndMs) - from) / Speed - 8;
                ev.Add(new MidiEv(on, 0x90 | n.Channel, n.Pitch, n.Velocity));
                ev.Add(new MidiEv(Math.Max(on + 30, off), 0x80 | n.Channel, n.Pitch, 0));
            }
            return ev;
        }

        // ---------- microfono ----------

        // Passi che il microfono deve cercare adesso, nell'ordine in cui provarli: il passo da suonare ("Ti aspetta"), i prossimi
        // tre ("Ti segue"), quelli intorno alla posizione dal più vicino ("A tempo"). Un attacco vale per un solo passo:
        // altrimenti le armoniche di una nota (il La2 contiene il La3) farebbero avanzare anche i passi dopo.
        // "Ti segue": i prossimi tre passi, dal primo; steps: indice del passo di ogni elemento.
        public List<HashSet<int>> Listening(double pos) { List<int> steps; return Listening(pos, out steps); }

        public List<HashSet<int>> Listening(double pos, out List<int> steps)
        {
            var list = new List<HashSet<int>>();
            steps = new List<int>();
            if (Wait) { if (!PassDone) { list.Add(Steps[Current].Pitches); steps.Add(Current); } }
            else if (Follow) { for (int j = Current; j < Math.Min(Steps.Count, Current + 3); j++) { list.Add(Steps[j].Pitches); steps.Add(j); } }
            else
                foreach (var g in Expects.Where(e => !e.Done && !e.Missed && Math.Abs(e.T - pos) <= Window * 1.5).GroupBy(e => e.Step).OrderBy(g => Math.Abs(g.Key.Ms - (StartMs + pos * Speed))))
                    list.Add(new HashSet<int>(g.Select(e => e.Note.Pitch)));
            return list;
        }

        // ---------- "Ti segue" ----------

        readonly object fl = new object();                   // la posizione la legge anche il thread dell'accompagnamento
        double anchorScore, anchorReal, cap, rate;
        int lastReached = -1;
        readonly List<int> reached = new List<int>();
        public double Rate { get { lock (fl) return rate; } }   // tempo stimato, frazione del tempo scritto

        // Inizio del giro: l'eventuale introduzione dell'accompagnamento parte dopo "delay" ms alla velocità scelta,
        // poi si aspetta la prima nota
        public void StartFollow(double now, double delay)
        {
            lock (fl) { anchorScore = StartMs; anchorReal = now + delay; rate = Speed; cap = Steps.Count > 0 ? Steps[0].Ms : EndMs; }
        }

        // Posizione nel brano (ms al tempo scritto) all'istante reale "real": va avanti al tempo stimato,
        // ma non supera il prossimo passo da suonare finché non lo suoni
        public double ScorePos(double real)
        {
            lock (fl) return Math.Min(cap, anchorScore + Math.Max(0, real - anchorReal) * rate);
        }

        // Tasto premuto all'istante "now"; reachedStep: si è raggiunto un passo nuovo (si può saltare fino a 2 passi)
        public LessonHit PressFollow(int key, double now, out bool reachedStep, int target = -1)
        {
            reachedStep = false;
            // un'altra nota dell'accordo appena raggiunto
            if (lastReached >= 0)
            {
                var l = Steps[lastReached];
                if (l.Pitches.Contains(key) && !l.Played.Contains(key) && now - l.ReachedAt < 250) { l.Played.Add(key); MarkReached(l); return LessonHit.Good; }
            }
            if (PassDone) return LessonHit.None;
            // passo scelto da chi ascolta (microfono), altrimenti il primo che contiene la nota
            var order = Enumerable.Range(Current, Math.Max(0, Math.Min(Steps.Count, Current + 3) - Current)).ToList();
            if (target >= Current && target < Current + 3 && target < Steps.Count) { order.Remove(target); order.Insert(0, target); }
            foreach (int j in order)
                if (Steps[j].Pitches.Contains(key))
                {
                    // un passo nuovo non arriva prima di un terzo del tempo previsto (né prima di 100 ms): è un'eco o un doppio attacco
                    if (lastReached >= 0 && now - Steps[lastReached].ReachedAt < Math.Max(100, (Steps[j].Ms - Steps[lastReached].Ms) / Math.Max(0.25, Rate) * 0.33))
                        return LessonHit.None;
                    Reach(j, key, now);
                    reachedStep = true;
                    return LessonHit.Good;
                }
            Steps[Current].WrongKeys.Add(key);
            return LessonHit.Wrong;
        }

        void Reach(int j, int key, double now)
        {
            for (int i = Current; i < j; i++) foreach (var e in Steps[i].Elems) Marks[e] = 3;   // saltati
            var s = Steps[j];
            s.ReachedAt = now;
            s.Played.Add(key);
            double newRate;
            lock (fl) newRate = rate;
            if (lastReached >= 0)
            {
                var prev = Steps[lastReached];
                s.Gap = now - prev.ReachedAt;
                if (s.Gap > 30) s.LocalRate = (s.Ms - prev.Ms) / s.Gap;
                // tempo stimato sulle ultime note (fino a 4 passi indietro, almeno 300 ms), smorzato
                var from = Steps[reached[Math.Max(0, reached.Count - 4)]];
                double span = now - from.ReachedAt;
                if (span >= 300 && s.Ms > from.Ms)
                {
                    double est = Math.Max(0.25, Math.Min(1.6, (s.Ms - from.Ms) / span));
                    newRate = 0.5 * newRate + 0.5 * est;
                }
            }
            lock (fl)
            {
                rate = newRate;
                anchorScore = s.Ms;
                anchorReal = now;
                cap = j + 1 < Steps.Count ? Steps[j + 1].Ms : EndMs;
            }
            reached.Add(j);
            lastReached = j;
            Current = j + 1;
            if (Current >= Steps.Count) PassDone = true;
            MarkReached(s);
        }

        void MarkReached(LessonStep s)
        {
            bool full = s.Pitches.All(p => s.Played.Contains(p)) && s.WrongKeys.Count == 0;
            foreach (var e in s.Elems) Marks[e] = full ? 1 : 2;
        }

        // "Ti segue": quanto è lontano dall'istante reale "now" il passo j, se stai andando a tempo; null prima della prima nota
        // o se sei in ritardo (ti eri fermato: vale il passo che si aspettava). Serve quando due passi hanno le stesse note:
        // dopo un accordo sbagliato, l'accordo giusto identico che segue va al suo posto.
        public Func<int, double> FollowTimeCost(double now)
        {
            if (!Follow || lastReached < 0 || Current + 1 >= Steps.Count) return null;
            double posU;
            lock (fl) posU = anchorScore + Math.Max(0, now - anchorReal) * rate;   // senza fermarsi sul passo atteso
            double gap = Steps[Current + 1].Ms - Steps[Current].Ms;
            if (posU > Steps[Current + 1].Ms + gap) return null;
            return j => Math.Abs(Steps[Math.Min(Steps.Count - 1, Current + j)].Ms - posU);
        }

        // Ms reali che mancano alla fine del tratto dopo l'ultimo passo, al tempo stimato
        public double TailMs { get { return Steps.Count == 0 ? 0 : (EndMs - Steps[Steps.Count - 1].Ms) / Math.Max(0.25, Rate); } }

        // Eventi dell'accompagnamento in ms del brano: li manda FollowScheduler quando la posizione li raggiunge
        public List<MidiEv> FollowEvents()
        {
            var ev = new List<MidiEv>();
            foreach (var n in Accomp)
            {
                ev.Add(new MidiEv(n.Ms, 0x90 | n.Channel, n.Pitch, n.Velocity));
                ev.Add(new MidiEv(Math.Max(n.Ms + 30, Math.Min(n.EndMs, EndMs) - 8), 0x80 | n.Channel, n.Pitch, 0));
            }
            return ev.OrderBy(e => e.Ms).ThenBy(e => (e.Status & 0xF0) == 0x80 ? 0 : 1).ToList();
        }

        // ---------- "A tempo" ----------

        public LessonHit PressTempo(int key, double pos)
        {
            if (PassDone || pos < -Window) return LessonHit.None;   // durante il conteggio non si giudica
            LessonExpect best = null;
            foreach (var e in Expects)
            {
                if (e.Done || e.Missed || e.Note.Pitch != key || Math.Abs(e.T - pos) > Window) continue;
                if (best == null || Math.Abs(e.T - pos) < Math.Abs(best.T - pos)) best = e;
            }
            if (best == null) { extra.Add(Tuple.Create(pos, key)); return LessonHit.Wrong; }
            best.Done = true;
            best.Offset = pos - best.T;
            int mark = Math.Abs(best.Offset) > Window * 0.5 ? 2 : 1;
            int old;
            if (!Marks.TryGetValue(best.Note.Elem, out old) || old < mark) Marks[best.Note.Elem] = mark;
            return LessonHit.Good;
        }

        // Le note passate senza essere suonate diventano "saltate"; true se ce ne sono di nuove
        public bool Sweep(double pos)
        {
            bool changed = false;
            foreach (var e in Expects)
            {
                if (e.Done || e.Missed || e.T + Window >= pos) continue;
                e.Missed = true;
                Marks[e.Note.Elem] = 3;
                changed = true;
            }
            return changed;
        }

        // Note della lezione che suonano ora, o stanno per arrivare (per la tastiera e lo spartito)
        public IEnumerable<LessonExpect> Around(double pos)
        {
            return Expects.Where(e => e.T - Window <= pos && pos < Math.Max(e.TEnd, e.T + Window));
        }

        // Eventi da suonare "A tempo": accompagnamento, metronomo e conteggio, in ms della lezione
        public List<MidiEv> TempoEvents(bool accompany, bool metronome, bool countIn, out double countInMs)
        {
            var only = new HashSet<Voice>(accompany ? Tune.Voices.Where(v => !Student.Contains(v)) : new Voice[0]);
            var ev = new List<MidiEv>();
            foreach (var e in Player.BuildEvents(Tl, StartMs, true, EndMs, only))
                ev.Add(new MidiEv(Math.Max(0, L(e.Ms)), e.Status, e.D1, e.D2));
            // battute del tratto: inizio, durata e suddivisione in tempi
            var beats = new List<double>();
            var downbeat = new HashSet<double>();
            double firstBeat = 0;
            int firstCount = 0;
            for (int k = 0; k < Tl.Order.Count; k++)
            {
                double b0 = Tl.OrderMs[k], b1 = k + 1 < Tl.OrderMs.Count ? Tl.OrderMs[k + 1] : Tl.TotalMs;
                if (b1 <= StartMs + 0.5 || b0 >= EndMs - 0.5) continue;
                int beatTicks, count;
                BeatOfMeasure(Tl.Order[k], out beatTicks, out count);
                double beatMs = beatTicks * 60000.0 / (Tune.Quarter * Math.Max(1, Tl.OrderTempo[k]));
                if (beats.Count == 0) { firstBeat = beatMs / Speed; firstCount = count; }
                for (int i = 0; i < count && b0 + i * beatMs < b1 - 1; i++)
                {
                    double t = L(b0 + i * beatMs);
                    if (t < -1) continue;
                    beats.Add(t);
                    if (i == 0) downbeat.Add(t);
                }
            }
            countInMs = countIn && firstCount > 0 ? firstBeat * firstCount : 0;
            var clicks = new List<Tuple<double, bool>>();
            for (int i = 0; i < firstCount && countInMs > 0; i++) clicks.Add(Tuple.Create(-countInMs + i * firstBeat, i == 0));
            if (metronome) foreach (var t in beats) clicks.Add(Tuple.Create(t, downbeat.Contains(t)));
            foreach (var c in clicks)
            {
                int note = c.Item2 ? 76 : 77;
                ev.Add(new MidiEv(c.Item1, 0x99, note, c.Item2 ? 105 : 80));
                ev.Add(new MidiEv(c.Item1 + 60, 0x89, note, 0));
            }
            return ev.OrderBy(e => e.Ms).ThenBy(e => (e.Status & 0xF0) == 0x80 ? 0 : 1).ToList();
        }

        // ---------- risultati ----------

        // Fine del giro (complete) o interruzione alla posizione "pos" ("A tempo") / all'istante "now" ("Ti aspetta").
        // null se non si è suonato niente.
        public LessonPass EndPass(bool complete, double now)
        {
            var p = new LessonPass { Wait = Wait, Follow = Follow, Complete = complete, Speed = (int)Math.Round(Speed * 100) };
            Func<int, LessonBar> bar = m =>
            {
                LessonBar b;
                if (!p.Bars.TryGetValue(m, out b)) { b = new LessonBar { Measure = m }; p.Bars[m] = b; }
                return b;
            };
            if (Wait)
            {
                int done = PassDone ? Steps.Count : Current;
                if (done == 0) return null;
                for (int i = 0; i < done; i++)
                {
                    var s = Steps[i];
                    var b = bar(s.Measure);
                    b.Notes += s.Pitches.Count;
                    if (s.WrongKeys.Count == 0) b.Hit += s.Pitches.Count;
                    else
                    {
                        b.Hit += Math.Max(0, s.Pitches.Count - s.WrongKeys.Count);
                        b.Wrong += s.WrongKeys.Count;
                        b.Details.Add("expected " + Names(s.Pitches) + " at beat " + Beat(s.Elems[0]) + ", played " + string.Join(" ", s.WrongKeys.Distinct().Select(Name)) + " first");
                    }
                    // esitazione: molto più del tempo che c'è tra la nota prima e questa (al primo passo ci si prepara)
                    if (i > 0)
                    {
                        double gap = (s.Ms - Steps[i - 1].Ms) / Speed, waited = s.DoneAt - Steps[i - 1].DoneAt;
                        if (waited > gap + Math.Max(900, gap * 1.5))
                        {
                            b.Hesitations++;
                            b.Details.Add("hesitated " + (waited / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s before " + Names(s.Pitches) + " at beat " + Beat(s.Elems[0]) + " (expected about " + (gap / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s)");
                        }
                    }
                }
                double end = PassDone ? Steps[Steps.Count - 1].DoneAt : now;
                p.Seconds = Math.Max(0, end - passStart) / 1000;
            }
            else if (Follow)
            {
                if (reached.Count == 0) return null;
                var rates = Steps.Where(s => s.ReachedAt >= 0 && s.LocalRate > 0).Select(s => s.LocalRate).OrderBy(x => x).ToList();
                double med = rates.Count > 0 ? rates[rates.Count / 2] : Speed;
                p.Tempo = (int)Math.Round(med * 100);
                int upto = complete || PassDone ? Steps.Count : Current;
                for (int i = 0; i < upto; i++)
                {
                    var s = Steps[i];
                    var b = bar(s.Measure);
                    b.Notes += s.Pitches.Count;
                    if (s.ReachedAt < 0) { b.Missed += s.Pitches.Count; b.Details.Add("skipped " + Names(s.Pitches) + " at beat " + Beat(s.Elems[0])); continue; }
                    int played = s.Pitches.Count(x => s.Played.Contains(x));
                    if (played < s.Pitches.Count)
                    {
                        b.Missed += s.Pitches.Count - played;
                        b.Details.Add("chord " + Names(s.Pitches) + " at beat " + Beat(s.Elems[0]) + " without " + Names(s.Pitches.Where(x => !s.Played.Contains(x))));
                    }
                    b.Hit += Math.Max(0, played - s.WrongKeys.Count);
                    if (s.WrongKeys.Count > 0)
                    {
                        b.Wrong += s.WrongKeys.Count;
                        b.Details.Add("expected " + Names(s.Pitches) + " at beat " + Beat(s.Elems[0]) + ", played " + string.Join(" ", s.WrongKeys.Distinct().Select(Name)) + " first");
                    }
                    if (s.LocalRate > 0)
                    {
                        b.RateSum += s.LocalRate;
                        b.RateN++;
                        // esitazione: rallentato a meno della metà del tuo tempo tipico, con una pausa vera
                        if (s.LocalRate < med * 0.5 && s.Gap >= 700)
                        {
                            b.Hesitations++;
                            b.Details.Add("slowed down to " + (int)Math.Round(s.LocalRate * 100) + "% before " + Names(s.Pitches) + " at beat " + Beat(s.Elems[0]) + " (pause of " + (s.Gap / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s)");
                        }
                    }
                }
                double end = Steps[reached[reached.Count - 1]].ReachedAt;
                p.Seconds = Math.Max(0, end - passStart) / 1000;
            }
            else
            {
                if (complete) Sweep(double.MaxValue);
                double limit = complete ? double.MaxValue : now - Window;
                var judged = Expects.Where(e => e.T < limit && (e.Done || e.Missed)).ToList();
                if (judged.Count == 0 && extra.Count == 0) return null;
                var used = new HashSet<LessonExpect>();
                foreach (var x in extra.Where(x => x.Item1 < limit))
                {
                    int m; string beat;
                    Locate(x.Item1, out m, out beat);
                    var b = bar(m);
                    b.Wrong++;
                    // nota sbagliata al posto di una saltata lì vicino: "suonato F5 invece di E5"
                    var instead = judged.Where(e => e.Missed && !used.Contains(e) && Math.Abs(e.T - x.Item1) <= Window * 2).OrderBy(e => Math.Abs(e.T - x.Item1)).FirstOrDefault();
                    if (instead != null) { used.Add(instead); b.Details.Add("played " + Name(x.Item2) + " instead of " + Name(instead.Note.Pitch) + " at beat " + Beat(instead.Note.Elem)); }
                    else b.Details.Add("extra wrong note " + Name(x.Item2) + " near beat " + beat);
                }
                foreach (var e in judged)
                {
                    var b = bar(e.Note.Elem.MeasureIndex);
                    b.Notes++;
                    if (e.Missed)
                    {
                        b.Missed++;
                        if (!used.Contains(e)) b.Details.Add("missed " + Name(e.Note.Pitch) + " at beat " + Beat(e.Note.Elem));
                        continue;
                    }
                    b.Hit++;
                    b.OffsetSum += e.Offset;
                    b.OffsetN++;
                    if (e.Offset < -Window * 0.5) { b.Early++; b.Details.Add(Name(e.Note.Pitch) + " at beat " + Beat(e.Note.Elem) + " early by " + (int)(-e.Offset) + " ms"); }
                    else if (e.Offset > Window * 0.5) { b.Late++; b.Details.Add(Name(e.Note.Pitch) + " at beat " + Beat(e.Note.Elem) + " late by " + (int)e.Offset + " ms"); }
                }
                p.Seconds = Math.Max(0, Math.Min(now, LengthMs)) / 1000;
            }
            foreach (var b in p.Bars.Values)
            {
                p.Notes += b.Notes; p.Hit += b.Hit; p.Wrong += b.Wrong; p.Missed += b.Missed;
                p.Early += b.Early; p.Late += b.Late; p.Hesitations += b.Hesitations;
            }
            return p;
        }

        // ---------- mappa degli errori ----------

        public const int HeatPasses = 3;

        // Per ogni battuta suonata negli ultimi giri: problemi (sbagliate, saltate, fuori tempo, esitazioni) per nota e quanti sono.
        // I giri più recenti pesano di più (1, 1/2, 1/3...).
        public static Dictionary<int, double> Heat(List<LessonPass> history, out Dictionary<int, int> problems)
        {
            var num = new Dictionary<int, double>();
            var den = new Dictionary<int, double>();
            problems = new Dictionary<int, int>();
            int age = 0;
            for (int i = history.Count - 1; i >= 0 && age < HeatPasses; i--, age++)
            {
                double w = 1.0 / (age + 1);
                foreach (var b in history[i].Bars.Values)
                {
                    double n, d;
                    num.TryGetValue(b.Measure, out n);
                    den.TryGetValue(b.Measure, out d);
                    num[b.Measure] = n + w * b.Problems;
                    den[b.Measure] = d + w * Math.Max(1, b.Notes);
                    if (age == 0) problems[b.Measure] = b.Problems;
                    else if (!problems.ContainsKey(b.Measure)) problems[b.Measure] = 0;
                }
            }
            return num.ToDictionary(kv => kv.Key, kv => kv.Value / den[kv.Key]);
        }

        // ---------- tempo che sale da solo ----------

        public const int CleanToRaise = 3, BadToLower = 2, AutoStep = 5, AutoMin = 40, AutoMax = 100;

        // Giro pulito: niente note sbagliate, saltate o esitazioni, al massimo una nota fuori tempo ogni 20
        public static bool Clean(LessonPass p)
        {
            return p.Complete && p.Wrong == 0 && p.Missed == 0 && p.Hesitations == 0 && p.Early + p.Late <= Math.Max(1, p.Notes / 20);
        }

        // Giri completi alla velocità attuale, dall'ultimo cambio di velocità (quelli interrotti non contano)
        static List<LessonPass> AtSpeed(List<LessonPass> history, int speed)
        {
            var l = new List<LessonPass>();
            for (int i = history.Count - 1; i >= 0 && history[i].Speed == speed; i--) if (history[i].Complete) l.Add(history[i]);
            return l;   // dal più recente
        }

        // Giri puliti di fila alla velocità attuale
        public static int CleanStreak(List<LessonPass> history, int speed)
        {
            int n = 0;
            foreach (var p in AtSpeed(history, speed)) { if (!Clean(p)) break; n++; }
            return n;
        }

        // Velocità per il prossimo giro: +5% dopo 3 giri puliti di fila (fino al 100%), -5% dopo 2 giri sotto il 70% (fino al 40%)
        public static int NextSpeed(List<LessonPass> history, int speed)
        {
            var l = AtSpeed(history, speed);
            if (speed < AutoMax && CleanStreak(history, speed) >= CleanToRaise) return Math.Min(AutoMax, speed + AutoStep);
            if (speed > AutoMin && l.Count >= BadToLower && l.Take(BadToLower).All(p => p.Score < 70)) return Math.Max(AutoMin, speed - AutoStep);
            return speed;
        }

        // ---------- nomi e posizioni ----------

        static readonly string[] SharpNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        static readonly string[] FlatNames = { "C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B" };

        public string Name(int midi) { return (Tune.Key.Fifths < 0 ? FlatNames : SharpNames)[((midi % 12) + 12) % 12] + (midi / 12 - 1); }
        string Names(IEnumerable<int> pitches) { var l = pitches.OrderBy(x => x).Select(Name).ToList(); return l.Count == 1 ? l[0] : "[" + string.Join(" ", l) + "]"; }

        // Durata di un tempo (in tick) e tempi per battuta: 6/8 si conta in 2, 9/8 in 3...
        void BeatOfMeasure(int measure, out int beatTicks, out int count)
        {
            int num = Tune.MeterNum, den = Tune.MeterDen, len = 0;
            foreach (var v in Tune.Voices)
                if (measure < v.Measures.Count) { num = v.Measures[measure].MeterNum; den = v.Measures[measure].MeterDen; len = Math.Max(len, v.Measures[measure].Length); break; }
            bool compound = den == 8 && num % 3 == 0 && num > 3;
            beatTicks = compound ? 720 : Tune.Whole / Math.Max(1, den);
            if (len <= 0) len = Tune.BarLength(num, den);
            count = Math.Max(1, (int)Math.Round((double)len / beatTicks));
        }

        string Beat(Elem e)
        {
            int beatTicks, count;
            BeatOfMeasure(e.MeasureIndex, out beatTicks, out count);
            return (1 + (double)e.Start / beatTicks).ToString("0.##", CultureInfo.InvariantCulture);
        }

        // Battuta e tempo di una posizione della lezione
        void Locate(double pos, out int measure, out string beat)
        {
            double ms = StartMs + pos * Speed;
            int k = 0;
            for (int i = 0; i < Tl.OrderMs.Count; i++) if (Tl.OrderMs[i] <= ms + 0.5) k = i; else break;
            measure = k < Tl.Order.Count ? Tl.Order[k] : M0;
            int beatTicks, count;
            BeatOfMeasure(measure, out beatTicks, out count);
            double tick = (ms - (k < Tl.OrderMs.Count ? Tl.OrderMs[k] : 0)) * Tune.Quarter * Math.Max(1, k < Tl.OrderTempo.Count ? Tl.OrderTempo[k] : Tune.Tempo) / 60000.0;
            beat = (1 + Math.Max(0, tick) / beatTicks).ToString("0.#", CultureInfo.InvariantCulture);
        }

        // ---------- per il maestro AI ----------

        public string Report(List<LessonPass> history, string hand)
        {
            var sb = new StringBuilder();
            sb.Append("Practice report from CorbolMusic. The user is learning to play this tune on a keyboard; the app checks every note.\n");
            sb.Append("Practised part: ").Append(hand).Append(" (voices: ").Append(string.Join(", ", Student.Select(v => "\"" + AbcParser.VoiceLabel(v) + "\" clef=" + v.Clef))).Append("), bars ").Append(M0 + 1).Append('-').Append(M1 + 1).Append(".\n");
            sb.Append("Written tempo: quarter=").Append(Tune.Tempo).Append(". Current practice speed: ").Append((int)Math.Round(Speed * 100)).Append("%.\n");
            sb.Append("Modes: \"wait\" = the score stops on each note until the right keys are pressed (no time pressure; a hesitation is a long pause before a note); ")
              .Append("\"play-along\" = the tune runs at the chosen speed and timing is judged (tolerance about ").Append((int)Window).Append(" ms); ")
              .Append("\"follow\" = the user plays at their own tempo and the accompaniment follows them (tempo given as % of the written tempo; a hesitation is a sudden slow-down with a pause).\n\n");
            sb.Append("Passes this session: ").Append(history.Count).Append(".\n");
            int first = Math.Max(0, history.Count - 8);
            for (int i = first; i < history.Count; i++)
            {
                var p = history[i];
                sb.Append("Pass ").Append(i + 1).Append(" (").Append(p.Wait ? "wait" : p.Follow ? "follow" : "play-along").Append(", speed ").Append(p.Speed).Append("%, ").Append(p.Complete ? "complete" : "stopped early").Append(", ")
                  .Append(p.Seconds.ToString("0", CultureInfo.InvariantCulture)).Append(" s): ").Append(p.Notes).Append(" notes, right first time ").Append(p.Hit).Append(" (score ").Append(p.Score).Append("%), wrong ").Append(p.Wrong)
                  .Append(", missed ").Append(p.Missed).Append(", early ").Append(p.Early).Append(", late ").Append(p.Late).Append(", hesitations ").Append(p.Hesitations);
                if (p.Follow) sb.Append(", typical tempo ").Append(p.Tempo).Append("% of written (quarter about ").Append((int)Math.Round(BaseTempo * p.Tempo / 100.0)).Append(")");
                sb.Append(".\n");
            }
            var last = history[history.Count - 1];
            sb.Append("\nLatest pass, bars with problems:\n");
            bool any = false;
            Func<LessonBar, int> barTempo = b => b.RateN > 0 ? (int)Math.Round(100 * b.RateSum / b.RateN) : 0;
            Func<LessonBar, bool> tempoOff = b => last.Follow && b.RateN > 0 && last.Tempo > 0 && Math.Abs(barTempo(b) - last.Tempo) > last.Tempo * 0.2;
            foreach (var b in last.Bars.Values.Where(b => b.Problems > 0 || tempoOff(b) || (b.OffsetN > 2 && Math.Abs(b.OffsetSum / b.OffsetN) > Window * 0.35)))
            {
                any = true;
                sb.Append("- Bar ").Append(b.Measure + 1).Append(": ").Append(b.Notes).Append(" notes");
                if (b.Wrong > 0) sb.Append(", ").Append(b.Wrong).Append(" wrong");
                if (b.Missed > 0) sb.Append(", ").Append(b.Missed).Append(" missed");
                if (b.Early > 0) sb.Append(", ").Append(b.Early).Append(" early");
                if (b.Late > 0) sb.Append(", ").Append(b.Late).Append(" late");
                if (b.Hesitations > 0) sb.Append(", ").Append(b.Hesitations).Append(" hesitations");
                if (b.OffsetN > 2) { int avg = (int)Math.Round(b.OffsetSum / b.OffsetN); sb.Append(", average timing ").Append(avg >= 0 ? "+" : "").Append(avg).Append(" ms"); }
                if (tempoOff(b)) sb.Append(", tempo ").Append(barTempo(b)).Append("% of written (").Append(barTempo(b) < last.Tempo ? "slower" : "faster").Append(" than your typical ").Append(last.Tempo).Append("%)");
                // nei ritornelli la stessa battuta si suona due volte: errori uguali raggruppati
                if (b.Details.Count > 0) sb.Append(". ").Append(string.Join("; ", b.Details.GroupBy(x => x).Select(g => g.Count() > 1 ? g.Key + " (x" + g.Count() + ", repeats)" : g.Key).Take(6)));
                string fing = BarFingering(b.Measure);
                if (fing != null) sb.Append(". Fingering shown on the score: ").Append(fing);
                sb.Append(".\n");
            }
            if (!any) sb.Append("(none)\n");
            var clean = last.Bars.Values.Where(b => b.Problems == 0).Select(b => b.Measure + 1).ToList();
            if (clean.Count > 0) sb.Append("Clean bars in the latest pass: ").Append(Ranges(clean)).Append(".\n");
            if (history.Count > 1)
            {
                var total = new Dictionary<int, int>();
                foreach (var p in history) foreach (var b in p.Bars.Values) { int c; total.TryGetValue(b.Measure, out c); total[b.Measure] = c + b.Problems; }
                var worst = total.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Take(5).ToList();
                if (worst.Count > 0) sb.Append("Across all passes, bars with most problems: ").Append(string.Join(", ", worst.Select(kv => "bar " + (kv.Key + 1) + " (" + kv.Value + ")"))).Append(".\n");
            }
            return sb.ToString();
        }

        // Diteggiatura della battuta come la vede l'utente: "E5(3) C5(1) [A3(5) C4(3) E4(1)]"
        string BarFingering(int measure)
        {
            if (Fingers == null) return null;
            var parts = new List<string>();
            foreach (var v in Tune.Voices.Where(x => Student.Contains(x)))
            {
                if (measure >= v.Measures.Count) continue;
                foreach (var el in v.Measures[measure].Elems)
                {
                    int[] f;
                    if (el.IsRest || !Fingers.TryGetValue(el, out f)) continue;
                    var notes = el.Notes.Select((h, i) => new { h.Midi, F = i < f.Length ? f[i] : 0 }).Where(x => x.F > 0).OrderBy(x => x.Midi).Select(x => Name(x.Midi) + "(" + x.F + ")").ToList();
                    if (notes.Count == 1) parts.Add(notes[0]); else if (notes.Count > 1) parts.Add("[" + string.Join(" ", notes) + "]");
                }
            }
            return parts.Count > 0 ? string.Join(" ", parts) : null;
        }

        static string Ranges(List<int> n)
        {
            var parts = new List<string>();
            for (int i = 0; i < n.Count; )
            {
                int j = i;
                while (j + 1 < n.Count && n[j + 1] == n[j] + 1) j++;
                parts.Add(j > i ? n[i] + "-" + n[j] : n[i].ToString());
                i = j + 1;
            }
            return string.Join(", ", parts);
        }

        public const string CoachSystem = @"You are a warm, encouraging and very concrete piano teacher inside CorbolMusic, a Windows app where the user learns to play a tune on a MIDI keyboard (or the on-screen / PC keyboard) while the app checks every note.
You receive the tune in ABC notation and a report of the user's practice passes, bar by bar: wrong notes with what was expected and what was played, missed notes, early or late notes, hesitations.
Reply in {LANG}. Plain text, no markdown headings, no tables, no bold; short paragraphs or lines starting with ""- "". At most about 180 words before the exercise.
1. One sentence on what is going well, specific, with numbers from the report.
2. The 1-3 most important problems, citing bar numbers and note names as the user knows them (in Italian: Do Re Mi Fa Sol La Si, with # and b). For each: the probable cause (a leap, a change of hand position, a black key, a rhythm, coordination between the hands...) and a precise fix: fingering (1 = thumb ... 5 = little finger), hand position, and how to practise it (slowly, hands separately, in small chunks, rhythm variations, stop-and-prepare).
3. A plan for the next 10 minutes in the app: which bars to select on the score and repeat, ""Ti aspetta"" (wait) or ""A tempo"" (play-along) mode, which speed % to start from. The app has an ""Auto"" tempo option that raises the speed by 5% after 3 clean passes in a row (up to 100%) and lowers it by 5% after 2 passes below 70%: recommend keeping it on rather than inventing a different rule. Write a self-correcting text only once: never write ""..., I mean ..."".
Then write ONE short targeted exercise, 4-8 bars, in a single ```abc block: X:1, a T: title starting with ""Esercizio:"" (""Exercise:"" in English), M:, L:, Q: (slow), the same K: as the tune, one voice for the practised hand (if both hands were practised: V:1 clef=treble and V:2 clef=bass), %%MIDI program 0. Build it from the exact notes of the hardest passage: isolate the difficult leap, chord change or rhythm, repeat it, vary it, then put it back in context. Every bar must add up exactly to the meter. No fingering or text annotations inside the ABC: give the fingering in your text.
When the report gives the fingering shown on the score (computed by the app), use the same finger numbers in your advice, because the user sees them; change one only if it is clearly bad for that passage, and then say why.
If the report shows almost no problems, congratulate briefly, suggest raising the speed or moving from wait mode to play-along (or to both hands), and make the exercise a slightly harder variation.";

        // ---------- prova da riga di comando ----------

        // /lessontest brano.abc [voce] [ask]: simula un giro "Ti aspetta" e uno "A tempo" con errori, stampa risultati e
        // resoconto; con "ask" manda il resoconto al maestro AI configurato.
        public static int CliTest(Tune t, string[] args)
        {
            var tl = Timeline.Build(t);
            int vi = 0;
            if (args.Length > 2) int.TryParse(args[2], out vi);
            var student = new HashSet<Voice> { t.Voices[Math.Max(0, Math.Min(t.Voices.Count - 1, vi))] };
            var history = new List<LessonPass>();

            var w = new LessonEngine(t, tl, student, 0, t.MeasureCount - 1, 0.7, true);
            Console.WriteLine("wait: steps=" + w.Steps.Count + " expects=" + w.Expects.Count + " accomp=" + w.Accomp.Count + " lengthMs=" + w.LengthMs.ToString("0"));
            w.Reset(0);
            double now = 0;
            int accompEv = w.AccompAfter(-1, 0).Count;
            for (int i = 0; i < w.Steps.Count; i++)
            {
                var s = w.Steps[i];
                now += (i == 0 ? 500 : (s.Ms - w.Steps[i - 1].Ms) / w.Speed) + 20;
                bool adv;
                if (i % 7 == 3) { var r = w.PressWait(s.Pitches.Max() + 1, now, out adv); if (r != LessonHit.Wrong || adv) { Console.WriteLine("FAIL wrong key accepted"); return 1; } now += 300; }
                if (i % 11 == 5) now += 3000;
                int n = 0;
                foreach (int p in s.Pitches)
                {
                    var r = w.PressWait(p, now, out adv);
                    n++;
                    if (r != LessonHit.Good || adv != (n == s.Pitches.Count)) { Console.WriteLine("FAIL step " + i + " r=" + r + " adv=" + adv); return 1; }
                }
                accompEv += w.AccompAfter(i, now).Count;
            }
            if (!w.PassDone) { Console.WriteLine("FAIL pass not done"); return 1; }
            var p1 = w.EndPass(true, now);
            history.Add(p1);
            Console.WriteLine("wait pass: notes=" + p1.Notes + " hit=" + p1.Hit + " wrong=" + p1.Wrong + " hes=" + p1.Hesitations + " score=" + p1.Score + "% seconds=" + p1.Seconds.ToString("0.0") + " accompEvents=" + accompEv + " (expected " + w.Accomp.Count * 2 + ")");
            if (accompEv != w.Accomp.Count * 2) { Console.WriteLine("FAIL accompaniment events"); return 1; }

            var a = new LessonEngine(t, tl, student, 0, t.MeasureCount - 1, 0.7, false);
            a.Fingers = Fingering.Suggest(student.First(), student.First().Clef != Clef.Bass);
            double countIn;
            var ev = a.TempoEvents(true, true, true, out countIn);
            Console.WriteLine("tempo: window=" + a.Window.ToString("0") + " countIn=" + countIn.ToString("0") + " events=" + ev.Count + " noteOns=" + ev.Count(e => (e.Status & 0xF0) == 0x90 && (e.Status & 15) != 9) + " clicks=" + ev.Count(e => e.Status == 0x99));
            a.Reset(0);
            var rnd = new Random(1);
            var presses = new List<Tuple<double, int>>();
            int skip = 0, late = 0, wrongP = 0;
            for (int i = 0; i < a.Expects.Count; i++)
            {
                var e = a.Expects[i];
                if (i % 13 == 4) { skip++; continue; }
                if (i % 17 == 8) { wrongP++; presses.Add(Tuple.Create(e.T + 10, e.Note.Pitch + 2)); continue; }
                double off = i % 9 == 2 ? a.Window * 0.8 : rnd.Next(-25, 25);
                if (i % 9 == 2) late++;
                presses.Add(Tuple.Create(e.T + off, e.Note.Pitch));
            }
            foreach (var pr in presses.OrderBy(x => x.Item1)) { a.Sweep(pr.Item1); a.PressTempo(pr.Item2, pr.Item1); }
            var p2 = a.EndPass(true, a.LengthMs);
            history.Add(p2);
            Console.WriteLine("tempo pass: notes=" + p2.Notes + " hit=" + p2.Hit + " wrong=" + p2.Wrong + " missed=" + p2.Missed + " late=" + p2.Late + " early=" + p2.Early + " score=" + p2.Score + "%  (simulated: skipped " + skip + ", wrong " + wrongP + ", late " + late + ")");
            // tempo automatico: 3 giri puliti -> +5%, 2 giri brutti -> -5%, i giri interrotti non contano
            Func<int, bool, int, LessonPass> mk = (sp, ok, score) => new LessonPass { Speed = sp, Complete = true, Notes = 40, Hit = ok ? 40 : score * 40 / 100, Wrong = ok ? 0 : 40 - score * 40 / 100 };
            var h = new List<LessonPass> { mk(70, true, 100), mk(70, true, 100) };
            int s1 = NextSpeed(h, 70);
            h.Add(new LessonPass { Speed = 70, Complete = false, Notes = 10, Wrong = 3 });
            h.Add(mk(70, true, 100));
            int s2 = NextSpeed(h, 70);
            h.Add(mk(75, false, 60));
            int s3 = NextSpeed(h, 75);
            h.Add(mk(75, false, 65));
            int s4 = NextSpeed(h, 75);
            h.Add(mk(70, true, 100)); h.Add(mk(70, false, 90)); h.Add(mk(70, true, 100)); h.Add(mk(70, true, 100));
            int s5 = NextSpeed(h, 70);
            int s6 = NextSpeed(new List<LessonPass> { mk(100, true, 100), mk(100, true, 100), mk(100, true, 100) }, 100);
            Console.WriteLine("auto tempo: " + s1 + " " + s2 + " " + s3 + " " + s4 + " " + s5 + " " + s6 + " (expected 70 75 75 70 70 100)");
            if (s1 != 70 || s2 != 75 || s3 != 75 || s4 != 70 || s5 != 70 || s6 != 100) { Console.WriteLine("FAIL auto tempo"); return 1; }

            // "Ti segue": prima metà al 60% del tempo scritto, poi al 90%; un passo saltato, una nota sbagliata, una pausa
            var fo = new LessonEngine(t, tl, student, 0, t.MeasureCount - 1, 0.7, false, true);
            fo.Reset(0);
            fo.StartFollow(0, 0);
            double p0 = fo.ScorePos(100000);
            if (Math.Abs(p0 - fo.Steps[0].Ms) > 0.5) { Console.WriteLine("FAIL follow: position must wait at the first note, got " + p0); return 1; }
            double fnow = 1000, rateHalf = 0;
            // si salta un passo diverso dal successivo (un accordo ripetuto saltato non si distingue da quello dopo)
            int skipIdx = 10;
            while (skipIdx + 2 < fo.Steps.Count && fo.Steps[skipIdx].Pitches.Overlaps(fo.Steps[skipIdx + 1].Pitches)) skipIdx++;
            int half = fo.Steps.Count / 2;
            for (int i = 0; i < fo.Steps.Count; i++)
            {
                var s = fo.Steps[i];
                double r = i < half ? 0.6 : 0.9;
                if (i > 0) fnow += (s.Ms - fo.Steps[i - 1].Ms) / r;
                if (i == 12) fnow += 3000;
                if (i == skipIdx) continue;
                bool rs;
                if (i == 20 && fo.PressFollow(20, fnow - 50, out rs) != LessonHit.Wrong) { Console.WriteLine("FAIL follow wrong key"); return 1; }
                int k2 = 0;
                foreach (int p in s.Pitches)
                {
                    var res = fo.PressFollow(p, fnow, out rs);
                    if (res != LessonHit.Good || rs != (k2 == 0)) { Console.WriteLine("FAIL follow step " + i + " res=" + res + " reached=" + rs); return 1; }
                    k2++;
                }
                if (i + 1 < fo.Steps.Count)
                {
                    double capPos = fo.ScorePos(fnow + 100000), mid = fo.ScorePos(fnow + 100);
                    if (Math.Abs(capPos - fo.Steps[i + 1].Ms) > 0.5 || mid < s.Ms) { Console.WriteLine("FAIL follow position step " + i); return 1; }
                }
                if (i == half - 1) rateHalf = fo.Rate;
            }
            var pf = fo.EndPass(true, fnow);
            history.Add(pf);
            Console.WriteLine("follow: rate after slow half=" + rateHalf.ToString("0.00", CultureInfo.InvariantCulture) + " (0.60) end=" + fo.Rate.ToString("0.00", CultureInfo.InvariantCulture) + " (0.90) typical=" + pf.Tempo + "% notes=" + pf.Notes + " hit=" + pf.Hit + " wrong=" + pf.Wrong + " missed=" + pf.Missed + " hes=" + pf.Hesitations + " events=" + fo.FollowEvents().Count + " (" + fo.Accomp.Count * 2 + ")");
            if (Math.Abs(rateHalf - 0.6) > 0.08 || Math.Abs(fo.Rate - 0.9) > 0.08 || pf.Wrong != 1 || pf.Missed != fo.Steps[skipIdx].Pitches.Count || pf.Hesitations != 1) { Console.WriteLine("FAIL follow results"); return 1; }

            Dictionary<int, int> probs;
            var heat = Heat(history, out probs);
            Console.WriteLine("heat: " + string.Join(" ", heat.OrderBy(kv => kv.Key).Select(kv => (kv.Key + 1) + "=" + kv.Value.ToString("0.00", CultureInfo.InvariantCulture) + "/" + probs[kv.Key])));
            if (heat.Count == 0 || heat.Values.Any(x => x < 0 || double.IsNaN(x))) { Console.WriteLine("FAIL heat"); return 1; }

            string report = a.Report(history, "voice " + AbcParser.VoiceLabel(student.First()));
            Console.WriteLine();
            Console.WriteLine(report);
            if (args.Any(x => x == "ask"))
            {
                string missing;
                var prov = AiSettings.Create(out missing);
                if (prov == null) { Console.WriteLine(missing); return 2; }
                var req = new AiRequest { System = CoachSystem.Replace("{LANG}", "Italian") };
                req.Messages.Add(new AiMessage("user", "The tune being studied:\n```abc\n" + System.IO.File.ReadAllText(args[1], Encoding.UTF8).Replace("\r\n", "\n").Trim() + "\n```\n\n" + report));
                var res = prov.Run(req, null, CancellationToken.None);
                if (!res.Ok) { Console.WriteLine("ERROR " + res.Error); return 1; }
                string msg;
                string abc = Composer.ExtractAbc(res.Text, out msg);
                Console.WriteLine("---- coach ----");
                Console.WriteLine(msg);
                if (abc != null)
                {
                    var ex = AbcParser.Parse(abc);
                    Console.WriteLine("---- exercise: " + ex.Title + " errors=" + ex.Errors.Count + " warnings=" + ex.Warnings.Count);
                    Console.WriteLine(abc);
                }
                else Console.WriteLine("(no exercise)");
            }
            return 0;
        }
    }

    // Accompagnamento in "Ti aspetta": gli eventi arrivano a pezzi (fino al passo successivo) e partono all'ora giusta
    class AccompScheduler : IDisposable
    {
        readonly Action<int, int, int> send;
        readonly Func<double> clock;
        readonly List<MidiEv> pending = new List<MidiEv>();
        readonly HashSet<int> sounding = new HashSet<int>();   // canale << 8 | nota
        readonly object lk = new object();
        readonly Thread thread;
        volatile bool stop;

        public AccompScheduler(Action<int, int, int> send, Func<double> clock)
        {
            this.send = send;
            this.clock = clock;
            thread = new Thread(Run) { IsBackground = true, Name = "CorbolMusic lesson", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        void Run()
        {
            Winmm.timeBeginPeriod(1);
            try
            {
                var due = new List<MidiEv>();
                while (!stop)
                {
                    double now = clock();
                    due.Clear();
                    lock (lk)
                    {
                        for (int i = 0; i < pending.Count; )
                            if (pending[i].Ms <= now) { due.Add(pending[i]); pending.RemoveAt(i); } else i++;
                        foreach (var e in due)
                        {
                            int id = (e.Status & 15) << 8 | e.D1;
                            if ((e.Status & 0xF0) == 0x90 && e.D2 > 0) sounding.Add(id); else sounding.Remove(id);
                        }
                    }
                    foreach (var e in due.OrderBy(x => x.Ms).ThenBy(x => (x.Status & 0xF0) == 0x80 ? 0 : 1)) try { send(e.Status, e.D1, e.D2); } catch { }
                    Thread.Sleep(2);
                }
            }
            finally { Winmm.timeEndPeriod(1); }
        }

        public void Add(IEnumerable<MidiEv> ev) { lock (lk) pending.AddRange(ev); }

        // Si è andati avanti prima del previsto: le note dell'accompagnamento ancora da suonare partono subito
        public void Hurry()
        {
            double now = clock();
            lock (lk)
                for (int i = 0; i < pending.Count; i++)
                {
                    var e = pending[i];
                    if ((e.Status & 0xF0) == 0x90 && e.Ms > now) { double d = e.Ms - now; pending[i] = new MidiEv(now, e.Status, e.D1, e.D2); ShiftOff(e.Status & 15, e.D1, d); }
                }
        }

        void ShiftOff(int ch, int pitch, double d)
        {
            for (int i = 0; i < pending.Count; i++)
            {
                var e = pending[i];
                if ((e.Status & 0xF0) == 0x80 && (e.Status & 15) == ch && e.D1 == pitch) { pending[i] = new MidiEv(Math.Max(clock() + 30, e.Ms - d), e.Status, e.D1, e.D2); return; }
            }
        }

        // Toglie tutto e spegne le note che suonano
        public void Clear()
        {
            List<int> off;
            lock (lk) { pending.Clear(); off = sounding.ToList(); sounding.Clear(); }
            foreach (int id in off) try { send(0x80 | (id >> 8), id & 0xFF, 0); } catch { }
        }

        public void Dispose() { Clear(); stop = true; }
    }

    // Accompagnamento in "Ti segue": manda gli eventi (in ms del brano) quando la posizione stimata li raggiunge
    class FollowScheduler : IDisposable
    {
        readonly Action<int, int, int> send;
        readonly Func<double> clock;
        Func<double, double> pos;
        List<MidiEv> ev = new List<MidiEv>();
        int idx;
        readonly HashSet<int> sounding = new HashSet<int>();
        readonly object lk = new object();
        volatile bool stop;

        public FollowScheduler(Action<int, int, int> send, Func<double> clock)
        {
            this.send = send;
            this.clock = clock;
            new Thread(Run) { IsBackground = true, Name = "CorbolMusic follow", Priority = ThreadPriority.AboveNormal }.Start();
        }

        public void Start(List<MidiEv> events, Func<double, double> scorePos)
        {
            Clear();
            lock (lk) { ev = events; idx = 0; pos = scorePos; }
        }

        void Run()
        {
            Winmm.timeBeginPeriod(1);
            try
            {
                var due = new List<MidiEv>();
                while (!stop)
                {
                    due.Clear();
                    lock (lk)
                        if (pos != null)
                        {
                            double p = pos(clock());
                            while (idx < ev.Count && ev[idx].Ms <= p)
                            {
                                var e = ev[idx++];
                                bool on = (e.Status & 0xF0) == 0x90 && e.D2 > 0;
                                if (on && e.Ms < p - 250) continue;   // salto in avanti: le note rimaste indietro non si suonano più
                                int id = (e.Status & 15) << 8 | e.D1;
                                if (on) sounding.Add(id); else sounding.Remove(id);
                                due.Add(e);
                            }
                        }
                    foreach (var e in due) try { send(e.Status, e.D1, e.D2); } catch { }
                    Thread.Sleep(2);
                }
            }
            finally { Winmm.timeEndPeriod(1); }
        }

        public void Clear()
        {
            List<int> off;
            lock (lk) { pos = null; ev = new List<MidiEv>(); idx = 0; off = sounding.ToList(); sounding.Clear(); }
            foreach (int id in off) try { send(0x80 | (id >> 8), id & 0xFF, 0); } catch { }
        }

        public void Dispose() { Clear(); stop = true; }
    }

    partial class MainForm
    {
        readonly ToolStrip lessonStrip = new ToolStrip();
        readonly ToolStripButton bLesson = new ToolStripButton();
        readonly ToolStripLabel lsTitle = new ToolStripLabel();
        readonly Label lsInfo = new Label();   // riga sotto la barra: cosa fare, risultati dei giri
        readonly ToolStripComboBox lsMode = new ToolStripComboBox(), lsHand = new ToolStripComboBox(), lsSpeed = new ToolStripComboBox();
        readonly ToolStripButton lsLoop = new ToolStripButton { CheckOnClick = true }, lsAccomp = new ToolStripButton { CheckOnClick = true }, lsAuto = new ToolStripButton { CheckOnClick = true }, lsMap = new ToolStripButton { CheckOnClick = true };
        readonly ToolStripButton lsStart = new ToolStripButton(), lsCoach = new ToolStripButton(), lsExercise = new ToolStripButton(), lsClose = new ToolStripButton();
        readonly System.Windows.Forms.Timer lessonRestart = new System.Windows.Forms.Timer { Interval = 1600 };
        readonly ToolStripButton lsMic = new ToolStripButton { CheckOnClick = true };
        // Sullo spartito: le dita suggerite, i nomi delle note o niente (impostazione "lesson.labels": fingers, notes, none)
        readonly ToolStripDropDownButton lsFingers = new ToolStripDropDownButton();
        readonly ToolStripMenuItem lsShowFingers = new ToolStripMenuItem(), lsShowNotes = new ToolStripMenuItem(), lsShowNone = new ToolStripMenuItem();
        string lessonLabels = "fingers";
        readonly HashSet<Voice> lessonLeft = new HashSet<Voice>();   // voci suonate con la mano sinistra (diteggiatura)
        Dictionary<Elem, int[]> lessonFingers;
        MicRecorder lessonMic;
        PianoListener piano;
        readonly Stopwatch micClock = new Stopwatch();
        readonly System.Windows.Forms.Timer micTimer = new System.Windows.Forms.Timer { Interval = 100 };
        readonly Dictionary<int, double> micMarks = new Dictionary<int, double>();   // tasto acceso dal microfono -> quando
        bool micWarned;
        static readonly int[] Speeds = { 40, 45, 50, 55, 60, 65, 70, 75, 80, 85, 90, 95, 100, 110, 120 };
        static readonly Color LessonGood = Color.FromArgb(22, 163, 74), LessonClose = Color.FromArgb(217, 119, 6), LessonBad = Color.FromArgb(220, 38, 38);
        const char LessonGlyph = '';   // tocco (Segoe MDL2 "Education")

        readonly List<HashSet<Voice>> lessonHands = new List<HashSet<Voice>>();
        readonly List<string> lessonHandNames = new List<string>();
        bool lessonOn;
        volatile bool lessonRunning;
        LessonEngine lesson;
        string lessonHand;
        readonly Stopwatch lessonClock = new Stopwatch();
        AccompScheduler accomp;
        FollowScheduler follower;
        readonly System.Windows.Forms.Timer followEnd = new System.Windows.Forms.Timer();   // "Ti segue": fine dell'accompagnamento dopo l'ultima nota
        readonly List<LessonPass> lessonHistory = new List<LessonPass>();
        string lessonKey, lessonExercise;
        TuneDoc lessonDoc;
        CancellationTokenSource coachCancel;
        bool lessonFilling;

        double LessonNow { get { return lessonClock.Elapsed.TotalMilliseconds; } }

        void BuildLesson()
        {
            bLesson.Image = Glyphs.Make(LessonGlyph, S(20), Color.FromArgb(40, 40, 40));
            bLesson.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            bLesson.Click += delegate { ShowLesson(!lessonOn); };
            tool.Items.Insert(tool.Items.IndexOf(bRec) + 1, bLesson);

            lessonStrip.Dock = DockStyle.Top;
            lessonStrip.GripStyle = ToolStripGripStyle.Hidden;
            lessonStrip.RenderMode = ToolStripRenderMode.System;
            lessonStrip.BackColor = Color.FromArgb(240, 249, 244);
            lessonStrip.Padding = new Padding(S(6), S(2), S(6), S(2));
            lessonStrip.Visible = false;
            lsTitle.Font = new Font("Segoe UI Semibold", 9f);
            lsTitle.ForeColor = LessonGood;
            foreach (var c in new[] { lsMode, lsHand, lsSpeed })
            {
                c.DropDownStyle = ComboBoxStyle.DropDownList;
                c.AutoSize = false;
                c.DropDownClosed += delegate { BeginInvoke((Action)delegate { if (livePanel.Visible) keys.Focus(); }); };
            }
            lsMode.Width = S(120);
            lsHand.Width = S(140);
            lsSpeed.Width = S(64);
            lsMode.SelectedIndexChanged += delegate { if (!lessonFilling) { Settings.Set("lesson.mode", lsMode.SelectedIndex); LessonSettingChanged(); } };
            lsHand.SelectedIndexChanged += delegate { if (!lessonFilling && lsHand.SelectedIndex >= 0) { Settings.Set("lesson.hand", lessonHandNames[lsHand.SelectedIndex]); UpdateFingers(); LessonSettingChanged(); } };
            lsSpeed.SelectedIndexChanged += delegate { if (!lessonFilling) { Settings.Set("lesson.speed", Speeds[Math.Max(0, lsSpeed.SelectedIndex)]); LessonSettingChanged(); } };
            lsLoop.Checked = Settings.Get("lesson.loop", true);
            lsLoop.CheckedChanged += delegate { Settings.Set("lesson.loop", lsLoop.Checked); };
            lsAuto.Checked = Settings.Get("lesson.auto", true);
            lsAuto.CheckedChanged += delegate { Settings.Set("lesson.auto", lsAuto.Checked); };
            lsMap.Checked = Settings.Get("lesson.map", true);
            lsMap.CheckedChanged += delegate { Settings.Set("lesson.map", lsMap.Checked); UpdateBarMap(); };
            // prima c'era solo il pulsante Dita (acceso o spento)
            lessonLabels = Settings.Get("lesson.labels", Settings.Get("lesson.fingers", true) ? "fingers" : "none");
            if (lessonLabels != "notes" && lessonLabels != "none") lessonLabels = "fingers";
            lsShowFingers.Tag = "fingers"; lsShowNotes.Tag = "notes"; lsShowNone.Tag = "none";
            foreach (var mi in new[] { lsShowFingers, lsShowNotes, lsShowNone })
            {
                var item = mi;
                item.Click += delegate { lessonLabels = (string)item.Tag; Settings.Set("lesson.labels", lessonLabels); UpdateLabelsButton(); UpdateFingers(); };
            }
            lsFingers.DropDownItems.AddRange(new ToolStripItem[] { lsShowFingers, lsShowNotes, lsShowNone });
            lsFingers.DropDown.ShowItemToolTips = true;
            lsMic.Checked = Settings.Get("lesson.mic", false);
            lsMic.CheckedChanged += delegate
            {
                Settings.Set("lesson.mic", lsMic.Checked);
                if (lessonRunning) { if (lsMic.Checked) StartLessonMic(); else StopLessonMic(); }
                UpdateMicButton();
            };
            micTimer.Tick += delegate { MicTick(); };
            lsAccomp.Checked = Settings.Get("lesson.accomp", true);
            lsAccomp.CheckedChanged += delegate { Settings.Set("lesson.accomp", lsAccomp.Checked); LessonSettingChanged(); };
            lsStart.Font = new Font("Segoe UI Semibold", 9f);
            lsStart.Click += delegate { LessonToggle(); };
            lsCoach.Image = Glyphs.Make(LessonGlyph, S(16), Color.FromArgb(124, 58, 237));
            lsCoach.ForeColor = Color.FromArgb(124, 58, 237);
            lsCoach.Click += delegate { LessonCoach(); };
            lsExercise.ForeColor = Color.FromArgb(124, 58, 237);
            lsExercise.Visible = false;
            lsExercise.Click += delegate { if (lessonExercise != null) NewTuneFromText(lessonExercise); };
            lsClose.Alignment = ToolStripItemAlignment.Right;
            lsClose.Click += delegate { ShowLesson(false); };
            lsInfo.Dock = DockStyle.Top;
            lsInfo.Height = S(22);
            lsInfo.AutoEllipsis = true;
            lsInfo.TextAlign = ContentAlignment.MiddleLeft;
            lsInfo.Padding = new Padding(S(10), 0, S(6), 0);
            lsInfo.BackColor = Color.FromArgb(240, 249, 244);
            lsInfo.ForeColor = Color.FromArgb(30, 30, 30);
            lsInfo.Visible = false;
            lessonStrip.Items.AddRange(new ToolStripItem[]
            {
                lsTitle, lsMode, lsMic, new ToolStripSeparator(), lsHand, lsSpeed, lsAuto, lsLoop, lsAccomp, lsMap, lsFingers, new ToolStripSeparator(),
                lsStart, new ToolStripSeparator(), lsCoach, lsExercise, lsClose
            });
            livePanel.Controls.Add(lsInfo);        // aggiunta prima: sta sotto la barra
            livePanel.Controls.Add(lessonStrip);
            lessonRestart.Tick += delegate { LessonNextPass(); };
            FormClosed += delegate { StopLessonMic(); if (accomp != null) accomp.Dispose(); if (follower != null) follower.Dispose(); if (coachCancel != null) coachCancel.Cancel(); };
            followEnd.Tick += delegate { followEnd.Stop(); if (lessonRunning && lesson != null && lesson.Follow && lesson.PassDone) LessonPassDone(); };
        }

        void ApplyLessonTexts()
        {
            bLesson.Text = L.T("Lezione", "Lesson");
            bLesson.ToolTipText = L.T("Impara a suonare il brano: ti aspetta su ogni nota o ti segue a tempo, a mani separate e più lento. Poi il maestro AI ti dà consigli ed esercizi.",
                                      "Learn to play the tune: it waits for each note or follows you in time, hands separately and slower. Then the AI teacher gives you tips and exercises.");
            lsTitle.Text = L.T("Lezione:", "Lesson:");
            lessonFilling = true;
            lsMode.Items.Clear();
            lsMode.Items.AddRange(new object[] { L.T("Ti aspetta", "Waits for you"), L.T("A tempo", "In time"), L.T("Ti segue", "Follows you") });
            lsMode.SelectedIndex = Math.Max(0, Math.Min(2, Settings.Get("lesson.mode", 0)));
            lsMode.ToolTipText = L.T("Ti aspetta: lo spartito si ferma su ogni nota finché non la suoni giusta.\nA tempo: il brano va avanti e ogni nota viene giudicata (giusta, in anticipo, in ritardo, sbagliata).\nTi segue: suoni al tuo tempo e l'accompagnamento ti segue; se ti fermi, ti aspetta.",
                                     "Waits for you: the score stops on each note until you play it right.\nIn time: the tune moves on and every note is judged (right, early, late, wrong).\nFollows you: play at your own tempo and the accompaniment follows you; if you stop, it waits.");
            lsSpeed.Items.Clear();
            foreach (int sp in Speeds) lsSpeed.Items.Add(sp + "%");
            int want = Settings.Get("lesson.speed", 70);
            lsSpeed.SelectedIndex = Math.Max(0, Array.IndexOf(Speeds, want) >= 0 ? Array.IndexOf(Speeds, want) : Array.IndexOf(Speeds, 70));
            lsSpeed.ToolTipText = L.T("Velocità rispetto al tempo scritto", "Speed compared with the written tempo");
            lessonFilling = false;
            lsHand.ToolTipText = L.T("Cosa suoni tu: il resto lo suona il programma (se l'accompagnamento è acceso)", "What you play: the rest is played by the app (if accompaniment is on)");
            lsMic.ToolTipText = L.T("Ascolta il pianoforte acustico dal microfono, al posto della tastiera MIDI. Meglio in una stanza silenziosa, con il microfono vicino al pianoforte; se l'accompagnamento è acceso, usa le cuffie (il microfono non deve sentirlo). Il microfono è quello scelto nel menu del pulsante Registra.",
                                    "Listen to the acoustic piano through the microphone, instead of the MIDI keyboard. Best in a quiet room with the microphone near the piano; if the accompaniment is on, use headphones (the microphone must not hear it). The microphone is the one chosen in the Record button menu.");
            UpdateMicButton();
            lsShowFingers.Text = "✋ " + L.T("Dita (diteggiatura)", "Fingers (fingering)");
            lsShowNotes.Text = "♪ " + L.T("Nomi delle note", "Note names");
            lsShowNone.Text = L.T("Niente", "Nothing");
            UpdateLabelsButton();
            lsShowNotes.ToolTipText = L.T("Il nome di ogni nota (Do, Re, Mi...) sopra le note della mano destra, sotto quelle della sinistra.",
                                          "The name of each note (C, D, E...) above the right-hand notes, below the left-hand ones.");
            lsShowFingers.ToolTipText = L.T("Diteggiatura suggerita: 1 pollice, 2 indice, 3 medio, 4 anulare, 5 mignolo. Sopra le note della mano destra, sotto quelle della sinistra. È calcolata dal programma: se un passaggio ti viene meglio con altre dita, usa le tue.",
                                        "Suggested fingering: 1 thumb, 2 index, 3 middle, 4 ring, 5 little finger. Above the right-hand notes, below the left-hand ones. It is computed by the app: if a passage works better for you with other fingers, use yours.");
            lsMap.Text = "▦ " + L.T("Mappa", "Map");
            lsMap.ToolTipText = L.F("Mappa degli errori: ogni battuta colorata secondo gli ultimi {0} giri (verde pulita, giallo qualche errore, arancione e rosso da studiare). Il numero è quanti problemi nell'ultimo giro.",
                                    "Mistake map: each bar coloured from the last {0} passes (green clean, yellow a few mistakes, orange and red to practise). The number is how many problems in the last pass.", LessonEngine.HeatPasses);
            lsAuto.Text = "⤴ Auto";
            lsAuto.ToolTipText = L.F("Tempo automatico: dopo {0} giri puliti di fila la velocità sale del {1}% (fino al {2}%); dopo {3} giri sotto il 70% scende del {1}%",
                                     "Automatic tempo: after {0} clean passes in a row the speed goes up {1}% (up to {2}%); after {3} passes below 70% it goes down {1}%",
                                     LessonEngine.CleanToRaise, LessonEngine.AutoStep, LessonEngine.AutoMax, LessonEngine.BadToLower);
            lsLoop.Text = "↻ " + L.T("Ripeti", "Loop");
            lsLoop.ToolTipText = L.T("Ricomincia da capo a fine giro. Seleziona alcune battute sullo spartito per studiare solo quelle.", "Start again at the end of each pass. Select some bars on the score to practise only those.");
            lsAccomp.Text = "♫ " + L.T("Accomp.", "Accomp.");
            lsAccomp.ToolTipText = L.T("Il programma suona le altre voci (per esempio l'altra mano)", "The app plays the other voices (for example the other hand)");
            lsCoach.Text = L.T("Maestro AI", "AI teacher");
            lsCoach.ToolTipText = L.T("Manda i risultati dei tuoi giri all'assistente: ti dice dove e perché sbagli, come studiare, e ti scrive un esercizio su misura",
                                      "Send the results of your passes to the assistant: it tells you where and why you go wrong, how to practise, and writes an exercise just for you");
            lsExercise.Text = "📄 " + L.T("Apri esercizio", "Open exercise");
            lsExercise.ToolTipText = L.T("Apre l'esercizio del maestro in una scheda nuova, pronto da studiare", "Opens the teacher's exercise in a new tab, ready to practise");
            lsClose.Text = "✕";
            lsClose.ToolTipText = L.T("Esci dalla lezione", "Leave the lesson");
            if (lessonOn) FillLessonHands();
            UpdateLessonButtons();
        }

        void ShowLesson(bool on)
        {
            if (on == lessonOn) return;
            if (!on)
            {
                LessonStopRun();
                score.ElemColors.Clear();
                score.SetBarMap(null, null, null);
                keys.ClearMarks();
                score.SetFingers(null, null);
            }
            else
            {
                if (recording) StopPlayback();
                ShowKeys(true);
            }
            lessonOn = on;
            bLesson.Checked = on;
            lessonStrip.Visible = lsInfo.Visible = on;
            livePanel.Height = S(122) + (on ? S(30) + lsInfo.Height : 0);
            if (on)
            {
                FillLessonHands();
                lsInfo.Text = L.T("Suona con la tastiera MIDI, il mouse o i tasti del PC. Seleziona delle battute per studiare solo quelle.",
                                  "Play with the MIDI keyboard, the mouse or the PC keys. Select some bars to practise only those.");
                keys.Focus();
            }
            UpdateLessonButtons();
        }

        // Cosa si può studiare: ogni voce con delle note, e le due mani insieme se il brano è per pianoforte
        void FillLessonHands()
        {
            lessonHands.Clear();
            lessonHandNames.Clear();
            lessonLeft.Clear();
            if (tune != null)
            {
                var voices = tune.Voices.Where(v => !v.Drums && v.Measures.Any(m => m.Elems.Any(e => !e.IsRest))).ToList();
                var piano = voices.Where(v => v.Program <= 7).ToList();
                Func<Voice, double> avg = v => v.Measures.SelectMany(m => m.Elems).Where(e => !e.IsRest).SelectMany(e => e.Notes).Select(h => (double)h.Midi).DefaultIfEmpty(60).Average();
                Voice right = null, left = null;
                if (piano.Count == 2)
                {
                    right = avg(piano[0]) >= avg(piano[1]) ? piano[0] : piano[1];
                    left = right == piano[0] ? piano[1] : piano[0];
                }
                // mano sinistra: quella più bassa delle due del pianoforte; per le altre voci, la chiave di basso
                foreach (var v in voices) if (v == left || (right == null && v.Clef == Clef.Bass)) lessonLeft.Add(v);
                foreach (var v in voices)
                {
                    string name = AbcParser.VoiceLabel(v);
                    if (v == right) name = L.T("Mano destra", "Right hand");
                    else if (v == left) name = L.T("Mano sinistra", "Left hand");
                    lessonHands.Add(new HashSet<Voice> { v });
                    lessonHandNames.Add(name);
                }
                if (right != null)
                {
                    lessonHands.Add(new HashSet<Voice> { right, left });
                    lessonHandNames.Add(L.T("Due mani", "Both hands"));
                }
            }
            lessonFilling = true;
            lsHand.Items.Clear();
            foreach (var n in lessonHandNames) lsHand.Items.Add(n);
            string saved = Settings.Get("lesson.hand", "");
            int idx = lessonHandNames.IndexOf(saved);
            if (idx < 0) idx = lessonHandNames.FindIndex(n => n.StartsWith(L.T("Mano destra", "Right hand")));
            if (idx < 0 && lessonHandNames.Count > 0) idx = 0;
            lsHand.SelectedIndex = idx;
            lessonFilling = false;
            UpdateFingers();
        }

        // Diteggiatura della mano scelta, sullo spartito
        void UpdateFingers()
        {
            lessonFingers = null;
            int hi = lsHand.SelectedIndex;
            if (!lessonOn || lessonLabels == "none" || hi < 0 || hi >= lessonHands.Count) { score.SetFingers(null, null); return; }
            var below = new HashSet<Voice>(lessonHands[hi].Where(v => lessonLeft.Contains(v)));
            if (lessonLabels == "notes")
            {
                // nomi delle note, dalla più acuta alla più grave (come i numeri delle dita negli accordi)
                var names = new Dictionary<Elem, string>();
                foreach (var v in lessonHands[hi])
                    foreach (var m in v.Measures)
                        foreach (var el in m.Elems)
                            if (!el.IsRest && el.Notes.Count > 0)
                                names[el] = string.Join("\n", el.Notes.OrderByDescending(h => h.Midi).Select(h => Pitch.Name(h).TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '-')));
                score.SetFingers(names, below, true);
                return;
            }
            lessonFingers = new Dictionary<Elem, int[]>();
            var labels = new Dictionary<Elem, string>();
            foreach (var v in lessonHands[hi])
                foreach (var kv in Fingering.Suggest(v, !lessonLeft.Contains(v)))
                {
                    lessonFingers[kv.Key] = kv.Value;
                    labels[kv.Key] = Fingering.Label(kv.Key, kv.Value);
                }
            score.SetFingers(labels, below);
        }

        // Testo del pulsante: cosa si vede sullo spartito; la voce scelta del menu ha il segno di spunta
        void UpdateLabelsButton()
        {
            lsShowFingers.Checked = lessonLabels == "fingers";
            lsShowNotes.Checked = lessonLabels == "notes";
            lsShowNone.Checked = lessonLabels == "none";
            lsFingers.Text = lessonLabels == "notes" ? "♪ " + L.T("Note", "Notes") : "✋ " + L.T("Dita", "Fingers");
            lsFingers.ForeColor = lessonLabels == "none" ? SystemColors.GrayText : SystemColors.ControlText;
            lsFingers.ToolTipText = L.T("Cosa scrivere sopra (e sotto) le note: le dita suggerite, i nomi delle note o niente",
                                        "What to write above (and below) the notes: the suggested fingers, the note names or nothing");
        }

        void LessonSettingChanged()
        {
            // velocità, mano o modalità cambiate mentre si suona: si riparte con le nuove
            if (lessonRunning) { LessonStopRun(); LessonStart(); }
        }

        void UpdateLessonButtons()
        {
            lsStart.Text = lessonRunning ? "■ " + L.T("Ferma", "Stop") : "▶ " + L.T("Inizia", "Start");
            lsStart.ForeColor = lessonRunning ? Color.Firebrick : LessonGood;
            lsStart.ToolTipText = L.T("Inizia o ferma la lezione (Spazio). Parte dalle battute selezionate, o dal cursore.", "Start or stop the lesson (Space). Starts from the selected bars, or from the cursor.");
            lsCoach.Enabled = lessonHistory.Count > 0 || coachCancel != null;
            if (coachCancel != null) lsCoach.Text = L.T("Il maestro ascolta... (annulla)", "The teacher is listening... (cancel)");
            else lsCoach.Text = L.T("Maestro AI", "AI teacher");
            lsExercise.Visible = lessonExercise != null;
        }

        void LessonToggle()
        {
            if (lessonRunning) LessonStopRun();
            else LessonStart();
        }

        void LessonStart()
        {
            if (recording) return;
            if (parseTimer.Enabled) Reparse();
            if (tune == null || tune.Elems.Count == 0 || lessonHands.Count == 0)
            {
                lsInfo.Text = L.T("Nel brano non ci sono note da suonare.", "There are no notes to play in this tune.");
                return;
            }
            if (Sound.Mode == Sound.GeneralUser && !Sound.GmInstalled && !declinedDownload) { EnsureSoundFont(LessonStart); return; }
            StopPlayback();
            int hi = Math.Max(0, Math.Min(lessonHands.Count - 1, lsHand.SelectedIndex));
            if (timeline == null) timeline = Timeline.Build(tune);
            int m0 = 0, m1 = tune.MeasureCount - 1;
            // battute selezionate trascinando: solo quelle; clic su una nota: da lì alla fine
            if (score.Picked != null && score.Selected == null) { m0 = score.Picked.M0; m1 = score.Picked.M1; }
            else if (score.HasCursor) m0 = score.CursorMeasure;
            var eng = new LessonEngine(tune, timeline, lessonHands[hi], m0, m1, Speeds[Math.Max(0, lsSpeed.SelectedIndex)] / 100.0, lsMode.SelectedIndex == 0, lsMode.SelectedIndex == 2);
            if (eng.Steps.Count == 0)
            {
                lsInfo.Text = L.F("«{0}» non ha note nelle battute {1}-{2}.", "“{0}” has no notes in bars {1}-{2}.", lessonHandNames[hi], m0 + 1, m1 + 1);
                return;
            }
            lessonHand = lessonHandNames[hi];
            // la storia dei giri vale per lo stesso brano, la stessa mano e le stesse battute
            string key = cur.GetHashCode() + "|" + tune.Title + "|" + lessonHand + "|" + m0 + "-" + m1;
            lessonDoc = cur;
            if (key != lessonKey) { lessonHistory.Clear(); lessonKey = key; UpdateBarMap(); }
            eng.Fingers = lessonLabels == "fingers" ? lessonFingers : null;
            lesson = eng;
            lessonRunning = true;
            micMarks.Clear();
            liveProgram = LiveProgram;
            editor.ReadOnly = true;
            LessonBegin();
            StartLessonMic();
        }

        // Un giro, dall'inizio del tratto
        void LessonBegin()
        {
            score.ElemColors.Clear();
            keys.ClearMarks();
            lessonClock.Restart();
            lesson.Reset(0);
            followEnd.Stop();
            if (follower != null) follower.Clear();
            if (accomp != null) accomp.Clear();
            if (!lesson.Clocked)
                foreach (var kv in lesson.Tl.Channels)
                {
                    if (kv.Value != 9) LiveSend(0xC0 | kv.Value, kv.Key.Program, 0);
                    LiveSend(0xB0 | kv.Value, 7, kv.Key.Volume);
                }
            if (lesson.Follow)
            {
                if (follower == null) follower = new FollowScheduler(LiveSend, () => LessonNow);
                lesson.StartFollow(0, 700);
                follower.Start(lsAccomp.Checked ? lesson.FollowEvents() : new List<MidiEv>(), lesson.ScorePos);
                ShowLessonStep();
                lsInfo.Text = L.F("{0} · suona al tuo tempo: l'accompagnamento ti segue (se ti fermi, ti aspetta)", "{0} · play at your own tempo: the accompaniment follows you (if you stop, it waits)", lessonHand);
            }
            else if (lesson.Wait)
            {
                if (accomp == null) accomp = new AccompScheduler(LiveSend, () => LessonNow);
                if (lsAccomp.Checked) accomp.Add(lesson.AccompAfter(-1, 0));
                ShowLessonStep();
                lsInfo.Text = L.F("{0} · suona le note viola: ti aspetto", "{0} · play the purple notes: I'll wait", lessonHand);
            }
            else
            {
                double countIn;
                var ev = lesson.TempoEvents(lsAccomp.Checked, chMetro.Checked, chCount.Checked, out countIn);
                ev.Insert(0, new MidiEv(-countIn, 0xCF, liveProgram, 0));
                UseWaitCursor = true;
                player.PlayEvents(lesson.Tl, ev, -countIn, lesson.LengthMs, Sound.ActiveSoundFont, Sound.MidiDeviceName);
                UseWaitCursor = false;
                TrackFollow(lesson.StartMs, lesson.Speed, countIn);
                if (player.Error != null) { sInfo.Text = player.Error; player.Error = null; }
                playTimer.Start();
                lsInfo.Text = countIn > 0 ? L.T("Conteggio... poi suona!", "Count-in... then play!") : L.F("{0} · suona!", "{0} · play!", lessonHand);
            }
            score.Invalidate();
            UpdateLessonButtons();
            UpdatePlayButton();
            score.Focus();
        }

        // Giro successivo (con "Ripeti")
        void LessonNextPass()
        {
            lessonRestart.Stop();
            if (!lessonRunning || lesson == null) return;
            // velocità cambiata dal tempo automatico: stesso tratto, stessa mano, nuova velocità
            int sp = Speeds[Math.Max(0, lsSpeed.SelectedIndex)];
            if (sp != (int)Math.Round(lesson.Speed * 100))
            {
                var fingers = lesson.Fingers;
                lesson = new LessonEngine(lesson.Tune, lesson.Tl, lesson.Student, lesson.M0, lesson.M1, sp / 100.0, lesson.Wait, lesson.Follow);
                lesson.Fingers = fingers;
            }
            LessonBegin();
        }

        // "Ti aspetta": mostra il passo da suonare
        void ShowLessonStep()
        {
            if (lesson.PassDone) return;
            var s = lesson.Steps[lesson.Current];
            keys.SetSong(new HashSet<int>(s.Pitches));
            score.Active = new HashSet<Elem>(s.Elems);
            score.Invalidate();
            score.EnsureVisible(s.Elems[0]);
            lTime.Text = L.F("Nota {0} di {1}", "Note {0} of {1}", lesson.Current + 1, lesson.Steps.Count);
        }

        // Tasto suonato durante la lezione (sul thread della finestra; pos = posizione del brano quando è stato premuto)
        // now: istante del tasto (-1 = adesso; il microfono lo dà nel passato); target: passo riconosciuto dal microfono ("Ti segue")
        void LessonInput(int key, bool on, double pos, double now = -1, int target = -1)
        {
            if (!lessonRunning || lesson == null) return;
            if (!on) { keys.SetMark(key, null); return; }
            if (now < 0) now = LessonNow;
            LessonHit r;
            if (lesson.Wait)
            {
                bool advanced;
                r = lesson.PressWait(key, now, out advanced);
                if (advanced)
                {
                    int done = lesson.Current - 1;
                    if (lsAccomp.Checked) { accomp.Hurry(); accomp.Add(lesson.AccompAfter(done, now)); }
                    ApplyLessonMarks();
                    if (lesson.PassDone) LessonPassDone();
                    else ShowLessonStep();
                }
            }
            else if (lesson.Follow)
            {
                bool reachedStep;
                r = lesson.PressFollow(key, now, out reachedStep, target);
                ApplyLessonMarks();
                if (reachedStep)
                {
                    if (lesson.PassDone)
                    {
                        // l'ultima nota: l'accompagnamento finisce al tuo tempo, poi i risultati
                        score.Active.Clear();
                        keys.SetSong(new HashSet<int>());
                        followEnd.Interval = (int)Math.Max(300, Math.Min(20000, lesson.TailMs + 300));
                        followEnd.Start();
                    }
                    else ShowLessonStep();
                    lTime.Text += "   ♩≈" + (int)Math.Round(lesson.BaseTempo * lesson.Rate);
                }
            }
            else
            {
                r = lesson.PressTempo(key, pos);
                ApplyLessonMarks();
            }
            if (r != LessonHit.None) keys.SetMark(key, r == LessonHit.Good ? LessonGood : LessonBad);
        }

        void ApplyLessonMarks()
        {
            foreach (var kv in lesson.Marks) score.ElemColors[kv.Key] = kv.Value == 1 ? LessonGood : kv.Value == 2 ? LessonClose : LessonBad;
            score.Invalidate();
        }

        // "A tempo": a ogni scatto del timer della riproduzione
        void LessonTick(double pos)
        {
            if (lesson == null || !lesson.Clocked) return;
            if (lesson.Sweep(pos)) ApplyLessonMarks();
            var around = lesson.Around(pos).ToList();
            keys.SetSong(new HashSet<int>(around.Select(e => e.Note.Pitch)));
            var act = new HashSet<Elem>(around.Where(e => e.T <= pos).Select(e => e.Note.Elem));
            if (!act.SetEquals(score.Active))
            {
                score.Active = act;
                score.Invalidate();
                var lead = act.FirstOrDefault();
                if (lead != null) score.EnsureVisible(lead);
            }
            if (pos < 0) lTime.Text = L.F("Conteggio {0}", "Count-in {0}", Clock(-pos));
            else
            {
                lTime.Text = Clock(pos) + " / " + Clock(lesson.LengthMs);
                int good = lesson.Expects.Count(e => e.Done), bad = lesson.Expects.Count(e => e.Missed);
                lsInfo.Text = "✓ " + good + "   ✗ " + bad;
            }
        }

        // Fine di un giro: risultati, e se si ripete si riparte
        void LessonPassDone()
        {
            followEnd.Stop();
            var p = lesson.EndPass(true, lesson.Clocked ? lesson.LengthMs : LessonNow);
            if (accomp != null && lesson.Wait) { /* l'accompagnamento finisce da solo */ }
            score.Active.Clear();
            keys.SetSong(new HashSet<int>());
            if (p != null) AddLessonPass(p);
            if (p != null && lsAuto.Checked) AutoTempo(p);
            if (lsLoop.Checked)
            {
                if (lesson.Clocked) { playTimer.Stop(); TrackFollowStop(); }
                lessonRestart.Start();
            }
            else
            {
                lessonRunning = false;
                editor.ReadOnly = false;
                StopLessonMic();
                if (lesson.Clocked) StopUi();
                lTime.Text = "";
            }
            score.Invalidate();
            UpdateLessonButtons();
        }

        // Tempo automatico dopo un giro completo: la nuova velocità vale dal giro successivo
        void AutoTempo(LessonPass p)
        {
            if (!p.Complete) return;
            int next = LessonEngine.NextSpeed(lessonHistory, p.Speed);
            int idx = Array.IndexOf(Speeds, next);
            if (next == p.Speed || idx < 0) return;
            lessonFilling = true;
            lsSpeed.SelectedIndex = idx;
            lessonFilling = false;
            Settings.Set("lesson.speed", next);
            string msg = next > p.Speed
                ? L.F("🚀 {0} giri puliti di fila: si sale al {1}%!", "🚀 {0} clean passes in a row: up to {1}%!", LessonEngine.CleanToRaise, next)
                : L.F("🐢 Rallentiamo un po': {0}%. Meglio lento e giusto.", "🐢 Let's slow down a little: {0}%. Slow and right is better.", next);
            if (!lsLoop.Checked) msg += L.T(" (dal prossimo giro)", " (from the next pass)");
            lsInfo.Text += "   " + msg;
            Log("CorbolMusic", msg, next > p.Speed ? Color.SeaGreen : Color.DarkOrange);
        }

        // Mappa degli errori sullo spartito, dagli ultimi giri della storia
        void UpdateBarMap()
        {
            // la mappa vale per la scheda in cui si è studiato
            if (!lessonOn || !lsMap.Checked || lesson == null || lessonHistory.Count == 0 || lessonDoc != cur) { score.SetBarMap(null, null, null); return; }
            Dictionary<int, int> problems;
            var heat = LessonEngine.Heat(lessonHistory, out problems);
            var colors = new Dictionary<int, Color>();
            var labels = new Dictionary<int, string>();
            foreach (var kv in heat)
            {
                double r = kv.Value;
                colors[kv.Key] = r <= 0 ? Color.FromArgb(30, 22, 163, 74)
                               : r < 0.1 ? Color.FromArgb(50, 234, 179, 8)
                               : r < 0.25 ? Color.FromArgb(55, 249, 115, 22)
                               : Color.FromArgb(60, 220, 38, 38);
                int n;
                if (problems.TryGetValue(kv.Key, out n) && n > 0) labels[kv.Key] = n + "✗";
            }
            // sui pentagrammi delle voci studiate (stesse posizioni nel brano mostrato)
            var voices = lesson.Student.Select(v => lesson.Tune.Voices.IndexOf(v)).Where(i => i >= 0).ToList();
            score.SetBarMap(colors, labels, voices);
        }

        void AddLessonPass(LessonPass p)
        {
            lessonHistory.Add(p);
            int n = lessonHistory.Count;
            string summary = p.Wait
                ? L.F("Giro {0}: {1}% giuste al primo colpo ({2} errori{3}){4}", "Pass {0}: {1}% right first time ({2} mistakes{3}){4}",
                      n, p.Score, p.Wrong, p.Hesitations > 0 ? L.F(", {0} esitazioni", ", {0} hesitations", p.Hesitations) : "", p.Complete ? "" : L.T(", interrotto", ", stopped"))
                : L.F("Giro {0}: {1}% ({2} sbagliate, {3} saltate, {4} fuori tempo){5}", "Pass {0}: {1}% ({2} wrong, {3} missed, {4} off-beat){5}",
                      n, p.Score, p.Wrong, p.Missed, p.Early + p.Late, p.Complete ? "" : L.T(", interrotto", ", stopped"));
            var worst = p.Bars.Values.Where(b => b.Problems > 0).OrderByDescending(b => b.Problems).Take(3).Select(b => (b.Measure + 1).ToString()).ToList();
            if (worst.Count > 0) summary += L.F(" · da studiare: battute {0}", " · to practise: bars {0}", string.Join(", ", worst));
            else if (p.Complete && !lsAuto.Checked) summary += " · " + L.T("perfetto! 🎉 Prova ad alzare la velocità.", "perfect! 🎉 Try a higher speed.");
            else if (p.Complete)
            {
                int streak = LessonEngine.CleanStreak(lessonHistory, p.Speed);
                summary += " · " + (p.Speed >= LessonEngine.AutoMax ? L.T("perfetto! 🎉", "perfect! 🎉")
                    : L.F("pulito! {0} di {1} per salire di velocità", "clean! {0} of {1} to speed up", Math.Min(streak, LessonEngine.CleanToRaise), LessonEngine.CleanToRaise));
            }
            lsInfo.Text = summary;
            UpdateBarMap();
            Log("CorbolMusic", "🎹 " + summary + (n == 1 || n % 3 == 0 ? L.T("\nPremi «Maestro AI» per consigli ed esercizi su misura.", "\nPress “AI teacher” for tips and exercises made for you.") : ""), Color.DimGray);
        }

        // Interruzione (Ferma, Esc, cambio di brano o scheda)
        void LessonStopRun()
        {
            lessonRestart.Stop();
            if (!lessonRunning) return;
            lessonRunning = false;
            editor.ReadOnly = false;
            if (lesson != null)
            {
                double pos = !lesson.Clocked ? LessonNow : player.Playing ? player.PositionMs : lastPos;
                var p = lesson.PassDone ? null : lesson.EndPass(false, pos);
                if (p != null && p.Notes >= 4) AddLessonPass(p);
            }
            if (accomp != null) accomp.Clear();
            if (follower != null) follower.Clear();
            followEnd.Stop();
            StopLessonMic();
            TrackFollowStop();
            if (player.Playing) StopPlayback();
            score.Active.Clear();
            keys.SetSong(new HashSet<int>());
            keys.ClearMarks();
            score.Invalidate();
            lTime.Text = "";
            UpdateLessonButtons();
            UpdatePlayButton();
        }

        // ---------- microfono (pianoforte acustico) ----------

        void StartLessonMic()
        {
            StopLessonMic();
            if (!lsMic.Checked || !lessonRunning) return;
            var pl = new PianoListener();
            micClock.Restart();
            string err;
            var m = MicRecorder.Start(Settings.Get("rec.mic", ""), () => 0, () => false, out err);
            if (m == null) { lsInfo.Text = "⚠ " + err; return; }
            m.Samples += (s, n) => pl.Feed(s, n, micClock.Elapsed.TotalMilliseconds);
            pl.Onset += o => { try { BeginInvoke((Action)delegate { if (piano == pl) LessonMicOnset(o); }); } catch { } };
            piano = pl;
            lessonMic = m;
            micWarned = false;
            micTimer.Start();
            lsInfo.Text += "   🎤 " + L.F("ti ascolto ({0})", "listening ({0})", m.DeviceName)
                + (lsAccomp.Checked ? L.T(" · con l'accompagnamento usa le cuffie: il microfono non deve sentirlo", " · with the accompaniment use headphones: the microphone must not hear it") : "");
            UpdateMicButton();
        }

        void StopLessonMic()
        {
            micTimer.Stop();
            piano = null;
            if (lessonMic != null) { lessonMic.Dispose(); lessonMic = null; }
            foreach (int k in micMarks.Keys.ToList()) keys.SetLive(k, false);
            micMarks.Clear();
            UpdateMicButton();
        }

        // Un attacco sentito dal microfono: quali note attese ci sono, e si "premono" come dalla tastiera, all'istante dell'attacco
        void LessonMicOnset(PianoOnset o)
        {
            if (!lessonRunning || lesson == null) return;
            double age = Math.Max(0, micClock.Elapsed.TotalMilliseconds - o.Ms);
            double now = Math.Max(0, LessonNow - age), pos = player.Playing ? player.PositionMs - age : 0;
            List<int> idx;
            var cand = lesson.Listening(lesson.Clocked ? pos : now, out idx);
            if (cand.Count == 0) return;
            int chosen;
            var ks = PianoListener.Resolve(o, cand, out chosen, lesson.Follow ? lesson.FollowTimeCost(now) : null);
            int target = chosen >= 0 && chosen < idx.Count ? idx[chosen] : -1;
            foreach (int k in ks)
            {
                if (!lessonRunning || lesson == null) break;
                keys.SetLive(k, true);
                micMarks[k] = micClock.Elapsed.TotalMilliseconds;
                LessonInput(k, true, pos, now, target);
            }
        }

        // Livello del microfono sul pulsante; i tasti accesi dal microfono si spengono dopo un attimo
        void MicTick()
        {
            double t = micClock.Elapsed.TotalMilliseconds;
            foreach (var kv in micMarks.Where(kv => t - kv.Value > 350).ToList())
            {
                micMarks.Remove(kv.Key);
                keys.SetLive(kv.Key, false);
                keys.SetMark(kv.Key, null);
            }
            if (lessonMic != null && lessonMic.Silent && !micWarned)
            {
                micWarned = true;
                lsInfo.Text = L.F("⚠ Dal microfono «{0}» non arriva suono (spento o muto?). Scegline un altro con la freccia del pulsante Registra.",
                                  "⚠ No sound from the microphone “{0}” (off or muted?). Choose another one with the arrow of the Record button.", lessonMic.DeviceName);
            }
            UpdateMicButton();
        }

        void UpdateMicButton()
        {
            string label = "🎤 Mic";
            if (lessonMic != null)
            {
                int bars = (int)Math.Round(lessonMic.Level * 5);
                label = "🎤 " + new string('▮', bars) + new string('▯', 5 - bars);
            }
            if (lsMic.Text != label) lsMic.Text = label;
        }

        // ---------- prova (/uishot) ----------

        // Solo lo spartito con la diteggiatura di una mano (indice nella lista delle mani)
        internal string HandSnapshot(string png, int hand)
        {
            ShowLesson(true);
            Pump(200);
            if (hand < lsHand.Items.Count) lsHand.SelectedIndex = hand;
            Pump(300);
            using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
            {
                DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
                bmp.Save(png);
            }
            return "hand=" + lsHand.Text + " fingered=" + (lessonFingers != null ? lessonFingers.Count : 0);
        }

        internal string LessonSnapshot(string png)
        {
            lsAccomp.Checked = false;   // in prova niente suono (le impostazioni non vengono salvate)
            ShowLesson(true);
            Pump(300);
            LessonStart();
            Pump(300);
            if (lesson == null) return "no lesson: " + lsInfo.Text;
            for (int i = 0; i < 6 && !lesson.PassDone; i++)
            {
                var s = lesson.Steps[lesson.Current];
                if (i == 2) LessonInput(s.Pitches.Max() + 1, true, 0);
                var ps = s.Pitches.ToList();
                foreach (int p in ps) LessonInput(p, true, 0);
                if (i < 5) foreach (int p in ps) LessonInput(p, false, 0);
            }
            Pump(300);
            using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
            {
                DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
                bmp.Save(png);
            }
            string r = "hand=" + lessonHand + " step=" + (lesson.Current + 1) + "/" + lesson.Steps.Count + " colors=" + score.ElemColors.Count + " info=" + lsInfo.Text + " time=" + lTime.Text;
            // il resto del giro, con qualche errore: si vedono i risultati
            for (int i = 6; !lesson.PassDone; i++)
            {
                var s = lesson.Steps[lesson.Current];
                if (i % 9 == 0) LessonInput(s.Pitches.Max() + 2, true, 0);
                var ps = s.Pitches.ToList();
                foreach (int p in ps) LessonInput(p, true, 0);
                foreach (int p in ps) LessonInput(p, false, 0);
            }
            Pump(300);
            using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
            {
                DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
                bmp.Save(png.Replace(".png", "-fine.png"));
            }
            r += "\nend: history=" + lessonHistory.Count + " info=" + lsInfo.Text;
            // tempo automatico: 3 giri puliti di fila -> +5%
            lsAuto.Checked = true;
            lsLoop.Checked = true;
            for (int k = 0; k < 3; k++)
            {
                LessonNextPass();
                while (!lesson.PassDone)
                {
                    var ps = lesson.Steps[lesson.Current].Pitches.ToList();
                    foreach (int p in ps) LessonInput(p, true, 0);
                    foreach (int p in ps) LessonInput(p, false, 0);
                }
                r += "\nclean pass " + (k + 1) + ": speed=" + lsSpeed.Text + " info=" + lsInfo.Text;
            }
            LessonNextPass();
            r += "\nnext pass engine speed=" + (int)Math.Round(lesson.Speed * 100) + "%";
            Pump(200);
            using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
            {
                DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
                bmp.Save(png.Replace(".png", "-auto.png"));
            }
            // "Ti segue": cambiare modalità riparte; 12 passi suonati a tempo vero, al 50% del tempo scritto
            lsMode.SelectedIndex = 2;
            Pump(200);
            for (int i = 0; i < 12 && lesson != null && lesson.Follow && !lesson.PassDone; i++)
            {
                var s = lesson.Steps[lesson.Current];
                var ps = s.Pitches.ToList();
                foreach (int p in ps) LessonInput(p, true, 0);
                foreach (int p in ps) LessonInput(p, false, 0);
                var nx = lesson.PassDone ? null : lesson.Steps[lesson.Current];
                if (nx != null) Pump((int)((nx.Ms - s.Ms) / 0.5));
            }
            r += "\nfollow: mode=" + lsMode.Text + " step=" + (lesson.Current + 1) + " rate=" + lesson.Rate.ToString("0.00", CultureInfo.InvariantCulture) + " time=" + lTime.Text + " info=" + lsInfo.Text;
            using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
            {
                DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
                bmp.Save(png.Replace(".png", "-segue.png"));
            }
            // microfono: audio di pianoforte generato (senza errori) fatto "sentire" alla lezione "Ti aspetta", come dal microfono vero
            string sf2 = Sound.ActiveSoundFont ?? (Sound.GmInstalled ? Sound.GmPath : null);
            if (sf2 != null)
            {
                lsMode.SelectedIndex = 0;
                Pump(200);
                var x = PianoListener.RenderTest(lesson, sf2, false, false, false, Program.WavMono, new HashSet<int>());
                var pl = new PianoListener();
                int heard = 0;
                pl.Onset += o => { heard++; LessonMicOnset(o); };
                micClock.Restart();
                int histBefore = lessonHistory.Count;
                var buf = new float[1024];
                for (int i = 0; i < x.Length && lessonRunning; i += 1024)
                {
                    int n = Math.Min(1024, x.Length - i);
                    Array.Copy(x, i, buf, 0, n);
                    pl.Feed(buf, n, (i + n) * 1000.0 / PianoListener.Rate);
                    if (histBefore == lessonHistory.Count && lesson.Current == 20)
                        using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
                        {
                            Application.DoEvents();
                            DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
                            bmp.Save(png.Replace(".png", "-mic.png"));
                        }
                }
                var last = lessonHistory.Count > histBefore ? lessonHistory[lessonHistory.Count - 1] : null;
                r += "\nmic: onsets=" + heard + " passDone=" + (last != null) + (last != null ? " score=" + last.Score + "% wrong=" + last.Wrong + " notes=" + last.Notes : " step=" + (lesson.Current + 1) + "/" + lesson.Steps.Count) + " info=" + lsInfo.Text;
            }
            return r;
        }

        static void Pump(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(10); }
        }

        // ---------- maestro AI ----------

        void LessonCoach()
        {
            if (coachCancel != null) { coachCancel.Cancel(); return; }
            if (lessonHistory.Count == 0 || lesson == null) return;
            string missing;
            var provider = AiSettings.Create(out missing);
            if (provider == null)
            {
                Log(L.T("Maestro", "Teacher"), missing + " " + L.T("Apri le impostazioni dell'assistente.", "Open the assistant settings."), Color.Firebrick);
                ShowAiSettings();
                return;
            }
            var p = cur;
            string abc = editor.Text.Replace("\r\n", "\n").Trim();
            string report = lesson.Report(lessonHistory, lessonHand);
            var req = new AiRequest { System = LessonEngine.CoachSystem.Replace("{LANG}", L.T("Italian", "English")) };
            req.Messages.Add(new AiMessage("user", "The tune being studied:\n```abc\n" + abc + "\n```\n\n" + report));
            Log(p, "CorbolMusic", L.F("Mando al maestro AI i risultati dei tuoi {0} giri...", "Sending the results of your {0} passes to the AI teacher...", lessonHistory.Count), Color.DimGray);
            coachCancel = new CancellationTokenSource();
            var token = coachCancel.Token;
            UpdateLessonButtons();
            ThreadPool.QueueUserWorkItem(delegate
            {
                var res = provider.Run(req, null, token);
                string message = null, exercise = null;
                if (res.Ok)
                {
                    exercise = Composer.ExtractAbc(res.Text, out message);
                    if (exercise != null)
                    {
                        var parsed = AbcParser.Parse(exercise);
                        // un tentativo di correzione se le battute non tornano, come per i brani
                        if (parsed.Errors.Count + parsed.Warnings.Count > 0 && !token.IsCancellationRequested)
                        {
                            var fix = new AiRequest { System = req.System };
                            fix.Messages.AddRange(req.Messages);
                            fix.Messages.Add(new AiMessage("assistant", res.Text));
                            fix.Messages.Add(new AiMessage("user", "The app found these problems in your exercise:\n" + string.Join("\n", parsed.Errors.Concat(parsed.Warnings).Take(20)) +
                                "\nSend only the corrected exercise in one ```abc block (count every bar again)."));
                            var res2 = provider.Run(fix, null, token);
                            string m2;
                            string ex2 = res2.Ok ? Composer.ExtractAbc(res2.Text, out m2) : null;
                            if (ex2 != null)
                            {
                                var p2 = AbcParser.Parse(ex2);
                                if (p2.Errors.Count + p2.Warnings.Count <= parsed.Errors.Count + parsed.Warnings.Count) { exercise = ex2; parsed = p2; }
                            }
                        }
                        if (parsed.Elems.Count == 0 || parsed.Errors.Count > 0) exercise = null;
                    }
                }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        coachCancel = null;
                        UpdateLessonButtons();
                        if (!Docs.Contains(p)) return;
                        if (res.Cancelled || token.IsCancellationRequested) { Log(p, L.T("Maestro", "Teacher"), L.T("Richiesta annullata.", "Request cancelled."), Color.DimGray); return; }
                        if (!res.Ok) { Log(p, L.T("Maestro", "Teacher"), res.Error, Color.Firebrick); return; }
                        if (string.IsNullOrEmpty(message)) message = res.Text;
                        Log(p, "🎓 " + L.T("Maestro", "Teacher"), message, Color.FromArgb(13, 148, 136));
                        if (exercise != null)
                        {
                            lessonExercise = exercise;
                            UpdateLessonButtons();
                            Log(p, "CorbolMusic", L.T("L'esercizio è pronto: premi «📄 Apri esercizio» nella barra della lezione.", "The exercise is ready: press “📄 Open exercise” in the lesson bar."), Color.DimGray);
                        }
                    });
                }
                catch (InvalidOperationException) { }
            });
        }
    }
}
