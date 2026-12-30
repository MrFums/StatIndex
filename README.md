# Stat Index

Puts the stats you keep opening items to check right on the item. Pen and damage on ammo, armour class, what map a key is for, what a med fixes and so on.

It shows on the item itself and in front of its name, so you'll see it in your stash, at traders and on the flea.

![Same stash without and with the mod](examples/before-after-stash.webp)

*Same stash without and with the mod.*

## What it shows

- **Ammo:** pen and damage. Ammo packs show it for the rounds inside
- **Armour:** the class, plus what plates are in it. `Lv6/6` is front and back, a `-` means the slot is empty
- **Rigs, bags and cases:** how many slots you get
- **Keys:** what map it's for
- **Attachments:** ergo and recoil
- **Scopes:** the zoom
- **Meds:** what they fix
- **Food and drink:** energy and hydration
- **Grenades:** the fuse and how many frags, or how long a smoke lasts
- **Kappa items:** get a `K` so you don't sell them by accident

![Ammo packs, meds, food, grenades and scopes](examples/supplies.webp)

![Names on the flea](examples/names.webp)

*What the names look like on the flea.*

![Prapor's stock](examples/trader.webp)

It can show what's loaded in your mags too, but you have to turn that on in F12. If there's a `+` then the mag has more than one type of round in it.

![Mags with it off and on](examples/loaded-magazines.webp)

If you want prices on your items as well, get [Price Index](https://github.com/MrFums/PriceIndex). I made sure they don't overlap.

![With Price Index](examples/price-index.webp)

*Both mods on.*

## What the letters mean

Keys use a short code for the map. `CST` is Customs, `SHR` is Shoreline, `INT` is Interchange, `STR` is Streets, you'll get the rest. If a key works on two maps you'll see both, like `INT/STR`.

- `CASE` opens an item, not a door
- `QUEST` doesn't open anything, but a quest needs it
- `NO USE` isn't used for anything

The key list is from the actual locks in the game's maps, one list for SPT 5.0 and one for 4.1. It also checks the locks on whatever map you load into, so keys for modded maps get picked up once you've been there. On 4.1 that goes for map backports too, and if you've got a map version picker then each version of a map keeps its own keys.

Meds:

- `LB` light bleed
- `HB` heavy bleed
- `FRAC` fracture
- `LIMB` blacked limb
- `PAIN` painkiller
- `TOX` toxin

## Install

Extract the zip into your SPT folder. It's client only, so nothing goes on the server. If you play with Fika then anyone who wants to see it needs to install it.

To update, just extract the new one over the top.

There's a zip for SPT 5.0 and one for SPT 4.1, so grab the one for your version.

## Settings

Press F12 and look for Fums-StatIndex. You can turn off anything you don't want, on the item, in the name or both.

You can also:

- Change how pen and damage are written, e.g. `[P:53 D:42]` or `[53/42]`
- Move the text to the bottom left corner, or to the right side under the item's name
- Change the text size, the colour and how dark the background is
- Turn it off for flea offers or traders

## Build

It's one codebase for both versions of SPT. This builds both and puts the zips in `dist\5.0` and `dist\4.1`:

```powershell
.\build.ps1
```

Put your SPT 5.0 folder in `spt-path.txt` and your SPT 4.1 folder in `spt41-path.txt` first. If you only want one, do `.\build.ps1 -Spt 4.1 -SPTPath D:\SPT`.

You need the .NET 10 SDK, and the SPT 5.0 folder has to have been started once.

In the code, `#if SPT5` is for 5.0 and `#else` is 4.1. Files ending in `.Spt5.cs` or `.Spt41.cs` are only in that build.

## Issues

Post in my thread "fums mods" in mods-development on the SPT Pub Discord ([link](https://discord.com/channels/875684761291599922/1562201063535415536)), or on [GitHub](https://github.com/MrFums/StatIndex/issues).
