using System.Collections.Generic;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Supplies road paths to the road network stage: a generator (grid, warped grid) or the
    /// hand-drawn roads. Paths from every source are resolved together into one street graph.
    /// </summary>
    public interface IRoadSource
    {
        /// <summary>
        /// First path id this source may use. Each source owns <see cref="RoadIds.PathsPerSource"/>
        /// ids from here, so its ids don't depend on other sources.
        /// </summary>
        int IdBase { get; }

        /// <summary>Adds this source's paths. Must be deterministic (RNG only from the context).</summary>
        void Collect(GenerationContext context, List<RoadPath> output);
    }

    /// <summary>
    /// The id scheme for roads and blocks. Ids are a pure function of the inputs, so a fresh state
    /// with the same seeds gets the same ids. The limits keep lot ids (block id * 1024 + n) in an int.
    /// </summary>
    public static class RoadIds
    {
        public const int PathsPerSource = 256;
        public const int MaxPathId = 1023;
        public const int MaxPiecesPerPath = 128;
        public const int MaxBlocksPerHalfEdge = 8;
        public const int GridSourceBase = PathsPerSource;

        public static int EdgeId(int pathId, int piece) => pathId * MaxPiecesPerPath + piece;

        public static int PathOf(int edgeId) => edgeId / MaxPiecesPerPath;

        /// <summary>One side of an edge: <paramref name="left"/> is the side left of the edge's direction.</summary>
        public static int HalfEdge(int edgeId, bool left) => edgeId * 2 + (left ? 1 : 0);

        public static int BlockId(int lowestHalfEdge, int piece) => lowestHalfEdge * MaxBlocksPerHalfEdge + piece;

        /// <summary>Largest block id the scheme can produce.</summary>
        public static int MaxBlockId => BlockId(HalfEdge(EdgeId(MaxPathId, MaxPiecesPerPath - 1), true), MaxBlocksPerHalfEdge - 1);
    }
}
