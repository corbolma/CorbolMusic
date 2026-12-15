// Quel che CorbolMusic mette nella finestra comune delle impostazioni dell'assistente (CorbolAiForm.cs, uguale in tutte le
// app Corbol): il testo introduttivo, le sue opzioni, settings.txt e il suo assistente locale.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Corbol;

namespace CorbolMusic
{
    static class AiSettingsForm
    {
        public static void ShowFor(IWin32Window owner) { AiSettingsWindow.ShowFor(owner, Host()); }

        static AiFormHost Host()
        {
            var h = new AiFormHost
            {
                App = "CorbolMusic",
                Intro = L.T("L'assistente compone e modifica la musica in notazione ABC. Riceve solo le tue richieste, il brano aperto, i nomi delle altre schede e i brani di quelle che nomini. Con Claude Code, se lo permetti, può anche cercare su internet.",
                             "The assistant composes and edits music in ABC notation. It only gets your requests, the open tune, the names of the other tabs and the tunes of the ones you name. With Claude Code, if you allow it, it can also search the internet."),
                EnableText = L.T("Usa l'assistente IA in CorbolMusic", "Use the AI assistant in CorbolMusic"),
                DefaultEnabled = true, DefaultProvider = AiSettings.ClaudeCode, DefaultEffort = "",
                Get = k => Settings.Get(k, (string)null), Set = (k, v) => Settings.Set(k, v), Remove = Settings.Remove, Save = Settings.Save,
                Protect = Secret.Protect, Unprotect = Secret.Unprotect,
                Anon = () => AiSettings.Anon,
                Local = null,
                LocalNote = L.T("CorbolMusic non ha l'assistente locale: i modelli che girano sul PC non sanno ancora comporre bene in notazione ABC.",
                                "CorbolMusic has no local assistant: the models that run on the PC cannot compose well in ABC notation yet.")
            };
            return h;
        }
    }
}
