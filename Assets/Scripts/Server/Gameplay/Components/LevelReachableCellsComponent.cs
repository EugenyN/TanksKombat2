using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;

namespace TanksKombat2.Server
{
    // Server-only spawn/navigation data: the largest reachable region of the level, read from the level's own
    // blob (LevelData.ReachableFlags and ReachableCount). The level owns the blob; clients never get this component.
    public struct LevelReachableCellsComponent : IComponentData
    {
        public BlobAssetReference<LevelData> LevelData;

        // One flag per level cell: whether it belongs to the region. A reference, so that the flags are read in
        // place; a copy would point into the blob as well, but only for as long as the blob lives.
        public ref BlobArray<byte> Flags => ref LevelData.Value.ReachableFlags;

        // The number of cells in the region.
        public int Count => LevelData.Value.ReachableCount;
    }
}
