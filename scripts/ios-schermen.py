#!/usr/bin/env python3
"""Logt in op de iPhone-simulator en schiet de schermafbeeldingen voor de App Store.

Hoort bij .github/workflows/screenshots-ios.yml en draait alleen daar: hij gaat ervan uit dat er een
simulator draait met Wattzicht erop geinstalleerd.

Waarom een script en geen rij shell-regels in de workflow: het aansturen gebeurt op AutomationId en
niet op coordinaten. idb geeft de hele toegankelijkheidsboom terug met de plek van elk element, dus
zoeken we een element op naam op en rekenen we het midden uit. Verschuift een knop in een volgende
versie van de app, dan blijft dit werken. Dat uitzoeken is net te veel voor een shell-regel.

Een mislukking is hier geen ramp: wat al geschoten is blijft staan en de workflow zet het alsnog
klaar als artefact. Beter een half resultaat dan een lege map.
"""

import json
import os
import pathlib
import subprocess
import sys
import time

UDID = os.environ["SIM_UDID"]
BUNDLE = os.environ["BUNDLE_ID"]
EMAIL = os.environ.get("REVIEW_EMAIL", "")
WACHTWOORD = os.environ.get("REVIEW_WACHTWOORD", "")
MAP = pathlib.Path("schermen")


def idb(*args: str) -> str:
    """idb aanroepen tegen deze simulator."""
    uit = subprocess.run(
        ["idb", *args, "--udid", UDID],
        capture_output=True, text=True, timeout=180,
    )
    if uit.returncode != 0:
        raise RuntimeError(f"idb {' '.join(args)} gaf {uit.returncode}: {uit.stderr.strip()[:400]}")
    return uit.stdout


def boom() -> list[dict]:
    """De toegankelijkheidsboom van het huidige scherm, als platte lijst."""
    regels = idb("ui", "describe-all", "--json").splitlines()
    elementen = []
    for regel in regels:
        regel = regel.strip()
        if not regel:
            continue
        try:
            elementen.append(json.loads(regel))
        except json.JSONDecodeError:
            continue
    # Sommige versies geven een enkele array in plaats van regel-voor-regel.
    if len(elementen) == 1 and isinstance(elementen[0], list):
        return elementen[0]
    return elementen


def zoek(naam: str) -> dict | None:
    """Een element op AutomationId. MAUI zet die op iOS neer als accessibility identifier."""
    for element in boom():
        for sleutel in ("AXIdentifier", "identifier", "AXLabel", "label"):
            if element.get(sleutel) == naam:
                return element
    return None


def wacht_op(naam: str, seconden: int = 30) -> dict:
    einde = time.time() + seconden
    laatste = None
    while time.time() < einde:
        laatste = zoek(naam)
        if laatste:
            return laatste
        time.sleep(2)
    raise RuntimeError(f"'{naam}' kwam niet in beeld binnen {seconden} seconden")


def midden(element: dict) -> tuple[int, int]:
    kader = element.get("frame") or element.get("AXFrame") or {}
    x = kader.get("x", 0) + kader.get("width", 0) / 2
    y = kader.get("y", 0) + kader.get("height", 0) / 2
    return int(x), int(y)


def tik(naam: str) -> None:
    x, y = midden(wacht_op(naam))
    idb("ui", "tap", str(x), str(y))
    time.sleep(1)


def typ(naam: str, tekst: str) -> None:
    tik(naam)
    idb("ui", "text", tekst)
    time.sleep(1)


def schiet(bestandsnaam: str) -> None:
    MAP.mkdir(exist_ok=True)
    doel = MAP / bestandsnaam
    subprocess.run(
        ["xcrun", "simctl", "io", UDID, "screenshot", str(doel)],
        check=True, timeout=120,
    )
    print(f"geschoten: {doel}")


def start_app() -> None:
    """De app naar de voorgrond starten met de ECHTE API.

    De simulator heeft geen lokale server, dus zonder dit praat de app tegen localhost:8080 en laden
    inloggen en dashboard niet. Via SIMCTL_CHILD_* geeft simctl de variabele door aan de app; AppConfig
    leest WATTZICHT_API_BASE en gebruikt dan de productie-API.
    """
    env = dict(os.environ)
    env["SIMCTL_CHILD_WATTZICHT_API_BASE"] = "https://api.wattzicht.nl/api/"
    subprocess.run(["xcrun", "simctl", "launch", UDID, BUNDLE], env=env, timeout=60, check=False)


