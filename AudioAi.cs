// L'assistente nelle schede "Taglia e unisci audio". Il modello non sente la musica e l'audio non esce dal PC: riceve una
// descrizione calcolata qui (durata, pezzi, selezione, silenzi, volume nel tempo, punti più quieti) e risponde con una
// scaletta ```audio del risultato, in ordine. I tempi sono sempre quelli del montaggio ricevuto, mai di passi intermedi.
// La scaletta la esegue CorbolMusic, come una sola modifica annullabile.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Corbol;

namespace CorbolMusic
{
    class AudioPlan
    {
        public AudioDoc Doc;              // il risultato, o null se non cambia l'audio
        public bool SplitOnly;            // l'audio è lo stesso, solo diviso in parti
        public long SelA = -1, SelB = -1; // solo selezione

        public const string System_ = @"You are the audio editing assistant of CorbolMusic, a Windows app. The user has one or more recordings open in a ""Cut and join audio"" tab and asks you to cut, keep, move, repeat or join sections, or to change fades and volume. The user may be dictating by voice, so expect transcription mistakes and interpret them sensibly.

WHAT YOU KNOW
- You CANNOT hear the audio. The app sends you measurements of the current edit: duration, parts, selection or cursor, silences, loudness over time and the quietest instants. You do not know where the chorus, a word, an instrument or a wrong note is. If the request depends on that, do not guess: say you cannot hear it and ask the user to select the section on the waveform or to give you the times. A change of loudness may be mentioned as a hint, never as a certainty.
- The user can split the edit into numbered parts. ""Part 2"" or ""the second part"" means that part in the list of the last message.
- When the user says ""this"", ""here"" or ""the selection"" they mean the selection (or the cursor) in the message. If there is none, ask them to select it.

HOW TO REPLY
- First a short message in the user's language (1 to 3 sentences): what you did, or the answer or question. Plain text, no markdown headings. Do not say that you listened to anything.
- Then, only if the audio or the selection changes, ONE fenced block that starts with ```audio . The block describes the COMPLETE RESULT from beginning to end: anything you leave out is removed.

THE BLOCK, one instruction per line
piece START END [gain=DB] [fadein=SECONDS] [fadeout=SECONDS]
    plays that section of the current edit. Pieces are joined in the order you write them; the same section may appear more than once.
silence SECONDS
    silence between two pieces.
fadein SECONDS
fadeout SECONDS
    fade at the start or at the end of the whole result (at most 120 seconds).
normalize
    as loud as possible without distortion, on the whole result.
split TIME [TIME ...]
    divides the edit into parts at those times, removing nothing; the user can then select, move or delete each part. Only split lines may be in the block.
select START END
    changes nothing and only selects a section on the waveform, to show it to the user. It must be the only line.
- If there are no piece and silence lines, the whole current edit is kept and fadein, fadeout and normalize apply to it.
- Times are minutes:seconds with up to 3 decimals (1:23.450) or plain seconds (83.45); start and end are also accepted. ALL times refer to the current edit exactly as described in the LAST message, never to the result or to an intermediate step.
- gain is in decibels: -3 is a little softer, 3 a little louder, from -40 to 20.

EXAMPLES on an edit of 3:00
Remove 1:20-1:45 and fade out over 3 seconds:
```audio
piece start 1:20
piece 1:45 end
fadeout 3
```
Move 0:30-0:40 to the end:
```audio
piece start 0:30
piece 0:40 end
piece 0:30 0:40
```
Make only 1:00-1:10 softer:
```audio
piece start 1:00
piece 1:00 1:10 gain=-6
piece 1:10 end
```

Split a recording of several songs at the pauses at 3:41 and 7:20 (choose the middle of each silence):
```audio
split 3:41 7:20
```

EDITING
- When the user gives exact times, use exactly those. When you choose the point, prefer the listed quiet instants and silences, so that the joins are not noticeable. The app already smooths every cut for a few milliseconds.
- When removing silence at the start and at the end, leave about 0.1 seconds before the sound and 0.3 after it, unless told otherwise. Shorten long pauses in the middle only if asked.
- When asked for a given total duration, check that your pieces add up to it, and end with a fade out if you stop before the natural end.
- Overlapping two pieces, changing speed or pitch, removing a voice or noise, and opening or saving files are not possible: say so, and suggest what the app can do (the user adds files with ""Add file"", saves with ""Save"", and saves every part to its own file with ""Save"" > ""Save each part to a file"").
- The edit is one undoable step and the original files never change, so do the edit without asking for confirmation when the request is clear.";

        // ---------- descrizione ----------

        const int Win = AudioDoc.Rate / 50;   // 20 ms

        public static string T(long samples) { return AudioEditView.Time((double)samples / AudioDoc.Rate, 3); }

        static int Db(double power) { return (int)Math.Round(Math.Max(-90, 10 * Math.Log10(power + 1e-12))); }

        // Lenta con registrazioni lunghe: da chiamare fuori dal thread della finestra
        public static string Describe(AudioDoc doc, long selA, long selB)
        {
            var sb = new StringBuilder("Current edit: total duration ").Append(T(doc.Length)).Append(" (").Append(((double)doc.Length / AudioDoc.Rate).ToString("0.000", CultureInfo.InvariantCulture)).Append(" seconds).\n");
            sb.Append(selB > selA ? "Selection: " + T(selA) + " to " + T(selB) + " (" + T(selB - selA) + " long).\n" : "No selection. Cursor at " + T(selA) + ".\n");

            if (doc.PartCount > 1)
            {
                sb.Append("Parts, numbered as the user sees them on the waveform:\n");
                for (int i = 0; i < doc.PartCount && i < 100; i++) sb.Append(i + 1).Append(". ").Append(T(doc.Parts[i])).Append(" to ").Append(T(doc.Parts[i + 1])).Append('\n');
                if (doc.PartCount > 100) sb.Append("... ").Append(doc.PartCount - 100).Append(" more\n");
            }
            sb.Append("Where the sound comes from:\n");
            for (int i = 0; i < doc.Pieces.Length && i < 40; i++)
            {
                var p = doc.Pieces[i];
                sb.Append("- ").Append(T(doc.Start[i])).Append(" to ").Append(T(doc.Start[i + 1])).Append(p.Src.Path == null ? ": fade or silence made by the app" : ": from \"" + System.IO.Path.GetFileName(p.Src.Path) + "\"");
                if (Math.Abs(p.Gain - 1) > 0.001) sb.Append(", gain ").Append((20 * Math.Log10(Math.Max(1e-6, p.Gain))).ToString("0.0", CultureInfo.InvariantCulture)).Append(" dB");
                sb.Append('\n');
            }
            if (doc.Pieces.Length > 40) sb.Append("- ... ").Append(doc.Pieces.Length - 40).Append(" more\n");

            // potenza media di ogni finestra di 20 ms
            int n = (int)((doc.Length + Win - 1) / Win);
            var pow = new double[n];
            var l = new float[Win];
            var r = new float[Win];
            for (int w = 0; w < n; w++)
            {
                int c = (int)Math.Min(Win, doc.Length - (long)w * Win);
                doc.Read((long)w * Win, c, l, r, 0);
                double s = 0;
                for (int i = 0; i < c; i++) s += l[i] * l[i] + r[i] * r[i];
                pow[w] = s / (2 * c);
            }
            if (n == 0) return sb.ToString();
            sb.Append("Peak level: ").Append((20 * Math.Log10(Math.Max(1e-5, doc.Peak(0, doc.Length)))).ToString("0.0", CultureInfo.InvariantCulture)).Append(" dBFS.\n");

            var sorted = (double[])pow.Clone();
            Array.Sort(sorted);
            int loud = Db(sorted[(int)((n - 1) * 0.95)]), limit = Math.Max(-60, Math.Min(-40, loud - 35));
            double lim = Math.Pow(10, limit / 10.0);
            var quiet = new List<string>();
            for (int w = 0; w < n; )
            {
                if (pow[w] >= lim) { w++; continue; }
                int e = w;
                while (e < n && (pow[e] < lim || (e + 1 < n && pow[e + 1] < lim))) e++;   // un colpetto di 20 ms non interrompe il silenzio
                if (e - w >= 15) quiet.Add(T((long)w * Win) + " to " + T(Math.Min(doc.Length, (long)e * Win)));
                w = e;
            }
            sb.Append("Silences (below ").Append(limit).Append(" dBFS for at least 0.3 s): ").Append(quiet.Count == 0 ? "none" : string.Join(", ", quiet.Take(60)) + (quiet.Count > 60 ? " and " + (quiet.Count - 60) + " more" : "")).Append(".\n");

            Loudness(sb, pow, 0, n, 160);
            if (selB > selA && (selB - selA) < doc.Length * 3 / 4)
            {
                sb.Append("The same around the selection, in more detail. ");
                int a = (int)Math.Max(0, (selA - AudioDoc.Rate) / Win), b = (int)Math.Min(n, (selB + AudioDoc.Rate) / Win + 1);
                Loudness(sb, pow, a, b, 60);
            }

            // l'istante più quieto di ogni tratto: buoni punti per tagliare
            int parts = Math.Max(1, Math.Min(48, n / 50));
            sb.Append("Quietest instant of each stretch, good places to cut (time and dBFS): ");
            for (int k = 0; k < parts; k++)
            {
                int a = (int)((long)n * k / parts), b = (int)((long)n * (k + 1) / parts), best = a;
                for (int w = a; w < b; w++) if (pow[w] < pow[best]) best = w;
                sb.Append(k > 0 ? ", " : "").Append(T(Math.Min(doc.Length, (long)best * Win + Win / 2))).Append(' ').Append(Db(pow[best]));
            }
            return sb.Append(".\n").ToString();
        }

        static void Loudness(StringBuilder sb, double[] pow, int from, int to, int max)
        {
            int[] steps = { 5, 10, 25, 50, 100, 250, 500, 750, 1500 };   // finestre da 20 ms: da 0,1 a 30 secondi
            int step = steps.FirstOrDefault(s => (to - from) <= (long)s * max);
            if (step == 0) step = steps[steps.Length - 1];
            sb.Append("Average loudness in dBFS, one value every ").Append((step / 50.0).ToString("0.##", CultureInfo.InvariantCulture)).Append(" s, 10 values per line:\n");
            for (int w = from, k = 0; w < to; w += step, k++)
            {
                double s = 0;
                int e = Math.Min(to, w + step);
                for (int i = w; i < e; i++) s += pow[i];
                if (k % 10 == 0) sb.Append(k > 0 ? "\n" : "").Append(T((long)w * Win)).Append(':');
                sb.Append(' ').Append(Db(s / (e - w)));
            }
            sb.Append('\n');
        }

        // ---------- scaletta ----------

        static readonly Regex Fence = new Regex("```[ \\t]*audio[ \\t]*\\r?\\n(.*?)(```|\\z)", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        // Le righe del blocco, o null se non c'è; message = il resto della risposta
        public static List<string> Extract(string text, out string message)
        {
            message = (text ?? "").Trim();
            var m = Fence.Match(text ?? "");
            if (!m.Success) return null;
            message = Fence.Replace(text, "").Trim();
            var lines = m.Groups[1].Value.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("#") && !x.StartsWith("//")).ToList();
            // risposta troncata: eseguirla a metà toglierebbe tutto il resto dell'audio
            if (m.Groups[2].Length == 0) lines.Add("(the block was not closed with ```)");
            return lines;
        }

