// Assistente musicale: un modello linguistico che compone e modifica la musica in notazione ABC.
// L'utente scrive (o detta) cosa vuole ("componi un valzer", "aggiungi un basso"), il modello riceve il brano
// attuale in ABC e risponde con un messaggio e, se cambia la musica, il brano completo in un blocco ```abc.
//   - Claude Code: il programma installato sul PC, con l'abbonamento dell'utente (niente chiave API).
//   - Claude: API Anthropic (POST /v1/messages), con la chiave dell'utente.
//   - Compatibile OpenAI: POST <url>/chat/completions (OpenAI, OpenRouter, Ollama, LM Studio...), modello con visione.
// Stesso schema di CorbolPad e CorbolIp. Niente SDK: HTTP e JSON a mano, con JavaScriptSerializer.
// Compatibile con il compilatore csc di .NET Framework 4.x (C# 5).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Corbol;

namespace CorbolMusic
{
    // Chiavi API in settings.txt cifrate con DPAPI: le legge solo lo stesso utente Windows sullo stesso PC
    static class Secret
    {
        // Non cambia con il nome dell'app (prima AppImg): con questa sono cifrate le chiavi già salvate
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CorbolSound.ai.v1");   // nome vecchio (CorbolSound): con questa sono cifrate le chiavi già salvate

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            return "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));
        }

        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored) || !stored.StartsWith("dpapi:")) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored.Substring(6)), Entropy, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }
    }

    // Impostazioni dell'assistente. Quelle dei servizi (servizio scelto, chiavi, modelli, anonimizzazione) stanno
    // nelle impostazioni comuni delle app Corbol (CorbolAi.cs, AiStore) se l'utente le condivide ("ai.shared"),
    // altrimenti in settings.txt (chiavi "ai.*"). Il resto (modello locale, impostazioni proprie di CorbolMusic) è sempre qui.
    static class AiSettings
    {
        public const string Claude = "claude", ClaudeCode = "claudecode", OpenAi = "openai";

        // Impostazioni comuni a tutte le app Corbol? Chi aveva già configurato l'assistente tiene le sue finché non sceglie;
        // per chi parte da zero sono comuni.
        public static bool Shared
        {
            get { return Settings.Get("ai.shared", Settings.Get("ai.provider", null) == null); }
            set { Settings.Set("ai.shared", value); }
        }

        static string G(string key, string def) { return Shared && AiStore.IsShared(key) ? AiStore.Get(key, def) : Settings.Get("ai." + key, def); }
        static void S(string key, string v) { if (Shared && AiStore.IsShared(key)) AiStore.Set(key, v); else Settings.Set("ai." + key, v); }
        static string GSecret(string key) { return Shared ? AiStore.GetSecret(key) : Secret.Unprotect(Settings.Get("ai." + key, "")); }
        static void SSecret(string key, string v) { if (Shared) AiStore.SetSecret(key, v); else Settings.Set("ai." + key, Secret.Protect(v)); }

        public static string Provider { get { return G("provider", ClaudeCode); } set { S("provider", value); } }
        public static string ClaudeKey { get { return GSecret("claude.key"); } set { SSecret("claude.key", value); } }
        public static string ClaudeModel { get { return G("claude.model", ClaudeEngine.DefaultModel); } set { S("claude.model", value); } }
        public static string ClaudeCodeModel { get { return G("claudecode.model", ""); } set { S("claudecode.model", value); } }
        // Claude Code: account da usare = cartella di configurazione (CLAUDE_CONFIG_DIR); vuoto = predefinito
        public static string ClaudeCodeConfig { get { return G("claudecode.config", ""); } set { S("claudecode.config", value); } }
        // Servizio compatibile OpenAI: uno di AiPresets (Mistral, OpenAI...) o "" = indirizzo scritto a mano
        public static string OpenAiPreset { get { return G("openai.preset", ""); } set { S("openai.preset", value); } }
        public static string OpenAiUrl { get { return G("openai.url", "https://api.openai.com/v1"); } set { S("openai.url", value); } }
        public static string OpenAiKey { get { return GSecret("openai.key"); } set { SSecret("openai.key", value); } }
        public static string OpenAiModel { get { return G("openai.model", ""); } set { S("openai.model", value); } }
        // Claude Code può cercare e leggere siti internet (spento all'inizio)
        public static bool ClaudeCodeWeb { get { return G("claudecode.web", "0") == "1"; } set { S("claudecode.web", value ? "1" : "0"); } }
        // Dati personali verso i servizi in rete: "standard" (predefinito), "max" o "off"; parole riservate dell'utente
        public static string AnonLevel { get { return G("anon.level", Anonymizer.Standard); } set { S("anon.level", value); } }
        public static string AnonWords { get { return G("anon.words", ""); } set { S("anon.words", value); } }
        // La ricerca su internet è davvero in uso: con Claude Code e il permesso dato
        public static bool WebActive { get { return Provider == ClaudeCode && ClaudeCodeWeb; } }

        // Tabella dei segnaposti di questa sessione: la stessa per tutte le richieste, così lo stesso valore resta lo
        // stesso segnaposto (anche nello storico rimandato). Si rifà solo se cambiano livello o parole riservate.
        static Anonymizer anon;
        static string anonKey;
        public static Anonymizer Anon
        {
            get
            {
                string k = AnonLevel + "|" + AnonWords;
                lock (typeof(AiSettings))
                {
                    if (anon == null || anonKey != k) { anon = Shared ? AiStore.NewAnonymizer(AnonLevel) : NewAnonymizer(AnonLevel, AnonWords); anonKey = k; }
                    return anon;
                }
            }
        }

        static Anonymizer NewAnonymizer(string level, string words)
        {
            var a = new Anonymizer(level);
            foreach (var w in words.Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                if (w.Trim().Length > 1) a.Words.Add(w.Trim());
            a.AddKnown();
            return a;
        }

        // Motore configurato, o null con il motivo in "missing". Verso i servizi in rete i dati personali partono
        // come segnaposti (AnonEngine), se l'anonimizzazione è accesa.
        public static IAiEngine Create(out string missing)
        {
            var e = CreateRaw(out missing);
            return e == null ? null : AnonEngine.Wrap(e, Anon);
        }

        static IAiEngine CreateRaw(out string missing)
        {
            missing = null;
            // scelto in un'altra app con le impostazioni comuni: qui non c'è, e non si passa da soli a un servizio in rete
            if (Provider == "local")
            {
                missing = L.T("L'assistente locale non c'è in CorbolMusic: scegli un altro servizio nelle impostazioni dell'assistente.",
                              "The local assistant is not available in CorbolMusic: choose another service in the assistant settings.");
                return null;
            }
            if (Provider == Claude)
            {
                string key = ClaudeKey;
                if (key.Length > 0) return new ClaudeEngine { ApiKey = key, Model = ClaudeModel };
                missing = L.T("Manca la chiave API di Claude.", "The Claude API key is missing.");
                return null;
            }
            if (Provider == OpenAi)
            {
                if (OpenAiModel.Length > 0 && OpenAiUrl.Length > 0)
                    return new OpenAiEngine { BaseUrl = OpenAiUrl, ApiKey = OpenAiKey, Model = OpenAiModel, Local = AiCore.IsLocalUrl(OpenAiUrl) };
                missing = L.T("Manca l'indirizzo o il modello del servizio compatibile OpenAI.", "The OpenAI-compatible service address or model is missing.");
                return null;
            }
            return new ClaudeCodeEngine { Model = ClaudeCodeModel, ConfigDir = ClaudeCodeConfig, Web = ClaudeCodeWeb };
        }

        public static string Describe()
        {
            if (Provider == Claude) return "Claude API · " + ClaudeModel;
            if (Provider == OpenAi)
            {
                var p = AiPresets.ByUrl(OpenAiUrl);
                return (OpenAiModel.Length > 0 ? OpenAiModel : "OpenAI") + " · " + (p != null ? p.Name : OpenAiUrl);
            }
            return "Claude Code" + (ClaudeCodeModel.Length > 0 ? " · " + ClaudeCodeModel : "") + " · " + (ClaudeCodeEngine.AccountEmail(ClaudeCodeConfig) ?? L.T("login non fatto", "not logged in"));
        }
    }

    // Ricerca su internet dell'assistente (Claude Code, se l'utente lo permette): pallino verde e note da mostrare
    static class AiWeb
    {
        static Bitmap dot;

        // Pallino verde da mettere dove si apre l'assistente quando la ricerca su internet è attiva
        public static Bitmap Dot(int px)
        {
            if (dot != null && dot.Width == px) return dot;
            var b = new Bitmap(px, px);
            using (var g = Graphics.FromImage(b))
            using (var br = new SolidBrush(Color.FromArgb(34, 197, 94)))
            using (var pen = new Pen(Color.FromArgb(21, 128, 61)))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(br, 0.5f, 0.5f, px - 1.5f, px - 1.5f);
                g.DrawEllipse(pen, 0.5f, 0.5f, px - 1.5f, px - 1.5f);
            }
            return dot = b;
        }

        public static string Tip { get { return L.T("Ricerca su internet attiva: l'assistente può cercare e leggere siti", "Internet search on: the assistant can search and read websites"); } }

        public static string Welcome
        {
            get
            {
                return L.T("Ricerca su internet attiva: per rispondere l'assistente può cercare e leggere siti (si cambia nelle impostazioni dell'assistente).",
                           "Internet search is on: to answer, the assistant can search and read websites (change it in the assistant settings).");
            }
        }

        // Nota per una ricerca o una pagina aperta dall'assistente ("search:<cosa>" o "fetch:<indirizzo>", da ClaudeCodeEngine.ToolUse)
        public static string Note(string use)
        {
            bool fetch = use.StartsWith("fetch:");
            string what = use.Substring(use.IndexOf(':') + 1).Trim();
            if (what.Length > 120) what = what.Substring(0, 120) + "…";
            if (fetch) return what.Length == 0 ? L.T("(apre una pagina)", "(opens a page)") : L.F("(apre {0})", "(opens {0})", what);
            return what.Length == 0 ? L.T("(cerca su internet)", "(searches the internet)") : L.F("(cerca su internet: «{0}»)", "(searches the internet: “{0}”)", what);
        }
    }

    // Finestra delle impostazioni dell'assistente
    class AiSettingsForm : Form
    {
        readonly CheckBox chWeb = new CheckBox();
        readonly RadioButton rCode = new RadioButton(), rClaude = new RadioButton(), rOpen = new RadioButton();
        readonly ComboBox cCodeModel = new ComboBox(), cClaudeModel = new ComboBox();
        readonly ComboBox cCodeAccount = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly List<string> accountDirs = new List<string>();   // cartella di ogni voce di cCodeAccount ("" = predefinito)
        readonly Label lAccount = new Label { AutoSize = false, ForeColor = Color.DimGray };
        static readonly Color ErrColor = Color.Firebrick;
        readonly TextBox tClaudeKey = new TextBox { UseSystemPasswordChar = true }, tUrl = new TextBox(), tKey = new TextBox { UseSystemPasswordChar = true }, tModel = new TextBox();
        readonly CheckBox chShared = new CheckBox();
        // servizio compatibile OpenAI già pronto (Mistral, OpenAI...) e dati personali verso i servizi in rete
        readonly ComboBox cPreset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox cAnon = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly TextBox tWords = new TextBox();
        static readonly string[] AnonLevels = { Anonymizer.Standard, Anonymizer.Max, Anonymizer.Off };

        public AiSettingsForm()
        {
            Text = L.T("Assistente IA", "AI assistant");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.White;
            ClientSize = new Size(480, 532);   // 92 in più per la riga Account di Claude Code

            var intro = new Label
            {
                AutoSize = true, MaximumSize = new Size(440, 0), Location = new Point(20, 14), ForeColor = Color.DimGray,
                Text = L.T("L'assistente compone e modifica la musica in notazione ABC. Riceve solo le tue richieste, il brano aperto, i nomi delle altre schede e i brani di quelle che nomini. Con Claude Code, se lo permetti, può anche cercare su internet.",
                           "The assistant composes and edits music in ABC notation. It only gets your requests, the open tune, the names of the other tabs and the tunes of the ones you name. With Claude Code, if you allow it, it can also search the internet.")
            };
            // le opzioni partono sotto il testo introduttivo, qualunque sia la sua altezza (lingua, righe)
            int y = intro.Top + intro.GetPreferredSize(new Size(440, 0)).Height + 16;
            rCode.Text = L.T("Claude Code (abbonamento Claude, nessuna chiave)", "Claude Code (Claude subscription, no key)");
            rCode.Location = new Point(20, y); rCode.AutoSize = true;
            var lCodeModel = new Label { Text = L.T("Modello:", "Model:"), AutoSize = true, Location = new Point(40, y + 30) };
            cCodeModel.Location = new Point(140, y + 26); cCodeModel.Width = 200;
            cCodeModel.Items.Add(L.T("(predefinito)", "(default)")); cCodeModel.Items.AddRange(ClaudeCodeEngine.Models);
            // account: uno per ogni login di Claude Code
            var lCodeAcc = new Label { Text = L.T("Account:", "Account:"), AutoSize = true, Location = new Point(40, y + 60) };
            cCodeAccount.Location = new Point(140, y + 56); cCodeAccount.Width = 310;
            cCodeAccount.DropDown += delegate { FillAccounts(SelectedAccount()); };   // dopo il login nella finestra compare l'email
            var btAddAcc = new Button { Text = L.T("Aggiungi...", "Add..."), Location = new Point(140, y + 86), Size = new Size(110, 26) };
            var btLoginAcc = new Button { Text = L.T("Accedi di nuovo...", "Log in again..."), Location = new Point(258, y + 86), Size = new Size(150, 26) };
            btAddAcc.Click += delegate { AddAccount(); };
            btLoginAcc.Click += delegate { LoginAgain(); };
            lAccount.Location = new Point(140, y + 116); lAccount.Size = new Size(310, 34); lAccount.Font = Font;
            // internet: solo per Claude Code, spento all'inizio
            chWeb.Text = L.T("Permetti di cercare e leggere siti internet", "Allow searching and reading websites");
            chWeb.Location = new Point(40, y + 154); chWeb.AutoSize = true;
            var lWeb = new Label
            {
                Text = L.T("Parole della tua richiesta possono arrivare al motore di ricerca e ai siti aperti. Le informazioni trovate in rete vanno controllate.",
                           "Words from your request may reach the search engine and the sites opened. Check information found online."),
                AutoSize = true, MaximumSize = new Size(400, 0), Location = new Point(58, y + 178), ForeColor = Color.DimGray, Font = Font
            };
            Controls.AddRange(new Control[] { chWeb, lWeb });
            y += 178 + lWeb.GetPreferredSize(new Size(400, 0)).Height + 14;
            rClaude.Text = L.T("Claude (API Anthropic, con chiave)", "Claude (Anthropic API, with key)");
            rClaude.Location = new Point(20, y); rClaude.AutoSize = true;
            var lCk = new Label { Text = L.T("Chiave API:", "API key:"), AutoSize = true, Location = new Point(40, y + 30) };
            tClaudeKey.Location = new Point(140, y + 26); tClaudeKey.Width = 310;
            var lCm = new Label { Text = L.T("Modello:", "Model:"), AutoSize = true, Location = new Point(40, y + 60) };
            cClaudeModel.Location = new Point(140, y + 56); cClaudeModel.Width = 200; cClaudeModel.Items.AddRange(ClaudeEngine.Models);
            y += 94;
            rOpen.Text = L.T("Compatibile OpenAI (Mistral, OpenAI, OpenRouter, Ollama, LM Studio...)", "OpenAI-compatible (Mistral, OpenAI, OpenRouter, Ollama, LM Studio...)");
            rOpen.Location = new Point(20, y); rOpen.AutoSize = true;
            var lP = new Label { Text = L.T("Servizio:", "Service:"), AutoSize = true, Location = new Point(40, y + 30) };
            cPreset.Location = new Point(140, y + 26); cPreset.Width = 200;
            foreach (var pr in AiPresets.All) cPreset.Items.Add(pr.Name + (pr.Local ? " " + L.T("(sul PC)", "(on this PC)") : ""));
            cPreset.Items.Add(L.T("Altro (indirizzo a mano)", "Other (type the address)"));
            cPreset.SelectionChangeCommitted += delegate { PresetChosen(); };
            var lU = new Label { Text = L.T("Indirizzo:", "Address:"), AutoSize = true, Location = new Point(40, y + 60) };
            tUrl.Location = new Point(140, y + 56); tUrl.Width = 310;
            var lK = new Label { Text = L.T("Chiave API:", "API key:"), AutoSize = true, Location = new Point(40, y + 90) };
            tKey.Location = new Point(140, y + 86); tKey.Width = 310;
            var lM = new Label { Text = L.T("Modello:", "Model:"), AutoSize = true, Location = new Point(40, y + 120) };
            tModel.Location = new Point(140, y + 116); tModel.Width = 200;
            y += 156;
            // ---- dati personali verso i servizi in rete (catalogo dei segnaposti di CorbolAi.cs) ----
            var lAnon = new Label { Text = L.T("Dati personali:", "Personal data:"), AutoSize = true, Location = new Point(20, y + 4) };
            cAnon.Location = new Point(140, y); cAnon.Width = 310;
            cAnon.Items.AddRange(new object[] {
                L.T("Nascondili ai servizi in rete (consigliato)", "Hide them from online services (recommended)"),
                L.T("Nascondi tutto, anche IP di casa e nomi dei file", "Hide everything, also home IPs and file names"),
                L.T("Non nasconderli", "Do not hide them") });
            var lWords = new Label { Text = L.T("Parole riservate:", "Private words:"), AutoSize = true, Location = new Point(20, y + 34) };
            tWords.Location = new Point(140, y + 30); tWords.Width = 310;
            var lAnonNote = new Label
            {
                Text = L.T("Nome del PC e dell'utente, email, telefoni, IBAN, codici fiscali, chiavi API... partono come segnaposti ([PC_1]) e nella risposta tornano veri, solo qui. Le parole riservate (separate da ;) per esempio nomi di clienti o dell'azienda. Con un servizio sul PC (Ollama, LM Studio) i dati non escono e non serve nasconderli.",
                           "PC and user name, emails, phone numbers, IBANs, tax codes, API keys... leave as placeholders ([PC_1]) and come back real in the answer, only here. Private words (separated by ;) for example names of customers or of the company. With a service on this PC (Ollama, LM Studio) data does not leave it and need not be hidden."),
                AutoSize = true, MaximumSize = new Size(430, 0), Location = new Point(20, y + 58), ForeColor = Color.DimGray, Font = Font
            };
            y += 58 + lAnonNote.GetPreferredSize(new Size(430, 0)).Height + 14;
            // impostazioni comuni a tutte le app Corbol (CorbolAi.cs, AiStore)
            chShared.Text = L.T("Stesse impostazioni in tutte le app Corbol", "Same settings in all Corbol apps");
            chShared.AutoSize = true; chShared.Location = new Point(20, y);
            new ToolTip().SetToolTip(chShared, L.T("Servizio, chiavi, modelli e dati personali valgono anche per CorbolIp e le altre app che le condividono.",
                                                   "Service, keys, models and personal data also apply to CorbolIp and the other apps that share them."));
            chShared.CheckedChanged += delegate { if (!loading) SharedChanged(); };
            Controls.Add(chShared);
            y += 30;
            ClientSize = new Size(ClientSize.Width, Math.Max(ClientSize.Height, y + 60));   // posto anche per la riga di internet

            var ok = new Button { Text = "OK", Size = new Size(90, 30), Location = new Point(ClientSize.Width - 200, ClientSize.Height - 44) };
            var cancel = new Button { Text = L.T("Annulla", "Cancel"), Size = new Size(90, 30), Location = new Point(ClientSize.Width - 104, ClientSize.Height - 44), DialogResult = DialogResult.Cancel };
            ok.Click += delegate { SaveAll(); DialogResult = DialogResult.OK; Close(); };
            cancel.Click += delegate { Close(); };
            AcceptButton = ok; CancelButton = cancel;
            Controls.AddRange(new Control[] { lCodeAcc, cCodeAccount, btAddAcc, btLoginAcc, lAccount });
            Controls.AddRange(new Control[] { intro, rCode, lCodeModel, cCodeModel, rClaude, lCk, tClaudeKey, lCm, cClaudeModel,
                                              rOpen, lU, tUrl, lK, tKey, lM, tModel, ok, cancel });
            Controls.AddRange(new Control[] { lP, cPreset, lAnon, cAnon, lWords, tWords, lAnonNote });

            loading = true;
            chShared.Checked = AiSettings.Shared;
            loading = false;
            LoadServices();
        }

        bool loading;

        // Le impostazioni dei servizi (comuni o di CorbolMusic, secondo AiSettings.Shared)
        void LoadServices()
        {
            string p = AiSettings.Provider;
            rCode.Checked = p == AiSettings.ClaudeCode; rClaude.Checked = p == AiSettings.Claude; rOpen.Checked = p == AiSettings.OpenAi;
            string cm = AiSettings.ClaudeCodeModel;
            if (cm.Length == 0) cCodeModel.SelectedIndex = 0; else cCodeModel.Text = cm;
            FillAccounts(AiSettings.ClaudeCodeConfig);
            chWeb.Checked = AiSettings.ClaudeCodeWeb;
            tClaudeKey.Text = AiSettings.ClaudeKey;
            cClaudeModel.Text = AiSettings.ClaudeModel;
            tUrl.Text = AiSettings.OpenAiUrl; tKey.Text = AiSettings.OpenAiKey; tModel.Text = AiSettings.OpenAiModel;
            var pr = AiPresets.ByUrl(AiSettings.OpenAiUrl);
            cPreset.SelectedIndex = pr != null ? Array.IndexOf(AiPresets.All, pr) : AiPresets.All.Length;
            cAnon.SelectedIndex = Math.Max(0, Array.IndexOf(AnonLevels, AiSettings.AnonLevel));
            tWords.Text = AiSettings.AnonWords.Replace("\n", "; ");
        }

        // Spunta "Stesse impostazioni in tutte le app": se le altre app hanno già scelto un servizio si mostrano le
        // loro; se no restano queste, che diventeranno comuni con OK. Togliendola si torna a quelle di CorbolMusic.
        void SharedChanged()
        {
            bool was = AiSettings.Shared;
            AiSettings.Shared = chShared.Checked;
            if (!chShared.Checked || AiStore.Exists) LoadServices();
            AiSettings.Shared = was;   // si salva solo con OK
        }

        // Scelto un servizio già pronto: indirizzo e, se manca, un modello d'esempio
        void PresetChosen()
        {
            int i = cPreset.SelectedIndex;
            if (i < 0 || i >= AiPresets.All.Length) return;
            var pr = AiPresets.All[i];
            tUrl.Text = pr.Url;
            if (tModel.Text.Trim().Length == 0 || AiPresets.All.Any(x => x.ModelHint == tModel.Text.Trim())) tModel.Text = pr.ModelHint;
            rOpen.Checked = true;
        }

        // Finestra più alta dello schermo (portatili, scala alta): il contenuto scorre, OK e Annulla restano in fondo
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);   // qui la scala per i DPI è già applicata
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            var ok = AcceptButton as Control;
            if (ok == null) return;
            int border = Height - ClientSize.Height;
            if (ok.Bottom + 14 + border <= wa.Height) return;   // ci sta (Windows accorcia da solo le finestre più alte dello schermo)
            IButtonControl accept = AcceptButton, cancel = CancelButton;
            int footTop = ok.Top - 8;
            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var foot = new Panel { Dock = DockStyle.Bottom };
            SuspendLayout();
            foreach (Control c in Controls.Cast<Control>().ToList())
            {
                if (c.Top >= footTop) { c.Top -= footTop; foot.Controls.Add(c); }
                else body.Controls.Add(c);
            }
            foot.Height = foot.Controls.Cast<Control>().Max(c => c.Bottom) + 14;
            Controls.Add(body);
            Controls.Add(foot);   // aggiunto dopo: si aggancia in basso per primo, il corpo riempie il resto
            AcceptButton = accept; CancelButton = cancel;   // spostando i pulsanti in un altro contenitore si perdono
            ClientSize = new Size(ClientSize.Width + SystemInformation.VerticalScrollBarWidth, wa.Height - border);
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top);
            ResumeLayout();
        }

        // ---------- account di Claude Code (uno per ogni login, ognuno nella sua cartella di configurazione) ----------

        string SelectedAccount()
        {
            int i = cCodeAccount.SelectedIndex;
            return i >= 0 && i < accountDirs.Count ? accountDirs[i] : "";
        }

        void FillAccounts(string select)
        {
            cCodeAccount.Items.Clear();
            accountDirs.Clear();
            foreach (var a in ClaudeCodeEngine.Accounts()) { cCodeAccount.Items.Add(a.Label); accountDirs.Add(a.Dir); }
            int i = accountDirs.FindIndex(x => string.Equals(x, select ?? "", StringComparison.OrdinalIgnoreCase));
            if (i < 0 && !string.IsNullOrEmpty(select))
            {
                // cartella salvata che non è più tra quelle trovate: si mostra lo stesso
                cCodeAccount.Items.Add(select); accountDirs.Add(select);
                i = accountDirs.Count - 1;
            }
            cCodeAccount.SelectedIndex = Math.Max(0, i);
        }

        void AccountNote(string text, bool error)
        {
            lAccount.Text = text;
            lAccount.ForeColor = error ? ErrColor : Color.DimGray;
        }

        // Chiede un nome, crea la cartella e apre Claude Code per il login con l'altro account
        void AddAccount()
        {
            string name = Prompt(L.T("Nome del nuovo account (es. lavoro). Si apre Claude Code in una finestra: fai il login con l'altra utenza, poi chiudi la finestra.",
                                     "Name of the new account (e.g. work). Claude Code opens in a window: log in with the other account, then close the window."));
            if (name == null) return;
            string err;
            string dir = ClaudeCodeEngine.AddAccount(name, out err);
            if (dir == null) { AccountNote(err, true); return; }
            FillAccounts(dir);
            AccountNote(L.T("Fai il login nella finestra di Claude Code; poi riapri l'elenco Account per vedere l'email.",
                            "Log in in the Claude Code window; then reopen the Account list to see the email."), false);
        }

        void LoginAgain()
        {
            string exe = ClaudeCodeEngine.FindExe();
            if (exe == null) { AccountNote(L.T("Claude Code non è installato su questo PC.", "Claude Code is not installed on this PC."), true); return; }
            try { ClaudeCodeEngine.OpenLogin(exe, SelectedAccount()); }
            catch (Exception ex) { AccountNote(ex.Message, true); return; }
            AccountNote(L.T("Nella finestra di Claude Code scrivi /login ed entra con l'utenza giusta, poi riapri l'elenco Account.",
                            "In the Claude Code window type /login and sign in with the right account, then reopen the Account list."), false);
        }

        string Prompt(string text)
        {
            using (var f = new Form { Text = Text, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                                      StartPosition = FormStartPosition.CenterParent, Font = Font, AutoScaleDimensions = new SizeF(96f, 96f), AutoScaleMode = AutoScaleMode.Dpi,
                                      ClientSize = new Size(400, 150), BackColor = Color.White })
            {
                var lbl = new Label { Text = text, AutoSize = false, Location = new Point(12, 10), Size = new Size(376, 54) };
                var txt = new TextBox { Location = new Point(12, 70), Width = 376 };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(196, 108), Size = new Size(92, 28) };
                var cancel = new Button { Text = L.T("Annulla", "Cancel"), DialogResult = DialogResult.Cancel, Location = new Point(296, 108), Size = new Size(92, 28) };
                f.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK ? txt.Text : null;
            }
        }

        void SaveAll()
        {
            AiSettings.Shared = chShared.Checked;   // prima di tutto: decide dove vanno le impostazioni qui sotto
            // con l'assistente locale scelto in un'altra app nessuna voce è segnata: la scelta comune resta com'è
            if (rCode.Checked || rClaude.Checked || rOpen.Checked)
                AiSettings.Provider = rClaude.Checked ? AiSettings.Claude : rOpen.Checked ? AiSettings.OpenAi : AiSettings.ClaudeCode;
            AiSettings.ClaudeCodeModel = cCodeModel.SelectedIndex == 0 ? "" : cCodeModel.Text.Trim();
            AiSettings.ClaudeCodeConfig = SelectedAccount();
            AiSettings.ClaudeCodeWeb = chWeb.Checked;
            AiSettings.ClaudeKey = tClaudeKey.Text.Trim();
            AiSettings.ClaudeModel = cClaudeModel.Text.Trim().Length > 0 ? cClaudeModel.Text.Trim() : ClaudeEngine.DefaultModel;
            AiSettings.OpenAiUrl = tUrl.Text.Trim(); AiSettings.OpenAiKey = tKey.Text.Trim(); AiSettings.OpenAiModel = tModel.Text.Trim();
            var pr = AiPresets.ByUrl(tUrl.Text);
            AiSettings.OpenAiPreset = pr != null ? pr.Id : "";
            AiSettings.AnonLevel = AnonLevels[Math.Max(0, cAnon.SelectedIndex)];
            AiSettings.AnonWords = string.Join(";", tWords.Text.Split(';').Select(w => w.Trim()).Where(w => w.Length > 0));
            Settings.Save();
        }
    }
}
