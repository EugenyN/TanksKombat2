using Unity.Mathematics;
using Unity.Netcode;

namespace TanksKombat2.Shared
{
    // S2C RPC: tells a client which level the match plays so it can build the same one itself. A cave map is
    // regenerated from Generation (deterministic), a custom map is taken from the client's own baked copy;
    // LevelChecksum lets the client verify the tiles it came up with.
    public struct LoadLevelRpc : IRpcCommand
    {
        public MatchConfigComponent MatchConfig;
        public int2 LevelSize;
        public MapGenerationConfig Generation;
        public uint LevelChecksum;
    }
}
