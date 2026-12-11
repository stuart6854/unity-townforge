using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A lot seen from its street. <see cref="Front"/> points to the road and <see cref="Right"/>
    /// runs along it (a building's local +Z and +X). Footprints are placed against the front line,
    /// centred along the lot, and must fit inside the lot polygon.
    /// When the lot knows its street side (v2), the front line is measured within each footprint's
    /// own width (a bowed or slanted front sets the building back only where it must), and the
    /// footprint is centred in the lot's width at its own depth (wedge lots).
    /// </summary>
    public sealed class LotFrame
    {
        private const int SetbackSteps = 4;
        /// <summary>How far behind the front <see cref="Width"/> is measured on lots that know their street.</summary>
        private const float WidthProbe = 1f;

        private readonly TownArea _area;
        private readonly float _frontLine;
        private readonly float _sideCentre;
        private readonly float _sideMin;
        private readonly float _sideMax;
        private readonly List<float2> _street;
        private readonly List<float2> _intervals = new();

        /// <param name="lot">The lot.</param>
        /// <param name="groundOffset">Added to the lot's height, for example the kerb height so buildings stand level with the pavement.</param>
        public LotFrame(Lot lot, float groundOffset = 0f)
        {
            var outline = new List<float2>(lot.outline.Count);
            float height = 0f;
            foreach (var point in lot.outline)
            {
                outline.Add(point.xz);
                height += point.y;
            }

            Front = math.normalizesafe(lot.frontDirection.xz, new float2(0f, 1f));
            Right = new float2(Front.y, -Front.x);

            float frontLine = float.MinValue;
            float sideMin = float.MaxValue;
            float sideMax = float.MinValue;
            foreach (var point in outline)
            {
                frontLine = math.max(frontLine, math.dot(point, Front));
                float side = math.dot(point, Right);
                sideMin = math.min(sideMin, side);
                sideMax = math.max(sideMax, side);
            }

            Height = (outline.Count > 0 ? height / outline.Count : 0f) + groundOffset;
            Width = math.max(0f, sideMax - sideMin);
            _area = new TownArea(outline);
            _frontLine = frontLine;
            _sideCentre = (sideMin + sideMax) * 0.5f;
            _sideMin = sideMin;
            _sideMax = sideMax;

            if (lot.streetSides.Count > 0 && lot.streetSides[0].line.Count >= 2)
            {
                _street = new List<float2>(lot.streetSides[0].line.Count);
                float streetFront = float.MinValue;
                foreach (var point in lot.streetSides[0].line)
                {
                    _street.Add(point.xz);
                    streetFront = math.max(streetFront, math.dot(point.xz, Front));
                }

                _frontLine = streetFront;
                if (TryInterval(_frontLine - WidthProbe, _sideCentre, out float2 interval))
                {
                    Width = interval.y - interval.x;
                }
            }
        }

        /// <summary>Unit direction from the lot to its street (XZ).</summary>
        public float2 Front { get; }

        /// <summary>Unit direction along the street, to the right when facing the street (XZ).</summary>
        public float2 Right { get; }

        /// <summary>Average ground height of the lot corners, plus the ground offset.</summary>
        public float Height { get; }

        /// <summary>Widest extent of the lot along the street.</summary>
        public float Width { get; }

        /// <summary>
        /// Finds where a footprint of <paramref name="size"/> (x = width along the street, y = depth)
        /// fits: against the front line minus <paramref name="frontSetback"/>, keeping
        /// <paramref name="sideGap"/> clear on both sides. Steps back from the street if the front
        /// is too narrow. False if it doesn't fit.
        /// </summary>
        public bool TryPlace(float2 size, float frontSetback, float sideGap, out float2 centre)
        {
            float2 tested = new float2(size.x + 2f * math.max(0f, sideGap), size.y);
            var corners = new List<float2>(4);
            for (int step = 0; step < SetbackSteps; step++)
            {
                float frontOffset = math.max(0f, frontSetback) + step * size.y * 0.25f;
                float side = _sideCentre;
                float frontLine = _frontLine;
                if (_street != null)
                {
                    // Centre in the lot's width over the footprint's depth, then measure the front
                    // within the footprint's width, and centre again at that depth.
                    side = CentreAt(frontLine - frontOffset, size.y, side);
                    frontLine = FrontLineWithin(side - tested.x * 0.5f, side + tested.x * 0.5f);
                    side = CentreAt(frontLine - frontOffset, size.y, side);
                }

                centre = Right * side + Front * (frontLine - frontOffset - size.y * 0.5f);
                float2 halfWidth = Right * (tested.x * 0.5f);
                float2 halfDepth = Front * (tested.y * 0.5f);
                corners.Clear();
                corners.Add(centre - halfWidth - halfDepth);
                corners.Add(centre + halfWidth - halfDepth);
                corners.Add(centre + halfWidth + halfDepth);
                corners.Add(centre - halfWidth + halfDepth);

                if (_area.ContainsPolygon(corners))
                {
                    return true;
                }
            }

            centre = float2.zero;
            return false;
        }

        /// <summary>
        /// The front line for a footprint spanning <paramref name="sideMin"/>..<paramref name="sideMax"/>
        /// along <see cref="Right"/>: the street side's nearest point to the lot within that span.
        /// </summary>
        private float FrontLineWithin(float sideMin, float sideMax)
        {
            float line = float.MaxValue;
            for (int i = 0; i + 1 < _street.Count; i++)
            {
                float2 a = _street[i];
                float2 b = _street[i + 1];
                float sa = math.dot(a, Right);
                float sb = math.dot(b, Right);
                float lo = math.max(math.min(sa, sb), sideMin);
                float hi = math.min(math.max(sa, sb), sideMax);
                if (hi < lo)
                {
                    continue;
                }

                // The segment's front coordinate at both ends of the overlap (it's linear along the segment).
                line = math.min(line, FrontAt(a, b, sa, sb, lo));
                line = math.min(line, FrontAt(a, b, sa, sb, hi));
            }

            return line < float.MaxValue ? line : _frontLine;
        }

        private float FrontAt(float2 a, float2 b, float sa, float sb, float side)
        {
            float t = math.abs(sb - sa) > 1e-6f ? math.saturate((side - sa) / (sb - sa)) : 0f;
            return math.dot(math.lerp(a, b, t), Front);
        }

        /// <summary>
        /// Middle of the lot's width over the depths from <paramref name="front"/> back by
        /// <paramref name="depth"/> (the narrowest of the front, middle and back), near <paramref name="near"/>.
        /// </summary>
        private float CentreAt(float front, float depth, float near)
        {
            float lo = float.MinValue;
            float hi = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                if (!TryInterval(front - depth * (0.02f + 0.48f * i), near, out float2 interval))
                {
                    return near;
                }

                lo = math.max(lo, interval.x);
                hi = math.min(hi, interval.y);
            }

            return hi > lo ? (lo + hi) * 0.5f : near;
        }

        /// <summary>The stretch of the lot along <see cref="Right"/> at a front coordinate, the one nearest <paramref name="near"/>.</summary>
        private bool TryInterval(float front, float near, out float2 interval)
        {
            _area.ClipLine(Front * front, Right, _sideMin - 1f, _sideMax + 1f, _intervals);
            interval = default;
            float best = float.MaxValue;
            foreach (var candidate in _intervals)
            {
                float distance = near < candidate.x ? candidate.x - near : near > candidate.y ? near - candidate.y : 0f;
                if (distance < best)
                {
                    best = distance;
                    interval = candidate;
                }
            }

            return best < float.MaxValue;
        }

        /// <summary>Rotation that faces a prefab's front (after turning it by <paramref name="frontYaw"/>) to the street.</summary>
        public quaternion GetRotation(float frontYaw)
        {
            return math.mul(
                quaternion.LookRotationSafe(new float3(Front.x, 0f, Front.y), math.up()),
                quaternion.RotateY(math.radians(frontYaw)));
        }

        /// <summary>
        /// A placement whose footprint centre lands on <paramref name="footprintCentre"/>.
        /// <paramref name="pivotToCentre"/> is the footprint centre relative to the prefab pivot,
        /// measured after the front turn (see <see cref="PrefabMeasure.TryGetFootprint"/>).
        /// </summary>
        public PiecePlacement Place(GameObject prefab, float2 footprintCentre, float frontYaw, float2 pivotToCentre, float raise = 0f)
        {
            float2 pivot = footprintCentre - (Right * pivotToCentre.x + Front * pivotToCentre.y);
            return new PiecePlacement
            {
                prefab = prefab,
                position = new float3(pivot.x, Height + raise, pivot.y),
                rotation = GetRotation(frontYaw),
            };
        }
    }
}
