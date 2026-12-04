# AltAug Crafter

An [ExileAPI](https://github.com/exApiTools/ExileApi-Compiled) plugin for Path of Exile. It uses **Orbs of Alteration** and **Orbs of Augmentation** on a magic item until it rolls the prefixes and/or suffixes you choose, down to a specific tier.

> **Disclaimer:** Path of Exile's Terms of Use allow only one server action per key press. Automating currency use breaks that rule and **can get your account banned**. Use this plugin at your own risk. This project has no connection to or endorsement from Grinding Gear Games.

---

## Features

- **Alt / aug logic:** it rerolls with alterations. It only uses an augmentation when the item has a single good affix and the empty slot could complete the craft.
- **Mod picker:** dropdowns list every prefix and suffix, read live from the game's mod data, so the list keeps up with patches.
  - By default it only shows mods that can roll on your item's base type.
  - It leaves out special mods that alts and augs can't roll: essence, crafting-bench, delve, veiled and influenced.
  - Pick a tier: *Any*, *T1 only* or *T*n* or better*. Each tier shows its affix name, required item level and roll range.
  - You can also set a minimum value for the roll.
- **Craft in your stash or inventory:** hover the item and press the hotkey. This includes the currency tab's crafting slot.
- **Uses orbs from your inventory or the open stash tab.**
- **Live overlay:** shows the item's current mods with their tiers, which mods match your requirements, how many orbs were used, and a log of recent steps.
- **Safety stops:** it stops if you run out of orbs, hit your alt budget, tab out, close the stash, or the item stops being magic. It also stops after 3 failed orbs in a row.
- **Out-of-currency pop-up:** a pop-up you can close, plus an optional sound.
- **Human-like input:** random click positions inside each slot and random delays between orbs.

---

## Installation

### Option 1: Let the HUD compile it (recommended)
1. Download or clone this repository.
2. Copy the `AltAugCrafter` folder into:
   ```
   ExileApi/Plugins/Source/AltAugCrafter
   ```
3. Start ExileAPI. It compiles plugins from the `Source` folder automatically.
4. Open the HUD settings (default **F12**) and enable **AltAug Crafter**.

### Option 2: Build it yourself
1. Set the `exapiPackage` environment variable to your ExileAPI folder (the one with `ExileCore.dll`).
2. Build:
   ```
   dotnet build -c Release
   ```
3. Copy the output DLL into `ExileApi/Plugins/Compiled/AltAugCrafter/`.

> The project targets **.NET 8** (`net8.0-windows`), which current ExileAPI builds use. For older 3.x builds that run on .NET Framework, change `<TargetFramework>` in `AltAugCrafter.csproj` to `net48`.

---

## Usage

1. **Prepare the item.** It must be **magic** (blue). Use an Orb of Transmutation on a normal item first.
2. **Open your stash and/or inventory.** Have alterations and augmentations either in your inventory or in the open stash tab, e.g. your currency tab.
3. **Choose your requirements** in the settings under **Mod picker**:
   1. Hover the item so the picker can filter by its base type, then click **Refresh mod list**.
   2. Choose **Prefix** or **Suffix**, then type in the search box if you like.
   3. Pick the **Mod**, then the **Tier**. For example, *T1* means only the top roll counts.
   4. Optionally set a **Min first value**, then click **Add requirement**.
4. **Start.** Hover the item and press **F6**. The item under the mouse is locked in as the target.
5. **Stop** at any time by pressing **F6** again.

The plugin stops automatically when the item matches your requirements.

### How it decides between alt and aug

| Item state | Action |
|---|---|
| 2 affixes, requirements not met | **Alteration** |
| 1 affix that's good, and the open slot has a requirement | **Augmentation** |
| 1 affix that isn't good (in "need both" mode) | **Alteration** |
| 0 affixes | **Augmentation** |
| Requirements met | **Stop** ✅ |

**Need BOTH a prefix AND a suffix**
- **On (default):** every list that has requirements must be matched. For example, a T1 phys% prefix *and* an attack-speed suffix.
- **Off:** it stops as soon as *any* listed mod appears.

---

## Settings

| Setting | Default | Description |
|---|---|---|
| Start / Stop hotkey | `F6` | Starts or stops crafting |
| Target mode | Hovered item | *Hovered item*: lock onto the item under the mouse when you press the hotkey. *Inventory cell*: always craft the item at a fixed inventory cell. |
| Target item column / row | 0 / 0 | The inventory cell, used only in *Inventory cell* mode |
| Only mods that can roll on the target item | On | Filters the mod picker by the item's base type |
| Required prefixes / suffixes (raw) | — | Rule text that the picker writes. You can also edit it by hand (see below). |
| Need BOTH a prefix AND a suffix | On | See above |
| Use augmentation orbs | On | Augment when it can complete the craft |
| Max alterations per run | 500 | Alteration budget for each run |
| Delay between orbs (ms) | 120 | Base delay between orbs |
| Random extra delay (ms) | 60 | Random extra delay added each time |
| Server response timeout (ms) | 1500 | How long to wait for the item to update after an orb |
| Also take currency from open stash tab | On | Use orbs from the visible stash tab |
| Play sound when stopping with a warning | On | Plays the Windows warning sound when you run out of orbs |
| Show overlay | On | Shows the status, mod and log window |

### Raw rule format (advanced)

Rules are comma-separated. Each rule is a case-insensitive **regex** matched against the mod's internal `RawName` or `Group`. Add `:N` to the end to require the first rolled value to be at least `N`.

```
Prefixes: LocalIncreasedPhysicalDamagePercent:150, ^(?:LocalAddedPhysicalDamage1|LocalAddedPhysicalDamage2)$
Suffixes: IncreasedAttackSpeed:20
```

The overlay shows each mod's `RawName` and `Group`, so you can copy them from there. Don't put commas inside a regex.

---

## Troubleshooting

| Problem | Fix |
|---|---|
| Overlay says *"Hover the item to craft"* | Hover the item while the stash or inventory is open. The item must not be currency. |
| Mod picker shows very few mods | Hover the item and click **Refresh mod list**. The grey **Item tags** line should list the base's tags (e.g. `staff`, `two_hand_weapon`, `weapon`). If it doesn't, untick *Only mods that can roll on the target item*. |
| Tiers look wrong after updating | Remove your old requirements with **X** and add them again. Rules store the exact mods for each tier. |
| *"Could not pick up the orb"* / *"orb was not applied"* | Make sure nothing covers the orb stack or the item, and try raising the **Server response timeout**. |
| Stops with *"Game window lost focus"* | The game window has to stay in front while crafting. |
| Doesn't compile | ExileAPI forks differ slightly. Check `Mods.ItemMods`, `ItemMod.ModRecord.AffixType`, `IngameUi.Cursor.Action` and `Window.GetWindowRectangle()` against your version. |

---

## Project structure

```
AltAugCrafter/
├── AltAugCrafter.cs          # Plugin: crafting state machine, input, overlay, mod picker UI
├── AltAugCrafterSettings.cs  # Settings shown in the HUD menu
├── ModCatalog.cs             # Reads prefixes/suffixes and tiers from the game's mod data
├── AltAugCrafter.csproj
└── README.md
```

---

## Contributing

Issues and pull requests are welcome. If you report a bug, please include:
- your ExileAPI version or fork,
- a screenshot of the overlay (status line and log),
- the item base and the requirements you set.

## License

MIT. See `LICENSE` if one is included, or add your own.
