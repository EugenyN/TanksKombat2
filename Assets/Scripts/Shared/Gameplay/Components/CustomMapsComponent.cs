using System;
using Unity.Entities;

namespace TanksKombat2.Shared
{
    // Blob data for all baked custom maps: cells are already converted to MapTile at bake time.
    [Serializable]
    public struct CustomMapsData
    {
        [NonSerialized] public BlobArray<BlobArray<MapTile>> MapsCellsData;
        [NonSerialized] public BlobArray<MapSizePreset> MapsSizes;
    }

    // Singleton pointing to the blob with all baked custom maps. The server loads custom maps from it and
    // every client holds the same blob to rebuild the level it is told about by LoadLevelRpc.
    public struct CustomMapsComponent : IComponentData
    {
        public BlobAssetReference<CustomMapsData> MapsDataBlob;
    }
}