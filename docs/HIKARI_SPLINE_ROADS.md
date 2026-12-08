# Hikari Engine — Spline Road & Intersection Architecture

Engineering specification for procedural open-world road, bridge, and track networks in **Hikari Engine**, combining **Choo-Choo Charles** continuous spline extrusion with **SimCity / Cities: Skylines** topological node-graph road networks and intersection texture merging.

---

## 1. Core Design Principles

1. **Zero Generated Road Textures**: Bind spline road meshes directly to existing native scanned-asphalt atlas materials (`Home_BackGround_Road_01`: `m_FileID = 45, m_PathID = -631721266923008516`; substructure/seawalls: `Home_BackGround_Wall`: `m_FileID = 49, m_PathID = -2748727487773345748`). Zero extra texture VRAM and identical wet-puddle PBR reflections.
2. **Atlas-Safe Arc-Length UV Splitting**: OverField's official road atlas packs the two-lane roadway strictly inside $U \in [0.005, 0.588]$ per `12.50 m` tile (with $V \in [0.287, 0.407]$ curbs and $V \in [0.407, 1.000]$ wet asphalt + double yellow centerline + white outer lane stripes). Quantize spline length $L$ into $N = \max(1, \text{round}(L / 12.5))$ tiles, subdivide each tile into `4` curved segments (`~3.1 m`), and split seam vertices at each tile boundary to reset $U \to U_{\min}$.
3. **UV-Safe Winding Invariant**: Whenever a quad's winding flips to match an outward normal hint, always permute vertex UVs *together* with vertex positions so lane markings can never rotate 90°.
4. **Level World-Up Frame**: Construct horizontal tangent $\vec{F}(s) = \text{normalize}(P'_x, 0, P'_z)$ and right vector $\vec{R}(s) = (F_z, 0, -F_x)$ (Unity left-handed) so vehicles and characters never experience Frenet torsion roll.

---

## 2. Road-to-Road Intersection Texture Merge Behavior

Naive overlapping splines stamp concrete curbs and white edge stripes directly across perpendicular driving lanes. Hikari Engine enforces a **three-step intersection merge protocol**:

1. **Curb-to-Curb Branch Trimming**: Trim incoming branch segments cleanly back to the main road's outer curb line (`±7.20 m` from the main road centerline). Branch curbs and edge stripes never cross into live lanes.
2. **Dynamic Curb Opening on Main Splines**: Within any T-junction or Y-junction mouth (`open_left_zones` / `open_right_zones`), suppress the outer curb skirt and replace that side's stone curb strip (`V ∈ [0.287, 0.407]`) with **unpainted pure wet asphalt** (`V ∈ [0.48, 0.62]`).
3. **Flush Pure-Wet-Asphalt Intersection Merge Pads**: Bridge every T-junction, Y-merge, and existing-road curb seam using a subdivided quad patch mapped strictly to the native atlas's **unpainted wet-asphalt lane band** (`U ∈ [0.02, 0.56], V ∈ [0.47, 0.64]`) at a `+0.008 m` micro-bias:
   - Double-yellow centerlines terminate cleanly at the intersection box.
   - Wet-asphalt specular reflections flow seamlessly across the entire junction under the same shader.
   - Zero Z-fighting, zero curb strips cutting across lanes, and zero gaps where vehicles or characters can fall.

---

## 3. Seamless Guardrails, Streetlamps & Cross-Spline Clearance

- **Exact Native Pitch**: Measure native prefab bounds before instancing. Official `主城_广场围墙护栏_01` spans **`3.46 m`** along local **`+Z`** at `yaw = 0°`. Sampling at **`3.44 m`** pitch aligned to $\psi = \text{atan2}(F_x, F_z)$ produces continuous post-to-post railings with zero gaps.
- **Global Cross-Spline Prop Clearance**: After all splines emit candidate lamps and railings, reject any prop that falls within **`8.4–8.8 m`** of any *other* spline's centerline, inside an existing road's footprint, inside a junction opening, or across a grounded building waterfront apron.
- **Guarded Terminus Caps**: Degree-1 waterfront overlooks always terminate with continuous `3.44 m` protective railing caps so players can never drive off an unguarded edge into water.

---

## 4. Elevation Alignment, Terrain & Corridor Clearance

- **Flush Plaza Floor & Road Alignment**: In OverField's default scene, `Home_BackGround_Floor` sits at `Y = -0.028 m` while `Home_BackGround_Road_01` sits at `Y = +0.203 m` (`+0.236 m` curb), creating a `26.4 cm` sunken step around the extended courtyard. Raising `主城_背景_地板` by `+0.028 m` (`Y = 0.000 m`) and lowering `Home_BackGround_Road_01` (all LODs + `ColliderCustom`) by `-0.180 m` (`Y = +0.023 m`, curb `+0.056 m`) aligns the extended plaza floor, existing road, and all new spline highways (`Y_ROAD = 0.023 m`) flush without burying surrounding buildings or NPCs.
- **Obstacle & Narrow-Ribbon Clearance**:
  - Audit existing scene coastal walls (`Home_BackGround_Wall` East parapet at `X = 53.3..53.8, Y = 1.66 m`) and narrow `2 m` background ribbons (`Home_BackGround_Road_03`, `Home_BackGround_Road_04` rising to `Y = 2.59 m`) before routing spline corridors.
  - Run an automated post-spline spatial clearance pass (`spline_road_centers.npy` at `2.0 m` spacing, `R_clear = 10.8 m`) that pushes encroaching foliage/rocks outward to `13.0 m` on valid land or deactivates them if over water.
- **Physics & Hierarchy Standards**:
  - Attach dual `MeshCollider`s to every road and seawall chunk: **Layer 21** (drivable/walkable + footstep component) and **Layer 15** (camera collision matching `MainCameraController._CollisionLayers = (1<<15)|(1<<20)`).
  - When patching Unity scenes via UnityPy, commit all added child `Transform`s to a parent's `m_Children` in **one single atomic `save_typetree()`** call (calling `read_typetree()` again on the same object re-reads the original stream and breaks `m_Children` ↔ `m_Father` symmetry, causing `UnityPlayer.dll` startup freezes).

---

## 5. Future Hikari Engine Editor Milestones

1. **Interactive Node/Bezier Gizmos**: Click-to-place graph nodes, tangent handles, live minimum-curvature check ($R_{\min} \ge 1.5 W$), and heightfield snapping.
2. **Procedural Corner Curb Fillets & Crosswalks**: Automatic quadratic Bézier curb fillets at 3-way/4-way intersections with native-atlas crosswalk decals.
3. **Real-Time Terrain & Foliage Masking**: Live heightfield flattening and foliage exclusion brush synchronized to spline widths.
4. **Rail / Tram Profile Preset**: Reuse the identical spline kernel with twin swept steel rails, `0.65 m` instanced sleepers, and switch-tangent branching for transit tracks.
