# Doom Launcher 667 · Qualitätsaudit vom 12. Dezember 2026

**Version 1.4.3, Windows x64** · [Ablaufmatrix](workflows.md) · [Zehn UX-Entscheidungen](entscheidungen.md)

## A. Kurzfassung

Der größte konkrete Schaden lag bei den Medien. Zwei Titel konnten auf dieselbe Datei verweisen. Das Ersetzen eines Titelbilds konnte die Datei des zweiten Titels oder eine externe Bilddatei entfernen. Die neue Bereinigung lässt solche Dateien bestehen. Beim Umwandeln eines Screenshots werden Titelbild, Galerie und Sortierung zusammen gespeichert. Weitere Korrekturen betreffen unvollständiges Zurückrollen, beschädigte Benutzereinstellungen, ungewollte Spielzuordnungen und wirkungslose Aktionen in leeren Ansichten.

Die portable Anwendung ließ sich im isolierten Paket neu einrichten und mit 11.000 übernommenen Archiven bedienen. Beim Import eines Archivs mit 11.000 vorhandenen Einträgen stieg die gemessene Zeit im letzten Direktvergleich von 564 auf 1.274 ms. Der Grund ist offen. Die größten technischen Risiken bleiben die enge Kopplung der Ansichten an gemeinsamen Zustand und die fehlende dauerhafte Koordination von SQLite und Dateioperationen bei einem Prozessabbruch. Die Tests belegen kontrollierte Fehler und Abbrüche. Für einen Stromausfall oder einen verlorenen SMB-Schreibzugriff gibt es keine entsprechende Garantie.

**Abgrenzung.** Ausgangspunkt `2994002`, Codeänderungen bis `2193777`, endgültiger Paketstand `2df8661`. Die separat hinzugekommene Cacowards-Sammlung `fa6eef0` und die Aktualisierung des Originalcovers `e0a05dd` sind unverändert integriert. Die Änderungen betreffen eingebettetes JSON und Bilddaten. Nach der Cover-Aktualisierung wurden Build, Dienst-, Paket-, UI-, Abnahme- und Leistungstests wiederholt. Vergleich des Programmcodes gegen `2994002` und Kontrolle des ausgehenden Diffs gegen `e0a05dd`. Keine Änderung der Version, des Datenformats, der Abhängigkeiten oder der Theme-Identität. Kein GitHub-Release.

## B. Architektur und Refactoring

### Vom Start bis zur Speicherung

1. **Bootstrap.** `DoomLauncher667.exe` (.NET Framework 4) und die Verknüpfung unter `WinUI` bestimmen die portable Wurzel, übergeben Datenbank, Zustand und Diagnosepfad als Prozessumgebung und starten das gebündelte WinUI-Programm unter `WinUI/Runtime`. Der Einstieg über den Hauptstarter unterstützt auch die flache Struktur. Die [Entscheidung zur nativen Laufzeit](../adr-003-native-launch-runtime.md) ist maßgeblich. Eine alte Startbrücke wird nicht zur Laufzeit benötigt.
2. **WinUI.** `App.xaml.cs` verdrahtet den Locator, die Kataloge, Setup, Migration, Startdienst, HTTP-/Browserzugriff und JSON-Speicher. Splash, Installationssperre, Zustand, Fenster und Shell teilen den Lebenszyklus. `MainPage` verarbeitet XAML-Ereignisse und baut Dialoge. `MainViewModel` verbindet Katalogeinträge, persönliche Markierungen, Gruppierung, Filter, sichtbare Zeilen, Auswahl und Startoptionen. Ein Wechsel der Auswahl kann dadurch mehrere Aktualisierungen auslösen.
3. **Lesen und Schreiben.** `SqliteLibraryCatalog` erstellt die Leseansicht. `SqliteLaunchOptionsCatalog` liefert Optionen. `SqliteNativeLibraryService` ändert Bibliothek, Definitionen und Medien. `LibraryFeatureStore` ergänzt persönliche Funktionen. `JsonUserLibraryStateStore` behandelt unter anderem Layout, Sprache und Markierungen mit Sicherung. `FileChangeJournal` koordiniert Dateikopien beim kontrollierten Abbruch. Die Installationssperre schützt gegen einen zweiten Launcher, nicht gegen fremde Dateizugriffe.
4. **Spielen.** Die Details liefern eine konkrete ID auch bei zusammengeklappten Versionen. `NativeGameLaunchService` kombiniert Port, Spiel, Dateien, zusätzliche Mods und Optionen, startet über den Prozessadapter und wertet die Sitzung aus. `DoomLauncher.Modern.Core/Launch` liefert den kleinen gemeinsamen Vertrag als eingebundene Quelle. Es gibt keine eigene Laufzeit für Core.
5. **Abhängigkeiten.** .NET 10, Windows App SDK, Microsoft.Data.Sqlite mit gebündeltem SQLite, SharpCompress und System.Drawing.Common bleiben bestehen. Die Modern-Tests kompilieren ausgewählte Produktquellen per Link. Native Tests laden die tatsächliche App über markierte Testinstallationen. So kann der Diensttest alleine weder XAML-Bindings noch die Paketstruktur absichern. Eine zyklische Projektreferenz wurde nicht gefunden. Das Hauptrisiko liegt in der gegenseitigen Wirkung von Ereignissen und Zustand innerhalb der Shell.

