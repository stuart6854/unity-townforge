using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    public enum SocketType
    {
        WallEdge,
        RoofEdge,
        RoadEnd,
        FloorStack,
    }

    /// <summary>A connection point on a piece. Pieces join where compatible sockets meet.</summary>
    [Serializable]
    public struct Socket
    {
        public string name;
        public SocketType type;
        public float3 localPosition;
        public quaternion localRotation;
    }

    /// <summary>A logical piece (e.g. "corner wall, ground floor") with one or more prefab variants.</summary>
    [CreateAssetMenu(menuName = "TownForge/Piece Definition", fileName = "PieceDefinition")]
    public class PieceDefinition : ScriptableObject
    {
        public List<GameObject> variants = new();
        /// <summary>Size in grid cells (see <see cref="PieceSet.cellSize"/>).</summary>
        public int2 footprintCells = new(1, 1);
        public List<Socket> sockets = new();
        public List<string> tags = new();
        [Min(0f)] public float weight = 1f;
    }
}
