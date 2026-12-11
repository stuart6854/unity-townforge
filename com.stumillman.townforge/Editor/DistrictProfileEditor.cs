using System;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>Adds menus to pick the lot strategy and add building providers, listing every implementation.</summary>
    [CustomEditor(typeof(DistrictProfile))]
    public class DistrictProfileEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var profile = (DistrictProfile)target;
            DrawDefaultInspector();
            EditorGUILayout.Space();

            string current = profile.lotStrategy != null ? ObjectNames.NicifyVariableName(profile.lotStrategy.GetType().Name) : "None (detached plots)";
            if (GUILayout.Button($"Lot Strategy: {current}  ▾"))
            {
                ShowTypeMenu<ILotStrategy>(SetLotStrategy);
            }

            if (GUILayout.Button("Add Building Provider  ▾"))
            {
                ShowTypeMenu<IBuildingProvider>(AddProvider);
            }

            if (GUILayout.Button(new GUIContent("Re-measure Stacked Providers", "Measure footprints and floor pitch again, even with auto-measure off.")))
            {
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

        private static void ShowTypeMenu<T>(Action<Type> onPick)
        {
            var menu = new GenericMenu();
            foreach (var type in TypeCache.GetTypesDerivedFrom<T>())
            {
                if (type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) == null)
                {
                    continue;
                }

                var picked = type;
                menu.AddItem(new GUIContent(ObjectNames.NicifyVariableName(type.Name)), false, () => onPick(picked));
            }

            menu.ShowAsContext();
        }

        private void SetLotStrategy(Type type)
        {
            var profile = (DistrictProfile)target;
            Undo.RecordObject(profile, "Set lot strategy");
            profile.lotStrategy = (ILotStrategy)Activator.CreateInstance(type);
            EditorUtility.SetDirty(profile);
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
