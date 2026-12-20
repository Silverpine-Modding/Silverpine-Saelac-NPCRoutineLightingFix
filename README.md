# NPC Routine Lighting Fix

A BepInEx 5 plugin for Silverpine 1.7.3. NPCs doing chores or lighting winter fires can no longer follow a line of outdoor stoves across town.

## Behavior

Silverpine assigns the zone name `Outside` to every unzoned tile. When a lighting routine starts in that zone, the plugin limits its search to a six-tile circle around the original routine destination. Walking to a light never moves the circle.

- A light must be on the same plot as the destination. If the destination is off all plots, only off-plot lights qualify.
- The NPC prioritizes a light at the destination, then chooses the nearest eligible light with a usable standing tile. Distance is measured in a straight line. The game still calculates the walking route.
- The game keeps its own daylight checks, heat-only filter, lighting duration, and routine completion logic. Named rooms retain the original zone-wide behavior.
- If an existing save resumes a lighting task with a target outside the allowed area, the NPC reselects a local light on the next turn.

The fix applies to any NPC using Silverpine's built-in `TurnOnLights` routine argument. It leaves manual interactions and the save format unchanged.

## Install and configure

With the game closed, extract the archive into the Silverpine folder containing `Silverpine.exe`. The plugin goes in `BepInEx/plugins/NPCRoutineLightingFix/`.

After first launch, the setting is in `BepInEx/config/silverpine.npcroutinelightingfix.cfg`. Set `OutdoorRadius` under `[Lighting]` to a whole number from 1 to 12 and restart the game. The default is 6.

To uninstall, close the game and remove `NPCRoutineLightingFix.dll`.

## Development

In the local `Plugin Development/NPCRoutineLightingFix` directory, run `dotnet build -c Release`. The project references the surrounding game's assemblies.

Run `python -B Tests/run_checks.py` on Windows for the integration checks. The runner uses the sibling `QuitToMainMenu/Tests/Isolation` test patcher to redirect the disposable player's save directory. It builds the release plugin and exercises the game's lighting callbacks with a real NPC and registered furniture prefabs. The test assembly belongs only in the disposable player.
