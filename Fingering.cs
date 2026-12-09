// Diteggiatura suggerita per il pianoforte (1 = pollice ... 5 = mignolo).
// Programmazione dinamica su tutta la voce: ogni nota (o accordo) ha le dita possibili, il costo di passare da un gruppo di
// dita al successivo segue le regole di estensione di Parncutt (1997): per ogni coppia di dita, distanze in semitoni
// comode, possibili e impossibili. In più: pollice e mignolo sui tasti neri, quarto dito debole, stesso dito su note diverse.
// La mano sinistra è lo specchio della destra (si rovesciano le altezze).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CorbolMusic
{
    static class Fingering
    {
        // Mano destra, coppia (i<j): MinPrac, MinComf, MinRel, MaxRel, MaxComf, MaxPrac (semitoni dalla nota del dito i a quella del dito j)
        static readonly int[,][] Span = new int[6, 6][];
        static Fingering()
        {
            Span[1, 2] = new[] { -5, -3, 1, 5, 8, 10 };
            Span[1, 3] = new[] { -4, -2, 3, 7, 10, 12 };
            Span[1, 4] = new[] { -3, -1, 5, 9, 12, 14 };
            Span[1, 5] = new[] { -1, 1, 7, 10, 13, 15 };
            Span[2, 3] = new[] { 1, 1, 1, 2, 3, 5 };
            Span[2, 4] = new[] { 1, 1, 3, 4, 5, 7 };
            Span[2, 5] = new[] { 2, 2, 5, 6, 8, 10 };
            Span[3, 4] = new[] { 1, 1, 1, 2, 2, 4 };
            Span[3, 5] = new[] { 1, 1, 3, 4, 5, 7 };
            Span[4, 5] = new[] { 1, 1, 1, 2, 3, 5 };
        }

        static readonly bool[] Black = { false, true, false, true, false, false, true, false, true, false, true, false };
        static bool IsBlack(int midi) { return Black[((midi % 12) + 12) % 12]; }

        // Costo di avere la nota a col dito fa e la nota b col dito fb (mano destra; b - a in semitoni)
        static double Pair(int a, int fa, int b, int fb, double stretchW)
        {
            int d = b - a;
            if (fa == fb) return d == 0 ? 0 : 8 + Math.Abs(d);          // stesso dito su un'altra nota: si stacca
            int i = fa, j = fb;
            if (i > j) { i = fb; j = fa; d = -d; }
            var s = Span[i, j];
            double c = 0;
            if (d < s[0]) c += 5 * (s[0] - d);
            else if (d < s[1]) c += stretchW * (s[1] - d);
            if (d > s[5]) c += 5 * (d - s[5]);
            else if (d > s[4]) c += stretchW * (d - s[4]);
            if (d < s[2]) c += s[2] - d;
            if (d > s[3]) c += d - s[3];
            return c;
        }

        // Costo di un gruppo di dita da solo (accordo): estensioni tra le note vicine, dita deboli, tasti neri
        static double Alone(int[] notes, int[] f)
        {
            double c = 0;
            for (int k = 0; k < notes.Length; k++)
            {
                bool black = IsBlack(notes[k]);
                if (f[k] == 4) c += 0.5;
                if (black && f[k] == 1) c += notes.Length == 1 ? 1.5 : 1;
                if (black && f[k] == 5) c += 0.5;
                if (k > 0) c += Pair(notes[k - 1], f[k - 1], notes[k], f[k], 2) * 0.7;
            }
            return c;
        }

        // Passaggio da un gruppo al successivo: le note estreme (in alto la melodia, in basso il basso della mano)
        static double Move(int[] na, int[] fa, int[] nb, int[] fb, double weight)
        {
            double top = Pair(na[na.Length - 1], fa[fa.Length - 1], nb[nb.Length - 1], fb[fb.Length - 1], 2);
            double bot = Pair(na[0], fa[0], nb[0], fb[0], 2);
            double c = na.Length == 1 && nb.Length == 1 ? top : (top + bot) / 2;
            // passaggio del pollice sotto il 3 o il 4 (o del 3/4 sopra il pollice): normale nelle scale, ma un po' di costo
            if (na.Length == 1 && nb.Length == 1)
            {
                int d = nb[0] - na[0];
                if ((fb[0] == 1 && fa[0] >= 3 && d > 0) || (fa[0] == 1 && fb[0] >= 3 && d < 0)) c += 1;
                // pollice sotto l'indice (o indice sopra il pollice): scomodo, meglio aspettare il 3
                if ((fb[0] == 1 && fa[0] == 2 && d > 0) || (fa[0] == 1 && fb[0] == 2 && d < 0)) c += 8;
                if ((fa[0] == 3 && fb[0] == 4) || (fa[0] == 4 && fb[0] == 3)) c += 1;
                if (fb[0] == 1 && IsBlack(nb[0]) && !IsBlack(na[0])) c += 1;
            }
            return c * weight;
        }

        // Tutti i modi di mettere k dita, in ordine dal basso all'alto (mano destra: 1 in basso)
        static List<int[]> Options(int k)
        {
            var res = new List<int[]>();
            Action<int, List<int>> rec = null;
            rec = (start, cur) =>
            {
                if (cur.Count == k) { res.Add(cur.ToArray()); return; }
                for (int f = start; f <= 5; f++) { cur.Add(f); rec(f + 1, cur); cur.RemoveAt(cur.Count - 1); }
            };
            rec(1, new List<int>());
            return res;
        }

        class Ev { public Elem El; public int[] Notes; public double Gap; }   // Gap: pausa prima (frazioni di semiminima)

        // Diteggiatura di una voce: per ogni elemento con note, il dito di ogni nota nell'ordine di el.Notes.
        // right = mano destra; per la sinistra si rovesciano le altezze (il pollice va verso l'acuto).
        public static Dictionary<Elem, int[]> Suggest(Voice v, bool right)
        {
            var evs = new List<Ev>();
            double rest = 0;
            var tied = new HashSet<int>();   // note legate dalla precedente: niente dito nuovo
            foreach (var m in v.Measures)
                foreach (var el in m.Elems)
                {
                    if (el.IsRest) { rest += el.Dur / (double)Tune.Quarter; tied.Clear(); continue; }
                    var heads = el.Notes.Where(h => !tied.Contains(h.Midi)).Select(h => h.Midi).Distinct().ToList();
                    tied = new HashSet<int>(el.Notes.Where(h => h.Tie).Select(h => h.Midi));
                    if (heads.Count == 0) continue;
                    var notes = heads.Select(p => right ? p : -p).OrderBy(p => p).Take(5).ToArray();
                    evs.Add(new Ev { El = el, Notes = notes, Gap = rest });
                    rest = 0;
                }
            var result = new Dictionary<Elem, int[]>();
            if (evs.Count == 0) return result;
            // programmazione dinamica: per ogni evento, il costo migliore di ogni possibile gruppo di dita
            var opts = evs.Select(e => Options(e.Notes.Length)).ToList();
            var cost = new List<double[]>();
            var back = new List<int[]>();
            cost.Add(opts[0].Select(f => Alone(evs[0].Notes, f)).ToArray());
            back.Add(new int[opts[0].Count]);
            for (int i = 1; i < evs.Count; i++)
            {
                var c = new double[opts[i].Count];
                var b = new int[opts[i].Count];
                // dopo una pausa lunga la mano si riposiziona: il passaggio pesa meno
                double w = evs[i].Gap >= 2 ? 0.1 : evs[i].Gap >= 1 ? 0.4 : 1;
                for (int x = 0; x < opts[i].Count; x++)
                {
                    double alone = Alone(evs[i].Notes, opts[i][x]), best = double.MaxValue;
                    int bi = 0;
                    for (int y = 0; y < opts[i - 1].Count; y++)
                    {
                        double t = cost[i - 1][y] + Move(evs[i - 1].Notes, opts[i - 1][y], evs[i].Notes, opts[i][x], w);
                        if (t < best) { best = t; bi = y; }
                    }
                    c[x] = best + alone;
                    b[x] = bi;
                }
                cost.Add(c);
                back.Add(b);
            }
            int k = Array.IndexOf(cost[evs.Count - 1], cost[evs.Count - 1].Min());
            for (int i = evs.Count - 1; i >= 0; i--)
            {
                var f = opts[i][k];
                var e = evs[i];
                // dito per ogni nota dell'elemento, nell'ordine di el.Notes (0 = nota legata, senza dito)
                var fingers = new int[e.El.Notes.Count];
                for (int n = 0; n < e.El.Notes.Count; n++)
                {
                    int p = right ? e.El.Notes[n].Midi : -e.El.Notes[n].Midi;
                    int idx = Array.IndexOf(e.Notes, p);
                    fingers[n] = idx >= 0 ? f[idx] : 0;
                }
                result[e.El] = fingers;
                k = back[i][k];
            }
            return result;
        }

        // Testo da mostrare: le dita dall'alto in basso (come le note sullo spartito)
        public static string Label(Elem el, int[] fingers)
        {
            var l = el.Notes.Select((h, i) => new { h.Midi, F = i < fingers.Length ? fingers[i] : 0 }).Where(x => x.F > 0).OrderByDescending(x => x.Midi).Select(x => x.F.ToString());
            return string.Join("\n", l);
        }

        // ---------- prova da riga di comando ----------

        // /fingertest [brano.abc voce]: scale e accordi noti, poi (se dato) la diteggiatura del brano battuta per battuta
        public static int CliTest(string[] args)
        {
            int fails = 0;
            Func<string, bool, string> run = (abc, right) =>
            {
                var t = AbcParser.Parse("X:1\nM:4/4\nL:1/4\nK:C\n" + abc + "\n");
                var r = Suggest(t.Voices[0], right);
                var sb = new StringBuilder();
                foreach (var m in t.Voices[0].Measures)
                    foreach (var el in m.Elems)
                    {
                        int[] f;
                        if (!el.IsRest && r.TryGetValue(el, out f))
                            sb.Append(el.Notes.Count == 1 ? f[0].ToString() : "[" + string.Join("", el.Notes.Select((h, i) => new { h.Midi, F = f[i] }).OrderBy(x => x.Midi).Select(x => x.F)) + "]").Append(' ');
                    }
                return sb.ToString().Trim();
            };
            Action<string, string, bool, string> check = (name, abc, right, want) =>
            {
                string got = run(abc, right);
                bool ok = want == null || got == want;
                if (!ok) fails++;
                Console.WriteLine((ok ? "ok   " : "FAIL ") + name + ": " + got + (ok ? "" : "   (expected " + want + ")"));
            };
            check("Do maggiore su, mano destra", "C D E F | G A B c |", true, "1 2 3 1 2 3 4 5");
            check("Do maggiore giù, mano destra", "c B A G | F E D C |", true, "5 4 3 2 1 3 2 1");
            check("Do maggiore su, mano sinistra", "C, D, E, F, | G, A, B, C |", false, "5 4 3 2 1 3 2 1");
            check("Do maggiore giù, mano sinistra", "C B, A, G, | F, E, D, C, |", false, "1 2 3 1 2 3 4 5");
            check("Cinque note, mano destra", "C D E F | G F E D | C4 |", true, "1 2 3 4 5 4 3 2 1");
            check("Accordo di Do, mano destra", "[CEG]4 |", true, "[135]");
            check("Accordo di Do, mano sinistra", "[C,E,G,]4 |", false, "[531]");
            check("Arpeggio di Do, mano destra", "C E G c | e g c'2 |", true, "1 2 3 1 2 3 5");
            check("Re maggiore su, mano destra", "D E ^F G | A B ^c d |", true, "1 2 3 1 2 3 4 5");
            if (args.Length > 1)
            {
                var t = AbcParser.Parse(System.IO.File.ReadAllText(args[1], Encoding.UTF8));
                int vi = 0;
                if (args.Length > 2) int.TryParse(args[2], out vi);
                var v = t.Voices[Math.Max(0, Math.Min(t.Voices.Count - 1, vi))];
                bool right = v.Clef != Clef.Bass;
                var r = Suggest(v, right);
                Console.WriteLine("voice \"" + AbcParser.VoiceLabel(v) + "\" " + (right ? "right" : "left") + " hand:");
                for (int mi = 0; mi < v.Measures.Count; mi++)
                {
                    var parts = new List<string>();
                    foreach (var el in v.Measures[mi].Elems)
                    {
                        int[] f;
                        if (el.IsRest || !r.TryGetValue(el, out f)) continue;
                        parts.Add(string.Join("+", el.Notes.Select((h, i) => new { h.Midi, F = f[i] }).OrderBy(x => x.Midi).Select(x => NoteName(x.Midi) + (x.F > 0 ? "(" + x.F + ")" : ""))));
                    }
                    Console.WriteLine("  bar " + (mi + 1) + ": " + string.Join("  ", parts));
                }
            }
            return fails > 0 ? 1 : 0;
        }

        static readonly string[] Names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        public static string NoteName(int midi) { return Names[((midi % 12) + 12) % 12] + (midi / 12 - 1); }
    }
}
