# Koufr

<img src="docs/logo.png" width="96" alt="Logo de Koufr : un coffre dont la serrure est une hermine">

**Koufr** (« coffre » en breton) garde vos mots de passe dans un seul fichier chiffré, sur votre PC ou une clé USB. Un seul code l'ouvre. Il n'y a ni serveur, ni compte, ni connexion à Internet.

![Liste des fiches](docs/principale.png)

## Ce qu'il fait

- Il range pour chaque site le nom, l'adresse, l'identifiant, le mot de passe et des notes.
- Il importe les exports de Bitwarden et Vaultwarden (JSON simple ou protégé par mot de passe), de Chrome et de Firefox (CSV), sans recopier les comptes identiques.
- Il retrouve la date des mots de passe et propose de ne garder que le plus récent. Les anciens vont dans les notes de la fiche.
- Il copie le coffre et le programme sur une clé USB, puis vérifie la copie.
- Il efface du presse-papiers un mot de passe copié au bout de 30 secondes, et le tient hors de l'historique de Windows.
- Il se ferme après 10 minutes sans activité.

| Créer le coffre | Garder les plus récents |
|---|---|
| ![Création du coffre](docs/code.png) | ![Comptes en double](docs/groupes.png) |

## À lire avant de l'utiliser

- **Koufr n'a pas été audité par un spécialiste.** Pour un logiciel éprouvé, voyez [KeePassXC](https://keepassxc.org).
- **Un code oublié ne se récupère pas.** Notez-le sur papier.
- **Un PC infecté peut lire ce que vous tapez.** Koufr protège le fichier, pas l'ordinateur.
- Les exports CSV des navigateurs sont en clair : effacez-les après l'importation. Koufr vous le propose.
- Les pièces jointes et les clés d'accès (passkeys) ne sont pas importées.

## Installation

1. Téléchargez `Koufr.exe` depuis la [dernière version](https://github.com/choisnel56-ui/Koufr/releases/latest).
2. Mettez-le dans un dossier à lui : le coffre est créé à côté du programme.
3. Lancez-le et choisissez votre code.

Il faut Windows 10 ou 11, avec .NET Framework 4.8, normalement déjà présent. Le programme n'est pas signé : Windows affiche un avertissement au premier lancement. L'empreinte SHA-256 du fichier est donnée avec chaque version.

Pour le fabriquer vous-même, aucun outil de développement n'est nécessaire : Windows fournit le compilateur. Dans Git Bash, avec Python installé :

```bash
bash construire.sh /c/Temp/koufr
```

Le script crée `Koufr.exe` dans ce dossier, puis lance les tests avec de faux mots de passe. Le dossier doit être réservé à cet usage : son sous-dossier `essai` est effacé à chaque fois.

## Chiffrement

Koufr utilise les fonctions de chiffrement de Windows.

| Élément | Choix |
|---|---|
| Clés | PBKDF2-HMAC-SHA512, 1 000 000 d'itérations, sel aléatoire de 32 octets |
| Données | AES-256-CBC, nouveau vecteur d'initialisation à chaque enregistrement |
| Intégrité | HMAC-SHA256 de tout le fichier, vérifié avant le déchiffrement |

```
"COFFRE01" (8) | itérations (4, petit-boutiste) | sel (32) | IV (16) | données chiffrées | HMAC (32)
```

Les données déchiffrées sont du JSON. [tests/verif.py](tests/verif.py) relit un coffre avec Python et OpenSSL, sans rien reprendre du programme : vos données ne dépendent donc pas de Koufr.

À chaque enregistrement, le nouveau fichier est relu et déchiffré avant de remplacer l'ancien, qui reste à côté avec l'extension `.ancien`.

Pour les dates de Chrome, absentes de son export, Koufr lit dans les données locales de Chrome les sites, les identifiants et les dates. Il ne demande jamais la colonne des mots de passe ([DatesChrome.cs](DatesChrome.cs)).

## Licence

[MIT](LICENSE). Programme écrit avec l'aide de Claude.
