# Sandrock Workbench

A single-player mod menu for My Time at Sandrock, built on BepInEx 5. Press Insert in the game to open it.

Built and tested on the Epic version (game V1.4.2.1). The Steam version has not been tested.

## What it does

| Section | Features |
|---|---|
| Player | God mode, health regeneration, infinite stamina and endurance, no fall damage, damage dealt (up to 10×) and taken (down to 0), move speed (up to 3×), jump height (up to 4×), experience and knowledge (up to 5×), gain a level or knowledge points, add gols, permanent stat boosts |
| Items | Add any item in the quantity and quality you pick. See how many you own and which storage holds them, and open storage boxes from anywhere (cabinets are listed only) |
| People | Summon, go to, talk, give a gift, raise favour. Filter by area or romance |
| Travel | Bus stops, shops, landmarks and your map marker, with a Back list that also returns summoned people |
| Quests | Running quests, go to the objective, track, skip item and counting steps, back up your newest save |
| Workshop | Instant crafting and cooking, production speed (up to 10×), no fuel or water, one of each ingredient, free assembly, unlock blueprints and recipes |
| World | Freeze time, skip an hour, gathering damage and drop amounts (up to 5×), dig radius (up to 3×), fish never break free |

One search box covers all of it. With the menu closed, a small line at the bottom left lists what is switched on.

## Build and install

There is no ready-made download yet, so you build the plugin yourself. You need [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64, Mono) in the game folder, and the .NET SDK.

```powershell
cd src\SandrockWorkbench
dotnet build -c Release -p:GamePath="C:\path\to\MyTimeAtSandrock"
```

The build reads the game's own DLLs from `GamePath` and copies `SandrockWorkbench.dll` to `BepInEx\plugins\SandrockWorkbench\`. Close the game first. Add `-p:Deploy=false` to build without copying. No game files are included in this repository.

## Keys

| Action | Default key |
|---|---|
| Open or close the menu | Insert |
| Close the menu | Esc |
| Back: undo the last jump or summon | Period ( . ) |
| Go to map marker | None |

All but Esc can be changed under Settings, which refuses keys the game already uses.

## Before you use it on a save you care about

- Switches and sliders undo themselves when turned off. Items you add and anything marked "Writes to save" stay once the game saves.
- Save the game, then press "Back up save" under Quests. It copies your newest save file to `BepInEx\SandrockWorkbench-backups\`, so progress since that save is not in the copy.
- Skipping a quest step adds the missing items or fills the count. Of the game's 107 counting steps, 45 can be skipped; the menu refuses the others and says why, because a skip could leave the quest stuck. Steps that also change the world warn first. Only a few skips have been tried in the game, and none has been played on from.
- Raising favour to the maximum also triggers the game's own friendship perks.
- "One of each ingredient" makes recycling return less while it is on.
- The clock pauses while the menu is open, but enemies still move.

## Doremi's Bug Fixes 1.1.0 on Epic

[Doremi's Bug Fixes](https://www.nexusmods.com/mytimeatsandrock/mods/202) 1.1.0 stops all saving on the Epic version, because its save patch refers to a class that only the Steam version has. With both mods installed, Workbench replaces that patch with one that works and leaves the other fixes alone. On Steam, or without that mod, it changes nothing.

## What has been tested

Version 0.3.1 passed all 122 checks of its built-in self-test on the Epic version. The test loads a save and runs the features from code: the menu, switches going on and off, travel, summons, storage, five quest skips, and manual and automatic saves.

Not tested: real fights, digging, fishing, a real crafting machine, the assembly station, quick saves and story saves, and pressing the hotkeys during play.

To run the self-test, set `AutoTestPlayer` under `[Dev]` in `BepInEx\config\invalidity.sandrock.workbench.cfg` to the name of a throwaway character and start the game. It loads that character's newest save, makes and removes a few saves of its own, writes `BepInEx\SandrockWorkbench-test\report.txt` and quits. Clear the setting afterwards.

## Credits

I studied five existing mods to find the right game functions: AI Menu, Sandrock Companion, NPC Call, Anywhere Chest and Item Spawner. No code was copied from them.

My Time at Sandrock belongs to Pathea Games. This project is not affiliated with them.

## Licence

[MIT](LICENSE). It covers this code only, not the game or its files.
