# Zehn Verbesserungen der Bedienung

Stand 12. Dezember 2026 · [Audit](README.md) · [Ablaufmatrix](workflows.md)

Für die lokale Wartungsfassung von 1.4.3 wurden alle zehn Vorschläge freigegeben. Die ursprüngliche Priorisierung und die Schätzungen folgen weiter unten.

## Bedienung

1. **Einstellungen** fragt beim Wechsel zur Wartung nach, sobald sich ein Wert auf einem der beiden Reiter geändert hat. „Weiter bearbeiten“ behält die Eingaben, „Speichern“ prüft sie vor dem Wechsel, „Verwerfen“ öffnet die Wartung direkt.
2. **Fehlende Zuordnungen** zeigen die ID des fehlenden Ports oder Spiels und verweisen auf das Setup. Eine unveränderte Zuordnung bleibt beim Speichern erhalten. Eine ältere, weiterhin gültige Version kann bewusst zugeordnet bleiben.
3. **Strg+D** zeigt Titel, Version, Autor und Dateinamen des fokussierten Bibliothekseintrags als auswählbaren Text. Die Aktion liegt auch im Werkzeugmenü der Bibliothek.
4. **Scanbericht** zeigt unter der Kurzfassung die vollständige Liste zum Aufklappen und Kopieren. Dateipfade landen erst nach dem Kopieren in der Windows-Zwischenablage.
5. **Einstellungen → Sicherung & Wartung → Wiederherstellung** zeigt die betroffenen Pfade und Sicherungen. Bei Sperren das zugreifende Programm schließen und „Erneut prüfen“ wählen. Vorhandene Dateien bleiben erhalten.
6. **Mehrfachimport** bietet nach Fehlern einen neuen Durchlauf für die betroffenen Quellpfade an. Konflikte werden erneut geprüft. Die Zielsammlung bleibt gewählt. Nach Abbruch erfolgt kein weiterer Versuch.
7. **Entdecken** unterscheidet Netzwerk und Server von lokalen Schreibfehlern. „Anderer Spiegelserver“ priorisiert für diesen Versuch den Berliner Server. Der gespeicherte Server bleibt unverändert. „Zielordner prüfen“ öffnet den Ordner oder seinen nächsten vorhandenen übergeordneten Ordner.
8. **Startkonfiguration** in den Details zeigt die normale Startbelegung. In den Startoptionen berücksichtigt sie zusätzlich die aktuelle Auswahl. Die Vorschau verwendet die Auflösung des echten Starts und entpackt erforderliche Archivbestandteile vorübergehend. Eigene Startparameter können Werte überschreiben.
9. **Wiederanlauf** zeigt offene Protokolle beim nächsten Start. „Später“ lässt alles bestehen. „Als geprüft markieren“ benennt nur das Protokoll um. Eine Wiederherstellung erfordert eine Bestätigung.
10. **Aufgaben** in der Navigation zeigt laufende Vorgänge und bis zu zwölf abgeschlossene Vorgänge dieser Sitzung. Die Liste ist per Tastatur erreichbar. Bei exklusiven Vorgängen bleibt der Fortschrittsdialog im Vordergrund. Die abschließende Schreibphase sperrt den Abbruch.

## Grenzen der Wiederherstellung

Das Dateiprotokoll liegt je Vorgang unter `Backups/Recovery`. Vor einem Eingriff schreibt der Launcher den Zielpfad und gegebenenfalls den Sicherungspfad. Für vorhandene Dateien hält er die SHA-256-Prüfsumme der Rückfallkopie fest. Aktive Protokolle sind exklusiv geöffnet. Nach erfolgreichem Abschluss oder vollständigem Zurückrollen entfernt der Launcher das offene Protokoll. Bei gesperrten Zielen bleiben Kopien und Protokoll erhalten.

Eine bestätigte Reparatur kopiert eine verifizierte Sicherung nur an einen noch fehlenden, unterstützten Datenpfad unter `Data`. Die Sicherung bleibt erhalten. Bei einem Konflikt beide Fassungen separat prüfen. Datenbanken, ausführbare Dateien, externe Verzeichnisse und unvollständige Protokolle erfordern manuelle Prüfung. Ein offener Vorgang kann bereits abgeschlossene Datenbankschritte enthalten. Neue Dateien ohne Rückfallkopie werden deshalb weder gelöscht noch ungefragt erneut importiert.

Die Tests simulieren Unterbrechungen an den Protokollgrenzen, konkurrierende Dateisperren und veränderte Dateien in isolierten Installationen. Ein physischer Stromausfall oder ein Ausfall des produktiven NAS wurde nicht ausgelöst.

## Ursprüngliche Priorisierung

## Schnell umsetzbar

