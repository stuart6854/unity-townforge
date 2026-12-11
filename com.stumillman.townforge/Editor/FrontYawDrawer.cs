using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Draws a front turn as door-side buttons plus a preview of the prefab seen from the street,
    /// so the door should face the viewer when the turn is right.
    /// </summary>
    [CustomPropertyDrawer(typeof(FrontYawAttribute))]
    public class FrontYawDrawer : PropertyDrawer
    {
        private const float PreviewSize = 128f;
        private const float FieldWidth = 50f;

        private const int SideCount = 4;

        /// <summary>Door side shown on each button.</summary>
        private static string SideLabel(int side) => side switch { 0 => "+Z", 1 => "+X", 2 => "-Z", _ => "-X" };

        /// <summary>The turn that brings that side to +Z.</summary>
        private static float SideYaw(int side) => side switch { 0 => 0f, 1 => -90f, 2 => 180f, _ => 90f };

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float line = EditorGUIUtility.singleLineHeight;
            if (GetPrefab(property) == null)
            {
                return line;
            }

            float height = line + EditorGUIUtility.standardVerticalSpacing + PreviewSize;
            return FrontPreviewCache.instance.GetPendingHeight(property) != null ? height + EditorGUIUtility.standardVerticalSpacing + line : height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.Float)
            {
                EditorGUI.PropertyField(position, property, label);
                return;
            }

            label = EditorGUI.BeginProperty(position, label, property);
            var line = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            var content = EditorGUI.PrefixLabel(line, new GUIContent(label.text, ("Turn (degrees around Y) that makes the front face +Z. Pick the side the door is on, or type a turn. " + label.tooltip).Trim()));

            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;

            var field = new Rect(content.x, content.y, FieldWidth, content.height);
            EditorGUI.PropertyField(field, property, GUIContent.none);

            float buttonsX = field.xMax + 4f;
            float buttonWidth = Mathf.Max(28f, (content.xMax - buttonsX) / SideCount);
            float current = Mathf.Repeat(property.floatValue, 360f);
            for (int i = 0; i < SideCount; i++)
            {
                var button = new Rect(buttonsX + i * buttonWidth, content.y, buttonWidth, content.height);
                bool on = Mathf.Abs(Mathf.DeltaAngle(current, SideYaw(i))) < 0.5f;
                var style = i == 0 ? EditorStyles.miniButtonLeft : i == SideCount - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                var tip = new GUIContent(SideLabel(i), $"Door on the prefab's {SideLabel(i)} side (turn {SideYaw(i):0}).");
                if (GUI.Toggle(button, on, tip, style) && !on)
                {
                    property.floatValue = SideYaw(i);
                }
            }

            var prefab = GetPrefab(property);
            if (prefab != null)
            {
                float y = line.yMax + EditorGUIUtility.standardVerticalSpacing;
                var preview = new Rect(content.x, y, PreviewSize, PreviewSize);
                var rendered = FrontPreviewCache.instance.Get(prefab, property.floatValue);
                if (rendered.texture != null)
                {
                    GUI.DrawTexture(preview, rendered.texture, ScaleMode.ScaleToFit);
                    if (TryGetDoor(property, out var door))
                    {
                        DrawDoorMarker(preview, rendered.viewProjection, door);
                        EditorGUIUtility.AddCursorRect(preview, MouseCursor.ArrowPlus);
                        HandleDoorClick(property, prefab, preview, rendered.viewProjection);
                    }
                }
                else
                {
                    EditorGUI.HelpBox(preview, "No meshes", MessageType.None);
                }

                var caption = new Rect(preview.xMax + 6f, y, content.xMax - preview.xMax - 6f, PreviewSize);
                bool hasDoor = ((FrontYawAttribute)attribute).DoorField != null;
                string text = hasDoor
                    ? "Seen from the street. The door should face you.\nClick the door to set Door Offset (red marker). For an open doorway, click its bottom."
                    : "Seen from the street.\nThe door should face you.";
                float buttonHeight = EditorGUIUtility.singleLineHeight;
                var doorChild = hasDoor ? DoorFinder.FindDoorChild(prefab) : null;
                if (doorChild != null)
                {
                    caption.height -= buttonHeight + 2f;
                    var find = new Rect(caption.x, caption.yMax + 2f, Mathf.Min(caption.width, 150f), buttonHeight);
                    if (GUI.Button(find, new GUIContent("Find Door From Child", $"Use the child '{doorChild.name}': sets Front Yaw, Door Offset and Height Offset.")))
                    {
                        ApplyFromChild(property, prefab);
                    }
                }

                EditorGUI.LabelField(caption, text, EditorStyles.wordWrappedMiniLabel);

                var pending = FrontPreviewCache.instance.GetPendingHeight(property);
                if (pending != null)
                {
                    var row = new Rect(content.x, preview.yMax + EditorGUIUtility.standardVerticalSpacing, content.width, buttonHeight);
                    DrawPendingHeight(row, property, pending.Value);
                }
            }

            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }

        /// <summary>A click on the preview sets Door Offset from the mesh under it, and may offer a Height Offset.</summary>
        private static void HandleDoorClick(SerializedProperty property, GameObject prefab, Rect preview, Matrix4x4 viewProjection)
        {
            var current = Event.current;
            if (current.type != EventType.MouseDown || current.button != 0 || !preview.Contains(current.mousePosition))
            {
                return;
            }

            current.Use();
            var ndc = new Vector2((current.mousePosition.x - preview.x) / preview.width * 2f - 1f, 1f - (current.mousePosition.y - preview.y) / preview.height * 2f);
            var inverse = viewProjection.inverse;
            Vector4 near = inverse * new Vector4(ndc.x, ndc.y, -1f, 1f);
            Vector4 far = inverse * new Vector4(ndc.x, ndc.y, 1f, 1f);
            Vector3 from = (Vector3)near / near.w;
            Vector3 to = (Vector3)far / far.w;
            if (!DoorFinder.TrySuggestFromClick(prefab, property.floatValue, new Ray(from, to - from), out var suggestion))
            {
                return;
            }

            Apply(property, suggestion, applyHeight: false);
        }

        private void ApplyFromChild(SerializedProperty property, GameObject prefab)
        {
            var door = DoorFinder.FindDoorChild(prefab);
            property.floatValue = DoorFinder.GuessFrontYaw(prefab, door);
            if (DoorFinder.TrySuggestFromChild(prefab, property.floatValue, out var suggestion))
            {
                Apply(property, suggestion, applyHeight: true);
            }
        }

        /// <summary>Writes Door Offset; Height Offset too, or offers it as a button when it would change.</summary>
        private static void Apply(SerializedProperty property, DoorFinder.Suggestion suggestion, bool applyHeight)
        {
            var offset = FindSibling(property, "doorOffset");
            if (offset != null)
            {
                offset.FindPropertyRelative("x").floatValue = Round(suggestion.doorOffset.x);
                offset.FindPropertyRelative("y").floatValue = Round(suggestion.doorOffset.y);
            }

            var height = FindSibling(property, "heightOffset");
            FrontPreviewCache.instance.SetPendingHeight(property, null);
            if (height != null)
            {
                float value = Round(suggestion.heightOffset);
                if (applyHeight)
                {
                    height.floatValue = value;
                }
                else if (Mathf.Abs(height.floatValue - value) > 0.01f)
                {
                    FrontPreviewCache.instance.SetPendingHeight(property, value);
                }
            }

            property.serializedObject.ApplyModifiedProperties();
            GUI.changed = true; // so the owning editor sees the change (and marks stages stale)
        }

        private static void DrawPendingHeight(Rect row, SerializedProperty property, float value)
        {
            var height = FindSibling(property, "heightOffset");
            if (height == null)
            {
                return;
            }

            string reason = value < 0f ? $"The door is {-value:0.00} m up with no step down." : "The door has steps down to the ground.";
            var label = new Rect(row.x, row.y, row.width - 140f, row.height);
            var apply = new Rect(label.xMax + 4f, row.y, 80f, row.height);
            var dismiss = new Rect(apply.xMax + 4f, row.y, 52f, row.height);
            EditorGUI.LabelField(label, new GUIContent($"{reason} Height Offset {value:0.00}?", $"Currently {height.floatValue:0.00}."), EditorStyles.miniLabel);
            if (GUI.Button(apply, "Set Height", EditorStyles.miniButton))
            {
                height.floatValue = value;
                FrontPreviewCache.instance.SetPendingHeight(property, null);
                GUI.changed = true;
            }

            if (GUI.Button(dismiss, "Keep", EditorStyles.miniButton))
            {
                FrontPreviewCache.instance.SetPendingHeight(property, null);
            }
        }

        private static float Round(float value) => Mathf.Round(value * 100f) / 100f;

        private GameObject GetPrefab(SerializedProperty property)
        {
            var sibling = FindSibling(property, ((FrontYawAttribute)attribute).PrefabField);
            return sibling != null && sibling.propertyType == SerializedPropertyType.ObjectReference ? sibling.objectReferenceValue as GameObject : null;
        }

        /// <summary>The door in the preview's space: the prefab sits at the origin turned by the front yaw, so the street is +Z and the viewer's right is -X.</summary>
        private bool TryGetDoor(SerializedProperty property, out Vector3 door)
        {
            door = default;
            string doorField = ((FrontYawAttribute)attribute).DoorField;
            if (doorField == null)
            {
                return false;
            }

            var offset = FindSibling(property, doorField);
            var size = FindSibling(property, "footprint");
            var centre = FindSibling(property, "footprintCentre");
            if (offset == null || size == null || centre == null)
            {
                return false;
            }

            float2 o = ReadFloat2(offset);
            float2 s = ReadFloat2(size);
            float2 c = ReadFloat2(centre);
            door = new Vector3(c.x - o.x, 0f, c.y + s.y * 0.5f - o.y);
            return true;
        }

        private static void DrawDoorMarker(Rect preview, Matrix4x4 viewProjection, Vector3 door)
        {
            Vector2 ToGui(Vector3 world)
            {
                Vector4 clip = viewProjection * new Vector4(world.x, world.y, world.z, 1f);
                Vector2 ndc = new Vector2(clip.x, clip.y) / Mathf.Max(1e-5f, clip.w);
                return new Vector2(preview.x + (ndc.x * 0.5f + 0.5f) * preview.width, preview.y + (0.5f - ndc.y * 0.5f) * preview.height);
            }

            Vector2 foot = ToGui(door);
            Vector2 head = ToGui(door + Vector3.up * 2.2f);
            var colour = new Color(1f, 0.2f, 0.2f);
            EditorGUI.DrawRect(new Rect(foot.x - 1f, Mathf.Min(foot.y, head.y), 2f, Mathf.Abs(foot.y - head.y)), colour);
            EditorGUI.DrawRect(new Rect(foot.x - 3f, foot.y - 3f, 6f, 6f), colour);
        }

        private static float2 ReadFloat2(SerializedProperty property)
        {
            var x = property.FindPropertyRelative("x");
            var y = property.FindPropertyRelative("y");
            return x != null && y != null ? new float2(x.floatValue, y.floatValue) : float2.zero;
        }

        private static SerializedProperty FindSibling(SerializedProperty property, string name)
        {
            string path = property.propertyPath;
            int dot = path.LastIndexOf('.');
            return property.serializedObject.FindProperty(dot >= 0 ? path.Substring(0, dot + 1) + name : name);
        }
    }

    /// <summary>Street-view thumbnails keyed by prefab and turn, rendered once each.</summary>
    internal class FrontPreviewCache : ScriptableSingleton<FrontPreviewCache>
    {
        private const int Size = 192;
        private readonly Dictionary<(GameObject, int), (Texture2D texture, Matrix4x4 viewProjection)> _textures = new();
        private readonly Dictionary<(Object, string), float> _pendingHeights = new();

        /// <summary>A Height Offset suggested by the last door click on this field, waiting for the designer.</summary>
        public float? GetPendingHeight(SerializedProperty property)
        {
            return _pendingHeights.TryGetValue((property.serializedObject.targetObject, property.propertyPath), out float value) ? value : null;
        }

        public void SetPendingHeight(SerializedProperty property, float? value)
        {
            var key = (property.serializedObject.targetObject, property.propertyPath);
            if (value == null)
            {
                _pendingHeights.Remove(key);
            }
            else
            {
                _pendingHeights[key] = value.Value;
            }
        }

        /// <summary>The thumbnail and the camera's view-projection matrix (to mark points on it).</summary>
        public (Texture2D texture, Matrix4x4 viewProjection) Get(GameObject prefab, float yaw)
        {
            var key = (prefab, Mathf.RoundToInt(Mathf.Repeat(yaw, 360f) * 10f));
            if (!_textures.TryGetValue(key, out var rendered) || rendered.texture == null)
            {
                rendered = Render(prefab, yaw);
                _textures[key] = rendered;
            }

            return rendered;
        }

        private void OnDisable()
        {
            foreach (var (texture, _) in _textures.Values)
            {
                if (texture != null)
                {
                    DestroyImmediate(texture);
                }
            }

            _textures.Clear();
        }

        private static (Texture2D, Matrix4x4) Render(GameObject prefab, float yaw)
        {
            var utility = new PreviewRenderUtility();
            GameObject instance = null;
            try
            {
                instance = Instantiate(prefab);
                instance.hideFlags = HideFlags.HideAndDontSave;
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, yaw, 0f));
                utility.AddSingleGO(instance);

                var renderers = instance.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0)
                {
                    return (null, Matrix4x4.identity);
                }

                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers)
                {
                    bounds.Encapsulate(renderer.bounds);
                }

                // Street side is +Z after the turn: look back at the front from slightly above.
                float distance = 0.8f * bounds.extents.magnitude / Mathf.Sin(15f * Mathf.Deg2Rad); // roughly fits the bounding sphere in a 30 degree view
                var camera = utility.camera;
                camera.fieldOfView = 30f;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = distance * 4f;
                camera.transform.position = bounds.center + new Vector3(0.25f, 0.4f, 1f).normalized * distance;
                camera.transform.LookAt(bounds.center);

                utility.lights[0].intensity = 1.1f;
                utility.lights[0].transform.rotation = Quaternion.Euler(40f, 160f, 0f);
                utility.lights[1].intensity = 0.5f;
                utility.ambientColor = new Color(0.35f, 0.35f, 0.4f);

                utility.BeginStaticPreview(new Rect(0f, 0f, Size, Size));
                utility.Render(true);
                var texture = utility.EndStaticPreview();
                texture.hideFlags = HideFlags.HideAndDontSave;
                return (texture, camera.projectionMatrix * camera.worldToCameraMatrix);
            }
            finally
            {
                if (instance != null)
                {
                    DestroyImmediate(instance);
                }

                utility.Cleanup();
            }
        }
    }
}
