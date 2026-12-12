# Ablaufmatrix

[Audit](README.md) · [Entscheidungsvorlage](entscheidungen.md)

**Leseschlüssel** · N = im laufenden WinUI-Prozess geprüft, A = im portablen Abnahmelauf, S = isolierter Dienst-, SQLite-, HTTP- oder Dateitest, K = Prüfung am Code. Die Kürzel stehen jeweils bei der Aussage, auf die sie sich beziehen. K beschreibt auch den vorgesehenen Rückweg, wo keine Interaktion automatisiert wurde. Ein ausgelöster Handler prüft die Aktion, ein AutomationPeer zusätzlich den realen Button. Beides ersetzt keine vollständige Handprüfung mit Tastatur und Screenreader. Die Matrix bildet verschiedene Nutzungssituationen ab, keine Nutzerstudie.

## Einstieg, Einrichtung und Daten

| Ablauf und Einstieg | Normalfall und Rückmeldung | Ausnahme und Risiko | Abbruch | Wiederherstellung |
|---|---|---|---|---|
| Erste portable Installation | A Leeres Verzeichnis, vier Setup-Scans und Start ins Hauptfenster | N Fehlende Definition wird in den Details erklärt | K Assistent schließen, keinen Dateipicker bestätigen | K Einrichtung über Setup wieder aufrufen |
| Klassische Installation übernehmen | A 11.000 Archive und zwölf Sammlungen im eigenen Ziel | S Schemafehler hinterlässt keine halben Tabellen | S Kopieren abgebrochen, vorhandene Zieldateien und DB geprüft | S Original und Ziel vergleichen, erneuter Lauf mit intakter Quelle |
| Spiel bzw. IWAD im Setup | N Import, Edition, Alias und Standard im Editor sichtbar | S Identische Inhalte und unterschiedliche Versionen, N alte ID | K Editor schließen | N Alte Zuordnung erhalten oder Standard explizit setzen |
| Source Ports | N Externen Port und Versionswechsel speichern, Standard umschalten | S Archivierter Port fehlt zur Laufzeit, bleibt editierbar | K Auswahl ohne Speichern verlassen | N Setup korrigieren, Automatik in Details prüfen |
| Lokale Datei importieren | N Erfolgsfall in »Neueste«, S ZIP und eingebettete Dateien | S Defektes Archiv, Namenskollision und fehlende Datei | N Einzelkonflikt überspringen, S Abbruch vor Folgeeintrag | S Fehlgeschlagene Ersetzung behält bisheriges Archiv |
| Mehrfachimport | S Erfolge, Übersprungene und Fehler getrennt, N Filter zurückgesetzt | S Teilmenge möglich, kein Alles-oder-nichts-Versprechen | N »Alle überspringen« gilt nur für aktuellen Vorgang | N Neuer Import fragt erneut, erfolgreiche IDs bleiben erreichbar |
| Ordner und Bibliothek abgleichen | S Vollständiger Scan erkennt entfernte Dateien | S Umbenannter Mods-Ordner simuliert einen ausgefallenen Speicherort | K Fortschrittsabbruch nur zwischen unterstützten Schritten | S Keine Bereinigung bei nicht verfügbarem Ordner, anschließend erneut scannen |
| Portable Pakete exportieren und einlesen | N Vorschauen und Screenshots unabhängig wählbar | S Fehlende Archive, Prüfsummen, lokale Wiederverwendung | N Konflikt überspringen, K Auswahl schließen | S Import erhält Vorschaudaten getrennt von Galerie |
| Wartung und Dubletten | N Relative Pfade bei abweichendem Arbeitsordner, Sicherungszeit nach messbarem Fortschritt | K Laufendes Spiel, Import oder Generierung blockiert Wartung | S Sicherung abbrechen, Ziel unverändert | K Nochmals mit freiem Ziel starten, P1 bei ungespeicherten Einstellungen beachten |
| Vollsicherung wiederherstellen | S Archiv, Installation und angepasste Zielpfade geprüft | S Beschädigung, Pfadausbruch oder befülltes Ziel abgewiesen | K Vor Zielbestätigung zurück, S Fehler räumt eigene Extraktion auf | S Nur in leeres Ziel, vorhandene Installation bleibt separat |
| Einstellungen und Sprache | N Deutscher Dialog bei 800 × 600, vier Sprachen für Auswahl | N Leerer Pfad oder Zahl zeigt betroffene Eingabe, Dialog bleibt offen | N Schließen ohne Speichern nach Korrektur | N Andere Werte bleiben erhalten, S defektes JSON aus Sicherung laden |
| Launcher aktualisieren | N Jetzt, später, überspringen, S Versions- und Paketprüfung | S Ungültiges Update und Rollback im Test, K stille Hintergrundfehler | N Schließen bedeutet später, K Abbruch beim Vorbereiten | S Overlay erhält Nutzdaten, übersprungene Version exakt zugeordnet |