### Prüfung der Teilklassen

| Bereich | Geprüfte Verantwortung und Konsequenz |
|---|---|
| `MainPage.xaml.cs`, Navigation, LibraryView, Home, Personal, Collections, Achievements, Versions, Polish | Navigation, Scrollzustand, Auswahl, Aufbereitung, Overlays, Filter und Leerzustände. `RestoreFilterButtons` setzt alle Schaltflächen aus dem ViewModel. Explizites Zurücksetzen löscht Suche, Sammlung und Kategorie in einem Filterdurchlauf. Eine verzögerte Eingabe wird bei Bereichswechsel abgebrochen. |
| Dialogs, Definitions, Settings, Import, Packages, BulkMetadata, ModUpdates, Maintenance, Updates | Bestätigung, Datenprüfung, Fortschritt, Fehler und Abbruch. Gemeinsames `FormatSetupScanResult` behält die zwei Texte für entfernte Definitionen bzw. Einträge. Eingabeprüfung vor dem Schließen des Einstellungsdialogs. |
| Maps, MapPreviews, Saves, ScreenshotDeletion, Generate, Multiplayer, ModLoadOrder | Getrennte Datenquellen, Prozesse, temporäre Dateien und Abbruchregeln. Dialoge mit Bestätigung und automatisch laufende Aufgaben behalten verschiedene Lebenszyklen. |
| `MainViewModel` mit Discover, Personal, ModLoadOrder, Versions | `InCurrentSection` bestimmt sowohl Ergebnisse als auch das Angebot zum Einblenden des Papierkorbs. Suche nutzt den bereits materialisierten Versionsbereich. Eine zweite Enumeration und ein Zwischenarray entfallen. Discover verwirft überholte Anfragen und setzt den Ladezustand nur für die aktuelle Anfrage zurück. |
| `SqliteNativeLibraryService` mit Definitions, Iwads, Packages, ModUpdates, Media, AlphaArtwork, ArchiveRefresh und BulkMetadata | Gemeinsam genutzte Konfiguration, Pfadgrenzen, Importabgleich und Medienreferenzen. Die fachlich unterschiedlichen Konflikt-, Sperr- und Undo-Regeln bleiben an ihrem jeweiligen Aufrufer. |

### Technische Änderungen

- `53dbc29` trennt den Fehler eines Rücksicherungsschritts von allen übrigen und toleriert einzelne ungültige Gruppenwerte im JSON.
- `596fafd` ersetzt drei Folgen aus Auslesen und Löschen durch `DetachArtworkAsync` mit `DELETE … RETURNING`. Erst nach Commit erfolgt die Bereinigung verwalteter Titelbilder. Beim Übernehmen eines Screenshots nutzt die Löschung dieselbe Transaktion und ein Dateijournal für die Galerie. Bei gleicher Basisbezeichnung wird im Zweifel eine Datei behalten.
- `2b71a46` konsolidiert Ansichtslogik und visuelle Ressourcen. Der Dienst liefert IDs, die UI ergänzt lokalisierte, nicht zugeordnete bzw. nicht verfügbare Einträge.
- `2193777` bündelt Konfigurationslesen und transaktionsgebundenes Schreiben in `LibraryConfiguration`. `PortableInstallation` übernimmt die drei gleichartigen Pfadprüfungen einschließlich des Verzeichnisses selbst. Dies ist ein lexikalischer Vergleich, keine Auflösung von NTFS-Verknüpfungen. Die Migrationsplanung nutzt eine gemeinsame schreibgeschützte Verbindung statt sieben einzelner Öffnungen bei der Ermittlung der Quellpfade. Zwei Importpfade prüfen Namen mit und ohne Mods-Präfix in derselben Abfrage. Eine gemeinsame Port-Abfrage unterscheidet Editor und Start. Der Map-Abruf unterscheidet fehlende Zeile von SQL-NULL und spart ein COUNT pro Optionsabruf.
- Aufrufer, XAML, Serialisierung, Testschalter und dynamisch erzeugte Controls wurden als mögliche Verwendungen berücksichtigt. Entfernt wurden abgelöste Helfer und nachweislich redundante Setter. Ähnliche Routinen für unterschiedliche Archivformate und Dichteprofile bleiben getrennt. Es gibt keinen neuen Container oder neuen Persistenzdienst mit eigener Verbindung.

## C. UI-Konsolidierung

`App.xaml` definiert die gemeinsamen Maße und Tabellenstile. `ThemeManager` und `LauncherThemeAppearance` liefern Theme, Farben und Schriften. `CheckBoxAppearance` bleibt für zustandsabhängige Darstellung zuständig. `UiLayoutPolicy` bestimmt Grenzen in DIP, `UiLocalization` die Sprachtexte. `GameDetailsPane`, `AchievementArtworkIcon` und `MultiplayerServerTable` bleiben eigene fachliche Controls. Die neue Regel für gleichartige Elemente lautet, gemeinsame Maße und Ausrichtung in einen benannten Style zu legen und nur Datenbindung, Semantik und abweichendes Verhalten lokal zu setzen.

**Inventar nach dem Umbau.** Gezählt sind XAML-Öffnungstags und explizite C#-Konstruktionen im Produktcode. Ein Template kann tausende Instanzen erzeugen. Target-typed `new()`, Factories, angehängte Properties und indirekte WinUI-Templates erscheinen nicht als Konstruktor. Die Zahlen sind deshalb Quellstellen, keine vollständigen Laufzeitobjektzahlen.

