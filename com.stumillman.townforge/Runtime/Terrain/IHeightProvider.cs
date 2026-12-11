using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Ground height lookup used by every stage. v1 uses <see cref="FlatHeightProvider"/>;
    /// v3 will sample the original terrain plus recorded flattening changes.
    /// </summary>
    public interface IHeightProvider
    {
        float SampleHeight(float3 worldPosition);
    }

    public sealed class FlatHeightProvider : IHeightProvider
    {
        public float SampleHeight(float3 worldPosition) => 0f;
    }
}
