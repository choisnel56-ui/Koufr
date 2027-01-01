// Tests avec de faux mots de passe. Usage : Tests.exe <dossier contenant export-protege.json>
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CoffrePerso;

static class Tests
{
    static int echecs;
    static void Ok(string nom, bool v) { Console.WriteLine((v ? "OK     " : "ECHEC  ") + nom); if (!v) echecs++; }
    static string Refus(Action a) { try { a(); return null; } catch (ErreurCoffre e) { return e.Message; } }

    static void Photo(Form f, string chemin)
    {
        f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-6000, -6000); f.ShowInTaskbar = false;
        f.Show(); Application.DoEvents();
        using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(chemin); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        string d = args[0], code = "girafe-tambour-été-nuage-42";
        string chemin = Path.Combine(d, "essai.coffre");
        DatesChrome.Dossier = Path.Combine(d, "chrome");   // jamais le vrai Chrome dans les tests
        Application.EnableVisualStyles();

        var c = Coffre.Creer(chemin, code);
        c.Modifier(() => c.Fiches.Add(new Fiche { Nom = "Éçole \"test\"", Identifiant = "moi@exemple.fr", MotDePasse = "pà,ss\"€\n漢", Notes = "a\r\nb" }));
        var r = Coffre.Ouvrir(chemin, code);
        Ok("ouverture avec le bon code, accents compris", r.Fiches.Count == 1 && r.Fiches[0].MotDePasse == "pà,ss\"€\n漢");
        Ok("code saisi avec accents décomposés", Coffre.Ouvrir(chemin, code.Normalize(System.Text.NormalizationForm.FormD)).Fiches.Count == 1);
        Ok("mauvais code refusé", Refus(() => Coffre.Ouvrir(chemin, code + "x")) != null);
        Ok("rien de lisible dans le fichier", !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(chemin)).Contains("exemple.fr"));
        Ok("pas de fichier provisoire", !File.Exists(chemin + ".nouveau"));
        foreach (int pos in new[] { 9, 20, 50, 70, (int)new FileInfo(chemin).Length - 1 })
        {
            byte[] b = File.ReadAllBytes(chemin); b[pos] ^= 1;
            string abime = Path.Combine(d, "abime.coffre"); File.WriteAllBytes(abime, b);
            Ok("fichier modifié à l'octet " + pos + " refusé", Refus(() => Coffre.Ouvrir(abime, code)) != null);
        }
        Ok("création par-dessus un coffre refusée", Refus(() => Coffre.Creer(chemin, code)) != null);

        // Écriture impossible : rien ne change, ni en mémoire ni sur le disque
        byte[] avant = File.ReadAllBytes(chemin);
        using (File.Open(chemin + ".nouveau", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            bool leve = false;
            try { c.Modifier(() => c.Fiches.Clear()); } catch (IOException) { leve = true; }
            Ok("écriture bloquée : coffre et liste intacts", leve && c.Fiches.Count == 1 && File.ReadAllBytes(chemin).SequenceEqual(avant));
        }

        // Importations
        string protege = Path.Combine(d, "export-protege.json"), clair = Path.Combine(d, "export-clair.json");
        var p = Import.Lire(protege, () => "motdepasse-export");
        var j = Import.Lire(clair, () => { throw new Exception("code demandé à tort"); });
        Ok("export protégé = export simple", p.Count == j.Count && p.Count == 4 && p.Zip(j, (x, y) => x.MemeContenu(y)).All(x => x));
        Ok("mauvais mot de passe d'export refusé", Refus(() => Import.Lire(protege, () => "faux")) != null);
        Ok("annulation de l'import", Import.Lire(protege, () => null) == null);
        Ok("champs repris", j[0].Identifiant == "alice" && j[0].MotDePasse == "Faux-1!" && j[0].Adresse == "https://banque.exemple"
            && new[] { "Autre adresse : https://b2.exemple", "JBSWY3DP", "PIN : 0000", "Dossier : Maison", "passkey" }.All(j[0].Notes.Contains));
        Ok("carte et note gardées", j[1].Notes.Contains("number : 4242") && j[2].Notes == "ligne 1\r\nligne 2");
        var b1 = c.Fusionner(j); var b2 = c.Fusionner(Import.Lire(clair, null));
        Ok("premier import puis même import : aucun doublon", b1.Nouvelles == 4 && b2.Identiques == 4 && c.Fiches.Count == 5);
        var m = Import.Lire(clair, null); m[0].MotDePasse = "Nouveau-2!";
        var b3 = c.Fusionner(m); var f0 = c.Fiches.First(x => x.Source == "id-1");
        Ok("mise à jour, ancien mot de passe gardé dans les notes", b3.MisesAJour == 1 && f0.MotDePasse == "Nouveau-2!" && f0.Notes.Contains("Faux-1!"));
        Ok("troisième import sans changement", c.Fusionner(m).Identiques == 4);

        string csv = Path.Combine(d, "export.csv");
        File.WriteAllText(csv, c.EnCsv(), new System.Text.UTF8Encoding(true));
        var relu = Import.Lire(csv, null);
        Ok("export CSV relu", relu.Count == c.Fiches.Count && relu.Select(x => x.MotDePasse.Replace("\r", "")).SequenceEqual(c.Fiches.Select(x => x.MotDePasse)));
        File.WriteAllText(csv, "\"url\",\"username\",\"password\",\"httpRealm\"\n\"https://ff.exemple\",\"u\",\"a,b\"\"c\",\n");
        var ff = Import.Lire(csv, null);
        Ok("CSV de Firefox", ff.Count == 1 && ff[0].Nom == "https://ff.exemple" && ff[0].MotDePasse == "a,b\"c");

        // Doublons entre navigateurs : seul le premier est le compte déjà connu (Banque, alice, Nouveau-2!)
        File.WriteAllText(csv, "name,url,username,password,note\n"
            + "banque.exemple,https://www.banque.exemple/login,alice,Nouveau-2!,\n"
            + "banque.exemple,https://banque.exemple/,alice,autre,\n"
            + "banque.exemple,https://banque.exemple/,paul,Nouveau-2!,\n"
            + "banque.exemple,https://banque.exemple/,alice,Nouveau-2!,note utile\n");
        int nb = c.Fiches.Count; var b4 = c.Fusionner(Import.Lire(csv, null));
        Ok("même compte dans un navigateur : pas de doublon, rien de perdu", b4.Identiques == 1 && b4.Nouvelles == 3);
        Ok("même fichier importé deux fois", c.Fusionner(Import.Lire(csv, null)).Identiques == 4);
        c.Modifier(() => c.Fiches.RemoveRange(nb, 3));

        // Dates et regroupement, dans un coffre à part
        string ch2 = Path.Combine(d, "dates.coffre");
        var g = Coffre.Creer(ch2, code);
        Action<string> csvChrome = lignes => File.WriteAllText(csv, "name,url,username,password,note\n" + lignes);
        string tChrome = "a.exemple,https://a.exemple/login,alice,vieux,\nb.exemple,https://b.exemple/,alice,bb,\nc.exemple,https://c.exemple/,alice,c1,\n"
            + "nas,http://10.0.0.5:8080/,admin,x,\nnas,http://10.0.0.5:9090/,admin,x,\nd.exemple,https://d.exemple/,alice,d1,\ne.exemple,https://e.exemple/,alice,pareil,\n";
        csvChrome(tChrome); g.Fusionner(Import.Lire(csv, null));
        Func<string, string> date = s => g.Fiches.First(x => x.MotDePasse == s).Change;
        Ok("ports différents : services séparés", g.Fiches.Count == 7);
        Ok("dates de Chrome lues, même avec la base ouverte", date("vieux").StartsWith("2020-01-02") && date("bb").StartsWith("2021-"));
        Ok("deux profils en désaccord ou site absent : pas de date", date("c1") == "" && date("d1") == "");
        string tFirefox = "\"url\",\"username\",\"password\",\"httpRealm\",\"formActionOrigin\",\"guid\",\"timeCreated\",\"timeLastUsed\",\"timePasswordChanged\"\n"
            + "\"https://a.exemple\",\"alice\",\"recent\",,\"\",\"{1}\",\"1\",\"1\",\"1750000000000\"\n"
            + "\"https://d.exemple\",\"alice\",\"d2\",,\"\",\"{2}\",\"1\",\"1\",\"1750000000000\"\n"
            + "\"https://www.e.exemple\",\"alice\",\"pareil\",,\"\",\"{3}\",\"1\",\"1\",\"1750000000000\"\n";
        File.WriteAllText(csv, tFirefox);
        var bd = g.Fusionner(Import.Lire(csv, null));
        Ok("dates de Firefox lues, aussi sur une fiche déjà là", date("recent").StartsWith("2025-06-15") && date("pareil").StartsWith("2025-06-15") && bd.Dates == 1 && bd.Nouvelles == 2);
        var gr = g.Groupes();
        Ok("groupes trouvés : a possible, d à vérifier", gr.Count == 2 && gr[0].Possible && gr[0].Fiches[0].MotDePasse == "recent" && !gr[1].Possible);
        Ok("groupe sans date refusé", Refus(() => g.Regrouper(gr)) != null && g.Fiches.Count == 9);
        var fg = new FenetreGroupes(g.Groupes());
        Photo(fg, Path.Combine(d, "essai2.png"));
        fg.Liste.Items[1].Checked = true;
        Trouver(fg, "Réunir les lignes cochées").PerformClick();
        Ok("fenêtre : seul le groupe daté est réuni", fg.Choisis.Count == 1 && fg.Choisis[0].Fiches[0].MotDePasse == "recent");
        fg.Close();
        g.Regrouper(g.Groupes().Where(x => x.Possible));
        g = Coffre.Ouvrir(ch2, code);
        var fa = g.Fiches.Single(x => x.Adresse.Contains("a.exemple"));
        Ok("le plus récent gardé, l'ancien dans les notes", g.Fiches.Count == 8 && fa.MotDePasse == "recent" && fa.Notes.Contains(" : vieux"));
        Ok("coffre d'avant gardé et ouvrable", Coffre.Ouvrir(g.CheminAvantRegroupement, code).Fiches.Count == 9);
        csvChrome(tChrome); var re1 = g.Fusionner(Import.Lire(csv, null));
        Ok("refaire l'import ne ramène pas l'ancien", re1.Nouvelles == 0 && g.Fiches.Count == 8);
        // Vaultwarden a un ancien mot de passe, le navigateur un plus récent
        Func<string, string, Fiche> vw = (m2, quand) => new Fiche { Nom = "V", Adresse = "https://v.exemple", Identifiant = "alice", MotDePasse = m2, Change = quand, Source = "vw-1", Notes = "note v" };
        g.Fusionner(new List<Fiche> { vw("v-vieux", "2022-01-01 10:00"), new Fiche { Nom = "v.exemple", Adresse = "https://v.exemple/x", Identifiant = "Alice", MotDePasse = "v-neuf", Change = "2024-01-01 10:00", Notes = "autre note" } });
        g.Regrouper(g.Groupes().Where(x => x.Possible));
        var fv = g.Fiches.Single(x => x.Adresse.Contains("v.exemple"));
        Ok("lien Vaultwarden, notes et mot de passe récent gardés", fv.Source == "vw-1" && fv.MotDePasse == "v-neuf" && fv.Notes.StartsWith("note v") && fv.Notes.Contains("autre note") && fv.Notes.Contains(" : v-vieux"));
        var re2 = g.Fusionner(new List<Fiche> { vw("v-vieux", "2022-01-01 10:00") });
        Ok("Vaultwarden plus ancien n'écrase pas", re2.Identiques == 1 && fv.MotDePasse == "v-neuf");
        g.Fusionner(new List<Fiche> { vw("v-3", "2026-01-01 10:00") });
        Ok("Vaultwarden plus récent remplace", fv.MotDePasse == "v-3" && fv.Change.StartsWith("2026") && fv.Notes.Contains(" : v-neuf") && fv.Notes.Contains(" : v-vieux") && fv.Notes.Contains("autre note"));
        g.ChangerCode("encore une autre phrase 9");
        Ok("changement de code : copies à l'ancien code retirées", !File.Exists(g.CheminAvantRegroupement) && !File.Exists(g.CheminAncien));

        // Changement de code
        string code2 = "autre phrase de passe 77";
        c.ChangerCode(code2);
        Ok("nouveau code accepté, ancien refusé", Coffre.Ouvrir(chemin, code2).Fiches.Count == 5 && Refus(() => Coffre.Ouvrir(chemin, code)) != null);
        Ok("version à l'ancien code retirée", !File.Exists(chemin + ".ancien"));
        Ok("vérification du code", c.VerifierCode(code2) && !c.VerifierCode(code));

        // Copie vers une « clé »
        string cle = Path.Combine(d, "cle", "Coffre"), copie = Path.Combine(cle, "mes-mots-de-passe.coffre");
        Directory.CreateDirectory(cle); File.WriteAllText(Path.Combine(cle, "Coffre.exe"), "ancien");
        Copie.Vers(chemin, Application.ExecutablePath, cle); Copie.Vers(chemin, Application.ExecutablePath, cle);
        Ok("copie sur clé ouvrable, version d'avant gardée", Coffre.Ouvrir(copie, code2).Fiches.Count == 5 && File.Exists(copie + ".ancien") && File.Exists(Path.Combine(cle, "Koufr.exe")) && !File.Exists(Path.Combine(cle, "Coffre.exe")));
        Ok("copie non signalée plus récente", !Copie.PlusRecente(chemin, cle));
        File.SetLastWriteTimeUtc(copie, DateTime.UtcNow.AddHours(1));
        Ok("copie plus récente signalée", Copie.PlusRecente(chemin, cle));
        Ok("copie sur soi-même refusée", Refus(() => Copie.Vers(copie, Application.ExecutablePath, cle)) != null);

        var mdp = Enumerable.Range(0, 300).Select(i => Chiffre.MotDePasse(20, true)).ToList();
        Ok("mots de passe inventés : longueur et variété", mdp.All(x => x.Length == 20 && x.Any(char.IsDigit) && x.Any(char.IsUpper) && x.Any(char.IsLower)) && mdp.Distinct().Count() == 300);
        Ok("codes faibles refusés", Ui.CodeFaible("court") != null && Ui.CodeFaible("aaaaaaaaaaaaaaaa") != null && Ui.CodeFaible(code) == null);

        // Captures du README, avec des comptes inventés
        var demo = Coffre.Creer(Path.Combine(d, "demo.coffre"), code);
        Func<string, string, string, string, Fiche> fd = (nom, site, mdpd, quand) => new Fiche { Nom = nom, Adresse = "https://" + site, Identifiant = "alice@example.org", MotDePasse = mdpd, Change = quand };
        demo.Modifier(() => demo.Fiches.AddRange(new[] {
            fd("Banque", "banque.example", "a", "2026-11-03 09:12"), fd("Bibliothèque", "biblio.example", "b", "2024-02-17 18:40"),
            fd("Boutique en ligne", "boutique.example", "c", "2026-05-21 20:05"), fd("boutique.example", "boutique.example/compte", "d", "2022-08-09 11:30"),
            fd("Courrier", "courrier.example", "e", "2025-09-30 07:55"), fd("Forum de jardinage", "forum.example", "f", "2023-04-12 21:18"),
            fd("forum.example", "forum.example/login", "g", "2021-01-25 16:02"), fd("Impôts", "impots.example", "h", "2026-04-08 14:27") }));
        var wd = new FenetrePrincipale(demo); Photo(wd, Path.Combine(d, "principale.png")); wd.Close();
        var gd = new FenetreGroupes(demo.Groupes()); Photo(gd, Path.Combine(d, "groupes.png")); gd.Close();

        // Fenêtres
        var w = new FenetrePrincipale(c);
        Photo(w, Path.Combine(d, "essai1.png"));
        w.Recherche.Text = "ecole";
        Ok("recherche sans accent ni majuscule", w.Liste.Items.Count == 1);
        w.Close();
        var fc = new FenetreCode("Créer votre coffre", "Choisissez votre code unique : une phrase longue, par exemple cinq ou six mots sans rapport entre eux.\n\nSi vous l'oubliez, personne ne pourra ouvrir le coffre. Notez-le sur papier et rangez-le en lieu sûr.", true, Ui.CodeFaible);
        Photo(fc, Path.Combine(d, "code.png"));
        fc.Champ1.Text = fc.Champ2.Text = "court";
        ((Button)fc.AcceptButton).PerformClick();
        Ok("fenêtre : code trop court refusé", fc.Code == null && fc.Message.Text != "");
        fc.Champ1.Text = code; fc.Champ2.Text = code2; ((Button)fc.AcceptButton).PerformClick();
        Ok("fenêtre : deux codes différents refusés", fc.Code == null);
        fc.Champ2.Text = code; ((Button)fc.AcceptButton).PerformClick();
        Ok("fenêtre : bon code accepté", fc.Code == code);
        fc.Close();
        Fiche recue = null;
        var fi = new FenetreFiche(f0, x => recue = x);
        Photo(fi, Path.Combine(d, "fiche.png"));
        fi.Identifiant.Text = "nouveau";
        Trouver(fi, "Enregistrer").PerformClick();
        Ok("fenêtre : fiche modifiée", recue != null && recue.Identifiant == "nouveau" && recue.Id == f0.Id && f0.Identifiant == "alice");
        fi.Close();

        Console.WriteLine(echecs == 0 ? "TOUT EST BON" : echecs + " ECHEC(S)");
        return echecs;
    }

    static Button Trouver(Control c, string texte)
    {
        foreach (Control x in c.Controls)
        {
            var b = x as Button;
            if (b != null && b.Text == texte) return b;
            var s = Trouver(x, texte); if (s != null) return s;
        }
        return null;
    }
}