| Familie | XAML / C# | Gestaltung und Entscheidung |
|---|---|---|
| Button, ToggleButton, DropDownButton, FontIcon | 58/40, 10/3, 6/0, 61/12 | Hauptaktion im festen Startfuß, sekundäre Werkzeuge, Tooltips und Namen an Icon-Aktionen. Vier 22-DIP-Viewboxen teilen `DetailsActionIconStyle`. |
| TextBox, AutoSuggestBox, ComboBox, NumberBox | 2/20, 1/1, 25/20, 1/7 | Suchkopf mit verzögerter Eingabe, Header und Feldbezug im Formular. Platz für Fehler und vertikales Scrollen im Dialog. |
| CheckBox, RadioButton, ToggleSwitch | 6/32, 0/0, 2/2 | Vier Tabellenfelder teilen `DataTableCheckBoxStyle` mit zentrierter Ausrichtung, minimaler Breite und lokalisiertem Zeilennamen. Schalter und exklusive Filter bleiben funktional verschieden. |
| MenuFlyout, MenuFlyoutItem, Flyout, ContentDialog | 6/1, 24/1, 1/3, 0/35 | Kontextziel ist die jeweilige Zeile. Dialoge übernehmen das aktive Theme. Primär, sekundär und Schließen bleiben vom Risiko der Aktion abhängig. |
| ListView, GridView, ItemsRepeater, Expander | 6/17, 3/1, 3/0, 0/7 | Tabellenzellen erben vertikale Zentrierung und Ellipse. Raster, Karten, Akkordeons und unterschiedliche Spalten für Sammlung und Bibliothek bleiben erhalten. |
| NavigationView, NavigationViewItem, ScrollViewer | 1/0, 14/0, 12/26 | Kompakte Navigation unter 1280 DIP, gestapelter Kopf unter 1360, Detailbreite 360. Unterschiedliche Ausschnitte je Bereich. |
| ProgressBar, ProgressRing, InfoBar | 5/2, 3/0, 5/7 | Bestimmter Fortschritt und unbekannte Laufzeit getrennt. Badges, Warnungen und Leerzustand erhalten Text und Aktion im Kontext. |
| TextBlock, Border, Grid, StackPanel | 185/100, 74/11, 102/22, 97/74 | Abstände, Rahmen, Ecken und Schrifthierarchie folgen vorhandenen Ressourcen. Retro-Themes behalten eckige Flächen und eigene Icons. |

**Visuelle Prüfung.** Vier Sprachen (en-US, de-DE, fr-FR, es-ES), fünf logische Größen (800 × 600, 1024 × 768, 1280 × 720, 1440 × 900, 1920 × 1080), ergänzende schmale Teilflächen und Rasterexporte mit 100, 125, 150 und 200 Prozent. Der Messlauf arbeitete bei 125 Prozent. Keine systemweite DPI-Umstellung und kein vollständiges Kreuzprodukt aus Themes, Sprache und Auflösung. Die nativen Prüfungen umfassen Fokusrahmen, Hover, gedrückte und gewählte Elemente, deaktivierte Aktionen, Umbruch und feste Fußleisten. Für Dark, Doomworld, Light, Masters of Doom, MS-DOS 6.22, Realm667, UZDoom, Windows 3.11 und ZDoom lag das niedrigste geprüfte Verhältnis für primären bzw. sekundären Text bei 5,72, für die Importmarkierung bei 4,89. Dies ist keine Zertifizierung der Barrierefreiheit.

Beim ersten vollständigen Paketlauf mit `2193777` wurden die Bilder mit der Ausgangsbasis verglichen. 103 gemeinsame PNG-Motive hatten dieselben Abmessungen, fünf waren bytegleich. Bei 99 Motiven änderten sich weniger als 1 % der Pixel um mehr als 20 Stufen in mindestens einem RGB-Kanal. Die drei Detailaktionsbilder unterschieden sich um höchstens eine Stufe. Die größte Abweichung (6,33 %) betraf Versionsansichten. Im Vergleich der geschlossenen Gruppe war die zeitlich begrenzte Speichermeldung im zweiten Bild noch sichtbar und verkürzte die scrollbare Seitenleiste. Die neue Aufnahme der deutschen Einstellungen zeigt alle drei Aktionen vollständig. Stichproben und automatisierte Layoutprüfungen belegen keine allgemeine Pixelgleichheit.

## D. Befundregister

P0 bedeutet Datenverlust, schwerer Absturz oder blockierter Kernablauf, P1 einen hohen Funktions- oder Betriebsfehler, P2 wartungsrelevante Komplexität oder Bedieninkonsistenz, P3 ein begrenztes Darstellungs- oder Komfortproblem. Die Schwere beschreibt den Ausgangszustand. »Bestätigt« umfasst auch einen direkt nachvollziehbaren Codepfad. Wo ein Test zuerst fehlschlug, steht ausdrücklich »rot → grün«.

