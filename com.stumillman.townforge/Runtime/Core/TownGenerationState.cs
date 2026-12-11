using System.Collections.Generic;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// The saved state of one town: inputs, per-stage seeds and status, stage outputs and
    /// designer overrides. Regenerating from this asset always reproduces the same layout.
    /// </summary>
    [CreateAssetMenu(menuName = "TownForge/Town Generation State", fileName = "TownGenerationState")]
    public class TownGenerationState : ScriptableObject
    {
        /// <summary>Bump when the serialized layout changes, so old assets can be migrated.</summary>
        public int dataVersion = 1;

        [Header("Inputs")]
        public OrientedBox bounds = new OrientedBox { size = new Unity.Mathematics.float3(200f, 50f, 200f) };
        public List<OrientedBox> ignoreVolumes = new();
        public PieceSet pieceSet;

        [Header("Stages (indexed by StageId)")]
        [SerializeField]
        private StageRecord[] stages = CreateStageRecords();

        [Header("Outputs")]
        public StreetGraph streets = new();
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
            int count = System.Enum.GetValues(typeof(StageId)).Length;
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

        private static StageRecord[] CreateStageRecords()
        {
            int count = System.Enum.GetValues(typeof(StageId)).Length;
            var records = new StageRecord[count];
            for (int i = 0; i < count; i++) records[i] = new StageRecord();
            return records;
        }
    }
}
