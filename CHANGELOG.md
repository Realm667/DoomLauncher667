# Changelog

## Unreleased

- Identify main-mod text by its declared archive filename or known title, rather than importing a more complete readme belonging to a bundled add-on.
- Refresh metadata, maps and TITLEPIC directly from replaced local archives without requiring an /idgames match; retain metadata locks and personal data.
- Read single-PK3 ZIP containers through bounded temporary files, including payloads above 256 MB, instead of silently missing maps and title artwork.
- Add Show in Explorer below Edit Entry in the entry context menu, selecting the linked archive and reporting unavailable files.
- Publish large Library changes in one notification, retaining incremental updates for small edits and unchanged item instances on reload.
- Synchronize visible selection after catalog refreshes and game sessions; restore the viewport and keyboard context when publishing large list changes.
- Keep existing Collection groups when navigating back to them; rebuild them when their data or sort order changes.
- Add opt-in synthetic native performance checks covering startup, filtering, sorting, collection navigation, import, metadata/artwork refresh and view-state retention.

## 1.4.4

- Protect unsaved settings on the way to Maintenance and identify missing game and source port assignments by ID.
- Show full entry details with Ctrl+D and preview the resolved launch configuration and mod order before playing.
- Make all scan warnings available to copy, retry failed imports separately and distinguish network errors from local write failures.
- Track work in Tasks and disable cancellation while final changes are being committed.
- Report interrupted file operations on startup. Restore verified backups of missing data files only after confirmation and keep existing files intact.
- Fix duplicate scans with relative portable paths, estimate backup time and protect shared media when removing screenshots.
- Add the Cacowards 2026 collection to Discover.

## 1.4.3

- Fix the **Add mod** button beside **Play** in Collection details. It opens the selected mod's load order in both tile and list views.

## 1.4.2

- Retry blocked Doomworld /idgames API requests in an embedded browser. Complete any Doomworld verification in the launcher to resume Discover and metadata lookup.
- Add and reorder extra mods beside Play to launch several mods together.
- Center the launcher within the display's usable area when it opens.
- Let Setup save a source port or game as the launch default.
- Assign new mods to a collection during batch import and filter the collection picker to unassigned mods.
- Save screenshots and title artwork in older databases that require a source-port value on media rows.

## 1.4.1 - 2026-12-07

- Fixed /idgames downloads in Discover after importing a classic configuration with an unavailable mirror. Discover tries the saved mirror first and falls back to public mirrors if the archive is unavailable or its ZIP directory cannot be read.

## 1.1.7

- Add illustrated achievement artwork and a higher-contrast style for locally supplied original sprites.
- Delete regular screenshots and generated map previews together from a thumbnail picker in the sidebar.
- Open Collections in grid view by default and keep map names on a single line.

## 1.0.0 - 2026-11-12

- First stable release of the portable Doom Launcher 667 WinUI client.
- Fix source-port saving with external paths: display portability warnings inline instead of nesting ContentDialogs; prevent concurrent saves while preserving edits on failure.
- Bound and recycle collection accordion/detail-table rows and virtualize the collection overview to avoid realizing thousands of migrated mods at once.
- Honor explicitly injected migration destinations instead of silently falling back to LocalAppData when not started through the bootstrap.
- Add actual historical-package/schema upgrade, full-folder rollback and 11,000-archive migration acceptance tests, plus native external-source-port create/rename checks.
- Update current UI screenshots, stable download links, release documentation and portable acceptance notes.
- Explicitly disclose that clean Windows 10/11 testing was not performed; existing-machine and CI tests are not clean-OS certification.

## 1.0.0-rc.15 - 2026-11-12

- Complete the 14-point UI/UX polish: responsive navigation/header/toolbars, compact detail flyout, sticky Play footer and grouped detail actions.
- Improve typography, flexible title columns, numeric alignment, full-value tooltips, image aspect ratio/fallback, readable finished entries and bounded Home artwork.
- Display effective automatic source-port/IWAD defaults without changing saved assignments. Keep initial statistics unknown until loaded and distinguish filtered-empty results.
- Use non-modal routine acknowledgements, bounded adaptive dialogs, expandable technical errors and a responsive Maps browser. Keep setup Next/Finish and metadata-refresh locking; keyboard shortcuts now respect the lock too.
- Keep sort descriptions/direction synchronized after localization and restore, including WinUI's cached selection-box content.
- Add native viewport/locale/theme/keyboard/dialog/raster QA and retain synthetic visual reports as CI artifacts. Preserve all databases, archives, media, settings and custom theme files on update.

## 1.0.0-rc.14 - 2026-11-08

- Add the missing horizontal divider between Latest and Multiplayer. Multiplayer now has a divider both above and below it.
- Verify both adjacent navigation separators in the native UI regression suite. Retain the RC13 taskbar-icon correction.

## 1.0.0-rc.13 - 2026-11-08

- Load the launcher window/taskbar icon using its absolute application asset path, as required by AppWindow.SetIcon, independently of the current working directory.
- Verify the actual native small and large window icons against the shipped launcher artwork in the isolated native UI suite.

## 1.0.0-rc.12 - 2026-11-08

- Move Multiplayer below Latest and directly above Achievements, separated by a horizontal rule.
- Show automatic map progress only for entries whose assigned/default source port passes the launcher's actual engine API check. Probe each executable once per catalog refresh off the UI thread.
- Retain the map browser for other source ports as Maps, without completion symbols, tracking notice or next-unconfirmed-map action. Keep existing progress data intact.
- Add service and native UI regression checks for compatibility changes, Automatic/default resolution and preserved progress.

## 1.0.0-rc.11 - 2026-11-08

- Capture the map tracker's launch identity once during engine initialization, before saved-game CVars are restored. Keep it in the non-serialized static handler rather than re-reading the saved server CVar.
- Preserve strict session-bound completion imports and compatibility with existing save games and the versioned helper filename.
- Pass validated resume paths relative to -savedir, avoiding duplicated absolute Windows paths in direct -loadgame starts.
- Add opt-in real-engine regression coverage for warp, changemap, save/load, cross-process resume, direct -loadgame resume, and repeated SQLite import.

## 1.0.0-rc.10 - 2026-11-08

- Bundle automatic, engine-validated map tracking for compatible GZDoom/UZDoom-based single-player launches; no manual completion controls or guessed completions.
- Validate genuine engine completion transitions, bind evidence to the session and archive, and exclude warp/loading/death/restart/hub travel and old manual marks.
- Back up and migrate the progress schema additively, preserving legacy data and all game archives.
- Remove cross-PC folder synchronization completely: tools menu, dialogs, service, translations and unused option accessors.
- Stop creating synchronization-only tables in new installations. Existing obsolete tables and external sync files are left untouched for non-destructive upgrades.
- Add regression coverage for feature removal, retained legacy data and continued personal-rating support.

## 1.0.0-rc.9 - 2026-11-08

- Correct missing WinUI binding properties for multiplayer search and occupancy filter labels.
- Add a native regression check for visible filter text. Includes RC8's multiplayer table and rating alignment, and RC7's action-row layout.

## 1.0.0-rc.8 - 2026-11-08

- Align My rating and its stars in one vertically centered row in all shared details views.
- Replace multiplayer server labels with a native, virtualized nine-column table: server, players, mode, map, IWAD, version, ping, password and address.
- Add numeric column sorting, multi-term filtering, populated/full-server filters and retained selection.
- Separate discovery, selected-server details, launch configuration and expandable LAN hosting/direct connection settings.
- Cover rating alignment and multiplayer filtering/sorting with native UI and service regression checks.

## 1.0.0-rc.7 - 2026-11-08

- Place Play later and Add to collection side by side immediately below favorites/finished in the shared mod details pane.
- Keep both actions equally wide, preserve localized add/remove labels and tooltips, and wrap longer translations.
- Add a native UI regression check for the equal-width row.

## 1.0.0-rc.6 - 2026-11-08

