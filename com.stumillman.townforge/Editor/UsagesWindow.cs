using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Lists the catalogs, kits and profiles that use a prefab or material. Open it from a prefab
    /// (Assets > TownForge > Find Usages), a generated object in the scene (GameObject > TownForge >
    /// Find Usages) or Tools > TownForge > Find Usages; its eyedropper picks an object in the Scene view.
    /// </summary>
    public class UsagesWindow : EditorWindow
    {
        [SerializeField] private Object _target;
        private List<UsageFinder.Usage> _usages = new();
        private Vector2 _scroll;
        private bool _picking;
        private GameObject _hovered;

        [MenuItem("Tools/TownForge/Find Usages", priority = 20)]
        private static void OpenEmpty()
        {
            Open(null);
        }

        [MenuItem("Assets/TownForge/Find Usages", priority = 1000)]
        private static void FromAsset()
        {
            Open(Selection.activeObject);
        }

        [MenuItem("Assets/TownForge/Find Usages", true)]
        private static bool CanFromAsset()
        {
            return Selection.activeObject != null && EditorUtility.IsPersistent(Selection.activeObject) && !AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(Selection.activeObject));
        }

        [MenuItem("GameObject/TownForge/Find Usages", priority = 40)]
        private static void FromScene()
        {
            Open(UsageFinder.Resolve(Selection.activeGameObject));
        }

        [MenuItem("GameObject/TownForge/Find Usages", true)]
        private static bool CanFromScene()
        {
            return Selection.activeGameObject != null;
        }

        /// <summary>Opens the window and lists the usages of <paramref name="target"/>.</summary>
        public static void Open(Object target)
        {
            var window = GetWindow<UsagesWindow>("TownForge Usages");
            window.minSize = new Vector2(320f, 160f);
            window.SetTarget(target);
            window.Show();
        }

        private void SetTarget(Object target)
        {
            _target = target;
            Refresh();
        }

        private void OnEnable()
        {
            Refresh();
        }

        private void OnDisable()
        {
            StopPicking();
        }

        private void StartPicking()
        {
            if (_picking)
            {
                return;
            }

            _picking = true;
            SceneView.duringSceneGui += OnSceneGui;
            SceneView.lastActiveSceneView?.Focus();
            SceneView.RepaintAll();
        }

        private void StopPicking()
        {
            if (!_picking)
            {
                return;
            }

            _picking = false;
            _hovered = null;
            SceneView.duringSceneGui -= OnSceneGui;
            SceneView.RepaintAll();
            Repaint();
        }

        /// <summary>While picking: highlight the object under the mouse; a click picks it, Escape or right-click cancels.</summary>
        private void OnSceneGui(SceneView view)
        {
            var current = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            switch (current.type)
            {
                case EventType.Layout:
                    view.wantsMouseMove = true; // for the hover highlight
                    HandleUtility.AddDefaultControl(control); // stop the scene view's own selection
                    break;
                case EventType.MouseMove:
                    var hovered = HandleUtility.PickGameObject(current.mousePosition, false);
                    if (hovered != _hovered)
                    {
                        _hovered = hovered;
                        view.Repaint();
                    }

                    break;
                case EventType.MouseDown when current.button == 0:
                    var picked = HandleUtility.PickGameObject(current.mousePosition, false);
                    current.Use();
                    StopPicking();
                    if (picked != null)
                    {
                        SetTarget(UsageFinder.Resolve(picked));
                        Focus();
                    }

                    break;
                case EventType.MouseDown when current.button == 1:
                case EventType.KeyDown when current.keyCode == KeyCode.Escape:
                    current.Use();
                    StopPicking();
                    break;
                case EventType.Repaint:
                    EditorGUIUtility.AddCursorRect(new Rect(0f, 0f, view.position.width, view.position.height), MouseCursor.ArrowPlus);
                    DrawPickingHud(view);
                    break;
            }
        }

        private void DrawPickingHud(SceneView view)
        {
            var source = _hovered != null ? UsageFinder.Resolve(_hovered) : null;
            if (_hovered != null)
            {
                foreach (var renderer in (PrefabUtility.GetNearestPrefabInstanceRoot(_hovered) ?? _hovered).GetComponentsInChildren<Renderer>())
                {
                    var b = renderer.bounds;
                    Handles.color = new Color(1f, 0.6f, 0.1f);
                    Handles.DrawWireCube(b.center, b.size);
                }
            }

            Handles.BeginGUI();
            string text = source != null && source != _hovered ? $"{_hovered.name}  →  prefab {source.name}" : _hovered != null ? _hovered.name : "Click an object to find its usages";
            var content = new GUIContent($"Find Usages: {text}   (Esc to cancel)");
            var size = EditorStyles.helpBox.CalcSize(content);
            GUI.Label(new Rect(10f, 10f, size.x + 8f, size.y + 4f), content, EditorStyles.helpBox);
            Handles.EndGUI();
        }

        private void OnProjectChange()
        {
            Refresh();
            Repaint();
        }

        private void Refresh()
        {
            _usages = _target != null ? UsageFinder.Find(_target) : new List<UsageFinder.Usage>();
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                var target = EditorGUILayout.ObjectField(new GUIContent("Object", "A prefab, material or other asset. Drop a generated object from the scene to look up its prefab."), _target, typeof(Object), true);
                if (EditorGUI.EndChangeCheck())
                {
                    SetTarget(UsageFinder.Resolve(target));
                }

                var icon = EditorGUIUtility.FindTexture(EditorGUIUtility.isProSkin ? "d_eyeDropper.Large" : "eyeDropper.Large");
                var pickContent = icon != null ? new GUIContent(icon) : new GUIContent("Pick");
                pickContent.tooltip = "Pick an object in the Scene view (Esc to cancel). A generated object looks up its prefab.";
                if (GUILayout.Toggle(_picking, pickContent, EditorStyles.miniButton, GUILayout.Width(icon != null ? 28f : 40f), GUILayout.Height(18f)) != _picking)
                {
                    if (_picking)
                    {
                        StopPicking();
                    }
                    else
                    {
                        StartPicking();
                    }
                }

                if (GUILayout.Button(new GUIContent("Refresh", "Search again."), GUILayout.Width(64f)))
                {
                    Refresh();
                }
            }

            if (_target == null)
            {
                EditorGUILayout.HelpBox(_picking ? "Click an object in the Scene view. Esc or right-click cancels." : "Pick a prefab or material, or use the eyedropper to click an object in the Scene view, to see which catalogs, kits and profiles use it.", MessageType.None);
                return;
            }

            EditorGUILayout.LabelField(_usages.Count == 0 ? "Not used by any TownForge asset." : $"Used in {_usages.Count} place{(_usages.Count == 1 ? "" : "s")}:", EditorStyles.miniBoldLabel);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var usage in _usages)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var content = EditorGUIUtility.ObjectContent(usage.Asset, usage.Asset.GetType());
                    content.tooltip = "Select it in the Project window and show it in the Inspector.";
                    if (GUILayout.Button(content, EditorStyles.label, GUILayout.Height(18f), GUILayout.MaxWidth(position.width * 0.45f)))
                    {
                        Selection.activeObject = usage.Asset;
                        EditorGUIUtility.PingObject(usage.Asset);
                    }

                    EditorGUILayout.LabelField(usage.Label, EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.EndScrollView();
        }
    }
}
