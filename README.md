# HikariEngine

**Hybrid 3D Builder & Content Creation Studio for OverField Private Servers (Rozefield).**

HikariEngine lets server owners author new Story Chapters, Quests, Branching Dialogues, NPCs, Shops, 3D Field Areas, Dungeons/Stages, and Build Fixes — combining a lightweight **Desktop Studio Companion** (`builder_server.py` + Web UI) with an isolated **3D Builder Client** (`OverfieldBuilder.dll`, BepInEx 6 IL2CPP) over a live local HTTP bridge (`127.0.0.1:8787`).

---

## Architecture

| Layer | Location | Role |
|---|---|---|
| **Desktop Studio Companion** | `builder_server.py`, `ui/` | 9-tab visual studio: Pack Overview, Story Chapters, Quests & Steps, Dialogue Trees (+ Interactive Simulator), NPCs & Shops, 2D Area Map, Dungeons & Stages, Systems & Fixes, Validate & Client Patch Builder |
| **3D Builder Client Plugin** | `plugin/OverfieldBuilder/` | BepInEx 6 IL2CPP plugin (`OverfieldBuilder.dll` v2.1): Free-Cam Fly Mode (`F6`), 3D Raycast Placement (`F7`), YooAsset Prefab Spawner, 3D Transform Gizmo (`1`/`2`/`3` Move/Rotate/Scale + Arrow nudge + `Ctrl+Z` Undo), and bi-directional Live Bridge (`📍 3D Cam` teleport) |
| **Pack & Patch Output** | `Server/packs/<pack>/` & `Server/patch/` | Validates packs against Rozefield's `server/game/packs.py` and compiles modified tables & strings into `pbstaticconfigure.bundle` + YooAsset manifest |

---

## Quick Start

1. Start your **Rozefield Server** first.
2. Double-click **`Overfield Builder.bat`** (opens the Desktop Studio at `http://127.0.0.1:8787`).
3. Click **`🎮 Launch 3D Builder`** in the top bar to launch the isolated 3D Builder Client (`Client/launcher.exe`).
4. In-game hotkeys:
   - **`F10`** — Toggle HikariEngine 3D Builder HUD
   - **`F6`** — Toggle Free-Cam Fly Mode (`WASD` + `Space`/`Ctrl` + `Shift` 3× boost + Right-Mouse look)
   - **`F7`** — Place selected type (NPC / Monster / Chest / Trigger / Entry) or YooAsset Prefab at 3D crosshair & push live to Desktop Studio
   - **`1` / `2` / `3`** — Switch 3D Transform Gizmo mode (Move / Rotate / Scale)
   - **`Arrow Keys` / `PgUp` / `PgDn`** — Nudge selected 3D object; **`Ctrl+Z`** — Undo

---

## Building `OverfieldBuilder.dll`

Requires `.NET 6+ SDK` and BepInEx 6 IL2CPP interop assemblies:

```powershell
dotnet build plugin\OverfieldBuilder\OverfieldBuilder.csproj -c Release
```
