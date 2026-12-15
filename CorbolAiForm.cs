// CorbolAiForm: le finestre dell'assistente IA, uguali in tutte le app Corbol. FILE CONDIVISO, come CorbolAi.cs:
// l'originale è in corbolPrompt, copy-shared.ps1 lo copia nelle altre app (nessuna modifica va fatta nelle copie).
// - AiSettingsWindow: le impostazioni dell'assistente (servizi, assistente locale, dati personali, prova).
// - AnonTableForm: la tabella dei dati nascosti (segnaposti di Anonymizer).
// Quel che cambia da un'app all'altra arriva da AiFormHost (testo introduttivo, opzioni proprie, settings.txt) e da
// AiLocalHost (modelli e llama-server), che ogni app prepara nel suo AiHost.cs.
// I testi passano da AiCore.T (Link.Tr), così ogni app li traduce con i suoi file di lingua.
// C# 5 (csc di .NET Framework 4): niente interpolazione di stringhe né operatori ?. .
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Corbol
{
    // ======================================================================================================
    // Quel che la finestra delle impostazioni chiede all'app
    // ======================================================================================================

    // Un'opzione propria dell'app (o, in CorbolSuite, un'app che segue le impostazioni comuni)
    public sealed class AiOption
    {
        public string Text, Note;
        public string Title;                // titolo sopra questa opzione, per staccarla dalle precedenti
        public bool Inline;                 // nota sulla stessa riga invece che sotto
        public bool Enabled = true;
        public Func<bool> Get;
        public Action<bool> Set;            // chiamato con OK, solo se il valore è cambiato
    }

    public sealed class AiLocalModel
    {
        public string Id, Name, Info;       // Info: chi lo fa e licenza
        public long Size;
        public string Why;                  // motivo per cui non va bene per questo PC, o null
        public bool Recommended;
    }

    public sealed class AiLocalProgress
    {
        public string Text, Error;
        public long Done, Total;
        public bool Finished;
    }

    // L'assistente locale dell'app: ognuna ha il suo catalogo di modelli e il suo llama-server
    public abstract class AiLocalHost
    {
        public abstract AiLocalModel[] Models();
        public abstract long ModelMissing(string id);               // byte del modello ancora da scaricare
        public abstract bool EngineReady(bool gpu);                 // llama.cpp c'è, proprio per quella variante
        public abstract long EngineSize(bool gpu);
        public bool CpuEngineIsEnough = true;                       // scelta la scheda video, per partire basta il motore per processore

        // Byte da scaricare (modello e llama.cpp); 0 = pronto
        public long Missing(string id, bool gpu)
        {
            bool engine = EngineReady(gpu) || (gpu && CpuEngineIsEnough && EngineReady(false));
            return ModelMissing(id) + (engine ? 0 : EngineSize(gpu));
        }
        public abstract string SharedFrom(string id, bool gpu);     // app da cui vengono i file, o null
        public abstract long UsedBytes();
        public abstract void RemoveAll();
        public abstract bool Busy { get; }
        public abstract void Start(string id, bool gpu);
        public abstract void Cancel();
        public Action<AiLocalProgress> Progress;                    // arriva dal thread dello scaricamento
        public abstract IAiEngine Engine { get; }                   // usa modello e variante delle impostazioni
        public abstract void Stop();
        public abstract double MeasureSpeed(bool gpu, CancellationToken cancel);
        public string GpuVariant = "auto";                          // valore di "ai.local.variant" con la scheda video
        public string DefaultModel;
        public bool DefaultGpu = true;

        public static bool IsOwnFile(string id) { return id != null && id.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase); }
    }

    public sealed class AiFormHost
    {
        public string App, Intro;
        public string EnableText;                       // null = niente casella di accensione (CorbolSuite)
        public bool DefaultEnabled = true;
        public string DefaultProvider = "claudecode", DefaultEffort = "", DefaultAnon = Anonymizer.Standard;
        public float FontPt = 9f;
        public bool TopMost;
        public Icon Icon;
        // settings.txt dell'app (null = la chiave non c'è)
        public Func<string, string> Get;
        public Action<string, string> Set;
        public Action<string> Remove;
        public Action Save;
        public Func<string, string> Protect, Unprotect; // chiavi API cifrate con la chiave dell'app
        public bool SharedAllowed = true;               // false: valgono solo le impostazioni dell'app (CorbolSup.ini)
        public bool SharedOnly;                         // CorbolSuite: solo quelle comuni
        public Func<Anonymizer> Anon;
        public string AnonNote;                         // null = testo normale
        public AiLocalHost Local;                       // null = l'app non ha l'assistente locale
        public string LocalNote;
        public bool LocalSelectable;                    // con Local null si può scegliere lo stesso (CorbolSuite)
        public string OptionsTitle;
        public List<AiOption> Options = new List<AiOption>();
        public Func<Form, Control> Help;                // pulsante "?", se l'app ha una guida
        public Action Changed;                          // dopo OK
    }

    // ======================================================================================================
    // Impostazioni dell'assistente. Niente si scrive prima di OK; la prova dell'assistente locale cambia modello e
    // variante solo in memoria, e Annulla li rimette com'erano.
    // ======================================================================================================

    public sealed class AiSettingsWindow : Form
    {
        static AiSettingsWindow open;

        public static void ShowFor(IWin32Window owner, AiFormHost host)
        {
            using (var f = new AiSettingsWindow(host)) f.ShowDialog(owner);
        }

        // Per le app che vivono vicino all'orologio: una finestra sola, non modale
        public static void ShowOnce(Func<AiFormHost> host)
        {
            if (open == null || open.IsDisposed) open = new AiSettingsWindow(host()) { StartPosition = FormStartPosition.CenterScreen };
            open.Show();
            open.WindowState = FormWindowState.Normal;
            open.Activate();
        }

        const int Col = 480, Left0 = 20, Indent = 40, Field = 140, FieldW = 310, ShortW = 200;
        static readonly Color Grey = Color.DimGray, OkColor = Color.FromArgb(30, 130, 60), ErrColor = Color.Firebrick;
        static readonly string[] AnonLevels = { Anonymizer.Standard, Anonymizer.Max, Anonymizer.Off };
        static readonly string[] Efforts = { "", "low", "medium", "high" };
        static readonly string[] LocalKeys = { "ai.local.model", "ai.local.variant", "ai.local.crashes" };

        readonly AiFormHost host;
        readonly AiLocalHost local;
        readonly float scale;
        readonly Panel body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        readonly ToolTip tips = new ToolTip { AutoPopDelay = 15000 };
        readonly CheckBox chOn = new CheckBox(), chWeb = new CheckBox(), chGpu = new CheckBox(), chShared = new CheckBox(), chBrain = new CheckBox();
        readonly RadioButton rCode = new RadioButton(), rClaude = new RadioButton(), rOpen = new RadioButton(), rLocal = new RadioButton();
        readonly ComboBox cCodeModel = new ComboBox(), cAccount = List(), cClaudeModel = new ComboBox(), cEffort = List();
        readonly ComboBox cPreset = List(), cModel = new ComboBox(), cLocalModel = List(), cAnon = List();
        readonly TextBox tClaudeKey = new TextBox { UseSystemPasswordChar = true }, tUrl = new TextBox(), tKey = new TextBox { UseSystemPasswordChar = true }, tWords = new TextBox();
        readonly Button btList = new Button(), btSpeed = new Button(), btDownload = new Button(), btTest = new Button();
        readonly Label lLocal = new Label { ForeColor = Color.DimGray }, lTest = new Label { ForeColor = Color.DimGray };
        readonly ProgressBar bar = new ProgressBar { Maximum = 1000, Visible = false };
        readonly LinkLabel lnkRemove = new LinkLabel { AutoSize = true };
        readonly List<string> accountDirs = new List<string>(), localIds = new List<string>();
        readonly Dictionary<AiOption, CheckBox> optionBoxes = new Dictionary<AiOption, CheckBox>();
        readonly Dictionary<string, string> localBefore = new Dictionary<string, string>();
        AiLocalModel[] models = new AiLocalModel[0];
        CancellationTokenSource testCts, speedCts;
        string ownFile;
        int localIndex;
        bool loading, saved, downloading, speedAfterDownload, usedLocal;
        int x0, y;

        static ComboBox List() { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; }
        static string T(string it, string en) { return AiCore.T(it, en); }

        // Misure pensate a 96 dpi e 9 pt: qui si portano alla scala dello schermo e al carattere dell'app
        int S(int v) { return (int)Math.Round(v * scale); }

        public AiSettingsWindow(AiFormHost host)
        {
            this.host = host;
            local = host.Local;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f * host.FontPt / 9f;
            foreach (var k in LocalKeys) localBefore[k] = host.Get(k);

            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", host.FontPt);
            Text = T("Assistente IA", "AI assistant") + " - " + host.App;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = host.TopMost;
            TopMost = host.TopMost;
            if (host.Icon != null) Icon = host.Icon;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;

            x0 = 0; y = 14;
            Note(host.Intro, Left0, Col * 2 - 40);
            y += 4;
            if (host.EnableText != null)
            {
                Check(chOn, host.EnableText, Left0);
                chOn.Font = new Font(Font, FontStyle.Bold);
                y += 6;
            }
            int top = y;

            // due colonne: a sinistra i servizi in rete e i dati personali, a destra l'assistente locale e le opzioni dell'app
            BuildClaudeCode();
            BuildClaude();
            BuildOpenAi();
            BuildPrivacy();
            int leftEnd = y;
            x0 = Col; y = top;
            BuildLocal();
            BuildOptions();
            BuildMemory();
            int end = Math.Max(leftEnd, y);
            body.Controls.Add(new Label { Location = new Point(S(Col - 6), S(top)), Size = new Size(1, S(end - top - 6)), BackColor = Color.Gainsboro });

            BuildFoot(end);
            LoadValues();
            if (local != null) local.Progress = st => Post(delegate { ShowProgress(st); });
        }

        // ---------- costruzione ----------

        T1 Add<T1>(T1 c, int x, int top, int w, int h) where T1 : Control
        {
            c.Location = new Point(S(x0 + x), S(top));
            if (w > 0) c.Width = S(w);
            if (h > 0) c.Height = S(h);
            body.Controls.Add(c);
            return c;
        }

        void Note(string text, int x, int w)
        {
            var l = new Label { Text = text, AutoSize = true, MaximumSize = new Size(S(w), 0), ForeColor = Grey, Font = Font };
            Add(l, x, y, 0, 0);
            y += Units(l.GetPreferredSize(new Size(S(w), 0)).Height) + 6;
        }

        int Units(int px) { return (int)Math.Ceiling(px / scale); }

        void Option(RadioButton r, string text)
        {
            r.Text = text;
            r.AutoSize = true;
            r.CheckAlign = r.TextAlign = ContentAlignment.TopLeft;   // su due righe il pallino sta sulla prima
            Add(r, Left0, y, 0, 0);
            y += text.IndexOf('\n') >= 0 ? 45 : 26;
        }

        void Check(CheckBox c, string text, int x)
        {
            c.Text = text;
            c.AutoSize = true;
            Add(c, x, y, 0, 0);
            y += 24;
        }

        void Row(string label, Control c, int w, int x = Indent)
        {
            Add(new Label { Text = label, AutoSize = true }, x, y + 4, 0, 0);
            Add(c, Field, y, w, 0);
            y += 30;
        }

        void Title(string text)
        {
            Add(new Label { Text = text, AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, Left0, y, 0, 0);
            y += 24;
        }

        // Una chiave API con "Mostra" accanto
        void KeyRow(TextBox t)
        {
            Row(T("Chiave API:", "API key:"), t, FieldW - 78);
            var show = new CheckBox { Text = T("Mostra", "Show"), AutoSize = true };
            show.CheckedChanged += delegate { t.UseSystemPasswordChar = !show.Checked; };
            Add(show, Field + FieldW - 70, y - 28, 0, 0);
        }

        // Collegamento a destra sulla riga del servizio
        void SideLink(string text, int top, string url, Color color)
        {
            var l = new LinkLabel { Text = text, AutoSize = true, LinkColor = color, ActiveLinkColor = color, Font = Font };
            l.LinkClicked += delegate { try { System.Diagnostics.Process.Start(url); } catch (Exception ex) { ShowTest(ex.Message, ErrColor); } };
            Add(l, 0, top + 1, 0, 0);
            l.Left = S(x0 + Field + FieldW) - l.GetPreferredSize(Size.Empty).Width;
        }

        void BuildClaudeCode()
        {
            int top = y;
            Option(rCode, T("Claude Code (abbonamento Claude, nessuna chiave)", "Claude Code (Claude subscription, no key)"));
            if (ClaudeCodeEngine.FindExe() == null)
            {
                y = top + 22;
                SideLink(T("Non è installato su questo PC: come si installa", "Not installed on this PC: how to install it"), y, "https://docs.claude.com/en/docs/claude-code/setup", ErrColor);
                y += 24;
            }
            cCodeModel.Items.Add(T("(predefinito)", "(default)"));
            cCodeModel.Items.AddRange(ClaudeCodeEngine.Models);
            Row(T("Modello:", "Model:"), cCodeModel, ShortW);
            Row(T("Account:", "Account:"), cAccount, FieldW);
            cAccount.DropDown += delegate { FillAccounts(SelectedAccount()); };   // dopo il login nella finestra compare l'email
            var add = Add(new Button { Text = T("Aggiungi...", "Add...") }, Field, y, 110, 26);
            var again = Add(new Button { Text = T("Accedi di nuovo...", "Log in again...") }, Field + 118, y, 150, 26);
            add.Click += delegate { AddAccount(); };
            again.Click += delegate { LoginAgain(); };
            y += 34;
            Check(chWeb, T("Permetti di cercare e leggere siti internet", "Allow searching and reading websites"), Indent);
            Note(T("Parole della tua richiesta possono arrivare al motore di ricerca e ai siti aperti. Controlla le informazioni e i comandi trovati in rete.",
                   "Words from your request may reach the search engine and the sites opened. Check the information and commands found online."), 58, 400);
            y += 6;
        }

        void BuildClaude()
        {
            int top = y;
            Option(rClaude, T("Claude (API Anthropic, con chiave)", "Claude (Anthropic API, with key)"));
            SideLink(T("Crea una chiave", "Create a key"), top, "https://console.anthropic.com/settings/keys", Color.FromArgb(37, 99, 235));
            KeyRow(tClaudeKey);
            cClaudeModel.Items.AddRange(ClaudeEngine.Models);
            Row(T("Modello:", "Model:"), cClaudeModel, ShortW);
            cEffort.Items.AddRange(new object[] { T("Predefinito del modello", "Model default"), T("Basso (più veloce)", "Low (faster)"),
                                                  T("Medio", "Medium"), T("Alto (più accurato)", "High (more thorough)") });
            Row(T("Impegno:", "Effort:"), cEffort, ShortW);
            y += 6;
        }

        void BuildOpenAi()
        {
            Option(rOpen, T("Compatibile OpenAI\n(Mistral, OpenAI, Groq, OpenRouter, Ollama, LM Studio...)", "OpenAI-compatible\n(Mistral, OpenAI, Groq, OpenRouter, Ollama, LM Studio...)"));
            foreach (var pr in AiPresets.All) cPreset.Items.Add(pr.Name + (pr.Local ? " " + T("(sul PC)", "(on this PC)") : ""));
            cPreset.Items.Add(T("Altro (indirizzo a mano)", "Other (type the address)"));
            cPreset.SelectionChangeCommitted += delegate { PresetChosen(); };
            Row(T("Servizio:", "Service:"), cPreset, ShortW);
            tUrl.TextChanged += delegate { ShowPreset(); };
            Row(T("Indirizzo:", "Address:"), tUrl, FieldW);
            KeyRow(tKey);
            tips.SetToolTip(tKey, T("Non serve per i programmi sul PC come Ollama e LM Studio.", "Not needed for programs on this PC such as Ollama and LM Studio."));
            Row(T("Modello:", "Model:"), cModel, ShortW);
            btList.Text = T("Elenca", "List");
            Add(btList, Field + ShortW + 8, y - 31, 90, 26);
            btList.Click += delegate { ListModels(); };
            y += 8;
        }

        // Dati personali verso i servizi in rete (catalogo dei segnaposti di CorbolAi.cs)
        void BuildPrivacy()
        {
            cAnon.Items.AddRange(new object[] {
                T("Nascondili ai servizi in rete (consigliato)", "Hide them from online services (recommended)"),
                T("Nascondi tutto, anche IP di casa e nomi dei file", "Hide everything, also home IPs and file names"),
                T("Non nasconderli", "Do not hide them") });
            cAnon.DropDownWidth = S(FieldW + 40);
            Row(T("Dati personali:", "Personal data:"), cAnon, FieldW, Left0);
            Row(T("Parole riservate:", "Private words:"), tWords, FieldW, Left0);
            y -= 2;
            Note(T("Nome del PC e dell'utente, email, telefoni, IBAN, codici fiscali, chiavi API... partono come segnaposti ([PC_1]) e nella risposta tornano veri, solo qui. Le parole riservate (separate da ;) sono per esempio nomi di clienti o dell'azienda. L'assistente locale vede tutto: i dati non escono dal PC.",
                   "PC and user name, emails, phone numbers, IBANs, tax codes, API keys... leave as placeholders ([PC_1]) and come back real in the answer, only here. Private words (separated by ;) are for example names of customers or of the company. The local assistant sees everything: data does not leave the PC."), Left0, 430);
            var table = Add(new Button { Text = T("Vedi i dati nascosti...", "See the hidden data...") }, Left0, y, 170, 28);
            table.Click += delegate { using (var f = new AnonTableForm(host.Anon(), host.AnonNote, host.FontPt) { TopMost = TopMost }) f.ShowDialog(this); };
            y += 38;
        }

        void BuildLocal()
        {
            Option(rLocal, T("Assistente locale sul PC: gratis, i dati non escono", "Local assistant on this PC: free, data stays here"));
            y -= 2;
            Note(host.LocalNote, 38, 420);
            Row(T("Modello:", "Model:"), cLocalModel, FieldW);
            cLocalModel.DropDownWidth = S(FieldW + 60);
            Check(chGpu, T("Usa la scheda video (più veloce)", "Use the graphics card (faster)"), Indent);
            tips.SetToolTip(chGpu, T("La scheda video non è sempre più veloce: \"Misura la velocità\" prova processore e scheda video e sceglie la seconda solo se è almeno del 30% più veloce.",
                                     "The graphics card is not always faster: \"Measure speed\" tries the processor and the graphics card and picks the latter only if it is at least 30% faster."));
            btSpeed.Text = T("Misura la velocità", "Measure speed");
            Add(btSpeed, Field + FieldW - 140, y - 27, 140, 26);
            y += 6;
            Add(lLocal, Indent, y, 410, 50);
            y += 52;
            btDownload.Text = T("Scarica", "Download");
            Add(btDownload, Indent, y, 110, 28);
            Add(bar, Indent + 120, y + 9, 290, 10);
            Add(lnkRemove, Indent, y + 6, 0, 0);
            y += 42;

            btSpeed.Click += delegate { Speed(); };
            btDownload.Click += delegate { if (downloading) { local.Cancel(); btDownload.Enabled = false; } else StartDownload(); };
            lnkRemove.LinkClicked += delegate { RemoveFiles(); };
            cLocalModel.SelectedIndexChanged += delegate { LocalModelChanged(); };
            chGpu.CheckedChanged += delegate { UpdateLocal(); };
            if (local == null)
            {
                // stessa finestra, ma questa parte è spenta: il motivo è nella nota
                cLocalModel.Enabled = chGpu.Enabled = btSpeed.Enabled = btDownload.Enabled = false;
                lnkRemove.Visible = false;
                rLocal.Enabled = host.LocalSelectable;
            }
        }

        void BuildOptions()
        {
            if (host.Options.Count == 0) return;
            Title(host.OptionsTitle ?? string.Format(T("Opzioni di {0}", "{0} options"), host.App));
            foreach (var o in host.Options)
            {
                if (o.Title != null) { y += 10; Title(o.Title); }
                var c = new CheckBox { Checked = o.Get(), Enabled = o.Enabled };
                int top = y;
                Check(c, o.Text, Left0);
                optionBoxes[o] = c;
                if (string.IsNullOrEmpty(o.Note)) continue;
                if (o.Inline) Add(new Label { Text = o.Note, AutoSize = true, ForeColor = Grey }, Field, top + 2, 0, 0);
                else { Note(o.Note, 38, 420); y += 2; }
            }
        }

        // La memoria delle risposte: un interruttore solo per tutte le app e per tutti i servizi (AiStore.Brain)
        void BuildMemory()
        {
            Title(T("Memoria (tutte le app Corbol)", "Memory (all Corbol apps)"));
            Check(chBrain, T("Ricorda le risposte e riusale senza richiederle all'IA", "Remember the answers and reuse them without asking the AI again"), Left0);
            Note(T("Vale per tutte le app e tutti i servizi. Per ora la usa il Lisp di CorbolPrompt, con (know ...). Le risposte restano su questo PC, in file leggibili; password e chiavi riconosciute non si salvano. Spegnerla non cancella niente.",
                   "It applies to all the apps and services. For now it is used by CorbolPrompt's Lisp, with (know ...). The answers stay on this PC, in readable files; recognized passwords and keys are not saved. Turning it off deletes nothing."), 38, 420);
        }

        // In fondo, sempre visibili: impostazioni comuni, prova, OK e Annulla
        void BuildFoot(int end)
        {
            var foot = new Panel { Dock = DockStyle.Bottom, Height = S(84) };
            int w = Col * 2;
            chShared.Text = T("Stesse impostazioni in tutte le app Corbol", "Same settings in all Corbol apps");
            chShared.AutoSize = true;
            chShared.Location = new Point(S(Left0), S(6));
            tips.SetToolTip(chShared, T("Servizio, chiavi, modelli e dati personali valgono in tutte le app Corbol che le condividono. L'accensione, l'assistente locale e le opzioni restano di ogni app.",
                                        "Service, keys, models and personal data apply to all the Corbol apps that share them. Turning it on, the local assistant and the options stay each app's own."));
            chShared.CheckedChanged += delegate { if (!loading) SharedChanged(); };
            btTest.Text = T("Prova connessione", "Test connection");
            btTest.Location = new Point(S(Left0), S(38)); btTest.Size = new Size(S(150), S(30));
            btTest.Click += delegate { Test(); };
            lTest.Location = new Point(S(Left0 + 160), S(34)); lTest.Size = new Size(S(w - 440), S(46));
            lTest.TextAlign = ContentAlignment.MiddleLeft;
            lTest.AutoEllipsis = true;
            var ok = new Button { Text = "OK", Size = new Size(S(90), S(30)), Location = new Point(S(w - 206), S(38)) };
            var cancel = new Button { Text = T("Annulla", "Cancel"), Size = new Size(S(90), S(30)), Location = new Point(S(w - 110), S(38)), DialogResult = DialogResult.Cancel };
            ok.Click += delegate { Ok(); };
            cancel.Click += delegate { if (!Modal) Close(); };   // modale: la chiude DialogResult
            foot.Controls.AddRange(new Control[] { chShared, btTest, lTest, ok, cancel });
            if (host.Help != null)
            {
                var h = host.Help(this);
                h.Size = new Size(S(30), S(30));
                h.Location = new Point(S(w - 244), S(38));
                foot.Controls.Add(h);
            }
            Controls.Add(body);
            Controls.Add(foot);   // aggiunto dopo: si aggancia in basso per primo, il corpo riempie il resto
            AcceptButton = ok; CancelButton = cancel;
            ClientSize = new Size(S(w), S(end) + foot.Height);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // non più alta né più larga dello schermo (portatili): il corpo scorre, i pulsanti restano in fondo
            var wa = (Owner != null ? Screen.FromControl(Owner) : Screen.FromPoint(Cursor.Position)).WorkingArea;
            if (Height <= wa.Height && Width <= wa.Width) return;
            int h = Math.Min(Height, wa.Height), w = Math.Min(Width + (Height > wa.Height ? SystemInformation.VerticalScrollBarWidth : 0), wa.Width);
            Size = new Size(w, h);
            Location = new Point(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2);
        }

        // ---------- valori ----------

        bool SharedSaved()
        {
            if (host.SharedOnly) return true;
            if (!host.SharedAllowed) return false;
            // chi aveva già configurato l'assistente tiene le sue finché non sceglie; per chi parte da zero sono comuni
            string v = host.Get("ai.shared");
            return v == "1" || (v != "0" && host.Get("ai.provider") == null);
        }

        // Valore comune o dell'app, secondo la casella in basso
        string Val(string key, string def) { return (chShared.Checked ? AiStore.Get(key, null) : host.Get("ai." + key)) ?? def; }
        string SecretVal(string key) { return chShared.Checked ? AiStore.GetSecret(key) : host.Unprotect(host.Get("ai." + key) ?? ""); }

        // Si scrive solo ciò che è cambiato: i valori mai toccati restano predefiniti (e seguono le versioni future)
        void Put(string key, string v, string def)
        {
            if (Val(key, def) == v) return;
            if (chShared.Checked) AiStore.Set(key, v); else host.Set("ai." + key, v);
        }
        void PutSecret(string key, string v)
        {
            if (SecretVal(key) == v) return;
            if (chShared.Checked) AiStore.SetSecret(key, v); else host.Set("ai." + key, host.Protect(v));
        }

        void LoadValues()
        {
            loading = true;
            chShared.Checked = SharedSaved();
            chShared.Enabled = host.SharedAllowed && !host.SharedOnly;
            chBrain.Checked = AiStore.Brain;
            string on = host.Get("ai.enabled");
            chOn.Checked = on == "1" || (on != "0" && host.DefaultEnabled);
            if (local != null)
            {
                models = local.Models();
                string id = host.Get("ai.local.model") ?? local.DefaultModel;
                if (AiLocalHost.IsOwnFile(id)) ownFile = id;
                FillLocalModels(id);
                string variant = host.Get("ai.local.variant");
                chGpu.Checked = variant == null ? local.DefaultGpu : variant != "cpu";
            }
            loading = false;
            LoadServices();
            UpdateLocal();
        }

        void LoadServices()
        {
            string p = Val("provider", host.DefaultProvider);
            rCode.Checked = p == "claudecode"; rClaude.Checked = p == "claude"; rOpen.Checked = p == "openai"; rLocal.Checked = p == "local";
            string cm = Val("claudecode.model", "");
            if (cm.Length == 0) cCodeModel.SelectedIndex = 0; else cCodeModel.Text = cm;
            FillAccounts(Val("claudecode.config", ""));
            chWeb.Checked = Val("claudecode.web", "0") == "1";
            tClaudeKey.Text = SecretVal("claude.key");
            cClaudeModel.Text = Val("claude.model", ClaudeEngine.DefaultModel);
            cEffort.SelectedIndex = Math.Max(0, Array.IndexOf(Efforts, Val("claude.effort", host.DefaultEffort)));
            tUrl.Text = Val("openai.url", DefaultUrl);
            ShowPreset();
            tKey.Text = SecretVal("openai.key");
            cModel.Text = Val("openai.model", "");
            cAnon.SelectedIndex = Math.Max(0, Array.IndexOf(AnonLevels, Val("anon.level", host.DefaultAnon)));
            tWords.Text = Val("anon.words", "").Replace("\n", "; ");
        }

        const string DefaultUrl = "https://api.openai.com/v1";

        // "Stesse impostazioni in tutte le app": se le altre app hanno già scelto un servizio si mostrano le loro;
        // se no restano queste, che diventeranno comuni con OK. Togliendola si torna a quelle dell'app.
        void SharedChanged()
        {
            if (!chShared.Checked || AiStore.Exists) LoadServices();
        }

        // null = nessuno (l'app non ha il servizio scelto nelle altre app): la scelta resta com'è
        string Provider { get { return rClaude.Checked ? "claude" : rOpen.Checked ? "openai" : rLocal.Checked ? "local" : rCode.Checked ? "claudecode" : null; } }
        string CodeModel { get { return cCodeModel.SelectedIndex == 0 ? "" : cCodeModel.Text.Trim(); } }
        string ClaudeModel { get { return cClaudeModel.Text.Trim().Length > 0 ? cClaudeModel.Text.Trim() : ClaudeEngine.DefaultModel; } }
        string Effort { get { return Efforts[Math.Max(0, cEffort.SelectedIndex)]; } }
        string Words { get { return string.Join(";", tWords.Text.Split(';').Select(w => w.Trim()).Where(w => w.Length > 0)); } }

        void SaveAll()
        {
            if (host.SharedAllowed && !host.SharedOnly) host.Set("ai.shared", chShared.Checked ? "1" : "0");
            if (host.EnableText != null) host.Set("ai.enabled", chOn.Checked ? "1" : "0");
            string p = Provider;
            if (p != null)
            {
                // sempre scritto: dice che qualcuno ha scelto (AiStore.Exists, "ai.provider")
                if (!chShared.Checked) host.Set("ai.provider", p);
                else if (AiStore.Get("provider", null) != p) AiStore.Set("provider", p);
            }
            Put("claudecode.model", CodeModel, "");
            Put("claudecode.config", SelectedAccount(), "");
            Put("claudecode.web", chWeb.Checked ? "1" : "0", "0");
            PutSecret("claude.key", tClaudeKey.Text.Trim());
            Put("claude.model", ClaudeModel, ClaudeEngine.DefaultModel);
            Put("claude.effort", Effort, host.DefaultEffort);
            var pr = AiPresets.ByUrl(tUrl.Text);
            Put("openai.preset", pr != null ? pr.Id : "", "");
            Put("openai.url", tUrl.Text.Trim(), DefaultUrl);
            PutSecret("openai.key", tKey.Text.Trim());
            Put("openai.model", cModel.Text.Trim(), "");
            Put("anon.level", AnonLevels[Math.Max(0, cAnon.SelectedIndex)], host.DefaultAnon);
            Put("anon.words", Words, "");
            if (local != null)
            {
                if (usedLocal) RestoreLocal();   // i valori di una prova non contano: si riparte da quelli salvati
                bool changed = SetLocal();
                if (rLocal.Checked && localBefore["ai.local.crashes"] != null) host.Set("ai.local.crashes", "0");   // scelto di nuovo: si riprova
                // fermo se non serve più (libera la memoria) o se deve ripartire con un altro modello
                if (changed || usedLocal || !rLocal.Checked || !chOn.Checked) local.Stop();
            }
            foreach (var kv in optionBoxes)
                if (kv.Key.Enabled && kv.Key.Get() != kv.Value.Checked) kv.Key.Set(kv.Value.Checked);
            if (AiStore.Brain != chBrain.Checked) AiStore.Brain = chBrain.Checked;
            saved = true;
            host.Save();
            if (host.Changed != null) host.Changed();
        }

        // Modello e variante dell'assistente locale nelle impostazioni in memoria; true se sono cambiati
        bool SetLocal()
        {
            string id = LocalId(), variant = chGpu.Checked ? local.GpuVariant : "cpu";
            bool changed = false;
            if (id.Length > 0 && (host.Get("ai.local.model") ?? local.DefaultModel) != id) { host.Set("ai.local.model", id); changed = true; }
            if ((host.Get("ai.local.variant") ?? (local.DefaultGpu ? local.GpuVariant : "cpu")) != variant) { host.Set("ai.local.variant", variant); changed = true; }
            return changed;
        }

        void RestoreLocal()
        {
            foreach (var kv in localBefore)
                if (kv.Value == null) host.Remove(kv.Key); else host.Set(kv.Key, kv.Value);
        }

        // Motivo per cui il servizio scelto non può funzionare, o null
        string Invalid()
        {
            if (rCode.Checked && ClaudeCodeEngine.FindExe() == null) return T("Claude Code non è installato su questo PC.", "Claude Code is not installed on this PC.");
            if (rClaude.Checked && tClaudeKey.Text.Trim().Length == 0) return T("Manca la chiave API di Claude.", "The Claude API key is missing.");
            if (rOpen.Checked)
            {
                Uri u;
                if (!Uri.TryCreate(tUrl.Text.Trim(), UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https"))
                    return T("L'indirizzo del servizio non è valido (esempio: https://api.openai.com/v1).", "The service address is not valid (example: https://api.openai.com/v1).");
                if (cModel.Text.Trim().Length == 0) return T("Manca il modello: scrivilo o sceglilo con Elenca.", "The model is missing: type it or choose it with List.");
            }
            if (rLocal.Checked && local != null)
            {
                string why = LocalProblem();
                if (why != null) return why;
            }
            return null;
        }

        void Ok()
        {
            if (speedCts != null) { ShowTest(T("La prova di velocità è in corso: attendi che finisca, oppure fermala.", "The speed test is running: wait for it to finish, or stop it."), ErrColor); return; }
            if (downloading) { ShowTest(T("Lo scaricamento è in corso: attendi che finisca, oppure interrompilo.", "The download is in progress: wait for it to finish, or stop it."), ErrColor); return; }
            if (host.EnableText == null || chOn.Checked)
            {
                string why = Invalid();
                if (why != null && Ask(why + "\n\n" + T("Salvare lo stesso?", "Save anyway?"), MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                long need = why == null && rLocal.Checked && local != null ? local.Missing(LocalId(), chGpu.Checked) : 0;
                if (need > 0)
                {
                    var a = Ask(string.Format(T("L'assistente locale va ancora scaricato ({0}). Scaricarlo adesso?", "The local assistant still has to be downloaded ({0}). Download it now?"), Bytes(need)), MessageBoxButtons.YesNoCancel);
                    if (a == DialogResult.Cancel) return;
                    if (a == DialogResult.Yes) { StartDownload(); return; }
                }
            }
            SaveAll();
            DialogResult = DialogResult.OK;
            if (!Modal) Close();
        }

        DialogResult Ask(string text, MessageBoxButtons buttons) { return MessageBox.Show(this, text, Text, buttons, MessageBoxIcon.Question); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (downloading && e.CloseReason == CloseReason.UserClosing)
            {
                if (Ask(T("Lo scaricamento è in corso. Interromperlo? La prossima volta riprenderà da dove è arrivato.",
                          "The download is in progress. Stop it? Next time it will resume where it left off."), MessageBoxButtons.YesNo) != DialogResult.Yes)
                {
                    e.Cancel = true;
                    base.OnFormClosing(e);
                    return;
                }
            }
            if (downloading) { local.Cancel(); downloading = false; }
            if (testCts != null) testCts.Cancel();
            if (speedCts != null) speedCts.Cancel();
            if (!saved && local != null && usedLocal)
            {
                RestoreLocal();
                host.Save();    // un arresto improvviso durante la prova salva il contatore, e con lui i valori provvisori
                local.Stop();   // era partito con le impostazioni della prova
            }
            if (local != null) local.Progress = null;
            base.OnFormClosing(e);
        }

        // ---------- servizi in rete ----------

        void ShowPreset()
        {
            var pr = AiPresets.ByUrl(tUrl.Text);
            int i = pr != null ? Array.IndexOf(AiPresets.All, pr) : AiPresets.All.Length;
            if (cPreset.SelectedIndex != i) cPreset.SelectedIndex = i;
        }

        // Scelto un servizio già pronto: indirizzo e, se manca, un modello d'esempio
        void PresetChosen()
        {
            int i = cPreset.SelectedIndex;
            rOpen.Checked = true;
            if (i < 0) return;
            if (i >= AiPresets.All.Length) { tUrl.Focus(); tUrl.SelectAll(); return; }
            var pr = AiPresets.All[i];
            string m = cModel.Text.Trim();
            cModel.Items.Clear();   // l'elenco era dell'altro servizio
            cModel.Text = m.Length == 0 || AiPresets.All.Any(x => x.ModelHint == m) ? pr.ModelHint : m;
            tUrl.Text = pr.Url;
        }

        void ListModels()
        {
            string url = tUrl.Text.Trim(), key = tKey.Text.Trim();
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) { ShowTest(T("L'indirizzo del servizio non è valido (esempio: https://api.openai.com/v1).", "The service address is not valid (example: https://api.openai.com/v1)."), ErrColor); return; }
            btList.Enabled = false;
            ShowTest(T("Lettura dei modelli disponibili…", "Reading the available models…"), Grey);
            Work(delegate
            {
                List<string> ids = null; string error = null;
                try { ids = new OpenAiEngine { BaseUrl = url, ApiKey = key }.ListModels(); }
                catch (Exception ex) { error = ex.Message; }
                Post(delegate
                {
                    btList.Enabled = true;
                    if (error != null) { ShowTest(string.Format(T("Elenco dei modelli non disponibile: {0}", "Model list not available: {0}"), error), ErrColor); return; }
                    if (ids.Count == 0) { ShowTest(T("Il servizio non ha restituito modelli.", "The service returned no models."), ErrColor); return; }
                    string current = cModel.Text;
                    cModel.Items.Clear();
                    cModel.Items.AddRange(ids.Cast<object>().ToArray());
                    cModel.Text = current;
                    ShowTest(string.Format(T("{0} modelli disponibili: sceglilo dall'elenco.", "{0} models available: choose one from the list."), ids.Count), Grey);
                    cModel.Focus();
                    cModel.DroppedDown = true;
                });
            });
        }

        // ---------- account di Claude Code (uno per ogni login, ognuno nella sua cartella di configurazione) ----------

        string SelectedAccount()
        {
            int i = cAccount.SelectedIndex;
            return i >= 0 && i < accountDirs.Count ? accountDirs[i] : "";
        }

        void FillAccounts(string select)
        {
            cAccount.Items.Clear();
            accountDirs.Clear();
            foreach (var a in ClaudeCodeEngine.Accounts()) { cAccount.Items.Add(a.Label); accountDirs.Add(a.Dir); }
            int i = accountDirs.FindIndex(d => string.Equals(d, select ?? "", StringComparison.OrdinalIgnoreCase));
            if (i < 0 && !string.IsNullOrEmpty(select))
            {
                // cartella salvata che non è più tra quelle trovate: si mostra lo stesso
                cAccount.Items.Add(select); accountDirs.Add(select);
                i = accountDirs.Count - 1;
            }
            if (cAccount.Items.Count > 0) cAccount.SelectedIndex = Math.Max(0, i);
        }

        // Chiede un nome, crea la cartella e apre Claude Code per il login con l'altro account
        void AddAccount()
        {
            string name = Prompt(T("Nome del nuovo account (es. lavoro). Si apre Claude Code in una finestra: fai il login con l'altra utenza, poi chiudi la finestra.",
                                   "Name of the new account (e.g. work). Claude Code opens in a window: log in with the other account, then close the window."));
            if (name == null) return;
            string err;
            string dir = ClaudeCodeEngine.AddAccount(name, out err);
            if (dir == null) { ShowTest(err, ErrColor); return; }
            FillAccounts(dir);
            ShowTest(T("Fai il login nella finestra di Claude Code; poi riapri l'elenco Account per vedere l'email.",
                       "Log in in the Claude Code window; then reopen the Account list to see the email."), Grey);
        }

        void LoginAgain()
        {
            string exe = ClaudeCodeEngine.FindExe();
            if (exe == null) { ShowTest(T("Claude Code non è installato su questo PC.", "Claude Code is not installed on this PC."), ErrColor); return; }
            try { ClaudeCodeEngine.OpenLogin(exe, SelectedAccount()); }
            catch (Exception ex) { ShowTest(ex.Message, ErrColor); return; }
            ShowTest(T("Nella finestra di Claude Code scrivi /login ed entra con l'utenza giusta, poi riapri l'elenco Account.",
                       "In the Claude Code window type /login and sign in with the right account, then reopen the Account list."), Grey);
        }

        string Prompt(string text)
        {
            using (var f = new Form { Text = Text, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, TopMost = TopMost,
                                      StartPosition = FormStartPosition.CenterParent, AutoScaleMode = AutoScaleMode.None, Font = Font, ClientSize = new Size(S(400), S(150)), BackColor = Color.White })
            {
                var lbl = new Label { Text = text, Location = new Point(S(12), S(10)), Size = new Size(S(376), S(54)) };
                var txt = new TextBox { Location = new Point(S(12), S(70)), Width = S(376) };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(S(196), S(108)), Size = new Size(S(92), S(28)) };
                var cancel = new Button { Text = T("Annulla", "Cancel"), DialogResult = DialogResult.Cancel, Location = new Point(S(296), S(108)), Size = new Size(S(92), S(28)) };
                f.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK ? txt.Text : null;
            }
        }

        // ---------- assistente locale ----------

        string LocalId()
        {
            int i = cLocalModel.SelectedIndex;
            return i >= 0 && i < localIds.Count ? localIds[i] : "";
        }

        AiLocalModel CatalogModel() { return models.FirstOrDefault(m => m.Id == LocalId()); }

        void FillLocalModels(string select)
        {
            bool was = loading;
            loading = true;
            cLocalModel.Items.Clear();
            localIds.Clear();
            foreach (var m in models)
            {
                cLocalModel.Items.Add(m.Name + " · " + Bytes(m.Size) + (m.Why != null ? " · " + T("troppo grande per questo PC", "too large for this PC") : m.Recommended ? " · " + T("consigliato", "recommended") : ""));
                localIds.Add(m.Id);
            }
            if (ownFile != null) { cLocalModel.Items.Add(string.Format(T("File tuo: {0}", "Your file: {0}"), Path.GetFileName(ownFile))); localIds.Add(ownFile); }
            cLocalModel.Items.Add(T("Scegli un file .gguf…", "Choose a .gguf file…"));
            localIds.Add("");
            int i = localIds.FindIndex(x => x.Length > 0 && string.Equals(x, select, StringComparison.OrdinalIgnoreCase));
            if (i < 0) i = Math.Max(0, Array.FindIndex(models, m => m.Recommended));
            cLocalModel.SelectedIndex = localIndex = i;
            loading = was;
        }

        void LocalModelChanged()
        {
            if (loading) return;
            if (LocalId().Length == 0)
            {
                using (var d = new OpenFileDialog { Title = T("Modello per l'assistente locale", "Model for the local assistant"), Filter = T("Modelli GGUF (*.gguf)|*.gguf", "GGUF models (*.gguf)|*.gguf") })
                {
                    if (d.ShowDialog(this) == DialogResult.OK) { ownFile = d.FileName; FillLocalModels(ownFile); }
                    else { loading = true; cLocalModel.SelectedIndex = localIndex; loading = false; }
                }
            }
            localIndex = cLocalModel.SelectedIndex;
            UpdateLocal();
        }

        // Motivo per cui il modello scelto non può girare (il resto si scarica), o null
        string LocalProblem()
        {
            var m = CatalogModel();
            if (m != null) return m.Why;
            return File.Exists(LocalId()) ? null : T("Il file del modello non c'è più: scegline un altro.", "The model file is gone: choose another one.");
        }

        void UpdateLocal()
        {
            if (local == null || loading) return;
            cLocalModel.Enabled = chGpu.Enabled = !downloading && speedCts == null;
            btSpeed.Enabled = !downloading;
            btDownload.Text = downloading ? T("Interrompi", "Stop") : T("Scarica", "Download");
            if (downloading) { btDownload.Visible = btDownload.Enabled = true; lnkRemove.Visible = false; return; }
            bar.Visible = false;
            string id = LocalId(), why = LocalProblem();
            long need = local.Missing(id, chGpu.Checked), used = local.UsedBytes();
            var m = CatalogModel();
            string s;
            if (why != null) s = why;
            else if (need > 0)
                s = string.Format(T("Da scaricare una volta sola: {0}. Il modello viene da Hugging Face, llama.cpp da GitHub.", "To download once: {0}. The model comes from Hugging Face, llama.cpp from GitHub."), Bytes(need));
            else
            {
                string from = local.SharedFrom(id, chGpu.Checked);
                s = T("Pronto.", "Ready.") + (from != null ? " " + string.Format(T("Usa i file già scaricati da {0}.", "Uses the files already downloaded by {0}."), from) : "");
            }
            if (m != null && m.Info != null && why == null) s = m.Info + "\n" + s;
            lLocal.Text = s;
            lLocal.ForeColor = why != null ? ErrColor : need == 0 ? OkColor : Grey;
            btDownload.Visible = need > 0;
            btDownload.Enabled = need > 0 && why == null;
            lnkRemove.Visible = used > 1L << 20;   // non per il solo registro di llama-server
            lnkRemove.Left = btDownload.Left + (need > 0 ? S(120) : 0);   // non btDownload.Visible: è falso finché la finestra non è aperta
            lnkRemove.Text = string.Format(T("Elimina i file scaricati ({0})", "Delete downloaded files ({0})"), Bytes(used));
        }

        void StartDownload()
        {
            if (local.Busy) { ShowTest(T("Lo scaricamento precedente si sta fermando: riprova tra qualche secondo.", "The previous download is stopping: try again in a few seconds."), ErrColor); return; }
            local.Stop();   // i file di llama.cpp in uso non si possono sostituire
            downloading = true;
            bar.Style = ProgressBarStyle.Marquee;
            bar.Visible = true;
            lLocal.Text = T("Avvio dello scaricamento…", "Starting the download…");
            lLocal.ForeColor = Grey;
            UpdateLocal();
            local.Start(LocalId(), chGpu.Checked);
        }

        void ShowProgress(AiLocalProgress st)
        {
            if (!downloading) return;
            if (st.Finished)
            {
                downloading = false;
                UpdateLocal();
                if (st.Error != null) { lLocal.Text = st.Error; lLocal.ForeColor = ErrColor; speedAfterDownload = false; }
                else if (speedAfterDownload) { speedAfterDownload = false; Speed(); }
                return;
            }
            lLocal.Text = st.Text + (st.Total > 0 ? " " + (st.Done * 100 / st.Total) + "% (" + Bytes(st.Done) + " / " + Bytes(st.Total) + ")" : "");
            lLocal.ForeColor = Grey;
            bar.Style = st.Total > 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
            if (st.Total > 0) bar.Value = (int)Math.Min(1000, st.Done * 1000 / st.Total);
        }

        void RemoveFiles()
        {
            if (downloading || speedCts != null || local.Busy) return;
            if (Ask(string.Format(T("Eliminare i file dell'assistente locale scaricati da {0} ({1})? Si potranno riscaricare. Quelli delle altre app Corbol e i tuoi file .gguf restano.",
                                    "Delete the local assistant files downloaded by {0} ({1})? They can be downloaded again. Those of the other Corbol apps and your own .gguf files stay."), host.App, Bytes(local.UsedBytes())),
                    MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            local.Stop();
            local.RemoveAll();
            UpdateLocal();
        }

        // Prova di velocità: processore o scheda video. Il pacchetto di llama.cpp per la scheda video fa girare anche
        // il processore, quindi basta quello.
        void Speed()
        {
            if (speedCts != null) { speedCts.Cancel(); btSpeed.Enabled = false; return; }
            if (downloading || testCts != null) return;
            string why = LocalProblem();
            if (why != null) { ShowTest(why, ErrColor); return; }
            long need = local.ModelMissing(LocalId()) + (local.EngineReady(true) ? 0 : local.EngineSize(true));
            if (need > 0)
            {
                if (Ask(string.Format(T("Per la prova serve scaricare {0}. Scaricare adesso?", "The test needs a {0} download. Download now?"), Bytes(need)), MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                chGpu.Checked = true;
                speedAfterDownload = true;
                StartDownload();
                return;
            }
            SetLocal();
            usedLocal = true;
            var cts = speedCts = new CancellationTokenSource();
            btSpeed.Text = T("Ferma la prova", "Stop the test");
            cLocalModel.Enabled = chGpu.Enabled = btDownload.Enabled = lnkRemove.Enabled = btTest.Enabled = false;
            ShowTest(T("Prova sul processore…", "Testing the processor…"), Grey);
            Work(delegate
            {
                double cpu = 0, gpu = 0;
                string cpuErr = null, gpuErr = null;
                try { cpu = local.MeasureSpeed(false, cts.Token); } catch (Exception ex) { cpuErr = FirstLine(ex.Message); }
                if (!cts.IsCancellationRequested)
                {
                    Post(delegate { if (speedCts == cts) ShowTest(T("Prova sulla scheda video… la prima volta può richiedere un minuto.", "Testing the graphics card… the first time it can take a minute."), Grey); });
                    try { gpu = local.MeasureSpeed(true, cts.Token); } catch (Exception ex) { gpuErr = FirstLine(ex.Message); }
                }
                Post(delegate { SpeedDone(cts, cpu, gpu, cpuErr, gpuErr); });
            });
        }

        void SpeedDone(CancellationTokenSource cts, double cpu, double gpu, string cpuErr, string gpuErr)
        {
            if (speedCts != cts) return;
            speedCts = null;
            lnkRemove.Enabled = btTest.Enabled = true;
            btSpeed.Text = T("Misura la velocità", "Measure speed");
            string c = cpu.ToString("0.0"), g = gpu.ToString("0.0");
            if (cts.IsCancellationRequested) ShowTest(T("Prova fermata.", "Test stopped."), Grey);
            else if (cpuErr != null && gpuErr != null) ShowTest(string.Format(T("La prova non è riuscita: {0}", "The test failed: {0}"), cpuErr), ErrColor);
            else if (gpuErr != null)
            {
                chGpu.Checked = false;
                ShowTest(string.Format(T("Processore: {0} token/s. La scheda video non funziona con l'assistente ({1}): resta il processore.", "Processor: {0} tokens/s. The graphics card does not work with the assistant ({1}): the processor stays."), c, gpuErr), ErrColor);
            }
            else if (cpuErr != null)
            {
                chGpu.Checked = true;
                ShowTest(string.Format(T("Scheda video: {0} token/s. Il processore non ha funzionato ({1}).", "Graphics card: {0} tokens/s. The processor did not work ({1})."), g, cpuErr), ErrColor);
            }
            else
            {
                bool useGpu = gpu >= cpu * 1.3;
                chGpu.Checked = useGpu;
                ShowTest(string.Format(T("Processore: {0} token/s · scheda video: {1} token/s.", "Processor: {0} tokens/s · graphics card: {1} tokens/s."), c, g) + " " +
                         (useGpu ? T("Scelta la scheda video.", "Graphics card chosen.") : T("La scheda video non è abbastanza più veloce: resta il processore.", "The graphics card is not fast enough: the processor stays.")), OkColor);
            }
            UpdateLocal();
        }

        static string FirstLine(string s)
        {
            s = (s ?? "").Trim();
            int i = s.IndexOf('\n');
            return i > 0 ? s.Substring(0, i).Trim() : s;
        }

        static string Bytes(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0") + " MB";
            return Math.Max(1, b >> 10) + " KB";
        }

        // ---------- prova ----------

        // Una domanda minima al servizio scelto, con i valori della finestra (non ancora salvati)
        void Test()
        {
            if (testCts != null) { testCts.Cancel(); btTest.Enabled = false; return; }
            if (speedCts != null) return;
            string why = Invalid();
            if (why != null) { ShowTest(why, ErrColor); return; }
            IAiEngine e;
            if (rLocal.Checked)
            {
                if (local == null) { ShowTest(T("L'assistente locale si prova dalle impostazioni di un'app che ce l'ha.", "The local assistant is tested from the settings of an app that has it."), Grey); return; }
                if (downloading) { ShowTest(T("Attendi la fine dello scaricamento.", "Wait for the download to finish."), ErrColor); return; }
                if (local.Missing(LocalId(), chGpu.Checked) > 0) { ShowTest(T("L'assistente locale non è ancora scaricato: premi Scarica.", "The local assistant is not downloaded yet: press Download."), ErrColor); return; }
                SetLocal();
                host.Set("ai.local.crashes", "0");
                local.Stop();   // riparte con il modello e la variante scelti qui
                usedLocal = true;
                e = local.Engine;
            }
            else if (rClaude.Checked) e = new ClaudeEngine { ApiKey = tClaudeKey.Text.Trim(), Model = ClaudeModel, Effort = Effort };
            else if (rOpen.Checked)
            {
                string url = tUrl.Text.Trim();
                e = new OpenAiEngine { BaseUrl = url, ApiKey = tKey.Text.Trim(), Model = cModel.Text.Trim(), Local = AiCore.IsLocalUrl(url) };
            }
            else if (rCode.Checked) e = new ClaudeCodeEngine { Model = CodeModel, ConfigDir = SelectedAccount() };
            else return;

            var req = AiRequest.Simple("Reply with exactly the word OK and nothing else.", "Test");
            if (!rLocal.Checked) req.MaxTokens = 64;
            var cts = testCts = new CancellationTokenSource();
            btTest.Text = T("Ferma la prova", "Stop the test");
            ShowTest(string.Format(T("Prova di {0} in corso…", "Testing {0}…"), e.Name)
                     + (rLocal.Checked ? " " + T("La prima volta può richiedere un minuto.", "The first time it can take a minute.") : ""), Grey);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Work(delegate
            {
                AiResult r;
                try { r = e.Run(req, null, cts.Token); }
                catch (Exception ex) { r = new AiResult { Error = ex.Message }; }
                double secs = sw.Elapsed.TotalSeconds;
                Post(delegate
                {
                    testCts = null;
                    btTest.Enabled = true;
                    btTest.Text = T("Prova connessione", "Test connection");
                    if (r.Cancelled) ShowTest(T("Prova fermata.", "Test stopped."), Grey);
                    else if (r.Ok) ShowTest(string.Format(T("Funziona: {0} ha risposto in {1} s.", "It works: {0} answered in {1} s."), e.Name, secs.ToString("0.0")), OkColor);
                    else ShowTest(r.Error, ErrColor);
                });
            });
        }

        void ShowTest(string text, Color c)
        {
            lTest.Text = text;
            lTest.ForeColor = c;
            tips.SetToolTip(lTest, text);   // un errore lungo si legge tutto passandoci sopra
        }

        static void Work(ThreadStart a) { new Thread(a) { IsBackground = true }.Start(); }

        // Esegue sul thread della finestra, se è ancora aperta
        void Post(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }
    }

    // Tabella dei segnaposti di questa sessione: cosa vede il servizio in rete e il valore vero, che resta sul PC.
    // Password e chiavi restano coperte finché l'utente non chiede di vederle.
    public sealed class AnonTableForm : Form
    {
        readonly List<Anonymizer.Entry> entries;
        readonly ListView list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, ShowItemToolTips = true };
        readonly CheckBox chSecrets = new CheckBox { AutoSize = true };

        int S(int v) { return (int)Math.Round(v * scale); }
        readonly float scale;

        // note: testo al posto di quello normale, se l'app tiene la tabella in un altro modo
        public AnonTableForm(Anonymizer anon, string note = null, float fontPt = 9f)
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f * fontPt / 9f;
            entries = anon.Entries();
            Text = AiCore.T("Dati nascosti ai servizi in rete", "Data hidden from online services");
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", fontPt);
            BackColor = Color.White;
            ClientSize = new Size(S(640), S(420));

            var intro = new Label
            {
                Location = new Point(S(16), S(12)), Size = new Size(S(608), S(64)), ForeColor = Color.DimGray, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Text = anon.Active
                    ? note ?? AiCore.T("Il servizio in rete riceve il segnaposto, mai il valore vero. Ci sono i dati del PC e quelli trovati finora nei testi, da quando hai aperto l'app. La tabella sta solo in memoria: si svuota quando chiudi l'app.",
                               "The online service gets the placeholder, never the real value. Here are the PC's data and those found so far in the texts, since you opened the app. The table is only in memory: it is emptied when you close the app.")
                    : AiCore.T("Attenzione: hai scelto di non nascondere i dati personali, quindi ai servizi in rete arrivano i valori veri. Qui sotto i dati del PC che l'app saprebbe nascondere.",
                               "Warning: you chose not to hide personal data, so online services get the real values. Below are the PC's data the app could hide.")
            };
            if (!anon.Active) intro.ForeColor = Color.Firebrick;

            list.Location = new Point(S(16), S(80)); list.Size = new Size(S(608), S(286));
            list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            list.Columns.Add(AiCore.T("Segnaposto", "Placeholder"), 150);
            list.Columns.Add(AiCore.T("Tipo", "Kind"), 160);
            list.Columns.Add(AiCore.T("Valore vero", "Real value"), 270);

            chSecrets.Text = AiCore.T("Mostra password e chiavi", "Show passwords and keys");
            chSecrets.Location = new Point(S(16), S(382)); chSecrets.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            chSecrets.Visible = entries.Any(e => e.Secret);
            chSecrets.CheckedChanged += delegate { Fill(); };

            var close = new Button { Text = AiCore.T("Chiudi", "Close"), Size = new Size(S(90), S(30)), Location = new Point(S(534), S(378)),
                                     Anchor = AnchorStyles.Bottom | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { intro, list, chSecrets, close });
            AcceptButton = close; CancelButton = close;
            Fill();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            MinimumSize = new Size(Width * 2 / 3, Height * 2 / 3);
            // le colonne di una ListView non seguono da sole la scala dei DPI
            int w = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            list.Columns[0].Width = w * 26 / 100;
            list.Columns[1].Width = w * 28 / 100;
            list.Columns[2].Width = w - list.Columns[0].Width - list.Columns[1].Width;
        }

        void Fill()
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var e in entries)
            {
                string v = e.Secret && !chSecrets.Checked ? "••••••••" : e.Value.Replace("\r", "").Replace("\n", " ");
                var it = new ListViewItem(new[] { e.Holder, KindName(e.Kind), v });
                it.ToolTipText = v.Length > 300 ? v.Substring(0, 300) + "…" : v;
                list.Items.Add(it);
            }
            list.EndUpdate();
        }

        // Il tipo in parole; quelli aggiunti dalle app e non elencati qui restano con la loro sigla
        static string KindName(string kind)
        {
            switch (kind)
            {
                case "PC": return AiCore.T("Nome di un PC", "PC name");
                case "DOMAIN": return AiCore.T("Dominio", "Domain");
                case "USER": return AiCore.T("Utente di Windows", "Windows user");
                case "NOME_UTENTE": return AiCore.T("Nome completo", "Full name");
                case "SID": return AiCore.T("Identificativo utente", "User identifier");
                case "WIFI": return AiCore.T("Rete Wi-Fi", "Wi-Fi network");
                case "DISPOSITIVO": return AiCore.T("Dispositivo", "Device");
                case "CONDIVISIONE": return AiCore.T("Cartella condivisa", "Shared folder");
                case "HOST": return AiCore.T("Nome in rete", "Network name");
                case "MAC": return AiCore.T("Indirizzo MAC", "MAC address");
                case "DUID": return AiCore.T("Identificativo DHCPv6", "DHCPv6 identifier");
                case "IPV6": return AiCore.T("Indirizzo IPv6", "IPv6 address");
                case "IP_PUB": return AiCore.T("IP pubblico", "Public IP");
                case "IP_LAN": return AiCore.T("IP di casa", "Home IP");
                case "GUID": return AiCore.T("Identificativo", "Identifier");
                case "FILE": return AiCore.T("Nome di un file", "File name");
                case "EMAIL": return AiCore.T("Email", "Email");
                case "TEL": return AiCore.T("Telefono", "Phone");
                case "INDIRIZZO": return AiCore.T("Indirizzo", "Street address");
                case "CF": return AiCore.T("Codice fiscale", "Italian tax code");
                case "PIVA": return AiCore.T("Partita IVA", "VAT number");
                case "CI": return AiCore.T("Carta d'identità", "Identity card");
                case "TESSERA_SAN": return AiCore.T("Tessera sanitaria", "Health card");
                case "PATENTE": return AiCore.T("Patente", "Driving licence");
                case "PASSAPORTO": return AiCore.T("Passaporto", "Passport");
                case "TARGA": return AiCore.T("Targa", "Number plate");
                case "IBAN": return "IBAN";
                case "CARTA": return AiCore.T("Carta di credito", "Credit card");
                case "TOKEN": return AiCore.T("Codice in un indirizzo web", "Code in a web address");
                case "SEGRETO": return AiCore.T("Chiave API", "API key");
                case "PASSWORD": return AiCore.T("Password", "Password");
                case "CHIAVE_PRIVATA": return AiCore.T("Chiave privata", "Private key");
                case "PRIVATO": return AiCore.T("Parola riservata", "Private word");
                default: return kind;
            }
        }
    }
}
