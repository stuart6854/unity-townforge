using System.Collections.Generic;

namespace StuMillman.TownForge
{
    /// <summary>The hand-drawn roads in <see cref="TownGenerationState.roadLayout"/>, in id order.</summary>
    public sealed class HandDrawnRoadSource : IRoadSource
    {
        public int IdBase => 0;

        public void Collect(GenerationContext context, List<RoadPath> output)
        {
            var paths = new List<RoadPath>();
            foreach (var path in context.State.roadLayout.handDrawn)
            {
                if (path != null && RoadLayout.IsHandDrawn(path.id) && path.knots.Count >= 2)
                {
                    paths.Add(path);
                }
            }

            paths.Sort((a, b) => a.id.CompareTo(b.id));
            output.AddRange(paths);
        }
    }
}
