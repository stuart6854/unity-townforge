using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Marks a float as a front turn (degrees around Y that make a prefab's front face +Z).
    /// The editor draws door-side buttons and a street-view preview of the prefab in <see cref="PrefabField"/>, a sibling field.
    /// </summary>
    public sealed class FrontYawAttribute : PropertyAttribute
    {
        public FrontYawAttribute(string prefabField)
        {
            PrefabField = prefabField;
        }

        public string PrefabField { get; }
    }
}
