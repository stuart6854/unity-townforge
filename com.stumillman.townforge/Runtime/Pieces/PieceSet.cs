using System.Collections.Generic;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A theme: the pieces a town is built from. Swap the set to change style.
    /// Note: pick results depend on the order of <see cref="pieces"/>; reordering changes layouts.
    /// </summary>
    [CreateAssetMenu(menuName = "TownForge/Piece Set", fileName = "PieceSet")]
    public class PieceSet : ScriptableObject
    {
        [Min(0.01f)] public float cellSize = 4f;
        public List<PieceDefinition> pieces = new();
    }
}