| ID · Priorität · Stand | Ort und Reproduktion | Ursache und Auswirkung | Lösung und Nachweis |
|---|---|---|---|
| D01 · P0 · bestätigt, behoben | `SqliteNativeLibraryService.Media` und Titelbildimport. Zwei Einträge teilen Bilder, dazu ein absoluter externer Verweis. Screenshot des ersten zum Titel machen. | Alte Dateien wurden aus der Zuordnung des ersten Titels abgeleitet und ungeprüft gelöscht. Auch eine Datei außerhalb des Medienordners konnte betroffen sein. | Nur einfache verwaltete Dateinamen zulassen, verbleibende Referenzen für Screenshots, Thumbnails und Titelbilder ohne Beachtung der Großschreibung prüfen. `VerifyClassicMediaWritesAsync` rot → grün, letzte Referenz wird weiter bereinigt. |
| D02 · P1 · bestätigt, behoben | `SetScreenshotAsTitleArtworkAsync`. Vor dem Löschen des Screenshots per SQLite-Trigger abbrechen. | Früher war das Titelbild bereits gespeichert. Die Galerie konnte denselben Screenshot weiterhin führen. | Gemeinsame Transaktion mit Neuordnung und Dateijournal. Injizierter Fehler erhält ursprüngliches Bild, Screenshot-ID und externe Datei. |
| D03 · P1 · bestätigt, behoben | `FileChangeJournal.Dispose`. Zwei Dateien ersetzen, letztes Ziel exklusiv öffnen und ohne Commit schließen. | Erste IOException stoppte die gesamte Rückabwicklung. Andere Dateien blieben ersetzt. | Alle unabhängigen Schritte rückwärts versuchen, blockierte Kopie behalten und Fehler zusammen melden. `StabilizationTests` rot → grün. |
| D04 · P1 · bestätigt, behoben | `JsonUserLibraryStateStore`. Sprache und `ExpandedIwadVersionGroups` mit null, leerer Zeichenfolge und doppeltem Schlüssel laden. | Längenzugriff auf null löste eine NullReferenceException beim Laden aus. | Ungültige Einzelwerte überspringen, gültige Einstellungen beibehalten. `VerifySettingsAsync` rot → grün. |
| D05 · P1 · bestätigt, behoben | `CreateChoiceBox`. Eintrag ohne IWAD bei installiertem Spiel oder mit nicht verfügbarer Port-ID öffnen und nur ein anderes Feld ändern. | Fallback auf den ersten Eintrag konnte die Startzuordnung ändern. | Explizite lokalisierte Leerauswahl bzw. bisherige ID beibehalten. Native Tests der realen ComboBox, ergänzende Persistenztests für Startoptionen. |
| D06 · P1 · bestätigt, behoben | `MainViewModel.EmptyStateActionKey` und `EmptyStateAction_Click`. Bei gefüllter Bibliothek leere Favoriten öffnen und Aktion auslösen. | Ohne Filter bewirkte Zurücksetzen nichts. Bei aktiver Ausblendung konnte es zudem die Papierkorbpräferenz ändern. | Import, Filter zurücksetzen, Papierkorb einblenden und Bibliothekswechsel getrennt. Favoritentest rot → grün. Suche ohne Treffer mit aktiver Ausblendung und erneuter Auswahl geprüft. |
| D07 · P1 · bestätigt, behoben | `ShowSettingsDialogAsync`. Verzeichnis oder Zahl leeren und Speichern auslösen. | Prüfung nach Dialogende bzw. Konvertierung einer leeren Zahl gefährdete weitere Eingaben. Im ersten Fix löschte ein verzögertes TextChanged die Meldung. | Vor Schließen validieren, Feld sichtbar machen und fokussieren. Nur die Korrektur des betroffenen Werts blendet den Hinweis aus. Native Button-Automation mit Fehler, Korrektur und zweitem Fehler rot → grün. |
| D08 · P3 · bestätigt, behoben | `MainPage.Settings.cs`. Deutsch bei 800 × 600. | Feste Dialogbreite und lange sekundäre Aktion führten zu abgeschnittener Beschriftung. | Dynamische Grenzen, Scrollbereich und »Sicherung & Wartung«. Vergleich der Zwischenaufnahme und des finalen Dialogs. |
| D09 · P2 · bestätigt, umgesetzt | `MainPage`, `App.xaml`, `GameDetailsPane`. Kategorie, Sammlung, Import und Rückkehr wiederholt wechseln. | Mehrere Wege synchronisierten dieselben Filter und Maße. Suchergebnisse wurden erneut materialisiert. | Gemeinsame Wiederherstellung, Styles und Filterbasis. Native Prüfungen für Auswahl, Filter, Tastatur und Scrollen, Bildvergleich. |
| D10 · P2 · bestätigt, umgesetzt | Setup, Migration, Katalog, Portauswahl und Import. SQL und Öffnungen pro Pfad vergleichen. | Doppelte Definitionen und eine reine Existenzabfrage erhöhten Änderungs- und I/O-Aufwand. | Gemeinsame Helfer gemäß B. `VerifyLaunchChoicesAsync` prüft SQL-NULL, unbekannte ID und archivierte Ports. Übernahmetest mit zwölf Sammlungen. |
| D11 · P2 · Verdachtsfall, abgesichert | `SearchBox_TextChanged`. Schnell tippen und vor Ablauf von 60 bzw. 350 ms Bereich wechseln. | Eine ausstehende Eingabe konnte den Text des neuen Bereichs lesen. Exaktes Timing nicht als Fehler reproduziert. | Abbruch beim Wechsel, bestehende Anfragelogik beibehalten. Filter beim Scrollen und Discover-Dienst geprüft. Eigener deterministischer Zeitgebertest bleibt offen. |
| D12 · P1 · bestätigt, Entscheidung offen | Einstellungen ändern, dann sekundäre Wartungsaktion auslösen. | Der Code verlässt den Dialog vor dem Speichern. Ein Entwurf geht bei absichtlichem Wechsel verloren. | Zurzeit zuerst speichern und erneut öffnen. Rückfrage bzw. Entwurf erfordern eine Entscheidung zum Bedienkonzept, siehe Vorschlag 1. Prüfung am Code. |
| D13 · P2 · bestätigt, Entscheidung offen | `FormatSetupScanResult` mit mindestens sechs Warnungen. | `Take(5)` begrenzt die Meldung, weitere Dateinamen fehlen. | Vollständigen Bericht optional aufklappen, Vorschlag 4. Codeprüfung, Testfall mit acht Warnungen vorgesehen. |
| D14 · P2 · Messabweichung bestätigt, Ursache offen | `ImportFilesAsync` mit einem lokalen Archiv nach Such- und Sortierläufen bei 11.000 Einträgen. | In den Zusatzmessungen längere Gesamtdauer bis zur erneuten Anzeige, hohe Streuung. Import erfolgreich, Bedienreaktion während des Schreibens nicht separat gemessen. | Vergleich siehe G. Vor Optimierung Zeiten für Dateikopie, Inspektion, Commit, Katalog und Rendern getrennt instrumentieren. |

