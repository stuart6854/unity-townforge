using UnityEditor;

namespace StuMillman.TownForge.Editor
{
    /// <summary>Marks the Dressing stage stale in towns that use this kit when it changes.</summary>
    [CustomEditor(typeof(DressingKit))]
    public class DressingKitEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (DrawDefaultInspector())
            {
                StaleMarker.MarkDependents(target, StaleMarker.Change.Dressing);
            }
        }
    }
}
