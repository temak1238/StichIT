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

- **Aufbau der Oberfläche:** drei Schritte, jeder zeigt nur seine Werkzeuge und beginnt mit der Hand. Dateien, PDF, Ansicht (Farbe, Symbole, Beides, Foto), Garnliste ein-/ausblenden, Design und Größe liegen hinter ☰, immer ganz links oben. Beim Öffnen geht es bei „Sticken“ weiter, wenn schon Haken da sind, sonst bei „Muster“.
- **Größe der Bedienung** (60–130 %) skaliert alles außer dem Muster: `PatternView.UiScale` gleicht sie aus, damit Symbole, Raster und Zoomstufe gleich bleiben. Das offene Menü folgt erst beim nächsten Öffnen, sonst rutscht der Regler unter dem Finger weg.
- **Design:** „Automatisch“ folgt dem Gerät (Android oder Windows), „Hell“ und „Dunkel“ gelten fest. Die Wahl wird gemerkt. Farben stehen nur in `App.axaml` und `SceneLook`.
- **Updates:** Unter Windows vergleicht `Updater` beim Start mit dem neuesten Release, prüft Größe, SHA-256 und Version des Pakets und ersetzt die Dateien im Programmordner; bei einem Fehler kommt der alte Stand zurück. Ersetzte Dateien heißen bis zum nächsten Start `*.stichit-alt`. Die Release-Notizen erscheinen im Dialog bis zur Zeile „**Android:**“. Auf dem Tablet bleibt es bei Obtainium, dort gibt es weiter keine Internet-Berechtigung.
- **Hochkant** liegt die Seitenleiste unter dem Muster. Geprüft werden 1280 × 800 und 1138 × 711, jeweils quer und hochkant (`ViewTests`).
- **Avalonia-Eigenheiten:** Spalten und Zeilen eines `Grid` einzeln ändern, nie die ganze Liste ersetzen (automatische Spalten bekommen sonst Breite 0). Umordnen nach einer Größenänderung erst nach dem laufenden Layoutdurchgang.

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
| – | Design: drei Schritte, hell und dunkel, hochkant | fertig |
| 6 | Text, weitere Garnmarken, Garnvorrat | offen |
