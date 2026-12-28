# Packrat

A Vintage Story mod that opens every storage container around you in a single dialog,
so you can search, sort and shift-click across all of them at once instead of one
chest at a time.

## For Players

### Opening the browser

Press **R** (rebindable under Controls → "[PackRat] Open All Containers") and every
container you can reach opens in one Storage Browser window. Press it again to close.

What counts as "reachable" depends on where you are standing:

- **Inside an enclosed room**, every container in the room opens, even if a pillar or
  a wall corner is between you and it.
- **Out in the open**, containers within 5 blocks open, as long as you can actually
  see them. `.packrat range 12` reaches further, up to 30 blocks.

In either case, containers sealed inside a room you are not standing in are left
alone, even if you can see and reach them through a doorway. A room's storage
belongs to whoever is in the room.

Containers locked against you by block reinforcement are skipped, and so are containers
in a land claim you have no permission to use.

The browser has a search box and a sort dropdown (alphabetical, by category, by
material, or by spoilage - soonest to spoil first), and shows which slots belong to which container.

### Quick stack

The **Quick stack** button puts away what you are carrying: every stackable item in your
bags and hotbar goes to a container in the window that **already holds that item**. It tops
up partial stacks first, then uses free slots in the same container. Items nothing holds
stay with you, as does whatever does not fit. Where several containers hold the item, the
insert priority rules below pick between them.

To keep what is on your hotbar out of it, use `.packrat quickstackhotbar off`.

### Insert priority

Shift-clicking an item into the browser sends it to whichever container suits it best.
By default that means:

1. A container that **already holds that item** wins - your stack gets topped up rather
   than scattered into a new container.
2. Failing that, a container that **already has free space** wins.
3. A **wholly-empty crate is the last resort**, because putting anything into an empty
   crate locks that whole crate to a single item type.
4. **Perishable food** overrides all of the above and goes to whichever container
   preserves it best - a cellar, a storage vessel, an ice box. This accounts both for how
   cool the spot is and for containers that slow spoilage on their own, so a storage
   vessel beats a plain chest standing right next to it.

If you want a different order between container types, set one:

```
.packrat priority set trunk,chest,crate
```

Highest priority first. Types you do not list rank below every type you do list.

Priority only decides between **equally good** targets. It never overrides rule 1 or
rule 4 above: if a crate already holds your nails, the nails go in that crate even when
trunks are top of your list, and cheese still goes in the cellar. Priority decides where
things land when nothing already holds them - which container gets claimed for a new
item type, and which empty container gets used first.

### Finding the right type names

The names are block codes, and they are not always what you would guess - a Basket is
`stationarybasket`, and a Trunk is `trunk` rather than a kind of `chest`. To see the
correct token for everything around you:

```
.packrat priority types
```

```
Container types in reach:
  chest - "Chest" x4
  crate - "Crate" x7 [priority 3]
  stationarybasket - "Basket" x1
  trunk - "Trunk" x2 [priority 1]
Use the token on the left with '.packrat priority set'.
```

### Commands

| Command | What it does |
| --- | --- |
| `.packrat priority` | Show the current priority list |
| `.packrat priority set <types>` | Set the order, highest first, comma or space separated |
| `.packrat priority reset` | Clear the list and go back to defaults |
| `.packrat priority types` | List the container types in reach and their tokens |
| `.packrat range [blocks]` | Show or set how far away containers open when you are not in an enclosed room (1 to 30, default 5) |
| `.packrat quickstackhotbar [on\|off]` | Show or set whether quick stack takes from your hotbar |
| `.packratdebug` | Toggle debug logging |

These settings are per-player and saved in `ModConfig/packrat-client.json` in your
Vintage Story data folder.

### On servers

Packrat must be installed on the server as well as the client. This is not optional
for the priority feature: when you shift-click, the game does not tell the server where
the items went - it tells the server only which slot you clicked, and the server works
out the destination itself. Your priority list is sent to the server so that both sides
reach the same answer.

### Compatible storage mods

