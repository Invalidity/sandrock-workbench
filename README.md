# Sandrock Workbench

A single-player mod menu for My Time at Sandrock, built on BepInEx 5. Press Insert in the game to open it.

Made for the Epic version, game V1.4.2.1. Steam is untested.

![Summoning Pen, adding copper bars, flying a jetpack over Grand Mesa, starting a sandstorm, riding a fast horse and switching the menu's theme](docs/promo.webp)

[Watch it in full quality](https://github.com/Invalidity/sandrock-workbench/releases/download/v1.0.0/sandrock-workbench-1.0.mp4) (1080p, 37 seconds, 15 MB).

![The Items section: a searchable list of items, with the storage box that holds Copper Bars and a button to add more](docs/items.png)

## What it does

| Section | Features |
|---|---|
| Player | God mode, health regeneration, infinite stamina and endurance, no fall damage, damage dealt (up to 10×) and taken (down to 0), guns without ammo, enemies that ignore you, equipment of any level. Gathering damage, drop amounts and loot pickup (up to 5×), dig radius (up to 3×). Levels, knowledge points, gols, permanent stats, backpack and storage box slots in the amount you choose |
| Movement | Move and mount speed (up to 3×), jump height (up to 4×), jetpack anywhere, camera distance, height and zoom |
| Items | Add any item in the quantity and quality you pick. See how many you own, which storage holds them and where to get more. Open storage boxes, cabinets, party tables and fish tanks from anywhere, equipment stands in their own area |
| People | Summon, go to, talk, give a gift, change favour or the relationship level. Best gifts for today, birthday list and reminder, no jealousy. Filter by area or romance |
| Travel | Bus stops, shops, landmarks and your map marker, with a Back list that also returns summoned people |
| Quests | Running quests, go to the objective, track, skip item and counting steps |
| Machines | Instant crafting and cooking, production speed (up to 10×), no fuel or water, or less fuel, water and fertiliser, one of each ingredient, free assembly, unlock blueprints and recipes |
| World | Freeze, slow or skip time, stay up past 3 AM, weather, faster crops, crops without water or fertiliser, more commissions at once, new commissions on the board, open doors at any hour, restock every shop, Critters, Game Center tokens |

[FEATURES.md](FEATURES.md) lists every switch, its range and whether it writes to your save. [CHANGELOG.md](CHANGELOG.md) has what changed in each version.

One search box covers all of it. The whole game pauses while the menu is open, conversations and sound included. With the menu closed, a small line at the bottom left lists what is switched on. Pin up to nine switches or sliders to change them there with the number keys.

| People | World |
|---|---|
| ![The People section with summon, visit, talk and gift buttons for Pen](docs/people.png) | ![The World section with time and gathering options](docs/world.png) |

## Skipping quest steps

Skip adds the items a step is missing or fills its count. Conversations and their choices stay yours. The menu reads the quest's own scripts first, and refuses when a skip could leave the quest stuck.

```mermaid
flowchart TD
    A[What does the step need?] -->|A count| D[Does a full count move the quest on?]
    A -->|Items| B[Adds them to your bag]
    A -->|A conversation or event| C[Refused: go there instead]
    D -->|Yes| F[Does the step also change the world?]
    D -->|No| E[Refused, with the reason]
    F -->|Yes| H[Warns, skips on a second click]
    F -->|No| G[Skipped]
```

Of the game's 106 counting steps, 46 can be skipped. Each of them was tried, and the quest moved on.

![The Quests section, with one step asking for a second click before it is skipped](docs/quests.png)

## What stays in your save

```mermaid
flowchart LR
    A[Switches and sliders] --> B[Turn off: back to normal]
    A --> C[Load another character: all off]
    D[Items you add, and anything marked Writes to save] --> E[Stays once the game saves]
    F[Back up all saves] --> G[Copies every save to a dated folder]
```

Before the first change marked "Writes to save", the menu offers to back up all your saves. It asks once per character each time you start the game.

Switches start off after a restart. Turn on "Remember my switches for this character" under Settings to get them back whenever that character loads.

## Restore a backup

In the game, open Settings › Restore a backup, pick a backup and press "Copy to an empty slot" next to a save. It goes into a free manual slot of that character and replaces nothing. Then load it from the game's load window.

To put every save back at once, or when the game does not start, do it by hand. Backups are in `BepInEx\SandrockWorkbench-backups\`. Restoring a folder made with "Back up all saves" puts every character back to that time.

1. Close the game and wait until the Epic launcher has finished syncing.
2. Open `%USERPROFILE%\AppData\LocalLow\Pathea Games\My Time at Sandrock\Epic\` and then the folder with the long name. It holds your `.save` files.
3. Move all the `.save` files to a new folder somewhere else and keep them for now. Leave `KeyBind.cfg`. Do not skip this: when two files belong to the same slot, the game shows only one of them.
4. Copy the `.save` files from the backup folder into the folder from step 2.
5. Start the game. If Epic shows "Cloud sync conflict", choose "Use local saves", even though it marks them as older.

For a single file made with "Back up save", move out only the save it replaces. Then copy the backup in and remove the date and time from the start of its name.

## Install

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64, Mono) in the game folder and start the game once.
2. Download the ZIP from the [releases page](https://github.com/Invalidity/sandrock-workbench/releases).
3. Close the game and extract the ZIP into the game folder, the one that holds `Sandrock.exe`.
4. Start the game, load a save and press Insert.

To remove the mod, delete `BepInEx\plugins\SandrockWorkbench\`. Your saves load without it. What was marked "Writes to save" stays, added slots included. Settings and backups stay in `BepInEx\config\` and `BepInEx\SandrockWorkbench-backups\` until you delete them.

## Build from source

You need the .NET SDK and BepInEx 5 in the game folder.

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
| Pinned switches, then 1 to 9 | Comma ( , ) |
| Go to map marker | None |

All but Esc can be changed under Settings, which refuses keys that the game or another mod with BepInEx settings already uses.

## Before you use it on a save you care about

- Save the game, then press "Back up all saves" under Settings. It copies the save files, so progress since your last save is not in the copy. Old backups are never removed, so delete them yourself when they take up too much space.
- Back up before skipping quest steps. A skip can still have effects later in the quest line.
- Raising favour to the maximum also triggers the game's own friendship perks.
- "One of each ingredient" makes recycling return less while it is on.
- Another mod's multiplier also applies to what you add here. With a 2× relationship multiplier, adding 7 favour gives 14. Settings › Other mods names the mods that change the same things.
- Turn "Enemies ignore you" off for boss fights, sparring and tournaments.
- Staying up past 3 AM skips that night's rest and the save the game makes at bedtime.
- A storage box you pick up goes back to its normal number of slots.
- Freeze time also stops your machines and crops.

## Licence

You can use the mod and change it for yourself. Ask me before you re-upload it, publish a modified version or reuse its code: open an [issue](https://github.com/Invalidity/sandrock-workbench/issues) or message me on Nexus Mods. The full terms are in [LICENSE](LICENSE). They cover this code only, not the game or its files.
