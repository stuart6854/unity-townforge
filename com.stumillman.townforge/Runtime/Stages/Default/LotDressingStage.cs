using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Dressing stage: for each lot, from its district profile's <see cref="DressingKit"/>, a path
    /// from the front door to the pavement, maybe a driveway (with a parked prop), a fence along
    /// the street edges and props in the yard; then fences between lots, one per shared edge.
    /// Each lot keeps its re-roll counter and lock across regeneration.
    /// </summary>
    public sealed class LotDressingStage : IGenerationStage
    {
        private const float EdgeTolerance = 0.1f;
        private const float ParallelTolerance = 0.03f;
        private const int PropAttempts = 16;

        public StageId Id => StageId.Dressing;

        public void Generate(GenerationContext context)
        {
            var state = context.State;
            var existing = new Dictionary<int, DressingRecord>();
            foreach (var record in state.dressing)
            {
                if (record != null)
                {
                    existing[record.lotId] = record;
                }
            }

            var records = new List<DressingRecord>(state.lots.Count);
            foreach (var lot in state.lots)
            {
                if (!existing.TryGetValue(lot.id, out var record))
                {
                    record = new DressingRecord { lotId = lot.id };
                }

                if (!record.locked)
                {
                    Dress(state, context.Seed, lot, record);
                }

                records.Add(record);
            }

            state.dressing.Clear();
            state.dressing.AddRange(records);
            BuildBoundaries(state);
        }

        public void Clear(TownGenerationState state)
        {
            state.dressing.Clear();
        }

        public void OnUpstreamRegenerated(TownGenerationState state)
        {
            // Lots or buildings changed, so per-lot re-rolls and locks no longer match.
            state.dressing.Clear();
        }

        public bool HasDesignerEdits(TownGenerationState state)
        {
            foreach (var record in state.dressing)
            {
                if (record.locked || record.rerollCount > 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Re-rolls one lot's paths and props (not the fences between lots). False if it has no record or is locked.</summary>
        public bool RerollLot(TownGenerationState state, int lotId)
        {
            var lot = state.lots.Find(l => l.id == lotId);
            var record = state.dressing.Find(d => d.lotId == lotId);
            if (lot == null || record == null || record.locked)
            {
                return false;
            }

            record.rerollCount++;
            Dress(state, state.GetStage(StageId.Dressing).seed, lot, record);
            return true;
        }

        private static void Dress(TownGenerationState state, uint stageSeed, Lot lot, DressingRecord record)
        {
            record.strips.Clear();
            record.pieces.Clear();
            var kit = state.GetProfile(lot.districtIndex)?.dressing;
            if (kit == null || lot.outline.Count < 3)
            {
                return;
            }

            var outline = Outline2D(lot.outline);
            var frame = new LotFrame(lot);
            float2 front = frame.Front;
            float2 right = frame.Right;
            float y = frame.Height + state.KerbHeight;
            var rng = SeedUtil.CreateRng(record.GetSeed(stageSeed));
            var blockers = new List<Box>();

            var building = state.buildings.Find(b => b.lotId == lot.id);
            bool hasBuilding = building != null && building.hasFootprint && building.pieces.Count > 0;
            float2 centre = hasBuilding ? building.footprintCentre : Polygon2D.Centroid(outline);
            float2 size = hasBuilding ? building.footprintSize : float2.zero;
            var buildingBox = new Box(centre, right, size.x * 0.5f, size.y * 0.5f);
            if (hasBuilding)
            {
                blockers.Add(new Box(centre, right, size.x * 0.5f + kit.propClearance, size.y * 0.5f + kit.propClearance));
            }

            // Path: straight out of the front door to the lot's street edge.
            if (hasBuilding && kit.pathMaterial != null)
            {
                float2 door = building.door;
                float length = RayExit(outline, door, front);
                if (length >= kit.minPathLength)
                {
                    // Run on under the building: footprints include the roof overhang, so the wall
                    // or steps stand a little behind the door point. The building hides the rest.
                    AddStrip(record, blockers, DressingStripKind.Path, door + front * length, door - front * kit.pathUnderBuilding, kit.pathWidth);
                }
            }

            // Driveway: beside the building, on the side with more room, from the street edge back.
            bool wantDriveway = rng.NextFloat() < kit.drivewayChance;
            if (hasBuilding && wantDriveway && kit.DrivewayMaterial != null)
            {
                TryAddDriveway(kit, outline, front, right, centre, size, y, ref rng, record, blockers);
            }

            // Street fence along every run of the outline that meets the pavement, with gaps for the strips.
            var block = state.blocks.Find(b => b.id == lot.blockId);
            if (kit.streetFence.IsSet && kit.streetFence.size.y > 0.05f && block != null)
            {
                var gaps = new List<float2>();
                foreach (var line in StreetLines(lot, outline, block))
                {
                    var fence = new PolylineMeasure(Inset(line, kit.streetFenceInset));
                    gaps.Clear();
                    foreach (var strip in record.strips)
                    {
                        float s = fence.Project(strip.start, out float distance);
                        if (distance > kit.streetFenceInset + 1f)
                        {
                            continue;
                        }

                        float half = strip.width * 0.5f + 0.3f;
                        gaps.Add(new float2(s - half, s + half));
                    }

                    TilePolyline(kit.streetFence, fence.Points, gaps, y, record.pieces);
                }
            }

            // Yard props, clear of the building, strips and each other.
            if (kit.yardProps.Count > 0 && kit.maxYardProps > 0)
            {
                float rightMin = float.MaxValue, rightMax = float.MinValue, frontMin = float.MaxValue, frontMax = float.MinValue;
                foreach (var point in outline)
                {
                    rightMin = math.min(rightMin, math.dot(point, right));
                    rightMax = math.max(rightMax, math.dot(point, right));
                    frontMin = math.min(frontMin, math.dot(point, front));
                    frontMax = math.max(frontMax, math.dot(point, front));
                }

                float frontLine = math.dot(centre, front) + size.y * 0.5f;
                float backLine = math.dot(centre, front) - size.y * 0.5f;
                int count = rng.NextInt(kit.minYardProps, kit.maxYardProps + 1);
                var placed = new List<float3>(); // xy = position, z = radius
                for (int n = 0; n < count; n++)
                {
                    var prop = PickWeighted(kit.yardProps, ref rng);
                    if (prop == null)
                    {
                        break;
                    }

                    float radius = prop.GroundRadius;
                    float reach = prop.Reach;
                    // Spacing from other props: more than the ground needs, so canopies don't pile up.
                    float spacing = math.max(radius, reach * CanopySpacing);
                    for (int attempt = 0; attempt < PropAttempts; attempt++)
                    {
                        float u = rng.NextFloat(rightMin, rightMax);
                        float v = rng.NextFloat(frontMin, frontMax);
                        float angle = rng.NextFloat(0f, 2f * math.PI);
                        if (hasBuilding && ((prop.zone == YardZone.Front && v < frontLine + radius) || (prop.zone == YardZone.Back && v > backLine - radius)))
                        {
                            continue;
                        }

                        float2 p = right * u + front * v;
                        if (!Polygon2D.Contains(outline, p) || DistanceToEdges(outline, p) < radius + 0.2f || IsBlocked(blockers, p, radius) || IsCrowded(placed, p, spacing, kit.propClearance)
                            || (hasBuilding && buildingBox.Distance(p) < reach * CanopyOverBuilding))
                        {
                            continue;
                        }

                        placed.Add(new float3(p, spacing));
                        record.pieces.Add(prop.piece.Place(new float3(p.x, y, p.y), new float2(math.sin(angle), math.cos(angle))));
                        break;
                    }
                }
            }
        }

        /// <summary>How much of a prop's reach (canopy) may hang over the building: its centre stays this share of the reach away.</summary>
        private const float CanopyOverBuilding = 0.75f;

        /// <summary>Props stand at least this share of their reach apart, whatever their ground radius.</summary>
        private const float CanopySpacing = 0.6f;

        /// <summary>Space kept between a driveway and the lot's side fence.</summary>
        private const float DrivewayFenceClearance = 0.25f;

        /// <summary>The narrowest gap left between a driveway and the building.</summary>
        private const float MinDrivewayGap = 0.15f;

        private static void TryAddDriveway(DressingKit kit, List<float2> outline, float2 front, float2 right, float2 centre, float2 size,
            float y, ref Random rng, DressingRecord record, List<Box> blockers)
        {
            float width = kit.drivewayWidth;
            float2 faceCentre = centre + front * (size.y * 0.5f);
            float offset = size.x * 0.5f + 0.4f + width * 0.5f;
            float roomRight = RayExit(outline, faceCentre, right);
            float roomLeft = RayExit(outline, faceCentre, -right);
            float first = roomRight >= roomLeft ? 1f : -1f;
            float fenceMargin = (kit.lotFence.IsSet ? kit.lotFence.size.x * 0.5f : 0f) + DrivewayFenceClearance;

            for (int attempt = 0; attempt < 2; attempt++)
            {
                float side = attempt == 0 ? first : -first;
                // Keep the driveway's outer edge clear of the side fence, moving it in towards the
                // building (down to a narrow gap) when the lot is tight.
                float room = side > 0f ? roomRight : roomLeft;
                float sideOffset = math.min(offset, room - fenceMargin - width * 0.5f);
                if (sideOffset < size.x * 0.5f + MinDrivewayGap + width * 0.5f)
                {
                    continue;
                }

                float2 face = faceCentre + right * (side * sideOffset);
                if (!Polygon2D.Contains(outline, face))
                {
                    continue;
                }

                float toStreet = RayExit(outline, face, front);
                float2 start = face + front * toStreet;
                float length = math.max(kit.drivewayLength, toStreet + 2f);
                float2 end = start - front * length;
                float2 half = right * (width * 0.5f);
                float2 inside = start - front * 0.05f;
                if (!Polygon2D.Contains(outline, inside - half) || !Polygon2D.Contains(outline, inside + half) ||
                    !Polygon2D.Contains(outline, end - half) || !Polygon2D.Contains(outline, end + half))
                {
                    continue;
                }

                AddStrip(record, blockers, DressingStripKind.Driveway, start, end, width);

                bool wantProp = rng.NextFloat() < kit.drivewayPropChance;
                var prop = PickWeighted(kit.drivewayProps, ref rng);
                if (wantProp && prop != null && prop.piece.size.y <= length - 0.5f && prop.piece.size.x <= width + 0.2f)
                {
                    float2 at = start - front * (prop.piece.size.y * 0.5f + 0.5f);
                    record.pieces.Add(prop.piece.Place(new float3(at.x, y, at.y), front));
                }

                return;
            }
        }

        /// <summary>Fences between lots (not on street edges), one per shared stretch of edge.</summary>
        private static void BuildBoundaries(TownGenerationState state)
        {
            var records = new Dictionary<int, DressingRecord>();
            foreach (var record in state.dressing)
            {
                record.boundaryPieces.Clear();
                records[record.lotId] = record;
            }

            var lotsByBlock = new Dictionary<int, List<Lot>>();
            var blockOrder = new List<int>();
            foreach (var lot in state.lots)
            {
                if (!lotsByBlock.TryGetValue(lot.blockId, out var list))
                {
                    list = new List<Lot>();
                    lotsByBlock[lot.blockId] = list;
                    blockOrder.Add(lot.blockId);
                }

                list.Add(lot);
            }

            var placed = new List<(float2 a, float2 b)>();
            var covered = new List<float2>();
            foreach (int blockId in blockOrder)
            {
                var block = state.blocks.Find(b => b.id == blockId);
                placed.Clear();
                foreach (var lot in lotsByBlock[blockId])
                {
                    var kit = state.GetProfile(lot.districtIndex)?.dressing;
                    if (kit == null || !kit.lotFence.IsSet || kit.lotFence.size.y <= 0.05f || !records.TryGetValue(lot.id, out var record) || lot.outline.Count < 3)
                    {
                        continue;
                    }

                    var outline = Outline2D(lot.outline);
                    float y = new LotFrame(lot).Height + state.KerbHeight;
                    var kinds = EdgeKinds(lot, outline, block);
                    int count = outline.Count;

                    // Runs of consecutive edges that get the same fence (side or back), tiled as one line.
                    int first = 0;
                    while (first < count && kinds[first] == kinds[(first - 1 + count) % count])
                    {
                        first++;
                    }

                    first %= count;
                    var line = new List<float2>();
                    for (int done = 0; done < count;)
                    {
                        int start = (first + done) % count;
                        var kind = kinds[start];
                        line.Clear();
                        line.Add(outline[start]);
                        int length = 0;
                        do
                        {
                            line.Add(outline[(start + length + 1) % count]);
                            length++;
                        }
                        while (done + length < count && kinds[(start + length) % count] == kind);

                        done += length;
                        bool fenced = kind == LotEdgeKind.Back ? kit.fenceBack : kind == LotEdgeKind.Side && kit.fenceSides;
                        if (!fenced)
                        {
                            continue;
                        }

                        // Skip the stretches another lot has already fenced.
                        covered.Clear();
                        float station = 0f;
                        for (int i = 0; i + 1 < line.Count; i++)
                        {
                            float2 a = line[i];
                            float2 b = line[i + 1];
                            float edge = math.distance(a, b);
                            if (edge >= 0.1f)
                            {
                                float2 along = (b - a) / edge;
                                foreach (var (c, d) in placed)
                                {
                                    float2 dir = math.normalizesafe(d - c);
                                    if (math.abs(Polygon2D.Cross(along, dir)) > ParallelTolerance || math.abs(Polygon2D.Cross(along, c - a)) > EdgeTolerance)
                                    {
                                        continue;
                                    }

                                    float tc = math.clamp(math.dot(c - a, along), 0f, edge);
                                    float td = math.clamp(math.dot(d - a, along), 0f, edge);
                                    if (math.abs(td - tc) > 1e-4f)
                                    {
                                        covered.Add(new float2(station + math.min(tc, td), station + math.max(tc, td)));
                                    }
                                }
                            }

                            station += edge;
                        }

                        TilePolyline(kit.lotFence, line, covered, y, record.boundaryPieces);
                        for (int i = 0; i + 1 < line.Count; i++)
                        {
                            if (math.distance(line[i], line[i + 1]) >= 0.1f)
                            {
                                placed.Add((line[i], line[i + 1]));
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// What lies along each edge of the lot: from <see cref="Lot.edgeKinds"/>, or worked out from
        /// the block for lots from before v2 step 3. Boundary edges count as sides or backs by direction.
        /// </summary>
        private static List<LotEdgeKind> EdgeKinds(Lot lot, List<float2> outline, Block block)
        {
            float2 front = math.normalizesafe(lot.frontDirection.xz, new float2(0f, 1f));
            bool known = lot.edgeKinds.Count == outline.Count;
            var kinds = new List<LotEdgeKind>(outline.Count);
            for (int i = 0; i < outline.Count; i++)
            {
                float2 a = outline[i];
                float2 b = outline[(i + 1) % outline.Count];
                var kind = known ? lot.edgeKinds[i] : LotEdgeKind.Boundary;
                if (!known && block != null && IsStreetEdge(a, b, block))
                {
                    kind = LotEdgeKind.Street;
                }

                if (kind == LotEdgeKind.Boundary)
                {
                    float2 along = math.normalizesafe(b - a);
                    float2 outward = new float2(along.y, -along.x);
                    kind = math.dot(outward, front) < -0.7f ? LotEdgeKind.Back : LotEdgeKind.Side;
                }

                kinds.Add(kind);
            }

            return kinds;
        }

        /// <summary>The lot's runs along the pavement: its street sides, or for lots from before v2 step 3 each street edge.</summary>
        private static IEnumerable<List<float2>> StreetLines(Lot lot, List<float2> outline, Block block)
        {
            if (lot.edgeKinds.Count == outline.Count)
            {
                foreach (var side in lot.streetSides)
                {
                    yield return Outline2D(side.line);
                }

                yield break;
            }

            for (int i = 0; i < outline.Count; i++)
            {
                float2 a = outline[i];
                float2 b = outline[(i + 1) % outline.Count];
                if (IsStreetEdge(a, b, block))
                {
                    yield return new List<float2> { a, b };
                }
            }
        }

        /// <summary>The line moved <paramref name="inset"/> to its left (into the lot), mitred at the corners.</summary>
        private static List<float2> Inset(List<float2> line, float inset)
        {
            var result = new List<float2>(line.Count);
            for (int i = 0; i < line.Count; i++)
            {
                float2 before = i > 0 ? Left(line[i - 1], line[i]) : float2.zero;
                float2 after = i + 1 < line.Count ? Left(line[i], line[i + 1]) : float2.zero;
                float2 normal = math.normalizesafe(before + after);
                float2 reference = math.lengthsq(after) > 0f ? after : before;
                float scale = math.max(0.5f, math.dot(normal, reference));
                result.Add(line[i] + normal * (inset / scale));
            }

            return result;
        }

        private static float2 Left(float2 a, float2 b)
        {
            float2 along = math.normalizesafe(b - a);
            return new float2(-along.y, along.x);
        }

        /// <summary>Vertices turning more than about 20 degrees break a fence run.</summary>
        private const float BreakCos = 0.94f;

        /// <summary>
        /// Fills a→b with pieces, skipping the blocked intervals (distances along a→b). Each free run
        /// is covered end to end: pieces overlap slightly where the run isn't a whole number of
        /// pieces long. A run shorter than half a piece is left open.
        /// </summary>
        internal static void Tile(KitPiece piece, float2 a, float2 b, List<float2> blocked, float y, List<PiecePlacement> output)
        {
            TilePolyline(piece, new List<float2> { a, b }, blocked, y, output);
        }

        /// <summary>
        /// Fills a polyline with pieces, skipping the blocked intervals (arc-length stations). The line
        /// is split into runs at sharp vertices; each free stretch of a run is covered end to end, each
        /// piece at the middle of its span and facing along the span's chord, so the ends meet round
        /// gentle bends. A stretch shorter than half a piece is left open.
        /// </summary>
        internal static void TilePolyline(KitPiece piece, IReadOnlyList<float2> line, List<float2> blocked, float y, List<PiecePlacement> output)
        {
            float step = piece.size.y;
            if (line.Count < 2 || step < 0.05f)
            {
                return;
            }

            var measure = new PolylineMeasure(line);
            blocked.Sort((p, q) => p.x.CompareTo(q.x));
            float runStart = 0f;
            for (int v = 1; v < line.Count; v++)
            {
                bool last = v == line.Count - 1;
                if (!last && math.dot(math.normalizesafe(line[v] - line[v - 1]), math.normalizesafe(line[v + 1] - line[v])) >= BreakCos)
                {
                    continue;
                }

                float runEnd = measure.StationOfVertex(v);
                TileRun(piece, measure, runStart, runEnd, blocked, y, output);
                runStart = runEnd;
            }
        }

        private static void TileRun(KitPiece piece, PolylineMeasure line, float runStart, float runEnd, List<float2> blocked, float y, List<PiecePlacement> output)
        {
            float step = piece.size.y;
            float cursor = runStart;
            for (int i = 0; i <= blocked.Count; i++)
            {
                float freeEnd = i < blocked.Count ? math.clamp(blocked[i].x, runStart, runEnd) : runEnd;
                float run = freeEnd - cursor;
                if (run >= step * 0.5f)
                {
                    int count = math.max(1, (int)math.ceil(run / step - 0.02f));
                    // Centres from the first piece flush with the run start to the last flush with its end.
                    float first = cursor + step * 0.5f;
                    float spacing = count > 1 ? (run - step) / (count - 1) : 0f;
                    if (count == 1)
                    {
                        first = cursor + run * 0.5f;
                    }

                    for (int k = 0; k < count; k++)
                    {
                        float centre = first + spacing * k;
                        float2 from = line.PointAt(math.max(cursor, centre - step * 0.5f));
                        float2 to = line.PointAt(math.min(freeEnd, centre + step * 0.5f));
                        float2 p = (from + to) * 0.5f;
                        float2 along = math.normalizesafe(to - from, line.DirectionAt(centre));
                        output.Add(piece.Place(new float3(p.x, y, p.y), along));
                    }
                }

                if (i < blocked.Count)
                {
                    cursor = math.max(cursor, math.clamp(blocked[i].y, runStart, runEnd));
                }
            }
        }

        /// <summary>True when the lot edge a→b lies on the inner line of one of the block's pavements.</summary>
        private static bool IsStreetEdge(float2 a, float2 b, Block block)
        {
            float length = math.distance(a, b);
            if (length < 0.1f)
            {
                return false;
            }

            float2 along = (b - a) / length;
            float2 mid = (a + b) * 0.5f;
            int count = block.outline.Count;
            for (int k = 0; k < count && k < block.roadEdges.Count; k++)
            {
                if (!block.roadEdges[k])
                {
                    continue;
                }

                float2 p = block.outline[k].xz;
                float2 q = block.outline[(k + 1) % count].xz;
                float edgeLength = math.distance(p, q);
                if (edgeLength < 0.1f)
                {
                    continue;
                }

                float2 dir = (q - p) / edgeLength;
                if (math.abs(Polygon2D.Cross(along, dir)) > ParallelTolerance)
                {
                    continue;
                }

                float2 inward = new float2(-dir.y, dir.x);
                float t = math.dot(mid - p, dir);
                if (math.abs(math.dot(mid - p, inward) - block.pavementWidth) < EdgeTolerance && t > -EdgeTolerance && t < edgeLength + EdgeTolerance)
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddStrip(DressingRecord record, List<Box> blockers, DressingStripKind kind, float2 start, float2 end, float width)
        {
            record.strips.Add(new DressingStrip { kind = kind, start = start, end = end, width = width });
            float length = math.distance(start, end);
            float2 dir = math.normalizesafe(end - start);
            blockers.Add(new Box((start + end) * 0.5f, new float2(dir.y, -dir.x), width * 0.5f + 0.3f, length * 0.5f + 0.3f));
        }

        private static DressingProp PickWeighted(List<DressingProp> props, ref Random rng)
        {
            float total = 0f;
            foreach (var prop in props)
            {
                if (IsUsable(prop))
                {
                    total += prop.weight;
                }
            }

            if (total <= 0f)
            {
                return null;
            }

            float pick = rng.NextFloat(0f, total);
            DressingProp last = null;
            foreach (var prop in props)
            {
                if (!IsUsable(prop))
                {
                    continue;
                }

                last = prop;
                pick -= prop.weight;
                if (pick < 0f)
                {
                    return prop;
                }
            }

            return last;
        }

        private static bool IsUsable(DressingProp prop)
        {
            return prop != null && prop.weight > 0f && prop.piece != null && prop.piece.IsSet && prop.piece.size.x > 0.01f && prop.piece.size.y > 0.01f;
        }

        /// <summary>Distance from <paramref name="origin"/> along <paramref name="direction"/> (unit) to where it leaves the polygon, or 0.</summary>
        private static float RayExit(List<float2> polygon, float2 origin, float2 direction)
        {
            var hits = new List<float>(4);
            Polygon2D.AddLineCrossings(polygon, origin, direction, hits);
            float best = float.MaxValue;
            foreach (float t in hits)
            {
                if (t > 1e-3f && t < best)
                {
                    best = t;
                }
            }

            return best == float.MaxValue ? 0f : best;
        }

        private static float DistanceToEdges(List<float2> polygon, float2 point)
        {
            float best = float.MaxValue;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                float2 a = polygon[j];
                float2 ab = polygon[i] - a;
                float t = math.saturate(math.dot(point - a, ab) / math.max(1e-6f, math.lengthsq(ab)));
                best = math.min(best, math.distance(point, a + ab * t));
            }

            return best;
        }

        private static bool IsBlocked(List<Box> boxes, float2 point, float radius)
        {
            foreach (var box in boxes)
            {
                if (box.Distance(point) < radius)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsCrowded(List<float3> placed, float2 point, float radius, float clearance)
        {
            foreach (var other in placed)
            {
                if (math.distance(other.xy, point) < radius + other.z + clearance * 0.5f)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<float2> Outline2D(List<float3> points)
        {
            var outline = new List<float2>(points.Count);
            foreach (var point in points)
            {
                outline.Add(point.xz);
            }

            return outline;
        }

        /// <summary>A rectangle: centre, unit X axis and half extents along X and the perpendicular.</summary>
        private readonly struct Box
        {
            private readonly float2 _centre;
            private readonly float2 _axis;
            private readonly float2 _half;

            public Box(float2 centre, float2 axis, float halfX, float halfY)
            {
                _centre = centre;
                _axis = axis;
                _half = new float2(halfX, halfY);
            }

            public float Distance(float2 point)
            {
                float2 d = point - _centre;
                float2 local = math.abs(new float2(math.dot(d, _axis), Polygon2D.Cross(_axis, d)));
                return math.length(math.max(local - _half, 0f));
            }
        }
    }
}
