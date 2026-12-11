using System;

namespace StuMillman.TownForge
{
    public enum StageId
    {
        /// <summary>Roads and the blocks between them.</summary>
        Roads = 0,
        Lots = 1,
        Buildings = 2,
        Dressing = 3,
    }

    public static class StageIds
    {
        /// <summary>Number of stages. Keep in step with <see cref="StageId"/>.</summary>
        public const int Count = 4;
    }

    public enum StageStatus
    {
        /// <summary>Not generated yet.</summary>
        Empty,
        /// <summary>Generated, awaiting designer approval.</summary>
        Generated,
        /// <summary>Approved by the designer; the next stage can run.</summary>
        Accepted,
        /// <summary>An earlier stage changed; this output no longer matches its inputs.</summary>
        Stale,
    }

    [Serializable]
    public class StageRecord
    {
        public uint seed = 1;
        public StageStatus status = StageStatus.Empty;
    }
}