## E. UX-Audit

Die [Matrix](workflows.md) trennt Einstieg, Rückmeldung, Ausnahme, Abbruch und Wiederherstellung je Ablauf. Für Einsteiger waren leere Ansichten und fehlende Startdefinitionen wichtig. Bei mehreren Ports und Spielen ist der Erhalt einer alten ID entscheidend. Für große Bibliotheken zählten Auswahl, Virtualisierung und die Rückkehr zum vorherigen Ausschnitt. Bei portablen und gemeinsam genutzten Installationen standen Dateibesitz, Sicherung und der Ausfall des Speicherorts im Vordergrund.

Eine leere Favoritenliste führt jetzt zur Bibliothek. Ein erfolgloser Suchfilter lässt sich entfernen, ohne ausgeblendete Papierkorbeinträge wieder einzuschalten. Der Einstellungsdialog benennt das leere Feld und lässt andere Eingaben stehen. Bei der Tastaturbedienung wurden unter anderem Fokusumriss, Versionspfeile, Import-, Such- und Zurück-Kürzel, der Sortierfokus und gesperrte Aktionen während Metadatenarbeit geprüft. Eine vollständige Tab-Reihenfolge jeder dynamischen Ansicht und das Vorlesen aller Namen bleiben offen.

## F. UX/UI-Roadmap

Die [separate Entscheidungsvorlage](entscheidungen.md) enthält zehn priorisierte Änderungen mit Aufwand, technischer und fachlicher Risikoeinschätzung sowie Abnahmekriterien. Kurzfristig sind der Umgang mit Entwürfen beim Wartungswechsel und die Erklärung fehlender Zuordnungen am wertvollsten. Danach folgen ein nutzbarer Wiederherstellungsbericht und gezieltes Wiederholen fehlgeschlagener Importe. Ein dauerhafter Wiederanlauf und eine zentrale Aufgabenansicht brauchen einen eigenen Entwurf.

## G. Messwerte und Verifikation

| Kennzahl | Ausgang | Abschluss |
|---|---:|---:|
| Produkt-C# einschließlich Bootstrap und Core | 37.789 | 37.633 |
| XAML-Zeilen | 3.323 | 3.330 |
| Test-C# einschließlich nativer Testteile | 11.360 | 11.520 |
| Wiederholte Acht-Zeilen-Fenster | 116 | 57 |
| XAML-Styles / DataTemplates / ControlTemplates | 32 / 21 / 8 | 34 / 21 / 8 |
| `MainPage.xaml.cs` Zeilen / Kontrollwörter | 3.746 / 252 | 3.675 / 244 |
| `MainViewModel.cs` Zeilen / Kontrollwörter | 2.438 / 120 | 2.466 / 123 |
| `SqliteNativeLibraryService.cs` Zeilen / Kontrollwörter | 2.001 / 102 | 1.890 / 97 |
| `FirstSetupService.cs` Zeilen / Kontrollwörter | 1.689 / 99 | 1.652 / 98 |
| Warnungen / Fehler in den drei Projektbuilds | 0 / 0 | 0 / 0 |
| PASS-Zeilen im Offline-Testlauf | 304 | 312 |
| Prüfpunkte im nativen UI-Bericht | 685 | 699 |
| Katalogdienst 5.000, erster / zweiter Durchgang in ms | 86 / 103 | 65 / 70 |

**Methode.** Physische Zeilen der aktiven Projektordner ohne bin und obj. Testprojekt und Dateien mit »Tests« im Namen zählen zu Testcode. Kontrollwörter sind lexikalische Treffer für if, catch, while, foreach und for, keine zyklomatische Komplexität. Die Acht-Zeilen-Fenster zählen verschiedene, mindestens zweimal vorkommende Folgen getrimmter Produkt-C#-Zeilen ohne Leerzeilen, //-Kommentarzeilen und mit »using « beginnende Zeilen. Fenster können überlappen. Das Ergebnis misst keine Zahl unabhängiger Fehler. PASS-Zeilen können mehrere Assertions zusammenfassen. Die optionale Integration einer echten Nutzerdatenbank wurde jeweils ausgelassen.

