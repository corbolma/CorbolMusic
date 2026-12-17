// Parte "dal vivo" della finestra: tastiera MIDI, tastiera sullo schermo e del PC, registrazione con metronomo,
// conteggio iniziale, anteprima dello spartito mentre si suona e inserimento della registrazione come nuova voce.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CorbolMusic
{
    partial class MainForm
    {
        readonly Panel livePanel = new Panel();
        readonly ToolStrip liveStrip = new ToolStrip();
        readonly PianoKeys keys = new PianoKeys();
        readonly ToolStripLabel lInstr = new ToolStripLabel(), lGrid = new ToolStripLabel(), lTempo = new ToolStripLabel(), lMidiIn = new ToolStripLabel(), lPcKeys = new ToolStripLabel();
        readonly ToolStripComboBox cInstr = new ToolStripComboBox(), cGrid = new ToolStripComboBox();
        readonly CheckBox chMetro = new CheckBox(), chCount = new CheckBox();
        readonly NumericUpDown nTempo = new NumericUpDown { Minimum = 20, Maximum = 300, Value = 100 };
        readonly System.Windows.Forms.Timer recTimer = new System.Windows.Forms.Timer { Interval = 350 };
        static readonly int[] Grids = { 480, 240, 120 };

        MidiIn midiIn;
        MidiOut liveOut;
        readonly object liveLock = new object();
        readonly Dictionary<Keys, int> pcDown = new Dictionary<Keys, int>();   // tasto del PC -> nota che sta suonando
        int pcBase = 60;
        bool pedal;
        readonly HashSet<int> pedalHeld = new HashSet<int>();

        Recorder recorder;            // registrazione dalla tastiera
        MicRecorder mic;              // registrazione dal microfono
        INoteSource recSource;        // quella in corso
        readonly ToolStripSplitButton bRec = new ToolStripSplitButton();
        readonly ToolStripMenuItem miRecKeys = new ToolStripMenuItem(), miRecMic = new ToolStripMenuItem();
        static bool RecFromMic { get { return Settings.Get("rec.source", "keys") == "mic"; } }
        bool recording;
        string recBase;
        Tune recTune;
        Timeline recTl;
        int recStart;
        bool recEmpty;
        double lastPos;
        bool tempoLoading;

        void BuildLive()
        {
            livePanel.Dock = DockStyle.Bottom;
            livePanel.Height = S(122);
            liveStrip.Dock = DockStyle.Top;
            liveStrip.GripStyle = ToolStripGripStyle.Hidden;
            liveStrip.RenderMode = ToolStripRenderMode.System;
            liveStrip.BackColor = Color.FromArgb(246, 246, 246);
            liveStrip.Padding = new Padding(S(6), S(2), S(6), S(2));
            keys.Dock = DockStyle.Fill;
            keys.KeyDown_ += k => LiveNote(k, 96, true);
            keys.KeyUp_ += k => LiveNote(k, 0, false);
            keys.MouseDown += delegate { keys.Focus(); };

            cInstr.DropDownStyle = ComboBoxStyle.DropDownList;
            cInstr.AutoSize = false;
            cInstr.Width = S(140);
            cInstr.SelectedIndexChanged += delegate
            {
                // lo strumento vale subito per le note suonate dal vivo, non solo quando si registra
                liveProgram = LiveProgram;
                Settings.Set("live.program", liveProgram);
                if (cInstr.Focused) LiveSend(0xBF, 123, 0);   // scelta dell'utente: spegne le note rimaste accese con lo strumento precedente
            };
            cInstr.DropDownClosed += delegate { BeginInvoke((Action)delegate { if (livePanel.Visible) keys.Focus(); }); };
            cGrid.DropDownStyle = ComboBoxStyle.DropDownList;
            cGrid.AutoSize = false;
            cGrid.Width = S(110);
            cGrid.SelectedIndexChanged += delegate { Settings.Set("rec.grid", cGrid.SelectedIndex); };
            chMetro.Checked = Settings.Get("rec.metronome", true);
            chMetro.CheckedChanged += delegate { Settings.Set("rec.metronome", chMetro.Checked); };
            chCount.Checked = Settings.Get("rec.countin", true);
            chCount.CheckedChanged += delegate { Settings.Set("rec.countin", chCount.Checked); };
            chMetro.BackColor = chCount.BackColor = Color.Transparent;
            nTempo.Width = S(56);
            nTempo.ValueChanged += delegate { if (!tempoLoading) SetTempo((int)nTempo.Value); };
            lMidiIn.Alignment = ToolStripItemAlignment.Right;
            lMidiIn.ForeColor = Color.DimGray;
            lPcKeys.Alignment = ToolStripItemAlignment.Right;
            lPcKeys.ForeColor = Color.Gray;

            liveStrip.Items.AddRange(new ToolStripItem[]
            {
                lInstr, cInstr, new ToolStripSeparator(), lGrid, cGrid, new ToolStripSeparator(),
                new ToolStripControlHost(chMetro), new ToolStripControlHost(chCount), new ToolStripSeparator(),
                lTempo, new ToolStripControlHost(nTempo), lMidiIn, lPcKeys
            });
            livePanel.Controls.Add(keys);
            livePanel.Controls.Add(liveStrip);
            leftSplit.Panel1.Controls.Add(livePanel);
            recTimer.Tick += delegate { RecordingPreview(); };
            BuildLesson();
        }

        void ApplyLiveTexts()
        {
            int prog = Settings.Get("live.program", 0);
            cInstr.Items.Clear();
            foreach (var p in Instruments.Programs) cInstr.Items.Add(Instruments.Name(p));
            cInstr.SelectedIndex = Math.Max(0, Array.IndexOf(Instruments.Programs, prog));
            cGrid.Items.Clear();
            cGrid.Items.AddRange(new object[] { L.T("1/4 semiminime", "1/4 quarters"), L.T("1/8 crome", "1/8 eighths"), L.T("1/16 semicrome", "1/16 sixteenths") });
            cGrid.SelectedIndex = Math.Max(0, Math.Min(2, Settings.Get("rec.grid", 1)));
            lInstr.Text = L.T("Strumento:", "Instrument:");
            lGrid.Text = L.T("Griglia:", "Grid:");
            lTempo.Text = "♩ =";
            chMetro.Text = L.T("Metronomo", "Metronome");
            chCount.Text = L.T("Conteggio", "Count-in");
            cGrid.ToolTipText = L.T("Le note registrate vengono allineate a questa griglia", "Recorded notes are aligned to this grid");
            lPcKeys.Text = L.F("Tasti PC: A…K, Z/X ottava (C{0})", "PC keys: A…K, Z/X octave (C{0})", pcBase / 12 - 1);
            miRecKeys.Text = L.T("Registra dalla tastiera (MIDI, mouse o tasti del PC)", "Record from the keyboard (MIDI, mouse or PC keys)");
            miRecMic.Text = L.T("Registra dal microfono: canta, canticchia o fischia", "Record from the microphone: sing, hum or whistle");
            bKeys.Text = L.T("Tastiera", "Keyboard");
            bKeys.ToolTipText = L.T("Mostra o nascondi la tastiera e la barra di registrazione", "Show or hide the keyboard and the recording bar");
            UpdateRecButton();
            UpdateMidiInLabel();
            ApplyLessonTexts();
        }

        int LiveProgram { get { int i = cInstr.SelectedIndex; return i >= 0 && i < Instruments.Programs.Length ? Instruments.Programs[i] : 0; } }

        void ShowKeys(bool show)
        {
            if (!show && lessonOn) ShowLesson(false);
            livePanel.Visible = show;
            bKeys.Checked = show;
            Settings.Set("showKeys", show);
        }

        void SetupRecButton()
        {
            bRec.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            bRec.ButtonClick += delegate { ToggleRecording(); };
            miRecKeys.Click += delegate { SetRecSource(false); };
            miRecMic.Click += delegate { SetRecSource(true); };
            bRec.DropDownItems.AddRange(new ToolStripItem[] { miRecKeys, miRecMic });
            bRec.DropDownOpening += delegate { BuildRecMenu(); };
            tool.Items.Add(bRec);
        }

        // Menu del pulsante Registra: sorgente, e sotto la scelta del microfono
        void BuildRecMenu()
        {
            miRecKeys.Checked = !RecFromMic;
            miRecMic.Checked = RecFromMic;
            miRecKeys.Enabled = miRecMic.Enabled = !recording;
            while (bRec.DropDownItems.Count > 2) bRec.DropDownItems.RemoveAt(2);
            bRec.DropDownItems.Add(new ToolStripSeparator());
            bRec.DropDownItems.Add(new ToolStripMenuItem(L.T("Microfono da usare:", "Microphone to use:")) { Enabled = false });
            string cur = Settings.Get("rec.mic", "");
            var names = MicRecorder.DeviceNames();
            if (cur.Length > 0 && !names.Contains(cur)) cur = "";
            var def = new ToolStripMenuItem(L.T("Predefinito di Windows", "Windows default")) { Checked = cur.Length == 0, Enabled = !recording };
            def.Click += delegate { Settings.Set("rec.mic", ""); Settings.Save(); };
            bRec.DropDownItems.Add(def);
            foreach (var n in names)
            {
                string name = n;
                var it = new ToolStripMenuItem(name) { Checked = cur == name, Enabled = !recording };
                it.Click += delegate { Settings.Set("rec.mic", name); Settings.Save(); };
                bRec.DropDownItems.Add(it);
            }
            if (names.Count == 0) bRec.DropDownItems.Add(new ToolStripMenuItem(L.T("(nessun microfono trovato)", "(no microphone found)")) { Enabled = false });
        }

        // Scelta dal menu del pulsante: diventa la sorgente predefinita e la registrazione parte subito
        void SetRecSource(bool fromMic)
        {
            Settings.Set("rec.source", fromMic ? "mic" : "keys");
            Settings.Save();
            UpdateRecButton();
            if (!recording) ToggleRecording();
        }

        void UpdateRecButton()
        {
            bool fromMic = RecFromMic;
            bRec.Text = recording ? L.T("Stop registrazione", "Stop recording") : fromMic ? L.T("Registra voce", "Record voice") : L.T("Registra", "Record");
            bRec.Image = Glyphs.Make(recording ? Glyphs.Stop : fromMic ? Glyphs.Mic : Glyphs.Record, S(20), Color.FromArgb(220, 38, 38));
            bRec.ToolTipText = fromMic
                ? L.T("Canta, canticchia o fischia una melodia nel microfono e diventa uno spartito (R). Parte dalla battuta selezionata, con conteggio e metronomo. La freccia sceglie tastiera o microfono.",
                      "Sing, hum or whistle a melody into the microphone and it becomes a score (R). Starts from the selected bar, with count-in and metronome. The arrow chooses keyboard or microphone.")
                : L.T("Registra quello che suoni (R). Parte dalla battuta selezionata, con conteggio e metronomo; il brano suona sotto. La freccia sceglie tastiera o microfono.",
                      "Record what you play (R). Starts from the selected bar, with count-in and metronome; the tune plays along. The arrow chooses keyboard or microphone.");
            bRec.Font = new Font("Segoe UI" + (recording ? " Semibold" : ""), 9f);
        }

        // ---------- tastiera MIDI ----------

        ToolStripMenuItem MidiInMenu()
        {
            var m = new ToolStripMenuItem(L.T("Tastiera MIDI", "MIDI keyboard"));
            string cur = Settings.Get("midi.in", "");
            var names = MidiIn.InputNames();
            var none = new ToolStripMenuItem(L.T("Nessuna", "None")) { Checked = cur == "none" };
            none.Click += delegate { Settings.Set("midi.in", "none"); Settings.Save(); OpenMidiIn(); };
            m.DropDownItems.Add(none);
            foreach (var n in names)
            {
                var name = n;
                var it = new ToolStripMenuItem(name) { Checked = midiIn != null && midiIn.Name == name };
                it.Click += delegate { Settings.Set("midi.in", name); Settings.Save(); OpenMidiIn(); };
                m.DropDownItems.Add(it);
            }
            if (names.Count == 0) m.DropDownItems.Add(new ToolStripMenuItem(L.T("(nessuna tastiera collegata)", "(no keyboard connected)")) { Enabled = false });
            var refresh = new ToolStripMenuItem(L.T("Cerca di nuovo", "Search again"));
            refresh.Click += delegate { OpenMidiIn(); };
            m.DropDownItems.Add(new ToolStripSeparator());
            m.DropDownItems.Add(refresh);
            return m;
        }

        // Apre la tastiera scelta, o la prima collegata ("auto")
        void OpenMidiIn()
        {
            if (midiIn != null) { midiIn.Dispose(); midiIn = null; }
            string want = Settings.Get("midi.in", "");
            string error = null;
            if (want != "none")
            {
                var names = MidiIn.InputNames();
                string name = names.Contains(want) ? want : names.FirstOrDefault();
                if (name != null)
                {
                    midiIn = MidiIn.Open(name, out error);
                    if (midiIn != null) midiIn.Message += OnMidiIn;
                }
            }
            UpdateMidiInLabel(error);
        }

        void UpdateMidiInLabel(string error = null)
        {
            if (error != null) { lMidiIn.Text = "⚠ " + error; lMidiIn.ForeColor = Color.Firebrick; return; }
            lMidiIn.ForeColor = Color.DimGray;
            lMidiIn.Text = midiIn != null ? "🎹 " + midiIn.Name : L.T("Nessuna tastiera MIDI", "No MIDI keyboard");
            lPcKeys.Visible = midiIn == null;
        }

        // Messaggi della tastiera MIDI (thread di MidiIn): suono e registrazione subito, interfaccia dopo
        void OnMidiIn(int status, int d1, int d2)
        {
            int type = status & 0xF0;
            if (type == 0x90 && d2 > 0) LiveNote(d1, d2, true);
            else if (type == 0x80 || type == 0x90) LiveNote(d1, 0, false);
            else if (type == 0xB0 && d1 == 64) Pedal(d2 >= 64);
            else if (type == 0xB0 || type == 0xE0) LiveSend(type | 15, d1, d2);   // modulazione, pitch bend...
        }

        void Pedal(bool down)
        {
            LiveSend(0xBF, 64, down ? 127 : 0);
            List<int> release = null;
            lock (liveLock)
            {
                pedal = down;
                if (!down) { release = pedalHeld.ToList(); pedalHeld.Clear(); }
            }
            if (release != null && recorder != null && recording)
                foreach (int k in release) recorder.NoteOff(k, player.PositionMs);
        }

        // Nota suonata dal vivo (tastiera MIDI, mouse o tasti del PC): canale 16 con lo strumento scelto
        void LiveNote(int key, int vel, bool on)
        {
            if (on) LiveSend(0xCF, liveProgram, 0);
            LiveSend(on ? 0x9F : 0x8F, key, vel);
            if (recording && recorder != null)
            {
                double ms = player.PositionMs;
                if (on) { recorder.NoteOn(key, vel, ms); lock (liveLock) pedalHeld.Remove(key); }
                else
                {
                    bool held;
                    lock (liveLock) { held = pedal; if (held) pedalHeld.Add(key); }
                    if (!held) recorder.NoteOff(key, ms);
                }
            }
            if (lessonRunning)
            {
                double pos = player.Playing ? player.PositionMs : 0;   // subito: il giudizio "a tempo" non deve risentire dei ritardi della finestra
                try { BeginInvoke((Action)delegate { LessonInput(key, on, pos); }); } catch { }
            }
            try { BeginInvoke((Action)delegate { keys.SetLive(key, on); }); } catch { }
        }

        volatile int liveProgram;

        void LiveSend(int status, int d1, int d2)
        {
            string sf2 = Sound.ActiveSoundFont;
            if (sf2 != null)
            {
                string err;
                var eng = AudioEngine.Get(sf2, out err);
                if (eng != null) { eng.Send(status, d1, d2); return; }
            }
            lock (liveLock)
            {
                if (liveOut == null || !liveOut.IsOpen) liveOut = new MidiOut(Sound.MidiDeviceName);
                liveOut.Send(status, d1, d2);
            }
        }

        void CloseLive()
        {
            if (midiIn != null) { midiIn.Dispose(); midiIn = null; }
            lock (liveLock) { if (liveOut != null) { liveOut.Dispose(); liveOut = null; } }
        }

        // Tasti del PC come pianoforte (quando non si sta scrivendo in una casella di testo)
        static readonly Keys[] PcKeys = { Keys.A, Keys.W, Keys.S, Keys.E, Keys.D, Keys.F, Keys.T, Keys.G, Keys.Y, Keys.H, Keys.U, Keys.J, Keys.K, Keys.O, Keys.L, Keys.P };

        bool Typing { get { return editor.Focused || input.Focused || nTempo.Focused || cInstr.Focused || cGrid.Focused || lsMode.Focused || lsHand.Focused || lsSpeed.Focused; } }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (audioTab != null || Typing || e.Modifiers != Keys.None || !livePanel.Visible) return;
            int i = Array.IndexOf(PcKeys, e.KeyCode);
            if (i >= 0)
            {
                e.Handled = e.SuppressKeyPress = true;
                if (!pcDown.ContainsKey(e.KeyCode)) { int k = pcBase + i; pcDown[e.KeyCode] = k; LiveNote(k, 96, true); }
            }
            else if (e.KeyCode == Keys.Z || e.KeyCode == Keys.X)
            {
                e.Handled = e.SuppressKeyPress = true;
                pcBase = Math.Max(PianoKeys.Low, Math.Min(PianoKeys.High - 15, pcBase + (e.KeyCode == Keys.X ? 12 : -12)));
                ApplyLiveTexts();
            }
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            int k;
            if (!pcDown.TryGetValue(e.KeyCode, out k)) return;
            pcDown.Remove(e.KeyCode);
            LiveNote(k, 0, false);
        }

        // ---------- tempo ----------

        // Aggiorna il campo Q: del brano (o lo aggiunge prima di K:)
        void SetTempo(int bpm)
        {
            if (recording) return;
            string text = editor.Text.Replace("\r\n", "\n");
            var lines = text.Split('\n').ToList();
            int kLine = lines.FindIndex(l => l.TrimStart().StartsWith("K:"));
            int qLine = lines.FindIndex(l => l.TrimStart().StartsWith("Q:"));
            if (qLine >= 0 && (kLine < 0 || qLine < kLine)) lines[qLine] = "Q:1/4=" + bpm;
            else if (kLine >= 0) lines.Insert(kLine, "Q:1/4=" + bpm);
            else return;
            SetText(string.Join("\n", lines));
        }

        void ShowTempo(int bpm)
        {
            tempoLoading = true;
            nTempo.Value = Math.Max(nTempo.Minimum, Math.Min(nTempo.Maximum, bpm));
            tempoLoading = false;
        }

        // ---------- registrazione ----------

        void ToggleRecording()
        {
            if (recording) { StopPlayback(); return; }
            if (lessonOn) ShowLesson(false);
            if (Sound.Mode == Sound.GeneralUser && !Sound.GmInstalled && !declinedDownload) { EnsureSoundFont(ToggleRecording); return; }
            StopPlayback();
            Commit();
            Reparse();
            recBase = editor.Text.Replace("\r\n", "\n");
            recTune = tune;
            recTl = Timeline.Build(tune);
            recEmpty = !tune.Elems.Any(e => !e.IsRest);
            recStart = recEmpty ? 0 : score.HasCursor ? score.CursorMeasure : 0;
            liveProgram = LiveProgram;

            double start = RecordingToAbc.BarStartMs(recTune, recTl, recStart);
            double barMs = RecordingToAbc.BarMs(recTune, recTl, recStart);
            double countIn = chCount.Checked ? barMs : 0;
            double end = recEmpty ? start + 15 * 60000 : Math.Max(recTl.TotalMs, start + barMs);
            var ev = recEmpty ? new List<MidiEv>() : Player.BuildEvents(recTl, start);
            ev.Add(new MidiEv(start - countIn, 0xCF, liveProgram, 0));
            ev.Add(new MidiEv(start - countIn, 0xBF, 7, 110));

            // metronomo: legnetto acuto sul primo tempo, grave sugli altri (canale della batteria)
            var refM = recTune.Voices.Where(v => recStart < v.Measures.Count).Select(v => v.Measures[recStart]).FirstOrDefault();
            int num = refM != null ? refM.MeterNum : recTune.MeterNum, den = refM != null ? refM.MeterDen : recTune.MeterDen;
            bool compound = den == 8 && num % 3 == 0 && num > 3;
            int beatsPerBar = compound ? num / 3 : num;
            double beatMs = barMs / Math.Max(1, beatsPerBar);
            if (recEmpty || refM == null) beatMs = (compound ? 720 : Tune.Whole / Math.Max(1, den)) * 60000.0 / (Tune.Quarter * recTune.Tempo);
            double clickEnd = chMetro.Checked ? end : start;
            int beat = 0;
            for (double t = start - countIn; t < clickEnd - 1; t += beatMs, beat++)
            {
                int note = beat % beatsPerBar == 0 ? 76 : 77;
                ev.Add(new MidiEv(t, 0x99, note, beat % beatsPerBar == 0 ? 110 : 85));
                ev.Add(new MidiEv(t + 60, 0x89, note, 0));
            }
            ev = ev.OrderBy(e => e.Ms).ThenBy(e => (e.Status & 0xF0) == 0x80 ? 0 : 1).ToList();

            if (RecFromMic)
            {
                string err;
                mic = MicRecorder.Start(Settings.Get("rec.mic", ""), () => player.PositionMs, () => player.Playing, out err);
                if (mic == null) { MessageBox.Show(this, err, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                recorder = null;
                recSource = mic;
            }
            else recSource = recorder = new Recorder();
            recording = true;
            UseWaitCursor = true;
            player.PlayEvents(recTl, ev, start - countIn, end, Sound.ActiveSoundFont, Sound.MidiDeviceName);
            UseWaitCursor = false;
            if (player.Error != null) { sInfo.Text = player.Error; player.Error = null; }
            playTimer.Start();
            recTimer.Start();
            UpdateRecButton();
            UpdatePlayButton();
            editor.ReadOnly = true;
            score.Focus();
            sInfo.Text = mic != null
                ? (chCount.Checked ? L.T("Conteggio... poi canta o fischia!", "Count-in... then sing or whistle!") : L.T("Registrazione: canta o fischia!", "Recording: sing or whistle!"))
                  + (recEmpty ? "" : L.T("  (meglio con le cuffie, così il microfono non sente il brano)", "  (headphones are best, so the microphone does not hear the tune)"))
                : chCount.Checked ? L.T("Conteggio... poi suona!", "Count-in... then play!") : L.T("Registrazione: suona!", "Recording: play!");
        }

        void UpdateRecording(double pos)
        {
            double start = RecordingToAbc.BarStartMs(recTune, recTl, recStart);
            lTime.Text = pos < start ? L.F("Conteggio {0}", "Count-in {0}", Clock(start - pos)) : "● " + Clock(pos - start);
            if (pos >= start && sInfo.Text.StartsWith(L.T("Conteggio", "Count-in")))
                sInfo.Text = mic != null ? L.T("Registrazione: canta o fischia! (Spazio o R per fermare)", "Recording: sing or whistle! (Space or R to stop)")
                                         : L.T("Registrazione: suona! (Spazio o R per fermare)", "Recording: play! (Space or R to stop)");
            if (mic != null)
            {
                // livello del microfono e nota che sente adesso
                int bars = (int)Math.Round(mic.Level * 8);
                int p = mic.CurrentPitch;
                lTime.Text += "   🎤 " + new string('▮', bars) + new string('▯', 8 - bars) + "  " + (p >= 0 ? NoteName(p) : "");
                if (mic.Silent) sInfo.Text = L.F("⚠ Dal microfono «{0}» non arriva suono (spento o muto?). Ferma e scegline un altro con la freccia del pulsante Registra.",
                                                 "⚠ No sound from the microphone “{0}” (off or muted?). Stop and choose another one with the arrow of the Record button.", mic.DeviceName);
            }
        }

        static string NoteName(int midi)
        {
            string[] it = { "Do", "Do#", "Re", "Re#", "Mi", "Fa", "Fa#", "Sol", "Sol#", "La", "La#", "Si" };
            string[] en = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
            return (L.T("it", "en") == "it" ? it : en)[midi % 12] + (midi / 12 - 1);
        }

        // Anteprima: lo spartito con la voce registrata finora
        void RecordingPreview()
        {
            if (!recording || recSource == null || recSource.Count == 0) return;
            string text = RecordedText(recSource.Snapshot(player.Playing ? player.PositionMs : lastPos), false);
            if (text == null) return;
            var t = AbcParser.Parse(text);
            score.Tune = t;
            var v = t.Voices.LastOrDefault();
            var last = v == null ? null : v.Measures.SelectMany(m => m.Elems).LastOrDefault(e => !e.IsRest);
            if (last != null) score.EnsureVisible(last);
        }

        // Testo del brano con la registrazione come nuova voce (null se non ci sono note)
        string RecordedText(List<RecNote> notes, bool final)
        {
            if (notes.Count == 0) return null;
            string text = recBase;
            Tune baseTune = recTune;
            if (recEmpty && final)
            {
                // brano vuoto: la tonalità si ricava da quello che è stato suonato
                string k = RecordingToAbc.DetectKey(notes);
                if (k != null)
                {
                    text = ReplaceKey(text, k);
                    baseTune = AbcParser.Parse(text);
                }
            }
            int grid = Grids[Math.Max(0, Math.Min(2, cGrid.SelectedIndex))];
            int lastMeasure;
            string music = RecordingToAbc.Build(baseTune, recTl, recStart, notes, grid, baseTune.Key, baseTune.UnitNum, baseTune.UnitDen, out lastMeasure, recSource is MicRecorder);
            double avg = notes.Average(n => n.Pitch);
            return InsertVoice(text, music, liveProgram, avg < 57 ? "bass" : "treble", recEmpty);
        }

        internal static string ReplaceKey(string text, string key)
        {
            var lines = text.Split('\n').ToList();
            int k = lines.FindIndex(l => l.TrimStart().StartsWith("K:"));
            if (k >= 0) lines[k] = "K:" + key; else lines.Add("K:" + key);
            return string.Join("\n", lines);
        }

        // Aggiunge la voce in fondo al brano. Se il brano non usa V:, la musica esistente diventa la voce 1.
        internal static string InsertVoice(string text, string music, int program, string clef, bool empty)
        {
            var lines = text.TrimEnd('\n', ' ').Split('\n').ToList();
            int k = lines.FindIndex(l => l.TrimStart().StartsWith("K:"));
            if (k < 0) { lines.Add("K:C"); k = lines.Count - 1; }
            var ids = new List<int>();
            bool anyV = false;
            foreach (var l in lines)
            {
                var m = Regex.Match(l, @"^\s*V:\s*(\S+)");
                if (!m.Success) m = Regex.Match(l, @"\[V:\s*([^\]\s]+)");
                if (!m.Success) continue;
                anyV = true;
                int n;
                if (int.TryParse(m.Groups[1].Value, out n)) ids.Add(n);
            }
            bool hasMusic = lines.Skip(k + 1).Any(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("%"));
            if (!anyV && hasMusic) { lines.Insert(k + 1, "V:1"); ids.Add(1); }
            int id = ids.Count == 0 ? 1 : ids.Max() + 1;
            if (empty && !hasMusic) id = 1;
            string name = L.T("Registrazione", "Recording");
            int count = lines.Count(l => l.Contains("name=\"" + name));
            if (count > 0) name += " " + (count + 1);
            lines.Add("V:" + id + " name=\"" + name + "\" clef=" + clef);
            lines.Add("%%MIDI program " + program);
            lines.Add(music.TrimEnd('\n'));
            return string.Join("\n", lines) + "\n";
        }

        void FinishRecording()
        {
            recording = false;
            recTimer.Stop();
            editor.ReadOnly = false;
            UpdateRecButton();
            keys.ClearLive();
            if (mic != null) mic.Dispose();
            var notes = recSource != null ? recSource.Snapshot(lastPos) : new List<RecNote>();
            bool fromMic = mic != null;
            int octave = fromMic ? mic.OctaveShift : 0;
            bool silent = fromMic && mic.Tracker.Samples > PitchTracker.Rate / 2 && mic.Tracker.Peak < 0.00012f;
            string micName = fromMic ? mic.DeviceName : "";
            string text = RecordedText(notes, true);
            recorder = null;
            mic = null;
            recSource = null;
            if (silent)
            {
                score.Tune = tune;
                sInfo.Text = "";
                MessageBox.Show(this, L.F("Dal microfono «{0}» non è arrivato nessun suono: forse è spento, scollegato o ha il tasto muto attivo (capita spesso con le cuffie USB).\n\nScegli un altro microfono con la freccia accanto al pulsante «Registra voce», oppure controlla in Impostazioni di Windows > Sistema > Audio > Input.",
                    "No sound came from the microphone “{0}”: it may be off, unplugged or muted (common with USB headsets).\n\nChoose another microphone with the arrow next to the “Record voice” button, or check Windows Settings > System > Sound > Input.", micName),
                    "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (text == null)
            {
                score.Tune = tune;
                sInfo.Text = fromMic ? L.T("Non ho sentito note: canta o fischia più forte, o avvicinati al microfono.", "I heard no notes: sing or whistle louder, or move closer to the microphone.")
                                     : L.T("Nessuna nota registrata.", "No notes recorded.");
                return;
            }
            SetText(text);
            sInfo.Text = L.F("Registrate {0} note.", "{0} notes recorded.", notes.Count);
            if (fromMic)
                Log("CorbolMusic", L.F("Ho trascritto quello che hai cantato ({0} note) come voce «{1}»{2}{3}. Controlla lo spartito: ritmo e note sono stimati, ma puoi chiedere all'assistente di sistemarli, per esempio: «correggi il ritmo», «continua la mia melodia per 8 battute», «armonizzala con accordi di pianoforte».",
                    "I transcribed what you sang ({0} notes) as the voice “{1}”{2}{3}. Check the score: rhythm and notes are estimated, but you can ask the assistant to fix them, for example: “fix the rhythm”, “continue my melody for 8 bars”, “harmonize it with piano chords”.",
                    notes.Count, L.T("Registrazione", "Recording"), recEmpty ? L.F(", in {0}", ", in {0}", AbcParser.Parse(text).Key.Name) : "",
                    octave != 0 ? L.T(" (il fischio è scritto un'ottava sotto, come per l'ottavino)", " (the whistle is written an octave lower, as for the piccolo)") : ""), Color.FromArgb(124, 58, 237));
            else
            Log("CorbolMusic", L.F("Ho aggiunto quello che hai suonato ({0} note) come voce «{1}»{2}. Ora puoi chiedere all'assistente, per esempio: «continua la mia melodia per 8 battute», «armonizzala con accordi di pianoforte», «aggiungi basso e batteria», «correggi il ritmo».",
                "I added what you played ({0} notes) as the voice “{1}”{2}. Now you can ask the assistant, for example: “continue my melody for 8 bars”, “harmonize it with piano chords”, “add bass and drums”, “fix the rhythm”.",
                notes.Count, L.T("Registrazione", "Recording"), recEmpty ? L.F(", in {0}", ", in {0}", tune.Key.Name) : ""), Color.FromArgb(124, 58, 237));
            input.Focus();
        }
    }
}
