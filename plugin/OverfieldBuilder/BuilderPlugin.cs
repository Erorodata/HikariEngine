using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using YooAsset;

namespace OverfieldBuilder
{
    [BepInPlugin("com.rozefield.hikariengine", "HikariEngine Native 3D Engine", "3.0.0")]
    public class BuilderPlugin : BasePlugin
    {
        internal static ManualLogSource LogSrc;
        public override void Load()
        {
            LogSrc = Log;
            ClassInjector.RegisterTypeInIl2Cpp<BuilderBehaviour>();
            var go = new GameObject("HikariEngineHost");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<BuilderBehaviour>();
            Log.LogInfo("HikariEngine v3.0 Native 3D Engine loaded! F10=UI | F6=Free-Cam | G/R/S=Blender Transform | Ctrl+G=Play Test");
        }
    }

    internal struct LibraryItem
    {
        public string Category; // Props | NPCs | Animations | Actions | Dialogues
        public string Label;
        public string Kind;     // prop | npc | spawn | chest | trigger | entry | anim | action | dialogue
        public int DefaultId;
        public string AssetOrValue;
        public Color Tint;
    }

    public class BuilderBehaviour : MonoBehaviour
    {
        public BuilderBehaviour(IntPtr ptr) : base(ptr) { }

        private readonly SnowdropHotReload _hotReload = new SnowdropHotReload();
        private readonly BlenderGizmoController _gizmo = new BlenderGizmoController();
        private readonly ViewportGizmo _vpGizmo = new ViewportGizmo();
        private readonly List<HikariEntity> _entities = new List<HikariEntity>();
        private Texture2D _lineTex;

        private bool _uiVisible = true;
        private bool _offlineMode = true; // Auto-boots directly into Offline 3D Engine (zero server required!)
        private bool _autoBootDone = false;
        private float _bootTimer = 0f;
        private float _uiSuppressTimer = 0f;
        private bool _playMode = false; // CryEngine WYSIWYP Play-In-Editor
        private bool _freeCam = false;
        private float _yaw, _pitch;
        private Vector3 _camPos;
        private float _flySpeed = 12f;

        private int _selIdx = -1;
        private int _sceneId = 1;
        private string _packInput = "my_hikari_world";
        private string _sceneInput = "new_map_1";
        private string _customPrefabInput = "";
        private string _searchInput = "";
        private string _status = "Ready — Click 'New Empty Map' to start building offline!";

        // Library tabs & Drag-and-Drop state
        private readonly string[] _libTabs = { "Props", "NPCs", "Animations", "Actions", "Dialogues" };
        private int _libTab = 0;
        private readonly List<LibraryItem> _library = new List<LibraryItem>();
        private LibraryItem? _dragging = null;
        private Vector2 _hierScroll, _inspScroll, _libScroll;

        // Play-Mode Live Dialogue Runner
        private HikariEntity _talkingNpc = null;
        private int _talkLineIdx = 0;

        private GameObject _sandboxRoot;
        private Camera _engineCam;
        private static Shader _urpShader;

        internal static void ApplyUrpColor(GameObject go, Color col)
        {
            if (go == null) return;
            var r = go.GetComponent<Renderer>();
            if (r == null) return;
            if (_urpShader == null)
            {
                string[] cands = {
                    "Universal Render Pipeline/Simple Lit",
                    "Universal Render Pipeline/Lit",
                    "Universal Render Pipeline/Unlit",
                    "Unlit/Color",
                    "Sprites/Default",
                    "Hidden/Internal-Colored"
                };
                foreach (var s in cands) { _urpShader = Shader.Find(s); if (_urpShader != null) break; }
            }
            if (_urpShader != null)
            {
                var mat = new Material(_urpShader);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
                mat.color = col;
                r.sharedMaterial = mat;
            }
            else if (r.material != null)
            {
                r.material.color = col;
            }
        }

        private Camera ActiveCam => _engineCam != null ? _engineCam : Camera.main;

        private void Awake()
        {
            BuildDefaultLibrary();
            _hotReload.StartWatching(_packInput, _sceneInput);
        }

        private void OnDestroy() => _hotReload.Dispose();

