#!/usr/bin/env python3
"""Zet kale schermen van de app in een plaat voor de winkels: bijschrift boven, het toestel eronder.

De kale schermen komen uit de workflow screenshots-ios (artifact wattzicht-ios-schermen) of van de emulator, met de
proefwoning erin. Draaien:  python scripts/winkelplaten.py iphone <map met kale schermen>
"""
import pathlib
import sys

from PIL import Image, ImageDraw, ImageFont

WORTEL = pathlib.Path(__file__).resolve().parent.parent
LETTERS = WORTEL / "src/Wattzicht.App/Resources/Fonts"
FORMATEN = {  # breedte, hoogte, doelmap
    "iphone": (1320, 2868, "docs/screenshots/appstore"),
    "ipad": (2064, 2752, "docs/screenshots/appstore/ipad"),
    "play": (1080, 1920, "docs/screenshots/play"),
}
PLATEN = [
    ("01-dashboard", "Je huis in één blik", "Zon, batterij, laadpaal en net op één scherm"),
    ("04-besparing", "Weet wat je bespaart", "Per dag, week, maand en jaar, in euro's"),
    ("02-advies", "Laad op het juiste uur", "Je zon en de stroomprijs van morgen samen"),
    ("06-adviseur", "Advies voor je huis", "Een maandrapport en de zon van morgen"),
]


def letter(naam, maat):
    return ImageFont.truetype(str(LETTERS / f"{naam}.ttf"), maat)


def regels(tekening, tekst, font, breed):
    uit = [""]
    for woord in tekst.split():
        proef = f"{uit[-1]} {woord}".strip()
        if tekening.textlength(proef, font=font) <= breed or not uit[-1]:
            uit[-1] = proef
        else:
            uit.append(woord)
    return uit


def plaat(kaal, kop, sub, b, h):
    beeld = Image.new("RGB", (b, h), "#F5C518")
    t = ImageDraw.Draw(beeld)
    y = round(h * 0.045)
    for tekst, font, kleur, hoogte in (
            (kop, letter("BricolageGrotesque-Bold", round(b * 0.082)), "#0A2540", 1.08),
            (sub, letter("InstrumentSans-Medium", round(b * 0.038)), "#3D3410", 1.35)):
        for regel in regels(t, tekst, font, b * 0.86):
            t.text((b / 2, y), regel, font=font, fill=kleur, anchor="ma")
            y += round(font.size * hoogte)
        y += round(h * 0.008)

    y += round(h * 0.014)
    tb = round(b * 0.8)
    scherm = Image.open(kaal).convert("RGB")
    scherm = scherm.resize((tb, round(scherm.height * tb / scherm.width)), Image.LANCZOS)
    rand, rond = round(b * 0.012), round(b * 0.06)
    x = (b - tb) // 2
    # Het toestel loopt onder de plaat door; daarom steken de onderste hoeken buiten beeld als het scherm lang is.
    t.rounded_rectangle((x - rand, y - rand, x + tb + rand, y + scherm.height + rand), rond + rand, fill="#0A2540")
    masker = Image.new("L", scherm.size, 0)
    ImageDraw.Draw(masker).rounded_rectangle((0, 0, *scherm.size), rond, fill=255)
    beeld.paste(scherm, (x, y), masker)
    return beeld


def main():
    soort, bron = sys.argv[1], pathlib.Path(sys.argv[2])
    b, h, doel = FORMATEN[soort]
    map_ = WORTEL / doel
    map_.mkdir(parents=True, exist_ok=True)
    for oud in map_.glob("*.png"):
        oud.unlink()
    for i, (naam, kop, sub) in enumerate(PLATEN, 1):
        plaat(bron / f"{naam}.png", kop, sub, b, h).save(map_ / f"{i}-{naam[3:]}.png", optimize=True)
    print(f"{len(PLATEN)} platen in {map_}")


if __name__ == "__main__":
    main()
