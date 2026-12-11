using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>A polygon with holes on the XZ plane (x = X, y = Z). Outer ring is counter-clockwise.</summary>
    public sealed class PolygonShape
    {
        public List<float2> outer = new();
        public List<List<float2>> holes = new();
        /// <summary>Area of the outer ring minus the holes.</summary>
        public double area;
    }

    /// <summary>
    /// Thin wrapper over Clipper2 for the shapes TownForge uses. Clipper rounds to integers
    /// internally (here millimetres), which keeps the results deterministic.
    /// Shape sets returned from here never overlap, so they are combined with the even-odd rule.
    /// </summary>
    public static class ClipperUtil
    {
        public const int Precision = 3;

        public static PathD ToPath(IReadOnlyList<float2> points)
        {
            var path = new PathD(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                path.Add(new PointD(points[i].x, points[i].y));
            }

            return path;
        }

        public static PathD ToPath(IReadOnlyList<float3> points)
        {
            var path = new PathD(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                path.Add(new PointD(points[i].x, points[i].z));
            }

            return path;
        }

        public static List<float2> ToPoints(PathD path)
        {
            var points = new List<float2>(path.Count);
            foreach (var point in path)
            {
                points.Add(new float2((float)point.x, (float)point.y));
            }

            return points;
        }

        public static PathsD ToPaths(PolygonShape shape)
        {
            var paths = new PathsD { ToPath(shape.outer) };
            foreach (var hole in shape.holes)
            {
                paths.Add(ToPath(hole));
            }

            return paths;
        }

        /// <summary>The town bounds minus every ignore area, as clean non-overlapping paths.</summary>
        public static PathsD AreaPaths(TownGenerationState state)
        {
            var outer = new PathsD();
            if (state.bounds != null && state.bounds.IsValid)
            {
                outer.Add(ToPath(state.bounds.points));
            }

            var holes = new PathsD();
            foreach (var area in state.ignoreAreas)
            {
                if (area != null && area.IsValid)
                {
                    holes.Add(ToPath(area.points));
                }
            }

            return Clipper.Difference(outer, holes, FillRule.NonZero, Precision);
        }

        /// <summary>Intersection of two shape sets, as separate polygons with holes.</summary>
        public static List<PolygonShape> Intersect(PathsD subject, PathsD clip)
        {
            var clipper = new ClipperD(Precision);
            clipper.AddSubject(subject);
            clipper.AddClip(clip);
            var tree = new PolyTreeD();
            clipper.Execute(ClipType.Intersection, FillRule.EvenOdd, tree);

            var result = new List<PolygonShape>();
            Collect(tree, result);
            return result;
        }

        public static PathsD Difference(PathsD subject, PathsD clip)
        {
            return Clipper.Difference(subject, clip, FillRule.EvenOdd, Precision);
        }

        /// <summary>Difference of two shape sets, as separate polygons with holes.</summary>
        public static List<PolygonShape> DifferenceShapes(PathsD subject, PathsD clip)
        {
            var clipper = new ClipperD(Precision);
            clipper.AddSubject(subject);
            clipper.AddClip(clip);
            var tree = new PolyTreeD();
            clipper.Execute(ClipType.Difference, FillRule.EvenOdd, tree);

            var result = new List<PolygonShape>();
            Collect(tree, result);
            return result;
        }

        /// <summary>True if the point lies inside the shapes (even-odd over all paths; on a path counts as inside).</summary>
        public static bool Contains(PathsD paths, float2 point)
        {
            var p = new PointD(point.x, point.y);
            bool inside = false;
            foreach (var path in paths)
            {
                var result = Clipper.PointInPolygon(p, path, Precision);
                if (result == PointInPolygonResult.IsOn)
                {
                    return true;
                }

                if (result == PointInPolygonResult.IsInside)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        /// <summary>Union of possibly overlapping paths (non-zero rule).</summary>
        public static PathsD Union(PathsD paths)
        {
            return Clipper.Union(paths, new PathsD(), FillRule.NonZero, Precision);
        }

        private static void Collect(PolyPathD node, List<PolygonShape> result)
        {
            for (int i = 0; i < node.Count; i++)
            {
                var outerNode = node[i];
                if (outerNode.Polygon == null || outerNode.Polygon.Count < 3)
                {
                    continue;
                }

                var shape = new PolygonShape { outer = ToPoints(outerNode.Polygon) };
                if (Polygon2D.SignedArea(shape.outer) < 0f)
                {
                    shape.outer.Reverse();
                }

                shape.area = math.abs(Clipper.Area(outerNode.Polygon));
                result.Add(shape);

                for (int h = 0; h < outerNode.Count; h++)
                {
                    var holeNode = outerNode[h];
                    if (holeNode.Polygon != null && holeNode.Polygon.Count >= 3)
                    {
                        shape.holes.Add(ToPoints(holeNode.Polygon));
                        shape.area -= math.abs(Clipper.Area(holeNode.Polygon));
                    }

                    // Islands inside a hole are separate shapes.
                    Collect(holeNode, result);
                }
            }
        }
    }
}
