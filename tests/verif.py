"""Contrôle indépendant du programme : Python et openssl, sans rien reprendre de Coeur.cs.
  verif.py preparer <dossier>  : fabrique deux faux exports Vaultwarden (simple et protégé)
  verif.py relire <dossier>    : déchiffre essai.coffre selon le format décrit
"""
import base64, datetime, hashlib, hmac, json, os, struct, subprocess, sys

def aes(cle, iv, donnees, sens):
    return subprocess.run(["openssl", "enc", sens, "-aes-256-cbc", "-K", cle.hex(), "-iv", iv.hex()],
                          input=donnees, capture_output=True, check=True).stdout

action, d = sys.argv[1:]
if action == "preparer":
    os.makedirs(d, exist_ok=True)
    clair = {"encrypted": False, "folders": [{"id": "d1", "name": "Maison"}], "items": [
        {"id": "id-1", "type": 1, "name": "Banque", "folderId": "d1", "notes": None,
         "fields": [{"name": "PIN", "value": "0000", "type": 1}],
         "login": {"username": "alice", "password": "Faux-1!", "totp": "JBSWY3DP", "fido2Credentials": [{"credentialId": "x"}],
                   "uris": [{"match": None, "uri": "https://banque.exemple"}, {"uri": "https://b2.exemple"}]}},
        {"id": "id-2", "type": 3, "name": "Carte", "folderId": None, "notes": None, "card": {"brand": "Visa", "number": "4242", "code": None}},
        {"id": "id-3", "type": 2, "name": "Note", "folderId": None, "notes": "ligne 1\nligne 2", "secureNote": {"type": 0}},
        {"id": "id-4", "type": 1, "name": "Forum", "folderId": None, "notes": None,
         "login": {"username": None, "password": "é€", "totp": None, "uris": None}}]}
    texte = json.dumps(clair, ensure_ascii=False).encode()
    open(os.path.join(d, "export-clair.json"), "wb").write(texte)
    import sqlite3
    us = lambda a, m, j: int((datetime.datetime(a, m, j, 12) - datetime.datetime(1601, 1, 1)).total_seconds()) * 10**6
    def base(profil, lignes):
        os.makedirs(os.path.join(d, "chrome", profil))
        b = sqlite3.connect(os.path.join(d, "chrome", profil, "Login Data"))
        b.execute("create table logins(origin_url text, signon_realm text, username_value text, password_value blob, date_created int, date_password_modified int, blacklisted_by_user int)")
        b.executemany("insert into logins values(?,?,?,x'00',?,?,0)", lignes); b.commit(); b.close()
    base("Default", [("https://a.exemple/login", "https://a.exemple/", "alice", us(2019, 1, 1), us(2020, 1, 2)),
                     ("https://b.exemple/", "https://b.exemple/", "alice", us(2021, 5, 5), 0), ("https://c.exemple/", "https://c.exemple/", "alice", us(2021, 1, 1), 0)])
    base("Profile 1", [("https://c.exemple/", "https://c.exemple/", "alice", us(2023, 1, 1), 0)])
    sel, n = base64.b64encode(os.urandom(16)).decode(), 600000
    cle = hashlib.pbkdf2_hmac("sha256", b"motdepasse-export", sel.encode(), n, 32)
    enc, mac = (hmac.new(cle, x + b"\x01", "sha256").digest() for x in (b"enc", b"mac"))
    def chaine(t):
        iv = os.urandom(16); ct = aes(enc, iv, t, "-e")
        return "2." + "|".join(base64.b64encode(x).decode() for x in (iv, ct, hmac.new(mac, iv + ct, "sha256").digest()))
    json.dump({"encrypted": True, "passwordProtected": True, "salt": sel, "kdfType": 0, "kdfIterations": n,
               "encKeyValidation_DO_NOT_EDIT": chaine(b"x"), "data": chaine(texte)},
              open(os.path.join(d, "export-protege.json"), "w"))
else:
    f = open(os.path.join(d, "essai.coffre"), "rb").read()
    n = struct.unpack("<i", f[8:12])[0]
    k = hashlib.pbkdf2_hmac("sha512", "autre phrase de passe 77".encode(), f[12:44], n, 64)
    assert f[:8] == b"COFFRE01" and hmac.compare_digest(hmac.new(k[32:], f[:-32], "sha256").digest(), f[-32:])
    fiches = json.loads(aes(k[:32], f[44:60], f[60:-32], "-d"))
    assert len(fiches) == 5 and fiches[0]["MotDePasse"] == "pà,ss\"€\n漢"
    print("OK     relecture indépendante :", len(fiches), "fiches,", n, "itérations")
