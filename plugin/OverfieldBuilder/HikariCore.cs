using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace OverfieldBuilder
{
    [Serializable]
    public class HikariDialogueChoice
    {
        public string Text = "Continue";
        public int GotoLine = 0;
    }

    [Serializable]
    public class HikariDialogueLine
    {
        public string Speaker = "NPC";
        public string Text = "Hello, Captain!";
        public bool End = false;
        public List<HikariDialogueChoice> Choices = new List<HikariDialogueChoice>();
    }

    /// <summary>
    /// Snowdrop-style modular Entity composed of toggleable/drag-drop Components.
    /// </summary>
    public class HikariEntity
    {
        public string Uid = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Name = "Entity";
        public string Kind = "prop"; // prop | npc | spawn | chest | trigger | entry
        public int TargetId = 90001;

        // Asset Component
        public string PrefabPath = "";
        public GameObject Instance;

        // Transform Component (cached for hot-reload & serialization)
        public Vector3 Pos;
        public Vector3 RotEuler;
        public Vector3 Scale = Vector3.one;

        // Collider Component
        public bool HasCollider = true;

        // Animation Component (Snowdrop drag-drop slot)
        public bool HasAnimation = false;
        public string AnimationClip = "Idle";

        // Action / Behavior Component (Snowdrop drag-drop slot)
        public bool HasAction = false;
        public string ActionType = "Stand"; // Stand | Patrol | Shop | QuestGiver | TriggerZone
        public float ActionRadius = 2.5f;
        public int ActionCount = 3;

        // Dialogue Component (Snowdrop drag-drop slot)
        public bool HasDialogue = false;
        public int DialogueId = 900011;
        public List<HikariDialogueLine> Lines = new List<HikariDialogueLine>();

        public void SyncFromInstance()
        {
            if (Instance == null) return;
            Pos = Instance.transform.position;
            RotEuler = Instance.transform.eulerAngles;
            Scale = Instance.transform.localScale;
        }

        public void ApplyToInstance()
        {
            if (Instance == null) return;
            Instance.transform.position = Pos;
            Instance.transform.eulerAngles = RotEuler;
            Instance.transform.localScale = Scale;
            ApplyCollider();
            ApplyAnimation();
        }

        public void ApplyCollider()
        {
            if (Instance == null) return;
            var cols = Instance.GetComponentsInChildren<Collider>(true);
            if (cols != null && cols.Length > 0)
            {
                foreach (var c in cols) if (c != null) c.enabled = HasCollider;
            }
            else if (HasCollider)
            {
                var bc = Instance.AddComponent<BoxCollider>();
                bc.enabled = true;
            }
        }

        public void ApplyAnimation()
        {
            if (Instance == null || !HasAnimation || string.IsNullOrEmpty(AnimationClip)) return;
            try
            {
                var anim = Instance.GetComponentInChildren<Animator>();
                if (anim != null) anim.Play(AnimationClip, 0, 0f);
            }
            catch { }
        }
    }

    /// <summary>
    /// Snowdrop-style Live Hot-Reload file watcher + zero-dependency JSON scene/pack serializer.
    /// Watches H:\Backup\Server\packs\<pack>\hikari_scenes\ and triggers in-memory hot-reload without restarting.
    /// </summary>
    public class SnowdropHotReload
    {
        public const string PacksRoot = @"H:\Backup\Server\packs";
        private FileSystemWatcher _watcher;
        private DateTime _lastChange = DateTime.MinValue;
        private volatile bool _dirty = false;
        private DateTime _ignoreUntil = DateTime.MinValue;

        public string ActivePack { get; private set; } = "my_hikari_world";
        public string ActiveScene { get; private set; } = "new_map_1";
        public bool Enabled { get; set; } = true;
        public string LastEvent { get; private set; } = "Hot-Reload Watching";

        public string PackDir => Path.Combine(PacksRoot, ActivePack);
        public string ScenesDir => Path.Combine(PackDir, "hikari_scenes");
        public string SceneFilePath => Path.Combine(ScenesDir, ActiveScene + ".json");

        public void StartWatching(string pack, string scene)
        {
            ActivePack = string.IsNullOrWhiteSpace(pack) ? "my_hikari_world" : pack.Trim();
            ActiveScene = string.IsNullOrWhiteSpace(scene) ? "new_map_1" : scene.Trim();
            Directory.CreateDirectory(ScenesDir);
            EnsurePackJson();

            try
            {
                _watcher?.Dispose();
                _watcher = new FileSystemWatcher(ScenesDir, "*.json")
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };
                _watcher.Changed += OnFsEvent;
                _watcher.Created += OnFsEvent;
                LastEvent = $"Watching {ActivePack}/{ActiveScene}.json";
            }
            catch (Exception ex)
            {
                LastEvent = $"Watcher err: {ex.Message}";
            }
        }

        private void OnFsEvent(object sender, FileSystemEventArgs e)
        {
            if (!Enabled || DateTime.UtcNow < _ignoreUntil) return;
            if (!string.Equals(Path.GetFileNameWithoutExtension(e.Name), ActiveScene, StringComparison.OrdinalIgnoreCase)) return;
            _lastChange = DateTime.UtcNow;
            _dirty = true;
        }

        public bool ConsumeHotReloadReady()
        {
            if (!_dirty || !Enabled) return false;
            if ((DateTime.UtcNow - _lastChange).TotalMilliseconds < 200) return false;
            _dirty = false;
            return true;
        }

        public void EnsurePackJson()
        {
            string pj = Path.Combine(PackDir, "pack.json");
            if (!File.Exists(pj))
            {
                Directory.CreateDirectory(PackDir);
                File.WriteAllText(pj,
                    "{\n  \"name\": \"" + Esc(ActivePack) + "\",\n  \"version\": \"1.0\",\n  \"author\": \"HikariEngine\",\n  \"order\": 100,\n  \"enabled\": true,\n  \"game_version\": \"1.1.0\",\n  \"override\": false\n}\n",
                    Encoding.UTF8);
            }
        }

        public void SaveSceneAndExport(List<HikariEntity> entities, int sceneId)
        {
            Directory.CreateDirectory(ScenesDir);
            EnsurePackJson();
            _ignoreUntil = DateTime.UtcNow.AddMilliseconds(600);

            // 1. Save full HikariEngine scene file (preserves all components, animations, actions, dialogues)
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"scene_id\": {sceneId},");
            sb.AppendLine($"  \"name\": \"{Esc(ActiveScene)}\",");
            sb.AppendLine("  \"entities\": [");
            for (int i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                e.SyncFromInstance();
                sb.AppendLine("    {");
                sb.AppendLine($"      \"uid\": \"{Esc(e.Uid)}\",");
                sb.AppendLine($"      \"name\": \"{Esc(e.Name)}\",");
                sb.AppendLine($"      \"kind\": \"{Esc(e.Kind)}\",");
                sb.AppendLine($"      \"target_id\": {e.TargetId},");
                sb.AppendLine($"      \"prefab\": \"{Esc(e.PrefabPath)}\",");
                sb.AppendLine($"      \"pos\": [{F(e.Pos.x)}, {F(e.Pos.y)}, {F(e.Pos.z)}],");
                sb.AppendLine($"      \"rot\": [{F(e.RotEuler.x)}, {F(e.RotEuler.y)}, {F(e.RotEuler.z)}],");
                sb.AppendLine($"      \"scale\": [{F(e.Scale.x)}, {F(e.Scale.y)}, {F(e.Scale.z)}],");
                sb.AppendLine($"      \"collider\": {(e.HasCollider ? "true" : "false")},");
                sb.AppendLine($"      \"has_anim\": {(e.HasAnimation ? "true" : "false")},");
                sb.AppendLine($"      \"anim\": \"{Esc(e.AnimationClip)}\",");
                sb.AppendLine($"      \"has_action\": {(e.HasAction ? "true" : "false")},");
                sb.AppendLine($"      \"action\": \"{Esc(e.ActionType)}\",");
                sb.AppendLine($"      \"radius\": {F(e.ActionRadius)},");
                sb.AppendLine($"      \"count\": {e.ActionCount},");
                sb.AppendLine($"      \"has_dialogue\": {(e.HasDialogue ? "true" : "false")},");
                sb.AppendLine($"      \"dialogue_id\": {e.DialogueId},");
                sb.Append("      \"lines\": [");
                for (int l = 0; l < e.Lines.Count; l++)
                {
                    var ln = e.Lines[l];
                    sb.Append($"{{\"speaker\":\"{Esc(ln.Speaker)}\",\"text\":\"{Esc(ln.Text)}\",\"end\":{(ln.End ? "true" : "false")}}}");
                    if (l < e.Lines.Count - 1) sb.Append(",");
                }
                sb.AppendLine("]");
                sb.Append("    }");
                if (i < entities.Count - 1) sb.Append(",");
                sb.AppendLine();
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(SceneFilePath, sb.ToString(), Encoding.UTF8);

            // 2. Also export Rozefield-compatible areas/<scene>.json, npcs/*.json, dialogue/*.json
            ExportRozefieldPackFiles(entities, sceneId);
            LastEvent = $"Saved & exported {entities.Count} entities ({DateTime.Now:HH:mm:ss})";
        }

        private void ExportRozefieldPackFiles(List<HikariEntity> entities, int sceneId)
        {
            string areasDir = Path.Combine(PackDir, "areas");
            string npcsDir = Path.Combine(PackDir, "npcs");
            string dlgDir = Path.Combine(PackDir, "dialogue");
            Directory.CreateDirectory(areasDir);
            Directory.CreateDirectory(npcsDir);
            Directory.CreateDirectory(dlgDir);

            var npcs = new List<string>();
            var spawns = new List<string>();
            var chests = new List<string>();
            var triggers = new List<string>();
            string entryJson = "{\"x\": 0, \"y\": 0, \"z\": 0}";

            foreach (var e in entities)
            {
                int sx = Mathf.RoundToInt(e.Pos.x * 100f);
                int sy = Mathf.RoundToInt(e.Pos.y * 100f);
                int sz = Mathf.RoundToInt(e.Pos.z * 100f);
                int ry = ((int)e.RotEuler.y % 360 + 360) % 360;

                if (e.Kind == "npc")
                {
                    npcs.Add($"{{\"npc\": {e.TargetId}, \"pos\": {{\"x\": {sx}, \"y\": {sy}, \"z\": {sz}}}, \"rot\": {ry}}}");
                    string func = e.HasAction && e.ActionType == "Shop" ? "\"talk\", \"shop\"" : "\"talk\"";
                    string talkArr = e.HasDialogue ? e.DialogueId.ToString() : "";
                    File.WriteAllText(Path.Combine(npcsDir, $"{e.TargetId}.json"),
                        $"{{\n  \"id\": {e.TargetId},\n  \"name\": {{\"en\": \"{Esc(e.Name)}\"}},\n  \"title\": {{\"en\": \"{Esc(e.ActionType)}\"}},\n  \"functions\": [{func}],\n  \"talk\": [{talkArr}]\n}}\n",
                        Encoding.UTF8);
                }
                else if (e.Kind == "spawn")
                {
                    spawns.Add($"{{\"monster\": {e.TargetId}, \"pos\": {{\"x\": {sx}, \"y\": {sy}, \"z\": {sz}}}, \"count\": {e.ActionCount}, \"respawn_sec\": 60}}");
                }
                else if (e.Kind == "chest")
                {
                    chests.Add($"{{\"box\": {e.TargetId}, \"pos\": {{\"x\": {sx}, \"y\": {sy}, \"z\": {sz}}}, \"reward\": 0}}");
                }
                else if (e.Kind == "trigger")
                {
                    triggers.Add($"{{\"id\": \"{Esc(e.Name)}\", \"pos\": {{\"x\": {sx}, \"y\": {sy}, \"z\": {sz}}}, \"radius\": {Mathf.RoundToInt(e.ActionRadius * 100f)}, \"on_enter\": {{\"quest_step\": {e.TargetId}}}}}");
                }
                else if (e.Kind == "entry")
                {
                    entryJson = $"{{\"x\": {sx}, \"y\": {sy}, \"z\": {sz}}}";
                }

                if (e.HasDialogue && e.Lines.Count > 0)
                {
                    var lsb = new StringBuilder();
                    lsb.AppendLine("{");
                    lsb.AppendLine($"  \"id\": {e.DialogueId},");
                    lsb.AppendLine("  \"lines\": [");
                    for (int i = 0; i < e.Lines.Count; i++)
                    {
                        var ln = e.Lines[i];
                        lsb.Append($"    {{\"speaker\": {{\"en\": \"{Esc(ln.Speaker)}\"}}, \"text\": {{\"en\": \"{Esc(ln.Text)}\"}}");
                        if (ln.End || i == e.Lines.Count - 1) lsb.Append(", \"end\": true");
                        lsb.Append("}");
                        if (i < e.Lines.Count - 1) lsb.Append(",");
                        lsb.AppendLine();
                    }
                    lsb.AppendLine("  ]");
                    lsb.AppendLine("}");
                    File.WriteAllText(Path.Combine(dlgDir, $"{e.DialogueId}.json"), lsb.ToString(), Encoding.UTF8);
                }
            }

            string areaJson =
                $"{{\n  \"id\": \"{Esc(ActiveScene)}\",\n  \"map\": {sceneId},\n  \"name\": {{\"en\": \"{Esc(ActiveScene)}\"}},\n" +
                $"  \"npcs\": [{string.Join(", ", npcs)}],\n" +
                $"  \"spawns\": [{string.Join(", ", spawns)}],\n" +
                $"  \"chests\": [{string.Join(", ", chests)}],\n" +
                $"  \"triggers\": [{string.Join(", ", triggers)}],\n" +
                $"  \"entry\": {entryJson}\n}}\n";
            File.WriteAllText(Path.Combine(areasDir, ActiveScene + ".json"), areaJson, Encoding.UTF8);
        }

        public List<HikariEntity> LoadScene()
        {
            var list = new List<HikariEntity>();
            if (!File.Exists(SceneFilePath)) return list;
            try
            {
                string txt = File.ReadAllText(SceneFilePath, Encoding.UTF8);
                int idx = txt.IndexOf("\"entities\"", StringComparison.Ordinal);
                if (idx < 0) return list;
                int pos = txt.IndexOf('[', idx);
                if (pos < 0) return list;

                // Lightweight block parser for entity objects
                int depth = 0, objStart = -1;
                for (int i = pos + 1; i < txt.Length; i++)
                {
                    char c = txt[i];
                    if (c == '{') { if (depth == 0) objStart = i; depth++; }
                    else if (c == '}')
                    {
                        depth--;
                        if (depth == 0 && objStart >= 0)
                        {
                            string block = txt.Substring(objStart, i - objStart + 1);
                            var ent = ParseEntityBlock(block);
                            if (ent != null) list.Add(ent);
                            objStart = -1;
                        }
                    }
                    else if (c == ']' && depth == 0) break;
                }
                LastEvent = $"Hot-Reloaded {list.Count} entities ({DateTime.Now:HH:mm:ss})";
            }
            catch (Exception ex)
            {
                LastEvent = $"Load err: {ex.Message}";
            }
            return list;
        }

        private static HikariEntity ParseEntityBlock(string b)
        {
            var e = new HikariEntity
            {
                Uid = Str(b, "\"uid\"") ?? Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = Str(b, "\"name\"") ?? "Entity",
                Kind = Str(b, "\"kind\"") ?? "prop",
                TargetId = (int)Num(b, "\"target_id\"", 90001),
                PrefabPath = Str(b, "\"prefab\"") ?? "",
                Pos = Vec3(b, "\"pos\"", Vector3.zero),
                RotEuler = Vec3(b, "\"rot\"", Vector3.zero),
                Scale = Vec3(b, "\"scale\"", Vector3.one),
                HasCollider = Bool(b, "\"collider\"", true),
                HasAnimation = Bool(b, "\"has_anim\"", false),
                AnimationClip = Str(b, "\"anim\"") ?? "Idle",
                HasAction = Bool(b, "\"has_action\"", false),
                ActionType = Str(b, "\"action\"") ?? "Stand",
                ActionRadius = Num(b, "\"radius\"", 2.5f),
                ActionCount = (int)Num(b, "\"count\"", 3),
                HasDialogue = Bool(b, "\"has_dialogue\"", false),
                DialogueId = (int)Num(b, "\"dialogue_id\"", 900011),
            };
            int li = b.IndexOf("\"lines\"", StringComparison.Ordinal);
            if (li >= 0)
            {
                int lb = b.IndexOf('[', li), le = b.IndexOf(']', lb + 1);
                if (lb >= 0 && le > lb)
                {
                    string lsec = b.Substring(lb + 1, le - lb - 1);
                    int p = 0;
                    while (p < lsec.Length)
                    {
                        int s = lsec.IndexOf('{', p), en = s >= 0 ? lsec.IndexOf('}', s) : -1;
                        if (s < 0 || en < 0) break;
                        string lbk = lsec.Substring(s, en - s + 1);
                        e.Lines.Add(new HikariDialogueLine
                        {
                            Speaker = Str(lbk, "\"speaker\"") ?? "NPC",
                            Text = Str(lbk, "\"text\"") ?? "",
                            End = Bool(lbk, "\"end\"", false)
                        });
                        p = en + 1;
                    }
                }
            }
            return e;
        }

        private static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");
        private static string F(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        private static string Str(string s, string key)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return null;
            int c = s.IndexOf(':', i + key.Length);
            int q1 = c >= 0 ? s.IndexOf('"', c + 1) : -1;
            if (q1 < 0) return null;
            var sb = new StringBuilder();
            for (int k = q1 + 1; k < s.Length; k++)
            {
                if (s[k] == '\\' && k + 1 < s.Length) { sb.Append(s[++k]); continue; }
                if (s[k] == '"') return sb.ToString();
                sb.Append(s[k]);
            }
            return null;
        }

        private static float Num(string s, string key, float def)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return def;
            int c = s.IndexOf(':', i + key.Length);
            if (c < 0) return def;
            int j = c + 1;
            while (j < s.Length && (s[j] == ' ' || s[j] == '\t')) j++;
            int k = j;
            while (k < s.Length && (char.IsDigit(s[k]) || s[k] == '-' || s[k] == '.')) k++;
            return float.TryParse(s.Substring(j, k - j), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : def;
        }

        private static bool Bool(string s, string key, bool def)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return def;
            int c = s.IndexOf(':', i + key.Length);
            if (c < 0) return def;
            string sub = s.Substring(c + 1, Math.Min(10, s.Length - c - 1)).Trim();
            if (sub.StartsWith("true")) return true;
            if (sub.StartsWith("false")) return false;
            return def;
        }

        private static Vector3 Vec3(string s, string key, Vector3 def)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return def;
            int b1 = s.IndexOf('[', i), b2 = b1 >= 0 ? s.IndexOf(']', b1) : -1;
            if (b1 < 0 || b2 < 0) return def;
            var parts = s.Substring(b1 + 1, b2 - b1 - 1).Split(',');
            if (parts.Length < 3) return def;
            float.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x);
            float.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y);
            float.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z);
            return new Vector3(x, y, z);
        }

        public void Dispose() => _watcher?.Dispose();
    }
}
