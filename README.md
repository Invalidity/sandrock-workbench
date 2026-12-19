# Sandrock Workbench

A single-player mod menu for My Time at Sandrock, built on BepInEx 5. Press Insert in the game to open it.

Made for the Epic version, game V1.4.2.1. Steam is untested.

![The Items section: a searchable list of items, with the storage box that holds Copper Bars and a button to add more](docs/items.png)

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

Of the game's 107 counting steps, 45 can be skipped.

![The Quests section, with one step asking for a second click before it is skipped](docs/quests.png)

## What stays in your save

```mermaid
flowchart LR
    A[Switches and sliders] --> B[Turn off: back to normal]
    A --> C[Load another character: all off]
    D[Items you add, and anything marked Writes to save] --> E[Stays once the game saves]
    F[Back up save] --> G[Copies your newest save file]
```

## Install

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64, Mono) in the game folder and start the game once.
2. Download the ZIP from the [releases page](https://github.com/Invalidity/sandrock-workbench/releases).
3. Close the game and extract the ZIP into the game folder, the one that holds `Sandrock.exe`.
4. Start the game, load a save and press Insert.

To remove the mod, delete `BepInEx\plugins\SandrockWorkbench\`.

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
| Go to map marker | None |

All but Esc can be changed under Settings, which refuses keys the game already uses.

## Before you use it on a save you care about

- Save the game, then press "Back up save" under Quests. It copies your newest save file to `BepInEx\SandrockWorkbench-backups\`, so progress since that save is not in the copy.
- Back up before skipping quest steps. A skip can still have effects later in the quest line.
- Raising favour to the maximum also triggers the game's own friendship perks.
- "One of each ingredient" makes recycling return less while it is on.
- The clock pauses while the menu is open, but enemies still move.

## Licence

You can use the mod and change it for yourself. Ask me before you re-upload it, publish a modified version or reuse its code: open an [issue](https://github.com/Invalidity/sandrock-workbench/issues) or message me on Nexus Mods. The full terms are in [LICENSE](LICENSE). They cover this code only, not the game or its files.