        private void BuildDefaultLibrary()
        {
            // Props & World Primitives / OverField YooAsset Prefabs
            _library.Add(new LibraryItem { Category = "Props", Label = "Floor Block", Kind = "prop", DefaultId = 0, AssetOrValue = "PRIM:Cube:4,0.4,4", Tint = new Color(0.45f, 0.50f, 0.58f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Wall Panel", Kind = "prop", DefaultId = 0, AssetOrValue = "PRIM:Cube:4,3,0.4", Tint = new Color(0.62f, 0.66f, 0.72f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Pillar", Kind = "prop", DefaultId = 0, AssetOrValue = "PRIM:Cylinder:0.8,3.5,0.8", Tint = new Color(0.75f, 0.72f, 0.66f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Treasure Chest", Kind = "chest", DefaultId = 2002, AssetOrValue = "PRIM:Cube:1.1,0.8,0.8", Tint = new Color(0.95f, 0.74f, 0.16f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Monster Spawn", Kind = "spawn", DefaultId = 1001, AssetOrValue = "PRIM:Capsule:0.9,1.2,0.9", Tint = new Color(0.92f, 0.28f, 0.34f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Trigger Zone", Kind = "trigger", DefaultId = 900012, AssetOrValue = "PRIM:Sphere:2.5,2.5,2.5", Tint = new Color(0.60f, 0.36f, 0.95f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Map Entry Point", Kind = "entry", DefaultId = 0, AssetOrValue = "PRIM:Cylinder:1.2,0.2,1.2", Tint = new Color(0.18f, 0.84f, 0.48f) });

            // NPCs (drag into 3D scene)
            _library.Add(new LibraryItem { Category = "NPCs", Label = "Mira (Scout)", Kind = "npc", DefaultId = 90001, AssetOrValue = "PRIM:Capsule:0.7,1.0,0.7", Tint = new Color(0.08f, 0.78f, 0.86f) });
            _library.Add(new LibraryItem { Category = "NPCs", Label = "Shopkeeper NPC", Kind = "npc", DefaultId = 90002, AssetOrValue = "PRIM:Capsule:0.7,1.0,0.7", Tint = new Color(0.20f, 0.68f, 0.96f) });
            _library.Add(new LibraryItem { Category = "NPCs", Label = "Quest Giver NPC", Kind = "npc", DefaultId = 90003, AssetOrValue = "PRIM:Capsule:0.7,1.0,0.7", Tint = new Color(0.95f, 0.62f, 0.20f) });
            _library.Add(new LibraryItem { Category = "NPCs", Label = "Guard NPC", Kind = "npc", DefaultId = 90004, AssetOrValue = "PRIM:Capsule:0.7,1.0,0.7", Tint = new Color(0.45f, 0.82f, 0.55f) });

            // Snowdrop Drag-Drop Animations (drop onto Inspector / NPC)
            foreach (var clip in new[] { "Idle", "Wave", "Talk", "Sit", "Cheer", "Walk", "Run", "Attack" })
                _library.Add(new LibraryItem { Category = "Animations", Label = clip, Kind = "anim", AssetOrValue = clip, Tint = new Color(0.30f, 0.72f, 0.95f) });

            // Snowdrop Drag-Drop Actions / Behaviors (drop onto Inspector / NPC)
            foreach (var act in new[] { "Stand", "Patrol", "Shop", "QuestGiver", "TriggerZone", "Teleport" })
                _library.Add(new LibraryItem { Category = "Actions", Label = act, Kind = "action", AssetOrValue = act, Tint = new Color(0.92f, 0.60f, 0.22f) });

            // Snowdrop Drag-Drop Dialogue Presets (drop onto Inspector / NPC)
            _library.Add(new LibraryItem { Category = "Dialogues", Label = "Greeting Dialogue", Kind = "dialogue", DefaultId = 900011, AssetOrValue = "Welcome to our new realm, Captain!", Tint = new Color(0.55f, 0.42f, 0.92f) });
            _library.Add(new LibraryItem { Category = "Dialogues", Label = "Quest Intro Dialogue", Kind = "dialogue", DefaultId = 900012, AssetOrValue = "Monsters appeared past the bridge. Can you help?", Tint = new Color(0.55f, 0.42f, 0.92f) });
            _library.Add(new LibraryItem { Category = "Dialogues", Label = "Shop Welcome", Kind = "dialogue", DefaultId = 900013, AssetOrValue = "Take a look at my finest gear and supplies!", Tint = new Color(0.55f, 0.42f, 0.92f) });
        }

        private HikariEntity Selected => (_selIdx >= 0 && _selIdx < _entities.Count) ? _entities[_selIdx] : null;

        private void Update()
        {
            // Offline-first auto-boot: enter clean 3D engine automatically without needing any game server!
            if (_offlineMode && !_autoBootDone)
            {
                _bootTimer += Time.unscaledDeltaTime;
                if (_bootTimer >= 1.5f)
                {
                    _autoBootDone = true;
                    CreateEmptyMap();
                    _status = "Offline 3D Engine Ready (no server required) — Drag & drop Assets/NPCs from Library!";
                }
            }
            if (_offlineMode && _autoBootDone)
            {
                _uiSuppressTimer += Time.unscaledDeltaTime;
                if (_uiSuppressTimer >= 1.0f)
                {
                    _uiSuppressTimer = 0f;
                    SuppressGameLoginPopups();
                }
            }

            if (Input.GetKeyDown(KeyCode.F10)) _uiVisible = !_uiVisible;
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.G))
            {
                _playMode = !_playMode;
                _talkingNpc = null;
                _status = _playMode ? "PLAY TEST (WYSIWYP): Move near any NPC & press E to talk! Ctrl+G to return." : "Returned to Editor Mode";
            }

            // Snowdrop Live Hot-Reload check (zero restart!)
            if (_hotReload.ConsumeHotReloadReady())
                HotReloadSceneInPlace();

            if (_playMode)
            {
                UpdateFreeCam();
                UpdatePlayModeInteract();
                return;
            }

            bool typingInText = GUIUtility.keyboardControl != 0;

            if (Input.GetKeyDown(KeyCode.F6) && !typingInText) ToggleFreeCam();
            if (_freeCam) UpdateFreeCam();

            // Blender-style modal transforms (G / R / S + X/Y/Z + Ctrl snap)
            _gizmo.Update(Selected, !typingInText && !_dragging.HasValue);

            if (!typingInText && !_gizmo.IsModalActive)
            {
                if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.Z))
                    _status = _gizmo.PerformUndo();

                if ((Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && Input.GetKeyDown(KeyCode.D) && Selected != null)
                {
                    var dup = DuplicateEntity(Selected);
                    _gizmo.BeginModal(dup, GizmoMode.Grab);
                    _status = $"Duplicated {dup.Name} (move mouse & click to place)";
                }

                if (Input.GetKeyDown(KeyCode.F) && Selected != null && Selected.Instance != null)
                    FocusCameraOn(Selected.Instance.transform.position);

                if (Input.GetKeyDown(KeyCode.Delete) && Selected != null)
                    DeleteSelected();

                // Left-click in 3D viewport to select placed entity
                if (Input.GetMouseButtonDown(0) && !_dragging.HasValue && IsMouseInViewport())
                    TrySelectEntityAtMouse();
            }

            // Handle Drag-and-Drop release from Library onto 3D Viewport or Right Inspector
            if (_dragging.HasValue && Input.GetMouseButtonUp(0))
            {
                CompleteDragDrop(_dragging.Value);
                _dragging = null;
            }
        }

