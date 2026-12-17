// CorbolMusic - comporre musica con l'IA, vedere lo spartito e ascoltarlo.
// La musica è un testo in notazione ABC: l'assistente (Claude Code, Claude API o un servizio compatibile OpenAI)
// lo scrive e lo modifica su richiesta, scritta o dettata a voce; CorbolMusic lo disegna come spartito
// e lo suona con il sintetizzatore MIDI di Windows (o un'altra uscita MIDI). Esporta in .abc e .mid.
// Compatibile con il compilatore csc di .NET Framework 4.x (C# 5).
//
// Riga di comando: CorbolMusic.exe [file.abc]
// Comandi di test, con la versione console (build.bat cli -> CorbolMusic-cli.exe):
//   CorbolMusic-cli.exe /ask file.abc "richiesta" out.abc   -> una richiesta all'assistente
//   CorbolMusic-cli.exe /render file.abc out.png [larghezza]   -> spartito in PNG
//   CorbolMusic-cli.exe /check file.abc                       -> errori e avvisi su stdout
//   CorbolMusic-cli.exe /midi file.abc out.mid                -> esporta MIDI
//   CorbolMusic-cli.exe /wav file.abc out.wav|out.mp3 [file.sf2] [plain] -> esporta audio con il sintetizzatore
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Corbol;

