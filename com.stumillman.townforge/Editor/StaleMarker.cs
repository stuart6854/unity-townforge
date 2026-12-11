using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Marks stages stale in every town state that uses an asset when that asset changes: a
    /// district profile, a premade catalog or a dressing kit. The editors of those assets call it.
    /// </summary>
    public static class StaleMarker
    {
        /// <summary>The kinds of change, from the earliest stage they affect.</summary>
        public enum Change
        {
            /// <summary>Tags, lot strategy or lot settings.</summary>
            Lots,
            /// <summary>Building settings, providers or a catalog's entries.</summary>
            Buildings,
            /// <summary>The dressing kit, or what's in it.</summary>
            Dressing,
        }

        /// <summary>
        /// The earliest stage <paramref name="state"/> must regenerate after <paramref name="asset"/>
        /// changed in the way <paramref name="change"/> says, or null if the state doesn't use it.
        /// Building changes reach back to Lots where a terraced strategy cuts lots to building widths.
        /// </summary>
        public static StageId? GetStageToMark(TownGenerationState state, Object asset, Change change)
        {
            StageId? earliest = null;
            foreach (var profile in GetProfiles(state))
            {
                if (!Uses(profile, asset))
                {
                    continue;
                }

                var stage = change switch
                {
                    Change.Lots => StageId.Lots,
                    Change.Buildings => profile.lotStrategy is TerracedLotStrategy ? StageId.Lots : StageId.Buildings,
                    _ => StageId.Dressing,
                };

                if (earliest == null || stage < earliest.Value)
                {
                    earliest = stage;
                }
            }

            return earliest;
        }

        /// <summary>Marks the affected stages stale in every state asset in the project that uses <paramref name="asset"/>.</summary>
        public static void MarkDependents(Object asset, Change change)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(TownGenerationState)))
            {
                var state = AssetDatabase.LoadAssetAtPath<TownGenerationState>(AssetDatabase.GUIDToAssetPath(guid));
                var stage = state != null ? GetStageToMark(state, asset, change) : null;
                if (stage == null)
                {
                    continue;
                }

                var generator = new TownGenerator(state, TownForgeStages.CreateDefault());
                generator.BeforeChange += label => Undo.RecordObject(state, label);
                generator.MarkStale(stage.Value);
                EditorUtility.SetDirty(state);
            }
        }

        private static bool Uses(DistrictProfile profile, Object asset)
        {
            if (profile == asset || (asset != null && profile.dressing == asset))
            {
                return true;
            }

            foreach (var provider in profile.providers)
            {
                if (provider is PremadeBuildingProvider premade && premade.catalog != null && premade.catalog == asset)
                {
                    return true;
                }
            }

            return false;
        }

        private static IEnumerable<DistrictProfile> GetProfiles(TownGenerationState state)
        {
            var seen = new HashSet<DistrictProfile>();
            if (state.defaultProfile != null && seen.Add(state.defaultProfile))
            {
                yield return state.defaultProfile;
            }

            foreach (var district in state.districts)
            {
                if (district?.profile != null && seen.Add(district.profile))
                {
                    yield return district.profile;
                }
            }
        }
    }
}
