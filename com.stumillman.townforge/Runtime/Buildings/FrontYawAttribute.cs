using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Marks a float as a front turn (degrees around Y that make a prefab's front face +Z).
    /// The editor draws door-side buttons and a street-view preview of the prefab in <see cref="PrefabField"/>, a sibling field.
    /// </summary>
    public sealed class FrontYawAttribute : PropertyAttribute
    {
        public FrontYawAttribute(string prefabField, string doorField = null)
        {
            PrefabField = prefabField;
            DoorField = doorField;
        }

        public string PrefabField { get; }

        /// <summary>Optional sibling float2 (door offset) marked in the preview. Needs sibling footprint and footprintCentre fields.</summary>
        public string DoorField { get; }
    }
}