- Personal stars, ordered Play later queue, constrained random choice and transactional bulk editing.
- Metadata field previews/locks and guarded history undo; original IWAD protections retained.
- Per-map progress and classic/Hexen/UDMF geometry browser with spoiler-opt-in previews.
- Managed ZDoom-family save browsing, fingerprint-aware resume, import and verified backups/restore.
- Native Zandronum internet/LAN discovery, required-mod checks and confirmed downloads, LAN hosting/direct join.
- Content-identified cross-PC folder sync, explicit conflicts, optional settings/saves, no shared live SQLite.
- Isolated tests for retention, rollback, hostile input, save compatibility and multiplayer protocols.

## 1.0.0-rc.5 - 2026-11-08

- Randomize Home Featured from the complete favorite-mod pool on startup and each
  return to Home, excluding the immediately previous pick when possible.
- Keep the featured mod stable during background rebuilds; retain single-favorite,
  no-favorites and empty-library behavior. Add selector and native navigation tests.

## 1.0.0-rc.4 - 2026-11-08

- Prevent /idgames mod metadata updates from modifying registered IWADs.
- Disable IWAD refresh actions, localize guidance and skip IWADs in bulk refresh.
- Add backend and native UI regression tests; normal mod refresh remains available.

## 1.0.0-rc.3 - 2026-11-08

- Coordinate refreshes, batch file imports and reconcile visible entries while
  retaining unchanged item instances and virtualized layouts.
- Separate UI and database responsibilities into focused source modules.
- Guard portable installations against concurrent launcher processes; retain and
  recover settings backups instead of silently resetting unreadable JSON.
- Add import progress, cancellation, shared conflict choices and result summaries;
  improve Latest text, New badge contrast/tooltips and navigation/keyboard behavior.
- Allow persistent source-port/IWAD assignment directly from mod details.
- Add verified installation backup/restore and non-destructive SHA-256 duplicate checks.
- Add failure-injection and native WinUI regression checks to release validation.

## 1.0.0-rc.2 - 2026-11-08

- Open Latest at the top after successful mod imports, including Discover,
  packages, generation and library scans; clear filters hiding the new mods.
- Overlay a New badge on mod artwork for seven days from the persisted import
  date, including automatic expiry while the launcher remains open.

## 1.0.0-rc.1 - 2026-09-06

- Prepare the first Release Candidate without adding product features.
- Separate semantic/product versions from Windows numeric file versions and
  validate RC, beta and stable package/channel conventions in release automation.
- Refresh release documentation, screenshots, update/rollback and migration
  instructions, known limitations and the problem-reporting checklist.
- Include licensing, dependency notices and user guides in portable downloads.
- Retain the 0.9.3 stabilization baseline; extended acceptance testing remains
  separate from this versioning/documentation/distribution preparation.

## 0.9.3 - 2026-09-06

Stabilization beta for the 1.0 release, without new product features.

- Back up databases before schema upgrades; apply compatibility repairs and
  schema changes atomically and persist a revision to avoid repeated work.
- Restore replaced files on failed imports and interrupted migrations. Use
  SQLite snapshots for migration copies, including committed WAL changes.
- Never recreate an unavailable Mods directory during refresh or prune entries
  from an incomplete inventory; propagate cancellation instead of treating it
  as a scan warning.
- Preserve customized built-in themes on portable updates. Only the application
  seeds missing defaults, as it already does for custom placeholder artwork.
- Share archive inspection, map counting, launch matching and optional artwork
  extraction across import paths. Commit remote metadata and local map counts
  together; preserve manual launch choices.
- Match source-port families using names/executable identity and natural version
  ordering instead of preferring longer display names.
- Validate generated maps before import, roll back unfinished generated entries,
  keep failure logs and report monotonic generation progress. Unreported seeds
  are explicitly unverified, never substituted with the requested seed.
- Reuse GameDetailsPane in Library and Collections, centralize progress accent
  styles and localize generator choices in all four supported UI languages.
- Move catalog loading/archive work off the UI thread, read PNG dimensions from
  their headers and cache repeated placeholder resolutions per catalog load.
- Add failure-injection, migration-cancellation, missing-directory, localization
  and 5,000-entry regression tests; run first-setup checks in CI and release builds.

Known upstream limitation: Obsidian-Content v21 can replace a requested batch
seed. The description records the reported effective seed and the discrepancy;
this release does not claim to repair or replace the user's Obsidian binary.

## 0.9.2 - 2026-08-10

- Successful Obsidian generation now opens the generated entry directly in
  the Library and keeps it selected in both list and tile views.
- Generated entries now reuse the central launch-definition matcher to select
  the corresponding IWAD and newest compatible source port when they have
  been configured in Setup.
- Generated descriptions now use clearly separated Generation, Architecture,
  Combat, Pickups and Modules sections with one setting per line.

## 0.9.1 - 2026-08-10

- Fixed Obsidian batch generation ignoring the selected game, level count and
  other generator controls. Options are now passed through Obsidian's supported
  `key=value` batch interface instead of being mistaken for its GUI config.
- Generated Doom maps now use the expected `ExMx` names, while Doom II and
  compatible games continue to use `MAPxx`; single-level generation is
  verified against a real Obsidian v21 build.
- Generated entries now receive an explicit post-import metadata pass that
  recounts maps and stores the creation date as the release date.
- Generated descriptions now document the effective seed, Obsidian version and
  all selected game, architecture, combat, pickup and module settings.

## 0.9.0 - 2026-08-10

- Added a native **Generate** view for the optional Obsidian Level Maker. It
  exposes game, compatibility, length, theme, architecture, combat, pickup,
  module and seed controls while running Obsidian's batch mode in the
  background with visible progress and cancellation.
- Added portable Obsidian-Content detection in `Data/Tools/Obsidian` without
  bundling or downloading the third-party tool. First Setup now includes an
  optional fourth scan step and clearly explains the expected folder layout.
- Generated WADs are stored in `Data/Mods/Generated`, imported through the
  existing library pipeline, scanned for maps and TITLEPIC artwork, assigned
  compatible configured IWAD/source-port definitions where possible and added
  to the persistent **Generated** collection/filter.
- Added localized Generate navigation and setup guidance in English, German,
  French and Spanish, plus explicit Obsidian license/interoperability notes.
- Extended portable package, reset and update contracts with the optional
  user-managed Obsidian tools directory.

## 0.8.10 - 2026-08-03

- Added encoding detection for archive metadata. UTF-8 and Unicode BOMs are
  respected, while legacy Windows-1252 `/idgames` text files now retain names
  such as `Jägermörder` instead of producing replacement characters.
- Reworked mod details with compact side-by-side favorite/finished actions, a
  concise description preview and a localized **Read more** dialog.
- Renamed **Manage collections** to **Add to collection** and simplified the
  assignment dialog to a searchable collection list without unrelated filter
  or deletion controls.
- Added complete collection context menus to tile and accordion views, plus a
  directly accessible **Delete collection** action inside collection details.
- Added a configurable **Favorites** column after **Finished** in library and
  collection list layouts.
- Made shared mod context menus resilient to refreshed collection data so a
  right-click can no longer open an empty flyout until restart.
- Explicitly bound metadata-refresh and achievement progress bars to each
  theme's control accent instead of the Windows default accent.
- Strengthened Discover downloads: fresh `/idgames` details, exact map data,
  launch inference and available TITLEPIC artwork are applied before the new
  library entry is shown.
- Renamed the file-conflict action from **Not now** to the unambiguous
  **Skip**, with matching translations.

## 0.8.9 - 2026-08-02

- Changed **Refresh metadata & artwork** into a blocking, progress-aware
  operation. While metadata, TITLEPIC artwork and map information are being
  refreshed, the launcher is visibly dimmed and protected against concurrent
  input.
- Replaced the previous cumulative map update with a fresh archive scan, so a
  refreshed entry now stores the actual detected map names and count instead
  of retaining stale or inflated values.
