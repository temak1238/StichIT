# StichIT

Macht aus Bildern Stickmuster für Kreuzstich mit DMC-Garnen, für Windows und Android-Tablets. **Früher Prototyp.**

## Was schon geht
- Foto öffnen und in ein Muster umwandeln: Größe (bis 400 Stiche breit) und Zahl der Farben (bis 60) per Regler, einzelne verstreute Stiche werden geglättet
- passende DMC-Mouliné-Garne aus 482 einfarbigen Tönen, Garnliste mit Stichzahlen
- fertige Größe in cm je nach Stoff
- Ansicht mit Farben, Symbolen oder beidem, Zehnerraster und Linealen, Vergleich mit dem Foto
- stufenlos zoomen und verschieben (Finger, Stift, Maus), eine Garnfarbe hervorheben, Kästchen antippen
- Muster als `.stichit`-Datei speichern und auf dem anderen Gerät öffnen

Geplant sind Abhaken, Bearbeiten, Teil- und Rückstiche, PDF-Ausgabe und Austausch per OXS, siehe [docs/Konzept.md](docs/Konzept.md).

Alles läuft auf dem Gerät. Die App braucht kein Internet und keine Berechtigungen.

## Bauen
.NET 10 SDK, für das Tablet zusätzlich der Workload `android` und das Android SDK.

```powershell
dotnet run --project src/StichIT.Desktop
dotnet test tests/StichIT.Tests
pwsh build/Build-Package.ps1   # Windows-Paket und APK nach publish\
```

## Aufbau
| Projekt | Inhalt |
|---|---|
| `src/StichIT.Core` | Garne, Muster, Umwandlung, Dateiformat |
| `src/StichIT.App` | gemeinsame Oberfläche (Avalonia, Skia) |
| `src/StichIT.Desktop`, `src/StichIT.Android` | Startprogramme |
| `tools/ThreadColors` | misst Garnfarben aus Fotos einer Farbkarte |

## Garnfarben
Die Farbwerte sind selbst aus Fotos einer Garnkarte gemessen und nur Näherungen: Licht, Kamera und Bildschirm verfälschen Farben. Im Zweifel gilt der Vergleich mit dem echten Garn. DMC ist eine Marke der DMC-Gruppe; dieses Projekt steht in keiner Verbindung zu DMC.