## Orientierung und persönliche Bibliothek

| Ablauf und Einstieg | Normalfall und Rückmeldung | Ausnahme und Risiko | Abbruch | Wiederherstellung |
|---|---|---|---|---|
| Startseite und Empfehlungen | N Favorit wechseln, Galeriebilder abhängig vom Platz | N Fehlendes viertes Bild und ausgeblendeter Papierkorb | K Navigation zurück | N Ziel in Details bzw. Bibliothek öffnen |
| Suche, Kategorien und Sortierung | N Sortierzustand, Auswahl und Fokus bei 65 und 11.000 Datensätzen | N Kein Treffer und gruppierte Versionen | K Neue Eingabe bzw. Navigation beendet verzögerte Suche | N Filter leeren, Papierkorbpräferenz bleibt bestehen |
| Liste, Kacheln und Details | N Größen unabhängig, Inline-Details ab 1280 DIP und kompakte Darstellung | N Lange Zeilen gekürzt, Aktionsleiste beim Scrollen erreichbar | K Escape bzw. zurück je nach Dialog | N Auswahl und Ausschnitt bei Rückkehr aus Sammlungen geprüft |
| Collections | N Raster, Liste, Abdeckung, Titelbild und direkter Einstieg aus Discover | N Teilweise installiert, fehlendes Cover oder Archiv | K Bearbeitung schließen, N Konflikt überspringen | N Fehlendes nachinstallieren und Bibliotheksaktion wieder anbieten |
| Favoriten, Verlauf und »Später spielen« | N Favoriten und leerer Bereich, S persönliche Daten, K Warteschlangenhinweis | N Leere Favoriten hatten wirkungslosen Filterknopf | K Zurück ohne Markierungsänderung | N Neue Bibliotheksaktion öffnet gefüllte Liste |
| Papierkorb und Wiederherstellung | N Markieren, Zeile verblasst, aus Startseite und Sammlungen ausblenden | N Favorit und Papierkorb schließen einander aus | K Vor Aktion Kontextmenü schließen | N Einblenden, Markierung aufheben, Auswahl anderer Zeile bleibt erhalten |
| Tatsächliches Löschen | K Eigene Aktion »Mod löschen« im Kontextmenü | K Mit bloßer Papierkorbmarkierung verwechselbar, potenziell endgültig | K Vor Bestätigung schließen | K Bei physisch gelöschten Dateien Sicherung verwenden |
| Erfolge und Statistik | N Hinweise über Neustart und Bildvarianten | N Update-Prompt verdrängt Hinweis vorübergehend | N Hinweis quittieren | N Wartende Meldung folgt nach Dialog, kein erneutes Abspielen bestätigter Meldungen |
| Themes, Dichte, Tastatur | N Themewechsel, Hover, Fokusumriss, Tastenkürzel, Schaltflächen | N Schmale Header und lange Übersetzungen, K Restgefahr bei hoher Textskalierung | K Einstellungen schließen | N Darstellungen wechseln, S gespeicherte Größen laden |

## Spielen, Medien, Online-Dienste

