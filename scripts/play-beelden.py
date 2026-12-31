#!/usr/bin/env python3
"""Vervangt de schermafbeeldingen in Google Play, met hetzelfde serviceaccount als de uitrol van de app.

Zonder --vervangen laat hij alleen zien wat er staat. Hetzelfde bestand staat in de repo van LaadCash en in die van
Wattzicht. Google beoordeelt de wijziging zelf nog; daarna staat hij in de winkel.
"""
import argparse
import json
import os
import pathlib
import sys

import requests
from google.auth.transport.requests import Request
from google.oauth2 import service_account

BASIS = "https://androidpublisher.googleapis.com/androidpublisher/v3/applications"
UPLOAD = "https://androidpublisher.googleapis.com/upload/androidpublisher/v3/applications"


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--app", required=True)
    p.add_argument("--telefoon", required=True)
    p.add_argument("--tablet", help="map met beelden voor tablets, voor allebei de tabletmaten")
    p.add_argument("--vervangen", action="store_true")
    a = p.parse_args()

    sleutel = service_account.Credentials.from_service_account_info(
        json.loads(os.environ["PLAY_SERVICE_ACCOUNT_JSON"]), scopes=["https://www.googleapis.com/auth/androidpublisher"])
    sleutel.refresh(Request())
    kop = {"Authorization": f"Bearer {sleutel.token}"}

    def vraag(methode, url, **k):
        r = requests.request(methode, url, headers={**kop, **k.pop("headers", {})}, timeout=120, **k)
        if r.status_code >= 400:
            print(f"::error title=Google {r.status_code}::{methode} {url.split('/v3/')[1]}")
            print(r.text[:800])
            sys.exit(1)
        return r.json() if r.content else {}

    edit = vraag("POST", f"{BASIS}/{a.app}/edits", json={})["id"]
    basis = f"{BASIS}/{a.app}/edits/{edit}"
    beelden = {"phoneScreenshots": a.telefoon}
    if a.tablet:
        beelden |= {"sevenInchScreenshots": a.tablet, "tenInchScreenshots": a.tablet}

    hoofdtaal = vraag("GET", f"{basis}/details")["defaultLanguage"]
    for winkel in vraag("GET", f"{basis}/listings").get("listings", []):
        taal = winkel["language"]
        for soort, map_ in beelden.items():
            oud = vraag("GET", f"{basis}/listings/{taal}/{soort}").get("images", [])
            print(taal, soort, len(oud), flush=True)
            # Een taal zonder eigen beelden neemt die van de hoofdtaal over; dat laten we zo.
            if not a.vervangen or (not oud and taal != hoofdtaal):
                continue
            vraag("DELETE", f"{basis}/listings/{taal}/{soort}")
            for pad in sorted(pathlib.Path(map_).glob("*.png")):
                vraag("POST", f"{UPLOAD}/{a.app}/edits/{edit}/listings/{taal}/{soort}?uploadType=media",
                      data=pad.read_bytes(), headers={"Content-Type": "image/png"})
                print("  ", pad.name, flush=True)

    if a.vervangen:
        vraag("POST", f"{basis}:commit")
        print("VERVANGEN")
    else:
        vraag("DELETE", basis)


if __name__ == "__main__":
    main()
