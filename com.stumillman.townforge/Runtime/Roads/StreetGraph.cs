using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    public enum NodeKind
    {
        Junction,
        DeadEnd,
        BoundaryExit,
    }

    public enum RoadClass
    {
        Main,
        Secondary,
        Alley,
    }

    [Serializable]
    public class StreetNode
    {
        public int id;
        /// <summary>World position. Y is 0 until elevation support (v3).</summary>
        public float3 position;
        public NodeKind kind;
    }

    [Serializable]
    public class StreetEdge
    {
        public int id;
        public int fromNode;
        public int toNode;
        public RoadClass roadClass;
        public float width = 8f;
        /// <summary>Pavement on each side of this road.</summary>
        public float pavementWidth;
        /// <summary>The <see cref="RoadPath"/> this edge is a piece of. -1 for edges from before v2.</summary>
        public int pathId = -1;
        /// <summary>Flattened centreline from the from-node to the to-node, both ends included.</summary>
        public List<float3> points = new();

        /// <summary>Centreline on the XZ plane.</summary>
        public List<float2> Points2D()
        {
            var result = new List<float2>(points.Count);
            foreach (var point in points)
            {
                result.Add(point.xz);
            }

            return result;
        }
    }

    /// <summary>
    /// Road network. Nodes and edges are referenced by stable IDs, never by list index.
    /// v2 ids come from <see cref="RoadIds"/>; <see cref="AllocateId"/> is only used by the v1 grid stage.
    /// </summary>
    [Serializable]
    public class StreetGraph
    {
        public List<StreetNode> nodes = new();
        public List<StreetEdge> edges = new();
        public int nextId = 1;

        public int AllocateId() => nextId++;

        public void Clear()
        {
            nodes.Clear();
            edges.Clear();
            nextId = 1;
        }
    }
}
