# StichIT – Konzept und Stand

Bilder in Stickmuster übersetzen, am Tablet ansehen, abhaken und bearbeiten. Zielgeräte: Windows-PC und Android-Tablet (11 Zoll, 2560 × 1600, mit Stift).

## Entscheidungen
- **Avalonia** statt getrennter Oberflächen: Der Editor ist auf beiden Geräten gleich. Das Muster zeichnet Skia direkt. Zeigt sich am Tablet, dass das nicht flüssig läuft, bleibt der Kern und nur die Hülle wird ersetzt.
- **DMC Mouliné**, einfarbige Garne. Effekt-, Metallic- und Verlaufsgarne sind für die automatische Umwandlung ungeeignet und fehlen.
- Garnfarben selbst gemessen (`tools/ThreadColors`), damit keine fremde Farbtabelle übernommen werden muss.
- Ganze Kreuzstiche liegen als Raster vor, **Teilstiche und Rückstiche** als Listen daneben. Teilstiche zählen als Stiche und lassen sich abhaken, Rückstiche noch nicht. Ein ganzer Stich und Teilstiche schließen sich im selben Kästchen aus; Teilstiche verdrängen einander nur auf demselben Fadenweg, damit Dreiviertelstiche gehen. Rückstiche rasten an Ecken oder auch an halben Kästchen ein.
- Austausch PC ↔ Tablet über `.stichit`-Dateien (gzip + JSON).

- **Werkzeuge statt Zeigerart:** „Hand“ (Standard) verschiebt, „Abhaken“, „Malen“ und „Radieren“ wirken beim Streichen, „Füllen“ und „Pipette“ beim Antippen, jeweils mit Stift, Finger oder Maus, damit auch Tablets ohne Stift funktionieren. Zwei Finger verschieben und zoomen immer. Solange der Stift aufliegt, zählen Finger nicht (Handballen).
- **Regler haben immer ein Zahlenfeld** (`NumberSlider`); das Feld darf über das Reglerende hinausgehen.
- Ein gemeinsames Rückgängig für Abhaken und Bearbeiten (`PatternEditor`). Übermalte Stiche verlieren den Haken, beim Ersetzen eines Garns bleibt er.
- Wurde am Muster gearbeitet, ist die Umwandlung gesperrt; „Größe und Farben ändern“ erzeugt nach Rückfrage neu. Danach fragt „Speichern“ wieder nach einem Namen („Blume 2“), damit die Datei mit den Haken nicht überschrieben wird.
- **Foto und Einstellungen** liegen in der `.stichit`-Datei (Version 3), höchstens 3000 Punkte lang und ohne Aufnahmedaten wie den Ort. Im Arbeitsstand ist das Foto eine eigene Datei, die nur bei einem neuen Foto geschrieben wird.
- Der Arbeitsstand liegt laufend im Datenordner der App, in die eigene Datei kommt er erst mit „Speichern“. Dateien mit Fortschritt haben mindestens Version 2, mit Teil- oder Rückstichen Version 4.

- **Abgehakt** zeigt hellen Grund mit Häkchen, klein gezoomt eine Schraffur. Eine Farbe allein reicht nicht, sie fällt auf ähnlichen Garnen nicht auf (Test über alle Garne).
- **Dateidialog:** Namen ohne Endung vorschlagen, Avalonia hängt `DefaultExtension` selbst an.

- **Foto anpassen** ändert nie das gespeicherte Foto, sondern nur Ausschnitt und Tonwerte in den Einstellungen (Dateiversion 5). Vorschau und Umwandlung nutzen dieselbe Tabelle. Helligkeit ist eine Gammakurve, damit Lichter nicht zulaufen.

## Garnverbrauch
Je Kreuzstich 4,83 Kästchenbreiten Faden (vorn zwei Diagonalen, hinten zwei gerade Stücke), halber Stich die Hälfte, Viertelstich 30 %, Rückstich das Dreifache seiner Länge mit einem Faden. Dazu 20 % Zuschlag. Ein Strang hat 8 m mit 6 Fäden.

## Umwandlung
1. Verkleinern als Flächenmittel in linearem Licht, ein Wert je Stich.
2. Farben im OKLab-Raum gruppieren (k-Means), jede Gruppe auf ein eigenes Garn einrasten, frei gebliebene Plätze mit dem Garn füllen, das den Restfehler am stärksten senkt.
3. Jeden Stich dem nächstliegenden Garn zuordnen.
4. Einzelne Stiche ohne gleichfarbigen Nachbarn angleichen, deutliche Kontraste bleiben.

## Stufen
| | Inhalt | Stand |
|---|---|---|
| 1 | Prototyp: Umwandlung, Zoom-Ansicht, Speichern | fertig, läuft auf dem Tablet |
| 2 | Zuschnitt, Helligkeit, Kontrast mit Vorschau am Foto | fertig |
| 3 | Abhaken und Fortschritt | fertig (ganze Kreuzstiche) |
| 4a | Bearbeiten: Malen, Radieren, Füllen, Pipette, Garn hinzufügen und ersetzen, Rückgängig | fertig |
| 4b | Teil- und Rückstiche zeichnen, radieren und anzeigen | fertig |
| 4c | Rückstiche abhaken, Auswahl kopieren und spiegeln | offen |
| 5a | PDF mit Symbolen und Garnliste samt Verbrauch | fertig |
| 5b | Austausch per OXS | offen |
| – | Design: eigener Durchgang, wenn die Funktionen stehen | offen |
| 6 | Text, weitere Garnmarken, Garnvorrat | offen |
