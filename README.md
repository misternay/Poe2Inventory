# Poe2Inventory

[Download v0.9.4](https://github.com/misternay/Poe2Inventory/releases/download/v0.9.4/Poe2Inventory-v0.9.4.zip) · [คู่มือภาษาไทย](README.th.md) · [Releases and checksums](https://github.com/misternay/Poe2Inventory/releases) · [MIT License](LICENSE)

Preview and sort your Path of Exile 2 inventory or stash by item type. Pin items in place and choose where each group starts.

> **Sort controls your mouse and clicks in the game.** Start with low-value items. Leave the mouse alone during sorting. Press **Esc** to stop and check whether an item is still on the cursor. Review the game's rules before using automation.

## Install with GameHelper 3.1.0 or later

Before the first upgrade, close GameHelper and copy layout.json from the plugin folder into config/ if no copy exists there. Alternatively, extract this ZIP over the old folder and enable the plugin once to migrate automatically. Future DLL updates preserve config/.

Open **Settings → Plugins → Add from GitHub** and paste https://github.com/misternay/Poe2Inventory . Choose **Use DLL**, confirm and enable the plugin. For later releases use **Check for updates → Update**.

## Install on Windows x64

1. Install a compatible GameHelper separately. Download the release ZIP above.
2. Extract into GameHelper's `Plugins` directory. Check for `Plugins/Poe2Inventory/Poe2Inventory.dll`.
3. Reload plugins or restart GameHelper and enable **Poe2Inventory**.

| Open panel | Grid | Toolbar |
| --- | --- | --- |
| Inventory | 12 × 5 | Upper right |
| Regular stash | 12 × 12 | Upper left |
| Quad stash | 24 × 24 | Upper left |

Specialized tabs are unsupported. Drag the stash toolbar by its grip. Right-click the grip to reset. Regular and Quad positions are saved separately.

## Try Split Columns

1. Open **Plan**. Select **Split Columns**, the first type and starting corners.
2. Click items in **Current** to lock or unlock them. Check **Target** before starting.
3. Use **Sort**, **Sort stash** or **Sort quad** for the open grid.

Example with two groups of single-cell items starting at opposite edges. Dots are empty cells.

```text
A A . . . . . . . . B B
A A . . . . . . . . . B
A . . . . . . . . . . B
```

Use **Split Rows** for top and bottom groups. **Rows** and **Columns** choose the fill direction. **Compact** packs items together.

For inventory calibration, hover A1 and press **F7**, then hover L5 and press **F7** again. **F8** starts inventory sorting.

## Build from source

Use the .NET 10 SDK on Windows. Create `gamehelper.txt` in the project root containing the absolute path to the folder holding GameHelper.dll. GameHelper supplies the referenced libraries.

```powershell
dotnet build -c Release -p:SkipInstall=true
dotnet run --project tests/Tests.csproj -c Release -p:SkipInstall=true
```

Omit `-p:SkipInstall=true` from the build command to install the DLL into GameHelper. Planner tests run outside the game.
