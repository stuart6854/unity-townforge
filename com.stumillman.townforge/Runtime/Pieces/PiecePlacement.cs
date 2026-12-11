using System;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>One placed prefab, in the builder's local space.</summary>
    [Serializable]
    public struct PiecePlacement
    {
        public GameObject prefab;
        public float3 position;
        public quaternion rotation;
    }
}
