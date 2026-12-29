using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

namespace TanksKombat2.Shared
{
    // Cellular-automata cave generator shared by the server, which builds the level, and the clients, which
    // rebuild it from LoadLevelRpc: the same configuration and size give the same map everywhere, in Burst
    // as well as Mono, since it only uses Unity.Mathematics.Random and integer steps.
    public static class MapGenerator
    {
        // Fills tiles (size.x per row, size.y rows) with the cave of the configuration.
        public static void Generate(in MapGenerationConfig config, int2 size, NativeArray<MapTile> tiles)
        {
            int totalCells = size.x * size.y;
            using var cells = new NativeArray<int>(totalCells, Allocator.TempJob);
            // The buffer one step of the automaton is written into before it becomes the map.
            using var nextCells = new NativeArray<int>(totalCells, Allocator.TempJob);

            new GenerateMapJob
            {
                Width = size.x, Height = size.y, Config = config, ResultCells = cells, NextCells = nextCells
            }.Run();

            for (int i = 0; i < totalCells; i++)
                tiles[i] = ToTile(cells[i]);
        }

        // The generator works on depths and strengths: -2..0 are backgrounds, 1..3 are walls.
        private static MapTile ToTile(int cell)
        {
            return cell switch
            {
                -2 => MapTile.Background3, -1 => MapTile.Background2, 0 => MapTile.Background1,
                1 => MapTile.Wall1, 2 => MapTile.Wall2, 3 => MapTile.Wall3,
                _ => MapTile.Background1
            };
        }

        [BurstCompile]
        private struct GenerateMapJob : IJob
        {
            public int Width;
            public int Height;
            public MapGenerationConfig Config;

            public NativeArray<int> ResultCells;
            public NativeArray<int> NextCells;

            public void Execute()
            {
                int totalCells = Width * Height;
                var random = Random.CreateFromIndex(Config.Seed);

                for (int i = 0; i < totalCells; i++)
                    ResultCells[i] = random.NextFloat() < Config.ChanceToStartAlive ? 1 : 0;

                for (int step = 0; step < Config.NumberOfSteps; step++)
                {
                    for (int x = 0; x < Width; x++)
                    {
                        for (int y = 0; y < Height; y++)
                        {
                            int nbs = CountAliveNeighbours(x, y);
                            int idx = Flatten(x, y);

                            if (ResultCells[idx] > 0)
                                NextCells[idx] = nbs >= Config.DeathLimit ? 1: 0;
                            else
                                NextCells[idx] = nbs > Config.BirthLimit ? 2 : -(Config.BirthLimit - nbs);
                        }
                    }

                    for (int i = 0; i < totalCells; i++)
                        ResultCells[i] = NextCells[i];
                }
            }

            private int CountAliveNeighbours(int x, int y)
            {
                int count = 0;
                for (int i = -1; i < 2; i++)
                {
                    for (int j = -1; j < 2; j++)
                    {
                        int nx = x + i;
                        int ny = y + j;

                        if (i == 0 && j == 0)
                            continue;

                        if (nx < 0 || ny < 0 || nx >= Width || ny >= Height)
                            count++;
                        else if (ResultCells[Flatten(nx, ny)] > 0)
                            count++;
                    }
                }

                return count;
            }

            private int Flatten(int x, int y) => y * Width + x;
        }
    }
}
