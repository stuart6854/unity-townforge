using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A lot seen from its street. <see cref="Front"/> points to the road and <see cref="Right"/>
    /// runs along it (a building's local +Z and +X). Footprints are placed against the front line,
    /// centred along the lot, and must fit inside the lot polygon.
    /// </summary>
    public sealed class LotFrame
    {
        private const int SetbackSteps = 4;

        private readonly TownArea _area;
        private readonly float _frontLine;
        private readonly float _sideCentre;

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
                centre = Right * _sideCentre + Front * (_frontLine - frontOffset - size.y * 0.5f);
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