### Native Laufzeiten

Millisekunden vom Testprogramm, Median der drei Laufmediane pro Größe, frische synthetische Installationen und jeweils ein erneuter Start. »Erststart« bedeutet erster Prozess dieser Testkopie, kein geleerter Windows-Dateicache. Die Ausgangsmessung verwendet das flache Publish-Verzeichnis, die Abschlussmessung die Runtime im ersten vollständigen Paket `2193777`. Der wiederholte Lauf des Paketstands `2df8661` ist unten separat ausgewiesen. Suche und Layout beinhalten das Warten auf die Darstellungszyklen im Test, keine Messung des Tippverzugs oder der Internetlatenz.

| Vorgang | 65 vorher | 65 nachher | 11.000 vorher | 11.000 nachher |
|---|---:|---:|---:|---:|
| Erststart bis Bibliothek | 1.165,1 | 1.025,1 | 1.196,9 | 934,2 |
| Erneuter Start | 760,0 | 894,3 | 882,7 | 921,8 |
| Suche | 33,4 | 33,4 | 49,9 | 50,1 |
| Suche leeren | 49,9 | 50,0 | 66,6 | 66,5 |
| Sortierung umkehren | 50,0 | 50,0 | 66,6 | 66,9 |
| Rückkehr aus Collections | 183,3 | 116,7 | 133,4 | 133,2 |
| Detailoptionen | 33,3 | 33,3 | 33,3 | 33,3 |
| Katalog neu laden | 67,2 | 67,6 | 216,6 | 183,6 |
| Archiv importieren | 434,1 | 951,9 | 500,7 | 1.067,8 |
| Metadaten und Bild erneuern | 267,3 | 217,6 | 500,0 | 366,4 |

Alle sechs Läufe je Vergleichsstand bestanden ihre Funktionsprüfungen. Nachher waren bei 11.000 Einträgen nur sieben bis acht Zeilen realisiert, vorher sieben bis zehn. Das Such- und Sortierverhalten blieb im Bereich eines Bildwechsels vergleichbar. Die absoluten Start- und Importwerte schwanken stark. Der langsamste erste Start der kleinen Bibliothek dauerte nachher 2.515 ms. Es lässt sich kein genereller Geschwindigkeitsgewinn ableiten.

**Speicher.** Drei zusätzliche, abwechselnd angeordnete Prozessstarts pro Vergleichsstand (`2994002` und `2193777`) und Größe auf Kopien desselben Testzustands. Höchster bis zum Ende beobachteter `PeakWorkingSet64` bei 20-ms-Abfrage, Median in MiB. Bei 65 Einträgen 231,5 → 225,6, bei 11.000 Einträgen 255,2 → 247,5. Dieser Wert umfasst gemeinsam genutzte Seiten und belegt weder einen kleineren verwalteten Heap noch Leckfreiheit.

**Kontrollmessung zum Import.** Im ersten Nachher-Vergleich fiel der Archivimport in beiden Größen langsamer aus. Deshalb wurden derselbe Eingabe-ZIP und dieselben Testschritte mit den flach veröffentlichten Programmen `2994002` und `2193777` in wechselnder Reihenfolge wiederholt. Alle 28 weiteren Läufe bestanden. Je vier Läufe bei 65 Einträgen ergaben 967,4 → 500,9 ms. Je zehn Läufe bei 11.000 Einträgen ergaben 542,7 → 901,4 ms. Die Spannweiten bei der großen Bibliothek betrugen 401–1.702 und 601–4.202 ms. Ein Teil der Zusatzserie fiel mit dem erneuten Build zusammen. Das Ergebnis ist ein Hinweis auf eine mögliche Verlangsamung, keine belastbare Ursachenanalyse. Die Messung umfasst `ModImportBatch`, Archivprüfung, Dateisystem und SQLite, anschließend `LoadCatalogCoreAsync` mit neuem Snapshot, Bildcache und Umschaltung auf »Neueste«. Die einzelne SQL-Abfrage ist darin nicht isoliert. Der separate Katalog-Refresh der großen Zusatzserie lag bei 216,6 → 208,3 ms.

**Wiederholung mit dem endgültigen Paket `2df8661`.** Alle sechs Laufprüfungen, die acht Erststartprüfungen, die 26 nativen Abnahmeprüfungen der Migration und alle 699 UI-Prüfpunkte bestanden erneut. Die große Liste realisierte in jedem Durchgang zehn von 11.000 Zeilen. Die Zeiten dieses späteren Messfensters weichen auch bei unverändertem C#-Code deutlich ab.

| Median in ms | 65 Einträge | 11.000 Einträge |
|---|---:|---:|
| Erststart bis Bibliothek | 2.421,0 | 1.856,9 |
| Erneuter Start | 1.128,6 | 997,3 |
| Suche | 61,1 | 84,4 |
| Suche leeren | 92,2 | 93,4 |
| Sortierung umkehren | 59,4 | 100,1 |
| Rückkehr aus Collections | 338,6 | 333,7 |
| Detailoptionen | 37,3 | 33,7 |
| Katalog neu laden | 158,0 | 238,3 |
| Archiv importieren | 656,1 | 783,4 |
| Metadaten und Bild erneuern | 266,7 | 450,7 |

