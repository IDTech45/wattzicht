#!/usr/bin/env python3
"""Zet een versie klaar in App Store Connect en dient hem in.

Wat hij doet: de versie aanmaken als die er nog niet is, de build eraan hangen, "wat is er nieuw" invullen, eventueel
de schermafbeeldingen vervangen, en indienen ter beoordeling. Na goedkeuring zet Apple hem vanzelf in de winkel.

Zonder --indienen verandert er niets en zie je alleen de stand. Hetzelfde bestand staat in de repo van LaadCash en in
die van Wattzicht.
"""
import argparse
import hashlib
import os
import pathlib
import sys
import time

import jwt
import requests

BASIS = "https://api.appstoreconnect.apple.com/v1"
BEWERKBAAR = {"PREPARE_FOR_SUBMISSION", "DEVELOPER_REJECTED", "REJECTED", "METADATA_REJECTED", "INVALID_BINARY"}


def kop():
    nu = int(time.time())
    token = jwt.encode(
        {"iss": os.environ["API_ISSUER_ID"], "iat": nu, "exp": nu + 900, "aud": "appstoreconnect-v1"},
        os.environ["API_KEY"], algorithm="ES256", headers={"kid": os.environ["API_KEY_ID"], "typ": "JWT"})
    return {"Authorization": f"Bearer {token}"}


def vraag(methode, pad, lading=None, **params):
    r = requests.request(methode, f"{BASIS}/{pad}", headers=kop(), json=lading, params=params, timeout=60)
    if r.status_code >= 400:
        print(f"::error title=Apple {r.status_code}::{methode} {pad}")
        for f in r.json().get("errors", []) if "json" in r.headers.get("content-type", "") else []:
            print("  -", f.get("code"), "|", f.get("detail"))
            for lijst in ((f.get("meta") or {}).get("associatedErrors") or {}).values():
                for g in lijst:
                    print("     *", g.get("code"), "|", g.get("detail"))
        sys.exit(1)
    return r.json() if r.content else {}


def ding(soort, attributen=None, relaties=None, nummer=None):
    d = {"type": soort}
    if nummer:
        d["id"] = nummer
    if attributen:
        d["attributes"] = attributen
    if relaties:
        d["relationships"] = {n: {"data": {"type": t, "id": i}} for n, (t, i) in relaties.items()}
    return {"data": d}


def zet_beelden(taal_id, soort, bestanden):
    sets = vraag("GET", f"appStoreVersionLocalizations/{taal_id}/appScreenshotSets", limit=50)["data"]
    # Een oude reeks in een ander iPhone-formaat gaat bij Apple voor op toestellen met die maat, dus die moet weg.
    for oud in sets:
        ander = oud["attributes"]["screenshotDisplayType"]
        if ander != soort and ander.startswith("APP_IPHONE") and soort.startswith("APP_IPHONE"):
            vraag("DELETE", f"appScreenshotSets/{oud['id']}")
    doel = next((s for s in sets if s["attributes"]["screenshotDisplayType"] == soort), None)
    if doel is None:
        doel = vraag("POST", "appScreenshotSets", ding(
            "appScreenshotSets", {"screenshotDisplayType": soort},
            {"appStoreVersionLocalization": ("appStoreVersionLocalizations", taal_id)}))["data"]
    for oud in vraag("GET", f"appScreenshotSets/{doel['id']}/appScreenshots", limit=50)["data"]:
        vraag("DELETE", f"appScreenshots/{oud['id']}")
    for pad in bestanden:
        inhoud = pad.read_bytes()
        beeld = vraag("POST", "appScreenshots", ding(
            "appScreenshots", {"fileName": pad.name, "fileSize": len(inhoud)},
            {"appScreenshotSet": ("appScreenshotSets", doel["id"])}))["data"]
        for stap in beeld["attributes"]["uploadOperations"]:
            stuk = inhoud[stap["offset"]:stap["offset"] + stap["length"]]
            r = requests.request(stap["method"], stap["url"], data=stuk, timeout=120,
                                 headers={h["name"]: h["value"] for h in stap["requestHeaders"]})
            r.raise_for_status()
        vraag("PATCH", f"appScreenshots/{beeld['id']}", ding(
            "appScreenshots", {"uploaded": True, "sourceFileChecksum": hashlib.md5(inhoud).hexdigest()},
            nummer=beeld["id"]))
        for _ in range(40):
            stand = vraag("GET", f"appScreenshots/{beeld['id']}")["data"]["attributes"]["assetDeliveryState"]
            if stand["state"] in ("COMPLETE", "FAILED"):
                break
            time.sleep(5)
        print(f"  beeld {soort} {pad.name}: {stand['state']} {stand.get('errors') or ''}", flush=True)
        if stand["state"] != "COMPLETE":
            sys.exit(1)


def toon_stand(app, versies):
    print("App:", app["attributes"]["name"], "| hoofdtaal:", app["attributes"]["primaryLocale"])
    for i, v in enumerate(versies):
        print("  versie", v["attributes"]["versionString"], v["attributes"]["appStoreState"])
        if i:
            continue
        for t in vraag("GET", f"appStoreVersions/{v['id']}/appStoreVersionLocalizations")["data"]:
            sets = vraag("GET", f"appStoreVersionLocalizations/{t['id']}/appScreenshotSets", limit=50)["data"]
            aantal = {s["attributes"]["screenshotDisplayType"]:
                      len(vraag("GET", f"appScreenshotSets/{s['id']}/appScreenshots")["data"]) for s in sets}
            print("    taal", t["attributes"]["locale"], "| beelden", aantal)
    for b in vraag("GET", "builds", **{"filter[app]": app["id"], "limit": 4, "sort": "-uploadedDate"})["data"]:
        print("  build", b["attributes"]["version"], b["attributes"]["processingState"])
    for s in vraag("GET", "reviewSubmissions", **{"filter[app]": app["id"], "filter[platform]": "IOS", "limit": 5})["data"]:
        print("  inzending", s["attributes"]["state"], s["attributes"].get("submittedDate"))


