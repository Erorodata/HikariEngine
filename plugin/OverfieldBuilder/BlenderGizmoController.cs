using System;
using System.Collections.Generic;
using UnityEngine;

namespace OverfieldBuilder
{
    public enum GizmoMode { None, Grab, Rotate, Scale }
    public enum AxisLock { None, X, Y, Z }

    internal struct TransformSnapshot
    {
        public HikariEntity Entity;
        public Vector3 Pos;
        public Vector3 Rot;
        public Vector3 Scale;
    }

    /// <summary>
    /// Blender-grade modal 3D transform controller:
    ///   G = Grab/Move | R = Rotate | S = Scale
    ///   X / Y / Z = Lock Axis | Ctrl = Snap (0.5m / 15 deg / 0.25 scale)
    ///   Left Click = Confirm | Right Click or Esc = Cancel | Ctrl+Z = Undo
    /// </summary>
    public class BlenderGizmoController
    {
        public GizmoMode Mode { get; private set; } = GizmoMode.None;
        public AxisLock Axis { get; private set; } = AxisLock.None;
        public string StatusHint { get; private set; } = "";

        private HikariEntity _active;
        private Vector3 _startPos, _startRot, _startScale;
        private Vector3 _startMouse;
        private readonly Stack<TransformSnapshot> _undo = new Stack<TransformSnapshot>();

        private GameObject _gizmoRoot;
        private Renderer _rX, _rY, _rZ;

        public bool IsModalActive => Mode != GizmoMode.None;

        public void BeginModal(HikariEntity entity, GizmoMode mode)
        {
            if (entity == null || entity.Instance == null) return;
            _active = entity;
            entity.SyncFromInstance();
            _startPos = entity.Pos;
            _startRot = entity.RotEuler;
            _startScale = entity.Scale;
            _startMouse = Input.mousePosition;
            Mode = mode;
            Axis = AxisLock.None;
            UpdateHint();
        }

        public void PushUndo(HikariEntity entity)
        {
            if (entity == null || entity.Instance == null) return;
            entity.SyncFromInstance();
            _undo.Push(new TransformSnapshot
            {
                Entity = entity,
                Pos = entity.Pos,
                Rot = entity.RotEuler,
                Scale = entity.Scale
            });
        }

        public string PerformUndo()
        {
            while (_undo.Count > 0)
            {
                var u = _undo.Pop();
                if (u.Entity != null && u.Entity.Instance != null)
                {
                    u.Entity.Pos = u.Pos;
                    u.Entity.RotEuler = u.Rot;
                    u.Entity.Scale = u.Scale;
                    u.Entity.ApplyToInstance();
                    return $"Undo: restored {u.Entity.Name}";
                }
            }
            return "Nothing to undo";
        }

