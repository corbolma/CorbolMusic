// Mixer: un cursore di volume per ogni voce del brano (le due mani del pianoforte sono due voci, quindi due cursori).
// Il volume si sente subito anche durante la riproduzione e viene scritto nel testo ABC come "%%MIDI control 7 N".
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CorbolMusic
{
    class MixerForm : Form
    {
        public event Action<int, int> LiveChange;   // indice della voce, volume 0-127: da far sentire subito
        public event Action<int, int> Commit;       // indice della voce, volume: da scrivere nel brano

        readonly float scale;
        readonly TableLayoutPanel table = new TableLayoutPanel();
        readonly Label empty = new Label();
        readonly List<TrackBar> bars = new List<TrackBar>();
        readonly List<Label> values = new List<Label>();
        readonly Dictionary<int, int> pending = new Dictionary<int, int>();
        readonly Timer commitTimer = new Timer { Interval = 400 };
        readonly ToolTip tips = new ToolTip();
        string signature;
        bool updating;

        int S(int v) { return (int)Math.Round(v * scale); }

        public MixerForm(float scale)
        {
            this.scale = scale;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            MinimizeBox = MaximizeBox = false;
            BackColor = Color.White;
            KeyPreview = true;

            table.Dock = DockStyle.Fill;
            table.AutoScroll = true;
            table.ColumnCount = 3;
            table.Padding = new Padding(S(10), S(8), S(10), S(8));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(170)));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(48)));
            Controls.Add(table);

            empty.Dock = DockStyle.Fill;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.ForeColor = Color.Gray;

            commitTimer.Tick += delegate { Flush(); };
            FormClosing += (s, e) =>
            {
                Flush();
                if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { Flush(); Hide(); } };
            ApplyTexts();
        }

        public void ApplyTexts()
        {
            Text = L.T("Mixer - volume delle voci", "Mixer - voice volumes");
            empty.Text = L.T("Il brano non ha ancora voci.", "The tune has no voices yet.");
            signature = null;   // le etichette vanno rifatte nella lingua nuova
        }

        // Scrive subito nel brano i volumi in attesa
        public void Flush()
        {
            commitTimer.Stop();
            if (pending.Count == 0) return;
            var list = pending.ToList();
            pending.Clear();
            var c = Commit;
            if (c != null) foreach (var kv in list) c(kv.Key, kv.Value);
        }

        static string Instrument(Voice v)
        {
            if (v.Drums) return L.T("Batteria", "Drums");
            string n = Instruments.Name(v.Program);
            return n.StartsWith("GM ") ? L.F("Strumento GM {0}", "GM instrument {0}", v.Program) : n;
        }

        // Aggiorna i cursori sul brano (ricostruisce le righe solo se le voci sono cambiate)
        public void SetVoices(Tune t)
        {
            var voices = t != null ? t.Voices : new List<Voice>();
            string sig = string.Join("\u0001", voices.Select(v => AbcParser.VoiceLabel(v) + "\u0002" + Instrument(v)));
            if (sig != signature)
            {
                signature = sig;
                pending.Clear();
                commitTimer.Stop();
                Rebuild(voices);
            }
            updating = true;
            for (int i = 0; i < bars.Count && i < voices.Count; i++)
            {
                if (bars[i].Capture || pending.ContainsKey(i)) continue;   // non si disturba chi lo sta muovendo
                bars[i].Value = voices[i].Volume;
                values[i].Text = Percent(voices[i].Volume);
            }
            updating = false;
        }

        static string Percent(int v) { return (int)Math.Round(v * 100.0 / 127) + "%"; }

        void Rebuild(List<Voice> voices)
        {
            table.SuspendLayout();
            foreach (Control c in table.Controls.Cast<Control>().ToList()) if (c != empty) c.Dispose();
            table.Controls.Clear();
            table.RowStyles.Clear();
            bars.Clear();
            values.Clear();
            if (voices.Count == 0)
            {
                table.RowCount = 1;
                table.Controls.Add(empty, 0, 0);
                table.SetColumnSpan(empty, 3);
            }
            table.RowCount = voices.Count + 1;
            for (int i = 0; i < voices.Count; i++)
            {
                var v = voices[i];
                int idx = i;
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, S(52)));

                var name = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
                name.Text = AbcParser.VoiceLabel(v) + "\n" + Instrument(v);
                var bar = new TrackBar
                {
                    Minimum = 0, Maximum = 127, TickFrequency = 16, SmallChange = 2, LargeChange = 10,
                    Dock = DockStyle.Fill, AutoSize = false, Height = S(40), BackColor = Color.White
                };
                var val = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
                bar.ValueChanged += delegate
                {
                    val.Text = Percent(bar.Value);
                    if (updating) return;
                    var lc = LiveChange;
                    if (lc != null) lc(idx, bar.Value);
                    pending[idx] = bar.Value;
                    commitTimer.Stop();
                    commitTimer.Start();
                };
                // doppio clic sul nome: torna al volume normale
                name.DoubleClick += delegate { bar.Value = Voice.DefaultVolume; };
                tips.SetToolTip(name, L.T("Doppio clic: volume normale", "Double-click: normal volume"));

                table.Controls.Add(name, 0, i);
                table.Controls.Add(bar, 1, i);
                table.Controls.Add(val, 2, i);
                bars.Add(bar);
                values.Add(val);
            }
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.ResumeLayout();
            int rows = Math.Max(1, voices.Count);
            int h = S(16) + rows * S(52) + (Height - ClientSize.Height);
            int maxH = Screen.FromControl(this).WorkingArea.Height * 2 / 3;
            Size = new Size(Math.Max(Width, S(460)), Math.Min(maxH, Math.Max(h, S(110))));
        }
    }
}
