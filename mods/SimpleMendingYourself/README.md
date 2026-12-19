# Simple Mending Yourself

A RimWorld 1.6 / 1.7 addon for [Simple Mending](https://steamcommunity.com/sharedfiles/filedetails/?id=3657705987) that lets pawns repair their own worn apparel and equipped weapons at a mending bench.

## How It Works

Pawns with the **Basics** work type enabled will automatically go to a Simple Mending bench and repair their own equipment when it falls within the configured HP% range. The pawn fetches the required repair materials from the map, brings them to the bench, and performs the repair — no need to haul the item itself.

- Repair duration: Uses Simple Mending's repair calculation, with a configurable speed multiplier (default 50%, meaning 2x duration)
- Repair cost: same as Simple Mending (25% of item's material cost)
- Both apparel and primary weapons are supported
- With Simpler Sidearms, eligible weapons in the pawn's inventory are also repaired, including temporarily carried weapons. Bench filters and HP thresholds still apply. Simple Sidearms continues to use its registered-weapon list.

## Mod Settings

Access via Options → Mod Settings → Mend Yourself:

- **Upper HP threshold** (default 80%): Pawn won't mend items above this — prevents constant upkeep of barely-worn gear
- **Lower HP threshold** (default 20%): Pawn won't mend items below this — balance adjustment to discourage repairing nearly-destroyed gear
- **Speed multiplier** (default 50%): Adjusts repair speed relative to Simple Mending's base duration — 50% means 2x slower, 200% means 2x faster

## Requirements

- RimWorld 1.6 / 1.7
- [Simple Mending](https://steamcommunity.com/sharedfiles/filedetails/?id=3657705987)

## Compatibility

See the maintained [English compatibility list](Docs/compatibility/README.md) or [简体中文兼容性清单](Docs/compatibility/README.zh-CN.md) for combat, sidearm and equipment repair-cost support.

## Building

Run `./Tools/Build.ps1 -Mod SimpleMendingYourself` from the repository root.

## License

MIT
