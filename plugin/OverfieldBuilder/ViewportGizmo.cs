using System;
using UnityEngine;

namespace OverfieldBuilder
{
    /// <summary>
    /// Reusable 3D Viewport Gizmo (Move arrows / Rotate rings / Uniform Scale)
    /// archived from RozefieldPlugin for Overfield Builder.
    ///
    /// Features:
    ///   - Anchored on the target Transform's original pivot point (orange dot).
    ///   - Move mode: RGB 3D arrows projected to screen space; drag along axis in parent space.
    ///   - Rotate mode: RGB 3D rings with gimbal-lock-free local-axis Quaternion rotation
    ///     (dragStartQuat * Quaternion.AngleAxis(deltaDeg, localAxis)).
    ///   - Scale mode: white center ring for uniform scaling.
    ///   - Zero external dependencies (pure Unity IMGUI + Camera.main.WorldToScreenPoint).
    /// </summary>
    public class ViewportGizmo
    {
        public int Mode = 0;         // 0 = Move, 1 = Rotate, 2 = Scale
        public bool Visible = true;

        private int _dragAxis = -1;  // -1 = none, 0 = X, 1 = Y, 2 = Z, 3 = Uniform Scale
        private Vector2 _dragStartMouse;
        private Vector2 _dragAxisScreenDir;
        private Vector3 _dragStartPos;
        private Quaternion _dragStartQuat;
        private float _dragStartScale;
        private Texture2D _whiteTex;

        private void EnsureTex()
        {
            if (_whiteTex != null) return;
            _whiteTex = new Texture2D(1, 1);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();
        }

        private static bool WorldToGui(Camera cam, Vector3 worldPos, out Vector2 guiPos)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            guiPos = new Vector2(sp.x, Screen.height - sp.y);
            return sp.z > 0.05f;
        }

