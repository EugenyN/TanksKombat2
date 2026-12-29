using System.Runtime.CompilerServices;
using TanksKombat2.Shared;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace TanksKombat2.Server
{
    // Server-only helper around LevelReachableCellsComponent: reachability checks against the
    // pre-computed largest walkable region, random spawn-point picking that avoids occupied
    // cells, and Burst-compiled flood-fill that computes the region itself (ComputeReachableCells).
    public static class ReachableCellsHelper
    {
        // A flag per level cell makes this a lookup. A cell outside the level is never reachable.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsReachable(this ref LevelReachableCellsComponent reachableCells, in int2 size,
            in int2 gridPos)
        {
            return LevelHelper.Contains(size, gridPos) && reachableCells.Flags[LevelHelper.Index(size, gridPos)] != 0;
        }

        // The rank-th cell of the region in row-major order; rank must be below Count. One pass over the flags,
        // which a spawn can afford.
        public static int2 CellOfRank(this ref LevelReachableCellsComponent reachableCells, in int2 size, int rank)
        {
            ref var flags = ref reachableCells.Flags;
            for (var index = 0; index < flags.Length; index++)
            {
                if (flags[index] == 0)
                    continue;
                if (rank-- == 0)
                    return LevelHelper.GridPos(size, index);
            }

            throw new System.ArgumentOutOfRangeException(nameof(rank));
        }

        public static bool TryFindSpawnPosition(this ref LevelReachableCellsComponent reachableCells, in int2 size,
            ref Random rand, NativeArray<LocalTransform> avoidTransforms, out int2 resultPosition)
        {
            resultPosition = default;
            if (!reachableCells.LevelData.IsCreated || reachableCells.Count == 0)
                return false;

            for (var attempt = 0; attempt < 5; attempt++)
            {
                resultPosition = reachableCells.CellOfRank(size, rand.NextInt(reachableCells.Count));

                if (IsEntityOnPosition(avoidTransforms, resultPosition))
                    continue;

                return true;
            }

            resultPosition = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsEntityOnPosition(NativeArray<LocalTransform> avoidTransforms, int2 position)
        {
            for (var i = 0; i < avoidTransforms.Length; i++)
            {
                if (math.all(LevelHelper.WorldToGrid(avoidTransforms[i].Position) == position))
                    return true;
            }

            return false;
        }
        
        // The walkable, not yet visited cell nearest to the centre of the grid, where a region is searched from.
        private static bool TryFindNearestWalkableToCenter(int2 size, NativeArray<MapTile> cells, NativeHashSet<int> visited,
            out int2 result)
        {
            var center = size / 2;
            var bestDist = int.MaxValue;
            result = default;
            var found = false;

            for (var i = 0; i < cells.Length; i++)
            {
                if (cells[i].IsWall())
                    continue;

                if (visited.Contains(i))
                    continue;

                var cell = LevelHelper.GridPos(size, i);
                var dist = math.abs(cell.x - center.x) + math.abs(cell.y - center.y);

                if (dist < bestDist)
                {
                    bestDist = dist;
                    result = cell;
                    found = true;
                }
            }

            return found;
        }

        // The largest reachable region of a level given as its size and tiles, which need not be a blob yet;
        // empty when no region has ten cells. The caller owns the list, a TempJob: free it before the frame ends.
        public static NativeList<ushort> ComputeReachableCells(int2 size, NativeArray<MapTile> cells)
        {
            var result = new NativeList<ushort>(Allocator.TempJob);
            var job = new FindReachableRegionsJob { Size = size, Cells = cells, Result = result, MinRegionCells = 10 };
            job.RunByRef();
            return result;
        }


        // Flood-fills every disconnected walkable region and returns the largest one found.
        // Regions smaller than MinRegionCells are ignored; if none qualifies, Result stays
        // empty and callers (e.g. TryFindSpawnPosition) report failure.
        [BurstCompile]
        private struct FindReachableRegionsJob : IJob
        {
            public int2 Size;
            [ReadOnly] public NativeArray<MapTile> Cells;
            public NativeList<ushort> Result;
            public int MinRegionCells;

            public void Execute()
            {
                var visited = new NativeHashSet<int>(Cells.Length, Allocator.Temp);
                var region = new NativeList<ushort>(Allocator.Temp);
                var best = new NativeList<ushort>(Allocator.Temp);

                while (true)
                {
                    if (!TryFindNearestWalkableToCenter(Size, Cells, visited, out var start))
                        break;

                    PathfindingHelper.FindReachableCells(Size, Cells, start, visited, region);

                    // Keep the largest region seen so far. FindReachableCells clears 'region'
                    // on entry, so the swapped-out buffer is reused without extra allocation.
                    if (region.Length > best.Length)
                        (best, region) = (region, best);
                }

                if (best.Length >= MinRegionCells)
                    Result.AddRange(best);

                visited.Dispose();
                region.Dispose();
                best.Dispose();
            }
        }
    }
}
