# Expandable IWAD version groups

Status: implemented for the IWAD Library list. Grouping is enabled by default and
can be disabled with the tree toggle beside the sort selector. Its preference and
expanded edition keys are stored in portable user state; no SQLite schema change.

The IWAD context menu includes **Edit version grouping**. It sets an individual
entry to use its catalog group, join a chosen group, or appear separately. A new
group name can be entered directly. A custom group can show an optional version
label. The setting is portable and follows the concrete library entry ID.

Collapsed:

    > Doom Registered          1.9       5 versions      id Software
    > The Ultimate Doom        1.9       3 versions      id Software

Expanded (example, subject to the installed entries):

    v Doom Registered          1.9       5 versions      id Software
        1.9  latest
        1.8
        1.666
        1.2
        1.1

The version remains small and gray after the title. A chevron and version count
make older variants discoverable. Single-version games retain their ordinary row.
The collapsed header always shows the newest *verified comparable* release.

The catalog assigns verified IWADs to groups. Registered Doom and Ultimate Doom
are distinct groups, as are TNT and Plutonia. Doom II includes the requested German,
BFG, PS Network, Unity and Xbox variants. Doom Shareware contains its betas.
Plutonia, TNT, Strife: Veteran Edition and The Ultimate Doom each collect their
known variants. An entry with an unknown checksum can join a group through
the editor. Custom library titles stay attached to their concrete entries.

Release order needs a curated chronological rank per edition or verified release
dates. Doom 1.666 precedes 1.8 and 1.9. Within a group, comparable versions sort
first by that chronology. Ports and editions with separate numbering follow as
labelled variants. The collapsed row represents the newest comparable installed
version when available. Its title starts at the same horizontal position as
individual versions and standalone rows. The chevron sits in the shared gutter.

Selecting the group row selects its latest concrete release. Selecting a child
selects that exact installation. Launch, resume, saves, collections, ratings and
launch options continue to use its existing GameFileID/IWadID. No database entries
or archives are merged, renamed or deleted; saves are never transferred automatically.
Collapsing alone only changes presentation and preserves the active child in the
details pane. If an older selected child is hidden, the highlighted group also
shows 'Selected: 1.8', and the launch action names that selected version. Clicking
the group title explicitly selects the newest release; the chevron never does.

Persist expansion by group key and selection/scroll anchor by stable entry ID.
Right/Left expands/collapses; Up/Down visits visible rows; Enter selects/launches
according to the existing launcher keyboard conventions. Searching keeps a group
when one child matches, reveals matching children temporarily, and restores the
previous expansion when the query is cleared. Counts should distinguish matching
from total versions. Filtering must not silently replace the active launch target.

The implementation flattens group headers and visible children into the existing
virtualized ListView. There are no nested ListViews/Expanders containing full collections.
Verify selection, scroll/focus, keyboard, sorting/search, narrow windows, high DPI,
German labels and 11,000 entries before enabling the optional 'Group versions' view.

Numberless variants with an explicit catalog group can appear alongside ranked
releases. The variant label describes the platform or edition. The editor changes
the presentation of each IWAD and keeps its existing launch metadata and archive.
Search may be folded temporarily with the chevron, without changing stored
expansion preferences. Group roots sort by their displayed canonical title (or
selected sort field), while children remain in verified newest-first order.