        private void DrawLine(Vector2 a, Vector2 b, Color col, float width)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1f) return;
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            var prevCol = GUI.color;
            var prevMat = GUI.matrix;
            GUI.color = col;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), _whiteTex);
            GUI.matrix = prevMat;
            GUI.color = prevCol;
        }

        private void DrawDot(Vector2 p, float radius, Color col)
        {
            var prevCol = GUI.color;
            GUI.color = col;
            GUI.DrawTexture(new Rect(p.x - radius, p.y - radius, radius * 2f, radius * 2f), _whiteTex);
            GUI.color = prevCol;
        }

        private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            if (l2 < 0.0001f) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>
        /// Call from MonoBehaviour.OnGUI() with the selected Transform to draw and manipulate it.
        /// Returns true if the transform was modified this frame.
        /// </summary>
        public bool DrawAndHandle(Transform pt, Camera cam = null)
        {
            if (!Visible || pt == null) return false;
            if (cam == null) cam = Camera.main;
            if (cam == null) return false;

            EnsureTex();
            bool modified = false;

            Transform parentT = pt.parent;
            Vector3 originW = pt.position;
            if (!WorldToGui(cam, originW, out Vector2 originS)) return false;

            Vector3[] axesW = new Vector3[3];
            if (Mode == 0 && parentT != null)
            {
                axesW[0] = parentT.right;
                axesW[1] = parentT.up;
                axesW[2] = parentT.forward;
            }
            else
            {
                axesW[0] = pt.right;
                axesW[1] = pt.up;
                axesW[2] = pt.forward;
            }

            Color[] axisCols = new[]
            {
                new Color(1f, 0.25f, 0.25f, 0.95f),
                new Color(0.25f, 1f, 0.35f, 0.95f),
                new Color(0.3f, 0.6f, 1f, 0.95f)
            };
            string[] axisNames = new[] { "X", "Y", "Z" };

            float camDist = Vector3.Distance(cam.transform.position, originW);
            float gizmoLen = Mathf.Clamp(camDist * 0.14f, 0.25f, 2.0f);

            var ev = Event.current;
            Vector2 mouse = ev.mousePosition;

            // Original pivot origin marker
            DrawDot(originS, 5f, new Color(1f, 0.65f, 0.1f, 1f));

            if (Mode == 0) // MOVE ARROWS
            {
                Vector2[] tips = new Vector2[3];
                bool[] valid = new bool[3];
                for (int i = 0; i < 3; i++)
                {
                    valid[i] = WorldToGui(cam, originW + axesW[i] * gizmoLen, out tips[i]);
                    if (!valid[i]) continue;
                    Color c = (_dragAxis == i) ? Color.yellow : axisCols[i];
                    DrawLine(originS, tips[i], c, _dragAxis == i ? 4.5f : 3f);
                    DrawDot(tips[i], _dragAxis == i ? 7f : 5.5f, c);
                    GUI.Label(new Rect(tips[i].x + 6, tips[i].y - 10, 20, 20), axisNames[i]);
                }

                if (ev.type == EventType.MouseDown && ev.button == 0)
                {
                    int hit = -1; float bestD = 16f;
                    for (int i = 0; i < 3; i++)
                    {
                        if (!valid[i]) continue;
                        float d = Mathf.Min(Vector2.Distance(mouse, tips[i]), DistToSegment(mouse, originS, tips[i]));
                        if (d < bestD) { bestD = d; hit = i; }
                    }
                    if (hit >= 0)
                    {
                        _dragAxis = hit;
                        _dragStartMouse = mouse;
                        Vector2 dir = tips[hit] - originS;
                        _dragAxisScreenDir = dir.sqrMagnitude > 1f ? dir.normalized : Vector2.right;
                        _dragStartPos = pt.localPosition;
                        ev.Use();
                    }
                }
                else if (ev.type == EventType.MouseDrag && _dragAxis >= 0 && _dragAxis <= 2)
                {
                    float pxDelta = Vector2.Dot(mouse - _dragStartMouse, _dragAxisScreenDir);
                    float worldPerPx = gizmoLen / Mathf.Max(25f, Vector2.Distance(originS, tips[_dragAxis]));
                    Vector3 p = _dragStartPos;
                    if (_dragAxis == 0) p.x += pxDelta * worldPerPx;
                    else if (_dragAxis == 1) p.y += pxDelta * worldPerPx;
                    else p.z += pxDelta * worldPerPx;
                    pt.localPosition = p;
                    modified = true;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseUp && _dragAxis >= 0)
                {
                    _dragAxis = -1;
                    ev.Use();
                }
            }
            else if (Mode == 1) // ROTATE RINGS (Quaternion local-axis, zero gimbal lock)
            {
                const int SEG = 36;
                float r = gizmoLen * 0.95f;
                int hoverHit = -1;
                float hoverBest = 14f;

                for (int axis = 0; axis < 3; axis++)
                {
                    Vector3 u = axesW[(axis + 1) % 3];
                    Vector3 v = axesW[(axis + 2) % 3];
                    Color c = (_dragAxis == axis) ? Color.yellow : axisCols[axis];
                    float w = (_dragAxis == axis) ? 4f : 2.5f;

                    Vector2 prev = Vector2.zero;
                    bool hasPrev = false;
                    for (int s = 0; s <= SEG; s++)
                    {
                        float a = (s / (float)SEG) * Mathf.PI * 2f;
                        Vector3 wp = originW + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * r;
                        if (WorldToGui(cam, wp, out Vector2 sp))
                        {
                            if (hasPrev)
                            {
                                DrawLine(prev, sp, c, w);
                                if (ev.type == EventType.MouseDown && ev.button == 0)
                                {
                                    float d = DistToSegment(mouse, prev, sp);
                                    if (d < hoverBest) { hoverBest = d; hoverHit = axis; }
                                }
                            }
                            prev = sp;
                            hasPrev = true;
                        }
                        else hasPrev = false;
                    }
                }

                if (ev.type == EventType.MouseDown && ev.button == 0 && hoverHit >= 0)
                {
                    _dragAxis = hoverHit;
                    _dragStartMouse = mouse;
                    _dragStartQuat = pt.localRotation;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseDrag && _dragAxis >= 0 && _dragAxis <= 2)
                {
                    float deltaDeg = ((mouse.x - _dragStartMouse.x) - (mouse.y - _dragStartMouse.y)) * 0.7f;
                    Vector3 localAxis = _dragAxis == 0 ? Vector3.right : (_dragAxis == 1 ? Vector3.up : Vector3.forward);
                    pt.localRotation = _dragStartQuat * Quaternion.AngleAxis(deltaDeg, localAxis);
                    modified = true;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseUp && _dragAxis >= 0)
                {
                    _dragAxis = -1;
                    ev.Use();
                }
            }
            else if (Mode == 2) // UNIFORM SCALE
            {
                Color c = (_dragAxis == 3) ? Color.yellow : Color.white;
                const int SEG = 24;
                Vector2 prev = Vector2.zero;
                for (int s = 0; s <= SEG; s++)
                {
                    float a = (s / (float)SEG) * Mathf.PI * 2f;
                    Vector2 sp = originS + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 34f;
                    if (s > 0) DrawLine(prev, sp, c, _dragAxis == 3 ? 4f : 2.5f);
                    prev = sp;
                }
                DrawDot(originS, 8f, c);

                if (ev.type == EventType.MouseDown && ev.button == 0 && Vector2.Distance(mouse, originS) <= 42f)
                {
                    _dragAxis = 3;
                    _dragStartMouse = mouse;
                    _dragStartScale = pt.localScale.x;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseDrag && _dragAxis == 3)
                {
                    float ns = Mathf.Clamp(_dragStartScale + (mouse.x - _dragStartMouse.x) * 0.005f, 0.1f, 5.0f);
                    pt.localScale = new Vector3(ns, ns, ns);
                    modified = true;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseUp && _dragAxis == 3)
                {
                    _dragAxis = -1;
                    ev.Use();
                }
            }

            return modified;
        }
    }
}
