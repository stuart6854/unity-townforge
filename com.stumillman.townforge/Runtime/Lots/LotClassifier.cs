using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Works out what lies along each edge of a lot from its block: which edges face a street
    /// (one pavement in from a road edge of the block), which lie on the town boundary, and which
    /// are shared with neighbours at the side or back. Fills <see cref="Lot.edgeKinds"/>,
    /// <see cref="Lot.streetSides"/>, <see cref="Lot.frontageEdgeId"/> and <see cref="Lot.chordWidth"/>.
    /// </summary>
    public static class LotClassifier
    {
        private const float Tolerance = 0.05f;
        private const float ParallelDot = 0.95f;
        /// <summary>Edges closer than this to the lot's front direction run back from the street.</summary>
        private const float SideDot = 0.5f;

        public static void Classify(Lot lot, Block block)
        {
            lot.edgeKinds.Clear();
            lot.streetSides.Clear();
            lot.chordWidth = 0f;
            int count = lot.outline.Count;
            if (count < 3 || block == null)
            {
                return;
            }

            var blockOutline = BlockGeometry.Outline2D(block);
            float2 front = math.normalizesafe(lot.frontDirection.xz, new float2(0f, 1f));
            var streets = new int[count];
            for (int i = 0; i < count; i++)
            {
                float2 a = lot.outline[i].xz;
                float2 b = lot.outline[(i + 1) % count].xz;
                lot.edgeKinds.Add(Kind(a, b, front, block, blockOutline, out streets[i]));
            }

            CollectStreetSides(lot, block, streets);
            if (lot.streetSides.Count == 0)
            {
                return;
            }

            // The side the lot faces goes first: its outward normal closest to the front direction.
            int best = 0;
            float bestScore = float.MinValue;
            for (int i = 0; i < lot.streetSides.Count; i++)
            {
                var line = lot.streetSides[i].line;
                float2 chord = line[^1].xz - line[0].xz;
                float length = math.length(chord);
                float2 outward = length > 1e-4f ? new float2(chord.y, -chord.x) / length : float2.zero;
                float score = math.dot(outward, front) * 1000f + length;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }

            var primary = lot.streetSides[best];
            lot.streetSides.RemoveAt(best);
            lot.streetSides.Insert(0, primary);
            lot.frontageEdgeId = primary.edgeId;
            lot.chordWidth = math.distance(primary.line[0].xz, primary.line[^1].xz);
        }

        /// <summary>True when the lot faces streets on two different roads (classified lots only).</summary>
        public static bool FacesTwoRoads(Lot lot)
        {
            int first = -1;
            foreach (var side in lot.streetSides)
            {
                if (side.pathId < 0)
                {
                    continue;
                }

                if (first < 0)
                {
                    first = side.pathId;
                }
                else if (side.pathId != first)
                {
                    return true;
                }
            }

            return false;
        }

        private static LotEdgeKind Kind(float2 a, float2 b, float2 front, Block block, List<float2> blockOutline, out int street)
        {
            street = -1;
            float2 direction = math.normalizesafe(b - a);
            float2 middle = (a + b) * 0.5f;
            int count = blockOutline.Count;
            bool onBoundary = false;
            for (int k = 0; k < count; k++)
            {
                float2 c = blockOutline[k];
                float2 d = blockOutline[(k + 1) % count];
                float2 edge = d - c;
                float lengthSq = math.lengthsq(edge);
                if (lengthSq < 1e-8f)
                {
                    continue;
                }

                float length = math.sqrt(lengthSq);
                float2 along = edge / length;
                if (math.abs(math.dot(along, direction)) < ParallelDot)
                {
                    continue;
                }

                float t = math.dot(middle - c, along);
                if (t < -Tolerance || t > length + Tolerance)
                {
                    continue;
                }

                // Distance inside the block from this outline edge (the inside is on the left).
                float inside = Polygon2D.Cross(along, middle - c);
                if (block.roadEdges.Count > k && block.roadEdges[k])
                {
                    if (math.abs(inside - block.PavementAt(k)) <= Tolerance)
                    {
                        street = block.StreetAt(k);
                        return LotEdgeKind.Street;
                    }
                }
                else if (math.abs(inside) <= Tolerance)
                {
                    onBoundary = true;
                }
            }

            if (onBoundary)
            {
                return LotEdgeKind.Boundary;
            }

            return math.abs(math.dot(direction, front)) >= SideDot ? LotEdgeKind.Side : LotEdgeKind.Back;
        }

        /// <summary>Groups consecutive street edges into street sides, starting a new one where the road changes.</summary>
        private static void CollectStreetSides(Lot lot, Block block, int[] streets)
        {
            int count = lot.edgeKinds.Count;
            int start = -1;
            for (int i = 0; i < count; i++)
            {
                if (lot.edgeKinds[i] == LotEdgeKind.Street && (lot.edgeKinds[(i - 1 + count) % count] != LotEdgeKind.Street || !SameRoad(streets[(i - 1 + count) % count], streets[i])))
                {
                    start = i;
                    break;
                }
            }

            if (start < 0)
            {
                return; // no street edge (or street all the way round)
            }

            LotStreetSide current = null;
            int currentPath = -1;
            for (int step = 0; step < count; step++)
            {
                int i = (start + step) % count;
                if (lot.edgeKinds[i] != LotEdgeKind.Street)
                {
                    current = null;
                    continue;
                }

                int path = streets[i] >= 0 ? RoadIds.PathOf(streets[i]) : -1;
                if (current != null && path >= 0 && currentPath >= 0 && path != currentPath)
                {
                    current = null;
                }

                if (current == null)
                {
                    current = new LotStreetSide();
                    current.line.Add(lot.outline[i]);
                    lot.streetSides.Add(current);
                    currentPath = -1;
                }

                if (path >= 0 && current.edgeId < 0)
                {
                    current.edgeId = streets[i];
                    current.pathId = path;
                    currentPath = path;
                }

                current.line.Add(lot.outline[(i + 1) % count]);
            }
        }

        private static bool SameRoad(int a, int b)
        {
            return a < 0 || b < 0 || RoadIds.PathOf(a) == RoadIds.PathOf(b);
        }
    }
}
