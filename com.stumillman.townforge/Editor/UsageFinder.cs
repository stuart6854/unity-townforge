using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Finds which TownForge assets (catalogs, dressing kits, road kits, district profiles) refer
    /// to an object such as a prefab or material, and in which slot.
    /// </summary>
    public static class UsageFinder
    {
        /// <summary>One reference: the asset that holds it and the slot it is in.</summary>
        public readonly struct Usage
        {
            public readonly Object Asset;
            public readonly string PropertyPath;
            public readonly string Label;

            public Usage(Object asset, string propertyPath, string label)
            {
                Asset = asset;
                PropertyPath = propertyPath;
                Label = label;
            }
        }

        /// <summary>
        /// Every TownForge settings asset in the project: ScriptableObjects from the TownForge
        /// runtime assembly, except town states (their generated records name every prefab placed).
        /// </summary>
        public static List<Object> FindTownForgeAssets()
        {
            var result = new List<Object>();
            var assembly = typeof(DistrictProfile).Assembly;
            foreach (var type in TypeCache.GetTypesDerivedFrom<ScriptableObject>())
            {
                if (type.Assembly != assembly || type.IsAbstract || type == typeof(TownGenerationState))
                {
                    continue;
                }

                foreach (string guid in AssetDatabase.FindAssets("t:" + type.Name))
                {
                    var asset = AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(guid), type);
                    if (asset != null && !result.Contains(asset))
                    {
                        result.Add(asset);
                    }
                }
            }

            result.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return result;
        }

        /// <summary>Usages of <paramref name="target"/> in every TownForge settings asset in the project.</summary>
        public static List<Usage> Find(Object target)
        {
            return Find(target, FindTownForgeAssets());
        }

        /// <summary>Usages of <paramref name="target"/> in <paramref name="assets"/>.</summary>
        public static List<Usage> Find(Object target, IEnumerable<Object> assets)
        {
            var result = new List<Usage>();
            if (target == null)
            {
                return result;
            }

            foreach (var asset in assets)
            {
                if (asset == null)
                {
                    continue;
                }

                using var serialized = new SerializedObject(asset);
                var property = serialized.GetIterator();
                while (property.NextVisible(true)) // visible only: skips hidden caches such as the last measured prefab
                {
                    if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue == target && property.propertyPath != "m_Script")
                    {
                        result.Add(new Usage(asset, property.propertyPath, ToLabel(property.propertyPath)));
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// The object to look up for a selection: a scene object made from a prefab (such as a
        /// generated building or prop) gives its prefab asset; anything else is used as it is.
        /// </summary>
        public static Object Resolve(Object selected)
        {
            if (selected is GameObject go && !EditorUtility.IsPersistent(go))
            {
                var root = PrefabUtility.GetNearestPrefabInstanceRoot(go);
                if (root != null)
                {
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(root);
                    if (source != null)
                    {
                        return source;
                    }
                }
            }

            return selected;
        }

        /// <summary>"entries.Array.data[3].piece.prefab" → "entries[3] › piece › prefab".</summary>
        public static string ToLabel(string propertyPath)
        {
            string path = Regex.Replace(propertyPath, @"\.Array\.data\[(\d+)\]", "[$1]");
            return path.Replace(".", " › ");
        }
    }
}