Packrat picks up containers from Containers Bundle, Better Crates, QP's Storage Controller
(the containers it is linked to) and Primitive Survival's tree hollows, alongside all the
vanilla ones. Sortable Storage's button stays on the chest windows you open by hand.

**MoreInventorys** racks, cabinets, drawers, closed crates, baskets and clothing racks open
too. A rack shows what is inside the chests mounted on it, not the chests themselves. This
is built on HeroSpoompls' *Packrat + MoreInventorys Compat*, now part of Packrat with the
author's permission. **Remove that mod if you have it** - while it is installed, Packrat
leaves MoreInventorys to it. Your outdoor range and quick stack hotbar settings come across
the first time you play without it. Its sort buttons, its quick stack buttons outside
Packrat's own window and its Config Lib screen were not carried over, and quick stack no
longer moves items along to keep an overflowing stack next to its match.

With a MoreInventorys window already open, **R** closes that window. Press it again for the
browser.

The chests, trunks, crates and cabinets from **Eternal Seraph: Chests** open as well, and so
do **Advanced Chests**' filter, infinity, shared and sorting chests and its coffin. Eternal
Seraph's safe and Advanced Chests' void chest are deliberately left out.

A container carrying a **Chisel it Everywhere** overlay opens too, including one set into
a wall. That mod makes the block it carves over seal the room the way a wall does, which
used to take the container out of the room as far as Packrat was concerned and leave it
out of the browser.

## Upgrading from 1.1.x

**Empty crates are no longer the preferred shift-click target.** Previously an empty
crate outranked any container that merely had free space, and ranked level with a
container that already held the item - so shift-clicking could claim a fresh crate for a
single stack while a trunk sat there with room, and which one you got could depend on
the order the containers happened to open in. Now an empty crate ranks last, and items
go to containers with existing stacks or existing space first.

If you preferred the old behavior - crates first, always - you can ask for it explicitly:

```
.packrat priority set crate
```

Shift-clicking also now prefers open containers over your own backpack more consistently
than before, where the two used to score equally and the winner depended on the order
things were opened in.

## Building

```bash
./build.sh
```

The built mod lands in the `Releases` directory.

## Testing

`tests/` holds an in-game suite that runs against a real, running Vintage Story
world via [vstestkit](../vstestkit):

```bash
cd ../vstestkit

# the seams, headless
bash scripts/run.sh ../Packrat/tests --mod ../Packrat/Packrat

# plus the other authors' mods Packrat claims to work with, and both game sides
bash ../Packrat/tests/fixtures/fetch.sh
bash scripts/run.sh ../Packrat/tests --mod ../Packrat/Packrat \
     --mods $PWD/../Packrat/tests/fixtures/Mods --client

# every supported container again, with the server in a process of its own
bash scripts/run.sh ../Packrat/tests --mod ../Packrat/Packrat \
     --mods $PWD/../Packrat/tests/fixtures/Mods --multiplayer --filter RoundTrips
```

**Why bother, when the mod compiles.** Almost none of Packrat's risk is in its
own logic — it is in the seams where it reaches into the game and into other
mods by name, every one of which compiles perfectly once the target has moved:

- Four Harmony patches on an **overload of `InventoryBase.GetBestSuitedSlot`
  selected by argument types**. Add a parameter upstream and the attribute
  matches nothing; shift-click routing silently reverts to vanilla.
- `OnReceivedServerPacket` intercepted **by name and `(int, byte[])`
  signature**, and `OnPlayerRightClick` invoked reflectively.
- **Mod container types resolved from string type names.** These are
  *designed* to fail quietly — Packrat must not hard-depend on optional
  mods — so a renamed type does not break anything, it just stops being
  supported, and the only sign is a missing line in a log nobody reads.