        private bool IsMouseInViewport()
        {
            if (!_uiVisible) return true;
            Vector2 m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            return m.x > 234 && m.x < Screen.width - 324 && m.y > 46 && m.y < Screen.height - 186;
        }

        private bool IsMouseInInspector()
        {
            if (!_uiVisible) return false;
            Vector2 m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            return m.x >= Screen.width - 324 && m.y > 46 && m.y < Screen.height - 186;
        }

        private void CompleteDragDrop(LibraryItem item)
        {
            // Dropping a Component (Animation / Action / Dialogue) onto Inspector or selected entity
            if (item.Kind == "anim" || item.Kind == "action" || item.Kind == "dialogue")
            {
                var ent = Selected;
                if (ent == null) { _status = "Select an Entity/NPC first before dropping a Component!"; return; }
                if (item.Kind == "anim") { ent.HasAnimation = true; ent.AnimationClip = item.AssetOrValue; ent.ApplyAnimation(); _status = $"Attached Animation '{item.Label}' -> {ent.Name}"; }
                else if (item.Kind == "action") { ent.HasAction = true; ent.ActionType = item.AssetOrValue; _status = $"Attached Action '{item.Label}' -> {ent.Name}"; }
                else if (item.Kind == "dialogue")
                {
                    ent.HasDialogue = true;
                    ent.DialogueId = item.DefaultId;
                    if (ent.Lines.Count == 0)
                        ent.Lines.Add(new HikariDialogueLine { Speaker = ent.Name, Text = item.AssetOrValue, End = true });
                    _status = $"Attached Dialogue '{item.Label}' -> {ent.Name}";
                }
                return;
            }

            // Dropping a 3D Prop / NPC / Chest / Trigger into the 3D Viewport
            if (IsMouseInViewport() || !IsMouseInInspector())
            {
                Vector3 dropPos = RaycastFromMouse();
                var ent = SpawnEntityFromItem(item, dropPos);
                _selIdx = _entities.IndexOf(ent);
                _status = $"Dropped {ent.Name} at ({(int)(dropPos.x * 100)}, {(int)(dropPos.y * 100)}, {(int)(dropPos.z * 100)}) — press G/R/S to transform!";
            }
        }

        private Vector3 RaycastFromMouse()
        {
            var cam = ActiveCam;
            if (cam == null) return Vector3.zero;
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            if (Physics.Raycast(ray, out RaycastHit hit, 200f)) return hit.point;
            return cam.transform.position + ray.direction * 8f;
        }

        private void TrySelectEntityAtMouse()
        {
            var cam = ActiveCam;
            if (cam == null) return;
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            if (!Physics.Raycast(ray, out RaycastHit hit, 200f) || hit.collider == null) return;
            Transform t = hit.collider.transform;
            for (int i = 0; i < _entities.Count; i++)
            {
                if (_entities[i].Instance != null && (t == _entities[i].Instance.transform || t.IsChildOf(_entities[i].Instance.transform)))
                {
                    _selIdx = i;
                    _status = $"Selected {_entities[i].Name}";
                    return;
                }
            }
        }

        private HikariEntity SpawnEntityFromItem(LibraryItem item, Vector3 pos)
        {
            var ent = new HikariEntity
            {
                Name = $"{item.Label} {_entities.Count + 1}",
                Kind = item.Kind,
                TargetId = item.DefaultId > 0 ? item.DefaultId : 90001 + _entities.Count,
                PrefabPath = item.AssetOrValue,
                Pos = pos,
                RotEuler = Vector3.zero,
                Scale = Vector3.one,
                HasCollider = item.Kind != "trigger",
                HasAnimation = item.Kind == "npc",
                HasAction = item.Kind == "npc" || item.Kind == "trigger",
                ActionType = item.Kind == "trigger" ? "TriggerZone" : "Stand",
                HasDialogue = item.Kind == "npc",
                DialogueId = 900011 + _entities.Count,
            };
            if (ent.HasDialogue)
                ent.Lines.Add(new HikariDialogueLine { Speaker = ent.Name, Text = "Hello, Captain! Edit my dialogue in the Inspector.", End = true });

            BuildInstanceForEntity(ent, item.Tint);
            _entities.Add(ent);
            return ent;
        }