def wacht_op_build(app, versie, build):
    """Apple verwerkt een verse upload nog een paar minuten; pas daarna mag hij aan een versie hangen."""
    for _ in range(60):
        builds = vraag("GET", "builds", **{
            "filter[app]": app["id"], "filter[version]": build, "filter[preReleaseVersion.version]": versie})["data"]
        stand = builds[0]["attributes"]["processingState"] if builds else "nog niet zichtbaar"
        if stand == "VALID":
            return builds[0]
        print("  wachten op build", build, stand, flush=True)
        time.sleep(30)
    sys.exit("De build is er na een halfuur nog niet.")


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--bundle", required=True)
    p.add_argument("--versie")
    p.add_argument("--build")
    p.add_argument("--nieuw", help="map met whatsnew-<taalcode>, zoals voor Google Play")
    p.add_argument("--iphone", help="map met beelden voor de iPhone")
    p.add_argument("--iphone-soort", default="APP_IPHONE_67")
    p.add_argument("--ipad", help="map met beelden voor de iPad")
    p.add_argument("--indienen", action="store_true")
    a = p.parse_args()

    app = vraag("GET", "apps", **{"filter[bundleId]": a.bundle})["data"][0]
    versies = vraag("GET", f"apps/{app['id']}/appStoreVersions", **{"filter[platform]": "IOS", "limit": 5})["data"]
    toon_stand(app, versies)
    if not a.indienen:
        return

    build = wacht_op_build(app, a.versie, a.build)

    # Staat er een versie in een inzending die nooit verstuurd is, dan zit die op slot. Eerst eruit halen.
    concepten = vraag("GET", "reviewSubmissions", **{
        "filter[app]": app["id"], "filter[platform]": "IOS", "filter[state]": "READY_FOR_REVIEW"})["data"]
    for c in concepten:
        for item in vraag("GET", f"reviewSubmissions/{c['id']}/items")["data"]:
            vraag("DELETE", f"reviewSubmissionItems/{item['id']}")
    if concepten:
        time.sleep(20)  # Apple zet de versie niet meteen terug op bewerkbaar
        versies = vraag("GET", f"apps/{app['id']}/appStoreVersions", **{"filter[platform]": "IOS", "limit": 5})["data"]

    versie = next((v for v in versies if v["attributes"]["versionString"] == a.versie), None) \
        or next((v for v in versies if v["attributes"]["appStoreState"] in BEWERKBAAR), None)
    if versie is None:
        versie = vraag("POST", "appStoreVersions", ding(
            "appStoreVersions", {"platform": "IOS", "versionString": a.versie, "releaseType": "AFTER_APPROVAL"},
            {"app": ("apps", app["id"])}))["data"]
    elif versie["attributes"]["appStoreState"] not in BEWERKBAAR:
        sys.exit(f"Versie {a.versie} staat op {versie['attributes']['appStoreState']}; daar valt niets aan te wijzigen.")
    vraag("PATCH", f"appStoreVersions/{versie['id']}", ding(
        "appStoreVersions", {"versionString": a.versie, "releaseType": "AFTER_APPROVAL"},
        {"build": ("builds", build["id"])}, nummer=versie["id"]))

    teksten = {f.name.split("whatsnew-")[1][:2]: f.read_text(encoding="utf-8").strip()
               for f in pathlib.Path(a.nieuw).glob("whatsnew-*")}
    for t in vraag("GET", f"appStoreVersions/{versie['id']}/appStoreVersionLocalizations")["data"]:
        taal = t["attributes"]["locale"]
        vraag("PATCH", f"appStoreVersionLocalizations/{t['id']}", ding(
            "appStoreVersionLocalizations", {"whatsNew": teksten.get(taal[:2], teksten["nl"])}, nummer=t["id"]))
        for map_, soort in ((a.iphone, a.iphone_soort), (a.ipad, "APP_IPAD_PRO_3GEN_129")):
            if map_:
                zet_beelden(t["id"], soort, sorted(pathlib.Path(map_).glob("*.png")))

    klaar = vraag("GET", "reviewSubmissions", **{
        "filter[app]": app["id"], "filter[platform]": "IOS", "filter[state]": "READY_FOR_REVIEW"})["data"]
    inzending = klaar[0] if klaar else vraag("POST", "reviewSubmissions", ding(
        "reviewSubmissions", {"platform": "IOS"}, {"app": ("apps", app["id"])}))["data"]
    if not vraag("GET", f"reviewSubmissions/{inzending['id']}/items")["data"]:
        vraag("POST", "reviewSubmissionItems", ding("reviewSubmissionItems", None, {
            "reviewSubmission": ("reviewSubmissions", inzending["id"]),
            "appStoreVersion": ("appStoreVersions", versie["id"])}))
    uit = vraag("PATCH", f"reviewSubmissions/{inzending['id']}", ding(
        "reviewSubmissions", {"submitted": True}, nummer=inzending["id"]))["data"]["attributes"]
    print(f"INGEDIEND: {a.versie} (build {a.build}), stand {uit['state']}")


if __name__ == "__main__":
    main()
