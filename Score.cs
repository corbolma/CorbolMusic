// Spartito disegnato con GDI+: pentagrammi (uno per voce, collegati in sistemi), chiavi, armatura, tempo,
// note con gambi, travature, cediglie, punti, alterazioni, tagli addizionali, legature di valore, terzine,
// pause, sigle degli accordi, dinamiche, ritornelli e finali alternativi.
// Le note in riproduzione si colorano; clic su una nota = selezione (e posizione nel codice ABC); clic in un punto vuoto
// di un pentagramma = quella battuta di quella voce; trascinando si selezionano più battute e più voci. Il clic mette anche
// il cursore da cui parte la riproduzione. Trascinando una nota in su o in giù se ne cambia l'altezza.
// Unità di misura: sp = distanza tra due linee del pentagramma.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace CorbolMusic
{
    // Sezione selezionata dello spartito: battute M0..M1 delle voci V0..V1 (indici da 0, estremi compresi)
    class ScoreRegion
    {
        public int V0, V1, M0, M1;

        public bool Contains(int v, int m) { return v >= V0 && v <= V1 && m >= M0 && m <= M1; }
        public bool Single { get { return V0 == V1 && M0 == M1; } }

        public static ScoreRegion Of(Point a, Point b)
        {
            return new ScoreRegion { V0 = Math.Min(a.X, b.X), V1 = Math.Max(a.X, b.X), M0 = Math.Min(a.Y, b.Y), M1 = Math.Max(a.Y, b.Y) };
        }
    }

    // Cosa evidenziare sullo spartito, oltre alle note che suonano
    class ScoreMarks
    {
        public Elem Selected;
        public NoteHead Head;             // una sola nota di un accordo
        public ScoreRegion Region;
        public int CursorMeasure = -1, CursorTick;
        public int DragSteps;             // gradi di spostamento mentre si trascina la nota
        public Dictionary<Elem, Color> Colors = new Dictionary<Elem, Color>();   // colore di alcune note (lezione: giusta, imprecisa, sbagliata)
        // Mappa degli errori della lezione: sfondo di alcune battute (indice) sui pentagrammi delle voci BarVoices, con un numero sopra
        public Dictionary<int, Color> BarColors = new Dictionary<int, Color>();
        public Dictionary<int, string> BarLabels = new Dictionary<int, string>();
        public HashSet<int> BarVoices = new HashSet<int>();
        // Diteggiatura: numeri sopra le note (sotto per le voci in FingersBelow, la mano sinistra).
        // Con FingersAreNames al posto dei numeri ci sono i nomi delle note (Do, Re, Mi...): più piccoli e in verde.
        public Dictionary<Elem, string> Fingers = new Dictionary<Elem, string>();
        public HashSet<Voice> FingersBelow = new HashSet<Voice>();
        public bool FingersAreNames;
    }

    class ScoreView : Panel
    {
        Tune tune;
        float zoom = 1f;
        ScoreLayout lay;
        int layWidth = -1;
        public float DpiScale = 1f;
        public HashSet<Elem> Active = new HashSet<Elem>();
        // Selezione: una nota (Selected, e Head se è una sola di un accordo) oppure solo una sezione (Region). Con una nota
        // selezionata Region è la sua battuta. Il cursore (battuta e tick) è il punto da cui parte la riproduzione.
        readonly ScoreMarks marks = new ScoreMarks();
        public Elem Selected { get { return marks.Selected; } }
        public NoteHead SelectedHead { get { return marks.Head; } }
        public ScoreRegion Picked { get { return marks.Region; } }
        public bool HasCursor { get { return marks.CursorMeasure >= 0; } }
        public int CursorMeasure { get { return marks.CursorMeasure; } }
        public int CursorTick { get { return marks.CursorTick; } }
        public Dictionary<Elem, Color> ElemColors { get { return marks.Colors; } }
        public void SetFingers(Dictionary<Elem, string> fingers, HashSet<Voice> below, bool names = false)
        {
            marks.Fingers = fingers ?? new Dictionary<Elem, string>();
            marks.FingersBelow = below ?? new HashSet<Voice>();
            marks.FingersAreNames = names;
            Invalidate();
        }

        public void SetBarMap(Dictionary<int, Color> colors, Dictionary<int, string> labels, IEnumerable<int> voices)
        {
            marks.BarColors = colors ?? new Dictionary<int, Color>();
            marks.BarLabels = labels ?? new Dictionary<int, string>();
            marks.BarVoices = new HashSet<int>(voices ?? new int[0]);
            Invalidate();
        }

        public event Action<Elem> ElemClicked;             // clic su una nota o una pausa
        public event Action PlayRequested;                 // doppio clic: suona dal cursore
        public event Action SelectionChanged;
        public event Action<Point> MenuRequested;          // tasto destro
        public event Action<int> NoteDragged;              // nota trascinata di N gradi

        enum Drag { None, Pending, Note, Area }
        Drag drag;
        Point dragFrom;
        Elem dragElem;
        Point anchor = new Point(-1, -1);                  // cella (voce, battuta) da cui parte la selezione

        public ScoreView()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            BackColor = Color.White;
            SetStyle(ControlStyles.Selectable | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public Tune Tune
        {
            get { return tune; }
            set
            {
                tune = value;
                drag = Drag.None;
                marks.DragSteps = 0;
                Active.Clear();
                marks.Colors.Clear();
                Relayout();
                ClearSelection();
            }
        }
        public float Zoom { get { return zoom; } set { zoom = Math.Max(0.5f, Math.Min(3f, value)); Relayout(); } }
        public float Sp { get { return 8.5f * zoom * DpiScale; } }

        public void Relayout()
        {
            int w = ClientSize.Width;
            lay = tune == null ? null : ScoreLayout.Build(tune, w, Sp);
            layWidth = w;
            AutoScrollMinSize = new Size(0, lay == null ? 0 : (int)Math.Ceiling(lay.Height));
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (ClientSize.Width != layWidth && ClientSize.Width > 0) Relayout();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (lay == null) return;
            e.Graphics.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
            var clip = new RectangleF(-AutoScrollPosition.X, -AutoScrollPosition.Y, ClientSize.Width, ClientSize.Height);
            lay.Draw(e.Graphics, clip, Active, marks);
        }

        // ---------- selezione ----------

        void Changed()
        {
            Invalidate();
            var h = SelectionChanged;
            if (h != null) h();
        }

        public void ClearSelection()
        {
            marks.Selected = null;
            marks.Head = null;
            marks.Region = null;
            marks.CursorMeasure = -1;
            anchor = new Point(-1, -1);
            Changed();
        }

        public void Select(Elem el, NoteHead head)
        {
            int v = tune.Voices.IndexOf(el.Voice);
            if (v < 0) return;
            marks.Selected = el;
            marks.Head = el.Notes.Count > 1 ? head : null;
            marks.Region = new ScoreRegion { V0 = v, V1 = v, M0 = el.MeasureIndex, M1 = el.MeasureIndex };
            anchor = new Point(v, el.MeasureIndex);
            marks.CursorMeasure = el.MeasureIndex;
            marks.CursorTick = el.Start;
            Changed();
        }

        public void SelectRegion(ScoreRegion r, int cursorMeasure, int cursorTick)
        {
            marks.Selected = null;
            marks.Head = null;
            marks.Region = r;
            if (anchor.X < 0) anchor = new Point(r.V0, r.M0);
            marks.CursorMeasure = cursorMeasure;
            marks.CursorTick = cursorTick;
            Changed();
        }

        // La selezione espressa con gli indici, per ritrovarla quando il brano si rilegge dopo una modifica
        public class SavedSelection
        {
            public ScoreRegion Region;
            public int Cursor, Tick, ElemStart = -1, Head = -1;
        }

        public SavedSelection SaveSelection()
        {
            var s = new SavedSelection { Region = marks.Region, Cursor = marks.CursorMeasure, Tick = marks.CursorTick };
            if (marks.Selected != null)
            {
                s.ElemStart = marks.Selected.Start;
                if (marks.Head != null) s.Head = marks.Selected.Notes.IndexOf(marks.Head);
            }
            return s;
        }

        public void RestoreSelection(SavedSelection s)
        {
            if (s == null || tune == null || s.Region == null) return;
            int nm = tune.MeasureCount, nv = tune.Voices.Count;
            var r = s.Region;
            if (r.V0 >= nv || r.M0 >= nm) return;
            r = new ScoreRegion { V0 = r.V0, V1 = Math.Min(r.V1, nv - 1), M0 = r.M0, M1 = Math.Min(r.M1, nm - 1) };
            if (s.ElemStart >= 0 && r.M0 < tune.Voices[r.V0].Measures.Count)
            {
                var el = tune.Voices[r.V0].Measures[r.M0].Elems.FirstOrDefault(x => x.Start == s.ElemStart);
                if (el != null)
                {
                    Select(el, s.Head >= 0 && s.Head < el.Notes.Count ? el.Notes[s.Head] : null);
                    return;
                }
            }
            anchor = new Point(r.V0, r.M0);
            SelectRegion(r, s.Cursor < nm ? s.Cursor : r.M0, s.Cursor < nm ? s.Tick : 0);
        }

        // Frecce sinistra e destra: nota precedente o successiva; senza una nota, battuta precedente o successiva.
        // extend: allarga o restringe la sezione di una battuta.
        public Elem MoveSelection(int dir, bool extend)
        {
            if (tune == null || marks.Region == null) return null;
            var r = marks.Region;
            if (extend)
            {
                // si muove il lato opposto a quello da cui è partita la selezione
                int other = anchor.Y == r.M0 ? r.M1 : r.M0;
                other = Math.Max(0, Math.Min(tune.MeasureCount - 1, other + dir));
                int a = Math.Min(anchor.Y, other), b = Math.Max(anchor.Y, other);
                SelectRegion(new ScoreRegion { V0 = r.V0, V1 = r.V1, M0 = a, M1 = b }, a, 0);
                ShowMeasure(other);
                return null;
            }
            if (marks.Selected != null)
            {
                var seq = marks.Selected.Voice.Measures.SelectMany(m => m.Elems).Where(x => !x.Piece).ToList();
                int i = seq.IndexOf(marks.Selected);
                if (i < 0) i = seq.FindIndex(x => x.SrcStart == marks.Selected.SrcStart);
                i += dir;
                if (i < 0 || i >= seq.Count) return null;
                Select(seq[i], null);
                EnsureVisible(seq[i]);
                return seq[i];
            }
            int mi = dir > 0 ? r.M1 + 1 : r.M0 - 1;
            if (mi < 0 || mi >= tune.MeasureCount) return null;
            anchor = new Point(r.V0, mi);
            SelectRegion(new ScoreRegion { V0 = r.V0, V1 = r.V1, M0 = mi, M1 = mi }, mi, 0);
            ShowMeasure(mi);
            return null;
        }

        public void ShowMeasure(int mi)
        {
            foreach (var v in tune.Voices)
                if (mi < v.Measures.Count && v.Measures[mi].Elems.Count > 0) { EnsureVisible(v.Measures[mi].Elems[0]); return; }
        }

        PointF DocPoint(Point p) { return new PointF(p.X - AutoScrollPosition.X, p.Y - AutoScrollPosition.Y); }

        // Seleziona quello che c'è nel punto (nota o battuta). false = fuori dai pentagrammi
        bool SelectAt(PointF pt, bool extend)
        {
            int v, m;
            bool cell = lay.CellAt(pt, false, out v, out m);
            if (extend && cell && anchor.X >= 0)
            {
                var r = ScoreRegion.Of(anchor, new Point(v, m));
                SelectRegion(r, r.M0, 0);
                return true;
            }
            var el = lay.HitTest(pt);
            if (el != null) { Select(el, lay.HeadAt(el, pt)); return true; }
            if (cell)
            {
                anchor = new Point(v, m);
                SelectRegion(new ScoreRegion { V0 = v, V1 = v, M0 = m, M1 = m }, m, lay.TickAt(m, pt.X));
                return true;
            }
            ClearSelection();
            return false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (lay == null) return;
            var pt = DocPoint(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                // dentro la sezione selezionata si tiene la selezione, altrimenti si seleziona lì
                int v, m;
                bool inside = marks.Region != null && lay.CellAt(pt, false, out v, out m) && marks.Region.Contains(v, m);
                if (inside && marks.Selected != null) { var over = lay.HitTest(pt); inside = over == null || over == marks.Selected; }
                if (inside && marks.Region.Single && marks.Selected == null && lay.HitTest(pt) != null) inside = false;
                if (!inside && !SelectAt(pt, false)) return;
                var mr = MenuRequested;
                if (mr != null) mr(e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            bool hit = SelectAt(pt, (ModifierKeys & Keys.Shift) != 0);
            if (!hit) return;
            if (e.Clicks > 1)
            {
                drag = Drag.None;
                var pr = PlayRequested;
                if (pr != null) pr();
                return;
            }
            drag = Drag.Pending;
            dragFrom = e.Location;
            dragElem = marks.Selected;
            var h = ElemClicked;
            if (marks.Selected != null && h != null) h(marks.Selected);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (lay == null || drag == Drag.None) return;
            if (!Capture) { drag = Drag.None; marks.DragSteps = 0; Invalidate(); return; }   // il mouse se l'è preso qualcun altro
            int dx = e.X - dragFrom.X, dy = e.Y - dragFrom.Y;
            if (drag == Drag.Pending)
            {
                int th = (int)(5 * DpiScale);
                if (Math.Abs(dx) < th && Math.Abs(dy) < th) return;
                bool onNote = dragElem != null && dragElem == marks.Selected && !dragElem.IsRest;
                drag = onNote && Math.Abs(dy) >= Math.Abs(dx) ? Drag.Note : Drag.Area;
            }
            if (drag == Drag.Note)
            {
                int steps = (int)Math.Round(-dy / (Sp / 2));
                if (steps != marks.DragSteps) { marks.DragSteps = steps; Invalidate(); }
                return;
            }
            int v, m;
            if (anchor.X < 0 || !lay.CellAt(DocPoint(e.Location), true, out v, out m)) return;
            var r = ScoreRegion.Of(anchor, new Point(v, m));
            var o = marks.Region;
            if (marks.Selected == null && o != null && o.V0 == r.V0 && o.V1 == r.V1 && o.M0 == r.M0 && o.M1 == r.M1) return;
            // il cursore resta dove si è cliccato, se la selezione parte da lì
            bool keep = r.M0 == marks.CursorMeasure;
            SelectRegion(r, r.M0, keep ? marks.CursorTick : 0);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            var d = drag;
            int steps = marks.DragSteps;
            drag = Drag.None;
            marks.DragSteps = 0;
            if (d != Drag.Note) return;
            Invalidate();
            var h = NoteDragged;
            if (steps != 0 && h != null) h(steps);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) != 0) { Zoom *= e.Delta > 0 ? 1.1f : 1 / 1.1f; return; }
            base.OnMouseWheel(e);
        }

        // Scorre in modo che l'elemento sia visibile (durante la riproduzione)
        public void EnsureVisible(Elem el)
        {
            if (lay == null || el == null) return;
            RectangleF r;
            if (!lay.SystemRectOf(el, out r)) return;
            int top = -AutoScrollPosition.Y, h = ClientSize.Height;
            if (r.Top < top || r.Bottom > top + h)
                AutoScrollPosition = new Point(0, (int)Math.Max(0, r.Top - Sp * 2));
        }

        public static Bitmap Render(Tune t, int width, float sp)
        {
            var lay = ScoreLayout.Build(t, width, sp);
            var bmp = new Bitmap(width, Math.Max(10, (int)Math.Ceiling(lay.Height)));
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                lay.Draw(g, new RectangleF(0, 0, bmp.Width, bmp.Height), new HashSet<Elem>(), null);
            }
            return bmp;
        }

        // Frecce e tasti arrivano al pannello quando ha il fuoco
        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode) { case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: return true; }
            return base.IsInputKey(keyData);
        }
    }

    // Simboli musicali dal font Segoe UI Symbol, convertiti in tracciati e posizionati con i loro contorni reali
    static class Glyph
    {
        public const string GClef = "𝄞", FClef = "𝄢",
            QuarterRest = "𝄽", EighthRest = "𝄾", SixteenthRest = "𝄿", ThirtySecondRest = "𝅀",
            Sharp = "♯", Flat = "♭", Natural = "♮", DoubleSharp = "𝄪", DoubleFlat = "𝄫", QuarterNote = "♩";

        static readonly Dictionary<string, Tuple<GraphicsPath, RectangleF>> cache = new Dictionary<string, Tuple<GraphicsPath, RectangleF>>();
        static FontFamily family;

        static FontFamily Family
        {
            get
            {
                if (family == null)
                {
                    try { family = new FontFamily("Segoe UI Symbol"); } catch { family = FontFamily.GenericSansSerif; }
                }
                return family;
            }
        }

        static Tuple<GraphicsPath, RectangleF> Get(string s)
        {
            Tuple<GraphicsPath, RectangleF> r;
            if (cache.TryGetValue(s, out r)) return r;
            var p = new GraphicsPath();
            using (var sf = StringFormat.GenericTypographic) p.AddString(s, Family, 0, 100f, PointF.Empty, sf);
            r = Tuple.Create(p, p.GetBounds());
            cache[s] = r;
            return r;
        }

        // Disegna il simbolo alto "height" con l'angolo in alto a sinistra del contorno in (x, y); restituisce la larghezza
        public static float Draw(Graphics g, Brush b, string s, float x, float y, float height)
        {
            var gp = Get(s);
            if (gp.Item2.Height <= 0) return 0;
            float k = height / gp.Item2.Height;
            using (var path = (GraphicsPath)gp.Item1.Clone())
            using (var m = new Matrix())
            {
                m.Translate(x, y);
                m.Scale(k, k);
                m.Translate(-gp.Item2.X, -gp.Item2.Y);
                path.Transform(m);
                g.FillPath(b, path);
            }
            return gp.Item2.Width * k;
        }

        public static float Width(string s, float height)
        {
            var gp = Get(s);
            return gp.Item2.Height <= 0 ? 0 : gp.Item2.Width * height / gp.Item2.Height;
        }
    }

    class ScoreLayout
    {
        class Sys
        {
            public List<int> Measures = new List<int>();
            public List<float> MX = new List<float>(), MW = new List<float>();
            public float Y, Left, Right, HeaderW;
            public bool ShowMeter;
            public float Top, Bottom;
        }

        class MeasureCols
        {
            public List<int> Onsets = new List<int>();
            public List<float> Flex = new List<float>();   // larghezza "elastica" di ogni colonna
            public List<float> Pad = new List<float>();    // spazio fisso a sinistra (alterazioni)
            public float Prefix, Suffix, KeyW, MeterW;   // KeyW e MeterW: cambi di tonalità e di tempo, non servono a inizio riga
            public float Natural { get { return Prefix + Suffix + Flex.Sum() + Pad.Sum(); } }
        }

        Tune t;
        float sp, width, stride, lineW, headW;
        public float Height;
        float titleH, indent;
        float[] voff;     // distanza di ogni pentagramma dal primo del sistema (le voci con il testo hanno più spazio sotto)
        int[] verses;     // strofe del testo di ogni voce
        Graphics mg;      // solo per misurare le sillabe durante l'impaginazione
        readonly List<Sys> systems = new List<Sys>();
        readonly Dictionary<Elem, float> ex = new Dictionary<Elem, float>();
        readonly Dictionary<Elem, int> esys = new Dictionary<Elem, int>();
        readonly Dictionary<Elem, RectangleF> hit = new Dictionary<Elem, RectangleF>();
        readonly Dictionary<Elem, bool> stemUp = new Dictionary<Elem, bool>();
        readonly Dictionary<Elem, float> stemEnd = new Dictionary<Elem, float>();
        readonly HashSet<Elem> beamed = new HashSet<Elem>();
        readonly Dictionary<Elem, float> extTop = new Dictionary<Elem, float>(), extBot = new Dictionary<Elem, float>();   // ingombro con le articolazioni
        int[] endingOf;
        static readonly Color Accent = Color.FromArgb(124, 58, 237), SelColor = Color.FromArgb(37, 99, 235);
        NoteHead selHead;   // solo questa nota dell'accordo selezionato
        Dictionary<Elem, Color> colors;
        Dictionary<Elem, string> fingers;
        HashSet<Voice> fingersBelow = new HashSet<Voice>();

        // Dove comincia (in alto) la colonna di numeri della diteggiatura sopra una nota
        float FingerTop(Elem el, float top, int lines)
        {
            bool up;
            stemUp.TryGetValue(el, out up);
            float ny = el.Notes.Min(h => Y(top, P(el.Voice, h))) - (up ? sp * 3.5f : 0);
            return Math.Min(top - sp * 0.4f, ny - sp * 1.1f) - lines * sp * 1.2f;
        }
        Color Ink(Elem el) { Color c; return colors != null && colors.TryGetValue(el, out c) ? c : Color.Black; }

        public static ScoreLayout Build(Tune t, float widthPx, float sp)
        {
            var l = new ScoreLayout { t = t, sp = sp, width = Math.Max(widthPx, sp * 40) };
            l.Make();
            return l;
        }

        static int BottomStep(Clef c) { return c == Clef.Bass ? 18 : 30; }
        int P(Voice v, NoteHead h) { return h.Step - BottomStep(v.Clef); }

        void Make()
        {
            lineW = Math.Max(1f, sp * 0.11f);
            headW = sp * 1.18f;
            int nv = Math.Max(1, t.Voices.Count);
            stride = sp * 4 + sp * 7.5f;
            verses = t.Voices.Select(v => v.Measures.SelectMany(m => m.Elems).Select(e => e.Lyrics.Count).DefaultIfEmpty(0).Max()).ToArray();
            voff = new float[nv + 1];
            for (int v = 0; v < nv; v++) voff[v + 1] = voff[v] + stride + LyricsH(v);
            float margin = sp * 2.5f;
            titleH = sp * 2;
            if (!string.IsNullOrEmpty(t.Title)) titleH += sp * 4;
            if (!string.IsNullOrEmpty(t.Composer)) titleH += sp * 1.5f;
            titleH += sp * 3;   // spazio per l'indicazione di tempo e le sigle

            // Rientro per i nomi degli strumenti
            indent = 0;
            if (t.Voices.Count > 1 && t.Voices.Any(v => !string.IsNullOrEmpty(v.Name)))
                using (var bmp = new Bitmap(1, 1))
                using (var g = Graphics.FromImage(bmp))
                using (var f = new Font("Segoe UI", sp * 1.25f, GraphicsUnit.Pixel))
                    indent = Math.Min(width * 0.25f, t.Voices.Max(v => g.MeasureString(v.Name ?? "", f).Width) + sp * 1.5f);

            int n = t.MeasureCount;
            ComputeEndings(n);
            var cols = new List<MeasureCols>();
            using (var bmp = new Bitmap(1, 1))
            using (mg = Graphics.FromImage(bmp))
                for (int mi = 0; mi < n; mi++) cols.Add(Columns(mi));
            mg = null;

            float y = titleH + sp * 2;
            int i = 0;
            bool first = true;
            while (i < n || (first && n == 0))
            {
                var s = new Sys { Left = margin + (first ? indent : 0), Right = width - margin };
                var key = KeyAt(i);
                var rmi = RefMeasure(i);
                s.ShowMeter = first || (rmi != null && rmi.MeterChanged);
                s.HeaderW = sp * 3.8f + Math.Abs(key.Fifths) * sp * 1.05f + sp * 0.8f + (s.ShowMeter ? sp * 3f : 0);
                float avail = s.Right - s.Left - s.HeaderW;
                float used = 0;
                while (i < n)
                {
                    float w = cols[i].Natural - (s.Measures.Count == 0 ? cols[i].KeyW + cols[i].MeterW : 0);
                    if (s.Measures.Count > 0 && used + w > avail) break;
                    s.Measures.Add(i);
                    used += w;
                    i++;
                }
                // Distribuzione dello spazio: le colonne elastiche si allargano fino a riempire la riga
                float flex = s.Measures.Sum(m => cols[m].Flex.Sum());
                float fixedW = used - flex;
                bool last = i >= n;
                float k = flex > 0 ? (avail - fixedW) / flex : 1;
                if (last && used < avail * 0.7f) k = Math.Min(k, 1.15f);
                k = Math.Max(k, 0.6f);
                float x = s.Left + s.HeaderW;
                foreach (int mi in s.Measures)
                {
                    var c = cols[mi];
                    float mx = x;
                    bool firstInSys = s.Measures[0] == mi;
                    float cx = x + c.Prefix - (firstInSys ? c.KeyW + c.MeterW : 0);
                    var colX = new Dictionary<int, float>();
                    for (int j = 0; j < c.Onsets.Count; j++)
                    {
                        cx += c.Pad[j];
                        colX[c.Onsets[j]] = cx;
                        cx += c.Flex[j] * k;
                    }
                    cx += c.Suffix;
                    float mw = cx - mx;
                    s.MX.Add(mx); s.MW.Add(mw);
                    foreach (var v in t.Voices)
                    {
                        if (mi >= v.Measures.Count) continue;
                        var m = v.Measures[mi];
                        foreach (var el in m.Elems)
                        {
                            float px;
                            if (WholeBarRest(m, el)) px = mx + (mw - sp * 1.2f) / 2;
                            else if (!colX.TryGetValue(el.Start, out px)) px = mx + c.Prefix;
                            ex[el] = px;
                            esys[el] = systems.Count;
                        }
                    }
                    x = cx;
                }
                if (s.Measures.Count == 0) s.Right = s.Left + s.HeaderW + sp * 6;
                else s.Right = x;
                s.Y = y;
                s.Top = y - sp * 5;
                s.Bottom = y + voff[nv - 1] + sp * 4 + sp * 5 + LyricsH(nv - 1);
                systems.Add(s);
                y += voff[nv] + sp * 3;
                first = false;
                if (n == 0) break;
            }
            Height = y + sp * 2;
        }

        bool WholeBarRest(Measure m, Elem el)
        {
            return el.IsRest && (el.BarRest || (m.Elems.Count == 1 && el.Dur >= t.BarLength(m.MeterNum, m.MeterDen)));
        }

        KeySig KeyAt(int mi)
        {
            var v = t.Voices.FirstOrDefault();
            if (v == null || v.Measures.Count == 0) return t.Key;
            return v.Measures[Math.Min(mi, v.Measures.Count - 1)].Key ?? t.Key;
        }

        Measure RefMeasure(int mi)
        {
            foreach (var v in t.Voices) if (mi < v.Measures.Count) return v.Measures[mi];
            return null;
        }

        void ComputeEndings(int n)
        {
            endingOf = new int[n];
            int cur = 0;
            for (int i = 0; i < n; i++)
            {
                var m = RefMeasure(i);
                if (m == null) continue;
                if (m.Ending > 0) cur = m.Ending;
                else if (m.RepeatStart) cur = 0;
                endingOf[i] = cur;
                if (cur > 0 && (m.RepeatEnd || m.EndBar == "||" || m.EndBar == "|]")) cur = 0;
            }
        }

        static int AccCount(Elem e) { return e.Notes.Count(h => h.ShownAcc != 0); }

        MeasureCols Columns(int mi)
        {
            var c = new MeasureCols();
            var rm = RefMeasure(mi);
            c.Prefix = sp * 1.3f;
            if (rm != null && rm.RepeatStart) c.Prefix += sp * 1.4f;
            if (rm != null && mi > 0 && rm.KeyChanged) c.Prefix += c.KeyW = sp * (1.2f + Math.Abs(rm.Key.Fifths) * 1.05f + Math.Abs(KeyAt(mi - 1).Fifths) * 0.9f);
            if (rm != null && mi > 0 && rm.MeterChanged) c.Prefix += c.MeterW = sp * 3f;
            c.Suffix = sp * 0.6f + (rm != null && rm.RepeatEnd ? sp * 1.3f : 0);

            var elems = t.Voices.Where(v => mi < v.Measures.Count).SelectMany(v => v.Measures[mi].Elems.Where(e => !WholeBarRest(v.Measures[mi], e))).ToList();
            int len = t.Voices.Where(v => mi < v.Measures.Count).Select(v => v.Measures[mi].Length).DefaultIfEmpty(0).Max();
            c.Onsets = elems.Select(e => e.Start).Distinct().OrderBy(x => x).ToList();
            if (c.Onsets.Count == 0)
            {
                c.Flex.Add(sp * 6f); c.Pad.Add(0);
                c.Onsets.Add(0);
                return c;
            }
            for (int j = 0; j < c.Onsets.Count; j++)
            {
                int on = c.Onsets[j];
                int gap = (j + 1 < c.Onsets.Count ? c.Onsets[j + 1] : Math.Max(len, on + 1)) - on;
                var at = elems.Where(e => e.Start == on).ToList();
                float w = sp * (1.7f + 1.15f * (float)Math.Log(gap / 240.0 + 1, 2));
                float need = headW + sp * 0.8f + at.Select(e => e.Dots * sp * 0.6f + (HasSecond(e) ? headW : 0)).DefaultIfEmpty(0).Max();
                int acc = at.Select(AccCount).DefaultIfEmpty(0).Max();
                c.Pad.Add(acc > 0 ? sp * (1.1f + 0.9f * Math.Min(acc - 1, 2)) : 0);
                c.Flex.Add(Math.Max(w, Math.Max(need, LyricNeed(at))));
            }
            return c;
        }

        bool HasSecond(Elem e)
        {
            if (e.Notes.Count < 2) return false;
            var steps = e.Notes.Select(h => h.Step).OrderBy(x => x).ToList();
            for (int i = 1; i < steps.Count; i++) if (steps[i] - steps[i - 1] == 1) return true;
            return false;
        }

        // ---------- disegno ----------

        float StaffTop(Sys s, int v) { return s.Y + (voff != null && v >= 0 && v < voff.Length ? voff[v] : v * stride); }

        // ---------- testo cantato ----------

        const float VerseH = 2.3f;   // altezza di una riga di testo, in spazi del pentagramma
        float LyricsH(int v) { return verses != null && v >= 0 && v < verses.Length && verses[v] > 0 ? sp * (verses[v] * VerseH + 1.2f) : 0; }
        Font LyricFont() { return new Font("Georgia", sp * 1.45f, GraphicsUnit.Pixel); }

        float TextW(Graphics g, string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            return g.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic).Width;
        }

        // Spazio che serve alla colonna perché le sillabe non si tocchino
        float LyricNeed(List<Elem> at)
        {
            if (mg == null) return 0;
            float w = 0;
            using (var f = LyricFont())
                foreach (var e in at)
                    foreach (var ly in e.Lyrics)
                        if (ly != null && ly.Text.Length > 0) w = Math.Max(w, TextW(mg, ly.Text, f) + (ly.Hyphen ? sp * 1.6f : sp * 0.9f));
            return w;
        }

        // Sillabe della voce nella parte che cade in questo sistema, strofa per strofa
        void DrawLyrics(Graphics g, Sys s, Voice voice, int v, float top, HashSet<Elem> active)
        {
            if (verses == null || v >= verses.Length || verses[v] == 0 || s.Measures.Count == 0) return;
            int m0 = s.Measures[0], m1 = s.Measures[s.Measures.Count - 1];
            var els = MarkSpan.Flat(voice).Where(e => e.Lyrics.Count > 0).ToList();
            var inSys = els.Where(e => e.MeasureIndex >= m0 && e.MeasureIndex <= m1 && ex.ContainsKey(e)).ToList();
            if (inSys.Count == 0) return;
            // sotto le note più basse e sotto le dinamiche
            float baseY = top + sp * 5.3f;
            foreach (var mi in s.Measures)
            {
                if (mi >= voice.Measures.Count) continue;
                foreach (var e in voice.Measures[mi].Elems)
                {
                    float b;
                    if (extBot.TryGetValue(e, out b) || (hit.ContainsKey(e) && (b = hit[e].Bottom) > 0)) baseY = Math.Max(baseY, b + sp * 0.8f);
                    if (!string.IsNullOrEmpty(e.Dyn))
                    {
                        // la dinamica sta sotto la nota (vedi DrawAnnotations): il testo va sotto la dinamica
                        float hb = extBot.ContainsKey(e) ? extBot[e] : hit.ContainsKey(e) ? hit[e].Bottom : top + sp * 4;
                        baseY = Math.Max(baseY, Math.Max(top + sp * 5f, hb + sp * 0.3f) + sp * 2.3f);
                    }
                }
            }
            baseY = Math.Min(baseY, top + sp * 9f);
            var sf = StringFormat.GenericTypographic;
            using (var f = LyricFont())
            using (var accent = new SolidBrush(Accent))
            using (var pen = new Pen(Color.Black, Math.Max(1f, lineW)))
                for (int k = 0; k < verses[v]; k++)
                {
                    float y = baseY + k * sp * VerseH;
                    var list = els.Where(e => k < e.Lyrics.Count && e.Lyrics[k] != null).ToList();
                    for (int i = 0; i < list.Count; i++)
                    {
                        var e = list[i];
                        if (e.MeasureIndex < m0 || e.MeasureIndex > m1 || !ex.ContainsKey(e)) continue;
                        var ly = e.Lyrics[k];
                        float cx = ex[e] + headW / 2, w = TextW(g, ly.Text, f);
                        float x0 = cx - w / 2, x1 = cx + w / 2;
                        if (ly.Text.Length > 0) g.DrawString(ly.Text, f, active.Contains(e) ? accent : Brushes.Black, x0, y, sf);
                        float mid = y + sp * 0.85f;
                        if (ly.Hyphen)
                        {
                            var next = i + 1 < list.Count ? list[i + 1] : null;
                            float nx;
                            if (next != null && ex.ContainsKey(next) && next.MeasureIndex <= m1)
                            {
                                var nl = next.Lyrics[k];
                                nx = ex[next] + headW / 2 - TextW(g, nl.Text, f) / 2;
                            }
                            else nx = Math.Min(s.Right, x1 + sp * 2.4f);
                            if (nx - x1 > sp * 0.5f)
                            {
                                float hx = (x1 + nx) / 2, hw = Math.Min(sp * 0.7f, (nx - x1) * 0.5f);
                                g.DrawLine(pen, hx - hw / 2, mid, hx + hw / 2, mid);
                            }
                        }
                        if (ly.ExtendTo != null && !ly.Hyphen)
                        {
                            float endX = ex.ContainsKey(ly.ExtendTo) && ly.ExtendTo.MeasureIndex <= m1 ? ex[ly.ExtendTo] + headW : s.Right - sp * 0.5f;
                            float ly0 = y + sp * 1.35f;
                            if (endX > x1 + sp * 0.4f) g.DrawLine(pen, x1 + sp * 0.2f, ly0, endX, ly0);
                        }
                    }
                }
        }
        float Y(float staffTop, float p) { return staffTop + sp * 4 - p * sp / 2; }

        RectangleF Bounds(Sys s) { return new RectangleF(0, s.Top, width, s.Bottom - s.Top); }

        public bool SystemRectOf(Elem el, out RectangleF r)
        {
            int si;
            r = RectangleF.Empty;
            if (!esys.TryGetValue(el, out si)) return false;
            r = Bounds(systems[si]);
            return true;
        }

        public Elem HitTest(PointF p)
        {
            Elem best = null;
            float bd = float.MaxValue;
            foreach (var kv in hit)
            {
                var r = kv.Value;
                r.Inflate(sp * 0.4f, sp * 0.4f);
                if (!r.Contains(p)) continue;
                float d = Math.Abs(p.X - (r.Left + r.Width / 2));
                if (d < bd) { bd = d; best = kv.Key; }
            }
            return best;
        }

        // Cella (voce, battuta) sotto il punto. nearest: la più vicina, anche fuori dai pentagrammi (mentre si trascina)
        public bool CellAt(PointF p, bool nearest, out int voice, out int measure)
        {
            voice = measure = -1;
            if (t.Voices.Count == 0 || systems.Count == 0) return false;
            Sys s = null;
            float bd = float.MaxValue;
            foreach (var q in systems)
            {
                float top = StaffTop(q, 0) - sp * 4, bottom = StaffTop(q, t.Voices.Count - 1) + sp * 8;
                float d = p.Y < top ? top - p.Y : p.Y > bottom ? p.Y - bottom : 0;
                if (d < bd) { bd = d; s = q; }
            }
            if (s == null || s.Measures.Count == 0 || (!nearest && bd > 0)) return false;
            int k = -1;
            for (int i = 0; i < s.Measures.Count; i++) if (p.X >= s.MX[i] && p.X < s.MX[i] + s.MW[i]) k = i;
            if (k < 0)
            {
                // l'intestazione (chiave, armatura) vale come la prima battuta della riga
                if (!nearest && (p.X < s.Left || p.X > s.Right)) return false;
                k = p.X < s.MX[0] ? 0 : s.Measures.Count - 1;
            }
            measure = s.Measures[k];
            float by = float.MaxValue;
            for (int v = 0; v < t.Voices.Count; v++)
            {
                float d = Math.Abs(p.Y - (StaffTop(s, v) + sp * 2));
                if (d < by) { by = d; voice = v; }
            }
            return true;
        }

        // Tick della colonna di note più vicina alla x, nella battuta
        public int TickAt(int measure, float x)
        {
            int best = 0;
            float bd = float.MaxValue;
            foreach (var kv in Columns_(measure))
            {
                float d = Math.Abs(kv.Value + headW / 2 - x);
                if (d < bd) { bd = d; best = kv.Key; }
            }
            return best;
        }

        // Colonne disegnate della battuta: tick -> x
        Dictionary<int, float> Columns_(int measure)
        {
            var res = new Dictionary<int, float>();
            foreach (var v in t.Voices)
            {
                if (measure < 0 || measure >= v.Measures.Count) continue;
                var m = v.Measures[measure];
                foreach (var el in m.Elems)
                {
                    float x;
                    if (!WholeBarRest(m, el) && ex.TryGetValue(el, out x)) res[el.Start] = x;
                }
            }
            return res;
        }

        // La nota dell'accordo sotto il punto, o null (sul gambo: tutto l'accordo)
        public NoteHead HeadAt(Elem el, PointF p)
        {
            int si, v = t.Voices.IndexOf(el.Voice);
            if (el.Notes.Count < 2 || v < 0 || !esys.TryGetValue(el, out si)) return null;
            float top = StaffTop(systems[si], v);
            NoteHead best = null;
            float bd = sp * 0.6f;
            foreach (var h in el.Notes)
            {
                float d = Math.Abs(Y(top, P(el.Voice, h)) - p.Y);
                if (d < bd) { bd = d; best = h; }
            }
            return best;
        }

        // Sfondo della sezione selezionata
        // Numeri della diteggiatura: sopra la nota più alta (oltre il gambo e il pentagramma), o sotto la più bassa
        void DrawFingers(Graphics g, ScoreMarks mk, RectangleF clip)
        {
            if (mk.Fingers.Count == 0) return;
            bool names = mk.FingersAreNames;
            float lh = sp * (names ? 1.05f : 1.2f);
            using (var f = new Font("Segoe UI", sp * (names ? 1.05f : 1.25f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var br = new SolidBrush(names ? Color.FromArgb(21, 128, 61) : Color.FromArgb(37, 99, 235)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                foreach (var kv in mk.Fingers)
                {
                    var el = kv.Key;
                    float x;
                    int si;
                    if (el.IsRest || kv.Value.Length == 0 || !ex.TryGetValue(el, out x) || !esys.TryGetValue(el, out si) || si >= systems.Count) continue;
                    int v = t.Voices.IndexOf(el.Voice);
                    if (v < 0) continue;
                    var s = systems[si];
                    float top = StaffTop(s, v), cx = x + headW / 2;
                    var lines = kv.Value.Split('\n');
                    bool below = mk.FingersBelow.Contains(el.Voice), up;
                    stemUp.TryGetValue(el, out up);
                    float y0;
                    if (!below) y0 = FingerTop(el, top, lines.Length);
                    else
                    {
                        float ny = el.Notes.Max(h => Y(top, P(el.Voice, h))) + (up ? 0 : sp * 3.5f);
                        y0 = Math.Max(top + sp * 4.4f, ny + sp * 1.1f);
                    }
                    if (y0 > clip.Bottom || y0 + lines.Length * lh < clip.Top) continue;
                    float hw = names ? sp * 3 : sp * 2;   // "Sol♯" è più largo di un numero
                    for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], f, br, new RectangleF(cx - hw, y0 + i * lh, hw * 2, lh + sp * 0.4f), sf);
                }
        }

        void DrawBarMap(Graphics g, ScoreMarks mk)
        {
            if (mk.BarColors.Count == 0 || mk.BarVoices.Count == 0) return;
            using (var f = new Font("Segoe UI", sp * 1.35f, FontStyle.Bold, GraphicsUnit.Pixel))
                foreach (var s in systems)
                    for (int k = 0; k < s.Measures.Count; k++)
                    {
                        Color c;
                        int mi = s.Measures[k];
                        if (!mk.BarColors.TryGetValue(mi, out c)) continue;
                        float x0 = s.MX[k] + sp * 0.15f, w = s.MW[k] - sp * 0.3f;
                        bool first = true;
                        foreach (int v in mk.BarVoices.OrderBy(x => x))
                        {
                            if (v < 0 || v >= t.Voices.Count) continue;
                            float y0 = StaffTop(s, v) - sp * 1.2f, y1 = StaffTop(s, v) + sp * 5.2f;
                            using (var b = new SolidBrush(c)) g.FillRectangle(b, x0, y0, w, y1 - y0);
                            string label;
                            if (first && mk.BarLabels.TryGetValue(mi, out label) && label.Length > 0)
                                using (var tb = new SolidBrush(Color.FromArgb(230, c.R, c.G, c.B)))
                                using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                                    g.DrawString(label, f, tb, new RectangleF(x0, y0 - sp * 1.9f, w - sp * 0.2f, sp * 2f), sf);
                            first = false;
                        }
                    }
        }

        void DrawRegion(Graphics g, ScoreMarks mk)
        {
            var r = mk.Region;
            if (r == null || r.V0 >= t.Voices.Count) return;
            int v1 = Math.Min(r.V1, t.Voices.Count - 1);
            using (var fill = new SolidBrush(Color.FromArgb(mk.Selected != null ? 14 : 34, SelColor)))
            using (var pen = new Pen(Color.FromArgb(mk.Selected != null ? 50 : 130, SelColor), lineW))
                foreach (var s in systems)
                {
                    float x0 = float.MaxValue, x1 = 0;
                    for (int k = 0; k < s.Measures.Count; k++)
                        if (s.Measures[k] >= r.M0 && s.Measures[k] <= r.M1) { x0 = Math.Min(x0, s.MX[k]); x1 = Math.Max(x1, s.MX[k] + s.MW[k]); }
                    if (x1 <= x0) continue;
                    float y0 = StaffTop(s, r.V0) - sp * 1.6f, y1 = StaffTop(s, v1) + sp * 5.6f;
                    g.FillRectangle(fill, x0, y0, x1 - x0, y1 - y0);
                    g.DrawRectangle(pen, x0, y0, x1 - x0, y1 - y0);
                }
        }

        // Cursore da cui parte la riproduzione
        void DrawCursor(Graphics g, ScoreMarks mk)
        {
            if (mk.CursorMeasure < 0) return;
            foreach (var s in systems)
            {
                int k = s.Measures.IndexOf(mk.CursorMeasure);
                if (k < 0) continue;
                var cols = Columns_(mk.CursorMeasure);
                float x;
                if (!cols.TryGetValue(mk.CursorTick, out x)) x = cols.Count > 0 && mk.CursorTick == 0 ? cols.OrderBy(c => c.Key).First().Value : s.MX[k] + sp * 1.3f;
                x -= sp * 0.55f;
                float y0 = StaffTop(s, 0) - sp * 1.9f, y1 = StaffTop(s, Math.Max(0, t.Voices.Count - 1)) + sp * 5.2f;
                using (var pen = new Pen(Color.FromArgb(150, Accent), Math.Max(1.5f, lineW * 1.6f))) g.DrawLine(pen, x, y0, x, y1);
                using (var b = new SolidBrush(Accent))
                    g.FillPolygon(b, new[] { new PointF(x - sp * 0.6f, y0 - sp * 0.9f), new PointF(x + sp * 0.6f, y0 - sp * 0.9f), new PointF(x, y0 + sp * 0.1f) });
            }
        }

        // Dove finirà la nota che si sta trascinando
        void DrawDrag(Graphics g, ScoreMarks mk)
        {
            int si;
            var el = mk.Selected;
            if (mk.DragSteps == 0 || el == null || el.IsRest || !esys.TryGetValue(el, out si)) return;
            int v = t.Voices.IndexOf(el.Voice);
            if (v < 0) return;
            float top = StaffTop(systems[si], v), x = ex[el];
            using (var b = new SolidBrush(Color.FromArgb(190, SelColor)))
            using (var pen = new Pen(Color.FromArgb(190, SelColor), lineW))
            using (var f = new Font("Segoe UI Semibold", sp * 1.5f, GraphicsUnit.Pixel))
                foreach (var h in el.Notes)
                {
                    if (mk.Head != null && h != mk.Head) continue;
                    int p = P(el.Voice, h) + mk.DragSteps;
                    for (int q = -2; q >= p; q -= 2) g.DrawLine(pen, x - sp * 0.4f, Y(top, q), x + headW + sp * 0.4f, Y(top, q));
                    for (int q = 10; q <= p; q += 2) g.DrawLine(pen, x - sp * 0.4f, Y(top, q), x + headW + sp * 0.4f, Y(top, q));
                    DrawHead(g, b, x, Y(top, p), headW, false);
                    if (!el.Voice.Drums) g.DrawString(Pitch.LetterName(h.Step + mk.DragSteps), f, b, x - sp * 0.6f, Math.Min(Y(top, p), top) - sp * 3.2f);
                }
        }

        // Impaginazione: intervalli verticali [inizio, fine) di ogni pagina, spezzando solo tra un sistema e l'altro
        public List<Tuple<float, float>> PageRanges(float pageHeight)
        {
            var res = new List<Tuple<float, float>>();
            float start = 0, end = 0;
            int onPage = 0;
            foreach (var s in systems)
            {
                float top = s.Top - sp * 1.5f, bottom = s.Bottom;
                if (onPage > 0 && bottom - start > pageHeight)
                {
                    res.Add(Tuple.Create(start, end));
                    start = top;
                    onPage = 0;
                }
                end = bottom;
                onPage++;
            }
            if (onPage > 0 || res.Count == 0) res.Add(Tuple.Create(start, Math.Max(end, Math.Min(Height, start + pageHeight))));
            return res;
        }

        // Disegna solo la fascia [top, bottom) con l'origine spostata in alto (per le pagine)
        public void DrawRange(Graphics g, float top, float bottom)
        {
            var state = g.Save();
            g.TranslateTransform(0, -top);
            g.IntersectClip(new RectangleF(-sp * 4, top, width + sp * 8, bottom - top));
            Draw(g, new RectangleF(0, top, width, bottom - top), new HashSet<Elem>(), null);
            g.Restore(state);
        }

        public void Draw(Graphics g, RectangleF clip, HashSet<Elem> active, ScoreMarks mk)
        {
            var selected = mk != null ? mk.Selected : null;
            selHead = mk != null ? mk.Head : null;
            colors = mk != null ? mk.Colors : null;
            fingers = mk != null && mk.Fingers.Count > 0 ? mk.Fingers : null;
            fingersBelow = mk != null ? mk.FingersBelow : new HashSet<Voice>();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            hit.Clear();
            if (mk != null) { DrawBarMap(g, mk); DrawRegion(g, mk); }
            DrawTitle(g);
            for (int si = 0; si < systems.Count; si++)
            {
                var s = systems[si];
                var b = Bounds(s);
                b.Inflate(0, sp * 3);
                if (!b.IntersectsWith(clip)) continue;
                DrawSystem(g, si, s, active, selected);
            }
            if (mk != null) { DrawFingers(g, mk, clip); DrawCursor(g, mk); DrawDrag(g, mk); }
        }

        void DrawTitle(Graphics g)
        {
            float y = sp * 2;
            if (!string.IsNullOrEmpty(t.Title))
                using (var f = new Font("Georgia", sp * 2.6f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                {
                    g.DrawString(t.Title, f, Brushes.Black, new RectangleF(0, y, width, sp * 4), sf);
                    y += sp * 4;
                }
            if (!string.IsNullOrEmpty(t.Composer))
                using (var f = new Font("Georgia", sp * 1.35f, FontStyle.Italic, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                    g.DrawString(t.Composer, f, Brushes.Black, new RectangleF(0, y, width - sp * 2.5f, sp * 2), sf);
            // Indicazione di tempo sopra il primo pentagramma
            if (systems.Count > 0)
            {
                var s = systems[0];
                float ty = StaffTop(s, 0) - sp * 5.2f;
                float x = s.Left;
                Glyph.Draw(g, Brushes.Black, Glyph.QuarterNote, x, ty, sp * 2.4f);
                using (var f = new Font("Segoe UI", sp * 1.4f, FontStyle.Bold, GraphicsUnit.Pixel))
                    g.DrawString("= " + t.Tempo, f, Brushes.Black, x + sp * 1.3f, ty + sp * 0.6f);
            }
        }

        void DrawSystem(Graphics g, int si, Sys s, HashSet<Elem> active, Elem selected)
        {
            int nv = Math.Max(1, t.Voices.Count);
            float top0 = StaffTop(s, 0), bottomN = StaffTop(s, nv - 1) + sp * 4;
            using (var pen = new Pen(Color.Black, lineW))
            {
                for (int v = 0; v < nv; v++)
                {
                    float top = StaffTop(s, v);
                    for (int k = 0; k < 5; k++) g.DrawLine(pen, s.Left, top + k * sp, s.Right, top + k * sp);
                }
                // Linea iniziale e graffa quadra che unisce i pentagrammi
                g.DrawLine(pen, s.Left, top0, s.Left, bottomN);
                if (nv > 1)
                    using (var thick = new Pen(Color.Black, sp * 0.45f))
                        g.DrawLine(thick, s.Left - sp * 0.7f, top0 - sp * 0.3f, s.Left - sp * 0.7f, bottomN + sp * 0.3f);
            }
            // Nomi degli strumenti sul primo sistema
            if (si == 0 && indent > 0)
                using (var f = new Font("Segoe UI", sp * 1.25f, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    for (int v = 0; v < nv; v++)
                        g.DrawString(t.Voices[v].Name ?? "", f, Brushes.Black, new RectangleF(0, StaffTop(s, v), s.Left - sp * 1.4f, sp * 4), sf);
            // Numero della prima battuta del sistema
            if (si > 0 && s.Measures.Count > 0)
                using (var f = new Font("Segoe UI", sp * 1.1f, FontStyle.Italic, GraphicsUnit.Pixel))
                    g.DrawString((s.Measures[0] + 1).ToString(), f, Brushes.DimGray, s.Left, top0 - sp * 2.6f);

            // Intestazione: chiave, armatura, tempo
            int mi0 = s.Measures.Count > 0 ? s.Measures[0] : 0;
            var key = KeyAt(mi0);
            var rm0 = RefMeasure(mi0);
            for (int v = 0; v < nv; v++)
            {
                var voice = t.Voices.Count > 0 ? t.Voices[v] : null;
                float top = StaffTop(s, v);
                var clef = voice != null ? voice.Clef : Clef.Treble;
                float x = s.Left + sp * 0.6f;
                DrawClef(g, clef, x, top);
                x = s.Left + sp * 3.8f;
                if (!(voice != null && voice.Drums)) DrawKey(g, key, clef, x, top, Brushes.Black);
                x += Math.Abs(key.Fifths) * sp * 1.05f + sp * 0.8f;
                if (s.ShowMeter && rm0 != null) DrawMeter(g, rm0, x, top);
                else if (s.ShowMeter) DrawMeter(g, new Measure { MeterNum = t.MeterNum, MeterDen = t.MeterDen, MeterSym = t.MeterSym }, x, top);
            }

            // Battute
            for (int k = 0; k < s.Measures.Count; k++)
            {
                int mi = s.Measures[k];
                float mx = s.MX[k], mw = s.MW[k];
                var rm = RefMeasure(mi);
                float px = mx + sp * 0.3f;
                if (rm != null && rm.RepeatStart) { DrawRepeatStart(g, s, px); px += sp * 1.4f; }
                if (rm != null && mi > 0 && rm.KeyChanged && k > 0)
                {
                    var prevKey = KeyAt(mi - 1);
                    for (int v = 0; v < nv; v++)
                    {
                        var voice = t.Voices[v];
                        if (voice.Drums) continue;
                        float x2 = px;
                        // bequadri per le alterazioni che spariscono
                        if (prevKey.Fifths != 0 && Math.Sign(prevKey.Fifths) != Math.Sign(rm.Key.Fifths) || Math.Abs(rm.Key.Fifths) < Math.Abs(prevKey.Fifths))
                            x2 = DrawCancel(g, prevKey, rm.Key, voice.Clef, x2, StaffTop(s, v));
                        DrawKey(g, rm.Key, voice.Clef, x2, StaffTop(s, v), Brushes.Black);
                    }
                    px += sp * (1.2f + Math.Abs(rm.Key.Fifths) * 1.05f + Math.Abs(prevKey.Fifths) * 0.9f);
                }
                if (rm != null && mi > 0 && rm.MeterChanged && k > 0)
                    for (int v = 0; v < nv; v++) DrawMeter(g, rm, px, StaffTop(s, v));
                DrawBar(g, s, mx + mw, rm, k == s.Measures.Count - 1);
                DrawEnding(g, s, k, mi);
            }

            // Elementi, voce per voce
            for (int v = 0; v < t.Voices.Count; v++)
            {
                var voice = t.Voices[v];
                float top = StaffTop(s, v);
                foreach (int mi in s.Measures)
                {
                    if (mi >= voice.Measures.Count) continue;
                    var m = voice.Measures[mi];
                    var groups = BeamGroups(m);
                    var inGroup = new Dictionary<Elem, List<Elem>>();
                    foreach (var gr in groups) foreach (var e in gr) inGroup[e] = gr;
                    var drawnGroups = new HashSet<List<Elem>>();
                    foreach (var el in m.Elems)
                    {
                        Color col = active.Contains(el) ? Accent : el == selected ? SelColor : Ink(el);
                        List<Elem> gr;
                        if (inGroup.TryGetValue(el, out gr))
                        {
                            if (drawnGroups.Add(gr)) DrawBeamGroup(g, gr, voice, top, active, selected);
                            continue;
                        }
                        if (el.IsRest) DrawRest(g, el, m, top, col);
                        else DrawChord(g, el, voice, top, col, null, 0);
                    }
                    DrawTuplets(g, m, voice, top);
                    DrawAnnotations(g, m, voice, top, active, selected);
                }
                DrawTies(g, si, s, voice, top);
                DrawSpans(g, si, s, voice, top);
                DrawLyrics(g, s, voice, v, top, active);
            }
        }

        void DrawClef(Graphics g, Clef clef, float x, float top)
        {
            if (clef == Clef.Bass) Glyph.Draw(g, Brushes.Black, Glyph.FClef, x, top - sp * 0.05f, sp * 3.35f);
            else if (clef == Clef.Perc)
            {
                g.FillRectangle(Brushes.Black, x + sp * 0.5f, top + sp, sp * 0.45f, sp * 2);
                g.FillRectangle(Brushes.Black, x + sp * 1.3f, top + sp, sp * 0.45f, sp * 2);
            }
            else Glyph.Draw(g, Brushes.Black, Glyph.GClef, x, top - sp * 1.6f, sp * 7.0f);
        }

        static readonly int[] SharpPos = { 8, 5, 9, 6, 3, 7, 4 }, FlatPos = { 4, 7, 3, 6, 2, 5, 1 };

        void DrawKey(Graphics g, KeySig key, Clef clef, float x, float top, Brush b)
        {
            int shift = clef == Clef.Bass ? -2 : 0;
            for (int i = 0; i < Math.Abs(key.Fifths); i++)
            {
                int p = (key.Fifths > 0 ? SharpPos[i] : FlatPos[i]) + shift;
                DrawAcc(g, b, key.Fifths > 0 ? 1 : -1, x + i * sp * 1.05f, Y(top, p));
            }
        }

        // Bequadri per le alterazioni della vecchia armatura che non ci sono più
        float DrawCancel(Graphics g, KeySig from, KeySig to, Clef clef, float x, float top)
        {
            int shift = clef == Clef.Bass ? -2 : 0;
            int keep = Math.Sign(from.Fifths) == Math.Sign(to.Fifths) ? Math.Abs(to.Fifths) : 0;
            for (int i = keep; i < Math.Abs(from.Fifths); i++)
            {
                int p = (from.Fifths > 0 ? SharpPos[i] : FlatPos[i]) + shift;
                DrawAcc(g, Brushes.Black, 3, x, Y(top, p));
                x += sp * 0.9f;
            }
            return x + sp * 0.3f;
        }

        // Alterazione con il centro (per il bemolle: la pancia) all'altezza y; x = bordo sinistro
        void DrawAcc(Graphics g, Brush b, int acc, float x, float y)
        {
            switch (acc)
            {
                case 1: Glyph.Draw(g, b, Glyph.Sharp, x, y - sp * 1.35f, sp * 2.7f); break;
                case -1: Glyph.Draw(g, b, Glyph.Flat, x, y - sp * 1.75f, sp * 2.35f); break;
                case 3: Glyph.Draw(g, b, Glyph.Natural, x, y - sp * 1.35f, sp * 2.7f); break;
                case 2: Glyph.Draw(g, b, Glyph.DoubleSharp, x, y - sp * 0.5f, sp * 1.0f); break;
                case -2: Glyph.Draw(g, b, Glyph.DoubleFlat, x - sp * 0.5f, y - sp * 1.75f, sp * 2.35f); break;
            }
        }

        void DrawMeter(Graphics g, Measure m, float x, float top)
        {
            using (var f = new Font("Times New Roman", sp * 2.9f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                if (m.MeterSym == "C" || m.MeterSym == "C|")
                {
                    DrawCentered(g, "C", f, x + sp * 1.1f, top + sp * 2, sp * 2.1f);
                    if (m.MeterSym == "C|") using (var p = new Pen(Color.Black, lineW * 1.6f)) g.DrawLine(p, x + sp * 1.1f, top - sp * 0.5f, x + sp * 1.1f, top + sp * 4.5f);
                    return;
                }
                DrawCentered(g, m.MeterNum.ToString(), f, x + sp * 1.1f, top + sp, sp * 2);
                DrawCentered(g, m.MeterDen.ToString(), f, x + sp * 1.1f, top + sp * 3, sp * 2);
            }
        }

        // Testo con il contorno reale centrato in (cx, cy) e alto h
        void DrawCentered(Graphics g, string s, Font f, float cx, float cy, float h)
        {
            using (var path = new GraphicsPath())
            using (var sf = StringFormat.GenericTypographic)
            {
                path.AddString(s, f.FontFamily, (int)f.Style, 100f, PointF.Empty, sf);
                var b = path.GetBounds();
                if (b.Height <= 0) return;
                float k = h / b.Height;
                using (var m = new Matrix())
                {
                    m.Translate(cx - b.Width * k / 2, cy - h / 2);
                    m.Scale(k, k);
                    m.Translate(-b.X, -b.Y);
                    path.Transform(m);
                }
                g.FillPath(Brushes.Black, path);
            }
        }

        void DrawBar(Graphics g, Sys s, float x, Measure m, bool lastInSystem)
        {
            int nv = Math.Max(1, t.Voices.Count);
            float y0 = StaffTop(s, 0), y1 = StaffTop(s, nv - 1) + sp * 4;
            string bar = m == null ? "|" : m.EndBar;
            using (var thin = new Pen(Color.Black, lineW * 1.3f))
            using (var thick = new Pen(Color.Black, sp * 0.5f))
            {
                if (bar == "|]" || bar == ":|")
                {
                    g.DrawLine(thick, x - sp * 0.25f, y0, x - sp * 0.25f, y1);
                    g.DrawLine(thin, x - sp * 0.9f, y0, x - sp * 0.9f, y1);
                    if (bar == ":|")
                        for (int v = 0; v < nv; v++) RepeatDots(g, x - sp * 1.6f, StaffTop(s, v));
                }
                else if (bar == "||")
                {
                    g.DrawLine(thin, x, y0, x, y1);
                    g.DrawLine(thin, x - sp * 0.6f, y0, x - sp * 0.6f, y1);
                }
                else g.DrawLine(thin, x, y0, x, y1);
            }
        }

        void DrawRepeatStart(Graphics g, Sys s, float x)
        {
            int nv = Math.Max(1, t.Voices.Count);
            float y0 = StaffTop(s, 0), y1 = StaffTop(s, nv - 1) + sp * 4;
            using (var thin = new Pen(Color.Black, lineW * 1.3f))
            using (var thick = new Pen(Color.Black, sp * 0.5f))
            {
                g.DrawLine(thick, x + sp * 0.25f, y0, x + sp * 0.25f, y1);
                g.DrawLine(thin, x + sp * 0.9f, y0, x + sp * 0.9f, y1);
            }
            for (int v = 0; v < nv; v++) RepeatDots(g, x + sp * 1.25f, StaffTop(s, v));
        }

        void RepeatDots(Graphics g, float x, float top)
        {
            float r = sp * 0.24f;
            g.FillEllipse(Brushes.Black, x, Y(top, 5) - r, r * 2, r * 2);
            g.FillEllipse(Brushes.Black, x, Y(top, 3) - r, r * 2, r * 2);
        }

        void DrawEnding(Graphics g, Sys s, int k, int mi)
        {
            if (endingOf == null || mi >= endingOf.Length || endingOf[mi] == 0) return;
            float top = StaffTop(s, 0) - sp * 3.2f;
            float x0 = s.MX[k] + sp * 0.2f, x1 = s.MX[k] + s.MW[k] - sp * 0.4f;
            bool starts = mi == 0 || endingOf[mi - 1] != endingOf[mi] || RefMeasure(mi).Ending > 0;
            bool ends = mi == endingOf.Length - 1 || endingOf[mi + 1] != endingOf[mi] || (RefMeasure(mi + 1) != null && RefMeasure(mi + 1).Ending > 0);
            using (var p = new Pen(Color.Black, lineW * 1.2f))
            {
                g.DrawLine(p, x0, top, x1, top);
                if (starts)
                {
                    g.DrawLine(p, x0, top, x0, top + sp * 2);
                    using (var f = new Font("Segoe UI", sp * 1.2f, FontStyle.Bold, GraphicsUnit.Pixel))
                        g.DrawString(endingOf[mi] + ".", f, Brushes.Black, x0 + sp * 0.3f, top + sp * 0.15f);
                }
                if (ends && RefMeasure(mi) != null && RefMeasure(mi).RepeatEnd) g.DrawLine(p, x1, top, x1, top + sp * 2);
            }
        }

        void DrawRest(Graphics g, Elem el, Measure m, float top, Color col)
        {
            float x = ex[el];
            hit[el] = new RectangleF(x - sp * 0.2f, top + sp, sp * 1.6f, sp * 2);
            if (el.Invisible) return;
            using (var b = new SolidBrush(col))
            {
                int bas = WholeBarRest(m, el) ? 1920 : el.Base;
                float w = sp * 1.2f;
                switch (bas)
                {
                    case 1920: g.FillRectangle(b, x, Y(top, 6), w, sp * 0.5f); break;
                    case 960: g.FillRectangle(b, x, Y(top, 4) - sp * 0.5f, w, sp * 0.5f); break;
                    case 480: Glyph.Draw(g, b, Glyph.QuarterRest, x + sp * 0.1f, Y(top, 4) - sp * 1.5f, sp * 3f); break;
                    case 240: Glyph.Draw(g, b, Glyph.EighthRest, x + sp * 0.1f, Y(top, 5.6f), sp * 2f); break;
                    case 120: Glyph.Draw(g, b, Glyph.SixteenthRest, x, Y(top, 5.6f), sp * 3f); break;
                    default: Glyph.Draw(g, b, Glyph.ThirtySecondRest, x, Y(top, 7.6f), sp * 4f); break;
                }
                if (bas != 1920 || !WholeBarRest(m, el))
                    for (int d = 0; d < el.Dots; d++)
                        g.FillEllipse(b, x + sp * (1.6f + d * 0.6f), Y(top, 5) - sp * 0.2f, sp * 0.4f, sp * 0.4f);
            }
        }

        static readonly HashSet<int> Cymbals = new HashSet<int> { 42, 44, 46, 49, 51, 52, 53, 55, 57, 59 };

        // Nota o accordo. beamY: se non è null, il gambo arriva alla travatura (y alla x del gambo)
        void DrawChord(Graphics g, Elem el, Voice voice, float top, Color col, Func<float, float> beamY, int forceDir)
        {
            float x = ex[el];
            var heads = el.Notes.Select(h => new { h, p = P(voice, h) }).OrderBy(a => a.p).ToList();
            int minP = heads.First().p, maxP = heads.Last().p;
            bool up = forceDir != 0 ? forceDir > 0 : voice.Clef == Clef.Perc ? true : (maxP - 4) <= (4 - minP);
            float hw = el.Base >= 1920 ? sp * 1.5f : headW;
            stemUp[el] = up;
            using (var b = new SolidBrush(col))
            using (var pen = new Pen(col, lineW))
            {
                // teste (le seconde si spostano dall'altra parte del gambo)
                var shifted = new bool[heads.Count];
                if (up) { for (int i = 1; i < heads.Count; i++) if (heads[i].p - heads[i - 1].p == 1 && !shifted[i - 1]) shifted[i] = true; }
                else { for (int i = heads.Count - 2; i >= 0; i--) if (heads[i + 1].p - heads[i].p == 1 && !shifted[i + 1]) shifted[i] = true; }
                bool anyRight = up && shifted.Any(z => z);
                int accCol = 0; int lastAccP = int.MaxValue;
                for (int i = heads.Count - 1; i >= 0; i--)
                {
                    var a = heads[i];
                    float hx = x + (shifted[i] ? (up ? hw - lineW : -hw + lineW) : 0);
                    float hy = Y(top, a.p);
                    // tagli addizionali
                    for (int q = -2; q >= a.p; q -= 2) g.DrawLine(pen, hx - sp * 0.4f, Y(top, q), hx + hw + sp * 0.4f, Y(top, q));
                    for (int q = 10; q <= a.p; q += 2) g.DrawLine(pen, hx - sp * 0.4f, Y(top, q), hx + hw + sp * 0.4f, Y(top, q));
                    bool dim = selHead != null && col == SelColor && a.h != selHead;   // solo una nota dell'accordo è selezionata
                    if (voice.Drums && Cymbals.Contains(a.h.Midi)) DrawCross(g, dim ? Color.Black : col, hx, hy, hw);
                    else DrawHead(g, dim ? Brushes.Black : b, hx, hy, hw, el.Base >= 960);
                    if (a.h.ShownAcc != 0)
                    {
                        if (lastAccP - a.p < 6) accCol++; else accCol = 0;
                        lastAccP = a.p;
                        float ax = x - sp * (1.15f + accCol * 0.9f) - (!up && shifted.Any(z => z) ? hw : 0);
                        DrawAcc(g, b, a.h.ShownAcc, ax, hy);
                    }
                    // punti
                    for (int d = 0; d < el.Dots; d++)
                    {
                        float dy = a.p % 2 == 0 ? Y(top, a.p + 1) : hy;
                        float dx = x + hw + (anyRight ? hw : 0) + sp * (0.35f + d * 0.55f);
                        g.FillEllipse(b, dx, dy - sp * 0.2f, sp * 0.4f, sp * 0.4f);
                    }
                }
                float yTop = Y(top, maxP), yBot = Y(top, minP);
                // gambo
                if (el.Base < 1920)
                {
                    float sx = up ? x + hw - lineW / 2 : x + lineW / 2;
                    int flags = FlagCount(el.Base);
                    float end;
                    if (beamY != null) end = beamY(sx);
                    else if (up) end = Math.Min(yTop - sp * (3.5f + Math.Max(0, flags - 1) * 0.6f), Y(top, 4));
                    else end = Math.Max(yBot + sp * (3.5f + Math.Max(0, flags - 1) * 0.6f), Y(top, 4));
                    using (var sp2 = new Pen(col, lineW * 1.1f)) g.DrawLine(sp2, sx, up ? yBot : yTop, sx, end);
                    stemEnd[el] = end;
                    if (beamY == null && flags > 0) DrawFlags(g, b, sx, end, up, flags);
                }
                else stemEnd[el] = up ? yTop : yBot;
                float rTop = Math.Min(yTop - sp * 0.6f, stemEnd[el]), rBot = Math.Max(yBot + sp * 0.6f, stemEnd[el]);
                hit[el] = new RectangleF(x - sp * 0.3f, rTop, hw + sp * 0.6f, rBot - rTop);
                extTop[el] = rTop; extBot[el] = rBot;
                if (el.Art != 0 && !el.Piece) DrawArt(g, b, col, el, top, x + hw / 2, minP, maxP, up);
            }
        }

        // Articolazioni: dalla parte della testa (il marcato sempre sopra)
        void DrawArt(Graphics g, Brush b, Color col, Elem el, float top, float cx, int minP, int maxP, bool up)
        {
            bool below = up;
            int d = below ? -1 : 1;
            int q = (below ? minP : maxP) + d * 2;
            float edge = below ? extBot[el] : extTop[el];
            using (var pen = new Pen(col, lineW * 1.5f))
            {
                foreach (int a in new[] { Art.Staccato, Art.Tenuto })
                {
                    if ((el.Art & a) == 0) continue;
                    if (q >= 0 && q <= 8 && q % 2 == 0) q += d;   // in uno spazio, mai su una riga
                    float y = Y(top, q);
                    if (a == Art.Staccato) g.FillEllipse(b, cx - sp * 0.2f, y - sp * 0.2f, sp * 0.4f, sp * 0.4f);
                    else g.DrawLine(pen, cx - sp * 0.6f, y, cx + sp * 0.6f, y);
                    edge = below ? Math.Max(edge, y + sp * 0.35f) : Math.Min(edge, y - sp * 0.35f);
                    q += d * 2;
                }
                if ((el.Art & Art.Accent) != 0)
                {
                    // fuori dal pentagramma
                    float y = below ? Math.Max(edge, top + sp * 4.2f) + sp * 0.6f : Math.Min(edge, top - sp * 0.2f) - sp * 0.6f;
                    g.DrawLines(pen, new[] { new PointF(cx - sp * 0.7f, y - sp * 0.42f), new PointF(cx + sp * 0.7f, y), new PointF(cx - sp * 0.7f, y + sp * 0.42f) });
                    edge = below ? y + sp * 0.5f : y - sp * 0.5f;
                }
                if (below) extBot[el] = edge; else extTop[el] = edge;
                if ((el.Art & Art.Marcato) != 0)
                {
                    float y = Math.Min(extTop[el], top - sp * 0.2f) - sp * 0.3f;
                    g.DrawLines(pen, new[] { new PointF(cx - sp * 0.45f, y), new PointF(cx, y - sp * 1.1f), new PointF(cx + sp * 0.45f, y) });
                    extTop[el] = y - sp * 1.2f;
                }
            }
        }

        static int FlagCount(int bas) { return bas == 240 ? 1 : bas == 120 ? 2 : bas == 60 ? 3 : bas == 30 ? 4 : 0; }

        void DrawHead(Graphics g, Brush b, float x, float cy, float w, bool hollow)
        {
            float h = sp * 0.98f;
            using (var path = new GraphicsPath { FillMode = FillMode.Alternate })
            {
                path.AddEllipse(x, cy - h / 2, w, h);
                if (hollow)
                {
                    if (w > headW * 1.1f) path.AddEllipse(x + w * 0.3f, cy - h * 0.32f, w * 0.4f, h * 0.64f);   // semibreve
                    else
                    {
                        // minima: foro ellittico inclinato
                        using (var inner = new GraphicsPath())
                        using (var m = new Matrix())
                        {
                            inner.AddEllipse(x + w * 0.16f, cy - h * 0.2f, w * 0.68f, h * 0.4f);
                            m.RotateAt(-30, new PointF(x + w / 2, cy));
                            inner.Transform(m);
                            path.AddPath(inner, false);
                        }
                    }
                }
                if (!hollow || w <= headW * 1.1f)
                    using (var m = new Matrix())
                    {
                        // testa leggermente inclinata
                        m.RotateAt(-18, new PointF(x + w / 2, cy));
                        if (!hollow) path.Transform(m);
                    }
                g.FillPath(b, path);
            }
        }

        void DrawCross(Graphics g, Color col, float x, float cy, float w)
        {
            using (var p = new Pen(col, lineW * 1.6f))
            {
                float h = sp * 0.45f;
                g.DrawLine(p, x + w * 0.1f, cy - h, x + w * 0.9f, cy + h);
                g.DrawLine(p, x + w * 0.1f, cy + h, x + w * 0.9f, cy - h);
            }
        }

        void DrawFlags(Graphics g, Brush b, float sx, float end, bool up, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float d = up ? 1 : -1;
                float ys = end + d * i * sp * 0.85f;
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(sx, ys, sx + sp * 0.15f, ys + d * sp * 1.0f, sx + sp * 1.4f, ys + d * sp * 1.4f, sx + sp * 0.95f, ys + d * sp * 3.0f);
                    path.AddBezier(sx + sp * 0.95f, ys + d * sp * 3.0f, sx + sp * 1.15f, ys + d * sp * 1.9f, sx + sp * 0.3f, ys + d * sp * 1.55f, sx, ys + d * sp * 1.05f);
                    path.CloseFigure();
                    g.FillPath(b, path);
                }
            }
        }

        // Gruppi di crome (o valori più brevi) consecutivi senza spazi in mezzo
        List<List<Elem>> BeamGroups(Measure m)
        {
            var res = new List<List<Elem>>();
            List<Elem> cur = null;
            foreach (var el in m.Elems)
            {
                bool beamable = !el.IsRest && el.Base <= 240 && el.Base > 0;
                if (!beamable || el.SpaceBefore || cur == null)
                {
                    if (cur != null && cur.Count > 1) res.Add(cur);
                    cur = beamable ? new List<Elem> { el } : null;
                    continue;
                }
                cur.Add(el);
            }
            if (cur != null && cur.Count > 1) res.Add(cur);
            foreach (var gr in res) foreach (var e in gr) beamed.Add(e);
            return res;
        }

        void DrawBeamGroup(Graphics g, List<Elem> gr, Voice voice, float top, HashSet<Elem> active, Elem selected)
        {
            var info = gr.Select(el =>
            {
                var ps = el.Notes.Select(h => P(voice, h)).ToList();
                return new { el, min = ps.Min(), max = ps.Max(), x = ex[el] };
            }).ToList();
            double avg = info.Average(a => (a.min + a.max) / 2.0);
            bool up = voice.Clef == Clef.Perc || avg < 4;
            int maxLevel = gr.Max(e => FlagCount(e.Base));
            float minStem = sp * (2.9f + (maxLevel - 1) * 0.75f);
            Func<int, float> sxOf = i => up ? info[i].x + headW - lineW / 2 : info[i].x + lineW / 2;
            Func<int, float> natural = i => up ? Y(top, info[i].max) - sp * 3.5f : Y(top, info[i].min) + sp * 3.5f;
            int last = info.Count - 1;
            float x0 = sxOf(0), x1 = sxOf(last);
            float y0 = natural(0), y1 = natural(last);
            float dy = Math.Max(-sp, Math.Min(sp, y1 - y0));
            if (x1 - x0 < sp) dy = 0;
            float slope = x1 > x0 ? dy / (x1 - x0) : 0;
            float baseY = up ? Math.Min(y0, y0 + dy) : Math.Max(y0, y0 + dy);
            if (up) baseY = y0; else baseY = y0;
            // sposta la travatura finché tutti i gambi hanno la lunghezza minima
            float shift = 0;
            for (int i = 0; i <= last; i++)
            {
                float by = baseY + slope * (sxOf(i) - x0);
                if (up) { float limit = Y(top, info[i].max) - minStem; if (by + shift > limit) shift = limit - by; }
                else { float limit = Y(top, info[i].min) + minStem; if (by + shift < limit) shift = limit - by; }
            }
            // non troppo lontano dalla riga centrale
            float baseFinal = baseY + shift;
            Func<float, float> beamY = sx => baseFinal + slope * (sx - x0);
            Color groupCol = Color.Black;
            foreach (var a in info)
            {
                Color col = active.Contains(a.el) ? Accent : a.el == selected ? SelColor : Ink(a.el);
                DrawChord(g, a.el, voice, top, col, beamY, up ? 1 : -1);
            }
            float th = sp * 0.5f, gap = sp * 0.78f;
            float d = up ? 1 : -1;
            using (var b = new SolidBrush(groupCol))
            {
                Action<float, float, int> beam = (xa, xb, level) =>
                {
                    float off = d * (level - 1) * gap;
                    float ya = beamY(xa) + off, yb = beamY(xb) + off;
                    var pts = new[] { new PointF(xa, ya), new PointF(xb, yb), new PointF(xb, yb + d * th), new PointF(xa, ya + d * th) };
                    g.FillPolygon(b, pts);
                };
                beam(x0, x1, 1);
                for (int level = 2; level <= 4; level++)
                {
                    for (int i = 0; i <= last; i++)
                    {
                        if (FlagCount(gr[i].Base) < level) continue;
                        bool nextToo = i < last && FlagCount(gr[i + 1].Base) >= level;
                        bool prevToo = i > 0 && FlagCount(gr[i - 1].Base) >= level;
                        if (nextToo) beam(sxOf(i), sxOf(i + 1), level);
                        else if (!prevToo)
                        {
                            if (i == last) beam(sxOf(i) - sp * 1.1f, sxOf(i), level);
                            else beam(sxOf(i), sxOf(i) + sp * 1.1f, level);
                        }
                    }
                }
            }
        }

        void DrawTuplets(Graphics g, Measure m, Voice voice, float top)
        {
            for (int i = 0; i < m.Elems.Count; i++)
            {
                var a = m.Elems[i];
                if (!a.TupletStart) continue;
                int j = i;
                while (j < m.Elems.Count - 1 && !m.Elems[j].TupletEnd) j++;
                var span = m.Elems.Skip(i).Take(j - i + 1).ToList();
                float xa = ex[span.First()], xb = ex[span.Last()] + headW;
                bool allBeamed = span.All(e => beamed.Contains(e));
                bool up = span.Where(e => stemUp.ContainsKey(e)).Select(e => stemUp[e]).DefaultIfEmpty(true).First();
                float y;
                if (up)
                {
                    y = Math.Min(top - sp * 0.5f, span.Select(e => stemEnd.ContainsKey(e) ? stemEnd[e] : top).Min()) - sp * 1.8f;
                }
                else
                {
                    y = Math.Max(top + sp * 4.5f, span.Select(e => stemEnd.ContainsKey(e) ? stemEnd[e] : top + sp * 4).Max()) + sp * 0.3f;
                }
                using (var f = new Font("Georgia", sp * 1.3f, FontStyle.Italic | FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                {
                    string num = a.Tuplet.ToString();
                    var size = g.MeasureString(num, f);
                    float cx = (xa + xb) / 2;
                    g.DrawString(num, f, Brushes.Black, cx, y, sf);
                    if (!allBeamed)
                        using (var p = new Pen(Color.Black, lineW))
                        {
                            float by = y + size.Height / 2;
                            float tick = up ? sp * 0.6f : -sp * 0.6f;
                            g.DrawLines(p, new[] { new PointF(xa, by + tick), new PointF(xa, by), new PointF(cx - size.Width / 2, by) });
                            g.DrawLines(p, new[] { new PointF(cx + size.Width / 2, by), new PointF(xb, by), new PointF(xb, by + tick) });
                        }
                }
                i = j;
            }
        }

        void DrawAnnotations(Graphics g, Measure m, Voice voice, float top, HashSet<Elem> active, Elem selected)
        {
            using (var fc = new Font("Segoe UI Semibold", sp * 1.45f, GraphicsUnit.Pixel))
            using (var fd = new Font("Times New Roman", sp * 1.7f, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Pixel))
                foreach (var el in m.Elems)
                {
                    float x = ex[el];
                    if (!string.IsNullOrEmpty(el.ChordSym))
                    {
                        float hTop = extTop.ContainsKey(el) ? extTop[el] : hit.ContainsKey(el) ? hit[el].Top : top;
                        float y = Math.Min(top - sp * 3.2f, hTop - sp * 2.4f);
                        // con la diteggiatura sopra la nota, la sigla va sopra i numeri
                        string fl;
                        if (fingers != null && !fingersBelow.Contains(voice) && fingers.TryGetValue(el, out fl) && fl.Length > 0)
                            y = Math.Min(y, FingerTop(el, top, fl.Split('\n').Length) - sp * 1.9f);
                        g.DrawString(ChordText(el.ChordSym), fc, active.Contains(el) ? new SolidBrush(Accent) : Brushes.Black, x - sp * 0.3f, y);
                    }
                    if (!string.IsNullOrEmpty(el.Dyn))
                    {
                        float hBot = extBot.ContainsKey(el) ? extBot[el] : hit.ContainsKey(el) ? hit[el].Bottom : top + sp * 4;
                        float y = Math.Max(top + sp * 5f, hBot + sp * 0.3f);
                        g.DrawString(el.Dyn, fd, Brushes.Black, x - sp * 0.4f, y);
                    }
                }
        }

        static string ChordText(string s) { return s.Replace("b", "♭").Replace("#", "♯").Replace("♭ass", "bass"); }

        // Legature di portamento e forcelle (la parte che cade in questo sistema)
        void DrawSpans(Graphics g, int si, Sys s, Voice voice, float top)
        {
            if (s.Measures.Count == 0) return;
            var els = MarkSpan.Flat(voice);
            int m0 = s.Measures[0], m1 = s.Measures[s.Measures.Count - 1];
            Func<int, bool> here = i => els[i].MeasureIndex >= m0 && els[i].MeasureIndex <= m1;
            foreach (var sl in MarkSpan.Slurs(els)) if (els[sl.First].MeasureIndex <= m1 && els[sl.Last].MeasureIndex >= m0) DrawSlur(g, s, els, sl, top, here);
            foreach (var hp in MarkSpan.Hairpins(els)) if (els[hp.First].MeasureIndex <= m1 && els[hp.Last].MeasureIndex >= m0) DrawHairpin(g, s, els, hp, top, here);
        }

        void DrawSlur(Graphics g, Sys s, List<Elem> els, MarkSpan sl, float top, Func<int, bool> here)
        {
            var idx = Enumerable.Range(sl.First, sl.Last - sl.First + 1).Where(i => here(i) && !els[i].IsRest && extTop.ContainsKey(els[i])).ToList();
            if (idx.Count == 0) return;
            bool opens = here(sl.First), closes = here(sl.Last);
            // tutti i gambi in su: sotto, dalla parte delle teste; altrimenti sopra
            bool under = idx.All(i => stemUp.ContainsKey(els[i]) && stemUp[els[i]]);
            float d = under ? 1 : -1;
            Func<Elem, float> edge = e => (under ? extBot[e] : extTop[e]) + d * sp * 0.25f;
            Elem a = els[idx[0]], z = els[idx[idx.Count - 1]];
            float x0 = opens ? ex[a] + headW * 0.5f : s.Left + s.HeaderW - sp * 0.8f;
            float x1 = closes ? ex[z] + headW * 0.5f : s.Right - sp * 0.3f;
            if (x1 - x0 < sp) return;
            float y0 = edge(a), y1 = edge(z);
            if (!opens) y0 = y1 = idx.Count > 1 ? (y0 + y1) / 2 : y1;
            // abbastanza alta da passare oltre le note in mezzo: y(t) = retta + 3t(1-t) * h
            float h = Math.Min(sp * 2.2f, sp * 0.7f + (x1 - x0) * 0.06f);
            foreach (int i in idx)
            {
                float u = (ex[els[i]] + headW * 0.5f - x0) / (x1 - x0);
                if (u < 0.08f || u > 0.92f) continue;
                float need = (edge(els[i]) - (y0 + (y1 - y0) * u)) * d;
                if (need > 0) h = Math.Max(h, Math.Min(sp * 6, need / (3 * u * (1 - u))));
            }
            using (var path = new GraphicsPath())
            {
                float w = (x1 - x0) * 0.25f, t = sp * 0.24f, dy = (y1 - y0) * 0.25f;
                path.AddBezier(x0, y0, x0 + w, y0 + dy + d * h, x1 - w, y1 - dy + d * h, x1, y1);
                path.AddBezier(x1, y1, x1 - w, y1 - dy + d * (h - t), x0 + w, y0 + dy + d * (h - t), x0, y0);
                path.CloseFigure();
                g.FillPath(Brushes.Black, path);
            }
        }

        void DrawHairpin(Graphics g, Sys s, List<Elem> els, MarkSpan hp, float top, Func<int, bool> here)
        {
            var idx = Enumerable.Range(hp.First, hp.Last - hp.First + 1).Where(i => here(i) && ex.ContainsKey(els[i])).ToList();
            if (idx.Count == 0) return;
            bool opens = here(hp.First), closes = here(hp.Last);
            Elem a = els[idx[0]], z = els[idx[idx.Count - 1]];
            float x0 = opens ? ex[a] + (a.Dyn != null ? sp * (0.5f + a.Dyn.Length * 1.15f) : 0) : s.Left + s.HeaderW - sp * 0.8f;
            float x1 = s.Right - sp * 0.3f;
            if (closes)
            {
                x1 = ex[z] + headW;
                if (hp.Last + 1 < els.Count && here(hp.Last + 1) && (els[hp.Last + 1].Dyn != null || hp.First == hp.Last)) x1 = ex[els[hp.Last + 1]] - sp * 0.8f;
                else if (hp.First == hp.Last) x1 = x0 + sp * 4;
            }
            if (x1 - x0 < sp * 1.5f) x1 = x0 + sp * 1.5f;
            float y = idx.Max(i => Math.Max(top + sp * 5f, (extBot.ContainsKey(els[i]) ? extBot[els[i]] : top + sp * 4) + sp * 0.3f)) + sp * 1.1f;
            float open = sp * 0.6f, l = hp.Dir > 0 ? (opens ? 0 : open * 0.4f) : open, r = hp.Dir > 0 ? open : (closes ? 0 : open * 0.4f);
            using (var pen = new Pen(Color.Black, lineW * 1.2f))
            {
                g.DrawLine(pen, x0, y - l, x1, y - r);
                g.DrawLine(pen, x0, y + l, x1, y + r);
            }
        }

        // Legature di valore: dalla nota all'elemento successivo della stessa voce
        void DrawTies(Graphics g, int si, Sys s, Voice voice, float top)
        {
            var seq = new List<Elem>();
            foreach (int mi in s.Measures) if (mi < voice.Measures.Count) seq.AddRange(voice.Measures[mi].Elems);
            Elem nextAfter = null;
            int lastMi = s.Measures.Count > 0 ? s.Measures[s.Measures.Count - 1] : -1;
            if (lastMi >= 0 && lastMi + 1 < voice.Measures.Count && voice.Measures[lastMi + 1].Elems.Count > 0) nextAfter = voice.Measures[lastMi + 1].Elems[0];
            using (var b = new SolidBrush(Color.Black))
                for (int i = 0; i < seq.Count; i++)
                {
                    var el = seq[i];
                    if (el.IsRest || !el.Notes.Any(h => h.Tie)) continue;
                    var nx = i + 1 < seq.Count ? seq[i + 1] : nextAfter;
                    bool up = stemUp.ContainsKey(el) && stemUp[el];
                    foreach (var h in el.Notes.Where(z => z.Tie))
                    {
                        if (nx == null || nx.IsRest || !nx.Notes.Any(z => z.Midi == h.Midi)) continue;
                        float x0 = ex[el] + headW + sp * 0.1f;
                        float x1 = i + 1 < seq.Count ? ex[nx] - sp * 0.1f : s.Right - sp * 0.3f;
                        if (x1 - x0 < sp) x1 = x0 + sp;
                        float y = Y(top, P(voice, h));
                        float d = up ? 1 : -1;   // gambo su: legatura sotto
                        float y0 = y + d * sp * 0.6f;
                        float hgt = Math.Min(sp * 1.4f, (x1 - x0) * 0.18f + sp * 0.4f);
                        using (var path = new GraphicsPath())
                        {
                            path.AddBezier(x0, y0, x0 + (x1 - x0) * 0.25f, y0 + d * hgt, x1 - (x1 - x0) * 0.25f, y0 + d * hgt, x1, y0);
                            path.AddBezier(x1, y0, x1 - (x1 - x0) * 0.25f, y0 + d * (hgt - sp * 0.25f), x0 + (x1 - x0) * 0.25f, y0 + d * (hgt - sp * 0.25f), x0, y0);
                            path.CloseFigure();
                            g.FillPath(b, path);
                        }
                    }
                }
        }
    }
}
