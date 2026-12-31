#!/usr/bin/env python3
"""Schiet de schermafbeeldingen voor de App Store op de iPhone-simulator.

Hoort bij .github/workflows/screenshots-ios.yml en draait alleen daar: hij gaat ervan uit dat er een
simulator draait met Wattzicht erop geinstalleerd.

De app wordt per scherm opnieuw gestart met het scherm als omgevingsvariabele; inloggen doet de
testbuild zelf (zie Services/FotoStand.cs). Tikken via idb werkte niet: de simulator nam geen enkele
tik aan en de winkel stond daardoor met alleen het inlogscherm.

Een mislukking is hier geen ramp: wat al geschoten is blijft staan en de workflow zet het alsnog
klaar als artefact.
"""

import os
import pathlib
import subprocess
import sys
import time

UDID = os.environ["SIM_UDID"]
BUNDLE = os.environ["BUNDLE_ID"]
MAP = pathlib.Path("schermen")

SCHERMEN = (
    ("01-dashboard.png", "//main/home"),
    ("02-advies.png", "//main/advice"),
    ("03-apparaten.png", "//main/devices"),
    ("04-besparing.png", "//main/savings"),
    ("05-meer.png", "//main/settings"),
    ("06-adviseur.png", "InzichtPage"),
)


def start_app(scherm: str | None) -> None:
    """SIMCTL_CHILD_* geeft simctl door aan de app. Zonder API-adres praat hij tegen localhost."""
    env = dict(os.environ)
    env["SIMCTL_CHILD_WATTZICHT_API_BASE"] = "https://api.wattzicht.nl/api/"
    if scherm:
        env["SIMCTL_CHILD_WATTZICHT_FOTO_SCHERM"] = scherm
        env["SIMCTL_CHILD_WATTZICHT_FOTO_EMAIL"] = os.environ.get("REVIEW_EMAIL", "")
        env["SIMCTL_CHILD_WATTZICHT_FOTO_WACHTWOORD"] = os.environ.get("REVIEW_WACHTWOORD", "")
    subprocess.run(["xcrun", "simctl", "terminate", UDID, BUNDLE], timeout=60, check=False, capture_output=True)
    subprocess.run(["xcrun", "simctl", "launch", UDID, BUNDLE], env=env, timeout=120, check=True)


def schiet(bestandsnaam: str) -> None:
    subprocess.run(["xcrun", "simctl", "io", UDID, "screenshot", str(MAP / bestandsnaam)], check=True, timeout=120)
    print(f"geschoten: {bestandsnaam}", flush=True)


def main() -> int:
    MAP.mkdir(exist_ok=True)
    start_app(None)
    time.sleep(30)
    schiet("00-login.png")

    if not os.environ.get("REVIEW_EMAIL") or not os.environ.get("REVIEW_WACHTWOORD"):
        print("::warning title=Geen inloggegevens::Zet WATTZICHT_REVIEW_EMAIL en "
              "WATTZICHT_REVIEW_PASSWORD als geheim; zonder inloggen blijft het bij het beginscherm.")
        return 0

    for i, (bestand, scherm) in enumerate(SCHERMEN):
        try:
            start_app(scherm)
            # Startscherm, inloggen en gegevens ophalen. De eerste keer logt hij ook echt in; daar was
            # veertig seconden te kort voor.
            time.sleep(90 if i == 0 else 40)
            schiet(bestand)
        except (subprocess.SubprocessError, OSError) as fout:
            print(f"::warning title={bestand} overgeslagen::{type(fout).__name__}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
