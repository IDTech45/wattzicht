# Beelden voor de Play Store

Gemaakt uit `brand/wattzicht-icon.svg`, de huisstijlversie: geel vlak, navy oog met
bliksem. Niet uit `brand/wattzicht-icon.png`; die staat nog op het oude ontwerp
(navy vlak met geel oog) en is dus achterhaald.

| Bestand | Formaat | Waarvoor |
| --- | --- | --- |
| `play-icon-512.png` | 512x512, RGB, geen transparantie en geen ronde hoeken | het app-icoon in de Play Store; Google zet zelf de mask eroverheen |
| `play-feature-1024x500.png` | 1024x500 | de uitgelichte afbeelding boven de store-pagina |

Opnieuw maken kan met het script in de commit die deze map toevoegde: het tekent de
pad-data uit de SVG met Pillow, op zes keer de grootte, en verkleint daarna. De lijn
van het oog wordt gezet als een reeks overlappende rondjes; `ImageDraw.line` met
`joint="curve"` geeft daar zichtbare kartels.
