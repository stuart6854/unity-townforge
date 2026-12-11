using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A (rotatable, jittered) grid of straight roads across the town bounds, from
    /// <see cref="GridRoadSettings"/>. Emits one two-knot path per grid line, running past the
    /// bounds; the resolver clips them to the town area.
    /// </summary>
    public sealed class GridRoadSource : IRoadSource
    {
        private const float Overshoot = 1f;

        public int IdBase => RoadIds.GridSourceBase;

        public void Collect(GenerationContext context, List<RoadPath> output)
        {
            var state = context.State;
            var settings = state.roadSettings;
            var area = TownArea.FromState(state);
            if (settings.generator != RoadGenerator.Grid || !area.IsValid)
            {
                return;
            }

            var grid = new RoadGrid { yawDegrees = settings.yawDegrees };
            area.GetProjectedBounds(grid.AxisU, grid.AxisV, out float2 min, out float2 max);

            var rng = context.CreateRng();
            var uLines = new List<float>();
            var vLines = new List<float>();
            BuildLines(ref rng, min.x, max.x, settings.blockSize.x, settings.spacingJitter, uLines);
            BuildLines(ref rng, min.y, max.y, settings.blockSize.y, settings.spacingJitter, vLines);

            int index = 0;
            foreach (float u in uLines)
            {
                if (!Add(output, ref index, grid.ToPlane(u, min.y - Overshoot), grid.ToPlane(u, max.y + Overshoot)))
                {
                    return;
                }
            }

            foreach (float v in vLines)
            {
                if (!Add(output, ref index, grid.ToPlane(min.x - Overshoot, v), grid.ToPlane(max.x + Overshoot, v)))
                {
                    return;
                }
            }
        }

        private bool Add(List<RoadPath> output, ref int index, float2 from, float2 to)
        {
            if (index >= RoadIds.PathsPerSource)
            {
                Debug.LogWarning($"TownForge: the road grid has more than {RoadIds.PathsPerSource} lines; the rest were skipped. Use a larger block size.");
                return false;
            }

            output.Add(new RoadPath
            {
                id = IdBase + index++,
                roadClass = RoadClass.Main,
                knots = { new RoadKnot(from), new RoadKnot(to) },
            });
            return true;
        }

        private static void BuildLines(ref Unity.Mathematics.Random rng, float min, float max, float spacing, float jitter, List<float> lines)
        {
            spacing = math.max(spacing, 1f);
            jitter = math.clamp(jitter, 0f, 0.45f);
            float position = min + spacing * rng.NextFloat(0.25f, 0.75f);
            while (position < max)
            {
                lines.Add(position);
                position += spacing * (1f + rng.NextFloat(-jitter, jitter));
            }
        }
    }
}