| Ablauf und Einstieg | Normalfall und Rückmeldung | Ausnahme und Risiko | Abbruch | Wiederherstellung |
|---|---|---|---|---|
| Details und Spielstart | N Effektive Vorgaben und explizite Wahl, S Prozessargumente und Sitzungsdaten | N Fehlende Definition mit Handlungsanweisung, S fehlender Eintrag | K Startdialog schließen, ein gestartetes Spiel selbst beenden | N In Setup nachtragen und neue Zuordnung speichern |
| Ladereihenfolge | K Editor für zusätzliche Mods, S Reihenfolge vor und nach Haupteintrag | S Doppelte IDs abgewiesen | K Ohne Übernahme schließen | S Explizite Reihenfolge ohne doppelt eingefügte Abhängigkeit |
| Versionen und Mod-Updates | N Gruppierung, Pfeile, Suche, alte Version starten bzw. behalten | N Zuklappen darf das Startziel nicht verändern | K Bestätigung schließen oder alte Version behalten | N Gruppierung öffnen und gezielt frühere Version wählen |
| Discover und /idgames | N Katalog, Cover und WebView2-Testantwort, S paginierte Suche | S HTTP-Ausfall und Offline-Cache, K verspätete Antwort | S Token, K neue Anfrage ersetzt alte | S Cache und Browser-Fallback, N bei fehlendem Archiv wieder Installationsaktion |
| URL-Downloads | S HTML abweisen, ZIP prüfen, Mirror wechseln | S Netzausfall, falsche Prüfsumme, lokaler Schreibfehler | S Abbruch unterbindet nächste Mirror-Anfrage | S Auf Netzwerkfehler folgt Ausweichquelle, bei lokalem Fehler Ziel prüfen |
| Metadaten einzeln und gesammelt | N Datum, lokaler Refresh, Vorschau und Bestätigung | N Ungültiger Monat hält Dialog offen, S defektes ZIP und Sperrfelder | N Konflikte und K Abbruch vor Anwenden | S Undo und geschützte Felder, N Auswahl nach Refresh erhalten |
| Maps und Vorschauen | N Karte, Automap, Spielerstart, Batch für ausgewählte Mods | N Fehlendes UZDoom führt ins Setup, vorhandene Bilder bleiben | K Auswahl zurücknehmen, laufende Erzeugung nur an Abbruchpunkten | N Cache behalten, einzelne Vorschau löschen, zum nächsten Bild wechseln |
| Screenshots und Titelbild | N Galerie und Kontextmenü, S Titelbild aus Screenshot | S Geteilte Datei, externer Pfad und erzwungener SQL-Fehler | N Sammellöschung abbrechen, Dateien und Zeilen bleiben | S Rückabwicklung beider Schritte, N Auswahl nach Löschung, echte Löschung benötigt Sicherung |
| Spielstände | S Geprüfte Sicherung und Fortsetzung mit passendem Save-Verzeichnis | S Beschädigte Sicherung vor Ersetzung abgelehnt | K Dialog vor Übernahme schließen | S Zustand vor Überschreiben als Snapshot verfügbar |
| Multiplayer | N Serverliste, gestreamte Ergänzung, Auswahl und Portversion, S Argumente | S Keine Treffer, abweichende Prüfsumme, IWAD-Download gesperrt | K Ansicht verlassen bzw. Aktualisierung beenden | N Auswahl behalten, K fehlendes Spiel lokal einrichten |
| Obsidian | N Übersetzte Optionen, S Seed und Batchargumente | K Fehlende Installation deaktiviert Generieren | K Eigener Abbruchknopf und verknüpftes Token | K Bedienfelder im finally freigeben, S generierte Metadaten und Zuordnung |

**Grenzen.** Kein externer Produktionsserver, kein Live-Spiel mit Benutzerdaten, keine reale Netzwerkunterbrechung auf dem NAS. Ein umbenannter Ordner bildet fehlende Erreichbarkeit ab, jedoch keine SMB-Timeouts. Für reine K-Fälle fehlen Laufzeitnachweise. Nicht jede Kombination aus Dialogschließen, Fensterwechsel, hoher Eingabefrequenz und laufendem Schreibvorgang wurde simuliert.
