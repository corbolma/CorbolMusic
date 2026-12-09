// Installer di CorbolMusic: un solo exe che contiene CorbolMusic.exe. Stesso schema delle altre app Corbol.
// Installa per l'utente corrente (nessun permesso di amministratore) in %LOCALAPPDATA%\Programs\CorbolMusic.
//   CorbolMusic-Setup.exe              -> finestra di installazione / aggiornamento
//   CorbolMusic-Setup.exe /silent      -> installazione silenziosa (menu Start, "Apri con" per i file musicali)
//   Uninstall.exe /uninstall           -> disinstallazione (registrata in Impostazioni > App)
// Compatibile con il compilatore csc di .NET Framework 4.x (C# 5).
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Installazione CorbolMusic")]

namespace CorbolMusic.Setup
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Func<string, bool> has = a => args.Any(x => x.Equals(a, StringComparison.OrdinalIgnoreCase));
            bool silent = has("/silent") || has("/s");
            L.Set(LangSetting()); // stessa lingua scelta nell'app, altrimenti quella di Windows
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if (has("/uninstall")) return Installer.Uninstall(silent) ? 0 : 1;
                if (silent)
                {
                    // In silenzioso non si torna mai a una versione più vecchia, salvo /force.
                    var inst = Installer.InstalledVersion();
                    if (inst != null && inst > Installer.Current && !has("/force")) return 3;
                    Installer.Install(Installer.DesktopShortcutExists(), Installer.AssociationsEnabled(), false);
                    return 0;
                }
                Application.Run(new SetupForm());
                return 0;
            }
            catch (Exception ex)
            {
                if (!silent) MessageBox.Show(L.T("Errore", "Error") + ": " + ex.Message, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
        }

        // "lang=..." da %APPDATA%\CorbolMusic\settings.txt (le impostazioni dell'app)
        static string LangSetting()
        {
            try
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CorbolMusic", "settings.txt");
                if (File.Exists(f))
                    foreach (var ln in File.ReadAllLines(f, Encoding.UTF8))
                        if (ln.StartsWith("lang=")) return ln.Substring(5).Trim();
            }
            catch { }
            return "auto";
        }
    }

    static class Installer
    {
        const string UninstKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CorbolMusic";

        public static readonly string InstallDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CorbolMusic");
        public static readonly string ExePath = Path.Combine(InstallDir, "CorbolMusic.exe");
        public static readonly string UninstallerPath = Path.Combine(InstallDir, "Uninstall.exe");
        static readonly string StartMenuLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "CorbolMusic.lnk");
        static readonly string DesktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "CorbolMusic.lnk");

        public static readonly Version Current = Version.Parse(AppVersion.Text);

        // Versione realmente installata: letta dall'exe (non solo dal registro), null se non installata.
        public static Version InstalledVersion()
        {
            if (!File.Exists(ExePath)) return null;
            try
            {
                var fv = FileVersionInfo.GetVersionInfo(ExePath);
                if (fv.FileMajorPart + fv.FileMinorPart + fv.FileBuildPart > 0)
                    return new Version(fv.FileMajorPart, fv.FileMinorPart, fv.FileBuildPart);
            }
            catch { }
            using (var k = Registry.CurrentUser.OpenSubKey(UninstKey))
            {
                Version v;
                string s = k != null ? k.GetValue("DisplayVersion") as string : null;
                return s != null && Version.TryParse(s, out v) ? v : new Version(0, 0, 0);
            }
        }

        public static string V(Version v) { return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build); }

        public static bool DesktopShortcutExists() { return File.Exists(DesktopLnk) || InstalledVersion() == null; }

        // "Apri con CorbolMusic" per i file musicali: attivo di default, in un aggiornamento si mantiene la scelta
        public static bool AssociationsEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(UninstKey))
                return k == null || !(k.GetValue("FileTypes") is int) || (int)k.GetValue("FileTypes") != 0;
        }

        // ---------- tipi di file (solo per l'utente corrente) ----------
        const string ClassesKey = @"Software\Classes";
        const string ProgId = "CorbolMusic.File";
        static readonly string[] Exts = { ".abc", ".mid", ".midi", ".musicxml", ".mxl" };

        static void RegisterAssociations()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(ClassesKey + "\\" + ProgId))
            {
                k.SetValue("", L.T("Brano musicale", "Music file"));
                using (var i = k.CreateSubKey("DefaultIcon")) i.SetValue("", "\"" + ExePath + "\",0");
                using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", "\"" + ExePath + "\" \"%1\"");
            }
            // "Apri con": l'app compare nell'elenco senza togliere il programma predefinito già scelto
            using (var k = Registry.CurrentUser.CreateSubKey(ClassesKey + @"\Applications\CorbolMusic.exe"))
            {
                k.SetValue("FriendlyAppName", "CorbolMusic");
                using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", "\"" + ExePath + "\" \"%1\"");
                using (var st = k.CreateSubKey("SupportedTypes")) foreach (var e in Exts) st.SetValue(e, "");
            }
            foreach (var e in Exts)
                using (var k = Registry.CurrentUser.CreateSubKey(ClassesKey + "\\" + e + @"\OpenWithProgids"))
                    k.SetValue(ProgId, new byte[0], RegistryValueKind.None);
            // .abc di solito non ha nessun programma: se è libero diventa di CorbolMusic
            using (var k = Registry.CurrentUser.CreateSubKey(ClassesKey + @"\.abc"))
            {
                string mine = k.GetValue("") as string;
                string machine = null;
                using (var m = Registry.ClassesRoot.OpenSubKey(".abc")) if (m != null) machine = m.GetValue("") as string;
                if (string.IsNullOrEmpty(mine) && (string.IsNullOrEmpty(machine) || machine == ProgId)) k.SetValue("", ProgId);
            }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
        }

        static void UnregisterAssociations()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(ClassesKey + "\\" + ProgId, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(ClassesKey + @"\Applications\CorbolMusic.exe", false); } catch { }
            foreach (var e in Exts)
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(ClassesKey + "\\" + e + @"\OpenWithProgids", true))
                        if (k != null) k.DeleteValue(ProgId, false);
                }
                catch { }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(ClassesKey + @"\.abc", true))
                    if (k != null && (k.GetValue("") as string) == ProgId) k.DeleteValue("", false);
            }
            catch { }
            try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);

        // Chiude CorbolMusic se è aperta: prima con garbo (chiede di salvare i brani cambiati e ricorda le schede), poi forzando.
        public static void CloseRunning(bool silent)
        {
            int session = Process.GetCurrentProcess().SessionId;
            Func<Process[]> mine = () => Process.GetProcessesByName("CorbolMusic").Where(p => p.SessionId == session).ToArray();
            if (mine().Length == 0) return;
            foreach (var p in mine())
                try { p.CloseMainWindow(); } catch { }
            // con la finestra dell'installer si lascia il tempo di rispondere a "Salvare le modifiche?"
            var until = DateTime.Now.AddSeconds(silent ? 8 : 60);
            while (mine().Length > 0 && DateTime.Now < until) Thread.Sleep(200);
            foreach (var p in mine())
                try { p.Kill(); p.WaitForExit(3000); } catch { }
        }

        public static void Install(bool desktop, bool associate, bool launch)
        {
            CloseRunning(!launch);
            Directory.CreateDirectory(InstallDir);

            using (var src = Assembly.GetExecutingAssembly().GetManifestResourceStream("CorbolMusic.payload"))
            {
                if (src == null) throw new InvalidOperationException("pacchetto CorbolMusic.exe mancante nell'installer");
                string tmp = ExePath + ".new";
                using (var dst = File.Create(tmp)) src.CopyTo(dst);
                if (File.Exists(ExePath)) File.Delete(ExePath);
                File.Move(tmp, ExePath);
            }

            string self = Application.ExecutablePath;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(UninstallerPath), StringComparison.OrdinalIgnoreCase))
                File.Copy(self, UninstallerPath, true);

            string desc = L.T("Comporre musica con l'IA: spartito, ascolto, lezioni", "Compose music with AI: score, playback, lessons");
            CreateShortcut(StartMenuLnk, ExePath, desc);
            if (desktop) CreateShortcut(DesktopLnk, ExePath, desc);
            else if (File.Exists(DesktopLnk)) File.Delete(DesktopLnk);
            if (associate) RegisterAssociations();
            else UnregisterAssociations();

            using (var k = Registry.CurrentUser.CreateSubKey(UninstKey))
            {
                k.SetValue("DisplayName", "CorbolMusic");
                k.SetValue("DisplayVersion", AppVersion.Text);
                k.SetValue("VersionMajor", Current.Major, RegistryValueKind.DWord);
                k.SetValue("VersionMinor", Current.Minor, RegistryValueKind.DWord);
                k.SetValue("Publisher", AppVersion.Author);
                k.SetValue("URLInfoAbout", AppVersion.RepoUrl);
                k.SetValue("DisplayIcon", ExePath + ",0");
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + UninstallerPath + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + UninstallerPath + "\" /uninstall /silent");
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)(new FileInfo(ExePath).Length / 1024 + new FileInfo(UninstallerPath).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("FileTypes", associate ? 1 : 0, RegistryValueKind.DWord); // scelta ricordata negli aggiornamenti
            }

            if (launch) Process.Start(new ProcessStartInfo(ExePath) { WorkingDirectory = InstallDir });
        }

        public static bool Uninstall(bool silent)
        {
            if (!silent && MessageBox.Show(L.T("Vuoi disinstallare CorbolMusic?\n\nSi cancellano le impostazioni e il SoundFont scaricato; i tuoi brani restano dove sono.",
                                               "Do you want to uninstall CorbolMusic?\n\nSettings and the downloaded SoundFont are deleted; your tunes stay where they are."),
                    L.T("Disinstalla CorbolMusic", "Uninstall CorbolMusic"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return false;

            CloseRunning(silent);
            foreach (var f in new[] { StartMenuLnk, DesktopLnk })
                try { if (File.Exists(f)) File.Delete(f); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstKey, false); } catch { }
            UnregisterAssociations();
            foreach (var d in new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CorbolMusic"),        // impostazioni, schede da riaprire
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CorbolMusic"),   // SoundFont scaricati
                Path.Combine(Path.GetTempPath(), "CorbolMusic-claudecode")
            })
                try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
            try { if (File.Exists(ExePath)) File.Delete(ExePath); } catch { }

            // L'uninstaller gira dalla cartella da eliminare: la cancella un cmd dopo la nostra uscita.
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + InstallDir + "\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetTempPath()
            });

            if (!silent) MessageBox.Show(L.T("CorbolMusic è stata disinstallata.", "CorbolMusic has been uninstalled."), L.T("Disinstalla CorbolMusic", "Uninstall CorbolMusic"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }

        static void CreateShortcut(string lnkPath, string target, string description)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
            var link = (IShellLinkW)new CShellLink();
            try
            {
                link.SetPath(target);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                link.SetDescription(description);
                link.SetIconLocation(target, 0);
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnkPath, true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class CShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }
    }

    class SetupForm : Form
    {
        readonly CheckBox cbAssoc, cbDesktop, cbLaunch;
        readonly Button btnInstall, btnCancel;
        readonly Label lblStatus;

        public SetupForm()
        {
            var installed = Installer.InstalledVersion();
            var cur = Installer.Current;
            string vi = installed != null ? Installer.V(installed) : null, vc = Installer.V(cur);
            string infoText, action;
            bool warn = false;
            if (installed == null)
            {
                action = L.T("Installa", "Install");
                infoText = L.T("CorbolMusic verrà installata solo per il tuo utente, senza permessi di amministratore, nella cartella:",
                               "CorbolMusic will be installed for your user only, without administrator rights, in the folder:");
            }
            else if (installed < cur)
            {
                action = L.T("Aggiorna", "Update");
                infoText = L.F("Aggiornamento dalla versione {0} alla {1}. Impostazioni, SoundFont e schede vengono mantenuti.",
                               "Update from version {0} to {1}. Your settings, SoundFont and tabs will be kept.", vi, vc);
            }
            else if (installed == cur)
            {
                action = L.T("Reinstalla", "Reinstall");
                infoText = L.F("La versione {0} è già installata. Puoi reinstallarla (impostazioni e schede vengono mantenute).",
                               "Version {0} is already installed. You can reinstall it (your settings and tabs will be kept).", vc);
            }
            else
            {
                action = L.T("Installa comunque", "Install anyway");
                warn = true;
                infoText = L.F("Attenzione: è installata una versione più recente ({0}). Questo installer contiene la {1}, più vecchia. Continuando la sostituirai.",
                           "Warning: a newer version ({0}) is installed. This installer contains the older {1}. Continuing will replace it.", vi, vc);
            }

            var accent = Color.FromArgb(124, 58, 237);
            Text = action + " CorbolMusic";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(96f, 96f); // layout pensato a 96 DPI, scalato in base allo schermo
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(470, 300);
            BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var header = new Panel { Dock = DockStyle.Top, Height = 86, BackColor = Color.FromArgb(46, 16, 101) };
            var pic = new PictureBox { Location = new Point(20, 15), Size = new Size(56, 56), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
            try { using (var ic = new Icon(Icon, 64, 64)) pic.Image = ic.ToBitmap(); } catch { }
            var title = new Label
            {
                Text = "CorbolMusic " + AppVersion.Text, ForeColor = Color.White, AutoSize = true,
                Font = new Font("Segoe UI Semibold", 15f), Location = new Point(88, 16), BackColor = Color.Transparent
            };
            var sub = new Label
            {
                Text = L.T("Comporre musica con l'IA, vedere lo spartito, ascoltarlo e imparare a suonarlo",
                           "Compose music with AI, see the score, listen to it and learn to play it"),
                ForeColor = Color.FromArgb(221, 214, 254),
                AutoSize = true, MaximumSize = new Size(370, 0), Location = new Point(90, 50), BackColor = Color.Transparent
            };
            header.Controls.AddRange(new Control[] { pic, title, sub });

            var info = new Label
            {
                Location = new Point(20, 100), AutoSize = true, MaximumSize = new Size(430, 0),
                Text = infoText, ForeColor = warn ? Color.FromArgb(190, 60, 0) : SystemColors.ControlText
            };
            var path = new Label
            {
                Location = new Point(20, 136), Size = new Size(430, 18), ForeColor = Color.DimGray,
                Text = Installer.InstallDir, AutoEllipsis = true
            };

            cbAssoc = new CheckBox
            {
                Text = L.T("Apri con CorbolMusic i file .abc, .mid e MusicXML", "Open .abc, .mid and MusicXML files with CorbolMusic"),
                Location = new Point(22, 164), AutoSize = true, Checked = Installer.AssociationsEnabled()
            };
            cbDesktop = new CheckBox { Text = L.T("Crea un collegamento sul desktop", "Create a desktop shortcut"), Location = new Point(22, 188), AutoSize = true, Checked = Installer.DesktopShortcutExists() };
            cbLaunch = new CheckBox { Text = L.T("Avvia CorbolMusic al termine", "Launch CorbolMusic when finished"), Location = new Point(22, 212), AutoSize = true, Checked = true };

            lblStatus = new Label { Location = new Point(20, 262), Size = new Size(240, 20), ForeColor = Color.DimGray };
            btnInstall = new Button { Text = action, Location = new Point(240, 256), MinimumSize = new Size(120, 30), AutoSize = true };
            btnCancel = new Button { Text = L.T("Annulla", "Cancel"), Location = new Point(366, 256), MinimumSize = new Size(90, 30), AutoSize = true, DialogResult = DialogResult.Cancel };
            btnInstall.Click += delegate { DoInstall(); };
            // DialogResult da solo non chiude: l'installer è la finestra principale, non un dialogo
            btnCancel.Click += delegate { Close(); };
            AcceptButton = btnInstall;
            CancelButton = btnCancel;

            // Piè di pagina: autore, licenza e link al progetto
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 30, BackColor = Color.FromArgb(244, 246, 249) };
            string owner = "© 2026 " + AppVersion.Author + "  ·  ";
            string lic = L.T("Licenza MIT", "MIT License");
            var credits = new LinkLabel
            {
                Text = owner + lic, AutoSize = true, Location = new Point(18, 7), ForeColor = Color.DimGray,
                LinkColor = accent, ActiveLinkColor = accent,
                LinkBehavior = LinkBehavior.AlwaysUnderline, BackColor = Color.Transparent
            };
            credits.LinkArea = new LinkArea(owner.Length, lic.Length);
            credits.LinkClicked += delegate { OpenUrl(AppVersion.RepoUrl + "/blob/main/LICENSE"); };
            var site = new LinkLabel
            {
                Text = "GitHub", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right,
                LinkColor = accent, ActiveLinkColor = accent,
                LinkBehavior = LinkBehavior.AlwaysUnderline, BackColor = Color.Transparent
            };
            site.LinkClicked += delegate { OpenUrl(AppVersion.RepoUrl); };
            footer.Controls.AddRange(new Control[] { credits, site });

            Controls.AddRange(new Control[] { header, info, path, cbAssoc, cbDesktop, cbLaunch, lblStatus, btnInstall, btnCancel, footer });

            // Dispone i controlli sotto il testo informativo, qualunque sia la sua altezza (righe, DPI)
            Load += delegate
            {
                header.Height = Math.Max(header.Height, sub.Bottom + 12);
                info.Top = header.Bottom + 14;
                int y = info.Bottom + 6;
                path.Top = y; y = path.Bottom + 12;
                foreach (var cb in new[] { cbAssoc, cbDesktop, cbLaunch }) { cb.Top = y; y = cb.Bottom + 4; }
                y += 14;
                btnInstall.Top = btnCancel.Top = y;
                btnCancel.Left = ClientSize.Width - 14 - btnCancel.Width;
                btnInstall.Left = btnCancel.Left - 6 - btnInstall.Width;
                lblStatus.Width = Math.Max(60, btnInstall.Left - 26);
                lblStatus.Top = y + 6;
                ClientSize = new Size(ClientSize.Width, btnInstall.Bottom + 14 + footer.Height);
                site.Location = new Point(footer.ClientSize.Width - 18 - site.Width, credits.Top);
            };
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        void DoInstall()
        {
            btnInstall.Enabled = btnCancel.Enabled = false;
            lblStatus.Text = L.T("Installazione in corso...", "Installing...");
            Cursor = Cursors.WaitCursor;
            Application.DoEvents();
            try
            {
                Installer.Install(cbDesktop.Checked, cbAssoc.Checked, cbLaunch.Checked);
                Cursor = Cursors.Default;
                MessageBox.Show(this, L.T("CorbolMusic è stata installata.\n\n" +
                        "La trovi nel menu Start. Il servizio dell'assistente si sceglie dal menu ⋯ in alto a destra → Impostazioni dell'assistente " +
                        "(con Claude Code installato non serve nessuna chiave). Al primo «Suona» CorbolMusic propone di scaricare il SoundFont (31 MB, una volta sola).\n\n" +
                        "Per disinstallarla: Impostazioni → App → App installate → CorbolMusic.",
                        "CorbolMusic has been installed.\n\n" +
                        "You can find it in the Start menu. Choose the assistant service from the ⋯ menu at the top right → Assistant settings " +
                        "(with Claude Code installed no key is needed). On the first “Play” CorbolMusic offers to download the SoundFont (31 MB, only once).\n\n" +
                        "To uninstall it: Settings → Apps → Installed apps → CorbolMusic."),
                    "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                lblStatus.Text = "";
                btnInstall.Enabled = btnCancel.Enabled = true;
                MessageBox.Show(this, L.T("Installazione non riuscita:", "Installation failed:") + "\n" + ex.Message, "CorbolMusic", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
