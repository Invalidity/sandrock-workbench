# Sandrock Workbench

A single-player mod menu for My Time at Sandrock, built on BepInEx 5. Press Insert in the game to open it.

Built and tested on the Epic version (game V1.4.2.1). The Steam version has not been tested.

## What it does

| Section | Features |
|---|---|
| Player | God mode, health regeneration, infinite stamina and endurance, no fall damage, damage dealt and taken, move speed, jump height, experience and knowledge multipliers, gain a level or knowledge points, gols, permanent stat boosts |
| Items | Every item with the game's names and icons, quantity and quality, how many you own, which storage holds them, and opening that storage from anywhere |
| People | Summon, go to, talk, give a gift, raise favour. Filter by area or romance |
| Travel | Bus stops, shops, landmarks and your map marker, with a Back list that also returns summoned people |
| Quests | Running quests, go to the objective, track, skip item and counting steps, back up your newest save |
| Workshop | Instant crafting and cooking, production speed, no fuel or water, one of each ingredient, free assembly, unlock blueprints and recipes |
| World | Freeze time, skip an hour, gathering damage, dig radius, drop amounts, fish never break free |

One search box covers all of it. With the menu closed, a small line at the bottom left lists what is switched on.

## Build and install

You need [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64, Mono) in the game folder, and the .NET SDK.

```powershell
cd src\SandrockWorkbench
dotnet build -c Release -p:GamePath="C:\path\to\MyTimeAtSandrock"
```

The build reads the game's own DLLs from `GamePath` and copies `SandrockWorkbench.dll` to `BepInEx\plugins\SandrockWorkbench\`. Close the game first. Add `-p:Deploy=false` to build without copying. No game files are included in this repository.

## Keys

| Key | Action |
|---|---|
| Insert | Open or close the menu |
| Esc | Close the menu |
| Period ( . ) | Back: undo the last jump or summon |
| Not set | Go to map marker |

Change them under Settings. Keys the game already uses are refused.

## Before you use it on a save you care about

- Switches and sliders undo themselves when turned off. Anything marked "Writes to save" stays once the game saves.
- Back up your save. Quests has a button for that, and the copies go to `BepInEx\SandrockWorkbench-backups\`.
- A quest step can only be skipped when the loaded quest scripts show what moves the quest on. Other steps are refused with the reason. A step that also changes the world warns first. Only some of these skips have been tried in the game.
- Raising favour to the maximum also triggers the game's own friendship perks.
- "One of each ingredient" makes recycling return less while it is on.
- The clock pauses while the menu is open, but enemies still move.

## Doremi's Bug Fixes 1.1.0 on Epic

That mod stops all saving on the Epic version, because it refers to a class that only the Steam version has. When both are installed, Workbench replaces that one patch with a version that works and leaves the mod's other fixes alone. It does nothing if the mod is absent or the class exists.

## What has been tested

The plugin carries a self-test that loads a save, runs the features and writes a report. It covers the menu, values going on and off, travel, summons, storage, skipping several real quest steps, and saving.

Not tested: real fights, digging, fishing, a real crafting machine, the assembly station, quick saves and story saves, and pressing the hotkeys during play.

To run the self-test, set `AutoTestPlayer` under `[Dev]` in `BepInEx\config\invalidity.sandrock.workbench.cfg` to the name of a throwaway character and start the game. It loads that character's newest save, makes and removes a few saves of its own, then quits. Clear the setting afterwards.

## Credits

Five existing mods were studied to find which game functions matter: AI Menu, Sandrock Companion, NPC Call, Anywhere Chest and Item Spawner. No code was copied from them.

My Time at Sandrock belongs to Pathea Games. This project is not affiliated with them.

## Licence

[MIT](LICENSE). It covers this code only, not the game or its files.
