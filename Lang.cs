// Lingua dell'interfaccia: italiano e inglese scritti nel codice, L.T("testo italiano", "English text").
// "auto" segue la lingua di Windows (italiano se è italiano, altrimenti inglese).
using System;
using System.Globalization;

namespace CorbolMusic
{
    static class L
    {
        public static string Setting = "auto";
        static string code = "en";
        public static string Code { get { return code; } }

        public static string T(string it, string en) { return code == "it" ? it : en; }

        public static string F(string it, string en, params object[] args)
        {
            try { return string.Format(T(it, en), args); }
            catch (FormatException) { return string.Format(en, args); }
        }

        public static void Set(string setting)
        {
            Setting = setting == "it" || setting == "en" ? setting : "auto";
            code = Setting != "auto" ? Setting : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "it" ? "it" : "en";
        }
    }
}