- Added **Add mods to collection** to collection details, with an alphabetical
  multi-selection dialog and live title filter. Existing assignments remain
  visible and protected from accidental removal.
- Extended embedded TXT metadata parsing with game/IWAD and tested-engine
  fields. New imports and refreshed entries now receive an IWAD and source port
  automatically when a unique configured definition can be identified.
- Added a conservative bulk inference migration for existing libraries. It
  preserves every manual launch-option assignment, leaves ambiguous metadata
  untouched and selects the newest configured version when multiple matching
  definitions exist.
- Hardened TXT inspection against malformed ZIP entries and added integration
  coverage for map recounting, bulk collection assignment and launch-definition
  inference.

## 0.8.8 - 2026-08-02

- Restored the improved 1280x800 `colored` and `grayscale` placeholder artwork
  from the preserved layout backup and removed obsolete PNG files from the
  `TileImages` root.
- Moved release delivery of placeholder artwork into the WinUI application.
  On startup, missing portable images are seeded into `Data/TileImages`, known
  obsolete 320x200 defaults are upgraded, and user-modified replacements are
  preserved.
- Extended the portable update contract to reject packages that contain
  mutable `Data/TileImages` files and to verify that custom artwork survives
  an overlay update.

## 0.8.7 - 2026-08-02

- Fixed the application title version being stuck at 0.8.1. The custom title
  bar, native window title, executable metadata, `/idgames` user agent and
  release package now derive from one central build version.
- Added release validation that rejects a package when its WinUI executable,
  bootstrap executable or app manifest does not match the requested version.
- Replaced the inherited README with project documentation dedicated to Doom
  Launcher 667 0.8.0 and later, including download instructions, current
  screenshots, separately identified reimplemented and new features, portable
  layout details and the modern WinUI 3 architecture.

## 0.8.6 - 2026-08-02

- Added `DoomLauncher667.exe` as the primary portable, console-free entry
  point. It preserves the database, state and diagnostic-path behavior of the
  former start script and forwards command-line options to the WinUI client.
- Replaced the former debug and reset script names with the clearer
  `DoomLauncher667-debug.cmd` and `DoomLauncher667-reset.cmd` entry points.
- Added a release-gating overlay-update contract. It verifies that copying a
  new package over an existing installation preserves the database, mods,
  settings and custom themes while updating all application components.
- Documented the backwards-compatible portable update policy and updated the
  GitHub release instructions to use the new executable.
- Fixed the package script's default artifact-directory resolution and added
  the lightweight launcher build to local and GitHub release packaging.

## 0.8.5 - 2026-08-02

- Localized IWAD scan conflicts and related first-setup warnings through the
  active English, German, French or Spanish UI language instead of returning
  hard-coded German service messages.
- First setup now extracts and assigns TITLEPIC artwork from direct IWADs and
  from the exact detected WAD inside an IWAD archive. Existing custom artwork
  is preserved, while missing IWAD artwork is backfilled on a later scan.
- Removed the redundant manual classic-migration button from the shared
  header; migration remains a documented first-start workflow for empty
  portable instances.
- Turned **Refresh Library** into a real `Data\\Mods` reconciliation: supported
  new archives are imported and database entries for missing managed archives
  are removed. The localized tooltip now describes both operations.
- Added regression coverage for localized IWAD warnings, first-setup IWAD
  artwork extraction and add/remove reconciliation of the managed Mods folder.

## 0.8.4 - 2026-08-02

- Fixed migration of classic Doom Launcher databases whose legacy
  `Files.SourcePortID` column is constrained as `NOT NULL`; thumbnail
  relationships are recovered without invalidating the original column.
- First setup now reads title, author, description and release date from
  embedded README, WADINFO and GAMEINFO text files instead of using the mod
  archive filename whenever structured metadata is available.
- Added an explicit decision for IWADs found in `Data\\Mods`: keep the file as
  a normal mod, or move it into `Data\\GameWads` and register it automatically
  under **Setup > IWAD**.
- Reduced **Manage package** to its icon and added the explanatory tooltip
  **Manage portable mod packages**.
- Added regression coverage for legacy `NOT NULL` schemas, archive metadata
  parsing, first-setup metadata import and misplaced-IWAD reconciliation.

## 0.8.3 - 2026-08-02

- Added live percentage progress dialogs for migration and all three first-
  setup scans (IWADs, source ports and mods).
- Replaced misleading completion actions with **Next**, **Finish** and
  **Close**, and clarified the original Doom Launcher folder selection.
- Expanded classic-launcher migration to copy IWADs, source ports, mods,
  title artwork, screenshots and other managed media into the portable
  `Data` layout while leaving the source installation untouched.
- Added atomic compatibility upgrades for older DoomLauncher databases,
  including recovery of the missing `Files.DerivedFromFileID` column that
  previously caused the library to fail immediately after migration.
- Added regression coverage for portable asset transfer, monotonic progress,
  first-setup progress completion and legacy database schema repair.

## 0.8.2 - 2026-08-02

- Fixed the portable reset launcher passing a trailing-backslash installation
  path as a malformed PowerShell `-Root` argument.
- Hardened the guarded reset tool against accidentally retained command-line
  quotes before resolving its target directory.
- Added a CI contract test covering both the portable reset wrapper and its
  defensive root normalization.
- Added a reproducible portable Windows x64 beta-packaging script.
- Added a GitHub Actions release workflow that builds, tests and publishes a
  ZIP plus SHA-256 checksum whenever a semantic `vX.Y.Z` tag is pushed.
- Added bilingual first-start instructions to the clean portable package and
  documented the public beta download workflow.

## 0.8.1 - 2026-08-02

- The main-window size is now stored in the portable user-state file and
  restored on the next normal launch. Debug launches deliberately use the
  safe 1440 × 900 default and do not overwrite the saved normal size.
- XML themes are listed alphabetically by display name. The obsolete `order`
  attribute was removed from all bundled themes and from the theme format.
- The separate package import and export buttons were consolidated into one
  localized **Manage package** menu.
- Startup state is read once during the splash screen and reused by the main
  page; the duplicate second disk read was removed.
- Theme discovery and validation now share one implementation for both the
  settings list and theme application, eliminating divergent loading paths.
- Added persistence coverage for window dimensions and updated the portable
  runtime and reset distributions to version 0.8.1.

## 0.8 - 2026-08-02

- First official open-source release of Doom Launcher 667 under the Realm667
  organization.
- Includes the complete WinUI 3 source, portable launcher services, migration
  and setup workflows, /idgames integration, collections, achievements,
  package import/export, themes, localization, and project-owned assets.
- Reproducible publish output and framework binaries are no longer tracked in
  source control; release builds are generated from the checked-in projects.
- This public version consolidates the previous internal beta development
  history through `1.24 Beta` under the official `0.8` version line.

## 1.24 Beta - 2026-07-30

- Downloads von `/idgames`, normale Dateiimporte und Paketimporte behalten
  jetzt den ursprünglichen Archivnamen. Temporäre GUID- und
  `DoomLauncher-`-Präfixe können nicht mehr in `Data\Mods` gelangen.
- Bei Dateinamenskonflikten wird für jede betroffene Datei ausdrücklich
  zwischen „Überschreiben“ und „Überspringen“ gewählt. Überschreiben
  aktualisiert den älteren Bibliothekseintrag, statt einen zweiten Eintrag
  anzulegen.
- Der Paketexport bietet eine granulare Inhaltsauswahl für allgemeine
  Metadaten, individuelle Metadaten, Screenshots, Titel Artwork und
  Collection-Informationen; das Modarchiv bleibt der obligatorische Kern.
- Das Paketformat wurde auf Version 3 erweitert und kennzeichnet die
  tatsächlich enthaltenen Inhaltskategorien.
- Der Paketimport liest vor dem Dialog das Manifest ein und bietet nur die
  tatsächlich vorhandenen Kategorien zur Auswahl.
