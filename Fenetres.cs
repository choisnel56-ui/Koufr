// Coffre : fenêtres du programme. Aucune connexion réseau.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Koufr")]
[assembly: AssemblyVersion("1.2.0.0")]

namespace CoffrePerso
{
    static class Programme
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Ui.Erreur(null, e.Exception);

            string chemin = args.Length > 0 && args[0].EndsWith(".coffre", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(args[0])
                : Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "mes-mots-de-passe.coffre");

            bool premier;
            using (new Mutex(true, "Coffre-" + chemin.ToLowerInvariant().Replace('\\', '/'), out premier))
            {
                if (!premier) { Ui.Info(null, "Ce coffre est déjà ouvert dans une autre fenêtre."); return; }
                Coffre c = Ui.OuvrirOuCreer(chemin);
                if (c == null) return;
                Application.Run(new FenetrePrincipale(c));
                PressePapiers.Effacer();
                c.Oublier();
            }
        }
    }

    public static class Ui
    {
        public static readonly Font Police = new Font("Segoe UI", 11F);
        public static readonly Icon Icone = Logo(32);
        public static Icon Logo(int taille)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("koufr.ico")) return new Icon(s, taille, taille);
        }

        public static void Info(IWin32Window w, string t) { MessageBox.Show(w, t, "Koufr", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        public static void Erreur(IWin32Window w, Exception e)
        {
            string t = e is ErreurCoffre ? e.Message : "Cette action a échoué :\n\n" + e.Message;
            MessageBox.Show(w, t, "Koufr", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        public static bool Oui(IWin32Window w, string t)
        {
            return MessageBox.Show(w, t, "Koufr", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
        public static Button Bouton(string texte, Action action)
        {
            var b = new Button { Text = texte, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(4) };
            if (action != null) b.Click += (s, e) =>
            {
                try { action(); }
                catch (Exception x) { Erreur(b.FindForm(), x); }
            };
            return b;
        }
        public static FlowLayoutPanel Rangee(params Control[] c)
        {
            var p = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
            p.Controls.AddRange(c);
            return p;
        }

        // Renvoie null si le code convient, sinon la raison du refus.
        public static string CodeFaible(string code)
        {
            if (code.Length < 12) return "Ce code est trop court : il faut au moins 12 caractères.\nPrenez par exemple cinq mots sans rapport entre eux.";
            if (code.Distinct().Count() < 6) return "Ce code est trop simple : il répète toujours les mêmes caractères.";
            return null;
        }

        public static Coffre OuvrirOuCreer(string chemin)
        {
            Coffre c = null;
            if (!File.Exists(chemin))
            {
                if (File.Exists(chemin + ".ancien"))
                {
                    Info(null, "Le coffre est introuvable, mais sa version précédente est là :\n\n" + chemin + ".ancien\n\nEnlevez « .ancien » à la fin de son nom, puis relancez le programme.");
                    return null;
                }
                using (var f = new FenetreCode("Créer votre coffre",
                    "Choisissez votre code unique : une phrase longue, par exemple cinq ou six mots sans rapport entre eux.\n\n"
                    + "Si vous l'oubliez, personne ne pourra ouvrir le coffre. Notez-le sur papier et rangez-le en lieu sûr.",
                    true, code => { string r = CodeFaible(code); if (r == null) c = Coffre.Creer(chemin, code); return r; }))
                    f.ShowDialog();
                return c;
            }
            using (var f = new FenetreCode("Ouvrir le coffre", "Entrez votre code.", false, code =>
                {
                    try { c = Coffre.Ouvrir(chemin, code); return null; }
                    catch (ErreurCoffre e) { return e.Message; }
                }))
                f.ShowDialog();
            return c;
        }
    }

    public static class PressePapiers
    {
        static string dernier;

        // Hors de l'historique Windows (Win+V) et de la synchronisation entre appareils.
        public static void Copier(string texte)
        {
            var d = new DataObject();
            d.SetData(DataFormats.UnicodeText, texte);
            d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
            d.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
            d.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(d, true, 5, 100);
            dernier = texte;
        }

        // N'efface que ce que le programme a copié lui-même.
        public static void Effacer()
        {
            if (dernier == null) return;
            try { if (Clipboard.GetText() == dernier) Clipboard.Clear(); dernier = null; }
            catch (ExternalException) { }
        }
    }

    public class FenetreCode : Form
    {
        public string Code;
        public readonly TextBox Champ1 = new TextBox { Width = 460, UseSystemPasswordChar = true };
        public readonly TextBox Champ2 = new TextBox { Width = 460, UseSystemPasswordChar = true };
        public readonly Label Message = new Label { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(460, 0), Margin = new Padding(3, 8, 3, 3) };

        // valider renvoie null si le code est accepté, sinon le message à afficher.
        public FenetreCode(string titre, string texte, bool deuxFois, Func<string, string> valider)
        {
            Text = "Koufr - " + titre; Icon = Ui.Icone; Font = Ui.Police; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; Padding = new Padding(16);
            var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
            var logo = new PictureBox { Image = Ui.Logo(64).ToBitmap(), SizeMode = PictureBoxSizeMode.AutoSize };
            var nom = new Label { Text = "Koufr", Font = new Font("Segoe UI", 22F, FontStyle.Bold), AutoSize = true, Margin = new Padding(8, 10, 3, 3) };
            t.Controls.Add(Ui.Rangee(logo, nom));
            t.Controls.Add(new Label { Text = texte, AutoSize = true, MaximumSize = new Size(460, 0), Margin = new Padding(3, 3, 3, 12) });
            t.Controls.Add(Champ1);
            if (deuxFois)
            {
                t.Controls.Add(new Label { Text = "Le même code, une deuxième fois :", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
                t.Controls.Add(Champ2);
            }
            var voir = new CheckBox { Text = "Afficher ce que je tape", AutoSize = true };
            voir.CheckedChanged += (s, e) => Champ1.UseSystemPasswordChar = Champ2.UseSystemPasswordChar = !voir.Checked;
            t.Controls.Add(voir);
            t.Controls.Add(Message);
            var ok = Ui.Bouton("Valider", () =>
            {
                if (deuxFois && Champ1.Text != Champ2.Text) { Message.Text = "Les deux codes ne sont pas identiques."; return; }
                Message.Text = ""; Cursor = Cursors.WaitCursor;
                string refus;
                try { refus = valider(Champ1.Text); }
                finally { Cursor = Cursors.Default; }
                if (refus != null) { Message.Text = refus; Champ1.Focus(); Champ1.SelectAll(); return; }
                Code = Champ1.Text; DialogResult = DialogResult.OK;
            });
            var non = Ui.Bouton("Annuler", () => DialogResult = DialogResult.Cancel);
            t.Controls.Add(Ui.Rangee(ok, non));
            Controls.Add(t);
            AcceptButton = ok; CancelButton = non;
        }
    }

    public class FenetreFiche : Form
    {
        public readonly TextBox Nom = new TextBox(), Adresse = new TextBox(), Identifiant = new TextBox(),
            MotDePasse = new TextBox { UseSystemPasswordChar = true },
            Notes = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };

        public FenetreFiche(Fiche f, Action<Fiche> enregistrer)
        {
            Text = f.Nom == "" ? "Nouvelle fiche" : f.Nom; Icon = Ui.Icone; Font = Ui.Police;
            StartPosition = FormStartPosition.CenterParent; MinimizeBox = false;
            ClientSize = new Size(Font.Height * 32, Font.Height * 24); MinimumSize = new Size(Font.Height * 26, Font.Height * 20);
            Padding = new Padding(12);
            Nom.Text = f.Nom; Adresse.Text = f.Adresse; Identifiant.Text = f.Identifiant; MotDePasse.Text = f.MotDePasse; Notes.Text = f.Notes;

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Action<string, Control> ligne = (titre, c) =>
            {
                c.Dock = DockStyle.Fill;
                t.RowStyles.Add(c == Notes ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
                t.Controls.Add(new Label { Text = titre, AutoSize = true, Margin = new Padding(3, 7, 8, 3) });
                t.Controls.Add(c);
            };
            ligne("Nom du site", Nom);
            ligne("Adresse", Adresse);
            ligne("Identifiant", Identifiant);
            ligne("Mot de passe", MotDePasse);
            var voir = new CheckBox { Text = "Afficher", AutoSize = true, Margin = new Padding(4, 9, 12, 4) };
            voir.CheckedChanged += (s, e) => MotDePasse.UseSystemPasswordChar = !voir.Checked;
            ligne("", Ui.Rangee(voir, Ui.Bouton("Inventer un mot de passe solide", () =>
            {
                if (MotDePasse.Text != "" && !Ui.Oui(this, "Remplacer le mot de passe de cette fiche ?\n\nIl faudra aussi le changer sur le site.")) return;
                MotDePasse.Text = Chiffre.MotDePasse(20, true); voir.Checked = true;
            })));
            ligne("Notes", Notes);
            var ok = Ui.Bouton("Enregistrer", () =>
            {
                if (Nom.Text.Trim() == "") { Ui.Info(this, "Donnez un nom à cette fiche, par exemple le nom du site."); Nom.Focus(); return; }
                var n = f.Copie();
                n.Nom = Nom.Text.Trim(); n.Adresse = Adresse.Text.Trim(); n.Identifiant = Identifiant.Text; n.MotDePasse = MotDePasse.Text; n.Notes = Notes.Text;
                if (n.MotDePasse != f.MotDePasse) n.Change = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                if (!n.MemeContenu(f)) { n.Modifie = DateTime.Now.ToString("yyyy-MM-dd HH:mm"); enregistrer(n); }
                DialogResult = DialogResult.OK;
            });
            var non = Ui.Bouton("Annuler", () => DialogResult = DialogResult.Cancel);
            ligne("", Ui.Rangee(ok, non));
            Controls.Add(t);
            CancelButton = non;
        }
    }

    public class FenetrePrincipale : Form
    {
        const int MinutesAvantFermeture = 10, SecondesPressePapiers = 30;

        [StructLayout(LayoutKind.Sequential)]
        struct DerniereSaisie { public uint Taille, Heure; }
        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref DerniereSaisie d);

        readonly Coffre coffre;
        bool parDate;   // clic sur le titre de la colonne des dates : les plus récents d'abord
        public readonly TextBox Recherche = new TextBox();
        public readonly ListView Liste = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill, ShowItemToolTips = true };
        public readonly Label Etat = new Label { AutoSize = true, Margin = new Padding(6) };
        readonly System.Windows.Forms.Timer oubli = new System.Windows.Forms.Timer { Interval = SecondesPressePapiers * 1000 };
        readonly System.Windows.Forms.Timer inactivite = new System.Windows.Forms.Timer { Interval = 5000 };

        public FenetrePrincipale(Coffre c)
        {
            coffre = c;
            Text = "Koufr - " + c.Chemin; Icon = Ui.Icone; Font = Ui.Police; StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Font.Height * 48, Font.Height * 30); MinimumSize = new Size(Font.Height * 36, Font.Height * 18);

            var plus = new ContextMenuStrip { Font = Font };
            plus.Items.Add("Changer le code du coffre…", null, (s, e) => Essayer(ChangerCode));
            plus.Items.Add("Exporter en clair (fichier CSV)…", null, (s, e) => Essayer(Exporter));
            Button boutonPlus = null;
            boutonPlus = Ui.Bouton("Plus ▾", () => plus.Show(boutonPlus, 0, boutonPlus.Height));

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(8) };
            foreach (var h in new[] { SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize })
                t.RowStyles.Add(new RowStyle(h, 100));
            t.Controls.Add(Ui.Rangee(Ui.Bouton("Nouvelle fiche", Ajouter), Ui.Bouton("Importer…", Importer),
                Ui.Bouton("Garder les plus récents…", Regrouper),
                Ui.Bouton("Copier sur une clé USB…", CopierUsb), boutonPlus));
            var r = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            r.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); r.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            r.Controls.Add(new Label { Text = "Rechercher", AutoSize = true, Margin = new Padding(6, 6, 6, 3) });
            Recherche.Dock = DockStyle.Fill; r.Controls.Add(Recherche);
            t.Controls.Add(r);
            Liste.Columns.Add("Site", Font.Height * 15); Liste.Columns.Add("Identifiant", Font.Height * 13); Liste.Columns.Add("Mot de passe changé le", Font.Height * 10); Liste.Columns.Add("Adresse", Font.Height * 15);
            Liste.ColumnClick += (s, e) => { parDate = e.Column == 2; Afficher(); };
            t.Controls.Add(Liste);
            t.Controls.Add(Ui.Rangee(Ui.Bouton("Copier le mot de passe", () => Copier(f => f.MotDePasse, "Mot de passe")),
                Ui.Bouton("Copier l'identifiant", () => Copier(f => f.Identifiant, "Identifiant")),
                Ui.Bouton("Voir ou modifier", Ouvrir), Ui.Bouton("Supprimer", Supprimer)));
            t.Controls.Add(Etat);
            Controls.Add(t);

            Recherche.TextChanged += (s, e) => Afficher();
            Liste.DoubleClick += (s, e) => Essayer(Ouvrir);
            oubli.Tick += (s, e) => { oubli.Stop(); PressePapiers.Effacer(); Afficher(); };
            inactivite.Tick += (s, e) =>
            {
                var d = new DerniereSaisie { Taille = 8 };
                if (GetLastInputInfo(ref d) && unchecked((uint)Environment.TickCount - d.Heure) > MinutesAvantFermeture * 60000u)
                {
                    PressePapiers.Effacer();
                    Environment.Exit(0);   // ferme aussi une fiche restée ouverte ; tout ce qui est enregistré l'est déjà
                }
            };
            inactivite.Start();
            Afficher();
        }

        void Essayer(Action a) { try { a(); } catch (Exception e) { Ui.Erreur(this, e); } }

        Fiche Choisie()
        {
            if (Liste.SelectedItems.Count == 0) { Ui.Info(this, "Cliquez d'abord sur une ligne de la liste."); return null; }
            return (Fiche)Liste.SelectedItems[0].Tag;
        }

        public void Afficher()
        {
            string choisie = Liste.SelectedItems.Count > 0 ? ((Fiche)Liste.SelectedItems[0].Tag).Id : null;
            string[] mots = Recherche.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var compare = System.Globalization.CultureInfo.GetCultureInfo("fr-FR").CompareInfo;
            var options = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
            var vues = coffre.Fiches
                .Where(f => mots.All(m => compare.IndexOf(f.Nom + "\n" + f.Adresse + "\n" + f.Identifiant, m, options) >= 0))
                .OrderByDescending(f => parDate ? f.Change : "", StringComparer.Ordinal).ThenBy(f => f.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
            Liste.BeginUpdate();
            Liste.Items.Clear();
            foreach (var f in vues)
                Liste.Items.Add(new ListViewItem(new[] { f.Nom, f.Identifiant, f.Change, f.Adresse }) { Tag = f, Selected = f.Id == choisie });
            Liste.EndUpdate();
            Etat.Text = coffre.Fiches.Count == 0
                ? "Le coffre est vide. Cliquez sur « Importer… » ou « Nouvelle fiche »."
                : vues.Count + " fiche(s) affichée(s) sur " + coffre.Fiches.Count + ". Fermeture automatique après " + MinutesAvantFermeture + " minutes sans activité.";
        }

        void Copier(Func<Fiche, string> champ, string nom)
        {
            var f = Choisie(); if (f == null) return;
            if (champ(f) == "") { Ui.Info(this, "Ce champ est vide dans cette fiche."); return; }
            PressePapiers.Copier(champ(f));
            oubli.Stop(); oubli.Start();
            Etat.Text = nom + " copié. Collez-le avec Ctrl+V ; il sera effacé dans " + SecondesPressePapiers + " secondes.";
        }

        void Ajouter()
        {
            using (var w = new FenetreFiche(new Fiche(), n => coffre.Modifier(() => coffre.Fiches.Add(n)))) w.ShowDialog(this);
            Afficher();
        }

        void Ouvrir()
        {
            var f = Choisie(); if (f == null) return;
            using (var w = new FenetreFiche(f, n => coffre.Modifier(() => coffre.Fiches[coffre.Fiches.FindIndex(x => x.Id == n.Id)] = n))) w.ShowDialog(this);
            Afficher();
        }

        void Supprimer()
        {
            var f = Choisie(); if (f == null) return;
            if (!Ui.Oui(this, "Supprimer la fiche « " + f.Nom + " » de ce coffre ?\n\nCela ne supprime pas le compte sur le site.")) return;
            coffre.Modifier(() => coffre.Fiches.RemoveAll(x => x.Id == f.Id));
            Afficher();
        }

        void Importer()
        {
            string chemin;
            using (var d = new OpenFileDialog { Title = "Choisir le fichier exporté de Vaultwarden ou du navigateur", Filter = "Exports (*.json;*.csv)|*.json;*.csv" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                chemin = d.FileName;
            }
            bool protege = false;
            var fiches = Import.Lire(chemin, () =>
            {
                protege = true;
                using (var w = new FenetreCode("Export protégé", "Entrez le mot de passe choisi au moment de l'export.", false, x => x == "" ? "Entrez le mot de passe." : null))
                    return w.ShowDialog(this) == DialogResult.OK ? w.Code : null;
            });
            if (fiches == null) return;
            var b = coffre.Fusionner(fiches);
            Afficher();
            string bilan = "Importation terminée : " + fiches.Count + " fiche(s) lue(s).\n\nNouvelles : " + b.Nouvelles
                + "\nMises à jour : " + b.MisesAJour + "\nDéjà présentes : " + b.Identiques + "\nDates retrouvées pour des fiches déjà présentes : " + b.Dates
                + "\nFiches du coffre encore sans date : " + coffre.Fiches.Count(f => f.Change == "" && f.MotDePasse != "");
            if (protege) { Ui.Info(this, bilan); return; }
            if (Ui.Oui(this, bilan + "\n\nAttention : le fichier importé contient tous vos mots de passe en clair.\n\n" + chemin
                + "\n\nVoulez-vous l'effacer définitivement maintenant ? (conseillé)"))
            {
                File.Delete(chemin);
                Ui.Info(this, "Le fichier en clair est effacé.");
            }
        }

        void Regrouper()
        {
            var groupes = coffre.Groupes();
            if (groupes.Count == 0) { Ui.Info(this, "Aucun compte n'apparaît plusieurs fois."); return; }
            using (var w = new FenetreGroupes(groupes))
            {
                if (w.ShowDialog(this) != DialogResult.OK) return;
                int avant = coffre.Fiches.Count;
                coffre.Regrouper(w.Choisis);
                Afficher();
                Ui.Info(this, w.Choisis.Count + " compte(s) réuni(s). Le coffre passe de " + avant + " à " + coffre.Fiches.Count
                    + " fiches.\n\nLes anciens mots de passe sont dans les notes de chaque fiche.\n\nLe coffre d'avant est gardé à côté, avec « .avant-regroupement » à la fin de son nom.");
            }
        }

        void CopierUsb()
        {
            var cles = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).ToList();
            string dossier;
            if (cles.Count == 1 && Ui.Oui(this, "Copier le coffre sur la clé " + cles[0].Name + " " + cles[0].VolumeLabel + " ?\n\nRépondez Non pour choisir un autre endroit."))
                dossier = cles[0].RootDirectory.FullName;
            else
                using (var d = new FolderBrowserDialog { Description = "Choisissez la clé USB où copier le coffre" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    dossier = d.SelectedPath;
                }
            string cible = Path.Combine(dossier, "Coffre");
            if (Copie.PlusRecente(coffre.Chemin, cible)
                && !Ui.Oui(this, "Le coffre qui est déjà à cet endroit est plus récent que celui-ci.\n\nLe remplacer quand même ? L'ancien sera gardé à côté, avec « .ancien » à la fin de son nom.")) return;
            Copie.Vers(coffre.Chemin, Application.ExecutablePath, cible);
            Ui.Info(this, "Copie faite et vérifiée :\n\n" + cible + "\n\nRetirez la clé avec « Éjecter » dans Windows.");
        }

        void ChangerCode()
        {
            using (var w = new FenetreCode("Changer le code", "Entrez d'abord votre code actuel.", false, x => coffre.VerifierCode(x) ? null : "Code incorrect."))
                if (w.ShowDialog(this) != DialogResult.OK) return;
            using (var w = new FenetreCode("Changer le code", "Choisissez le nouveau code et notez-le sur papier.", true,
                x => { string r = Ui.CodeFaible(x); if (r == null) coffre.ChangerCode(x); return r; }))
                if (w.ShowDialog(this) != DialogResult.OK) return;
            Ui.Info(this, "Le code est changé.\n\nLes copies sur clé USB gardent l'ancien code : refaites-les.");
        }

        void Exporter()
        {
            if (!Ui.Oui(this, "Ce fichier contiendra tous vos mots de passe en clair, lisibles par n'importe qui.\n\nIl sert seulement à passer à un autre logiciel. Continuer ?")) return;
            using (var w = new FenetreCode("Exporter en clair", "Entrez votre code pour confirmer.", false, x => coffre.VerifierCode(x) ? null : "Code incorrect."))
                if (w.ShowDialog(this) != DialogResult.OK) return;
            using (var d = new SaveFileDialog { Filter = "Fichier CSV (*.csv)|*.csv", FileName = "mots-de-passe-EN-CLAIR.csv" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                File.WriteAllText(d.FileName, coffre.EnCsv(), new UTF8Encoding(true));
            }
            Ui.Info(this, "Export fait. Effacez ce fichier dès que vous n'en avez plus besoin.");
        }
    }

    public class FenetreGroupes : Form
    {
        public readonly ListView Liste = new ListView { View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Fill };
        public List<Coffre.Groupe> Choisis;

        public FenetreGroupes(List<Coffre.Groupe> groupes)
        {
            Text = "Garder les plus récents"; Icon = Ui.Icone; Font = Ui.Police; StartPosition = FormStartPosition.CenterParent; MinimizeBox = false;
            ClientSize = new Size(Font.Height * 50, Font.Height * 28); Padding = new Padding(8);
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            int non = groupes.Count(g => !g.Possible);
            t.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(Font.Height * 48, 0), Margin = new Padding(4, 4, 4, 10),
                Text = "Ces comptes apparaissent plusieurs fois. Pour chaque ligne cochée, le mot de passe le plus récent est gardé et les anciens vont dans les notes. Décochez ce que vous ne voulez pas réunir."
                    + (non == 0 ? "" : "\n" + non + " compte(s) ne peuvent pas être cochés : une date manque, à vérifier vous-même.") });
            Liste.Columns.Add("Site", Font.Height * 14); Liste.Columns.Add("Identifiant", Font.Height * 13);
            Liste.Columns.Add("Gardé", Font.Height * 8); Liste.Columns.Add("Mis dans les notes", Font.Height * 14);
            foreach (var g in groupes)
            {
                var r = g.Fiches[0];
                var vieux = g.Fiches.Where(f => f.MotDePasse != r.MotDePasse).Select(f => f.Change == "" ? "date inconnue" : f.Change).ToList();
                Liste.Items.Add(new ListViewItem(new[] { r.Nom, r.Identifiant, !g.Possible ? "à vérifier" : r.Change == "" ? "date inconnue" : r.Change,
                    vieux.Count == 0 ? "rien : mots de passe identiques" : string.Join(", ", vieux) }) { Tag = g, Checked = g.Possible });
            }
            Liste.ItemCheck += (s, e) => { if (!((Coffre.Groupe)Liste.Items[e.Index].Tag).Possible) e.NewValue = CheckState.Unchecked; };
            t.Controls.Add(Liste);
            var non2 = Ui.Bouton("Annuler", () => DialogResult = DialogResult.Cancel);
            t.Controls.Add(Ui.Rangee(Ui.Bouton("Réunir les lignes cochées", () =>
            {
                Choisis = Liste.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (Coffre.Groupe)i.Tag).ToList();
                if (Choisis.Count == 0) { Ui.Info(this, "Aucune ligne n'est cochée."); return; }
                DialogResult = DialogResult.OK;
            }), non2));
            Controls.Add(t); CancelButton = non2;
        }
    }

    public static class Copie
    {
        const string NomCoffre = "mes-mots-de-passe.coffre";

        public static bool PlusRecente(string source, string cible)
        {
            string d = Path.Combine(cible, NomCoffre);
            return File.Exists(d) && File.GetLastWriteTimeUtc(d) > File.GetLastWriteTimeUtc(source).AddSeconds(3);   // FAT arrondit à 2 s
        }

        public static void Vers(string source, string programme, string cible)
        {
            string d = Path.Combine(cible, NomCoffre);
            if (string.Equals(Path.GetFullPath(d), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
                throw new ErreurCoffre("C'est déjà l'emplacement de ce coffre. Choisissez la clé USB.");
            Directory.CreateDirectory(cible);
            CopierVerifie(source, d + ".nouveau");
            if (File.Exists(d))
            {
                if (File.Exists(d + ".ancien")) File.Delete(d + ".ancien");
                File.Move(d, d + ".ancien");
            }
            File.Move(d + ".nouveau", d);
            string p = Path.Combine(cible, "Koufr.exe"), ancienNom = Path.Combine(cible, "Coffre.exe");
            if (!string.Equals(Path.GetFullPath(p), Path.GetFullPath(programme), StringComparison.OrdinalIgnoreCase)) CopierVerifie(programme, p);
            if (File.Exists(ancienNom)) File.Delete(ancienNom);   // nom du programme avant la version 1.2
        }

        static void CopierVerifie(string a, string b)
        {
            File.Copy(a, b, true);
            if (!File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b))) throw new ErreurCoffre("La copie est abîmée. Essayez une autre clé USB.");
        }
    }
}
