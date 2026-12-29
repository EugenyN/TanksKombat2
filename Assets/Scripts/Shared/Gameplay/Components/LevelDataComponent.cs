using Unity.Entities;
using Unity.Mathematics;

namespace TanksKombat2.Shared
{
    public enum MapTile : byte
    {
        Background1,
        Background2,
        Background3,
        Wall1,
        Wall2,
        Wall3,
    }

    // Immutable tile grid of a level and, on the server, the cells of its largest reachable region.
    // Kept in a blob asset so that the per-frame-copied LevelDataComponent stays small.
    public struct LevelData
    {
        public BlobArray<MapTile> Cells;

        // The largest reachable region of the level: a flag per level cell telling whether the cell belongs to
        // it, and how many cells do. That is a lookup per reachability check, and a random cell of the region
        // is the rank-th flagged one.
        public BlobArray<byte> ReachableFlags;
        public int ReachableCount;
    }

    // Static level grid shared by server and clients: map size + tile data. The component only references
    // the blob (LevelHelper.BuildLevelData); whoever built the level owns it and frees it with
    // LevelHelper.DisposeLevel. An entity only ever carries the component together with its blob.
    public struct LevelDataComponent : IComponentData
    {
        public int2 Size;
        public BlobAssetReference<LevelData> Data;
    }
}
