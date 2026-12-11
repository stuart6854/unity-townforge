using System.Collections.Generic;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// The style of a district: how its blocks are split into lots, how buildings sit on them,
    /// and where the buildings come from. For example a suburb (detached houses with yards)
    /// or a downtown (terraced shops filling the frontage).
    /// </summary>
    [CreateAssetMenu(menuName = "TownForge/District Profile", fileName = "DistrictProfile")]
    public class DistrictProfile : ScriptableObject
    {
        [Tooltip("Added to every lot in the district. Building entries can require them.")]
        public List<string> tags = new();

        [Tooltip("How blocks are split into lots. Empty uses detached plots.")]
        [SerializeReference]
        public ILotStrategy lotStrategy = new FrontageLotStrategy();

        [Tooltip("Frontage and depth ranges. Terraced lots take their width from the buildings instead.")]
        public LotSettings lots = new();
        public BuildingSettings buildings = new();

        [Tooltip("Where buildings come from. One is picked per lot by weight; if nothing it offers fits, the next is tried.")]
        [SerializeReference]
        public List<IBuildingProvider> providers = new();

        [Tooltip("Lot surface, paths, driveways, fences and yard props. Empty: lots are left undressed.")]
        public DressingKit dressing;

        private void OnValidate()
        {
            foreach (var provider in providers)
            {
                if (provider is StackedBuildingProvider stacked)
                {
                    stacked.Measure();
                }
            }
        }
    }
}
