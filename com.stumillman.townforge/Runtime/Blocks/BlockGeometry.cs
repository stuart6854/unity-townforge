using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>Shapes derived from a block: its full area, the pavement, and the buildable rest.</summary>
    public static class BlockGeometry
    {
        /// <summary>The block outline on the XZ plane (counter-clockwise).</summary>
        public static List<float2> Outline2D(Block block)
        {
            var outline = new List<float2>(block.outline.Count);
            foreach (var point in block.outline)
            {
                outline.Add(point.xz);
            }

            return outline;
        }

        /// <summary>The whole block, holes included.</summary>
        public static PathsD Area(Block block)
        {
            var paths = new PathsD { ClipperUtil.ToPath(block.outline) };
            foreach (var hole in block.holes)
            {
                paths.Add(ClipperUtil.ToPath(hole.points));
            }

            return paths;
        }

        /// <summary>The pavement strips along the block's road edges (may overlap at corners).</summary>
        public static PathsD PavementStrips(Block block)
        {
            var strips = new PathsD();
            float width = block.pavementWidth;
            if (width <= 0f)
            {
                return strips;
            }

            var outline = Outline2D(block);
            for (int k = 0; k < outline.Count && k < block.roadEdges.Count; k++)
            {
                if (!block.roadEdges[k])
                {
                    continue;
                }

                float2 a = outline[k];
                float2 b = outline[(k + 1) % outline.Count];
                float2 along = math.normalizesafe(b - a);
                float2 inward = new float2(-along.y, along.x);
                strips.Add(ClipperUtil.ToPath(new List<float2> { a, b, b + inward * width, a + inward * width }));
            }

            return ClipperUtil.Union(strips);
        }

        /// <summary>The block minus its pavement: where lots are cut.</summary>
        public static PathsD Buildable(Block block)
        {
            var area = Area(block);
            return block.pavementWidth > 0f ? ClipperUtil.Difference(area, PavementStrips(block)) : area;
        }

        /// <summary>The pavement as polygons, clipped to the block.</summary>
        public static List<PolygonShape> Pavement(Block block)
        {
            if (block.pavementWidth <= 0f)
            {
                return new List<PolygonShape>();
            }

            return ClipperUtil.Intersect(Area(block), PavementStrips(block));
        }
    }
}