- Bereits durch den alten Paketimport erzeugte Dateinamensduplikate können
  sicher auf den jeweils älteren Eintrag konsolidiert werden; dabei werden
  Collection-Zuordnungen übertragen und künstliche Dateipräfixe bereinigt.
- Die reale Testbibliothek wurde nach einem vollständigen SQLite-Backup
  von 13 eindeutig erkannten Duplikaten bereinigt und enthält wieder 989
  Einträge.

## 1.23 Beta - 2026-07-30

- `/idgames`-Archive mit LZMA-komprimierten ZIP-Einträgen werden nun über
  SharpCompress gelesen; TITLEPIC-Extraktion und Metadatenaktualisierung
  scheitern deshalb nicht mehr an dieser Kompressionsmethode.
- Klassische Doom-Titelbilder mit 320 × 200 Pixeln werden mit der
  ursprünglichen nicht-quadratischen Pixelgeometrie auf 4:3 dargestellt,
  statt links und rechts beschnitten zu werden. Normale Artworks und
  Screenshots behalten ihr bisheriges Crop-Verhalten.
- Der Paketexport führt nun durch zwei Schritte: Einzelmod, Mehrfachauswahl
  oder komplette Sammlung sowie persönliches Backup oder bereinigtes
  Verteilungspaket.
- Sammlungsexporte enthalten Sammlungsname, Zuordnungen und Artwork.
  Persönliche Backups enthalten zusätzlich Favoriten, Abschlussstatus,
  Spielzeit und letzte Nutzung; bereinigte Pakete lassen diese Nutzerdaten
  konsequent aus.
- Beim Paketimport lassen sich persönliche Metadaten, Screenshots,
  Titelbild sowie Sammlung und Sammlungszuordnung unabhängig auswählen.
- Ein bereinigtes Paket kann beim Import keine bereits vorhandenen
  persönlichen Werte versehentlich zurücksetzen.

## 1.22 Beta - 2026-07-29

- Die Mod-Detailansicht ist jetzt auch in der Kachelansicht einer geöffneten
  Sammlung dauerhaft rechts sichtbar und entspricht funktional der
  Bibliotheksansicht.
- Klicks auf Mods in „Collections“ bleiben vollständig im
  Sammlungsbereich: Einträge aus der Accordion-Übersicht öffnen ihre Sammlung,
  Kachel- und Listenauswahl aktualisieren dort direkt den Detailbereich.
- Die bisherige Aktion „Improve metadata from /idgames“ heißt nun kurz und
  aussagekräftig „Refresh metadata & artwork“ beziehungsweise
  „Metadaten & Titelbild aktualisieren“.
- Ein lokalisierter Tooltip erklärt, dass Titel, Autor, Beschreibung,
  Veröffentlichungsdatum und Bewertung aus `/idgames` aktualisiert werden und
  ein vorhandenes `TITLEPIC` als Titelbild extrahiert wird; lokale Moddatei,
  Spielzeit und Nutzerstatus bleiben erhalten.

## 1.21 Beta - 2026-07-29

- Die letzten systemseitigen violetten Auswahlfarben wurden beseitigt:
  ComboBox-Auswahlindikator und Textmarkierung verwenden nun in Hauptfenster,
  Flyouts und Dialogen konsequent `ControlAccent` des aktiven XML-Themes.
- Im Dialog „Eintrag bearbeiten“ lassen sich Titelbilder und einzelne
  Screenshots jetzt löschen; die Datenbankverknüpfungen und verwalteten
  Mediendateien werden dabei gemeinsam bereinigt.
- „Sammlungen verwalten“ befindet sich in der Mod-Detailansicht jetzt direkt
  unter „Eintrag bearbeiten“ und besitzt ein eindeutiges Sammlungs-Icon.
- Der direkte Play-Button übergibt bewusst weder Map noch Schwierigkeitsgrad,
  sodass der Source Port im Hauptmenü startet. Map und Skill bleiben weiterhin
  ausschließlich über die Startoptionen auswählbar.
- Das nur per Debug-Kommandozeile sichtbare Debug-Menü kann jetzt alle
  Bibliothekseinträge mit verknüpfter `/idgames`-ID erneut vollständig
  aktualisieren. Dabei werden Titel, Autor, Beschreibung, Veröffentlichungsdatum
  und Bewertung aktualisiert sowie ein lokales `TITLEPIC` als Titelbild
  extrahiert, sofern vorhanden. Fortschritt und Fehlerzahlen werden angezeigt.

## 1.20 Beta - 2026-07-29

### Added

- Accent- und Buttontexte werden anhand des WCAG-Kontrastverhältnisses
  geprüft. Unter 4,5:1 wählt der Launcher automatisch Schwarz oder Weiß mit
  dem besseren Kontrast.
- Unter `Settings > Appearance` lässt sich die Höhe der Collection-Accordions
  unabhängig von den Tabellenzeilen auf Normal, Compact oder Ultra Compact
  einstellen.
- In der Collection-Detailansicht kann ein vorhandenes Artwork nun ersetzt
  oder vollständig entfernt werden.

### Changed

- Der Bereich „Launcher Definitions“ heißt jetzt kompakt und verständlich
  „Setup“ (lokalisiert in allen unterstützten Sprachen).
- `TileImages`, `CollectionArtworks` und der portable UI-Zustand liegen jetzt
  vollständig unter `Data`. Alte Verzeichnisse und Artwork-Referenzen werden
  beim Start automatisch migriert.
- IWADs verwenden ein zugeordnetes Title Artwork vorrangig vor den
  generischen `TileImages`.
- In der Setup-Liste wird die Source-Port-Version mit 50 Prozent Deckkraft
  gegenüber dem Namen zurückgenommen.
- Der Artwork-Button auf Collection-Kacheln wird nur noch angezeigt, solange
  kein eigenes Artwork zugewiesen ist.
- Sämtliche WinUI-Auswahlzustände, einschließlich ComboBox-Popups, beziehen
  ihre Farbe aus `ControlAccent`; der historische violette Systemakzent wird
  nicht mehr verwendet.
- Eigene XML-Theme-IDs bleiben jetzt auch nach dem Speichern und Neustart
  erhalten und fließen in die Theme-Achievements ein.

### Fixed

- Das Ersetzen eines Collection-Artworks aktualisiert die Anzeige sofort; ein
  in WinUI zwischengespeichertes Bild mit identischer URI kann nicht mehr den
  alten Stand festhalten.
- Nicht lesbare dunkle Schrift auf dunklen oder gesättigten Accent-Flächen in
  benutzerdefinierten Light-Themes wurde behoben.

## 1.19 Beta - 2026-07-29

### Changed

- Die portable Datenstruktur wurde vereinfacht: Alle bisherigen Unterordner
  von `Data\GameFiles` liegen jetzt direkt unter `Data`.
- Beim ersten Start migriert der Launcher vorhandene Dateien, die
  Verzeichniskonfiguration und Source-Port-Pfade automatisch auf das neue
  Layout. Relative Mod-, IWAD- und Medienreferenzen bleiben dabei erhalten.
- Neue Installationen, die Ersteinrichtung, die Legacy-Migration und die
  Reset-Instanz verwenden unmittelbar `Data\Mods`, `Data\GameWads`,
  `Data\Sourceports`, `Data\Screenshots` und die weiteren direkten
  Unterverzeichnisse.
- Farbschemata werden nicht mehr als C#-Paletten gepflegt. Die sechs
  mitgelieferten Themes liegen als editierbare XML-Dateien in `Data\Themes`.
- Eigene `*.xml`-Themes werden dynamisch in der Theme-Auswahl angezeigt.
  Zwölf verständliche semantische Farbwerte decken Flächen, Texte, Akzente,
  Auswahl, Rahmen, Erfolg und Warnungen ab; Zustandsvarianten werden daraus
  automatisch berechnet.
