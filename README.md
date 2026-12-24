# Stat Index

The stats you look up, on the item itself, for SPT 5.0. Ammo pen and damage, armor class, key maps and more, on
every stash cell and in front of every item name.

![The stash in SPT next to the stash with Stat Index](examples/before-after-stash.webp)

![Item names on the flea with Stat Index](examples/names.webp)

![Ammo packs, meds, food, grenades and scopes with Stat Index](examples/supplies.webp)

With [Price Index](https://github.com/MrFums/PriceIndex) running too:

![A stash with Stat Index and Price Index](examples/price-index.webp)

## Features

- Ammo: penetration and damage, `[P:38 D:52]`, on loose rounds and ammo packs. Can show on loaded magazines too (off by
  default)
- Armor: armor class, `[Lv4]`, with `+` if it takes plates; the cell shows each plate fitted, front first, `-` for an
  empty slot
- Containers: grid cells inside, `[42]`
- Keys: the map its lock is on, `[SHR]`; `[CASE]` for an item's lock, `[QUEST]` when only a quest asks for it,
  `[NO USE]` for neither. Items a map asks for at the door get that map too: Labs card `[LAB]`, Icebreaker's repair kit
  `[ICB]`
- Attachments: ergonomics and recoil change, `[E+8 R-2%]`
- Scopes: magnification, `[1-6x]` when it zooms, `[1/4x]` when it switches
- Meds: what they fix, `[LB/HB FRAC]`: light bleed, heavy bleed, fracture, blacked limb (`LIMB`), `PAIN`, toxin (`TOX`)
- Food and drink: energy and hydration, `[EN+50 HY-5]`
- Grenades: fuse and fragments, `[3.5s 90 frags]`, or how long they smoke, `[1s 90s smoke]`
- Collector: `[K]` on items Fence's Collector quest (Kappa) asks for
- Shows on the item's cell in the stash, trader stock and flea offers as a small dark tab, `P 38` above `D 52`, and in front of the name in the inspect window, trader and flea lists, and tooltips
- Turn each one on or off, for the cell and the name separately

Every key was matched to the locks on the game's own 1.3.5 maps. Locks you find while playing are added to that, so modded
maps are right once you've played them. Map names, open maps and entry items come from your server.

The Collector list comes from your own quest list, so an edited or modded server shows what it really asks for.

## Install

1. Close the game.
2. Extract the zip into your SPT folder.

Client only. In multiplayer, install it on each player's game.

## Settings

F12 > Fums-StatIndex:

- Each type: show on the stash cell, show on full names
- Ammo style: `[P:53 D:42]`, `[P53 D42]` or `[53/42]`; ammo packs on or off; loaded magazines on or off
- Cell line: where it sits (left, or right under the name), text size, colour, how dark the tab is, and whether it shows on flea offers and
  trader stock

## Build

```powershell
.\build.ps1 -SPTPath D:\SPT
```

Needs the .NET 10 SDK and an SPT 5.0 folder that has been started once.
