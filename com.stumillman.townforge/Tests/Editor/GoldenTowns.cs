using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge.Tests
{
    /// <summary>
    /// Road and block layouts recorded from the v1 grid stage (v2 design, step 0), so the v2 road
    /// network can be checked against them after the v1 code is gone. Coordinates are rounded to
    /// 1 mm and put in a canonical order, so only the geometry is compared, not ids or ordering.
    /// </summary>
    internal static class GoldenTowns
    {
        /// <summary>
        /// 1 cm: Clipper works on a 1 mm grid, and where a road meets the boundary at a shallow
        /// angle a 0.5 mm rounding moves the corner along the boundary by several millimetres.
        /// </summary>
        public const float Tolerance = 0.01f;

        /// <summary>The recorded configurations. Names are file names in Tests/Editor/Golden.</summary>
        public static IEnumerable<string> Names()
        {
            yield return "grid-rect";
            yield return "grid-rotated";
            yield return "grid-hole";
            yield return "grid-l-shape";
        }

        public static void Configure(string name, TestTown town)
        {
            var state = town.State;
            switch (name)
            {
                case "grid-rect":
                    SetSeed(state, 1u);
                    break;
                case "grid-rotated":
                    SetSeed(state, 12345u);
                    state.roadSettings.yawDegrees = 20f;
                    state.roadSettings.spacingJitter = 0.3f;
                    break;
                case "grid-hole":
                    SetSeed(state, 7u);
                    state.bounds = AreaPolygon.Rectangle(new float2(240f, 180f));
                    state.ignoreAreas.Add(new AreaPolygon
                    {
                        points = { new float2(-10f, -20f), new float2(25f, -20f), new float2(25f, 12f), new float2(-10f, 12f) },
                    });
                    break;
                case "grid-l-shape":
                    SetSeed(state, 3u);
                    state.roadSettings.yawDegrees = 10f;
                    state.bounds = new AreaPolygon
                    {
                        points =
                        {
                            new float2(-120f, -90f), new float2(120f, -90f), new float2(120f, 10f),
                            new float2(10f, 10f), new float2(10f, 90f), new float2(-120f, 90f),
                        },
                    };
                    break;
                default:
                    throw new ArgumentException($"Unknown golden town '{name}'.");
            }
        }

        public static Layout Capture(TownGenerationState state)
        {
            var layout = new Layout();
            foreach (var block in state.blocks)
            {
                var golden = new GoldenBlock();
                var outline = block.outline.Select(p => Round(p.xz)).ToList();
                var flags = new List<bool>(block.roadEdges);
                DropTinyEdges(outline, flags);
                int start = MinIndex(outline);
                golden.outline = Rotate(outline, start);
                golden.roadEdges = flags.Count == outline.Count ? Rotate(flags, start) : flags;
                foreach (var hole in block.holes)
                {
                    var points = hole.points.Select(p => Round(p.xz)).ToList();
                    golden.holes.Add(new GoldenRing { points = Rotate(points, MinIndex(points)) });
                }

                golden.holes.Sort((a, b) => Compare(a.points[0], b.points[0]));
                layout.blocks.Add(golden);
            }

            layout.blocks.Sort((a, b) => Compare(a.outline[0], b.outline[0]));

            var positions = state.streets.nodes.ToDictionary(n => n.id, n => Round(n.position.xz));
            foreach (var edge in state.streets.edges)
            {
                float2 a = positions[edge.fromNode];
                float2 b = positions[edge.toNode];
                layout.streets.Add(Compare(a, b) <= 0 ? new GoldenSegment { a = a, b = b } : new GoldenSegment { a = b, b = a });
            }

            layout.streets.Sort((x, y) => Compare(x.a, y.a) != 0 ? Compare(x.a, y.a) : Compare(x.b, y.b));
            return layout;
        }

        public static string FolderPath()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TownGenerationState).Assembly);
            return Path.Combine(package.resolvedPath, "Tests", "Editor", "Golden");
        }

        public static string FilePath(string name)
        {
            return Path.Combine(FolderPath(), name + ".json");
        }

        public static Layout Load(string name)
        {
            return JsonUtility.FromJson<Layout>(File.ReadAllText(FilePath(name)));
        }

        public static void Save(string name, Layout layout)
        {
            Directory.CreateDirectory(FolderPath());
            File.WriteAllText(FilePath(name), JsonUtility.ToJson(layout, true));
        }

        /// <summary>Differences between two layouts, empty when they match within <see cref="Tolerance"/>.</summary>
        public static List<string> Diff(Layout expected, Layout actual)
        {
            var problems = new List<string>();
            if (expected.blocks.Count != actual.blocks.Count)
            {
                problems.Add($"block count {actual.blocks.Count}, expected {expected.blocks.Count}");
            }

            for (int i = 0; i < math.min(expected.blocks.Count, actual.blocks.Count); i++)
            {
                var e = expected.blocks[i];
                var a = actual.blocks[i];
                if (!Same(e.outline, a.outline))
                {
                    problems.Add($"block at {e.outline[0]}: outline {Describe(a.outline)}, expected {Describe(e.outline)}");
                    continue;
                }

                if (!e.roadEdges.SequenceEqual(a.roadEdges))
                {
                    problems.Add($"block at {e.outline[0]}: road edges {string.Join("", a.roadEdges.Select(f => f ? 1 : 0))}, expected {string.Join("", e.roadEdges.Select(f => f ? 1 : 0))}");
                }

                if (e.holes.Count != a.holes.Count || e.holes.Zip(a.holes, (x, y) => Same(x.points, y.points)).Any(same => !same))
                {
                    problems.Add($"block at {e.outline[0]}: holes differ");
                }
            }

            if (expected.streets.Count != actual.streets.Count)
            {
                problems.Add($"street edge count {actual.streets.Count}, expected {expected.streets.Count}");
            }
            else
            {
                for (int i = 0; i < expected.streets.Count; i++)
                {
                    var e = expected.streets[i];
                    var a = actual.streets[i];
                    if (!Near(e.a, a.a) || !Near(e.b, a.b))
                    {
                        problems.Add($"street {e.a}-{e.b} became {a.a}-{a.b}");
                    }
                }
            }

            return problems;
        }

        /// <summary>Removes vertices within <see cref="Tolerance"/> of the previous one (clipping slivers).</summary>
        private static void DropTinyEdges(List<float2> outline, List<bool> flags)
        {
            bool hasFlags = flags.Count == outline.Count;
            for (int i = outline.Count - 1; i >= 0 && outline.Count > 3; i--)
            {
                int previous = (i - 1 + outline.Count) % outline.Count;
                if (math.all(math.abs(outline[i] - outline[previous]) <= Tolerance))
                {
                    // Edge previous -> i has no length: drop vertex i and that edge's flag.
                    outline.RemoveAt(i);
                    if (hasFlags)
                    {
                        flags.RemoveAt(previous);
                    }
                }
            }
        }

        private static void SetSeed(TownGenerationState state, uint seed)
        {
            for (int i = 0; i < 4; i++)
            {
                state.GetStage((StageId)i).seed = seed + (uint)i * 7u;
            }
        }

        private static bool Same(List<float2> a, List<float2> b)
        {
            return a.Count == b.Count && a.Zip(b, Near).All(near => near);
        }

        private static bool Near(float2 a, float2 b)
        {
            return math.all(math.abs(a - b) <= Tolerance);
        }

        private static string Describe(List<float2> points)
        {
            return string.Join(" ", points.Select(p => $"({p.x:0.###},{p.y:0.###})"));
        }

        private static float2 Round(float2 p)
        {
            return math.round(p * 1000f) / 1000f;
        }

        private static int Compare(float2 a, float2 b)
        {
            int x = a.x.CompareTo(b.x);
            return x != 0 ? x : a.y.CompareTo(b.y);
        }

        private static int MinIndex(List<float2> points)
        {
            int best = 0;
            for (int i = 1; i < points.Count; i++)
            {
                if (Compare(points[i], points[best]) < 0)
                {
                    best = i;
                }
            }

            return best;
        }

        private static List<T> Rotate<T>(List<T> items, int start)
        {
            var result = new List<T>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                result.Add(items[(start + i) % items.Count]);
            }

            return result;
        }

        [Serializable]
        public class Layout
        {
            public List<GoldenBlock> blocks = new();
            public List<GoldenSegment> streets = new();
        }

        [Serializable]
        public class GoldenBlock
        {
            public List<float2> outline = new();
            public List<bool> roadEdges = new();
            public List<GoldenRing> holes = new();
        }

        [Serializable]
        public class GoldenRing
        {
            public List<float2> points = new();
        }

        [Serializable]
        public class GoldenSegment
        {
            public float2 a;
            public float2 b;
        }
    }
}
