using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.SceneManagement;
using YooAsset;

namespace OverfieldBuilder
{
    [BepInPlugin("com.rozefield.hikariengine", "HikariEngine 3D Builder", "2.1.0")]
    public class BuilderPlugin : BasePlugin
    {
        internal static ManualLogSource LogSrc;
        public override void Load()
        {
            LogSrc = Log;
            ClassInjector.RegisterTypeInIl2Cpp<BuilderBehaviour>();
            var go = new GameObject("HikariEngineBuilderHost");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<BuilderBehaviour>();
            Log.LogInfo("HikariEngine 3D Builder v2.1 loaded! F10=HUD | F6=Free-Cam | F7=Place & Push | 1/2/3=Move/Rot/Scale | Ctrl+Z=Undo");
        }
    }

    internal struct UndoEntry
    {
        public GameObject Target;
        public Vector3 Pos;
        public Quaternion Rot;
        public Vector3 Scale;
    }

    public class BuilderBehaviour : MonoBehaviour
    {
        public BuilderBehaviour(IntPtr ptr) : base(ptr) { }

        private const string BridgeUrl = "http://127.0.0.1:8787";
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };

        private bool _hudOpen = true;
        private bool _freeCam = false;
        private float _yaw, _pitch;
        private Vector3 _camPos;
        private float _flySpeed = 12f;

        private readonly string[] _kinds = { "npc", "spawn", "chest", "trigger", "entry" };
        private int _kindIdx = 0;
        private string _targetIdStr = "90001";
        private string _countStr = "3";
        private string _radiusStr = "250";
        private string _sceneIdStr = "1";
        private string _prefabPath = "";
        private string _status = "Connecting to HikariEngine Studio (127.0.0.1:8787)...";
        private bool _connected = false;
        private string _activePack = "";

        private float _hbTimer = 0f;
        private Vector3? _pendingTeleport = null;
        private string _pendingSpawnAsset = null;
        private bool _pendingNewScene = false;
        private GameObject _sandboxRoot = null;

        // 3D Placed Objects + Transform Gizmo + Undo
        private readonly List<GameObject> _placed = new List<GameObject>();
        private int _selIdx = -1;
        private int _gizmoMode = 0; // 0 = Move, 1 = Rotate, 2 = Scale
        private float _stepAmt = 0.25f;
        private readonly Stack<UndoEntry> _undo = new Stack<UndoEntry>();
        private GameObject _gizmoRoot;