**Letzter Direktvergleich.** Drei weitere Paare mit 11.000 Einträgen verglichen `2994002` und `2df8661` abwechselnd im gleichen flachen Publish-Layout, ohne gleichzeitigen Projektbuild. In diesem Zeitfenster dauerte schon beim Ausgangsstand die Rückkehr aus Collections 349,8 ms. Gemessen wurden für den Start 1.817,8 → 2.133,8 ms, für Suche 88,4 → 85,4 ms, Sortierung 118,1 → 66,8 ms, Rückkehr aus Collections 349,8 → 385,4 ms, Refresh 233,1 → 331,1 ms und Metadaten samt Bild 418,9 → 1.493,3 ms. Der letzte Wert schwankte im neuen Stand von 441 bis 1.502 ms. Beim Archivimport war der Endstand in allen drei Paaren langsamer (500/1.274, 564/1.416 und 821/1.050 ms, jeweils alt/neu). Der Median stieg von 564,1 auf 1.274,0 ms. Die wiederholt beobachtete Verzögerung bleibt offen. Alle sechs Durchläufe bestanden die Funktionsprüfungen einschließlich Dateiverarbeitung, Fokus und Auswahl. Es gab keine projektspezifische Zeitgrenze für den Import. Eine schnellere Verarbeitung großer Importe ist aus den Ergebnissen nicht abzuleiten.

### Verifikation und zweiter Review

1. Beide Messstände wurden mit `. ./Enter-Project.ps1` und `./Build-Project.ps1 -Offline -Test` gebaut und getestet. Zusätzlich liefen gezielte Fehlertests, mindestens ein Zwischendurchgang mit nativer UI und ein vollständiger Durchgang im endgültigen Paket. Fehlgeschlagene Regressionstests wurden mit korrigiertem Produktcode bzw. stabiler Ereignisprüfung erneut ausgeführt. Vorhandene Prüfkriterien blieben bestehen.
2. `deployment/package-release.ps1` erzeugte nur ein lokales Testpaket der bestehenden Version. `deployment/test-portable-update.ps1` bewahrte Datenbank, Spielinhalte, Medien, Einstellungen und eigene Themes in der Testinstallation. `test-native-ui.ps1` lieferte die 699 Prüfpunkte und 104 Aufnahmen.
3. `test-release-acceptance.ps1` mit leerer historischer Versionsliste prüfte die frische Installation mit vier Setup-Scans (8 Prüfpunkte) und die Übernahme einer synthetischen klassischen Installation (26 native Prüfpunkte zusätzlich zur Migrationsprüfung). Alle 11.000 Einträge, Zuordnungen zu zwölf Sammlungen und die Quelldatenbank blieben erhalten. Wiederholtes Navigieren erreichte jeweils die letzte Tabellenzeile bzw. Kachel. Keine Aussage über die separat vorgesehenen historischen Binärpakete oder ein frisches Windows.
4. `test-library-performance.ps1` prüfte beide Bestandsgrößen. Eine zusätzliche isolierte Kopie mit Leerzeichen, &, Umlaut, kyrillischen und japanischen Zeichen im Installationspfad kombinierte die beiden bisherigen Bootstrap-Dateien mit dem neuen Runtime-Build. Beide Einstiegspunkte luden die 11.000 Testeinträge. Filterwechsel beim Scrollen veröffentlichte einen vollständigen Stand, Sortieren erhielt Auswahl und Tastaturkontext.
5. Im zweiten Durchgang wurde der gesamte Quellcode-Diff ausgehend von den Aufrufern geprüft. Schwerpunkte waren Transaktionsbesitz, Freigabe des RETURNING-Readers vor Folgeabfragen, Journalreihenfolge, externe und gemeinsam genutzte Dateinamen, null gegenüber fehlender Zeile, Portarchivierung, lokale Übersetzung der leeren Auswahl, geerbte XAML-Setter, verzögerte Texteingabe und die Filterpriorität. Die Überprüfung erfolgte als getrennter Durchgang durch denselben Bearbeiter. Keine weitere Paketabhängigkeit, doppelte SQL-Implementierung oder nachgewiesene neue funktionale Regression im geprüften Bereich. `git diff --check` ergänzt diese Sichtung.

**Lokale Bereitstellung.** Die beiden Bootstrap-Dateien und die Nutzdaten bleiben bestehen. Die 13 ausgelieferten externen Assets wurden zwischen Ausgangs- und finalem Paketbuild per SHA-256 abgeglichen. Der Coverwechsel betrifft eine eingebettete Ressource. Zum Austausch sind nur `WinUI/Runtime/DoomLauncher.WinUI.exe`, die zugehörige PDB und der lokale Revisionshinweis `VERSION.txt` vorgesehen. Normaler Fensterschluss, exklusive vorhandene Installationssperre, Sicherung der drei alten Dateien, Prüfsummen vor und nach dem Austausch. Ein isolierter Probelauf mit einem erzwungenen Fehler nach dem Austausch der EXE stellte alle drei Ausgangsdateien bytegenau wieder her. Der Vergleich der Datenbank- und Einstellungsprüfsummen erfolgt nach einem eventuellen regulären Fensterschluss. Kein Teststart gegen produktive Daten.