        static bool Num(string s, out double v)
        {
            return double.TryParse(s.TrimEnd('s'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        // "1:23.450", "83.45", "start", "end" -> campioni; una fine oltre di poco (arrotondamenti) è la fine
        static bool Time(string s, long length, out long pos)
        {
            pos = 0;
            if (s.Equals("start", StringComparison.OrdinalIgnoreCase)) return true;
            if (s.Equals("end", StringComparison.OrdinalIgnoreCase)) { pos = length; return true; }
            double t = 0;
            var f = s.Split(':');
            if (f.Length > 3) return false;
            foreach (var x in f)
            {
                double v;
                if (!Num(x, out v) || v < 0) return false;
                t = t * 60 + v;
            }
            if (t > 1e6) return false;
            pos = (long)Math.Round(t * AudioDoc.Rate);
            if (pos > length && pos <= length + AudioDoc.Rate / 20) pos = length;
            return pos <= length;
        }

        // null e problems pieno se la scaletta non si può eseguire: il montaggio non si tocca mai a metà. Può essere lenta.
        public static AudioPlan Build(AudioDoc doc, List<string> lines, List<string> problems)
        {
            var plan = new AudioPlan();
            var res = AudioDoc.Empty;
            double fin = 0, fout = 0;
            bool loud = false, parts = false;
            long prev = -1;          // fine del tratto appena messo: se il prossimo lo continua, non comincia una parte nuova
            var splits = new List<long>();
            if (lines.Count == 0) problems.Add("the block is empty");
            if (lines.Count > 500) { problems.Add("too many lines"); return null; }
            foreach (var line in lines)
            {
                var w = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                string cmd = w[0].ToLowerInvariant();
                long a = 0, b = 0;
                double v;
                if (cmd == "split")
                {
                    foreach (var x in w.Skip(1))
                        if (Time(x, doc.Length, out a) && a > 0 && a < doc.Length) splits.Add(a);
                        else problems.Add("\"" + line + "\": every time must be inside the edit, between 0:00 and " + T(doc.Length));
                    if (w.Length < 2) problems.Add("\"" + line + "\": at least one time is needed");
                    if (lines.Any(q => !q.StartsWith("split", StringComparison.OrdinalIgnoreCase))) problems.Add("only split lines may be in a block with split");
                }
                else if (cmd == "piece" || cmd == "select")
                {
                    if (w.Length < 3 || !Time(w[1], doc.Length, out a) || !Time(w[2], doc.Length, out b)) { problems.Add("\"" + line + "\": two times between 0:00 and " + T(doc.Length) + " are needed"); continue; }
                    if (b <= a) { problems.Add("\"" + line + "\": END must come after START"); continue; }
                    if (cmd == "select")
                    {
                        if (lines.Count > 1) problems.Add("select must be the only line");
                        plan.SelA = a; plan.SelB = b;
                        continue;
                    }
                    parts = true;
                    var d = doc.Slice(a, b);
                    double len = (double)d.Length / AudioDoc.Rate, gain = 0, f0 = 0, f1 = 0;
                    bool ok = true;
                    foreach (var o in w.Skip(3))
                    {
                        int eq = o.IndexOf('=');
                        string key = eq > 0 ? o.Substring(0, eq).ToLowerInvariant() : "", val = eq > 0 ? o.Substring(eq + 1) : "";
                        if (val.EndsWith("dB", StringComparison.OrdinalIgnoreCase)) val = val.Substring(0, val.Length - 2);
                        if (!Num(val, out v)) ok = false;
                        else if (key == "gain" && v >= -40 && v <= 20) gain = v;
                        else if (key == "fadein" && v >= 0 && v <= 120) f0 = v;
                        else if (key == "fadeout" && v >= 0 && v <= 120) f1 = v;
                        else ok = false;
                    }
                    if (!ok) { problems.Add("\"" + line + "\": only gain=-40..20, fadein=0..120 and fadeout=0..120 may follow the times"); continue; }
                    if (f0 + f1 > len + 0.01) { problems.Add("\"" + line + "\": the fades are longer than the piece"); continue; }
                    if (gain != 0) d = d.WithGain(0, d.Length, (float)Math.Pow(10, gain / 20));
                    d = Fades(d, f0, f1);
                    res = prev == a ? new AudioDoc(res.Pieces.Concat(d.Pieces.Select((q, i) => i == 0 && Array.BinarySearch(doc.Parts, a) >= 0 ? q.With(true) : q))) : res.Replace(res.Length, res.Length, d);
                    prev = b;
                }
                else if (cmd == "silence" || cmd == "fadein" || cmd == "fadeout")
                {
                    if (w.Length != 2 || !Num(w[1], out v) || v <= 0 || v > 120) { problems.Add("\"" + line + "\": a number of seconds up to 120 is needed"); continue; }
                    if (cmd == "fadein") fin = v;
                    else if (cmd == "fadeout") fout = v;
                    else
                    {
                        int k = (int)(v * AudioDoc.Rate);
                        parts = true;
                        prev = -1;
                        if (k > 0) res = res.Replace(res.Length, res.Length, new AudioDoc(new[] { new AudioPiece(new AudioSource(null, new float[k], new float[k]), 0, k, 1) }));
                    }
                }
                else if (cmd == "normalize" && w.Length == 1) loud = true;
                else problems.Add("\"" + line + "\": unknown instruction");
                if (res.Length > 4L * 3600 * AudioDoc.Rate) { problems.Add("the result is longer than 4 hours"); return null; }
            }
            if (problems.Count > 0) return null;
            if (plan.SelA >= 0) return plan;
            if (splits.Count > 0)
            {
                res = doc;
                foreach (long x in splits) res = res.SplitAt(x);
                if (res != doc) { plan.Doc = res; plan.SplitOnly = true; }
                return plan;
            }
            if (!parts) res = doc;
            if (res.Length < AudioDoc.Rate / 20) { problems.Add("the result would be empty"); return null; }
            if (fin + fout > (double)res.Length / AudioDoc.Rate + 0.01) { problems.Add("the fades are longer than the result"); return null; }
            res = Fades(res, fin, fout);
            if (loud)
            {
                float p = res.Peak(0, res.Length);
                if (p > 1e-4f) res = res.WithGain(0, res.Length, 0.89f / p);   // -1 dB, come "Volume al massimo"
            }
            if (!Same(res, doc)) plan.Doc = res;
            return plan;
        }

        static AudioDoc Fades(AudioDoc d, double fin, double fout)
        {
            long a = Math.Min(d.Length, (long)(fin * AudioDoc.Rate)), b = Math.Min(d.Length - a, (long)(fout * AudioDoc.Rate));
            if (a > 0) d = d.WithFade(0, a, true);
            if (b > 0) d = d.WithFade(d.Length - b, d.Length, false);
            return d;
        }

        static bool Same(AudioDoc a, AudioDoc b)
        {
            if (a.Pieces.Length != b.Pieces.Length) return false;
            for (int i = 0; i < a.Pieces.Length; i++)
            {
                var p = a.Pieces[i];
                var q = b.Pieces[i];
                if (p.Src != q.Src || p.From != q.From || p.Len != q.Len || p.Split != q.Split || Math.Abs(p.Gain - q.Gain) > 1e-5f) return false;
            }
            return true;
        }

        // ---------- richiesta ----------

        // Chiede al modello e prepara il risultato, con un tentativo di correzione. Fuori dal thread della finestra.
        // plan = null: nessuna modifica (solo risposta, o problems)
        public static AiResult Ask(IAiEngine provider, AiRequest req, string request, AudioDoc doc, long selA, long selB, CancellationToken token, Action fixing, List<string> problems, out string message, out AudioPlan plan)
        {
            plan = null;
            req.Messages.Add(new AiMessage("user", Describe(doc, selA, selB) + "\nRequest: " + request));
            var res = provider.Run(req, null, token);
            message = null;
            if (!res.Ok) return res;
            var lines = Extract(res.Text, out message);
            if (lines == null) return res;
            plan = Build(doc, lines, problems);
            if (plan != null || token.IsCancellationRequested) return res;
            if (fixing != null) fixing();
            req.Messages.Add(new AiMessage("assistant", res.Text));
            req.Messages.Add(new AiMessage("user", "The app could not run your block:\n" + string.Join("\n", problems.Take(20)) + "\nSend the complete corrected ```audio block again (all times refer to the same edit, which has not changed), with a short message in the same language as before."));
            var res2 = provider.Run(req, null, token);
            if (!res2.Ok) return res;
            string m2;
            var l2 = Extract(res2.Text, out m2);
            if (l2 == null) return res;
            var p2 = new List<string>();
            plan = Build(doc, l2, p2);
            problems.Clear();
            problems.AddRange(p2);
            if (m2.Length > 0) message = m2;
            return res2;
        }

        // /audioinfo file : la descrizione che riceve l'assistente
        // /audioplan file scaletta.txt out : esegue una risposta scritta in un file
        // /audioask file "richiesta" out [selA selB] : la chiede all'assistente configurato
        public static int Cli(string[] args)
        {
            var s = AudioSource.Load(args[1], null);
            var doc = new AudioDoc(new[] { new AudioPiece(s, 0, s.L.Length, 1) });
            if (args[0] == "/audioinfo") { Console.WriteLine(Describe(doc, 0, 0)); return 0; }
            var problems = new List<string>();
            string msg;
            AudioPlan plan;
            if (args[0] == "/audioplan")
            {
                var lines = Extract(System.IO.File.ReadAllText(args[2], Encoding.UTF8), out msg);
                if (lines == null) { Console.WriteLine("NO block"); return 1; }
                plan = Build(doc, lines, problems);
            }
            else
            {
                string missing;
                var prov = AiSettings.Create(out missing);
                if (prov == null) { Console.WriteLine(missing); return 2; }
                long a = 0, b = 0;
                if (args.Length > 5) { Time(args[4], doc.Length, out a); Time(args[5], doc.Length, out b); }
                var res = Ask(prov, new AiRequest { System = System_ }, args[2], doc, a, b, CancellationToken.None, () => Console.WriteLine("FIXING " + string.Join("; ", problems)), problems, out msg, out plan);
                if (!res.Ok) { Console.WriteLine("ERROR " + res.Error); return 2; }
                Console.WriteLine("REPLY\n" + res.Text + "\n---");
            }
            foreach (var p in problems) Console.WriteLine("PROBLEM " + p);
            if (plan == null) { Console.WriteLine("NOT APPLIED"); return 1; }
            if (plan.SelA >= 0) { Console.WriteLine("SELECT " + T(plan.SelA) + " " + T(plan.SelB)); return 0; }
            if (plan.Doc == null) { Console.WriteLine("SAME"); return 0; }
            plan.Doc.Save(args[3], null);
            Console.WriteLine("APPLIED " + T(doc.Length) + " -> " + T(plan.Doc.Length) + ", " + plan.Doc.Pieces.Length + " pieces, parts at " + string.Join(" ", plan.Doc.Parts.Select(T)));
            return 0;
        }
    }

    partial class MainForm
    {
        // La scheda che si vede: quella audio o il brano
        TuneDoc shown { get { return audioTab ?? cur; } }

        void WelcomeAudio(TuneDoc p)
        {
            Log(p, L.T("Assistente", "Assistant"), L.T("Dimmi come montare l'audio: «togli il silenzio all'inizio e alla fine», «taglia da 1:20 a 1:45», «sposta questo pezzo in fondo» (selezionalo sulla forma d'onda), «fai una versione da 60 secondi».\n\nNon sento la musica: vedo solo durata, silenzi e volume. Per tagliare un ritornello o una parola, selezionala tu o dimmi i tempi. L'audio non esce dal tuo PC.",
                "Tell me how to edit the audio: “remove the silence at the start and at the end”, “cut from 1:20 to 1:45”, “move this section to the end” (select it on the waveform), “make a 60-second version”.\n\nI cannot hear the music: I only see duration, silences and loudness. To cut a chorus or a word, select it yourself or give me the times. The audio never leaves your PC."), Color.FromArgb(124, 58, 237));
        }

        void SendAudio(string text)
        {
            var p = audioTab;
            var pane = p.Audio;
            if (pane.Working) { Log(p, "CorbolMusic", L.T("Aspetta che l'audio sia caricato o salvato, poi riprova.", "Wait until the audio is loaded or saved, then try again."), Color.DarkOrange); return; }
            if (pane.Current.Length == 0) { Log(p, "CorbolMusic", L.T("Prima aggiungi una registrazione: «Aggiungi file», o trascinala qui.", "Add a recording first: “Add file”, or drop it here."), Color.DarkOrange); return; }
            string missing;
            var provider = AiSettings.Create(out missing);
            if (provider == null)
            {
                Log(p, L.T("Assistente", "Assistant"), missing + " " + L.T("Apri le impostazioni dell'assistente.", "Open the assistant settings."), Color.Firebrick);
                ShowAiSettings();
                return;
            }
            RunAudio(provider, p, text);
        }

        void RunAudio(IAiEngine provider, TuneDoc p, string text)
        {
            var pane = p.Audio;
            var doc = pane.Current;
            long a = pane.SelA, b = pane.SelB;
            input.Clear();
            Log(p, L.T("Tu", "You"), text, Color.FromArgb(37, 99, 235));
            var req = new AiRequest { System = AudioPlan.System_ + Corbol.Link.AiPrompt() };
            foreach (var m in p.Convo.Skip(Math.Max(0, p.Convo.Count - 12))) req.Messages.Add(m);
            p.Convo.Add(new AiMessage("user", text + (b > a ? "\n[the selection was " + AudioPlan.T(a) + " to " + AudioPlan.T(b) + "]" : "")));
            p.AiCancel = new CancellationTokenSource();
            var token = p.AiCancel.Token;
            p.AiStatus = L.T("sto preparando il montaggio...", "preparing the edit...");
            Action<string> status = s => { try { BeginInvoke((Action)delegate { if (p.AiCancel != null) { p.AiStatus = s; if (p == shown) ShowProvider(); } }); } catch (InvalidOperationException) { } };
            var cc = AiCore.Unwrap(provider) as ClaudeCodeEngine;
            if (cc != null && cc.Web) cc.ToolUse = use => status(AiWeb.Note(use).Trim('(', ')'));
            UpdateSendButton();
            ShowProvider();
            docTabs.Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                AiResult res = null;
                string message = null, error = null;
                AudioPlan plan = null;
                var problems = new List<string>();
                try { res = AudioPlan.Ask(provider, req, text, doc, a, b, token, () => status(L.T("correggo i tempi...", "fixing the times...")), problems, out message, out plan); }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        p.AiCancel = null;
                        p.AiStatus = null;
                        docTabs.Invalidate();
                        if (p == shown) { UpdateSendButton(); ShowProvider(); }
                        if (!Docs.Contains(p)) return;   // scheda chiusa nel frattempo
                        string who = L.T("Assistente", "Assistant");
                        if (token.IsCancellationRequested || (res != null && res.Cancelled)) { Log(p, who, L.T("Richiesta annullata.", "Request cancelled."), Color.DimGray); return; }
                        if (error != null || !res.Ok) { Log(p, who, error ?? res.Error, Color.Firebrick); return; }
                        var links = Corbol.Link.TakeActions(message, out message);
                        if (string.IsNullOrEmpty(message)) message = L.T("Fatto.", "Done.");
                        Log(p, who, message, Color.FromArgb(124, 58, 237));
                        string done = "";
                        if (problems.Count > 0)
                        {
                            done = "\n[edit not applied]";
                            Log(p, "CorbolMusic", L.T("Non ho potuto eseguire questa modifica, l'audio è rimasto com'era. Prova a indicare i tempi o a selezionare il tratto.", "This edit could not be applied, the audio is unchanged. Try giving the times or selecting the section."), Color.Firebrick);
                        }
                        else if (plan != null && plan.SelA >= 0)
                        {
                            if (pane.SelectFor(doc, plan.SelA, plan.SelB)) done = "\n[section selected]";
                        }
                        else if (plan != null && plan.Doc != null)
                        {
                            if (pane.ApplyFor(doc, plan.Doc, plan.SplitOnly))
                            {
                                done = plan.SplitOnly ? "\n[split applied: same audio and times, new parts]" : "\n[edit applied: the edit and its times have changed]";
                                Log(p, "CorbolMusic", plan.SplitOnly ? "✓ " + L.F("Ora le parti sono {0}: clic sul numero di una parte per selezionarla. Per tornare indietro: Ctrl+Z.", "There are now {0} parts: click the number of a part to select it. To undo: Ctrl+Z.", plan.Doc.PartCount) : "✓ " + L.F("Durata: da {0} a {1}. Ascolta il risultato; per tornare indietro: Ctrl+Z.", "Duration: from {0} to {1}. Listen to the result; to undo: Ctrl+Z.", AudioPlan.T(doc.Length), AudioPlan.T(plan.Doc.Length)), Color.SeaGreen);
                            }
                            else
                            {
                                done = "\n[edit not applied: the user changed the audio meanwhile]";
                                Log(p, "CorbolMusic", L.T("Nel frattempo hai cambiato il montaggio, quindi non ho applicato la modifica: i tempi non tornerebbero. Chiedila di nuovo.", "You changed the audio meanwhile, so this edit was not applied: the times would not match. Ask again."), Color.DarkOrange);
                            }
                        }
                        else if (plan != null)
                        {
                            done = "\n[nothing changed]";
                            Log(p, "CorbolMusic", L.T("L'audio è rimasto uguale: non c'era niente da cambiare.", "The audio is the same: there was nothing to change."), Color.DimGray);
                        }
                        p.Convo.Add(new AiMessage("assistant", message + done));
                        Corbol.Link.RunActions(this, links, (x, txt, ok) => { if (Docs.Contains(p)) Log(p, "CorbolMusic", Corbol.Link.Note(x, txt, ok), ok ? Color.DimGray : Color.DarkOrange); });
                    });
                }
                catch (InvalidOperationException) { }
            });
        }
    }
}
