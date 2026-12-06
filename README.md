[![RimWorld 1.4](https://img.shields.io/badge/RimWorld-1.4-brightgreen.svg)](http://rimworldgame.com/) [![RimWorld 1.5](https://img.shields.io/badge/RimWorld-1.5-brightgreen.svg)](http://rimworldgame.com/) [![RimWorld 1.6](https://img.shields.io/badge/RimWorld-1.6-brightgreen.svg)](http://rimworldgame.com/) [![RimWorld 1.7](https://img.shields.io/badge/RimWorld-1.7-brightgreen.svg)](http://rimworldgame.com/) [![Build](https://github.com/ilyvion/realistic-orbital-trade/actions/workflows/build.yml/badge.svg)](https://github.com/ilyvion/realistic-orbital-trade/actions/workflows/build.yml)

Has it ever bothered you how the orbital traders can just magically teleport items right out of your stockpiles? This mod puts an end to that. With **Realistic Orbital Trade**, your pawns will now have to load up a shuttle with the goods you sold before the orbital trader gets their hands on them AND before you get your hands on the goods you bought.

The mod will guide you through all the required steps using the RimWorld quest and letter systems once you've made a trade with an orbital trader.

The mod can be added to a game at any time. Removing the mod should be fine as long as there is no active trading quest at the time. There will be a fairly large list of once-off errors when first loading such a save, however.

## Requirements

This mod requires:

- **RimWorld: Royalty** (the DLC that introduced shuttles, which this mod builds on)
- [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)
- [ilyvion's Laboratory](https://steamcommunity.com/sharedfiles/filedetails/?id=3296362231), a shared utility mod

## Features

A few highlights beyond the core shuttle-loading behavior:

- Renegotiate a trade (right-click the trade shuttle with a pawn) at any time, even after a trade agreement has already been reached. Also useful if an item you sold becomes unavailable or too damaged to be sold anymore. Sold goods keep their agreed price.
- Colonists carry several stacks of goods per trip when loading a trade shuttle instead of one, speeding up large trades considerably.
- Hire up to four haul helpers in the trade window to help load the trade shuttle. They arrive and leave with it. Arresting or killing one blacklists you until you return any prisoners and pay a fee, plus what each helper you killed or kept would cost to buy, and ends the offer for good.
- Pay silver to 'buy more time' on a shuttle's departure timer if a big trade needs longer to load than it would normally wait around for.
- Trades too heavy for one shuttle aren't a problem: a big sale is divided across several shuttles that take off together once they're all loaded, and a big purchase is delivered by shuttles arriving one after another. The trade window shows how much cargo each side of the deal adds up to.
- Genepacks and xenogerms stored in genebanks (vanilla or modded) get hauled out to the shuttle automatically.
- If your negotiator dies or otherwise becomes unavailable mid-trade, another colonist can take over so the trade can still be renegotiated.
- Optional settings for a minimum trade value, delivering bought items by drop pod instead of shuttle, and how much item wear-and-tear is tolerated.

## Mod compatibility

Mod compatibility is probably generally good, but there might be issues with mods that modify how orbital traders work or how vanilla shuttles work.

### Explicitly supported

- [Dynamic Trade Interface](https://steamcommunity.com/sharedfiles/filedetails/?id=3020706506) — A compatibility layer has been added to make DTI's custom trade window work correctly with ROT.
- [Auto Seller](https://steamcommunity.com/sharedfiles/filedetails/?id=1440321094) — A compatibility layer has been added to make Auto Seller's AI trader work correctly with ROT.
- [Bulk Load For Transporters](https://steamcommunity.com/sharedfiles/filedetails/?id=3559292908) and [Hauler's Dream](https://steamcommunity.com/sharedfiles/filedetails/?id=3742459652) — Trade shuttles are only ever loaded by ROT's own hauling, so these mods' automatic loading leaves them alone and keeps working on every other transporter and shuttle. A few of these mods' own features, such as their right-click loading orders, can still load a trade shuttle, though.
- [Social Experience from Trade](https://steamcommunity.com/sharedfiles/filedetails/?id=3400608063) — A compatibility layer has been added to defer the social experience grant until ROT knows the trade actually delivered, instead of granting it the instant the trade dialog's 'Accept' succeeds.
- [Find / Trade](https://steamcommunity.com/sharedfiles/filedetails/?id=3736861965) — A compatibility layer has been added so Find / Trade's automatic bartering with orbital traders goes through ROT's trade shuttles instead of trading instantly.

### Works with tweaks

- [Call a trader](https://steamcommunity.com/sharedfiles/filedetails/?id=2784149999) — Reported to work by another player if the 'Absolute Cost Range' values (both numbers) in the mod settings are set to zero.

### Known incompatibilities

- [Comfortable Vehicles](https://steamcommunity.com/sharedfiles/filedetails/?id=3677424409) — Lets pawns and animals riding in the shuttle consume things like food and drugs from it, which interferes with our own tracking of the shuttle's contents.

## Troubleshooting

### My colonists won't load certain items onto the shuttle

Select the shuttle first: its inspect text and Contents tab list anything that can't currently be loaded and why, and the same goods are highlighted when you renegotiate. A shuttle that's fully loaded in a sale split across several shuttles waits for the others, so check those too.

First, make sure the items you're trying to sell are in the colony's home area or in storage. The code used by shuttles to find sendable items uses the same logic as the code visiting traders use to find what they can buy from the colony, which has the same requirement. This is a vanilla behavior that I'm not particularly interested in modifying.

Items sold to a trader are protected from other colony jobs the moment the deal is struck, so colonists shouldn't automatically eat, wear, or craft with something that's already been sold before a hauler gets around to loading it. That protection doesn't apply retroactively to a trade that was already in progress when you update the mod, though, and it can't stop an item from disappearing some other way (destroyed, stolen in a raid, etc.). If a required item is no longer available, right-click the shuttle to renegotiate the trade and remove it from the deal instead of failing the trade.

Finally, make sure items are stored safely so they don't deteriorate too much. If you sold an item at 50 of its 100 hit points and it's now at 40, that's not quite the item you promised to the trader anymore, and the shuttle won't accept it. The 'item condition matching tolerance' setting (2% by default) allows a small amount of wear and tear before this becomes a problem: an item's hit points can drift by that percentage of its maximum, or by 5 hit points if that's more.

If all else fails, a 'Force loading complete' button appears on the shuttle in god mode. It sends all of the trade's shuttles off with whatever they hold, the colony keeps the rest, and the agreed payment still arrives.

### Bug reports

There's an ongoing issue where people report that this mod causes problems with other shuttles. Unfortunately, every time I test these scenarios myself, everything works fine. As such, I suspect there is another mod that is causing problems, but so far I have nothing solid to go on. Should you experience this kind of problem, help me help you by doing the following:

1. Make sure you have HugsLib or [The Log Publisher from HugsLib](https://steamcommunity.com/sharedfiles/filedetails/?id=2873415404).
2. Do whatever causes the error to show up.
3. Press Ctrl + F12, click Upload, wait until it's done, and then click Copy.
4. Paste the link into a new [GitHub issue](https://github.com/ilyvion/realistic-orbital-trade/issues), along with any additional information you have, if any.

## Translations

- [Chinese](https://steamcommunity.com/sharedfiles/filedetails/?id=3238838766) by [多事之\_](https://steamcommunity.com/profiles/76561198986560305)

Want your translation in this list? Release a translation mod (i.e. a mod with only a Languages folder, _not a copy of this entire mod + the translation_) for this mod, and notify me of its existence, and I'll add it to the list.

## Building from source

Realistic Orbital Trade is part of a family of mods that share build tooling. To build it, check out these sibling repositories alongside this one (i.e. `../ilyvion.Laboratory` and `../rimworld-utils` relative to this repo):

- [`ilyvion.Laboratory`](https://github.com/ilyvion/ilyvion-laboratory) — shared library dependency.
- [`rimworld-utils`](https://github.com/ilyvion/rimworld-utils) — shared MSBuild props/targets and build scripts.

The test projects are only built in the Debug configuration, and additionally need [`SmashPhil-DevTools`](https://github.com/ilyvion/SmashPhil-DevTools) checked out at `../Third-Party/DevTools`.

Then build with the .NET SDK (targets `net481` for RimWorld 1.4 through 1.6, `net10.0` for RimWorld 1.7):

```sh
dotnet build --configuration Release --property RimWorldVersion=1.7 RealisticOrbitalTrade.sln
```

Or use `.vscode/build.sh`, which builds and copies the mod's files into your RimWorld `Mods` folder (see `.vscode/build_config.sh` for the target path).

## License

Licensed under either of

- Apache License, Version 2.0, ([LICENSE.Apache-2.0](LICENSE.Apache-2.0) or http://www.apache.org/licenses/LICENSE-2.0)
- MIT license ([LICENSE.MIT](LICENSE.MIT) or http://opensource.org/licenses/MIT)

at your option.

`SPDX-License-Identifier: Apache-2.0 OR MIT`

### Contribution

Unless you explicitly state otherwise, any contribution intentionally submitted
for inclusion in the work by you, as defined in the Apache-2.0 license, shall be
dual licensed as above, without any additional terms or conditions.
