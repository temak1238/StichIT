# StichIT

Macht aus Bildern Stickmuster für Kreuzstich mit DMC-Garnen, für Windows und Android-Tablets. **Früher Prototyp.**

## Was schon geht
Drei Schritte: **Foto** (zuschneiden, Größe, Farben), **Muster** (bearbeiten) und **Sticken** (abhaken). Helles und dunkles Design (auf Wunsch wie das Gerät), Größe der Bedienung einstellbar, quer und hochkant.

- Foto öffnen und in ein Muster umwandeln: Größe (bis 999 Stiche) und Zahl der Farben (bis 60) per Regler oder Zahl, einzelne verstreute Stiche werden geglättet
- Foto vorher zuschneiden, Helligkeit und Kontrast einstellen, mit Sofortvorschau
- passende DMC-Mouliné-Garne aus 482 einfarbigen Tönen, Garnliste mit Stichzahlen
- fertige Größe in cm je nach Stoff
- Ansicht mit Farben, Symbolen oder beidem, Zehnerraster und Linealen, Vergleich mit dem Foto
- stufenlos zoomen und verschieben (Finger, Stift, Maus), eine Garnfarbe hervorheben, Kästchen antippen
- **Abhaken:** Werkzeug „Hand“ verschiebt, „Abhaken“ markiert gestickte Stiche, mit Stift, Finger oder Maus. Ist ein Garn gewählt, wird nur dieses abgehakt. Rückgängig, Fortschritt gesamt und je Garn
- **Bearbeiten:** malen, radieren, Flächen füllen, Garn mit der Pipette aufnehmen, Garne hinzufügen, ersetzen und zusammenlegen
- **Teil- und Rückstiche:** halbe Stiche in beide Richtungen, Viertelstiche und (kombiniert) Dreiviertelstiche, Rückstiche von Punkt zu Punkt
- **PDF:** Übersicht, Garnliste mit geschätztem Verbrauch in Strängen und das Muster auf A4-Seiten, farbig oder schwarz-weiß, auf Wunsch nur die Garnliste als Einkaufszettel
- der Arbeitsstand wird laufend gesichert und beim nächsten Start geöffnet
- Muster samt Fortschritt, Foto und Einstellungen als `.stichit`-Datei speichern und auf dem anderen Gerät öffnen

Geplant ist der Austausch per OXS, siehe [docs/Konzept.md](docs/Konzept.md).

Alles läuft auf dem Gerät. Die Tablet-App braucht kein Internet und keine Berechtigungen. Das Windows-Programm fragt beim Start nur bei GitHub nach, ob es eine neue Version gibt.

## Installieren
**Android-Tablet (Android 8 oder neuer), mit automatischen Updates:** In [Obtainium](https://github.com/ImranR98/Obtainium) „App hinzufügen“ und als Quelle `https://github.com/temak1238/StichIT` eintragen. Obtainium holt die APK aus dem neuesten Release und meldet neue Versionen. Wer die Vorabversion 0.1.0 installiert hat, muss sie einmal deinstallieren; gespeicherte Muster bleiben erhalten.

**Windows:** `StichIT-<Version>-win-x64.zip` aus den [Releases](https://github.com/temak1238/StichIT/releases/latest) entpacken und `StichIT.exe` starten. Das Programm ist nicht signiert, Windows fragt deshalb beim ersten Start nach. Neue Versionen (ab 0.7.2) meldet StichIT selbst und spielt sie auf Wunsch ein; von Hand geht es über ☰ → „Nach Updates suchen“.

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

## Lizenz
[MIT](LICENSE)

## Garnfarben
Die Farbwerte sind selbst aus Fotos einer Garnkarte gemessen und nur Näherungen: Licht, Kamera und Bildschirm verfälschen Farben. Im Zweifel gilt der Vergleich mit dem echten Garn. DMC ist eine Marke der DMC-Gruppe; dieses Projekt steht in keiner Verbindung zu DMC.
