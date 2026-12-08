using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.SceneManagement;
using YooAsset;

namespace OverfieldBuilder
{
    [BepInPlugin("com.rozefield.hikariengine", "HikariEngine Native 3D Engine", "4.0.0")]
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
            Log.LogInfo("HikariEngine v4.0 Native 3D Engine loaded (No Web, Default Top-Down Camera, OverField Asset Position Edit & Add/Remove Items).");
        }
    }

    internal struct LibraryItem
    {
        public string Category; // OverField | Props | NPCs | Animations | Actions | Dialogues
        public string Label;
        public string Kind;     // prop | npc | spawn | chest | trigger | entry | anim | action | dialogue
        public int DefaultId;
        public string AssetOrValue;
        public Color Tint;
    }

    internal struct OverfieldMapEntry
    {
        public string Label;
        public int SceneId;
        public string ScenePath;
        public Vector3 DefaultTopDownCenter;
    }

    internal struct SceneAssetRef
    {
        public string Name;
        public string Path;
        public GameObject Go;
    }

    public class BuilderBehaviour : MonoBehaviour
    {
        public BuilderBehaviour(IntPtr ptr) : base(ptr) { }

        private readonly SnowdropHotReload _hotReload = new SnowdropHotReload();
        private readonly BlenderGizmoController _gizmo = new BlenderGizmoController();
        private readonly ViewportGizmo _vpGizmo = new ViewportGizmo();
        private readonly List<HikariEntity> _entities = new List<HikariEntity>();
        private readonly List<RemovedOverfieldAsset> _removedAssets = new List<RemovedOverfieldAsset>();
        private readonly List<SceneAssetRef> _scannedOverfieldAssets = new List<SceneAssetRef>();
        private readonly Stack<RemovedOverfieldAsset> _removedUndo = new Stack<RemovedOverfieldAsset>();
        private Texture2D _lineTex;

        private bool _uiVisible = true;
        private bool _offlineMode = true; // Pure native offline 3D Engine (zero web, zero server required)
        private bool _autoBootDone = false;
        private float _bootTimer = 0f;
        private float _uiSuppressTimer = 0f;
        private bool _playMode = false;

        // Camera State — DEFAULT: Top-Down
        private bool _topDownCam = true;
        private bool _freeCam = true;
        private float _yaw = 0f;
        private float _pitch = 89f;
        private Vector3 _camPos = new Vector3(0f, 32f, 0f);
        private float _flySpeed = 16f;
        private Vector3 _lastPanMouse;
        private bool _isPanning = false;

        // Map Loader State
        private bool _showMapMenu = false;
        private bool _inOverfieldMap = false;
        private string _loadedMapLabel = "Empty Map";
        private SceneHandle _pendingSceneHandle;
        private Vector3 _pendingSceneCenter = Vector3.zero;
        private string _pendingSceneLabel = "";

        private static readonly OverfieldMapEntry[] _overfieldMaps = new[]
        {
            new OverfieldMapEntry { Label = "Rota Plaza (Home)", SceneId = 9999, ScenePath = "Assets/Scenes/Home/Scene/Home_Day_001_Modify.unity", DefaultTopDownCenter = new Vector3(0f, 2f, 0f) },
            new OverfieldMapEntry { Label = "Garden (Battle001)", SceneId = 1, ScenePath = "Assets/Scenes/SceneBattle001/Scene/白天/SceneBattle001_Day.unity", DefaultTopDownCenter = new Vector3(6.38f, 1f, 48.21f) },
            new OverfieldMapEntry { Label = "Behaim (Battle002_1)", SceneId = 2, ScenePath = "Assets/Scenes/SceneBattle002/Scene/SceneBattle002_1.unity", DefaultTopDownCenter = new Vector3(-12.75f, 167.08f, 63.81f) },
            new OverfieldMapEntry { Label = "Behaim Reverse (Battle002_2)", SceneId = 4, ScenePath = "Assets/Scenes/SceneBattle002/Scene/SceneBattle002_2_blue_v2.unity", DefaultTopDownCenter = new Vector3(58.47f, 427.29f, 6.28f) },
            new OverfieldMapEntry { Label = "Starlight (Battle003)", SceneId = 3, ScenePath = "Assets/Scenes/SceneBattle003/Scene/SceneBattle003_Day.unity", DefaultTopDownCenter = new Vector3(-6.76f, 58.15f, -0.64f) },
        };

        private int _selIdx = -1;
        private int _sceneId = 1;
        private string _packInput = "my_hikari_world";
        private string _sceneInput = "new_map_1";
        private string _customPrefabInput = "";
        private string _searchInput = "";
        private string _hierSearchInput = "";
        private int _hierTab = 0; // 0 = Added/Edited, 1 = OverField Assets, 2 = Removed
        private string _status = "HikariEngine v4.0 Ready — Top-Down Camera Active (No Web).";

        // Library tabs & Drag-and-Drop state
        private readonly string[] _libTabs = { "OverField", "Props", "NPCs", "Animations", "Actions", "Dialogues" };
        private int _libTab = 0;
        private readonly List<LibraryItem> _library = new List<LibraryItem>();
        private LibraryItem? _dragging = null;
        private Vector2 _hierScroll, _inspScroll, _libScroll;

        // Play-Mode Live Dialogue Runner
        private HikariEntity _talkingNpc = null;
        private int _talkLineIdx = 0;

        private GameObject _sandboxRoot;
        private GameObject _camRoot;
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
            // Verified OverField YooAsset Furniture & Item Prefabs
            _library.Add(new LibraryItem { Category = "OverField", Label = "Light Table", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/光的家具/Furniture_Light_Table.prefab", Tint = new Color(0.85f, 0.80f, 0.65f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "School Chair", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/学校世界家具/Furniture_SceneSchool_Prop_Chair.prefab", Tint = new Color(0.75f, 0.62f, 0.48f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Garden Bench", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/庭院世界家具/庭院_TestSceneBattle001_Bench.prefab", Tint = new Color(0.60f, 0.72f, 0.56f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Book Stack", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/学校世界家具/Furniture_Scene_School_Prop_Stationery_Book_Group_a.prefab", Tint = new Color(0.68f, 0.54f, 0.72f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Treehouse Lamp", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/10栗木树屋/deng.prefab", Tint = new Color(0.95f, 0.85f, 0.45f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Wood Bench", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/10栗木树屋/muchangyi.prefab", Tint = new Color(0.66f, 0.48f, 0.32f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Treehouse Tree", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/10栗木树屋/shu.prefab", Tint = new Color(0.32f, 0.68f, 0.36f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Wood Crate", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/10栗木树屋/xiangzi.prefab", Tint = new Color(0.72f, 0.55f, 0.34f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Mailbox", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/10栗木树屋/xintong.prefab", Tint = new Color(0.84f, 0.36f, 0.36f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Ancient Guqin", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Furniture/23中国汉字/Furniture_AncientInstrument_Guqin.prefab", Tint = new Color(0.55f, 0.38f, 0.28f) });
            _library.Add(new LibraryItem { Category = "OverField", Label = "Plant Parasol", Kind = "prop", DefaultId = 0, AssetOrValue = "Assets/ResBundle/Model/Umbrella/Plant/Umbrella_Plant_01.prefab", Tint = new Color(0.36f, 0.80f, 0.46f) });

            // Props & World Primitives
            _library.Add(new LibraryItem { Category = "Props", Label = "Floor Block", Kind = "prop", DefaultId = 0, AssetOrValue = "PRIM:Cube:4,0.4,4", Tint = new Color(0.45f, 0.50f, 0.58f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Wall Panel", Kind = "prop", DefaultId = 0, AssetOrValue = "PRIM:Cube:4,3,0.4", Tint = new Color(0.62f, 0.66f, 0.72f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Pillar", Kind = "prop", DefaultId = 0, AssetOrValue = "PRIM:Cylinder:0.8,3.5,0.8", Tint = new Color(0.75f, 0.72f, 0.66f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Treasure Chest", Kind = "chest", DefaultId = 2002, AssetOrValue = "PRIM:Cube:1.1,0.8,0.8", Tint = new Color(0.95f, 0.74f, 0.16f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Monster Spawn", Kind = "spawn", DefaultId = 1001, AssetOrValue = "PRIM:Capsule:0.9,1.2,0.9", Tint = new Color(0.92f, 0.28f, 0.34f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Trigger Zone", Kind = "trigger", DefaultId = 900012, AssetOrValue = "PRIM:Sphere:2.5,2.5,2.5", Tint = new Color(0.60f, 0.36f, 0.95f) });
            _library.Add(new LibraryItem { Category = "Props", Label = "Map Entry Point", Kind = "entry", DefaultId = 0, AssetOrValue = "PRIM:Cylinder:1.2,0.2,1.2", Tint = new Color(0.18f, 0.84f, 0.48f) });

            // NPCs
            _library.Add(new LibraryItem { Category = "NPCs", Label = "Mira (Scout)", Kind = "npc", DefaultId = 90001, AssetOrValue = "PRIM:Capsule:0.7,1.0,0.7", Tint = new Color(0.08f, 0.78f, 0.86f) });
            _library.Add(new LibraryItem { Category = "NPCs", Label = "Shopkeeper NPC", Kind = "npc", DefaultId = 90002, AssetOrValue = "PRIM:Capsule:0.7,1.0,0.7", Tint = new Color(0.20f, 0.68f, 0.96f) });
            _library.Add(new LibraryItem { Category = "NPCs", Label = "Quest Giver NPC", Kind = "npc", DefaultId = 90003, AssetOrValue = "PRIM:Capsule:0.7,1.0,0.7", Tint = new Color(0.95f, 0.62f, 0.20f) });
            _library.Add(new LibraryItem { Category = "NPCs", Label = "Guard NPC", Kind = "npc", DefaultId = 90004, AssetOrValue = "PRIM:Capsule:0.7,1.0,0.7", Tint = new Color(0.45f, 0.82f, 0.55f) });

            // Animations
            foreach (var clip in new[] { "Idle", "Wave", "Talk", "Sit", "Cheer", "Walk", "Run", "Attack" })
                _library.Add(new LibraryItem { Category = "Animations", Label = clip, Kind = "anim", AssetOrValue = clip, Tint = new Color(0.30f, 0.72f, 0.95f) });

            // Actions
            foreach (var act in new[] { "Stand", "Patrol", "Shop", "QuestGiver", "TriggerZone", "Teleport" })
                _library.Add(new LibraryItem { Category = "Actions", Label = act, Kind = "action", AssetOrValue = act, Tint = new Color(0.92f, 0.60f, 0.22f) });

            // Dialogues
            _library.Add(new LibraryItem { Category = "Dialogues", Label = "Greeting Dialogue", Kind = "dialogue", DefaultId = 900011, AssetOrValue = "Welcome to our new realm, Captain!", Tint = new Color(0.55f, 0.42f, 0.92f) });
            _library.Add(new LibraryItem { Category = "Dialogues", Label = "Quest Intro Dialogue", Kind = "dialogue", DefaultId = 900012, AssetOrValue = "Monsters appeared past the bridge. Can you help?", Tint = new Color(0.55f, 0.42f, 0.92f) });
            _library.Add(new LibraryItem { Category = "Dialogues", Label = "Shop Welcome", Kind = "dialogue", DefaultId = 900013, AssetOrValue = "Take a look at my finest gear and supplies!", Tint = new Color(0.55f, 0.42f, 0.92f) });
        }

        private HikariEntity Selected => (_selIdx >= 0 && _selIdx < _entities.Count) ? _entities[_selIdx] : null;

        private void Update()
        {
            // Offline-first auto-boot directly into Top-Down 3D Engine (zero web, zero server required)
            if (_offlineMode && !_autoBootDone)
            {
                _bootTimer += Time.unscaledDeltaTime;
                if (_bootTimer >= 1.5f)
                {
                    _autoBootDone = true;
                    CreateEmptyMap();
                    _status = "HikariEngine v4.0 Ready — Default Top-Down Camera | Click OverField Maps to edit OverField scenes!";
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

            // Poll async OverField scene load completion
            if (_pendingSceneHandle != null && _pendingSceneHandle.IsDone)
            {
                var h = _pendingSceneHandle;
                _pendingSceneHandle = null;
                if (h.Status == EOperationStatus.Succeed)
                {
                    FinishOverfieldSceneLoad(_pendingSceneLabel, _pendingSceneCenter);
                }
                else
                {
                    _status = $"OverField scene load failed: {h.LastError}";
                }
            }

            if (Input.GetKeyDown(KeyCode.F10)) _uiVisible = !_uiVisible;
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.G))
            {
                _playMode = !_playMode;
                _talkingNpc = null;
                _status = _playMode ? "PLAY TEST (WYSIWYP): Move near NPC & press E to talk | Ctrl+G to return" : "Returned to Editor Mode";
            }

            // Live Hot-Reload check
            if (_hotReload.ConsumeHotReloadReady())
                HotReloadSceneInPlace();

            if (_playMode)
            {
                UpdateCamera();
                UpdatePlayModeInteract();
                return;
            }

            bool typingInText = GUIUtility.keyboardControl != 0;

            if (Input.GetKeyDown(KeyCode.F6) && !typingInText) ToggleCameraMode();
            if (_freeCam && !typingInText) UpdateCamera();

            // Blender-style modal transforms (G / R / S + X/Y/Z + Ctrl snap)
            _gizmo.Update(Selected, !typingInText && !_dragging.HasValue);

            if (!typingInText && !_gizmo.IsModalActive)
            {
                if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.Z))
                {
                    if (_removedUndo.Count > 0 && Input.GetKey(KeyCode.LeftShift))
                        RestoreLastRemovedAsset();
                    else
                        _status = _gizmo.PerformUndo();
                }

                if ((Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && Input.GetKeyDown(KeyCode.D) && Selected != null && !Selected.IsOverfieldAsset)
                {
                    var dup = DuplicateEntity(Selected);
                    _gizmo.BeginModal(dup, GizmoMode.Grab);
                    _status = $"Duplicated {dup.Name} (move mouse & click to place)";
                }

                if (Input.GetKeyDown(KeyCode.F) && Selected != null && Selected.Instance != null)
                    FocusCameraOn(Selected.Instance.transform.position);

                if (Input.GetKeyDown(KeyCode.Delete) && Selected != null)
                    DeleteOrRemoveSelected();

                // Left-click in 3D viewport to select placed entity OR any OverField scene asset
                if (Input.GetMouseButtonDown(0) && !_dragging.HasValue && IsMouseInViewport())
                    TrySelectEntityOrOverfieldAssetAtMouse();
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
            if (_showMapMenu && m.y < 84) return false;
            return m.x > 256 && m.x < Screen.width - 332 && m.y > 46 && m.y < Screen.height - 186;
        }

        private bool IsMouseInInspector()
        {
            if (!_uiVisible) return false;
            Vector2 m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            return m.x >= Screen.width - 332 && m.y > 46 && m.y < Screen.height - 186;
        }

        private void CompleteDragDrop(LibraryItem item)
        {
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

            if (IsMouseInViewport() || !IsMouseInInspector())
            {
                Vector3 dropPos = RaycastFromMouse();
                var ent = SpawnEntityFromItem(item, dropPos);
                _selIdx = _entities.IndexOf(ent);
                _hierTab = 0;
                _status = $"Added {ent.Name} at ({dropPos.x:0.0}, {dropPos.y:0.0}, {dropPos.z:0.0}) — drag Gizmo or press G/R/S!";
            }
        }

        private Vector3 RaycastFromMouse()
        {
            var cam = ActiveCam;
            if (cam == null) return Vector3.zero;
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            if (Physics.Raycast(ray, out RaycastHit hit, 500f)) return hit.point;
            // Intersect horizontal plane at ground Y=0 (or current target elevation)
            float planeY = _inOverfieldMap ? (_camPos.y - 25f) : 0f;
            if (Mathf.Abs(ray.direction.y) > 0.001f)
            {
                float t = (planeY - ray.origin.y) / ray.direction.y;
                if (t > 0.5f && t < 500f) return ray.origin + ray.direction * t;
            }
            return cam.transform.position + ray.direction * 14f;
        }

        private Vector3 GetViewportCenterDropPos()
        {
            var cam = ActiveCam;
            if (cam == null) return Vector3.zero;
            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            if (Physics.Raycast(ray, out RaycastHit hit, 500f)) return hit.point;
            if (_topDownCam) return new Vector3(cam.transform.position.x, 0f, cam.transform.position.z);
            return cam.transform.position + cam.transform.forward * 8f;
        }

        private void TrySelectEntityOrOverfieldAssetAtMouse()
        {
            var cam = ActiveCam;
            if (cam == null) return;
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);

            // 1. Physics raycast first (fast and exact for objects with Colliders)
            if (Physics.Raycast(ray, out RaycastHit hit, 600f) && hit.collider != null)
            {
                Transform t = hit.collider.transform;
                // Check tracked entities first
                for (int i = 0; i < _entities.Count; i++)
                {
                    if (_entities[i].Instance != null && (t == _entities[i].Instance.transform || t.IsChildOf(_entities[i].Instance.transform)))
                    {
                        _selIdx = i;
                        _status = $"Selected {_entities[i].Name}";
                        return;
                    }
                }
                // Check if this is an existing OverField scene object (exclude sandbox ground/grid/Hikari objects)
                GameObject hitGo = PickEditableOverfieldRoot(t.gameObject);
                if (hitGo != null)
                {
                    SelectOrWrapOverfieldAsset(hitGo);
                    return;
                }
            }

            // 2. Fallback: Renderer bounds ray intersection for OverField assets without Colliders
            float bestDist = float.MaxValue;
            GameObject bestGo = null;
            for (int i = 0; i < _scannedOverfieldAssets.Count; i++)
            {
                var go = _scannedOverfieldAssets[i].Go;
                if (go == null || !go.activeInHierarchy) continue;
                var r = go.GetComponent<Renderer>();
                if (r == null) continue;
                if (r.bounds.IntersectRay(ray, out float dist) && dist > 0.2f && dist < bestDist)
                {
                    bestDist = dist;
                    bestGo = go;
                }
            }
            if (bestGo != null)
                SelectOrWrapOverfieldAsset(bestGo);
        }

        private GameObject PickEditableOverfieldRoot(GameObject go)
        {
            if (go == null) return null;
            if (go.name.StartsWith("Hikari")) return null;
            if (_sandboxRoot != null && go.transform.IsChildOf(_sandboxRoot.transform)) return null;
            // Walk up to nearest reasonable asset root (stop before scene category header like "----背景")
            Transform cur = go.transform;
            while (cur.parent != null)
            {
                string pn = cur.parent.name;
                if (pn.StartsWith("---") || pn.Contains("Scene") || pn == "Root" || cur.parent.parent == null)
                    break;
                cur = cur.parent;
            }
            return cur.gameObject;
        }

        private HikariEntity SelectOrWrapOverfieldAsset(GameObject go)
        {
            if (go == null) return null;
            for (int i = 0; i < _entities.Count; i++)
            {
                if (_entities[i].Instance == go)
                {
                    _selIdx = i;
                    _status = $"Selected OverField asset '{go.name}' (G/R/S or Gizmo to move, Del to remove)";
                    return _entities[i];
                }
            }

            string path = HikariEntity.GetHierarchyPath(go.transform);
            var ent = new HikariEntity
            {
                Name = go.name,
                Kind = "overfield_asset",
                TargetId = 0,
                IsOverfieldAsset = true,
                OriginalPath = path,
                OriginalPos = go.transform.position,
                OriginalRotEuler = go.transform.eulerAngles,
                OriginalScale = go.transform.localScale,
                Pos = go.transform.position,
                RotEuler = go.transform.eulerAngles,
                Scale = go.transform.localScale,
                HasCollider = go.GetComponentInChildren<Collider>(true) != null,
                Instance = go,
            };
            _entities.Add(ent);
            _selIdx = _entities.Count - 1;
            _status = $"Editing OverField asset '{go.name}' — move with Gizmo/G/R/S or press Del to remove!";
            return ent;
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
            if (ent.IsOverfieldAsset) return;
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
                            float.TryParse(sc[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float sx) &&
                            float.TryParse(sc[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float sy) &&
                            float.TryParse(sc[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float sz))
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
                Pos = src.Pos + new Vector3(1.5f, 0f, 0f),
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

        private void DeleteOrRemoveSelected()
        {
            var e = Selected;
            if (e == null) return;
            if (e.IsOverfieldAsset)
            {
                if (e.Instance != null) e.Instance.SetActive(false);
                var rec = new RemovedOverfieldAsset { Path = e.OriginalPath, Name = e.Name, Instance = e.Instance };
                _removedAssets.Add(rec);
                _removedUndo.Push(rec);
                _entities.RemoveAt(_selIdx);
                _selIdx = Math.Min(_selIdx, _entities.Count - 1);
                ScanOverfieldSceneAssets();
                _status = $"Removed OverField item '{e.Name}' (restore anytime in Removed tab or Ctrl+Shift+Z)";
            }
            else
            {
                if (e.Instance != null) UnityEngine.Object.Destroy(e.Instance);
                _entities.RemoveAt(_selIdx);
                _selIdx = Math.Min(_selIdx, _entities.Count - 1);
                _status = $"Deleted added item '{e.Name}'";
            }
        }

        private void RestoreRemovedAsset(int idx)
        {
            if (idx < 0 || idx >= _removedAssets.Count) return;
            var rec = _removedAssets[idx];
            if (rec.Instance == null) rec.Instance = HikariEntity.FindByHierarchyPath(rec.Path);
            if (rec.Instance != null) rec.Instance.SetActive(true);
            _removedAssets.RemoveAt(idx);
            ScanOverfieldSceneAssets();
            _status = $"Restored OverField item '{rec.Name}'";
        }

        private void RestoreLastRemovedAsset()
        {
            while (_removedUndo.Count > 0)
            {
                var rec = _removedUndo.Pop();
                int idx = _removedAssets.IndexOf(rec);
                if (idx >= 0) { RestoreRemovedAsset(idx); return; }
            }
        }

        private void LoadOverfieldScene(OverfieldMapEntry map)
        {
            try
            {
                _sceneId = map.SceneId;
                _sceneInput = map.Label.Split(' ')[0].ToLowerInvariant() + "_" + map.SceneId;
                _showMapMenu = false;
                _pendingSceneLabel = map.Label;
                _pendingSceneCenter = map.DefaultTopDownCenter;
                EnsureEngineCamera(map.DefaultTopDownCenter);
                _pendingSceneHandle = YooAssets.LoadSceneAsync(map.ScenePath, LoadSceneMode.Single);
                _status = $"Loading OverField map '{map.Label}'...";
            }
            catch (Exception ex)
            {
                _status = $"Load OverField map err: {ex.Message}";
            }
        }

        private void FinishOverfieldSceneLoad(string label, Vector3 center)
        {
            _inOverfieldMap = true;
            _loadedMapLabel = label;
            if (_sandboxRoot != null) { UnityEngine.Object.Destroy(_sandboxRoot); _sandboxRoot = null; }
            SuppressGameLoginPopups();
            DisableNonHikariCameras();
            EnsureEngineCamera(center);
            SetTopDownCamera(center, 45f);
            _entities.Clear();
            _removedAssets.Clear();
            _selIdx = -1;
            ScanOverfieldSceneAssets();
            _hierTab = 1; // Switch directly to OverField Assets tab
            _status = $"Loaded OverField '{label}' in Top-Down view — {_scannedOverfieldAssets.Count} editable assets scanned!";
        }

        private void ScanOverfieldSceneAssets()
        {
            _scannedOverfieldAssets.Clear();
            var seen = new HashSet<int>();
            try
            {
                var renderers = UnityEngine.Object.FindObjectsOfType<Renderer>();
                if (renderers == null) return;
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r == null || r.gameObject == null || !r.gameObject.activeInHierarchy) continue;
                    var go = r.gameObject;
                    if (go.name.StartsWith("Hikari")) continue;
                    if (_sandboxRoot != null && go.transform.IsChildOf(_sandboxRoot.transform)) continue;
                    int id = go.GetInstanceID();
                    if (!seen.Add(id)) continue;
                    _scannedOverfieldAssets.Add(new SceneAssetRef
                    {
                        Name = go.name,
                        Path = HikariEntity.GetHierarchyPath(go.transform),
                        Go = go
                    });
                    if (_scannedOverfieldAssets.Count >= 1200) break;
                }
            }
            catch { }
        }

        private void HotReloadSceneInPlace()
        {
            var data = _hotReload.LoadSceneData();

            // 1. Reconcile added custom entities
            var byUid = new Dictionary<string, HikariEntity>();
            var keepOverrides = new List<HikariEntity>();
            foreach (var e in _entities)
            {
                if (e.IsOverfieldAsset) keepOverrides.Add(e);
                else byUid[e.Uid] = e;
            }

            var nextList = new List<HikariEntity>();
            foreach (var ne in data.Entities)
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
            foreach (var obsolete in byUid.Values) if (obsolete.Instance != null) UnityEngine.Object.Destroy(obsolete.Instance);

            // 2. Apply OverField modified asset positions
            foreach (var mod in data.ModifiedAssets)
            {
                var go = HikariEntity.FindByHierarchyPath(mod.OriginalPath);
                if (go != null)
                {
                    mod.Instance = go;
                    mod.ApplyToInstance();
                    nextList.Add(mod);
                }
            }

            // 3. Apply OverField removed assets
            _removedAssets.Clear();
            foreach (var rem in data.RemovedAssets)
            {
                var go = HikariEntity.FindByHierarchyPath(rem.Path);
                if (go != null) go.SetActive(false);
                rem.Instance = go;
                _removedAssets.Add(rem);
            }

            _entities.Clear();
            _entities.AddRange(nextList);
            if (_selIdx >= _entities.Count) _selIdx = _entities.Count - 1;
            ScanOverfieldSceneAssets();
            _status = $"[Hot-Reload] {_hotReload.LastEvent}";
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

        private void DisableNonHikariCameras()
        {
            foreach (var oldCam in UnityEngine.Object.FindObjectsOfType<Camera>())
            {
                if (oldCam != null && !oldCam.gameObject.name.StartsWith("Hikari"))
                    oldCam.enabled = false;
            }
        }

        private void EnsureEngineCamera(Vector3 focusCenter)
        {
            if (_engineCam != null) return;
            _camRoot = new GameObject("HikariEngineCamera");
            _camRoot.tag = "MainCamera";
            UnityEngine.Object.DontDestroyOnLoad(_camRoot);
            _engineCam = _camRoot.AddComponent<Camera>();
            _engineCam.clearFlags = CameraClearFlags.SolidColor;
            _engineCam.backgroundColor = new Color(0.11f, 0.14f, 0.19f, 1f);
            _engineCam.cullingMask = ~0;
            _engineCam.nearClipPlane = 0.1f;
            _engineCam.farClipPlane = 2000f;
            _engineCam.depth = 99f;
            _engineCam.fieldOfView = 55f;
            SetTopDownCamera(focusCenter, 32f);
        }

        private void SetTopDownCamera(Vector3 target, float height)
        {
            _topDownCam = true;
            _freeCam = true;
            _camPos = new Vector3(target.x, target.y + height, target.z);
            _pitch = 89f;
            _yaw = 0f;
            var cam = ActiveCam;
            if (cam != null)
            {
                cam.transform.position = _camPos;
                cam.transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            }
        }

        private void CreateEmptyMap()
        {
            try
            {
                _inOverfieldMap = false;
                _loadedMapLabel = "Empty Map";
                if (_sandboxRoot != null) UnityEngine.Object.Destroy(_sandboxRoot);
                SuppressGameLoginPopups();
                DisableNonHikariCameras();

                _sandboxRoot = new GameObject("HikariSandboxWorld");
                UnityEngine.Object.DontDestroyOnLoad(_sandboxRoot);

                // Ground plane (150m x 150m) with URP material + collider for raycast placement
                var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "HikariSandboxGround";
                ground.layer = 0;
                ground.transform.SetParent(_sandboxRoot.transform, false);
                ground.transform.localScale = new Vector3(15f, 1f, 15f);
                ApplyUrpColor(ground, new Color(0.18f, 0.21f, 0.26f, 1f));

                // 3D World Grid (2m spacing, -20m..+20m) + Red X / Blue Z origin axes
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

                // Directional sunlight
                var sun = new GameObject("HikariSandboxSun");
                sun.transform.SetParent(_sandboxRoot.transform, false);
                sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
                var lt = sun.AddComponent<Light>();
                lt.type = LightType.Directional; lt.intensity = 1.35f; lt.color = Color.white;

                // Dedicated HikariEngine Camera — DEFAULT TOP-DOWN
                EnsureEngineCamera(Vector3.zero);
                SetTopDownCamera(Vector3.zero, 32f);
                ScanOverfieldSceneAssets();

                _status = "Empty 3D Map Ready (Default Top-Down Camera) — WASD/RMB Pan, Scroll Zoom, Drag/Click to Add Items!";
            }
            catch (Exception ex) { _status = $"Empty Map err: {ex.Message}"; }
        }

        private void FocusCameraOn(Vector3 target)
        {
            var cam = ActiveCam;
            if (cam == null) return;
            _freeCam = true;
            if (_topDownCam)
            {
                SetTopDownCamera(target, 20f);
            }
            else
            {
                _camPos = target + new Vector3(0f, 4f, -7f);
                cam.transform.position = _camPos;
                cam.transform.LookAt(target);
                _yaw = cam.transform.eulerAngles.y;
                _pitch = cam.transform.eulerAngles.x > 180f ? cam.transform.eulerAngles.x - 360f : cam.transform.eulerAngles.x;
            }
        }

        private void ToggleCameraMode()
        {
            var cam = ActiveCam;
            if (cam == null) return;
            _topDownCam = !_topDownCam;
            _freeCam = true;
            if (_topDownCam)
            {
                Vector3 focus = (Selected != null && Selected.Instance != null)
                    ? Selected.Instance.transform.position
                    : new Vector3(_camPos.x, 0f, _camPos.z);
                SetTopDownCamera(focus, Mathf.Max(20f, _camPos.y - focus.y));
                _status = "Camera: Top-Down (WASD/Arrows Pan, Scroll Zoom, RMB/MMB Drag Pan)";
            }
            else
            {
                _pitch = 25f;
                _camPos = new Vector3(_camPos.x, Mathf.Max(4f, _camPos.y * 0.45f), _camPos.z - 12f);
                cam.transform.position = _camPos;
                cam.transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
                _status = "Camera: Free-Cam 3D (RMB Look, WASD+Space/Ctrl Fly)";
            }
        }

        private void UpdateCamera()
        {
            var cam = ActiveCam;
            if (cam == null) return;

            if (_topDownCam)
            {
                // Top-Down Overhead Camera: WASD/Arrows pan XZ, Scroll zooms altitude Y, RMB/MMB drag pans XZ, Alt+RMB rotates yaw
                float altScale = Mathf.Clamp(_camPos.y * 0.045f, 0.5f, 8f);
                float spd = _flySpeed * altScale * (Input.GetKey(KeyCode.LeftShift) ? 2.5f : (Input.GetKey(KeyCode.LeftControl) ? 0.25f : 1f)) * Time.unscaledDeltaTime;

                Quaternion yawRot = Quaternion.Euler(0f, _yaw, 0f);
                Vector3 fwd = yawRot * Vector3.forward;
                Vector3 right = yawRot * Vector3.right;
                Vector3 move = Vector3.zero;
                if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) move += fwd;
                if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) move -= fwd;
                if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move += right;
                if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move -= right;
                _camPos += move * spd;

                // Scroll wheel zoom (in viewport)
                if (IsMouseInViewport())
                {
                    float scroll = Input.mouseScrollDelta.y;
                    if (Mathf.Abs(scroll) > 0.01f)
                        _camPos.y = Mathf.Clamp(_camPos.y - scroll * Mathf.Max(2.0f, _camPos.y * 0.14f), 3f, 600f);
                }
                if (Input.GetKey(KeyCode.Q)) _camPos.y = Mathf.Clamp(_camPos.y + spd * 1.4f, 3f, 600f);
                if (Input.GetKey(KeyCode.E) && !_playMode) _camPos.y = Mathf.Clamp(_camPos.y - spd * 1.4f, 3f, 600f);

                // RMB or MMB drag pan (Alt+RMB rotates yaw)
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (Input.GetMouseButton(1) && alt)
                {
                    _yaw += Input.GetAxis("Mouse X") * 3.0f;
                    _isPanning = false;
                }
                else if ((Input.GetMouseButton(1) || Input.GetMouseButton(2)) && IsMouseInViewport())
                {
                    if (!_isPanning) { _lastPanMouse = Input.mousePosition; _isPanning = true; }
                    Vector3 delta = Input.mousePosition - _lastPanMouse;
                    _lastPanMouse = Input.mousePosition;
                    float panUnit = Mathf.Max(0.02f, _camPos.y * 0.0022f);
                    _camPos -= (right * delta.x + fwd * delta.y) * panUnit;
                }
                else _isPanning = false;

                _pitch = 89f;
                cam.transform.position = _camPos;
                cam.transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
                return;
            }

            // Perspective Free-Cam 3D
            if (Input.GetMouseButton(1))
            {
                _yaw += Input.GetAxis("Mouse X") * 3.0f;
                _pitch = Mathf.Clamp(_pitch - Input.GetAxis("Mouse Y") * 3.0f, -85f, 85f);
            }
            var rot = Quaternion.Euler(_pitch, _yaw, 0f);
            float fspd = _flySpeed * (Input.GetKey(KeyCode.LeftShift) ? 3.0f : 1.0f) * Time.unscaledDeltaTime;
            Vector3 dir = Vector3.zero;
            if (Input.GetKey(KeyCode.W)) dir += rot * Vector3.forward;
            if (Input.GetKey(KeyCode.S)) dir -= rot * Vector3.forward;
            if (Input.GetKey(KeyCode.D)) dir += rot * Vector3.right;
            if (Input.GetKey(KeyCode.A)) dir -= rot * Vector3.right;
            if (Input.GetKey(KeyCode.Space)) dir += Vector3.up;
            if (Input.GetKey(KeyCode.LeftControl)) dir -= Vector3.up;
            _camPos += dir * fspd;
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
                HikariEntity best = null; float bestDist = 8f;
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
            if (!_inOverfieldMap)
            {
                for (int g = -20; g <= 20; g += 2)
                {
                    Color cx = g == 0 ? new Color(0.95f, 0.28f, 0.32f, 0.85f) : new Color(0.45f, 0.52f, 0.64f, 0.28f);
                    Color cz = g == 0 ? new Color(0.28f, 0.58f, 0.98f, 0.85f) : new Color(0.45f, 0.52f, 0.64f, 0.28f);
                    DrawLine3D(cam, new Vector3(-20f, 0f, g), new Vector3(20f, 0f, g), cx, g == 0 ? 2.2f : 1.0f);
                    DrawLine3D(cam, new Vector3(g, 0f, -20f), new Vector3(g, 0f, 20f), cz, g == 0 ? 2.2f : 1.0f);
                }
            }

            // 3D wireframe bounding boxes + labels for placed & modified OverField assets
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (e.Instance == null || !e.Instance.activeInHierarchy) continue;
                bool isSel = (i == _selIdx);
                Color col = isSel ? new Color(1f, 0.88f, 0.25f, 0.95f) : (e.Kind switch
                {
                    "overfield_asset" => new Color(0.98f, 0.52f, 0.18f, 0.92f),
                    "npc" => new Color(0.12f, 0.88f, 0.96f, 0.9f),
                    "spawn" => new Color(0.98f, 0.32f, 0.38f, 0.9f),
                    "chest" => new Color(0.98f, 0.78f, 0.20f, 0.9f),
                    "trigger" => new Color(0.68f, 0.42f, 1f, 0.9f),
                    "entry" => new Color(0.24f, 0.92f, 0.54f, 0.9f),
                    _ => new Color(0.75f, 0.82f, 0.92f, 0.85f)
                });
                var t = e.Instance.transform;
                var r = e.Instance.GetComponent<Renderer>();
                Vector3 center = r != null ? r.bounds.center : t.position;
                Vector3 ext = r != null ? r.bounds.extents : (t.localScale * 0.5f);
                ext = new Vector3(Mathf.Max(0.35f, ext.x), Mathf.Max(0.35f, ext.y), Mathf.Max(0.35f, ext.z));

                Vector3[] c = new Vector3[8];
                for (int k = 0; k < 8; k++)
                    c[k] = center + new Vector3((k & 1) == 0 ? -ext.x : ext.x, (k & 2) == 0 ? -ext.y : ext.y, (k & 4) == 0 ? -ext.z : ext.z);
                int[,] edges = { {0,1},{1,3},{3,2},{2,0}, {4,5},{5,7},{7,6},{6,4}, {0,4},{1,5},{2,6},{3,7} };
                float lw = isSel ? 2.4f : 1.4f;
                for (int ed = 0; ed < 12; ed++) DrawLine3D(cam, c[edges[ed, 0]], c[edges[ed, 1]], col, lw);

                Vector3 lp = cam.WorldToScreenPoint(center + Vector3.up * (ext.y + 0.4f));
                if (lp.z > 0.1f)
                    GUI.Label(new Rect(lp.x - 70, Screen.height - lp.y - 12, 180, 22), $"{(e.IsOverfieldAsset ? "[OF] " : "")}{e.Name}");
            }
        }

        private void OnGUI()
        {
            var cam = ActiveCam;
            if (cam != null) Draw3DOverlayGridAndEntities(cam);

            if (_playMode) { DrawPlayModeHUD(); return; }
            if (!_uiVisible) return;

            if (Selected != null && Selected.Instance != null && cam != null && !_gizmo.IsModalActive)
            {
                if (_vpGizmo.DrawAndHandle(Selected.Instance.transform, cam))
                    Selected.SyncFromInstance();
            }

            float sw = Screen.width, sh = Screen.height;
            DrawTopBar(sw);
            if (_showMapMenu) DrawOverfieldMapBar(sw);
            DrawHierarchyDock(sh);
            DrawInspectorDock(sw, sh);
            DrawLibraryDock(sw, sh);

            if (_gizmo.IsModalActive)
                GUI.Box(new Rect(sw * 0.5f - 280, _showMapMenu ? 92 : 54, 560, 28), _gizmo.StatusHint);

            if (_dragging.HasValue)
            {
                var mp = Event.current.mousePosition;
                GUI.Box(new Rect(mp.x + 12, mp.y + 8, 210, 26), $"Drop Item: {_dragging.Value.Label}");
            }
        }

        private void DrawTopBar(float sw)
        {
            GUI.Box(new Rect(0, 0, sw, 44), "");
            float x = 8;
            GUI.Label(new Rect(x, 12, 155, 22), $"Hikari v4.0 [{_loadedMapLabel}]"); x += 158;
            if (GUI.Button(new Rect(x, 8, 122, 28), _showMapMenu ? "OverField Maps ^" : "OverField Maps v")) _showMapMenu = !_showMapMenu; x += 126;
            if (GUI.Button(new Rect(x, 8, 92, 28), "Empty Map")) { _offlineMode = true; CreateEmptyMap(); } x += 96;
            if (GUI.Button(new Rect(x, 8, 92, 28), "Scan Scene")) { ScanOverfieldSceneAssets(); _hierTab = 1; _status = $"Scanned {_scannedOverfieldAssets.Count} OverField scene assets"; } x += 96;
            if (GUI.Button(new Rect(x, 8, 134, 28), _topDownCam ? "Cam: Top-Down (F6)" : "Cam: Free-Cam (F6)")) ToggleCameraMode(); x += 138;
            if (GUI.Button(new Rect(x, 8, 108, 28), "Save & Export")) { _hotReload.StartWatching(_packInput, _sceneInput); _hotReload.SaveSceneAndExport(_entities, _sceneId, _removedAssets); _status = _hotReload.LastEvent; } x += 112;
            if (GUI.Button(new Rect(x, 8, 92, 28), "Load Scene")) { _hotReload.StartWatching(_packInput, _sceneInput); HotReloadSceneInPlace(); } x += 96;
            if (GUI.Button(new Rect(x, 8, 94, 28), "Play (Ctrl+G)")) { _playMode = true; _talkingNpc = null; } x += 98;
            GUI.Label(new Rect(x, 12, 36, 22), "Pack:"); x += 36;
            _packInput = GUI.TextField(new Rect(x, 10, 104, 24), _packInput); x += 108;
            GUI.Label(new Rect(x, 12, 34, 22), "Map:"); x += 34;
            _sceneInput = GUI.TextField(new Rect(x, 10, 96, 24), _sceneInput);
        }

        private void DrawOverfieldMapBar(float sw)
        {
            GUI.Box(new Rect(0, 44, sw, 38), "");
            float x = 10;
            GUI.Label(new Rect(x, 53, 145, 22), "Load OverField Map:"); x += 145;
            for (int i = 0; i < _overfieldMaps.Length; i++)
            {
                var m = _overfieldMaps[i];
                if (GUI.Button(new Rect(x, 49, 178, 28), m.Label))
                    LoadOverfieldScene(m);
                x += 184;
            }
        }

        private void DrawHierarchyDock(float sh)
        {
            float top = _showMapMenu ? 82 : 44;
            Rect r = new Rect(0, top, 254, sh - 184 - top);
            GUI.Box(r, "");

            // 3 Hierarchy Tabs: Added/Edited | OverField | Removed
            if (GUI.Button(new Rect(4, top + 4, 80, 24), (_hierTab == 0 ? "* " : "") + $"Edit({_entities.Count})")) _hierTab = 0;
            if (GUI.Button(new Rect(87, top + 4, 84, 24), (_hierTab == 1 ? "* " : "") + $"OF({_scannedOverfieldAssets.Count})")) { _hierTab = 1; if (_scannedOverfieldAssets.Count == 0) ScanOverfieldSceneAssets(); }
            if (GUI.Button(new Rect(174, top + 4, 76, 24), (_hierTab == 2 ? "* " : "") + $"Rem({_removedAssets.Count})")) _hierTab = 2;

            GUI.Label(new Rect(6, top + 32, 42, 20), "Filter:");
            _hierSearchInput = GUI.TextField(new Rect(48, top + 31, 198, 21), _hierSearchInput);
            string q = (_hierSearchInput ?? "").Trim().ToLowerInvariant();

            float listTop = top + 56;
            float listH = r.height - 92;

            if (_hierTab == 0)
            {
                var shown = new List<int>();
                for (int i = 0; i < _entities.Count; i++)
                {
                    if (string.IsNullOrEmpty(q) || _entities[i].Name.ToLowerInvariant().Contains(q) || _entities[i].Kind.ToLowerInvariant().Contains(q))
                        shown.Add(i);
                }
                _hierScroll = GUI.BeginScrollView(new Rect(4, listTop, 246, listH), _hierScroll, new Rect(0, 0, 224, Math.Max(listH, shown.Count * 26 + 10)));
                for (int row = 0; row < shown.Count; row++)
                {
                    int idx = shown[row];
                    var e = _entities[idx];
                    string tag = e.IsOverfieldAsset ? "OF" : e.Kind;
                    string prefix = idx == _selIdx ? "> " : "  ";
                    if (GUI.Button(new Rect(2, row * 26, 220, 23), $"{prefix}[{tag}] {e.Name}"))
                        _selIdx = idx;
                }
                GUI.EndScrollView();
            }
            else if (_hierTab == 1)
            {
                var shown = new List<SceneAssetRef>();
                for (int i = 0; i < _scannedOverfieldAssets.Count; i++)
                {
                    var s = _scannedOverfieldAssets[i];
                    if (s.Go == null || !s.Go.activeInHierarchy) continue;
                    if (string.IsNullOrEmpty(q) || s.Name.ToLowerInvariant().Contains(q) || s.Path.ToLowerInvariant().Contains(q))
                        shown.Add(s);
                }
                int cap = Math.Min(shown.Count, 300);
                _hierScroll = GUI.BeginScrollView(new Rect(4, listTop, 246, listH), _hierScroll, new Rect(0, 0, 224, Math.Max(listH, cap * 26 + 10)));
                for (int i = 0; i < cap; i++)
                {
                    var s = shown[i];
                    if (GUI.Button(new Rect(2, i * 26, 220, 23), s.Name))
                    {
                        var ent = SelectOrWrapOverfieldAsset(s.Go);
                        if (ent != null && ent.Instance != null) FocusCameraOn(ent.Instance.transform.position);
                    }
                }
                GUI.EndScrollView();
            }
            else
            {
                _hierScroll = GUI.BeginScrollView(new Rect(4, listTop, 246, listH), _hierScroll, new Rect(0, 0, 224, Math.Max(listH, _removedAssets.Count * 28 + 10)));
                for (int i = 0; i < _removedAssets.Count; i++)
                {
                    var rem = _removedAssets[i];
                    GUI.Label(new Rect(4, i * 28 + 3, 150, 22), rem.Name);
                    if (GUI.Button(new Rect(156, i * 28, 66, 24), "Restore"))
                    {
                        RestoreRemovedAsset(i);
                        break;
                    }
                }
                GUI.EndScrollView();
            }

            if (GUI.Button(new Rect(6, r.yMax - 30, 118, 25), "Dup (Shift+D)") && Selected != null && !Selected.IsOverfieldAsset) DuplicateEntity(Selected);
            if (GUI.Button(new Rect(128, r.yMax - 30, 120, 25), "Remove (Del)") && Selected != null) DeleteOrRemoveSelected();
        }

        private float DrawFloatField(Rect r, string lbl, float val)
        {
            GUI.Label(new Rect(r.x, r.y, 18, r.height), lbl);
            string s = GUI.TextField(new Rect(r.x + 18, r.y, r.width - 20, r.height), val.ToString("0.##", CultureInfo.InvariantCulture));
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ? parsed : val;
        }

        private void DrawInspectorDock(float sw, float sh)
        {
            float top = _showMapMenu ? 82 : 44;
            Rect r = new Rect(sw - 330, top, 330, sh - 184 - top);
            GUI.Box(r, "Hikari Asset & Component Inspector");
            var e = Selected;
            if (e == null)
            {
                GUI.Label(new Rect(r.x + 14, r.y + 38, 302, 130),
                    "Click ANY OverField asset in the 3D viewport (or pick from the 'OF' tab) to move, rotate, scale, or remove it.\n\nOr drag & drop items from the bottom Library (OverField / Props / NPCs) to add new items!");
                return;
            }

            _inspScroll = GUI.BeginScrollView(new Rect(r.x + 6, r.y + 26, 318, r.height - 34), _inspScroll, new Rect(0, 0, 296, 820));
            float y = 4, w = 292;

            GUI.Label(new Rect(4, y, 50, 20), "Name:"); e.Name = GUI.TextField(new Rect(56, y, w - 56, 21), e.Name); y += 25;
            if (e.IsOverfieldAsset)
            {
                GUI.Label(new Rect(4, y, w, 34), $"OverField Asset Path:\n{e.OriginalPath}"); y += 36;
                if (GUI.Button(new Rect(4, y, 142, 24), "Reset Original Pos")) { e.ResetToOriginal(); _status = $"Reset '{e.Name}' to original OverField transform"; }
                if (GUI.Button(new Rect(150, y, 142, 24), "Remove Item (Del)")) { DeleteOrRemoveSelected(); GUI.EndScrollView(); return; }
                y += 30;
            }
            else
            {
                GUI.Label(new Rect(4, y, 42, 20), "ID:");
                string idStr = GUI.TextField(new Rect(46, y, 90, 21), e.TargetId.ToString());
                if (int.TryParse(idStr, out int nid)) e.TargetId = nid;
                if (GUI.Button(new Rect(142, y, 150, 22), $"Collider: {(e.HasCollider ? "ON" : "OFF")}")) { e.HasCollider = !e.HasCollider; e.ApplyCollider(); }
                y += 28;
            }

            // Precise Numeric Position / Rotation / Scale Editor + Gizmo buttons
            e.SyncFromInstance();
            Vector3 oldPos = e.Pos, oldRot = e.RotEuler, oldScale = e.Scale;
            GUI.Label(new Rect(4, y, w, 18), "Position (m):"); y += 19;
            float px = DrawFloatField(new Rect(4, y, 94, 21), "X", e.Pos.x);
            float py = DrawFloatField(new Rect(102, y, 94, 21), "Y", e.Pos.y);
            float pz = DrawFloatField(new Rect(200, y, 94, 21), "Z", e.Pos.z);
            y += 24;
            GUI.Label(new Rect(4, y, w, 18), "Rotation (deg):"); y += 19;
            float rx = DrawFloatField(new Rect(4, y, 94, 21), "X", e.RotEuler.x);
            float ry = DrawFloatField(new Rect(102, y, 94, 21), "Y", e.RotEuler.y);
            float rz = DrawFloatField(new Rect(200, y, 94, 21), "Z", e.RotEuler.z);
            y += 24;
            GUI.Label(new Rect(4, y, w, 18), "Scale:"); y += 19;
            float sx = DrawFloatField(new Rect(4, y, 94, 21), "X", e.Scale.x);
            float sy = DrawFloatField(new Rect(102, y, 94, 21), "Y", e.Scale.y);
            float sz = DrawFloatField(new Rect(200, y, 94, 21), "Z", e.Scale.z);
            y += 26;

            Vector3 newPos = new Vector3(px, py, pz);
            Vector3 newRot = new Vector3(rx, ry, rz);
            Vector3 newScale = new Vector3(sx, sy, sz);
            if (newPos != oldPos || newRot != oldRot || newScale != oldScale)
            {
                e.Pos = newPos; e.RotEuler = newRot; e.Scale = newScale;
                e.ApplyToInstance();
            }

            if (GUI.Button(new Rect(4, y, 94, 24), (_vpGizmo.Mode == 0 ? "* " : "") + "Move (G)")) { _vpGizmo.Mode = 0; _gizmo.BeginModal(e, GizmoMode.Grab); }
            if (GUI.Button(new Rect(102, y, 94, 24), (_vpGizmo.Mode == 1 ? "* " : "") + "Rotate (R)")) { _vpGizmo.Mode = 1; _gizmo.BeginModal(e, GizmoMode.Rotate); }
            if (GUI.Button(new Rect(200, y, 94, 24), (_vpGizmo.Mode == 2 ? "* " : "") + "Scale (S)")) { _vpGizmo.Mode = 2; _gizmo.BeginModal(e, GizmoMode.Scale); }
            y += 32;

            // Animation Component
            GUI.Box(new Rect(4, y, w, 54), "");
            if (GUI.Button(new Rect(10, y + 4, 154, 22), e.HasAnimation ? "[v] Animation Comp" : "[+] Add Animation")) e.HasAnimation = !e.HasAnimation;
            if (e.HasAnimation)
            {
                e.AnimationClip = GUI.TextField(new Rect(10, y + 29, 194, 21), e.AnimationClip);
                if (GUI.Button(new Rect(210, y + 28, 78, 22), "Play")) e.ApplyAnimation();
            }
            y += 60;

            // Action / Behavior Component
            GUI.Box(new Rect(4, y, w, 54), "");
            if (GUI.Button(new Rect(10, y + 4, 154, 22), e.HasAction ? "[v] Action Component" : "[+] Add Action")) e.HasAction = !e.HasAction;
            if (e.HasAction)
            {
                e.ActionType = GUI.TextField(new Rect(10, y + 29, 162, 21), e.ActionType);
                GUI.Label(new Rect(178, y + 29, 44, 20), "Rad:");
                string rs = GUI.TextField(new Rect(224, y + 29, 64, 21), e.ActionRadius.ToString("0.0", CultureInfo.InvariantCulture));
                if (float.TryParse(rs, NumberStyles.Float, CultureInfo.InvariantCulture, out float nr)) e.ActionRadius = nr;
            }
            y += 60;

            // Dialogue Component
            GUI.Box(new Rect(4, y, w, 310), "");
            if (GUI.Button(new Rect(10, y + 4, 164, 22), e.HasDialogue ? "[v] Dialogue Component" : "[+] Add Dialogue"))
            {
                e.HasDialogue = !e.HasDialogue;
                if (e.HasDialogue && e.Lines.Count == 0) e.Lines.Add(new HikariDialogueLine { Speaker = e.Name, Text = "Hello!", End = true });
            }
            if (e.HasDialogue)
            {
                if (GUI.Button(new Rect(188, y + 4, 100, 22), "+ Add Line"))
                    e.Lines.Add(new HikariDialogueLine { Speaker = e.Name, Text = "", End = true });
                float ly = y + 32;
                for (int i = 0; i < e.Lines.Count && ly < y + 285; i++)
                {
                    var ln = e.Lines[i];
                    ln.Speaker = GUI.TextField(new Rect(10, ly, 92, 20), ln.Speaker);
                    if (GUI.Button(new Rect(260, ly, 26, 20), "X")) { e.Lines.RemoveAt(i); break; }
                    ly += 22;
                    ln.Text = GUI.TextArea(new Rect(10, ly, 276, 36), ln.Text);
                    ly += 42;
                }
            }
            GUI.EndScrollView();
        }

        private void DrawLibraryDock(float sw, float sh)
        {
            Rect r = new Rect(0, sh - 184, sw, 184);
            GUI.Box(r, "");
            float tx = 8;
            for (int i = 0; i < _libTabs.Length; i++)
            {
                if (GUI.Button(new Rect(tx, r.y + 6, 86, 24), (_libTab == i ? "* " : "") + _libTabs[i])) _libTab = i;
                tx += 90;
            }
            GUI.Label(new Rect(tx + 6, r.y + 8, 48, 20), "Search:");
            _searchInput = GUI.TextField(new Rect(tx + 54, r.y + 6, 132, 22), _searchInput);
            GUI.Label(new Rect(tx + 192, r.y + 8, 72, 20), "Yoo Prefab:");
            _customPrefabInput = GUI.TextField(new Rect(tx + 264, r.y + 6, 220, 22), _customPrefabInput);
            if (GUI.Button(new Rect(tx + 490, r.y + 6, 94, 24), "+ Add Yoo") && !string.IsNullOrWhiteSpace(_customPrefabInput))
            {
                var it = new LibraryItem { Category = "OverField", Label = "OverFieldItem", Kind = "prop", AssetOrValue = _customPrefabInput.Trim(), Tint = Color.white };
                var ent = SpawnEntityFromItem(it, GetViewportCenterDropPos());
                _selIdx = _entities.IndexOf(ent);
                _hierTab = 0;
                _status = $"Added YooAsset prefab '{_customPrefabInput.Trim()}'";
            }

            string tabName = _libTabs[_libTab];
            var items = new List<LibraryItem>();
            foreach (var it in _library)
            {
                if (it.Category != tabName) continue;
                if (!string.IsNullOrEmpty(_searchInput) && !it.Label.ToLowerInvariant().Contains(_searchInput.ToLowerInvariant())) continue;
                items.Add(it);
            }

            _libScroll = GUI.BeginScrollView(new Rect(8, r.y + 36, sw - 16, 114), _libScroll, new Rect(0, 0, Math.Max(sw - 32, items.Count * 140), 96));
            for (int i = 0; i < items.Count; i++)
            {
                Rect card = new Rect(i * 138 + 4, 4, 130, 86);
                GUI.Box(card, "");
                GUI.Label(new Rect(card.x + 8, card.y + 8, 114, 34), items[i].Label);
                if (items[i].Kind != "anim" && items[i].Kind != "action" && items[i].Kind != "dialogue")
                {
                    if (GUI.Button(new Rect(card.x + 8, card.y + 54, 54, 22), "+ Add"))
                    {
                        var ent = SpawnEntityFromItem(items[i], GetViewportCenterDropPos());
                        _selIdx = _entities.IndexOf(ent);
                        _hierTab = 0;
                        _status = $"Added {ent.Name} at Top-Down center";
                    }
                    GUI.Label(new Rect(card.x + 68, card.y + 56, 56, 20), "or Drag");
                }
                else
                {
                    GUI.Label(new Rect(card.x + 8, card.y + 54, 114, 22), $"Drag [{items[i].Kind}]");
                }
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && new Rect(card.x, card.y, card.width, 52).Contains(Event.current.mousePosition))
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
            GUI.Box(new Rect(sw * 0.5f - 220, 12, 440, 30), "PLAY TEST (WYSIWYP) — WASD Move | E = Talk to NPC | Ctrl+G = Editor");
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
