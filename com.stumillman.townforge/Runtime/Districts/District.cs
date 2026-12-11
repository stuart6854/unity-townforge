using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A painted part of the town that uses its own <see cref="DistrictProfile"/> (lot sizes,
    /// set-backs, buildings). Blocks belong to the district under their centre; blocks outside
    /// every district use <see cref="TownGenerationState.defaultProfile"/>.
    /// </summary>
    [Serializable]
    public class District
    {
        public string name = "District";
        [Tooltip("Outline on the XZ plane. Convex or concave.")]
        public AreaPolygon area = AreaPolygon.Rectangle(new float2(80f, 80f));
        public DistrictProfile profile;
        [Tooltip("Where districts overlap, the higher priority wins (then the earlier one in the list).")]
        public int priority;
    }

    public static class DistrictUtil
    {
        /// <summary>Index of the district containing <paramref name="point"/>, or -1 for none.</summary>
        public static int Find(IReadOnlyList<District> districts, float2 point)
        {
            int best = -1;
            for (int i = 0; i < districts.Count; i++)
            {
                var district = districts[i];
                if (district?.area == null || district.area.points.Count < 3)
                {
                    continue;
                }

                if (best >= 0 && district.priority <= districts[best].priority)
                {
                    continue;
                }

                if (Polygon2D.Contains(district.area.points, point))
                {
                    best = i;
                }
            }

            return best;
        }

        /// <summary>A stable colour per district index, for gizmos and handles.</summary>
        public static Color GetColor(int index)
        {
            if (index < 0)
            {
                return new Color(0.75f, 0.75f, 0.75f);
            }

            float hue = (index * 0.618034f + 0.55f) % 1f;
            return Color.HSVToRGB(hue, 0.65f, 1f);
        }
    }
}