| Rang und Priorität | Beobachtung und Auswirkung | Änderung und erwarteter Nutzen | Aufwand und Risiken | Abnahme |
|---|---|---|---|---|
| 1 · P1 | In `ShowSettingsDialogAsync` führt die sekundäre Aktion aus dem Dialog in die Wartung. Noch ungespeicherte Eingaben gehen beim Wechsel verloren. | Bei Änderungen vor dem Wechsel »Weiter bearbeiten« oder »Verwerfen und Wartung öffnen« anbieten. Keine stillschweigende Speicherung. | 1–2 · T niedrig, F mittel durch zusätzliche Rückfrage | Unverändert direkt wechseln. Geänderte Sprache und Pfad bei Rückkehr zum Bearbeiten erhalten. |
| 2 · P2 | Ein fehlender Port oder eine alte Spiel-ID erscheint als »Unverändert lassen«. Bei mehreren Installationen ist die Ursache unklar. | Neben der Auswahl den fehlenden Verweis inklusive ID nennen und auf die Definitionen im Setup verweisen. Das erleichtert die Reparatur ohne Neuzuordnung auf Verdacht. | 1 · T niedrig, F niedrig | Bei entfernter Definition kann man unverändert speichern oder gezielt ersetzen. |
| 3 · P2 | Im schmalen Versionsraster kürzen Ellipsen Autor und Titel. Tooltips an Zellen helfen primär mit der Maus. | Für den fokussierten Eintrag vollständigen Namen, Version und Autor in der vorhandenen Detailüberschrift per Tastatur abrufbar machen. Verwechslungen vor dem Start vermeiden. | 1–2 · T mittel bei recycelten Zeilen, F niedrig | Zwei lange gleich beginnende Namen bei 800 DIP nur per Tastatur unterscheiden. |
| 4 · P2 | Beim lokalen Scan werden höchstens fünf Warnungen im Abschlussdialog gezeigt. Bei großen Beständen fehlen weitere betroffene Dateien. | Vollständigen, kopierbaren Warnungsbericht aufklappen, die Kurzfassung beibehalten. Erspart wiederholte Suchläufe. | 1–2 · T niedrig, F niedrig, Pfade nur lokal anzeigen | Bei acht Warnungen alle acht zugänglich, Hauptaktion bei 800 × 600 sichtbar. |

## Mittelfristig

| Rang und Priorität | Beobachtung und Auswirkung | Änderung und erwarteter Nutzen | Aufwand und Risiken | Abnahme |
|---|---|---|---|---|
| 5 · P1 | Nach einem gesperrten Rollback-Ziel bleibt eine Wiederherstellungsdatei zurück. Der Pfad im Fehler allein erklärt die sichere Rückkehr kaum. | Betroffene Pfade und Sicherungen mit »Ordner öffnen« und konkreten Schritten auflisten. Verhindert irrtümliches Löschen der letzten Kopie. | 3–5 · T mittel, F mittel, keine automatische Rücksicherung | Bei zwei Sperren beide Kopien nennen und nach Freigabe den aktuellen Zustand erneut prüfen. |
| 6 · P2 | Im Mehrfachimport werden einzelne Fehler, übersprungene und neue Einträge gemeinsam bilanziert. Bei erneutem Import bereits erfolgreicher Dateien drohen weitere Konfliktdialoge. | Im Abschlussbericht nur fehlgeschlagene Dateien zur erneuten Auswahl anbieten. Verringert Arbeit nach einem Verbindungsabbruch. | 3–4 · T mittel bei geänderten Dateien, F mittel bei Konflikten | Von zehn Dateien mit zwei Fehlern genau zwei erneut prüfen, keine automatische Ersetzung. |
| 7 · P2 | Discover bündelt Mirror-Fehler und lokale Schreibprobleme im Statusbereich. Ein weiterer Mirror hilft bei einem gesperrten Zielordner nicht. | Fehlerquelle in den vorhandenen Status aufnehmen, je nach Ursache »Erneut versuchen« oder »Zielordner prüfen« anbieten. Die Auswahl bleibt sichtbar. | 3–5 · T mittel wegen HTTP- und Dateifehlern, F niedrig | Lokaler Schreibfehler erzeugt keinen weiteren Download. Offline bleibt die letzte Trefferliste bedienbar. |
| 8 · P2 | Die Startoptionen kombinieren automatische Vorgaben, explizite Spiele und zusätzliche Mods. Die Reihenfolge ist erst im gesonderten Editor vollständig sichtbar. | Vor dem Start eine aufklappbare, schreibgeschützte Zusammenfassung des aufgelösten Ports, Spiels und der Reihenfolge anbieten. Einsteiger sehen zunächst nur die wichtigsten Angaben. | 4–6 · T mittel, F mittel, keine zweite Auflösungslogik | Zusammenfassung und an den Testprozess übergebene Reihenfolge stimmen auch bei Archiv-Unterdateien überein. |

## Strategisch

| Rang und Priorität | Beobachtung und Auswirkung | Änderung und erwarteter Nutzen | Aufwand und Risiken | Abnahme |
|---|---|---|---|---|
| 9 · P1 | Beim Abbruch langer Migrationen schützt das Journal im laufenden Prozess. Ein Prozessverlust zwischen Dateikopie und Datenbankabschluss kann manuelle Zuordnung erfordern. | Wiederanlaufprotokoll mit Vorschau beim nächsten Start prüfen. Unvollständige Schritte und mögliche Konflikte vor einer bestätigten Reparatur anzeigen. | 10–20 · T hoch, F hoch wegen späterer Benutzeränderungen | Abbruch an jeder Schreibgrenze testen. Bei extern veränderten Dateien nie ungefragt überschreiben. |
| 10 · P2 | Setup, Download, Vorschaubilder und Sicherung melden Fortschritt je nach Arbeitsablauf in unterschiedlichen Dialogen und Statusflächen. Wechsel der Ansicht erschwert den Überblick. | Einen gemeinsamen, tastaturerreichbaren Aufgabenstatus erproben. Abbruch nur für tatsächlich abbrechbare Phasen anbieten. | 8–15 · T hoch wegen Lebensdauer und Parallelität, F mittel | Nach Ansichtswechsel sind Fortschritt und Ergebnis zuordenbar. In der Commit-Phase ist Abbruch gesperrt und erklärt. |
