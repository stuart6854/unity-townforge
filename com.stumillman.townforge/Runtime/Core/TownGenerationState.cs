using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// The saved state of one town: inputs, per-stage settings, seeds and status, stage outputs
    /// and designer overrides. Regenerating from this asset always reproduces the same layout.
    /// Positions are in the builder's local space.
    /// </summary>
    [CreateAssetMenu(menuName = "TownForge/Town Generation State", fileName = "TownGenerationState")]
    public class TownGenerationState : ScriptableObject
    {
        /// <summary>
        /// Bump when the serialized layout changes, so old assets can be migrated.
        /// 2: (pre-release) separate Blocks stage between Roads and Lots.
        /// 3: blocks are part of the Roads stage again; stage order matches version 1.
        /// </summary>
        public const int CurrentDataVersion = 3;

        public int dataVersion = CurrentDataVersion;

        [Header("Area")]
        [Tooltip("Outline of the town on the XZ plane. Convex or concave.")]
        public AreaPolygon bounds = AreaPolygon.Rectangle(new float2(240f, 180f));
        [Tooltip("Areas inside the bounds where nothing is generated.")]
        public List<AreaPolygon> ignoreAreas = new();

        [Header("Settings")]
        public PieceSet pieceSet;
        public GridRoadSettings roadSettings = new();
        public LotSettings lotSettings = new();
        public BuildingSettings buildingSettings = new();

        [Header("Stages (indexed by StageId)")]
        [SerializeField]
        private StageRecord[] stages = CreateStageRecords();

        [Header("Outputs")]
        public StreetGraph streets = new();
        public RoadGrid roadGrid = new();
        public List<Block> blocks = new();
        /// <summary>Designer changes to block kinds. Replayed by block ID after the block stage regenerates.</summary>
        public List<BlockOverride> blockOverrides = new();
        public List<Lot> lots = new();
        /// <summary>Designer edits to lots. Replayed by lot ID after the lot stage regenerates.</summary>
        public List<LotOverride> lotOverrides = new();
        public List<BuildingRecord> buildings = new();
        public List<PiecePlacement> dressing = new();

        public StageRecord GetStage(StageId id)
        {
            EnsureStages();
            return stages[(int)id];
        }

        private void OnValidate()
        {
            EnsureStages();
        }

        private void EnsureStages()
        {
            Migrate();
            int count = StageIds.Count;
            if (stages == null || stages.Length != count)
            {
                var resized = CreateStageRecords();
                if (stages != null)
                {
                    for (int i = 0; i < Mathf.Min(stages.Length, count); i++)
                    {
                        if (stages[i] != null) resized[i] = stages[i];
                    }
                }
                stages = resized;
            }

            for (int i = 0; i < stages.Length; i++)
            {
                stages[i] ??= new StageRecord();
            }
        }

        private void Migrate()
        {
            if (dataVersion >= CurrentDataVersion)
            {
                return;
            }

            // Version 1 already has the current stage order. Version 2 had an extra Blocks
            // record at index 1 (Roads, Blocks, Lots, Buildings, Dressing): drop it.
            if (dataVersion == 2 && stages != null && stages.Length == 5)
            {
                stages = new[] { stages[0], stages[2], stages[3], stages[4] };
            }

            dataVersion = CurrentDataVersion;
        }

        private static StageRecord[] CreateStageRecords()
        {
            int count = StageIds.Count;
            var records = new StageRecord[count];
            for (int i = 0; i < count; i++) records[i] = new StageRecord();
            return records;
        }
    }
}