- Das Theme-Achievement berücksichtigt die jeweils tatsächlich verfügbaren
  XML-Themes statt einer fest codierten Anzahl.
- Der IWAD-Scan führt veraltete direkte WAD-Verweise sicher mit den
  zugehörigen Archivdatensätzen zusammen. Spielzeit, Medien und weitere
  Nutzerdaten bleiben erhalten; leere Scanreste fehlender Archive werden
  bereinigt.

## 1.18 Beta - 2026-07-29

### Changed

- Die Hauptnavigation ist jetzt in der Reihenfolge Home, Library, Collections, Discover, Trennlinie, Favorites, Recently Played, Latest, Trennlinie und Achievements organisiert.
- „Launcher Definitions“ wurde vollständig aus dem Settings-Dialog entfernt und als eigener lokalisierter Sidebar-Eintrag mit Werkzeug-Symbol direkt unter „Settings“ platziert.
- Der Settings-Dialog besitzt nun die beiden klar getrennten Tabs „General“ und „Appearance“ im selben segmentierten Design wie die Launcher-Definitionen.
- Bibliotheksverzeichnis, Standard-Engine, Standard-IWAD, Startdialog, Screenshot-Import und Mengenbegrenzungen befinden sich unter „General“. Theme, Sprache, Listenzeilenhöhe und Platzhalter-Artwork befinden sich unter „Appearance“.

## 1.17 Beta - 2026-07-29

### Added

- Die Collections-Toolbar bietet nun dieselbe Sortierung, Spaltenauswahl, Ansichtsumschaltung und Kachelgrößensteuerung wie die Bibliothek.
- Über „New Collection“ lassen sich leere Sammlungen mit Name, optionalem Bibliotheksfilter und optionalem Collection-Artwork direkt im Collections-Tab anlegen.
- Leere Sammlungen bleiben als eigenständige Collections sichtbar und können anschließend mit Mods befüllt werden.

### Changed

- Der Dialog zum Anlegen einer Collection und die bestehende Sammlungsverwaltung verwenden dieselben Eingabeelemente und dieselbe Artwork-Speicherlogik.
- Mod-Platzhalter werden vorrangig direkt aus den portablen Ordnern `TileImages/grayscale` und `TileImages/colored` geladen. Dateiänderungen werden bei geöffnetem Launcher überwacht und lösen automatisch einen entprellten Bibliotheks-Refresh aus; ein Rebuild oder Neustart ist nicht nötig.
- Collection-Karten reagieren auf den Kachelgrößenregler und platzieren die Artwork-Aktion im reservierten Kartenfuß statt über dem Titelbild.

### Fixed

- „Release Date“ und „Downloaded“ verwenden in Collection-Listen nun dieselben belastbaren Datenbindungen wie die Bibliothek.
- Hover- und Auswahlflächen der Collection-Kacheln enden bündig an den abgerundeten Kartenrändern.
- Die Artwork-Aktion bleibt auch bei Collections ohne eigenes Artwork klar sichtbar und innerhalb der Karte ausgerichtet.

## 1.16 Beta - 2026-07-29

### Added

- Sammlungen ohne eigenes Artwork verwenden das neue neutrale 4:3-Motiv `collection_placeholder.jpg`.
- In den Einstellungen kann für fehlende Mod-Artworks zwischen farbigen und graustufigen IWAD-Platzhaltern gewählt werden. Graustufen sind der neue Standard.
- Die Listenansicht einer geöffneten Sammlung besitzt nun dieselbe Mod-Detailleiste mit Screenshot-Slider, Statusaktionen, Metadaten und Startfunktionen wie die Bibliothek.

### Changed

- Die Collection-Aktion heißt eindeutig „Collection-Artwork auswählen“ statt „Titelbild auswählen“.
- Collection-Listen verwenden dieselbe Zeilenoptik, Auswahlmarkierung und Detailinteraktion wie die Bibliotheksliste.

## 1.15 Beta - 2026-07-29

### Added

- Sammlungen können ein eigenes Titelbild erhalten. Die Bilder werden im portablen Ordner `UserData/CollectionArtworks` verwaltet und im gleichen 4:3-Crop wie Mod-Artworks dargestellt.
- Die Kachelansicht der Sammlungen zeigt zunächst eigenständige Collection-Karten mit Titelbild, Name und Abschlussfortschritt. Ein Klick öffnet ausschließlich die enthaltenen Mods.
- Innerhalb einer geöffneten Sammlung kann unabhängig zwischen Kachel- und Listenansicht gewechselt werden; die bestehenden Collection-Spalteneinstellungen gelten auch dort.

### Changed

- Offene und geschlossene Collection-Accordions werden beim Tabwechsel beibehalten und dauerhaft im portablen Nutzerzustand gespeichert.
- Der wirkungslose Button „Sammlungen verwalten“ wurde aus der Collections-Toolbar entfernt. Die modbezogene Sammlungsverwaltung bleibt in Kontextmenü und Detailansicht verfügbar.

## 1.14 Beta - 2026-07-29

### Changed

- Die hervorgehobenen Home-Showcase-Kacheln bleiben unabhängig vom Abschlussstatus vollständig sichtbar; die reduzierte Deckkraft gilt weiterhin in den regulären Bibliotheksdarstellungen.
- Erfolgsmeldungen in der globalen Statusanzeige werden nach fünf Sekunden automatisch ausgeblendet. Eine neue Meldung startet den Zeitraum erneut.
- Die native Fenstertitelleiste einschließlich Versionsuntertitel und Systemschaltflächen übernimmt jetzt die Sidebar-Farbe des aktiven Themes, bleibt kontrastreich lesbar und aktualisiert sich auch bei einem Themewechsel.

## 1.13 Beta - 2026-07-29

### Added

- Die Discover-Aktionen zeigen nun ein Download-Symbol beziehungsweise ein Bibliothekssymbol passend zum aktuellen Zustand.

### Fixed

- Doom-1-IWADs verwenden jetzt exakt das vorhandene Motiv `DoomLauncher/TileImages/doom.png` statt des zuvor extrahierten Ultimate-Doom-TITLEPICs.
- Hauptspiel-IWADs verwenden für Übersicht und Detailansicht bewusst ihre kuratierten `TileImages`, auch wenn eine ältere TITLEPIC-Zuordnung in der Datenbank vorhanden ist.

## 1.12 Beta - 2026-07-29

### Added

- Bereits vorhandene `/idgames`-Einträge bieten in „Entdecken“ jetzt die Aktion „In Bibliothek öffnen“ und springen direkt zum markierten Mod.
- Die Launcher-Definitionen zeigen eindeutige Scan- und Löschsymbole an den Source-Port- und IWAD-Aktionen.
- Die Achievement-Zusammenfassung enthält zusätzliche Kennzahlen für gesammelte Items und gefundene Geheimnisse.

### Changed

- Die sichtbare Oberfläche verwendet durchgängig den fachlich korrekten Begriff „IWAD“ statt „GameWad“. Der bestehende physische Ordnername `GameWads` bleibt zur portablen Abwärtskompatibilität unverändert.
- `/idgames`-Downloads werden primär über ihre persistierte `/idgames`-ID erkannt; der Dateiname dient nur noch als Rückfall.
- Erfolgsdialoge verwenden eine eindeutige „OK“-Aktion statt „Abbrechen“.

### Fixed

- Doom-1-, Shareware- und Ultimate-Doom-Einträge fallen nicht mehr fälschlich auf das Doom-2-Artwork zurück.

## 1.11 Beta - 2026-07-29

### Added

- Das Kontextmenü von Mods enthält jetzt die Aktion „Mod löschen“.
- Beim Löschen von Mods, IWADs und Sourceports kann separat gewählt werden, ob die zugehörigen physischen Dateien dauerhaft mitgelöscht werden sollen.
- Sicherheitsprüfungen verhindern das Löschen gemeinsam verwendeter IWAD-Archive, gemeinsam verwendeter Source-Port-Verzeichnisse und unzulässiger Verzeichnisziele.

