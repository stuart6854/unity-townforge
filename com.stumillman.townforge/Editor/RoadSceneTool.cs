using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Inspector section and Scene view tools for the hand-drawn roads on a builder.
    /// <list type="bullet">
    /// <item>Draw Road, then click points on the ground; Enter or right-click finishes, Esc cancels.</item>
    /// <item>Click a road to select it; drag its points to move them.</item>
    /// <item>Shift+click: extend the selected road from its nearer end.</item>
    /// <item>Ctrl+click on the selected road: add a point there; Ctrl+click a point: delete it.</item>
    /// <item>Delete: delete the selected road.</item>
    /// <item>Click a point to choose its shape in the inspector: Corner, Auto (smooth) or Bezier (drag its handles).</item>
    /// <item>Bends too tight for the road's width and pavement are drawn red.</item>
    /// </list>
    /// </summary>
    internal sealed class RoadSceneTool
    {
        private const float PickPixels = 12f;

        private bool _enabled;
        private bool _drawing;
        private int _selectedId = -1;
        private RoadClass _newClass = RoadClass.Main;
        private bool _newSmooth = true;
        private int _selectedKnot = -1;
        private float2? _hover;

        public bool Enabled => _enabled;

        /// <summary>Repaints the inspector this tool is drawn in (set by the builder's editor).</summary>
        public System.Action RepaintInspector;

        public void DrawInspector(TownGenerationState state)
        {
            EditorGUILayout.LabelField("Roads", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            _enabled = EditorGUILayout.Toggle(new GUIContent("Edit Roads In Scene", "Draw and edit hand-drawn roads in the Scene view."), _enabled);
            if (EditorGUI.EndChangeCheck())
            {
                _drawing = false;
                SceneView.RepaintAll();
            }

            var layout = state.roadLayout;
            if (!_enabled)
            {
                EditorGUILayout.LabelField($"{layout.handDrawn.Count} hand-drawn road(s).", EditorStyles.miniLabel);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _newClass = (RoadClass)EditorGUILayout.EnumPopup(new GUIContent("New Road Class"), _newClass);
                using (new EditorGUI.DisabledScope(layout.nextHandDrawnId > RoadLayout.MaxHandDrawnId))
                {
                    if (GUILayout.Toggle(_drawing, new GUIContent("Draw Road", "Click points on the ground. Enter or right-click finishes, Esc cancels."), "Button", GUILayout.Width(90f)) != _drawing)
                    {
                        _drawing = !_drawing;
                        if (_drawing)
                        {
                            _selectedId = -1;
                        }

                        SceneView.RepaintAll();
                    }
                }
            }

            _newSmooth = EditorGUILayout.Toggle(new GUIContent("Draw Smooth", "New roads curve smoothly through their points (Auto). Off: straight between points (Corner)."), _newSmooth);

            int tight = 0;
            foreach (var path in layout.handDrawn)
            {
                tight += IsTooTight(state, path) ? 1 : 0;
            }

            if (tight > 0)
            {
                EditorGUILayout.HelpBox($"{tight} road(s) bend tighter than their width and pavement allow (drawn red): their kerbs fold there. Ease the bends or narrow the roads.", MessageType.Warning);
            }

            EditorGUILayout.HelpBox(
                "Click a road to select it and drag its points. Shift+click extends the selected road; Ctrl+click on it adds a point, Ctrl+click a point deletes it; Delete removes the road. " +
                "Ends close to another road join it. Generate Roads to see the result.",
                MessageType.None);

            foreach (var path in layout.handDrawn)
            {
                bool selected = path.id == _selectedId;
                string label = $"Road {path.id}   {path.roadClass}, {path.knots.Count} points";
                if (GUILayout.Toggle(selected, label, EditorStyles.miniButton) != selected)
                {
                    _selectedId = selected ? -1 : path.id;
                    _selectedKnot = -1;
                    _drawing = false;
                    SceneView.RepaintAll();
                }
            }

            var current = layout.Find(_selectedId);
            if (current == null)
            {
                return;
            }

            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUI.BeginChangeCheck();
                var roadClass = (RoadClass)EditorGUILayout.EnumPopup("Class", current.roadClass);
                if (EditorGUI.EndChangeCheck())
                {
                    RoadEditing.SetClass(state, current, roadClass);
                }

                EditorGUI.BeginChangeCheck();
                float width = EditorGUILayout.FloatField(new GUIContent("Width Override", "Kerb to kerb. 0 uses the width of the class."), current.widthOverride);
                if (EditorGUI.EndChangeCheck())
                {
                    RoadEditing.SetWidth(state, current, width);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("Smooth All Points", "Make every point Auto: the road curves smoothly through them.")))
                    {
                        RoadEditing.SetAllKnotModes(state, current, KnotMode.Auto);
                    }

                    if (GUILayout.Button(new GUIContent("Straighten All Points", "Make every point a Corner: straight between points.")))
                    {
                        RoadEditing.SetAllKnotModes(state, current, KnotMode.Corner);
                    }
                }

                if (_selectedKnot >= 0 && _selectedKnot < current.knots.Count)
                {
                    EditorGUI.BeginChangeCheck();
                    var mode = (KnotMode)EditorGUILayout.EnumPopup(new GUIContent($"Point {_selectedKnot + 1} Shape", "Corner: straight segments meet here. Auto: smooth, handles worked out for you. Bezier: smooth, drag the handles in the Scene view."), current.knots[_selectedKnot].mode);
                    if (EditorGUI.EndChangeCheck())
                    {
                        RoadEditing.SetKnotMode(state, current, _selectedKnot, mode);
                        SceneView.RepaintAll();
                    }
                }
                else
                {
                    EditorGUILayout.LabelField("Click a point in the Scene view to change its shape.", EditorStyles.miniLabel);
                }

                if (IsTooTight(state, current))
                {
                    float radius = RoadCurve.MinRadius(current.knots, out _, out _);
                    EditorGUILayout.HelpBox($"Tightest bend: {radius:0.0} m radius. This road needs at least {Tightest(state, current):0.0} m.", MessageType.Warning);
                }

                if (GUILayout.Button("Delete Road"))
                {
                    RoadEditing.DeleteRoad(state, current);
                    _selectedId = -1;
                    SceneView.RepaintAll();
                }
            }
        }

        /// <summary>Draws and edits the roads. Call inside a drawing scope in the builder's local space.</summary>
        public void OnSceneGUI(TownGenerationState state, Transform builder)
        {
            if (!_enabled)
            {
                return;
            }

            var e = Event.current;
            var layout = state.roadLayout;
            var selected = layout.Find(_selectedId);
            float2? ground = GroundPoint(e.mousePosition, builder);

            if (_drawing)
            {
                HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            }

            // A plain click on a point of the selected road picks it (its handle still drags it).
            if (e.type == EventType.MouseDown && e.button == 0 && !e.shift && !EditorGUI.actionKey && selected != null && !_drawing)
            {
                int knot = KnotUnderMouse(selected, e.mousePosition);
                if (knot >= 0 && knot != _selectedKnot)
                {
                    _selectedKnot = knot;
                    Repaint();
                }
            }

            foreach (var path in layout.handDrawn)
            {
                DrawRoad(state, path, path == selected);
            }

            if (_drawing || (selected != null && e.shift))
            {
                DrawPreview(state, selected, ground, e);
            }

            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0 && ground.HasValue:
                    OnClick(state, selected, ground.Value, e);
                    break;
                case EventType.MouseDown when e.button == 1 && _drawing:
                    FinishDrawing(state);
                    e.Use();
                    break;
                case EventType.KeyDown when _drawing && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter):
                    FinishDrawing(state);
                    e.Use();
                    break;
                case EventType.KeyDown when _drawing && e.keyCode == KeyCode.Escape:
                    CancelDrawing(state);
                    e.Use();
                    break;
                case EventType.KeyDown when !_drawing && selected != null && (e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace):
                    RoadEditing.DeleteRoad(state, selected);
                    _selectedId = -1;
                    e.Use();
                    break;
                case EventType.MouseMove:
                    if (_drawing || e.shift)
                    {
                        _hover = ground;
                        SceneView.RepaintAll();
                    }

                    break;
            }
        }

        private void OnClick(TownGenerationState state, RoadPath selected, float2 point, Event e)
        {
            if (_drawing)
            {
                var drawing = state.roadLayout.Find(_selectedId);
                if (drawing == null)
                {
                    drawing = RoadEditing.AddRoad(state, _newClass, point, _newSmooth ? KnotMode.Auto : KnotMode.Corner);
                    _selectedId = drawing?.id ?? -1;
                }
                else
                {
                    RoadEditing.AppendKnot(state, drawing, point, false);
                }

                e.Use();
                return;
            }

            if (selected != null && EditorGUI.actionKey)
            {
                int knot = KnotUnderMouse(selected, e.mousePosition);
                if (knot >= 0)
                {
                    RoadEditing.DeleteKnot(state, selected, knot);
                    _selectedKnot = -1;
                }
                else if (NearestSegment(selected, point, out int segment, out float2 onRoad) <= RoadWidth(state, selected))
                {
                    RoadEditing.InsertKnot(state, selected, segment + 1, onRoad);
                }

                e.Use();
                return;
            }

            if (selected != null && e.shift)
            {
                float2 first = selected.knots[0].position.xz;
                float2 last = selected.knots[^1].position.xz;
                RoadEditing.AppendKnot(state, selected, point, math.distancesq(point, first) < math.distancesq(point, last));
                e.Use();
                return;
            }

            // Plain click: select the road under the mouse (knot drags are handled by their handles).
            RoadPath hit = null;
            float best = float.MaxValue;
            foreach (var path in state.roadLayout.handDrawn)
            {
                float distance = NearestSegment(path, point, out _, out _);
                if (distance <= RoadWidth(state, path) * 0.5f + 1f && distance < best)
                {
                    best = distance;
                    hit = path;
                }
            }

            if (hit != null)
            {
                if (hit.id != _selectedId)
                {
                    _selectedKnot = -1;
                }

                _selectedId = hit.id;
                e.Use();
                SceneView.RepaintAll();
            }
        }

        private void FinishDrawing(TownGenerationState state)
        {
            var path = state.roadLayout.Find(_selectedId);
            if (path != null && path.knots.Count < 2)
            {
                RoadEditing.DeleteRoad(state, path);
                _selectedId = -1;
            }

            _drawing = false;
            SceneView.RepaintAll();
        }

        private void CancelDrawing(TownGenerationState state)
        {
            var path = state.roadLayout.Find(_selectedId);
            if (path != null && path.knots.Count < 2)
            {
                RoadEditing.DeleteRoad(state, path);
                _selectedId = -1;
            }

            _drawing = false;
            SceneView.RepaintAll();
        }

        private void DrawRoad(TownGenerationState state, RoadPath path, bool selected)
        {
            if (path.knots.Count == 0)
            {
                return;
            }

            // The curve, segment by segment; segments bending too tightly in red.
            float tightest = Tightest(state, path);
            var line = new List<Vector3>();
            for (int i = 0; i + 1 < path.knots.Count; i++)
            {
                line.Clear();
                var flat = new List<float2> { path.knots[i].position.xz };
                RoadCurve.FlattenSegment(path.knots, i, flat);
                foreach (var point in flat)
                {
                    line.Add(Lift(point));
                }

                bool tight = !RoadCurve.IsStraight(path.knots, i) && SegmentRadius(path, i) < tightest;
                Handles.color = tight ? Color.red : selected ? Color.white : ClassColor(path.roadClass);
                Handles.DrawAAPolyLine(selected || tight ? 6f : 4f, line.ToArray());
            }

            for (int i = 0; i < path.knots.Count; i++)
            {
                var knot = path.knots[i];
                Vector3 position = Lift(knot.position.xz);
                float size = HandleUtility.GetHandleSize(position) * (selected ? 0.09f : 0.05f);
                if (!selected)
                {
                    Handles.DotHandleCap(0, position, Quaternion.identity, size, EventType.Repaint);
                    continue;
                }

                // Corners are square handles, smooth points round; the picked point is yellow.
                Handles.color = i == _selectedKnot ? Color.yellow : Color.white;
                Handles.CapFunction cap = knot.mode == KnotMode.Corner ? Handles.RectangleHandleCap : Handles.DotHandleCap;
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.Slider2D(position, Vector3.up, Vector3.right, Vector3.forward, size, cap, Vector2.zero);
                if (EditorGUI.EndChangeCheck())
                {
                    RoadEditing.MoveKnot(state, path, i, new float2(moved.x, moved.z));
                }

                if (knot.mode == KnotMode.Bezier)
                {
                    DrawTangentHandles(state, path, i, position, size);
                }
            }
        }

        private static void DrawTangentHandles(TownGenerationState state, RoadPath path, int index, Vector3 position, float size)
        {
            var knot = path.knots[index];
            Handles.color = new Color(0.4f, 0.8f, 1f);
            if (index + 1 < path.knots.Count)
            {
                Vector3 handle = Lift(knot.position.xz + knot.tangentOut.xz);
                Handles.DrawLine(position, handle);
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.Slider2D(handle, Vector3.up, Vector3.right, Vector3.forward, size * 0.7f, Handles.CircleHandleCap, Vector2.zero);
                if (EditorGUI.EndChangeCheck())
                {
                    RoadEditing.SetTangentOut(state, path, index, new float2(moved.x, moved.z) - knot.position.xz);
                }
            }

            if (index > 0)
            {
                Vector3 handle = Lift(knot.position.xz + knot.tangentIn.xz);
                Handles.DrawLine(position, handle);
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.Slider2D(handle, Vector3.up, Vector3.right, Vector3.forward, size * 0.7f, Handles.CircleHandleCap, Vector2.zero);
                if (EditorGUI.EndChangeCheck())
                {
                    RoadEditing.SetTangentIn(state, path, index, new float2(moved.x, moved.z) - knot.position.xz);
                }
            }
        }

        private static float SegmentRadius(RoadPath path, int segment)
        {
            // Measured on the whole road (Auto tangents depend on the neighbours), this segment only.
            float radius = float.MaxValue;
            RoadCurve.Segment(path.knots, segment, out float2 p0, out float2 p1, out float2 p2, out float2 p3);
            const int samples = 24;
            for (int k = 0; k <= samples; k++)
            {
                float t = (float)k / samples;
                float2 d1 = RoadCurve.Derivative(p0, p1, p2, p3, t);
                float2 d2 = RoadCurve.SecondDerivative(p0, p1, p2, p3, t);
                float speed = math.length(d1);
                float curvature = speed > 1e-4f ? math.abs(d1.x * d2.y - d1.y * d2.x) / (speed * speed * speed) : 0f;
                if (curvature > 1e-6f)
                {
                    radius = math.min(radius, 1f / curvature);
                }
            }

            return radius;
        }

        private static float Tightest(TownGenerationState state, RoadPath path)
        {
            return RoadCurve.TightestRadius(path.Width(state.roadSettings), path.Pavement(state.roadSettings));
        }

        private static bool IsTooTight(TownGenerationState state, RoadPath path)
        {
            return RoadCurve.MinRadius(path.knots, out _, out _) < Tightest(state, path);
        }

        private void Repaint()
        {
            SceneView.RepaintAll();
            RepaintInspector?.Invoke();
        }

        private void DrawPreview(TownGenerationState state, RoadPath selected, float2? ground, Event e)
        {
            if (!ground.HasValue || e.type != EventType.Repaint)
            {
                return;
            }

            var path = _drawing ? state.roadLayout.Find(_selectedId) : selected;
            if (path == null || path.knots.Count == 0)
            {
                return;
            }

            float2 first = path.knots[0].position.xz;
            float2 last = path.knots[^1].position.xz;
            float2 from = !_drawing && math.distancesq(ground.Value, first) < math.distancesq(ground.Value, last) ? first : last;
            Handles.color = new Color(1f, 1f, 1f, 0.6f);
            Handles.DrawDottedLine(Lift(from), Lift(ground.Value), 4f);
        }

        private static int KnotUnderMouse(RoadPath path, Vector2 mouse)
        {
            for (int i = 0; i < path.knots.Count; i++)
            {
                Vector2 screen = HandleUtility.WorldToGUIPoint(Lift(path.knots[i].position.xz));
                if (Vector2.Distance(screen, mouse) <= PickPixels)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>Distance from a point to the road's curve, with the nearest segment (knot to knot) and point.</summary>
        private static float NearestSegment(RoadPath path, float2 point, out int segment, out float2 nearest)
        {
            float best = float.MaxValue;
            segment = -1;
            nearest = point;
            var flat = new List<float2>();
            for (int i = 0; i + 1 < path.knots.Count; i++)
            {
                flat.Clear();
                flat.Add(path.knots[i].position.xz);
                RoadCurve.FlattenSegment(path.knots, i, flat);
                for (int k = 0; k + 1 < flat.Count; k++)
                {
                    float2 a = flat[k];
                    float2 ab = flat[k + 1] - a;
                    float lengthSq = math.lengthsq(ab);
                    float t = lengthSq > 1e-8f ? math.saturate(math.dot(point - a, ab) / lengthSq) : 0f;
                    float2 candidate = a + ab * t;
                    float distance = math.distance(point, candidate);
                    if (distance < best)
                    {
                        best = distance;
                        segment = i;
                        nearest = candidate;
                    }
                }
            }

            return best;
        }

        private static float RoadWidth(TownGenerationState state, RoadPath path)
        {
            return path.Width(state.roadSettings);
        }

        /// <summary>Where the mouse ray meets the builder's ground plane (local y = 0), in local XZ.</summary>
        private static float2? GroundPoint(Vector2 mouse, Transform builder)
        {
            var ray = HandleUtility.GUIPointToWorldRay(mouse);
            Vector3 origin = builder.InverseTransformPoint(ray.origin);
            Vector3 direction = builder.InverseTransformDirection(ray.direction);
            if (Mathf.Abs(direction.y) < 1e-5f)
            {
                return null;
            }

            float t = -origin.y / direction.y;
            if (t < 0f)
            {
                return null;
            }

            Vector3 hit = origin + direction * t;
            return new float2(hit.x, hit.z);
        }

        private static Vector3 Lift(float2 point)
        {
            return new Vector3(point.x, 0.4f, point.y);
        }

        private static Color ClassColor(RoadClass roadClass)
        {
            return roadClass switch
            {
                RoadClass.Secondary => new Color(1f, 0.75f, 0.2f),
                RoadClass.Alley => new Color(0.6f, 0.9f, 0.4f),
                _ => new Color(1f, 0.45f, 0.2f),
            };
        }
    }
}