namespace CorbolMusic
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        // Prima si chiamava CorbolSound: le impostazioni (%APPDATA%) e i SoundFont scaricati (%LOCALAPPDATA%)
        // passano nelle cartelle col nome nuovo, una volta sola, così non si perdono e non si riscarica niente.
        static void MoveOldData()
        {
            foreach (var root in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
            {
                try
                {
                    string baseDir = Environment.GetFolderPath(root);
                    string oldDir = Path.Combine(baseDir, "CorbolSound"), newDir = Path.Combine(baseDir, "CorbolMusic");
                    if (!Directory.Exists(oldDir)) continue;
                    if (!Directory.Exists(newDir)) { Directory.Move(oldDir, newDir); continue; }
                    // la cartella nuova c'è già: si spostano solo i file che mancano
                    foreach (var f in Directory.GetFiles(oldDir, "*", SearchOption.AllDirectories))
                    {
                        string dest = Path.Combine(newDir, f.Substring(oldDir.Length + 1));
                        if (File.Exists(dest)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        File.Move(f, dest);
                    }
                }
                catch { }
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            MoveOldData();
            Settings.Load();
            L.Set(Settings.Get("lang", "auto"));
            if (args.Length > 0 && args[0] == "/fingertest") { AttachConsole(-1); return Fingering.CliTest(args); }
            if (args.Length > 2 && (args[0] == "/uishot" || args[0] == "/tracktest" || args[0] == "/singtest"))
            {
                // test: finestra fuori dallo schermo, lezione avviata con alcune note simulate, immagine della finestra
                AttachConsole(-1);
                Application.EnableVisualStyles();
                var f = new MainForm(args[1]) { StartPosition = FormStartPosition.Manual, Location = new Point(-6000, -6000), ShowInTaskbar = false };
                f.Show();
                Application.DoEvents();
                int hand = -1;
                if (args.Length > 3) int.TryParse(args[3], out hand);
                try { Console.WriteLine(args[0] == "/singtest" ? f.SingTest() : args[0] == "/tracktest" ? f.TrackSnapshot(args[2], args.Skip(3).ToArray()) : hand >= 0 ? f.HandSnapshot(args[2], hand) : f.LessonSnapshot(args[2])); }
                catch (Exception ex) { Console.WriteLine("ERROR " + ex); }
                Environment.Exit(0);   // senza salvare sessione e impostazioni
            }
            if (args.Length > 0 && args[0] == "/download")
            {
                // test: scarica GeneralUser GS come fa l'app
                AttachConsole(-1);
                var sw = Stopwatch.StartNew();
                string err = Sound.DownloadGm(null, CancellationToken.None);
                Console.WriteLine("download " + (err ?? "ok") + " in " + sw.ElapsedMilliseconds + " ms, installed=" + Sound.GmInstalled + " " + Sound.GmPath);
                return err == null ? 0 : 1;
            }
            if (args.Length > 0 && args[0] == "/keytest")
            {
                AttachConsole(-1);
                var cases = new Dictionary<string, int[]>
                {
                    { "C (Do Re Mi Fa Sol Sol La Sol)", new[] { 60, 62, 64, 65, 67, 67, 69, 67 } },
                    { "Am (La Si Do Re Mi Sol# La)", new[] { 57, 59, 60, 62, 64, 68, 69, 64, 57 } },
                    { "G (Sol La Si Do Re Mi Fa# Sol)", new[] { 55, 57, 59, 60, 62, 64, 66, 67 } },
                    { "Dm (Re Fa La Sib La Do# Re)", new[] { 62, 65, 69, 70, 69, 61, 62, 57, 62 } },
                    { "Eb (Mib Sol Sib Mib Re Do Sib Lab Sol)", new[] { 63, 67, 70, 75, 74, 72, 70, 68, 67, 63 } },
                    { "F (Fa La Do Sib La Sol Fa)", new[] { 65, 69, 72, 70, 69, 67, 65 } },
                };
                foreach (var kv in cases)
                    Console.WriteLine(kv.Key + " -> " + RecordingToAbc.DetectKey(kv.Value.Select((p, i) => new RecNote { Pitch = p, On = i * 500, Off = i * 500 + 450 }).ToList()));
                return 0;
            }
            if (args.Length > 0 && args[0] == "/mictest")
            {
                // prova del microfono: ascolta 3 secondi e dice cosa è arrivato
                AttachConsole(-1);
                var clk = Stopwatch.StartNew();
                string err;
                var m = MicRecorder.Start(args.Length > 1 ? args[1] : null, () => clk.Elapsed.TotalMilliseconds, () => true, out err);
                if (m == null) { Console.WriteLine("ERROR " + err); return 1; }
                Thread.Sleep(3000);
                m.Dispose();
                Console.WriteLine("samples=" + m.Tracker.Samples + " frames=" + m.Count + " peak=" + m.Tracker.Peak.ToString("0.0000") + " offsetMs=" + m.Tracker.MsOffset.ToString("0.0") + " notes=" + m.Snapshot(3000).Count);
                return 0;
            }
            if (args.Length > 0 && (args[0] == "/render" || args[0] == "/check" || args[0] == "/midi" || args[0] == "/ask" || args[0] == "/wav" || args[0] == "/play" || args[0] == "/rectest" || args[0] == "/pdf" || args[0] == "/png" || args[0] == "/musicxml" || args[0] == "/hum" || args[0] == "/edit" || args[0] == "/bars" || args[0] == "/section" || args[0] == "/asksection" || args[0] == "/lessontest" || args[0] == "/pianotest" || args[0] == "/import" || args[0] == "/decode" || args[0] == "/audiojoin" || args[0] == "/audioinfo" || args[0] == "/audioplan" || args[0] == "/audioask"))
                return CommandLine(args);

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) =>
                MessageBox.Show(L.T("Si è verificato un errore:", "An error occurred:") + "\n" + e.Exception.Message, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error);
            var form = new MainForm(args.FirstOrDefault(a => !a.StartsWith("/")));
            // comandi dalle altre app Corbol (CorbolLink.cs): open <file .abc>, abc <titolo> <testo ABC> in una scheda nuova
            Corbol.Link.Start("CorbolMusic", L.T);
            Corbol.Link.Handle("open", delegate (List<string> a) { form.FromLink(); foreach (var f in a) if (f.Trim().Length > 0) form.OpenFile(f); return "ok"; });
            Corbol.Link.Handle("abc", delegate (List<string> a)
            {
                if (a.Count == 0 || a[a.Count - 1].Trim().Length == 0) throw new Exception("abc: missing ABC text");
                form.FromLink();
                form.NewTuneFromText(a[a.Count - 1]);
                return "ok";
            });
            Corbol.Link.Ready();
            Application.Run(form);
            return 0;
        }

        // WAV (PCM 16 bit o float 32) -> mono alla frequenza "rate" (interpolazione lineare)
        internal static float[] WavMono(string path, int rate)
        {
            var b = File.ReadAllBytes(path);
            int pos = 12, ch = 1, sr = 44100, bits = 16, fmt = 1;
            float[] mono = null;
            while (pos + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, pos, 4);
                int len = BitConverter.ToInt32(b, pos + 4);
                if (id == "fmt ") { fmt = BitConverter.ToInt16(b, pos + 8); ch = BitConverter.ToInt16(b, pos + 10); sr = BitConverter.ToInt32(b, pos + 12); bits = BitConverter.ToInt16(b, pos + 22); if (fmt == -2) fmt = BitConverter.ToInt16(b, pos + 32); }
                if (id == "data")
                {
                    len = Math.Min(len, b.Length - pos - 8);
                    int bps = bits / 8, frames = len / (bps * ch);
                    mono = new float[frames];
                    for (int i = 0; i < frames; i++)
                    {
                        float s = 0;
                        for (int c = 0; c < ch; c++)
                        {
                            int o = pos + 8 + (i * ch + c) * bps;
                            s += fmt == 3 ? BitConverter.ToSingle(b, o) : BitConverter.ToInt16(b, o) / 32768f;
                        }
                        mono[i] = s / ch;
                    }
                    break;
                }
                pos += 8 + len + (len & 1);
            }
            if (mono == null) return new float[0];
            int n = (int)((long)mono.Length * rate / sr);
            var r = new float[n];
            for (int i = 0; i < n; i++)
            {
                double x = (double)i * sr / rate;
                int a = (int)x;
                double f = x - a;
                r[i] = a + 1 < mono.Length ? (float)(mono[a] * (1 - f) + mono[a + 1] * f) : mono[Math.Min(a, mono.Length - 1)];
            }
            return r;
        }

        static int CommandLine(string[] args)
        {
            AttachConsole(-1);
            try
            {
                if (args[0] == "/import")
                {
                    // /import file.mid|.musicxml|.mxl [out.abc] : converte in ABC e controlla il risultato
                    string abc = Importer.ToAbc(args[1]);
                    if (args.Length > 2) File.WriteAllText(args[2], abc, new UTF8Encoding(false));
                    else Console.WriteLine(abc);
                    var it = AbcParser.Parse(abc);
                    Console.WriteLine("voices=" + it.Voices.Count + " measures=" + it.MeasureCount + " key=" + it.Key.Name + " tempo=" + it.Tempo + " errors=" + it.Errors.Count + " warnings=" + it.Warnings.Count);
                    foreach (var e in it.Errors.Take(10)) Console.WriteLine("ERROR " + e);
                    foreach (var w in it.Warnings.Take(10)) Console.WriteLine("WARN  " + w);
                    return it.Errors.Count > 0 ? 3 : 0;
                }
                if (args[0] == "/audiojoin") return AudioDoc.CliJoin(args);
                if (args[0].StartsWith("/audio")) return AudioPlan.Cli(args);
                if (args[0] == "/decode")
                {
                    // /decode in.mp3 out.wav [velocità%] [da secondi] [durata secondi] : base audio decodificata e rallentata
                    Func<int, double, double> arg = (i, d) => args.Length > i ? double.Parse(args[i], CultureInfo.InvariantCulture) : d;
                    BackingTrack.RenderWav(args[1], args[2], arg(3, 100) / 100, arg(4, 0) * 1000, arg(5, 0) * 1000);
                    return 0;
                }
                var tune = AbcParser.Parse(File.ReadAllText(args[1], Encoding.UTF8));
                if (args[0] == "/lessontest") return LessonEngine.CliTest(tune, args);
                if (args[0] == "/pianotest") return PianoListener.CliTest(tune, args, WavMono);
                if (args[0] == "/check")
                {
                    Console.WriteLine();
                    Console.WriteLine("voices=" + tune.Voices.Count + " measures=" + tune.MeasureCount + " elems=" + tune.Elems.Count + " key=" + tune.Key.Name + " tempo=" + tune.Tempo);
                    foreach (var v in tune.Voices) Console.WriteLine("  voice " + v.Id + " \"" + v.Name + "\" clef=" + v.Clef + " program=" + v.Program + " volume=" + v.Volume + " drums=" + v.Drums + " measures=" + v.Measures.Count);
                    foreach (var e in tune.Errors) Console.WriteLine("ERROR " + e);
                    foreach (var w in tune.Warnings) Console.WriteLine("WARN  " + w);
                    var tl = Timeline.Build(tune);
                    Console.WriteLine("order=" + string.Join(",", tl.Order.Select(i => (i + 1).ToString())) + " notes=" + tl.Notes.Count + " duration=" + (tl.TotalMs / 1000).ToString("0.0") + "s");
                    return tune.Errors.Count > 0 ? 1 : 0;
                }
                if (args[0] == "/ask")
                {
                    // /ask file.abc "richiesta" out.abc : una richiesta all'assistente configurato, senza finestra
                    string missing;
                    var prov = AiSettings.Create(out missing);
                    if (prov == null) { Console.WriteLine(missing); return 2; }
                    var req = new AiRequest { System = Composer.System };
                    req.Messages.Add(new AiMessage("user", "Current tune:\n```abc\n" + File.ReadAllText(args[1], Encoding.UTF8).Trim() + "\n```\n\nRequest: " + args[2]));
                    var res = prov.Run(req, null, CancellationToken.None);
                    if (!res.Ok) { Console.WriteLine("ERROR " + res.Error); return 2; }
                    string msg;
                    string abc = Composer.ExtractAbc(res.Text, out msg);
                    Console.WriteLine("MESSAGE " + msg);
                    if (abc != null) File.WriteAllText(args[3], abc, new UTF8Encoding(false));
                    return abc != null ? 0 : 1;
                }
                if (args[0] == "/edit")
                {
                    // /edit file.abc voce battuta elemento[.nota] comando [valore] out.abc : modifica una nota (indici da 1), stampa le differenze
                    string src = File.ReadAllText(args[1], Encoding.UTF8).Replace("\r\n", "\n");
                    var idx = args[4].Split('.');
                    var eel = tune.Voices[int.Parse(args[2]) - 1].Measures[int.Parse(args[3]) - 1].Elems[int.Parse(idx[0]) - 1];
                    var ehd = idx.Length > 1 ? eel.Notes[int.Parse(idx[1]) - 1] : null;
                    int val = args.Length > 7 ? int.Parse(args[6]) : 0;
                    string why = null;
                    var one = new List<Elem> { eel };
                    var ed = args[5] == "rest" ? NoteEdit.ToRests(tune, src, one)
                        : args[5] == "fill" ? NoteEdit.Fill(tune, src, eel, out why)
                        : args[5] == "del" ? NoteEdit.RemoveHead(src, eel, ehd)
                        : args[5] == "len" ? NoteEdit.SetLength(tune, src, eel, val, out why)
                        : NoteEdit.Move(tune, src, one, ehd, (MoveKind)Enum.Parse(typeof(MoveKind), args[5]), val, true, out why);
                    if (ed == null) { Console.WriteLine("NO " + why); return 1; }
                    string res = TextEdit.Apply(src, ed);
                    File.WriteAllText(args[args.Length - 1], res, new UTF8Encoding(false));
                    return 0;
                }
                if (args[0] == "/bars")
                {
                    // /bars file.abc v0-v1 b0-b1 cut out.abc : taglia
                    // /bars file.abc v0-v1 b0-b1 replace|insert dest.abc voce battuta out.abc : copia e incolla (battuta oltre l'ultima = in fondo)
                    string src = File.ReadAllText(args[1], Encoding.UTF8).Replace("\r\n", "\n"), why;
                    var vr = args[2].Split('-').Select(int.Parse).ToArray();
                    var br = args[3].Split('-').Select(int.Parse).ToArray();
                    var reg = new ScoreRegion { V0 = vr[0] - 1, V1 = vr[vr.Length - 1] - 1, M0 = br[0] - 1, M1 = br[br.Length - 1] - 1 };
                    string res;
                    if (args[4] == "cut") res = BarEdit.Cut(src, reg, out why);
                    else
                    {
                        var clip = BarEdit.Copy(src, reg, out why);
                        res = clip == null ? null : BarEdit.Paste(File.ReadAllText(args[5], Encoding.UTF8).Replace("\r\n", "\n"), clip, int.Parse(args[6]) - 1, int.Parse(args[7]) - 1,
                            args[4] == "insert" ? PasteMode.Insert : PasteMode.Replace, out why);
                    }
                    if (res == null) { Console.WriteLine("NO " + why); return 1; }
                    File.WriteAllText(args[args.Length - 1], res, new UTF8Encoding(false));
                    return 0;
                }
                if (args[0] == "/section" || args[0] == "/asksection")
                {
                    // /section file.abc v0-v1 b0-b1 risposta.txt out.abc : stampa la sezione e applica una risposta
                    // /asksection file.abc v0-v1 b0-b1 "richiesta" out.abc : la stessa cosa chiedendo all'assistente configurato
                    string src = File.ReadAllText(args[1], Encoding.UTF8).Replace("\r\n", "\n");
                    var vr = args[2].Split('-').Select(int.Parse).ToArray();
                    var br = args[3].Split('-').Select(int.Parse).ToArray();
                    var sec = Section.Create(tune, src, new ScoreRegion { V0 = vr[0] - 1, V1 = vr[vr.Length - 1] - 1, M0 = br[0] - 1, M1 = br[br.Length - 1] - 1 }, null, null);
                    if (sec == null) { Console.WriteLine("NO section"); return 1; }
                    Console.WriteLine(sec.Label + sec.Prompt);
                    string reply;
                    if (args[0] == "/section") reply = File.ReadAllText(args[4], Encoding.UTF8);
                    else
                    {
                        string missing;
                        var prov = AiSettings.Create(out missing);
                        if (prov == null) { Console.WriteLine(missing); return 2; }
                        var rq = new AiRequest { System = Composer.System + Section.Rules };
                        rq.Messages.Add(new AiMessage("user", "Current tune:\n```abc\n" + src.Trim() + "\n```" + sec.Prompt + "\n\nRequest: " + args[4]));
                        var rs = prov.Run(rq, null, CancellationToken.None);
                        if (!rs.Ok) { Console.WriteLine("ERROR " + rs.Error); return 2; }
                        reply = rs.Text;
                        Console.WriteLine("REPLY\n" + reply);
                    }
                    string msg;
                    var sl = Section.Extract(reply, out msg);
                    if (sl == null) { Console.WriteLine("NO block"); return 1; }
                    var probs = new List<string>();
                    string outText = sec.Apply(src, sl, probs);
                    foreach (var q in probs) Console.WriteLine("PROBLEM " + q);
                    if (outText == null) { Console.WriteLine("NOT APPLIED"); return 1; }
                    File.WriteAllText(args[5], outText, new UTF8Encoding(false));
                    Console.WriteLine("APPLIED");
                    return 0;
                }
                if (args[0] == "/play")
                {
                    // /play file.abc [file.sf2] : suona con il motore audio e stampa la posizione (test di WASAPI)
                    string sf2 = args.Length > 2 ? args[2] : Sound.GmPath;
                    var tl = Timeline.Build(tune);
                    var pl = new Player();
                    bool ended = false;
                    pl.Finished += () => ended = true;
                    var sw = Stopwatch.StartNew();
                    pl.Play(tl, 0, sf2, "");
                    Console.WriteLine("start " + sw.ElapsedMilliseconds + " ms, error=" + (pl.Error ?? "none"));
                    while (!ended && sw.Elapsed.TotalSeconds < tl.TotalMs / 1000 + 5)
                    {
                        Thread.Sleep(1000);
                        Console.WriteLine("t=" + sw.Elapsed.TotalSeconds.ToString("0.0") + "s pos=" + (pl.PositionMs / 1000).ToString("0.00") + "s playing=" + pl.Playing);
                    }
                    Console.WriteLine("ended=" + ended + " total=" + (tl.TotalMs / 1000).ToString("0.0") + "s");
                    pl.Stop();
                    AudioEngine.Shutdown();
                    return 0;
                }
                if (args[0] == "/rectest")
                {
                    // /rectest file.abc out.abc startMeasure : simula una melodia suonata "a mano" e la aggiunge come voce
                    var tl = Timeline.Build(tune);
                    int startM = args.Length > 3 ? int.Parse(args[3]) : 0;
                    double t0 = RecordingToAbc.BarStartMs(tune, tl, startM);
                    double q = 60000.0 / tune.Tempo;   // semiminima
                    var rnd = new Random(7);
                    // (altezza, inizio in semiminime, durata in semiminime): due battute di 4/4 con crome, minime, un accordo e una sincope
                    var melody = new[] { Tuple.Create(60, 0.0, 1.0), Tuple.Create(62, 1.0, 0.5), Tuple.Create(64, 1.5, 0.5), Tuple.Create(65, 2.0, 1.0), Tuple.Create(67, 3.0, 1.5),
                                         Tuple.Create(69, 4.5, 0.5), Tuple.Create(67, 5.0, 1.0), Tuple.Create(66, 6.0, 0.5), Tuple.Create(64, 6.5, 0.5), Tuple.Create(62, 7.0, 1.0),
                                         Tuple.Create(48, 8.0, 4.0), Tuple.Create(55, 8.0, 4.0), Tuple.Create(60, 8.0, 4.0), Tuple.Create(64, 8.0, 4.0) };
                    var notes = melody.Select(m => new RecNote { Pitch = m.Item1, Vel = 90, On = t0 + m.Item2 * q + rnd.Next(-30, 31), Off = t0 + (m.Item2 + m.Item3 * 0.85) * q + rnd.Next(-30, 31) }).ToList();
                    bool empty = !tune.Elems.Any(e => !e.IsRest);
                    string text = File.ReadAllText(args[1], Encoding.UTF8).Replace("\r\n", "\n");
                    var bt = tune;
                    if (empty) { string k = RecordingToAbc.DetectKey(notes); Console.WriteLine("key=" + k); if (k != null) { text = MainForm.ReplaceKey(text, k); bt = AbcParser.Parse(text); } }
                    int last;
                    string music = RecordingToAbc.Build(bt, tl, startM, notes, 240, bt.Key, bt.UnitNum, bt.UnitDen, out last);
                    File.WriteAllText(args[2], MainForm.InsertVoice(text, music, 0, "treble", empty), new UTF8Encoding(false));
                    Console.WriteLine(music);
                    return 0;
                }
                if (args[0] == "/pdf" || args[0] == "/png" || args[0] == "/musicxml")
                {
                    // /pdf file.abc out.pdf [raster] · /png file.abc out.png · /musicxml file.abc out.musicxml
                    var tl = Timeline.Build(tune);
                    if (args[0] == "/musicxml") { MusicXml.Write(args[2], tune, tl); Console.WriteLine("ok"); return 0; }
                    var pages = new ScorePages(tune);
                    if (args[0] == "/png") { Console.WriteLine(string.Join(Environment.NewLine, pages.SavePng(args[2]))); return 0; }
                    bool vector = args.Length > 3 && args[3] == "raster" ? false : pages.SavePdfVector(args[2]);
                    if (!vector) pages.SavePdfRaster(args[2]);
                    Console.WriteLine((vector ? "vector" : "raster") + " pages=" + pages.Count);
                    return 0;
                }
                if (args[0] == "/wav")
                {
                    // /wav file.abc out.wav|out.mp3 [file.sf2] [plain] [sing] : plain = esecuzione letterale, sing = con le voci che cantano
                    if (args.Length > 4) Perform.Enabled = !args.Skip(4).Contains("plain");   // non viene salvato
                    string sf2 = args.Length > 3 ? args[3] : Sound.GmPath;
                    var tl = Timeline.Build(tune);
                    var sw = Stopwatch.StartNew();
                    var sung = new List<Sung>();
                    if (args.Skip(4).Contains("sing"))
                    {
                        Canto.Enabled = true;   // non viene salvato
                        sung = Canto.Plan(tl);
                        Canto.Prepare(sung, tl.TotalMs);
                        foreach (var v in sung) { if (v.Error != null) Console.WriteLine("ERROR " + v.Error); else Canto.Check(v); }
                        Console.WriteLine("singing voices=" + sung.Count + " in " + sw.ElapsedMilliseconds + " ms");
                    }
                    var rest = tl.Without(sung.Where(v => v.L != null).SelectMany(v => v.Replaced));
                    AudioEngine.RenderWav(args[2], sf2, Player.BuildEvents(rest, 0).ToArray(), tl.TotalMs, null, CancellationToken.None, sung);
                    Console.WriteLine("rendered " + (tl.TotalMs / 1000).ToString("0.0") + "s of music in " + sw.ElapsedMilliseconds + " ms");
                    return 0;
                }
                if (args[0] == "/midi") { MidiFile.Write(args[2], tune, Timeline.Build(tune)); return 0; }
                if (args[0] == "/hum")
                {
                    // /hum base.abc in.wav : trascrive un audio (canto, fischio) come se arrivasse dal microfono, sul brano base (vuoto)
                    var tr = new PitchTracker();
                    var pcm = WavMono(args[2], PitchTracker.Rate);
                    for (int i = 0; i < pcm.Length; i += 1024) { int n = Math.Min(1024, pcm.Length - i); var b = new float[n]; Array.Copy(pcm, i, b, 0, n); tr.Feed(b, n); }
                    int shift;
                    if (args.Length > 3 && args[3] == "frames") { var fr = tr.Frames(); for (int i = 0; i < fr.Count; i++) Console.WriteLine(((int)tr.FrameMs(i)) + " " + fr[i].Midi.ToString("0.00") + " " + fr[i].Rms.ToString("0.0000")); }
                    var notes = PitchTracker.Notes(tr.Frames(), tr.FrameMs, out shift);
                    foreach (var nt in notes) Console.WriteLine(((int)nt.On).ToString().PadLeft(6) + "-" + ((int)nt.Off).ToString().PadLeft(6) + "  " + nt.Pitch + "  v" + nt.Vel);
                    Console.WriteLine("notes=" + notes.Count + " octaveShift=" + shift);
                    var tl0 = Timeline.Build(tune);
                    string k = RecordingToAbc.DetectKey(notes);
                    string text = File.ReadAllText(args[1], Encoding.UTF8).Replace("\r\n", "\n");
                    if (k != null) text = MainForm.ReplaceKey(text, k);
                    var bt = AbcParser.Parse(text);
                    int lastM;
                    string music = RecordingToAbc.Build(bt, tl0, 0, notes, 240, bt.Key, bt.UnitNum, bt.UnitDen, out lastM, true);
                    Console.WriteLine(MainForm.InsertVoice(text, music, 73, "treble", true));
                    return 0;
                }
                int width = args.Length > 3 ? int.Parse(args[3]) : 1200;
                using (var bmp = ScoreView.Render(tune, width, 9f)) bmp.Save(args[2], ImageFormat.Png);
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 2; }
        }
    }

    // Impostazioni in %APPDATA%\CorbolMusic\settings.txt, righe "chiave=valore".
    static class Settings
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CorbolMusic");
        static readonly string Path_ = Path.Combine(Dir, "settings.txt");
        static readonly Dictionary<string, string> values = new Dictionary<string, string>();

        public static void Load()
        {
            try
            {
                if (!File.Exists(Path_)) return;
                foreach (var ln in File.ReadAllLines(Path_, Encoding.UTF8))
                {
                    int i = ln.IndexOf('=');
                    if (i > 0) values[ln.Substring(0, i).Trim()] = ln.Substring(i + 1).Trim();
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path_));
                File.WriteAllLines(Path_, values.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value), new UTF8Encoding(false));
            }
            catch { }
        }

        public static string Get(string key, string def) { string v; return values.TryGetValue(key, out v) ? v : def; }
        public static void Remove(string key) { values.Remove(key); }
        public static int Get(string key, int def) { int v; return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def; }
        public static bool Get(string key, bool def) { string v = Get(key, ""); return v == "1" ? true : v == "0" ? false : def; }
        public static void Set(string key, string v) { values[key] = v ?? ""; }
        public static void Set(string key, int v) { values[key] = v.ToString(CultureInfo.InvariantCulture); }
        public static void Set(string key, bool v) { values[key] = v ? "1" : "0"; }
    }

    // Icone dal font Segoe Fluent Icons (Windows 11) o Segoe MDL2 Assets (Windows 10)
    static class Glyphs
    {
        public const char New = '', Open = '', Save = '', Export = '', Play = '', Stop = '',
            Undo = '', Redo = '', ZoomIn = '', ZoomOut = '', Code = '', More = '', Mic = '', Record = '', Keyboard = '';
        public const char Mixer = '';

        static string font;
        static string Font
        {
            get
            {
                if (font == null)
                {
                    font = "";
                    foreach (var n in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
                        using (var f = new System.Drawing.Font(n, 10f))
                            if (f.Name == n) { font = n; break; }
                }
                return font;
            }
        }

        public static Bitmap Make(char c, int px, Color color)
        {
            var b = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            if (Font.Length == 0) return b;
            using (var g = Graphics.FromImage(b))
            using (var f = new System.Drawing.Font(Font, px * 0.8f, GraphicsUnit.Pixel))
            using (var br = new SolidBrush(color))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(c.ToString(), f, br, new RectangleF(0, 1, px, px), sf);
            }
            return b;
        }
    }

    // Istruzioni per il modello e lettura delle risposte
    static class Composer
    {
        public const string System = @"You are the music assistant of CorbolMusic, a Windows app that shows the score of a tune and plays it through MIDI.
The user asks you to compose new music, change the current tune, or answer questions about it. The user may be dictating by voice, so expect transcription mistakes and interpret them sensibly. You work in ABC notation (standard 2.1).

HOW TO REPLY
- First a short message for the user, in the user's language (1 to 4 sentences): what you did, or the answer to the question. Plain text, no markdown headings, no lists unless asked.
- Then, only if the music changes, the COMPLETE new tune in ONE fenced block that starts with ```abc . The block replaces the whole tune, so never send partial tunes, excerpts or diffs. If the user only asks a question, do not include a block.

ABC RULES (the app supports exactly this subset)
- Header, in this order: X:1, T:title (in the user's language), C:composer (""CorbolMusic AI"" for your own compositions unless told otherwise), M:meter (4/4, 3/4, 6/8, 2/4, C...), L:1/8, Q:1/4=bpm, then the V: declarations, then K:key as the LAST header line (K:G, K:Am, K:Bb, K:F#m, K:D dor...).
- One voice per staff. Declare each voice in the header, e.g. V:1 name=""Flute"" clef=treble . In the body, start each voice's music with its own V: line followed by %%MIDI program N (General MIDI 0-127: 0 piano, 4 electric piano, 19 organ, 24 nylon guitar, 25 steel guitar, 32 acoustic bass, 33 electric bass, 40 violin, 41 viola, 42 cello, 48 strings, 52 choir, 53 voice oohs (a sung melody), 56 trumpet, 57 trombone, 60 horn, 65 alto sax, 68 oboe, 71 clarinet, 73 flute, 80 synth lead, 88 synth pad). Write all of voice 1, then all of voice 2, and so on.
- Use clef=bass for low parts (bass, cello, trombone, piano left hand). A piano is two voices (right hand clef=treble, left hand clef=bass), both program 0.
- Drums: a voice with name=""Drums"" clef=perc; in the body after its V: line write %%MIDI channel 10 and this drum map:
%%MIDI drummap F 36
%%MIDI drummap c 38
%%MIDI drummap g 42
%%MIDI drummap ^g 46
%%MIDI drummap a 49
%%MIDI drummap f 51
%%MIDI drummap e 50
%%MIDI drummap d 47
%%MIDI drummap A 43
  (F kick, c snare, g closed hi-hat, ^g open hi-hat, a crash, f ride, e/d/A toms). Simultaneous hits are chords: [Fg] = kick + hi-hat.
- EVERY bar must last exactly what M: says, in EVERY voice (only a pickup bar at the very start may be shorter). Count each bar carefully before answering. All voices must have the same number of bars and use the same repeat signs.
- Notes: C D E F G A B c d e f g a b; C is middle C; octaves with ' (up) and , (down): C, = C3, c' = C6. Accidentals ^ (sharp) _ (flat) = (natural); an accidental lasts until the end of the bar. Lengths are multiples of L: A2 A3 A4 A6 A8, A/2, A3/2. Dotted pairs: A>B. Rests z (z2, z4...). Chords [CEG]2. Ties A2-A2 (also across bar lines). Triplets (3ABC.
- Beams: notes written without spaces are beamed together; separate beat groups with spaces (in 4/4 with L:1/8 write ""ABcd efga"" or ""AB cd ef ga"", never one letter per word for eighth notes).
- Bar lines | , double bar ||, final bar |] at the end. Repeats |: ... :| with alternative endings |1 ... :|2 ... |] .
- Chord symbols in double quotes before a note: ""Am""A2 ""G7""G2. Dynamics before a note: !p! !mp! !mf! !f! !ff! .
- Inline changes only at the start of a bar: [K:D] [M:3/4] [Q:1/4=90].
- Articulations and phrasing, written before the note and after its chord symbol and dynamics (""Am""!mf!.A2): staccato .A , accent !accent!A , tenuto !tenuto!A , marcato !marcato!A . Slurs: (ABc d2) . Hairpins: !<(! before the first note and !<)! before the last one for a crescendo, !>(! and !>)! for a diminuendo; end them on a new dynamic when there is one. The app draws and plays all of them.
- Use these marks where a good player would expect them (slurs on lyrical string and wind phrases, staccato on light accompaniments, a few accents and hairpins), not on every note. Close every slur and hairpin in the same voice, within about two bars; never nest slurs, never put a mark on a rest, and do not write ( immediately before a digit except for triplets: a slur over a triplet is ((3ABC) .
- Lyrics: when the user asks for words, a song to sing or a vocal part, or the tune already has lyrics, write a w: line right after each line of the sung voice, in the user's language unless asked otherwise. One syllable per note, in order: spaces between words, - between the syllables of a word (w: Fra Mar-ti-no), _ holds the previous syllable over one more note (a melisma, and every note that continues a tie), * leaves a note without a syllable; rests take nothing. A second w: line right under the first is verse 2 (sung on the repeat). Count the syllables of each line: they must match its notes exactly. Give a sung part a singable melody (mostly stepwise, comfortable range, about one note per syllable, natural word stress on strong beats). Keep existing w: lines when you change other things, and rewrite them when you change the notes they belong to.
- Do not use grace notes, decorations other than the ones above, or other % directives.
- Write about 4 bars per line in the body.

MUSIC
- Write idiomatic, memorable music: clear phrases (usually 4 or 8 bars), coherent harmony and voice leading, a satisfying cadence at the end, and realistic ranges for each instrument.
- When changing a tune, keep everything the user did not ask to change (title, voices, instruments, notes, articulations, slurs, hairpins, and any %%MIDI control 7 N volume lines). To change the volume of a voice, use %%MIDI control 7 N (0-127, normal 110) right after its %%MIDI program line.
- Unless the user asks for something else, aim for 8 to 32 bars.
- The message also lists the other open tabs (other tunes of the user). When the user names a tab or speaks of the tabs, the ABC of those tabs is included too: you can borrow themes, voices or harmonies from them or combine them, but your block always replaces only the current tune. If the user mentions a tab whose tune is not included, say so and ask them to name it.
- A voice named ""Registrazione"" or ""Recording"" was played by the user on a keyboard, or sung, hummed or whistled into the microphone, and quantized automatically. Treat it as the user's own idea and keep it unless asked to change it, but it may contain small rhythm or note mistakes (fix them only if asked). When asked to continue, harmonize, accompany or arrange it, build on it: keep its key, meter and character.";

        public const string StartTune = @"X:1
T:Benvenuto in CorbolMusic
C:CorbolMusic
M:4/4
L:1/8
Q:1/4=100
V:1 name=""Melodia"" clef=treble
V:2 name=""Basso"" clef=bass
K:G
V:1
%%MIDI program 0
|: !mf!""G""B2 dB c2 BA | ""Em""G2 B2 E4 | ""C""E2 GE ""D""F2 AF | ""G""G6 z2 :|
""C""e2 ed c2 BA | ""G""B2 dB G4 | ""Am""A2 cA ""D7""F2 AF | ""G""G8 |]
V:2
%%MIDI program 32
|: G,,4 D,4 | E,,4 B,,4 | C,4 D,4 | G,,6 z2 :|
C,4 E,4 | G,,4 D,4 | A,,4 D,4 | G,,8 |]
";

        // Separa il messaggio dal blocco ```abc (null se la risposta non contiene musica)
        public static string ExtractAbc(string text, out string message)
        {
            message = (text ?? "").Trim();
            if (text == null) return null;
            int a = text.IndexOf("```abc", StringComparison.OrdinalIgnoreCase);
            int bodyStart;
            if (a >= 0) bodyStart = a + 6;
            else
            {
                a = text.IndexOf("```", StringComparison.Ordinal);
                if (a < 0 || text.IndexOf("K:", a, StringComparison.Ordinal) < 0)
                {
                    int x = text.IndexOf("X:", StringComparison.Ordinal);
                    if (x >= 0 && text.IndexOf("\nK:", x, StringComparison.Ordinal) > 0)
                    {
                        message = text.Substring(0, x).Trim();
                        return text.Substring(x).Trim() + "\n";
                    }
                    return null;
                }
                bodyStart = a + 3;
            }
            int nl = text.IndexOf('\n', bodyStart);
            if (nl >= 0) bodyStart = nl + 1;
            int b = text.IndexOf("```", bodyStart, StringComparison.Ordinal);
            string abc = b > 0 ? text.Substring(bodyStart, b - bodyStart) : text.Substring(bodyStart);
            message = (text.Substring(0, a) + (b > 0 ? text.Substring(b + 3) : "")).Trim();
            return abc.Trim() + "\n";
        }
    }

    partial class MainForm : Form
    {
        readonly float scale;
        readonly ToolStrip tool = new ToolStrip();
        readonly ToolStripButton bNew = new ToolStripButton(), bOpen = new ToolStripButton(), bSave = new ToolStripButton(),
            bPlay = new ToolStripButton(), bUndo = new ToolStripButton(), bRedo = new ToolStripButton(), bKeys = new ToolStripButton(), bZoomIn = new ToolStripButton(), bZoomOut = new ToolStripButton(), bCode = new ToolStripButton(), bMixer = new ToolStripButton(), bAudioCut = new ToolStripButton();
        readonly ToolStripLabel lTime = new ToolStripLabel();
        readonly ToolStripDropDownButton bMore = new ToolStripDropDownButton(), bExport = new ToolStripDropDownButton();
        readonly ToolStripButton bUpdate = new ToolStripButton();   // compare solo quando c'è una versione nuova
        readonly ToolStripMenuItem miMidi = new ToolStripMenuItem(), miWav = new ToolStripMenuItem(), miMp3 = new ToolStripMenuItem(), miPdf = new ToolStripMenuItem(), miXml = new ToolStripMenuItem(), miPng = new ToolStripMenuItem(), miPrint = new ToolStripMenuItem(), miAbc = new ToolStripMenuItem();
        readonly ToolStripLabel lScoreHead = new ToolStripLabel(), lSoundHead = new ToolStripLabel();
        readonly StatusStrip status = new StatusStrip();
        readonly ToolStripStatusLabel sProblems = new ToolStripStatusLabel(), sInfo = new ToolStripStatusLabel(), sSound = new ToolStripStatusLabel();
        readonly SplitContainer split = new SplitContainer(), leftSplit = new SplitContainer();
        readonly ScoreView score = new ScoreView();
        readonly TextBox editor = new TextBox();
        readonly Panel side = new Panel();
        readonly Label lAi = new Label(), lProvider = new Label();
        readonly LinkLabel lnkSettings = new LinkLabel();
        readonly TextBox input = new TextBox();
        readonly Button btSend = new Button(), btMic = new Button();
        readonly ToolTip tips = new ToolTip();
        // ricerca su internet attiva: pallino verde accanto a "Assistente"
        readonly PictureBox webDot = new PictureBox { SizeMode = PictureBoxSizeMode.CenterImage, Visible = false, BackColor = Color.Transparent };
        readonly System.Windows.Forms.Timer parseTimer = new System.Windows.Forms.Timer { Interval = 350 };
        readonly System.Windows.Forms.Timer playTimer = new System.Windows.Forms.Timer { Interval = 30 };
        readonly Player player = new Player();

        Tune tune;
        Timeline timeline;
        bool loading;

        // Schede: ogni scheda è un brano (TuneDoc) con testo, file, versioni, conversazione e chat; cur è quella attiva.
        // Le proprietà qui sotto sono quelle della scheda attiva; l'assistente lavora invece sulla scheda da cui è partito.
        readonly TabStrip docTabs = new TabStrip { Dock = DockStyle.Top };
        readonly ContextMenuStrip tabMenu = new ContextMenuStrip(), listMenu = new ContextMenuStrip();
        List<TuneDoc> Docs { get { return docTabs.Docs; } }
        TuneDoc cur;
        string path { get { return cur.FilePath; } set { cur.FilePath = value; } }
        string savedText { get { return cur.SavedText; } set { cur.SavedText = value; } }
        List<string> versions { get { return cur.Versions; } }
        int version { get { return cur.Version; } set { cur.Version = value; } }
        List<AiMessage> convo { get { return cur.Convo; } }
        RichTextBox log { get { return shown.Log; } }       // il pannello dell'assistente è quello della scheda che si vede
        bool Busy { get { return shown.AiCancel != null; } }

        int S(int v) { return (int)Math.Round(v * scale); }

        public MainForm(string file)
        {
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(S(1320), S(840));
            MinimumSize = new Size(S(800), S(500));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            AllowDrop = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // c'è sempre almeno una scheda
            cur = NewTabDoc();
            Docs.Add(cur);
            docTabs.Active = cur;

            BuildToolbar();
            BuildSide();

            score.DpiScale = scale;
            score.Dock = DockStyle.Fill;
            SetupScore();
            editor.Multiline = true;
            editor.ScrollBars = ScrollBars.Both;
            editor.WordWrap = false;
            editor.AcceptsTab = true;
            editor.HideSelection = false;
            editor.Font = new Font("Consolas", 10f);
            editor.Dock = DockStyle.Fill;
            editor.TextChanged += delegate { cur.Text = editor.Text; if (!loading) { parseTimer.Stop(); parseTimer.Start(); UpdateTitle(); } };
            parseTimer.Tick += delegate { parseTimer.Stop(); Reparse(); };

            leftSplit.Dock = DockStyle.Fill;
            leftSplit.Orientation = Orientation.Horizontal;
            leftSplit.Panel1.Controls.Add(score);
            BuildLive();
            BuildTrack();
            score.BringToFront();
            leftSplit.Panel2.Controls.Add(editor);
            split.Dock = DockStyle.Fill;
            split.FixedPanel = FixedPanel.Panel2;
            split.Panel1.Controls.Add(leftSplit);
            split.Panel2.Controls.Add(side);
            side.Dock = DockStyle.Fill;

            status.Items.AddRange(new ToolStripItem[] { sProblems, sInfo, sSound });
            sSound.IsLink = true;
            sSound.LinkColor = Color.FromArgb(124, 58, 237);
            sSound.Click += delegate { var m = SoundMenu(); var cm = new ContextMenuStrip(); while (m.DropDownItems.Count > 0) cm.Items.Add(m.DropDownItems[0]); cm.Show(status, status.PointToClient(Cursor.Position)); };
            sProblems.IsLink = true;
            sProblems.Click += delegate { ShowProblems(); };
            sInfo.Spring = true;
            sInfo.TextAlign = ContentAlignment.MiddleRight;

            Controls.Add(split);
            Controls.Add(docTabs);
            Controls.Add(tool);
            Controls.Add(status);

            docTabs.TabSelected += Activate;
            docTabs.TabCloseRequested += d => CloseTab(d);
            docTabs.NewRequested += NewTune;
            docTabs.TabContextMenu += ShowTabMenu;
            docTabs.ListRequested += ShowTabList;

            playTimer.Tick += delegate { UpdatePlayback(); };
            player.Finished += () => { try { BeginInvoke((Action)delegate { if (lessonRunning && lesson != null && lesson.Clocked) LessonPassDone(); else StopUi(); }); } catch { } };

            Load += delegate
            {
                split.SplitterDistance = Math.Max(S(300), split.Width - S(380));
                leftSplit.SplitterDistance = Math.Max(S(200), leftSplit.Height - S(190));
                bool showCode = Settings.Get("showCode", true);
                leftSplit.Panel2Collapsed = !showCode;
                bCode.Checked = showCode;
                LayoutSide();
                input.Focus();
                ShowKeys(Settings.Get("showKeys", true));
                OpenMidiIn();
                // carica il SoundFont in anticipo, così il primo "Suona" parte subito
                string sf2 = Sound.ActiveSoundFont;
                if (sf2 != null) ThreadPool.QueueUserWorkItem(delegate { string e2; AudioEngine.Get(sf2, out e2); });
                Updater.CheckIfDue(this);   // al massimo una volta al giorno, se attivo
            };
            FormClosing += (s, e) =>
            {
                if (recording) StopPlayback();
                if (!ConfirmAll()) { e.Cancel = true; return; }
                player.Stop();
                CloseLive();
                foreach (var d in Docs) if (d.AiCancel != null) d.AiCancel.Cancel();
                SaveSession();
                AudioEngine.Shutdown();
                Settings.Set("showCode", !leftSplit.Panel2Collapsed);
                Settings.Save();
            };
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) OpenFiles(files);   // ognuno nella sua scheda
            };

            ApplyTexts();
            RestoreSession();   // i file aperti la volta scorsa, ognuno nella sua scheda
            if (file != null && File.Exists(file)) OpenFile(file);
            if (cur.Versions.Count == 0) LoadText(Composer.StartTune, null, true);
        }

        void Welcome(TuneDoc p)
        {
            Log(p, L.T("Assistente", "Assistant"), L.T("Ciao! Dimmi che musica vuoi: «componi un valzer malinconico per pianoforte», «aggiungi una batteria», «rendila più veloce». Puoi anche dettare la richiesta con il pulsante del microfono. Clic in un punto dello spartito per selezionare quella nota o quella battuta (trascina per prenderne di più): la richiesta vale solo lì. Doppio clic per suonare da quel punto.",
                "Hi! Tell me what music you want: “compose a melancholic piano waltz”, “add drums”, “make it faster”. You can also dictate your request with the microphone button. Click the score to select that note or bar (drag for more): your request then applies only there. Double-click to play from that point."), Color.FromArgb(124, 58, 237));
        }

        ToolStripButton Btn(ToolStripButton b, char glyph, Action click)
        {
            b.Image = Glyphs.Make(glyph, S(20), Color.FromArgb(40, 40, 40));
            b.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            b.Click += delegate { click(); };
            tool.Items.Add(b);
            return b;
        }

        void BuildToolbar()
        {
            tool.GripStyle = ToolStripGripStyle.Hidden;
            tool.ImageScalingSize = new Size(S(20), S(20));
            tool.Padding = new Padding(S(6), S(3), S(6), S(3));
            tool.RenderMode = ToolStripRenderMode.System;
            tool.BackColor = Color.FromArgb(250, 250, 250);
            Btn(bNew, Glyphs.New, NewTune);
            Btn(bOpen, Glyphs.Open, OpenDialog);
            Btn(bSave, Glyphs.Save, () => Save(false));
            bExport.Image = Glyphs.Make(Glyphs.Export, S(20), Color.FromArgb(40, 40, 40));
            bExport.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            miMidi.Click += delegate { ExportMidi(); };
            miWav.Click += delegate { ExportWav(); };
            miMp3.Click += delegate { ExportMp3(); };
            miPdf.Click += delegate { ExportScore("pdf"); };
            miXml.Click += delegate { ExportScore("musicxml"); };
            miPng.Click += delegate { ExportScore("png"); };
            miAbc.Click += delegate { Save(true); };
            miPrint.Click += delegate { PrintScore(); };
            lScoreHead.ForeColor = lSoundHead.ForeColor = Color.Gray;
            lScoreHead.Font = lSoundHead.Font = new Font("Segoe UI Semibold", 8.5f);
            bExport.DropDownItems.AddRange(new ToolStripItem[] { lScoreHead, miPdf, miXml, miPng, miAbc, miPrint, new ToolStripSeparator(), lSoundHead, miWav, miMp3, miMidi });
            tool.Items.Add(bExport);
            tool.Items.Add(new ToolStripSeparator());
            Btn(bPlay, Glyphs.Play, TogglePlay);
            bPlay.Font = new Font("Segoe UI Semibold", 9f);
            SetupRecButton();
            Btn(bAudioCut, '\uE8C6', () => ShowAudioEdit());
            bAudioCut.Image = Glyphs.Make('\uE8C6', S(20), Color.FromArgb(124, 58, 237));
            bAudioCut.ForeColor = Color.FromArgb(124, 58, 237);
            bAudioCut.Font = new Font("Segoe UI Semibold", 9f);
            tool.Items.Add(lTime);
            lTime.ForeColor = Color.DimGray;
            tool.Items.Add(new ToolStripSeparator());
            Btn(bUndo, Glyphs.Undo, Undo).DisplayStyle = ToolStripItemDisplayStyle.Image;
            Btn(bRedo, Glyphs.Redo, Redo).DisplayStyle = ToolStripItemDisplayStyle.Image;
            tool.Items.Add(new ToolStripSeparator());
            Btn(bZoomOut, Glyphs.ZoomOut, () => score.Zoom /= 1.15f).DisplayStyle = ToolStripItemDisplayStyle.Image;
            Btn(bZoomIn, Glyphs.ZoomIn, () => score.Zoom *= 1.15f).DisplayStyle = ToolStripItemDisplayStyle.Image;
            Btn(bKeys, Glyphs.Keyboard, () => ShowKeys(!livePanel.Visible));
            Btn(bMixer, Glyphs.Mixer, ShowMixer);
            Btn(bCode, Glyphs.Code, () =>
            {
                leftSplit.Panel2Collapsed = !leftSplit.Panel2Collapsed;
                bCode.Checked = !leftSplit.Panel2Collapsed;
            });
            bMore.Image = Glyphs.Make(Glyphs.More, S(20), Color.FromArgb(40, 40, 40));
            bMore.DisplayStyle = ToolStripItemDisplayStyle.Image;
            bMore.ShowDropDownArrow = false;
            bMore.Alignment = ToolStripItemAlignment.Right;
            bMore.DropDownOpening += delegate { BuildMoreMenu(); };
            bMore.DropDownItems.Add("-");   // perché il menu si apra
            tool.Items.Add(bMore);
            bUpdate.Alignment = ToolStripItemAlignment.Right;
            bUpdate.ForeColor = Color.FromArgb(124, 58, 237);
            bUpdate.Font = new Font("Segoe UI Semibold", 9f);
            bUpdate.Visible = false;
            bUpdate.Click += delegate { Updater.Offer(this); };
            tool.Items.Add(bUpdate);
            Updater.Available += delegate
            {
                bUpdate.Text = L.F("Aggiorna a {0}", "Update to {0}", Updater.Version);
                bUpdate.ToolTipText = L.F("È disponibile CorbolMusic {0}", "CorbolMusic {0} is available", Updater.Version);
                bUpdate.Visible = true;
            };
        }

        void BuildMoreMenu()
        {
            bMore.DropDownItems.Clear();
            var lang = new ToolStripMenuItem(L.T("Lingua", "Language"));
            foreach (var o in new[] { Tuple.Create("auto", L.T("Automatica (come Windows)", "Automatic (like Windows)")), Tuple.Create("it", "Italiano"), Tuple.Create("en", "English") })
            {
                var code = o.Item1;
                var it = new ToolStripMenuItem(o.Item2) { Checked = L.Setting == code };
                it.Click += delegate { L.Set(code); Settings.Set("lang", code); Settings.Save(); ApplyTexts(); Reparse(); };
                lang.DropDownItems.Add(it);
            }
            bMore.DropDownItems.Add(lang);

            var cutAudio = new ToolStripMenuItem(L.T("Taglia e unisci audio (MP3)...", "Cut and join audio (MP3)..."));
            cutAudio.Click += delegate { ShowAudioEdit(); };
            bMore.DropDownItems.Add(cutAudio);
            bMore.DropDownItems.Add(SoundMenu());
            bMore.DropDownItems.Add(MidiInMenu());
            var ai = new ToolStripMenuItem(L.T("Impostazioni dell'assistente...", "Assistant settings..."));
            ai.Click += delegate { ShowAiSettings(); };
            bMore.DropDownItems.Add(ai);
            bMore.DropDownItems.Add(Corbol.Link.OpenInMenu(L.T("App Corbol", "Corbol apps"), null));
            bMore.DropDownItems.Add(new ToolStripSeparator());
            var upd = new ToolStripMenuItem(L.T("Controlla aggiornamenti", "Check for updates"));
            upd.Click += delegate { Updater.Check(this, true); };
            bMore.DropDownItems.Add(upd);
            var autoUpd = new ToolStripMenuItem(L.T("Controlla aggiornamenti all'avvio", "Check for updates at startup")) { Checked = Updater.Auto };
            autoUpd.Click += delegate { Updater.Auto = !Updater.Auto; };
            bMore.DropDownItems.Add(autoUpd);
            var wiki = new ToolStripMenuItem(L.T("Guida (wiki)", "Guide (wiki)"));
            wiki.Click += delegate { Updater.OpenUrl(AppVersion.RepoUrl + "/wiki"); };
            bMore.DropDownItems.Add(wiki);
            var about = new ToolStripMenuItem(L.T("Informazioni su CorbolMusic", "About CorbolMusic"));
            about.Click += delegate { AboutForm.ShowFor(this, Icon); };
            bMore.DropDownItems.Add(about);
        }

        void BuildSide()
        {
            side.Padding = new Padding(S(12), S(10), S(12), S(10));
            side.BackColor = Color.White;
            lAi.Font = new Font("Segoe UI Semibold", 11f);
            lProvider.ForeColor = Color.DimGray;
            lProvider.AutoEllipsis = true;
            lnkSettings.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkSettings.LinkColor = lnkSettings.ActiveLinkColor = Color.FromArgb(124, 58, 237);
            lnkSettings.TextAlign = ContentAlignment.TopRight;
            lnkSettings.LinkClicked += delegate { ShowAiSettings(); };
            input.Multiline = true;
            input.ScrollBars = ScrollBars.Vertical;
            input.Font = new Font("Segoe UI", 10f);
            input.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; SendOrStop(); } };
            btSend.Click += delegate { SendOrStop(); };
            btMic.Image = Glyphs.Make(Glyphs.Mic, S(18), Color.FromArgb(50, 50, 50));
            btMic.Click += delegate { Dictate(); };
            side.Controls.AddRange(new Control[] { lAi, webDot, lnkSettings, lProvider, log, lSel, lnkSel, input, btMic, btSend });
            webDot.BringToFront();   // sopra l'etichetta "Assistente", che lo coprirebbe
            side.Resize += delegate { LayoutSide(); };
        }

        void LayoutSide()
        {
            int x = side.Padding.Left, w = side.ClientSize.Width - side.Padding.Horizontal, y = side.Padding.Top;
            lAi.SetBounds(x, y, w - S(110), S(26));
            webDot.SetBounds(x + TextRenderer.MeasureText(lAi.Text, lAi.Font).Width, y, S(14), S(26));
            lnkSettings.SetBounds(x + w - S(110), y + S(5), S(110), S(18));
            y += S(26);
            lProvider.SetBounds(x, y, w, S(18)); y += S(24);
            int bottom = side.ClientSize.Height - side.Padding.Bottom;
            btSend.SetBounds(x + w - S(80), bottom - S(32), S(80), S(32));
            btMic.SetBounds(btSend.Left - S(40), bottom - S(32), S(34), S(32));
            input.SetBounds(x, bottom - S(38) - S(76), w, S(76));
            // sopra la casella: la sezione a cui si applica la richiesta
            int selH = lSel.Visible ? S(26) : 0;
            lSel.SetBounds(x, input.Top - S(24), w - S(84), S(20));
            lnkSel.SetBounds(x + w - S(84), input.Top - S(24), S(84), S(20));
            log.SetBounds(x, y, w, Math.Max(S(40), input.Top - S(8) - selH - y));
        }

        void ApplyTexts()
        {
            ApplyTrackTexts();
            bNew.Text = L.T("Nuovo", "New");
            bNew.ToolTipText = L.T("Nuovo brano in una scheda nuova (Ctrl+N)", "New tune in a new tab (Ctrl+N)");
            bOpen.Text = L.T("Apri", "Open");
            bOpen.ToolTipText = L.T("Apri uno o più file, ognuno nella sua scheda (Ctrl+O): brani ABC, MIDI e MusicXML (diventano ABC), oppure un audio (MP3, MPEG...) come base del brano", "Open one or more files, each in its own tab (Ctrl+O): ABC tunes, MIDI and MusicXML (they become ABC), or an audio file (MP3, MPEG...) as the tune's backing track");
            bSave.Text = L.T("Salva", "Save");
            bSave.ToolTipText = L.T("Salva in formato ABC (Ctrl+S)", "Save as ABC (Ctrl+S)");
            bExport.Text = L.T("Esporta", "Export");
            bExport.ToolTipText = L.T("Scarica lo spartito (PDF, MusicXML, PNG, ABC), stampalo, o esporta il suono (WAV, MP3, MIDI)", "Download the score (PDF, MusicXML, PNG, ABC), print it, or export the sound (WAV, MP3, MIDI)");
            lScoreHead.Text = L.T("SPARTITO", "SCORE");
            lSoundHead.Text = L.T("SUONO", "SOUND");
            miPdf.Text = L.T("PDF - da stampare o condividere (A4)", "PDF - to print or share (A4)");
            miXml.Text = L.T("MusicXML - per MuseScore, Sibelius, Finale, Dorico", "MusicXML - for MuseScore, Sibelius, Finale, Dorico");
            miPng.Text = L.T("Immagine PNG (una per pagina, 300 dpi)", "PNG image (one per page, 300 dpi)");
            miAbc.Text = L.T("Notazione ABC (.abc)", "ABC notation (.abc)");
            miPrint.Text = L.T("Stampa...   Ctrl+P", "Print...   Ctrl+P");
            miWav.Text = L.T("Audio WAV (.wav) - con il suono scelto", "WAV audio (.wav) - with the chosen sound");
            miMp3.Text = L.T("Audio MP3 (.mp3) - più leggero, per condividerlo", "MP3 audio (.mp3) - smaller, for sharing");
            miMidi.Text = L.T("MIDI (.mid) - per DAW e tastiere   Ctrl+E", "MIDI (.mid) - for DAWs and keyboards   Ctrl+E");
            ShowSound();
            bUndo.ToolTipText = L.T("Versione precedente (Ctrl+Z)", "Previous version (Ctrl+Z)");
            bRedo.ToolTipText = L.T("Versione successiva (Ctrl+Y)", "Next version (Ctrl+Y)");
            bZoomOut.ToolTipText = L.T("Rimpicciolisci (Ctrl+rotellina)", "Zoom out (Ctrl+wheel)");
            bZoomIn.ToolTipText = L.T("Ingrandisci (Ctrl+rotellina)", "Zoom in (Ctrl+wheel)");
            bCode.Text = L.T("Codice ABC", "ABC code");
            bAudioCut.Text = L.T("Taglia audio", "Cut audio");
            bAudioCut.ToolTipText = L.T("Taglia e unisci audio: taglia, copia, incolla e unisci MP3 e altre registrazioni", "Cut and join audio: cut, copy, paste and join MP3s and other recordings");
            bMixer.Text = "Mixer";
            bMixer.ToolTipText = L.T("Volume di ogni voce (strumenti, mano destra e sinistra del pianoforte)", "Volume of each voice (instruments, piano right and left hand)");
            if (mixer != null) { mixer.ApplyTexts(); mixer.SetVoices(tune); }
            bCode.ToolTipText = L.T("Mostra o nascondi il testo ABC del brano", "Show or hide the tune's ABC text");
            bMore.ToolTipText = L.T("Altro", "More");
            lAi.Text = L.T("Assistente", "Assistant");
            lnkSettings.Text = L.T("Impostazioni", "Settings");
            tips.SetToolTip(btMic, L.T("Detta la richiesta (dettatura vocale di Windows, Win+H)", "Dictate the request (Windows voice typing, Win+H)"));
            UpdatePlayButton();
            UpdateSendButton();
            ShowSelection();
            ApplyLiveTexts();
            ShowProvider();
            UpdateTitle();
        }

        // ---------- brano, versioni, file ----------

        void LoadText(string text, string file, bool asSaved)
        {
            LeaveAudio();
            StopPlayback();
            loading = true;
            editor.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            loading = false;
            path = file;
            if (asSaved) savedText = editor.Text;
            selDoc = null;   // un altro brano: la selezione di prima non vale più
            versions.Clear();
            versions.Add(editor.Text);
            version = 0;
            Reparse();
            UpdateTitle();
        }

        void SetText(string text)
        {
            Commit();
            StopPlayback();
            loading = true;
            editor.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            loading = false;
            Commit();
            Reparse();
            UpdateTitle();
        }

        // Salva il testo attuale come nuova versione (se è cambiato)
        void Commit() { Commit(cur, editor.Text); }

        static void Commit(TuneDoc d, string text)
        {
            if (d.Version >= 0 && d.Version < d.Versions.Count && d.Versions[d.Version] == text) return;
            if (d.Version < d.Versions.Count - 1) d.Versions.RemoveRange(d.Version + 1, d.Versions.Count - d.Version - 1);
            d.Versions.Add(text);
            d.Version = d.Versions.Count - 1;
        }

        // Testo nuovo (dall'assistente) per la scheda d: se non è quella attiva si aggiorna in memoria, come nuova versione
        void SetDocText(TuneDoc d, string text)
        {
            if (d == cur) { SetText(text); return; }
            Commit(d, d.Text);
            d.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            Commit(d, d.Text);
            try { d.TuneTitle = AbcParser.Parse(d.Text).Title ?? ""; } catch { }
            docTabs.Invalidate();
        }

        void Undo()
        {
            Commit();
            if (version <= 0) return;
            version--;
            ShowVersion();
        }

        void Redo()
        {
            if (version >= versions.Count - 1) return;
            version++;
            ShowVersion();
        }

        void ShowVersion()
        {
            StopPlayback();
            loading = true;
            editor.Text = versions[version];
            loading = false;
            Reparse();
            UpdateTitle();
        }

        void Reparse()
        {
            parseTimer.Stop();
            tune = AbcParser.Parse(editor.Text);
            cur.TuneTitle = tune.Title ?? "";
            timeline = null;
            // la selezione sullo spartito resta dov'era, se il brano è lo stesso
            var sel = selDoc == cur ? score.SaveSelection() : null;
            selDoc = cur;
            score.Tune = tune;
            score.RestoreSelection(sel);
            int nErr = tune.Errors.Count, nWarn = tune.Warnings.Count;
            if (nErr + nWarn == 0) { sProblems.Text = "✓ " + L.T("Nessun problema", "No problems"); sProblems.ForeColor = Color.SeaGreen; }
            else
            {
                sProblems.Text = "⚠ " + (nErr > 0 ? L.F("{0} errori", "{0} errors", nErr) + (nWarn > 0 ? ", " : "") : "") + (nWarn > 0 ? L.F("{0} avvisi", "{0} warnings", nWarn) : "");
                sProblems.ForeColor = nErr > 0 ? Color.Firebrick : Color.DarkOrange;
            }
            var tl = Timeline.Build(tune);
            timeline = tl;
            ShowTempo(tune.Tempo);
            sInfo.Text = L.F("{0} voci · {1} battute · {2} · ♩={3} · {4}", "{0} voices · {1} bars · {2} · ♩={3} · {4}",
                tune.Voices.Count, tune.MeasureCount, tune.Key.Name, tune.Tempo, Clock(tl.TotalMs));
            lTime.Text = "";
            if (mixer != null && mixer.Visible) mixer.SetVoices(tune);
            if (lessonOn) { if (lessonRunning) LessonStopRun(); FillLessonHands(); UpdateBarMap(); }
            SyncTrackFromText();
            SetTool(bUndo, true);
            SetTool(bRedo, version < versions.Count - 1);
        }

        // ---------- mixer ----------

        MixerForm mixer;

        void ShowMixer()
        {
            if (mixer == null)
            {
                mixer = new MixerForm(scale);
                mixer.LiveChange += MixerLive;
                mixer.Commit += MixerCommit;
                var r = RectangleToScreen(ClientRectangle);
                mixer.Location = new Point(r.Right - S(520), r.Top + S(90));
            }
            mixer.SetVoices(tune);
            if (!mixer.Visible) mixer.Show(this);
            mixer.Activate();
        }

        // Il volume si sente subito, anche durante la riproduzione
        void MixerLive(int idx, int volume)
        {
            var tl = player.Playing ? player.Timeline : null;
            if (tl == null || idx >= tl.Voices.Count) return;
            int ch;
            if (tl.Channels.TryGetValue(tl.Voices[idx], out ch)) player.SendLive(0xB0 | ch, 7, volume);
            var singing = player.Singing;
            if (singing != null) foreach (var s in singing) if (s.Voice == tl.Voices[idx]) s.SetVolume(volume);
        }

        // ...e si scrive nel brano ("%%MIDI control 7 N" nella voce), come nuova versione annullabile, senza fermare la musica
        void MixerCommit(int idx, int volume)
        {
            if (tune == null || idx >= tune.Voices.Count) return;
            if (parseTimer.Enabled) Reparse();   // posizioni aggiornate se si stava scrivendo
            if (idx >= tune.Voices.Count) return;
            var v = tune.Voices[idx];
            if (v.Volume == volume) return;
            int start, len;
            string ins;
            if (!AbcParser.VolumeEdit(editor.Text.Replace("\r\n", "\n"), v, volume, out start, out len, out ins)) return;
            Commit();
            int a = CrlfPos(start), b = CrlfPos(start + len);
            int selA = editor.SelectionStart, selL = editor.SelectionLength;
            ins = ins.Replace("\n", "\r\n");
            loading = true;
            editor.Select(a, b - a);
            editor.SelectedText = ins;
            loading = false;
            int delta = ins.Length - (b - a);
            if (selA >= b) selA += delta;
            selA = Math.Max(0, Math.Min(editor.TextLength, selA));
            editor.Select(selA, selA + selL <= editor.TextLength ? selL : 0);
            Commit();
            Reparse();
            UpdateTitle();
        }

        void ShowProblems()
        {
            if (tune == null || tune.Errors.Count + tune.Warnings.Count == 0) return;
            MessageBox.Show(this, string.Join("\n", tune.Errors.Concat(tune.Warnings)), L.T("Problemi nel brano", "Problems in the tune"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        static string Clock(double ms)
        {
            int s = (int)(ms / 1000);
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        bool Modified { get { return editor.Text != savedText; } }

        void UpdateTitle()
        {
            if (audioTab != null)
            {
                Text = (audioTab.Modified ? "• " : "") + audioTab.Title + " - " + L.T("Taglia e unisci audio", "Cut and join audio") + " - CorbolMusic";
                docTabs.Invalidate();
                return;
            }
            string name = path != null ? Path.GetFileName(path) : tune != null && tune.Title.Length > 0 ? tune.Title : L.T("Senza titolo", "Untitled");
            Text = (Modified ? "• " : "") + name + " - CorbolMusic";
            docTabs.Invalidate();
        }

        bool ConfirmDiscard()
        {
            if (!Modified) return true;
            var r = MessageBox.Show(this, L.T("Salvare le modifiche al brano?", "Save changes to the tune?"), "CorbolMusic", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return Save(false);
            return true;
        }

        // Nuovo brano in una scheda nuova (Ctrl+N, il «+» o il doppio clic sulla barra delle schede)
        public void FromLink()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        // Un brano mandato da un'altra app Corbol: in una scheda nuova
        public void NewTuneFromText(string abc)
        {
            if (!cur.Untouched)
            {
                var p = NewTabDoc();
                Docs.Insert(Docs.IndexOf(docTabs.Active) + 1, p);
                Activate(p);
            }
            LoadText(abc.Trim() + "\n", null, false);
        }

        void NewTune()
        {
            var p = NewTabDoc();
            Docs.Insert(Docs.IndexOf(docTabs.Active) + 1, p);
            Activate(p);
            LoadText("X:1\nT:" + L.T("Nuovo brano", "New tune") + "\nM:4/4\nL:1/8\nQ:1/4=100\nK:C\n", null, true);
            input.Focus();
        }

        void OpenDialog()
        {
            string audio = string.Join(";", AudioDecoder.Extensions.Select(x => "*" + x));
            string all = "*.abc;" + string.Join(";", Importer.Extensions.Select(x => "*" + x)) + ";" + audio;
            using (var d = new OpenFileDialog
            {
                Filter = L.T("Brani, MIDI, MusicXML e audio", "Tunes, MIDI, MusicXML and audio") + "|" + all + "|" +
                         L.T("Brani ABC", "ABC tunes") + " (*.abc)|*.abc|" +
                         "MIDI (*.mid)|*.mid;*.midi;*.kar|" +
                         "MusicXML (*.musicxml, *.mxl)|*.musicxml;*.mxl;*.xml|" +
                         L.T("Audio come base (MP3, MPEG...)", "Audio as backing track (MP3, MPEG...)") + "|" + audio + "|" +
                         L.T("Tutti i file", "All files") + "|*.*",
                Multiselect = true
            })
                if (d.ShowDialog(this) == DialogResult.OK)
                    OpenFiles(d.FileNames);
        }

        // Apre il file in una scheda: quella dove è già aperto, quella attiva se non è stata toccata, altrimenti una nuova
        public void OpenFile(string file)
        {
            try
            {
                string full = Path.GetFullPath(file);
                if (AudioDecoder.IsAudio(full)) { OpenAudio(full); return; }
                if (Importer.CanImport(full) && !LooksLikeAbc(full)) { ImportFile(full); return; }
                var open = Docs.FirstOrDefault(d => d.FilePath != null && string.Equals(Path.GetFullPath(d.FilePath), full, StringComparison.OrdinalIgnoreCase));
                if (open != null) { Activate(open); return; }
                string text = File.ReadAllText(full, Encoding.UTF8);
                if (!cur.Untouched)
                {
                    var p = NewTabDoc();
                    Docs.Insert(Docs.IndexOf(docTabs.Active) + 1, p);
                    Activate(p);
                }
                LoadText(text, full, true);
                convo.Clear();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        // Un .xml potrebbe essere anche un ABC rinominato: si guarda l'inizio
        static bool LooksLikeAbc(string file)
        {
            try
            {
                using (var r = new StreamReader(file))
                {
                    var buf = new char[512];
                    int n = r.Read(buf, 0, buf.Length);
                    string head = new string(buf, 0, n).TrimStart().TrimStart((char)0xFEFF).TrimStart();
                    return head.StartsWith("X:") || head.StartsWith("%abc");
                }
            }
            catch { return false; }
        }

        // ---------- schede ----------

        TuneDoc NewTabDoc()
        {
            int n = 1;
            while (Docs.Any(x => x.FilePath == null && x.UntitledNo == n)) n++;
            var d = new TuneDoc { UntitledNo = n };
            d.Log = NewLog();
            Welcome(d);
            return d;
        }

        static RichTextBox NewLog()
        {
            return new RichTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(248, 248, 248), Font = new Font("Segoe UI", 9.5f), DetectUrls = false };
        }

        // Il pannello a destra passa alla conversazione di p, con la richiesta che si stava scrivendo
        void ShowChat(TuneDoc p)
        {
            foreach (var old in side.Controls.OfType<RichTextBox>().ToList()) side.Controls.Remove(old);
            side.Controls.Add(p.Log);
            LayoutSide();
            p.Log.SelectionStart = p.Log.TextLength;
            p.Log.ScrollToCaret();
            input.Text = p.Input;
            input.SelectionStart = input.TextLength;
            UpdateSendButton();
            ShowProvider();
        }

        // Passa alla scheda p. La riproduzione si ferma (una registrazione in corso finisce nella scheda dove è partita).
        void Activate(TuneDoc p)
        {
            if (!Docs.Contains(p)) return;
            if (p.Audio != null) { EnterAudio(p); return; }
            LeaveAudio();
            if (p == cur) return;
            StopPlayback();
            if (Docs.Contains(cur))
            {
                Commit();
                cur.Text = editor.Text;
                cur.Input = input.Text;
            }
            Show(p);
        }

        void Show(TuneDoc p)
        {
            cur = p;
            docTabs.Active = p;
            docTabs.EnsureVisible(p);
            loading = true;
            editor.Text = p.Text;
            loading = false;
            editor.SelectionStart = 0;
            editor.ScrollToCaret();
            ShowChat(p);
            Reparse();
            UpdateTitle();
        }

        // Chiude la scheda chiedendo di salvare se serve. false = l'utente ha annullato
        // (o sta salvando un montaggio audio: alla fine si richiama then, o di nuovo la chiusura)
        bool CloseTab(TuneDoc p, Action then = null)
        {
            if (!Docs.Contains(p)) return true;
            var audio = audioTab;
            if (p.AiCancel != null)
            {
                Activate(p);
                if (MessageBox.Show(this, p.Audio != null ? L.T("L'assistente sta ancora lavorando su questo montaggio. Fermarlo e chiudere la scheda?", "The assistant is still working on this edit. Stop it and close the tab?")
                                    : L.T("L'assistente sta ancora componendo per questo brano. Fermarlo e chiudere la scheda?", "The assistant is still composing for this tune. Stop it and close the tab?"),
                                    "CorbolMusic", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            }
            if (p.Audio != null) return CloseAudio(p, then);
            if (p == cur) p.Text = editor.Text;
            if (p.Modified)
            {
                Activate(p);
                if (!ConfirmDiscard()) return false;
            }
            if (p.AiCancel != null) p.AiCancel.Cancel();
            int i = Docs.IndexOf(p);
            if (Docs.Count(d => d.Audio == null) == 1)
            {
                // l'ultimo brano non sparisce: ne resta uno nuovo
                NewTune();
            }
            else if (p == cur) Activate(Docs.Skip(i + 1).Concat(Docs.Take(i).Reverse()).First(d => d.Audio == null));
            Docs.Remove(p);
            if (audio != null) Activate(audio);   // si guardava una scheda audio: ci si resta
            p.Log.Dispose();
            docTabs.Invalidate();
            return true;
        }

        void CloseMany(List<TuneDoc> list)
        {
            foreach (var p in list) if (!CloseTab(p, () => CloseMany(list))) break;
        }

        // Alla chiusura: per ogni brano modificato chiede se salvarlo. false = l'utente ha annullato
        bool ConfirmAll()
        {
            cur.Text = editor.Text;
            var audio = Docs.Where(d => d.Audio != null).ToList();
            foreach (var d in audio)
            {
                if (d.Modified && !d.Audio.Discard) Activate(d);
                if (d.Audio.CanClose(Close)) continue;   // se lo sta salvando, alla fine si chiude
                if (!d.Audio.Saving) foreach (var o in audio) o.Audio.Discard = false;
                return false;
            }
            foreach (var d in Docs.ToList())
            {
                if (d.Audio != null || !d.Modified) continue;
                Activate(d);
                if (ConfirmDiscard()) continue;
                foreach (var o in audio) o.Audio.Discard = false;
                return false;
            }
            return true;
        }

        void NextTab(int step)
        {
            if (Docs.Count < 2) return;
            Activate(Docs[(Docs.IndexOf(docTabs.Active) + step + Docs.Count) % Docs.Count]);
        }

        static ToolStripMenuItem TabItem(string text, EventHandler click, string keys = null)
        {
            var mi = new ToolStripMenuItem(text, null, click);
            if (keys != null) mi.ShortcutKeyDisplayString = keys;
            return mi;
        }

        // "Manda a": il brano alle altre app Corbol installate. Se è salvato e non cambiato va il file .abc a chi lo sa aprire,
        // altrimenti (e alle app che non aprono i file .abc) il testo ABC, come contenuto "abc" (CorbolLink.cs).
        ToolStripMenuItem SendToMenu(TuneDoc p)
        {
            return Corbol.Link.OpenInMenu(L.T("Manda a", "Send to"),
                () => p.FilePath != null && !p.Modified && File.Exists(p.FilePath) ? new[] { p.FilePath } : null,
                () => p.Text.Trim().Length == 0 ? null : new Corbol.LinkContent(p.Title, p.Text, "abc"));
        }

        void ShowTabMenu(TuneDoc p, Point pt)
        {
            tabMenu.Items.Clear();
            int i = Docs.IndexOf(p);
            var closeRight = TabItem(L.T("Chiudi le schede a destra", "Close tabs to the right"), delegate { CloseMany(Docs.Skip(Docs.IndexOf(p) + 1).ToList()); });
            closeRight.Enabled = i < Docs.Count - 1;
            var others = TabItem(L.T("Chiudi le altre schede", "Close other tabs"), delegate { CloseMany(Docs.Where(x => x != p).ToList()); });
            others.Enabled = Docs.Count > 1;
            var copy = TabItem(L.T("Copia percorso", "Copy path"), delegate { try { Clipboard.SetText(p.File); } catch { } });
            var folder = TabItem(L.T("Apri la cartella del file", "Open containing folder"), delegate { try { Process.Start("explorer.exe", "/select,\"" + p.File + "\""); } catch { } });
            copy.Enabled = folder.Enabled = p.File != null;
            tabMenu.Items.AddRange(new ToolStripItem[]
            {
                TabItem(L.T("Chiudi", "Close"), delegate { CloseTab(p); }, "Ctrl+W"),
                others, closeRight, new ToolStripSeparator(),
                TabItem(L.T("Nuovo brano", "New tune"), delegate { NewTune(); }, "Ctrl+N"),
                new ToolStripSeparator(), copy, folder
            });
            if (p.Audio == null) tabMenu.Items.Add(SendToMenu(p));
            tabMenu.Show(docTabs, pt);
        }

        void ShowTabList()
        {
            listMenu.Items.Clear();
            foreach (var d in Docs)
            {
                var p = d;
                var mi = TabItem((d.Modified ? "• " : "") + d.Title.Replace("&", "&&"), delegate { Activate(p); });
                mi.Checked = d == docTabs.Active;
                listMenu.Items.Add(mi);
            }
            listMenu.Show(docTabs, docTabs.ListMenuLocation, ToolStripDropDownDirection.BelowLeft);
        }

        // I file aperti si riaprono alla prossima volta (i brani mai salvati no: alla chiusura si chiede di salvarli)
        void SaveSession()
        {
            var files = Docs.Where(d => d.FilePath != null).ToList();
            Settings.Set("session.files", string.Join("|", files.Select(d => d.FilePath)));
            Settings.Set("session.active", Math.Max(0, files.IndexOf(cur)));
        }

        void RestoreSession()
        {
            var files = Settings.Get("session.files", "").Split('|').Where(f => f.Length > 0 && File.Exists(f)).ToList();
            var opened = new List<TuneDoc>();
            foreach (var f in files)
            {
                OpenFile(f);
                if (cur.FilePath != null && !opened.Contains(cur)) opened.Add(cur);
            }
            int a = Settings.Get("session.active", 0);
            if (a >= 0 && a < opened.Count) Activate(opened[a]);
        }

        string SuggestedName(string ext)
        {
            string n = tune != null && tune.Title.Length > 0 ? tune.Title : "brano";
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n + ext;
        }

        bool Save(bool saveAs)
        {
            string file = path;
            if (file == null || saveAs)
                using (var d = new SaveFileDialog { Filter = L.T("Brani ABC", "ABC tunes") + " (*.abc)|*.abc", FileName = SuggestedName(".abc") })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return false;
                    file = d.FileName;
                }
            try
            {
                File.WriteAllText(file, editor.Text.Replace("\r\n", "\n"), new UTF8Encoding(false));
                path = file;
                savedText = editor.Text;
                Commit();
                UpdateTitle();
                return true;
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
        }

        void ExportMidi()
        {
            if (tune == null || tune.Elems.Count == 0) return;
            using (var d = new SaveFileDialog { Filter = "MIDI (*.mid)|*.mid", FileName = SuggestedName(".mid") })
            {
                if (path != null) d.InitialDirectory = Path.GetDirectoryName(path);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    MidiFile.Write(d.FileName, tune, timeline ?? Timeline.Build(tune));
                    sInfo.Text = L.F("Esportato: {0}", "Exported: {0}", Path.GetFileName(d.FileName));
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
        }

        // Spartito in PDF, MusicXML o PNG
        void ExportScore(string format)
        {
            if (tune == null || tune.Voices.Count == 0) return;
            string filter = format == "pdf" ? "PDF (*.pdf)|*.pdf" : format == "png" ? L.T("Immagine PNG", "PNG image") + " (*.png)|*.png" : "MusicXML (*.musicxml)|*.musicxml|" + L.T("MusicXML per programmi meno recenti", "MusicXML for older programs") + " (*.xml)|*.xml";
            string ext = format == "pdf" ? ".pdf" : format == "png" ? ".png" : ".musicxml";
            string file;
            using (var d = new SaveFileDialog { Filter = filter, FileName = SuggestedName(ext) })
            {
                if (path != null) d.InitialDirectory = Path.GetDirectoryName(path);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                file = d.FileName;
            }
            var t = tune;
            var tl = timeline ?? Timeline.Build(t);
            UseWaitCursor = true;
            sInfo.Text = L.T("Preparo lo spartito...", "Preparing the score...");
            Application.DoEvents();
            try
            {
                string done;
                if (format == "musicxml") { MusicXml.Write(file, t, tl); done = Path.GetFileName(file); }
                else if (format == "png")
                {
                    var files = new ScorePages(t).SavePng(file);
                    done = files.Count == 1 ? Path.GetFileName(files[0]) : L.F("{0} pagine ({1}...)", "{0} pages ({1}...)", files.Count, Path.GetFileName(files[0]));
                }
                else
                {
                    var pages = new ScorePages(t);
                    if (!pages.SavePdfVector(file)) pages.SavePdfRaster(file);
                    done = Path.GetFileName(file) + " · " + L.F("{0} pagine", "{0} pages", pages.Count);
                }
                sInfo.Text = L.F("Esportato: {0}", "Exported: {0}", done);
                if (format == "pdf") try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); } catch { }
            }
            catch (Exception ex) { sInfo.Text = ""; MessageBox.Show(this, ex.Message, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { UseWaitCursor = false; }
        }

        void PrintScore()
        {
            if (tune == null || tune.Voices.Count == 0) return;
            var doc = new ScorePages(tune).Document();
            using (var dlg = new PrintDialog { Document = doc, UseEXDialog = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { doc.Print(); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
        }

        void ExportWav() { ExportAudio(false); }
        void ExportMp3() { ExportAudio(true); }

        void ExportAudio(bool mp3)
        {
            if (tune == null || tune.Elems.Count == 0) return;
            string sf2 = Sound.ActiveSoundFont;
            if (sf2 == null)
            {
                if (Sound.Mode == Sound.GeneralUser) { EnsureSoundFont(mp3 ? (Action)ExportMp3 : ExportWav); return; }
                MessageBox.Show(this, L.T("Per esportare l'audio serve un SoundFont: scegli GeneralUser GS o un SoundFont personale nel menu ⋯ → Suono.",
                                          "Exporting audio needs a SoundFont: choose GeneralUser GS or your own SoundFont in the ⋯ → Sound menu."), "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string file;
            using (var d = new SaveFileDialog { Filter = mp3 ? L.T("Audio MP3", "MP3 audio") + " (*.mp3)|*.mp3" : L.T("Audio WAV", "WAV audio") + " (*.wav)|*.wav", FileName = SuggestedName(mp3 ? ".mp3" : ".wav") })
            {
                if (path != null) d.InitialDirectory = Path.GetDirectoryName(path);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                file = d.FileName;
            }
            var tl = timeline ?? Timeline.Build(tune);
            var sung = Canto.Plan(tl);
            SetTool(bExport, false);
            sInfo.Text = L.T("Creo il file audio...", "Rendering audio...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null;
                try
                {
                    Canto.Prepare(sung, tl.TotalMs);
                    var ev = Player.BuildEvents(tl.Without(sung.Where(s => s.L != null).SelectMany(s => s.Replaced)), 0).ToArray();
                    AudioEngine.RenderWav(file, sf2, ev, tl.TotalMs, p =>
                    {
                        try { BeginInvoke((Action)delegate { sInfo.Text = L.F("Creo il file audio... {0}%", "Rendering audio... {0}%", (int)(p * 100)); }); } catch { }
                    }, CancellationToken.None, sung);
                }
                catch (Exception ex) { err = ex.Message; }
                string noSing = sung.Select(s => s.Error).FirstOrDefault(x => x != null);
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        SetTool(bExport, true);
                        if (err != null) { sInfo.Text = ""; MessageBox.Show(this, err, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                        else sInfo.Text = L.F("Esportato: {0}", "Exported: {0}", Path.GetFileName(file)) + (noSing != null ? " - " + SingError(noSing) : "");
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        // ---------- suono ----------

        ToolStripMenuItem SoundMenu()
        {
            var m = new ToolStripMenuItem(L.T("Suono", "Sound"));
            string mode = Sound.Mode;
            var gm = new ToolStripMenuItem("GeneralUser GS" + (Sound.GmInstalled ? "" : L.T(" (da scaricare, 31 MB)", " (to download, 31 MB)")) + L.T(" - consigliato", " - recommended"))
            { Checked = mode == Sound.GeneralUser };
            gm.Click += delegate { SetSound(Sound.GeneralUser); if (!Sound.GmInstalled) EnsureSoundFont(null); };
            m.DropDownItems.Add(gm);
            var custom = new ToolStripMenuItem(L.T("SoundFont personale...", "Your own SoundFont...") + (Sound.CustomPath.Length > 0 ? "  (" + Path.GetFileName(Sound.CustomPath) + ")" : ""))
            { Checked = mode == Sound.Custom };
            custom.Click += delegate
            {
                using (var d = new OpenFileDialog { Filter = "SoundFont 2 (*.sf2)|*.sf2" })
                {
                    if (Sound.CustomPath.Length > 0) try { d.InitialDirectory = Path.GetDirectoryName(Sound.CustomPath); } catch { }
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string err;
                    UseWaitCursor = true;
                    var eng = AudioEngine.Get(d.FileName, out err);
                    UseWaitCursor = false;
                    if (eng == null) { MessageBox.Show(this, L.T("Impossibile usare questo SoundFont:", "Cannot use this SoundFont:") + "\n" + err, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                    Sound.CustomPath = d.FileName;
                    SetSound(Sound.Custom);
                }
            };
            m.DropDownItems.Add(custom);
            m.DropDownItems.Add(new ToolStripSeparator());
            var head = new ToolStripMenuItem(L.T("Uscita MIDI (sintetizzatore esterno o di Windows):", "MIDI output (external or Windows synth):")) { Enabled = false };
            m.DropDownItems.Add(head);
            string dev = Sound.MidiDeviceName;
            var def = new ToolStripMenuItem(L.T("Predefinita di Windows", "Windows default")) { Checked = mode == Sound.MidiDevice && dev.Length == 0 };
            def.Click += delegate { Sound.MidiDeviceName = ""; SetSound(Sound.MidiDevice); };
            m.DropDownItems.Add(def);
            foreach (var name in Winmm.OutputNames())
            {
                var n = name;
                var it = new ToolStripMenuItem(n) { Checked = mode == Sound.MidiDevice && dev == n };
                it.Click += delegate { Sound.MidiDeviceName = n; SetSound(Sound.MidiDevice); };
                m.DropDownItems.Add(it);
            }
            m.DropDownItems.Add(new ToolStripSeparator());
            var expr = new ToolStripMenuItem(L.T("Esecuzione espressiva (accenti, legato, pedale, stereo)", "Expressive playback (accents, legato, pedal, stereo)")) { Checked = Perform.Enabled };
            expr.Click += delegate
            {
                StopPlayback();
                Perform.Enabled = !Perform.Enabled;
                Settings.Save();
                sInfo.Text = Perform.Enabled ? L.T("Esecuzione espressiva attiva", "Expressive playback on") : L.T("Esecuzione letterale: note come scritte", "Literal playback: notes as written");
            };
            m.DropDownItems.Add(expr);
            var sing = new ToolStripMenuItem(L.T("Canta le parole (righe w:)", "Sing the words (w: lines)")) { Checked = Canto.Enabled, Enabled = mode != Sound.MidiDevice };
            sing.Click += delegate
            {
                StopPlayback();
                Canto.Enabled = !Canto.Enabled;
                Settings.Save();
                sInfo.Text = Canto.Enabled ? L.T("Le parole vengono cantate", "The words are sung") : L.T("Le parole non vengono cantate", "The words are not sung");
            };
            m.DropDownItems.Add(sing);
            var singer = new ToolStripMenuItem(L.T("Voce che canta", "Singing voice")) { Enabled = mode != Sound.MidiDevice };
            singer.DropDownItems.Add(new ToolStripMenuItem("..."));
            singer.DropDownOpening += delegate
            {
                // l'elenco delle voci di Windows si legge solo quando serve
                singer.DropDownItems.Clear();
                var all = Canto.Voices();
                string chosen = all.Any(v => v.Name == Canto.VoiceSetting) ? Canto.VoiceSetting : "";
                Action<string, string> add = (label, id) =>
                {
                    var it = new ToolStripMenuItem(label) { Checked = chosen == id };
                    it.Click += delegate { StopPlayback(); Canto.VoiceSetting = id; Settings.Save(); };
                    singer.DropDownItems.Add(it);
                };
                add(L.T("Automatica (lingua dell'app)", "Automatic (app language)"), "");
                foreach (var v in all) add(v.Name + "  (" + v.Culture.TwoLetterISOLanguageName + ")", v.Name);
            };
            m.DropDownItems.Add(singer);
            return m;
        }

        void SetSound(string mode)
        {
            StopPlayback();
            Sound.Mode = mode;
            Settings.Save();
            if (mode == Sound.MidiDevice) AudioEngine.Shutdown();
            ShowSound();
        }

        void ShowSound() { sSound.Text = "♪ " + Sound.Describe(); }

        bool downloading, declinedDownload;

        // GeneralUser GS non è ancora sul PC: chiede il permesso e lo scarica; "then" riparte a download finito.
        // Se l'utente rifiuta, per questa sessione si suona con il MIDI di Windows.
        void EnsureSoundFont(Action then)
        {
            if (downloading) return;
            var r = MessageBox.Show(this,
                L.T("Per suonare con strumenti veri (campionati) CorbolMusic usa GeneralUser GS, un SoundFont gratuito di S. Christian Collins.\n\nVa scaricato una sola volta da GitHub (31 MB) e viene controllato con SHA-256. Scaricarlo ora?\n\nSe scegli No, per ora si sente il sintetizzatore MIDI di Windows.",
                    "To play with real (sampled) instruments CorbolMusic uses GeneralUser GS, a free SoundFont by S. Christian Collins.\n\nIt is downloaded once from GitHub (31 MB) and checked with SHA-256. Download it now?\n\nIf you choose No, the Windows MIDI synth is used for now."),
                "CorbolMusic", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) { declinedDownload = true; if (then != null && then != (Action)ExportWav && then != (Action)ExportMp3) then(); return; }
            downloading = true;
            var cts = new CancellationTokenSource();
            FormClosed += delegate { cts.Cancel(); };
            sSound.Text = L.T("♪ Scarico GeneralUser GS...", "♪ Downloading GeneralUser GS...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                int lastPct = -1;
                string err = Sound.DownloadGm((got, total) =>
                {
                    int pct = (int)(got * 100 / Math.Max(1, total));
                    if (pct == lastPct) return;
                    lastPct = pct;
                    try { BeginInvoke((Action)delegate { sSound.Text = L.F("♪ Scarico GeneralUser GS... {0}%", "♪ Downloading GeneralUser GS... {0}%", pct); }); } catch { }
                }, cts.Token);
                // prepara subito il motore audio, così il primo "Suona" non aspetta
                if (err == null) { string e2; AudioEngine.Get(Sound.GmPath, out e2); }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        downloading = false;
                        ShowSound();
                        if (err == null) { if (then != null) then(); }
                        else if (err.Length > 0)
                            MessageBox.Show(this, L.T("Download non riuscito:", "Download failed:") + " " + err + "\n\n" + L.T("Intanto si usa il MIDI di Windows. Puoi riprovare dal menu ⋯ → Suono.", "The Windows MIDI synth is used for now. You can retry from the ⋯ → Sound menu."),
                                "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        // ---------- riproduzione ----------

        // Da un punto qualsiasi (battuta e tick); con region, solo quelle battute e quelle voci
        void Play(int fromMeasure, int fromTick = 0, ScoreRegion region = null)
        {
            if (lessonRunning) LessonStopRun();
            if (parseTimer.Enabled) Reparse();
            if (tune == null || tune.Elems.Count == 0) return;
            if (Sound.Mode == Sound.GeneralUser && !Sound.GmInstalled && !declinedDownload)
            {
                EnsureSoundFont(() => Play(fromMeasure, fromTick, region));
                return;
            }
            if (timeline == null) timeline = Timeline.Build(tune);
            double to = double.MaxValue;
            HashSet<Voice> only = null;
            if (region != null)
            {
                to = timeline.EndMsOf(region.M0, region.M1);
                if (region.V0 > 0 || region.V1 < tune.Voices.Count - 1) only = new HashSet<Voice>(tune.Voices.Skip(region.V0).Take(region.V1 - region.V0 + 1));
            }
            int job = ++singJob;
            singWait = false;
            var sung = Sound.ActiveSoundFont != null ? Canto.Plan(timeline).Where(s => only == null || only.Contains(s.Voice)).ToList() : new List<Sung>();
            if (sung.Any(s => !s.Ready))
            {
                // le voci si preparano in qualche secondo, poi si parte (se intanto non si è fermato o cambiato niente)
                if (player.Playing) { StopPlayback(); job = ++singJob; }
                var tl = timeline;
                singWait = true;
                sInfo.Text = L.T("Preparo le voci che cantano...", "Preparing the singing voices...");
                UpdatePlayButton();
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Canto.Prepare(sung, tl.TotalMs);
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            if (job != singJob) return;
                            singWait = false;
                            sInfo.Text = "";
                            UpdatePlayButton();
                            if (timeline == tl && !recording && !lessonRunning) Play(fromMeasure, fromTick, region);
                        });
                    }
                    catch (InvalidOperationException) { }
                });
                return;
            }
            UseWaitCursor = true;   // il primo avvio carica il SoundFont
            player.Play(timeline, timeline.MsOf(fromMeasure, fromTick), Sound.ActiveSoundFont, Sound.MidiDeviceName, to, only, sung);
            UseWaitCursor = false;
            string noSing = sung.Select(s => s.Error).FirstOrDefault(x => x != null);
            if (noSing != null) sInfo.Text = SingError(noSing);
            TrackFollow(timeline.MsOf(fromMeasure, fromTick), 1.0);
            if (player.Error != null) { sInfo.Text = player.Error; player.Error = null; }
            playTimer.Start();
            UpdatePlayButton();
        }

        int singJob;       // cambia a ogni avvio o stop: una preparazione vecchia non fa partire niente
        bool singWait;     // si stanno preparando le voci che cantano

        static string SingError(string e) { return L.F("Le parole non si possono cantare: {0}", "The words cannot be sung: {0}", e); }

        void StopPlayback()
        {
            singJob++;
            if (singWait) { singWait = false; sInfo.Text = ""; }
            if (player.Playing) lastPos = player.PositionMs;
            player.Stop();
            StopUi();
        }

        void StopUi()
        {
            playTimer.Stop();
            TrackFollowStop();
            keys.SetSong(new HashSet<int>());
            if (recording) FinishRecording();
            if (lessonRunning) LessonStopRun();
            if (player.Error != null) { sInfo.Text = player.Error; player.Error = null; }
            score.Active.Clear();
            score.Invalidate();
            lTime.Text = "";
            UpdatePlayButton();
        }

        void UpdatePlayButton()
        {
            bool p = player.Playing || singWait;
            bPlay.Text = p ? L.T("Ferma", "Stop") : L.T("Suona", "Play");
            bPlay.Image = Glyphs.Make(p ? Glyphs.Stop : Glyphs.Play, S(20), p ? Color.Firebrick : Color.FromArgb(124, 58, 237));
            bPlay.ToolTipText = L.T("Suona o ferma (Spazio). Parte dal cursore: clic in un punto qualsiasi dello spartito per metterlo, doppio clic per suonare subito da lì. F5: dall'inizio. Ctrl+Spazio: solo la selezione.",
                                    "Play or stop (Space). Starts at the cursor: click anywhere on the score to place it, double-click to play from there. F5: from the start. Ctrl+Space: only the selection.");
        }

        void UpdatePlayback()
        {
            var tl = player.Timeline;
            if (tl == null || !player.Playing) return;
            double pos = player.PositionMs;
            lastPos = pos;
            if (recording) { UpdateRecording(pos); return; }
            if (lessonRunning) { LessonTick(pos); return; }
            var act = new HashSet<Elem>();
            Elem lead = null;
            for (int i = 0; i < tl.Spans.Count && pos < player.EndMs; i++)
                if (tl.SpanStart[i] <= pos && pos < tl.SpanEnd[i] && (player.Only == null || player.Only.Contains(tl.Spans[i].Voice)))
                {
                    act.Add(tl.Spans[i]);
                    if (lead == null) lead = tl.Spans[i];
                }
            if (!act.SetEquals(score.Active))
            {
                score.Active = act;
                score.Invalidate();
                if (lead != null) score.EnsureVisible(lead);
            }
            lTime.Text = Clock(pos) + " / " + Clock(tl.TotalMs);
            keys.SetSong(new HashSet<int>(act.Where(e => !e.IsRest && !e.Voice.Drums).SelectMany(e => e.Notes.Select(h => h.Midi))));
        }

        // Il parser lavora con "\n", la casella di testo con "\r\n"
        int CrlfPos(int pos)
        {
            string s = editor.Text;
            int lf = 0, i = 0, n = 0;
            while (i < s.Length && n < pos)
            {
                if (s[i] == '\r') { i++; lf++; continue; }
                i++; n++;
            }
            return pos + lf;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool inText = ActiveControl == editor || ActiveControl == input || (ActiveControl is SplitContainer && (editor.Focused || input.Focused));
            if (editor.Focused || input.Focused) inText = true;
            switch (keyData)
            {
                case Keys.Control | Keys.N: NewTune(); return true;
                case Keys.Control | Keys.W: case Keys.Control | Keys.F4: CloseTab(docTabs.Active); return true;
                case Keys.Control | Keys.Tab: case Keys.Control | Keys.PageDown: NextTab(1); return true;
                case Keys.Control | Keys.Shift | Keys.Tab: case Keys.Control | Keys.PageUp: NextTab(-1); return true;
            }
            // scrivendo all'assistente i tasti sono della casella, tranne aprire e salvare
            if (audioTab != null && (input.Focused || log.Focused) && keyData != (Keys.Control | Keys.S) && keyData != (Keys.Control | Keys.Shift | Keys.S) && keyData != (Keys.Control | Keys.O))
                return base.ProcessCmdKey(ref msg, keyData);
            if (audioTab != null) return audioTab.Audio.Command(keyData) || base.ProcessCmdKey(ref msg, keyData);
            switch (keyData)
            {
                case Keys.Control | Keys.O: OpenDialog(); return true;
                case Keys.Control | Keys.S: Save(false); return true;
                case Keys.Control | Keys.Shift | Keys.S: Save(true); return true;
                case Keys.Control | Keys.E: ExportMidi(); return true;
                case Keys.Control | Keys.P: PrintScore(); return true;
                case Keys.F5: if (player.Playing || singWait) StopPlayback(); else Play(0); return true;
                case Keys.Control | Keys.Space: PlaySelection(); return true;
                case Keys.Escape:
                    if (lessonRunning) { LessonStopRun(); return true; }
                    if (player.Playing || singWait || recording) { StopPlayback(); return true; }
                    if (!inText && score.Picked != null) { score.ClearSelection(); return true; }
                    break;
                case Keys.R: if (!inText) { ToggleRecording(); return true; } break;
                case Keys.Space: if (!inText) { TogglePlay(); return true; } break;
                case Keys.Control | Keys.Z: if (!inText) { Undo(); return true; } break;
                case Keys.Control | Keys.Y: if (!inText) { Redo(); return true; } break;
            }
            if (score.Focused && ScoreKey(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------- assistente ----------

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);

        // Dettatura: cursore in fondo alla richiesta e dettatura vocale di Windows (Win+H), che scrive nella
        // casella che ha il fuoco. Riconoscimento di Windows: CorbolMusic non tocca il microfono.
        void Dictate()
        {
            input.Focus();
            input.SelectionStart = input.TextLength;
            if (input.TextLength > 0 && !char.IsWhiteSpace(input.Text[input.TextLength - 1])) input.AppendText(" ");
            BeginInvoke((Action)delegate
            {
                const byte LWin = 0x5B, H = 0x48;
                const int KeyUp = 2;
                keybd_event(LWin, 0, 0, IntPtr.Zero);
                keybd_event(H, 0, 0, IntPtr.Zero);
                keybd_event(H, 0, KeyUp, IntPtr.Zero);
                keybd_event(LWin, 0, KeyUp, IntPtr.Zero);
            });
        }

        void ShowAiSettings()
        {
            AiSettingsForm.ShowFor(this);
            ShowProvider();
        }

        // Servizio e account; con l'assistente al lavoro per la scheda attiva, anche cosa sta facendo
        void ShowProvider()
        {
            lProvider.Text = AiSettings.Describe() + (shown.AiStatus != null ? " · " + shown.AiStatus : "");
            bool web = AiSettings.WebActive;
            if (web && webDot.Image == null) webDot.Image = AiWeb.Dot(S(10));
            webDot.Visible = web;
            webDot.Left = lAi.Left + TextRenderer.MeasureText(lAi.Text, lAi.Font).Width;
            tips.SetToolTip(webDot, web ? AiWeb.Tip : "");
        }

        void UpdateSendButton()
        {
            btSend.Text = Busy ? L.T("Ferma", "Stop") : L.T("Invia", "Send");
        }

        void Log(string who, string text, Color color) { Log(cur, who, text, color); }

        void Log(TuneDoc p, string who, string text, Color color)
        {
            var log = p.Log;
            log.SelectionStart = log.TextLength;
            log.SelectionLength = 0;
            if (log.TextLength > 0) log.AppendText("\n");
            log.SelectionFont = new Font(log.Font, FontStyle.Bold);
            log.SelectionColor = color;
            log.AppendText(who + "\n");
            log.SelectionFont = log.Font;
            log.SelectionColor = Color.FromArgb(30, 30, 30);
            log.AppendText(text.Trim() + "\n");
            log.SelectionStart = log.TextLength;
            log.ScrollToCaret();
        }

        // Le altre schede aperte: sempre i nomi; il brano di quelle nominate nella richiesta (o di tutte se si parla
        // delle "schede" in generale), finché ci sta. Così l'assistente può riprendere temi o voci da altri brani.
        string OtherTabs(TuneDoc p, string request)
        {
            var others = Docs.Where(o => o != p && o.Audio == null).ToList();
            if (others.Count == 0) return "";
            var sb = new StringBuilder("\n\nOther open tabs: ");
            sb.Append(string.Join(", ", others.Select(o => "\"" + o.Title + "\"" + (o.Text.Trim().Length == 0 ? " (empty)" : "")))).Append('.');
            bool all = TabWords.IsMatch(request);
            int room = 40000;
            foreach (var o in others)
            {
                string abc = o.Text.Replace("\r\n", "\n").Trim();
                if (abc.Length == 0 || !(all || Mentions(request, o.Title))) continue;
                if (abc.Length > room) { sb.Append("\n(Tune of tab \"").Append(o.Title).Append("\" not included: too long.)"); continue; }
                sb.Append("\nTune of tab \"").Append(o.Title).Append("\" (read only):\n```abc\n").Append(abc).Append("\n```");
                room -= abc.Length;
            }
            return sb.ToString();
        }

        static readonly System.Text.RegularExpressions.Regex TabWords = new System.Text.RegularExpressions.Regex(
            @"\b(schede|tabs|altra scheda|other tab)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // La richiesta nomina la scheda? (parola intera, senza badare a maiuscole)
        static bool Mentions(string text, string title)
        {
            if (string.IsNullOrEmpty(title) || title.Length < 2) return false;
            int i = text.IndexOf(title, StringComparison.OrdinalIgnoreCase);
            while (i >= 0)
            {
                bool before = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
                int e = i + title.Length;
                bool after = e >= text.Length || !char.IsLetterOrDigit(text[e]);
                if (before && after) return true;
                i = text.IndexOf(title, i + 1, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        void SendOrStop()
        {
            if (Busy) { shown.AiCancel.Cancel(); return; }
            string text = input.Text.Trim();
            if (text.Length == 0) return;
            if (audioTab != null) { SendAudio(text); return; }   // AudioAi.cs
            string missing;
            var provider = AiSettings.Create(out missing);
            if (provider == null)
            {
                Log(L.T("Assistente", "Assistant"), missing + " " + L.T("Apri le impostazioni dell'assistente.", "Open the assistant settings."), Color.Firebrick);
                ShowAiSettings();
                return;
            }
            input.Clear();
            var p = cur;   // la risposta va in questa scheda, anche se nel frattempo se ne apre un'altra
            Log(L.T("Tu", "You"), text, Color.FromArgb(37, 99, 235));
            Commit();
            if (parseTimer.Enabled) Reparse();
            string current = editor.Text.Replace("\r\n", "\n");
            // con una sezione selezionata l'assistente cambia solo quella
            var section = score.Picked == null ? null : Section.Create(tune, current, score.Picked, score.Selected, score.SelectedHead);
            string selInfo = section != null ? section.Prompt
                : score.Picked != null ? "\n(The user has selected on the score: bars " + (score.Picked.M0 + 1) + "-" + (score.Picked.M1 + 1) + " of " + string.Join(", ", tune.Voices.Skip(score.Picked.V0).Take(score.Picked.V1 - score.Picked.V0 + 1).Select(v => "\"" + AbcParser.VoiceLabel(v) + "\"")) + ". Change only that part, unless the request is about the whole tune. Send the complete tune.)" : "";
            string userMsg = "Current tune:\n```abc\n" + current.Trim() + "\n```" + selInfo + OtherTabs(p, text) + "\n\nRequest: " + text;
            var req = new AiRequest { System = Composer.System + (section != null ? Section.Rules : "") + Corbol.Link.AiPrompt() };
            foreach (var m in convo.Skip(Math.Max(0, convo.Count - 12))) req.Messages.Add(m);
            req.Messages.Add(new AiMessage("user", userMsg));
            convo.Add(new AiMessage("user", text + (section != null ? "\n[about the selected section: " + section.Label + "]" : "")));
            p.AiCancel = new CancellationTokenSource();
            var token = p.AiCancel.Token;
            p.AiStatus = L.T("sto componendo...", "composing...");
            var cc = AiCore.Unwrap(provider) as ClaudeCodeEngine;   // il motore vero, dentro l'anonimizzazione
            if (cc != null && cc.Web)   // ricerche su internet: si vedono accanto al servizio, finché l'assistente lavora
                cc.ToolUse = use =>
                {
                    string note = AiWeb.Note(use).Trim('(', ')');
                    try { BeginInvoke((Action)(() => { if (p.AiCancel != null) { p.AiStatus = note; if (p == cur) ShowProvider(); } })); } catch { }
                };
            UpdateSendButton();
            ShowProvider();
            docTabs.Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                var res = provider.Run(req, null, token);
                string message = null, abc = null;
                Tune parsed = null;
                List<Section.Line> lines = null;
                string sectionText = null;
                var problems2 = new List<string>();
                if (res.Ok && section != null) lines = Section.Extract(res.Text, out message);
                if (lines != null)
                {
                    sectionText = section.Apply(current, lines, problems2);
                    // Un tentativo automatico di correzione, come per il brano intero
                    if (problems2.Count > 0 && !token.IsCancellationRequested)
                    {
                        try { BeginInvoke((Action)delegate { p.AiStatus = L.T("correggo le battute...", "fixing bars..."); if (p == cur) ShowProvider(); }); } catch { }
                        var fix = new AiRequest { System = req.System };
                        fix.Messages.AddRange(req.Messages);
                        fix.Messages.Add(new AiMessage("assistant", res.Text));
                        fix.Messages.Add(new AiMessage("user", "The app found these problems in your section:\n" + string.Join("\n", problems2.Take(20)) +
                            "\nFix them (count every bar again) and send the changed bars again in one ```section block, with a one-sentence message."));
                        var res2 = provider.Run(fix, null, token);
                        string m2;
                        var lines2 = res2.Ok ? Section.Extract(res2.Text, out m2) : null;
                        if (lines2 != null)
                        {
                            var pr2 = new List<string>();
                            string t2 = section.Apply(current, lines2, pr2);
                            if (t2 != null && (sectionText == null || pr2.Count <= problems2.Count)) { sectionText = t2; lines = lines2; problems2 = pr2; }
                        }
                    }
                }
                else if (res.Ok)
                {
                    abc = Composer.ExtractAbc(res.Text, out message);
                    if (abc != null)
                    {
                        parsed = AbcParser.Parse(abc);
                        // Un tentativo automatico di correzione se le battute non tornano
                        if ((parsed.Errors.Count > 0 || parsed.Warnings.Count > 0) && !token.IsCancellationRequested)
                        {
                            string problems = string.Join("\n", parsed.Errors.Concat(parsed.Warnings).Take(20));
                            try { BeginInvoke((Action)delegate { p.AiStatus = L.T("correggo le battute...", "fixing bars..."); if (p == cur) ShowProvider(); }); } catch { }
                            var fix = new AiRequest { System = Composer.System };
                            fix.Messages.AddRange(req.Messages);
                            fix.Messages.Add(new AiMessage("assistant", res.Text));
                            fix.Messages.Add(new AiMessage("user", "The app found these problems in your ABC:\n" + problems +
                                "\nFix them (count every bar again) and send the complete corrected tune in one ```abc block, with a one-sentence message."));
                            var res2 = provider.Run(fix, null, token);
                            if (res2.Ok)
                            {
                                string m2;
                                string abc2 = Composer.ExtractAbc(res2.Text, out m2);
                                if (abc2 != null)
                                {
                                    var p2 = AbcParser.Parse(abc2);
                                    if (p2.Errors.Count + p2.Warnings.Count <= parsed.Errors.Count + parsed.Warnings.Count) { abc = abc2; parsed = p2; }
                                }
                            }
                        }
                    }
                }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        p.AiCancel = null;
                        p.AiStatus = null;
                        docTabs.Invalidate();
                        if (p == cur) { UpdateSendButton(); ShowProvider(); }
                        if (!Docs.Contains(p)) { p.Log.Dispose(); return; }   // scheda chiusa nel frattempo
                        if (res.Cancelled) { Log(p, L.T("Assistente", "Assistant"), L.T("Richiesta annullata.", "Request cancelled."), Color.DimGray); return; }
                        if (!res.Ok) { Log(p, L.T("Assistente", "Assistant"), res.Error, Color.Firebrick); return; }
                        if (token.IsCancellationRequested) { Log(p, L.T("Assistente", "Assistant"), L.T("Richiesta annullata.", "Request cancelled."), Color.DimGray); return; }
                        if (string.IsNullOrEmpty(message)) message = abc != null || lines != null ? L.T("Fatto.", "Done.") : res.Text;
                        var links = Corbol.Link.TakeActions(message, out message);
                        if (message.Length == 0) message = L.T("Fatto.", "Done.");
                        Log(p, L.T("Assistente", "Assistant"), message, Color.FromArgb(124, 58, 237));
                        Corbol.Link.RunActions(this, links, (x, txt, ok) => { if (Docs.Contains(p)) Log(p, "CorbolMusic", Corbol.Link.Note(x, txt, ok), ok ? Color.DimGray : Color.DarkOrange); });
                        if (lines != null)
                        {
                            // se nel frattempo il testo è cambiato altrove, si sostituisce la sezione nel testo di adesso
                            string now = (p == cur ? editor.Text : p.Text).Replace("\r\n", "\n");
                            if (sectionText != null && now != current) { problems2.Clear(); sectionText = section.Apply(now, lines, problems2); }
                            p.Convo.Add(new AiMessage("assistant", message + (sectionText != null ? "\n[section updated]" : "\n[section not applied]")));
                            if (sectionText == null)
                            {
                                Log(p, "CorbolMusic", L.T("Non ho potuto applicare la modifica alla sezione, il brano è rimasto com'era: ", "The change could not be applied to the section, the tune is unchanged: ") + string.Join("; ", problems2.Take(5)), Color.Firebrick);
                                return;
                            }
                            SetDocText(p, sectionText);
                            Log(p, "CorbolMusic", "✓ " + L.F("Cambiata solo la sezione: {0}. Per tornare indietro: ↶ nella barra in alto.", "Only this section was changed: {0}. To undo: ↶ in the toolbar.", section.Label), Color.SeaGreen);
                            if (problems2.Count > 0)
                                Log(p, "CorbolMusic", L.T("Da controllare: ", "To check: ") + string.Join("; ", problems2.Take(5)), Color.DarkOrange);
                            return;
                        }
                        p.Convo.Add(new AiMessage("assistant", message + (abc != null ? "\n[tune updated]" : "")));
                        if (abc != null && parsed != null && parsed.Elems.Count > 0)
                        {
                            SetDocText(p, abc);
                            if (section != null)
                                Log(p, "CorbolMusic", L.T("Questa volta l'assistente ha riscritto tutto il brano, non solo la sezione selezionata. Per tornare indietro: ↶ nella barra in alto.",
                                                       "This time the assistant rewrote the whole tune, not just the selected section. To undo: ↶ in the toolbar."), Color.DarkOrange);
                            if (parsed.Warnings.Count + parsed.Errors.Count > 0)
                                Log(p, "CorbolMusic", L.T("Nel brano restano alcuni problemi (vedi la barra in basso). Puoi chiedere all'assistente di correggerli.",
                                                       "Some problems remain in the tune (see the bar at the bottom). You can ask the assistant to fix them."), Color.DarkOrange);
                        }
                    });
                }
                catch (InvalidOperationException) { }
            });
        }
    }

    // Finestra "Informazioni", come quella di CorbolPrompt e CorbolPad
    class AboutForm : Form
    {
        public static void ShowFor(IWin32Window owner, Icon icon)
        {
            using (var f = new AboutForm(icon)) f.ShowDialog(owner);
        }

        // Le immagini in corbolmusic.ico sono PNG: si legge direttamente quella della misura voluta
        static Image IconImage(int px)
        {
            try
            {
                using (var st = typeof(AboutForm).Assembly.GetManifestResourceStream("CorbolMusic.corbolmusic.ico"))
                using (var ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    byte[] d = ms.ToArray();
                    int n = BitConverter.ToUInt16(d, 4);
                    for (int i = 0; i < n; i++)
                    {
                        int e = 6 + 16 * i;
                        if (d[e] != px) continue;
                        int size = BitConverter.ToInt32(d, e + 8), off = BitConverter.ToInt32(d, e + 12);
                        using (var img = Image.FromStream(new MemoryStream(d, off, size))) return new Bitmap(img);
                    }
                }
            }
            catch { }
            return null;
        }

        static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        AboutForm(Icon icon)
        {
            Text = L.T("Informazioni su CorbolMusic", "About CorbolMusic");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleDimensions = new SizeF(96f, 96f); AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.White;
            ClientSize = new Size(400, 220);
            if (icon != null) Icon = icon;

            var accent = Color.FromArgb(124, 58, 237);
            var pic = new PictureBox { Location = new Point(20, 20), Size = new Size(48, 48), SizeMode = PictureBoxSizeMode.Zoom };
            pic.Image = IconImage(64) ?? (icon != null ? icon.ToBitmap() : null);
            var title = new Label { Text = "CorbolMusic " + AppVersion.Text, AutoSize = true, Location = new Point(82, 18), Font = new Font("Segoe UI Semibold", 14f) };
            var desc = new Label
            {
                Text = L.T("Comporre musica con l'IA, vedere lo spartito, ascoltarlo e imparare a suonarlo",
                           "Compose music with AI, see the score, listen to it and learn to play it"),
                AutoSize = true, MaximumSize = new Size(300, 0), Location = new Point(84, 50), ForeColor = Color.DimGray
            };
            var author = new Label { Text = "© 2026 " + AppVersion.Author, AutoSize = true, Location = new Point(84, 90) };
            string lic = L.T("Licenza MIT", "MIT License");
            var repo = new LinkLabel
            {
                Text = lic + "  ·  GitHub", AutoSize = true, Location = new Point(84, 112),
                LinkColor = accent, ActiveLinkColor = accent, LinkBehavior = LinkBehavior.HoverUnderline
            };
            repo.Links.Clear();
            repo.Links.Add(0, lic.Length, AppVersion.RepoUrl + "/blob/main/LICENSE");
            repo.Links.Add(lic.Length + 5, 6, AppVersion.RepoUrl);
            repo.LinkClicked += (s, e) => Open((string)e.Link.LinkData);
            string folder = L.T("Cartella delle impostazioni", "Settings folder");
            var links = new LinkLabel
            {
                Text = folder, AutoSize = true, Location = new Point(84, 112),
                LinkColor = accent, ActiveLinkColor = accent, LinkBehavior = LinkBehavior.HoverUnderline
            };
            links.LinkClicked += delegate { try { Directory.CreateDirectory(Settings.Dir); } catch { } Open(Settings.Dir); };

            var ok = new Button { Text = "OK", Size = new Size(90, 30), DialogResult = DialogResult.OK };
            AcceptButton = CancelButton = ok;
            Controls.AddRange(new Control[] { pic, title, desc, author, repo, links, ok });

            Load += delegate
            {
                author.Top = desc.Bottom + 14;
                repo.Top = author.Bottom + 4;
                links.Top = repo.Bottom + 4;
                ok.Location = new Point(ClientSize.Width - 16 - ok.Width, links.Bottom + 16);
                ClientSize = new Size(ClientSize.Width, ok.Bottom + 14);
            };
        }
    }
}
