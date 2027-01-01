"""Dessine le logo de Koufr : un coffre dont la serrure est une hermine bretonne.
Usage : python logo.py <dossier de l'aperçu>   -> koufr.ico ici, apercu.png dans le dossier"""
import os, sys
from PIL import Image, ImageDraw

NUIT, OR, OR_CLAIR, BRUN, BLANC, NOIR = "#14324f", "#eda92c", "#ffd06b", "#5b3410", "#ffffff", "#111111"

def bezier(p0, p1, p2, p3, n=24):
    for i in range(n + 1):
        t = i / n; u = 1 - t
        yield tuple(u**3*a + 3*u*u*t*b + 3*u*t*t*c + t**3*d for a, b, c, d in zip(p0, p1, p2, p3))

def hermine(d, cx, cy, h, couleur):
    """Moucheture : trois points en croix, puis une queue qui s'évase en trois pointes."""
    P = lambda x, y: (cx + x*h, cy + y*h)
    r = .105
    for x, y in ((0, -.39), (-.2, -.2), (.2, -.2)):
        d.polygon([P(x, y-r*1.25), P(x+r, y), P(x, y+r*1.25), P(x-r, y)], fill=couleur)
    droite = list(bezier((0, -.2), (.06, .1), (.12, .28), (.34, .4))) + [(.15, .37), (0, .52)]
    d.polygon([P(x, y) for x, y in droite + [(-x, y) for x, y in reversed(droite)]], fill=couleur)

def logo(taille):
    k = 8 if taille <= 64 else 4
    n = taille * k; petit = taille <= 24
    im = Image.new("RGBA", (n, n), (0, 0, 0, 0)); d = ImageDraw.Draw(im)
    R = lambda x0, y0, x1, y1: [x0*n, y0*n, x1*n - 1, y1*n - 1]
    d.rounded_rectangle(R(0, 0, 1, 1), radius=.21*n, fill=NUIT)
    g, dr, haut, joint, bas = (.08, .92, .15, .42, .88) if petit else (.13, .87, .2, .44, .83)
    d.rounded_rectangle(R(g, haut, dr, joint + .1), radius=.17*n, fill=OR_CLAIR)          # couvercle bombé
    d.rounded_rectangle(R(g, joint, dr, bas), radius=.05*n, fill=OR)                      # caisse
    d.rectangle(R(g, joint, dr, joint + .1), fill=OR)
    if not petit:                                                                         # ferrures
        for x in (.215, .715):
            d.rectangle(R(x, haut, x + .07, bas), fill=BRUN)
    d.rectangle(R(g, joint - .022, dr, joint + .022), fill=BRUN)
    c, r = ((.5, .57), .3) if petit else ((.5, .545), .215)
    d.ellipse(R(c[0]-r-.025, c[1]-r-.025, c[0]+r+.025, c[1]+r+.025), fill=BRUN)
    d.ellipse(R(c[0]-r, c[1]-r, c[0]+r, c[1]+r), fill=BLANC)
    hermine(d, c[0]*n, (c[1]-.005)*n, r*1.62*n, NOIR)
    return im.resize((taille, taille), Image.LANCZOS)

tailles = [16, 20, 24, 32, 48, 64, 256]
ims = [logo(t) for t in tailles]
ims[-1].save(os.path.join(os.path.dirname(os.path.abspath(__file__)), "koufr.ico"), format="ICO",
             sizes=[(t, t) for t in tailles], append_images=ims[:-1], bitmap_format="bmp")
planche = Image.new("RGB", (620, 290), "#e8e8e8"); ImageDraw.Draw(planche).rectangle([310, 0, 620, 290], fill="#202020")
planche.paste(ims[-1], (20, 17), ims[-1])
for x0 in (290, 330):
    y = 15
    for im in ims[:-1]:
        planche.paste(im, (x0 - (im.width if x0 == 290 else 0) + (0 if x0 == 330 else 10), y), im); y += im.height + 10
planche.save(os.path.join(sys.argv[1], "apercu.png"))