        private void BuildInstanceForEntity(HikariEntity ent, Color fallbackTint)
        {
            if (ent.Instance != null) UnityEngine.Object.Destroy(ent.Instance);
            GameObject go = null;

            if (!string.IsNullOrWhiteSpace(ent.PrefabPath) && !ent.PrefabPath.StartsWith("PRIM:"))
            {
                try
                {
                    var h = YooAssets.LoadAssetSync<GameObject>(ent.PrefabPath.Trim());
                    var prefab = h?.AssetObject?.TryCast<GameObject>();
                    if (prefab != null) go = UnityEngine.Object.Instantiate(prefab, ent.Pos, Quaternion.Euler(ent.RotEuler));
                }
                catch { }
            }

            if (go == null)
            {
                PrimitiveType pt = PrimitiveType.Cube;
                Vector3 defScale = Vector3.one;
                if (ent.PrefabPath.StartsWith("PRIM:"))
                {
                    var parts = ent.PrefabPath.Split(':');
                    if (parts.Length >= 2 && Enum.TryParse(parts[1], out PrimitiveType parsed)) pt = parsed;
                    if (parts.Length >= 3)
                    {
                        var sc = parts[2].Split(',');
                        if (sc.Length == 3 &&
                            float.TryParse(sc[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sx) &&
                            float.TryParse(sc[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sy) &&
                            float.TryParse(sc[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sz))
                            defScale = new Vector3(sx, sy, sz);
                    }
                }
                go = GameObject.CreatePrimitive(pt);
                go.layer = 0;
                if (ent.Scale == Vector3.one) ent.Scale = defScale;
                go.transform.position = ent.Pos + Vector3.up * (ent.Scale.y * 0.5f);
                ent.Pos = go.transform.position;
                ApplyUrpColor(go, fallbackTint);
            }

            go.name = $"Hikari_{ent.Name}";
            ent.Instance = go;
            ent.ApplyToInstance();
        }

        private HikariEntity DuplicateEntity(HikariEntity src)
        {
            src.SyncFromInstance();
            var dup = new HikariEntity
            {
                Name = src.Name + " Copy",
                Kind = src.Kind,
                TargetId = src.TargetId + 1,
                PrefabPath = src.PrefabPath,
                Pos = src.Pos + new Vector3(1f, 0f, 0f),
                RotEuler = src.RotEuler,
                Scale = src.Scale,
                HasCollider = src.HasCollider,
                HasAnimation = src.HasAnimation,
                AnimationClip = src.AnimationClip,
                HasAction = src.HasAction,
                ActionType = src.ActionType,
                ActionRadius = src.ActionRadius,
                ActionCount = src.ActionCount,
                HasDialogue = src.HasDialogue,
                DialogueId = src.DialogueId + 1,
            };
            foreach (var l in src.Lines) dup.Lines.Add(new HikariDialogueLine { Speaker = l.Speaker, Text = l.Text, End = l.End });
            Color tint = Color.cyan;
            var sr = src.Instance?.GetComponent<Renderer>();
            if (sr != null && sr.material != null) tint = sr.material.color;
            BuildInstanceForEntity(dup, tint);
            _entities.Add(dup);
            _selIdx = _entities.Count - 1;
            return dup;
        }

        private void DeleteSelected()
        {
            var e = Selected;
            if (e == null) return;
            if (e.Instance != null) UnityEngine.Object.Destroy(e.Instance);
            _entities.RemoveAt(_selIdx);
            _selIdx = Math.Min(_selIdx, _entities.Count - 1);
            _status = $"Deleted {e.Name}";
        }

        private void HotReloadSceneInPlace()
        {
            var loaded = _hotReload.LoadScene();
            var byUid = new Dictionary<string, HikariEntity>();
            foreach (var e in _entities) byUid[e.Uid] = e;

            var nextList = new List<HikariEntity>();
            foreach (var ne in loaded)
            {
                if (byUid.TryGetValue(ne.Uid, out var existing) && existing.Instance != null)
                {
                    existing.Name = ne.Name;
                    existing.Pos = ne.Pos; existing.RotEuler = ne.RotEuler; existing.Scale = ne.Scale;
                    existing.HasCollider = ne.HasCollider;
                    existing.HasAnimation = ne.HasAnimation; existing.AnimationClip = ne.AnimationClip;
                    existing.HasAction = ne.HasAction; existing.ActionType = ne.ActionType;
                    existing.HasDialogue = ne.HasDialogue; existing.DialogueId = ne.DialogueId; existing.Lines = ne.Lines;
                    existing.ApplyToInstance();
                    nextList.Add(existing);
                    byUid.Remove(ne.Uid);
                }
                else
                {
                    BuildInstanceForEntity(ne, new Color(0.15f, 0.78f, 0.86f));
                    nextList.Add(ne);
                }
            }
            foreach (var removed in byUid.Values) if (removed.Instance != null) UnityEngine.Object.Destroy(removed.Instance);
            _entities.Clear();
            _entities.AddRange(nextList);
            if (_selIdx >= _entities.Count) _selIdx = _entities.Count - 1;
            _status = $"[Snowdrop Hot-Reload] {_hotReload.LastEvent}";
        }

        private void SuppressGameLoginPopups()
        {
            try
            {
                foreach (var cv in UnityEngine.Object.FindObjectsOfType<GameObject>())
                {
                    if (cv == null || !cv.activeInHierarchy || cv.name.StartsWith("Hikari")) continue;
                    string n = cv.name.ToLowerInvariant();
                    if (n.Contains("canvas") || n.Contains("uiroot") || n.Contains("login") || n.Contains("splash") || n.Contains("tip") || n.Contains("popup") || n.Contains("loading"))
                        cv.SetActive(false);
                }
            }
            catch { }
        }

        private void CreateEmptyMap()
        {
            try
            {
                if (_sandboxRoot != null) UnityEngine.Object.Destroy(_sandboxRoot);
                SuppressGameLoginPopups();

                _sandboxRoot = new GameObject("HikariSandboxWorld");
                UnityEngine.Object.DontDestroyOnLoad(_sandboxRoot);

                // Disable any game title/UI cameras so our dedicated HikariEngine URP camera renders cleanly
                foreach (var oldCam in UnityEngine.Object.FindObjectsOfType<Camera>())
                {
                    if (oldCam != null && !oldCam.gameObject.name.StartsWith("Hikari"))
                        oldCam.enabled = false;
                }

                // Ground plane (150m x 150m) with URP material + collider for raycast placement
                var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "HikariSandboxGround";
                ground.layer = 0;
                ground.transform.SetParent(_sandboxRoot.transform, false);
                ground.transform.localScale = new Vector3(15f, 1f, 15f);
                ApplyUrpColor(ground, new Color(0.18f, 0.21f, 0.26f, 1f));

                // Blender-style 3D World Grid (2m spacing, -20m..+20m) + Red X / Blue Z origin axes
                for (int g = -20; g <= 20; g += 2)
                {
                    var lx = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    lx.name = $"HikariGridX_{g}"; lx.layer = 0;
                    var cx = lx.GetComponent<Collider>(); if (cx != null) UnityEngine.Object.Destroy(cx);
                    lx.transform.SetParent(_sandboxRoot.transform, false);
                    lx.transform.position = new Vector3(0f, 0.015f, g);
                    lx.transform.localScale = new Vector3(40f, 0.01f, g == 0 ? 0.08f : 0.03f);
                    ApplyUrpColor(lx, g == 0 ? new Color(0.85f, 0.25f, 0.28f, 1f) : new Color(0.30f, 0.35f, 0.43f, 1f));

                    var lz = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    lz.name = $"HikariGridZ_{g}"; lz.layer = 0;
                    var cz = lz.GetComponent<Collider>(); if (cz != null) UnityEngine.Object.Destroy(cz);
                    lz.transform.SetParent(_sandboxRoot.transform, false);
                    lz.transform.position = new Vector3(g, 0.015f, 0f);
                    lz.transform.localScale = new Vector3(g == 0 ? 0.08f : 0.03f, 0.01f, 40f);
                    ApplyUrpColor(lz, g == 0 ? new Color(0.25f, 0.52f, 0.92f, 1f) : new Color(0.30f, 0.35f, 0.43f, 1f));
                }

                // Clean directional sunlight
                var sun = new GameObject("HikariSandboxSun");
                sun.transform.SetParent(_sandboxRoot.transform, false);
                sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
                var lt = sun.AddComponent<Light>();
                lt.type = LightType.Directional; lt.intensity = 1.35f; lt.color = Color.white;

                // Dedicated HikariEngine Camera (cullingMask = Everything, depth = 99)
                var cg = new GameObject("HikariEngineCamera");
                cg.tag = "MainCamera";
                cg.transform.SetParent(_sandboxRoot.transform, false);
                _engineCam = cg.AddComponent<Camera>();
                _engineCam.clearFlags = CameraClearFlags.SolidColor;
                _engineCam.backgroundColor = new Color(0.11f, 0.14f, 0.19f, 1f);
                _engineCam.cullingMask = ~0;
                _engineCam.nearClipPlane = 0.1f;
                _engineCam.farClipPlane = 1000f;
                _engineCam.depth = 99f;
                _engineCam.fieldOfView = 60f;
                _engineCam.transform.position = new Vector3(0f, 7f, -14f);
                _engineCam.transform.LookAt(Vector3.zero);
                if (!_freeCam) ToggleFreeCam();
                _camPos = _engineCam.transform.position;
                _yaw = _engineCam.transform.eulerAngles.y;
                _pitch = _engineCam.transform.eulerAngles.x;

                _status = "Empty 3D Map ready (URP Grid Active)! Drag & drop Assets or NPCs into the scene.";
            }
            catch (Exception ex) { _status = $"Empty Map err: {ex.Message}"; }
        }

        private void FocusCameraOn(Vector3 target)
        {
            var cam = ActiveCam;
            if (cam == null) return;
            if (!_freeCam) ToggleFreeCam();
            _camPos = target + new Vector3(0f, 3f, -6f);
            cam.transform.position = _camPos;
            cam.transform.LookAt(target);
            _yaw = cam.transform.eulerAngles.y;
            _pitch = cam.transform.eulerAngles.x;
        }

        private void ToggleFreeCam()
        {
            var cam = ActiveCam;
            if (cam == null) return;
            _freeCam = !_freeCam;
            if (_freeCam)
            {
                _camPos = cam.transform.position;
                var e = cam.transform.eulerAngles;
                _yaw = e.y;
                _pitch = e.x > 180f ? e.x - 360f : e.x;
            }
        }

        private void UpdateFreeCam()
        {
            var cam = ActiveCam;
            if (cam == null) return;
            if (Input.GetMouseButton(1))
            {
                _yaw += Input.GetAxis("Mouse X") * 3.0f;
                _pitch = Mathf.Clamp(_pitch - Input.GetAxis("Mouse Y") * 3.0f, -85f, 85f);
            }
            var rot = Quaternion.Euler(_pitch, _yaw, 0f);
            float spd = _flySpeed * (Input.GetKey(KeyCode.LeftShift) ? 3.0f : 1.0f) * Time.unscaledDeltaTime;
            Vector3 dir = Vector3.zero;
            if (Input.GetKey(KeyCode.W)) dir += rot * Vector3.forward;
            if (Input.GetKey(KeyCode.S)) dir -= rot * Vector3.forward;
            if (Input.GetKey(KeyCode.D)) dir += rot * Vector3.right;
            if (Input.GetKey(KeyCode.A)) dir -= rot * Vector3.right;
            if (Input.GetKey(KeyCode.Space)) dir += Vector3.up;
            if (Input.GetKey(KeyCode.LeftControl)) dir -= Vector3.up;
            _camPos += dir * spd;
            cam.transform.position = _camPos;
            cam.transform.rotation = rot;
        }

        private void UpdatePlayModeInteract()
        {
            if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.F))
            {
                if (_talkingNpc != null)
                {
                    _talkLineIdx++;
                    if (_talkLineIdx >= _talkingNpc.Lines.Count) { _talkingNpc = null; _talkLineIdx = 0; }
                    return;
                }
                var cam = ActiveCam;
                if (cam == null) return;
                HikariEntity best = null; float bestDist = 6f;
                foreach (var e in _entities)
                {
                    if (!e.HasDialogue || e.Lines.Count == 0 || e.Instance == null) continue;
                    float d = Vector3.Distance(cam.transform.position, e.Instance.transform.position);
                    if (d < bestDist) { bestDist = d; best = e; }
                }
                if (best != null) { _talkingNpc = best; _talkLineIdx = 0; }
            }
        }

        private void DrawLine2D(Vector2 a, Vector2 b, Color col, float width)
        {
            if (_lineTex == null) { _lineTex = new Texture2D(1, 1); _lineTex.SetPixel(0, 0, Color.white); _lineTex.Apply(); }
            Vector2 d = b - a; float len = d.magnitude;
            if (len < 1f) return;
            var pc = GUI.color; var pm = GUI.matrix;
            GUI.color = col;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), _lineTex);
            GUI.matrix = pm; GUI.color = pc;
        }

