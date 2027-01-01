// Coffre : chiffrement, fichier et importation. Aucune connexion réseau.
//
// Format du fichier .coffre :
//   8 octets "COFFRE01" | 4 octets itérations (petit-boutiste) | 32 octets sel | 16 octets IV
//   | données AES-256-CBC (PKCS7) | 32 octets HMAC-SHA256 de tout ce qui précède
//   clés = PBKDF2-HMAC-SHA512(code en UTF-8 NFC, sel, itérations, 64 octets) : 32 pour AES puis 32 pour HMAC
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace CoffrePerso
{
    public class ErreurCoffre : Exception
    {
        public ErreurCoffre(string message) : base(message) { }
    }

    public class Fiche
    {
        public string Id { get; set; }
        public string Nom { get; set; }
        public string Adresse { get; set; }
        public string Identifiant { get; set; }
        public string MotDePasse { get; set; }
        public string Notes { get; set; }
        public string Source { get; set; }   // identifiant d'origine dans Vaultwarden
        public string Modifie { get; set; }
        public string Change { get; set; }   // dernier changement du mot de passe, vide si inconnu

        public Fiche()
        {
            Id = Guid.NewGuid().ToString("N");
            Nom = Adresse = Identifiant = MotDePasse = Notes = Source = Change = "";
            Modifie = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        }
        public Fiche Copie() { return (Fiche)MemberwiseClone(); }
        public bool MemeContenu(Fiche f)
        {
            return Nom == f.Nom && Adresse == f.Adresse && Identifiant == f.Identifiant
                && MotDePasse == f.MotDePasse && Notes == f.Notes;
        }
    }

    public static class Chiffre
    {
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        static extern int BCryptOpenAlgorithmProvider(out IntPtr h, string algo, string fournisseur, uint options);
        [DllImport("bcrypt.dll")]
        static extern int BCryptCloseAlgorithmProvider(IntPtr h, uint options);
        [DllImport("bcrypt.dll")]
        static extern int BCryptDeriveKeyPBKDF2(IntPtr h, byte[] code, int tailleCode, byte[] sel, int tailleSel,
            ulong iterations, byte[] cle, int tailleCle, uint options);

        public static byte[] Pbkdf2(string algo, byte[] code, byte[] sel, int iterations, int taille)
        {
            IntPtr h;
            if (BCryptOpenAlgorithmProvider(out h, algo, null, 8) != 0) throw new ErreurCoffre("Chiffrement Windows indisponible.");
            try
            {
                byte[] cle = new byte[taille];
                if (BCryptDeriveKeyPBKDF2(h, code, code.Length, sel, sel.Length, (ulong)iterations, cle, taille, 0) != 0)
                    throw new ErreurCoffre("Le calcul de la clé a échoué.");
                return cle;
            }
            finally { BCryptCloseAlgorithmProvider(h, 0); }
        }

        public static byte[] Alea(int n)
        {
            byte[] b = new byte[n];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return b;
        }

        public static byte[] Aes256(byte[] cle, byte[] iv, byte[] donnees, int debut, int taille, bool chiffrer)
        {
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
                aes.Key = cle; aes.IV = iv;
                using (var t = chiffrer ? aes.CreateEncryptor() : aes.CreateDecryptor())
                    return t.TransformFinalBlock(donnees, debut, taille);
            }
        }

        public static bool Egal(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        // Mot de passe au hasard, sans caractères qui se confondent, avec les quatre familles.
        public static string MotDePasse(int longueur, bool symboles)
        {
            string[] familles = { "abcdefghijkmnpqrstuvwxyz", "ABCDEFGHJKLMNPQRSTUVWXYZ", "23456789", "!#%+-=?@_" };
            int n = symboles ? 4 : 3;
            string tout = string.Concat(familles.Take(n));
            while (true)
            {
                var s = new StringBuilder();
                while (s.Length < longueur)
                {
                    byte b = Alea(1)[0];
                    if (b < 256 - 256 % tout.Length) s.Append(tout[b % tout.Length]);
                }
                string m = s.ToString();
                if (familles.Take(n).All(f => m.IndexOfAny(f.ToCharArray()) >= 0)) return m;
            }
        }
    }

    public class Coffre
    {
        const int Iterations = 1000000;
        const int Entete = 8 + 4 + 32 + 16;
        static readonly byte[] Marque = Encoding.ASCII.GetBytes("COFFRE01");

        public string Chemin { get; private set; }
        public List<Fiche> Fiches = new List<Fiche>();
        byte[] sel, cleAes, cleMac;
        int iterations;

        public string CheminAncien { get { return Chemin + ".ancien"; } }

        static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
        }

        void DefinirCode(string code, byte[] nouveauSel, int n)
        {
            byte[] octets = Encoding.UTF8.GetBytes(code.Normalize(NormalizationForm.FormC));
            byte[] cles = Chiffre.Pbkdf2("SHA512", octets, nouveauSel, n, 64);
            sel = nouveauSel; iterations = n;
            cleAes = cles.Take(32).ToArray();
            cleMac = cles.Skip(32).ToArray();
            Array.Clear(cles, 0, 64); Array.Clear(octets, 0, octets.Length);
        }

        public static Coffre Creer(string chemin, string code)
        {
            if (File.Exists(chemin)) throw new ErreurCoffre("Un coffre existe déjà à cet endroit.");
            var c = new Coffre { Chemin = chemin };
            c.DefinirCode(code, Chiffre.Alea(32), Iterations);
            c.Enregistrer();
            return c;
        }

        public static Coffre Ouvrir(string chemin, string code)
        {
            byte[] f = File.ReadAllBytes(chemin);
            if (f.Length < Entete + 16 + 32 || !f.Take(8).SequenceEqual(Marque))
                throw new ErreurCoffre("Ce fichier n'est pas un coffre, ou il est abîmé.");
            int n = BitConverter.ToInt32(f, 8);
            if (n < 100000 || n > 20000000) throw new ErreurCoffre("Ce coffre est abîmé.");
            var c = new Coffre { Chemin = chemin };
            c.DefinirCode(code, f.Skip(12).Take(32).ToArray(), n);
            byte[] clair = c.Dechiffrer(f);
            c.Fiches = Json().Deserialize<List<Fiche>>(Encoding.UTF8.GetString(clair)) ?? new List<Fiche>();
            Array.Clear(clair, 0, clair.Length);
            return c;
        }

        byte[] Dechiffrer(byte[] f)
        {
            int corps = f.Length - 32;
            byte[] mac;
            using (var h = new HMACSHA256(cleMac)) mac = h.ComputeHash(f, 0, corps);
            if (!Chiffre.Egal(mac, f.Skip(corps).ToArray()))
                throw new ErreurCoffre("Code incorrect, ou fichier abîmé.");
            return Chiffre.Aes256(cleAes, f.Skip(44).Take(16).ToArray(), f, Entete, corps - Entete, false);
        }

        byte[] Chiffrer(byte[] clair)
        {
            byte[] iv = Chiffre.Alea(16);
            byte[] donnees = Chiffre.Aes256(cleAes, iv, clair, 0, clair.Length, true);
            byte[] corps = Marque.Concat(BitConverter.GetBytes(iterations)).Concat(sel).Concat(iv).Concat(donnees).ToArray();
            using (var h = new HMACSHA256(cleMac)) return corps.Concat(h.ComputeHash(corps)).ToArray();
        }

        // Écrit à côté, relit et déchiffre, puis seulement remplace. La version d'avant reste en « .ancien ».
        public void Enregistrer()
        {
            byte[] clair = Encoding.UTF8.GetBytes(Json().Serialize(Fiches));
            string tmp = Chemin + ".nouveau";
            byte[] f = Chiffrer(clair);
            using (var s = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { s.Write(f, 0, f.Length); s.Flush(true); }
            if (!Dechiffrer(File.ReadAllBytes(tmp)).SequenceEqual(clair))
            {
                File.Delete(tmp);
                throw new ErreurCoffre("La vérification après écriture a échoué. Le coffre d'avant est intact.");
            }
            Array.Clear(clair, 0, clair.Length);
            if (!File.Exists(Chemin)) { File.Move(tmp, Chemin); return; }
            File.Copy(Chemin, CheminAncien, true);
            try { File.Replace(tmp, Chemin, null); }
            catch (IOException) { File.Copy(tmp, Chemin, true); File.Delete(tmp); }   // clés USB en FAT
        }

        // Exécute une modification ; si l'écriture échoue, la liste revient comme avant.
        public void Modifier(Action action)
        {
            var avant = Fiches.Select(x => x.Copie()).ToList();
            try { action(); Enregistrer(); }
            catch { Fiches = avant; throw; }
        }

        public void ChangerCode(string code)
        {
            byte[] s = sel, a = cleAes, m = cleMac; int n = iterations;
            try { DefinirCode(code, Chiffre.Alea(32), Iterations); Enregistrer(); }
            catch { sel = s; cleAes = a; cleMac = m; iterations = n; throw; }
            foreach (string p in new[] { CheminAncien, CheminAvantRegroupement }) if (File.Exists(p)) File.Delete(p);   // ils s'ouvraient avec l'ancien code
        }

        public bool VerifierCode(string code)
        {
            byte[] octets = Encoding.UTF8.GetBytes(code.Normalize(NormalizationForm.FormC));
            byte[] cles = Chiffre.Pbkdf2("SHA512", octets, sel, iterations, 64);
            return Chiffre.Egal(cles, cleAes.Concat(cleMac).ToArray());
        }

        public void Oublier()
        {
            if (cleAes != null) Array.Clear(cleAes, 0, cleAes.Length);
            if (cleMac != null) Array.Clear(cleMac, 0, cleMac.Length);
            Fiches = new List<Fiche>();
        }

        public class Bilan { public int Nouvelles, MisesAJour, Identiques, Dates; }

        // Ajoute les fiches importées. Une fiche déjà venue de Vaultwarden est mise à jour, et son ancien
        // mot de passe est gardé dans ses notes. Rien n'est jamais supprimé.
        public Bilan Fusionner(List<Fiche> importees)
        {
            var b = new Bilan();
            Modifier(() =>
            {
                foreach (var f in importees)
                {
                    // La date vaut pour toutes les fiches qui portent ce même mot de passe pour ce même compte
                    foreach (var x in Fiches.Where(x => x.MotDePasse == f.MotDePasse && (x.MemeContenu(f) || MemeIdentite(x, f)
                        || (f.Source != "" && x.Source == f.Source))))
                    {
                        if (string.CompareOrdinal(f.Change, x.Change) <= 0) continue;
                        if (x.Change == "") b.Dates++;
                        x.Change = f.Change;
                    }
                    var connue = f.Source == "" ? null : Fiches.FirstOrDefault(x => x.Source == f.Source);
                    if (connue == null)
                    {
                        if (Fiches.Any(x => x.MemeContenu(f) || MemeCompte(x, f) || (MemeIdentite(x, f) && DansHistorique(x, f.MotDePasse)))) { b.Identiques++; continue; }
                        Fiches.Add(f); b.Nouvelles++; continue;
                    }
                    // Un mot de passe plus récent, venu d'un navigateur, n'est pas écrasé par l'ancien de Vaultwarden
                    if (connue.MotDePasse != f.MotDePasse && f.Change != "" && string.CompareOrdinal(connue.Change, f.Change) > 0)
                    {
                        if (!DansHistorique(connue, f.MotDePasse)) Archiver(connue, f.Change, f.MotDePasse);
                        f.MotDePasse = connue.MotDePasse; f.Change = connue.Change;
                    }
                    string propres = Propres(connue.Notes);
                    if (connue.Nom == f.Nom && connue.Adresse == f.Adresse && connue.Identifiant == f.Identifiant
                        && connue.MotDePasse == f.MotDePasse && propres == f.Notes) { b.Identiques++; continue; }
                    if (connue.MotDePasse != f.MotDePasse) Archiver(connue, connue.Change, connue.MotDePasse);
                    if (propres != f.Notes && propres != "") Ajouter(connue, "Anciennes notes : " + propres);
                    connue.Notes = f.Notes + connue.Notes.Substring(Propres(connue.Notes).Length);
                    connue.Nom = f.Nom; connue.Adresse = f.Adresse; connue.Identifiant = f.Identifiant;
                    connue.MotDePasse = f.MotDePasse; connue.Change = f.Change;
                    connue.Modifie = f.Modifie; b.MisesAJour++;
                }
            });
            return b;
        }
        // Même site (port compris) et même identifiant.
        static bool MemeIdentite(Fiche x, Fiche f)
        {
            string s = Site(f.Adresse);
            return s != "" && s == Site(x.Adresse) && string.Equals(x.Identifiant.Trim(), f.Identifiant.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        // Le même compte vu par un autre navigateur : même mot de passe, et rien de plus à garder.
        static bool MemeCompte(Fiche x, Fiche f)
        {
            return MemeIdentite(x, f) && x.MotDePasse == f.MotDePasse && (f.Notes == "" || x.Notes.Contains(f.Notes));
        }

        // L'historique est à la fin des notes, après le séparateur. Une importation ne l'efface jamais.
        static string Propres(string notes)
        {
            int p = notes.IndexOf(Separateur, StringComparison.Ordinal);
            return p < 0 ? notes : notes.Substring(0, p);
        }
        static void Ajouter(Fiche f, string ligne)
        {
            if (Propres(f.Notes) == f.Notes) f.Notes += Separateur;
            f.Notes += "\r\n" + ligne;
        }
        static void Archiver(Fiche f, string date, string motDePasse)
        {
            if (motDePasse != "") Ajouter(f, (date == "" ? "date inconnue" : date) + " : " + motDePasse);
        }
        static bool DansHistorique(Fiche f, string motDePasse)
        {
            return motDePasse != "" && f.Notes.Substring(Propres(f.Notes).Length)
                .Split(new[] { "\r\n" }, StringSplitOptions.None).Any(l => l.EndsWith(" : " + motDePasse, StringComparison.Ordinal));
        }

        // Plusieurs fiches pour un même site et un même identifiant.
        public class Groupe
        {
            public List<Fiche> Fiches;      // la plus récente d'abord
            public bool Possible;           // faux si une date manque et que les mots de passe diffèrent
        }

        public List<Groupe> Groupes()
        {
            return Fiches.Where(f => Site(f.Adresse) != "" && f.Identifiant.Trim() != "" && f.MotDePasse != "")
                .GroupBy(f => Site(f.Adresse) + "\n" + f.Identifiant.Trim().ToLowerInvariant())
                .Where(g => g.Count() > 1)
                .Select(g =>
                {
                    var l = g.OrderByDescending(f => f.Change, StringComparer.Ordinal).ToList();
                    bool pareils = l.All(f => f.MotDePasse == l[0].MotDePasse);
                    bool net = l.All(f => f.Change != "") && l.All(f => f.MotDePasse == l[0].MotDePasse || f.Change != l[0].Change);
                    return new Groupe { Fiches = l, Possible = pareils || net };
                })
                .OrderBy(g => g.Fiches[0].Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public string CheminAvantRegroupement { get { return Chemin + ".avant-regroupement"; } }

        // Garde une fiche par groupe, avec le mot de passe le plus récent. Les autres mots de passe et notes vont dans ses notes.
        public void Regrouper(IEnumerable<Groupe> groupes)
        {
            File.Copy(Chemin, CheminAvantRegroupement, true);
            Modifier(() =>
            {
                foreach (var g in groupes)
                {
                    if (!g.Possible) throw new ErreurCoffre("Une date manque : ce groupe ne peut pas être réuni.");
                    var recente = g.Fiches[0];
                    var garde = g.Fiches.FirstOrDefault(f => f.Source != "") ?? recente;   // garde le lien avec Vaultwarden
                    string nouveau = recente.MotDePasse, date = recente.Change;
                    foreach (var f in g.Fiches)
                    {
                        if (f.MotDePasse != nouveau && !DansHistorique(garde, f.MotDePasse)) Archiver(garde, f.Change, f.MotDePasse);
                        if (f == garde) continue;
                        string propres = Propres(f.Notes);
                        if (propres != "" && !garde.Notes.Contains(propres)) Ajouter(garde, "Notes de « " + f.Nom + " » : " + propres);
                        if (propres != f.Notes) foreach (string l in f.Notes.Substring(propres.Length + Separateur.Length).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
                            if (!garde.Notes.Contains(l)) Ajouter(garde, l);
                    }
                    garde.MotDePasse = nouveau; garde.Change = date;
                    Fiches.RemoveAll(f => f != garde && g.Fiches.Contains(f));
                }
            });
        }

        static string Site(string adresse)
        {
            Uri u;
            if (!Uri.TryCreate(adresse.Contains("://") ? adresse : "https://" + adresse, UriKind.Absolute, out u)) return "";
            return (u.Host.StartsWith("www.") ? u.Host.Substring(4) : u.Host) + (u.IsDefaultPort || u.Port < 0 ? "" : ":" + u.Port);
        }

        public const string Separateur = "\r\n--- Anciens mots de passe ---";

        public string EnCsv()
        {
            var s = new StringBuilder("name,url,username,password,notes\r\n");
            foreach (var f in Fiches)
                s.Append(string.Join(",", new[] { f.Nom, f.Adresse, f.Identifiant, f.MotDePasse, f.Notes }
                    .Select(x => "\"" + (x ?? "").Replace("\"", "\"\"") + "\""))).Append("\r\n");
            return s.ToString();
        }
    }

    public static class Import
    {
        // demanderCode n'est appelé que si l'export est lui-même protégé par un mot de passe.
        public static List<Fiche> Lire(string chemin, Func<string> demanderCode)
        {
            string texte = File.ReadAllText(chemin, Encoding.UTF8);
            return texte.TrimStart().StartsWith("{") ? Bitwarden(texte, demanderCode) : Csv(texte);
        }

        static Dictionary<string, object> Objet(string texte)
        {
            try
            {
                return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }
                    .Deserialize<Dictionary<string, object>>(texte);
            }
            catch (Exception) { throw new ErreurCoffre("Ce fichier JSON est illisible."); }
        }
        static object Brut(Dictionary<string, object> d, string cle)
        {
            object v; return d != null && d.TryGetValue(cle, out v) ? v : null;
        }
        static string Texte(Dictionary<string, object> d, string cle) { return Convert.ToString(Brut(d, cle)) ?? ""; }
        static Dictionary<string, object> Sous(Dictionary<string, object> d, string cle) { return Brut(d, cle) as Dictionary<string, object>; }
        static IEnumerable<Dictionary<string, object>> Liste(Dictionary<string, object> d, string cle)
        {
            var l = Brut(d, cle) as IEnumerable;
            return l == null || l is string ? new Dictionary<string, object>[0] : l.OfType<Dictionary<string, object>>();
        }

        static List<Fiche> Bitwarden(string texte, Func<string> demanderCode)
        {
            var racine = Objet(texte);
            if (Texte(racine, "encrypted") == "True")
            {
                if (Texte(racine, "passwordProtected") != "True")
                    throw new ErreurCoffre("Cet export est lié à votre compte Vaultwarden et ne peut pas être lu ailleurs.\n\nRefaites l'export en choisissant « .json (chiffré) » puis « Protégé par mot de passe ».");
                if (Texte(racine, "kdfType") != "0")
                    throw new ErreurCoffre("Cet export utilise un chiffrement (Argon2) que ce programme ne sait pas lire.\n\nRefaites l'export au format « .json » simple, puis acceptez sa suppression juste après l'importation.");
                string code = demanderCode();
                if (code == null) return null;
                racine = Objet(DechiffrerExport(racine, code));
            }
            if (!(Brut(racine, "items") is IEnumerable)) throw new ErreurCoffre("Ce fichier n'est pas un export de Vaultwarden.");

            var dossiers = new Dictionary<string, string>();
            foreach (var d in Liste(racine, "folders")) dossiers[Texte(d, "id")] = Texte(d, "name");
            return Liste(racine, "items").Select(i => EnFiche(i, dossiers)).ToList();
        }

        static Fiche EnFiche(Dictionary<string, object> i, Dictionary<string, string> dossiers)
        {
            var f = new Fiche { Nom = Texte(i, "name"), Source = Texte(i, "id") };
            var notes = new List<string>();
            if (Texte(i, "notes") != "") notes.Add(Texte(i, "notes"));
            var login = Sous(i, "login");
            if (login != null)
            {
                f.Identifiant = Texte(login, "username");
                f.MotDePasse = Texte(login, "password");
                DateTime quand;
                string iso = Texte(login, "passwordRevisionDate") != "" ? Texte(login, "passwordRevisionDate") : Texte(i, "creationDate");
                if (DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out quand))
                    f.Change = quand.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                var adresses = Liste(login, "uris").Select(u => Texte(u, "uri")).Where(u => u != "").ToList();
                f.Adresse = adresses.FirstOrDefault() ?? "";
                foreach (var a in adresses.Skip(1)) notes.Add("Autre adresse : " + a);
                if (Texte(login, "totp") != "") notes.Add("Clé de double authentification : " + Texte(login, "totp"));
                if (Liste(login, "fido2Credentials").Any()) notes.Add("Clé d'accès (passkey) : non copiable, reste dans Vaultwarden.");
            }
            foreach (string genre in new[] { "card", "identity", "sshKey" })   // cartes, identités, clés SSH : tout va dans les notes
            {
                var o = Sous(i, genre);
                if (o == null) continue;
                foreach (var c in o) if (c.Value != null && Convert.ToString(c.Value) != "") notes.Add(c.Key + " : " + c.Value);
            }
            foreach (var c in Liste(i, "fields")) notes.Add(Texte(c, "name") + " : " + Texte(c, "value"));
            string dossier;
            if (dossiers.TryGetValue(Texte(i, "folderId"), out dossier)) notes.Add("Dossier : " + dossier);
            f.Notes = string.Join("\r\n", notes).Replace("\r\n", "\n").Replace("\n", "\r\n");
            if (f.Nom == "") f.Nom = f.Adresse != "" ? f.Adresse : "(sans nom)";
            return f;
        }

        static string DechiffrerExport(Dictionary<string, object> r, string code)
        {
            int n;
            if (!int.TryParse(Texte(r, "kdfIterations"), out n) || n < 1 || n > 20000000) throw new ErreurCoffre("Cet export est abîmé.");
            byte[] cle = Chiffre.Pbkdf2("SHA256", Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(Texte(r, "salt")), n, 32);
            byte[] enc, mac;
            using (var h = new HMACSHA256(cle))   // HKDF-Expand, un seul bloc
            {
                enc = h.ComputeHash(Encoding.ASCII.GetBytes("enc\x01"));
                mac = h.ComputeHash(Encoding.ASCII.GetBytes("mac\x01"));
            }
            string donnees = Texte(r, "data");
            string[] p = donnees.StartsWith("2.") ? donnees.Substring(2).Split('|') : new string[0];
            if (p.Length != 3) throw new ErreurCoffre("Cet export est abîmé.");
            byte[] iv = Convert.FromBase64String(p[0]), ct = Convert.FromBase64String(p[1]);
            byte[] verif;
            using (var h = new HMACSHA256(mac)) verif = h.ComputeHash(iv.Concat(ct).ToArray());
            if (!Chiffre.Egal(verif, Convert.FromBase64String(p[2])))
                throw new ErreurCoffre("Le mot de passe de l'export est incorrect.");
            return Encoding.UTF8.GetString(Chiffre.Aes256(enc, iv, ct, 0, ct.Length, false));
        }

        // Exports CSV de Chrome, Edge, Firefox et Vaultwarden.
        static List<Fiche> Csv(string texte)
        {
            var lignes = LignesCsv(texte.TrimStart('\uFEFF'));
            if (lignes.Count == 0) throw new ErreurCoffre("Ce fichier est vide.");
            var titres = lignes[0].Select(t => t.Trim().ToLowerInvariant()).ToList();
            Func<string[], int> col = noms => noms.Select(x => titres.IndexOf(x)).Where(x => x >= 0).DefaultIfEmpty(-1).First();
            int nom = col(new[] { "name", "title" }), url = col(new[] { "login_uri", "url" }),
                id = col(new[] { "login_username", "username" }), mdp = col(new[] { "login_password", "password" }),
                note = col(new[] { "notes", "note" });
            if (mdp < 0 || (id < 0 && url < 0)) throw new ErreurCoffre("Je ne reconnais pas les colonnes de ce fichier CSV.");
            int quand = titres.IndexOf("timepasswordchanged");   // Firefox : millisecondes depuis 1970
            var r = new List<Fiche>();
            foreach (var l in lignes.Skip(1))
            {
                if (l.All(x => x == "")) continue;
                Func<int, string> v = k => k >= 0 && k < l.Count ? l[k] : "";
                var f = new Fiche { Nom = v(nom), Adresse = v(url), Identifiant = v(id), MotDePasse = v(mdp) };
                long ms;
                if (long.TryParse(v(quand), out ms) && ms > 0 && ms < 253402300799000L)
                    f.Change = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                var notes = new List<string>();
                if (v(note) != "") notes.Add(v(note));
                foreach (string t in new[] { "login_totp", "fields", "folder" })
                {
                    int k = titres.IndexOf(t);
                    if (v(k) != "") notes.Add((t == "login_totp" ? "Clé de double authentification" : t == "folder" ? "Dossier" : "Champs") + " : " + v(k));
                }
                f.Notes = string.Join("\r\n", notes).Replace("\r\n", "\n").Replace("\n", "\r\n");
                if (f.Nom == "") f.Nom = f.Adresse != "" ? f.Adresse : "(sans nom)";
                r.Add(f);
            }
            if (string.Join(",", titres.Take(4)) == "name,url,username,password") DatesChrome.Dater(r);
            return r;
        }

        static List<List<string>> LignesCsv(string t)
        {
            var lignes = new List<List<string>>(); var ligne = new List<string>(); var c = new StringBuilder();
            bool guillemets = false;
            for (int i = 0; i < t.Length; i++)
            {
                char x = t[i];
                if (guillemets)
                {
                    if (x != '"') c.Append(x);
                    else if (i + 1 < t.Length && t[i + 1] == '"') { c.Append('"'); i++; }
                    else guillemets = false;
                }
                else if (x == '"') guillemets = true;
                else if (x == ',') { ligne.Add(c.ToString()); c.Clear(); }
                else if (x == '\n') { ligne.Add(c.ToString()); c.Clear(); lignes.Add(ligne); ligne = new List<string>(); }
                else if (x != '\r') c.Append(x);
            }
            if (c.Length > 0 || ligne.Count > 0) { ligne.Add(c.ToString()); lignes.Add(ligne); }
            return lignes;
        }
    }
}