| suite | asserts |
|---|---|
| `PackratIntegration` | the patch targets still exist, all four patches attach, each exactly once, and chests and crates are still the block entity types the scan registry keys on |
| `PackratModCompat` | each supported mod's container type resolves *and* lands in Packrat's scan registry, checked against the real mods rather than a string comparison |
| `PackratModRoundTrips` | every container block of every supported mod, in the browser: it opens without its own window, shows the right slots, and an item shift-clicks out and back in with server and client agreeing. Needs `--client` or `--multiplayer`, and the mods |
| `PackratInsertPriority` | where a shift-click lands — existing stack beats empty, an empty crate ranks last, a mismatched crate is refused outright, block containers outrank a positionless inventory, and no two containers ever score exactly equal |
| `PackratRooms` | a sealed shell registers as a room with no exits, a container in one preserves food better, and the perish bonus matches the normalised curve exactly |
| `PackratBrowserLifecycle` | a closed browser is released rather than kept loaded for the session, and one still open when the world is left is dropped without closing — the disconnect crash in issue #6. Needs `--client`, bar the sorted-view check |
| `PackratDiscovery` | which containers the hotkey opens — in-room, range-limited outdoors, non-storage block entities excluded, and a container sealed in a closet left to that closet. Needs `--client` |
| `PackratQuickStack` | quick stack tops up, spills into the same container and leaves the rest; the server ignores containers the player has not opened; a sorted grid follows a reorder; nothing in someone else's claim opens (#8). Needs `--client` |
| `PackratMoreInventorys` | every MoreInventorys container type resolves, scores on the vanilla scale, and works through the browser; the hotkey closes one of its windows before opening the browser; `prmicompat`'s settings are taken over once and saved; Packrat stands down beside it. Needs `--client` and the mod, and one test needs `prmicompat` too |
| `PackratRuinContainers` | stocked collapsed chests, trunks and aged baskets are found and open through the browser, still refusing insertion; empty ones are skipped while an empty ordinary chest is not, and an emptied collapsed chest still crumbles when the browser closes; loot vessels have no inventory. Needs `--client` |
| `PackratChiselOverlay` | a container carrying a Chisel it Everywhere overlay is still found — standing in the room, set into its wall, and out in the open — while one sealed in a closet or bricked into rock stays shut. Needs `--client` and the mod |

`retrieveOnly` on a ruin container stops items going in, not coming out —
vanilla opens a stocked one on a right-click, so the browser opening it is
parity ([#1](https://github.com/dizzyd/packrat/issues/1)). Empty ones are
skipped because vanilla turns an emptied collapsed chest into rubble when it
closes.

The priority and room suites assert on the **weight** `GetBestSuitedSlot` returns
rather than on where an item visibly ends up, because that is where the rules
actually live — the README states them in words, the mod expresses them as
arithmetic on that weight. It is also exact, and does not depend on the order
containers happened to open in.

Two of those are worth knowing about if you change the weighting:

- **No two containers may ever tie.** A shift-click's destination is never
  transmitted — the packet carries only the source slot — so the server re-derives
  it by running the same weighting. A tie resolves to whichever inventory was
  opened last, an order the two sides do not reliably share, so a tie lets client
  and server pick different containers and the items snap back on the next sync.
- **The perish bonus is pinned to its formula, not just its direction.** It used
  to be `Math.Max(0f, (1f - rate) * 10f)`, which hands every rate at or above 1.0
  the same zero — so in a warm spot the preference silently did nothing. A test
  that only checks "the cellar wins" cannot tell the two formulas apart; one that
  reproduces the curve can.

The mod suites need the mods `tests/fixtures/fetch.sh` downloads. A test whose mod is
not loaded is reported as skipped, so a run with all of `tests/fixtures/Mods` skips only the
one test that needs `prmicompat`.
The versions are pinned; when one of those mods updates, bump it there and run again.

`fetch.sh` also gets `prmicompat`, the mod the MoreInventorys support came from, into a
folder of its own. Packrat stands down when it is installed, so run it with
MoreInventorys alone rather than with the rest.

`PatchesAreRegisteredExactlyOnce` is `[RequiresClient]` on purpose. `Start()`
runs once per side and in singleplayer both sides resolve the same assembly, so
a bare `PatchAll()` there registers everything twice — headless has one side and
cannot tell the difference. Packrat guards this with `Harmony.HasAnyPatches`;
the test pins that guard.

## Installation

Copy the `.zip` from `Releases` into your Vintage Story `Mods` folder.