### Fixed

- Ein bekannter IWAD-Hash wird beim ersten Scan nicht mehr voreilig übersprungen, wenn die IWAD inzwischen in ein anderes Archiv verschoben wurde. Definition und Archivpfad werden nun in demselben Scan aktualisiert.
- Das Löschen eines Mods bereinigt jetzt auch Metadaten, Statistiken, Sammlungszuordnungen, Profile und verwaltete Medienreferenzen konsistent.

## 1.10 Beta - 2026-07-29

### Added

- Source-Port- und IWAD-Definitionen können direkt in den Launcher-Definitionen gelöscht werden.
- Vor dem Löschen erscheint eine Bestätigung; verknüpfte Mods werden auf automatische Auswahl zurückgesetzt, während Dateien auf dem Datenträger unangetastet bleiben.

### Changed

- Erneute Scans von `GameWads` und `Sourceports` gleichen den Datenbestand jetzt vollständig mit den verwalteten Definitionen ab.
- Definitionen fehlender IWAD-Dateien, nicht mehr enthaltener IWADs und fehlender Source-Port-Executables werden entfernt und namentlich im Scan-Ergebnis ausgewiesen.
- Externe, manuell angelegte Definitionen außerhalb der portablen Ordner bleiben von der automatischen Bereinigung ausgeschlossen.

### Fixed

- Die portable WinUI-Ausgabe enthält die .NET-10-x64-Runtime und das Windows App SDK nun vollständig selbst. Eine systemweite .NET-Installation ist zum Start nicht mehr erforderlich.
- Veraltete `resources.pri`-Dateien aus früheren frameworkabhängigen Deployments werden nicht mehr in der Testausgabe weitergeführt; die WinUI-Theme-Ressourcen werden dadurch wieder korrekt aufgelöst.

## 1.9 Beta

- Neue geführte Ersteinrichtung mit getrennten Schritten für IWADs, Sourceports und Mods.
- Automatischer GameWads-Scan erkennt IWADs in WAD-, ZIP-, 7Z- und RAR-Dateien, gleicht Versionen mit dem Hash-Katalog ab und legt vollständige IWAD-Definitionen an.
- Automatischer Sourceports-Scan erkennt die Haupt-EXE je Unterverzeichnis und übernimmt portablen Pfad, Programmversion sowie Screenshot- und Statistikfähigkeiten.
- Automatischer Mods-Scan importiert unterstützte Archive rekursiv, liest Mapnamen aus und übernimmt vorhandene TITLEPIC-Artworks.
- Launcher-Definitionen bieten neue Schaltflächen, um GameWads und Sourceports jederzeit erneut zu scannen.
- Portable Bibliotheksstruktur vereinheitlicht: Modreferenzen werden unter `Data\GameFiles\Mods`, IWAD-Archive unter `Data\GameFiles\GameWads` geführt.
- Bestehende Datenbankreferenzen und verwaltete Dateien werden beim Start sicher auf die neue Unterordnerstruktur migriert.
- Klassische DoomLauncher-Migration sortiert alte, direkt unter GameFiles gespeicherte Mods automatisch in den neuen Mods-Unterordner ein.
- Eine leere portable Datenbankvorlage ermöglicht die Ersteinrichtung ohne vorhandene hobomaster-Installation; die Reset-Instanz erzeugt sie beim ersten Start automatisch.
- Einrichtungshinweise für die erwartete Ordnerstruktur in Englisch, Deutsch, Französisch und Spanisch ergänzt.

All notable changes to the WinUI 3 rebuild are documented here.

## 1.8 Beta - 2026-07-29

### Added

- Added portable IWAD version detection using an MD5-and-file-size catalog. Direct WAD files and WADs inside ZIP, PK3, PK7, 7z and RAR containers can be matched; detected version, hash, size and catalog origin are persisted separately from the classic database schema.
- Added IWAD version display in Launcher Definitions, including an editable value, manual re-detection and a clear known/unknown hash result.
- Added source-port version labels to Settings, the library-entry editor and native launch-option selectors.
- Added safe database repair to the command-line-only Debug page alongside integrity checking and the existing achievement notification/sound test.

### Changed

- Home showcase navigation now resets the library to the complete unfiltered view, selects the clicked mod in both grid and list mode, and scrolls it into view.
- Database health tools moved from regular Settings into Debug mode.
- Source ports now always use the standard `-file` argument; the redundant editable field was removed.
- Removed the optional screenshot command-line argument. Screenshot capture now relies on automatic known locations and explicit manually monitored directories.
- Screenshot- and statistics-dependent fields are hidden whenever the selected capability is marked unsupported.
- Clarified that additional screenshot and savegame directories are optional manually configured monitoring paths.
- Portable CMD launchers now detach the WinUI process and terminate immediately instead of keeping a console window open.
- Replaced the remaining legacy purple/system-accent fallback with `#3E95BE`.
- Advanced the application version to `1.8 Beta`.

### Fixed

- Restored the localized Debug navigation label and all Debug-page control labels.
- Debug mode now exposes usable diagnostics, safe database maintenance and an isolated visual/audio achievement test.

## 1.7 Beta - 2026-07-29

### Added

- Added persistent source-port capabilities for screenshot support, monitored directories, image formats, optional `{path}` capture arguments, statistics adapters, save-game directories and save-game formats.
- Added automatic executable product/file-version detection when selecting a source-port EXE, while retaining editable and empty version values.
- Added a live capability summary and structural configuration test to Launcher Definitions.
- Added persistent achievement-unlock notifications with an in-app success banner, a simple WinUI sound and an unseen-count badge in the sidebar.
- Added a command-line-only Debug section with runtime information, database checking, source-port capability inspection, library refresh and achievement notification testing.
- Added `Start-DoomLauncher-WinUI-Debug.cmd` for portable test installations.

### Changed

- Screenshot and statistics capture now follow the selected source port’s declared capabilities instead of implying identical support for every engine.
- Existing ZDoom-family definitions are migrated automatically to the ZDoom-compatible `.zds`/JSON statistics adapter.
- Advanced the application version to `1.7 Beta`.

### Fixed

- Ports declared without screenshot or statistics support no longer run irrelevant capture or save-game scans.
- Achievement notifications are seeded silently for existing progress, preventing an upgrade from replaying every previously completed achievement.

## 1.6 Beta - 2026-07-29

### Changed

- Discover now enriches incomplete latest-file results through the official `/idgames` detail endpoint, with bounded concurrency and an in-memory detail cache.
- Each main tab now presents a localized, context-specific summary for Home, Library, Discover, Favorites, Recently Played, Latest, Collections and Achievements.
- Download actions in Discover cards are aligned consistently at the bottom.
- Legacy WinUI system-accent fallbacks now resolve to `#215E8E`; the former purple-gray fallback is no longer used.
- Advanced the application version to `1.6 Beta`.

### Fixed

- Date and Rating values in Discover no longer remain blank when the latest-files response only contains abbreviated records.
- Library list selection and hover backgrounds now align flush with the table header instead of retaining the default rounded item inset.
- Dialog title areas now use the native Windows caption-drag gesture across Settings, Launcher Definitions and other application dialogs.

## 1.5 Beta - 2026-07-28

### Added

- Added map and difficulty selection to native launch options. Map names are extracted from WAD, PK3, PK7, ZIP, 7z and RAR content, including nested ZIP/PK3 archives, with a one-time conservative metadata backfill that preserves richer existing map data.
- Added achievement tiers for playtime, completed mods, defeated enemies, collected items, `/idgames` downloads, library size, original IWAD launches, imported collections, favorites, themes and difficulty settings.
- Added persistent counters for tested themes, original IWAD launches and imported collections.
- Added safe collection deletion with an explicit warning. Deleting a collection removes only its assignments; mods and files remain intact.
- Added labeled Date and Rating metadata to Discover entries.
- Added drag-to-move support to application dialogs.

