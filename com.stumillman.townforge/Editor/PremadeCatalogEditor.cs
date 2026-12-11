using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>Catalog helpers: add the selected prefabs, re-measure every entry.</summary>
    [CustomEditor(typeof(PremadeCatalog))]
    public class PremadeCatalogEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var catalog = (PremadeCatalog)target;
            EditorGUILayout.HelpBox(
                "Set each entry's Front Yaw to the side its door is on; the preview shows it from the street. Then click the door in the preview to set Door Offset (it offers a Height Offset when the door has no step down). Prefabs with a child named like a door are set up when added, or with Find Doors. Footprints are measured from the meshes; turn off Auto Measure to set one by hand.",
                MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                var prefabs = GetSelectedPrefabs();
                using (new EditorGUI.DisabledScope(prefabs.Count == 0))
                {
                    if (GUILayout.Button(new GUIContent($"Add Selected Prefabs ({prefabs.Count})", "Select prefabs in the Project window (lock this Inspector first).")))
                    {
                        Undo.RecordObject(catalog, "Add prefabs to catalog");
                        AddPrefabs(catalog, prefabs);
                        EditorUtility.SetDirty(catalog);
                        StaleMarker.MarkDependents(catalog, StaleMarker.Change.Buildings);
                    }
                }

                int withDoors = catalog.entries.FindAll(e => e != null && DoorFinder.FindDoorChild(e.prefab) != null).Count;
                using (new EditorGUI.DisabledScope(withDoors == 0))
                {
                    if (GUILayout.Button(new GUIContent($"Find Doors ({withDoors})", "For entries whose prefab has a child named like a door (\"Door\", \"Entrance\"): set Front Yaw, Door Offset and Height Offset from it.")))
                    {
                        Undo.RecordObject(catalog, "Find doors");
                        foreach (var entry in catalog.entries)
                        {
                            if (entry != null)
                            {
                                ApplyDoorFromChild(entry);
                            }
                        }

                        EditorUtility.SetDirty(catalog);
                        StaleMarker.MarkDependents(catalog, StaleMarker.Change.Buildings);
                    }
                }

                if (GUILayout.Button("Re-measure All"))
                {
                    Undo.RecordObject(catalog, "Re-measure catalog");
                    catalog.MeasureAll(true);
                    EditorUtility.SetDirty(catalog);
                    StaleMarker.MarkDependents(catalog, StaleMarker.Change.Buildings);
                }
            }

            EditorGUILayout.Space();
            if (DrawDefaultInspector())
            {
                StaleMarker.MarkDependents(catalog, StaleMarker.Change.Buildings);
            }
        }

        [MenuItem("Assets/Create/TownForge/Premade Catalog From Selected Prefabs", priority = 200)]
        private static void CreateFromSelection()
        {
            var prefabs = GetSelectedPrefabs();
            string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(prefabs[0]))?.Replace('\\', '/');
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/PremadeCatalog.asset");

            var catalog = ScriptableObject.CreateInstance<PremadeCatalog>();
            AddPrefabs(catalog, prefabs);
            AssetDatabase.CreateAsset(catalog, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = catalog;
        }

        [MenuItem("Assets/Create/TownForge/Premade Catalog From Selected Prefabs", true)]
        private static bool CanCreateFromSelection()
        {
            return GetSelectedPrefabs().Count > 0;
        }

        /// <summary>Adds entries (sorted by name, skipping prefabs already listed) and measures them.</summary>
        public static void AddPrefabs(PremadeCatalog catalog, List<GameObject> prefabs)
        {
            prefabs.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            foreach (var prefab in prefabs)
            {
                if (catalog.entries.Exists(entry => entry.prefab == prefab))
                {
                    continue;
                }

                var entry = new PremadeEntry { prefab = prefab };
                entry.Measure(true);
                ApplyDoorFromChild(entry);
                catalog.entries.Add(entry);
            }
        }

        /// <summary>
        /// Sets an entry's Front Yaw, Door Offset and Height Offset from a child named like a door,
        /// re-measuring for the new turn. False if the prefab has no such child.
        /// </summary>
        public static bool ApplyDoorFromChild(PremadeEntry entry)
        {
            var door = DoorFinder.FindDoorChild(entry.prefab);
            if (door == null)
            {
                return false;
            }

            entry.frontYaw = DoorFinder.GuessFrontYaw(entry.prefab, door);
            entry.Measure(true);
            if (!DoorFinder.TrySuggestFromChild(entry.prefab, entry.frontYaw, out var suggestion))
            {
                return false;
            }

            entry.doorOffset = math.round(suggestion.doorOffset * 100f) / 100f;
            entry.heightOffset = math.round(suggestion.heightOffset * 100f) / 100f;
            return true;
        }

        private static List<GameObject> GetSelectedPrefabs()
        {
            var result = new List<GameObject>();
            foreach (var selected in Selection.GetFiltered<GameObject>(SelectionMode.Assets))
            {
                if (PrefabUtility.IsPartOfPrefabAsset(selected))
                {
                    result.Add(selected);
                }
            }

            return result;
        }
    }
}
