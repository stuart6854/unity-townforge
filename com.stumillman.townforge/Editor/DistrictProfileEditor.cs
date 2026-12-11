using System;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>Adds an "Add Building Provider" menu listing every <see cref="IBuildingProvider"/> type.</summary>
    [CustomEditor(typeof(DistrictProfile))]
    public class DistrictProfileEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();

            if (GUILayout.Button("Add Building Provider"))
            {
                var menu = new GenericMenu();
                foreach (var type in TypeCache.GetTypesDerivedFrom<IBuildingProvider>())
                {
                    if (type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) == null)
                    {
                        continue;
                    }

                    var providerType = type;
                    menu.AddItem(new GUIContent(ObjectNames.NicifyVariableName(type.Name)), false, () => AddProvider(providerType));
                }

                menu.ShowAsContext();
            }

            if (GUILayout.Button(new GUIContent("Re-measure Stacked Providers", "Measure footprints and floor pitch again, even with auto-measure off.")))
            {
                var profile = (DistrictProfile)target;
                Undo.RecordObject(profile, "Re-measure providers");
                foreach (var provider in profile.providers)
                {
                    if (provider is StackedBuildingProvider stacked)
                    {
                        stacked.Measure(true);
                    }
                }

                EditorUtility.SetDirty(profile);
            }
        }

        private void AddProvider(Type type)
        {
            var profile = (DistrictProfile)target;
            Undo.RecordObject(profile, "Add building provider");
            profile.providers.Add((IBuildingProvider)Activator.CreateInstance(type));
            EditorUtility.SetDirty(profile);
        }
    }
}
