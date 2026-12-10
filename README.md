<p align="center">
  <img src="AWB_logo.png" alt="Arfon's World Builder logo" width="700">
</p>

# Arfon's World Builder 1.0 - (Hat tip to Xuri over at UOX3)

An administrator-only world-building add-on for ModernUO. Browse item art, place individual items or fill an area, and place classic buildings, working fixtures, currency, creatures, and magic items in-game.

## Repository layout

- [ReadyToRun/muowb_1.0](ReadyToRun/muowb_1.0/) contains the paths to copy into a ModernUO installation.
- [Source/muowb_1.0](Source/muowb_1.0/) contains the standalone C# project and the item catalog.

## Install

The release DLL targets the .NET 11 ModernUO build used to develop the add-on. For a different ModernUO build, compile the source against that server's assemblies.

1. Open `ReadyToRun/muowb_1.0` in this repository or extract the install ZIP to a staging folder.
2. Save the world and stop ModernUO. Copy `WorldBuilder.dll` from `ReadyToRun/muowb_1.0` to the server's `Distribution/Assemblies/` directory.
3. Copy `WorldBuilder.txt` from `ReadyToRun/muowb_1.0` to the server's `Distribution/Data/` directory if you want an editable catalog. Keep an existing customized file and merge any new categories you want. Without that file, the DLL supplies the default catalog.
4. Add `"WorldBuilder.dll"` after `"UOContent.dll"` in the server's `Distribution/Data/assemblies.json`, keeping all other entries. If it is already listed, leave the manifest as it is.
5. Start ModernUO, sign in as an Administrator, and enter `[WorldBuilder`. Use `[WorldBuilderUndo` to remove your last placement.

For a server that loads only the standard content assembly, the manifest looks like this after installation.

```json
[
  "UOContent.dll",
  "WorldBuilder.dll"
]
```

## Use the catalog

The catalog opens without results. Choose a category or type into the search box and click the search button. Searching from the opening screen or ALL ITEMS searches the full catalog. Searching from a subcategory filters that list. A decimal or hex art ID (for example, `0x0B2C`) finds a specific item. For longer lists, enter a page number and click the confirmation icon inside the page box.

Click the item picture and target a tile in the world. The catalog remembers the category, search, page, and placement mode when you return from targeting. Use the arrows beside a long category or subcategory list to view more entries without expanding the window. The double arrows in the item footer move back or forward 10 pages (120 items). Open Help at the top right of the catalog to see the controls and placement modes in-game.

| Mode | Placement |
| --- | --- |
| Single | Place one item at the target and return to the catalog. |
| Repeat | Keep placing the same item until you cancel the target. |
| Fill | Fill the rectangle between two targets at the first target's elevation. |
| Outline | Place items around the perimeter at the first target's elevation. |
| Scatter | Randomly place the selected item across a rectangle using terrain elevation. |

For an area placement, click the mode name, then the item picture, then two different corner tiles. Area modes accept up to 256 cells per placement. Buildings, money, animals, and magic items are placed one at a time. Decorative tiles are immovable and are included in normal world saves. Undo tracks the last placement in the current server session.

Single and Repeat ask for another target when the location is blocked. Area modes skip blocked tiles and report the count. Pre-made buildings check their whole footprint before placement begins. Collision uses the height of the objects at each tile, so floors can still support walls and furniture.

## Organize the catalog

Edit `Distribution/Data/WorldBuilder.txt` on the server and restart ModernUO. If the file is absent, World Builder loads its bundled catalog. Headings create categories. Use `GROUP/SUBCATEGORY` for a nested category or just `GROUP` to open its items directly. Put a hexadecimal art ID and a quoted display name on each item line. Blank lines and lines starting with `#` are ignored. The file controls category and item order. An art ID can appear in multiple categories.

```text
BUILDINGS/FLOORS
0x0492 "floor tile"
0x0493 "floor tile"

NATURE/PLANTS
0x0C37 "flowers"
0x0C38 "flowers"

MONEY
0x0EED "gold coin"
```

ALL ITEMS remains available for finding client art outside your custom categories. Names from the file are searchable there as well.

`BUILDINGS/BUILDINGS` uses client multi IDs in place of single-tile art IDs. Click a building's deed icon to preview the footprint at your cursor, then target its location. The plugin places the design as an unowned world building, with working supported fixtures. It participates in normal world saves and can be removed with `[WorldBuilderUndo`.

`BUILDINGS/DOORS` lists supported working doors and gates. Use Single or Repeat to place them and double-click in the world to open or close them. Supported entries in `FURNISHINGS/STORAGE` and `FURNISHINGS/LIGHTS` use native containers and lights. Other art in those categories is decorative.

`MONEY` places one pickupable item at a time. Gold uses ModernUO's spendable Gold type in stacks of 1, 5, and 100. Faction silver also uses stacks of 1, 5, and 100. Copper uses stacks of 1, 2, and 6. Copper has no built-in currency behavior. The Bank Check prompts for its value in gold, uses hue `0x34`, and follows the server's usual cashing rules. Gold Bricks are the standard collectible item.

`ANIMALS/WILDLIFE` and `ANIMALS/TAMED` use supported creature body IDs. Click a category name to open it, then click an animal preview and select a clear tile where creatures can spawn. Wildlife spawns uncontrolled. Tamed animals become unbonded pets of the Administrator who places them and use that character's follower slots. Each action places one animal. `[WorldBuilderUndo` can remove your last animal placement while the creature is unowned or still belongs to you.

Horses, rideable llamas, and ostards are native mounts. Pack horses and pack llamas carry items. `MAGIC/POTIONS` and `MAGIC/SCROLLS` place usable items one at a time. Pick them up and use them under ModernUO's normal potion and spell rules. The Potion list uses one standard potion per bottle color. Spell scrolls keep their native spell, item type, and hue.

## Build from source

Open `Source/muowb_1.0` or extract the source ZIP, then run this from the directory containing `WorldBuilder.csproj` using the .NET 11 SDK. Point `ServerDistribution` to your target server's distribution directory, which contains `Server.dll`, `Logger.dll`, and `Assemblies/UOContent.dll`.

```bash
dotnet build WorldBuilder.csproj -c Release "-p:ServerDistribution=/path/to/ModernUO/Distribution"
```

The build produces `bin/Release/net11.0/WorldBuilder.dll`. Use it in the install steps above. The build embeds the source package's `WorldBuilder.txt`, and you can distribute a copy alongside the DLL as the editable server catalog.
