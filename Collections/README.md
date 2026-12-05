# Discover collections

Doom Launcher 667 checks this directory on the `main` branch at startup. The refresh button in Discover repeats the check. Adding a file publishes a collection. Editing a file updates the existing collection on the next successful check. Downloads start when the player chooses to import.

Each UTF-8 JSON file describes one collection. Use a permanent lowercase filename such as `cacowards-2004.json`. Its `Id` must match the filename without the extension. Keep the display `Name` stable so later imports use the same local collection. The 22 Cacowards manifests also ship with the launcher for first use offline. Subsequent offline sessions use the last valid catalog.

Use [the 2004 collection](cacowards-2004.json) as an example. Each entry supplies a title, an author and a reference to a complete original ZIP in /idgames.

| Reference field | Value |
| --- | --- |
| `Id` | Numeric /idgames archive ID |
| `ArchivePath` | Case-sensitive path relative to the /idgames mirror root |
| `Sha256` | Lowercase SHA-256 of the entire ZIP |
| `Size` | ZIP length in bytes |
| `Crc32` | Unsigned decimal CRC-32 of the entire ZIP |

Verify these fields against a downloaded original before publishing. Use each archive ID and filename once within a collection. An archive can belong to several collections. Keep the reference identical wherever it appears. Include only public catalog data and collection artwork.

The optional `Cover` object links a collection image. Its `Path` is relative to this directory, for example `covers/cacowards-2004.jpg`. Use the collection ID as the filename, with a lowercase `.jpg` or `.png` extension. Set `Sha256` to the SHA-256 of the entire image. When replacing a cover, update the image and checksum in the same commit. Discover shows the verified cover and includes it when importing the collection. All 22 Cacowards covers ship with the launcher for offline use.

A failed directory read or an invalid revision keeps the last valid catalog available. Updating a catalog does not remove previously imported mods from a player's library.
