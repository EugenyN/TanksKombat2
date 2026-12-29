using System;

namespace TanksKombat2.Shared
{
    // Parameters of the cave generator (MapGenerator). The server picks them and resolves Seed == 0 into a
    // concrete seed; LoadLevelRpc carries the resolved set so every client regenerates the very same map.
    [Serializable]
    public struct MapGenerationConfig
    {
        public uint Seed;
        public float ChanceToStartAlive;
        public int NumberOfSteps;
        public int DeathLimit;
        public int BirthLimit;
    }
}
