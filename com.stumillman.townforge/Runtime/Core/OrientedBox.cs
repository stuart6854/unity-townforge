using System;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A box rotated around the world Y axis. Used for the town bounds and ignore volumes.
    /// Stored as plain data (not a scene reference) so the state asset stays self-contained.
    /// </summary>
    [Serializable]
    public struct OrientedBox
    {
        public float3 center;
        public float3 size;
        public float yawDegrees;

        public quaternion Rotation => quaternion.RotateY(math.radians(yawDegrees));
    }
}
