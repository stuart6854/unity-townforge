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
        /// <summary>Interior curve points between the two nodes. Empty means straight (v1).</summary>
        public List<float3> controlPoints = new();
    }

    /// <summary>Road network. Nodes and edges are referenced by stable IDs, never by list index.</summary>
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