### Changed

- Redesigned Achievements with compact summary cards, grouped milestone sections, fully wrapped descriptions and responsive IWAD statistic cards.
- Collection tile view now uses the same accordion model as list view and lays out tiles in a wrapped grid without horizontal scrolling.
- The collection toolbar now toggles between “Collapse all” and “Open all”.
- Moved the `/idgames` metadata action into the top-right title area of the library-entry editor.
- Replaced ambiguous package import/export glyphs with labeled icon actions.
- Reworked the Settings theme selector to use a consistent native ComboBox without an overlay.
- Renamed sidebar statistics to Mods, Maps, Played mods and Unplayed mods in all supported languages.
- Advanced the application version to `1.5 Beta`.

### Fixed

- Existing members of the legacy `Finished` collection are migrated to the native finished state and the duplicate collection is removed.
- Collection deletion also cleans every affected tag mapping and saved library-filter reference.
- Achievement descriptions and wide IWAD statistics no longer clip at the right edge.

## 1.4 Beta - 2026-07-28

### Added

- Added an Achievements tab driven by play, completion and engine-session statistics.
- Added native GZDoom/UZDoom-family save-game statistic capture for maps, kills, secrets, items, level time and skill.
- Added played, unplayed and finished totals plus entries and maps grouped by IWAD.
- Added database health checks for SQLite integrity, orphaned relations and missing managed files, with backup-first safe repair.
- Added portable `.dl667pack` export and import for multiple mods or complete collections, including archives, metadata, `/idgames` links, artwork, screenshots, finished state and collection assignments.
- Added a one-click action to collapse every collection accordion.
- Added finished/total progress indicators and explanatory tooltips to collection headings.

### Changed

- Standardized all finished/success greens on `#6CCB5F`.
- Matched the Columns control height to the Sorting control across Library and Collections.
- Removed card outlines from Discover and Collections.
- Reserved scrollbar space so collection content is never covered by the vertical scrollbar.
- Expanded the library-entry editor and reserved right-side scrollbar space so media and collection controls remain fully visible.
- Advanced the application version to `1.4 Beta`.

### Fixed

- The dynamic `Finished` collection filter now appears as `Abgeschlossen` in German.
- Nested collection lists no longer render a scrollbar over collection content.
- Database repair no longer removes missing-file entries automatically; it reports them while safely repairing orphaned relations.

## 1.3 Beta - 2026-07-28

### Added

- Added title-artwork selection, screenshot upload, screenshot ordering, and screenshot-to-title promotion to the library-entry editor.
- Added the `/idgames` metadata improvement action directly to the library-entry editor.
- Added a Collections management button to the Collections toolbar.
- Added explicit HEXDD.WAD dependency guidance and native Deathkings launch handling with HEXEN.WAD as the base IWAD.
- Added media persistence APIs for assigning original artwork and maintaining an ordered screenshot gallery without generated thumbnails.

### Changed

- Unified the former “Tags and collections” wording and editor under “Collections”.
- Replaced missing `/idgames` metadata dashes with a short subtle divider.
- Reduced `/idgames` card-border contrast across every theme.
- Advanced the application version to `1.3 Beta`.

### Fixed

- Collection checkboxes now color only the checked box instead of the complete control row.
- Made expanded Collections content fully reachable inside the library-entry editor.
- Screenshot discovery now scans source-port subdirectories, configured paths, and common engine user directories recursively and ignores inaccessible paths.
- Screenshot imports now preserve a stable per-entry display order.
- Re-importing the same source screenshot no longer creates duplicate gallery entries.
- Replacing title artwork removes obsolete title-picture and derived-thumbnail records for that entry.

## 1.2 Beta - 2026-07-28

### Added

- Added an `Ultra-Kompakt` list-row density for Library and Collections.
- Added a consistent mod context menu with favorite, finished, collection, and edit actions.
- Added optional collection tags as persistent Library quick filters.
- Added an explicit Close action and inline save feedback to Launcher Definitions.

### Changed

- Launcher Definitions now save without closing; Cancel restores the selected definition.
- Removed launch profiles from the modern UI, launch flow, and native data services. Source Port and IWAD are selected directly.
- Tile artwork now uses centered 4:3 fill cropping on every side.
- TITLEPIC originals are used directly; newly imported artwork no longer creates derived thumbnails.
- Existing derived thumbnails are removed only when their intact, higher-resolution original is available.
- Advanced the application version to `1.2 Beta`.

### Fixed

- Applied green checked-state colors to collection membership and filter checkboxes.
- Kept collection-filter selections independent from the built-in Library category filters.

## 1.1 Beta - 2026-07-28

### Added

- Added normal and compact row-density settings for Library and Collections list views.
- Added persistent list-density state with backward-compatible defaults.
- Added selectable definition lists beside the Source Port, IWAD, and launch-profile editors.
- Added Windows folder/file pickers for Source Port directories and executables and for IWAD archive files.
- Added portable relative-path conversion and a visible warning when a Source Port or IWAD remains outside the launcher directory.

### Changed

- Replaced pill-shaped library filters with rectangular buttons with softly rounded corners.
- Made list titles use the same font size as the remaining columns while retaining their white semibold emphasis.
- Disabled the tile-size slider while the Library list presentation is active.
- The two secondary Home showcase projects are randomized from all mods whenever Home is entered again.
- Home hero and detail media now use the original high-resolution artwork source while tiles continue using efficient thumbnails.
- Expanded launch-profile help to explain reusable engine, IWAD, map, skill, and argument combinations.
- Advanced the application version to `1.1 Beta`.

### Fixed

- Applied the saved UI language to the initial Library heading before the first section change.
- Removed duplicate TITLEPIC slides by excluding an artwork source image from the screenshot carousel when its thumbnail was derived from that image.
- Preserved portable IWAD references relative to the launcher root while remaining compatible with legacy filename-only IWAD definitions.

## 1.0 Beta - 2026-07-28

### Added

- Added a separate empty `doomlauncher.run-reset` distribution with a guarded reset command for repeatable first-start and migration testing.

### Changed

- Made the Collections table view the default presentation.
- Advanced the application version to `1.0 Beta`.

### Fixed

- Centered Collections list artwork using an explicitly centered crop brush.
- Removed residual spacing and content overflow from hidden table columns in both Library and Collections.
- Made every header and cell follow the selected column visibility, keeping headings and row values aligned for arbitrary column combinations.

## 0.9 Beta - 2026-07-28

### Added

- Added accordion-style collection headers to the Collections list view so every collection can be expanded and collapsed independently.
- Added the complete Library column set to Collections, including artwork, title, author, release date, maps, rating, download state, source port, playtime, and finished state.
- Added a separate Collections column selector that initially inherits the Library selection for existing installations and persists independently afterwards.

### Changed

- Advanced the application version to `0.9 Beta`.

## 0.8 Beta - 2026-07-28

### Added

- Added a grouped list presentation to Collections alongside the existing tile presentation, with an accessible view-mode toggle and direct navigation from every list row.

### Changed

- Removed the heuristic `Total Conversions` filter from the Library while retaining All, IWADs, Mods, and Unplayed.
- Enlarged Launcher Definitions and replaced the cramped native tab strip with three wide, non-closable Source Port, IWAD, and Launch Profile selectors.
- Reorganized Settings into a responsive two-column layout for clearer grouping of game and display options.
- Advanced the application version to `0.8 Beta`.

### Fixed

- Replaced the disabled sort item with a real localized ComboBox placeholder and widened the table-column control with an explicit Fluent list/columns icon.
- Restored theme selection and added a persistent visible label for the currently selected color scheme.
- Made Settings vertically scrollable so Theme and Language remain accessible at smaller window heights.
- Made Settings, Launcher Definitions, metadata, collection, edit, migration, and error dialogs inherit the active application theme.
- Removed hard-coded light-theme text brushes from Launcher Definitions so labels, input fields, cards, and descriptions retain readable contrast in every color scheme.