        private void DrawLine3D(Camera cam, Vector3 wa, Vector3 wb, Color col, float width = 1.4f)
        {
            Vector3 sa = cam.WorldToScreenPoint(wa), sb = cam.WorldToScreenPoint(wb);
            if (sa.z <= 0.1f || sb.z <= 0.1f) return;
            DrawLine2D(new Vector2(sa.x, Screen.height - sa.y), new Vector2(sb.x, Screen.height - sb.y), col, width);
        }

        private void Draw3DOverlayGridAndEntities(Camera cam)
        {
            if (cam == null) return;
            // 1. URP-proof Blender 3D perspective grid (-20m..+20m, 2m spacing)
            for (int g = -20; g <= 20; g += 2)
            {
                Color cx = g == 0 ? new Color(0.95f, 0.28f, 0.32f, 0.85f) : new Color(0.45f, 0.52f, 0.64f, 0.28f);
                Color cz = g == 0 ? new Color(0.28f, 0.58f, 0.98f, 0.85f) : new Color(0.45f, 0.52f, 0.64f, 0.28f);
                DrawLine3D(cam, new Vector3(-20f, 0f, g), new Vector3(20f, 0f, g), cx, g == 0 ? 2.2f : 1.0f);
                DrawLine3D(cam, new Vector3(g, 0f, -20f), new Vector3(g, 0f, 20f), cz, g == 0 ? 2.2f : 1.0f);
            }

            // 2. Crisp 3D wireframe bounding boxes + labels for every placed entity
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (e.Instance == null) continue;
                bool isSel = (i == _selIdx);
                Color col = isSel ? new Color(1f, 0.88f, 0.25f, 0.95f) : (e.Kind switch
                {
                    "npc" => new Color(0.12f, 0.88f, 0.96f, 0.9f),
                    "spawn" => new Color(0.98f, 0.32f, 0.38f, 0.9f),
                    "chest" => new Color(0.98f, 0.78f, 0.20f, 0.9f),
                    "trigger" => new Color(0.68f, 0.42f, 1f, 0.9f),
                    "entry" => new Color(0.24f, 0.92f, 0.54f, 0.9f),
                    _ => new Color(0.75f, 0.82f, 0.92f, 0.85f)
                });
                var t = e.Instance.transform;
                Vector3 hs = Vector3.one * 0.5f;
                Vector3[] c = new Vector3[8];
                for (int k = 0; k < 8; k++)
                    c[k] = t.TransformPoint(new Vector3((k & 1) == 0 ? -hs.x : hs.x, (k & 2) == 0 ? -hs.y : hs.y, (k & 4) == 0 ? -hs.z : hs.z));
                int[,] edges = { {0,1},{1,3},{3,2},{2,0}, {4,5},{5,7},{7,6},{6,4}, {0,4},{1,5},{2,6},{3,7} };
                float lw = isSel ? 2.2f : (e.HasCollider ? 1.5f : 1.0f);
                for (int ed = 0; ed < 12; ed++) DrawLine3D(cam, c[edges[ed, 0]], c[edges[ed, 1]], col, lw);

                Vector3 lp = cam.WorldToScreenPoint(t.position + Vector3.up * (t.localScale.y * 0.65f + 0.35f));
                if (lp.z > 0.1f)
                    GUI.Label(new Rect(lp.x - 65, Screen.height - lp.y - 12, 160, 22), $"{e.Name}{(e.HasCollider ? "" : " [NoCol]")}");
            }
        }

        private void OnGUI()
        {
            var cam = ActiveCam;
            if (cam != null) Draw3DOverlayGridAndEntities(cam);

            if (_playMode) { DrawPlayModeHUD(); return; }
            if (!_uiVisible) return;

            // Interactive Umbrella/Parasol-proven ViewportGizmo (draggable RGB arrows / rings / scale ring!)
            if (Selected != null && Selected.Instance != null && cam != null && !_gizmo.IsModalActive)
            {
                if (_vpGizmo.DrawAndHandle(Selected.Instance.transform, cam))
                    Selected.SyncFromInstance();
            }

            float sw = Screen.width, sh = Screen.height;
            DrawTopBar(sw);
            DrawHierarchyDock(sh);
            DrawInspectorDock(sw, sh);
            DrawLibraryDock(sw, sh);

            // Blender Modal Transform Banner
            if (_gizmo.IsModalActive)
                GUI.Box(new Rect(sw * 0.5f - 280, 54, 560, 28), _gizmo.StatusHint);

            // Floating Drag-and-Drop Ghost Badge
            if (_dragging.HasValue)
            {
                var mp = Event.current.mousePosition;
                GUI.Box(new Rect(mp.x + 12, mp.y + 8, 190, 26), $"Drop: {_dragging.Value.Label}");
            }
        }

        private void DrawTopBar(float sw)
        {
            GUI.Box(new Rect(0, 0, sw, 44), "");
            float x = 10;
            GUI.Label(new Rect(x, 12, 175, 22), "HikariEngine v3.1 Offline"); x += 178;
            if (GUI.Button(new Rect(x, 8, 124, 28), "+ New Empty Map")) { _offlineMode = true; CreateEmptyMap(); } x += 130;
            if (GUI.Button(new Rect(x, 8, 118, 28), "Save & Export")) { _hotReload.StartWatching(_packInput, _sceneInput); _hotReload.SaveSceneAndExport(_entities, _sceneId); _status = _hotReload.LastEvent; } x += 124;
            if (GUI.Button(new Rect(x, 8, 110, 28), "Load Scene")) { _hotReload.StartWatching(_packInput, _sceneInput); HotReloadSceneInPlace(); } x += 116;
            if (GUI.Button(new Rect(x, 8, 136, 28), _hotReload.Enabled ? "Hot-Reload: ON" : "Hot-Reload: OFF")) _hotReload.Enabled = !_hotReload.Enabled; x += 142;
            if (GUI.Button(new Rect(x, 8, 126, 28), "Play Test (Ctrl+G)")) { _playMode = true; _talkingNpc = null; } x += 132;
            GUI.Label(new Rect(x, 12, 42, 22), "Pack:"); x += 40;
            _packInput = GUI.TextField(new Rect(x, 10, 120, 24), _packInput); x += 126;
            GUI.Label(new Rect(x, 12, 44, 22), "Map:"); x += 44;
            _sceneInput = GUI.TextField(new Rect(x, 10, 110, 24), _sceneInput);
        }

        private void DrawHierarchyDock(float sh)
        {
            Rect r = new Rect(0, 44, 232, sh - 228);
            GUI.Box(r, $"Scene Hierarchy ({_entities.Count})");
            _hierScroll = GUI.BeginScrollView(new Rect(6, 70, 220, r.height - 62), _hierScroll, new Rect(0, 0, 200, Math.Max(200, _entities.Count * 28 + 10)));
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                string prefix = i == _selIdx ? "> " : "  ";
                if (GUI.Button(new Rect(2, i * 28, 196, 24), $"{prefix}[{e.Kind}] {e.Name}"))
                    _selIdx = i;
            }
            GUI.EndScrollView();
            if (GUI.Button(new Rect(8, r.yMax - 30, 104, 24), "Dup (Shift+D)") && Selected != null) DuplicateEntity(Selected);
            if (GUI.Button(new Rect(118, r.yMax - 30, 104, 24), "Delete") && Selected != null) DeleteSelected();
        }

        private void DrawInspectorDock(float sw, float sh)
        {
            Rect r = new Rect(sw - 322, 44, 322, sh - 228);
            GUI.Box(r, "Snowdrop Component Inspector");
            var e = Selected;
            if (e == null)
            {
                GUI.Label(new Rect(r.x + 14, r.y + 40, 290, 90), "Select an entity in the 3D scene or Hierarchy.\n\nTip: Drag & drop Props/NPCs from the bottom Library into the 3D viewport, or drag Animations/Actions/Dialogues onto this Inspector!");
                return;
            }

            _inspScroll = GUI.BeginScrollView(new Rect(r.x + 6, r.y + 26, 310, r.height - 34), _inspScroll, new Rect(0, 0, 288, 720));
            float y = 4, w = 284;

            GUI.Label(new Rect(4, y, 50, 20), "Name:"); e.Name = GUI.TextField(new Rect(56, y, w - 56, 21), e.Name); y += 26;
            GUI.Label(new Rect(4, y, 50, 20), "ID:");
            string idStr = GUI.TextField(new Rect(56, y, 90, 21), e.TargetId.ToString());
            if (int.TryParse(idStr, out int nid)) e.TargetId = nid;
            if (GUI.Button(new Rect(152, y, 132, 22), $"Collider: {(e.HasCollider ? "ON" : "OFF")}")) { e.HasCollider = !e.HasCollider; e.ApplyCollider(); }
            y += 28;

            // Blender Transform Component
            e.SyncFromInstance();
            GUI.Label(new Rect(4, y, w, 20), $"Transform  X:{e.Pos.x:0.0}  Y:{e.Pos.y:0.0}  Z:{e.Pos.z:0.0}"); y += 22;
            if (GUI.Button(new Rect(4, y, 90, 24), (_vpGizmo.Mode == 0 ? "* " : "") + "Move (G)")) { _vpGizmo.Mode = 0; _gizmo.BeginModal(e, GizmoMode.Grab); }
            if (GUI.Button(new Rect(98, y, 90, 24), (_vpGizmo.Mode == 1 ? "* " : "") + "Rotate (R)")) { _vpGizmo.Mode = 1; _gizmo.BeginModal(e, GizmoMode.Rotate); }
            if (GUI.Button(new Rect(192, y, 92, 24), (_vpGizmo.Mode == 2 ? "* " : "") + "Scale (S)")) { _vpGizmo.Mode = 2; _gizmo.BeginModal(e, GizmoMode.Scale); }
            y += 32;

            // Animation Component (Snowdrop Slot)
            GUI.Box(new Rect(4, y, w, 54), "");
            if (GUI.Button(new Rect(10, y + 4, 150, 22), e.HasAnimation ? "[v] Animation Comp" : "[+] Add Animation")) e.HasAnimation = !e.HasAnimation;
            if (e.HasAnimation)
            {
                e.AnimationClip = GUI.TextField(new Rect(10, y + 29, 190, 21), e.AnimationClip);
                if (GUI.Button(new Rect(206, y + 28, 76, 22), "Play")) e.ApplyAnimation();
            }
            y += 60;

            // Action / Behavior Component (Snowdrop Slot)
            GUI.Box(new Rect(4, y, w, 54), "");
            if (GUI.Button(new Rect(10, y + 4, 150, 22), e.HasAction ? "[v] Action Component" : "[+] Add Action")) e.HasAction = !e.HasAction;
            if (e.HasAction)
            {
                e.ActionType = GUI.TextField(new Rect(10, y + 29, 160, 21), e.ActionType);
                GUI.Label(new Rect(176, y + 29, 44, 20), "Rad:");
                string rs = GUI.TextField(new Rect(220, y + 29, 60, 21), e.ActionRadius.ToString("0.0"));
                if (float.TryParse(rs, out float nr)) e.ActionRadius = nr;
            }
            y += 60;

            // Dialogue Component (Snowdrop Story Slot — type directly!)
            GUI.Box(new Rect(4, y, w, 340), "");
            if (GUI.Button(new Rect(10, y + 4, 160, 22), e.HasDialogue ? "[v] Dialogue Component" : "[+] Add Dialogue"))
            {
                e.HasDialogue = !e.HasDialogue;
                if (e.HasDialogue && e.Lines.Count == 0) e.Lines.Add(new HikariDialogueLine { Speaker = e.Name, Text = "Hello!", End = true });
            }
            if (e.HasDialogue)
            {
                if (GUI.Button(new Rect(182, y + 4, 98, 22), "+ Add Line"))
                    e.Lines.Add(new HikariDialogueLine { Speaker = e.Name, Text = "", End = true });
                float ly = y + 32;
                for (int i = 0; i < e.Lines.Count && ly < y + 315; i++)
                {
                    var ln = e.Lines[i];
                    ln.Speaker = GUI.TextField(new Rect(10, ly, 90, 20), ln.Speaker);
                    if (GUI.Button(new Rect(254, ly, 26, 20), "X")) { e.Lines.RemoveAt(i); break; }
                    ly += 22;
                    ln.Text = GUI.TextArea(new Rect(10, ly, 270, 38), ln.Text);
                    ly += 44;
                }
            }
            GUI.EndScrollView();
        }

        private void DrawLibraryDock(float sw, float sh)
        {
            Rect r = new Rect(0, sh - 184, sw, 184);
            GUI.Box(r, "");
            float tx = 10;
            for (int i = 0; i < _libTabs.Length; i++)
            {
                if (GUI.Button(new Rect(tx, r.y + 6, 98, 24), (_libTab == i ? "* " : "") + _libTabs[i])) _libTab = i;
                tx += 104;
            }
            GUI.Label(new Rect(tx + 8, r.y + 8, 52, 20), "Search:");
            _searchInput = GUI.TextField(new Rect(tx + 62, r.y + 6, 150, 22), _searchInput);
            GUI.Label(new Rect(tx + 220, r.y + 8, 76, 20), "Yoo Prefab:");
            _customPrefabInput = GUI.TextField(new Rect(tx + 296, r.y + 6, 220, 22), _customPrefabInput);
            if (GUI.Button(new Rect(tx + 522, r.y + 6, 92, 24), "Spawn Yoo") && !string.IsNullOrWhiteSpace(_customPrefabInput))
            {
                var it = new LibraryItem { Category = "Props", Label = "YooPrefab", Kind = "prop", AssetOrValue = _customPrefabInput.Trim(), Tint = Color.white };
                var cam = Camera.main;
                Vector3 p = cam != null ? cam.transform.position + cam.transform.forward * 6f : Vector3.zero;
                var ent = SpawnEntityFromItem(it, p);
                _selIdx = _entities.IndexOf(ent);
            }

            // Drag-and-Drop Asset Cards
            string tabName = _libTabs[_libTab];
            var items = new List<LibraryItem>();
            foreach (var it in _library)
            {
                if (it.Category != tabName) continue;
                if (!string.IsNullOrEmpty(_searchInput) && !it.Label.ToLowerInvariant().Contains(_searchInput.ToLowerInvariant())) continue;
                items.Add(it);
            }

            _libScroll = GUI.BeginScrollView(new Rect(8, r.y + 36, sw - 16, 114), _libScroll, new Rect(0, 0, Math.Max(sw - 32, items.Count * 138), 96));
            for (int i = 0; i < items.Count; i++)
            {
                Rect card = new Rect(i * 136 + 4, 4, 128, 86);
                GUI.Box(card, "");
                GUI.Label(new Rect(card.x + 8, card.y + 10, 112, 38), items[i].Label);
                GUI.Label(new Rect(card.x + 8, card.y + 52, 112, 22), $"Drag [{items[i].Kind}]");
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && card.Contains(Event.current.mousePosition))
                {
                    _dragging = items[i];
                    Event.current.Use();
                }
            }
            GUI.EndScrollView();

            GUI.Label(new Rect(10, sh - 26, sw - 20, 22), $"Status: {_status}   |   Hot-Reload: {_hotReload.LastEvent}");
        }

        private void DrawPlayModeHUD()
        {
            float sw = Screen.width, sh = Screen.height;
            GUI.Box(new Rect(sw * 0.5f - 210, 12, 420, 30), "PLAY TEST (WYSIWYP) — WASD Move | E = Talk to NPC | Ctrl+G = Editor");
            if (_talkingNpc != null && _talkLineIdx < _talkingNpc.Lines.Count)
            {
                var ln = _talkingNpc.Lines[_talkLineIdx];
                GUI.Box(new Rect(sw * 0.5f - 320, sh - 160, 640, 130), "");
                GUI.Label(new Rect(sw * 0.5f - 300, sh - 148, 600, 24), $"[{ln.Speaker}]");
                GUI.Label(new Rect(sw * 0.5f - 300, sh - 120, 600, 56), ln.Text);
                if (GUI.Button(new Rect(sw * 0.5f + 190, sh - 62, 110, 26), "Next (E)"))
                {
                    _talkLineIdx++;
                    if (_talkLineIdx >= _talkingNpc.Lines.Count) { _talkingNpc = null; _talkLineIdx = 0; }
                }
            }
        }
    }
}
