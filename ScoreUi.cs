// Finestra principale, parte dello spartito: selezione, cursore di riproduzione, modifica delle note con tasti, mouse e menu,
// e la sezione a cui si applica la richiesta all'assistente.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CorbolMusic
{
    partial class MainForm
    {
        readonly Label lSel = new Label { Visible = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        readonly LinkLabel lnkSel = new LinkLabel { Visible = false, TextAlign = ContentAlignment.MiddleRight };
        readonly ContextMenuStrip scoreMenu = new ContextMenuStrip();
        TuneDoc selDoc;   // il brano a cui appartiene la selezione

        void SetupScore()
        {
            score.ElemClicked += OnElemClicked;
            score.PlayRequested += () => { if (!recording && score.HasCursor) Play(score.CursorMeasure, score.CursorTick); };
            score.SelectionChanged += ShowSelection;
            score.MenuRequested += ShowScoreMenu;
            score.NoteDragged += n => MoveNotes(MoveKind.Diatonic, n);
            lSel.ForeColor = Color.FromArgb(37, 99, 235);
            lSel.Font = new Font("Segoe UI Semibold", 9f);
            lnkSel.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkSel.LinkColor = lnkSel.ActiveLinkColor = Color.DimGray;
            lnkSel.LinkClicked += delegate { if (audioTab != null) audioTab.Audio.Deselect(); else score.ClearSelection(); };
        }

        // La sezione selezionata, sopra la casella dell'assistente: la richiesta vale solo lì
        void ShowSelection()
        {
            var pane = audioTab == null ? null : audioTab.Audio;
            bool on = pane != null ? pane.SelB > pane.SelA : score.Picked != null && !recording;
            lSel.Text = !on ? "" : pane != null ? "▣ " + AudioPlan.T(pane.SelA) + " - " + AudioPlan.T(pane.SelB) : "▣ " + Section.Describe(score.Tune, score.Picked, score.Selected, score.SelectedHead);
            lnkSel.Text = L.T("Deseleziona", "Deselect");
            tips.SetToolTip(lSel, lSel.Text + "\n" + (pane != null ? L.T("È il tratto che intendi quando scrivi «questo» all'assistente.", "The section you mean when you write “this” to the assistant.") : L.T("La richiesta all'assistente cambia solo questa parte. Deseleziona (Esc) per lavorare su tutto il brano.",
                                                        "Your request to the assistant changes only this part. Deselect (Esc) to work on the whole tune.")));
            if (on != lSel.Visible)
            {
                lSel.Visible = lnkSel.Visible = on;
                LayoutSide();
            }
        }

        void TogglePlay()
        {
            if (lessonOn) { LessonToggle(); return; }
            if (player.Playing || singWait) StopPlayback();
            else if (score.HasCursor) Play(score.CursorMeasure, score.CursorTick);
            else Play(0);
        }

        void PlaySelection()
        {
            if (recording) return;
            if (score.Picked == null) { TogglePlay(); return; }
            Play(score.Picked.M0, 0, score.Picked);
        }

        // ---------- modifica delle note ----------

        // Una modifica dello spartito: prepara le sostituzioni, le applica come nuova versione e fa sentire la nota
        void EditScore(Func<string, EditResult> build, bool preview = true)
        {
            if (recording || score.Picked == null) return;
            if (parseTimer.Enabled) Reparse();   // posizioni aggiornate se si stava scrivendo nel codice
            if (score.Picked == null) return;
            string text = editor.Text.Replace("\r\n", "\n");
            var r = build(text);
            if (r.Edits == null || r.Edits.Count == 0)
            {
                if (r.Why != null) { sInfo.Text = r.Why; System.Media.SystemSounds.Beep.Play(); }
                return;
            }
            SetText(TextEdit.Apply(text, r.Edits));
            if (score.Selected == null) return;
            SelectInEditor(score.Selected.SrcStart, score.Selected.SrcEnd);
            if (preview) PreviewElem(score.Selected);
        }

        class EditResult
        {
            public List<TextEdit> Edits;
            public string Why;
        }

        // Le note su cui lavorare: quella selezionata, o tutte quelle della sezione
        List<Elem> TargetElems()
        {
            if (score.Selected != null) return new List<Elem> { NoteEdit.Original(score.Selected) };
            return NoteEdit.ElemsOf(tune, score.Picked);
        }

        NoteHead TargetHead() { return score.Selected == null ? null : NoteEdit.Original(score.Selected, score.SelectedHead); }

        void MoveNotes(MoveKind kind, int n)
        {
            EditScore(text =>
            {
                var r = new EditResult();
                // una pausa selezionata diventa una nota
                if (score.Selected != null && score.Selected.IsRest)
                {
                    if (kind == MoveKind.Diatonic || kind == MoveKind.Semitone) r.Edits = NoteEdit.Fill(tune, text, score.Selected, out r.Why);
                    return r;
                }
                r.Edits = NoteEdit.Move(tune, text, TargetElems(), TargetHead(), kind, n, score.Selected != null, out r.Why);
                return r;
            });
        }

        void DeleteNotes()
        {
            EditScore(text =>
            {
                var head = TargetHead();
                return new EditResult { Edits = head != null ? NoteEdit.RemoveHead(text, NoteEdit.Original(score.Selected), head) : NoteEdit.ToRests(tune, text, TargetElems()) };
            }, false);
        }

        void SetNoteLength(int ticks)
        {
            if (score.Selected == null) return;
            EditScore(text =>
            {
                var r = new EditResult();
                r.Edits = NoteEdit.SetLength(tune, text, NoteEdit.Original(score.Selected), ticks, out r.Why);
                return r;
            });
        }

        void StepLength(int dir)
        {
            if (score.Selected == null) return;
            int now = NoteEdit.WrittenTicks(NoteEdit.Original(score.Selected));
            var l = NoteEdit.Lengths;
            int next = dir > 0 ? l.FirstOrDefault(x => x > now) : l.LastOrDefault(x => x < now);
            if (next > 0) SetNoteLength(next);
        }

        // ---------- taglia, copia e incolla battute ----------

        BarClip barClip;   // battute copiate: valgono per tutte le schede

        void ScoreMessage(string s, bool beep)
        {
            sInfo.Text = s;
            if (beep) System.Media.SystemSounds.Beep.Play();
        }

        string ScoreText()
        {
            if (parseTimer.Enabled) Reparse();   // posizioni aggiornate se si stava scrivendo nel codice
            return editor.Text.Replace("\r\n", "\n");
        }

        bool CopyBars()
        {
            if (recording || score.Picked == null) return false;
            string text = ScoreText(), why;
            if (score.Picked == null) return false;
            var c = BarEdit.Copy(text, score.Picked, out why);
            if (c == null) { ScoreMessage(why, true); return false; }
            barClip = c;
            ScoreMessage(L.T("Copiato: ", "Copied: ") + Section.Describe(tune, score.Picked, null, null), false);
            return true;
        }

        void CutBars()
        {
            if (!CopyBars()) return;
            var r = score.Picked;
            string why, what = Section.Describe(tune, r, null, null);
            bool removed = BarEdit.CutRemoves(tune, r);
            string res = BarEdit.Cut(ScoreText(), r, out why);
            if (res == null) { ScoreMessage(why, true); return; }
            SetText(res);
            int m = Math.Min(r.M0, tune.MeasureCount - 1);
            PickBars(r.V0, r.V1, m, removed ? m : r.M1);
            ScoreMessage((removed ? L.T("Tagliato: ", "Cut: ") : L.T("Tagliato, al suo posto ci sono pause: ", "Cut, with rests in its place: ")) + what, false);
        }

        // Senza una selezione, o con atEnd, si incolla in fondo al brano
        void PasteBars(PasteMode mode, bool atEnd)
        {
            if (recording) return;
            if (barClip == null) { ScoreMessage(L.T("Prima copia delle battute: selezionale e premi Ctrl+C.", "Copy some bars first: select them and press Ctrl+C."), true); return; }
            string text = ScoreText(), why;
            var c = barClip;
            bool end = atEnd || score.Picked == null;
            int v = score.Picked != null ? score.Picked.V0 : c.R.V0 + c.Voices <= tune.Voices.Count ? c.R.V0 : 0;
            int m = end ? tune.MeasureCount : score.Picked.M0;
            string res = BarEdit.Paste(text, c, v, m, end ? PasteMode.Replace : mode, out why);
            if (res == null) { ScoreMessage(why, true); return; }
            SetText(res);
            PickBars(v, v + c.Voices - 1, m, m + c.Bars - 1);
            score.ShowMeasure(m);
            ScoreMessage(L.T("Incollato: ", "Pasted: ") + Section.Describe(tune, score.Picked, null, null), false);
        }

        void PickBars(int v0, int v1, int m0, int m1)
        {
            score.ClearSelection();
            score.SelectRegion(new ScoreRegion { V0 = v0, V1 = Math.Min(v1, tune.Voices.Count - 1), M0 = m0, M1 = Math.Min(m1, tune.MeasureCount - 1) }, m0, 0);
        }

        // Tasti con il fuoco sullo spartito
        bool ScoreKey(Keys k)
        {
            if (!recording && (k == (Keys.Control | Keys.V) || k == (Keys.Control | Keys.Shift | Keys.V)))
            {
                PasteBars(k == (Keys.Control | Keys.V) ? PasteMode.Replace : PasteMode.Insert, false);
                return true;
            }
            if (score.Picked == null || recording) return false;
            switch (k)
            {
                case Keys.Left: case Keys.Right:
                    {
                        var el = score.MoveSelection(k == Keys.Right ? 1 : -1, false);
                        if (el != null) OnElemClicked(el);
                        return true;
                    }
                case Keys.Shift | Keys.Left: score.MoveSelection(-1, true); return true;
                case Keys.Shift | Keys.Right: score.MoveSelection(1, true); return true;
                case Keys.Up: MoveNotes(MoveKind.Diatonic, 1); return true;
                case Keys.Down: MoveNotes(MoveKind.Diatonic, -1); return true;
                case Keys.Shift | Keys.Up: MoveNotes(MoveKind.Semitone, 1); return true;
                case Keys.Shift | Keys.Down: MoveNotes(MoveKind.Semitone, -1); return true;
                case Keys.Control | Keys.Up: MoveNotes(MoveKind.Octave, 1); return true;
                case Keys.Control | Keys.Down: MoveNotes(MoveKind.Octave, -1); return true;
                case Keys.Delete: case Keys.Back: DeleteNotes(); return true;
                case Keys.Control | Keys.C: CopyBars(); return true;
                case Keys.Control | Keys.X: CutBars(); return true;
                case Keys.Add: case Keys.Oemplus: case Keys.Oemplus | Keys.Shift: StepLength(1); return true;
                case Keys.Subtract: case Keys.OemMinus: StepLength(-1); return true;
            }
            return false;
        }

        // ---------- menu del tasto destro ----------

        void ShowScoreMenu(Point at)
        {
            if (recording || score.Picked == null || score.Tune != tune) return;
            scoreMenu.Items.Clear();
            var el = score.Selected;
            Func<string, string, Action, ToolStripMenuItem> item = (text, shortcut, act) => TabItem(text, delegate { act(); }, shortcut);
            Action<ToolStripItem> add = i => scoreMenu.Items.Add(i);

            add(new ToolStripMenuItem(Section.Describe(tune, score.Picked, el, score.SelectedHead).Replace("&", "&&")) { Enabled = false });
            add(new ToolStripSeparator());
            add(item(L.T("Suona da qui", "Play from here"), L.T("Spazio", "Space"), () => Play(score.CursorMeasure, score.CursorTick)));
            add(item(L.T("Suona solo la selezione", "Play only the selection"), L.T("Ctrl+Spazio", "Ctrl+Space"), PlaySelection));
            add(new ToolStripSeparator());

            var ask = item(L.T("Modifica con l'assistente...", "Edit with the assistant..."), null, () => { input.Focus(); input.SelectionStart = input.TextLength; });
            ask.Font = new Font(ask.Font, FontStyle.Bold);
            add(ask);
            var quick = new ToolStripMenuItem(L.T("Chiedi all'assistente", "Ask the assistant"));
            foreach (var q in new[]
            {
                L.T("Scrivi una variazione di questa sezione", "Write a variation of this section"),
                L.T("Semplifica questa sezione", "Simplify this section"),
                L.T("Rendi questa sezione più ritmica e movimentata", "Make this section more rhythmic and lively"),
                L.T("Arricchisci l'armonia di questa sezione", "Enrich the harmony of this section"),
                L.T("Correggi eventuali note stonate in questa sezione", "Fix any wrong notes in this section"),
            })
            {
                var text = q;
                quick.DropDownItems.Add(item(q, null, () => { input.Text = text; SendOrStop(); }));
            }
            quick.Enabled = !Busy;
            add(quick);
            add(new ToolStripSeparator());

            if (el != null && el.IsRest)
            {
                add(item(L.T("Trasforma in nota", "Turn into a note"), "↑", () => MoveNotes(MoveKind.Diatonic, 1)));
                add(LengthMenu(el));
            }
            else
            {
                var move = new ToolStripMenuItem(el != null ? L.T("Altezza", "Pitch") : L.T("Trasponi la sezione", "Transpose the section"));
                move.DropDownItems.Add(item(L.T("Un grado su", "One step up"), "↑", () => MoveNotes(MoveKind.Diatonic, 1)));
                move.DropDownItems.Add(item(L.T("Un grado giù", "One step down"), "↓", () => MoveNotes(MoveKind.Diatonic, -1)));
                move.DropDownItems.Add(item(L.T("Un semitono su", "One semitone up"), L.T("Maiusc+↑", "Shift+↑"), () => MoveNotes(MoveKind.Semitone, 1)));
                move.DropDownItems.Add(item(L.T("Un semitono giù", "One semitone down"), L.T("Maiusc+↓", "Shift+↓"), () => MoveNotes(MoveKind.Semitone, -1)));
                move.DropDownItems.Add(item(L.T("Un'ottava su", "One octave up"), "Ctrl+↑", () => MoveNotes(MoveKind.Octave, 1)));
                move.DropDownItems.Add(item(L.T("Un'ottava giù", "One octave down"), "Ctrl+↓", () => MoveNotes(MoveKind.Octave, -1)));
                if (el != null)
                {
                    move.DropDownItems.Add(new ToolStripSeparator());
                    move.DropDownItems.Add(item(L.T("♯ Diesis", "♯ Sharp"), null, () => MoveNotes(MoveKind.Accidental, 1)));
                    move.DropDownItems.Add(item(L.T("♭ Bemolle", "♭ Flat"), null, () => MoveNotes(MoveKind.Accidental, -1)));
                    move.DropDownItems.Add(item(L.T("♮ Naturale", "♮ Natural"), null, () => MoveNotes(MoveKind.Accidental, 0)));
                }
                add(move);
                if (el != null) add(LengthMenu(el));
                add(item(el == null ? L.T("Svuota la sezione (pause)", "Clear the section (rests)") : score.SelectedHead != null ? L.T("Togli la nota dall'accordo", "Remove the note from the chord") : L.T("Cancella (pausa)", "Delete (rest)"),
                    L.T("Canc", "Del"), DeleteNotes));
            }
            add(new ToolStripSeparator());
            bool one = score.Picked.M0 == score.Picked.M1;
            string cut = one ? L.T("Taglia la battuta", "Cut the bar") : L.T("Taglia le battute", "Cut the bars");
            if (!BarEdit.CutRemoves(tune, score.Picked)) cut += L.T(" (restano pause)", " (leaves rests)");
            add(item(cut, "Ctrl+X", CutBars));
            add(item(one ? L.T("Copia la battuta", "Copy the bar") : L.T("Copia le battute", "Copy the bars"), "Ctrl+C", () => CopyBars()));
            var paste = new ToolStripMenuItem(L.T("Incolla battute", "Paste bars")) { Enabled = barClip != null };
            paste.DropDownItems.Add(item(L.T("Al posto di queste", "In place of these"), "Ctrl+V", () => PasteBars(PasteMode.Replace, false)));
            paste.DropDownItems.Add(item(L.T("Prima di queste", "Before these"), L.T("Ctrl+Maiusc+V", "Ctrl+Shift+V"), () => PasteBars(PasteMode.Insert, false)));
            paste.DropDownItems.Add(item(L.T("In fondo al brano", "At the end of the tune"), null, () => PasteBars(PasteMode.Replace, true)));
            add(paste);
            add(new ToolStripSeparator());
            add(SendToMenu(cur));   // tutto il brano: una sezione da sola non è un brano ABC completo
            add(new ToolStripSeparator());
            add(item(L.T("Deseleziona", "Deselect"), "Esc", score.ClearSelection));
            scoreMenu.Show(score, at);
        }

        ToolStripMenuItem LengthMenu(Elem el)
        {
            var m = new ToolStripMenuItem(L.T("Durata", "Length"));
            int now = NoteEdit.WrittenTicks(NoteEdit.Original(el));
            var names = new Dictionary<int, string>
            {
                { 1920, L.T("Semibreve (4/4)", "Whole (4/4)") }, { 1440, L.T("Minima col punto", "Dotted half") }, { 960, L.T("Minima (2/4)", "Half (2/4)") },
                { 720, L.T("Semiminima col punto", "Dotted quarter") }, { 480, L.T("Semiminima (1/4)", "Quarter (1/4)") }, { 360, L.T("Croma col punto", "Dotted eighth") },
                { 240, L.T("Croma (1/8)", "Eighth (1/8)") }, { 180, L.T("Semicroma col punto", "Dotted sixteenth") }, { 120, L.T("Semicroma (1/16)", "Sixteenth (1/16)") }, { 60, L.T("Biscroma (1/32)", "Thirty-second (1/32)") },
            };
            m.DropDownItems.Add(TabItem(L.T("Più lunga", "Longer"), delegate { StepLength(1); }, "+"));
            m.DropDownItems.Add(TabItem(L.T("Più corta", "Shorter"), delegate { StepLength(-1); }, "-"));
            m.DropDownItems.Add(new ToolStripSeparator());
            foreach (int t in NoteEdit.Lengths.Reverse())
            {
                int ticks = t;
                var it = TabItem(names[t], delegate { SetNoteLength(ticks); });
                it.Checked = t == now;
                m.DropDownItems.Add(it);
            }
            return m;
        }

        void SelectInEditor(int start, int end)
        {
            int a = Math.Max(0, Math.Min(editor.TextLength, CrlfPos(start)));
            int b = Math.Max(a, Math.Min(editor.TextLength, CrlfPos(end)));
            editor.Select(a, b - a);
            editor.ScrollToCaret();
        }

        void PreviewElem(Elem el)
        {
            int ch;
            if (player.Playing || recording || timeline == null || !timeline.Channels.TryGetValue(el.Voice, out ch)) return;
            Player.Preview(el, el.Voice.Program, ch, Sound.ActiveSoundFont, Sound.MidiDeviceName, el.Voice.Volume);
        }

        void OnElemClicked(Elem el)
        {
            SelectInEditor(el.SrcStart, el.SrcEnd);
            PreviewElem(el);
        }
    }
}
