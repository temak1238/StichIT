# StichIT – Konzept und Stand

Bilder in Stickmuster übersetzen, am Tablet ansehen, abhaken und bearbeiten. Zielgeräte: Windows-PC und Android-Tablet (11 Zoll, 2560 × 1600, mit Stift).

## Entscheidungen
- **Avalonia** statt getrennter Oberflächen: Der Editor ist auf beiden Geräten gleich. Das Muster zeichnet Skia direkt. Zeigt sich am Tablet, dass das nicht flüssig läuft, bleibt der Kern und nur die Hülle wird ersetzt.
- **DMC Mouliné**, einfarbige Garne. Effekt-, Metallic- und Verlaufsgarne sind für die automatische Umwandlung ungeeignet und fehlen.
- Garnfarben selbst gemessen (`tools/ThreadColors`), damit keine fremde Farbtabelle übernommen werden muss.
- Ganze Kreuzstiche liegen als Raster vor, **Teilstiche und Rückstiche** als Listen daneben. Modell und Dateiformat enthalten beides schon, Anzeige und Bearbeitung folgen.
- Austausch PC ↔ Tablet über `.stichit`-Dateien (gzip + JSON).

## Umwandlung
1. Verkleinern als Flächenmittel in linearem Licht, ein Wert je Stich.
2. Farben im OKLab-Raum gruppieren (k-Means), jede Gruppe auf ein eigenes Garn einrasten, frei gebliebene Plätze mit dem Garn füllen, das den Restfehler am stärksten senkt.
3. Jeden Stich dem nächstliegenden Garn zuordnen.
4. Einzelne Stiche ohne gleichfarbigen Nachbarn angleichen, deutliche Kontraste bleiben.

## Stufen
| | Inhalt | Stand |
|---|---|---|
| 1 | Prototyp: Umwandlung, Zoom-Ansicht, Speichern | fertig, Test auf dem Tablet steht aus |
| 2 | Zuschnitt, Helligkeit/Kontrast, Vorschau neben dem Original | offen |
| 3 | Abhaken und Fortschritt | offen |
| 4 | Bearbeiten: Stift, Radierer, Füllen, Auswahl, Farbe ersetzen, Teil- und Rückstiche, Rückgängig | offen |
| 5 | PDF mit Symbolen und Garnliste samt Verbrauch, OXS | offen |
| 6 | Text, weitere Garnmarken, Garnvorrat | offen |
