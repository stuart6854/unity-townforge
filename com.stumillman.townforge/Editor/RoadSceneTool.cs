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
    /// </list>
    /// </summary>
    internal sealed class RoadSceneTool
    {
        private const float PickPixels = 12f;

        private bool _enabled;
        private bool _drawing;
        private int _selectedId = -1;
        private RoadClass _newClass = RoadClass.Main;
        private float2? _hover;

        public bool Enabled => _enabled;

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
                    drawing = RoadEditing.AddRoad(state, _newClass, point);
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

            var points = new Vector3[path.knots.Count];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = Lift(path.knots[i].position.xz);
            }

            Handles.color = selected ? Color.white : ClassColor(path.roadClass);
            Handles.DrawAAPolyLine(selected ? 6f : 4f, points);

            for (int i = 0; i < points.Length; i++)
            {
                float size = HandleUtility.GetHandleSize(points[i]) * (selected ? 0.09f : 0.05f);
                if (!selected)
                {
                    Handles.DotHandleCap(0, points[i], Quaternion.identity, size, EventType.Repaint);
                    continue;
                }

                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.Slider2D(points[i], Vector3.up, Vector3.right, Vector3.forward, size, Handles.DotHandleCap, Vector2.zero);
                if (EditorGUI.EndChangeCheck())
                {
                    RoadEditing.MoveKnot(state, path, i, new float2(moved.x, moved.z));
                }
            }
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

        /// <summary>Distance from a point to the road's polyline, with the nearest segment and point.</summary>
        private static float NearestSegment(RoadPath path, float2 point, out int segment, out float2 nearest)
        {
            float best = float.MaxValue;
            segment = -1;
            nearest = point;
            for (int i = 0; i + 1 < path.knots.Count; i++)
            {
                float2 a = path.knots[i].position.xz;
                float2 ab = path.knots[i + 1].position.xz - a;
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