## 0.7 Beta - 2026-07-28

### Added

- Added server-side 20-entry loading through the Doomworld `/idgames` `latestfiles` endpoint and a localized `Load more` action at the list footer that grows the result set in 20-entry steps. Compact teaser data is retained in the API's newest-first order; full archive details are requested by ID only when a download actually starts.
- Added cached 20-entry paging for `/idgames` searches because the Doomworld search endpoint ignores limit and offset parameters.
- Added native TITLEPIC artwork discovery for local and downloaded ZIP, PK3, PK7, and WAD files, including classic Doom palette-lump decoding and 4:3 thumbnail generation.
- Added TITLEPIC extraction to both new `/idgames` downloads and metadata improvement of existing library entries.
- Added database integration coverage for persistent `/idgames` IDs, TITLEPIC files, derived thumbnails, entry totals, and map-count auditing.

### Changed

- Reworked Launcher Definitions into separate Source Port, IWAD, and Launch Profile tabs with explanatory text and clearly grouped definition, path, argument, and assignment fields.
- Added a horizontal visual divider beside the localized `Mods sorted by game` Home heading.
- Changed the Light theme accent color to `#3A90BC`.
- Advanced the application version to `0.7 Beta`.

### Fixed

- Added a localized `Sorting` placeholder to the library sort selector.
- Replaced the empty table-column dropdown content with a visible list/columns glyph.
- Preserved the existing persistent `/idgames` source mapping for downloads and metadata-only matches.

## 0.6 Beta - 2026-07-28

### Added

- Added Doomworld, ZDoom, and UZDoom color themes using their requested background and accent colors.
- Added a configurable Home rail limit from 1 to 20 entries, defaulting to 10.
- Added localized library statistics to the sidebar for total entries, total maps, and played hours.
- Added a localized `Mods sorted by game` section on Home.
- Added an `/idgames` metadata improvement workflow for existing mods that searches likely matches and updates title, author, description, release date, and rating without replacing local user state.

### Changed

- Removed the System theme and made Dark the fallback for installations that previously selected it.
- Removed the version label from the navigation pane while retaining `0.6 Beta` in the application title bar and executable metadata.
- Limited IWAD-specific Home rails to games whose IWAD has actually been configured.
- Made finished entries 50% transparent in list, grid, and Home showcase views.
- Replaced the post-settings label `Game session` with the more accurate localized `Status`.
- Changed the library view control to show the active list or grid icon without a colored button background.

### Fixed

- Changed the finished-state checkbox accent from purple to green.
- Fixed Settings navigation state so the dialog can be opened again immediately after closing it.
- Centered featured Home artwork both horizontally and vertically in responsive layouts.

## 0.5 Beta - 2026-07-28

### Changed

- Changed headline typography to the official Titillium Web SemiBold font at weight 600.
- Made the list layout the default library view.
- Made every sortable list column header toggle ascending and descending order and added a visible direction indicator.
- Standardized artwork, list thumbnails, and detail media to a cropped 4:3 presentation.
- Centered 4:3 artwork cropping in tiles and the detail media slider.
- Centered the cropped 4:3 thumbnails in every list row using an explicitly aligned image brush.
- Replaced the previous application branding with the supplied Doom Launcher 667 logo across the window title, navigation pane, executable, taskbar, and packaged Windows assets.
- Renamed the Downloads navigation item to Latest in all four languages.
- Made the Realm667 navigation pane darker while retaining its blue and teal accents.
- Made Recently Played strictly chronological, with the most recently played entry first.
- Made Latest sort the classic download history and new `/idgames` imports by newest download first.
- Changed settings and list refreshes to avoid reentrant incremental-collection updates.
- Changed the navigation brand title to `DOOM LAUNCHER 667`.
- Reworked Home into a Steam/GOG-inspired showcase with one large featured game, two supporting spotlights, and the existing recommendation rails.
- Moved favorite state from the tile metadata line to a teal star badge beside the finished badge on the artwork.
- Changed selected filters, view controls, navigation indicators, list indicators, and sliders from the Windows purple accent to `#28A1A0`.
- Changed the Discover search placeholder to `/idgames search` (localized in all supported languages).
- Decoupled the classic executable directory from its database working directory so the legacy launcher can live in a dedicated `Legacy` folder.
- Reorganized the test runtime into `Data`, `Legacy`, `Backups`, and `UserData` while keeping the database and launch scripts discoverable at the root.
- Renamed the application and title bar to `Doom Launcher 667` and exposed the `0.5 Beta` version in the title area and navigation pane.
- Replaced the transitional classic-launcher bridge with a native WinUI launch pipeline.
- Synchronized horizontal scrolling between list headers and rows so both remain aligned.
- Replaced the XAML splash host with a per-pixel-alpha layered splash window for a genuinely transparent background.
- Updated the embedded SQLite native library to the non-vulnerable 2.1.12 maintenance release.

### Added

- Added a borderless centered startup splash using `gfx/logo_alpha_cropped.png`.
- Added true transparent splash composition and a subtle indeterminate loading bar.
- Added a multi-resolution Windows executable icon generated from `gfx/logo_alpha_small_cropped.png`.
- Added the selectable `Finished` list column with a manual checkbox per library entry.
- Added a database-backed finished state, a detail action to toggle it, and a green check badge on finished tiles.
- Added detail-view media navigation with previous/next arrows and a position indicator.
- Added legacy screenshot discovery through `Files` entries with `FileTypeID = 1`.
- Added an `Import screenshots created while playing` setting so the classic GZDoom/UZDoom capture workflow remains available.
- Added native collection management backed by the existing `Tags` and `TagMapping` tables, including creating collections and assigning entries.
- Added real tag-grouped collection rows and made tag assignments editable directly in Edit Entry.
- Added a tile-based Home dashboard with random unplayed mods, newest releases, favorites, and IWAD-specific recommendations.
- Added a live Doomworld `/idgames` Discover catalog with title search, metadata, progress reporting, download, native import, and source tracking.
- Added a tile-size slider to Home and the tile library view.
- Added sortable Author, Release Date, Maps, Rating, Downloaded, Source Port, and Finished fields.
- Added localized labels for the new functionality in English, German, French, and Spanish.
- Added integration coverage for database integrity, finished state, collections, and `/idgames` imports.
- Added native source-port, IWAD, and launch-profile definition management.
- Added native ZIP, 7z, and RAR extraction plus source-port argument construction.
- Added native LastPlayed/playtime updates and post-session GZDoom, UZDoom, and VKDoom screenshot discovery/import.
- Added a first-start and on-demand migration workflow that copies an existing database and its referenced managed files, rewrites portable paths, creates backups, and verifies SQLite integrity.
- Added integration coverage for multi-tab normalization, launcher definitions, a real native process session, screenshot import, and complete migration.

### Fixed

- Fixed the crash when saving settings and ensured both native and WinUI preferences are persisted.
- Fixed the crash when changing the library sort order.
- Fixed crashes when opening Home, Discover, Favorites, Recently Played, Collections, and Downloads.
- Fixed crashes when selecting IWAD, Mod, and Total Conversion filters.
- Fixed the crash when typing in the header search field.
- Preserved favorite, finished, theme, language, and visible-column state when another preference is saved.
- Fixed clipped titles in the tile view by reserving a stable two-line text area.
- Corrected the German label `Unbespielt` to `Ungespielt`.
- Fixed square hover backgrounds around rounded tiles by using a rounded custom item-container template for every tile grid.
- Fixed the Home scrollbar overlapping the tile-size control by reserving right-side scroll clearance.
- Fixed disappearing or malformed edit text by normalizing database tabs and control characters on read and write while preserving description paragraphs.
- Fixed new local and `/idgames` imports so every run of one or more tab characters becomes exactly one space.
- Fixed purple Discover/download actions by explicitly defining normal, hover, and pressed teal accent-button resources.
