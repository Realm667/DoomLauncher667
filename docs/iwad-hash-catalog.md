# IWAD identities and versions

The portable catalogs are `DoomLauncher.WinUI/Assets/iwad-hashes.json` and
`iwad-identities.json`. They contain **165 distinct content fingerprints** and
all **45 ordered IWad definitions** from UZDoom **5.0.3**. The search aliases
combine its Names block with every IWADName, including square.pk3 and square1.pk3.

Checksums identify the exact edition and, where documented, its data-file version.
Renaming doom.wad cannot turn Doom Registered 1.9 into The Ultimate Doom 1.9.
MD5 and SHA-1 are historical compatibility identifiers, not security checks.
Published SHA-1-only entries also work when the owner supplies the exact file.
Known MD5 entries additionally retain their uncompressed size. All 31 previously
supported fingerprints remain present.

UZDoom's ordered MustContain rules identify editions by internal lump names,
including known standalone PWAD games. A generic MAP01 PWAD is not an IWAD.
PK3/IPK3 packages are identified from their contents or root IWADINFO. Their
contents remain intact inside a managed ZIP. Unknown hashes, generated WadSmoosh
packages and content-only matches receive no invented version number. IWADINFO
names are package metadata, not a checksum-verified release claim.

Exact matches can supply documented release dates and authors. Distinctive
multi-marker rules can supply sourced game descriptions and credits even when the
release is unknown. The game descriptions and their sources are stored in
`iwad-identities.json`. Import counts map slots in the selected IWAD payload.

Historical releases use original package checksums alongside their release records.
For Freedoom Demo 0.6.1 and 0.6.2, the dates refer to the exact binaries published
in the original SourceForge archive. The NEWS entries describe earlier dates for
the nominal versions. Delaweare 1.0.0.0 matches the developer's Macintosh image.
The developer gives June 2014, recorded as `2014-06`. The catalog and library
accept `YYYY`, `YYYY-MM`, and `YYYY-MM-DD` and display the recorded precision.
The initial registered Heretic release uses the mail-order date in id Software's
original Heretic 1.0 readme. The first US retail release of Strife uses the date
of Velocity's availability announcement preserved by DoomGate.
The French Doom II 1.8 and early Urban Brawl entries preserve the collection
dates `1995-01-16` and `2008-09-08` for their exact fingerprints. The catalog
identifies these dates as collection records.
The Blasphemer 0.1.4 fingerprint in this catalog uses the upload date of its
historical GitHub release asset, August 17, 2021. The 2012 Google Code package
with the same version number contains a different WAD.
Hacx 2.0 r61 uses the date in the developer's updated download post. The
Sybex Doom Shareware 1.25 entry records the publication year. The preserved
installer dates its matching WAD to April 21, while the disk-image catalog lists
a different publication date. The Hexen Retail Store Beta is identified as
`Beta` and dated to September 1995. The original executable's documented
build and the start of its date window fall on different days.

The Tapwave Zodiac Doom II 1.2 package contains the matching WAD and a Palm
application with a `tver` resource of `1.2`. The revised id Anthology Doom CD
ships both matching Final Doom WADs with the same revised 1.9 DOS executable.
Heretic (KEX) uses the product version `1.0.4575.0` of the original
`heretic.exe`, paired with the exact IWAD hash in the release fingerprint
table. These links are stored in each entry's `versionSource`.

The All, IWADs and Unplayed lists show version groups and identity information.
Unplayed groups contain only versions that satisfy the filter. The launch-option and definition selectors
show the same detected edition and version while retaining custom aliases and IDs.

The description shows version differences from `Assets/iwad-version-notes.json`
when the stored MD5 and file size match. The original description is preserved.
Each comparison records the SHA-1 of the reference file and identifies its
relationship to the release. A comparison can use the closest verified edition
when the direct predecessor is unavailable. Entries without a verified reference
describe the contents of the available file. Map slots include bonus and other
maps present in the file that a particular engine or menu might not expose.

Exact entries can specify a `baseVersion` alongside the numeric `version` when
the number describes the underlying data or the prerelease development line.
The launcher labels this value as the base and retains the edition and its place
in the release group. `baseVersionSource` documents the underlying reference.
Existing titles, archive references, collections and launch settings are preserved.
The same labels are used in Edit Entry. Content-recognized IWADs are excluded
from Mod metadata updates even when an old entry has not been registered as an IWAD.
Catalog metadata is loaded once per process; ordinary Mod rows do not read archives
or perform per-row database queries to show these labels. No schema change is needed.

Explicit IWAD imports use separate content-qualified names, for example
`doom_v1_666_54978d12.zip`. Existing files are never overwritten. Identical
contents reuse the existing definition. Same-name multi-IWAD packages are rejected;
extract individual payloads into separate archives first. ZIP companions are kept.
Deathkings and Strife Veteran components require a registered full base game; their
launch uses the base as -iwad and the component as -file, including renamed bases.

Recognition does not prove playability. Historical alphas/betas and 2025 Heretic /
Hexen KEX data may need different engines. UZDoom 5.0.3 changed logfile naming;
automatic map progress is withheld for that version and newer unvalidated UZDoom
versions. Launching and existing stored progress remain available. API validation
remains required for the older supported engines.

Sources (catalog entries retain individual source URLs):

- [UZDoom 5.0.3 IWAD definitions and names](https://github.com/UZDoom/UZDoom/blob/5.0.3/wadsrc_extra/static/iwadinfo.txt)
- [Doom-Utils published SHA-1 tables](https://github.com/Doom-Utils/iwad-patches/tree/471ec9be0babbb7b5dcb3aff696c2802b95955a2)
- [Libretro DOOM.dat](https://github.com/libretro/libretro-database/blob/master/dat/DOOM.dat): only primary game payloads; music, voices, resource packs and ordinary add-ons are excluded.
- [Debian Doom definitions](https://sources.debian.org/src/game-data-packager/67/data/doom.yaml/)
- [Freedoom releases](https://github.com/freedoom/freedoom/releases) and [historical IWADs](https://github.com/freedoom/historic)
- [Blasphemer releases](https://github.com/Blasphemer/blasphemer/releases)
- [Freedoom's original download archive](https://sourceforge.net/projects/freedoom/files/OldFiles/)
- [Blasphemer's original download index](https://storage.googleapis.com/google-code-archive/v2/code.google.com/blasphemer/downloads-page-1.json)
- [Chex Quest 3 archived releases](https://www.chexquest3.com/downloads/)
- [Debian Heretic definitions](https://sources.debian.org/src/game-data-packager/73/data/heretic.yaml/)
- [Original Heretic 1.0 package and readme](https://www.classicdosgames.com/files/games/raven/htic_v10.zip)
- [Velocity's Strife release announcement](https://www.gamers.org/games/strife/press_release.html)
- [HHexen historical checksum references](https://code.nephatrine.net/QuakeArchive/hhexen/src/branch/master/README)
- [UZDoom 5.0.3 logfile implementation](https://github.com/UZDoom/UZDoom/blob/5.0.3/src/common/console/c_enginecmds.cpp)

Pinned downloaded research inputs and local content crosschecks are retained only
in the development outputs directory; commercial IWADs are never distributed.
