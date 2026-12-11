using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A closed polygon on the XZ plane (x = X, y = Z), in the builder's local space.
    /// Convex or concave; must not self-intersect. Used for the town bounds and ignore areas.
    /// </summary>
    [Serializable]
    public class AreaPolygon
    {
        public List<float2> points = new();

        public bool IsValid => points != null && points.Count >= 3;

        public static AreaPolygon Rectangle(float2 size)
        {
            float2 half = size * 0.5f;
            return new AreaPolygon
            {
                points = new List<float2>
                {
                    new(-half.x, -half.y),
                    new(half.x, -half.y),
                    new(half.x, half.y),
                    new(-half.x, half.y),
                },
            };
        }
    }
}