Messprotokolle, Fehlernachweise und Aufnahmen verbleiben lokal unter `artifacts/audit1212`. `before` enthält die Ausgangszeiten, `perf` den ersten Paketvergleich, `cover` den zusammengeführten Stand und `evidence` die UI-Berichte mit Aufnahmen. `paired.json`, `more.json` und `lastpair.json` enthalten die zusätzlichen Importzeiten. Testdaten, Pakete, Benutzerdateien und SDKs gehören nicht in die Versionsverwaltung.

## H. Technische Schulden und Prüfgrenzen

| ID · Priorität · Einordnung | Risiko und nächste Prüfung |
|---|---|
| R01 · P1 · konstruktives Risiko | Das Datei-Journal arbeitet im Prozess. Nach hartem Abbruch zwischen Umbenennen und Commit können Sicherungsreste oder unvollständige Schritte bleiben. Eine Rückabwicklungs-Exception aus Dispose kann zudem die erste Ursache verdecken. Wiederanlaufentwurf mit Abbruchpunkten und Konfliktprüfung vor jeder Wiederherstellung, siehe Option 9. |
| R02 · P1 · Verdacht | Pfadnormalisierung und Installationssperre decken keine beliebig veränderten Verknüpfungen, fremde Schreiber oder SMB-Verbindungsverluste während Commit ab. Auf einer entbehrlichen Netzwerkfreigabe Offline-Wechsel, Schreibrechte und gleichzeitigen UNC-/Laufwerkszugriff prüfen. Kein forcierter Ausfall des produktiven NAS. |
| R03 · P2 · bestätigte Abwägung | Die Referenzkontrolle vergleicht Basisteile von Dateinamen über die drei Medientypen. Identische Namen in verschiedenen Ordnern können verwaiste Dateien zurücklassen. Beim Ersetzen ist ein linearer Durchlauf über Mediennamen möglich. Große Medienbestände separat profilieren, vor einem Löschvorschlag vollständige Pfade und tatsächlichen Dateibesitz prüfen. |
| R04 · P2 · bestätigt | 39 async-void-Stellen allein in `MainPage.xaml.cs`, viele Dialoghandler und mehrere gemeinsam genutzte Statusflags. Ereignisse, Timer, Cancellation und Dispatcher-Zugriffe erhöhen das Risiko bei schnellem Wechsel. In kleinen Schritten je Vorgang einen awaitbaren Kern mit Tests für Doppelklick, Abbruch und spätes Ergebnis abtrennen. |
| R05 · P2 · Verdacht | SQLite- und Dateizugriffe können trotz asynchroner Schnittfläche den UI-Thread belasten. Die Testbibliothek bildet keine 11.000 voll bebilderten Mods auf einer langsamen Freigabe ab. Importphasen, Medienprüfung, Bilddecodierung und Layout separat messen, bevor Parallelität geändert wird. |
| R06 · P2 · bestätigt | Verknüpfte Servicequellen der Tests und im App-Projekt liegende native Prüfteile verlangen Pflege an mehreren Stellen. Bei neuen Helfern Linkliste, UI-Testschalter und Paketprüfung gemeinsam prüfen. Ein größerer Projektschnitt bleibt eine Architekturentscheidung. |
| R07 · P2 · Messlücke | Kein mehrstündiger Leak- oder Deadlocktest, keine vollständige Prüfung fremder Source Ports, realer Internet- und Multiplayerdienste, extremer Pfade über 260 Zeichen, eines physischen Monitorwechsels unter Last oder aller Screenreader-Ansagen. Nächster Schritt ist ein wiederholbarer Langzeittest mit Prozess- und Handle-Zählung auf isolierten Daten. |
| R08 · P2 · Prüfbedarf | `LoadCatalogCoreAsync` meldet Statistikwerte vor und nach `_isInitialized = true`. Beim ersten Laden liefert das unterschiedliche Werte, beim erneuten Laden sind zusätzliche Summenberechnungen möglich. `ShowLatestImports` kann beim Bereichswechsel erst gespeicherte Filter anwenden und dann zurücksetzen. Vor Zusammenlegung die Reihenfolge von Auswahl-, Statistik- und Scrollereignissen mit alten Bereichszuständen messen. |
| R09 · P1 · Verdacht | Fehler spät in `LoadCatalogCoreAsync` können nach der Aktualisierung der sichtbaren Zeilen auftreten. Der Catch-Pfad stellt den Katalogverweis und die Zusammenfassung zurück, nicht ausdrücklich alle abgeleiteten Gruppen. Mit einem injizierten Fehler beim Schreiben der Erfolgsmeldungen prüfen, ob Auswahl, Zähler und Detail-ID denselben Stand zeigen. Erst danach zwischen gemeinsamem Snapshot und erneuter Ableitung entscheiden. |
| R10 · P2 · bestätigt | `MainWindow.AppWindow_Closing` protokolliert Fehler beim Speichern der Fenster- und Kachelgrößen nur im Debug-Ausgabestrom und schließt anschließend. Bei nicht erreichbarem Speicherort können die letzten Größen fehlen. Nächste Prüfung mit gesperrtem Zustand und sichtbarem, nicht blockierendem Diagnosehinweis. |

Die [Ablaufmatrix](workflows.md) kennzeichnet Pfade, die ausschließlich per Code oder isoliertem Dienst geprüft wurden. Ein grüner UI-Lauf belegt die ausgeführten Interaktionen, keine vollständige Freigabe jeder denkbaren Umgebung.
