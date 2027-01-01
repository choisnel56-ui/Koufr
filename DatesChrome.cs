// Dates des mots de passe enregistrés dans Chrome. Son export CSV ne les contient pas.
// Lecture seule : sites, identifiants et dates. La colonne des mots de passe n'est jamais demandée.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace CoffrePerso
{
    public static class DatesChrome
    {
        public static string Dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\User Data");

        // SQLite fourni avec Windows
        [DllImport("winsqlite3.dll")] static extern int sqlite3_open_v2(byte[] nom, out IntPtr db, int options, IntPtr vfs);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int taille, out IntPtr req, IntPtr reste);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_step(IntPtr req);
        [DllImport("winsqlite3.dll")] static extern IntPtr sqlite3_column_text(IntPtr req, int i);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_column_bytes(IntPtr req, int i);
        [DllImport("winsqlite3.dll")] static extern long sqlite3_column_int64(IntPtr req, int i);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_finalize(IntPtr req);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);

        static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }
        static string Texte(IntPtr req, int i)
        {
            IntPtr p = sqlite3_column_text(req, i);
            if (p == IntPtr.Zero) return "";
            byte[] b = new byte[sqlite3_column_bytes(req, i)];
            Marshal.Copy(p, b, 0, b.Length);
            return Encoding.UTF8.GetString(b);
        }
        static string Cle(string adresse, string identifiant) { return adresse.TrimEnd('/') + "\n" + identifiant; }

        // Met les dates sur les fiches venues d'un export de Chrome. En cas de doute, la fiche reste sans date.
        public static void Dater(List<Fiche> fiches)
        {
            // clé -> profil -> date la plus récente
            var dates = new Dictionary<string, Dictionary<string, string>>();
            try
            {
                if (!Directory.Exists(Dossier)) return;
                foreach (string profil in Directory.GetDirectories(Dossier))
                    foreach (string nom in new[] { "Login Data", "Login Data For Account" })
                        if (File.Exists(Path.Combine(profil, nom))) LireBase(Path.Combine(profil, nom), profil, dates);
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException || e is DllNotFoundException)) throw;
            }
            foreach (var g in fiches.GroupBy(f => Cle(f.Adresse, f.Identifiant)))
            {
                Dictionary<string, string> d;
                if (g.Select(f => f.MotDePasse).Distinct().Count() != 1 || !dates.TryGetValue(g.Key, out d)) continue;
                if (d.Values.Distinct().Count() != 1) continue;   // plusieurs profils, dates différentes : on ne sait pas lequel
                foreach (var f in g) f.Change = d.Values.First();
            }
        }

        static void LireBase(string chemin, string profil, Dictionary<string, Dictionary<string, string>> dates)
        {
            IntPtr db, req;
            // immutable=1 : aucun verrou, aucune écriture, même si Chrome est ouvert
            string uri = "file:///" + Uri.EscapeDataString(chemin.Replace('\\', '/')).Replace("%2F", "/").Replace("%3A", ":") + "?immutable=1";
            if (sqlite3_open_v2(Utf8(uri), out db, 0x1 | 0x40, IntPtr.Zero) != 0) { sqlite3_close(db); return; }
            try
            {
                const string sql = "SELECT origin_url, signon_realm, username_value, date_created, date_password_modified FROM logins WHERE blacklisted_by_user = 0";
                if (sqlite3_prepare_v2(db, Utf8(sql), -1, out req, IntPtr.Zero) != 0) return;
                while (sqlite3_step(req) == 100)
                {
                    long t = Math.Max(sqlite3_column_int64(req, 3), sqlite3_column_int64(req, 4));   // microsecondes depuis 1601
                    if (t <= 0 || t > 253402300799000000L) continue;
                    string date = DateTime.FromFileTimeUtc(t * 10).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    foreach (string cle in new[] { Cle(Texte(req, 0), Texte(req, 2)), Cle(Texte(req, 1), Texte(req, 2)) }.Distinct())
                    {
                        Dictionary<string, string> d; string avant;
                        if (!dates.TryGetValue(cle, out d)) dates[cle] = d = new Dictionary<string, string>();
                        if (!d.TryGetValue(profil, out avant) || string.CompareOrdinal(date, avant) > 0) d[profil] = date;
                    }
                }
                sqlite3_finalize(req);
            }
            finally { sqlite3_close(db); }
        }
    }
}
