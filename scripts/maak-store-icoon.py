"""
Maakt het winkel-icoon (512x512 PNG) uit dezelfde vorm als het app-icoon.

Waarom dit een script is en geen los bestand: brand/store/play-icon-512.png liep uit de pas met wat
er op het toestel stond. In de Play Store stond een geel vlak met een navy oog, op de telefoon een
navy vlak met een geel oog. Twee bestanden die niemand naast elkaar legt, lopen vanzelf uit elkaar.

Draaien:  python scripts/maak-store-icoon.py
"""
from PIL import Image, ImageDraw

NAVY = (15, 23, 42)        # night
WIT = (255, 255, 255)
IRIS_BOVEN = (255, 209, 102)  # sun-light
IRIS_ONDER = (245, 158, 11)   # sun

MAAT = 512
SCHAAL = 4  # eerst groot tekenen en daarna verkleinen: dat scheelt kartelranden


def bezier(p0, p1, p2, p3, stappen=120):
    """Punten op een kubische bezier, zodat PIL de oogvorm kan tekenen."""
    punten = []
    for i in range(stappen + 1):
        t = i / stappen
        m = 1 - t
        x = m**3 * p0[0] + 3 * m**2 * t * p1[0] + 3 * m * t**2 * p2[0] + t**3 * p3[0]
        y = m**3 * p0[1] + 3 * m**2 * t * p1[1] + 3 * m * t**2 * p2[1] + t**3 * p3[1]
        punten.append((x, y))
    return punten


def band(punten, halve_dikte):
    """
    De lijn als gesloten vlak: elk punt loodrecht naar buiten en naar binnen verschoven.

    De richting in een punt is de lijn tussen zijn buren; de normaal staat daar loodrecht op. Zo
    blijft de dikte overal gelijk, ook in de punten van het oog waar de bocht het scherpst is.
    """
    import math

    buiten, binnen = [], []
    n = len(punten)
    for i, (x, y) in enumerate(punten):
        vx, vy = punten[(i + 1) % n]
        wx, wy = punten[(i - 1) % n]
        dx, dy = vx - wx, vy - wy
        lengte = math.hypot(dx, dy) or 1.0
        nx, ny = -dy / lengte, dx / lengte
        buiten.append((x + nx * halve_dikte, y + ny * halve_dikte))
        binnen.append((x - nx * halve_dikte, y - ny * halve_dikte))
    return buiten + binnen[::-1]


def oogvorm():
    """Exact de vorm uit appiconfg.svg, als punten."""
    return (
        bezier((256, 120), (342, 120), (404, 194), (432, 256))
        + bezier((432, 256), (404, 318), (342, 392), (256, 392))
        + bezier((256, 392), (170, 392), (108, 318), (80, 256))
        + bezier((80, 256), (108, 194), (170, 120), (256, 120))
    )


def maak():
    s = SCHAAL
    doek = Image.new("RGB", (MAAT * s, MAAT * s), NAVY)
    teken = ImageDraw.Draw(doek)

    # Het witte oog: de lijn uit de SVG, dikte 46.
    #
    # Niet met teken.line: die zet bij elk punt een rondje neer en dat geeft een rafelige rand bij
    # zo'n dikke lijn. In plaats daarvan de lijn als band tekenen, door elk punt loodrecht naar
    # binnen en naar buiten te verschuiven met de halve dikte.
    punten = [(x * s, y * s) for x, y in oogvorm()]
    straal_lijn = 23 * s
    teken.polygon(band(punten, straal_lijn), fill=WIT)
    # En een rondje op elk punt: dat is de ronde verbinding uit de SVG (stroke-linejoin="round").
    # Zonder dit houd je een inkeping in de twee scherpe punten van het oog, waar de band zichzelf
    # kruist. De punten liggen dicht genoeg op elkaar dat de rondjes elkaar ruim overlappen.
    for x, y in punten:
        teken.ellipse([x - straal_lijn, y - straal_lijn, x + straal_lijn, y + straal_lijn], fill=WIT)

    # De gele iris, met een verloop van licht naar donker zoals in het merkbestand.
    straal = 100 * s
    midden = (256 * s, 256 * s)
    iris = Image.new("RGB", (straal * 2, straal * 2))
    verloop = ImageDraw.Draw(iris)
    for y in range(straal * 2):
        f = y / (straal * 2 - 1)
        kleur = tuple(round(IRIS_BOVEN[k] + (IRIS_ONDER[k] - IRIS_BOVEN[k]) * f) for k in range(3))
        verloop.line([(0, y), (straal * 2, y)], fill=kleur)
    masker = Image.new("L", (straal * 2, straal * 2), 0)
    ImageDraw.Draw(masker).ellipse([0, 0, straal * 2 - 1, straal * 2 - 1], fill=255)
    doek.paste(iris, (midden[0] - straal, midden[1] - straal), masker)

    # De bliksem, in navy, binnen de iris.
    bliksem = [(274, 172), (212, 274), (254, 274), (238, 340), (304, 236), (262, 236)]
    teken.polygon([(x * s, y * s) for x, y in bliksem], fill=NAVY)

    return doek.resize((MAAT, MAAT), Image.LANCZOS)


if __name__ == "__main__":
    doel = "brand/store/play-icon-512.png"
    maak().save(doel, optimize=True)
    print(f"geschreven: {doel}")
