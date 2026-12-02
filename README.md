# HikariEngine v3.1 — Native Offline 3D Game Engine for OverField

**100% Offline-First. Zero game server required. Zero web wrapper.** HikariEngine automatically boots directly into a clean lit 3D Engine Editor (suppressing login/network popups), combining **Snowdrop's Live Hot-Reload & Drag-Drop Component Architecture**, **Blender's Modal 3D Transforms**, and **CryEngine's WYSIWYP Play-In-Editor**.

---

## Architecture (`plugin/OverfieldBuilder/`)

| Module | Inspiration | What It Does |
|---|---|---|
| **`HikariCore.cs`** | **Snowdrop ECS & Live Hot-Reload** | Modular `HikariEntity` composed of toggleable/drag-drop Components (`Transform`, `Asset`, `Collider`, `Animation`, `Action`, `Dialogue`) + `FileSystemWatcher` **Live Hot-Reload** on `H:\Backup\Server\packs\<pack>\hikari_scenes\` (state-preserving in-memory reload with zero restart) + 1-click export to Rozefield `areas/`, `npcs/`, `dialogue/` |
| **`BlenderGizmoController.cs`** | **Blender Modal 3D Transforms** | `G` (Move), `R` (Rotate), `S` (Scale) with live mouse movement, `X/Y/Z` axis lock (highlights active RGB 3D axis), `Ctrl` snap (`0.5m` / `15°` / `0.25`), `Shift` precision, `LMB` confirm, `RMB/Esc` cancel, `Shift+D` duplicate, `F` focus camera, and `Ctrl+Z` Undo stack |
| **`BuilderPlugin.cs`** | **CryEngine WYSIWYP + UE5 Docks** | Full native multi-pane Engine UI: **Top Bar** (`+ New Empty Map` offline, `Save & Export`, `Hot-Reload: ON`, `Play Test Ctrl+G`), **Left Scene Hierarchy**, **Right Snowdrop Component Inspector** (live Collider toggle + inline Dialogue writer), and **Bottom Drag-and-Drop Library** (`Props`, `NPCs`, `Animations`, `Actions`, `Dialogues`, `YooAsset Prefab Spawner`) |

---

## Quick Start (Zero Web Wrapper!)

1. Double-click **`HikariEngine.bat`** (launches `Client\launcher.exe` directly — works **100% offline** with no server or browser needed!).
2. Click **`+ New Empty Map`** in the top bar for an instant clean lit 3D scene.
3. **Drag & Drop** any **Prop** or **NPC** from the bottom Library into the 3D viewport:
   - Press **`G`** (Move), **`R`** (Rotate), **`S`** (Scale) + **`X`/`Y`/`Z`** to lock axis + **`Ctrl`** to snap.
   - Toggle **`Collider: ON/OFF`** in the right Inspector.
4. **Drag & Drop** any **Animation**, **Action**, or **Dialogue** card from the bottom Library onto the right Inspector to attach it live to the selected NPC, and type your dialogue lines directly.
5. Press **`Ctrl+G`** (**Play Test WYSIWYP**) — move near any NPC and press **`E`** to test their dialogue live, then press **`Ctrl+G`** to return to editing.
6. Click **`Save & Export`** to save the scene and export Rozefield-compatible pack files into `H:\Backup\Server\packs\<pack>\`.

---

## Building

```powershell
dotnet build plugin\OverfieldBuilder\OverfieldBuilder.csproj -c Release
```