        public void Update(HikariEntity selected, bool allowHotkeys)
        {
            // Render RGB 3D axes on selected entity
            if (selected != null && selected.Instance != null)
                SyncAxes(selected.Instance.transform.position);
            else if (_gizmoRoot != null && _gizmoRoot.activeSelf)
                _gizmoRoot.SetActive(false);

            if (Mode != GizmoMode.None)
            {
                if (_active == null || _active.Instance == null) { CancelModal(); return; }

                if (Input.GetKeyDown(KeyCode.X)) { Axis = Axis == AxisLock.X ? AxisLock.None : AxisLock.X; UpdateHint(); }
                if (Input.GetKeyDown(KeyCode.Y)) { Axis = Axis == AxisLock.Y ? AxisLock.None : AxisLock.Y; UpdateHint(); }
                if (Input.GetKeyDown(KeyCode.Z)) { Axis = Axis == AxisLock.Z ? AxisLock.None : AxisLock.Z; UpdateHint(); }

                if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))
                {
                    CancelModal();
                    return;
                }
                if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Return))
                {
                    ConfirmModal();
                    return;
                }

                ApplyModalMouse();
                return;
            }

            if (!allowHotkeys || selected == null || selected.Instance == null) return;

            if (Input.GetKeyDown(KeyCode.G)) BeginModal(selected, GizmoMode.Grab);
            else if (Input.GetKeyDown(KeyCode.R)) BeginModal(selected, GizmoMode.Rotate);
            else if (Input.GetKeyDown(KeyCode.S)) BeginModal(selected, GizmoMode.Scale);
        }

        private void ApplyModalMouse()
        {
            Vector3 dm = Input.mousePosition - _startMouse;
            bool snap = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool fine = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            float sens = fine ? 0.2f : 1.0f;
            var cam = Camera.main;

            if (Mode == GizmoMode.Grab)
            {
                Vector3 delta;
                if (Axis == AxisLock.X) delta = new Vector3(dm.x * 0.025f * sens, 0f, 0f);
                else if (Axis == AxisLock.Y) delta = new Vector3(0f, dm.y * 0.025f * sens, 0f);
                else if (Axis == AxisLock.Z) delta = new Vector3(0f, 0f, dm.x * 0.025f * sens);
                else
                {
                    Vector3 right = cam != null ? cam.transform.right : Vector3.right;
                    Vector3 fwd = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized : Vector3.forward;
                    if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                    delta = (right * dm.x + fwd * dm.y) * (0.022f * sens);
                }
                Vector3 np = _startPos + delta;
                if (snap) np = new Vector3(Mathf.Round(np.x * 2f) / 2f, Mathf.Round(np.y * 2f) / 2f, Mathf.Round(np.z * 2f) / 2f);
                _active.Pos = np;
            }
            else if (Mode == GizmoMode.Rotate)
            {
                float ang = dm.x * 0.45f * sens;
                if (snap) ang = Mathf.Round(ang / 15f) * 15f;
                Vector3 nr = _startRot;
                if (Axis == AxisLock.X) nr.x += ang;
                else if (Axis == AxisLock.Z) nr.z += ang;
                else nr.y += ang; // default Y-up rotation
                _active.RotEuler = nr;
            }
            else if (Mode == GizmoMode.Scale)
            {
                float f = Mathf.Max(0.05f, 1f + dm.x * 0.005f * sens);
                if (snap) f = Mathf.Max(0.25f, Mathf.Round(f * 4f) / 4f);
                Vector3 ns = _startScale;
                if (Axis == AxisLock.X) ns.x = _startScale.x * f;
                else if (Axis == AxisLock.Y) ns.y = _startScale.y * f;
                else if (Axis == AxisLock.Z) ns.z = _startScale.z * f;
                else ns = _startScale * f;
                _active.Scale = ns;
            }

            _active.ApplyToInstance();
        }

        public void ConfirmModal()
        {
            if (_active != null)
            {
                _undo.Push(new TransformSnapshot { Entity = _active, Pos = _startPos, Rot = _startRot, Scale = _startScale });
                _active.SyncFromInstance();
            }
            Mode = GizmoMode.None;
            Axis = AxisLock.None;
            StatusHint = "";
        }

        public void CancelModal()
        {
            if (_active != null)
            {
                _active.Pos = _startPos;
                _active.RotEuler = _startRot;
                _active.Scale = _startScale;
                _active.ApplyToInstance();
            }
            Mode = GizmoMode.None;
            Axis = AxisLock.None;
            StatusHint = "";
        }

        private void UpdateHint()
        {
            string ax = Axis == AxisLock.None ? "Free" : $"Axis {Axis}";
            StatusHint = $"[{Mode.ToString().ToUpper()} · {ax}] Move mouse | X/Y/Z Lock | Ctrl=Snap | LMB=Confirm | RMB/Esc=Cancel";
        }

        private void SyncAxes(Vector3 pos)
        {
            if (_gizmoRoot == null)
            {
                _gizmoRoot = new GameObject("HikariBlenderGizmo");
                UnityEngine.Object.DontDestroyOnLoad(_gizmoRoot);
                _rX = MakeBar(_gizmoRoot.transform, "AxisX", new Vector3(0.75f, 0, 0), new Vector3(1.5f, 0.055f, 0.055f), Color.red);
                _rY = MakeBar(_gizmoRoot.transform, "AxisY", new Vector3(0, 0.75f, 0), new Vector3(0.055f, 1.5f, 0.055f), Color.green);
                _rZ = MakeBar(_gizmoRoot.transform, "AxisZ", new Vector3(0, 0, 0.75f), new Vector3(0.055f, 0.055f, 1.5f), Color.blue);
            }
            _gizmoRoot.SetActive(true);
            _gizmoRoot.transform.position = pos;
            if (_rX != null && _rX.material != null) _rX.material.color = (Axis == AxisLock.X) ? Color.yellow : Color.red;
            if (_rY != null && _rY.material != null) _rY.material.color = (Axis == AxisLock.Y) ? Color.yellow : Color.green;
            if (_rZ != null && _rZ.material != null) _rZ.material.color = (Axis == AxisLock.Z) ? Color.yellow : Color.blue;
        }

        private static Renderer MakeBar(Transform parent, string name, Vector3 pos, Vector3 scale, Color col)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube);
            c.name = name;
            var colComp = c.GetComponent<Collider>();
            if (colComp != null) UnityEngine.Object.Destroy(colComp);
            c.transform.SetParent(parent, false);
            c.transform.localPosition = pos;
            c.transform.localScale = scale;
            var r = c.GetComponent<Renderer>();
            if (r != null && r.material != null) r.material.color = col;
            return r;
        }
    }
}
