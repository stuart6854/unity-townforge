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

        /// <summary>
        /// The pavement strips along the block's road edges, each as wide as that edge's pavement
        /// (may overlap at corners, and reach outside the block: intersect with <see cref="Area"/>).
        /// Where two road edges meet at an inward corner a disc fills the gap between their strips.
        /// </summary>
        public static PathsD PavementStrips(Block block)
        {
            var strips = new PathsD();
            var outline = Outline2D(block);
            int count = outline.Count;
            for (int k = 0; k < count; k++)
            {
                float width = block.PavementAt(k);
                if (width <= 0f)
                {
                    continue;
                }

                float2 a = outline[k];
                float2 b = outline[(k + 1) % count];
                float2 along = math.normalizesafe(b - a);
                float2 inward = new float2(-along.y, along.x);
                strips.Add(ClipperUtil.ToPath(new List<float2> { a, b, b + inward * width, a + inward * width }));

                // Inward (reflex) corner with the next road edge: the strips leave a wedge open.
                int next = (k + 1) % count;
                float nextWidth = block.PavementAt(next);
                float2 c = outline[(next + 1) % count];
                if (nextWidth > 0f && Polygon2D.Cross(b - a, c - b) < 0f)
                {
                    strips.Add(Disc(b, math.min(width, nextWidth)));
                }
            }

            return strips.Count > 0 ? ClipperUtil.Union(strips) : strips;
        }

        private static PathD Disc(float2 centre, float radius)
        {
            const int steps = 24;
            var path = new PathD(steps);
            for (int i = 0; i < steps; i++)
            {
                math.sincos(2f * math.PI * i / steps, out float sin, out float cos);
                path.Add(new PointD(centre.x + cos * radius, centre.y + sin * radius));
            }

            return path;
        }

        /// <summary>The block minus its pavement: where lots are cut.</summary>
        public static PathsD Buildable(Block block)
        {
            var area = Area(block);
            var strips = PavementStrips(block);
            return strips.Count > 0 ? ClipperUtil.Difference(area, strips) : area;
        }

        /// <summary>The pavement as polygons, clipped to the block.</summary>
        public static List<PolygonShape> Pavement(Block block)
        {
            var strips = PavementStrips(block);
            return strips.Count > 0 ? ClipperUtil.Intersect(Area(block), strips) : new List<PolygonShape>();
        }
    }
}