def scherm_px() -> tuple[int, int]:
    """Pixelgrootte van het scherm via sips (altijd op macOS)."""
    tmp = "/tmp/_sz.png"
    subprocess.run(["xcrun", "simctl", "io", UDID, "screenshot", tmp], check=True, timeout=60)
    w = int(subprocess.check_output(["sips", "-g", "pixelWidth", tmp]).decode().strip().split(":")[-1])
    h = int(subprocess.check_output(["sips", "-g", "pixelHeight", tmp]).decode().strip().split(":")[-1])
    return w, h


def tik_frac(fx: float, fy: float) -> None:
    """Tik op een fractie van het scherm. idb tikt in points (= pixels / 3)."""
    w, h = scherm_px()
    idb("ui", "tap", str(int(fx * w / 3)), str(int(fy * h / 3)))
    time.sleep(1)


def login_via_coord() -> None:
    """Inloggen zonder AutomationIds: idb ziet die hier niet, dus tikken we de velden op hun plek
    (verhoudingen afgelezen van het echte loginscherm) en typen in het veld dat focus heeft."""
    tik_frac(0.50, 0.41)        # e-mailveld
    idb("ui", "text", EMAIL)
    time.sleep(0.5)
    tik_frac(0.50, 0.51)        # wachtwoordveld
    idb("ui", "text", WACHTWOORD)
    time.sleep(0.5)
    tik_frac(0.50, 0.59)        # Inloggen-knop


def main() -> int:
    MAP.mkdir(exist_ok=True)

    # De app zelf naar de voorgrond starten met de echte API (de workflow-launch is al afgekapt), en
    # wachten tot het inlogscherm er echt is voordat we schieten. Zo is 00 de app, niet het thuisscherm.
    start_app()
    try:
        wacht_op("EmailEntry", 45)
    except RuntimeError as fout:
        print(f"::warning title=App kwam niet in beeld::{fout}")
    time.sleep(2)
    schiet("00-login.png")

    if not EMAIL or not WACHTWOORD:
        print("::warning title=Geen inloggegevens::Zet WATTZICHT_REVIEW_EMAIL en "
              "WATTZICHT_REVIEW_PASSWORD als geheim; zonder inloggen blijft het bij het beginscherm.")
        return 0

    try:
        typ("EmailEntry", EMAIL)
        typ("PasswordEntry", WACHTWOORD)
        tik("LoginButton")
    except RuntimeError:
        # idb ziet de AutomationIds niet; dan via coordinaten.
        print("::warning title=Inloggen via coordinaten::AutomationIds niet gevonden, tik op positie.")
        try:
            login_via_coord()
        except RuntimeError as fout:
            print(f"::warning title=Inloggen lukte niet::{fout}")
            schiet("01-inloggen-vastgelopen.png")
            return 0

    # Na het inloggen haalt de app zijn gegevens op; dat duurt even op een koude simulator.
    time.sleep(20)
    schiet("01-dashboard.png")

    # De overige schermen zitten in de tabbalk onderaan. Die hebben nog geen AutomationId, dus we
    # tikken ze aan op hun zichtbare naam. Lukt een tabblad niet, dan slaan we hem over en gaat de
    # rest gewoon door: een ontbrekend scherm is geen reden om alles weg te gooien.
    for bestand, knop in (
        ("02-apparaten.png", "Apparaten"),
        ("03-besparing.png", "Besparing"),
        ("04-advies.png", "Advies"),
    ):
        try:
            tik(knop)
            time.sleep(6)
            schiet(bestand)
        except RuntimeError as fout:
            print(f"::warning title={knop} overgeslagen::{fout}")

    gemaakt = sorted(p.name for p in MAP.glob("*.png"))
    print(f"klaar, {len(gemaakt)} schermen: {', '.join(gemaakt)}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as fout:  # noqa: BLE001 - alles opvangen; het artefact is belangrijker
        print(f"::warning title=Schermen schieten strandde::{fout}")
        sys.exit(0)
