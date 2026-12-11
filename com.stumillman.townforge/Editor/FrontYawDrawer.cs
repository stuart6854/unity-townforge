using System.Collections.Generic;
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
        private const float PreviewSize = 96f;
        private const float FieldWidth = 50f;

        private const int SideCount = 4;

        /// <summary>Door side shown on each button.</summary>
        private static string SideLabel(int side) => side switch { 0 => "+Z", 1 => "+X", 2 => "-Z", _ => "-X" };

        /// <summary>The turn that brings that side to +Z.</summary>
        private static float SideYaw(int side) => side switch { 0 => 0f, 1 => -90f, 2 => 180f, _ => 90f };

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float line = EditorGUIUtility.singleLineHeight;
            return GetPrefab(property) != null ? line + EditorGUIUtility.standardVerticalSpacing + PreviewSize : line;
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
                var texture = FrontPreviewCache.instance.Get(prefab, property.floatValue);
                if (texture != null)
                {
                    GUI.DrawTexture(preview, texture, ScaleMode.ScaleToFit);
                }
                else
                {
                    EditorGUI.HelpBox(preview, "No meshes", MessageType.None);
                }

                var caption = new Rect(preview.xMax + 6f, y, content.xMax - preview.xMax - 6f, PreviewSize);
                EditorGUI.LabelField(caption, "Seen from the street.\nThe door should face you.", EditorStyles.wordWrappedMiniLabel);
            }

            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }

        private GameObject GetPrefab(SerializedProperty property)
        {
            var attribute = (FrontYawAttribute)this.attribute;
            string path = property.propertyPath;
            int dot = path.LastIndexOf('.');
            string siblingPath = dot >= 0 ? path.Substring(0, dot + 1) + attribute.PrefabField : attribute.PrefabField;
            var sibling = property.serializedObject.FindProperty(siblingPath);
            return sibling != null && sibling.propertyType == SerializedPropertyType.ObjectReference ? sibling.objectReferenceValue as GameObject : null;
        }
    }

    /// <summary>Street-view thumbnails keyed by prefab and turn, rendered once each.</summary>
    internal class FrontPreviewCache : ScriptableSingleton<FrontPreviewCache>
    {
        private const int Size = 192;
        private readonly Dictionary<(GameObject, int), Texture2D> _textures = new();

        public Texture2D Get(GameObject prefab, float yaw)
        {
            var key = (prefab, Mathf.RoundToInt(Mathf.Repeat(yaw, 360f) * 10f));
            if (!_textures.TryGetValue(key, out var texture) || texture == null)
            {
                texture = Render(prefab, yaw);
                _textures[key] = texture;
            }

            return texture;
        }

        private void OnDisable()
        {
            foreach (var texture in _textures.Values)
            {
                if (texture != null)
                {
                    DestroyImmediate(texture);
                }
            }

            _textures.Clear();
        }

        private static Texture2D Render(GameObject prefab, float yaw)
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
                    return null;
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
                return texture;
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
