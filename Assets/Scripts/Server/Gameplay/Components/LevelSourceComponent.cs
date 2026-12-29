using TanksKombat2.Shared;
using Unity.Entities;

namespace TanksKombat2.Server
{
    // Server-only: how the level was built, for LoadLevelRpc. A cave map is described by its generation
    // parameters (seed resolved), a custom map by MatchConfigComponent.CustomMap; the checksum of the tiles
    // lets a client verify the level it rebuilt itself.
    public struct LevelSourceComponent : IComponentData
    {
        public MapGenerationConfig Generation;
        public uint LevelChecksum;
    }
}
