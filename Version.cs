// Versione di CorbolMusic. Cambiala qui prima di una nuova distribuzione.
using System.Reflection;

[assembly: AssemblyProduct("CorbolMusic")]
[assembly: AssemblyCopyright(CorbolMusic.AppVersion.Copyright)]
[assembly: AssemblyVersion("0.10.1.0")]
[assembly: AssemblyFileVersion("0.10.1.0")]

namespace CorbolMusic
{
    static class AppVersion
    {
        public const string Author = "Mauro Corboli";
        public const string Copyright = "Copyright © 2026 " + Author + " - MIT License";
        public const string RepoUrl = "https://github.com/corbolma/CorbolMusic";
        public const string Text = "0.10.1";
    }
}
