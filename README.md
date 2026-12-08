# HikariEngine v4.0 — Native 3D Engine for OverField / Rozefield (No Web)

Pure native offline 3D scene & map editor running directly inside the OverField Unity engine via `BepInEx 6 IL2CPP` (`Client\BepInEx\plugins\OverfieldBuilder.dll`). **Zero web server, zero browser, zero game server required.**

## Launch
Double-click **`HikariEngine.bat`** (launches `Client\launcher.exe` directly into the 3D Engine).

## Features
- **Default Top-Down Camera**: Starts overhead looking straight down (`pitch = 89°`).
  - `WASD` / Arrow keys: Pan horizontally across XZ plane (`Shift` = fast, `Ctrl` = fine)
  - `Mouse Scroll Wheel` (or `Q`/`E`): Zoom camera altitude up/down
  - `RMB` / `MMB` Drag: Smooth XZ pan (`Alt + RMB` rotates top-down yaw)
  - `F`: Focus directly over selected item/asset
  - `F6` (or Top Bar `Cam: Top-Down / Free-Cam`): Switch between Top-Down and 3D Free-Cam
- **Modify Existing OverField Asset Positions**:
  - Open **OverField Maps** in the Top Bar to load official OverField maps (`Rota Plaza`, `Garden`, `Behaim`, `Behaim Reverse`, `Starlight`) or click **Scan Scene**.
  - Left-click **any existing OverField scene asset** directly in the 3D viewport or select it from the **`OF`** Hierarchy tab.
  - Move, rotate, and scale using the 3D `ViewportGizmo`, Blender hotkeys (`G` / `R` / `S` + `X`/`Y`/`Z`, `Ctrl` snap, `Ctrl+Z` undo), or exact numeric `X / Y / Z` inputs in the Inspector.
  - One-click **`Reset Original Pos`** restores an asset to its original OverField transform.
- **Add & Remove Items**:
  - **Add**: Click `+ Add` or drag-and-drop verified OverField YooAsset prefabs (`OverField` tab), `Props`, `NPCs`, `Chests`, `Monster Spawns`, `Triggers`, `Entries`, or spawn any custom `Yoo Prefab` path.
  - **Remove**: Press `Delete` or click **`Remove (Del)`** to delete added items or hide/remove existing OverField scene assets. Every removed OverField item is tracked in the **`Rem`** tab with one-click **`Restore`** (or `Ctrl+Shift+Z`).
- **Save, Export & Live Hot-Reload**:
  - Saves `entities`, `modified_assets`, and `removed_assets` into `<Rozefield server>\packs\<pack>\hikari_scenes\<map>.json` (found next to this folder: `..\..\Rozefield\Server\packs`; override with one folder path in `Client\BepInEx\config\hikari_packs_root.txt`) and exports Rozefield-compatible pack files (`areas/<map>.json`, `npcs/*.json`, `dialogue/*.json`).
- **Play Test (`Ctrl+G`)**: Walk around and press `E` to test NPC dialogues live in the editor.