        private Rect _winRect = new Rect(16, 16, 344, 620);

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F10)) _hudOpen = !_hudOpen;
            if (Input.GetKeyDown(KeyCode.F6)) ToggleFreeCam();
            if (Input.GetKeyDown(KeyCode.F7)) PlaceAtCrosshair();

            // Gizmo mode shortcuts when HUD open
            if (_hudOpen && !Input.GetMouseButton(1))
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) _gizmoMode = 0;
                if (Input.GetKeyDown(KeyCode.Alpha2)) _gizmoMode = 1;
                if (Input.GetKeyDown(KeyCode.Alpha3)) _gizmoMode = 2;
                if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.Z))
                    PerformUndo();
            }

            // Arrow-key nudge for selected 3D object
            if (_selIdx >= 0 && _selIdx < _placed.Count && _placed[_selIdx] != null)
            {
                HandleKeyboardNudge(_placed[_selIdx]);
                SyncGizmoVisual(_placed[_selIdx]);
            }
            else if (_gizmoRoot != null && _gizmoRoot.activeSelf)
            {
                _gizmoRoot.SetActive(false);
            }

            if (_pendingTeleport.HasValue)
            {
                var tp = _pendingTeleport.Value;
                _pendingTeleport = null;
                if (!_freeCam) ToggleFreeCam();
                _camPos = tp + new Vector3(0f, 3.0f, -5.0f);
                var cam = Camera.main;
                if (cam != null)
                {
                    cam.transform.position = _camPos;
                    cam.transform.LookAt(tp);
                    _yaw = cam.transform.eulerAngles.y;
                    _pitch = cam.transform.eulerAngles.x;
                }
                _status = $"Jumped 3D camera to ({(int)(tp.x * 100)}, {(int)(tp.y * 100)}, {(int)(tp.z * 100)})";
            }

            if (_pendingNewScene)
            {
                _pendingNewScene = false;
                CreateEmptySandboxScene();
            }

            if (!string.IsNullOrEmpty(_pendingSpawnAsset))
            {
                string ap = _pendingSpawnAsset;
                _pendingSpawnAsset = null;
                _prefabPath = ap;
                SpawnYooPrefab(ap, GetTargetWorldPos(out _));
            }

            if (_freeCam) UpdateFreeCam();

            _hbTimer += Time.unscaledDeltaTime;
            if (_hbTimer >= 2.0f)
            {
                _hbTimer = 0f;
                SendHeartbeat();
            }
        }

        private void PushUndo(GameObject go)
        {
            if (go == null) return;
            _undo.Push(new UndoEntry { Target = go, Pos = go.transform.position, Rot = go.transform.rotation, Scale = go.transform.localScale });
        }

        private void PerformUndo()
        {
            while (_undo.Count > 0)
            {
                var u = _undo.Pop();
                if (u.Target != null)
                {
                    u.Target.transform.position = u.Pos;
                    u.Target.transform.rotation = u.Rot;
                    u.Target.transform.localScale = u.Scale;
                    _status = $"Undo restored {u.Target.name}";
                    return;
                }
            }
            _status = "Nothing to undo";
        }

        private void HandleKeyboardNudge(GameObject go)
        {
            float d = _stepAmt;
            if (Input.GetKeyDown(KeyCode.RightArrow)) ApplyTransformDelta(go, new Vector3(d, 0, 0));
            else if (Input.GetKeyDown(KeyCode.LeftArrow)) ApplyTransformDelta(go, new Vector3(-d, 0, 0));
            else if (Input.GetKeyDown(KeyCode.UpArrow)) ApplyTransformDelta(go, new Vector3(0, 0, d));
            else if (Input.GetKeyDown(KeyCode.DownArrow)) ApplyTransformDelta(go, new Vector3(0, 0, -d));
            else if (Input.GetKeyDown(KeyCode.PageUp)) ApplyTransformDelta(go, new Vector3(0, d, 0));
            else if (Input.GetKeyDown(KeyCode.PageDown)) ApplyTransformDelta(go, new Vector3(0, -d, 0));
        }

        private void ApplyTransformDelta(GameObject go, Vector3 v)
        {
            if (go == null) return;
            PushUndo(go);
            if (_gizmoMode == 0) go.transform.position += v;
            else if (_gizmoMode == 1) go.transform.Rotate(v.z * 60f, v.x * 60f, v.y * 60f, Space.World);
            else go.transform.localScale = Vector3.Max(Vector3.one * 0.05f, go.transform.localScale + v);
        }

        private void SyncGizmoVisual(GameObject target)
        {
            if (_gizmoRoot == null)
            {
                _gizmoRoot = new GameObject("HikariGizmoAxes");
                UnityEngine.Object.DontDestroyOnLoad(_gizmoRoot);
                MakeAxis(_gizmoRoot.transform, "AxisX", new Vector3(0.6f, 0, 0), new Vector3(1.2f, 0.05f, 0.05f), Color.red);
                MakeAxis(_gizmoRoot.transform, "AxisY", new Vector3(0, 0.6f, 0), new Vector3(0.05f, 1.2f, 0.05f), Color.green);
                MakeAxis(_gizmoRoot.transform, "AxisZ", new Vector3(0, 0, 0.6f), new Vector3(0.05f, 0.05f, 1.2f), Color.blue);
            }
            _gizmoRoot.SetActive(true);
            _gizmoRoot.transform.position = target.transform.position;
        }

        private static void MakeAxis(Transform parent, string name, Vector3 localPos, Vector3 scale, Color col)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube);
            c.name = name;
            var colComp = c.GetComponent<Collider>();
            if (colComp != null) UnityEngine.Object.Destroy(colComp);
            c.transform.SetParent(parent, false);
            c.transform.localPosition = localPos;
            c.transform.localScale = scale;
            var r = c.GetComponent<Renderer>();
            if (r != null && r.material != null) r.material.color = col;
        }

        private GameObject SpawnYooPrefab(string assetPath, Vector3 worldPos)
        {
            if (!string.IsNullOrWhiteSpace(assetPath))
            {
                try
                {
                    var handle = YooAssets.LoadAssetSync<GameObject>(assetPath.Trim());
                    if (handle != null && handle.AssetObject != null)
                    {
                        var prefab = handle.AssetObject.TryCast<GameObject>();
                        if (prefab != null)
                        {
                            var inst = UnityEngine.Object.Instantiate(prefab, worldPos, Quaternion.identity);
                            inst.name = $"HikariPrefab_{_placed.Count + 1}";
                            _placed.Add(inst);
                            _selIdx = _placed.Count - 1;
                            _status = $"Spawned YooAsset prefab: {assetPath}";
                            return inst;
                        }
                    }
                }
                catch (Exception ex)
                {
                    BuilderPlugin.LogSrc?.LogWarning($"YooAsset load failed for {assetPath}: {ex.Message}");
                }
            }
            return null;
        }

        private void ToggleFreeCam()
        {
            var cam = Camera.main;
            if (cam == null) return;
            _freeCam = !_freeCam;
            if (_freeCam)
            {
                _camPos = cam.transform.position;
                var e = cam.transform.eulerAngles;
                _yaw = e.y;
                _pitch = e.x > 180f ? e.x - 360f : e.x;
                _status = "Free-Cam ON (WASD + Space/Ctrl + Right-Mouse look)";
            }
            else
            {
                _status = "Free-Cam OFF";
            }
        }

        private void UpdateFreeCam()
        {
            var cam = Camera.main;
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

        private Vector3 GetTargetWorldPos(out int rotY)
        {
            rotY = 0;
            var cam = Camera.main;
            if (cam == null) return Vector3.zero;
            rotY = ((int)cam.transform.eulerAngles.y % 360 + 360) % 360;
            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            if (Physics.Raycast(ray, out RaycastHit hit, 120f))
                return hit.point;
            return cam.transform.position + cam.transform.forward * 6f;
        }

        private void PlaceAtCrosshair()
        {
            Vector3 wp = GetTargetWorldPos(out int rotY);
            string kind = _kinds[_kindIdx];
            int.TryParse(_targetIdStr, out int tid);
            int.TryParse(_radiusStr, out int rad);

            GameObject go = SpawnYooPrefab(_prefabPath, wp);
            if (go == null)
            {
                try
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    go.name = $"{kind}_{tid}";
                    go.transform.position = wp + Vector3.up * 0.45f;
                    go.transform.localScale = kind == "trigger" ? Vector3.one * Math.Max(1f, rad / 100f) : Vector3.one * 0.65f;
                    var col = go.GetComponent<Collider>();
                    if (col != null) UnityEngine.Object.Destroy(col);
                    var rend = go.GetComponent<Renderer>();
                    if (rend != null && rend.material != null)
                    {
                        rend.material.color = kind switch
                        {
                            "npc" => new Color(0.08f, 0.78f, 0.85f, 1f),
                            "spawn" => new Color(0.95f, 0.30f, 0.36f, 1f),
                            "chest" => new Color(0.96f, 0.75f, 0.16f, 1f),
                            "trigger" => new Color(0.60f, 0.38f, 0.96f, 0.45f),
                            _ => new Color(0.20f, 0.85f, 0.50f, 1f),
                        };
                    }
                    _placed.Add(go);
                    _selIdx = _placed.Count - 1;
                }
                catch { }
            }
            PushCoordsToStudio(wp, rotY);
        }

        private void PushCoordsToStudio(Vector3 wp, int rotY)
        {
            int sx = Mathf.RoundToInt(wp.x * 100f);
            int sy = Mathf.RoundToInt(wp.y * 100f);
            int sz = Mathf.RoundToInt(wp.z * 100f);
            string kind = _kinds[_kindIdx];
            int.TryParse(_targetIdStr, out int tid);
            int.TryParse(_countStr, out int cnt);
            int.TryParse(_radiusStr, out int rad);
            int.TryParse(_sceneIdStr, out int sid);

            string json = $"{{\"kind\":\"{kind}\",\"target_id\":{tid},\"count\":{cnt},\"radius\":{rad},\"scene_id\":{sid},\"rot\":{rotY},\"pos\":{{\"x\":{sx},\"y\":{sy},\"z\":{sz}}}}}";
            _status = $"Pushing {kind} #{tid} ({sx}, {sy}, {sz})...";
            Task.Run(async () =>
            {
                try
                {
                    var resp = await Http.PostAsync($"{BridgeUrl}/api/live/place", new StringContent(json, Encoding.UTF8, "application/json"));
                    _status = resp.IsSuccessStatusCode ? $"Saved {kind} #{tid} ({sx},{sy},{sz}) to Studio!" : $"Studio error {(int)resp.StatusCode}";
                }
                catch (Exception ex) { _status = $"Studio offline: {ex.Message}"; }
            });
        }

        private void CreateEmptySandboxScene()
        {
            try
            {
                if (_sandboxRoot != null) UnityEngine.Object.Destroy(_sandboxRoot);
                // Hide blocking title/error UI canvases so the user gets a clean empty 3D viewport offline
                foreach (var cv in UnityEngine.Object.FindObjectsOfType<GameObject>())
                {
                    if (cv == null || cv.name.StartsWith("Hikari")) continue;
                    string n = cv.name.ToLowerInvariant();
                    if (n.Contains("canvas") || n.Contains("uiroot") || n.Contains("login") || n.Contains("splash") || n.Contains("tip"))
                        cv.SetActive(false);
                }

                _sandboxRoot = new GameObject("HikariSandboxWorld");
                UnityEngine.Object.DontDestroyOnLoad(_sandboxRoot);

                // Ground plane (100m x 100m) with collider so raycast placement works immediately
                var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "HikariSandboxGround";
                ground.transform.SetParent(_sandboxRoot.transform, false);
                ground.transform.position = Vector3.zero;
                ground.transform.localScale = new Vector3(12f, 1f, 12f);
                var gr = ground.GetComponent<Renderer>();
                if (gr != null && gr.material != null) gr.material.color = new Color(0.24f, 0.28f, 0.34f, 1f);

                // Clean directional sunlight
                var lightGo = new GameObject("HikariSandboxSun");
                lightGo.transform.SetParent(_sandboxRoot.transform, false);
                lightGo.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
                var lt = lightGo.AddComponent<Light>();
                lt.type = LightType.Directional;
                lt.intensity = 1.15f;

                // Ensure a clean active Main Camera positioned over the empty map
                var cam = Camera.main;
                if (cam == null)
                {
                    var camGo = new GameObject("HikariSandboxCamera");
                    camGo.tag = "MainCamera";
                    camGo.transform.SetParent(_sandboxRoot.transform, false);
                    cam = camGo.AddComponent<Camera>();
                }
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.11f, 0.14f, 0.20f, 1f);
                cam.transform.position = new Vector3(0f, 6f, -12f);
                cam.transform.LookAt(Vector3.zero);
                if (!_freeCam) ToggleFreeCam();
                _camPos = cam.transform.position;
                _yaw = cam.transform.eulerAngles.y;
                _pitch = cam.transform.eulerAngles.x;

                _status = "Empty 3D Sandbox Map created (Offline Mode)!";
            }
            catch (Exception ex)
            {
                _status = $"Sandbox error: {ex.Message}";
            }
        }

        private void ToggleCollider(GameObject go)
        {
            if (go == null) return;
            var cols = go.GetComponentsInChildren<Collider>(true);
            if (cols != null && cols.Length > 0)
            {
                bool nextState = !cols[0].enabled;
                foreach (var c in cols) if (c != null) c.enabled = nextState;
                _status = $"{go.name}: Collider {(nextState ? "ON" : "OFF")}";
            }
            else
            {
                var bc = go.AddComponent<BoxCollider>();
                bc.enabled = true;
                _status = $"{go.name}: Added BoxCollider (ON)";
            }
        }

        private void ClearPlaced()
        {
            foreach (var m in _placed) if (m != null) UnityEngine.Object.Destroy(m);
            _placed.Clear();
            _selIdx = -1;
            _undo.Clear();
            _status = "Cleared placed 3D objects";
        }

        private void SendHeartbeat()
        {
            var cam = Camera.main;
            Vector3 p = cam != null ? cam.transform.position : Vector3.zero;
            int sx = Mathf.RoundToInt(p.x * 100f), sy = Mathf.RoundToInt(p.y * 100f), sz = Mathf.RoundToInt(p.z * 100f);
            int rotY = cam != null ? (((int)cam.transform.eulerAngles.y % 360 + 360) % 360) : 0;
            string sname = SceneManager.GetActiveScene().name ?? "";
            int.TryParse(_sceneIdStr, out int sid);
            string json = $"{{\"scene_id\":{sid},\"scene_name\":\"{sname.Replace("\"", "")}\",\"rot\":{rotY},\"freecam\":{(_freeCam ? "true" : "false")},\"pos\":{{\"x\":{sx},\"y\":{sy},\"z\":{sz}}}}}";

            Task.Run(async () =>
            {
                try
                {
                    var resp = await Http.PostAsync($"{BridgeUrl}/api/live/heartbeat", new StringContent(json, Encoding.UTF8, "application/json"));
                    if (!resp.IsSuccessStatusCode) { _connected = false; return; }
                    string body = await resp.Content.ReadAsStringAsync();
                    bool wasConn = _connected;
                    _connected = true;
                    if (!wasConn) _status = "Connected to HikariEngine Studio!";
                    if (body.Contains("\"new_scene\"")) _pendingNewScene = true;
                    if (body.Contains("\"teleport\""))
                    {
                        _pendingTeleport = new Vector3(ExtractNum(body, "\"x\"") / 100f, ExtractNum(body, "\"y\"") / 100f, ExtractNum(body, "\"z\"") / 100f);
                    }
                    if (body.Contains("\"spawn_prefab\""))
                    {
                        string ap = ExtractStr(body, "\"asset\"");
                        if (!string.IsNullOrEmpty(ap)) _pendingSpawnAsset = ap;
                    }
                    string apack = ExtractStr(body, "\"active_pack\"");
                    if (apack != null) _activePack = apack;
                }
                catch { _connected = false; }
            });
        }

        private static string ExtractStr(string s, string key)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return null;
            int q1 = s.IndexOf('"', i + key.Length + 1);
            int q2 = q1 >= 0 ? s.IndexOf('"', q1 + 1) : -1;
            return (q1 >= 0 && q2 > q1) ? s.Substring(q1 + 1, q2 - q1 - 1) : null;
        }

        private static float ExtractNum(string s, string key)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return 0f;
            int c = s.IndexOf(':', i + key.Length);
            if (c < 0) return 0f;
            int j = c + 1;
            while (j < s.Length && (s[j] == ' ' || s[j] == '\t')) j++;
            int k = j;
            while (k < s.Length && (char.IsDigit(s[k]) || s[k] == '-' || s[k] == '.')) k++;
            float.TryParse(s.Substring(j, k - j), NumberStyles.Float, CultureInfo.InvariantCulture, out float v);
            return v;
        }

        private void OnGUI()
        {
            if (_freeCam)
            {
                float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
                GUI.Box(new Rect(cx - 2, cy - 10, 4, 20), "");
                GUI.Box(new Rect(cx - 10, cy - 2, 20, 4), "");
            }
            if (!_hudOpen) return;

            GUI.Box(_winRect, "HikariEngine 3D Builder v2.1 (F10 Hide)");
            float x = _winRect.x + 12, y = _winRect.y + 26, w = _winRect.width - 24;

            GUI.Label(new Rect(x, y, w, 20), _connected ? $"Studio: CONNECTED | Pack: {(_activePack == "" ? "(auto)" : _activePack)}" : "Studio: OFFLINE (run Overfield Builder.bat)");
            y += 22;

            var wp = GetTargetWorldPos(out int ry);
            GUI.Label(new Rect(x, y, w, 20), $"Aim 3D: X={(int)(wp.x * 100)}  Y={(int)(wp.y * 100)}  Z={(int)(wp.z * 100)}  Rot={ry}");
            y += 24;

            if (GUI.Button(new Rect(x, y, w * 0.48f, 26), _freeCam ? "Free-Cam: ON (F6)" : "Free-Cam: OFF (F6)")) ToggleFreeCam();
            if (GUI.Button(new Rect(x + w * 0.52f, y, w * 0.48f, 26), "New Empty Map (Offline)")) CreateEmptySandboxScene();
            y += 30;
            if (GUI.Button(new Rect(x, y, w, 24), $"Clear Placed Objects ({_placed.Count})")) ClearPlaced();
            y += 28;

            for (int i = 0; i < _kinds.Length; i++)
            {
                float bx = x + (i % 3) * (w / 3f);
                float by = y + (i / 3) * 26;
                if (GUI.Button(new Rect(bx, by, w / 3f - 4, 23), (_kindIdx == i ? "* " : "") + _kinds[i])) _kindIdx = i;
            }
            y += 58;

            GUI.Label(new Rect(x, y, 90, 20), "Target / Scene:");
            _targetIdStr = GUI.TextField(new Rect(x + 92, y, (w - 96) * 0.55f, 21), _targetIdStr);
            _sceneIdStr = GUI.TextField(new Rect(x + 96 + (w - 96) * 0.55f, y, (w - 96) * 0.45f, 21), _sceneIdStr); y += 26;

            GUI.Label(new Rect(x, y, 90, 20), "Count / Rad:");
            _countStr = GUI.TextField(new Rect(x + 92, y, (w - 96) * 0.48f, 21), _countStr);
            _radiusStr = GUI.TextField(new Rect(x + 96 + (w - 96) * 0.48f, y, (w - 96) * 0.52f, 21), _radiusStr); y += 26;

            GUI.Label(new Rect(x, y, 90, 20), "Yoo Prefab:");
            _prefabPath = GUI.TextField(new Rect(x + 92, y, w - 92, 21), _prefabPath); y += 28;

            if (GUI.Button(new Rect(x, y, w, 30), $"Place {_kinds[_kindIdx].ToUpper()} in 3D & Push (F7)"))
                PlaceAtCrosshair();
            y += 38;

            // ---- 3D Transform Gizmo Panel ----
            GUI.Label(new Rect(x, y, w, 20), "3D Transform Gizmo (Keys 1/2/3, Arrows, PgUp/Dn, Ctrl+Z):"); y += 22;
            string[] modes = { "1:Move", "2:Rotate", "3:Scale" };
            for (int i = 0; i < 3; i++)
                if (GUI.Button(new Rect(x + i * (w / 3f), y, w / 3f - 4, 24), (_gizmoMode == i ? "* " : "") + modes[i])) _gizmoMode = i;
            y += 30;

            GameObject sel = (_selIdx >= 0 && _selIdx < _placed.Count) ? _placed[_selIdx] : null;
            if (GUI.Button(new Rect(x, y, 36, 24), "<") && _placed.Count > 0) _selIdx = (_selIdx - 1 + _placed.Count) % _placed.Count;
            GUI.Label(new Rect(x + 42, y + 2, w - 126, 22), sel != null ? $"[{_selIdx + 1}/{_placed.Count}] {sel.name}" : "No 3D object selected");
            if (GUI.Button(new Rect(x + w - 80, y, 36, 24), ">") && _placed.Count > 0) _selIdx = (_selIdx + 1) % _placed.Count;
            if (GUI.Button(new Rect(x + w - 40, y, 40, 24), "Undo")) PerformUndo();
            y += 30;

            if (sel != null)
            {
                var p = sel.transform.position;
                GUI.Label(new Rect(x, y, w, 20), $"Sel: X={(int)(p.x * 100)}  Y={(int)(p.y * 100)}  Z={(int)(p.z * 100)}  RotY={(int)sel.transform.eulerAngles.y}");
                y += 22;
                float bw = (w - 10) / 6f;
                if (GUI.Button(new Rect(x, y, bw, 24), "-X")) ApplyTransformDelta(sel, new Vector3(-_stepAmt, 0, 0));
                if (GUI.Button(new Rect(x + bw + 2, y, bw, 24), "+X")) ApplyTransformDelta(sel, new Vector3(_stepAmt, 0, 0));
                if (GUI.Button(new Rect(x + (bw + 2) * 2, y, bw, 24), "-Y")) ApplyTransformDelta(sel, new Vector3(0, -_stepAmt, 0));
                if (GUI.Button(new Rect(x + (bw + 2) * 3, y, bw, 24), "+Y")) ApplyTransformDelta(sel, new Vector3(0, _stepAmt, 0));
                if (GUI.Button(new Rect(x + (bw + 2) * 4, y, bw, 24), "-Z")) ApplyTransformDelta(sel, new Vector3(0, 0, -_stepAmt));
                if (GUI.Button(new Rect(x + (bw + 2) * 5, y, bw, 24), "+Z")) ApplyTransformDelta(sel, new Vector3(0, 0, _stepAmt));
                y += 30;
                if (GUI.Button(new Rect(x, y, w * 0.44f, 26), "Push to Studio"))
                    PushCoordsToStudio(sel.transform.position, ((int)sel.transform.eulerAngles.y % 360 + 360) % 360);
                if (GUI.Button(new Rect(x + w * 0.46f, y, w * 0.28f, 26), "Collider"))
                    ToggleCollider(sel);
                if (GUI.Button(new Rect(x + w * 0.76f, y, w * 0.24f, 26), "Delete"))
                {
                    UnityEngine.Object.Destroy(sel);
                    _placed.RemoveAt(_selIdx);
                    _selIdx = _placed.Count - 1;
                }
                y += 34;
            }

            GUI.Label(new Rect(x, y, w, 46), _status);
        }
    }
}
